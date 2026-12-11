using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Two-Handed VR Cricket Bat controller that coordinates primary (top hand)
/// and secondary (bottom hand) grips with lag-free Instantaneous tracking,
/// automatic left/right hand ordering (never flips upside down),
/// two-handed sticky-hold support, and crease rest pose.
/// </summary>
[RequireComponent(typeof(XRGrabInteractable), typeof(Rigidbody))]
public class TwoHandedVRBat : MonoBehaviour
{
    [Header("Attach Transforms on Handle")]
    [Tooltip("Primary grab attach point (Top hand on handle)")]
    public Transform primaryAttachTop;
    [Tooltip("Secondary grab attach point (Bottom hand on handle)")]
    public Transform secondaryAttachBottom;

    [Header("Ergonomic Grip & Swing Settings")]
    [Tooltip("Natural downward wrist-angle tilt offset (22-28 deg) so the blade hangs toward the crease without wrist strain.")]
    [Range(15f, 35f)]
    public float ergonomicAttachPitch = 25f;
    public Vector3 handleLocalAxis = Vector3.up;
    [Tooltip("Smooth follow responsiveness in FixedUpdate (eliminates VR controller micro-jitter).")]
    public float followSmoothFactor = 0.65f;

    [Header("Subtle VR Swing Assist (Skill-Preserving)")]
    [Tooltip("Prevents unfair VR depth-perception air-misses by gently aligning the sweet spot within 14cm during active swings.")]
    public bool enableSubtleSwingAssist = true;
    [Tooltip("Minimum bat-head swing speed (m/s) required before subtle swing assist activates.")]
    public float minAssistSwingSpeed = 3.5f;
    [Tooltip("Maximum near-miss distance (meters) from sweet spot to assist (0.14m = 14 cm; wider misses stay unassisted).")]
    public float maxAssistRadius = 0.14f;
    [Tooltip("Gentle Lerp factor (0.25) toward ball height inside the assist radius.")]
    [Range(0.05f, 0.45f)]
    public float assistLerpFactor = 0.25f;
    [Tooltip("Distance window (meters) around the batting crease where incoming balls are eligible for subtle assist.")]
    public float assistCreaseWindowMeters = 0.60f;
    public float battingCreaseZ = 1.22f;
    public Vector3 sweetSpotLocalOffset = new Vector3(0f, 0.26f, 0.01f);

    [Header("Crease Stand Pose (When Not Held)")]
    public Vector3 creaseRestPosition = new Vector3(0.18f, 0.82f, 1.38f);
    public Vector3 creaseRestEuler = new Vector3(12f, 0f, -8f);
    public bool floatAtCreaseWhenReleased = true;

    private XRGrabInteractable _grabInteractable;
    private Rigidbody _rb;
    private IXRSelectInteractor _primaryInteractor;
    private IXRSelectInteractor _secondaryInteractor;
    private Transform _stickyTopHand;
    private Transform _stickyBottomHand;
    private GameObject _topGloveRH;
    private GameObject _bottomGloveRH;
    private GameObject _topGloveLH;
    private GameObject _bottomGloveLH;
    private Vector3 _prevSweetSpotWorldPos;
    private float _currentBatHeadSpeedMs;
    private Vector3 _lastValidBladeForward = Vector3.forward;

    public bool IsHeld => _primaryInteractor != null || _stickyTopHand != null;
    public bool IsTwoHanded => (_primaryInteractor != null && _secondaryInteractor != null) ||
                               (_stickyTopHand != null && _stickyBottomHand != null);

    private void Awake()
    {
        _grabInteractable = GetComponent<XRGrabInteractable>();
        _rb = GetComponent<Rigidbody>();

        // Physics-based VelocityTracking prevents bat twisting/glitching on high-speed ball impacts
        _rb.mass = 1.25f;
        _rb.centerOfMass = new Vector3(0f, 0.34f, 0.008f);
        _rb.maxAngularVelocity = 50f;
        _rb.linearDamping = 0.08f;
        _rb.angularDamping = 0.12f;
        _rb.interpolation = RigidbodyInterpolation.Interpolate;
        _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        _grabInteractable.selectMode = InteractableSelectMode.Multiple;
        _grabInteractable.movementType = XRBaseInteractable.MovementType.VelocityTracking;
        _grabInteractable.trackPosition = true;
        _grabInteractable.trackRotation = true;
        _grabInteractable.throwOnDetach = false;
        _grabInteractable.retainTransformParent = false;
        _grabInteractable.useDynamicAttach = false;

        ConfigureErgonomicAttachPoints();

        _grabInteractable.selectEntered.AddListener(OnSelectEntered);
        _grabInteractable.selectExited.AddListener(OnSelectExited);

        ApplyRestingState();
    }

