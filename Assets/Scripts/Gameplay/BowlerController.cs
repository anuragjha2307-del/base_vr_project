using System.Collections;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Controls fast bowler animation states (Idle, Run-up, Delivery Stride, Release, Follow-through).
/// Supports both Mecanim Animator and fully procedural motion (run-up, windmill arm rotation, follow-through).
/// </summary>
public class BowlerController : MonoBehaviour
{
    public enum BowlerStyle
    {
        RightArmFast,
        RightArmSpin,
        LeftArmSpin
    }

    [Header("Bowler Style (Fast vs Spin)")]
    public BowlerStyle bowlerStyle = BowlerStyle.RightArmFast;
    public bool IsSpinBowler => bowlerStyle != BowlerStyle.RightArmFast;

    [Header("Dependencies")]
    public BallSpawner ballSpawner;
    public Transform bowlerVisualRoot;
    public Transform torsoPivot;
    public Transform headPivot;
    public Transform bowlingArmPivot;
    public Transform bowlingElbowPivot;
    public Transform bowlingWristPivot;
    public Transform nonBowlingArmPivot;
    public Transform nonBowlingElbowPivot;
    public Transform leftLegTransform;
    public Transform leftKneePivot;
    public Transform rightLegTransform;
    public Transform rightKneePivot;

    [Header("Delivery Loop & Controls")]
    [Tooltip("If enabled, automatically bowls every interval seconds")]
    public bool autoRepeatDeliveries = true;
    public float deliveryInterval = 15.0f;
    public KeyCode manualBowlKey = KeyCode.Space;

    [Header("Run-Up Settings")]
    [Tooltip("Start position at bowler's mark (e.g. Z = 28m)")]
    public Vector3 bowlerMarkPosition = new Vector3(0.5f, 0f, 28.0f);
    [Tooltip("Delivery crease position where bowler leaps and plants front foot (e.g. Z = 20.2m)")]
    public Vector3 deliveryCreasePosition = new Vector3(0.5f, 0f, 20.2f);
    [Tooltip("Follow-through end position outside the pitch danger area")]
    public Vector3 followThroughPosition = new Vector3(1.4f, 0f, 17.5f);
    public float runUpSpeed = 6.5f;

    [Header("Animation Parameters (If using Mecanim)")]
    public string runUpTrigger = "StartRunUp";
    public string idleTrigger = "ReturnToMark";

    private Animator _animator;
    private BowlerAnimationSync _animSync;
    private bool _isBowling = false;
    private Coroutine _bowlingCoroutine;

    public bool IsBowling => _isBowling;

    private void Awake()
    {
        _animator = GetComponentInChildren<Animator>();
        _animSync = GetComponent<BowlerAnimationSync>();
        if (_animSync == null) _animSync = gameObject.AddComponent<BowlerAnimationSync>();
        if (ballSpawner == null) ballSpawner = GetComponent<BallSpawner>();
        _animSync.animator = _animator;
        _animSync.ballSpawner = ballSpawner;

        if (transform.position.z < 25f && bowlerMarkPosition.z > 25f)
        {
            transform.position = bowlerMarkPosition;
        }
    }

    private void Start()
    {
        if (ballSpawner != null)
        {
            if (_animSync != null)
            {
                _animSync.PrepareDeliverySync(IsSpinBowler);
            }
            else
            {
                ballSpawner.PrepareBallInHand();
            }
        }

        if (autoRepeatDeliveries)
        {
            StartCoroutine(AutoBowlingLoopRoutine());
        }
    }

    private void Update()
    {
        bool spaceTriggered = false;

#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            spaceTriggered = true;
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(manualBowlKey))
        {
            spaceTriggered = true;
        }
#endif

