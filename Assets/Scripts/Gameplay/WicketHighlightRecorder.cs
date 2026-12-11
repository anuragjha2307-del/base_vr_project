using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Camera 3 — Asynchronous Circular-Buffer Wicket & LBW Highlight Recorder (Zero VR Impact):
/// - Low-angle Stump-Level / Side-On Pitch Camera at (14m, 1.4m, 0m) aimed at striker's crease & stumps
///   (StereoTargetEye = None, AudioListener disabled, never touches Main VR Camera).
/// - Maintains a continuous 6-second rolling ring buffer (30 FPS via AsyncGPUReadback — zero main-thread stalls).
/// - On ANY wicket (Bowled, Caught, LBW, Stumped, Run Out): captures 2 more seconds (8s total),
///   saves the clip asynchronously on a background worker thread under persistentDataPath/Highlights/,
///   and plays a 0.5x slow-motion Instant Replay on the Stadium Jumbotron!
/// </summary>
public class WicketHighlightRecorder : MonoBehaviour
{
    public static WicketHighlightRecorder Instance { get; private set; }

    [Header("Highlight Camera & Ring Buffer")]
    [Tooltip("Keep false in VR for max 72-90 FPS. Auto-activates if BroadcastCameraRig is toggled on via [C]/[M].")]
    public bool enableContinuousCapture = false;
    public int captureWidth = 640;
    public int captureHeight = 360;
    public int captureFps = 30;
    public float preWicketSeconds = 6.0f;
    public float postWicketSeconds = 2.0f;
    public bool playSlowMoReplayOnJumbotron = true;
    public bool saveHighlightFramesToDisk = true;

    private Camera _sidePitchCam;
    private RenderTexture _captureRT;
    public RenderTexture SidePitchRenderTexture => _captureRT;
    private Texture2D _replayTex;

    private byte[][] _ringBuffer;
    private int _ringCapacity;
    private int _ringWriteIdx = 0;
    private int _ringCount = 0;

    private bool _isCapturingPostWicket = false;
    private int _postFramesRemaining = 0;
    private string _pendingDismissalLabel = "WICKET";
    private List<byte[]> _postCaptureFrames;

    private float _captureTimer = 0f;
    private bool _readbackInFlight = false;
    private Coroutine _replayCoroutine;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        _ringCapacity = Mathf.Max(30, Mathf.RoundToInt(preWicketSeconds * captureFps));
        _ringBuffer = new byte[_ringCapacity][];

        _captureRT = new RenderTexture(captureWidth, captureHeight, 16, RenderTextureFormat.ARGB32);
        _captureRT.name = "Highlight_SidePitch_RT";
        _captureRT.Create();

