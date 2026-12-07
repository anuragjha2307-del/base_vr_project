using UnityEngine;

/// <summary>
/// Synchronizes the 3D Bowler's run-up, arm rotation, and exact fingertip release point
/// with BallSpawner physics. Supports both Unity Humanoid AnimationEvents (OnBowlerReleaseFrame)
/// with a 0.75 normalizedTime watchdog AND procedural BowlerController kinematics.
/// </summary>
public class BowlerAnimationSync : MonoBehaviour
{
    [Header("References")]
    public Animator animator;
    public BallSpawner ballSpawner;
    [Tooltip("Empty transform attached to the bowler's right palm/fingers with ~0.04m grip offset.")]
    public Transform bowlerHandSocket;

    [Header("Animator Speed & Watchdog")]
    public float fastBowlerAnimatorSpeed = 1.15f;
    public float spinBowlerAnimatorSpeed = 0.85f;
    [Tooltip("Fallback normalizedTime threshold (0.70) at 12 o'clock apex to guarantee ball release even if clip lacks AnimationEvent.")]
    [Range(0.60f, 0.85f)]
    public float releaseFallbackNormalizedTime = 0.70f;
    public Vector3 palmGripLocalOffset = new Vector3(0f, -0.04f, 0.015f);

    [Header("Release Audio")]
    public AudioClip releaseWhooshClip;

    private AudioSource _audioSource;
    private bool _isDeliveryActive;
    private bool _hasReleasedBall;

    public bool HasReleasedBall => _hasReleasedBall;

    private void Awake()
    {
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (ballSpawner == null) ballSpawner = GetComponent<BallSpawner>();

        _audioSource = GetComponent<AudioSource>();
        if (_audioSource == null)
        {
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1.0f;
            _audioSource.playOnAwake = false;
            _audioSource.minDistance = 2f;
            _audioSource.maxDistance = 45f;
        }

        EnsureBowlerHandSocket();
        if (releaseWhooshClip == null)
        {
            releaseWhooshClip = CreateReleaseWhooshClip();
        }
    }

    /// <summary>
    /// Ensures a BowlerHandSocket exists on the Humanoid RightHand / RightMiddleProximal bone
    /// (or reuses the procedural wrist/hand socket) with a ~0.04m palm grip offset.
    /// </summary>
    public Transform EnsureBowlerHandSocket()
    {
        if (bowlerHandSocket == null && ballSpawner != null && ballSpawner.bowlerHandSocket != null)
        {
            bowlerHandSocket = ballSpawner.bowlerHandSocket;
        }

        if (bowlerHandSocket == null && animator != null && animator.isHuman)
        {
            Transform handBone = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
            if (handBone == null) handBone = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (handBone != null)
            {
                Transform existing = handBone.Find("BowlerHandSocket");
                if (existing != null)
                {
                    bowlerHandSocket = existing;
                }
                else
                {
                    GameObject socketObj = new GameObject("BowlerHandSocket");
                    socketObj.transform.SetParent(handBone, false);
                    socketObj.transform.localPosition = palmGripLocalOffset;
                    socketObj.transform.localRotation = Quaternion.identity;
                    bowlerHandSocket = socketObj.transform;
                }
            }
        }

        if (bowlerHandSocket != null && ballSpawner != null)
        {
            ballSpawner.bowlerHandSocket = bowlerHandSocket;
        }

        return bowlerHandSocket;
    }

    /// <summary>
    /// Prepares the bowler for a new delivery: sets Fast/Spin Animator speed, resets release latch,
    /// and locks the cricket ball inside BowlerHandSocket with kinematic physics & trail off.
    /// </summary>
    public void PrepareDeliverySync(bool isSpinBowler)
    {
        EnsureBowlerHandSocket();
        _hasReleasedBall = false;
        _isDeliveryActive = true;

        if (animator != null && animator.runtimeAnimatorController != null)
        {
            animator.speed = isSpinBowler ? spinBowlerAnimatorSpeed : fastBowlerAnimatorSpeed;
        }

        if (ballSpawner != null)
        {
            ballSpawner.PrepareBallInHand();
        }
    }

    public void EndDeliverySync()
    {
        _isDeliveryActive = false;
    }

    private void Update()
    {
        // Safety Watchdog for Animator clips that lack an explicit OnBowlerReleaseFrame AnimationEvent
        if (!_isDeliveryActive || _hasReleasedBall) return;
        if (animator == null || animator.runtimeAnimatorController == null) return;

        AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
        if (stateInfo.normalizedTime >= releaseFallbackNormalizedTime)
        {
            OnBowlerReleaseFrame();
        }
    }

    /// <summary>
    /// Primary Release Trigger: called by Unity AnimationEvent 'OnBowlerReleaseFrame'
    /// at the exact 12 o'clock arm apex (or by procedural BowlerController / 0.75 watchdog).
    /// Launches the cricket ball from the exact world position of BowlerHandSocket.position.
    /// </summary>
    public void OnBowlerReleaseFrame()
    {
        if (_hasReleasedBall) return;
        _hasReleasedBall = true;

        Physics.SyncTransforms();
        EnsureBowlerHandSocket();

        if (ballSpawner != null)
        {
            ballSpawner.OnBowlerReleaseEvent();
        }

        PlayReleaseWhooshSfx();
    }

    private void PlayReleaseWhooshSfx()
    {
        if (_audioSource != null && releaseWhooshClip != null)
        {
            _audioSource.pitch = Random.Range(0.94f, 1.08f);
            _audioSource.PlayOneShot(releaseWhooshClip, 0.42f);
        }
    }

    private static AudioClip CreateReleaseWhooshClip()
    {
        const int sampleRate = 22050;
        const float duration = 0.14f;
        int len = Mathf.RoundToInt(sampleRate * duration);
        float[] samples = new float[len];
        System.Random rng = new System.Random(1337);
        float lp = 0f;

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)len;
            float env = Mathf.Sin(t * Mathf.PI) * (1f - t * 0.35f);
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp = Mathf.Lerp(lp, white, 0.18f);
            samples[i] = lp * env * 0.55f;
        }

        AudioClip clip = AudioClip.Create("BowlerReleaseWhoosh", len, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
