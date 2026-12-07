using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

/// <summary>
/// VR Walk-in-Place (WIP) Locomotion System supporting:
/// - Vertical VR Headset oscillation step detection (1.5-3.5 Hz, 0.015m-0.08m amplitude, breathing deadzone)
/// - Optional Left/Right VR controller arm-swing speed boost (2.5 m/s march -> 5.5 m/s sprint)
/// - Smooth velocity damping with zero vertical camera shake
/// - 3 Context-Aware Modes:
///   1. WalkOut (Pavilion Dressing Room -> Striker Crease)
///   2. BattingStance (Paused/Disabled at crease so crouch/knee-bend never moves player)
///   3. PostShotRun (Re-enabled after bat hit so player can jog in place for 1, 2, or 3 runs)
/// </summary>
public class WalkInPlaceLocomotion : MonoBehaviour
{
    public enum LocomotionMode
    {
        WalkOut,
        BattingStance,
        PostShotRun
    }

    public static WalkInPlaceLocomotion Instance { get; private set; }

    [Header("Context Mode")]
    public LocomotionMode currentMode = LocomotionMode.WalkOut;

    [Header("Step Detection (Headset Vertical Bob)")]
    [Tooltip("Minimum vertical head bounce amplitude (m) to filter out breathing & micro-jitter.")]
    public float minStepAmplitude = 0.015f;
    [Tooltip("Maximum vertical head bounce amplitude (m) considered a natural march/jog step.")]
    public float maxStepAmplitude = 0.08f;
    [Tooltip("Valid step cadence frequency range (Hz): 1.5 Hz slow march to 3.5 Hz fast jog.")]
    public float minStepFrequencyHz = 1.5f;
    public float maxStepFrequencyHz = 3.5f;
    [Tooltip("Vertical velocity deadzone (m/s) below which tiny head movements are ignored.")]
    public float verticalVelDeadzone = 0.14f;
    [Tooltip("Hold duration (s) after each detected footstep to keep glide smooth between steps.")]
    public float stepHoldSeconds = 0.48f;

    [Header("Speed & Arm-Swing Boost")]
    public float minWalkSpeedMs = 2.5f;
    public float maxJogSpeedMs = 5.5f;
    public float velocityDamping = 8.0f;

    [Header("Running Between Wickets")]
    public float strikerPoppingCreaseZ = 1.22f;
    public float bowlerPoppingCreaseZ = 18.90f;

    [Header("Live Telemetry (Read-Only)")]
    public bool isWalkingInPlace;
    public float currentMoveSpeedMs;
    public float detectedStepFrequencyHz;
    public float currentArmSwingSpeedMs;
    public int completedRunsThisBall;

    private XROrigin _xrOrigin;
    private Camera _vrCamera;
    private readonly List<UnityEngine.XR.InputDevice> _handDevices = new List<UnityEngine.XR.InputDevice>();

    // Head oscillation tracking
    private float _prevHeadLocalY;
    private bool _hasPrevHeadY;
    private float _cycleMinY;
    private float _cycleMaxY;
    private bool _movingUp;
    private float _lastStepTime = -10f;
    private float _stepHoldTimer;

    // Post-shot running state
    private bool _runningTowardBowlerEnd = true;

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
        _xrOrigin = FindAnyObjectByType<XROrigin>();
        _vrCamera = _xrOrigin != null ? _xrOrigin.Camera : Camera.main;

        bool walkOut = PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive;
        currentMode = walkOut ? LocomotionMode.WalkOut : LocomotionMode.BattingStance;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void SetMode(LocomotionMode mode)
    {
        currentMode = mode;
        if (mode == LocomotionMode.BattingStance)
        {
            currentMoveSpeedMs = 0f;
            isWalkingInPlace = false;
            _stepHoldTimer = 0f;
        }
        else if (mode == LocomotionMode.PostShotRun)
        {
            completedRunsThisBall = 0;
            _runningTowardBowlerEnd = true;
        }
    }

    /// <summary>
    /// Called by BatCollision when the player strikes the ball -> enables PostShotRun WIP jogging.
    /// </summary>
    public void NotifyBatHit()
    {
        if (currentMode == LocomotionMode.WalkOut) return;
        SetMode(LocomotionMode.PostShotRun);
    }

    /// <summary>
    /// Called by CricketGameManager when the delivery finishes -> returns to BattingStance lock.
    /// </summary>
    public void NotifyBallOutcomeFinalized()
    {
        if (currentMode == LocomotionMode.PostShotRun)
        {
            SetMode(LocomotionMode.BattingStance);
            var rig = FindAnyObjectByType<VRCricketPlayerRig>();
            if (rig != null) rig.RecenterAtCrease();
        }
    }

