using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Authentic 5-Step MCC Cricket LBW (Leg Before Wicket) Rule Engine & Distinct Pad-Impact SFX:
/// 1. Bat-First Exclusion (no bat/glove contact before pad)
/// 2. Pitching Zone Check (RH/LH aware: outside Leg Stump = Not Out; In-Line or Outside Off = Valid)
/// 3. Impact Zone Check (In-Line between Off & Leg Stump, with optional No-Shot-Offered Outside Off rule)
/// 4. Wickets Hitting Prediction (virtual projectile trajectory from impactPoint to StumpsHitbox)
/// 5. No-Ball & Free-Hit Exclusion
///
/// Plays a distinct dull padded-foam thud SFX scaled by impact velocity, triggers subtle VR haptics,
/// and displays Hawkeye 3-bar status on the scoreboard.
/// </summary>
public class LBWSystem : MonoBehaviour
{
    public static LBWSystem Instance { get; private set; }

    [Header("MCC Stump Geometry (Standard 9-inch / 22.86cm Wicket)")]
    public float stumpsZ = 0.0f;
    public float stumpHalfWidth = 0.1143f;
    public float stumpHeight = 0.711f;
    public float ballRadius = 0.036f;

    [Header("MCC Rule Options")]
    [Tooltip("If true, allows LBW for impact outside off-stump when the batsman does not offer a shot.")]
    public bool allowOutsideOffWhenNoShotOffered = true;
    public float shotOfferBatSpeedThreshold = 1.4f;

    [Header("Last Delivery Hawkeye Telemetry")]
    public bool hasRecordedPitch = false;
    public Vector3 lastPitchPoint;
    public Vector3 lastImpactPoint;
    public string lastPitchingStatus = "NONE";
    public string lastImpactStatus = "NONE";
    public string lastWicketsStatus = "NONE";
    public bool lastDecisionWasOut = false;
    public bool lastIsUmpiresCall = false;
    public Vector3 lastStumpsTargetPoint;
    private Vector3 _lastReleasePos = new Vector3(0.65f, 2.05f, 19.35f);

    private AudioSource _padAudioSource;
    private AudioClip _padThudClip;
    private AudioClip _howzatAppealClip;
    private GameObject _lastEvaluatedBall;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        // Guarantee CricketBall layer collides with Pads layer
        int ballLayer = LayerMask.NameToLayer("CricketBall");
        int padsLayer = LayerMask.NameToLayer("Pads");
        if (ballLayer != -1 && padsLayer != -1)
        {
            Physics.IgnoreLayerCollision(ballLayer, padsLayer, false);
        }

        _padAudioSource = gameObject.AddComponent<AudioSource>();
        _padAudioSource.spatialBlend = 0.7f;
        _padAudioSource.playOnAwake = false;

