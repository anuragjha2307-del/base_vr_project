using System;
using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// Third Umpire Decision Review System (DRS) & 3D Hawkeye Ball-Tracking:
/// - Triggered via VR T-Sign Gesture (both controllers raised above shoulder & within 0.25m for 0.6s)
///   OR Jumbotron "REVIEW LBW [T]" button / [T] key within 6 seconds of an LBW appeal/dismissal.
/// - Plays 3-step TV broadcast DRS sequence on the Stadium Jumbotron (Zero VR camera hijack):
///   1. Front-Foot No-Ball Check (0.0s - 1.5s)
///   2. UltraEdge Bat-Pad Spike Check (1.5s - 3.2s)
///   3. 3D Hawkeye Ball-Tracking Projection (3.2s - 6.0s) rendered ONLY on Jumbotron/Broadcast camera
/// - Authentic ICC/MCC Decision + Umpire's Call (< 50% stump clipping) & review retention rules.
/// </summary>
public class ThirdUmpireDRSManager : MonoBehaviour
{
    public static ThirdUmpireDRSManager Instance { get; private set; }

    [Header("DRS Review Rules")]
    public int maxReviewsPerInnings = 2;
    public int reviewsRemaining = 2;
    public float reviewWindowSeconds = 6.0f;

    [Header("VR T-Sign Gesture Settings")]
    public float tSignMaxHandDistance = 0.25f;
    public float tSignHoldDuration = 0.60f;

    [Header("Live DRS State")]
    public bool isReviewAvailable = false;
    public bool isDRSReviewActive = false;
    public string lastVerdict = "NONE";

    public event Action OnDRSStateChanged;
    public event Action<string, string, string, string, string, float[]> OnDRSJumbotronStepUpdated;

    // Last delivery snapshot for DRS replay & Hawkeye
    private Vector3 _releasePos;
    private Vector3 _pitchPoint;
    private Vector3 _impactPoint;
    private Vector3 _stumpsTargetPoint;
    private bool _onFieldOut;
    private bool _batFirst;
    private bool _isNoBall;
    private string _pitchingStatus;
    private string _impactStatus;
    private string _wicketsStatus;
    private bool _isUmpiresCall;
    private float _reviewWindowTimer;

    // VR T-Sign tracking
    private float _tSignTimer;
    private readonly List<UnityEngine.XR.InputDevice> _leftDevices = new List<UnityEngine.XR.InputDevice>();
    private readonly List<UnityEngine.XR.InputDevice> _rightDevices = new List<UnityEngine.XR.InputDevice>();

    // 3D Hawkeye visuals rendered exclusively on Jumbotron / Broadcast cameras (hidden from VR Main Camera)
    private const int DrsHawkeyeLayer = 15;
    private GameObject _hawkeyeRoot;
    private readonly float[] _ultraEdgeBars = new float[16];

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
        ConfigureDrsLayerCullingMasks();
    }

    private void OnDestroy()
    {
        ClearHawkeyeVisuals();
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Ensures 3D Hawkeye trajectories (Layer 15) are invisible to the live VR Main Camera
    /// and visible on the Jumbotron / Highlight / Broadcast cameras.
    /// </summary>
    private void ConfigureDrsLayerCullingMasks()
    {
        int maskBit = 1 << DrsHawkeyeLayer;
        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.cullingMask &= ~maskBit;
        }

        XROrigin origin = FindAnyObjectByType<XROrigin>();
        if (origin != null && origin.Camera != null)
        {
            origin.Camera.cullingMask &= ~maskBit;
        }
    }

    public void NotifyLBWEvent(
        Vector3 releasePos,
        Vector3 pitchPoint,
        Vector3 impactPoint,
        Vector3 stumpsTargetPoint,
        bool onFieldOut,
        bool batFirst,
        bool isNoBall,
        string pitchingStatus,
        string impactStatus,
        string wicketsStatus,
        bool isUmpiresCall)
    {
        if (isDRSReviewActive) return;

        _releasePos = releasePos;
        _pitchPoint = pitchPoint;
        _impactPoint = impactPoint;
        _stumpsTargetPoint = stumpsTargetPoint;
        _onFieldOut = onFieldOut;
        _batFirst = batFirst;
        _isNoBall = isNoBall;
        _pitchingStatus = pitchingStatus;
        _impactStatus = impactStatus;
        _wicketsStatus = wicketsStatus;
        _isUmpiresCall = isUmpiresCall;

        isReviewAvailable = reviewsRemaining > 0;
        _reviewWindowTimer = reviewWindowSeconds;
        _tSignTimer = 0f;
        OnDRSStateChanged?.Invoke();
    }

    public void ClearReviewWindow()
    {
        isReviewAvailable = false;
        _reviewWindowTimer = 0f;
        OnDRSStateChanged?.Invoke();
    }

    public void ResetInningsReviews()
    {
        reviewsRemaining = maxReviewsPerInnings;
        isReviewAvailable = false;
        isDRSReviewActive = false;
        lastVerdict = "NONE";
        ClearHawkeyeVisuals();
        OnDRSStateChanged?.Invoke();
    }

    private void Update()
    {
        bool tKeyPressed = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame) tKeyPressed = true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.T)) tKeyPressed = true;
