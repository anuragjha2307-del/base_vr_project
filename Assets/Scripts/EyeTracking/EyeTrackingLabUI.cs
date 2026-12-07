using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Toggleable World-Space VR Eye-Tracking Lab UI ([Y] key) for controlling:
/// - 5-Point Eye Calibration ([F5])
/// - 74-Target Spatial Validation ([F6]) & Quick 12-Target Test ([F7])
/// - Vision Correction Metadata (Uncorrected / Glasses / Contacts)
/// - Foveated Rendering & Gaze-Based UI Dwell Selection toggles
/// - Live IPD, Holmqvist Accuracy/SD/RMS, FOV Error Heatmap preview, and Ball Smooth-Pursuit stats.
/// Hidden by default so the stadium remains completely uncluttered during normal cricket play.
/// </summary>
public class EyeTrackingLabUI : MonoBehaviour
{
    public static EyeTrackingLabUI Instance { get; private set; }

    [Header("Visibility")]
    public bool panelVisible = false;

    private GameObject _panelRoot;
    private Font _uiFont;

    private Text _headerStatusText;
    private Text _metricsText;
    private Text _pursuitText;
    private Text _visionBtnText;
    private Text _foveatedBtnText;
    private Text _gazeUiBtnText;
    private Text _simEyeBtnText;
    private Text _headConeBtnText;
    private RawImage _heatmapPreview;
    private float _uiRefreshTimer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_uiFont == null) _uiFont = Font.CreateDynamicFontFromOSFont("Arial", 22);

        BuildLabPanel();
        SetPanelVisible(panelVisible);
    }

    private void OnDestroy()
    {
        if (_panelRoot != null) Destroy(_panelRoot);
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        HandleHotkeys();

        if (_panelRoot != null && _panelRoot.activeSelf)
        {
            _uiRefreshTimer += Time.unscaledDeltaTime;
            if (_uiRefreshTimer >= 0.2f)
            {
                _uiRefreshTimer = 0f;
                RefreshPanelTexts();
            }
        }
    }

    private void HandleHotkeys()
    {
        bool toggleEyeLab = false;
        bool calF5 = false;
        bool valF6 = false;
        bool quickF7 = false;
        bool simEyeF8 = false;

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            if (Keyboard.current.yKey.wasPressedThisFrame) toggleEyeLab = true;
            if (Keyboard.current.f5Key.wasPressedThisFrame) calF5 = true;
            if (Keyboard.current.f6Key.wasPressedThisFrame) valF6 = true;
            if (Keyboard.current.f7Key.wasPressedThisFrame) quickF7 = true;
            if (Keyboard.current.f8Key.wasPressedThisFrame) simEyeF8 = true;
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Y)) toggleEyeLab = true;
        if (Input.GetKeyDown(KeyCode.F5)) calF5 = true;
        if (Input.GetKeyDown(KeyCode.F6)) valF6 = true;
        if (Input.GetKeyDown(KeyCode.F7)) quickF7 = true;
        if (Input.GetKeyDown(KeyCode.F8)) simEyeF8 = true;