        _padThudClip = CreateDistinctPadThudClip();
        _howzatAppealClip = CreateHowzatAppealClip();
    }

    public void ResetForNewDelivery()
    {
        hasRecordedPitch = false;
        _lastEvaluatedBall = null;
        lastPitchingStatus = "NONE";
        lastImpactStatus = "NONE";
        lastWicketsStatus = "NONE";
        lastDecisionWasOut = false;
    }

    public void RecordBallPitch(Vector3 pitchWorldPos)
    {
        if (!hasRecordedPitch)
        {
            hasRecordedPitch = true;
            lastPitchPoint = pitchWorldPos;
        }
    }

    /// <summary>
    /// Called by PadImpactDetector when a live cricket ball strikes either LeftLegPad or RightLegPad.
    /// </summary>
    public void HandlePadCollision(BallPhysics ball, Vector3 impactPoint, Vector3 preImpactVelocity, float relativeSpeed)
    {
        if (ball == null || ball.gameObject == _lastEvaluatedBall) return;
        _lastEvaluatedBall = ball.gameObject;
        lastImpactPoint = impactPoint;

        // 1. Play Distinct Hollow Padded-Foam Thud SFX scaled by velocity + subtle VR controller haptic pulse
        PlayPadImpactFeedback(impactPoint, relativeSpeed);

        BallOutcomeTracker tracker = ball.GetComponent<BallOutcomeTracker>();
        if (tracker != null)
        {
            tracker.MarkTouchedPad();
            if (tracker.IsFinalized) return;
        }

        // Determine Right-Handed vs Left-Handed off-side/leg-side signs
        // RH: +X is Off-Side, -X is Leg-Side. LH: -X is Off-Side, +X is Leg-Side.
        bool isLeftHanded = false;
        var gm = CricketGameManager.Instance;
        VRCricketPlayerRig rig = gm != null && gm.playerRig != null ? gm.playerRig : FindAnyObjectByType<VRCricketPlayerRig>();
        if (rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded)
        {
            isLeftHanded = true;
        }
        float offSideSign = isLeftHanded ? -1f : 1f;

        // STEP 1: Bat-First Exclusion
        if (tracker != null && tracker.touchedBat)
        {
            NotifyDRSManagerSnapshot(false, true, false, impactPoint);
            RegisterNotOut("NOT OUT - INSIDE EDGE (BAT FIRST)");
            return;
        }

        // STEP 5: No-Ball & Free-Hit Exclusion
        if (tracker != null && (tracker.isNoBall || tracker.isFreeHit))
        {
            NotifyDRSManagerSnapshot(false, false, true, impactPoint);
            RegisterNotOut(tracker.isFreeHit ? "NOT OUT - FREE HIT" : "NOT OUT - NO BALL");
            return;
        }

        // STEP 2: Pitching Zone Check (Leg-side pitching is always Not Out!)
        float lineHalfW = stumpHalfWidth + ballRadius * 0.5f;
        if (!hasRecordedPitch)
        {
            lastPitchingStatus = "FULL TOSS";
        }
        else
        {
            float pitchOffCoord = lastPitchPoint.x * offSideSign; // Positive = Off-Side, Negative = Leg-Side
            if (pitchOffCoord < -lineHalfW)
            {
                lastPitchingStatus = "OUTSIDE LEG";
                RegisterNotOut("NOT OUT - PITCHING OUTSIDE LEG");
                return;
            }
            lastPitchingStatus = (Mathf.Abs(pitchOffCoord) <= lineHalfW) ? "IN LINE" : "OUTSIDE OFF";
        }

        // STEP 3: Impact Zone Check
        float impactOffCoord = impactPoint.x * offSideSign;
        bool impactInLine = Mathf.Abs(impactOffCoord) <= lineHalfW;
        bool impactOutsideOff = impactOffCoord > lineHalfW;

        if (!impactInLine)
        {
            if (impactOutsideOff && allowOutsideOffWhenNoShotOffered && !WasBatShotOffered())
            {
                lastImpactStatus = "OUTSIDE OFF (NO SHOT)";
            }
            else
            {
                lastImpactStatus = impactOutsideOff ? "OUTSIDE OFF" : "OUTSIDE LEG";
                RegisterNotOut(impactOutsideOff ? "NOT OUT - IMPACT OUTSIDE OFF" : "NOT OUT - IMPACT OUTSIDE LEG");
                return;
            }
        }
        else
        {
            lastImpactStatus = "IN LINE";
        }

        // STEP 4: Wickets Hitting Prediction (Virtual Projectile Trajectory to StumpsHitbox)
        bool hitsWickets = PredictWicketsHit(impactPoint, preImpactVelocity, out string missReason, out bool umpiresCall);
        lastIsUmpiresCall = umpiresCall;
        lastWicketsStatus = hitsWickets ? (umpiresCall ? "UMPIRE'S CALL" : "HITTING") : missReason;

        if (!hitsWickets)
        {
            NotifyDRSManagerSnapshot(false, false, false, lastStumpsTargetPoint);
            RegisterNotOut($"NOT OUT - {missReason}");
            return;
        }

        // ALL 5 MCC LBW CONDITIONS MET -> OUT! LBW
        lastDecisionWasOut = true;
        NotifyDRSManagerSnapshot(true, false, false, lastStumpsTargetPoint);
        if (tracker != null) tracker.ForceHandledByKeeper();

        if (_padAudioSource != null && _howzatAppealClip != null)
        {
            _padAudioSource.PlayOneShot(_howzatAppealClip, 0.95f);
        }

        if (WicketKeeperController.Instance != null)
        {
            WicketKeeperController.Instance.TriggerExternalAppeal();
        }

        string hawkeyeBanner = $"OUT! LBW  |  PITCH: {lastPitchingStatus} • IMPACT: {lastImpactStatus} • WICKETS: HITTING";
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.RegisterWicket(hawkeyeBanner);
        }
    }

    private bool PredictWicketsHit(Vector3 startPos, Vector3 vel, out string missReason, out bool isUmpiresCall)
    {
        missReason = "MISSING STUMPS";
        isUmpiresCall = false;
        lastStumpsTargetPoint = new Vector3(startPos.x, Mathf.Clamp(startPos.y, 0.1f, stumpHeight), stumpsZ);
        if (vel.z >= -0.5f) return false; // Ball not heading toward stumps (-Z)

        Vector3 simPos = startPos;
        Vector3 simVel = vel;
        float dt = 0.004f;
        float maxTime = 1.0f;

        for (float t = 0f; t < maxTime; t += dt)
        {
            Vector3 prevPos = simPos;
            simVel += Physics.gravity * dt;
            simPos += simVel * dt;

            // Check crossing of stumps plane (Z = stumpsZ)
            if (prevPos.z >= stumpsZ && simPos.z <= stumpsZ)
            {
                float frac = Mathf.InverseLerp(prevPos.z, simPos.z, stumpsZ);
                Vector3 atStumps = Vector3.Lerp(prevPos, simPos, frac);
                lastStumpsTargetPoint = atStumps;

                float maxHitX = stumpHalfWidth + ballRadius * 0.85f;
                float maxHitY = stumpHeight + ballRadius * 0.65f;

                if (Mathf.Abs(atStumps.x) <= maxHitX && atStumps.y >= 0.0f && atStumps.y <= maxHitY)
                {
                    // Umpire's Call when ball clips < 50% of outer stump width or top of bails
                    isUmpiresCall = Mathf.Abs(atStumps.x) > stumpHalfWidth || atStumps.y > stumpHeight;
                    return true;
                }

                if (atStumps.y > maxHitY) missReason = "GOING OVER STUMPS";
                else missReason = "MISSING STUMPS";
                return false;
            }

            if (simPos.y < 0f)
            {
                simPos.y = 0f;
                simVel.y = Mathf.Abs(simVel.y) * 0.55f;
            }
        }
        return false;
    }

    private void NotifyDRSManagerSnapshot(bool onFieldOut, bool batFirst, bool isNoBall, Vector3 stumpsTarget)
    {
        if (ThirdUmpireDRSManager.Instance == null) return;
        ThirdUmpireDRSManager.Instance.NotifyLBWEvent(
            _lastReleasePos,
            hasRecordedPitch ? lastPitchPoint : lastImpactPoint,
            lastImpactPoint,
            stumpsTarget,
            onFieldOut,
            batFirst,
            isNoBall,
            lastPitchingStatus,
            lastImpactStatus,
            lastWicketsStatus,
            lastIsUmpiresCall);
    }

    private bool WasBatShotOffered()
    {
        TwoHandedVRBat bat = FindAnyObjectByType<TwoHandedVRBat>();
        if (bat != null)
        {
            Rigidbody batRb = bat.GetComponent<Rigidbody>();
            if (batRb != null && batRb.linearVelocity.magnitude >= shotOfferBatSpeedThreshold)
                return true;
        }
        return false;
    }

    private void RegisterNotOut(string reasonBanner)
    {
        lastDecisionWasOut = false;
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.lastOutcomeBanner = reasonBanner;
            // Refresh scoreboard without ending ball in play (allows Leg Byes!)
            var ui = FindAnyObjectByType<VRScoreboardUI>();
            if (ui != null) ui.RefreshUI();
        }
    }

    private void PlayPadImpactFeedback(Vector3 pos, float relativeSpeed)
    {
        float normSpeed = Mathf.Clamp01(relativeSpeed / 36f);
        if (_padAudioSource != null && _padThudClip != null)
        {
            _padAudioSource.transform.position = pos;
            _padAudioSource.pitch = Mathf.Lerp(0.90f, 1.12f, normSpeed);
            _padAudioSource.PlayOneShot(_padThudClip, Mathf.Lerp(0.55f, 1.0f, normSpeed));
        }

        // Subtle VR controller haptic pulse on pad strike
        float amp = Mathf.Lerp(0.22f, 0.45f, normSpeed);
        SendSubtleHaptic(XRNode.LeftHand, amp, 0.08f);
        SendSubtleHaptic(XRNode.RightHand, amp, 0.08f);
    }

    private static void SendSubtleHaptic(XRNode node, float amplitude, float duration)
    {
        UnityEngine.XR.InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        if (dev.isValid && dev.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
        {
            dev.SendHapticImpulse(0, amplitude, duration);
        }
    }

    /// <summary>
    /// Synthesizes a distinct dull, hollow padded-foam thud (completely different from wooden bat crack).
    /// </summary>
    private static AudioClip CreateDistinctPadThudClip()
    {
        int sr = 44100;
        int samples = Mathf.RoundToInt(sr * 0.14f);
        float[] data = new float[samples];
        float lp = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sr;
            float env = Mathf.Exp(-t * 34f);
            float hollowThump = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(98f, 42f, t / 0.14f) * t) * 0.85f;
            lp = Mathf.Lerp(lp, Random.value * 2f - 1f, 0.08f); // Heavily muffled foam/canvas slap
            data[i] = Mathf.Clamp((hollowThump + lp * 0.40f) * env * 1.25f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("PadImpact_HollowFoamThud", samples, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateHowzatAppealClip()
    {
        int sr = 44100;
        int samples = Mathf.RoundToInt(sr * 0.65f);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sr;
            float env = Mathf.Sin(Mathf.PI * (t / 0.65f)) * Mathf.Exp(-t * 1.1f);
            float freq = Mathf.Lerp(290f, 430f, t / 0.65f);
            float v = Mathf.Sin(2f * Mathf.PI * freq * t) * 0.5f + Mathf.Sin(2f * Mathf.PI * freq * 1.5f * t) * 0.25f + (Random.value * 2f - 1f) * 0.18f;
            data[i] = Mathf.Clamp(v * env * 0.9f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Umpire_HowzatAppeal", samples, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>
/// Attached to LeftLegPad and RightLegPad colliders ("BatsmanPad") to forward impacts to LBWSystem.
/// </summary>
public class PadImpactDetector : MonoBehaviour
{
    private void OnCollisionEnter(Collision collision)
    {
        BallPhysics ball = collision.gameObject.GetComponent<BallPhysics>();
        if (ball == null) ball = collision.gameObject.GetComponentInParent<BallPhysics>();
        if (ball == null || LBWSystem.Instance == null) return;

        Vector3 contactPt = collision.contactCount > 0 ? collision.GetContact(0).point : ball.transform.position;
        Vector3 incomingVel = ball.Rb != null ? ball.Rb.linearVelocity : -collision.relativeVelocity;
        // If physics already bounced the ball backward, reconstruct pre-impact velocity from relativeVelocity
        if (incomingVel.z > -0.5f && collision.relativeVelocity.z < -0.5f)
        {
            incomingVel = collision.relativeVelocity;
        }

        LBWSystem.Instance.HandlePadCollision(ball, contactPt, incomingVel, collision.relativeVelocity.magnitude);
    }
}
