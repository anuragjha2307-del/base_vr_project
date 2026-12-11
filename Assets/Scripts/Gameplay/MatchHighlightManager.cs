using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// <summary>
/// Unified Wicket & Boundary (4s & 6s) Instant Replay + Async Highlight Saver:
/// - Maintains a 6.0s pre-event + 2.5s post-event 30 FPS AsyncGPUReadback ring buffer (StereoTargetEye = None).
/// - Dynamically switches post-event capture: HighlightSidePitchCam (stump-level) on Wickets,
///   BallTrackerCam on 4s & 6s Boundaries.
/// - Auto-plays 0.5x slow-motion replay on Stadium Jumbotron with color-coded lower-third banner.
/// - Immediately skips replay if player triggers BOWL NEXT BALL [SPACE].
/// - Supports REPLAY LAST [P] anytime and exports categorized clips asynchronously to Highlights/.
/// </summary>
public class MatchHighlightManager : MonoBehaviour
{
    public enum HighlightType
    {
        Boundary4,
        Boundary6,
        Wicket
    }

    public static MatchHighlightManager Instance { get; private set; }

    [Header("Buffer & Playback Settings")]
    [Tooltip("Keep false in VR for max 72-90 FPS. Auto-activates if BroadcastCameraRig is toggled on via [C]/[M].")]
    public bool enableContinuousCapture = false;
    public int captureWidth = 640;
    public int captureHeight = 360;
    public int captureFps = 30;
    public float preEventSeconds = 6.0f;
    public float postEventSeconds = 2.5f;

    public bool IsReplaying { get; private set; }
    public bool HasLastHighlight => _lastReplayFrames != null && _lastReplayFrames.Count > 0;

    private RenderTexture _captureRT;
    private Texture2D _replayTex;

    private byte[][] _ringBuffer;
    private int _ringCapacity;
    private int _ringWriteIdx;
    private int _ringCount;

    private bool _isCapturingPostEvent;
    private int _postFramesRemaining;
    private HighlightType _pendingType;
    private string _pendingBanner;
    private Color _pendingBannerColor;
    private string _pendingFilePrefix;
    private List<byte[]> _postCaptureFrames;

    // Last completed highlight stored for REPLAY LAST [P]
    private List<byte[]> _lastReplayFrames;
    private string _lastReplayBanner;
    private Color _lastReplayBannerColor = Color.white;

    private float _captureTimer;
    private bool _readbackInFlight;
    private Coroutine _replayCoroutine;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        _ringCapacity = Mathf.Max(30, Mathf.RoundToInt(preEventSeconds * captureFps));
        _ringBuffer = new byte[_ringCapacity][];

        _captureRT = new RenderTexture(captureWidth, captureHeight, 16, RenderTextureFormat.ARGB32);
        _captureRT.name = "MatchHighlight_Capture_RT";
        _captureRT.Create();

