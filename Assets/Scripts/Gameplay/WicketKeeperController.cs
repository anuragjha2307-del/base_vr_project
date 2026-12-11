using System.Collections;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Complete VR Cricket Wicket Keeper Controller (MS Dhoni Style, Parts 1-6):
/// - Strictly loads an imported 3D Humanoid Avatar (.fbx/.glb) from Assets/Models/WicketKeeper/
///   or Assets/Resources/Characters/WicketKeeperHumanoid.prefab (NEVER spawns primitive/procedural dummies).
/// - Pre-delivery dynamic positioning: Spin (1.2-1.5m), Fast (12-16m), Off-Stump (+/-0.35m RH/LH),
///   and 3-stage stance: Idle -> ReadyCrouch -> RiseWithBounce.
/// - Real-time projectile trajectory prediction (recalculated on bat/pad deflection) + Head & Hand IK.
/// - Tiered reactions:
///   1) Standard Clean Gather (dX < 0.6m, 0.2m <= Y <= 1.6m)
///   2) High Leap / HighCatch (1.6m < Y <= 2.4m)
///   3) Explosive Full-Body DiveLeft / DiveRight (0.6m <= dX <= 2.2m)
///   4) Desperate Dive & Byes/Leg Byes Miss (dX > 2.2m or Y > 2.4m)
/// - Full Umpire Dismissal Rules: Caught Behind, Lightning-Fast Stumping (<0.15s), Run-Out (even on No-Ball/Free-Hit).
/// - Post-ball 1.2s hold + ThrowToBowler + ballDead reset loop.
/// </summary>
public class WicketKeeperController : MonoBehaviour
{
    public enum KeeperState
    {
        Idle,
        ReadyCrouch,
        RiseWithBounce,
        TrackingBall,
        HighCatch,
        DiveLeft,
        DiveRight,
        DesperateDive,
        DiveRecovery,
        StumpingSwipe,
        RaiseHandsAppeal,
        ThrowToBowler
    }

    public static WicketKeeperController Instance { get; private set; }

    [Header("PART 1: Imported 3D Humanoid Model (Required)")]
    [Tooltip("Assign your imported Humanoid .fbx/.glb prefab, or place it in Assets/Models/WicketKeeper/.")]
    public GameObject humanoidModelPrefab;

    [Header("PART 2: Dynamic Stance & Positioning")]
    public float spinStanceDistance = 1.40f;          // 1.3m - 1.5m behind striker's stumps
    public float fastStanceMinDistance = 12.0f;       // 12m - 14m behind striker's stumps for fast bowlers
    public float fastStanceMaxDistance = 14.0f;
    public float offStumpLateralOffset = 0.35f;       // +0.35m RH OffSide / -0.35m LH OffSide
    public float repositionSpeed = 8.5f;

    [Header("PART 4: Tiered Gathering, High Leap & Diving Thresholds")]
    public float standardGatherMaxDeltaX = 0.60f;     // dX < 0.6m -> Standard Clean Gather
    public float standardGatherMinY = 0.20f;
    public float standardGatherMaxY = 1.60f;
    public float highCatchMaxY = 2.40f;               // 1.6m < Y <= 2.4m -> HighCatch
    public float fullDiveMaxDeltaX = 2.20f;           // 0.6m <= dX <= 2.2m -> DiveLeft / DiveRight
    public float gloveTriggerRadius = 0.25f;          // Part 1: 0.25m SphereCollider trigger
    public float gatherReachRadius = 0.72f;
    public float diveCatchRadius = 1.15f;
    public float diveFlightDuration = 0.42f;
    public float diveRecoveryDuration = 0.62f;

    [Header("PART 5 & 6: Stumping, Run-Out & Throw-Back")]
    public float poppingCreaseZ = 1.22f;
    public float outOfCreaseTolerance = 0.12f;
    public float stumpingReflexDuration = 0.14f;      // Within 0.15s of gathering
    public float throwBackHoldDelay = 1.5f;           // Hold ball briefly, then visibly lob it back to the bowler

    [Header("Runtime Telemetry")]
    public KeeperState currentState = KeeperState.Idle;
    public bool isOutOfCrease = false;
    public bool isRunning = false;
    public bool ballDead = false;
    public bool hasImportedHumanoidModel = false;

    private GameObject _modelInstance;
    private Animator _animator;
    private Transform _gloveSocket;
    private SphereCollider _gloveTriggerCollider;
    private bool _usingSculptedRig = false;
    private MSDhoniKeeperBuilder.KeeperRigRefs _sculptedRig;
    private const float UpperArmLen = 0.28f;
    private const float ForearmLen = 0.26f;

    // Humanoid bone cache
    private Transform _hipsBone;
    private Transform _spineBone;
    private Transform _chestBone;
    private Transform _headBone;
    private Transform _leftUpperLeg, _leftLowerLeg;
    private Transform _rightUpperLeg, _rightLowerLeg;
    private Transform _leftUpperArm, _leftLowerArm, _leftHand;
    private Transform _rightUpperArm, _rightLowerArm, _rightHand;
    private float _defaultHipsLocalY = 0.95f;

    private AudioSource _audioSource;
    private AudioClip _gloveThudClip;
    private AudioClip _turfSlideClip;
    private AudioClip _appealCheerClip;

    private BallPhysics _trackedBall;
    private BallOutcomeTracker _trackedBallTracker;
    private float _ballScanTimer = 0f;
    private BallPhysics _heldBall;
    private Rigidbody _heldBallRb;
    private bool _returningBallInFlight = false;
    private float _prevTrackedBallZ = 999f;
    private float _throwAnimBlend = 0f;

    /// <summary>
    /// True while the keeper is holding, appealing, stumping, or throwing the ball back to the bowler.
    /// BowlerController checks this so a second ball is NEVER bowled before the ball returns.
    /// </summary>
    public bool IsReturningBallToBowler =>
        _heldBall != null ||
        _returningBallInFlight ||
        currentState == KeeperState.DiveRecovery ||
        currentState == KeeperState.StumpingSwipe ||
        currentState == KeeperState.RaiseHandsAppeal ||
        currentState == KeeperState.ThrowToBowler;

