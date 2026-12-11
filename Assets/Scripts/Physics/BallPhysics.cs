using UnityEngine;

/// <summary>
/// Realistic Cricket Ball Physics simulation including aerodynamic drag, 
/// Magnus effect (swing/drift), seam tilt, and bounce sound/vfx.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
public class BallPhysics : MonoBehaviour
{
    [Header("Ball Physical Specifications")]
    [Tooltip("Standard cricket ball mass is ~159.5 to 163 grams (0.16 kg)")]
    public float ballMass = 0.16f;
    [Tooltip("Standard cricket ball radius is ~0.036m (7.2cm diameter)")]
    public float ballRadius = 0.036f;

    [Header("Aerodynamics & Swing (Magnus Effect)")]
    [Tooltip("Air density at standard sea level (kg/m^3)")]
    public float airDensity = 1.225f;
    [Tooltip("Drag coefficient for smooth leather cricket ball (~0.30 - 0.40)")]
    public float dragCoefficient = 0.35f;
    [Tooltip("Magnus lift/swing coefficient")]
    public float magnusCoefficient = 0.000045f;
    [Tooltip("Enable Magnus lateral swing force in flight")]
    public bool enableSwingPhysics = true;

    [Header("Seam & Swing Direction")]
    [Tooltip("Current angular velocity/spin vector in rad/s")]
    public Vector3 spinAxis = Vector3.up;
    public float spinRPM = 1800f; // Typical fast bowler seam backspin ~1500-2200 RPM
    [Tooltip("If true (ReverseSwing), suppresses early swing and triggers sharp late swing in the second half of flight.")]
    public bool lateSwingOnly = false;

    [Header("Post-Bounce Seam Cut & Spin Turn")]
    [Tooltip("True when bowled by a Spin Bowler (75-95 km/h); false for Fast Bowler (125-150 km/h).")]
    public bool isSpinDelivery = false;
    [Tooltip("Spin direction for spin deliveries: +1 = Off-Break (turns inward to RHB), -1 = Leg-Break (turns away from RHB), 0 = Straight/Flipper.")]
    public float spinTurnDirection = 0f;
    [Tooltip("Pitch wear/turn multiplier (0.7 = flat deck, 1.0 = normal, 1.35 = Day-5 turner).")]
    [Range(0.5f, 1.5f)]
    public float pitchTurnFactor = 1.0f;
    [Tooltip("Lateral X velocity kick applied immediately upon pitching (Incutter, Outcutter, OffSpin, LegSpin, Googly).")]
    public float postBounceLateralVelocity = 0f;
    [Tooltip("Additional vertical Y bounce multiplier upon pitching (<1 = Flipper skid, >1 = TopSpin/Seam extra bounce).")]
    public float postBounceVerticalMultiplier = 1.0f;
    [Tooltip("Additional forward Z speed multiplier upon pitching (>1 = Flipper fast skid).")]
    public float postBounceForwardMultiplier = 1.0f;
    [Tooltip("Batting popping crease Z coordinate used to measure delivery pitch length (Yorker/Full/Good/Short).")]
    public float battingCreaseZ = 1.22f;
    [Tooltip("Assigned delivery length classification for authentic post-bounce rebound height.")]
    public BallSpawner.DeliveryLength deliveryLength = BallSpawner.DeliveryLength.Good;
    [Tooltip("Target arrival height (meters) at the batting crease. If <= 0, auto-derived from pitch distance.")]
    public float targetArrivalHeightAtCrease = -1f;
    [Tooltip("When true (Spin Bowler), OnPitchBounce solves exact one-time postBounceVx so the ball turns sharply onto targetCreaseX.")]
    public bool useTargetLockedCreaseX = false;
    [Tooltip("Intended final X coordinate at the batting crease ([-0.35m, +0.35m] playable channel).")]
    public float targetCreaseX = 0.10f;