    private void Start()
    {
        UpdateGloveHandsVisibility();
    }

    private void ConfigureErgonomicAttachPoints()
    {
        Quaternion gripRot = Quaternion.Euler(ergonomicAttachPitch, 0f, 0f);
        if (primaryAttachTop != null)
        {
            primaryAttachTop.localPosition = new Vector3(0f, 0.80f, 0f);
            primaryAttachTop.localRotation = gripRot;
        }
        if (secondaryAttachBottom != null)
        {
            secondaryAttachBottom.localPosition = new Vector3(0f, 0.65f, 0f);
            secondaryAttachBottom.localRotation = gripRot;
        }
    }

    private void OnDestroy()
    {
        if (_grabInteractable != null)
        {
            _grabInteractable.selectEntered.RemoveListener(OnSelectEntered);
            _grabInteractable.selectExited.RemoveListener(OnSelectExited);
        }
    }

    private void OnSelectEntered(SelectEnterEventArgs args)
    {
        _stickyTopHand = null;
        _stickyBottomHand = null;

        if (_primaryInteractor == null)
        {
            _primaryInteractor = args.interactorObject;
            if (primaryAttachTop != null)
            {
                _grabInteractable.attachTransform = primaryAttachTop;
            }
            _grabInteractable.trackPosition = true;
            _grabInteractable.trackRotation = true;
            _rb.useGravity = false;

            var swingCtrl = GetComponent<BatSwingController>();
            if (swingCtrl != null)
            {
                swingCtrl.NotifyTopHandGripDetected(IsLeftHandTransform(args.interactorObject.transform));
            }
        }
        else if (_secondaryInteractor == null && args.interactorObject != _primaryInteractor)
        {
            _secondaryInteractor = args.interactorObject;
            // Full two-handed pose is solved in LateUpdate with zero fighting
            _grabInteractable.trackPosition = false;
            _grabInteractable.trackRotation = false;
        }

        UpdateGloveHandsVisibility();
    }

    private void OnSelectExited(SelectExitEventArgs args)
    {
        if (args.interactorObject == _primaryInteractor)
        {
            _primaryInteractor = _secondaryInteractor;
            _secondaryInteractor = null;
            if (_primaryInteractor != null && secondaryAttachBottom != null)
            {
                _grabInteractable.attachTransform = secondaryAttachBottom;
            }
            _grabInteractable.trackPosition = true;
            _grabInteractable.trackRotation = true;
        }
        else if (args.interactorObject == _secondaryInteractor)
        {
            _secondaryInteractor = null;
            if (primaryAttachTop != null)
            {
                _grabInteractable.attachTransform = primaryAttachTop;
            }
            _grabInteractable.trackPosition = true;
            _grabInteractable.trackRotation = true;
        }

        if (!IsHeld)
        {
            ApplyRestingState();
        }
        UpdateGloveHandsVisibility();
    }

    private void UpdateGloveHandsVisibility()
    {
        if (_topGloveRH == null)
        {
            Transform tr = transform.Find("Bat_RealVisuals/TopGlove_RH");
            if (tr != null) _topGloveRH = tr.gameObject;
        }
        if (_bottomGloveRH == null)
        {
            Transform tr = transform.Find("Bat_RealVisuals/BottomGlove_RH");
            if (tr != null) _bottomGloveRH = tr.gameObject;
        }
        if (_topGloveLH == null)
        {
            Transform tr = transform.Find("Bat_RealVisuals/TopGlove_LH");
            if (tr != null) _topGloveLH = tr.gameObject;
        }
        if (_bottomGloveLH == null)
        {
            Transform tr = transform.Find("Bat_RealVisuals/BottomGlove_LH");
            if (tr != null) _bottomGloveLH = tr.gameObject;
        }

        var rig = FindAnyObjectByType<VRCricketPlayerRig>();
        bool leftHanded = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;

        if (_topGloveRH != null) _topGloveRH.SetActive(IsHeld && !leftHanded);
        if (_bottomGloveRH != null) _bottomGloveRH.SetActive(IsTwoHanded && !leftHanded);
        if (_topGloveLH != null) _topGloveLH.SetActive(IsHeld && leftHanded);
        if (_bottomGloveLH != null) _bottomGloveLH.SetActive(IsTwoHanded && leftHanded);
    }

