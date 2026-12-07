using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Night Match Stadium Fireworks & VR-Safe Floodlight Pulse Celebration Controller.
/// - 8 angled boundary firework launchers positioned safely outside the upper roof (Y = 28m, R = 74m)
///   that launch colorful rockets bursting at Y = 55m-75m with distant 3D crackle/boom audio (3.5s burst).
/// - VR-safe smooth 2.5 Hz sine-wave intensity pulse (1.0x <-> 1.6x, NO harsh strobe) across all 4
///   floodlight Spot Lights, LED lamp panels, and boundary LED boards for 3.0s, then cleanly restores 1.0x.
/// </summary>
public class StadiumPyroAndLightShow : MonoBehaviour
{
    public static StadiumPyroAndLightShow Instance { get; private set; }

    [Header("Fireworks Configuration")]
    public int launcherCount = 8;
    public float launcherRadius = 74f;
    public float launcherHeight = 28f;
    public float fireworkSpawnDuration = 3.5f;

    [Header("VR-Safe Floodlight Pulse Configuration")]
    [Tooltip("Smooth sine-wave pulse frequency in Hz (2.5 Hz is energetic yet comfortable in VR).")]
    public float floodlightPulseHz = 2.5f;
    public float floodlightShowDuration = 3.0f;
    public float peakIntensityMultiplier = 1.6f;

    private const float PitchCenterZ = 10.06f;

    private readonly List<ParticleSystem> _fireworkLaunchers = new List<ParticleSystem>();
    private readonly List<Light> _floodlightSpots = new List<Light>();
    private readonly List<float> _baseSpotIntensities = new List<float>();
    private readonly List<Renderer> _ledBoardRenderers = new List<Renderer>();
    private readonly List<Color> _baseLedBoardColors = new List<Color>();

    private AudioSource _pyroAudioSource;
    private AudioClip _fireworkBoomClip;
    private Coroutine _activeShowRoutine;
    private Material _particleMat;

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