    [Header("Visual Pitch Bounce Marker")]
    [Tooltip("Spawns a brief, subtle white ring decal on the exact pitchPoint where the ball bounced.")]
    public bool showPitchBounceMarker = true;
    public float pitchMarkerDuration = 2.6f;

    [Header("Ball Trail (Disabled in Live VR Gameplay)")]
    [Tooltip("Keep false during live VR gameplay so no red/white trajectory line clutters the pitch.")]
    public bool enableBallTrailInGameplay = false;

    [Header("Audio & Effects")]
    public AudioClip pitchBounceClip;
    public AudioClip batHitClip;
    public ParticleSystem pitchDustParticles;
    public TrailRenderer ballTrail;

    private Rigidbody _rb;
    private SphereCollider _collider;
    private AudioSource _audioSource;
    private Renderer _renderer;
    private bool _hasPitched = false;
    private bool _wasHitByBat = false;
    private Vector3 _baseLocalScale = new Vector3(0.072f, 0.072f, 0.072f);
    private Vector3 _preBounceVelocity;
    private float _crossSectionalArea;
    private static Camera _cachedMainCamera;
    private static Material _cachedLeatherMaterial;
    private static Material _cachedWhiteLeatherMaterial;
    private static Material _cachedTrailMaterial;
    private static Material _cachedPitchMarkerMaterial;
    private static PhysicsMaterial _cachedCricketPitchPhysicsMat;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticCache()
    {
        _cachedMainCamera = null;
        _cachedLeatherMaterial = null;
        _cachedWhiteLeatherMaterial = null;
        _cachedTrailMaterial = null;
        _cachedPitchMarkerMaterial = null;
        _cachedCricketPitchPhysicsMat = null;
    }

    public bool HasPitched => _hasPitched;
    public Rigidbody Rb => _rb;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _collider = GetComponent<SphereCollider>();
        _audioSource = GetComponent<AudioSource>();
        _renderer = GetComponent<Renderer>();
        _baseLocalScale = transform.localScale.x > 0.001f ? transform.localScale : new Vector3(0.072f, 0.072f, 0.072f);

        if (_audioSource == null)
        {
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1.0f; // Full 3D spatial audio for VR
            _audioSource.playOnAwake = false;
        }