    public void OnStanceChanged(bool leftHanded)
    {
        creaseRestPosition.x = leftHanded ? -0.18f : 0.18f;

        var swingCtrl = GetComponent<BatSwingController>();
        if (swingCtrl != null)
        {
            swingCtrl.SetHandedness(leftHanded ? BatHandedness.LeftHanded : BatHandedness.RightHanded, false);
        }

        if (_stickyTopHand != null && _stickyBottomHand != null)
        {
            Transform leftHand = FindControllerTransform("Left");
            Transform rightHand = FindControllerTransform("Right");
            if (leftHand != null && rightHand != null)
            {
                _stickyTopHand = leftHanded ? rightHand : leftHand;
                _stickyBottomHand = leftHanded ? leftHand : rightHand;
            }
        }
        else if (_stickyTopHand != null)
        {
            // Transfer single dominant-hand equipped bat when toggling RH / LH
            Transform dominant = FindControllerTransform(leftHanded ? "Left" : "Right");
            if (dominant != null) _stickyTopHand = dominant;
        }
        else if (!IsHeld)
        {
            ApplyRestingState();
        }

        UpdateGloveHandsVisibility();
    }

    private void ApplyRestingState()
    {
        if (floatAtCreaseWhenReleased)
        {
            _rb.useGravity = false;
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.isKinematic = true;
            transform.position = creaseRestPosition;
            transform.rotation = Quaternion.Euler(creaseRestEuler);
        }
        UpdateGloveHandsVisibility();
    }

    private void FixedUpdate()
    {
        if (_primaryInteractor != null && _secondaryInteractor != null)
        {
            if (_rb.isKinematic) _rb.isKinematic = false;
            _rb.useGravity = false;
            ResolveTopAndBottomHands(_primaryInteractor.transform, _secondaryInteractor.transform,
                out Transform topHand, out Transform bottomHand);
            ApplyTwoHandedPoseVelocity(topHand, bottomHand);
        }
        else if (_stickyTopHand != null)
        {
            if (_rb.isKinematic) _rb.isKinematic = false;
            _rb.useGravity = false;

            if (_stickyBottomHand != null)
            {
                ApplyTwoHandedPoseVelocity(_stickyTopHand, _stickyBottomHand);
            }
            else
            {
                Quaternion targetRot = _stickyTopHand.rotation * Quaternion.Euler(ergonomicAttachPitch, 0f, 0f);
                Vector3 attachOffset = primaryAttachTop != null ? primaryAttachTop.localPosition : new Vector3(0f, 0.80f, 0f);
                Vector3 targetPos = _stickyTopHand.position - (targetRot * attachOffset);
                DriveRigidbodyTowardTarget(targetPos, targetRot, Time.fixedDeltaTime);
            }
        }
    }