#endif

        if (toggleEyeLab)
        {
            TogglePanel();
        }
        if (simEyeF8 && VREyeTrackingManager.Instance != null)
        {
            VREyeTrackingManager.Instance.ToggleSimulatedEyeGaze();
            RefreshPanelTexts();
        }
        if (calF5 && EyeTrackingValidationSuite.Instance != null)
        {
            EyeTrackingValidationSuite.Instance.Start5PointCalibration();
        }
        if (valF6 && EyeTrackingValidationSuite.Instance != null)
        {
            EyeTrackingValidationSuite.Instance.StartValidationProtocol(false);
        }
        if (quickF7 && EyeTrackingValidationSuite.Instance != null)
        {
            EyeTrackingValidationSuite.Instance.StartValidationProtocol(true);
        }
    }

    public void TogglePanel()
    {
        SetPanelVisible(!panelVisible);
    }

    public void SetPanelVisible(bool visible)
    {
        panelVisible = visible;
        if (_panelRoot != null)
        {
            _panelRoot.SetActive(visible);
            if (visible) RefreshPanelTexts();
        }
    }

    private void BuildLabPanel()
    {
        _panelRoot = new GameObject("VR_EyeTracking_Lab_Panel");
        // Positioned off to the striker's right-forward side (~2.4m away) when toggled on
        _panelRoot.transform.position = new Vector3(1.85f, 1.55f, 3.1f);
        _panelRoot.transform.rotation = Quaternion.Euler(0f, 32f, 0f);

        Canvas canvas = _panelRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        _panelRoot.AddComponent<GraphicRaycaster>();

        RectTransform rt = _panelRoot.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(960f, 640f);
        rt.localScale = new Vector3(0.0022f, 0.0022f, 0.0022f);

        // Background
        GameObject bg = new GameObject("Background");
        bg.transform.SetParent(_panelRoot.transform, false);
        Image bgImg = bg.AddComponent<Image>();
        bgImg.color = new Color(0.05f, 0.08f, 0.14f, 0.95f);
        RectTransform bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        CreateText(_panelRoot.transform, "Title", new Vector2(0f, 280f), new Vector2(900f, 54f), 32, FontStyle.Bold, new Color(0.35f, 0.92f, 1f),
            "VR EYE TRACKING & SPATIAL VALIDATION LAB (SCHUETZ & FIEHLER, 2022)");

        _headerStatusText = CreateText(_panelRoot.transform, "HeaderStatus", new Vector2(0f, 230f), new Vector2(900f, 44f), 22, FontStyle.Bold, Color.white, "Initializing...");

        // Left column: Action buttons
        CreateButton(_panelRoot.transform, "BtnCal", new Vector2(-280f, 160f), new Vector2(340f, 58f), new Color(0.16f, 0.45f, 0.78f),
            "5-PT CALIBRATION [F5]", () => EyeTrackingValidationSuite.Instance?.Start5PointCalibration());

        CreateButton(_panelRoot.transform, "BtnVal74", new Vector2(-280f, 92f), new Vector2(340f, 58f), new Color(0.14f, 0.56f, 0.36f),
            "74-TARGET VALIDATION [F6]", () => EyeTrackingValidationSuite.Instance?.StartValidationProtocol(false));

        CreateButton(_panelRoot.transform, "BtnVal12", new Vector2(-280f, 24f), new Vector2(340f, 58f), new Color(0.22f, 0.52f, 0.52f),
            "QUICK 12-PT TEST [F7]", () => EyeTrackingValidationSuite.Instance?.StartValidationProtocol(true));

        CreateButton(_panelRoot.transform, "BtnStop", new Vector2(-280f, -44f), new Vector2(340f, 52f), new Color(0.68f, 0.22f, 0.22f),
            "STOP / CANCEL TEST", () => EyeTrackingValidationSuite.Instance?.StopProtocol());

        _visionBtnText = CreateButton(_panelRoot.transform, "BtnVision", new Vector2(-280f, -110f), new Vector2(340f, 52f), new Color(0.28f, 0.32f, 0.44f),
            "VISION: UNCORRECTED", () => { VREyeTrackingManager.Instance?.CycleVisionCorrection(); RefreshPanelTexts(); });

        _foveatedBtnText = CreateButton(_panelRoot.transform, "BtnFoveated", new Vector2(-280f, -172f), new Vector2(340f, 48f), new Color(0.28f, 0.32f, 0.44f),
            "FOVEATED RENDERING: OFF", () => { VREyeTrackingManager.Instance?.ToggleFoveatedRendering(); RefreshPanelTexts(); });

        _gazeUiBtnText = CreateButton(_panelRoot.transform, "BtnGazeUI", new Vector2(-280f, -226f), new Vector2(340f, 48f), new Color(0.28f, 0.32f, 0.44f),
            "GAZE UI DWELL: OFF", () => { VREyeTrackingManager.Instance?.ToggleGazeUISelection(); RefreshPanelTexts(); });

        _simEyeBtnText = CreateButton(_panelRoot.transform, "BtnSimEye", new Vector2(-280f, -280f), new Vector2(340f, 48f), new Color(0.18f, 0.44f, 0.62f),
            "SIM EYE GAZE [F8]: OFF", () => { VREyeTrackingManager.Instance?.ToggleSimulatedEyeGaze(); RefreshPanelTexts(); });

        // Right column: Live Holmqvist Metrics + FOV Heatmap + Ball Smooth Pursuit
        _metricsText = CreateText(_panelRoot.transform, "MetricsText", new Vector2(185f, 130f), new Vector2(510f, 150f), 20, FontStyle.Normal, new Color(0.88f, 0.94f, 1f), "Metrics ready.");
        _metricsText.alignment = TextAnchor.UpperLeft;

        // Heatmap RawImage
        GameObject hmObj = new GameObject("FOV_Heatmap_Image");
        hmObj.transform.SetParent(_panelRoot.transform, false);
        _heatmapPreview = hmObj.AddComponent<RawImage>();
        RectTransform hmRt = hmObj.GetComponent<RectTransform>();
        hmRt.anchoredPosition = new Vector2(85f, -70f);
        hmRt.sizeDelta = new Vector2(210f, 210f);
        if (EyeTrackingValidationSuite.Instance != null)
        {
            _heatmapPreview.texture = EyeTrackingValidationSuite.Instance.HeatmapTexture;
        }

        _pursuitText = CreateText(_panelRoot.transform, "PursuitText", new Vector2(325f, -70f), new Vector2(240f, 210f), 19, FontStyle.Normal, new Color(1f, 0.92f, 0.55f), "Ball Pursuit:\nWaiting for ball...");
        _pursuitText.alignment = TextAnchor.UpperLeft;

        _headConeBtnText = CreateButton(_panelRoot.transform, "BtnHeadCone", new Vector2(185f, -226f), new Vector2(340f, 48f), new Color(0.22f, 0.46f, 0.36f),
            "HEAD CONE ASSIST: ON (6.5°)", () => { VREyeTrackingManager.Instance?.ToggleHeadGazeBallConeAssist(); RefreshPanelTexts(); });

        CreateButton(_panelRoot.transform, "BtnExport", new Vector2(185f, -280f), new Vector2(340f, 48f), new Color(0.45f, 0.34f, 0.68f),
            "EXPORT CSV + HEATMAP PNG", () => EyeTrackingValidationSuite.Instance?.ExportValidationResultsToDisk());
    }

    private void RefreshPanelTexts()
    {
        var eye = VREyeTrackingManager.Instance;
        var val = EyeTrackingValidationSuite.Instance;
        var pursuit = BallSmoothPursuitGazeTracker.Instance;

        if (eye != null && _headerStatusText != null)
        {
            _headerStatusText.text =
                $"SOURCE: {eye.activeSource}  |  IPD: {eye.meanEstimatedIpdMm:F1} mm (±{eye.ipdStandardDeviationMm:F1})  |  {(val != null ? val.statusMessage : "")}";
        }

        if (eye != null)
        {
            if (_visionBtnText != null) _visionBtnText.text = $"VISION: {eye.visionCorrection.ToString().ToUpper()}";
            if (_foveatedBtnText != null) _foveatedBtnText.text = $"FOVEATED RENDERING: {(eye.enableFoveatedRendering ? "ON" : "OFF")}";
            if (_gazeUiBtnText != null) _gazeUiBtnText.text = $"GAZE UI DWELL: {(eye.enableGazeUISelection ? "ON" : "OFF")}";
            if (_simEyeBtnText != null) _simEyeBtnText.text = $"SIM EYE GAZE [F8]: {(eye.enableSimulatedEyeGaze ? "ON" : "OFF")}";
            if (_headConeBtnText != null) _headConeBtnText.text = $"HEAD CONE ASSIST: {(eye.enableHeadGazeBallConeAssist ? $"ON ({eye.headGazeBallConeRadiusDeg:F1}°)" : "OFF")}";
        }

        if (val != null && _metricsText != null)
        {
            _metricsText.text =
                $"HOLMQVIST QUALITY ({val.completedTargets}/{val.totalTargets} pts, Outliers: {val.outlierCount})\n" +
                $"Accuracy: {val.overallAccuracyDeg:F2}°  |  Precision SD: {val.overallPrecisionSdDeg:F2}°  |  RMS: {val.overallPrecisionRmsDeg:F2}°\n" +
                $"Central (<=5°): {val.centralAccuracyDeg:F2}°  |  Peripheral: {val.peripheralAccuracyDeg:F2}°\n" +
                $"Upper FOV: {val.upperFovAccuracyDeg:F2}°  |  Lower FOV: {val.lowerFovAccuracyDeg:F2}°\n" +
                $"Far (6m): {val.farPlaneAccuracyDeg:F2}°  |  Near (0.5m): {val.nearPlaneAccuracyDeg:F2}°";

            if (_heatmapPreview != null && _heatmapPreview.texture == null)
            {
                _heatmapPreview.texture = val.HeatmapTexture;
            }
        }

        if (pursuit != null && _pursuitText != null)
        {
            var s = pursuit.lastDeliverySummary;
            _pursuitText.text =
                $"SMOOTH PURSUIT\n" +
                $"Deliveries: {pursuit.trackedDeliveriesCount}\n" +
                $"Live Err: {pursuit.liveBallGazeErrorDeg:F1}°\n" +
                $"Mean Err: {s.meanPursuitErrorDeg:F2}°\n" +
                $"Release: {s.releasePhaseErrorDeg:F2}°\n" +
                $"Pre-Hit: {s.preImpactErrorDeg:F2}°\n" +
                $"On-Ball: {s.timeOnBallPercent:F0}%\n" +
                $"Peak Vel: {s.peakGazeVelocityDegPerSec:F0}°/s";
        }
    }

    private Text CreateText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color color, string text)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        Text t = obj.AddComponent<Text>();
        t.font = _uiFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = text;
        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return t;
    }

    private Text CreateButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgColor, string label, UnityEngine.Events.UnityAction onClick)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        Image img = obj.AddComponent<Image>();
        img.color = bgColor;
        Button btn = obj.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Text txt = CreateText(obj.transform, "Label", Vector2.zero, size, 21, FontStyle.Bold, Color.white, label);
        return txt;
    }
}