        ConfigurePhysicsProperties();
        ApplyLeatherVisuals();
    }

    public void ApplyLeatherVisuals()
    {
        if (_renderer == null) _renderer = GetComponent<Renderer>();
        if (_renderer != null)
        {
            // Always use high-contrast red leather ball in both Day and Night Mode so floodlight glare never hides it
            Material mat = GetOrCreateLeatherMaterial();
            bool isNightMatch = StadiumBuilder.Instance != null && StadiumBuilder.Instance.isNightMode;
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", isNightMatch ? new Color(0.35f, 0.012f, 0.012f) : new Color(0.14f, 0.005f, 0.005f));
            }
            _renderer.sharedMaterial = mat;
            _renderer.enabled = true;
            _renderer.allowOcclusionWhenDynamic = false;
        }

        if (ballTrail == null) ballTrail = GetComponent<TrailRenderer>();
        if (ballTrail != null && !_wasHitByBat)
        {
            ballTrail.Clear();
            ballTrail.enabled = enableBallTrailInGameplay;
            if (enableBallTrailInGameplay)
            {
                ballTrail.sharedMaterial = GetOrCreateTrailMaterial();
                ballTrail.startWidth = 0.02f;
                ballTrail.endWidth = 0.0f;
                ballTrail.startColor = new Color(0.85f, 0.12f, 0.12f, 0.22f);
                ballTrail.endColor = new Color(0.85f, 0.12f, 0.12f, 0.0f);
            }
        }

        // Guarantee no LineRenderer trajectory line is ever enabled on the ball itself in VR gameplay
        LineRenderer ballLine = GetComponent<LineRenderer>();
        if (ballLine != null)
        {
            ballLine.enabled = false;
        }
    }

    /// <summary>
    /// Creates and caches a crisp White ODI/T20 match ball material for Night Mode under floodlights.
    /// </summary>
    public static Material GetOrCreateWhiteLeatherMaterial()
    {
        if (_cachedWhiteLeatherMaterial != null) return _cachedWhiteLeatherMaterial;

        int texW = 256, texH = 128;
        Texture2D whiteTex = new Texture2D(texW, texH, TextureFormat.RGBA32, true);
        Color whiteLeather = new Color(0.95f, 0.96f, 0.97f);
        Color darkSeam = new Color(0.16f, 0.18f, 0.22f);

        for (int y = 0; y < texH; y++)
        {
            float v = (float)y / texH;
            bool isSeam = Mathf.Abs(v - 0.5f) < 0.045f;
            for (int x = 0; x < texW; x++)
            {
                float grain = 0.94f + Mathf.PerlinNoise(x * 0.35f, y * 0.35f) * 0.08f;
                bool stitch = isSeam && ((x % 6) < 3) && (Mathf.Abs(v - 0.475f) < 0.012f || Mathf.Abs(v - 0.525f) < 0.012f);
                whiteTex.SetPixel(x, y, stitch ? darkSeam : whiteLeather * grain);
            }
        }
        whiteTex.Apply(true);

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        if (urpLit == null) urpLit = Shader.Find("Standard");
        Material mat = new Material(urpLit);
        mat.name = "CricketBall_WhiteODI_Mat";
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        mat.color = Color.white;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", whiteTex);
        mat.mainTexture = whiteTex;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.58f);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.18f, 0.19f, 0.21f)); // Subtle floodlight visibility pop
        }
        _cachedWhiteLeatherMaterial = mat;
        return _cachedWhiteLeatherMaterial;
    }

    private static Material GetOrCreateTrailMaterial()
    {
        if (_cachedTrailMaterial != null) return _cachedTrailMaterial;

        Shader trailShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (trailShader == null) trailShader = Shader.Find("Sprites/Default");
        if (trailShader == null) trailShader = Shader.Find("Universal Render Pipeline/Unlit");

        Material mat = new Material(trailShader);
        mat.name = "CricketBallTrail_Mat";
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 3000;
        _cachedTrailMaterial = mat;
        return _cachedTrailMaterial;
    }

    /// <summary>
    /// Creates and caches a realistic red leather cricket ball material with pebbled leather grain,
    /// subtle polish sheen, and a raised white-stitched equatorial seam + normal map.
    /// </summary>
    public static Material GetOrCreateLeatherMaterial()
    {
        if (_cachedLeatherMaterial != null) return _cachedLeatherMaterial;

        const int width = 512;
        const int height = 256;

        Texture2D albedoTex = new Texture2D(width, height, TextureFormat.RGBA32, true);
        albedoTex.wrapMode = TextureWrapMode.Repeat;
        albedoTex.filterMode = FilterMode.Bilinear;

        Texture2D normalTex = new Texture2D(width, height, TextureFormat.RGBA32, true, true);
        normalTex.wrapMode = TextureWrapMode.Repeat;
        normalTex.filterMode = FilterMode.Bilinear;

        float[,] heightMap = new float[width, height];

        Color deepCrimson = new Color(0.56f, 0.012f, 0.012f, 1f);
        Color cherryLeather = new Color(0.78f, 0.028f, 0.020f, 1f);
        Color stitchCream = new Color(0.86f, 0.78f, 0.66f, 1f);
        Color seamShadow = new Color(0.18f, 0.008f, 0.008f, 1f);

        for (int y = 0; y < height; y++)
        {
            float v = y / (float)(height - 1); // 0..1 from pole to pole, 0.5 = equator
            float distFromEquator = Mathf.Abs(v - 0.5f);

            for (int x = 0; x < width; x++)
            {
                float u = x / (float)(width - 1);

                // Multi-octave deterministic leather pore/pebble noise
                float n1 = Mathf.PerlinNoise(u * 24f, v * 12f);
                float n2 = Mathf.PerlinNoise(u * 72f + 13.7f, v * 36f + 5.1f);
                float grain = n1 * 0.55f + n2 * 0.45f;

                Color col = Color.Lerp(deepCrimson, cherryLeather, grain);
                float h = 0.35f + grain * 0.14f;

                // Equatorial stitched seam (central groove + 2 raised ridges + 4 rows of white stitches)
                if (distFromEquator < 0.055f)
                {
                    // Central leather join groove
                    if (distFromEquator < 0.008f)
                    {
                        col = Color.Lerp(col, seamShadow, 0.75f);
                        h = 0.18f;
                    }
                    else
                    {
                        // Raised seam lip
                        float ridge = Mathf.Sin(((distFromEquator - 0.008f) / 0.047f) * Mathf.PI);
                        h += ridge * 0.35f;

                        // 4 rows of dashed linen stitches (2 on each side of central groove)
                        bool innerRow = Mathf.Abs(distFromEquator - 0.018f) < 0.0045f;
                        bool outerRow = Mathf.Abs(distFromEquator - 0.038f) < 0.0045f;
                        if (innerRow || outerRow)
                        {
                            float stitchPhase = Mathf.Repeat(u * 56f + (outerRow ? 0.5f : 0f), 1f);
                            if (stitchPhase < 0.56f)
                            {
                                col = stitchCream;
                                h += 0.32f;
                            }
                        }
                    }
                }

                albedoTex.SetPixel(x, y, col);
                heightMap[x, y] = h;
            }
        }
        albedoTex.Apply(true);

        // Convert heightmap to tangent-space normal map
        const float bumpStrength = 3.2f;
        for (int y = 0; y < height; y++)
        {
            int yPrev = Mathf.Max(0, y - 1);
            int yNext = Mathf.Min(height - 1, y + 1);
            for (int x = 0; x < width; x++)
            {
                int xPrev = (x - 1 + width) % width;
                int xNext = (x + 1) % width;

                float dx = (heightMap[xNext, y] - heightMap[xPrev, y]) * bumpStrength;
                float dy = (heightMap[x, yNext] - heightMap[x, yPrev]) * bumpStrength;

                Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                normalTex.SetPixel(x, y, new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f));
            }
        }
        normalTex.Apply(true);

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        Material mat = new Material(urpLit != null ? urpLit : Shader.Find("Standard"));
        mat.name = "RealRedLeatherCricketBall_Mat";
        mat.color = Color.white;
        mat.mainTexture = albedoTex;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", albedoTex);

        if (mat.HasProperty("_BumpMap"))
        {
            mat.SetTexture("_BumpMap", normalTex);
            mat.SetFloat("_BumpScale", 1.15f);
            mat.EnableKeyword("_NORMALMAP");
        }
        if (mat.HasProperty("_Smoothness"))
        {
            mat.SetFloat("_Smoothness", 0.26f);
        }
        if (mat.HasProperty("_Metallic"))
        {
            mat.SetFloat("_Metallic", 0.02f);
        }

        _cachedLeatherMaterial = mat;
        return _cachedLeatherMaterial;
    }

    /// <summary>
    /// Creates and caches the official CricketPitchMaterial (Bounciness 0.72, Friction 0.25,
    /// BounceCombine Maximum, FrictionCombine Minimum) shared by both Ball and Pitch colliders.
    /// </summary>
    public static PhysicsMaterial GetOrCreateCricketPitchPhysicsMaterial()
    {
        if (_cachedCricketPitchPhysicsMat != null) return _cachedCricketPitchPhysicsMat;

        _cachedCricketPitchPhysicsMat = new PhysicsMaterial("CricketPitchMaterial")
        {
            bounciness = 0.72f,
            dynamicFriction = 0.25f,
            staticFriction = 0.25f,
            bounceCombine = PhysicsMaterialCombine.Maximum,
            frictionCombine = PhysicsMaterialCombine.Minimum
        };
        return _cachedCricketPitchPhysicsMat;
    }

    /// <summary>
    /// Configures Rigidbody, SphereCollider, PhysicsMaterial, and 120 Hz fixed timestep
    /// to exact ICC/MCC physical specs so high-speed balls never tunnel or die flat.
    /// </summary>
    public void ConfigurePhysicsProperties()
    {
        // 90 Hz VR-synced physics timestep (prevents spiral-of-death lag while keeping Continuous Dynamic crisp)
        if (Time.fixedDeltaTime > 0.0112f)
        {
            Time.fixedDeltaTime = 0.0111f;
        }

        if (_rb == null) _rb = GetComponent<Rigidbody>();
        if (_collider == null) _collider = GetComponent<SphereCollider>();

        _rb.mass = ballMass;
        _rb.interpolation = RigidbodyInterpolation.Interpolate;
        _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        _rb.linearDamping = 0.02f;
        _rb.angularDamping = 0.05f;

        float scale = Mathf.Max(0.001f, transform.localScale.x);
        _collider.radius = ballRadius / scale;
        _collider.sharedMaterial = GetOrCreateCricketPitchPhysicsMaterial();
        _crossSectionalArea = Mathf.PI * ballRadius * ballRadius;
    }

    /// <summary>
    /// Launch the ball with specified velocity and spin vector.
    /// </summary>
    public void Launch(Vector3 initialVelocity, Vector3 initialSpinAxis, float rpm)
    {
        _hasPitched = false;
        _wasHitByBat = false;
        transform.localScale = _baseLocalScale;
        if (_collider != null)
        {
            _collider.radius = ballRadius / Mathf.Max(0.001f, _baseLocalScale.x);
        }
        _rb.isKinematic = false;
        _rb.linearVelocity = initialVelocity;

        // Convert RPM to Rad/s (1 RPM = 2*PI / 60 rad/s)
        float radPerSec = rpm * (2f * Mathf.PI / 60f);
        _rb.angularVelocity = initialSpinAxis.normalized * radPerSec;
        spinAxis = initialSpinAxis.normalized;
        spinRPM = rpm;

        if (ballTrail != null)
        {
            ballTrail.Clear();
            ballTrail.enabled = enableBallTrailInGameplay;
        }
    }

    /// <summary>
    /// Guarantees the ball stays 100% visible with a crisp white-gold aerodynamic trail
    /// after bat contact until fielded or crossing the boundary rope.
    /// </summary>
    public void NotifyHitByBat(bool isSweetSpot)
    {
        _wasHitByBat = true;
        _hasPitched = true; // Prevent post-hit ground bounces from running delivery pitch-bounce override
        gameObject.SetActive(true);

        if (_renderer == null) _renderer = GetComponent<Renderer>();
        if (_renderer != null)
        {
            _renderer.enabled = true;
            _renderer.allowOcclusionWhenDynamic = false;
        }

        if (_rb != null)
        {
            _rb.isKinematic = false;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        if (ballTrail == null) ballTrail = GetComponent<TrailRenderer>();
        if (ballTrail == null) ballTrail = gameObject.AddComponent<TrailRenderer>();

        ballTrail.sharedMaterial = GetOrCreateTrailMaterial();
        ballTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ballTrail.receiveShadows = false;
        ballTrail.time = 0.45f;
        ballTrail.minVertexDistance = 0.08f;
        ballTrail.startWidth = 0.08f;
        ballTrail.endWidth = 0.0f;

        Gradient grad = new Gradient();
        if (isSweetSpot)
        {
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(1f, 0.843f, 0f), 0.45f),
                    new GradientColorKey(new Color(1f, 0.843f, 0f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.80f, 0f),
                    new GradientAlphaKey(0.45f, 0.45f),
                    new GradientAlphaKey(0.0f, 1f)
                }
            );
        }
        else
        {
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(0.902f, 0.933f, 0.973f), 0.45f),
                    new GradientColorKey(new Color(1f, 0.843f, 0f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.80f, 0f),
                    new GradientAlphaKey(0.35f, 0.45f),
                    new GradientAlphaKey(0.0f, 1f)
                }
            );
        }

        ballTrail.colorGradient = grad;
        ballTrail.Clear();
        ballTrail.emitting = true;
        ballTrail.enabled = true;
    }

    private void LateUpdate()
    {
        if (!_wasHitByBat || _rb == null || _rb.isKinematic) return;

        if (_cachedMainCamera == null) _cachedMainCamera = Camera.main;
        if (_cachedMainCamera == null) return;

        float dist = Vector3.Distance(_cachedMainCamera.transform.position, transform.position);
        float scaleMult = Mathf.Lerp(1.0f, 2.2f, Mathf.InverseLerp(12f, 65f, dist));
        transform.localScale = _baseLocalScale * scaleMult;

        if (_collider != null)
        {
            _collider.radius = ballRadius / Mathf.Max(0.001f, transform.localScale.x);
        }
    }

    private void FixedUpdate()
    {
        if (_rb.isKinematic) return;

        Vector3 velocity = _rb.linearVelocity;
        if (!_hasPitched)
        {
            _preBounceVelocity = velocity;
        }
        float speed = velocity.magnitude;

        if (speed < 0.1f) return;

        // 1. Aerodynamic Drag Force: F_drag = -0.5 * rho * v^2 * Cd * A * v_hat
        float dragForceMag = 0.5f * airDensity * speed * speed * dragCoefficient * _crossSectionalArea;
        Vector3 dragForce = -velocity.normalized * dragForceMag;
        _rb.AddForce(dragForce, ForceMode.Force);

        // 2. Magnus Effect (Aerodynamic Swing / Drift): F_magnus = S * (omega x v)
        if (enableSwingPhysics && !_hasPitched)
        {
            float stageMultiplier = 1.0f;
            if (lateSwingOnly)
            {
                // Reverse swing: minimal early movement (Z > 11m), sharp late movement (Z <= 11m)
                stageMultiplier = transform.position.z <= 11.0f ? 2.35f : 0.15f;
            }

            Vector3 magnusForce = Vector3.Cross(_rb.angularVelocity, velocity) * (magnusCoefficient * stageMultiplier);
            _rb.AddForce(magnusForce, ForceMode.Force);
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        // Check if hitting the Pitch surface (supports both "CricketPitch" and "Pitch" tags/names)
        if (collision.gameObject.CompareTag("Pitch") ||
            collision.gameObject.name.Contains("Pitch") ||
            collision.gameObject.name.Contains("Ground"))
        {
            if (!_hasPitched && !_wasHitByBat)
            {
                _hasPitched = true;
                Vector3 pitchPt = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
                OnPitchBounce(pitchPt, collision);

                if (CricketLBWManager.Instance != null) CricketLBWManager.Instance.NotifyBallPitched(pitchPt);
                if (LBWSystem.Instance != null) LBWSystem.Instance.RecordBallPitch(pitchPt);
                if (MatchTelemetryLogger.Instance != null && _rb != null)
                {
                    MatchTelemetryLogger.Instance.NotifyBallPitched(pitchPt, _rb.linearVelocity.magnitude);
                }
                PlayPitchBounceFeedback(collision);

                if (showPitchBounceMarker)
                {
                    SpawnPitchBounceRing(pitchPt);
                }
            }
        }
    }

    /// <summary>
    /// Applies authentic cricket pitch bounce rules based on bowler type (Fast vs Spin),
    /// delivery pitch length from the batting crease, lateral seam movement, and sharp spin turn.
    /// </summary>
    private void OnPitchBounce(Vector3 pitchPoint, Collision collision)
    {
        if (_rb == null || _rb.isKinematic) return;

        // Use true pre-impact velocity so Unity's collision solver can never flatten a fast or loopy bounce
        Vector3 inVel = _preBounceVelocity.sqrMagnitude > 1.0f ? _preBounceVelocity : -collision.relativeVelocity;
        float incomingDownSpeed = Mathf.Max(Mathf.Abs(inVel.y), Mathf.Abs(collision.relativeVelocity.y), 2.5f);
        float incomingZ = inVel.z; // Negative Z = traveling from bowler (+20m) toward striker (0m)
        float incomingX = inVel.x;

        // Distance ahead of batting popping crease (z = 1.22m)
        float distFromCrease = Mathf.Max(0.12f, pitchPoint.z - battingCreaseZ);

        float forwardZRetain;
        float minReboundVy;
        float maxReboundVy;
        float defaultCreaseHeight;
        float lateralKickX = postBounceLateralVelocity;

        if (isSpinDelivery)
        {
            // B. SPIN BOWLER RULES (75-95 km/h): high grippy vertical bounce + realistic pace drop (0.72x Z)
            forwardZRetain = 0.72f;
            minReboundVy = 2.6f;
            maxReboundVy = 5.4f;
            defaultCreaseHeight = distFromCrease < 1.8f ? 0.24f : (distFromCrease < 4.5f ? 0.68f : 1.02f);

            // Sharp spin turn off the pitch (+/-2.2 to +/-4.2 m/s) scaled by spinRPM & pitchTurnFactor
            if (Mathf.Abs(lateralKickX) < 0.05f && Mathf.Abs(spinTurnDirection) > 0.01f)
            {
                float rpmNorm = Mathf.Clamp01((spinRPM - 1500f) / 1100f);
                float turnMag = Mathf.Lerp(2.2f, 4.2f, rpmNorm) * pitchTurnFactor;
                lateralKickX = Mathf.Sign(spinTurnDirection) * turnMag;
            }
            else if (Mathf.Abs(lateralKickX) >= 0.05f)
            {
                lateralKickX *= pitchTurnFactor;
            }
        }
        else
        {
            // A. FAST BOWLER RULES (125-150 km/h): distinct arrival heights per pitch zone
            if (distFromCrease <= 1.8f)
            {
                // 1. Yorker (0.2m - 1.5m from crease): ankle / toe-crusher (0.10m - 0.28m)
                forwardZRetain = 0.90f;
                minReboundVy = 0.8f;
                maxReboundVy = 1.5f;
                defaultCreaseHeight = Random.Range(0.10f, 0.28f);
            }
            else if (distFromCrease <= 4.8f)
            {
                // 2. Full / Half-Volley (2.5m - 4.5m): shin-to-knee (0.45m - 0.70m)
                forwardZRetain = 0.89f;
                minReboundVy = 2.2f;
                maxReboundVy = 5.2f;
                defaultCreaseHeight = Random.Range(0.45f, 0.70f);
            }
            else if (distFromCrease <= 7.8f)
            {
                // 3. Good Length (5.5m - 7.5m): hip / waist / top of stumps (0.85m - 1.15m), 88% Z-speed
                forwardZRetain = 0.88f;
                minReboundVy = 3.6f;
                maxReboundVy = 6.2f;
                defaultCreaseHeight = Random.Range(0.85f, 1.15f);
            }
            else
            {
                // 4. Short / Bouncer (8.5m - 11.5m): chest / shoulder / helmet (1.45m - 1.85m)
                forwardZRetain = 0.87f;
                minReboundVy = 5.2f;
                maxReboundVy = 8.2f;
                defaultCreaseHeight = Random.Range(1.45f, 1.85f);
            }

            // Crisp lateral seam deviation (+/-0.4 to +/-1.2 m/s) if no explicit cutter velocity was set
            if (Mathf.Abs(lateralKickX) < 0.05f)
            {
                float seamSign = Random.value < 0.5f ? -1f : 1f;
                lateralKickX = seamSign * Random.Range(0.4f, 1.2f);
            }
        }

        // Keep ball cleanly above surface to prevent double-contact friction drag on bounce frame
        Vector3 pos = transform.position;
        float startY = Mathf.Max(pos.y, ballRadius + 0.004f);
        pos.y = startY;
        transform.position = pos;

        float finalVz = incomingZ * forwardZRetain * postBounceForwardMultiplier;
        float finalVx;

        float tToCrease = distFromCrease / Mathf.Max(4.0f, Mathf.Abs(finalVz));

        if (isSpinDelivery && useTargetLockedCreaseX)
        {
            // Target-locked single-impulse spin turn: hits exact targetCreaseX at batting crease without ever going wide
            float solvedVx = (targetCreaseX - pitchPoint.x) / Mathf.Max(0.05f, tToCrease);
            finalVx = Mathf.Clamp(solvedVx, -4.5f, 4.5f);
        }
        else
        {
            finalVx = incomingX + lateralKickX;
        }

        // Solve exact ballistic rebound vertical velocity (vy_rebound) from remaining flight time to batting crease
        float desiredCreaseHeight = targetArrivalHeightAtCrease > 0.05f ? targetArrivalHeightAtCrease : defaultCreaseHeight;
        desiredCreaseHeight = Mathf.Max(0.08f, desiredCreaseHeight * postBounceVerticalMultiplier);

        float gMag = Mathf.Abs(Physics.gravity.y);
        float solvedVy = ((desiredCreaseHeight - startY) + 0.5f * gMag * tToCrease * tToCrease) / Mathf.Max(0.03f, tToCrease);

        // Clamp within authentic physical rebound envelope for this delivery zone
        float scaledMinVy = minReboundVy * Mathf.Min(1.0f, postBounceVerticalMultiplier);
        float scaledMaxVy = maxReboundVy * Mathf.Max(1.0f, postBounceVerticalMultiplier);
        float targetReboundVy = Mathf.Clamp(solvedVy, scaledMinVy, scaledMaxVy);

        _rb.linearVelocity = new Vector3(finalVx, targetReboundVy, finalVz);
    }

    private void SpawnPitchBounceRing(Vector3 pitchPoint)
    {
        GameObject ringObj = new GameObject("PitchBounceMarker");
        ringObj.transform.position = new Vector3(pitchPoint.x, 0.006f, pitchPoint.z);

        LineRenderer lr = ringObj.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        const int segs = 28;
        lr.positionCount = segs;
        lr.startWidth = 0.018f;
        lr.endWidth = 0.018f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        if (_cachedPitchMarkerMaterial == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            _cachedPitchMarkerMaterial = new Material(s);
        }
        lr.sharedMaterial = _cachedPitchMarkerMaterial;

        Color ringCol = isSpinDelivery ? new Color(0.55f, 0.92f, 1.0f, 0.85f) : new Color(1.0f, 1.0f, 1.0f, 0.85f);
        lr.startColor = ringCol;
        lr.endColor = ringCol;

        const float radius = 0.14f;
        for (int i = 0; i < segs; i++)
        {
            float a = (i / (float)segs) * Mathf.PI * 2f;
            lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }

        Destroy(ringObj, Mathf.Max(0.5f, pitchMarkerDuration));
    }

    private void PlayPitchBounceFeedback(Collision collision)
    {
        if (_audioSource != null && pitchBounceClip != null)
        {
            float pitchImpactVolume = Mathf.Clamp01(collision.relativeVelocity.magnitude / 35f);
            _audioSource.pitch = Random.Range(0.92f, 1.08f);
            _audioSource.PlayOneShot(pitchBounceClip, pitchImpactVolume);
        }

        if (pitchDustParticles != null)
        {
            ContactPoint contact = collision.GetContact(0);
            pitchDustParticles.transform.position = contact.point;
            pitchDustParticles.transform.forward = contact.normal;
            pitchDustParticles.Play();
        }
    }
}