    private void ApplyTwoHandedPoseVelocity(Transform topHand, Transform bottomHand)
    {
        Vector3 span = topHand.position - bottomHand.position;
        if (span.sqrMagnitude < 0.0004f) return;

        // Gimbal-safe two-handed rotation:
        // Project the primary controller's forward vector onto the plane perpendicular to shaftDir
        // so the flat willow face NEVER flips 180 deg during backlift or follow-through!
        Vector3 shaftDir = span.normalized;
        Quaternion topBaseRot = topHand.rotation * Quaternion.Euler(ergonomicAttachPitch, 0f, 0f);
        Quaternion bottomBaseRot = bottomHand.rotation * Quaternion.Euler(ergonomicAttachPitch, 0f, 0f);
        Quaternion blendedBaseRot = Quaternion.Slerp(topBaseRot, bottomBaseRot, 0.40f);

        Vector3 desiredForward = Vector3.ProjectOnPlane(blendedBaseRot * Vector3.forward, shaftDir);
        if (desiredForward.sqrMagnitude < 0.0025f)
        {
            desiredForward = Vector3.ProjectOnPlane(_lastValidBladeForward, shaftDir);
        }
        if (desiredForward.sqrMagnitude < 0.0025f)
        {
            desiredForward = Vector3.ProjectOnPlane(Vector3.forward, shaftDir);
        }
        desiredForward.Normalize();

        // Guard against sudden 180-deg inversion relative to previous frame's blade forward
        if (Vector3.Dot(desiredForward, _lastValidBladeForward) < -0.55f &&
            Vector3.Dot(blendedBaseRot * Vector3.forward, _lastValidBladeForward) >= 0f)
        {
            desiredForward = -desiredForward;
        }
        _lastValidBladeForward = desiredForward;

        Quaternion targetRot = Quaternion.LookRotation(desiredForward, shaftDir);
        Vector3 midHandPos = (topHand.position + bottomHand.position) * 0.5f;

        float midHandleY = 0.725f;
        if (primaryAttachTop != null && secondaryAttachBottom != null)
        {
            midHandleY = (primaryAttachTop.localPosition.y + secondaryAttachBottom.localPosition.y) * 0.5f;
        }

        Vector3 targetPos = midHandPos - (targetRot * (handleLocalAxis.normalized * midHandleY));
        DriveRigidbodyTowardTarget(targetPos, targetRot, Time.fixedDeltaTime);
    }

    private void DriveRigidbodyTowardTarget(Vector3 targetPos, Quaternion targetRot, float fixedDt)
    {
        if (fixedDt <= 0f) return;

        // Track live bat-head velocity & speed for subtle VR swing assist gating
        Vector3 currSweetSpotWorld = _rb.position + (_rb.rotation * sweetSpotLocalOffset);
        float forwardVelZ = 0f;
        if (_prevSweetSpotWorldPos.sqrMagnitude > 0.0001f)
        {
            Vector3 delta = currSweetSpotWorld - _prevSweetSpotWorldPos;
            _currentBatHeadSpeedMs = delta.magnitude / fixedDt;
            forwardVelZ = delta.z / fixedDt;
        }
        _prevSweetSpotWorldPos = currSweetSpotWorld;

        // Subtle VR Swing Assist: ONLY active during forward swings (forwardVelZ > 0.5 m/s),
        // completely disabled during backlift (forwardVelZ < 0), and rotation clamped to max +/-12 deg!
        bool isEasy = CricketGameManager.Instance != null && CricketGameManager.Instance.IsEasyMode;
        float activeMinSwingSpeed = isEasy ? 2.0f : minAssistSwingSpeed;
        if (enableSubtleSwingAssist && _currentBatHeadSpeedMs > activeMinSwingSpeed && forwardVelZ > 0.5f)
        {
            Quaternion unassistedRot = targetRot;
            ApplySubtleSwingAssist(ref targetPos, ref targetRot, isEasy);
            targetRot = Quaternion.RotateTowards(unassistedRot, targetRot, 12.0f);
        }

        // Enforce shortest-arc quaternion hemisphere so Slerp never spins 180 deg
        if (Quaternion.Dot(_rb.rotation, targetRot) < 0f)
        {
            targetRot = new Quaternion(-targetRot.x, -targetRot.y, -targetRot.z, -targetRot.w);
        }

        // Zero-jitter physics follow via MovePosition / MoveRotation (ContinuousDynamic + Interpolate)
        float t = Mathf.Clamp01(followSmoothFactor);
        Vector3 nextPos = Vector3.Lerp(_rb.position, targetPos, t);
        Quaternion nextRot = Quaternion.Slerp(_rb.rotation, targetRot, t);
        _rb.MovePosition(nextPos);
        _rb.MoveRotation(nextRot);
    }

