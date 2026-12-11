using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Handles smooth bat-ball collision physics (dual-interpolated swept continuous check + PhysX fallback
/// with post-hit immunity to prevent jagged secondary bounces), loud layered willow crack audio,
/// and guaranteed dual-hand Quest/OpenXR haptic vibration (supporting both Grip and Sticky-Hold modes).
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class BatCollision : MonoBehaviour
{
    public enum BatHitZone
    {
        SweetSpot,
        BladeEdge,
        Toe,
        Handle
    }

    [Header("Bat Physics Configuration")]
    [Tooltip("Total bat mass in kg (~1.2 to 1.3 kg)")]
    public float batMass = 1.25f;
    [Tooltip("Coefficient of Restitution (COR) on Middle Sweet Spot")]
    [Range(0.4f, 0.95f)]
    public float sweetSpotRestitution = 0.82f;
    [Tooltip("COR on bat edges")]
    [Range(0.1f, 0.5f)]
    public float edgeRestitution = 0.42f;
    [Tooltip("COR on bat handle/toe")]
    [Range(0.1f, 0.4f)]
    public float misHitRestitution = 0.28f;

    [Header("Sweet Spot Bounds (Local Offset from Bat Base/Toe)")]
    public Vector3 sweetSpotCenter = new Vector3(0f, 0.26f, 0.01f);
    public Vector3 sweetSpotSize = new Vector3(0.135f, 0.30f, 0.09f);

    [Header("XR Interactor Reference")]
    public XRGrabInteractable grabInteractable;

    [Header("Audio Feedback")]
    public AudioClip sweetSpotHitClip;
    public AudioClip edgeHitClip;
    public AudioClip handleHitClip;
    [Range(0.5f, 1.0f)]
    public float minImpactVolume = 0.78f;
    private AudioSource _audioSource;

    [Header("VFX")]
    public ParticleSystem impactSparks;

    private Rigidbody _batRb;
    private Collider[] _batColliders;
    private Vector3 _prevPosition;
    private Quaternion _prevRotation;
    private Vector3 _frameLinearVelocity;
    private Vector3 _frameAngularVelocity;

    private GameObject _lastHitBall;
    private float _lastHitTime = -10f;
    private BatSwingController _swingController;
    private readonly Dictionary<GameObject, Vector3> _prevBallPositions = new Dictionary<GameObject, Vector3>();
    private readonly List<InputDevice> _xrControllers = new List<InputDevice>();

    private void Awake()
    {
        _batRb = GetComponent<Rigidbody>();
        _batColliders = GetComponentsInChildren<Collider>(true);
        _audioSource = GetComponent<AudioSource>();

        if (_audioSource == null)
        {
            _audioSource = gameObject.AddComponent<AudioSource>();
        }
        // Semi-3D blend ensures loud, clear bat crack in both VR headsets and desktop speakers
        _audioSource.spatialBlend = 0.25f;
        _audioSource.playOnAwake = false;
        _audioSource.volume = 1.0f;
        _audioSource.minDistance = 2.0f;
        _audioSource.maxDistance = 60.0f;

        if (grabInteractable == null)
        {
            grabInteractable = GetComponentInParent<XRGrabInteractable>();
        }

        EnsureDefaultAudioClips();
        ConfigureBatRigidbody();
        CricketBatVisualBuilder.ApplyRealisticBatVisuals(transform);

        _swingController = GetComponent<BatSwingController>();
        if (_swingController == null)
        {
            _swingController = gameObject.AddComponent<BatSwingController>();
        }

        _prevPosition = transform.position;
        _prevRotation = transform.rotation;
    }

    private void FixedUpdate()
    {
        if (Time.fixedDeltaTime > 0f)
        {
            _frameLinearVelocity = (transform.position - _prevPosition) / Time.fixedDeltaTime;

            Quaternion deltaRot = transform.rotation * Quaternion.Inverse(_prevRotation);
            deltaRot.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f) angleDeg -= 360f;
            if (Mathf.Abs(angleDeg) > 0.01f && axis.sqrMagnitude > 0.001f)
            {
                _frameAngularVelocity = axis.normalized * (angleDeg * Mathf.Deg2Rad / Time.fixedDeltaTime);
            }
            else
            {
                _frameAngularVelocity = Vector3.zero;
            }
        }

        if (_swingController != null)
        {
            Vector3 sweetSpotWorldOffset = transform.TransformVector(sweetSpotCenter);
            Vector3 batHeadVel = _frameLinearVelocity + Vector3.Cross(_frameAngularVelocity, sweetSpotWorldOffset);
            _swingController.UpdateSwingKinematics(batHeadVel, _frameAngularVelocity, transform.forward);
        }

        PerformSweptBallHitCheck();

        _prevPosition = transform.position;
        _prevRotation = transform.rotation;
    }

    private void ConfigureBatRigidbody()
    {
        _batRb.mass = batMass;
        _batRb.interpolation = RigidbodyInterpolation.Interpolate;
        _batRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
    }

    /// <summary>
    /// Dual-interpolated swept check (interpolates both bat pose and ball trajectory across 8 sub-steps)
    /// so fast VR swings and 150 km/h deliveries collide smoothly with zero tunneling or jitter.
    /// </summary>
    private void PerformSweptBallHitCheck()
    {
        BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        if (balls == null || balls.Length == 0)
        {
            _prevBallPositions.Clear();
            return;
        }

        bool isEasy = CricketGameManager.Instance != null && CricketGameManager.Instance.IsEasyMode;
        Vector3 bladeHalfExtents = isEasy
            ? new Vector3(0.078f * 1.35f, 0.31f, 0.048f * 1.35f) // 1.35x wider & deeper forgiving hitbox in Easy Mode
            : new Vector3(0.078f, 0.31f, 0.048f);
        Vector3 bladeCenterLocal = new Vector3(0f, 0.30f, 0.01f);
        const float ballRadius = 0.044f; // 0.036m ball + 8mm smooth VR contact margin
        const int steps = 8;

        Vector3 currBatPos = transform.position;
        Quaternion currBatRot = transform.rotation;

        foreach (BallPhysics ball in balls)
        {
            if (ball == null || !ball.gameObject.activeInHierarchy) continue;
            Rigidbody ballRb = ball.Rb;
            if (ballRb == null || ballRb.isKinematic) continue;

            GameObject ballObj = ball.gameObject;
            Vector3 currBallWorld = ballRb.position;
            Vector3 prevBallWorld = _prevBallPositions.TryGetValue(ballObj, out Vector3 prev) ? prev : currBallWorld;
            _prevBallPositions[ballObj] = currBallWorld;

            if (ballObj == _lastHitBall && (Time.time - _lastHitTime) < 0.25f) continue;
            if (_swingController != null && !_swingController.CanHitBall(ballObj)) continue;

            for (int s = 0; s <= steps; s++)
            {
                float frac = s / (float)steps;
                Vector3 sampleBatPos = Vector3.Lerp(_prevPosition, currBatPos, frac);
                Quaternion sampleBatRot = Quaternion.Slerp(_prevRotation, currBatRot, frac);
                Vector3 sampleBallWorld = Vector3.Lerp(prevBallWorld, currBallWorld, frac);

                // Transform sampled ball into the sampled bat's local blade space
                Vector3 localBall = Quaternion.Inverse(sampleBatRot) * (sampleBallWorld - sampleBatPos) - bladeCenterLocal;
                Vector3 clamped = new Vector3(
                    Mathf.Clamp(localBall.x, -bladeHalfExtents.x, bladeHalfExtents.x),
                    Mathf.Clamp(localBall.y, -bladeHalfExtents.y, bladeHalfExtents.y),
                    Mathf.Clamp(localBall.z, -bladeHalfExtents.z, bladeHalfExtents.z)
                );

                Vector3 diff = localBall - clamped;
                if (diff.sqrMagnitude <= ballRadius * ballRadius)
                {
                    Vector3 worldContact = sampleBatPos + (sampleBatRot * (clamped + bladeCenterLocal));
                    Vector3 outNormalLocal = diff.sqrMagnitude > 0.00001f
                        ? diff.normalized
                        : (localBall.z <= 0f ? Vector3.back : Vector3.forward);
                    Vector3 worldNormal = (sampleBatRot * outNormalLocal).normalized;

                    // Immediately separate ball cleanly out of the blade surface
                    ballRb.position = worldContact + worldNormal * (ballRadius + 0.015f);
                    ApplyBatImpact(ballObj, ballRb, worldContact, worldNormal);
                    break;
                }
            }
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!collision.gameObject.CompareTag("Ball") &&
            !collision.gameObject.CompareTag("CricketBall") &&
            collision.gameObject.GetComponent<BallPhysics>() == null)
        {
            return;
        }

        Rigidbody ballRb = collision.rigidbody;
        if (ballRb == null) return;

        if (collision.gameObject == _lastHitBall && (Time.time - _lastHitTime) < 0.25f) return;
        if (_swingController != null && !_swingController.CanHitBall(collision.gameObject)) return;

        ContactPoint contact = collision.GetContact(0);
        Vector3 normalOutward = contact.normal;
        if (Vector3.Dot(normalOutward, ballRb.position - contact.point) < 0f)
        {
            normalOutward = -normalOutward;
        }

        ApplyBatImpact(collision.gameObject, ballRb, contact.point, normalOutward.normalized);
    }

    private void ApplyBatImpact(GameObject ballObj, Rigidbody ballRb, Vector3 contactPoint, Vector3 normalFromBatToBall)
    {
        _lastHitBall = ballObj;
        _lastHitTime = Time.time;

        // Ignore secondary PhysX collisions with this ball briefly so the shot trajectory stays 100% smooth
        Collider ballCol = ballObj.GetComponent<Collider>();
        if (ballCol != null)
        {
            StartCoroutine(TemporarilyIgnoreBallCollision(ballCol, 0.28f));
        }

        if (CricketLBWManager.Instance != null) CricketLBWManager.Instance.NotifyBatHit();

        BatHitZone hitZone = ClassifyHitZone(contactPoint);

        bool isEasyMode = CricketGameManager.Instance != null && CricketGameManager.Instance.IsEasyMode;
        float restitution = sweetSpotRestitution;
        float zoneExitSpeedMultiplier = isEasyMode ? 1.45f : 1.25f; // Easy: 1.45x boost, Hard: 1.25x boost
        float hapticAmplitude = 0.90f;
        float hapticDuration = 0.12f;
        float hapticFreqHz = 85f;
        AudioClip soundToPlay = sweetSpotHitClip;

        switch (hitZone)
        {
            case BatHitZone.SweetSpot:
                restitution = sweetSpotRestitution;
                zoneExitSpeedMultiplier = isEasyMode ? 1.45f : 1.25f;
                hapticAmplitude = 0.90f;
                hapticDuration = 0.12f;
                hapticFreqHz = 85f;
                soundToPlay = sweetSpotHitClip;
                break;

            case BatHitZone.BladeEdge:
                restitution = edgeRestitution;
                zoneExitSpeedMultiplier = 0.65f;
                hapticAmplitude = 0.35f;
                hapticDuration = 0.05f;
                hapticFreqHz = 230f;
                soundToPlay = edgeHitClip;
                break;

            case BatHitZone.Toe:
                restitution = misHitRestitution;
                zoneExitSpeedMultiplier = 0.72f;
                hapticAmplitude = 0.55f;
                hapticDuration = 0.08f;
                hapticFreqHz = 180f;
                soundToPlay = handleHitClip;
                break;

            case BatHitZone.Handle:
                restitution = misHitRestitution;
                zoneExitSpeedMultiplier = 0.65f;
                hapticAmplitude = 0.45f;
                hapticDuration = 0.08f;
                hapticFreqHz = 240f;
                soundToPlay = handleHitClip;
                break;
        }

        Vector3 effectiveBatCenterVel = _batRb.linearVelocity.sqrMagnitude >= _frameLinearVelocity.sqrMagnitude
            ? _batRb.linearVelocity
            : _frameLinearVelocity;

        Vector3 effectiveBatAngVel = _batRb.angularVelocity.sqrMagnitude >= _frameAngularVelocity.sqrMagnitude
            ? _batRb.angularVelocity
            : _frameAngularVelocity;

        Vector3 contactLocalToBat = contactPoint - transform.position;
        Vector3 batVelocityAtPoint = effectiveBatCenterVel + Vector3.Cross(effectiveBatAngVel, contactLocalToBat);

        Vector3 ballVelocity = ballRb.linearVelocity;
        Vector3 relativeVelocity = ballVelocity - batVelocityAtPoint;
        float normalRelVel = Vector3.Dot(relativeVelocity, normalFromBatToBall);

        Vector3 outVel;
        if (hitZone == BatHitZone.BladeEdge)
        {
            // Realistic grazing edge deflection toward Slips / Third Man / Fine Leg at 0.65x reduced speed
            Vector3 localContact = transform.InverseTransformPoint(contactPoint);
            float edgeSideSign = localContact.x >= 0f ? 1f : -1f;
            Vector3 lateralEdgeDir = transform.right * edgeSideSign;
            Vector3 grazingDir = (ballVelocity.normalized * 0.55f + lateralEdgeDir * 0.65f + Vector3.up * 0.22f).normalized;
            float baseEdgeSpeed = Mathf.Clamp(Mathf.Max(8f, ballVelocity.magnitude) * zoneExitSpeedMultiplier, 8f, 30f);
            outVel = grazingDir * baseEdgeSpeed;
        }
        else
        {
            // Dynamic Shot Direction Mapping: blend swing velocity vector with bat blade normal
            // Early swing -> Mid-Wicket/Square Leg | Straight -> Long-On/Long-Off | Late/Open face -> Cover/Point/Third Man
            outVel = ballVelocity;
            if (normalRelVel < 0f)
            {
                outVel -= (1.0f + restitution) * normalRelVel * normalFromBatToBall;
            }
            else
            {
                outVel += normalFromBatToBall * (Mathf.Max(7f, batVelocityAtPoint.magnitude) * (0.55f + restitution * 0.45f));
            }

            if (batVelocityAtPoint.sqrMagnitude > 0.25f)
            {
                Vector3 swingDir = batVelocityAtPoint.normalized;
                Vector3 blendedDir = (normalFromBatToBall * 0.58f + swingDir * 0.42f).normalized;
                float rawSpeed = (outVel.magnitude + batVelocityAtPoint.magnitude * 0.65f) * zoneExitSpeedMultiplier;
                outVel = blendedDir * rawSpeed;
            }
            else
            {
                outVel *= zoneExitSpeedMultiplier;
            }

            // Guarantee clean forward pop off the willow face
            if (Vector3.Dot(outVel, normalFromBatToBall) < 5.5f)
            {
                outVel += normalFromBatToBall * 5.5f;
            }

            // Clamp final post-hit exit velocity to realistic, VR-trackable cricket range (no 1-frame teleport glitches)
            float minExitSpeed = (hitZone == BatHitZone.SweetSpot || batVelocityAtPoint.magnitude > 2.5f) ? 18f : 10f;
            float maxExitSpeed = (hitZone == BatHitZone.SweetSpot) ? 42f : 34f;
            float speedMag = outVel.magnitude;
            if (speedMag > 0.001f)
            {
                outVel = (outVel / speedMag) * Mathf.Clamp(speedMag, minExitSpeed, maxExitSpeed);
            }
        }

        ballRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ballRb.interpolation = RigidbodyInterpolation.Interpolate;
        ballRb.linearVelocity = outVel;

        Vector3 tangentialVel = relativeVelocity - (normalRelVel * normalFromBatToBall);
        ballRb.angularVelocity = Vector3.Cross(normalFromBatToBall, tangentialVel) * 10f;

        // Guarantee ball mesh stays active/visible and enable post-hit white-gold trail immediately
        ballObj.SetActive(true);
        Renderer ballRend = ballObj.GetComponent<Renderer>();
        if (ballRend != null) ballRend.enabled = true;

        BallPhysics bp = ballObj.GetComponent<BallPhysics>();
        if (bp != null)
        {
            bp.NotifyHitByBat(hitZone == BatHitZone.SweetSpot);
        }

        if (TemporalOcclusionManager.Instance != null)
        {
            TemporalOcclusionManager.Instance.NotifyBatHit(ballObj);
        }

        BallOutcomeTracker tracker = ballObj.GetComponent<BallOutcomeTracker>();
        if (tracker != null)
        {
            tracker.MarkHitByBat(contactPoint, ballRb.linearVelocity.magnitude);
        }

        if (_swingController != null)
        {
            float etaAtCrease = Time.time + (ballRb.position.z - 1.22f) / Mathf.Max(1f, -ballVelocity.z);
            BatSwingInstance swing = _swingController.RegisterBallStruck(ballObj, outVel, batVelocityAtPoint, etaAtCrease);
            if (swing != null)
            {
                Debug.Log($"<color=cyan>[BatSwing]</color> [{swing.HandednessTag}] {swing.ClassifiedShot} | Peak: {swing.PeakBatHeadSpeedMs:F1} m/s | Timing: {swing.TimingOffsetSeconds:+0.000;-0.000;0.000}s");
                if (TemporalOcclusionManager.Instance != null)
                {
                    TemporalOcclusionManager.Instance.NotifyPerceptionActionOutcome(
                        true,
                        swing.TimingOffsetSeconds * 1000f,
                        swing.ClassifiedShot.ToString());
                }
            }

            if (MatchTelemetryLogger.Instance != null)
            {
                string zoneStr = hitZone == BatHitZone.BladeEdge ? "Edge" : hitZone.ToString();
                string dirZone = swing != null ? swing.ClassifiedShot.ToString() : "Straight";
                float swingSpd = swing != null ? swing.PeakBatHeadSpeedMs : batVelocityAtPoint.magnitude;
                MatchTelemetryLogger.Instance.NotifyBatContact(swingSpd, zoneStr, outVel, dirZone);
            }
        }
        else if (MatchTelemetryLogger.Instance != null)
        {
            string zoneStr = hitZone == BatHitZone.BladeEdge ? "Edge" : hitZone.ToString();
            MatchTelemetryLogger.Instance.NotifyBatContact(batVelocityAtPoint.magnitude, zoneStr, outVel, "Straight");
        }

        float impactScale = Mathf.Clamp01(relativeVelocity.magnitude / 26f);
        float finalAmp = hitZone == BatHitZone.BladeEdge
            ? hapticAmplitude
            : Mathf.Clamp(hapticAmplitude * (0.75f + 0.25f * impactScale), 0.30f, 1.0f);
        TriggerHapticFeedback(finalAmp, hapticDuration, hapticFreqHz);
        PlayImpactAudio(soundToPlay, relativeVelocity.magnitude);
        SpawnImpactVFX(contactPoint, normalFromBatToBall);
    }

    private IEnumerator TemporarilyIgnoreBallCollision(Collider ballCol, float duration)
    {
        if (_batColliders == null || ballCol == null) yield break;

        foreach (Collider batCol in _batColliders)
        {
            if (batCol != null && batCol.enabled)
            {
                Physics.IgnoreCollision(batCol, ballCol, true);
            }
        }

        yield return new WaitForSeconds(duration);

        if (ballCol != null)
        {
            foreach (Collider batCol in _batColliders)
            {
                if (batCol != null)
                {
                    Physics.IgnoreCollision(batCol, ballCol, false);
                }
            }
        }
    }

    public BatHitZone ClassifyHitZone(Vector3 worldContactPoint)
    {
        Vector3 localPoint = transform.InverseTransformPoint(worldContactPoint);

        if (localPoint.y > 0.57f) return BatHitZone.Handle;
        if (localPoint.y < 0.05f) return BatHitZone.Toe;
        if (Mathf.Abs(localPoint.x) > (sweetSpotSize.x * 0.5f)) return BatHitZone.BladeEdge;

        Vector3 diffFromSweetSpot = localPoint - sweetSpotCenter;
        if (Mathf.Abs(diffFromSweetSpot.x) <= sweetSpotSize.x * 0.5f &&
            Mathf.Abs(diffFromSweetSpot.y) <= sweetSpotSize.y * 0.5f &&
            Mathf.Abs(diffFromSweetSpot.z) <= sweetSpotSize.z * 0.5f)
        {
            return BatHitZone.SweetSpot;
        }

        return BatHitZone.BladeEdge;
    }

    /// <summary>
    /// Dispatches strong haptic vibration to VR controllers holding the bat — works for BOTH
    /// Grip-grabbed interactors AND Sticky-Hold mode, plus native OpenXR InputDevice fallback.
    /// </summary>
    public void TriggerHapticFeedback(float amplitude, float duration, float frequencyHz = 110f)
    {
        bool sentToAny = false;

        if (grabInteractable != null)
        {
            foreach (var interactor in grabInteractable.interactorsSelecting)
            {
                if (interactor is Component comp)
                {
                    HapticImpulsePlayer player = comp.GetComponentInParent<HapticImpulsePlayer>();
                    if (player != null)
                    {
                        player.SendHapticImpulse(amplitude, duration, frequencyHz);
                        sentToAny = true;
                        continue;
                    }
                }
                if (interactor is XRBaseInputInteractor inputInteractor)
                {
                    inputInteractor.SendHapticImpulse(amplitude, duration);
                    sentToAny = true;
                }
            }
        }

        // In Sticky-Hold mode (HOLD BAT [G]), interactorsSelecting is empty — vibrate both XR controller players directly
        if (!sentToAny)
        {
            HapticImpulsePlayer[] allPlayers = FindObjectsByType<HapticImpulsePlayer>(FindObjectsSortMode.None);
            foreach (var player in allPlayers)
            {
                if (player != null && player.isActiveAndEnabled)
                {
                    player.SendHapticImpulse(amplitude, duration, frequencyHz);
                    sentToAny = true;
                }
            }
        }

        // Native OpenXR / XRInput fallback so Meta Quest 3S controllers ALWAYS buzz crisply on impact
        _xrControllers.Clear();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, _xrControllers);
        for (int i = 0; i < _xrControllers.Count; i++)
        {
            if (_xrControllers[i].isValid &&
                _xrControllers[i].TryGetHapticCapabilities(out HapticCapabilities caps) &&
                caps.supportsImpulse)
            {
                _xrControllers[i].SendHapticImpulse(0, amplitude, duration);
            }
        }
    }

    private void PlayImpactAudio(AudioClip clip, float impactSpeed)
    {
        if (_audioSource == null || clip == null) return;

        float volume = Mathf.Clamp(impactSpeed / 18f, minImpactVolume, 1.0f);
        _audioSource.pitch = Random.Range(0.95f, 1.05f);
        _audioSource.PlayOneShot(clip, volume);
    }

    private void EnsureDefaultAudioClips()
    {
        if (sweetSpotHitClip == null)
        {
            sweetSpotHitClip = CreateLoudWillowCrackClip("Willow_SweetSpot_Crack", 260f, 620f, 0.18f, 1.0f);
        }
        if (edgeHitClip == null)
        {
            edgeHitClip = CreateLoudWillowCrackClip("Willow_Edge_Snick", 780f, 1450f, 0.10f, 0.90f);
        }
        if (handleHitClip == null)
        {
            handleHitClip = CreateLoudWillowCrackClip("Willow_Handle_Thud", 145f, 320f, 0.14f, 0.85f);
        }
    }

    /// <summary>
    /// Synthesizes a loud, punchy wooden willow bat-on-leather crack (transient snap + woody resonance).
    /// </summary>
    private static AudioClip CreateLoudWillowCrackClip(string name, float bodyFreq, float crackFreq, float duration, float gain)
    {
        const int sampleRate = 44100;
        int sampleCount = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
        float[] data = new float[sampleCount];
        System.Random rng = new System.Random(name.GetHashCode());

        for (int i = 0; i < sampleCount; i++)
        {
            float t = i / (float)sampleRate;
            // Sharp 8ms woody impact transient (white noise burst)
            float transientEnv = Mathf.Exp(-t * 140f);
            float noise = ((float)rng.NextDouble() * 2f - 1f) * transientEnv * 0.95f;

            // Hollow willow body resonance + harmonic crack
            float bodyEnv = Mathf.Exp(-t * 26f);
            float bodyTone = Mathf.Sin(2f * Mathf.PI * bodyFreq * t) * bodyEnv * 0.85f;
            float crackTone = Mathf.Sin(2f * Mathf.PI * crackFreq * t) * Mathf.Exp(-t * 55f) * 0.55f;

            data[i] = Mathf.Clamp((noise + bodyTone + crackTone) * gain, -1f, 1f);
        }

        clip.SetData(data, 0);
        return clip;
    }

    private void SpawnImpactVFX(Vector3 point, Vector3 normal)
    {
        if (impactSparks == null) return;

        impactSparks.transform.position = point;
        impactSparks.transform.rotation = Quaternion.LookRotation(normal);
        impactSparks.Play();
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0f, 1f, 0f, 0.4f);
        Gizmos.DrawCube(sweetSpotCenter, sweetSpotSize);
        Gizmos.color = Color.green;
        Gizmos.DrawWireCube(sweetSpotCenter, sweetSpotSize);
    }
}
