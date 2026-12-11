using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Zero-Impact Broadcast Stadium Camera Rig (NEVER touches Main VR Camera):
/// - Camera 1 (BroadcastOverviewCam): 30 FPS off-screen RenderTexture camera (StereoTargetEye = None)
///   with [C] toggle between High Behind-Bowler Broadcast View and Stadium Drone / Blimp View.
/// - Camera 2 (BallTrackerCam): Automatically activates on Bat Hit, smoothly follows the ball
///   (SmoothDamp + Slerp) with dynamic FOV zoom (55° -> 28°), and returns to Overview 1.5s after play ends.
/// - Displays the live broadcast feed (or 0.5x Slow-Mo Wicket Instant Replay) on the Stadium Jumbotron.
/// </summary>
public class BroadcastCameraRig : MonoBehaviour
{
    public enum OverviewAngle
    {
        BroadcastPitchView,
        StadiumDroneView
    }

    public enum DesktopViewMode
    {
        VRFirstPerson,
        BroadcastPitchView,
        StadiumDroneView,
        SideStumpView
    }

    public static BroadcastCameraRig Instance { get; private set; }

    [Header("Broadcast Output Settings (Zero VR Impact)")]
    public int renderWidth = 1280;
    public int renderHeight = 720;
    [Tooltip("Throttled render rate so VR headset stays locked at 72-90 FPS.")]
    public float broadcastFps = 30f;
    [Tooltip("Keep false in VR so ONLY the Main VR Stereo Camera renders by default. Toggle [C] or [M] on PC to enable broadcast cam.")]
    public bool renderJumbotronLiveFeed = false;
    public DesktopViewMode desktopViewMode = DesktopViewMode.VRFirstPerson;
    public OverviewAngle activeOverviewAngle = OverviewAngle.BroadcastPitchView;

    public bool IsBroadcastActive => renderJumbotronLiveFeed || desktopViewMode != DesktopViewMode.VRFirstPerson;

    [Header("Ball Tracking Camera Settings")]
    public float defaultFov = 55f;
    public float maxZoomFov = 28f;
    public float followSmoothTime = 0.22f;
    public float returnToOverviewDelay = 1.5f;

    public RenderTexture BroadcastRenderTexture { get; private set; }
    public bool IsTrackingHitBall { get; private set; }

    private Camera _overviewCam;
    private Camera _ballTrackerCam;
    private RawImage _jumbotronVideoDisplay;
    private Text _jumbotronTagText;
    private GameObject _desktopOverlayCanvas;
    private RawImage _desktopOverlayImage;
    private Text _desktopOverlayLabel;

    private BallPhysics _trackedHitBall;
    private Vector3 _trackerVelocity;
    private float _postBallReturnTimer = 0f;
    private float _renderAccumulator = 0f;
    private bool _showingReplay = false;
    private Texture _replayTexture;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        BroadcastRenderTexture = new RenderTexture(renderWidth, renderHeight, 16, RenderTextureFormat.ARGB32);
        BroadcastRenderTexture.name = "Broadcast_LiveFeed_RT";
        BroadcastRenderTexture.Create();

        BuildOffscreenBroadcastCameras();
    }

    private BallOutcomeTracker _trackedOutcome;
    private float _ballScanTimer = 0f;

    private void Start()
    {
        if (_overviewCam != null) _overviewCam.enabled = false;
        if (_ballTrackerCam != null) _ballTrackerCam.enabled = false;
        AttachBroadcastScreenToJumbotron();
        BuildDesktopMonitorOverlay();
    }

    private void OnDestroy()
    {
        if (BroadcastRenderTexture != null)
        {
            BroadcastRenderTexture.Release();
            Destroy(BroadcastRenderTexture);
        }
    }

    private void Update()
    {
        bool togglePressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && (Keyboard.current.cKey.wasPressedThisFrame || Keyboard.current.mKey.wasPressedThisFrame))
            togglePressed = true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.M))
            togglePressed = true;