    private void ApplySubtleSwingAssist(ref Vector3 targetPos, ref Quaternion targetRot, bool isEasy)
    {
        BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        if (balls == null || balls.Length == 0) return;

        float activeRadius = isEasy ? 0.30f : maxAssistRadius;
        float activeLerp = isEasy ? 0.55f : assistLerpFactor;

        Vector3 sweetSpotTargetWorld = targetPos + (targetRot * sweetSpotLocalOffset);
        BallPhysics bestBall = null;
        float bestDist = activeRadius;

        for (int i = 0; i < balls.Length; i++)
        {
            BallPhysics b = balls[i];
            if (b == null || !b.gameObject.activeInHierarchy || b.Rb == null || b.Rb.isKinematic) continue;
            // Only assist incoming balls traveling toward the batsman within 0.6m of the batting crease
            if (b.Rb.linearVelocity.z >= -2.0f) continue;
            if (Mathf.Abs(b.Rb.position.z - battingCreaseZ) > assistCreaseWindowMeters) continue;

            float d = Vector3.Distance(sweetSpotTargetWorld, b.Rb.position);
            if (d <= bestDist)
            {
                bestDist = d;
                bestBall = b;
            }
        }

        if (bestBall != null)
        {
            // Gently align the sweet-spot plane with the ball's arrival height/position
            Vector3 desiredDelta = bestBall.Rb.position - sweetSpotTargetWorld;
            // Emphasize vertical & lateral alignment without warping depth excessively
            Vector3 clampedDelta = new Vector3(desiredDelta.x * 0.75f, desiredDelta.y, desiredDelta.z * 0.35f);
            clampedDelta = Vector3.ClampMagnitude(clampedDelta, activeRadius);
            targetPos += clampedDelta * activeLerp;

            // Gently bias the flat blade face normal toward the bowler (+Z) during forward swing (clamped to +/-12 deg)
            Vector3 currentUp = targetRot * Vector3.up;
            Vector3 bowlerPlaneForward = Vector3.ProjectOnPlane(Vector3.forward, currentUp);
            if (bowlerPlaneForward.sqrMagnitude > 0.01f)
            {
                Quaternion idealFaceRot = Quaternion.LookRotation(bowlerPlaneForward.normalized, currentUp);
                targetRot = Quaternion.Slerp(targetRot, idealFaceRot, activeLerp * 0.45f);
            }
        }
    }

    private void ResolveTopAndBottomHands(Transform handA, Transform handB, out Transform topHand, out Transform bottomHand)
    {
        bool aIsLeft = IsLeftHandTransform(handA);
        bool bIsLeft = IsLeftHandTransform(handB);

        // In right-handed batting stance: Left hand is Top, Right hand is Bottom (reversed if left-handed)
        var rig = FindAnyObjectByType<VRCricketPlayerRig>();
        bool leftHandedStance = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;

        if (aIsLeft != bIsLeft)
        {
            bool aShouldBeTop = leftHandedStance ? !aIsLeft : aIsLeft;
            topHand = aShouldBeTop ? handA : handB;
            bottomHand = aShouldBeTop ? handB : handA;
            return;
        }

        // Fallback: whichever hand is physically higher is the top hand
        if (handA.position.y >= handB.position.y)
        {
            topHand = handA;
            bottomHand = handB;
        }
        else
        {
            topHand = handB;
            bottomHand = handA;
        }
    }

    private bool IsLeftHandTransform(Transform t)
    {
        Transform cur = t;
        while (cur != null)
        {
            if (cur.name.Contains("Left")) return true;
            if (cur.name.Contains("Right")) return false;
            cur = cur.parent;
        }
        return false;
    }

    /// <summary>
    /// Summons the bat to BOTH hands in comfortable two-handed sticky-hold mode
    /// (or toggles back to crease stand if already sticky-held).
    /// </summary>
    public void EquipOrSummonBat()
    {
        if (_stickyTopHand != null)
        {
            _stickyTopHand = null;
            _stickyBottomHand = null;
            ApplyRestingState();
            return;
        }

        if (_primaryInteractor == null)
        {
            Transform leftHand = FindControllerTransform("Left");
            Transform rightHand = FindControllerTransform("Right");

            if (leftHand != null && rightHand != null)
            {
                var rig = FindAnyObjectByType<VRCricketPlayerRig>();
                bool leftHandedStance = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;
                _stickyTopHand = leftHandedStance ? rightHand : leftHand;
                _stickyBottomHand = leftHandedStance ? leftHand : rightHand;
                _rb.isKinematic = false;
                _rb.useGravity = false;
                UpdateGloveHandsVisibility();
                return;
            }

            Transform singleHand = rightHand != null ? rightHand : leftHand;
            if (singleHand != null)
            {
                _stickyTopHand = singleHand;
                _stickyBottomHand = null;
                _rb.isKinematic = false;
                _rb.useGravity = false;
                UpdateGloveHandsVisibility();
                return;
            }
        }

        ApplyRestingState();
        UpdateGloveHandsVisibility();
    }