    private void Update()
    {
        if (_xrOrigin == null) _xrOrigin = FindAnyObjectByType<XROrigin>();
        if (_vrCamera == null && _xrOrigin != null) _vrCamera = _xrOrigin.Camera;
        if (_xrOrigin == null || _vrCamera == null) return;

        // Sync WalkOut -> BattingStance automatically if PavilionWalkOutSequence finished
        if (currentMode == LocomotionMode.WalkOut &&
            (PavilionWalkOutSequence.Instance == null || !PavilionWalkOutSequence.Instance.IsWalkOutActive))
        {
            SetMode(LocomotionMode.BattingStance);
        }

        // Mode 2: BattingStance -> strictly pause WIP so batting crouch/knee-bend NEVER drifts player!
        if (currentMode == LocomotionMode.BattingStance)
        {
            currentMoveSpeedMs = 0f;
            isWalkingInPlace = false;
            return;
        }

        float dt = Time.deltaTime;
        if (dt <= 0.0001f) return;

        UpdateStepDetection(dt);
        UpdateArmSwingSpeed();

        // Compute target speed (2.5 m/s slow march -> 5.5 m/s fast jog with arm swing)
        float targetSpeed = 0f;
        if (isWalkingInPlace)
        {
            float cadenceNorm = Mathf.InverseLerp(minStepFrequencyHz, maxStepFrequencyHz, detectedStepFrequencyHz);
            float armNorm = Mathf.InverseLerp(0.4f, 3.2f, currentArmSwingSpeedMs);
            float blend = Mathf.Clamp01(cadenceNorm * 0.55f + armNorm * 0.45f);
            targetSpeed = Mathf.Lerp(minWalkSpeedMs, maxJogSpeedMs, blend);
        }

        // Smooth velocity damping (zero jitter, zero vertical camera shake)
        currentMoveSpeedMs = Mathf.Lerp(currentMoveSpeedMs, targetSpeed, 1f - Mathf.Exp(-velocityDamping * dt));
        if (currentMoveSpeedMs < 0.05f) return;

        float stepDist = currentMoveSpeedMs * dt;
        if (currentMode == LocomotionMode.WalkOut)
        {
            ApplyWalkOutMovement(stepDist);
        }
        else if (currentMode == LocomotionMode.PostShotRun)
        {
            ApplyRunningBetweenWicketsMovement(stepDist);
        }
    }

    private void UpdateStepDetection(float dt)
    {
        // Optional PC Desktop Simulator test shortcut: hold Left Shift + W to simulate marching in place
        bool simMarch = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.leftShiftKey.isPressed && Keyboard.current.wKey.isPressed)
        {
            simMarch = true;
        }
#endif
        if (simMarch)
        {
            detectedStepFrequencyHz = 2.4f;
            _stepHoldTimer = stepHoldSeconds;
            isWalkingInPlace = true;
            return;
        }

        float headLocalY = _vrCamera.transform.localPosition.y;
        if (!_hasPrevHeadY)
        {
            _prevHeadLocalY = headLocalY;
            _cycleMinY = headLocalY;
            _cycleMaxY = headLocalY;
            _hasPrevHeadY = true;
            return;
        }

        float velY = (headLocalY - _prevHeadLocalY) / dt;
        _prevHeadLocalY = headLocalY;

        if (headLocalY < _cycleMinY) _cycleMinY = headLocalY;
        if (headLocalY > _cycleMaxY) _cycleMaxY = headLocalY;

        // Detect peak-to-trough vertical oscillation transitions above breathing deadzone
        if (Mathf.Abs(velY) >= verticalVelDeadzone)
        {
            bool nowMovingUp = velY > 0f;
            if (nowMovingUp != _movingUp)
            {
                _movingUp = nowMovingUp;
                float amp = _cycleMaxY - _cycleMinY;
                _cycleMinY = headLocalY;
                _cycleMaxY = headLocalY;

                // Register footstep when amplitude is within natural march/jog window (0.015m - 0.08m)
                if (amp >= minStepAmplitude && amp <= maxStepAmplitude * 1.4f)
                {
                    float now = Time.time;
                    float period = now - _lastStepTime;
                    _lastStepTime = now;

                    // Accept first step immediately, or validate 1.5 - 3.5 Hz cadence on subsequent steps
                    float freq = period > 0.05f ? (1f / period) : 2.0f;
                    if (period > 1.2f || (freq >= minStepFrequencyHz * 0.75f && freq <= maxStepFrequencyHz * 1.25f))
                    {
                        detectedStepFrequencyHz = Mathf.Clamp(freq, minStepFrequencyHz, maxStepFrequencyHz);
                        _stepHoldTimer = stepHoldSeconds;
                    }
                }
            }
        }

        if (_stepHoldTimer > 0f)
        {
            _stepHoldTimer -= dt;
            isWalkingInPlace = true;
        }
        else
        {
            isWalkingInPlace = false;
        }
    }

    private void UpdateArmSwingSpeed()
    {
        float maxSpeed = 0f;
        _handDevices.Clear();
        InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.Controller, _handDevices);
        for (int i = 0; i < _handDevices.Count; i++)
        {
            if (_handDevices[i].TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceVelocity, out Vector3 vel))
            {
                // Horizontal + vertical arm pump magnitude
                float spd = vel.magnitude;
                if (spd > maxSpeed) maxSpeed = spd;
            }
        }
        currentArmSwingSpeedMs = Mathf.Lerp(currentArmSwingSpeedMs, maxSpeed, Time.deltaTime * 10f);
    }

    private void ApplyWalkOutMovement(float stepDist)
    {
        if (PavilionWalkOutSequence.Instance != null)
        {
            PavilionWalkOutSequence.Instance.AdvanceWalkOutByStep(stepDist);
        }
    }

    private void ApplyRunningBetweenWicketsMovement(float stepDist)
    {
        // Run cleanly along the pitch corridor parallel to the 22-yard strip (X offset = -1.25m outside pitch)
        Vector3 pos = _xrOrigin.transform.position;
        float dirZ = _runningTowardBowlerEnd ? 1f : -1f;
        pos.z += dirZ * stepDist;
        pos.y = 0f;

        if (_runningTowardBowlerEnd && pos.z >= bowlerPoppingCreaseZ)
        {
            pos.z = bowlerPoppingCreaseZ;
            _runningTowardBowlerEnd = false;
            completedRunsThisBall++;
        }
        else if (!_runningTowardBowlerEnd && pos.z <= strikerPoppingCreaseZ)
        {
            pos.z = strikerPoppingCreaseZ;
            _runningTowardBowlerEnd = true;
            completedRunsThisBall++;
        }

        _xrOrigin.transform.position = pos;
    }
}
