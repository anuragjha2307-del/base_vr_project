using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Manages the VR Player's authentic Pavilion Spawn & Walk-Out to Batting Crease sequence:
/// 1. Spawns XR Origin inside the Square-of-the-Wicket Pavilion Walk-Out Tunnel facing the pitch,
///    plays subtle tunnel echo ambience, and shows a floating "WALK TO CREASE" + "SKIP / TELEPORT" prompt.
/// 2. Smoothly moves the VR rig at a steady, VR-safe 3.5 m/s (zero head-bob) across the boundary rope
///    to the Striker's Batting Crease, ramping up CrowdAudioManager.PlayWalkOutCheer() & dugout claps.
/// 3. On arrival (or instant Skip/Teleport [X]), aligns RH/LH batting stance facing the Bowler's End,
///    activates Room-Scale Crease Mode, and notifies the Bowler & Wicket Keeper for the first ball.
/// </summary>
public class PavilionWalkOutSequence : MonoBehaviour
{
    public static PavilionWalkOutSequence Instance { get; private set; }

    [Header("Walk-Out Settings")]
    public bool enableWalkOutOnStart = true;
    [Tooltip("Comfortable VR walk-out speed in m/s with zero head-bobbing.")]
    public float walkOutSpeedMs = 3.5f;
    [Tooltip("Waypoint_0: Back half of the enclosed Dressing Room (~6m behind the open double glass doors) facing straight out to the pitch.")]
    public Vector3 pavilionSpawnPoint = new Vector3(-70.8f, 0f, 10.06f);
    [Tooltip("Waypoint_1: Just outside the Pavilion Exit Door & White Gate at the boundary rope.")]
    public Vector3 tunnelExitGatePoint = new Vector3(-59.5f, 0f, 10.06f);
    public float boundaryRopeX = -58.0f;

    public bool IsWalkOutActive { get; private set; }
    public bool HasExitedPavilion { get; private set; }

