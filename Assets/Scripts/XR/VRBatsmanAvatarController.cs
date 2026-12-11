using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Dynamic Full-Body VR Batsman Avatar, Auto-Height Calibration & Step-Out Tracking:
/// - Auto-Height Calibration: Scales the outfit proportionally to the player's real VR eye height
///   (supports 5 ft to 6.5+ ft players seamlessly with zero collar/chest clipping).
/// - PlayerHead Layer Culling: Helmet, grille, and inner collar are culled from the Main VR Camera.
/// - Real-Time Crouch & Spine IK: Lowers pelvis, bends knees/ankles (keeping shoes planted on pitch),
///   and tilts spine forward proportionally whenever the player crouches into a batting stance.
/// - 1:1 Room-Scale Step-Out & Footstep IK: Tracks headset horizontal velocity (velX, velZ),
///   drives procedural front/back foot strides on the pitch, and updates IsFrontFootOutOfCrease
///   for pinpoint Wicket Keeper stumping & run-out detection.
/// - Swappable Teal/White (Primary) & Red/White (Alternate) kits via [K] key.
/// </summary>
public class VRBatsmanAvatarController : MonoBehaviour
{
    public static VRBatsmanAvatarController Instance { get; private set; }

    public enum KitTheme
    {
        TealWhite,
        RedWhite
    }

    [Header("Cricket Outfit Theme")]
    public KitTheme kitTheme = KitTheme.TealWhite;

    [Header("Auto-Height Calibration (Fixes 5ft vs 6ft Clipping)")]
    [Tooltip("Reference eye height (meters) of the unscaled avatar mesh.")]
    public float defaultAvatarEyeHeight = 1.62f;
    [Tooltip("Backward offset along torso forward (-0.18m) so chest sits cleanly behind/below the eyes.")]
    public float torsoBackwardOffset = 0.18f;
    [Tooltip("Downward clearance below VR camera so torso/chest never blocks downward vision.")]
    public float torsoDownwardClearance = 0.28f;
    [Tooltip("Horizontal X/Z torso slimming factor (0.82) so jersey hugs the body tightly.")]
    public float torsoSlimScaleXZ = 0.82f;
    public float calibratedStandingHeight = 1.62f;
    public float currentAvatarScale = 1.0f;

    [Header("VR First-Person Visibility")]
    public string playerHeadLayerName = "PlayerHead";
    public bool showFirstPersonBodyAndPads = true;

    [Header("Step-Out, Step-In & Crease Telemetry")]
    [Tooltip("Optional PoppingCreaseLine transform; auto-located or falls back to Z = 1.22m.")]
    public Transform poppingCreaseLine;
    public float poppingCreaseZ = 1.22f;
    public float pitchSurfaceY = 0.0f;
    public float footworkVelocityThreshold = 0.14f;
    public bool isFrontFootOutOfCrease = false;
    public bool isOutOfCrease => isFrontFootOutOfCrease;
    public Vector2 horizontalVelocityXZ;
    public Vector2 localStanceVelocityXZ;

    [Header("Pitch Entrance & Crease Spawn")]
    public bool enableWalkInEntrance = false;
    public float walkInDuration = 2.6f;
    public bool autoEquipBatOnEntrance = false;
    public bool playCrowdCheerOnEntrance = true;

    private XROrigin _xrOrigin;
    private Camera _vrCamera;
    private Transform _leftController;
    private Transform _rightController;

    // Articulated Avatar Skeleton
    private Transform _avatarRoot;
    private Transform _pelvis;
    private Transform _spine;
    private Transform _chest;
    private Transform _headPivot;
    private Transform _leftShoulder, _leftElbow, _leftHandSocket;
    private Transform _rightShoulder, _rightElbow, _rightHandSocket;
    private Transform _leftHip, _leftKnee, _leftAnkle;
    private Transform _rightHip, _rightKnee, _rightAnkle;

    private readonly List<Transform> _leftFingers = new List<Transform>();
    private readonly List<Transform> _rightFingers = new List<Transform>();

    // Dynamic kit materials
    private Material _jerseyMat;
    private Material _sleeveMat;
    private Material _trouserMat;
    private Texture2D _tealJerseyTex, _redJerseyTex;
    private Texture2D _tealTrouserTex, _redTrouserTex;

    private AudioSource _entranceAudio;
    private float _bodyYaw = 0f;
    private bool _hasCalibratedFromHmd = false;
    private Vector3 _prevHeadWorldPos;
    private float _stridePhase = 0f;
    private float _crouchAmount = 0f;
    private float _stepOutBias = 0f;      // +1 = front-foot Step-Out toward bowler, -1 = back-foot Step-In toward stumps
    private float _lateralShuffle = 0f;   // -1 = left shuffle, +1 = right shuffle
    private VRCricketPlayerRig _playerRig;

    private const float BasePelvisY = 0.92f;
    private const float BaseThighLen = 0.43f;
    private const float BaseShinLen = 0.42f;
    private const float BaseUpperArmLen = 0.28f;
    private const float BaseForearmLen = 0.26f;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        _xrOrigin = GetComponent<XROrigin>();
        if (_xrOrigin == null) _xrOrigin = FindAnyObjectByType<XROrigin>();
        _playerRig = GetComponent<VRCricketPlayerRig>();
        if (_playerRig == null) _playerRig = FindAnyObjectByType<VRCricketPlayerRig>();
        _vrCamera = _xrOrigin != null && _xrOrigin.Camera != null ? _xrOrigin.Camera : Camera.main;

        if (poppingCreaseLine == null)
        {
            GameObject creaseObj = GameObject.Find("PoppingCreaseLine");
            if (creaseObj == null) creaseObj = GameObject.Find("Batting_PoppingCrease");
            if (creaseObj != null) poppingCreaseLine = creaseObj.transform;
        }

