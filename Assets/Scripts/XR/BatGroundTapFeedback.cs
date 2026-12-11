using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Detects when the bottom toe of the VR cricket bat taps or touches the pitch/crease
/// ("taking guard") and triggers a realistic velocity-scaled willow-on-clay tap sound
/// plus a subtle controller haptic pulse — with strict cooldown & lift-reset anti-spam.
/// </summary>
[DisallowMultipleComponent]
public class BatGroundTapFeedback : MonoBehaviour
{
    [Header("Bat Toe Sensor")]
    [Tooltip("Local offset from bat root to the bottom toe of the blade.")]
    public Vector3 toeLocalOffset = new Vector3(0f, 0.015f, 0f);
    public float toeSensorRadius = 0.04f;

    [Header("Anti-Spam & Velocity Thresholds")]
    [Tooltip("Minimum toe approach speed (m/s) required to trigger a ground tap.")]
    public float minTapVelocity = 0.25f;
    [Tooltip("Speed (m/s) at which tap volume reaches maximum (0.85).")]
    public float maxTapVelocity = 2.50f;
    [Tooltip("Minimum seconds between consecutive ground tap sounds.")]
    public float tapCooldown = 0.22f;
    [Tooltip("Toe must lift this high (meters) above contact height before another tap can fire.")]
    public float liftResetHeight = 0.03f;

    [Header("Audio & Haptics")]
    public AudioClip batGroundTapClip;
    [Range(0f, 1f)] public float minTapVolume = 0.25f;
    [Range(0f, 1f)] public float maxTapVolume = 0.85f;
    [Range(0f, 1f)] public float hapticAmplitude = 0.25f;
    public float hapticDuration = 0.04f;
    public float hapticFrequencyHz = 140f;

    private Transform _toeTransform;
    private AudioSource _audioSource;
    private Rigidbody _rb;
    private IXRSelectInteractable _interactable;
    private TwoHandedVRBat _twoHandedBat;

    private Vector3 _prevToeWorldPos;
    private float _toeSpeed;
    private float _lastTapTime = -10f;
    private float _lastContactY = 0f;
    private bool _hasLiftedOffGround = true;
    private bool _isTouchingGround = false;
    private int _pitchLayer = -1;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _interactable = GetComponent<IXRSelectInteractable>();
        _twoHandedBat = GetComponent<TwoHandedVRBat>();
        _pitchLayer = LayerMask.NameToLayer("Pitch");

        SetupToeSensor();
        SetupAudioSource();