    private XROrigin _xrOrigin;
    private VRCricketPlayerRig _playerRig;
    private TwoHandedVRBat _vrBat;
    private GameObject _gatePromptCanvas;
    private GameObject _skipHudCanvas;
    private GameObject _exitTriggerObj;
    private AudioSource _tunnelAmbienceSource;
    private bool _isWalking;
    private bool _crossedBoundaryRope;
    private bool _doorsOpened;
    private bool _alignedOnFirstHmdPose;
    private Coroutine _walkRoutine;
    private Font _uiFont;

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
        if (enableWalkOutOnStart)
        {
            IsWalkOutActive = true;
        }
    }

    private void Start()
    {
        if (!enableWalkOutOnStart)
        {
            IsWalkOutActive = false;
            return;
        }

        _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_uiFont == null) _uiFont = Font.CreateDynamicFontFromOSFont("Arial", 24);

        _xrOrigin = FindAnyObjectByType<XROrigin>();
        _playerRig = FindAnyObjectByType<VRCricketPlayerRig>();
        _vrBat = FindAnyObjectByType<TwoHandedVRBat>();

        if (_xrOrigin == null)
        {
            IsWalkOutActive = false;
            return;
        }

        // Immediately lock player inside the Pavilion Dressing Room on Start (zero frame-0 outfield flash!)
        PlacePlayerInPavilionTunnel();
        ParkBatOnDressingRoomRack();
        StartCoroutine(InitializePavilionSpawnRoutine());
    }

    private void OnDestroy()
    {
        if (_gatePromptCanvas != null) Destroy(_gatePromptCanvas);
        if (_skipHudCanvas != null) Destroy(_skipHudCanvas);
        if (_exitTriggerObj != null) Destroy(_exitTriggerObj);
        if (Instance == this) Instance = null;
    }

    private IEnumerator InitializePavilionSpawnRoutine()
    {
        // Wait 2 frames so OpenXR / XR Interaction Simulator initializes camera pose, then force-align Camera forward -> Pitch
        yield return null;
        yield return null;

        PlacePlayerInPavilionTunnel();
        ParkBatOnDressingRoomRack();
        CreatePavilionExitTrigger();
        StartTunnelEchoAmbience();
        BuildGatePromptUI();
        BuildSkipTeleportUI();
    }

    private void CreatePavilionExitTrigger()
    {
        if (_exitTriggerObj != null) return;
        _exitTriggerObj = new GameObject("PavilionExitTrigger");
        // Positioned directly across the Pavilion Double Glass Exit Doors (4m wide x 3m high x 1.5m deep)
        _exitTriggerObj.transform.position = pavilionSpawnPoint + new Vector3(6.2f, 1.5f, 0f);

        BoxCollider box = _exitTriggerObj.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(1.5f, 3.0f, 4.0f);

        var forwarder = _exitTriggerObj.AddComponent<PavilionExitTriggerForwarder>();
        forwarder.owner = this;
    }

    public void NotifyPavilionDoorwayCrossed()
    {
        if (HasExitedPavilion) return;
        HasExitedPavilion = true;

        if (_vrBat == null) _vrBat = FindAnyObjectByType<TwoHandedVRBat>();
        if (_vrBat != null && !_vrBat.IsHeld)
        {
            _vrBat.EquipInDominantHand(true);
        }
    }

    private void PlacePlayerInPavilionTunnel()
    {
        if (_xrOrigin == null) return;

        // Waypoint_0: Center of blue carpet runner (~6m behind open double glass doors), facing straight toward pitchCenter
        Vector3 pitchCenter = new Vector3(0f, 0f, 10.06f);
        Vector3 outwardDir = pitchCenter - pavilionSpawnPoint;
        outwardDir.y = 0f;
        Vector3 forwardDir = outwardDir.sqrMagnitude > 0.001f ? outwardDir.normalized : Vector3.right;

        // MatchOriginUpCameraForward rotates XR Origin so the ACTUAL VR Camera looks straight through the open doors!
        _xrOrigin.MatchOriginUpCameraForward(Vector3.up, forwardDir);

        float eyeHeight = _xrOrigin.Camera != null && _xrOrigin.CameraInOriginSpaceHeight > 0.4f
            ? _xrOrigin.CameraInOriginSpaceHeight
            : 1.65f;
        _xrOrigin.MoveCameraToWorldLocation(new Vector3(pavilionSpawnPoint.x, eyeHeight, pavilionSpawnPoint.z));
    }

    private void ParkBatOnDressingRoomRack()
    {
        if (_vrBat == null) _vrBat = FindAnyObjectByType<TwoHandedVRBat>();
        if (_vrBat == null || _vrBat.IsHeld || HasExitedPavilion) return;

        // Keep bat cleanly parked on the Dressing Room Bat Rack with colliders/physics off until exit
        Transform rack = GameObject.Find("PavilionRoom_BatRack")?.transform;
        Vector3 rackPos = rack != null
            ? rack.position + new Vector3(0.15f, 0.25f, 0f)
            : pavilionSpawnPoint + new Vector3(5.6f, 0.72f, -3.15f);

        _vrBat.ParkBatInPavilionRack(rackPos, Quaternion.Euler(-6f, 90f, 0f));
    }

    private void Update()
    {
        if (!IsWalkOutActive) return;

        // Re-align once when the HMD reports its first non-zero tracking pose so player never faces the side locker wall
        if (!_alignedOnFirstHmdPose && !_isWalking && _xrOrigin != null && _xrOrigin.Camera != null &&
            (_xrOrigin.Camera.transform.localPosition.sqrMagnitude > 0.001f ||
             Quaternion.Angle(Quaternion.identity, _xrOrigin.Camera.transform.localRotation) > 1.0f))
        {
            _alignedOnFirstHmdPose = true;
            PlacePlayerInPavilionTunnel();
        }

        bool walkKey = false;
        bool skipKey = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            if (Keyboard.current.enterKey.wasPressedThisFrame) walkKey = true;
            if (Keyboard.current.xKey.wasPressedThisFrame) skipKey = true;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(KeyCode.Return)) walkKey = true;
        if (Input.GetKeyDown(KeyCode.X)) skipKey = true;