        _replayTex = new Texture2D(captureWidth, captureHeight, TextureFormat.RGBA32, false);
        BuildSideOnStumpCamera();
    }

    private void OnDestroy()
    {
        if (_captureRT != null) { _captureRT.Release(); Destroy(_captureRT); }
        if (_replayTex != null) Destroy(_replayTex);
    }

    private void BuildSideOnStumpCamera()
    {
        GameObject camObj = new GameObject("HighlightSidePitchCam");
        camObj.transform.SetParent(transform, false);
        camObj.transform.position = new Vector3(14.0f, 1.4f, 0.0f);
        camObj.transform.LookAt(new Vector3(0f, 0.72f, 0.45f), Vector3.up);

        _sidePitchCam = camObj.AddComponent<Camera>();
        _sidePitchCam.stereoTargetEye = StereoTargetEyeMask.None;
        _sidePitchCam.depth = -2f;
        _sidePitchCam.fieldOfView = 34f;
        _sidePitchCam.nearClipPlane = 0.3f;
        _sidePitchCam.farClipPlane = 180f;
        _sidePitchCam.targetTexture = _captureRT;
        _sidePitchCam.enabled = false; // Manual 30 FPS render

        var uacd = camObj.AddComponent<UniversalAdditionalCameraData>();
        uacd.allowXRRendering = false;
        uacd.renderPostProcessing = false;
    }

    private void Update()
    {
        bool shouldCapture = enableContinuousCapture ||
                             (BroadcastCameraRig.Instance != null && BroadcastCameraRig.Instance.IsBroadcastActive);
        if (!shouldCapture) return;

        _captureTimer += Time.deltaTime;
        float interval = 1f / Mathf.Max(10, captureFps);
        if (_captureTimer < interval || _readbackInFlight || _sidePitchCam == null) return;
        _captureTimer -= interval;

        _sidePitchCam.Render();
        _readbackInFlight = true;

        // Zero-stall AsyncGPUReadback keeps VR headset locked at 72-90 FPS
        AsyncGPUReadback.Request(_captureRT, 0, TextureFormat.RGBA32, OnFrameReadbackComplete);
    }

    private void OnFrameReadbackComplete(AsyncGPUReadbackRequest req)
    {
        _readbackInFlight = false;
        if (req.hasError || !Application.isPlaying) return;

        var nativeData = req.GetData<byte>();
        byte[] frameCopy = nativeData.ToArray();

        if (_isCapturingPostWicket && _postCaptureFrames != null)
        {
            _postCaptureFrames.Add(frameCopy);
            _postFramesRemaining--;
            if (_postFramesRemaining <= 0)
            {
                _isCapturingPostWicket = false;
                FinalizeAndDispatchHighlight(_pendingDismissalLabel, _postCaptureFrames);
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

    /// <summary>
    /// Called on ANY dismissal (Bowled, Caught, LBW, Stumped, Run Out):
    /// records 2 more seconds after dismissal, saves asynchronously on a background thread,
    /// and plays a 0.5x slow-motion Instant Replay on the Stadium Jumbotron!
    /// </summary>
    public void TriggerWicketHighlight(string dismissalLabel)
    {
        if (_isCapturingPostWicket) return;

        _pendingDismissalLabel = string.IsNullOrEmpty(dismissalLabel) ? "WICKET" : dismissalLabel;
        _postCaptureFrames = new List<byte[]>(Mathf.RoundToInt(postWicketSeconds * captureFps) + 4);
        _postFramesRemaining = Mathf.Max(15, Mathf.RoundToInt(postWicketSeconds * captureFps));
        _isCapturingPostWicket = true;
    }

    private void FinalizeAndDispatchHighlight(string label, List<byte[]> postFrames)
    {
        // Assemble chronological 8-second highlight (6s pre-wicket + 2s post-wicket)
        List<byte[]> allFrames = new List<byte[]>(_ringCount + postFrames.Count);
        int startIdx = (_ringWriteIdx - _ringCount + _ringCapacity) % _ringCapacity;
        for (int i = 0; i < _ringCount; i++)
        {
            byte[] f = _ringBuffer[(startIdx + i) % _ringCapacity];
            if (f != null) allFrames.Add(f);
        }
        allFrames.AddRange(postFrames);

        if (allFrames.Count == 0) return;

        // 1. Start 0.5x Slow-Motion Instant Replay on the Stadium Jumbotron
        if (playSlowMoReplayOnJumbotron && BroadcastCameraRig.Instance != null)
        {
            if (_replayCoroutine != null) StopCoroutine(_replayCoroutine);
            _replayCoroutine = StartCoroutine(PlaySlowMotionJumbotronReplay(allFrames, label));
        }

        // 2. Save highlight frames asynchronously on a background worker thread (zero VR frame drop!)
        if (saveHighlightFramesToDisk)
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string dirPath = Path.Combine(Application.persistentDataPath, "Highlights", $"Highlight_{stamp}");
            int w = captureWidth;
            int h = captureHeight;
            int fps = captureFps;

            Task.Run(() => SaveHighlightBackground(dirPath, label, allFrames, w, h, fps));
        }
    }

    private IEnumerator PlaySlowMotionJumbotronReplay(List<byte[]> frames, string label)
    {
        BroadcastCameraRig.Instance.ShowInstantReplayTexture(_replayTex, label);

        // 0.5x Slow-Motion playback (15 FPS instead of 30 FPS)
        float slowMoFrameInterval = 2.0f / Mathf.Max(10, captureFps);
        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i] != null && _replayTex != null)
            {
                _replayTex.LoadRawTextureData(frames[i]);
                _replayTex.Apply(false);
            }
            yield return new WaitForSeconds(slowMoFrameInterval);
        }

        BroadcastCameraRig.Instance.StopInstantReplay();
    }

    private static void SaveHighlightBackground(string dirPath, string label, List<byte[]> frames, int w, int h, int fps)
    {
        try
        {
            Directory.CreateDirectory(dirPath);
            string metaJson = $"{{\"dismissal\":\"{label.Replace("\"", "'")}\",\"width\":{w},\"height\":{h},\"fps\":{fps},\"frameCount\":{frames.Count},\"savedAt\":\"{DateTime.Now:O}\"}}";
            File.WriteAllText(Path.Combine(dirPath, "highlight_info.json"), metaJson);

            // Save raw RGB/RGBA clip pack cleanly on background thread without touching Unity APIs
            string clipBin = Path.Combine(dirPath, "highlight_frames.raw");
            using (FileStream fs = new FileStream(clipBin, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
            {
                for (int i = 0; i < frames.Count; i++)
                {
                    if (frames[i] != null) fs.Write(frames[i], 0, frames[i].Length);
                }
            }
        }
        catch (Exception)
        {
            // Background disk write failure must never disrupt VR gameplay
        }
    }
}