        _prevToeWorldPos = _toeTransform.position;
    }

    private void FixedUpdate()
    {
        if (_toeTransform == null) return;

        Vector3 currentPos = _toeTransform.position;
        float dt = Time.fixedDeltaTime;
        if (dt > 0.0001f)
        {
            _toeSpeed = (currentPos - _prevToeWorldPos).magnitude / dt;
        }
        _prevToeWorldPos = currentPos;

        // Require the toe to lift > 3cm off the pitch before another tap can trigger
        if (!_hasLiftedOffGround && !_isTouchingGround && currentPos.y > (_lastContactY + liftResetHeight))
        {
            _hasLiftedOffGround = true;
        }
    }

    private void SetupToeSensor()
    {
        Transform existing = transform.Find("BatToeSensor");
        if (existing != null)
        {
            _toeTransform = existing;
        }
        else
        {
            GameObject sensorObj = new GameObject("BatToeSensor");
            sensorObj.transform.SetParent(transform, false);
            sensorObj.transform.localPosition = toeLocalOffset;
            _toeTransform = sensorObj.transform;
        }

        SphereCollider col = _toeTransform.GetComponent<SphereCollider>();
        if (col == null) col = _toeTransform.gameObject.AddComponent<SphereCollider>();
        col.radius = toeSensorRadius;
        col.isTrigger = true;

        BatToeSensorRelay relay = _toeTransform.GetComponent<BatToeSensorRelay>();
        if (relay == null) relay = _toeTransform.gameObject.AddComponent<BatToeSensorRelay>();
        relay.owner = this;
    }

    private void SetupAudioSource()
    {
        GameObject emitter = new GameObject("BatGroundTap_AudioEmitter");
        emitter.transform.SetParent(_toeTransform, false);
        _audioSource = emitter.AddComponent<AudioSource>();
        _audioSource.playOnAwake = false;
        _audioSource.spatialBlend = 1.0f;
        _audioSource.rolloffMode = AudioRolloffMode.Logarithmic;
        _audioSource.minDistance = 0.35f;
        _audioSource.maxDistance = 25f;

        if (batGroundTapClip == null)
        {
            batGroundTapClip = CreateSyntheticBatGroundTapClip();
        }
    }

    internal void HandleToeTriggerEnter(Collider other)
    {
        if (!IsGroundOrPitchSurface(other)) return;
        _isTouchingGround = true;
        TryTriggerGroundTap(_toeTransform.position.y);
    }

    internal void HandleToeTriggerExit(Collider other)
    {
        if (!IsGroundOrPitchSurface(other)) return;
        _isTouchingGround = false;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision == null || collision.collider == null) return;
        if (!IsGroundOrPitchSurface(collision.collider)) return;

        float contactY = collision.contactCount > 0 ? collision.GetContact(0).point.y : _toeTransform.position.y;
        float speed = Mathf.Max(_toeSpeed, collision.relativeVelocity.magnitude);
        TryTriggerGroundTap(contactY, speed);
    }

    private void TryTriggerGroundTap(float contactY, float overrideSpeed = -1f)
    {
        if (!_hasLiftedOffGround) return;
        if ((Time.time - _lastTapTime) < tapCooldown) return;

        float speed = overrideSpeed >= 0f ? overrideSpeed : _toeSpeed;
        if (_rb != null && _toeTransform != null)
        {
            speed = Mathf.Max(speed, _rb.GetPointVelocity(_toeTransform.position).magnitude);
        }

        if (speed < minTapVelocity) return;

        _lastTapTime = Time.time;
        _lastContactY = contactY;
        _hasLiftedOffGround = false;

        float t = Mathf.InverseLerp(minTapVelocity, Mathf.Max(minTapVelocity + 0.1f, maxTapVelocity), speed);
        float volume = Mathf.Lerp(minTapVolume, maxTapVolume, t);

        if (_audioSource != null && batGroundTapClip != null)
        {
            _audioSource.pitch = Random.Range(0.94f, 1.06f);
            _audioSource.PlayOneShot(batGroundTapClip, volume);
        }

        SendSubtleTapHaptics();
    }

    private bool IsGroundOrPitchSurface(Collider col)
    {
        if (col == null) return false;
        GameObject go = col.gameObject;

        // Explicitly ignore ball, pads, player, bat, stumps
        if (go.CompareTag("CricketBall") || go.CompareTag("Ball") || go.CompareTag("BatsmanPad") ||
            go.CompareTag("Player") || go.CompareTag("Bat") || go.GetComponent<BallPhysics>() != null)
        {
            return false;
        }

        if (go.CompareTag("CricketPitch") || go.CompareTag("Ground") || go.CompareTag("Outfield") || go.CompareTag("Pitch"))
        {
            return true;
        }

        if (_pitchLayer != -1 && go.layer == _pitchLayer)
        {
            return true;
        }

        string n = go.name;
        return n.Contains("Pitch_22Yards") || n.Contains("Outfield") || n.Contains("Ground") || n.Contains("Grass");
    }

    private void SendSubtleTapHaptics()
    {
        bool sentViaInteractor = false;

        if (_interactable != null)
        {
            var interactors = _interactable.interactorsSelecting;
            for (int i = 0; i < interactors.Count; i++)
            {
                IXRSelectInteractor interactor = interactors[i];
                if (interactor is Component comp)
                {
                    HapticImpulsePlayer hapticPlayer = comp.GetComponentInParent<HapticImpulsePlayer>();
                    if (hapticPlayer != null)
                    {
                        hapticPlayer.SendHapticImpulse(hapticAmplitude, hapticDuration, hapticFrequencyHz);
                        sentViaInteractor = true;
                        continue;
                    }
                }

                if (interactor is XRBaseInputInteractor inputInteractor)
                {
                    inputInteractor.SendHapticImpulse(hapticAmplitude, hapticDuration);
                    sentViaInteractor = true;
                }
            }
        }

        // Fallback for sticky-held auto-equipped bat (when XRGrabInteractable isn't actively selecting)
        if (!sentViaInteractor && _twoHandedBat != null && _twoHandedBat.IsHeld)
        {
            SendXRNodeHaptic(XRNode.RightHand);
            if (_twoHandedBat.IsTwoHanded)
            {
                SendXRNodeHaptic(XRNode.LeftHand);
            }
        }
    }

    private void SendXRNodeHaptic(XRNode node)
    {
        InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        if (dev.isValid && dev.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
        {
            dev.SendHapticImpulse(0u, hapticAmplitude, hapticDuration);
        }
    }

    /// <summary>
    /// Synthesizes a crisp, dry willow-on-hard-clay tap sound (short woody thud + high-frequency clay grit)
    /// so ground tapping works immediately without requiring an external AudioClip asset.
    /// </summary>
    private static AudioClip CreateSyntheticBatGroundTapClip()
    {
        const int sampleRate = 44100;
        const float duration = 0.085f;
        int samples = Mathf.RoundToInt(sampleRate * duration);
        float[] data = new float[samples];

        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 58f);
            float woodBody = Mathf.Sin(2f * Mathf.PI * 240f * t) * 0.55f +
                             Mathf.Sin(2f * Mathf.PI * 520f * t) * 0.30f;
            float clayTransient = (t < 0.012f)
                ? (Mathf.Sin(2f * Mathf.PI * 1450f * t) * 0.35f * Mathf.Exp(-t * 220f))
                : 0f;
            data[i] = Mathf.Clamp((woodBody + clayTransient) * env, -1f, 1f);
        }

        AudioClip clip = AudioClip.Create("BatGroundTapSFX", samples, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>
/// Trigger relay attached to the BatToeSensor child collider.
/// </summary>
public class BatToeSensorRelay : MonoBehaviour
{
    [HideInInspector] public BatGroundTapFeedback owner;

    private void OnTriggerEnter(Collider other)
    {
        if (owner != null) owner.HandleToeTriggerEnter(other);
    }

    private void OnTriggerExit(Collider other)
    {
        if (owner != null) owner.HandleToeTriggerExit(other);
    }
}