#endif

        if (skipKey)
        {
            SkipTeleportToCrease();
            return;
        }

        // Auto-equip bat the exact moment the player crosses the Pavilion Double Glass Exit Doors
        if (!HasExitedPavilion && _xrOrigin != null && _xrOrigin.Camera != null &&
            _xrOrigin.Camera.transform.position.x >= (pavilionSpawnPoint.x + 5.6f))
        {
            NotifyPavilionDoorwayCrossed();
        }

        if (!_isWalking)
        {
            // Trigger walk-out if player physically steps forward out of the pavilion gate OR presses Enter
            bool steppedOutOfGate = _xrOrigin != null && _xrOrigin.Camera != null &&
                                    _xrOrigin.Camera.transform.position.x > (pavilionSpawnPoint.x + 2.2f);
            if (walkKey || steppedOutOfGate)
            {
                StartWalkOutToCrease();
            }
        }
    }

    /// <summary>
    /// Called by WalkInPlaceLocomotion when the VR player marches/jogs in place during WalkOut mode.
    /// Advances XR Origin smoothly along the guided 3-point forward path (Dressing Room -> Gate -> Crease).
    /// </summary>
    public void AdvanceWalkOutByStep(float stepMeters)
    {
        if (!IsWalkOutActive || _xrOrigin == null || _isWalking || stepMeters <= 0.0001f) return;

        if (_gatePromptCanvas != null && _gatePromptCanvas.activeSelf)
        {
            _gatePromptCanvas.SetActive(false);
        }

        if (!_doorsOpened)
        {
            _doorsOpened = true;
            StartCoroutine(SwingOpenPavilionExitDoorsRoutine());
        }

        Vector3 pos = _xrOrigin.transform.position;
        pos.y = 0f;
        Vector3 creaseTarget = GetCreaseTargetPosition();
        Vector3 activeWaypoint = pos.x < tunnelExitGatePoint.x - 0.5f ? tunnelExitGatePoint : creaseTarget;

        Vector3 nextPos = Vector3.MoveTowards(pos, activeWaypoint, stepMeters);
        nextPos.y = 0f;
        _xrOrigin.transform.position = nextPos;

        Vector3 moveDir = activeWaypoint - pos;
        moveDir.y = 0f;
        if (moveDir.sqrMagnitude > 0.001f)
        {
            Quaternion targetYaw = Quaternion.LookRotation(moveDir.normalized, Vector3.up);
            _xrOrigin.transform.rotation = Quaternion.Slerp(_xrOrigin.transform.rotation, targetYaw, Time.deltaTime * 2.5f);
        }

        if (!_crossedBoundaryRope && nextPos.x >= boundaryRopeX)
        {
            _crossedBoundaryRope = true;
            StopTunnelEchoAmbience();
            if (CrowdAudioManager.Instance != null)
            {
                CrowdAudioManager.Instance.PlayWalkOutCheer();
            }
            AnimateDugoutTeammatesClapping();
        }

        if (Vector3.Distance(nextPos, creaseTarget) <= 0.65f)
        {
            OnReachCrease();
        }
    }

    public void StartWalkOutToCrease()
    {
        if (!IsWalkOutActive || _isWalking) return;
        _isWalking = true;
        if (_gatePromptCanvas != null) _gatePromptCanvas.SetActive(false);

        // Doors are already swung open (~72 deg) in StadiumBuilder for an uninterrupted pitch view;
        // swing them fully open (90 deg) smoothly as the player walks out.
        if (!_doorsOpened)
        {
            _doorsOpened = true;
            StartCoroutine(SwingOpenPavilionExitDoorsRoutine());
        }

        if (_walkRoutine != null) StopCoroutine(_walkRoutine);
        _walkRoutine = StartCoroutine(WalkOutToCreaseRoutine());
    }

    private IEnumerator SwingOpenPavilionExitDoorsRoutine()
    {
        GameObject leftDoor = GameObject.Find("Pavilion_ExitDoor_Left");
        GameObject rightDoor = GameObject.Find("Pavilion_ExitDoor_Right");
        if (leftDoor == null || rightDoor == null) yield break;

        Quaternion lStart = leftDoor.transform.localRotation;
        Quaternion rStart = rightDoor.transform.localRotation;
        Quaternion lOpen = Quaternion.Euler(0f, 92f, 0f);
        Quaternion rOpen = Quaternion.Euler(0f, -92f, 0f);

        float elapsed = 0f;
        const float dur = 0.65f;
        while (elapsed < dur)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / dur));
            leftDoor.transform.localRotation = Quaternion.Slerp(lStart, lOpen, t);
            rightDoor.transform.localRotation = Quaternion.Slerp(rStart, rOpen, t);
            yield return null;
        }
    }

    public void SkipTeleportToCrease()
    {
        if (!IsWalkOutActive) return;
        if (_walkRoutine != null)
        {
            StopCoroutine(_walkRoutine);
            _walkRoutine = null;
        }
        OnReachCrease();
    }

    private IEnumerator WalkOutToCreaseRoutine()
    {
        if (_xrOrigin == null)
        {
            OnReachCrease();
            yield break;
        }

        Vector3 creaseTarget = GetCreaseTargetPosition();
        // Strictly forward-only 3-Point Path (ZERO 180-deg spin!):
        // Waypoint_0 (Dressing Room) -> Waypoint_1 (Tunnel Exit Gate) -> Waypoint_2 (Striker Crease)
        Vector3 startPos = _xrOrigin.transform.position;
        startPos.y = 0f;

        if (startPos.x < tunnelExitGatePoint.x - 0.5f)
        {
            yield return MoveRigSmoothly(startPos, tunnelExitGatePoint);
            yield return MoveRigSmoothly(tunnelExitGatePoint, creaseTarget);
        }
        else
        {
            yield return MoveRigSmoothly(startPos, creaseTarget);
        }

        OnReachCrease();
    }

    private IEnumerator MoveRigSmoothly(Vector3 fromPos, Vector3 toPos)
    {
        float dist = Vector3.Distance(fromPos, toPos);
        if (dist < 0.05f) yield break;

        float duration = dist / Mathf.Max(1.5f, walkOutSpeedMs);
        float elapsed = 0f;

        Vector3 travelDir = (toPos - fromPos).normalized;
        Quaternion targetYaw = travelDir.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(new Vector3(travelDir.x, 0f, travelDir.z), Vector3.up)
            : _xrOrigin.transform.rotation;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // Ground-locked constant-comfort motion (Y = 0, zero head-bobbing for VR comfort)
            Vector3 pos = Vector3.Lerp(fromPos, toPos, t);
            pos.y = 0f;
            _xrOrigin.transform.position = pos;
            _xrOrigin.transform.rotation = Quaternion.Slerp(_xrOrigin.transform.rotation, targetYaw, Time.deltaTime * 2.2f);

            // Trigger welcome crowd roar & dugout clapping when crossing the white boundary rope
            if (!_crossedBoundaryRope && pos.x >= boundaryRopeX)
            {
                _crossedBoundaryRope = true;
                StopTunnelEchoAmbience();
                if (CrowdAudioManager.Instance != null)
                {
                    CrowdAudioManager.Instance.PlayWalkOutCheer();
                }
                AnimateDugoutTeammatesClapping();
            }

            yield return null;
        }
    }

    private void OnReachCrease()
    {
        _isWalking = false;
        IsWalkOutActive = false;

        StopTunnelEchoAmbience();
        if (_gatePromptCanvas != null) _gatePromptCanvas.SetActive(false);
        if (_skipHudCanvas != null) _skipHudCanvas.SetActive(false);

        // Align VR rig cleanly to RH/LH batting stance facing the Bowler's End & enable Room-Scale Crease Mode
        if (_playerRig == null) _playerRig = FindAnyObjectByType<VRCricketPlayerRig>();
        if (_playerRig != null)
        {
            _playerRig.RecenterAtCrease();
        }

        // Auto-equip bat in dominant VR hand on arrival/skip if doorway trigger wasn't crossed yet
        if (!HasExitedPavilion)
        {
            NotifyPavilionDoorwayCrossed();
        }
        else if (_vrBat != null && !_vrBat.IsHeld)
        {
            _vrBat.EquipInDominantHand(true);
        }

        // Notify Bowler & Wicket Keeper that batsman is ready at the crease
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.lastOutcomeBanner = "BATSMAN AT CREASE - PLAY!";
        }

        BowlerController bowler = FindAnyObjectByType<BowlerController>();
        if (bowler != null && !bowler.IsBowling)
        {
            bowler.Invoke(nameof(BowlerController.StartDelivery), 1.8f);
        }
    }

    private Vector3 GetCreaseTargetPosition()
    {
        if (_playerRig != null)
        {
            float guardX = _playerRig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded
                ? _playerRig.leftHandedGuardX
                : _playerRig.rightHandedGuardX;
            return new Vector3(guardX, 0f, _playerRig.battingCreaseZ);
        }
        return new Vector3(-0.35f, 0f, 0.90f);
    }

    private void AnimateDugoutTeammatesClapping()
    {
        GameObject pav = GameObject.Find("SquareOfWicket_3Story_Pavilion");
        if (pav == null) return;

        Transform[] children = pav.GetComponentsInChildren<Transform>(true);
        foreach (Transform t in children)
        {
            if (t.name.StartsWith("Dugout_Teammate_"))
            {
                Transform lArm = t.Find("LeftArm");
                Transform rArm = t.Find("RightArm");
                if (lArm != null) lArm.localPosition = new Vector3(-0.22f, 0.85f, 0.14f);
                if (rArm != null) rArm.localPosition = new Vector3(0.22f, 0.85f, 0.14f);
            }
        }
    }

    private void StartTunnelEchoAmbience()
    {
        _tunnelAmbienceSource = gameObject.AddComponent<AudioSource>();
        _tunnelAmbienceSource.spatialBlend = 0f;
        _tunnelAmbienceSource.loop = true;
        _tunnelAmbienceSource.volume = 0.22f;
        _tunnelAmbienceSource.clip = CreateTunnelEchoAmbienceClip();
        _tunnelAmbienceSource.Play();
    }

    private void StopTunnelEchoAmbience()
    {
        if (_tunnelAmbienceSource != null && _tunnelAmbienceSource.isPlaying)
        {
            _tunnelAmbienceSource.Stop();
        }
    }

    private void BuildGatePromptUI()
    {
        _gatePromptCanvas = new GameObject("Pavilion_WalkToCrease_Prompt");
        // Mounted cleanly above the doorway transom (Y = 3.15m) so the view through the open glass doors to the pitch is 100% unobstructed!
        _gatePromptCanvas.transform.position = pavilionSpawnPoint + new Vector3(5.35f, 3.05f, 0f);
        _gatePromptCanvas.transform.rotation = Quaternion.Euler(0f, 90f, 0f);

        Canvas canvas = _gatePromptCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        _gatePromptCanvas.AddComponent<TrackedDeviceGraphicRaycaster>();

        RectTransform rt = _gatePromptCanvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(680f, 290f);
        rt.localScale = new Vector3(0.0036f, 0.0036f, 0.0036f);

        GameObject bg = new GameObject("BG");
        bg.transform.SetParent(_gatePromptCanvas.transform, false);
        Image bgImg = bg.AddComponent<Image>();
        bgImg.color = new Color(0.05f, 0.09f, 0.16f, 0.92f);
        RectTransform bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        CreateText(_gatePromptCanvas.transform, "Title", new Vector2(0f, 92f), new Vector2(620f, 54f), 36, FontStyle.Bold, new Color(0.35f, 0.92f, 1f), "PLAYERS' PAVILION");
        CreateText(_gatePromptCanvas.transform, "Subtitle", new Vector2(0f, 40f), new Vector2(620f, 40f), 22, FontStyle.Normal, Color.white, "Step forward out the gate or click below to walk to the crease");

        CreateButton(_gatePromptCanvas.transform, "WalkBtn", new Vector2(-155f, -55f), new Vector2(280f, 76f), new Color(0.14f, 0.58f, 0.28f), "WALK TO CREASE [ENTER]", StartWalkOutToCrease);
        CreateButton(_gatePromptCanvas.transform, "SkipBtn", new Vector2(155f, -55f), new Vector2(280f, 76f), new Color(0.22f, 0.42f, 0.68f), "TELEPORT TO CREASE [X]", SkipTeleportToCrease);
    }

    private void BuildSkipTeleportUI()
    {
        // Subtle wrist / lower-corner Skip button visible during the walk-out
        _skipHudCanvas = new GameObject("WalkOut_SkipTeleport_HUD");
        if (_xrOrigin != null && _xrOrigin.Camera != null)
        {
            _skipHudCanvas.transform.SetParent(_xrOrigin.Camera.transform, false);
            _skipHudCanvas.transform.localPosition = new Vector3(0.36f, -0.28f, 1.05f);
            _skipHudCanvas.transform.localRotation = Quaternion.Euler(0f, 12f, 0f);
        }

        Canvas canvas = _skipHudCanvas.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        _skipHudCanvas.AddComponent<TrackedDeviceGraphicRaycaster>();

        RectTransform rt = _skipHudCanvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(340f, 72f);
        rt.localScale = new Vector3(0.0012f, 0.0012f, 0.0012f);

        CreateButton(_skipHudCanvas.transform, "SkipTeleportBtn", Vector2.zero, new Vector2(330f, 66f), new Color(0.16f, 0.34f, 0.58f, 0.90f), "SKIP / TELEPORT [X]", SkipTeleportToCrease);
    }

    private Text CreateText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, string content)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        Text t = obj.AddComponent<Text>();
        t.font = _uiFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = col;
        t.alignment = TextAnchor.MiddleCenter;
        t.text = content;
        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return t;
    }

    private void CreateButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgCol, string label, UnityEngine.Events.UnityAction onClick)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        Image img = obj.AddComponent<Image>();
        img.color = bgCol;
        Button btn = obj.AddComponent<Button>();
        btn.onClick.AddListener(onClick);
        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        CreateText(obj.transform, "Label", Vector2.zero, size, 20, FontStyle.Bold, Color.white, label);
    }

    private static AudioClip CreateTunnelEchoAmbienceClip()
    {
        const int sr = 22050;
        const float dur = 4.0f;
        int len = Mathf.RoundToInt(sr * dur);
        float[] data = new float[len];
        System.Random rng = new System.Random(4242);
        float lp1 = 0f, lp2 = 0f;

        for (int i = 0; i < len; i++)
        {
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp1 = Mathf.Lerp(lp1, white, 0.04f);
            lp2 = Mathf.Lerp(lp2, lp1, 0.06f);
            data[i] = lp2 * 0.45f;
        }

        AudioClip clip = AudioClip.Create("PavilionTunnelAmbience", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }
}

public class PavilionExitTriggerForwarder : MonoBehaviour
{
    public PavilionWalkOutSequence owner;

    private void OnTriggerEnter(Collider other)
    {
        CheckAndNotify(other);
    }

    private void OnTriggerExit(Collider other)
    {
        CheckAndNotify(other);
    }

    private void CheckAndNotify(Collider other)
    {
        if (owner == null || owner.HasExitedPavilion) return;
        if (other.GetComponentInParent<XROrigin>() != null || other.CompareTag("MainCamera"))
        {
            owner.NotifyPavilionDoorwayCrossed();
        }
    }
}
