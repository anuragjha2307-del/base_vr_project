using System.Collections;
using UnityEngine;

/// <summary>
/// Individual AI controller for each of the 9 stadium fielders:
/// - Pre-delivery walk-in (2-3 steps toward batsman) & alert knees-bent ReadyStance
/// - Shortest-angle intercept sprinting (Chasing) or smart cover positioning (BackingUp)
/// - Aerial Catch / Diving Catch ("OUT! CAUGHT BY [Position Name]")
/// - Ground Pickup / Sliding Boundary Stop before the rope
/// - OverarmThrow (deep) or UnderarmFlick (inner circle) to Wicket Keeper or Stumps (Run-Out)
/// - Smooth post-ball jog back to assigned base position
/// </summary>
public class FielderAI : MonoBehaviour
{
    public enum FielderState
    {
        IdleAtMark,
        WalkIn,
        ReadyStance,
        Chasing,
        BackingUp,
        DivingCatch,
        GroundPickup,
        Throwing,
        Celebrating,
        JoggingBack
    }

    [Header("Assignment")]
    public string positionName = "Cover";
    public bool isInnerCircle = true;
    public Vector3 basePosition;
    public FielderState currentState = FielderState.IdleAtMark;

    [Header("Movement & Catch Tuning")]
    public float walkInSpeed = 2.0f;
    public float sprintSpeed = 8.2f;       // 7.5 - 8.5 m/s ball-chasing sprint
    public float jogBackSpeed = 6.2f;      // 5.5 - 6.5 m/s fast tactical repositioning jog
    public float catchReachRadius = 1.25f;
    public float diveCatchRadius = 2.15f;
    public float boundaryRadius = 58.0f;

    public bool IsSettledAtPosition =>
        currentState == FielderState.IdleAtMark ||
        currentState == FielderState.ReadyStance ||
        currentState == FielderState.WalkIn;

    private FielderVisualBuilder.FielderRigRefs _rig;
    private Vector3 _pitchCenter = new Vector3(0f, 0f, 10.06f);
    private Vector3 _strikerCrease = new Vector3(0f, 0f, 0.90f);

    private BallPhysics _targetBall;
    private BallOutcomeTracker _targetBallTracker;
    private float _idleThrottleTimer = 0f;
    private BallPhysics _heldBall;
    private Vector3 _backupTargetPos;
    private float _runCyclePhase = 0f;
    private float _crouchBlend = 0f;
    private float _diveRollDeg = 0f;
    private float _diveHeight = 0f;
    private float _celebrateBlend = 0f;
    private float _throwArmBlend = 0f;
    private float _chaseStartTime = -10f;
    private Coroutine _actionRoutine;

    public void Initialize(string posName, Vector3 startPos, bool innerCircle, int playerIndex, FielderVisualBuilder.PlayerAppearance appearance)
    {
        positionName = posName;
        basePosition = startPos;
        isInnerCircle = innerCircle;

        transform.position = startPos;
        FaceTarget(_strikerCrease, 100f);

        _rig = FielderVisualBuilder.BuildFielder(transform, playerIndex, appearance);

        // CapsuleCollider so VR controller laser pointer can easily select this fielder from the crease
        CapsuleCollider selCol = gameObject.AddComponent<CapsuleCollider>();
        selCol.center = new Vector3(0f, 1.0f, 0f);
        selCol.radius = 0.65f;
        selCol.height = 2.1f;
        selCol.isTrigger = true;
    }

    public void UpdateBasePosition(Vector3 newBasePos, bool snapIfIdle, string newPosName = null, bool? newInnerCircle = null)
    {
        basePosition = newBasePos;
        if (!string.IsNullOrEmpty(newPosName)) positionName = newPosName;
        if (newInnerCircle.HasValue) isInnerCircle = newInnerCircle.Value;

        if (snapIfIdle && (currentState == FielderState.IdleAtMark || currentState == FielderState.ReadyStance))
        {
            transform.position = basePosition;
            FaceTarget(_strikerCrease, 100f);
        }
        else if (currentState == FielderState.IdleAtMark || currentState == FielderState.ReadyStance || currentState == FielderState.JoggingBack)
        {
            currentState = FielderState.JoggingBack;
        }
    }

    public void CommandCustomPosition(Vector3 customWorldPos)
    {
        basePosition = ClampInsideBoundary(customWorldPos);
        if (currentState != FielderState.Chasing && currentState != FielderState.DivingCatch)
        {
            currentState = FielderState.JoggingBack;
        }
    }