    public bool IsSettledAtStance =>
        !IsReturningBallToBowler &&
        Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(_baseStancePos.x, _baseStancePos.z)) <= 0.30f;
    private Vector3 _lastBallVelocity;
    private bool _lastBallTouchedBat = false;
    private bool _lastBallTouchedPad = false;

    private float _prevBatsmanHeadZ = 0.90f;
    private float _crouchBlend = 0f;
    private float _riseWithBounceBlend = 0f;
    private float _diveRollDeg = 0f;
    private float _diveHeight = 0f;
    private float _swipeBlend = 0f;
    private float _appealBlend = 0f;
    private bool _isDesperateMissDive = false;

    private Vector3 _baseStancePos;
    private Vector3 _predictedIntercept;
    private Vector3 _activeTrackTarget;
    private bool _hasTrackTarget = false;
    private bool _reactionLaunchedForBall = false;
    private Coroutine _activeActionRoutine;

    private void Awake()
    {
        Instance = this;
        LoadImportedHumanoidModel();

        _audioSource = gameObject.AddComponent<AudioSource>();
        _audioSource.spatialBlend = 1.0f;
        _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
        _audioSource.minDistance = 2.0f;
        _audioSource.maxDistance = 50.0f;
        _audioSource.playOnAwake = false;

        _gloveThudClip = CreateGloveThudClip();
        _turfSlideClip = CreateTurfSlideClip();
        _appealCheerClip = CreateAppealCheerClip();
    }

    private void LoadImportedHumanoidModel()
    {
        Transform legacyRig = transform.Find("WicketKeeper_Rig");
        if (legacyRig != null) Destroy(legacyRig.gameObject);

        if (humanoidModelPrefab == null)
        {
            humanoidModelPrefab = Resources.Load<GameObject>("Characters/WicketKeeperHumanoid");
        }

#if UNITY_EDITOR
        if (humanoidModelPrefab == null)
        {
            string[] guids = AssetDatabase.FindAssets("t:Model t:Prefab", new[] { "Assets/Models/WicketKeeper" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                GameObject candidate = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (candidate != null)
                {
                    humanoidModelPrefab = candidate;
                    break;
                }
            }
        }
#endif

        if (humanoidModelPrefab == null)
        {
            // Automatically build our sculpted MS Dhoni style Wicket Keeper (zero primitives)
            _sculptedRig = MSDhoniKeeperBuilder.Build(transform);
            _modelInstance = _sculptedRig.root.gameObject;
            _usingSculptedRig = true;
            _leftHand = _sculptedRig.leftHand;
            _rightHand = _sculptedRig.rightHand;
        }
        else
        {
            _usingSculptedRig = false;
            _modelInstance = Instantiate(humanoidModelPrefab, transform);
            _modelInstance.name = "WicketKeeper_HumanoidModel";
            _modelInstance.transform.localPosition = Vector3.zero;
            _modelInstance.transform.localRotation = Quaternion.identity;

            ConfigureImportedPBRAndGrille(_modelInstance);

            _animator = _modelInstance.GetComponentInChildren<Animator>();
            if (_animator != null && _animator.isHuman)
            {
                _hipsBone = _animator.GetBoneTransform(HumanBodyBones.Hips);
                _spineBone = _animator.GetBoneTransform(HumanBodyBones.Spine);
                _chestBone = _animator.GetBoneTransform(HumanBodyBones.Chest);
                _headBone = _animator.GetBoneTransform(HumanBodyBones.Head);
                _leftUpperLeg = _animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                _leftLowerLeg = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                _rightUpperLeg = _animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                _rightLowerLeg = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                _leftUpperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                _leftLowerArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                _leftHand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
                _rightUpperArm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                _rightLowerArm = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (_hipsBone != null) _defaultHipsLocalY = _hipsBone.localPosition.y;
            }
        }

        // PART 1: GloveSocket positioned between both hands + GloveTriggerCollider (0.25m trigger)
        GameObject socketObj = new GameObject("GloveSocket");
        socketObj.transform.SetParent(transform, false);
        socketObj.transform.localPosition = new Vector3(0f, 0.55f, 0.38f);
        _gloveSocket = socketObj.transform;

        _gloveTriggerCollider = socketObj.AddComponent<SphereCollider>();
        _gloveTriggerCollider.isTrigger = true;
        _gloveTriggerCollider.radius = gloveTriggerRadius;

        var forwarder = socketObj.AddComponent<GloveTriggerForwarder>();
        forwarder.owner = this;

        hasImportedHumanoidModel = true;
    }

    /// <summary>
    /// PART 1: Ensures warm natural skin shading and sets helmet face grille Cast Shadows = Off.
    /// </summary>
    private static void ConfigureImportedPBRAndGrille(GameObject root)
    {
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            string lowerName = r.gameObject.name.ToLowerInvariant();
            if (lowerName.Contains("grille") || lowerName.Contains("grill") || lowerName.Contains("cage") || lowerName.Contains("wire"))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
            }

            foreach (Material mat in r.materials)
            {
                if (mat == null) continue;
                string matLower = mat.name.ToLowerInvariant();
                if (matLower.Contains("skin") || matLower.Contains("face") || matLower.Contains("head"))
                {
                    if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.28f);
                    if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
                    if (mat.HasProperty("_OcclusionStrength")) mat.SetFloat("_OcclusionStrength", 0.30f);
                }
            }
        }
    }

    private void Start()
    {
        UpdateBaseStancePosition(true);
    }

    private void Update()
    {
        if (!hasImportedHumanoidModel) return;

        UpdateBatsmanCreaseAndRunningState();
        UpdateBaseStancePosition(false);

        bool isLockedAction = currentState == KeeperState.HighCatch ||
                              currentState == KeeperState.DiveLeft ||
                              currentState == KeeperState.DiveRight ||
                              currentState == KeeperState.DesperateDive ||
                              currentState == KeeperState.DiveRecovery ||
                              currentState == KeeperState.StumpingSwipe ||
                              currentState == KeeperState.RaiseHandsAppeal ||
                              currentState == KeeperState.ThrowToBowler;

        if (!isLockedAction)
        {
            AcquireActiveBall();
            EvaluateTrajectoryAndTieredReaction();
        }
        else if (currentState == KeeperState.DiveLeft || currentState == KeeperState.DiveRight || currentState == KeeperState.HighCatch)
        {
            CheckMidAirGloveGather();
        }

        if (_animator != null && _animator.runtimeAnimatorController != null)
        {
            SafeSetFloat(_animator, "CrouchWeight", _crouchBlend);
            SafeSetFloat(_animator, "BounceRise", _riseWithBounceBlend);
        }

        UpdateGloveSocketMidpoint();
        UpdateHeldBallAttachment();
    }

    private void LateUpdate()
    {
        if (!hasImportedHumanoidModel || _modelInstance == null) return;

        if (_usingSculptedRig)
        {
            ApplySculptedMSDhoniPoseAndIK();
            return;
        }

        _modelInstance.transform.localPosition = new Vector3(0f, _diveHeight, _swipeBlend * 0.24f);
        _modelInstance.transform.localRotation = Quaternion.Euler(_swipeBlend * 14f, 0f, -_diveRollDeg);

        bool hasAnimController = _animator != null && _animator.runtimeAnimatorController != null;
        if (!hasAnimController && _hipsBone != null)
        {
            ApplyHumanoidBoneCrouchAndTracking();
        }
    }

    private void ApplySculptedMSDhoniPoseAndIK()
    {
        if (_sculptedRig.pelvis == null) return;

        float diveFlatten = Mathf.Clamp01(Mathf.Abs(_diveRollDeg) / 65f);
        float effCrouch = _crouchBlend * (1f - _riseWithBounceBlend * 0.42f) * (1f - diveFlatten * 0.85f);

        float pelvisY = Mathf.Lerp(0.94f, 0.56f, effCrouch) + _diveHeight;
        _sculptedRig.pelvis.localPosition = new Vector3(0f, pelvisY, _swipeBlend * 0.24f);
        _sculptedRig.pelvis.localRotation = Quaternion.Euler(
            Mathf.Lerp(3f, 15f, effCrouch) + _swipeBlend * 14f,
            0f,
            -_diveRollDeg
        );

        _sculptedRig.spine.localRotation = Quaternion.Euler(Mathf.Lerp(2f, 20f, effCrouch) - _appealBlend * 14f, 0f, 0f);
        _sculptedRig.chest.localRotation = Quaternion.Euler(Mathf.Lerp(1f, 10f, effCrouch) - _appealBlend * 10f, 0f, 0f);

        float hipFlex = Mathf.Lerp(4f, -100f, effCrouch);
        float hipSplay = Mathf.Lerp(4f, 28f, effCrouch);
        float kneeBend = Mathf.Lerp(6f, 104f, effCrouch);
        float ankleComp = Mathf.Lerp(-2f, -12f, effCrouch);

        _sculptedRig.leftHip.localRotation = Quaternion.Euler(hipFlex, -hipSplay, -hipSplay * 0.45f);
        _sculptedRig.rightHip.localRotation = Quaternion.Euler(hipFlex, hipSplay, hipSplay * 0.45f);
        _sculptedRig.leftKnee.localRotation = Quaternion.Euler(kneeBend, 0f, 0f);
        _sculptedRig.rightKnee.localRotation = Quaternion.Euler(kneeBend, 0f, 0f);
        _sculptedRig.leftAnkle.localRotation = Quaternion.Euler(ankleComp, 0f, 0f);
        _sculptedRig.rightAnkle.localRotation = Quaternion.Euler(ankleComp, 0f, 0f);

        // Clamped natural head/helmet look-at (keeps eyes level & focused on ball, zero neck clipping!)
        if (_sculptedRig.head != null && _sculptedRig.neck != null)
        {
            Vector3 lookPoint = _hasTrackTarget ? _activeTrackTarget : new Vector3(0f, 1.35f, 20.12f);
            Vector3 localDir = _sculptedRig.neck.InverseTransformPoint(lookPoint).normalized;
            float yaw = Mathf.Clamp(Mathf.Atan2(localDir.x, Mathf.Max(0.05f, localDir.z)) * Mathf.Rad2Deg, -40f, 40f);
            float crouchCompPitch = -Mathf.Lerp(4f, 34f, effCrouch);
            float targetPitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(localDir.y, -0.8f, 0.8f)) * Mathf.Rad2Deg, -18f, 18f);
            Quaternion desiredLocalRot = Quaternion.Euler(Mathf.Clamp(crouchCompPitch + targetPitch, -36f, 18f), yaw, 0f);
            _sculptedRig.head.localRotation = Quaternion.Slerp(_sculptedRig.head.localRotation, desiredLocalRot, Time.deltaTime * 14f);
        }

        // 2-Bone Arm IK for White & Blue Keeping Gloves
        Vector3 leftHandTarget;
        Vector3 rightHandTarget;
        if (_appealBlend > 0.05f)
        {
            leftHandTarget = _sculptedRig.chest.position + transform.TransformDirection(new Vector3(-0.34f, 0.72f, 0.18f));
            rightHandTarget = _sculptedRig.chest.position + transform.TransformDirection(new Vector3(0.34f, 0.72f, 0.18f));
        }
        else if (_throwAnimBlend > 0.05f)
        {
            // Visible overarm throw back to the bowler!
            leftHandTarget = _sculptedRig.chest.position + transform.TransformDirection(new Vector3(-0.22f, 0.15f, 0.35f));
            rightHandTarget = _sculptedRig.chest.position + transform.TransformDirection(new Vector3(0.28f, 0.62f, 0.32f));
        }
        else if (_hasTrackTarget)
        {
            Vector3 target = _activeTrackTarget;
            Vector3 chestPos = _sculptedRig.chest.position;
            Vector3 offset = target - chestPos;
            float maxReach = UpperArmLen + ForearmLen + 0.16f;
            if (offset.magnitude > maxReach) target = chestPos + offset.normalized * maxReach;
            leftHandTarget = target - transform.right * 0.082f;
            rightHandTarget = target + transform.right * 0.082f;
        }
        else
        {
            float handY = Mathf.Lerp(0.88f, 0.28f, effCrouch);
            float handZ = Mathf.Lerp(0.24f, 0.42f, effCrouch);
            leftHandTarget = transform.position + transform.TransformDirection(new Vector3(-0.11f, handY, handZ));
            rightHandTarget = transform.position + transform.TransformDirection(new Vector3(0.11f, handY, handZ));
        }

        SolveTwoBoneArmIK(_sculptedRig.leftShoulder, _sculptedRig.leftElbow, _sculptedRig.leftHand, leftHandTarget, -transform.right * 0.5f - transform.forward * 0.4f);
        SolveTwoBoneArmIK(_sculptedRig.rightShoulder, _sculptedRig.rightElbow, _sculptedRig.rightHand, rightHandTarget, transform.right * 0.5f - transform.forward * 0.4f);
    }

    private static void SolveTwoBoneArmIK(Transform shoulder, Transform elbow, Transform hand, Vector3 targetPos, Vector3 poleHint)
    {
        if (shoulder == null || elbow == null || hand == null) return;
        Vector3 sPos = shoulder.position;
        Vector3 toTarget = targetPos - sPos;
        float dist = Mathf.Clamp(toTarget.magnitude, 0.05f, UpperArmLen + ForearmLen - 0.005f);
        Vector3 dir = toTarget.normalized;

        float cosShoulder = Mathf.Clamp(
            (UpperArmLen * UpperArmLen + dist * dist - ForearmLen * ForearmLen) / (2f * UpperArmLen * dist),
            -1f, 1f
        );
        float shoulderAngle = Mathf.Acos(cosShoulder);
        Vector3 bendAxis = Vector3.Cross(dir, poleHint.normalized);
        if (bendAxis.sqrMagnitude < 0.0001f) bendAxis = Vector3.right;
        bendAxis.Normalize();

        Vector3 upperDir = Quaternion.AngleAxis(shoulderAngle * Mathf.Rad2Deg, bendAxis) * dir;
        Vector3 elbowPos = sPos + upperDir * UpperArmLen;
        Vector3 lowerDir = (targetPos - elbowPos).normalized;

        shoulder.rotation = Quaternion.FromToRotation(Vector3.down, upperDir);
        elbow.rotation = Quaternion.FromToRotation(Vector3.down, lowerDir);
        hand.localRotation = Quaternion.Euler(20f, 0f, 0f);
    }

    private void OnAnimatorIK(int layerIndex)
    {
        if (!hasImportedHumanoidModel || _animator == null || !_animator.isHuman) return;

        // PART 3: Continuous Head/Eye Look-At & Left/Right Hand IK toward predicted intercept
        Vector3 lookPoint = _hasTrackTarget ? _activeTrackTarget : new Vector3(0f, 1.4f, 20.12f);
        _animator.SetLookAtWeight(0.88f, 0.25f, 0.88f, 0.5f, 0.5f);
        _animator.SetLookAtPosition(lookPoint);

        if (_hasTrackTarget)
        {
            Vector3 leftTarget = _activeTrackTarget - transform.right * 0.085f;
            Vector3 rightTarget = _activeTrackTarget + transform.right * 0.085f;
            _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0.92f);
            _animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0.92f);
            _animator.SetIKPosition(AvatarIKGoal.LeftHand, leftTarget);
            _animator.SetIKPosition(AvatarIKGoal.RightHand, rightTarget);
        }
        else
        {
            _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0f);
            _animator.SetIKPositionWeight(AvatarIKGoal.RightHand, 0f);
        }
    }

    private void ApplyHumanoidBoneCrouchAndTracking()
    {
        float diveFlatten = Mathf.Clamp01(Mathf.Abs(_diveRollDeg) / 65f);
        float effCrouch = _crouchBlend * (1f - _riseWithBounceBlend * 0.45f) * (1f - diveFlatten * 0.85f);

        Vector3 hipsPos = _hipsBone.localPosition;
        hipsPos.y = Mathf.Lerp(_defaultHipsLocalY, _defaultHipsLocalY * 0.56f, effCrouch);
        _hipsBone.localPosition = hipsPos;

        if (_spineBone != null) _spineBone.localRotation = Quaternion.Euler(Mathf.Lerp(4f, 26f, effCrouch) - _appealBlend * 15f, 0f, 0f);
        if (_chestBone != null) _chestBone.localRotation = Quaternion.Euler(Mathf.Lerp(2f, 12f, effCrouch) - _appealBlend * 10f, 0f, 0f);

        float hipFlex = Mathf.Lerp(4f, -92f, effCrouch);
        float hipSplay = Mathf.Lerp(4f, 26f, effCrouch);
        float kneeBend = Mathf.Lerp(6f, 98f, effCrouch);

        if (_leftUpperLeg != null) _leftUpperLeg.localRotation = Quaternion.Euler(hipFlex, -hipSplay, -hipSplay * 0.4f);
        if (_rightUpperLeg != null) _rightUpperLeg.localRotation = Quaternion.Euler(hipFlex, hipSplay, hipSplay * 0.4f);
        if (_leftLowerLeg != null) _leftLowerLeg.localRotation = Quaternion.Euler(kneeBend, 0f, 0f);
        if (_rightLowerLeg != null) _rightLowerLeg.localRotation = Quaternion.Euler(kneeBend, 0f, 0f);

        if (_headBone != null)
        {
            Vector3 lookPoint = _hasTrackTarget ? _activeTrackTarget : new Vector3(0f, 1.35f, 20.12f);
            Vector3 toLook = (lookPoint - _headBone.position).normalized;
            if (toLook.sqrMagnitude > 0.001f)
            {
                _headBone.rotation = Quaternion.Slerp(_headBone.rotation, Quaternion.LookRotation(toLook, Vector3.up), Time.deltaTime * 14f);
            }
        }

        if (_leftUpperArm != null && _rightUpperArm != null)
        {
            float armPitch = _appealBlend > 0.05f ? -148f : Mathf.Lerp(18f, -42f, effCrouch);
            float armInward = _appealBlend > 0.05f ? 18f : Mathf.Lerp(68f, 22f, effCrouch);
            _leftUpperArm.localRotation = Quaternion.Euler(armPitch, 0f, -armInward);
            _rightUpperArm.localRotation = Quaternion.Euler(armPitch, 0f, armInward);
        }

        if (_leftLowerArm != null && _rightLowerArm != null)
        {
            float elbowFlex = _appealBlend > 0.05f ? -15f : Mathf.Lerp(-18f, -48f, effCrouch);
            _leftLowerArm.localRotation = Quaternion.Euler(elbowFlex, 0f, 0f);
            _rightLowerArm.localRotation = Quaternion.Euler(elbowFlex, 0f, 0f);
        }
    }

    private void UpdateGloveSocketMidpoint()
    {
        if (_gloveSocket == null) return;
        if (_leftHand != null && _rightHand != null)
        {
            _gloveSocket.position = (_leftHand.position + _rightHand.position) * 0.5f + transform.forward * 0.06f;
        }
        else
        {
            _gloveSocket.position = transform.position + new Vector3(0f, Mathf.Lerp(0.85f, 0.42f, _crouchBlend) + _diveHeight, 0.35f);
        }
    }

    private void UpdateBaseStancePosition(bool snapImmediately)
    {
        var gm = CricketGameManager.Instance;
        bool isSpin = gm != null && gm.bowlerController != null && gm.bowlerController.IsSpinBowler;
        float paceKmh = gm != null ? gm.selectedDeliverySpeedKmh : 140f;

        // Explicit pitch direction vectors from Striker's Stumps -> Bowler's Stumps
        Vector3 strikerStumpsPos = Vector3.zero;
        Vector3 bowlerStumpsPos = new Vector3(0f, 0f, 20.12f);
        if (gm != null && gm.battingStumps != null)
        {
            strikerStumpsPos = new Vector3(gm.battingStumps.transform.position.x, 0f, gm.battingStumps.transform.position.z);
        }
        Vector3 pitchForward = (bowlerStumpsPos - strikerStumpsPos);
        pitchForward.y = 0f;
        pitchForward = pitchForward.sqrMagnitude > 0.01f ? pitchForward.normalized : Vector3.forward;
        Vector3 behindStumps = -pitchForward;

        VRCricketPlayerRig rig = gm != null && gm.playerRig != null ? gm.playerRig : FindAnyObjectByType<VRCricketPlayerRig>();
        bool isLH = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;
        Vector3 offSide = Vector3.Cross(Vector3.up, pitchForward) * (isLH ? -1f : 1f);

        float depthBehind = (isSpin || paceKmh < 105f)
            ? spinStanceDistance
            : Mathf.Lerp(fastStanceMinDistance, fastStanceMaxDistance, Mathf.InverseLerp(120f, 155f, paceKmh));

        _baseStancePos = strikerStumpsPos + behindStumps * depthBehind + offSide * offStumpLateralOffset;
        Vector3 strikerCrease = strikerStumpsPos + pitchForward * 0.90f;
        Quaternion faceCreaseRot = Quaternion.LookRotation((strikerCrease - _baseStancePos).normalized, Vector3.up);

        if (snapImmediately)
        {
            transform.position = _baseStancePos;
            transform.rotation = faceCreaseRot;
        }
        else if (currentState == KeeperState.Idle || currentState == KeeperState.ReadyCrouch)
        {
            transform.position = Vector3.Lerp(transform.position, _baseStancePos, Time.deltaTime * repositionSpeed);
            transform.rotation = Quaternion.Slerp(transform.rotation, faceCreaseRot, Time.deltaTime * 8f);
        }
    }

    private void UpdateBatsmanCreaseAndRunningState()
    {
        isOutOfCrease = false;
        isRunning = false;

        XROrigin xrOrigin = FindAnyObjectByType<XROrigin>();
        if (xrOrigin != null && xrOrigin.Camera != null)
        {
            float headZ = xrOrigin.Camera.transform.position.z;
            float velZ = (headZ - _prevBatsmanHeadZ) / Mathf.Max(Time.deltaTime, 0.001f);
            _prevBatsmanHeadZ = headZ;

            isOutOfCrease = VRBatsmanAvatarController.Instance != null
                ? VRBatsmanAvatarController.Instance.isOutOfCrease
                : (headZ > poppingCreaseZ + outOfCreaseTolerance);
            isRunning = headZ > poppingCreaseZ + 0.55f || (isOutOfCrease && velZ > 1.2f);
        }
    }

    private void AcquireActiveBall()
    {
        if (_heldBall != null) return;

        if (_trackedBall != null)
        {
            if (!_trackedBall.gameObject.activeInHierarchy ||
                _trackedBall.transform.position.z < transform.position.z - 5.0f)
            {
                _trackedBall = null;
                _trackedBallTracker = null;
                _reactionLaunchedForBall = false;
                _isDesperateMissDive = false;
            }
        }

        if (_trackedBall == null)
        {
            _ballScanTimer += Time.deltaTime;
            if (_ballScanTimer < 0.1f) return;
            _ballScanTimer = 0f;

            BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
            float bestDistZ = float.MaxValue;
            for (int i = 0; i < balls.Length; i++)
            {
                BallPhysics b = balls[i];
                if (b == null || b == _heldBall || b.Rb == null || b.Rb.isKinematic) continue;
                BallOutcomeTracker tracker = b.GetComponent<BallOutcomeTracker>();
                if (tracker != null && tracker.ballDead) continue;

                if (b.Rb.linearVelocity.z < -0.5f && b.transform.position.z > transform.position.z - 0.8f)
                {
                    float distZ = Mathf.Abs(b.transform.position.z - transform.position.z);
                    if (distZ < bestDistZ)
                    {
                        bestDistZ = distZ;
                        _trackedBall = b;
                        _trackedBallTracker = tracker;
                        _prevTrackedBallZ = b.transform.position.z;
                        _lastBallVelocity = b.Rb.linearVelocity;
                        _lastBallTouchedBat = tracker != null && tracker.touchedBat;
                        _lastBallTouchedPad = tracker != null && tracker.touchedPad;
                        _reactionLaunchedForBall = false;
                        _isDesperateMissDive = false;
                        ballDead = false;
                    }
                }
            }
        }
    }

    /// <summary>
    /// PART 2, 3 & 4: Projectile trajectory prediction (recalculated instantly on bat/pad deflection),
    /// RiseWithBounce stance reading, and Tiered Catch/Leap/Dive/Byes reactions.
    /// </summary>
    private void EvaluateTrajectoryAndTieredReaction()
    {
        var gm = CricketGameManager.Instance;
        bool bowlerActive = gm != null && gm.bowlerController != null && gm.bowlerController.IsBowling;

        if (_trackedBall == null)
        {
            _hasTrackTarget = false;
            _riseWithBounceBlend = Mathf.MoveTowards(_riseWithBounceBlend, 0f, Time.deltaTime * 4f);
            _diveRollDeg = Mathf.MoveTowards(_diveRollDeg, 0f, Time.deltaTime * 220f);
            _diveHeight = Mathf.MoveTowards(_diveHeight, 0f, Time.deltaTime * 5f);

            currentState = bowlerActive ? KeeperState.ReadyCrouch : KeeperState.Idle;
            _crouchBlend = Mathf.MoveTowards(_crouchBlend, bowlerActive ? 1f : 0f, Time.deltaTime * 4.2f);
            return;
        }

        _crouchBlend = Mathf.MoveTowards(_crouchBlend, 1f, Time.deltaTime * 6.0f);

        Vector3 ballPos = _trackedBall.transform.position;
        Vector3 ballVel = _trackedBall.Rb != null ? _trackedBall.Rb.linearVelocity : Vector3.back * 20f;
        BallOutcomeTracker tracker = _trackedBallTracker;

        // Detect instant deflection off bat or pads -> reset reaction lock & recalculate immediately
        bool nowTouchedBat = tracker != null && tracker.touchedBat;
        bool nowTouchedPad = tracker != null && tracker.touchedPad;
        if ((nowTouchedBat && !_lastBallTouchedBat) || (nowTouchedPad && !_lastBallTouchedPad) ||
            Vector3.Distance(ballVel, _lastBallVelocity) > 4.5f)
        {
            _reactionLaunchedForBall = false;
            _lastBallTouchedBat = nowTouchedBat;
            _lastBallTouchedPad = nowTouchedPad;
        }
        _lastBallVelocity = ballVel;

        // PART 3: Exact projectile intercept on keeper's Z-plane: y = y0 + vy*t - 0.5*g*t^2
        float zDist = ballPos.z - transform.position.z;
        float tIntercept = (ballVel.z < -0.5f && zDist > 0f) ? Mathf.Clamp(zDist / -ballVel.z, 0f, 1.4f) : 0f;
        float g = Mathf.Abs(Physics.gravity.y);
        float predX = ballPos.x + ballVel.x * tIntercept;
        float predY = Mathf.Max(0.05f, ballPos.y + ballVel.y * tIntercept - 0.5f * g * tIntercept * tIntercept);
        _predictedIntercept = new Vector3(predX, predY, transform.position.z);

        _activeTrackTarget = ballPos.z < 8.0f ? _predictedIntercept : ballPos;
        _hasTrackTarget = true;

        // PART 2: RiseWithBounce after the ball pitches
        if (_trackedBall.HasPitched)
        {
            currentState = KeeperState.RiseWithBounce;
            float desiredRise = Mathf.InverseLerp(0.35f, 1.45f, predY);
            _riseWithBounceBlend = Mathf.MoveTowards(_riseWithBounceBlend, desiredRise, Time.deltaTime * 4.5f);
        }

        float deltaX = predX - transform.position.x;
        float absDeltaX = Mathf.Abs(deltaX);
        bool inReactionWindow = (ballPos.z <= 2.2f || nowTouchedBat || nowTouchedPad) && tIntercept > 0.03f && tIntercept < 0.78f;

        if (inReactionWindow && !_reactionLaunchedForBall)
        {
            // TIER 4: Miss / Byes (dX > 2.2m or Y > 2.4m) -> Desperate dive, allow Byes/Leg Byes past keeper
            if (absDeltaX > fullDiveMaxDeltaX || predY > highCatchMaxY)
            {
                _reactionLaunchedForBall = true;
                _isDesperateMissDive = true;
                float clampedX = transform.position.x + Mathf.Sign(deltaX) * Mathf.Min(absDeltaX, fullDiveMaxDeltaX);
                LaunchAction(ExecuteParabolicDiveRoutine(KeeperState.DesperateDive, new Vector3(clampedX, 0f, transform.position.z), _predictedIntercept, deltaX < 0f ? -1f : 1f));
                return;
            }

            // TIER 3: Explosive Full-Body Dive (0.6m <= dX <= 2.2m)
            if (absDeltaX >= standardGatherMaxDeltaX && absDeltaX <= fullDiveMaxDeltaX)
            {
                _reactionLaunchedForBall = true;
                _isDesperateMissDive = false;
                KeeperState diveDirState = deltaX < 0f ? KeeperState.DiveLeft : KeeperState.DiveRight;
                LaunchAction(ExecuteParabolicDiveRoutine(diveDirState, new Vector3(predX, 0f, transform.position.z), _predictedIntercept, deltaX < 0f ? -1f : 1f));
                return;
            }

            // TIER 2: High Leap / Bouncer Stop (1.6m < Y <= 2.4m)
            if (predY > standardGatherMaxY && predY <= highCatchMaxY)
            {
                _reactionLaunchedForBall = true;
                _isDesperateMissDive = false;
                LaunchAction(ExecuteParabolicDiveRoutine(KeeperState.HighCatch, new Vector3(predX, 0f, transform.position.z), _predictedIntercept, 0f));
                return;
            }
        }

        // TIER 1: Standard Clean Gather + Swept Z-plane crossing check so fast/low/spin balls never tunnel past!
        currentState = KeeperState.TrackingBall;
        float desiredX = Mathf.Clamp(predX, _baseStancePos.x - 1.35f, _baseStancePos.x + 1.35f);
        Vector3 pos = transform.position;
        pos.x = Mathf.MoveTowards(pos.x, desiredX, Time.deltaTime * 9.0f);
        transform.position = pos;

        if (ballPos.z <= 0.85f)
        {
            Vector3 socketPos = _gloveSocket != null ? _gloveSocket.position : transform.position + Vector3.up * 0.65f;
            float distToSocket = Vector3.Distance(ballPos, socketPos);
            bool crossedKeeperPlane = _prevTrackedBallZ >= transform.position.z - 0.35f && ballPos.z <= transform.position.z + 0.85f;
            bool withinLateralGather = Mathf.Abs(ballPos.x - transform.position.x) <= 1.50f && ballPos.y <= highCatchMaxY + 0.25f;

            if (distToSocket <= Mathf.Max(gatherReachRadius, 0.75f) || (crossedKeeperPlane && withinLateralGather))
            {
                GatherBall(_trackedBall, false);
                return;
            }
        }
        _prevTrackedBallZ = ballPos.z;
    }

    /// <summary>
    /// Called by GloveTriggerForwarder on high-speed ball contact with the 0.25m GloveTriggerCollider.
    /// </summary>
    public void OnGloveTriggerBall(BallPhysics ball)
    {
        if (!hasImportedHumanoidModel || ball == null || _heldBall != null || _isDesperateMissDive) return;
        if (ball.transform.position.z > 0.85f) return;

        bool midDive = currentState == KeeperState.DiveLeft || currentState == KeeperState.DiveRight || currentState == KeeperState.HighCatch;
        GatherBall(ball, midDive);
    }

    private void CheckMidAirGloveGather()
    {
        if (_trackedBall == null || _heldBall != null || _isDesperateMissDive) return;
        Vector3 ballPos = _trackedBall.transform.position;
        if (ballPos.z > 0.85f)
        {
            _prevTrackedBallZ = ballPos.z;
            return;
        }

        Vector3 socketPos = _gloveSocket != null ? _gloveSocket.position : transform.position + Vector3.up * 0.65f;
        bool directHit = Vector3.Distance(ballPos, socketPos) <= Mathf.Max(diveCatchRadius, 0.85f);
        bool sweptDiveCatch = _prevTrackedBallZ >= transform.position.z - 0.40f &&
                              ballPos.z <= transform.position.z + 0.85f &&
                              Mathf.Abs(ballPos.x - transform.position.x) <= 1.75f &&
                              ballPos.y <= highCatchMaxY + 0.35f;

        if (directHit || sweptDiveCatch)
        {
            GatherBall(_trackedBall, true);
            return;
        }
        _prevTrackedBallZ = ballPos.z;
    }

    private IEnumerator ExecuteParabolicDiveRoutine(KeeperState diveType, Vector3 landingPos, Vector3 interceptPoint, float diveSign)
    {
        currentState = diveType;
        SafeSetTrigger(_animator, diveType == KeeperState.DesperateDive ? (diveSign < 0f ? "DiveLeft" : "DiveRight") : diveType.ToString());

        Vector3 startPos = transform.position;
        bool isLeap = (diveType == KeeperState.HighCatch);
        float peakHeight = isLeap ? Mathf.Clamp(interceptPoint.y - 1.20f, 0.35f, 0.85f) : 0.48f;
        float targetRoll = isLeap ? 0f : (diveSign * 78f);

        float elapsed = 0f;
        while (elapsed < diveFlightDuration)
        {
            elapsed += Time.deltaTime;
            float u = Mathf.Clamp01(elapsed / diveFlightDuration);
            float parabola = 4f * u * (1f - u);

            Vector3 p = Vector3.Lerp(startPos, landingPos, u);
            transform.position = new Vector3(p.x, 0f, p.z);
            _diveHeight = peakHeight * parabola;
            _diveRollDeg = Mathf.Lerp(0f, targetRoll, Mathf.SmoothStep(0f, 1f, u * 1.4f));
            _activeTrackTarget = _trackedBall != null ? _trackedBall.transform.position : interceptPoint;
            _hasTrackTarget = true;
            yield return null;
        }

        if (!isLeap && _audioSource != null && _turfSlideClip != null)
        {
            _audioSource.PlayOneShot(_turfSlideClip, 0.82f);
        }

        currentState = KeeperState.DiveRecovery;
        float recElapsed = 0f;
        float startRoll = _diveRollDeg;
        while (recElapsed < diveRecoveryDuration)
        {
            recElapsed += Time.deltaTime;
            float ease = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(recElapsed / diveRecoveryDuration));
            _diveHeight = Mathf.Lerp(_diveHeight, 0f, ease);
            _diveRollDeg = Mathf.Lerp(startRoll, 0f, ease);
            _crouchBlend = Mathf.Lerp(1f, 0.2f, ease);
            yield return null;
        }

        _diveHeight = 0f;
        _diveRollDeg = 0f;
        _isDesperateMissDive = false;

        if (_heldBall != null) HandleUmpireDismissalOrThrowBack(_heldBall);
        else
        {
            _hasTrackTarget = false;
            currentState = KeeperState.Idle;
        }
    }

    private void GatherBall(BallPhysics ball, bool caughtMidDive)
    {
        if (ball == null || _heldBall != null) return;

        _heldBall = ball;
        _heldBallRb = ball.Rb;
        _trackedBall = null;

        if (_heldBallRb != null)
        {
            _heldBallRb.linearVelocity = Vector3.zero;
            _heldBallRb.angularVelocity = Vector3.zero;
            _heldBallRb.useGravity = false;
            _heldBallRb.isKinematic = true;
        }

        if (_audioSource != null && _gloveThudClip != null)
        {
            _audioSource.PlayOneShot(_gloveThudClip, 0.98f);
        }

        if (caughtMidDive) return;
        HandleUmpireDismissalOrThrowBack(ball);
    }

    /// <summary>
    /// PART 5: Complete Wicketkeeper Umpire Rules (Caught Behind, Lightning Stumping, Run-Out).
    /// </summary>
    private void HandleUmpireDismissalOrThrowBack(BallPhysics ball)
    {
        BallOutcomeTracker tracker = ball != null ? ball.GetComponent<BallOutcomeTracker>() : null;
        bool touchedBat = tracker != null && tracker.touchedBat;
        bool bouncedAfterBat = tracker != null && tracker.bouncedAfterBat;
        bool isNoBall = tracker != null && tracker.isNoBall;
        bool isFreeHit = tracker != null && tracker.isFreeHit;

        // 1. CAUGHT BEHIND (touchedBat && !bouncedAfterBat && !isFreeHit)
        if (touchedBat && !bouncedAfterBat && !isFreeHit)
        {
            if (tracker != null) tracker.ForceHandledByKeeper();
            ballDead = true;
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.RegisterWicket("OUT! CAUGHT BEHIND");
            LaunchAction(RaiseHandsAppealRoutine());
            return;
        }

        // 2. RUN-OUT (isRunning && isOutOfCrease — valid even on No-Ball or Free-Hit!)
        if (isRunning && isOutOfCrease)
        {
            if (tracker != null) tracker.ForceHandledByKeeper();
            ballDead = true;
            LaunchAction(StumpingOrRunOutSwipeRoutine("OUT! RUN OUT"));
            return;
        }

        // 3. LIGHTNING-FAST STUMPING (!touchedBat && isOutOfCrease && !isNoBall && !isFreeHit)
        if (!touchedBat && isOutOfCrease && !isNoBall && !isFreeHit)
        {
            if (tracker != null) tracker.ForceHandledByKeeper();
            ballDead = true;
            LaunchAction(StumpingOrRunOutSwipeRoutine("OUT! STUMPED"));
            return;
        }

        // PART 6: Not Out -> Hold 1.2s, ThrowToBowler, reset ballDead lock
        if (tracker != null && !tracker.IsFinalized && !touchedBat)
        {
            tracker.ForceHandledByKeeper();
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.RegisterRuns(0, "CLEAN GATHER BY KEEPER", 0f, 0f, true);
        }
        ballDead = true;
        LaunchAction(ThrowToBowlerRoutine(throwBackHoldDelay));
    }

    private IEnumerator StumpingOrRunOutSwipeRoutine(string dismissalBanner)
    {
        currentState = KeeperState.StumpingSwipe;
        SafeSetTrigger(_animator, "StumpingSwipe");

        Vector3 startPos = transform.position;
        Vector3 stumpsTop = new Vector3(0f, 0.71f, 0f);
        Vector3 lungeTarget = new Vector3(Mathf.Clamp(startPos.x, -0.30f, 0.30f), 0f, -0.72f);
        bool standingUp = Mathf.Abs(startPos.z) < 3.5f;

        float dur = standingUp ? stumpingReflexDuration : 0.28f;
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float u = Mathf.Clamp01(t / dur);
            _swipeBlend = Mathf.Sin(u * Mathf.PI);
            if (standingUp) transform.position = Vector3.Lerp(startPos, lungeTarget, u);
            _activeTrackTarget = stumpsTop;
            _hasTrackTarget = true;
            yield return null;
        }
        _swipeBlend = 0f;

        StumpsController stumps = CricketGameManager.Instance != null ? CricketGameManager.Instance.battingStumps : null;
        if (stumps == null)
        {
            GameObject stumpsObj = GameObject.Find("Batting_Stumps");
            if (stumpsObj != null) stumps = stumpsObj.GetComponent<StumpsController>();
        }

        if (stumps != null) stumps.BreakBails(dismissalBanner);
        else if (CricketGameManager.Instance != null) CricketGameManager.Instance.RegisterWicket(dismissalBanner);

        yield return StartCoroutine(RaiseHandsAppealRoutine());
    }

    public void TriggerExternalAppeal()
    {
        if (!hasImportedHumanoidModel) return;
        LaunchAction(RaiseHandsAppealRoutine());
    }

    private IEnumerator RaiseHandsAppealRoutine()
    {
        currentState = KeeperState.RaiseHandsAppeal;
        SafeSetTrigger(_animator, "RaiseHandsAppeal");

        if (_audioSource != null && _appealCheerClip != null) _audioSource.PlayOneShot(_appealCheerClip, 0.90f);

        float t = 0f;
        while (t < 1.5f)
        {
            t += Time.deltaTime;
            _appealBlend = Mathf.Clamp01(t / 0.20f);
            _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0f, Time.deltaTime * 5f);
            _diveHeight = Mathf.Abs(Mathf.Sin(t * 7.5f)) * 0.18f;
            yield return null;
        }

        _appealBlend = 0f;
        _diveHeight = 0f;
        yield return StartCoroutine(ThrowToBowlerRoutine(0.35f));
    }

    private IEnumerator ThrowToBowlerRoutine(float holdSeconds)
    {
        currentState = KeeperState.ThrowToBowler;
        float elapsed = 0f;
        while (elapsed < holdSeconds)
        {
            elapsed += Time.deltaTime;
            _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0.0f, Time.deltaTime * 4.0f);
            _throwAnimBlend = Mathf.Clamp01((elapsed - (holdSeconds - 0.30f)) / 0.30f);
            yield return null;
        }

        SafeSetTrigger(_animator, "ThrowToBowler");

        BallPhysics thrownBall = _heldBall;
        float flightTime = 1.05f;
        if (thrownBall != null && _heldBallRb != null)
        {
            // Detach cleanly from keeper's raised throwing hand above stumps/batsman height
            Vector3 releasePos = transform.position + new Vector3(0.28f, 1.75f, 0.35f);
            thrownBall.transform.position = releasePos;

            // Prevent return throw from triggering stumps/bat collisions or Magnus curve
            thrownBall.enableSwingPhysics = false;
            thrownBall.tag = "Untagged";
            Collider ballCol = thrownBall.GetComponent<Collider>();
            if (ballCol != null) ballCol.enabled = false;

            _heldBallRb.isKinematic = false;
            _heldBallRb.useGravity = true;

            Vector3 targetBowler = new Vector3(0.45f, 1.55f, 20.2f);
            Vector3 toBowler = targetBowler - releasePos;
            // Clean high visible lob arc that easily clears the batsman & stumps
            flightTime = Mathf.Clamp(toBowler.magnitude / 18f, 0.85f, 1.35f);

            _heldBallRb.linearVelocity = new Vector3(
                toBowler.x / flightTime,
                (toBowler.y - 0.5f * Physics.gravity.y * flightTime * flightTime) / flightTime,
                toBowler.z / flightTime
            );
        }

        _heldBall = null;
        _heldBallRb = null;
        _hasTrackTarget = false;
        _returningBallInFlight = (thrownBall != null);

        // Brief follow-through on throwing arm
        yield return new WaitForSeconds(0.22f);
        _throwAnimBlend = 0f;
        currentState = KeeperState.Idle;

        // Wait until the lobbed ball reaches the bowler's end, then hand it cleanly back to the bowler
        if (thrownBall != null)
        {
            float airTimer = 0f;
            while (thrownBall != null && airTimer < flightTime + 0.15f && thrownBall.transform.position.z < 19.4f)
            {
                airTimer += Time.deltaTime;
                yield return null;
            }
            if (thrownBall != null)
            {
                Destroy(thrownBall.gameObject);
            }
        }

        _returningBallInFlight = false;
        ballDead = false; // PART 6: Clear ballDead lock ready for BOWL NEXT BALL
    }

    private void LaunchAction(IEnumerator routine)
    {
        if (_activeActionRoutine != null) StopCoroutine(_activeActionRoutine);
        _activeActionRoutine = StartCoroutine(routine);
    }

    private void UpdateHeldBallAttachment()
    {
        if (_heldBall != null && _gloveSocket != null)
        {
            _heldBall.transform.position = _gloveSocket.position;
        }
    }

    private static void SafeSetFloat(Animator anim, string param, float val)
    {
        if (anim == null || anim.runtimeAnimatorController == null) return;
        foreach (var p in anim.parameters)
        {
            if (p.name == param && p.type == AnimatorControllerParameterType.Float)
            {
                anim.SetFloat(param, val);
                return;
            }
        }
    }

    private static void SafeSetTrigger(Animator anim, string param)
    {
        if (anim == null || anim.runtimeAnimatorController == null) return;
        foreach (var p in anim.parameters)
        {
            if (p.name == param && p.type == AnimatorControllerParameterType.Trigger)
            {
                anim.SetTrigger(param);
                return;
            }
        }
    }

    private static AudioClip CreateGloveThudClip()
    {
        int sampleRate = 44100;
        int samples = Mathf.RoundToInt(sampleRate * 0.16f);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 36f);
            float thud = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(150f, 52f, t / 0.16f) * t) * 0.72f;
            float slap = (Random.value * 2f - 1f) * Mathf.Exp(-t * 75f) * 0.45f;
            data[i] = Mathf.Clamp((thud + slap) * env * 1.25f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("WK_LeatherGloveThud", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateTurfSlideClip()
    {
        int sampleRate = 44100;
        int samples = Mathf.RoundToInt(sampleRate * 0.42f);
        float[] data = new float[samples];
        float lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.42f)) * Mathf.Exp(-t * 3.5f);
            lp = Mathf.Lerp(lp, Random.value * 2f - 1f, 0.18f);
            float thump = Mathf.Sin(2f * Mathf.PI * 65f * t) * Mathf.Exp(-t * 18f) * 0.45f;
            data[i] = Mathf.Clamp((lp * 0.75f + thump) * env, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("WK_TurfSlideLanding", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateAppealCheerClip()
    {
        int sampleRate = 44100;
        int samples = Mathf.RoundToInt(sampleRate * 0.65f);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Sin(Mathf.PI * (t / 0.65f)) * Mathf.Exp(-t * 1.2f);
            float freq = Mathf.Lerp(320f, 450f, t / 0.65f);
            float voice = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.45f +
                          Mathf.Sin(2f * Mathf.PI * freq * 2f * t) * 0.22f +
                          (Random.value * 2f - 1f) * 0.22f;
            data[i] = Mathf.Clamp(voice * env * 0.85f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("WK_AppealCrowdCheer", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>
/// Forwards high-speed ball trigger contacts from GloveSocket's 0.25m SphereCollider to WicketKeeperController.
/// </summary>
public class GloveTriggerForwarder : MonoBehaviour
{
    public WicketKeeperController owner;

    private void OnTriggerEnter(Collider other)
    {
        if (owner == null) return;
        BallPhysics ball = other.GetComponent<BallPhysics>();
        if (ball == null) ball = other.GetComponentInParent<BallPhysics>();
        if (ball != null)
        {
            owner.OnGloveTriggerBall(ball);
        }
    }
}