        _pyroAudioSource = gameObject.AddComponent<AudioSource>();
        _pyroAudioSource.spatialBlend = 0.65f;
        _pyroAudioSource.playOnAwake = false;
        _pyroAudioSource.minDistance = 15f;
        _pyroAudioSource.maxDistance = 180f;
        _fireworkBoomClip = CreateFireworkBoomCrackleClip();
    }

    private void Start()
    {
        BuildFireworkLaunchers();
        CacheStadiumLightsAndBoards();
    }

    private void OnDestroy()
    {
        RestoreSteadyNightLighting();
        if (Instance == this) Instance = null;
    }

    public void OnSix()
    {
        TriggerNightCelebration(true);
    }

    public void OnWicket()
    {
        TriggerNightCelebration(false);
    }

    public void TriggerNightCelebration(bool isSix)
    {
        // Only fire Night Match fireworks & floodlight show when Night Mode is active
        if (StadiumBuilder.Instance == null || !StadiumBuilder.Instance.isNightMode) return;

        if (_fireworkLaunchers.Count == 0) BuildFireworkLaunchers();

        if (_activeShowRoutine != null)
        {
            StopCoroutine(_activeShowRoutine);
            RestoreSteadyNightLighting();
        }
        else
        {
            // Capture true steady Night Mode intensities right before pulsing
            CacheStadiumLightsAndBoards();
        }
        _activeShowRoutine = StartCoroutine(RunNightCelebrationRoutine(isSix));
    }

    private IEnumerator RunNightCelebrationRoutine(bool isSix)
    {
        // 1. Launch colorful trailing rockets + sub-emitter bursts from 8 rim launchers
        foreach (var ps in _fireworkLaunchers)
        {
            if (ps != null) ps.Play(true);
        }

        if (_pyroAudioSource != null && _fireworkBoomClip != null)
        {
            _pyroAudioSource.pitch = Random.Range(0.92f, 1.08f);
            _pyroAudioSource.PlayOneShot(_fireworkBoomClip, 0.85f);
        }

        // 2. VR-Safe 2.5 Hz smooth sine-wave pulse across floodlights & boundary LED boards for 3.0s
        Color flashColorA = isSix ? new Color(1.0f, 0.84f, 0.15f) : new Color(0.15f, 0.92f, 1.0f);
        Color flashColorB = isSix ? new Color(0.15f, 0.95f, 1.0f) : new Color(1.0f, 0.28f, 0.18f);

        float elapsed = 0f;
        float totalDur = Mathf.Max(fireworkSpawnDuration, floodlightShowDuration);
        bool stoppedLaunchers = false;

        while (elapsed < totalDur)
        {
            elapsed += Time.deltaTime;

            if (elapsed <= floodlightShowDuration)
            {
                // Smooth 2.5 Hz sine-wave modulation between 1.0x and 1.6x (strictly VR-safe)
                float wave = 0.5f - 0.5f * Mathf.Cos(elapsed * floodlightPulseHz * Mathf.PI * 2f);
                float mult = Mathf.Lerp(1.0f, peakIntensityMultiplier, wave);

                for (int i = 0; i < _floodlightSpots.Count; i++)
                {
                    if (_floodlightSpots[i] != null)
                    {
                        // Subtle phase wave across the 4 corner towers
                        float towerWave = 0.5f - 0.5f * Mathf.Cos((elapsed * floodlightPulseHz + i * 0.25f) * Mathf.PI * 2f);
                        _floodlightSpots[i].intensity = _baseSpotIntensities[i] * Mathf.Lerp(1.0f, peakIntensityMultiplier, towerWave);
                    }
                }

                for (int i = 0; i < _ledBoardRenderers.Count; i++)
                {
                    Renderer r = _ledBoardRenderers[i];
                    if (r == null) continue;
                    Color pulseCol = (i % 2 == 0) ? Color.Lerp(flashColorA, flashColorB, wave) : Color.Lerp(flashColorB, flashColorA, wave);
                    if (r.material.HasProperty("_EmissionColor"))
                    {
                        r.material.EnableKeyword("_EMISSION");
                        r.material.SetColor("_EmissionColor", pulseCol * (1.2f + wave * 1.4f));
                    }
                }
            }
            else
            {
                RestoreSteadyNightLighting();
            }

            if (!stoppedLaunchers && elapsed >= fireworkSpawnDuration)
            {
                stoppedLaunchers = true;
                foreach (var ps in _fireworkLaunchers)
                {
                    if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                }
            }

            yield return null;
        }

        // Guarantee steady 1.0x match lighting and stopped launchers before next delivery
        foreach (var ps in _fireworkLaunchers)
        {
            if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        RestoreSteadyNightLighting();
        _activeShowRoutine = null;
    }

    private void RestoreSteadyNightLighting()
    {
        for (int i = 0; i < _floodlightSpots.Count; i++)
        {
            if (_floodlightSpots[i] != null)
            {
                _floodlightSpots[i].intensity = _baseSpotIntensities[i];
            }
        }
        for (int i = 0; i < _ledBoardRenderers.Count; i++)
        {
            Renderer r = _ledBoardRenderers[i];
            if (r != null && r.material.HasProperty("_EmissionColor"))
            {
                r.material.SetColor("_EmissionColor", _baseLedBoardColors[i]);
            }
        }
    }

    private void CacheStadiumLightsAndBoards()
    {
        _floodlightSpots.Clear();
        _baseSpotIntensities.Clear();
        _ledBoardRenderers.Clear();
        _baseLedBoardColors.Clear();

        GameObject stadium = GameObject.Find("--- INTERNATIONAL CRICKET STADIUM ---");
        if (stadium == null) return;

        Light[] lights = stadium.GetComponentsInChildren<Light>(true);
        foreach (Light l in lights)
        {
            if (l.type == LightType.Spot)
            {
                _floodlightSpots.Add(l);
                _baseSpotIntensities.Add(l.intensity);
            }
        }

        Renderer[] rends = stadium.GetComponentsInChildren<Renderer>(true);
        foreach (Renderer r in rends)
        {
            if (r.gameObject.name.Contains("LED_Board") || r.gameObject.name.Contains("PerimeterBoard"))
            {
                _ledBoardRenderers.Add(r);
                Color baseEm = r.sharedMaterial != null && r.sharedMaterial.HasProperty("_EmissionColor")
                    ? r.sharedMaterial.GetColor("_EmissionColor")
                    : Color.black;
                _baseLedBoardColors.Add(baseEm);
            }
        }
    }

    private void BuildFireworkLaunchers()
    {
        _fireworkLaunchers.Clear();
        Shader pShader = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
        _particleMat = new Material(pShader);
        _particleMat.name = "Firework_Additive_Mat";

        GameObject root = new GameObject("Stadium_Fireworks_Launchers");
        root.transform.SetParent(transform, false);

        Color[] palette =
        {
            new Color(1.0f, 0.84f, 0.18f), // Gold
            new Color(0.15f, 0.95f, 1.0f), // Cyan
            new Color(1.0f, 0.22f, 0.72f), // Magenta
            new Color(1.0f, 0.48f, 0.12f)  // Orange
        };

        for (int i = 0; i < launcherCount; i++)
        {
            float angleRad = (i / (float)launcherCount) * Mathf.PI * 2f + 0.22f;
            Vector3 pos = new Vector3(
                Mathf.Sin(angleRad) * launcherRadius,
                launcherHeight,
                PitchCenterZ + Mathf.Cos(angleRad) * launcherRadius);

            GameObject launcherObj = new GameObject($"Firework_Launcher_{i + 1}");
            launcherObj.transform.SetParent(root.transform, false);
            launcherObj.transform.position = pos;
            // Angled slightly upward and outward/inward over the stadium rim (Y = 55m-75m burst)
            Vector3 inwardTilt = (new Vector3(0f, 68f, PitchCenterZ) - pos).normalized;
            launcherObj.transform.rotation = Quaternion.LookRotation(inwardTilt, Vector3.up);

            Color burstColor = palette[i % palette.Length];

            // Rocket particle system (MUST be non-looping and explicitly stopped on creation!)
            ParticleSystem rocketPs = launcherObj.AddComponent<ParticleSystem>();
            rocketPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = rocketPs.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = fireworkSpawnDuration;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.05f, 1.35f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(34f, 44f); // Reaches Y ~ 58-72m
            main.startSize = 0.55f;
            main.startColor = burstColor;
            main.gravityModifier = 0.75f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = rocketPs.emission;
            emission.rateOverTime = 1.4f;

            var shape = rocketPs.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.4f;

            var trails = rocketPs.trails;
            trails.enabled = true;
            trails.lifetime = 0.25f;
            trails.widthOverTrail = new ParticleSystem.MinMaxCurve(0.45f, 0f);

            var rRend = rocketPs.GetComponent<ParticleSystemRenderer>();
            rRend.sharedMaterial = _particleMat;
            rRend.trailMaterial = _particleMat;
            rRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Chrysanthemum Burst Sub-Emitter on Rocket Death
            GameObject burstObj = new GameObject($"Firework_Burst_{i + 1}");
            burstObj.transform.SetParent(launcherObj.transform, false);
            ParticleSystem burstPs = burstObj.AddComponent<ParticleSystem>();
            burstPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var bMain = burstPs.main;
            bMain.playOnAwake = false;
            bMain.loop = false;
            bMain.duration = 1.6f;
            bMain.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.55f);
            bMain.startSpeed = new ParticleSystem.MinMaxCurve(10f, 22f);
            bMain.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            bMain.startColor = new ParticleSystem.MinMaxGradient(burstColor, palette[(i + 1) % palette.Length]);
            bMain.gravityModifier = 0.55f;
            bMain.simulationSpace = ParticleSystemSimulationSpace.World;

            var bEm = burstPs.emission;
            bEm.rateOverTime = 0f;
            bEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 42) });

            var bShape = burstPs.shape;
            bShape.shapeType = ParticleSystemShapeType.Sphere;
            bShape.radius = 0.25f;

            var bColOverLife = burstPs.colorOverLifetime;
            bColOverLife.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(burstColor, 0f), new GradientColorKey(Color.white, 0.35f), new GradientColorKey(burstColor, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.6f), new GradientAlphaKey(0f, 1f) }
            );
            bColOverLife.color = grad;

            var bRend = burstPs.GetComponent<ParticleSystemRenderer>();
            bRend.sharedMaterial = _particleMat;
            bRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var sub = rocketPs.subEmitters;
            sub.enabled = true;
            sub.AddSubEmitter(burstPs, ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritNothing);

            rocketPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            _fireworkLaunchers.Add(rocketPs);
        }
    }

    private static AudioClip CreateFireworkBoomCrackleClip()
    {
        const int sr = 22050;
        const float dur = 3.2f;
        int len = Mathf.RoundToInt(sr * dur);
        float[] data = new float[len];
        System.Random rng = new System.Random(9001);
        float lp = 0f;

        // 3 staggered distant firework booms + high-frequency crackle tails
        float[] boomTimes = { 0.45f, 1.25f, 2.05f };
        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float val = 0f;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp = Mathf.Lerp(lp, white, 0.08f);

            for (int b = 0; b < boomTimes.Length; b++)
            {
                float dt = t - boomTimes[b];
                if (dt >= 0f && dt < 1.1f)
                {
                    float boomEnv = Mathf.Exp(-dt * 5.5f);
                    float thump = Mathf.Sin(2f * Mathf.PI * 58f * dt) * boomEnv * 0.45f;
                    float rumble = lp * boomEnv * 0.45f;
                    float crackle = (dt > 0.12f && rng.NextDouble() > 0.965) ? white * Mathf.Exp(-(dt - 0.12f) * 3.5f) * 0.55f : 0f;
                    val += thump + rumble + crackle;
                }
            }
            data[i] = Mathf.Clamp(val, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("StadiumFireworksBoomCrackle", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }
}