        if (spaceTriggered && !_isBowling)
        {
            StartDelivery();
        }
    }

    private IEnumerator AutoBowlingLoopRoutine()
    {
        yield return new WaitForSeconds(1.5f); // Brief initial delay on start

        while (true)
        {
            // Never start next ball while batsman is walking out, match finished/simulating, DRS active, keeper returning, or fielders jogging
            while ((PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive) ||
                   (MatchModeManager.Instance != null && (MatchModeManager.Instance.IsMatchFinished || MatchModeManager.Instance.IsSimulatingInnings)) ||
                   (ThirdUmpireDRSManager.Instance != null && ThirdUmpireDRSManager.Instance.isDRSReviewActive) ||
                   (WicketKeeperController.Instance != null && WicketKeeperController.Instance.IsReturningBallToBowler) ||
                   (FieldingManager.Instance != null && !FieldingManager.Instance.AreAllFieldersSet()))
            {
                yield return null;
            }

            if (!_isBowling)
            {
                StartDelivery();
            }
            yield return new WaitForSeconds(deliveryInterval);
        }
    }

    public void CycleBowlerStyle()
    {
        BowlerStyle next = bowlerStyle switch
        {
            BowlerStyle.RightArmFast => BowlerStyle.RightArmSpin,
            BowlerStyle.RightArmSpin => BowlerStyle.LeftArmSpin,
            _ => BowlerStyle.RightArmFast
        };
        SetBowlerStyle(next);
    }

    public void SetBowlerStyle(BowlerStyle style)
    {
        bowlerStyle = style;

        if (style == BowlerStyle.RightArmFast)
        {
            // Fast Bowler: 14.0m behind PoppingCrease_Bowler (18.90m -> 32.90m), +/-0.65m Over/Round angle, 6.8 m/s
            bowlerMarkPosition = new Vector3(0.65f, 0f, 32.90f);
            deliveryCreasePosition = new Vector3(0.65f, 0f, 19.35f); // Front foot plants cleanly behind PoppingCrease_Bowler (18.90m)
            followThroughPosition = new Vector3(1.55f, 0f, 16.0f);
            runUpSpeed = 6.8f;
            if (bowlerVisualRoot != null) bowlerVisualRoot.localScale = Vector3.one;

            if (ballSpawner != null)
            {
                ballSpawner.deliverySpeedKmh = 140f;
                ballSpawner.swingType = BallSpawner.SwingType.Outswing;
            }
        }
        else if (style == BowlerStyle.RightArmSpin)
        {
            // Spin Bowler: 5.0m behind PoppingCrease_Bowler (18.90m -> 23.90m), 3.5 m/s rhythmic approach
            bowlerMarkPosition = new Vector3(0.55f, 0f, 23.90f);
            deliveryCreasePosition = new Vector3(0.55f, 0f, 19.35f);
            followThroughPosition = new Vector3(1.05f, 0f, 18.0f);
            runUpSpeed = 3.5f;
            if (bowlerVisualRoot != null) bowlerVisualRoot.localScale = Vector3.one;

            if (ballSpawner != null)
            {
                ballSpawner.deliverySpeedKmh = 86f;
                ballSpawner.swingType = BallSpawner.SwingType.OffSpin;
            }
        }
        else
        {
            // Left-Arm Spin around the wicket (5.0m approach @ 3.5 m/s)
            bowlerMarkPosition = new Vector3(-0.65f, 0f, 23.90f);
            deliveryCreasePosition = new Vector3(-0.65f, 0f, 19.35f);
            followThroughPosition = new Vector3(-1.15f, 0f, 18.0f);
            runUpSpeed = 3.5f;
            if (bowlerVisualRoot != null) bowlerVisualRoot.localScale = new Vector3(-1f, 1f, 1f);

            if (ballSpawner != null)
            {
                ballSpawner.deliverySpeedKmh = 88f;
                ballSpawner.swingType = BallSpawner.SwingType.OffSpin;
            }
        }

        if (!_isBowling)
        {
            transform.position = bowlerMarkPosition;
            if (ballSpawner != null) ballSpawner.PrepareBallInHand();
        }
    }

    /// <summary>
    /// Starts the bowler's run-up and delivery sequence.
    /// </summary>
    [ContextMenu("Bowl Ball Now")]
    public void StartDelivery()
    {
        if (_isBowling) return;
        if (MatchModeManager.Instance != null && (MatchModeManager.Instance.IsMatchFinished || MatchModeManager.Instance.IsSimulatingInnings)) return;
        if (WicketKeeperController.Instance != null && WicketKeeperController.Instance.IsReturningBallToBowler) return;

        if (ThirdUmpireDRSManager.Instance != null)
        {
            ThirdUmpireDRSManager.Instance.ForceCloseDRSOverlay();
        }

        _isBowling = true;
        if (CrowdAudioManager.Instance != null)
        {
            CrowdAudioManager.Instance.OnBowlerRunUp();
        }
        if (ballSpawner != null)
        {
            if (BowlerAIAgent.Instance != null && BowlerAIAgent.Instance.aiEnabled)
            {
                BowlerAIAgent.Instance.PlanAndApplyNextDelivery(ballSpawner, this);
            }
            if (FieldingManager.Instance != null)
            {
                FieldingManager.Instance.OnBowlerPlanSelected(IsSpinBowler, ballSpawner.deliveryLength, ballSpawner.swingType);
            }
            if (_animSync != null)
            {
                _animSync.PrepareDeliverySync(IsSpinBowler);
            }
            else
            {
                ballSpawner.PrepareBallInHand();
            }
        }

        // Hold bowler at top of mark until all 9 fielders & Wicket Keeper are settled in ReadyStance (MCC Rule)
        if (_bowlingCoroutine != null) StopCoroutine(_bowlingCoroutine);
        _bowlingCoroutine = StartCoroutine(WaitForFieldersThenDeliverRoutine());
    }

    private IEnumerator WaitForFieldersThenDeliverRoutine()
    {
        float waitTimer = 0f;
        while (FieldingManager.Instance != null && !FieldingManager.Instance.AreAllFieldersSet() && waitTimer < 5.0f)
        {
            waitTimer += Time.deltaTime;
            yield return null;
        }

        if (CrowdAudioManager.Instance != null)
        {
            CrowdAudioManager.Instance.OnBowlerRunUp();
        }

        if (_animator != null && _animator.runtimeAnimatorController != null)
        {
            _animator.SetTrigger(runUpTrigger);
        }
        else
        {
            yield return StartCoroutine(IsSpinBowler ? ProceduralSpinDeliveryRoutine() : ProceduralDeliveryRoutine());
        }
    }

    /// <summary>
    /// Procedural fast bowling kinematics: Run-up sprint -> Front foot plant -> 360 Windmill arm -> Release -> Follow-through -> Return to mark.
    /// </summary>
    private IEnumerator ProceduralDeliveryRoutine()
    {
        // 1. Position at Bowler's Mark
        transform.position = bowlerMarkPosition;
        transform.rotation = Quaternion.Euler(0f, 180f, 0f); // Facing batsman

        if (bowlingArmPivot != null)
        {
            bowlingArmPivot.localRotation = Quaternion.Euler(20f, 0f, 0f);
        }

        // 2. Phase 1 & 2: Short Stuttering Walk-In (7-8 steps) -> Rigid Straight-Arm Leap & Load-Up
        float distance = Vector3.Distance(bowlerMarkPosition, deliveryCreasePosition);
        float runDuration = Mathf.Max(1.45f, distance / runUpSpeed);
        if (TemporalOcclusionManager.Instance != null)
        {
            TemporalOcclusionManager.Instance.NotifyRunUpStarted(runDuration + 0.135f);
        }
        float elapsed = 0f;

        while (elapsed < runDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / runDuration);

            // Slow, upright robotic walk-in for first 40%, then rapid high-frequency stutter steps
            float posT = Mathf.Pow(t, 1.75f);
            transform.position = Vector3.Lerp(bowlerMarkPosition, deliveryCreasePosition, posT);

            float stepFreq = Mathf.Lerp(7.5f, 22f, t);
            float verticalBob = Mathf.Abs(Mathf.Sin(elapsed * stepFreq)) * Mathf.Lerp(0.025f, 0.065f, t);

            if (t >= 0.72f)
            {
                // Phase 2 Leap: upward gather arc before front-foot plant
                float loadT = (t - 0.72f) / 0.28f;
                verticalBob += Mathf.Sin(loadT * Mathf.PI) * 0.14f;
            }

            if (bowlerVisualRoot != null)
            {
                bowlerVisualRoot.localPosition = new Vector3(0f, verticalBob, 0f);
            }
            if (torsoPivot != null)
            {
                torsoPivot.localRotation = Quaternion.Euler(Mathf.Lerp(4f, 12f, t), 0f, 0f);
            }
            if (headPivot != null)
            {
                headPivot.localRotation = Quaternion.Euler(Mathf.Lerp(-3f, -10f, t), 0f, 0f);
            }

            // Running legs + knee bend
            float legPhase = Mathf.Sin(elapsed * stepFreq);
            float strideAmp = Mathf.Lerp(14f, 38f, t);
            if (leftLegTransform != null && rightLegTransform != null)
            {
                leftLegTransform.localRotation = Quaternion.Euler(legPhase * strideAmp, 0f, 0f);
                rightLegTransform.localRotation = Quaternion.Euler(-legPhase * strideAmp, 0f, 0f);
            }
            if (leftKneePivot != null && rightKneePivot != null)
            {
                leftKneePivot.localRotation = Quaternion.Euler(Mathf.Max(0f, -legPhase) * 38f, 0f, 0f);
                rightKneePivot.localRotation = Quaternion.Euler(Mathf.Max(0f, legPhase) * 38f, 0f, 0f);
            }

            if (t < 0.72f)
            {
                float armPump = Mathf.Sin(elapsed * (stepFreq * 0.5f)) * 10f;
                if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(-160f + armPump, 0f, 0f);
                if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.Euler(45f, 0f, 0f);
                if (nonBowlingArmPivot != null) nonBowlingArmPivot.localRotation = Quaternion.Euler(-22f - armPump, 0f, 0f);
                if (nonBowlingElbowPivot != null) nonBowlingElbowPivot.localRotation = Quaternion.Euler(55f, 0f, 0f);
            }
            else
            {
                // Phase 2 Load-Up: BOTH arms completely straight (0 deg elbow) and extended skyward/back
                float loadT = (t - 0.72f) / 0.28f;
                if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(Mathf.Lerp(-160f, -115f, loadT), 0f, -6f * loadT);
                if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.Euler(Mathf.Lerp(45f, -4f, loadT), 0f, 0f);
                if (nonBowlingArmPivot != null) nonBowlingArmPivot.localRotation = Quaternion.Euler(Mathf.Lerp(-22f, -152f, loadT), 0f, -10f * loadT);
                if (nonBowlingElbowPivot != null) nonBowlingElbowPivot.localRotation = Quaternion.Euler(Mathf.Lerp(55f, 0f, loadT), 0f, 0f);
            }

            yield return null;
        }

        // 3. Phase 3: Wide Braced Delivery Stride (100% Rigid Front Leg) + Hyper-Extended Stiff-Arm Release
        if (bowlerVisualRoot != null)
        {
            bowlerVisualRoot.localPosition = new Vector3(0f, -0.08f, 0f);
        }
        if (leftLegTransform != null && rightLegTransform != null)
        {
            leftLegTransform.localRotation = Quaternion.Euler(-34f, 0f, 0f);
            rightLegTransform.localRotation = Quaternion.Euler(40f, 0f, 0f);
        }
        if (leftKneePivot != null && rightKneePivot != null)
        {
            // 100% locked rigid front leg absorbing full impact
            leftKneePivot.localRotation = Quaternion.Euler(0f, 0f, 0f);
            rightKneePivot.localRotation = Quaternion.Euler(26f, 0f, 0f);
        }

        float armElapsed = 0f;
        float armDuration = 0.24f;
        bool hasReleased = false;

        while (armElapsed < armDuration)
        {
            armElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(armElapsed / armDuration);

            if (torsoPivot != null)
            {
                torsoPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(16f, -18f, -16f),
                    Quaternion.Euler(34f, 10f, -20f), t);
            }
            if (headPivot != null)
            {
                headPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(-14f, 16f, 14f),
                    Quaternion.Euler(-26f, -8f, 18f), t);
            }
            if (nonBowlingArmPivot != null)
            {
                nonBowlingArmPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(-152f, 0f, -10f),
                    Quaternion.Euler(24f, 18f, 14f), t);
            }
            if (nonBowlingElbowPivot != null)
            {
                nonBowlingElbowPivot.localRotation = Quaternion.Euler(Mathf.Lerp(0f, 82f, t), 0f, 0f);
            }

            // 100% locked hyper-extended stiff bowling arm (-6 deg elbow) whipping over the top (-115 -> 0 -> +125)
            float currentArmAngle = Mathf.Lerp(-115f, 125f, t);
            if (bowlingArmPivot != null)
            {
                bowlingArmPivot.localRotation = Quaternion.Euler(currentArmAngle, 0f, -8f);
            }
            if (bowlingElbowPivot != null)
            {
                bowlingElbowPivot.localRotation = Quaternion.Euler(-6f, 0f, 0f);
            }
            if (bowlingWristPivot != null)
            {
                float wristSnap = t < 0.50f ? -22f : Mathf.Lerp(-22f, 28f, (t - 0.50f) / 0.25f);
                bowlingWristPivot.localRotation = Quaternion.Euler(wristSnap, 0f, 0f);
            }

            // Release at exact 12 o'clock apex (currentArmAngle == 0 deg -> t ~ 0.48 on -115..+125)
            if (!hasReleased && currentArmAngle >= 0f)
            {
                hasReleased = true;
                AnimEvent_ReleaseBall();
            }

            yield return null;
        }

        if (!hasReleased)
        {
            AnimEvent_ReleaseBall();
        }

        // 4. Phase 4: Follow-Through Stride (1.5s off to the side of the pitch before resetting to mark)
        float followElapsed = 0f;
        float followDuration = 1.50f;
        Vector3 releaseCreasePos = transform.position;

        while (followElapsed < followDuration)
        {
            followElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(followElapsed / followDuration);
            transform.position = Vector3.Lerp(releaseCreasePos, followThroughPosition, Mathf.SmoothStep(0f, 1f, t));

            float foldCurve = Mathf.Sin(Mathf.Min(1f, t * 1.35f) * Mathf.PI * 0.5f);
            if (torsoPivot != null)
            {
                torsoPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(34f, 10f, -20f),
                    Quaternion.Euler(54f, -18f, -12f), foldCurve);
            }
            if (bowlingArmPivot != null)
            {
                bowlingArmPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(125f, 0f, -8f),
                    Quaternion.Euler(142f, -24f, 22f), foldCurve);
            }
            yield return null;
        }

        // 5. Rest / Reset back to Mark
        yield return new WaitForSeconds(1.5f);

        transform.position = bowlerMarkPosition;
        if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(-165f, 0f, 0f);
        if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.identity;
        if (bowlingWristPivot != null) bowlingWristPivot.localRotation = Quaternion.identity;
        if (nonBowlingArmPivot != null) nonBowlingArmPivot.localRotation = Quaternion.identity;
        if (nonBowlingElbowPivot != null) nonBowlingElbowPivot.localRotation = Quaternion.identity;
        if (torsoPivot != null) torsoPivot.localRotation = Quaternion.identity;
        if (headPivot != null) headPivot.localRotation = Quaternion.identity;
        if (leftLegTransform != null) leftLegTransform.localRotation = Quaternion.identity;
        if (rightLegTransform != null) rightLegTransform.localRotation = Quaternion.identity;
        if (leftKneePivot != null) leftKneePivot.localRotation = Quaternion.identity;
        if (rightKneePivot != null) rightKneePivot.localRotation = Quaternion.identity;
        if (bowlerVisualRoot != null)
        {
            bowlerVisualRoot.localPosition = Vector3.zero;
        }

        if (ballSpawner != null)
        {
            if (_animSync != null)
            {
                _animSync.PrepareDeliverySync(IsSpinBowler);
            }
            else
            {
                ballSpawner.PrepareBallInHand();
            }
        }

        _isBowling = false;
    }

    /// <summary>
    /// Procedural Spin Bowling kinematics: Smooth 4-step walk-in -> Side-on coil -> Round-arm wrist-spin flick -> Upright pivot follow-through.
    /// </summary>
    private IEnumerator ProceduralSpinDeliveryRoutine()
    {
        transform.position = bowlerMarkPosition;
        transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        float distance = Vector3.Distance(bowlerMarkPosition, deliveryCreasePosition);
        float walkDuration = Mathf.Max(0.95f, distance / Mathf.Max(2.5f, runUpSpeed));
        if (TemporalOcclusionManager.Instance != null)
        {
            TemporalOcclusionManager.Instance.NotifyRunUpStarted(walkDuration + 0.16f);
        }

        // 1. Smooth Rhythmic Spin Walk-In (hands cupped together near chest)
        float elapsed = 0f;
        while (elapsed < walkDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / walkDuration);

            transform.position = Vector3.Lerp(bowlerMarkPosition, deliveryCreasePosition, Mathf.SmoothStep(0f, 1f, t));

            float stepFreq = 10f;
            float bob = Mathf.Abs(Mathf.Sin(elapsed * stepFreq)) * 0.035f;
            if (bowlerVisualRoot != null) bowlerVisualRoot.localPosition = new Vector3(0f, bob, 0f);

            // Coil side-on in final 30% of walk-in
            float coilT = t > 0.70f ? (t - 0.70f) / 0.30f : 0f;
            if (torsoPivot != null) torsoPivot.localRotation = Quaternion.Euler(6f, Mathf.Lerp(0f, -52f, coilT), 0f);
            if (headPivot != null) headPivot.localRotation = Quaternion.Euler(-4f, Mathf.Lerp(0f, 48f, coilT), 0f);

            float legPhase = Mathf.Sin(elapsed * stepFreq);
            if (leftLegTransform != null && rightLegTransform != null)
            {
                leftLegTransform.localRotation = Quaternion.Euler(legPhase * 22f, 0f, 0f);
                rightLegTransform.localRotation = Quaternion.Euler(-legPhase * 22f, 0f, 0f);
            }
            if (leftKneePivot != null && rightKneePivot != null)
            {
                leftKneePivot.localRotation = Quaternion.Euler(Mathf.Max(0f, -legPhase) * 28f, 0f, 0f);
                rightKneePivot.localRotation = Quaternion.Euler(Mathf.Max(0f, legPhase) * 28f, 0f, 0f);
            }

            if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(Mathf.Lerp(-45f, -125f, coilT), 0f, -18f * coilT);
            if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.Euler(Mathf.Lerp(82f, 18f, coilT), 0f, 0f);
            if (nonBowlingArmPivot != null) nonBowlingArmPivot.localRotation = Quaternion.Euler(Mathf.Lerp(-38f, -95f, coilT), 0f, 0f);
            if (nonBowlingElbowPivot != null) nonBowlingElbowPivot.localRotation = Quaternion.Euler(78f, 0f, 0f);

            yield return null;
        }

        // 2. Side-On Spin Pivot & Round-Arm Wrist Flick Release
        if (leftLegTransform != null && rightLegTransform != null)
        {
            leftLegTransform.localRotation = Quaternion.Euler(-24f, 0f, 0f);
            rightLegTransform.localRotation = Quaternion.Euler(26f, 0f, 0f);
        }
        if (leftKneePivot != null && rightKneePivot != null)
        {
            leftKneePivot.localRotation = Quaternion.Euler(14f, 0f, 0f);
            rightKneePivot.localRotation = Quaternion.Euler(20f, 0f, 0f);
        }

        float spinArmDuration = 0.28f;
        float armElapsed = 0f;
        bool hasReleased = false;

        while (armElapsed < spinArmDuration)
        {
            armElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(armElapsed / spinArmDuration);

            // Uncoil hips & shoulders smoothly toward batsman
            if (torsoPivot != null)
            {
                torsoPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(8f, -52f, -8f),
                    Quaternion.Euler(18f, 22f, -10f), t);
            }
            if (headPivot != null)
            {
                headPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(-6f, 48f, 6f),
                    Quaternion.Euler(-14f, -18f, 8f), t);
            }
            if (nonBowlingArmPivot != null)
            {
                nonBowlingArmPivot.localRotation = Quaternion.Lerp(
                    Quaternion.Euler(-95f, 0f, 0f),
                    Quaternion.Euler(18f, 25f, 12f), t);
            }

            // Round-arm spin arc (-125 -> 0 -> +115) with sharp wrist-spin imparting revs
            float armAngle = Mathf.Lerp(-125f, 115f, t);
            if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(armAngle, 0f, -20f);
            if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.Euler(12f, 0f, 0f);
            if (bowlingWristPivot != null)
            {
                float wristTwist = Mathf.Lerp(-30f, 45f, t);
                bowlingWristPivot.localRotation = Quaternion.Euler(wristTwist, 35f * t, 0f);
            }

            // Release at exact 12 o'clock apex (armAngle == 0 deg) for clear flighted wrist-spin read
            if (!hasReleased && armAngle >= 0f)
            {
                hasReleased = true;
                AnimEvent_ReleaseBall();
            }

            yield return null;
        }

        if (!hasReleased) AnimEvent_ReleaseBall();

        // 3. Balanced Upright Spin Follow-Through
        float followElapsed = 0f;
        float followDuration = 0.75f;
        Vector3 releasePos = transform.position;
        while (followElapsed < followDuration)
        {
            followElapsed += Time.deltaTime;
            float t = Mathf.Clamp01(followElapsed / followDuration);
            transform.position = Vector3.Lerp(releasePos, followThroughPosition, Mathf.SmoothStep(0f, 1f, t));
            yield return null;
        }

        yield return new WaitForSeconds(1.2f);

        transform.position = bowlerMarkPosition;
        if (bowlingArmPivot != null) bowlingArmPivot.localRotation = Quaternion.Euler(-165f, 0f, 0f);
        if (bowlingElbowPivot != null) bowlingElbowPivot.localRotation = Quaternion.identity;
        if (bowlingWristPivot != null) bowlingWristPivot.localRotation = Quaternion.identity;
        if (nonBowlingArmPivot != null) nonBowlingArmPivot.localRotation = Quaternion.identity;
        if (nonBowlingElbowPivot != null) nonBowlingElbowPivot.localRotation = Quaternion.identity;
        if (torsoPivot != null) torsoPivot.localRotation = Quaternion.identity;
        if (headPivot != null) headPivot.localRotation = Quaternion.identity;
        if (leftLegTransform != null) leftLegTransform.localRotation = Quaternion.identity;
        if (rightLegTransform != null) rightLegTransform.localRotation = Quaternion.identity;
        if (leftKneePivot != null) leftKneePivot.localRotation = Quaternion.identity;
        if (rightKneePivot != null) rightKneePivot.localRotation = Quaternion.identity;
        if (bowlerVisualRoot != null) bowlerVisualRoot.localPosition = Vector3.zero;

        if (ballSpawner != null) ballSpawner.PrepareBallInHand();
        _isBowling = false;
    }

    /// <summary>
    /// Mecanim Animation Event / Procedural hook placed at the exact ball release frame.
    /// </summary>
    public void AnimEvent_ReleaseBall()
    {
        if (_animSync != null)
        {
            _animSync.OnBowlerReleaseFrame();
        }
        else if (ballSpawner != null)
        {
            ballSpawner.OnBowlerReleaseEvent();
        }
    }

    public void OnBowlerReleaseFrame()
    {
        AnimEvent_ReleaseBall();
    }

    /// <summary>
    /// Called when follow-through animation completes.
    /// </summary>
    public void AnimEvent_DeliveryCompleted()
    {
        if (_animSync != null) _animSync.EndDeliverySync();
        _isBowling = false;
    }
}