        LocateVRControllers();
        ConfigurePlayerHeadLayerCulling();
        BuildArticulatedBatsmanAvatar();
        ApplyKitTheme(kitTheme);

        if (_vrCamera != null)
        {
            _prevHeadWorldPos = _vrCamera.transform.position;
            CalibratePlayerHeight();
        }

        _entranceAudio = gameObject.AddComponent<AudioSource>();
        _entranceAudio.spatialBlend = 0f;
        _entranceAudio.playOnAwake = false;

        StartCoroutine(PitchEntranceSequenceRoutine());
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.kKey.wasPressedThisFrame)
        {
            ToggleKitTheme();
        }
#endif
        // Auto-calibrate once the HMD reports its real standing height (> 0.8m)
        if (!_hasCalibratedFromHmd && _vrCamera != null && _vrCamera.transform.localPosition.y > 0.85f)
        {
            _hasCalibratedFromHmd = true;
            CalibratePlayerHeight();
        }

        UpdateGloveFingerCurl();
    }

    private void LateUpdate()
    {
        if (_vrCamera == null || _avatarRoot == null) return;
        UpdateDynamicBodyCrouchAndStepOutIK();
    }

    /// <summary>
    /// Reads the VR Main Camera's local Y height and scales the entire cricket outfit proportionally
    /// so both 5 ft and 6+ ft players align cleanly at visor level with zero collar clipping.
    /// </summary>
    public void CalibratePlayerHeight()
    {
        if (_vrCamera == null || _avatarRoot == null) return;

        float rawLocalY = _vrCamera.transform.localPosition.y;
        float measuredHeight = (rawLocalY > 0.85f) ? rawLocalY : defaultAvatarEyeHeight;
        calibratedStandingHeight = Mathf.Clamp(measuredHeight, 1.15f, 2.15f);
        currentAvatarScale = calibratedStandingHeight / Mathf.Max(0.5f, defaultAvatarEyeHeight);

        _avatarRoot.localScale = Vector3.one * currentAvatarScale;
    }

    public void ToggleKitTheme()
    {
        kitTheme = (kitTheme == KitTheme.TealWhite) ? KitTheme.RedWhite : KitTheme.TealWhite;
        ApplyKitTheme(kitTheme);
    }

    public void ApplyKitTheme(KitTheme theme)
    {
        kitTheme = theme;
        bool isTeal = (theme == KitTheme.TealWhite);

        if (_jerseyMat != null)
        {
            Texture2D tex = isTeal ? _tealJerseyTex : _redJerseyTex;
            if (_jerseyMat.HasProperty("_BaseMap")) _jerseyMat.SetTexture("_BaseMap", tex);
            _jerseyMat.mainTexture = tex;
        }
        if (_sleeveMat != null)
        {
            Color sleeveCol = isTeal ? new Color(0.22f, 0.78f, 0.74f) : new Color(0.95f, 0.96f, 0.97f);
            if (_sleeveMat.HasProperty("_BaseColor")) _sleeveMat.SetColor("_BaseColor", sleeveCol);
            _sleeveMat.color = sleeveCol;
        }
        if (_trouserMat != null)
        {
            Texture2D tex = isTeal ? _tealTrouserTex : _redTrouserTex;
            if (_trouserMat.HasProperty("_BaseMap")) _trouserMat.SetTexture("_BaseMap", tex);
            _trouserMat.mainTexture = tex;
        }
    }

    private void ConfigurePlayerHeadLayerCulling()
    {
        int headLayer = LayerMask.NameToLayer(playerHeadLayerName);
        if (headLayer == -1) headLayer = 14;

        if (_vrCamera != null)
        {
            _vrCamera.cullingMask &= ~(1 << headLayer);
            // Set near clip plane to 0.15m so any mesh edge within 15cm of the eyes is cleanly clipped away
            _vrCamera.nearClipPlane = Mathf.Max(_vrCamera.nearClipPlane, 0.15f);
        }
    }

    private void LocateVRControllers()
    {
        if (_xrOrigin == null) return;
        foreach (Transform t in _xrOrigin.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name.ToLowerInvariant();
            if (_leftController == null && (n == "left controller" || n == "lefthand controller"))
                _leftController = t;
            else if (_rightController == null && (n == "right controller" || n == "righthand controller"))
                _rightController = t;
        }
    }

    private IEnumerator PitchEntranceSequenceRoutine()
    {
        // If PavilionWalkOutSequence is active, let it own the Dressing Room spawn, walk-out & bat rack!
        if (PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive)
        {
            yield return new WaitForSeconds(0.25f);
            CalibratePlayerHeight();
            yield break;
        }

        if (playCrowdCheerOnEntrance && _entranceAudio != null)
        {
            _entranceAudio.PlayOneShot(CreateEntranceCrowdCheerClip(), 0.55f);
        }

        VRCricketPlayerRig rig = GetComponent<VRCricketPlayerRig>();
        if (enableWalkInEntrance && _xrOrigin != null)
        {
            Vector3 targetCrease = new Vector3(
                rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded ? 0.35f : -0.35f,
                0f,
                rig != null ? rig.battingCreaseZ : 0.90f
            );
            Vector3 startGate = new Vector3(targetCrease.x * 18f, 0f, -6.5f);
            float t = 0f;
            while (t < walkInDuration)
            {
                t += Time.deltaTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / walkInDuration));
                _xrOrigin.transform.position = Vector3.Lerp(startGate, targetCrease, u);
                yield return null;
            }
        }

        if (rig != null) rig.RecenterAtCrease();
        CalibratePlayerHeight();

        if (autoEquipBatOnEntrance && CricketGameManager.Instance != null)
        {
            yield return new WaitForSeconds(0.25f);
            CricketGameManager.Instance.SummonOrEquipBat();
        }
    }

    private void BuildArticulatedBatsmanAvatar()
    {
        Transform existing = transform.Find("VR_Batsman_Avatar");
        if (existing != null) Destroy(existing.gameObject);

        int headLayer = LayerMask.NameToLayer(playerHeadLayerName);
        if (headLayer == -1) headLayer = 14;

        _tealJerseyTex = CreateJerseyTex(256, 256, new Color(0.22f, 0.78f, 0.74f), false);
        _redJerseyTex = CreateJerseyTex(256, 256, new Color(0.95f, 0.26f, 0.18f), true);
        _tealTrouserTex = CreateTrouserTex(256, 256, new Color(0.22f, 0.78f, 0.74f));
        _redTrouserTex = CreateTrouserTex(256, 256, new Color(0.95f, 0.26f, 0.18f));
        Texture2D whitePadRibTex = CreateWhiteRibbedPadTex(256, 256);

        _jerseyMat = CreateLitMat("Batsman_Jersey", Color.white, _tealJerseyTex, 0.16f, 0.0f);
        _sleeveMat = CreateLitMat("Batsman_Sleeve", new Color(0.22f, 0.78f, 0.74f), null, 0.16f, 0.0f);
        _trouserMat = CreateLitMat("Batsman_Trousers", Color.white, _tealTrouserTex, 0.15f, 0.0f);
        Material skinMat = CreateLitMat("Batsman_Skin", new Color(0.76f, 0.56f, 0.43f), null, 0.26f, 0.0f);
        Material helmetBlackMat = CreateLitMat("Batsman_MatteBlackHelmet", new Color(0.11f, 0.11f, 0.12f), null, 0.28f, 0.05f);
        Material grilleMetalMat = CreateLitMat("Batsman_HelmetGrille", new Color(0.32f, 0.34f, 0.38f), null, 0.78f, 0.85f);
        Material whitePadMat = CreateLitMat("Batsman_WhiteRibbedPads", Color.white, whitePadRibTex, 0.34f, 0.0f);
        Material whiteGloveMat = CreateLitMat("Batsman_WhiteGloves", new Color(0.96f, 0.97f, 0.98f), null, 0.34f, 0.0f);
        Material gloveAccentMat = CreateLitMat("Batsman_GloveCuff", new Color(0.18f, 0.20f, 0.24f), null, 0.25f, 0.0f);
        Material shoeWhiteMat = CreateLitMat("Batsman_ShoeWhite", new Color(0.96f, 0.96f, 0.97f), null, 0.30f, 0.0f);
        Material shoeBlackMat = CreateLitMat("Batsman_ShoeBlack", new Color(0.10f, 0.10f, 0.12f), null, 0.22f, 0.0f);

        GameObject rootObj = new GameObject("VR_Batsman_Avatar");
        rootObj.transform.SetParent(transform, false);
        _avatarRoot = rootObj.transform;

        // 1. Slim Lower Torso/Waist (X/Z slimmed by 0.82, top well below eye level so looking down is 100% clear!)
        _pelvis = CreateJoint("Pelvis", _avatarRoot, new Vector3(0f, BasePelvisY, 0f));
        _spine = CreateJoint("Spine", _pelvis, new Vector3(0f, 0.05f, 0f));
        _chest = CreateJoint("Chest", _spine, new Vector3(0f, 0.14f, 0f));

        float slim = torsoSlimScaleXZ;
        CreateMesh("Torso_Jersey", _spine, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (-0.04f, 0.148f * slim, 0.104f * slim, -0.008f),
            ( 0.08f, 0.142f * slim, 0.098f * slim, -0.008f),
            ( 0.20f, 0.158f * slim, 0.108f * slim, -0.010f),
            ( 0.30f, 0.172f * slim, 0.110f * slim, -0.012f)
        }, 24, true, true), _jerseyMat, headLayer);

        // Upper chest & inner collar placed strictly on PlayerHead layer (hidden from VR Main Camera)
        CreateMesh("UpperChest_Collar_HiddenFP", _chest, new Vector3(0f, 0.14f, -0.01f), BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (0.00f, 0.172f * slim, 0.110f * slim, 0f),
            (0.14f, 0.190f * slim, 0.106f * slim, 0f),
            (0.20f, 0.082f,        0.078f,        0f)
        }, 18, false, false), _sleeveMat, headLayer);

        // 2. Matte-Black Helmet + Metallic Grille strictly on PlayerHead Layer
        _headPivot = CreateJoint("Head_Helmet_PlayerHead", _avatarRoot, new Vector3(0f, defaultAvatarEyeHeight, 0f));
        CreateMesh("Helmet_MatteBlack", _headPivot, new Vector3(0f, 0.02f, -0.01f), BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (-0.04f, 0.102f, 0.110f, -0.020f),
            ( 0.02f, 0.112f, 0.120f, -0.008f),
            ( 0.07f, 0.114f, 0.124f,  0.000f),
            ( 0.11f, 0.096f, 0.106f, -0.004f),
            ( 0.14f, 0.055f, 0.062f, -0.006f)
        }, 22, false, true), helmetBlackMat, headLayer);

        CreateMesh("Helmet_Peak", _headPivot, new Vector3(0f, 0.078f, 0.105f),
            BuildEllipsoid(0.105f, 0.012f, 0.055f, 14, 6), helmetBlackMat, headLayer);

        float[] barY = { 0.025f, -0.012f, -0.048f };
        for (int i = 0; i < barY.Length; i++)
        {
            MeshRenderer mr = CreateMesh($"Helmet_Grille_{i}", _headPivot, new Vector3(0f, barY[i], 0.012f),
                BuildCurvedArcTube(0.118f, -64f, 64f, 0.003f, 16), grilleMetalMat, headLayer);
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        // 3. Arms: Upper Shoulders & Short Sleeves strictly on PlayerHead layer (hidden from VR Main Camera),
        //    while Forearms & White Batting Gloves stay visible on Default layer!
        BuildArm(_chest, true, _sleeveMat, skinMat, headLayer, out _leftShoulder, out _leftElbow, out _leftHandSocket);
        BuildArm(_chest, false, _sleeveMat, skinMat, headLayer, out _rightShoulder, out _rightElbow, out _rightHandSocket);

        // 4. White Padded Batting Gloves bound directly to VR Hand Controllers with natural wrist offset
        BuildAnimatedBattingGlove(_leftController != null ? _leftController : _leftHandSocket, true, whiteGloveMat, gloveAccentMat, _leftFingers);
        BuildAnimatedBattingGlove(_rightController != null ? _rightController : _rightHandSocket, false, whiteGloveMat, gloveAccentMat, _rightFingers);

        // 5. Articulated Legs (Hip -> Knee -> Ankle) with White Ribbed Batting Pads & Cricket Spikes
        if (showFirstPersonBodyAndPads)
        {
            BuildArticulatedLeg(_pelvis, true, _trouserMat, whitePadMat, shoeWhiteMat, shoeBlackMat, headLayer, out _leftHip, out _leftKnee, out _leftAnkle);
            BuildArticulatedLeg(_pelvis, false, _trouserMat, whitePadMat, shoeWhiteMat, shoeBlackMat, headLayer, out _rightHip, out _rightKnee, out _rightAnkle);
        }
    }

    private void BuildArm(Transform chest, bool isLeft, Material sleeveMat, Material skinMat, int headHiddenLayer,
        out Transform shoulder, out Transform elbow, out Transform hand)
    {
        float side = isLeft ? -1f : 1f;
        string tag = isLeft ? "L" : "R";

        // Upper shoulder & puffed short sleeve hidden from First-Person VR Camera (PlayerHead layer)
        shoulder = CreateJoint($"Shoulder_{tag}", chest, new Vector3(side * 0.185f, 0.20f, -0.02f));
        CreateMesh($"Sleeve_{tag}", shoulder, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            ( 0.02f, 0.062f, 0.062f, 0f),
            (-0.15f, 0.052f, 0.052f, 0f)
        }, 16, true, true), sleeveMat, headHiddenLayer);
        CreateMesh($"UpperArm_{tag}", shoulder, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (-0.14f, 0.045f, 0.045f, 0f),
            (-BaseUpperArmLen, 0.038f, 0.038f, 0f)
        }, 14, true, true), skinMat, headHiddenLayer);

        // Forearm also hidden on PlayerHead layer so ONLY the two white batting gloves & bat appear in VR first-person!
        elbow = CreateJoint($"Elbow_{tag}", shoulder, new Vector3(0f, -BaseUpperArmLen, 0f));
        CreateMesh($"Forearm_{tag}", elbow, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            ( 0.01f, 0.040f, 0.040f, 0f),
            (-0.12f, 0.038f, 0.037f, 0f),
            (-BaseForearmLen, 0.029f, 0.027f, 0f)
        }, 14, true, true), skinMat, headHiddenLayer);

        hand = CreateJoint($"HandAnchor_{tag}", elbow, new Vector3(0f, -BaseForearmLen, 0f));
    }

    private void BuildAnimatedBattingGlove(Transform anchor, bool isLeft, Material whiteGloveMat, Material cuffMat, List<Transform> fingerList)
    {
        float side = isLeft ? -1f : 1f;
        string tag = isLeft ? "L" : "R";

        Transform gloveRoot = CreateJoint($"VR_BattingGlove_{tag}", anchor, new Vector3(0f, -0.012f, -0.02f));
        gloveRoot.localRotation = Quaternion.Euler(14f, side * -6f, 0f); // Natural cricket grip wrist offset

        CreateMesh($"GloveCuff_{tag}", gloveRoot, new Vector3(0f, 0f, -0.045f), BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (-0.03f, 0.045f, 0.039f, 0f),
            ( 0.03f, 0.047f, 0.041f, 0f)
        }, 14, true, true), cuffMat).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

        CreateMesh($"GloveBack_{tag}", gloveRoot, new Vector3(0f, 0.005f, 0.015f),
            BuildEllipsoid(0.052f, 0.028f, 0.062f, 14, 10), whiteGloveMat);

        float[] fingerX = { -0.033f, -0.011f, 0.011f, 0.033f };
        for (int i = 0; i < fingerX.Length; i++)
        {
            Transform fPivot = CreateJoint($"Finger_{tag}_{i}", gloveRoot, new Vector3(fingerX[i], 0.006f, 0.064f));
            CreateMesh($"FingerPad_{tag}_{i}", fPivot, new Vector3(0f, 0f, 0.032f),
                BuildEllipsoid(0.011f, 0.012f, 0.034f, 10, 8), whiteGloveMat);
            fingerList.Add(fPivot);
        }

        Transform thumbPivot = CreateJoint($"Thumb_{tag}", gloveRoot, new Vector3(-side * 0.048f, -0.006f, 0.032f));
        CreateMesh($"ThumbPad_{tag}", thumbPivot, new Vector3(-side * 0.014f, 0f, 0.022f),
            BuildEllipsoid(0.014f, 0.014f, 0.028f, 10, 8), whiteGloveMat);
        fingerList.Add(thumbPivot);
    }

    private void BuildArticulatedLeg(Transform pelvis, bool isLeft, Material trouserMat, Material whitePadMat,
        Material shoeWhiteMat, Material shoeBlackMat, int headHiddenLayer, out Transform hip, out Transform knee, out Transform ankle)
    {
        float side = isLeft ? -1f : 1f;
        string tag = isLeft ? "L" : "R";

        hip = CreateJoint($"Hip_{tag}", pelvis, new Vector3(side * 0.145f, -0.03f, 0f));
        CreateMesh($"Thigh_{tag}", hip, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            ( 0.02f, 0.088f, 0.088f, 0.000f),
            (-0.18f, 0.082f, 0.082f, 0.004f),
            (-BaseThighLen, 0.068f, 0.068f, 0.000f)
        }, 16, true, true), trouserMat, headHiddenLayer);

        knee = CreateJoint($"Knee_{tag}", hip, new Vector3(0f, -BaseThighLen, 0f));
        CreateMesh($"Shin_{tag}", knee, Vector3.zero, BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            ( 0.01f, 0.064f, 0.064f, 0.000f),
            (-0.20f, 0.056f, 0.056f, -0.004f),
            (-BaseShinLen, 0.046f, 0.046f, 0.000f)
        }, 14, true, true), trouserMat, headHiddenLayer);

        // Invisible LBW Pad Collider ("BatsmanPad" on Pads layer) — MeshRenderer disabled so VR first-person stays 100% clutter-free!
        int padsLayer = LayerMask.NameToLayer("Pads");
        if (padsLayer == -1) padsLayer = 13;
        MeshRenderer padMr = CreateMesh(isLeft ? "LeftLegPad" : "RightLegPad", knee, new Vector3(0f, 0f, 0.046f), BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            ( 0.13f, 0.074f, 0.038f, -0.006f),
            ( 0.05f, 0.090f, 0.048f,  0.008f),
            ( 0.00f, 0.092f, 0.050f,  0.012f),
            (-0.08f, 0.086f, 0.046f,  0.008f),
            (-0.24f, 0.082f, 0.042f,  0.006f),
            (-0.39f, 0.072f, 0.034f,  0.000f)
        }, 20, true, true), whitePadMat, padsLayer);
        padMr.enabled = false;

        padMr.gameObject.tag = "BatsmanPad";
        BoxCollider padCol = padMr.gameObject.AddComponent<BoxCollider>();
        padCol.center = new Vector3(0f, -0.13f, 0.01f);
        padCol.size = new Vector3(0.18f, 0.54f, 0.12f);
        padMr.gameObject.AddComponent<PadImpactDetector>();

        ankle = CreateJoint($"Ankle_{tag}", knee, new Vector3(0f, -BaseShinLen, 0f));
        CreateMesh($"CricketShoe_White_{tag}", ankle, new Vector3(0f, -0.035f, 0.055f),
            BuildEllipsoid(0.058f, 0.038f, 0.132f, 14, 10), shoeWhiteMat, headHiddenLayer);
        CreateMesh($"CricketShoe_BlackSole_{tag}", ankle, new Vector3(0f, -0.060f, 0.055f),
            BuildEllipsoid(0.060f, 0.015f, 0.135f, 14, 6), shoeBlackMat, headHiddenLayer);
    }

    /// <summary>
    /// PART 3 & 4: Real-time Head-to-Body Crouch IK, Torso Yaw with side-on deadzone,
    /// 1:1 Room-Scale Step-Out Footstep Stride, and IsFrontFootOutOfCrease telemetry!
    /// </summary>
    private void UpdateDynamicBodyCrouchAndStepOutIK()
    {
        float dt = Mathf.Max(Time.deltaTime, 0.001f);
        Vector3 headWorldPos = _vrCamera.transform.position;

        // 1. Horizontal room-scale velocity in world space & batsman's local stance space
        Vector3 deltaPos = headWorldPos - _prevHeadWorldPos;
        _prevHeadWorldPos = headWorldPos;
        Vector2 instantWorldVelXZ = new Vector2(deltaPos.x / dt, deltaPos.z / dt);
        horizontalVelocityXZ = Vector2.Lerp(horizontalVelocityXZ, instantWorldVelXZ, dt * 10f);
        float speedXZ = horizontalVelocityXZ.magnitude;

        // 2. Smart Torso Yaw Alignment (with ±35° head-turn deadzone for natural side-on stance)
        Vector3 headFwd = _vrCamera.transform.forward;
        headFwd.y = 0f;
        if (headFwd.sqrMagnitude > 0.001f)
        {
            float headYaw = Mathf.Atan2(headFwd.x, headFwd.z) * Mathf.Rad2Deg;
            float yawDiff = Mathf.DeltaAngle(_bodyYaw, headYaw);
            if (Mathf.Abs(yawDiff) > 35f || speedXZ > 0.25f)
            {
                float targetYaw = (Mathf.Abs(yawDiff) > 35f) ? (headYaw - Mathf.Sign(yawDiff) * 35f) : headYaw;
                _bodyYaw = Mathf.LerpAngle(_bodyYaw, targetYaw, dt * 6.5f);
            }
        }

        // 3. 1:1 Room-Scale XZ Follow (-0.12m neck-to-chest offset) + Strict Ground Lock (Y = pitchSurfaceY)
        Quaternion bodyRot = Quaternion.Euler(0f, _bodyYaw, 0f);
        Vector3 backOffset = bodyRot * new Vector3(0f, 0f, -torsoBackwardOffset * currentAvatarScale);
        _avatarRoot.position = new Vector3(headWorldPos.x + backOffset.x, pitchSurfaceY, headWorldPos.z + backOffset.z);
        _avatarRoot.rotation = bodyRot;

        Vector3 localVel3 = Quaternion.Inverse(bodyRot) * new Vector3(horizontalVelocityXZ.x, 0f, horizontalVelocityXZ.y);
        localStanceVelocityXZ = new Vector2(localVel3.x, localVel3.z);

        // 4. Real-Time Crouch & Spine Lean from live HMD height drop
        float liveHeadY = Mathf.Max(0.55f, _vrCamera.transform.localPosition.y > 0.35f ? _vrCamera.transform.localPosition.y : headWorldPos.y);
        float heightDrop = Mathf.Max(0f, calibratedStandingHeight - liveHeadY);
        float targetCrouch = Mathf.Clamp01(heightDrop / Mathf.Max(0.35f, calibratedStandingHeight * 0.42f));
        _crouchAmount = Mathf.Lerp(_crouchAmount, targetCrouch, dt * 14f);

        float pelvisDropLocal = (heightDrop / Mathf.Max(0.4f, currentAvatarScale));
        float targetPelvisLocalY = Mathf.Clamp(BasePelvisY - pelvisDropLocal, 0.48f, BasePelvisY);

        // 5. Directional Step-Out (Forward), Step-In (Backward) & Lateral Shuffle Footwork IK
        float pitchVelZ = horizontalVelocityXZ.y; // +Z toward bowler (Step-Out), -Z toward stumps (Step-In)
        float targetStepBias = 0f;
        if (pitchVelZ > footworkVelocityThreshold)
            targetStepBias = Mathf.Clamp01(pitchVelZ / 1.1f);      // Step-Out onto front foot
        else if (pitchVelZ < -footworkVelocityThreshold)
            targetStepBias = -Mathf.Clamp01(-pitchVelZ / 1.1f);    // Step-In onto back foot

        _stepOutBias = Mathf.Lerp(_stepOutBias, targetStepBias, dt * 8f);

        float targetLateral = Mathf.Abs(localStanceVelocityXZ.x) > footworkVelocityThreshold
            ? Mathf.Clamp(localStanceVelocityXZ.x / 1.2f, -1f, 1f)
            : 0f;
        _lateralShuffle = Mathf.Lerp(_lateralShuffle, targetLateral, dt * 8f);

        if (speedXZ > footworkVelocityThreshold)
        {
            _stridePhase += speedXZ * dt * 6.5f;
        }
        else
        {
            _stridePhase = Mathf.Lerp(_stridePhase, Mathf.Round(_stridePhase / Mathf.PI) * Mathf.PI, dt * 6f);
        }

        // Keep torso cleanly below VR camera downward clearance (0.28m) and Yaw-only (zero pitch into face when looking down!)
        float maxTorsoY = (liveHeadY - torsoDownwardClearance) / Mathf.Max(0.4f, currentAvatarScale) - 0.36f;
        float clampedPelvisY = Mathf.Min(targetPelvisLocalY, Mathf.Clamp(maxTorsoY, 0.45f, BasePelvisY));
        _pelvis.localPosition = new Vector3(_lateralShuffle * 0.05f, clampedPelvisY, _stepOutBias * 0.08f);

        float spineForwardLean = Mathf.Lerp(0f, 14f, _crouchAmount) + Mathf.Max(0f, _stepOutBias) * 6f;
        _spine.localRotation = Quaternion.Euler(spineForwardLean, 0f, -_lateralShuffle * 5f);
        _chest.localRotation = Quaternion.identity;

        // Stance-aware Front Foot vs Back Foot (RH: Left = Front, Right = Back; LH: Right = Front, Left = Back)
        bool isLeftHanded = _playerRig != null && _playerRig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;
        float strideCycle = Mathf.Clamp01(speedXZ / 1.4f) * Mathf.Sin(_stridePhase) * 24f;
        float baseHipFlex = Mathf.Lerp(2f, -72f, _crouchAmount);
        float baseKneeBend = Mathf.Lerp(4f, 84f, _crouchAmount);
        float stanceSplay = Mathf.Lerp(4f, 14f, _crouchAmount);

        // Front-foot lunge extends front leg forward (-hipFlex) & bends front knee; Back-foot Step-In steps back leg backward (+hipFlex)
        float frontLegHipDelta = -Mathf.Max(0f, _stepOutBias) * 28f + Mathf.Max(0f, -_stepOutBias) * 8f;
        float frontLegKneeDelta = Mathf.Max(0f, _stepOutBias) * 22f;
        float backLegHipDelta = Mathf.Max(0f, _stepOutBias) * 18f + Mathf.Max(0f, -_stepOutBias) * 24f;
        float backLegKneeDelta = Mathf.Max(0f, -_stepOutBias) * 20f;

        float leftHipDelta = isLeftHanded ? backLegHipDelta : frontLegHipDelta;
        float rightHipDelta = isLeftHanded ? frontLegHipDelta : backLegHipDelta;
        float leftKneeDelta = isLeftHanded ? backLegKneeDelta : frontLegKneeDelta;
        float rightKneeDelta = isLeftHanded ? frontLegKneeDelta : backLegKneeDelta;

        float lateralSplayL = -stanceSplay * 0.25f - _lateralShuffle * 14f;
        float lateralSplayR = stanceSplay * 0.25f - _lateralShuffle * 14f;

        if (_leftHip != null && _rightHip != null)
        {
            float lHipX = baseHipFlex + leftHipDelta - strideCycle;
            float rHipX = baseHipFlex + rightHipDelta + strideCycle;
            float lKneeX = Mathf.Clamp(baseKneeBend + leftKneeDelta + Mathf.Max(0f, strideCycle * 0.7f), 0f, 118f);
            float rKneeX = Mathf.Clamp(baseKneeBend + rightKneeDelta + Mathf.Max(0f, -strideCycle * 0.7f), 0f, 118f);

            _leftHip.localRotation = Quaternion.Euler(lHipX, -stanceSplay, lateralSplayL);
            _rightHip.localRotation = Quaternion.Euler(rHipX, stanceSplay, lateralSplayR);
            _leftKnee.localRotation = Quaternion.Euler(lKneeX, 0f, 0f);
            _rightKnee.localRotation = Quaternion.Euler(rKneeX, 0f, 0f);
            // Keep cricket shoes flat and grounded on the pitch surface
            _leftAnkle.localRotation = Quaternion.Euler(-(lHipX + lKneeX), 0f, 0f);
            _rightAnkle.localRotation = Quaternion.Euler(-(rHipX + rKneeX), 0f, 0f);
        }

        // Compare Front Foot Z against PoppingCreaseLine: Step-Out sets isOutOfCrease = true, Step-In resets it to false
        float creaseZ = poppingCreaseLine != null ? poppingCreaseLine.position.z : poppingCreaseZ;
        Transform frontAnkle = isLeftHanded ? _rightAnkle : _leftAnkle;
        float frontFootZ = frontAnkle != null ? frontAnkle.position.z : headWorldPos.z;
        isFrontFootOutOfCrease = frontFootZ > creaseZ + 0.06f;

        // 6. Sync PlayerHead Helmet to live HMD pose
        if (_headPivot != null)
        {
            _headPivot.position = headWorldPos;
            _headPivot.rotation = _vrCamera.transform.rotation;
        }

        // 7. Scale-aware 2-Bone VR Arm IK to Left & Right VR Controllers
        float scaledUpper = BaseUpperArmLen * currentAvatarScale;
        float scaledForearm = BaseForearmLen * currentAvatarScale;
        if (_leftController != null)
            SolveTwoBoneArmIK(_leftShoulder, _leftElbow, _leftController.position, -_avatarRoot.right * 0.6f - _avatarRoot.forward * 0.4f, scaledUpper, scaledForearm);
        if (_rightController != null)
            SolveTwoBoneArmIK(_rightShoulder, _rightElbow, _rightController.position, _avatarRoot.right * 0.6f - _avatarRoot.forward * 0.4f, scaledUpper, scaledForearm);
    }

    private void UpdateGloveFingerCurl()
    {
        ApplyFingerCurl(_leftFingers, ReadHandCurl(XRNode.LeftHand));
        ApplyFingerCurl(_rightFingers, ReadHandCurl(XRNode.RightHand));
    }

    private static float ReadHandCurl(XRNode node)
    {
        UnityEngine.XR.InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        float grip = 0f, trigger = 0f;
        if (dev.isValid)
        {
            dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.grip, out grip);
            dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out trigger);
        }
        return Mathf.Clamp01(Mathf.Max(grip, trigger));
    }

    private static void ApplyFingerCurl(List<Transform> fingers, float curl01)
    {
        float angle = Mathf.Lerp(8f, 68f, curl01);
        for (int i = 0; i < fingers.Count; i++)
        {
            if (fingers[i] != null) fingers[i].localRotation = Quaternion.Euler(angle, 0f, 0f);
        }
    }

    private static void SolveTwoBoneArmIK(Transform shoulder, Transform elbow, Vector3 targetPos, Vector3 poleHint, float upperLen, float forearmLen)
    {
        if (shoulder == null || elbow == null) return;
        Vector3 sPos = shoulder.position;
        Vector3 toTarget = targetPos - sPos;
        float dist = Mathf.Clamp(toTarget.magnitude, 0.05f, upperLen + forearmLen - 0.005f);
        Vector3 dir = toTarget.normalized;

        float cosShoulder = Mathf.Clamp(
            (upperLen * upperLen + dist * dist - forearmLen * forearmLen) / (2f * upperLen * dist),
            -1f, 1f
        );
        float shoulderAngle = Mathf.Acos(cosShoulder);
        Vector3 bendAxis = Vector3.Cross(dir, poleHint.normalized);
        if (bendAxis.sqrMagnitude < 0.0001f) bendAxis = Vector3.right;
        bendAxis.Normalize();

        Vector3 upperDir = Quaternion.AngleAxis(shoulderAngle * Mathf.Rad2Deg, bendAxis) * dir;
        Vector3 elbowPos = sPos + upperDir * upperLen;
        Vector3 lowerDir = (targetPos - elbowPos).normalized;

        shoulder.rotation = Quaternion.FromToRotation(Vector3.down, upperDir);
        elbow.rotation = Quaternion.FromToRotation(Vector3.down, lowerDir);
    }

    // -------------------------------------------------------------------------
    // Procedural Textures & Smooth Lofted Mesh Helpers
    // -------------------------------------------------------------------------

    private static Texture2D CreateJerseyTex(int w, int h, Color accentColor, bool colorBlockedRedStyle)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color crispWhite = new Color(0.95f, 0.96f, 0.97f);
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / h;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float frontU = (u > 0.5f) ? (u - 1.0f) : u;
                float absU = Mathf.Abs(frontU);
                float fold = 0.95f + Mathf.PerlinNoise(u * 10f, v * 12f) * 0.08f;

                Color c = crispWhite;
                if (!colorBlockedRedStyle)
                {
                    if (v > 0.86f || (absU > 0.18f && absU < 0.34f)) c = accentColor;
                }
                else
                {
                    bool upperBlock = v > 0.55f && (frontU > -0.10f && frontU < 0.24f);
                    bool lowerBand = v < 0.20f && absU < 0.26f;
                    if (v > 0.86f || upperBlock || lowerBand) c = accentColor;
                }
                tex.SetPixel(x, y, c * fold);
            }
        }
        tex.Apply(true);
        return tex;
    }

    private static Texture2D CreateTrouserTex(int w, int h, Color stripeColor)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color crispWhite = new Color(0.95f, 0.96f, 0.97f);
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / h;
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float fold = 0.95f + Mathf.PerlinNoise(u * 8f, v * 12f) * 0.08f;
                bool isStripe = (u > 0.16f && u < 0.34f) || (u > 0.66f && u < 0.84f);
                tex.SetPixel(x, y, (isStripe ? stripeColor : crispWhite) * fold);
            }
        }
        tex.Apply(true);
        return tex;
    }

    private static Texture2D CreateWhiteRibbedPadTex(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color padWhite = new Color(0.96f, 0.97f, 0.98f);
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / h;
            bool kneeRoll = (v > 0.62f && v < 0.64f) || (v > 0.74f && v < 0.76f) || (v > 0.86f && v < 0.88f);
            for (int x = 0; x < w; x++)
            {
                float u = (float)x / w;
                float rib = (v < 0.62f) ? (0.88f + 0.14f * Mathf.Abs(Mathf.Sin(u * Mathf.PI * 14f))) : 1.0f;
                tex.SetPixel(x, y, padWhite * (kneeRoll ? 0.76f : rib));
            }
        }
        tex.Apply(true);
        return tex;
    }

    private static AudioClip CreateEntranceCrowdCheerClip()
    {
        int sampleRate = 44100;
        int samples = Mathf.RoundToInt(sampleRate * 2.2f);
        float[] data = new float[samples];
        float lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 2.2f)) * 0.65f;
            lp = Mathf.Lerp(lp, Random.value * 2f - 1f, 0.15f);
            data[i] = Mathf.Clamp(lp * env, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Entrance_StadiumCheer", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static Mesh BuildLoftedTube((float y, float rx, float rz, float zOff)[] rings, int radialSegs, bool capBottom, bool capTop)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        int ringStride = radialSegs + 1;

        for (int r = 0; r < rings.Length; r++)
        {
            float v = (float)r / Mathf.Max(1, rings.Length - 1);
            var ring = rings[r];
            for (int s = 0; s <= radialSegs; s++)
            {
                float u = (float)s / radialSegs;
                float ang = u * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Sin(ang) * ring.rx, ring.y, ring.zOff + Mathf.Cos(ang) * ring.rz));
                uvs.Add(new Vector2(u, v));
            }
        }

        for (int r = 0; r < rings.Length - 1; r++)
        {
            for (int s = 0; s < radialSegs; s++)
            {
                int a = r * ringStride + s, b = (r + 1) * ringStride + s, c = b + 1, d = a + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(a); tris.Add(c); tris.Add(d);
            }
        }

        if (capBottom)
        {
            int cIdx = verts.Count;
            verts.Add(new Vector3(0f, rings[0].y, rings[0].zOff));
            uvs.Add(new Vector2(0.5f, 0f));
            for (int s = 0; s < radialSegs; s++) { tris.Add(cIdx); tris.Add(s + 1); tris.Add(s); }
        }
        if (capTop)
        {
            int last = (rings.Length - 1) * ringStride;
            int cIdx = verts.Count;
            verts.Add(new Vector3(0f, rings[rings.Length - 1].y, rings[rings.Length - 1].zOff));
            uvs.Add(new Vector2(0.5f, 1f));
            for (int s = 0; s < radialSegs; s++) { tris.Add(cIdx); tris.Add(last + s); tris.Add(last + s + 1); }
        }

        Mesh m = new Mesh();
        m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildEllipsoid(float rx, float ry, float rz, int lonSegs, int latSegs)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int lat = 0; lat <= latSegs; lat++)
        {
            float phi = ((float)lat / latSegs) * Mathf.PI;
            for (int lon = 0; lon <= lonSegs; lon++)
            {
                float theta = ((float)lon / lonSegs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Sin(theta) * Mathf.Sin(phi) * rx, Mathf.Cos(phi) * ry, Mathf.Cos(theta) * Mathf.Sin(phi) * rz));
                uvs.Add(new Vector2((float)lon / lonSegs, (float)lat / latSegs));
            }
        }
        int stride = lonSegs + 1;
        for (int lat = 0; lat < latSegs; lat++)
        {
            for (int lon = 0; lon < lonSegs; lon++)
            {
                int a = lat * stride + lon, b = (lat + 1) * stride + lon, c = b + 1, d = a + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(a); tris.Add(c); tris.Add(d);
            }
        }
        Mesh m = new Mesh();
        m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    private static Mesh BuildCurvedArcTube(float arcRadius, float startDeg, float endDeg, float tubeRadius, int segs)
    {
        int sides = 8;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= segs; i++)
        {
            float ang = Mathf.Lerp(startDeg, endDeg, (float)i / segs) * Mathf.Deg2Rad;
            Vector3 center = new Vector3(Mathf.Sin(ang) * arcRadius, 0f, Mathf.Cos(ang) * arcRadius);
            Vector3 outward = center.normalized;
            for (int s = 0; s <= sides; s++)
            {
                float phi = ((float)s / sides) * Mathf.PI * 2f;
                verts.Add(center + outward * (Mathf.Cos(phi) * tubeRadius) + Vector3.up * (Mathf.Sin(phi) * tubeRadius));
            }
        }
        int stride = sides + 1;
        for (int i = 0; i < segs; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                int a = i * stride + s, b = (i + 1) * stride + s, c = b + 1, d = a + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(a); tris.Add(c); tris.Add(d);
            }
        }
        Mesh m = new Mesh();
        m.SetVertices(verts); m.SetTriangles(tris, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        return m;
    }

    private static Transform CreateJoint(string name, Transform parent, Vector3 localPos)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        return obj.transform;
    }

    private static MeshRenderer CreateMesh(string name, Transform parent, Vector3 localPos, Mesh mesh, Material mat, int layer = 0)
    {
        GameObject obj = new GameObject(name);
        obj.layer = layer;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = obj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        return mr;
    }

    private static Material CreateLitMat(string name, Color color, Texture2D tex, float smoothness, float metallic)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        Material mat = new Material(shader);
        mat.name = name;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        mat.color = color;
        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
        }
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        return mat;
    }
}
