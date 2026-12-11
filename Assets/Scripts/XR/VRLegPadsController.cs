using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>
/// Creates and positions virtual Left & Right VR Cricket Leg Pads beneath the batsman's HMD
/// with "PlayerPad" tags, "Pads" layer, dull leather pad impact audio, and LBW evaluation hooks.
/// </summary>
public class VRLegPadsController : MonoBehaviour
{
    [Header("Audio Feedback")]
    [Tooltip("Dull cloth/leather 'thud' sound played when the cricket ball strikes the leg pads.")]
    public AudioClip padImpactClip;

    [Header("Pad Stance Geometry (Y = 0.05m to 0.55m)")]
    [SerializeField] private float padSeparation = 0.24f;
    [SerializeField] private float padHeightCenter = 0.30f;
    [SerializeField] private float padRadius = 0.075f;
    [SerializeField] private float padHeight = 0.50f;

    private XROrigin _xrOrigin;
    private Transform _padsRoot;
    private Transform _leftPad;
    private Transform _rightPad;
    private AudioClip _fallbackThudClip;

    private void Awake()
    {
        _xrOrigin = GetComponent<XROrigin>();
        _fallbackThudClip = CreateSyntheticPadThudClip();
        BuildLegPads();
    }

    private void LateUpdate()
    {
        if (_padsRoot == null || _xrOrigin == null || _xrOrigin.Camera == null) return;

        Vector3 headPos = _xrOrigin.Camera.transform.position;
        _padsRoot.position = new Vector3(headPos.x, 0f, headPos.z);

        // Orient pads slightly sideways in classic batting stance (mirrored for RHB vs LHB)
        var rig = GetComponent<VRCricketPlayerRig>();
        bool leftHanded = rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;
        float stanceYaw = leftHanded ? -72f : 72f;
        _padsRoot.rotation = Quaternion.Euler(0f, stanceYaw, 0f);
    }

    private void BuildLegPads()
    {
        GameObject rootObj = new GameObject("VR_Batsman_LegPads");
        rootObj.transform.SetParent(transform, false);
        _padsRoot = rootObj.transform;

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        Material padMat = new Material(urpLit != null ? urpLit : Shader.Find("Standard"))
        {
            color = new Color(0.92f, 0.93f, 0.95f)
        };

        _leftPad = CreatePad("LeftLegPad", new Vector3(-padSeparation * 0.5f, padHeightCenter, 0f), padMat);
        _rightPad = CreatePad("RightLegPad", new Vector3(padSeparation * 0.5f, padHeightCenter, 0f), padMat);
    }

    private Transform CreatePad(string padName, Vector3 localPos, Material mat)
    {
        GameObject padObj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        padObj.name = padName;
        padObj.transform.SetParent(_padsRoot, false);
        padObj.transform.localPosition = localPos;
        padObj.transform.localScale = new Vector3(padRadius * 2f, padHeight * 0.5f, padRadius * 2f);

        SafeAssignTag(padObj, "PlayerPad");
        int padsLayer = LayerMask.NameToLayer("Pads");
        if (padsLayer != -1) padObj.layer = padsLayer;

        Renderer rend = padObj.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.sharedMaterial = mat;
            // Invisible LBW collider: keep CapsuleCollider & VRPadImpactSensor active, hide mesh from VR camera
            rend.enabled = false;
        }

        AudioSource audio = padObj.AddComponent<AudioSource>();
        audio.playOnAwake = false;
        audio.spatialBlend = 1.0f;
        audio.minDistance = 0.4f;
        audio.maxDistance = 30f;

        VRPadImpactSensor sensor = padObj.AddComponent<VRPadImpactSensor>();
        sensor.Initialize(audio, padImpactClip != null ? padImpactClip : _fallbackThudClip);

        return padObj.transform;
    }

    private static void SafeAssignTag(GameObject obj, string tagName)
    {
        try
        {
            obj.tag = tagName;
        }
        catch
        {
            // Fallback silently if tag hasn't been imported yet
        }
    }

    private static AudioClip CreateSyntheticPadThudClip()
    {
        const int sampleRate = 44100;
        const float duration = 0.12f;
        int samplesLen = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create("SyntheticPadThud", samplesLen, 1, sampleRate, false);
        float[] data = new float[samplesLen];
        for (int i = 0; i < samplesLen; i++)
        {
            float t = i / (float)sampleRate;
            float env = Mathf.Exp(-t * 28f);
            data[i] = Mathf.Sin(2f * Mathf.PI * 105f * t) * env * 0.85f;
        }
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>
/// Attached to each VR Leg Pad collider to play the dull pad thud sound and
/// trigger CricketLBWManager evaluation on direct ball-pad impacts.
/// </summary>
public class VRPadImpactSensor : MonoBehaviour
{
    private AudioSource _audioSource;
    private AudioClip _padImpactClip;
    private float _lastHitTime = -10f;

    public void Initialize(AudioSource source, AudioClip clip)
    {
        _audioSource = source;
        _padImpactClip = clip;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!collision.gameObject.CompareTag("Ball") &&
            !collision.gameObject.CompareTag("CricketBall") &&
            collision.gameObject.GetComponent<BallPhysics>() == null)
        {
            return;
        }

        if ((Time.time - _lastHitTime) < 0.25f) return;
        _lastHitTime = Time.time;

        // Play dull cloth/leather pad thud immediately
        if (_audioSource != null && _padImpactClip != null)
        {
            float vol = Mathf.Clamp(collision.relativeVelocity.magnitude / 32f, 0.2f, 1.0f);
            _audioSource.pitch = Random.Range(0.92f, 1.04f);
            _audioSource.PlayOneShot(_padImpactClip, vol);
        }

        // Evaluate LBW rules (Bat priority + Pitching line + Impact line + Wicket prediction)
        if (CricketLBWManager.Instance != null)
        {
            Vector3 contactPt = collision.contactCount > 0 ? collision.GetContact(0).point : collision.transform.position;
            Rigidbody ballRb = collision.rigidbody;
            Vector3 incomingVel = ballRb != null ? ballRb.linearVelocity : -collision.relativeVelocity;

            var swingCtrl = FindAnyObjectByType<BatSwingController>();
            bool isOfferingShot = swingCtrl != null &&
                (swingCtrl.CurrentState == SwingLifecycleState.ActiveSwing ||
                 swingCtrl.CurrentState == SwingLifecycleState.FollowThrough);

            CricketLBWManager.Instance.EvaluatePadImpact(collision.gameObject, contactPt, incomingVel, isOfferingShot);
        }
    }
}