        _replayTex = new Texture2D(captureWidth, captureHeight, TextureFormat.RGBA32, false);
    }

    private void OnDestroy()
    {
        if (_captureRT != null) { _captureRT.Release(); Destroy(_captureRT); }
        if (_replayTex != null) Destroy(_replayTex);
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        bool pPressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame) pPressed = true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.P)) pPressed = true;
#endif
        if (pPressed)
        {
            ReplayLastHighlight();
        }

        bool shouldCapture = enableContinuousCapture ||
                             (BroadcastCameraRig.Instance != null && BroadcastCameraRig.Instance.IsBroadcastActive);
        if (!shouldCapture) return;

        _captureTimer += Time.deltaTime;
        float interval = 1f / Mathf.Max(10, captureFps);
        if (_captureTimer < interval || _readbackInFlight) return;
        _captureTimer -= interval;

        Texture sourceTex = ResolveActiveCaptureSource();
        if (sourceTex == null) return;

        Graphics.Blit(sourceTex, _captureRT);
        _readbackInFlight = true;
        AsyncGPUReadback.Request(_captureRT, 0, TextureFormat.RGBA32, OnFrameReadbackComplete);
    }

    private Texture ResolveActiveCaptureSource()
    {
        // Post-event on Wickets -> low-angle HighlightSidePitchCam; Pre-event & Boundaries -> BroadcastOverviewCam / BallTrackerCam
        if (_isCapturingPostEvent && _pendingType == HighlightType.Wicket && WicketHighlightRecorder.Instance != null)
        {
            Texture sideTex = WicketHighlightRecorder.Instance.SidePitchRenderTexture;
            if (sideTex != null) return sideTex;
        }
        if (BroadcastCameraRig.Instance != null && BroadcastCameraRig.Instance.BroadcastRenderTexture != null)
        {
            return BroadcastCameraRig.Instance.BroadcastRenderTexture;
        }
        return null;
    }

    private void OnFrameReadbackComplete(AsyncGPUReadbackRequest req)
    {
        _readbackInFlight = false;
        if (req.hasError || !Application.isPlaying) return;

        byte[] frameCopy = req.GetData<byte>().ToArray();

        if (_isCapturingPostEvent && _postCaptureFrames != null)
        {
            _postCaptureFrames.Add(frameCopy);
            _postFramesRemaining--;
            if (_postFramesRemaining <= 0)
            {
                _isCapturingPostEvent = false;
                FinalizeAndDispatchHighlight(_pendingBanner, _pendingBannerColor, _pendingFilePrefix, _postCaptureFrames);
                _postCaptureFrames = null;
            }
        }
        else
        {
            _ringBuffer[_ringWriteIdx] = frameCopy;
            _ringWriteIdx = (_ringWriteIdx + 1) % _ringCapacity;
            if (_ringCount < _ringCapacity) _ringCount++;
        }
    }

    public void TriggerBoundaryHighlight(int runsScored, float exitSpeedKmh, float distanceMeters)
    {
        if (_isCapturingPostEvent || runsScored < 4) return;

        var gm = CricketGameManager.Instance;
        string overStr = gm != null ? gm.OversFormatted : "0.0";

        if (runsScored >= 6)
        {
            _pendingType = HighlightType.Boundary6;
            _pendingBanner = $"MAXIMUM REPLAY — SIX RUNS! | Distance: {distanceMeters:F0}m | Exit Speed: {exitSpeedKmh:F0} km/h";
            _pendingBannerColor = new Color(0.95f, 0.25f, 0.85f); // Magenta/Gold
            _pendingFilePrefix = $"Boundary_6Runs_Over{overStr}";
        }
        else
        {
            _pendingType = HighlightType.Boundary4;
            _pendingBanner = $"BOUNDARY REPLAY — FOUR RUNS! | Exit Speed: {exitSpeedKmh:F0} km/h";
            _pendingBannerColor = new Color(0.22f, 0.72f, 1.0f); // Blue/Gold
            _pendingFilePrefix = $"Boundary_4Runs_Over{overStr}";
        }

        BeginPostEventCapture();
    }

    public void TriggerWicketHighlight(string outType, float ballSpeedKmh)
    {
        if (_isCapturingPostEvent) return;

        var gm = CricketGameManager.Instance;
        string overStr = gm != null ? gm.OversFormatted : "0.0";
        string cleanOut = SanitizeOutType(outType);

        _pendingType = HighlightType.Wicket;
        _pendingBanner = $"WICKET REPLAY — {cleanOut}! | Ball Speed: {ballSpeedKmh:F0} km/h";
        _pendingBannerColor = new Color(1.0f, 0.25f, 0.25f); // Red/White
        _pendingFilePrefix = $"Wicket_{cleanOut}_Over{overStr}";

        BeginPostEventCapture();
    }

    private void BeginPostEventCapture()
    {
        _postCaptureFrames = new List<byte[]>(Mathf.RoundToInt(postEventSeconds * captureFps) + 4);
        _postFramesRemaining = Mathf.Max(15, Mathf.RoundToInt(postEventSeconds * captureFps));
        _isCapturingPostEvent = true;
    }

    private void FinalizeAndDispatchHighlight(string banner, Color bannerColor, string filePrefix, List<byte[]> postFrames)
    {
        List<byte[]> allFrames = new List<byte[]>(_ringCount + postFrames.Count);
        int startIdx = (_ringWriteIdx - _ringCount + _ringCapacity) % _ringCapacity;
        for (int i = 0; i < _ringCount; i++)
        {
            byte[] f = _ringBuffer[(startIdx + i) % _ringCapacity];
            if (f != null) allFrames.Add(f);
        }
        allFrames.AddRange(postFrames);
        if (allFrames.Count == 0) return;

        _lastReplayFrames = allFrames;
        _lastReplayBanner = banner;
        _lastReplayBannerColor = bannerColor;

        PlayReplayFramesOnJumbotron(allFrames, banner, bannerColor);

        // Export categorized playable highlight video asynchronously on background thread (zero VR frame drop)
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string fileName = $"{filePrefix}_{stamp}.avi";
        string persistentDir = Path.Combine(Application.persistentDataPath, "Highlights");
        string desktopDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "CricketVR_MatchData", "Highlights");
        int w = captureWidth;
        int h = captureHeight;
        int fps = captureFps;

        Task.Run(() => SaveCategorizedHighlightBackground(persistentDir, desktopDir, fileName, banner, allFrames, w, h, fps));
    }

    public void ReplayLastHighlight()
    {
        if (!HasLastHighlight) return;
        PlayReplayFramesOnJumbotron(_lastReplayFrames, _lastReplayBanner, _lastReplayBannerColor);
    }

    public void SkipReplayIfPlaying()
    {
        if (!IsReplaying) return;
        if (_replayCoroutine != null)
        {
            StopCoroutine(_replayCoroutine);
            _replayCoroutine = null;
        }
        IsReplaying = false;
        if (BroadcastCameraRig.Instance != null)
        {
            BroadcastCameraRig.Instance.StopInstantReplay();
        }
    }

    private void PlayReplayFramesOnJumbotron(List<byte[]> frames, string banner, Color bannerColor)
    {
        if (BroadcastCameraRig.Instance == null) return;
        if (_replayCoroutine != null) StopCoroutine(_replayCoroutine);
        _replayCoroutine = StartCoroutine(PlaySlowMoJumbotronRoutine(frames, banner, bannerColor));
    }

    private IEnumerator PlaySlowMoJumbotronRoutine(List<byte[]> frames, string banner, Color bannerColor)
    {
        IsReplaying = true;
        BroadcastCameraRig.Instance.ShowInstantReplayTexture(_replayTex, banner, bannerColor);

        // 0.5x Slow-Motion playback (15 FPS instead of 30 FPS)
        float interval = 2.0f / Mathf.Max(10, captureFps);
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i] != null && _replayTex != null)
            {
                _replayTex.LoadRawTextureData(frames[i]);
                _replayTex.Apply(false);
            }
            yield return new WaitForSeconds(interval);
        }

        IsReplaying = false;
        BroadcastCameraRig.Instance.StopInstantReplay();
        _replayCoroutine = null;
    }

    private static string SanitizeOutType(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "WICKET";
        string u = raw.ToUpperInvariant();
        if (u.Contains("BOWLED")) return "Bowled";
        if (u.Contains("CAUGHT")) return "Caught";
        if (u.Contains("LBW")) return "LBW";
        if (u.Contains("STUMP")) return "Stumped";
        if (u.Contains("RUN OUT") || u.Contains("RUNOUT")) return "RunOut";
        return "Wicket";
    }

    private static void SaveCategorizedHighlightBackground(
        string persistentDir,
        string desktopDir,
        string fileName,
        string banner,
        List<byte[]> frames,
        int w,
        int h,
        int fps)
    {
        try
        {
            Directory.CreateDirectory(persistentDir);
            string persistentFile = Path.Combine(persistentDir, fileName);
            WriteClipPackage(persistentFile, banner, frames, w, h, fps);

            if (!string.IsNullOrEmpty(desktopDir))
            {
                Directory.CreateDirectory(desktopDir);
                string desktopFile = Path.Combine(desktopDir, fileName);
                File.Copy(persistentFile, desktopFile, true);
            }
        }
        catch (Exception)
        {
            // Background export must never interrupt VR gameplay
        }
    }

    private static void WriteClipPackage(string targetFilePath, string banner, List<byte[]> frames, int w, int h, int fps)
    {
        // Write a 100% valid, playable RIFF AVI (24-bit BGR uncompressed + idx1 index)
        // so it opens directly in Windows Media Player / VLC with zero external dependencies!
        WritePlayableAviVideo(targetFilePath, frames, w, h, fps);

        string metaJsonPath = Path.ChangeExtension(targetFilePath, ".json");
        string json = $"{{\"banner\":\"{banner.Replace("\"", "'")}\",\"width\":{w},\"height\":{h},\"fps\":{fps},\"frameCount\":{frames.Count},\"savedAt\":\"{DateTime.Now:O}\"}}";
        File.WriteAllText(metaJsonPath, json);
    }

    private static void WritePlayableAviVideo(string aviPath, List<byte[]> rgbaFrames, int w, int h, int fps)
    {
        int frameCount = rgbaFrames.Count;
        int bgrStride = ((w * 3 + 3) / 4) * 4; // 4-byte aligned row stride for AVI DIB
        int bgrFrameSize = bgrStride * h;
        int usPerFrame = Mathf.RoundToInt(1000000f / Mathf.Max(1, fps));

        // Pre-allocate one BGR24 scratch buffer reused for every frame
        byte[] bgrBuf = new byte[bgrFrameSize];
        int[] chunkOffsets = new int[frameCount];

        using (FileStream fs = new FileStream(aviPath, FileMode.Create, FileAccess.Write, FileShare.None, 131072))
        using (BinaryWriter bw = new BinaryWriter(fs))
        {
            // Reserve RIFF header (12 bytes)
            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            long riffSizePos = fs.Position;
            bw.Write(0);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("AVI "));

            // LIST 'hdrl'
            bw.Write(System.Text.Encoding.ASCII.GetBytes("LIST"));
            long hdrlSizePos = fs.Position;
            bw.Write(0);
            long hdrlStart = fs.Position;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("hdrl"));

            // 'avih' (56 bytes)
            bw.Write(System.Text.Encoding.ASCII.GetBytes("avih"));
            bw.Write(56);
            bw.Write(usPerFrame);                     // dwMicroSecPerFrame
            bw.Write(bgrFrameSize * fps);             // dwMaxBytesPerSec
            bw.Write(0);                              // dwPaddingGranularity
            bw.Write(0x10);                           // dwFlags (AVIF_HASINDEX)
            bw.Write(frameCount);                     // dwTotalFrames
            bw.Write(0);                              // dwInitialFrames
            bw.Write(1);                              // dwStreams
            bw.Write(bgrFrameSize);                   // dwSuggestedBufferSize
            bw.Write(w);                              // dwWidth
            bw.Write(h);                              // dwHeight
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

            // LIST 'strl'
            bw.Write(System.Text.Encoding.ASCII.GetBytes("LIST"));
            long strlSizePos = fs.Position;
            bw.Write(0);
            long strlStart = fs.Position;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("strl"));

            // 'strh' (56 bytes)
            bw.Write(System.Text.Encoding.ASCII.GetBytes("strh"));
            bw.Write(56);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("vids")); // fccType
            bw.Write(0);                              // fccHandler (DIB uncompressed)
            bw.Write(0);                              // dwFlags
            bw.Write((ushort)0);                      // wPriority
            bw.Write((ushort)0);                      // wLanguage
            bw.Write(0);                              // dwInitialFrames
            bw.Write(1);                              // dwScale
            bw.Write(fps);                            // dwRate
            bw.Write(0);                              // dwStart
            bw.Write(frameCount);                     // dwLength
            bw.Write(bgrFrameSize);                   // dwSuggestedBufferSize
            bw.Write(-1);                             // dwQuality
            bw.Write(0);                              // dwSampleSize
            bw.Write((short)0); bw.Write((short)0);
            bw.Write((short)w); bw.Write((short)h);

            // 'strf' (40 bytes BITMAPINFOHEADER)
            bw.Write(System.Text.Encoding.ASCII.GetBytes("strf"));
            bw.Write(40);
            bw.Write(40);                             // biSize
            bw.Write(w);                              // biWidth
            bw.Write(h);                              // biHeight (+h = bottom-up DIB matching Unity RGBA)
            bw.Write((ushort)1);                      // biPlanes
            bw.Write((ushort)24);                     // biBitCount
            bw.Write(0);                              // biCompression (BI_RGB)
            bw.Write(bgrFrameSize);                   // biSizeImage
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);

            // Patch strl & hdrl sizes
            long strlEnd = fs.Position;
            fs.Position = strlSizePos; bw.Write((int)(strlEnd - strlStart));
            fs.Position = hdrlSizePos; bw.Write((int)(strlEnd - hdrlStart));
            fs.Position = strlEnd;

            // LIST 'movi'
            bw.Write(System.Text.Encoding.ASCII.GetBytes("LIST"));
            long moviSizePos = fs.Position;
            bw.Write(0);
            long moviStart = fs.Position;
            bw.Write(System.Text.Encoding.ASCII.GetBytes("movi"));

            int expectedRgbaLen = w * h * 4;
            for (int i = 0; i < frameCount; i++)
            {
                byte[] rgba = rgbaFrames[i];
                chunkOffsets[i] = (int)(fs.Position - moviStart);
                bw.Write(System.Text.Encoding.ASCII.GetBytes("00dc"));
                bw.Write(bgrFrameSize);

                if (rgba != null && rgba.Length >= expectedRgbaLen)
                {
                    // Convert RGBA32 -> BGR24 (DIB expects BGR byte order)
                    for (int y = 0; y < h; y++)
                    {
                        int srcRow = y * w * 4;
                        int dstRow = y * bgrStride;
                        for (int x = 0; x < w; x++)
                        {
                            int s = srcRow + x * 4;
                            int d = dstRow + x * 3;
                            bgrBuf[d]     = rgba[s + 2]; // B
                            bgrBuf[d + 1] = rgba[s + 1]; // G
                            bgrBuf[d + 2] = rgba[s];     // R
                        }
                    }
                }
                bw.Write(bgrBuf, 0, bgrFrameSize);
            }

            long moviEnd = fs.Position;
            fs.Position = moviSizePos; bw.Write((int)(moviEnd - moviStart));
            fs.Position = moviEnd;

            // 'idx1' index table
            bw.Write(System.Text.Encoding.ASCII.GetBytes("idx1"));
            bw.Write(frameCount * 16);
            for (int i = 0; i < frameCount; i++)
            {
                bw.Write(System.Text.Encoding.ASCII.GetBytes("00dc"));
                bw.Write(0x10); // AVIIF_KEYFRAME
                bw.Write(chunkOffsets[i]);
                bw.Write(bgrFrameSize);
            }

            long riffEnd = fs.Position;
            fs.Position = riffSizePos;
            bw.Write((int)(riffEnd - 8));
        }
    }
}