    public void StartPreDeliveryWalkIn()
    {
        if (currentState != FielderState.IdleAtMark && currentState != FielderState.ReadyStance)
            return;

        currentState = FielderState.WalkIn;
    }

    public void AssignChase(BallPhysics ball)
    {
        if (_actionRoutine != null) StopCoroutine(_actionRoutine);
        _targetBall = ball;
        _targetBallTracker = ball != null ? ball.GetComponent<BallOutcomeTracker>() : null;
        _chaseStartTime = Time.time;
        currentState = FielderState.Chasing;
    }

    public void AssignBackup(BallPhysics ball, Vector3 backupPoint)
    {
        if (_actionRoutine != null) StopCoroutine(_actionRoutine);
        _targetBall = ball;
        _targetBallTracker = ball != null ? ball.GetComponent<BallOutcomeTracker>() : null;
        _backupTargetPos = ClampInsideBoundary(backupPoint);
        currentState = FielderState.BackingUp;
    }

    public void ReturnToBaseMark()
    {
        if (currentState == FielderState.Celebrating || currentState == FielderState.Throwing) return;
        _targetBall = null;
        _targetBallTracker = null;
        if (Vector3.Distance(transform.position, basePosition) > 0.35f)
            currentState = FielderState.JoggingBack;
        else
            currentState = FielderState.IdleAtMark;
    }

    public void TriggerTeamCelebration()
    {
        if (currentState == FielderState.Celebrating) return;
        if (_actionRoutine != null) StopCoroutine(_actionRoutine);
        _actionRoutine = StartCoroutine(CelebrationRoutine(1.8f));
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        float moveSpeed = 0f;

        // Throttle idle/ready checks to every 0.1s once crouch blend & run cycle have settled
        if ((currentState == FielderState.IdleAtMark || currentState == FielderState.ReadyStance) && _heldBall == null)
        {
            float targetCrouch = (currentState == FielderState.ReadyStance) ? 1f : 0f;
            if (Mathf.Abs(_crouchBlend - targetCrouch) < 0.005f && _runCyclePhase < 0.01f)
            {
                _idleThrottleTimer += dt;
                if (_idleThrottleTimer < 0.1f) return;
                _idleThrottleTimer = 0f;
                FaceTarget(_strikerCrease, 0.8f);
                return;
            }
        }

        switch (currentState)
        {
            case FielderState.IdleAtMark:
                _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0f, dt * 3f);
                FaceTarget(_strikerCrease, dt * 6f);
                break;

            case FielderState.WalkIn:
                Vector3 walkTarget = basePosition + (_strikerCrease - basePosition).normalized * (isInnerCircle ? 1.8f : 2.6f);
                moveSpeed = MoveTowardPoint(walkTarget, walkInSpeed, dt);
                FaceTarget(_strikerCrease, dt * 8f);
                if (Vector3.Distance(transform.position, walkTarget) < 0.15f)
                {
                    currentState = FielderState.ReadyStance;
                }
                break;

            case FielderState.ReadyStance:
                _crouchBlend = Mathf.MoveTowards(_crouchBlend, 1f, dt * 5f);
                FaceTarget(_strikerCrease, dt * 8f);
                break;

            case FielderState.Chasing:
                _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0.2f, dt * 5f);
                moveSpeed = UpdateChaseAndIntercept(dt);
                break;