#endif

        if (isReviewAvailable && !isDRSReviewActive)
        {
            _reviewWindowTimer -= Time.deltaTime;
            if (_reviewWindowTimer <= 0f)
            {
                isReviewAvailable = false;
                OnDRSStateChanged?.Invoke();
                return;
            }

            if (tKeyPressed || CheckVRTSignGesture())
            {
                TriggerDRSReview();
            }
        }
    }

    private bool CheckVRTSignGesture()
    {
        XROrigin origin = FindAnyObjectByType<XROrigin>();
        if (origin == null || origin.Camera == null) return false;

        float shoulderHeightThreshold = origin.Camera.transform.localPosition.y - 0.10f;
        _leftDevices.Clear();
        _rightDevices.Clear();
        InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, _leftDevices);
        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, _rightDevices);

        if (_leftDevices.Count > 0 && _rightDevices.Count > 0 &&
            _leftDevices[0].TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 lPos) &&
            _rightDevices[0].TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 rPos))
        {
            bool bothRaised = lPos.y > shoulderHeightThreshold && rPos.y > shoulderHeightThreshold;
            bool handsClose = Vector3.Distance(lPos, rPos) <= tSignMaxHandDistance;
            if (bothRaised && handsClose)
            {
                _tSignTimer += Time.deltaTime;
                if (_tSignTimer >= tSignHoldDuration)
                {
                    _tSignTimer = 0f;
                    return true;
                }
            }
            else
            {
                _tSignTimer = 0f;
            }
        }
        return false;
    }

    public void TriggerDRSReview()
    {
        if (isDRSReviewActive || !isReviewAvailable || reviewsRemaining <= 0) return;

        StopAllCoroutines();
        isReviewAvailable = false;
        isDRSReviewActive = true;
        ConfigureDrsLayerCullingMasks();
        OnDRSStateChanged?.Invoke();

        StartCoroutine(RunThirdUmpireDRSRoutine());
    }

    public void ForceCloseDRSOverlay()
    {
        StopAllCoroutines();
        ClearHawkeyeVisuals();
        isDRSReviewActive = false;
        isReviewAvailable = false;
        _reviewWindowTimer = 0f;
        EmitJumbotronStep("", "", "", "", "", false);
        OnDRSStateChanged?.Invoke();
    }

    private IEnumerator RunThirdUmpireDRSRoutine()
    {
        // STEP 1: Front-Foot No-Ball Check (0.0s - 1.5s)
        EmitJumbotronStep("THIRD UMPIRE: CHECKING FAIR DELIVERY...", "", "", "", "", false);
        yield return new WaitForSeconds(0.95f);

        string fairDeliveryMsg = _isNoBall ? "NO BALL! OVERSTEPPED" : "FAIR DELIVERY";
        EmitJumbotronStep(fairDeliveryMsg, "", "", "", "", false);
        yield return new WaitForSeconds(0.55f);

        if (_isNoBall)
        {
            yield return FinalizeVerdictRoutine("NOT OUT", false, false);
            yield break;
        }

        // STEP 2: UltraEdge / Bat-Pad Spike Check (1.5s - 3.2s)
        float step2Elapsed = 0f;
        const float step2Dur = 1.7f;
        while (step2Elapsed < step2Dur)
        {
            step2Elapsed += Time.deltaTime;
            float u = step2Elapsed / step2Dur;

            for (int i = 0; i < _ultraEdgeBars.Length; i++)
            {
                float spike = 0.08f;
                if (_batFirst && u > 0.30f && u < 0.55f && i >= 6 && i <= 9) spike = 0.92f;
                else if (!_batFirst && u > 0.62f && i >= 7 && i <= 10) spike = 0.96f;
                _ultraEdgeBars[i] = Mathf.Lerp(0.05f, spike, UnityEngine.Random.Range(0.75f, 1.0f));
            }

            string ueMsg = _batFirst
                ? (u > 0.35f ? "ULTRAEDGE: SHARP BAT SPIKE DETECTED!" : "ULTRAEDGE: CHECKING BAT-BALL...")
                : (u > 0.62f ? "ULTRAEDGE: NO BAT • PAD IMPACT CONFIRMED" : "ULTRAEDGE: BALL PASSING BAT...");
            EmitJumbotronStep(ueMsg, "", "", "", "", true);
            yield return null;
        }

        if (_batFirst)
        {
            yield return FinalizeVerdictRoutine("NOT OUT - INSIDE EDGE", false, false);
            yield break;
        }

        // STEP 3: 3D Hawkeye Ball-Tracking Projection (3.2s - 6.0s)
        Build3DHawkeyeOverlay();

        EmitJumbotronStep("HAWKEYE: TRACKING BALL PATH...", _pitchingStatus, "CALCULATING...", "CALCULATING...", "", false);
        yield return new WaitForSeconds(0.9f);

        EmitJumbotronStep("HAWKEYE: CHECKING IMPACT...", _pitchingStatus, _impactStatus, "CALCULATING...", "", false);
        yield return new WaitForSeconds(0.9f);

        EmitJumbotronStep("HAWKEYE: WICKETS PROJECTION", _pitchingStatus, _impactStatus, _wicketsStatus, "", false);
        yield return new WaitForSeconds(1.0f);

        // Authentic ICC / MCC Final Decision
        bool validPitch = _pitchingStatus != "OUTSIDE LEG";
        bool validImpact = _impactStatus == "IN LINE" || _impactStatus == "OUTSIDE OFF (NO SHOT)" || _impactStatus == "UMPIRE'S CALL";
        bool hittingWickets = _wicketsStatus == "HITTING" || _wicketsStatus == "UMPIRE'S CALL";
        bool finalOut = validPitch && validImpact && hittingWickets;

        string verdictText;
        if (_isUmpiresCall)
        {
            finalOut = _onFieldOut;
            verdictText = finalOut ? "OUT (UMPIRE'S CALL)" : "NOT OUT (UMPIRE'S CALL)";
        }
        else
        {
            verdictText = finalOut ? "OUT" : "NOT OUT";
        }

        yield return FinalizeVerdictRoutine(verdictText, finalOut, _isUmpiresCall);
    }

    private IEnumerator FinalizeVerdictRoutine(string verdictText, bool finalOut, bool umpiresCall)
    {
        lastVerdict = verdictText;
        EmitJumbotronStep($"FINAL DECISION: {verdictText}", _pitchingStatus, _impactStatus, _wicketsStatus, verdictText, false);

        var gm = CricketGameManager.Instance;
        if (finalOut)
        {
            // Deduct 1 review if batsman reviewed and lost (unless Umpire's Call)
            if (!umpiresCall && _onFieldOut)
            {
                reviewsRemaining = Mathf.Max(0, reviewsRemaining - 1);
            }
            if (CrowdAudioManager.Instance != null) CrowdAudioManager.Instance.OnWicket();
            if (CommentaryManager.Instance != null) CommentaryManager.Instance.PlayThirdUmpireOut();
        }
        else
        {
            // Overturn on-field OUT -> NOT OUT, retain player's review!
            if (_onFieldOut && gm != null && gm.wickets > 0)
            {
                gm.wickets = Mathf.Max(0, gm.wickets - 1);
            }
            if (CrowdAudioManager.Instance != null) CrowdAudioManager.Instance.OnFour();
            if (CommentaryManager.Instance != null) CommentaryManager.Instance.PlayThirdUmpireNotOut();
        }

        if (gm != null)
        {
            gm.lastOutcomeBanner = $"DRS VERDICT: {verdictText} | REVIEWS: {reviewsRemaining}";
            var ui = FindAnyObjectByType<VRScoreboardUI>();
            if (ui != null) ui.RefreshUI();
        }

        if (MatchTelemetryLogger.Instance != null)
        {
            MatchTelemetryLogger.Instance.NotifyDRSOutcome(verdictText);
        }

        yield return new WaitForSeconds(3.5f);
        ClearHawkeyeVisuals();
        isDRSReviewActive = false;
        EmitJumbotronStep("", "", "", "", "", false);
        OnDRSStateChanged?.Invoke();
    }

    private void EmitJumbotronStep(string stepTitle, string pitch, string impact, string wickets, string verdict, bool showUltraEdge)
    {
        OnDRSJumbotronStepUpdated?.Invoke(stepTitle, pitch, impact, wickets, verdict, showUltraEdge ? _ultraEdgeBars : null);
    }

    private void Build3DHawkeyeOverlay()
    {
        ClearHawkeyeVisuals();
        _hawkeyeRoot = new GameObject("DRS_3DHawkeye_Overlay");
        _hawkeyeRoot.layer = DrsHawkeyeLayer;

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");

        // 1. Blue/White Arc: Release -> PitchBouncePoint
        CreateHawkeyeLine(_hawkeyeRoot.transform, "Hawkeye_FlightArc",
            _releasePos, _pitchPoint, new Color(0.25f, 0.78f, 1.0f), 0.055f, unlit);

        // 2. Purple/Yellow Projected Path: PitchBouncePoint -> PadImpactPoint -> StumpsHitbox
        CreateHawkeyeLine(_hawkeyeRoot.transform, "Hawkeye_BounceToPad",
            _pitchPoint, _impactPoint, new Color(0.88f, 0.25f, 1.0f), 0.065f, unlit);
        CreateHawkeyeLine(_hawkeyeRoot.transform, "Hawkeye_PadToStumps",
            _impactPoint, _stumpsTargetPoint, new Color(1.0f, 0.85f, 0.15f), 0.075f, unlit);

        // Markers at Bounce & Pad Impact
        CreateHawkeyeSphere(_hawkeyeRoot.transform, "Hawkeye_PitchMarker", _pitchPoint, 0.10f, new Color(0.25f, 0.78f, 1.0f), unlit);
        CreateHawkeyeSphere(_hawkeyeRoot.transform, "Hawkeye_ImpactMarker", _impactPoint, 0.11f, new Color(1.0f, 0.30f, 0.20f), unlit);
    }

    private static void CreateHawkeyeLine(Transform parent, string name, Vector3 a, Vector3 b, Color col, float width, Shader sh)
    {
        GameObject obj = new GameObject(name);
        obj.layer = DrsHawkeyeLayer;
        obj.transform.SetParent(parent, false);
        LineRenderer lr = obj.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.SetPosition(0, a);
        lr.SetPosition(1, b);
        lr.startWidth = width;
        lr.endWidth = width;
        Material mat = new Material(sh) { color = col };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static void CreateHawkeyeSphere(Transform parent, string name, Vector3 pos, float diam, Color col, Shader sh)
    {
        GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        obj.name = name;
        obj.layer = DrsHawkeyeLayer;
        obj.transform.SetParent(parent, false);
        obj.transform.position = pos;
        obj.transform.localScale = Vector3.one * diam;
        Destroy(obj.GetComponent<Collider>());
        Material mat = new Material(sh) { color = col };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        obj.GetComponent<Renderer>().sharedMaterial = mat;
    }

    private void ClearHawkeyeVisuals()
    {
        if (_hawkeyeRoot != null)
        {
            Destroy(_hawkeyeRoot);
            _hawkeyeRoot = null;
        }
    }
}