    /// <summary>
    /// Parks the bat cleanly on the Dressing Room rack with physics & colliders disabled
    /// so the player's hands are free while inside the Pavilion.
    /// </summary>
    public void ParkBatInPavilionRack(Vector3 rackPos, Quaternion rackRot)
    {
        _stickyTopHand = null;
        _stickyBottomHand = null;

        if (_rb != null)
        {
            _rb.useGravity = false;
            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.isKinematic = true;
        }

        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            c.enabled = false;
        }

        transform.SetPositionAndRotation(rackPos, rackRot);
        UpdateGloveHandsVisibility();
    }

    /// <summary>
    /// Auto-equips the bat cleanly into the player's dominant VR hand (RightHand for RH, LeftHand for LH)
    /// with ContinuousDynamic physics, 25-deg wrist tilt, 0.6/0.1s haptic pulse, and leather-grip SFX.
    /// </summary>
    public void EquipInDominantHand(bool playFeedback = true)
    {
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
        {
            c.enabled = true;
        }

        if (_rb != null)
        {
            _rb.isKinematic = false;
            _rb.useGravity = false;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        var rig = FindAnyObjectByType<VRCricketPlayerRig>();
        bool leftHanded = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;

        Transform dominantHand = FindControllerTransform(leftHanded ? "Left" : "Right");
        if (dominantHand == null)
        {
            dominantHand = FindControllerTransform(leftHanded ? "Right" : "Left");
        }

        if (dominantHand != null)
        {
            _stickyTopHand = dominantHand;
            _stickyBottomHand = null;

            Quaternion targetRot = dominantHand.rotation * Quaternion.Euler(ergonomicAttachPitch, 0f, 0f);
            Vector3 attachOffset = primaryAttachTop != null ? primaryAttachTop.localPosition : new Vector3(0f, 0.80f, 0f);
            Vector3 targetPos = dominantHand.position - (targetRot * attachOffset);
            transform.SetPositionAndRotation(targetPos, targetRot);
            if (_rb != null)
            {
                _rb.position = targetPos;
                _rb.rotation = targetRot;
            }
        }

        UpdateGloveHandsVisibility();

        if (playFeedback)
        {
            SendDominantGripHaptic(leftHanded ? UnityEngine.XR.XRNode.LeftHand : UnityEngine.XR.XRNode.RightHand, 0.6f, 0.1f);
            PlayLeatherGripSnapSfx();
        }
    }

    private static void SendDominantGripHaptic(UnityEngine.XR.XRNode node, float amplitude, float duration)
    {
        var devices = new System.Collections.Generic.List<UnityEngine.XR.InputDevice>();
        UnityEngine.XR.InputDevices.GetDevicesAtXRNode(node, devices);
        foreach (var dev in devices)
        {
            if (dev.isValid && dev.TryGetHapticCapabilities(out var caps) && caps.supportsImpulse)
            {
                dev.SendHapticImpulse(0u, amplitude, duration);
            }
        }
    }

    private void PlayLeatherGripSnapSfx()
    {
        AudioSource src = GetComponent<AudioSource>();
        if (src == null) src = gameObject.AddComponent<AudioSource>();

        const int sr = 22050;
        const float dur = 0.09f;
        int len = Mathf.RoundToInt(sr * dur);
        float[] data = new float[len];
        System.Random rng = new System.Random(771);
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)len;
            float env = Mathf.Exp(-t * 28f);
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp = Mathf.Lerp(lp, white, 0.25f);
            float thump = Mathf.Sin(2f * Mathf.PI * 145f * t) * 0.45f;
            data[i] = (lp * 0.55f + thump) * env * 0.75f;
        }
        AudioClip clip = AudioClip.Create("LeatherGripSnap", len, 1, sr, false);
        clip.SetData(data, 0);
        src.PlayOneShot(clip, 0.75f);
    }

    private Transform FindControllerTransform(string sideKeyword)
    {
        NearFarInteractor[] nearFar = FindObjectsByType<NearFarInteractor>(FindObjectsSortMode.None);
        foreach (var nfi in nearFar)
        {
            Transform cur = nfi.transform;
            while (cur != null)
            {
                if (cur.name.Contains(sideKeyword)) return nfi.transform;
                cur = cur.parent;
            }
        }
        return null;
    }
}