            case FielderState.BackingUp:
                _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0.2f, dt * 4f);
                moveSpeed = MoveTowardPoint(_backupTargetPos, sprintSpeed * 0.72f, dt);
                if (_targetBall != null) FaceTarget(_targetBall.transform.position, dt * 8f);
                break;

            case FielderState.JoggingBack:
                _crouchBlend = Mathf.MoveTowards(_crouchBlend, 0f, dt * 4f);
                float activeJog = (CricketGameManager.Instance != null && CricketGameManager.Instance.IsEasyMode) ? 4.0f : jogBackSpeed;
                moveSpeed = MoveTowardPoint(basePosition, activeJog, dt);
                if (Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(basePosition.x, basePosition.z)) <= 0.22f)
                {
                    transform.position = new Vector3(basePosition.x, 0f, basePosition.z);
                    FaceTarget(_strikerCrease, 100f);
                    currentState = FielderState.ReadyStance;
                }
                else
                {
                    // Orient smoothly toward target coordinate while jogging
                    FaceTarget(basePosition, dt * 10f);
                }
                break;
        }

        if (moveSpeed > 0.15f)
        {
            _runCyclePhase += moveSpeed * dt * 2.4f;
        }
        else
        {
            _runCyclePhase = Mathf.Lerp(_runCyclePhase, 0f, dt * 8f);
        }

        UpdateProceduralBodyPose(moveSpeed);

        if (_heldBall != null && _rig.handSocket != null)
        {
            _heldBall.transform.position = _rig.handSocket.position;
        }
    }

    private float UpdateChaseAndIntercept(float dt)
    {
        if (_targetBall == null || !_targetBall.gameObject.activeInHierarchy)
        {
            ReturnToBaseMark();
            return 0f;
        }

        if (_targetBallTracker != null && _targetBallTracker.IsFinalized)
        {
            ReturnToBaseMark();
            return 0f;
        }

        Vector3 ballPos = _targetBall.transform.position;
        Vector3 ballVel = _targetBall.Rb != null ? _targetBall.Rb.linearVelocity : Vector3.zero;

        bool isEasy = CricketGameManager.Instance != null && CricketGameManager.Instance.IsEasyMode;
        float activeSprint = isEasy ? 5.2f : sprintSpeed;
        float activeDiveRadius = isEasy ? 1.1f : diveCatchRadius;

        // In Easy Mode, add a relaxed 0.35s reaction delay after bat hit before sprinting
        if (isEasy && _targetBallTracker != null && _targetBallTracker.touchedBat && (Time.time - _chaseStartTime) < 0.35f)
        {
            FaceTarget(ballPos, dt * 8f);
            return 0f;
        }

        // Shortest-angle intercept point prediction
        Vector3 interceptPt = ComputeInterceptPoint(transform.position, ballPos, ballVel, activeSprint);
        interceptPt = ClampInsideBoundary(interceptPt);

        float speed = MoveTowardPoint(interceptPt, activeSprint, dt);
        FaceTarget(ballPos, dt * 12f);

        float horizDist = Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(ballPos.x, ballPos.z));
        bool isAerialEdgeOrShot = _targetBallTracker != null && _targetBallTracker.touchedBat && !_targetBallTracker.bouncedAfterBat && !_targetBallTracker.isFreeHit;

        // 1. AERIAL CATCH or DIVING CATCH (OUT! CAUGHT BY [Position Name])
        if (isAerialEdgeOrShot && ballPos.y >= 0.25f && ballPos.y <= 2.45f)
        {
            if (horizDist <= catchReachRadius)
            {
                ExecuteCatchOrPickup(_targetBall, true, false);
                return 0f;
            }
            if (horizDist <= activeDiveRadius && ballPos.y <= 1.95f)
            {
                ExecuteCatchOrPickup(_targetBall, true, true);
                return 0f;
            }
        }

        // 2. GROUND PICKUP / SLIDING BOUNDARY STOP (Ball bounced/rolling along grass)
        if (!isAerialEdgeOrShot && ballPos.y <= 1.25f && horizDist <= catchReachRadius + 0.25f)
        {
            bool nearBoundary = Vector2.Distance(new Vector2(ballPos.x, ballPos.z), new Vector2(_pitchCenter.x, _pitchCenter.z)) > boundaryRadius - 4.5f;
            ExecuteCatchOrPickup(_targetBall, false, nearBoundary);
            return 0f;
        }

        return speed;
    }

    private void ExecuteCatchOrPickup(BallPhysics ball, bool isOutCatch, bool performDiveOrSlide)
    {
        if (ball == null) return;

        _heldBall = ball;
        _targetBall = null;
        if (ball.Rb != null)
        {
            ball.Rb.linearVelocity = Vector3.zero;
            ball.Rb.angularVelocity = Vector3.zero;
            ball.Rb.useGravity = false;
            ball.Rb.isKinematic = true;
        }

        BallOutcomeTracker tracker = ball.GetComponent<BallOutcomeTracker>();
        if (tracker != null) tracker.ForceHandledByKeeper();

        if (_actionRoutine != null) StopCoroutine(_actionRoutine);

        if (isOutCatch)
        {
            if (CricketGameManager.Instance != null)
            {
                CricketGameManager.Instance.RegisterWicket($"OUT! CAUGHT BY {positionName.ToUpperInvariant()}");
            }
            if (FieldingManager.Instance != null)
            {
                FieldingManager.Instance.NotifyCatchCelebration(this);
            }
            _actionRoutine = StartCoroutine(CatchAndCelebrateRoutine(performDiveOrSlide));
        }
        else
        {
            // Award runs based on how far the shot travelled before being stopped
            float shotDist = Vector2.Distance(new Vector2(transform.position.x, transform.position.z), new Vector2(_strikerCrease.x, _strikerCrease.z));
            int runs = shotDist >= 38f ? 2 : (shotDist >= 18f ? 1 : 0);
            string label = performDiveOrSlide
                ? $"BOUNDARY SAVED BY {positionName.ToUpperInvariant()}! ({runs} {(runs == 1 ? "RUN" : "RUNS")})"
                : (runs > 0 ? $"{runs} {(runs == 1 ? "RUN" : "RUNS")} (FIELDED BY {positionName.ToUpperInvariant()})" : $"DOT BALL ({positionName.ToUpperInvariant()})");

            if (CricketGameManager.Instance != null)
            {
                CricketGameManager.Instance.RegisterRuns(runs, label, 0f, shotDist, true);
            }
            _actionRoutine = StartCoroutine(PickupAndThrowRoutine(performDiveOrSlide));
        }
    }

    private IEnumerator CatchAndCelebrateRoutine(bool wasDive)
    {
        currentState = FielderState.DivingCatch;
        if (wasDive)
        {
            float t = 0f;
            while (t < 0.42f)
            {
                t += Time.deltaTime;
                float u = t / 0.42f;
                _diveHeight = 0.42f * 4f * u * (1f - u);
                _diveRollDeg = Mathf.Lerp(0f, 75f, u);
                yield return null;
            }
            _diveHeight = 0f;
            _diveRollDeg = 0f;
        }

        yield return StartCoroutine(CelebrationRoutine(1.8f));
        yield return StartCoroutine(ThrowBackToPitchRoutine());
    }

    private IEnumerator PickupAndThrowRoutine(bool slidingStop)
    {
        currentState = FielderState.GroundPickup;
        float t = 0f;
        float dur = slidingStop ? 0.45f : 0.25f;
        while (t < dur)
        {
            t += Time.deltaTime;
            _crouchBlend = 1f;
            if (slidingStop) _diveRollDeg = Mathf.Lerp(0f, 52f, Mathf.Sin((t / dur) * Mathf.PI));
            yield return null;
        }
        _diveRollDeg = 0f;
        _crouchBlend = 0f;

        yield return StartCoroutine(ThrowBackToPitchRoutine());
    }

    private IEnumerator ThrowBackToPitchRoutine()
    {
        currentState = FielderState.Throwing;

        // Target Batting Stumps if batsman is running (Run-Out!), otherwise Wicket Keeper's gloves
        bool batsmanRunning = WicketKeeperController.Instance != null && WicketKeeperController.Instance.isRunning;
        bool batsmanOutOfCrease = WicketKeeperController.Instance != null && WicketKeeperController.Instance.isOutOfCrease;
        bool attemptRunOut = batsmanRunning && batsmanOutOfCrease;

        Vector3 throwTarget = attemptRunOut
            ? new Vector3(0f, 0.55f, 0f)
            : (WicketKeeperController.Instance != null
                ? WicketKeeperController.Instance.transform.position + Vector3.up * 0.95f
                : new Vector3(0f, 1.0f, -1.5f));

        FaceTarget(throwTarget, 100f);

        // Wind-up throw arm
        float t = 0f;
        while (t < 0.25f)
        {
            t += Time.deltaTime;
            _throwArmBlend = Mathf.Clamp01(t / 0.25f);
            yield return null;
        }

        BallPhysics thrownBall = _heldBall;
        _heldBall = null;

        float flightTime = 0.85f;
        if (thrownBall != null && thrownBall.Rb != null)
        {
            Vector3 releasePos = transform.position + Vector3.up * (isInnerCircle ? 1.15f : 1.75f);
            thrownBall.transform.position = releasePos;
            thrownBall.enableSwingPhysics = false;
            thrownBall.tag = "Untagged";

            Collider col = thrownBall.GetComponent<Collider>();
            if (col != null) col.enabled = false;

            thrownBall.Rb.isKinematic = false;
            thrownBall.Rb.useGravity = true;

            Vector3 toTarget = throwTarget - releasePos;
            float throwSpeed = isInnerCircle ? 18f : 28f; // Underarm flick vs Overarm bullet throw
            flightTime = Mathf.Clamp(toTarget.magnitude / throwSpeed, 0.35f, 1.35f);

            thrownBall.Rb.linearVelocity = new Vector3(
                toTarget.x / flightTime,
                (toTarget.y - 0.5f * Physics.gravity.y * flightTime * flightTime) / flightTime,
                toTarget.z / flightTime
            );
        }

        yield return new WaitForSeconds(0.20f);
        _throwArmBlend = 0f;

        if (thrownBall != null)
        {
            yield return new WaitForSeconds(flightTime);

            // Direct-hit / Keeper Run-Out check upon ball arrival at stumps!
            if (attemptRunOut && WicketKeeperController.Instance != null && WicketKeeperController.Instance.isOutOfCrease)
            {
                StumpsController stumps = CricketGameManager.Instance != null ? CricketGameManager.Instance.battingStumps : null;
                if (stumps != null) stumps.BreakBails("OUT! RUN OUT");
                else if (CricketGameManager.Instance != null) CricketGameManager.Instance.RegisterWicket("OUT! RUN OUT");
            }

            if (thrownBall != null) Destroy(thrownBall.gameObject);
        }

        if (FieldingManager.Instance != null)
        {
            FieldingManager.Instance.ResetAllFieldersToMarks();
        }
        else
        {
            ReturnToBaseMark();
        }
    }

    private IEnumerator CelebrationRoutine(float duration)
    {
        currentState = FielderState.Celebrating;
        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            _celebrateBlend = Mathf.Clamp01(t / 0.2f);
            _diveHeight = Mathf.Abs(Mathf.Sin(t * 7f)) * 0.20f;
            yield return null;
        }
        _celebrateBlend = 0f;
        _diveHeight = 0f;
        ReturnToBaseMark();
    }

    public static Vector3 ComputeInterceptPoint(Vector3 fielderPos, Vector3 ballPos, Vector3 ballVel, float fielderSpeed)
    {
        float bestT = 0.25f;
        for (float t = 0.15f; t <= 2.6f; t += 0.15f)
        {
            Vector3 futureBall = ballPos + new Vector3(ballVel.x * t, 0f, ballVel.z * t);
            float dist = Vector2.Distance(new Vector2(fielderPos.x, fielderPos.z), new Vector2(futureBall.x, futureBall.z));
            if (dist <= fielderSpeed * t + 1.1f)
            {
                bestT = t;
                break;
            }
            bestT = t;
        }
        return new Vector3(ballPos.x + ballVel.x * bestT, 0f, ballPos.z + ballVel.z * bestT);
    }

    private Vector3 ClampInsideBoundary(Vector3 p)
    {
        Vector2 offset = new Vector2(p.x - _pitchCenter.x, p.z - _pitchCenter.z);
        float maxR = boundaryRadius - 1.2f;
        if (offset.magnitude > maxR)
        {
            offset = offset.normalized * maxR;
            p = new Vector3(_pitchCenter.x + offset.x, 0f, _pitchCenter.z + offset.y);
        }
        return FieldingManager.ValidateFielderTarget(new Vector3(p.x, 0f, p.z), _pitchCenter);
    }

    private float MoveTowardPoint(Vector3 target, float speed, float dt)
    {
        Vector3 prev = transform.position;
        Vector3 flatTarget = AvoidPitchStrip(prev, new Vector3(target.x, 0f, target.z));
        Vector3 nextPos = Vector3.MoveTowards(prev, flatTarget, speed * dt);
        nextPos = FieldingManager.ValidateFielderTarget(nextPos, _pitchCenter);
        transform.position = nextPos;
        return (nextPos - prev).magnitude / Mathf.Max(dt, 0.001f);
    }

    /// <summary>
    /// Routes fielder steering around the outside edge (X = +/-5.8m) of the 3 central clay pitch strips
    /// so fielders never cut straight across the center wicket while jogging or chasing a hit ball.
    /// </summary>
    private Vector3 AvoidPitchStrip(Vector3 currentPos, Vector3 targetPos)
    {
        const float keepOutHalfX = 5.5f;
        const float keepOutHalfZ = 12.5f;
        const float safeTurfX = 5.85f;

        Vector3 mid = (currentPos + targetPos) * 0.5f;
        bool crossesX = (currentPos.x - _pitchCenter.x) * (targetPos.x - _pitchCenter.x) < 0f &&
                        Mathf.Abs(mid.z - _pitchCenter.z) < keepOutHalfZ;
        bool insideOrNearStrip = (Mathf.Abs(mid.x - _pitchCenter.x) < keepOutHalfX && Mathf.Abs(mid.z - _pitchCenter.z) < keepOutHalfZ) ||
                                 (Mathf.Abs(targetPos.x - _pitchCenter.x) < keepOutHalfX && Mathf.Abs(targetPos.z - _pitchCenter.z) < keepOutHalfZ);

        if (!crossesX && !insideOrNearStrip)
        {
            return targetPos;
        }

        // Route smoothly around the nearest outer corner of the pitch rectangle
        float sideSign = (currentPos.x - _pitchCenter.x) >= 0f ? 1f : -1f;
        float cornerZ = (targetPos.z >= _pitchCenter.z)
            ? (_pitchCenter.z + keepOutHalfZ + 0.4f)
            : (_pitchCenter.z - keepOutHalfZ - 0.4f);

        // If already on the same side and just skirting along the edge, stay on the safe turf edge
        if (Mathf.Abs(currentPos.z - _pitchCenter.z) < keepOutHalfZ && crossesX)
        {
            return new Vector3(_pitchCenter.x + sideSign * safeTurfX, 0f, cornerZ);
        }

        return new Vector3(_pitchCenter.x + sideSign * safeTurfX, 0f, targetPos.z);
    }

    private void FaceTarget(Vector3 target, float slerpSpeed)
    {
        Vector3 dir = target - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
        {
            Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, rot, Mathf.Clamp01(slerpSpeed));
        }
    }

    private void UpdateProceduralBodyPose(float moveSpeed)
    {
        if (_rig.pelvis == null) return;

        float runAmp = Mathf.Clamp01(moveSpeed / sprintSpeed);
        float legSwing = Mathf.Sin(_runCyclePhase) * 42f * runAmp;
        float armSwing = -Mathf.Sin(_runCyclePhase) * 38f * runAmp;

        _rig.pelvis.localPosition = new Vector3(0f, Mathf.Lerp(0.94f, 0.72f, _crouchBlend) + _diveHeight, 0f);
        _rig.pelvis.localRotation = Quaternion.Euler(Mathf.Lerp(2f, 18f, _crouchBlend) + runAmp * 12f, 0f, -_diveRollDeg);
        _rig.spine.localRotation = Quaternion.Euler(Mathf.Lerp(2f, 16f, _crouchBlend), 0f, 0f);

        float crouchHip = Mathf.Lerp(0f, -48f, _crouchBlend);
        float crouchKnee = Mathf.Lerp(4f, 56f, _crouchBlend);

        _rig.leftHip.localRotation = Quaternion.Euler(crouchHip + legSwing, 0f, 0f);
        _rig.rightHip.localRotation = Quaternion.Euler(crouchHip - legSwing, 0f, 0f);
        _rig.leftKnee.localRotation = Quaternion.Euler(Mathf.Clamp(crouchKnee + Mathf.Max(0f, -legSwing * 0.9f), 0f, 95f), 0f, 0f);
        _rig.rightKnee.localRotation = Quaternion.Euler(Mathf.Clamp(crouchKnee + Mathf.Max(0f, legSwing * 0.9f), 0f, 95f), 0f, 0f);

        if (_celebrateBlend > 0.05f)
        {
            _rig.leftShoulder.localRotation = Quaternion.Euler(-155f * _celebrateBlend, 0f, -18f);
            _rig.rightShoulder.localRotation = Quaternion.Euler(-155f * _celebrateBlend, 0f, 18f);
        }
        else if (_throwArmBlend > 0.05f)
        {
            _rig.leftShoulder.localRotation = Quaternion.Euler(-35f, 0f, -15f);
            _rig.rightShoulder.localRotation = Quaternion.Euler(-145f * _throwArmBlend, 0f, 12f);
        }
        else
        {
            float readyArmPitch = Mathf.Lerp(0f, -38f, _crouchBlend);
            _rig.leftShoulder.localRotation = Quaternion.Euler(readyArmPitch + armSwing, 0f, -8f);
            _rig.rightShoulder.localRotation = Quaternion.Euler(readyArmPitch - armSwing, 0f, 8f);
            _rig.leftElbow.localRotation = Quaternion.Euler(-25f - runAmp * 45f, 0f, 0f);
            _rig.rightElbow.localRotation = Quaternion.Euler(-25f - runAmp * 45f, 0f, 0f);
        }
    }
}