#endif
        if (togglePressed)
        {
            CycleBroadcastAngle();
        }

        // Only run secondary camera tracking & rendering when explicitly toggled on via [C]/[M] or renderJumbotronLiveFeed
        if (!IsBroadcastActive) return;

        MonitorForBatHit();
        UpdateActiveCameraTransform();

        // Throttled 30 FPS manual render so VR headset rendering is completely unaffected
        _renderAccumulator += Time.deltaTime;
        float frameInterval = 1f / Mathf.Max(10f, broadcastFps);
        if (_renderAccumulator >= frameInterval)
        {
            _renderAccumulator -= frameInterval;
            if (!_showingReplay)
            {
                Camera activeCam = IsTrackingHitBall ? _ballTrackerCam : _overviewCam;
                if (activeCam != null) activeCam.Render();
            }
        }
    }

    public void CycleBroadcastAngle()
    {
        desktopViewMode = desktopViewMode switch
        {
            DesktopViewMode.VRFirstPerson      => DesktopViewMode.BroadcastPitchView,
            DesktopViewMode.BroadcastPitchView => DesktopViewMode.StadiumDroneView,
            DesktopViewMode.StadiumDroneView   => DesktopViewMode.SideStumpView,
            _                                  => DesktopViewMode.VRFirstPerson
        };

        if (desktopViewMode == DesktopViewMode.StadiumDroneView)
            activeOverviewAngle = OverviewAngle.StadiumDroneView;
        else
            activeOverviewAngle = OverviewAngle.BroadcastPitchView;

        ApplyOverviewPose();
        UpdateDesktopOverlayVisibility();
    }

    private void UpdateDesktopOverlayVisibility()
    {
        bool showOnDesktop = (desktopViewMode != DesktopViewMode.VRFirstPerson);
        if (_desktopOverlayCanvas != null)
        {
            _desktopOverlayCanvas.SetActive(showOnDesktop);
        }

        string tag = desktopViewMode switch
        {
            DesktopViewMode.BroadcastPitchView => "CAM 1: BROADCAST PITCH VIEW  [C to Switch]",
            DesktopViewMode.StadiumDroneView   => "CAM 1B: STADIUM DRONE VIEW  [C to Switch]",
            DesktopViewMode.SideStumpView      => "CAM 3: SIDE STUMP / LBW VIEW  [C to Switch]",
            _                                  => "LIVE BROADCAST"
        };

        if (_desktopOverlayLabel != null) _desktopOverlayLabel.text = _showingReplay ? $"REPLAY 0.5x  [C to Switch]" : tag;
        if (_jumbotronTagText != null) _jumbotronTagText.text = _showingReplay ? "REPLAY 0.5x" : tag;
    }

    public void ShowInstantReplayTexture(Texture replayTex, string bannerLabel)
    {
        ShowInstantReplayTexture(replayTex, bannerLabel, Color.white);
    }

    public void ShowInstantReplayTexture(Texture replayTex, string bannerLabel, Color bannerColor)
    {
        _showingReplay = (replayTex != null);
        _replayTexture = replayTex;
        if (_jumbotronVideoDisplay != null)
            _jumbotronVideoDisplay.texture = _showingReplay ? _replayTexture : BroadcastRenderTexture;
        if (_desktopOverlayImage != null)
            _desktopOverlayImage.texture = _showingReplay ? _replayTexture : BroadcastRenderTexture;
        if (_jumbotronTagText != null)
        {
            _jumbotronTagText.text = _showingReplay ? $"REPLAY 0.5x • {bannerLabel}" : "LIVE BROADCAST";
            _jumbotronTagText.color = _showingReplay ? bannerColor : Color.white;
        }
        if (_desktopOverlayLabel != null)
            _desktopOverlayLabel.text = _showingReplay ? $"INSTANT REPLAY 0.5x • {bannerLabel}  [C]" : "LIVE BROADCAST";
    }

    public void StopInstantReplay()
    {
        _showingReplay = false;
        _replayTexture = null;
        if (_jumbotronVideoDisplay != null) _jumbotronVideoDisplay.texture = BroadcastRenderTexture;
        if (_desktopOverlayImage != null) _desktopOverlayImage.texture = BroadcastRenderTexture;
        UpdateDesktopOverlayVisibility();
    }

    private void BuildOffscreenBroadcastCameras()
    {
        // Camera 1: Full Match & Stadium Overview Camera (StereoTargetEye = None, Depth = -1, manual 30 FPS render)
        GameObject ovObj = new GameObject("BroadcastOverviewCam");
        ovObj.transform.SetParent(transform, false);
        _overviewCam = ovObj.AddComponent<Camera>();
        _overviewCam.stereoTargetEye = StereoTargetEyeMask.None;
        _overviewCam.depth = -1f;
        _overviewCam.fieldOfView = defaultFov;
        _overviewCam.nearClipPlane = 0.5f;
        _overviewCam.farClipPlane = 400f;
        _overviewCam.targetTexture = BroadcastRenderTexture;
        _overviewCam.enabled = false; // Manual 30 FPS render via Render()
        ConfigureURPNonVR(_overviewCam);
        ApplyOverviewPose();

        // Camera 2: Dynamic Bat-Hit Ball Tracking Camera
        GameObject trObj = new GameObject("BallTrackerCam");
        trObj.transform.SetParent(transform, false);
        _ballTrackerCam = trObj.AddComponent<Camera>();
        _ballTrackerCam.stereoTargetEye = StereoTargetEyeMask.None;
        _ballTrackerCam.depth = -1f;
        _ballTrackerCam.fieldOfView = defaultFov;
        _ballTrackerCam.nearClipPlane = 0.25f;
        _ballTrackerCam.farClipPlane = 350f;
        _ballTrackerCam.targetTexture = BroadcastRenderTexture;
        _ballTrackerCam.enabled = false;
        ConfigureURPNonVR(_ballTrackerCam);
    }

    private static void ConfigureURPNonVR(Camera cam)
    {
        var uacd = cam.GetComponent<UniversalAdditionalCameraData>();
        if (uacd == null) uacd = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
        uacd.allowXRRendering = false;
        uacd.renderPostProcessing = false;
    }

    private void ApplyOverviewPose()
    {
        if (_overviewCam == null) return;
        if (desktopViewMode == DesktopViewMode.SideStumpView)
        {
            _overviewCam.transform.position = new Vector3(14.0f, 1.4f, 0.0f);
            _overviewCam.transform.LookAt(new Vector3(0f, 0.72f, 0.45f), Vector3.up);
            _overviewCam.fieldOfView = 34f;
        }
        else if (activeOverviewAngle == OverviewAngle.BroadcastPitchView)
        {
            // High Behind-Bowler / Spidercam Tower View: covers run-up, 22-yard pitch, batsman, keeper, 9 fielders & stands
            _overviewCam.transform.position = new Vector3(0f, 18.0f, 36.0f);
            _overviewCam.transform.LookAt(new Vector3(0f, 1.0f, 6.0f), Vector3.up);
            _overviewCam.fieldOfView = defaultFov;
        }
        else
        {
            // Stadium Drone / Blimp View: wide aerial view showing entire Wankhede bowl & crowd
            _overviewCam.transform.position = new Vector3(0f, 55.0f, -65.0f);
            _overviewCam.transform.LookAt(new Vector3(0f, 2.0f, 10.06f), Vector3.up);
            _overviewCam.fieldOfView = 58f;
        }
    }

    /// <summary>
    /// Renders the live Broadcast / Replay RenderTexture onto the PC desktop monitor ONLY (ScreenSpaceOverlay)
    /// when [C] is toggled, leaving the Main VR Camera 100% untouched!
    /// </summary>
    private void BuildDesktopMonitorOverlay()
    {
        _desktopOverlayCanvas = new GameObject("Desktop_Broadcast_Overlay");
        _desktopOverlayCanvas.transform.SetParent(transform, false);
        Canvas c = _desktopOverlayCanvas.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 50;

        GameObject imgObj = new GameObject("Broadcast_Screen");
        imgObj.transform.SetParent(_desktopOverlayCanvas.transform, false);
        _desktopOverlayImage = imgObj.AddComponent<RawImage>();
        _desktopOverlayImage.texture = BroadcastRenderTexture;
        RectTransform rt = imgObj.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        GameObject lblObj = new GameObject("Broadcast_HUD_Tag");
        lblObj.transform.SetParent(_desktopOverlayCanvas.transform, false);
        _desktopOverlayLabel = lblObj.AddComponent<Text>();
        _desktopOverlayLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _desktopOverlayLabel.fontSize = 24;
        _desktopOverlayLabel.fontStyle = FontStyle.Bold;
        _desktopOverlayLabel.color = new Color(1f, 0.88f, 0.25f);
        _desktopOverlayLabel.alignment = TextAnchor.UpperLeft;
        RectTransform lrt = lblObj.GetComponent<RectTransform>();
        lrt.anchorMin = new Vector2(0f, 1f);
        lrt.anchorMax = new Vector2(1f, 1f);
        lrt.pivot = new Vector2(0f, 1f);
        lrt.anchoredPosition = new Vector2(20f, -16f);
        lrt.sizeDelta = new Vector2(-40f, 44f);

        _desktopOverlayCanvas.SetActive(false);
    }

    private void MonitorForBatHit()
    {
        if (_trackedHitBall != null)
        {
            bool finished = !_trackedHitBall.gameObject.activeInHierarchy || (_trackedOutcome != null && _trackedOutcome.IsFinalized);
            if (finished)
            {
                _postBallReturnTimer += Time.deltaTime;
                if (_postBallReturnTimer >= returnToOverviewDelay)
                {
                    _trackedHitBall = null;
                    _trackedOutcome = null;
                    IsTrackingHitBall = false;
                    _postBallReturnTimer = 0f;
                }
            }
            return;
        }

        _ballScanTimer += Time.deltaTime;
        if (_ballScanTimer < 0.15f) return;
        _ballScanTimer = 0f;

        BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        for (int i = 0; i < balls.Length; i++)
        {
            BallPhysics b = balls[i];
            if (b == null || b.Rb == null || b.Rb.isKinematic) continue;
            BallOutcomeTracker tr = b.GetComponent<BallOutcomeTracker>();
            if (tr != null && tr.touchedBat && !tr.IsFinalized)
            {
                _trackedHitBall = b;
                _trackedOutcome = tr;
                IsTrackingHitBall = true;
                _postBallReturnTimer = 0f;
                _trackerVelocity = Vector3.zero;

                // Start behind batsman's shoulder
                _ballTrackerCam.transform.position = new Vector3(1.5f, 2.5f, -4.0f);
                _ballTrackerCam.fieldOfView = defaultFov;
                _ballTrackerCam.transform.LookAt(b.transform.position, Vector3.up);
                break;
            }
        }
    }

    private void UpdateActiveCameraTransform()
    {
        if (!IsTrackingHitBall || _trackedHitBall == null || _ballTrackerCam == null) return;

        Vector3 ballPos = _trackedHitBall.transform.position;
        float distFromCrease = Vector3.Distance(new Vector3(0f, 0f, 1f), ballPos);

        // Smooth shoulder-to-elevated follow keeping both ball and chasing fielder in frame
        Vector3 desiredPos = new Vector3(
            Mathf.Clamp(ballPos.x * 0.25f + 1.5f, -12f, 12f),
            Mathf.Clamp(2.5f + distFromCrease * 0.14f, 2.5f, 12f),
            Mathf.Clamp(-4.0f + ballPos.z * 0.18f, -10f, 18f)
        );
        _ballTrackerCam.transform.position = Vector3.SmoothDamp(_ballTrackerCam.transform.position, desiredPos, ref _trackerVelocity, followSmoothTime);

        Vector3 lookDir = (ballPos - _ballTrackerCam.transform.position).normalized;
        if (lookDir.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(lookDir, Vector3.up);
            _ballTrackerCam.transform.rotation = Quaternion.Slerp(_ballTrackerCam.transform.rotation, targetRot, Time.deltaTime * 10f);
        }

        // Dynamic FOV tighten from 55° down to 28° as ball flies toward outfield/boundary
        float targetFov = Mathf.Lerp(defaultFov, maxZoomFov, Mathf.InverseLerp(8f, 55f, distFromCrease));
        _ballTrackerCam.fieldOfView = Mathf.Lerp(_ballTrackerCam.fieldOfView, targetFov, Time.deltaTime * 5f);
    }

    /// <summary>
    /// Displays the live broadcast / 0.5x slow-motion replay feed cleanly on the upper Stadium Jumbotron
    /// (Main_Scoreboard_Jumbotron) so the VR player can watch replays without ever moving the VR camera.
    /// </summary>
    private void AttachBroadcastScreenToJumbotron()
    {
        GameObject jumbo = GameObject.Find("Main_Scoreboard_Jumbotron");
        if (jumbo == null) return;

        GameObject canvasObj = new GameObject("Jumbotron_BroadcastReplay_Canvas");
        canvasObj.transform.SetParent(jumbo.transform, false);
        canvasObj.transform.localPosition = new Vector3(0f, 0f, -0.68f);
        canvasObj.transform.localRotation = Quaternion.identity;

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        RectTransform rt = canvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1000f, 475f);
        rt.localScale = new Vector3(0.02f, 0.02f, 0.02f);

        // Picture-in-picture broadcast/replay screen in the lower-right / upper-right or subtle replay overlay
        GameObject videoObj = new GameObject("Broadcast_VideoFeed");
        videoObj.transform.SetParent(canvasObj.transform, false);
        _jumbotronVideoDisplay = videoObj.AddComponent<RawImage>();
        _jumbotronVideoDisplay.texture = BroadcastRenderTexture;
        _jumbotronVideoDisplay.color = new Color(1f, 1f, 1f, 0.94f);
        RectTransform vidRt = videoObj.GetComponent<RectTransform>();
        vidRt.anchoredPosition = new Vector2(280f, -120f);
        vidRt.sizeDelta = new Vector2(400f, 225f);

        GameObject lblObj = new GameObject("Broadcast_Label");
        lblObj.transform.SetParent(videoObj.transform, false);
        _jumbotronTagText = lblObj.AddComponent<Text>();
        _jumbotronTagText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _jumbotronTagText.fontSize = 20;
        _jumbotronTagText.fontStyle = FontStyle.Bold;
        _jumbotronTagText.color = new Color(1f, 0.85f, 0.2f);
        _jumbotronTagText.alignment = TextAnchor.UpperLeft;
        _jumbotronTagText.text = "LIVE BROADCAST";
        RectTransform lblRt = lblObj.GetComponent<RectTransform>();
        lblRt.anchorMin = new Vector2(0f, 1f);
        lblRt.anchorMax = new Vector2(1f, 1f);
        lblRt.pivot = new Vector2(0.5f, 1f);
        lblRt.anchoredPosition = new Vector2(8f, -6f);
        lblRt.sizeDelta = new Vector2(-16f, 34f);
    }
}
