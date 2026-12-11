using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Generates a clean, VR-ready modern international daytime cricket stadium:
/// - Lush mowed grass outfield with subtle radial mowing rings and crisp 30-yard circle
/// - Continuous white boundary rope and sleek digital LED perimeter boards (zero outer clutter)
/// - Three parallel clay pitches at the center (playable center + 2 flanking clay strips)
/// - Two-tier open-air bowl with patterned green, blue & white seating and mid-tier sponsor banners
/// - Multi-story dark-glass pavilion at the bowler's end with large matte-black sight screens
/// - Sleek curved white cantilevered roof supported by slender steel pillars & angled V-struts
/// - Four tall corner LED floodlight towers, clear blue afternoon sky with horizon haze, and natural sunlight
/// </summary>
public class StadiumBuilder : MonoBehaviour
{
    [Header("Stadium Dimensions")]
    public float boundaryRadius = 58.0f;
    public float stadiumOuterRadius = 94.0f;
    public float stadiumRoofHeight = 25.0f;
    public int radialSegments = 48;

    [Header("Daytime Sky Palette")]
    public Color skyZenithColor = new Color(0.32f, 0.62f, 0.90f);    // Clear Afternoon Sky Blue
    public Color skyMidColor = new Color(0.60f, 0.80f, 0.96f);       // Bright Azure Mid-Sky
    public Color skyHorizonColor = new Color(0.92f, 0.95f, 0.96f);   // Subtle Atmospheric Horizon Haze
    public Color skyGroundColor = new Color(0.78f, 0.84f, 0.82f);    // Soft Horizon Base

    [Header("Turf & Pitch Palette")]
    public Color grassLightGreen = new Color(0.16f, 0.50f, 0.13f);   // Sunlit Mowed Turf Green
    public Color grassDarkGreen = new Color(0.11f, 0.40f, 0.10f);    // Rich Deep Emerald Mowing Band
    public Color clayPitchColor = new Color(0.76f, 0.70f, 0.56f);    // Dry Rolled Cricket Clay

    [Header("Architecture Palette")]
    public Color roofWhiteColor = new Color(0.92f, 0.93f, 0.94f);    // Sleek White Cantilever Roof
    public Color roofTrimColor = new Color(0.32f, 0.35f, 0.38f);     // Dark Structural Roof Lip
    public Color steelPillarColor = new Color(0.74f, 0.77f, 0.80f);  // Slender Brushed Steel Pillars
    public Color concreteColor = new Color(0.86f, 0.87f, 0.85f);     // Clean Architectural Concrete
    public Color pavilionGlassColor = new Color(0.08f, 0.11f, 0.14f);// Dark Reflective Pavilion Glass
    public Color sightScreenBlack = new Color(0.11f, 0.11f, 0.12f);  // Matte-Black Sight Screen

    [Header("Lighting")]
    public Color sunLightColor = new Color(1.0f, 0.97f, 0.91f);      // Warm Natural Afternoon Sunlight
    public Color floodlightColor = new Color(0.98f, 0.99f, 1.0f);
    public bool isNightMode = false;

    public static StadiumBuilder Instance { get; private set; }
    public event Action<bool> OnNightModeChanged;

    private const float PitchCenterZ = 10.06f;

    // Runtime Day/Night toggle references
    private Material _skyMat;
    private Texture2D _daySkyTex;
    private Texture2D _nightSkyTex;
    private Light _primarySunLight;
    private Material _floodlightLedMat;
    private Material _perimeterLedMat;
    private readonly List<Light> _floodlightSpots = new List<Light>();
    private readonly List<GameObject> _floodlightBeams = new List<GameObject>();
    private readonly List<Material> _floodlightCellMats = new List<Material>();
    private Material _beamMat;
    private UnityEngine.Rendering.Volume _bloomVolume;
    private UnityEngine.Rendering.Universal.Bloom _bloom;

    private void Awake()
    {
        Instance = this;
    }

    private void Start()
    {
        EnsureRuntimeReferencesCached();
        if (isNightMode)
        {
            SetNightMode(true);
        }
    }

    /// <summary>
    /// Re-caches all stadium sky, sun, floodlight SpotLights, 6x4 LED cell materials,
    /// volumetric light beam objects, and perimeter LED board materials if the stadium was
    /// baked into the scene in Edit Mode (so non-serialized private lists are never empty).
    /// </summary>
    private void EnsureRuntimeReferencesCached()
    {
        GameObject stadium = GameObject.Find("--- INTERNATIONAL CRICKET STADIUM ---");
        if (stadium == null) return;

        if (_skyMat == null)
        {
            Transform skyTr = stadium.transform.Find("Daytime_SkyDome");
            if (skyTr != null)
            {
                Renderer r = skyTr.GetComponent<Renderer>();
                if (r != null) _skyMat = r.sharedMaterial;
            }
        }
        if (_daySkyTex == null)
        {
            _daySkyTex = BuildSkyGradientTexture(skyGroundColor, skyHorizonColor, skyMidColor, skyZenithColor);
        }
        if (_nightSkyTex == null)
        {
            _nightSkyTex = BuildSkyGradientTexture(
                new Color(0.055f, 0.122f, 0.239f),
                new Color(0.055f, 0.122f, 0.239f),
                new Color(0.035f, 0.082f, 0.165f),
                new Color(0.020f, 0.043f, 0.102f)
            );
        }

        if (_primarySunLight == null)
        {
            foreach (Light l in stadium.GetComponentsInChildren<Light>(true))
            {
                if (l.type == LightType.Directional) { _primarySunLight = l; break; }
            }
            if (_primarySunLight == null)
            {
                foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                {
                    if (l.type == LightType.Directional) { _primarySunLight = l; break; }
                }
            }
        }

        if (_floodlightSpots.Count == 0)
        {
            foreach (Light l in stadium.GetComponentsInChildren<Light>(true))
            {
                if (l.type == LightType.Spot) _floodlightSpots.Add(l);
            }
        }

        if (_floodlightCellMats.Count == 0 || _floodlightBeams.Count == 0 || _floodlightLedMat == null || _perimeterLedMat == null)
        {
            foreach (Renderer r in stadium.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name;
                if (n.StartsWith("LED_Cell_") && r.sharedMaterial != null)
                {
                    if (!_floodlightCellMats.Contains(r.sharedMaterial)) _floodlightCellMats.Add(r.sharedMaterial);
                }
                else if (n.StartsWith("Floodlight_Beam_") || n == "Volumetric_LightBeam")
                {
                    if (!_floodlightBeams.Contains(r.gameObject)) _floodlightBeams.Add(r.gameObject);
                }
                else if ((n == "LampFace" || n == "Floodlight_LampFace") && _floodlightLedMat == null)
                {
                    _floodlightLedMat = r.sharedMaterial;
                }
                else if ((n.Contains("LED_Board") || n.Contains("PerimeterBoard")) && _perimeterLedMat == null)
                {
                    _perimeterLedMat = r.sharedMaterial;
                }
            }
        }

        if (_bloomVolume == null)
        {
            GameObject volObj = GameObject.Find("Night_Bloom_GlobalVolume");
            if (volObj != null) _bloomVolume = volObj.GetComponent<UnityEngine.Rendering.Volume>();
        }
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame)
        {
            ToggleDayNightMode();
        }
#endif
    }

    public void ToggleDayNightMode()
    {
        SetNightMode(!isNightMode);
    }

    /// <summary>
    /// Dynamically switches between Daytime Afternoon Sunlight and Night Match under 4 LED Floodlight Towers
    /// (with Shadows = None on floodlights for locked 90 FPS VR performance and automatic White/Red match ball swap).
    /// </summary>
    public void SetNightMode(bool night)
    {
        EnsureRuntimeReferencesCached();
        isNightMode = night;

        // 1. Skybox Dome & Atmospheric Horizon Fog
        if (_skyMat != null)
        {
            Texture2D targetSky = night ? _nightSkyTex : _daySkyTex;
            if (targetSky != null)
            {
                if (_skyMat.HasProperty("_BaseMap")) _skyMat.SetTexture("_BaseMap", targetSky);
                _skyMat.mainTexture = targetSky;
            }
        }

        if (night)
        {
            // Broadcast-Quality International Night Cricket Floodlight Rig (Wankhede / IPL Style):
            // Blazingly bright neutral-white field & stands, while the sky above the roof stays deep night-blue!
            if (_primarySunLight != null)
            {
                _primarySunLight.transform.rotation = Quaternion.Euler(65f, -35f, 0f);
                _primarySunLight.color = new Color(0.961f, 0.976f, 1.0f); // #F5F9FF crisp neutral-white broadcast LEDs
                _primarySunLight.intensity = 1.8f;
                _primarySunLight.shadows = LightShadows.Soft;
                _primarySunLight.shadowStrength = 0.58f;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.106f, 0.169f, 0.282f) * 1.1f;     // #1B2B48
            RenderSettings.ambientEquatorColor = new Color(0.231f, 0.306f, 0.420f) * 1.1f; // #3B4E6B
            RenderSettings.ambientGroundColor = new Color(0.165f, 0.231f, 0.180f) * 1.1f;  // #2A3B2E
            RenderSettings.fog = false;
        }
        else
        {
            // Bright Natural Afternoon Sunlight
            if (_primarySunLight != null)
            {
                _primarySunLight.transform.rotation = Quaternion.Euler(44f, -38f, 0f);
                _primarySunLight.color = sunLightColor;
                _primarySunLight.intensity = 1.65f;
                _primarySunLight.shadows = LightShadows.Soft;
                _primarySunLight.shadowStrength = 0.65f;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.78f, 0.94f);
            RenderSettings.ambientEquatorColor = new Color(0.80f, 0.85f, 0.88f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.38f, 0.20f);
            RenderSettings.fog = false;
        }

        // 2. 4 Stadium LED Floodlight Towers (Intense #FFFFFF x 6.0 emission + 4 Shadowless Wide Spot Lights)
        if (_floodlightLedMat != null && _floodlightLedMat.HasProperty("_EmissionColor"))
        {
            _floodlightLedMat.EnableKeyword("_EMISSION");
            Color emiss = night
                ? Color.white * 6.0f // Intense broadcast stadium floodlight glow
                : new Color(0.65f, 0.68f, 0.72f);
            _floodlightLedMat.SetColor("_EmissionColor", emiss);
        }

        foreach (Light spot in _floodlightSpots)
        {
            if (spot != null) spot.enabled = night;
        }

        // Glowing 6x4 LED lamp cells blaze at HDR 9.0 in Night Mode, volumetric beams stream down to the pitch
        foreach (Material cellMat in _floodlightCellMats)
        {
            if (cellMat == null) continue;
            Color c = night ? Color.white * 9.0f : new Color(0.55f, 0.57f, 0.60f);
            if (cellMat.HasProperty("_BaseColor")) cellMat.SetColor("_BaseColor", c);
            if (cellMat.HasProperty("_Color")) cellMat.SetColor("_Color", c);
            cellMat.color = c;
        }
        foreach (GameObject beam in _floodlightBeams)
        {
            if (beam != null) beam.SetActive(night);
        }
        UpdateBloomForMode(night);

        // 3. Boost Perimeter LED Advertising Board Glow in Night Mode
        if (_perimeterLedMat != null && _perimeterLedMat.HasProperty("_EmissionColor"))
        {
            _perimeterLedMat.EnableKeyword("_EMISSION");
            _perimeterLedMat.SetColor("_EmissionColor", night ? new Color(1.35f, 1.35f, 1.35f) : new Color(0.35f, 0.35f, 0.35f));
        }

        // 4. Switch Live Cricket Balls to White ODI/T20 Ball in Night Mode (Red Test Ball in Day Mode)
        BallPhysics[] liveBalls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        foreach (var b in liveBalls)
        {
            if (b != null) b.ApplyLeatherVisuals();
        }

        OnNightModeChanged?.Invoke(isNightMode);
    }

    public GameObject BuildInternationalStadium(Transform parent = null)
    {
        // Remove existing stadium if re-generating
        GameObject old = GameObject.Find("--- INTERNATIONAL CRICKET STADIUM ---");
        if (old != null)
        {
            old.name = "--- OLD_STADIUM_DISPOSED ---";
            old.SetActive(false);
            if (Application.isPlaying) Destroy(old);
            else DestroyImmediate(old);
        }

        // Remove any legacy oversized rectangular outfield planes that bleed green grass outside the stadium bowl
        GameObject legacyOutfield = GameObject.Find("Stadium_Outfield");
        if (legacyOutfield != null)
        {
            legacyOutfield.SetActive(false);
            if (Application.isPlaying) Destroy(legacyOutfield);
            else DestroyImmediate(legacyOutfield);
        }

        GameObject stadiumRoot = new GameObject("--- INTERNATIONAL CRICKET STADIUM ---");
        if (parent != null) stadiumRoot.transform.SetParent(parent, false);

        // 1. Procedural PBR Textures & Materials
        Texture2D grassTex = GenerateMowedGrassTexture(256);
        Texture2D seatTex = GenerateSeatTierTexture(512, 256);
        Texture2D perimeterLedTex = GeneratePerimeterLedTexture(512, 64);
        Texture2D fasciaBannerTex = GenerateMidTierBannerTexture(1024, 128);
        Texture2D clayTex = GenerateClayPitchTexture(256);

        Material grassDarkMat = CreateTexturedLitMaterial("Grass_DarkGreen", grassDarkGreen, grassTex, new Vector2(18f, 3f), 0.12f);
        Material grassLightMat = CreateTexturedLitMaterial("Grass_LightGreen", grassLightGreen, grassTex, new Vector2(18f, 3f), 0.14f);
        Material clayMat = CreateTexturedLitMaterial("Clay_SidePitch", clayPitchColor, clayTex, new Vector2(1f, 4f), 0.10f);
        Material boundaryRopeMat = CreateLitMaterial("Boundary_Rope_White", new Color(0.97f, 0.97f, 0.97f), 0.25f);
        Material perimeterLedMat = CreateTexturedEmissiveMaterial("LED_Perimeter_Board", Color.white, perimeterLedTex, new Color(0.35f, 0.35f, 0.35f), 0.45f);
        _perimeterLedMat = perimeterLedMat;
        Material fasciaBannerMat = CreateTexturedLitMaterial("MidTier_Sponsor_Fascia", Color.white, fasciaBannerTex, Vector2.one, 0.25f);
        Material concreteMat = CreateLitMaterial("Stadium_Concrete", concreteColor, 0.18f);
        Material seatsMat = CreateTexturedLitMaterial("Stadium_Seats_GreenBlueWhite", Color.white, seatTex, new Vector2(2f, 1.5f), 0.22f);
        Material roofMat = CreateLitMaterial("Stadium_White_Roof", roofWhiteColor, 0.30f);
        Material roofTrimMat = CreateLitMaterial("Stadium_Roof_Trim", roofTrimColor, 0.40f);
        Material steelMat = CreateLitMaterial("Steel_Pillars", steelPillarColor, 0.55f, 0.65f);
        Material pavilionGlassMat = CreateLitMaterial("Pavilion_DarkGlass", pavilionGlassColor, 0.88f, 0.35f);
        Material sightScreenMat = CreateLitMaterial("MatteBlack_SightScreen", sightScreenBlack, 0.06f);
        Material floodlightMat = CreateEmissiveMaterial("Floodlight_LED_Bank", new Color(0.95f, 0.97f, 1.0f), new Color(0.75f, 0.78f, 0.82f));
        _floodlightLedMat = floodlightMat;
        Material screenBaseMat = CreateEmissiveMaterial("Jumbotron_Screen_Base", new Color(0.08f, 0.14f, 0.24f), new Color(0.25f, 0.45f, 0.70f));

        // 2. Clear Blue Afternoon Sky Dome with Horizon Haze
        BuildDaytimeSkyDome(stadiumRoot.transform);

        // 3. Mowed Outfield with Subtle Radial Mowing Patterns (Clean, No Outer Clutter)
        BuildMowedLawnOutfield(stadiumRoot.transform, grassDarkMat, grassLightMat, concreteMat);

        // 4. Three Parallel Clay Center Pitches (2 Flanking Clay Strips beside Playable Center Pitch)
        BuildFlankingCenterPitches(stadiumRoot.transform, clayMat);

        // 5. Crisp White 30-Yard Fielding Restriction Circle
        BuildFieldingCircle(stadiumRoot.transform);

        // 6. Clean Continuous White Boundary Rope & Sleek LED Perimeter Boards
        BuildCleanBoundary(stadiumRoot.transform, boundaryRopeMat, perimeterLedMat);

        // 7. Matte-Black Sight Screens (Bowler's End & Batsman's End)
        BuildSightScreens(stadiumRoot.transform, sightScreenMat, roofTrimMat);

        // 8. Two-Tier Open-Air Bowl, Mid-Tier Sponsor Fascia & Sleek White Cantilevered Roof
        BuildTwoTierBowlAndRoof(stadiumRoot.transform, concreteMat, seatsMat, fasciaBannerMat, roofMat, roofTrimMat, steelMat);

        // 9. Modern Multi-Story Dark-Glass Pavilion (Bowler's End) + Detailed 3-Story Cricket Pavilion (Square of the Wicket)
        BuildBowlerEndPavilion(stadiumRoot.transform, concreteMat, pavilionGlassMat, roofTrimMat);
        BuildSquareOfWicketPavilion(stadiumRoot.transform, roofTrimMat, fasciaBannerMat);

        // 10. Corner Stadium Screens + Main Scoreboard Jumbotron (VRScoreboardUI target)
        BuildJumbotrons(stadiumRoot.transform, screenBaseMat, roofTrimMat);

        // 11. Four Tall Corner LED Floodlight Towers
        BuildFourCornerFloodlights(stadiumRoot.transform, steelMat, roofTrimMat, floodlightMat);

        // 12. Natural Afternoon Sunlight & Atmospheric Horizon Lighting
        ConfigureAfternoonLighting(stadiumRoot.transform);

        return stadiumRoot;
    }

    private void BuildDaytimeSkyDome(Transform parent)
    {
        GameObject skyDome = new GameObject("Daytime_SkyDome");
        skyDome.transform.SetParent(parent, false);
        skyDome.transform.position = new Vector3(0f, 0f, PitchCenterZ);

        MeshFilter mf = skyDome.AddComponent<MeshFilter>();
        MeshRenderer mr = skyDome.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;

        _daySkyTex = BuildSkyGradientTexture(skyGroundColor, skyHorizonColor, skyMidColor, skyZenithColor);
        _nightSkyTex = BuildSkyGradientTexture(
            new Color(0.03f, 0.06f, 0.12f),
            new Color(0.055f, 0.122f, 0.239f), // #0E1F3D Night Horizon
            new Color(0.035f, 0.075f, 0.165f),
            new Color(0.020f, 0.043f, 0.102f)  // #050B1A Deep Night Zenith
        );

        Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlitShader == null) unlitShader = Shader.Find("Unlit/Texture");

        _skyMat = new Material(unlitShader);
        _skyMat.mainTexture = isNightMode ? _nightSkyTex : _daySkyTex;
        _skyMat.name = "DayNightSky_Material";
        mr.sharedMaterial = _skyMat;

        mf.sharedMesh = GenerateInvertedDomeMesh(260f, 150f, 36, 18);
    }

    private static Texture2D BuildSkyGradientTexture(Color groundCol, Color horizonCol, Color midCol, Color zenithCol)
    {
        Texture2D gradientTex = new Texture2D(1, 256, TextureFormat.RGBA32, false);
        gradientTex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < 256; y++)
        {
            float t = y / 255.0f;
            Color c;
            if (t < 0.08f)
                c = Color.Lerp(groundCol, horizonCol, t / 0.08f);
            else if (t < 0.30f)
                c = Color.Lerp(horizonCol, midCol, (t - 0.08f) / 0.22f);
            else
                c = Color.Lerp(midCol, zenithCol, (t - 0.30f) / 0.70f);
            gradientTex.SetPixel(0, y, c);
        }
        gradientTex.Apply();
        return gradientTex;
    }

    private void BuildMowedLawnOutfield(Transform parent, Material darkGrass, Material lightGrass, Material apronMat)
    {
        GameObject fieldRoot = new GameObject("Outfield_LawnRings");
        fieldRoot.transform.SetParent(parent, false);

        int ringCount = 10;
        float outfieldOuterR = boundaryRadius + 1.5f;
        float ringStep = outfieldOuterR / ringCount;

        for (int r = 0; r < ringCount; r++)
        {
            float innerR = r * ringStep;
            float outerR = (r + 1) * ringStep;
            Material currentMat = (r % 2 == 0) ? darkGrass : lightGrass;

            GameObject ring = new GameObject($"GrassRing_{r}");
            ring.transform.SetParent(fieldRoot.transform, false);

            MeshFilter mf = ring.AddComponent<MeshFilter>();
            MeshRenderer mr = ring.AddComponent<MeshRenderer>();
            mr.sharedMaterial = currentMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            mf.sharedMesh = GenerateRingMesh(innerR, outerR, radialSegments, -0.055f);
        }

        // Clean circular grey concrete exterior plaza around the stadium base (clips green turf strictly inside boundary!)
        GameObject apron = new GameObject("Outer_Concrete_Plaza");
        apron.isStatic = true;
        apron.transform.SetParent(fieldRoot.transform, false);
        MeshFilter apronMf = apron.AddComponent<MeshFilter>();
        MeshRenderer apronMr = apron.AddComponent<MeshRenderer>();
        apronMr.sharedMaterial = apronMat;
        apronMr.shadowCastingMode = ShadowCastingMode.Off;
        apronMf.sharedMesh = GenerateRingMesh(outfieldOuterR, stadiumOuterRadius + 14f, radialSegments, -0.06f);
    }

    /// <summary>
    /// Adds two flanking parallel clay cricket pitches beside the playable center pitch
    /// to form the classic 3-strip international cricket square.
    /// </summary>
    private void BuildFlankingCenterPitches(Transform parent, Material clayMat)
    {
        GameObject stripsRoot = new GameObject("Center_Parallel_Pitches");
        stripsRoot.transform.SetParent(parent, false);

        float[] lateralOffsets = { -4.6f, 4.6f };
        for (int i = 0; i < lateralOffsets.Length; i++)
        {
            GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = i == 0 ? "Flanking_ClayPitch_Left" : "Flanking_ClayPitch_Right";
            strip.transform.SetParent(stripsRoot.transform, false);
            strip.transform.position = new Vector3(lateralOffsets[i], -0.05f, PitchCenterZ);
            strip.transform.localScale = new Vector3(3.05f, 0.09f, 22.56f);
            Renderer r = strip.GetComponent<Renderer>();
            r.sharedMaterial = clayMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            SafeDestroy(strip.GetComponent<Collider>());
        }
    }

    private void BuildFieldingCircle(Transform parent)
    {
        GameObject circleRoot = new GameObject("30Yard_FieldingCircle");
        circleRoot.transform.SetParent(parent, false);

        Material whiteChalkMat = CreateLitMaterial("White_Chalk", new Color(0.97f, 0.97f, 0.97f), 0.10f);
        float circleRadius = 27.43f; // 30 yards

        GameObject lineObj = new GameObject("Circle_Line");
        lineObj.transform.SetParent(circleRoot.transform, false);

        MeshFilter mf = lineObj.AddComponent<MeshFilter>();
        MeshRenderer mr = lineObj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = whiteChalkMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mf.sharedMesh = GenerateRingMesh(circleRadius - 0.11f, circleRadius + 0.11f, 64, -0.042f);
    }

    /// <summary>
    /// Clean continuous white boundary rope separating the green outfield from
    /// sleek digital LED perimeter boards, with zero floating distance signs or clutter.
    /// </summary>
    private void BuildCleanBoundary(Transform parent, Material ropeMat, Material perimeterLedMat)
    {
        GameObject boundaryRoot = new GameObject("Boundary_Perimeter");
        boundaryRoot.transform.SetParent(parent, false);

        int count = radialSegments;
        float angleStep = 360f / count;
        float boardRadius = boundaryRadius + 1.45f;
        float boardSegLen = (2f * Mathf.PI * boardRadius / count) * 1.02f;

        for (int i = 0; i < count; i++)
        {
            float angleRad = (i * angleStep) * Mathf.Deg2Rad;
            float nextAngleRad = ((i + 1) * angleStep) * Mathf.Deg2Rad;
            float midAngleRad = ((i + 0.5f) * angleStep) * Mathf.Deg2Rad;

            Vector3 posThis = new Vector3(Mathf.Sin(angleRad) * boundaryRadius, 0.055f, PitchCenterZ + Mathf.Cos(angleRad) * boundaryRadius);
            Vector3 posNext = new Vector3(Mathf.Sin(nextAngleRad) * boundaryRadius, 0.055f, PitchCenterZ + Mathf.Cos(nextAngleRad) * boundaryRadius);
            Vector3 midPoint = (posThis + posNext) * 0.5f;
            Vector3 ropeDir = posNext - posThis;

            // 1. Continuous Crisp White Boundary Rope
            GameObject ropeSeg = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ropeSeg.name = $"Boundary_Rope_{i}";
            ropeSeg.transform.SetParent(boundaryRoot.transform, false);
            ropeSeg.transform.position = midPoint;
            ropeSeg.transform.rotation = Quaternion.LookRotation(ropeDir) * Quaternion.Euler(90f, 0f, 0f);
            ropeSeg.transform.localScale = new Vector3(0.18f, ropeDir.magnitude * 0.505f, 0.18f);
            ropeSeg.GetComponent<Renderer>().sharedMaterial = ropeMat;
            ropeSeg.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;

            // 2. Clean Digital LED Perimeter Advertising Board (1.05m tall, flush behind rope)
            Vector3 boardPos = new Vector3(Mathf.Sin(midAngleRad) * boardRadius, 0.52f, PitchCenterZ + Mathf.Cos(midAngleRad) * boardRadius);
            Quaternion boardRot = Quaternion.LookRotation(new Vector3(0f, 0.52f, PitchCenterZ) - boardPos);

            GameObject ledBoard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ledBoard.name = $"LED_PerimeterBoard_{i}";
            ledBoard.transform.SetParent(boundaryRoot.transform, false);
            ledBoard.transform.position = boardPos;
            ledBoard.transform.rotation = boardRot;
            ledBoard.transform.localScale = new Vector3(boardSegLen, 1.05f, 0.30f);
            ledBoard.GetComponent<Renderer>().sharedMaterial = perimeterLedMat;

            // Keep collider on perimeter board so balls stop cleanly at the boundary
            BoxCollider col = ledBoard.GetComponent<BoxCollider>();
            if (col != null) col.isTrigger = false;
        }
    }

    private void BuildSightScreens(Transform parent, Material matteBlackMat, Material frameMat)
    {
        GameObject screensRoot = new GameObject("Sight_Screens");
        screensRoot.transform.SetParent(parent, false);

        float screenDist = boundaryRadius + 3.2f;

        // 1. Large Matte-Black Sight Screen centered in front of the Bowler's End Pavilion
        CreateSingleSightScreen(screensRoot.transform, "SightScreen_BowlerEnd",
            new Vector3(0f, 4.1f, PitchCenterZ + screenDist), Quaternion.Euler(0f, 180f, 0f), matteBlackMat, frameMat);

        // 2. Matching Matte-Black Sight Screen behind the Batsman's End
        CreateSingleSightScreen(screensRoot.transform, "SightScreen_BatsmanEnd",
            new Vector3(0f, 4.1f, PitchCenterZ - screenDist), Quaternion.identity, matteBlackMat, frameMat);
    }

    private void CreateSingleSightScreen(Transform parent, string name, Vector3 pos, Quaternion rot, Material faceMat, Material frameMat)
    {
        GameObject screen = new GameObject(name);
        screen.transform.SetParent(parent, false);
        screen.transform.position = pos;
        screen.transform.rotation = rot;

        GameObject face = GameObject.CreatePrimitive(PrimitiveType.Cube);
        face.name = "Screen_Face";
        face.transform.SetParent(screen.transform, false);
        face.transform.localScale = new Vector3(16.0f, 8.0f, 0.45f);
        face.GetComponent<Renderer>().sharedMaterial = faceMat;
        SafeDestroy(face.GetComponent<Collider>());

        // Clean thin architectural frame border
        GameObject topCap = GameObject.CreatePrimitive(PrimitiveType.Cube);
        topCap.name = "Top_Frame";
        topCap.transform.SetParent(screen.transform, false);
        topCap.transform.localPosition = new Vector3(0f, 4.12f, 0f);
        topCap.transform.localScale = new Vector3(16.3f, 0.25f, 0.55f);
        topCap.GetComponent<Renderer>().sharedMaterial = frameMat;
        SafeDestroy(topCap.GetComponent<Collider>());
    }

    private void BuildTwoTierBowlAndRoof(
        Transform parent,
        Material concreteMat,
        Material seatsMat,
        Material fasciaBannerMat,
        Material roofMat,
        Material roofTrimMat,
        Material steelMat)
    {
        GameObject standsRoot = new GameObject("Stadium_Grandstands");
        standsRoot.transform.SetParent(parent, false);

        int standSegments = 32;
        float angleStep = 360f / standSegments;

        // Pre-build 2 shared GPU-instanced modular concrete bleacher assets (Lower & Upper tiers)
        var lowerBleacherAssets = ModularBleacherBuilder.CreateSectionAssets(
            sectionWidth: 12.2f,
            rowCount: 11,
            seatsPerRow: 16,
            rowRise: 0.78f,
            rowRun: 1.05f,
            stairWidth: 1.65f,
            baseSupportHeight: 0.5f
        );
        var upperBleacherAssets = ModularBleacherBuilder.CreateSectionAssets(
            sectionWidth: 15.0f,
            rowCount: 9,
            seatsPerRow: 19,
            rowRise: 0.78f,
            rowRun: 1.05f,
            stairWidth: 1.80f,
            baseSupportHeight: 1.8f
        );

        // Pre-build 2 GPU-instanced low-poly seated crowd mesh variants (~87% occupancy) per tier
        var lowerCrowdA = ModularCrowdBuilder.CreateCrowdSectionAssets(12.2f, 11, 16, 0.78f, 1.05f, 1.65f, 1);
        var lowerCrowdB = ModularCrowdBuilder.CreateCrowdSectionAssets(12.2f, 11, 16, 0.78f, 1.05f, 1.65f, 2);
        var upperCrowdA = ModularCrowdBuilder.CreateCrowdSectionAssets(15.0f, 9, 19, 0.78f, 1.05f, 1.80f, 3);
        var upperCrowdB = ModularCrowdBuilder.CreateCrowdSectionAssets(15.0f, 9, 19, 0.78f, 1.05f, 1.80f, 4);

        // Wankhede-style exterior concrete facade (with horizontal ventilation louvers), smooth white curved facade,
        // and iconic red-and-white inner roof fascia materials
        Texture2D louverTex = GenerateExteriorLouverConcreteTexture(256, 256);
        Material wankhedeWallMat = CreateTexturedLitMaterial("Wankhede_ExteriorLouverWall", new Color(0.76f, 0.74f, 0.69f), louverTex, new Vector2(1f, 1f), 0.20f);
        Material smoothWhiteFacadeMat = CreateLitMaterial("Wankhede_SmoothWhiteFacade", new Color(0.93f, 0.94f, 0.95f), 0.28f);
        Material buttressMat = CreateLitMaterial("Wankhede_ConcreteButtress", new Color(0.68f, 0.67f, 0.63f), 0.18f);
        Material redFasciaMat = CreateLitMaterial("Wankhede_RedRoofFascia", new Color(0.84f, 0.14f, 0.16f), 0.30f);

        for (int i = 0; i < standSegments; i++)
        {
            float angleDeg = i * angleStep;
            float angleRad = angleDeg * Mathf.Deg2Rad;
            Quaternion segmentRot = Quaternion.Euler(0f, angleDeg, 0f);

            // Bowler's end pavilion opening occupies segments centered near 0 deg (i == 0, 1, 31)
            bool isPavilionBay = (i == 0 || i == 1 || i == standSegments - 1);
            // Square of the Wicket (Left side, 270 deg -> i == 23, 24, 25): ~35m cutout for 3-Story Cricket Pavilion
            bool isSquarePavilionBay = (i == 23 || i == 24 || i == 25);
            // Smooth curved white architectural facade section on one side (matching Wankhede reference)
            bool isWhiteFacadeBay = (i >= 7 && i <= 12);

            float sinA = Mathf.Sin(angleRad);
            float cosA = Mathf.Cos(angleRad);

            // 1. Modular Lower Tier Concrete Bleacher + 3D Glossy Blue Bucket Seats + Staircase + Glass Guardrails
            if (!isSquarePavilionBay)
            {
                Vector3 lowerFrontPos = new Vector3(sinA * 61.5f, 0f, PitchCenterZ + cosA * 61.5f);
                ModularBleacherBuilder.InstantiateSection(standsRoot.transform, $"LowerTier_Bleacher_{i}", lowerFrontPos, segmentRot, lowerBleacherAssets);
                ModularCrowdBuilder.InstantiateCrowdSection(standsRoot.transform, $"LowerTier_Crowd_{i}", lowerFrontPos, segmentRot, (i % 2 == 0) ? lowerCrowdA : lowerCrowdB);
            }

            // 2. Continuous Curved Wankhede Exterior Bowl Wall (with horizontal recessed ventilation louvers & vertical pillars)
            Vector3 extWallPos = new Vector3(sinA * 89.8f, 10.6f, PitchCenterZ + cosA * 89.8f);
            GameObject extWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            extWall.name = isWhiteFacadeBay ? $"Wankhede_WhiteFacade_{i}" : $"Wankhede_ExteriorWall_{i}";
            extWall.isStatic = true;
            extWall.transform.SetParent(standsRoot.transform, false);
            extWall.transform.position = extWallPos;
            extWall.transform.rotation = segmentRot;
            extWall.transform.localScale = new Vector3(17.8f, 21.2f, 0.9f);
            extWall.GetComponent<Renderer>().sharedMaterial = isWhiteFacadeBay ? smoothWhiteFacadeMat : wankhedeWallMat;
            SafeDestroy(extWall.GetComponent<Collider>());

            // Structural vertical concrete exterior buttresses every 2 bays (outside the louver wall)
            if (i % 2 == 0 && !isWhiteFacadeBay)
            {
                Vector3 buttressPos = new Vector3(sinA * 91.2f, 10.2f, PitchCenterZ + cosA * 91.2f);
                GameObject buttress = GameObject.CreatePrimitive(PrimitiveType.Cube);
                buttress.name = $"Wankhede_Buttress_{i}";
                buttress.isStatic = true;
                buttress.transform.SetParent(standsRoot.transform, false);
                buttress.transform.position = buttressPos;
                buttress.transform.rotation = segmentRot;
                buttress.transform.localScale = new Vector3(2.4f, 20.4f, 2.2f);
                buttress.GetComponent<Renderer>().sharedMaterial = buttressMat;
                SafeDestroy(buttress.GetComponent<Collider>());
            }

            if (!isPavilionBay && !isSquarePavilionBay)
            {
                // 3. Mid-Tier Sponsor Fascia Banner Ring
                Vector3 fasciaPos = new Vector3(sinA * 75.2f, 11.4f, PitchCenterZ + cosA * 75.2f);
                GameObject fascia = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fascia.name = $"MidTier_Banner_{i}";
                fascia.isStatic = true;
                fascia.transform.SetParent(standsRoot.transform, false);
                fascia.transform.position = fasciaPos;
                fascia.transform.rotation = segmentRot;
                fascia.transform.localScale = new Vector3(15.2f, 2.35f, 0.5f);
                fascia.GetComponent<Renderer>().sharedMaterial = fasciaBannerMat;
                SafeDestroy(fascia.GetComponent<Collider>());

                // 4. Modular Upper Tier Concrete Bleacher + 3D Glossy Blue Bucket Seats + Staircase + Glass Guardrails
                Vector3 upperFrontPos = new Vector3(sinA * 75.8f, 12.5f, PitchCenterZ + cosA * 75.8f);
                ModularBleacherBuilder.InstantiateSection(standsRoot.transform, $"UpperTier_Bleacher_{i}", upperFrontPos, segmentRot, upperBleacherAssets);
                ModularCrowdBuilder.InstantiateCrowdSection(standsRoot.transform, $"UpperTier_Crowd_{i}", upperFrontPos, segmentRot, (i % 2 == 0) ? upperCrowdA : upperCrowdB);
            }

            // 5. Open-Air Metallic Steel Truss Cantilever Roof (Wankhede Signature — NO solid flat slab!)
            // External vertical steel rib spine rising up the exterior wall
            Vector3 extSpinePos = new Vector3(sinA * 92.2f, 13.0f, PitchCenterZ + cosA * 92.2f);
            GameObject extSpine = GameObject.CreatePrimitive(PrimitiveType.Cube);
            extSpine.name = $"SteelTruss_ExtSpine_{i}";
            extSpine.isStatic = true;
            extSpine.transform.SetParent(standsRoot.transform, false);
            extSpine.transform.position = extSpinePos;
            extSpine.transform.rotation = segmentRot;
            extSpine.transform.localScale = new Vector3(0.45f, 25.0f, 0.55f);
            extSpine.GetComponent<Renderer>().sharedMaterial = steelMat;
            SafeDestroy(extSpine.GetComponent<Collider>());

            // Top & bottom chords of radial cantilevered steel truss rib arching inward over the bowl
            Vector3 topChordPos = new Vector3(sinA * 81.8f, stadiumRoofHeight + 0.55f, PitchCenterZ + cosA * 81.8f);
            GameObject topChord = GameObject.CreatePrimitive(PrimitiveType.Cube);
            topChord.name = $"SteelTruss_TopChord_{i}";
            topChord.isStatic = true;
            topChord.transform.SetParent(standsRoot.transform, false);
            topChord.transform.position = topChordPos;
            topChord.transform.rotation = segmentRot * Quaternion.Euler(4f, 0f, 0f);
            topChord.transform.localScale = new Vector3(0.38f, 0.35f, 21.6f);
            topChord.GetComponent<Renderer>().sharedMaterial = steelMat;
            SafeDestroy(topChord.GetComponent<Collider>());

            Vector3 botChordPos = new Vector3(sinA * 81.8f, stadiumRoofHeight - 0.55f, PitchCenterZ + cosA * 81.8f);
            GameObject botChord = GameObject.CreatePrimitive(PrimitiveType.Cube);
            botChord.name = $"SteelTruss_BotChord_{i}";
            botChord.isStatic = true;
            botChord.transform.SetParent(standsRoot.transform, false);
            botChord.transform.position = botChordPos;
            botChord.transform.rotation = segmentRot * Quaternion.Euler(4f, 0f, 0f);
            botChord.transform.localScale = new Vector3(0.32f, 0.30f, 21.4f);
            botChord.GetComponent<Renderer>().sharedMaterial = steelMat;
            SafeDestroy(botChord.GetComponent<Collider>());

            // Open-grid concentric metallic steel purlin rings (4 airy rings letting blue sky & sunlight through)
            float[] purlinRadii = { 73.5f, 79.5f, 85.5f, 91.2f };
            for (int p = 0; p < purlinRadii.Length; p++)
            {
                float rP = purlinRadii[p];
                float yP = stadiumRoofHeight + (p - 1.5f) * 0.35f;
                float chordLen = (2f * Mathf.PI * rP / standSegments) * 1.02f;
                Vector3 pPos = new Vector3(sinA * rP, yP, PitchCenterZ + cosA * rP);
                GameObject purlin = GameObject.CreatePrimitive(PrimitiveType.Cube);
                purlin.name = $"SteelTruss_Purlin_{i}_{p}";
                purlin.isStatic = true;
                purlin.transform.SetParent(standsRoot.transform, false);
                purlin.transform.position = pPos;
                purlin.transform.rotation = segmentRot;
                purlin.transform.localScale = new Vector3(chordLen, 0.28f, 0.32f);
                purlin.GetComponent<Renderer>().sharedMaterial = steelMat;
                SafeDestroy(purlin.GetComponent<Collider>());
            }

            // Iconic Wankhede Red-and-White inner roof fascia panels along the inner lip
            Vector3 lipPos = new Vector3(sinA * 71.2f, stadiumRoofHeight - 0.75f, PitchCenterZ + cosA * 71.2f);
            GameObject lip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lip.name = $"Wankhede_InnerRoofFascia_{i}";
            lip.isStatic = true;
            lip.transform.SetParent(standsRoot.transform, false);
            lip.transform.position = lipPos;
            lip.transform.rotation = segmentRot;
            lip.transform.localScale = new Vector3(14.3f, 0.72f, 0.35f);
            lip.GetComponent<Renderer>().sharedMaterial = (i % 2 == 0) ? redFasciaMat : roofMat;
            SafeDestroy(lip.GetComponent<Collider>());
        }

        CombineStaticChildrenByMaterial(standsRoot);
    }

    private static void CombineStaticChildrenByMaterial(GameObject root)
    {
        if (root == null) return;

        var byMaterial = new Dictionary<Material, List<CombineInstance>>();
        var receiveShadowsMap = new Dictionary<Material, bool>();
        var toDisable = new List<MeshRenderer>();

        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(false);
        Matrix4x4 rootWorldToLocal = root.transform.worldToLocalMatrix;

        for (int i = 0; i < filters.Length; i++)
        {
            MeshFilter mf = filters[i];
            if (mf == null || !mf.gameObject.isStatic || mf.sharedMesh == null) continue;
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mr == null || mr.sharedMaterial == null) continue;

            Material mat = mr.sharedMaterial;
            if (!byMaterial.TryGetValue(mat, out List<CombineInstance> list))
            {
                list = new List<CombineInstance>();
                byMaterial[mat] = list;
                receiveShadowsMap[mat] = mr.receiveShadows;
            }

            list.Add(new CombineInstance
            {
                mesh = mf.sharedMesh,
                transform = rootWorldToLocal * mf.transform.localToWorldMatrix
            });
            toDisable.Add(mr);
        }

        foreach (var kvp in byMaterial)
        {
            Material mat = kvp.Key;
            List<CombineInstance> instances = kvp.Value;
            if (instances.Count <= 1) continue;

            int totalVerts = 0;
            for (int i = 0; i < instances.Count; i++)
                totalVerts += instances[i].mesh.vertexCount;

            Mesh combined = new Mesh();
            combined.name = $"Combined_{mat.name}";
            combined.indexFormat = totalVerts > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            combined.CombineMeshes(instances.ToArray(), true, true, false);
            combined.RecalculateBounds();

            GameObject batchObj = new GameObject($"StaticBatch_{mat.name}");
            batchObj.transform.SetParent(root.transform, false);
            batchObj.isStatic = true;
            batchObj.AddComponent<MeshFilter>().sharedMesh = combined;
            MeshRenderer batchMr = batchObj.AddComponent<MeshRenderer>();
            batchMr.sharedMaterial = mat;
            batchMr.shadowCastingMode = ShadowCastingMode.Off;
            batchMr.receiveShadows = receiveShadowsMap[mat];
        }

        for (int i = 0; i < toDisable.Count; i++)
        {
            if (toDisable[i] != null) toDisable[i].enabled = false;
        }
    }

    private static Texture2D GenerateExteriorLouverConcreteTexture(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        for (int y = 0; y < h; y++)
        {
            float v = (float)y / h;
            // 6 recessed dark horizontal ventilation louver bands along exterior concrete wall
            float band = (v * 6f) % 1f;
            bool isRecessedLouver = (band > 0.22f && band < 0.48f) && (v > 0.08f && v < 0.92f);
            for (int x = 0; x < w; x++)
            {
                float grain = 0.94f + Mathf.PerlinNoise(x * 0.08f, y * 0.08f) * 0.10f;
                float shade = isRecessedLouver ? 0.38f : grain;
                tex.SetPixel(x, y, new Color(shade, shade * 0.99f, shade * 0.96f, 1f));
            }
        }
        tex.Apply(true);
        return tex;
    }

    /// <summary>
    /// Modern multi-story dark-glass pavilion located directly at the bowler's end,
    /// centered behind the matte-black sight screen.
    /// </summary>
    private void BuildBowlerEndPavilion(Transform parent, Material concreteMat, Material glassMat, Material frameMat)
    {
        GameObject pavRoot = new GameObject("BowlerEnd_Glass_Pavilion");
        pavRoot.transform.SetParent(parent, false);
        pavRoot.transform.position = new Vector3(0f, 15.8f, PitchCenterZ + 78.5f);

        // Clean architectural concrete outer frame
        GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Cube);
        shell.name = "Pavilion_ConcreteShell";
        shell.transform.SetParent(pavRoot.transform, false);
        shell.transform.localScale = new Vector3(34.0f, 11.4f, 9.5f);
        shell.GetComponent<Renderer>().sharedMaterial = concreteMat;
        SafeDestroy(shell.GetComponent<Collider>());

        // Recessed multi-story dark reflective glass facade
        GameObject glass = GameObject.CreatePrimitive(PrimitiveType.Cube);
        glass.name = "Pavilion_DarkGlassFacade";
        glass.transform.SetParent(pavRoot.transform, false);
        glass.transform.localPosition = new Vector3(0f, -0.1f, -4.65f);
        glass.transform.localScale = new Vector3(28.5f, 9.2f, 0.4f);
        glass.GetComponent<Renderer>().sharedMaterial = glassMat;
        SafeDestroy(glass.GetComponent<Collider>());

        // Horizontal floor slabs (3-story glass mullion grid)
        for (int f = -1; f <= 1; f++)
        {
            GameObject slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            slab.name = $"Pavilion_FloorSlab_{f + 2}";
            slab.transform.SetParent(pavRoot.transform, false);
            slab.transform.localPosition = new Vector3(0f, f * 3.0f, -4.88f);
            slab.transform.localScale = new Vector3(28.8f, 0.28f, 0.22f);
            slab.GetComponent<Renderer>().sharedMaterial = frameMat;
            SafeDestroy(slab.GetComponent<Collider>());
        }

        // Vertical steel window mullions
        for (int m = -4; m <= 4; m++)
        {
            GameObject mullion = GameObject.CreatePrimitive(PrimitiveType.Cube);
            mullion.name = $"Pavilion_Mullion_{m + 4}";
            mullion.transform.SetParent(pavRoot.transform, false);
            mullion.transform.localPosition = new Vector3(m * 3.5f, -0.1f, -4.88f);
            mullion.transform.localScale = new Vector3(0.18f, 9.2f, 0.20f);
            mullion.GetComponent<Renderer>().sharedMaterial = frameMat;
            SafeDestroy(mullion.GetComponent<Collider>());
        }
    }

    /// <summary>
    /// Detailed 3-Story Cricket Pavilion & Players' Clubhouse positioned Square of the Wicket
    /// (left side of the stadium bowl, -X axis perpendicular to the pitch), occupying a 35m bay:
    /// - Ground Level: Walk-out tunnel with white picket/metal gate, Home & Away glass-roofed dugouts
    ///   with cushioned seats, wooden bat & helmet racks, drinks coolers, and seated teammates
    /// - 1st Floor: Dressing room interior (visible through tinted sliding glass: locker benches, spare kits,
    ///   warm ceiling lights) + cantilevered viewing balcony with glass railings & digital match-clock LED strip
    /// - 2nd Floor: Angled anti-glare Broadcast Commentary Box (desk monitors & TV cameras) + VIP Lounge,
    ///   white columns, modern louvers, and sponsor fascia banner cleanly beneath the steel roof truss.
    /// </summary>
    private void BuildSquareOfWicketPavilion(Transform parent, Material frameMat, Material sponsorBannerMat)
    {
        GameObject pavRoot = new GameObject("SquareOfWicket_3Story_Pavilion");
        pavRoot.transform.SetParent(parent, false);
        pavRoot.transform.position = new Vector3(-69.5f, 0f, PitchCenterZ);
        pavRoot.transform.rotation = Quaternion.Euler(0f, 90f, 0f); // Local +Z faces pitch (+X world)

        Material whiteConcreteMat = CreateLitMaterial("Pavilion_WhiteConcrete", new Color(0.94f, 0.95f, 0.96f), 0.24f);
        Material interiorWallMat = CreateLitMaterial("Pavilion_InteriorWall", new Color(0.24f, 0.26f, 0.30f), 0.15f);
        Material tunnelDarkMat = CreateLitMaterial("Pavilion_TunnelInterior", new Color(0.08f, 0.10f, 0.13f), 0.15f);
        Material tintedSlidingGlassMat = CreateTransparentGlassMaterial("Pavilion_TintedSlidingGlass", new Color(0.08f, 0.15f, 0.24f, 0.44f));
        Material antiGlareGlassMat = CreateTransparentGlassMaterial("Pavilion_AntiGlareGlass", new Color(0.06f, 0.12f, 0.20f, 0.48f));
        Material railingGlassMat = CreateTransparentGlassMaterial("Pavilion_BalconyRailingGlass", new Color(0.76f, 0.88f, 0.96f, 0.28f));
        Material woodMat = CreateLitMaterial("Pavilion_Wood", new Color(0.55f, 0.36f, 0.18f), 0.30f);
        Material willowMat = CreateLitMaterial("Pavilion_BatWillow", new Color(0.86f, 0.75f, 0.54f), 0.25f);
        Material coolerMat = CreateLitMaterial("Pavilion_DrinksCooler", new Color(0.92f, 0.42f, 0.08f), 0.55f);
        Material homeJerseyMat = CreateLitMaterial("Pavilion_HomeJersey", new Color(0.04f, 0.48f, 0.72f), 0.28f);
        Material awayJerseyMat = CreateLitMaterial("Pavilion_AwayJersey", new Color(0.76f, 0.16f, 0.20f), 0.28f);
        Material skinMat = CreateLitMaterial("Pavilion_TeammateSkin", new Color(0.68f, 0.48f, 0.35f), 0.22f);
        Material trouserMat = CreateLitMaterial("Pavilion_TeammateTrouser", new Color(0.10f, 0.16f, 0.28f), 0.20f);
        Material warmLightMat = CreateEmissiveStripMaterial("Pavilion_WarmInteriorLight", new Color(1.0f, 0.90f, 0.70f), 2.8f);
        Material ledClockMat = CreateEmissiveStripMaterial("Pavilion_MatchClockLED", new Color(0.18f, 0.88f, 1.0f), 2.2f);
        Material monitorGlowMat = CreateEmissiveStripMaterial("Pavilion_BroadcastMonitor", new Color(0.28f, 0.78f, 1.0f), 1.8f);

        const float pavWidth = 34.5f;
        const float pavDepth = 13.0f;

        // 1. Structural Shell: Split Ground Floor into Left/Right Wings + Upper Core so Ground-Floor Dressing Room is 100% hollow & enclosed!
        CreatePavilionBox(pavRoot.transform, "Pavilion_UpperCore", new Vector3(0f, 9.4f, -3.2f), new Vector3(pavWidth, 10.0f, pavDepth - 3.6f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "Pavilion_GroundWing_Left", new Vector3(-11.4f, 2.2f, -1.6f), new Vector3(11.7f, 4.4f, pavDepth - 0.4f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "Pavilion_GroundWing_Right", new Vector3(11.4f, 2.2f, -1.6f), new Vector3(11.7f, 4.4f, pavDepth - 0.4f), whiteConcreteMat);
        // Side end-walls with modern architectural louvers
        float[] sideWallX = { -pavWidth * 0.5f + 0.5f, pavWidth * 0.5f - 0.5f };
        for (int sw = 0; sw < sideWallX.Length; sw++)
        {
            CreatePavilionBox(pavRoot.transform, $"Pavilion_SideWall_{sw}", new Vector3(sideWallX[sw], 7.2f, 1.6f), new Vector3(1.0f, 14.4f, 6.8f), whiteConcreteMat);
            for (int lv = 0; lv < 8; lv++)
            {
                CreatePavilionBox(pavRoot.transform, $"Pavilion_Louver_{sw}_{lv}", new Vector3(sideWallX[sw] + (sw == 0 ? -0.58f : 0.58f), 5.2f + lv * 1.15f, 2.2f), new Vector3(0.22f, 0.18f, 5.4f), frameMat);
            }
        }

        // =========================================================================
        // GROUND LEVEL (Y: 0 -> 4.4m): Reference-Matched Players' Pavilion Dressing Room
        // =========================================================================
        Material creamWallMat = CreateLitMaterial("Pavilion_CreamBeigeWall", new Color(0.92f, 0.87f, 0.77f), 0.16f);
        Material concreteFloorMat = CreateLitMaterial("Pavilion_PolishedConcreteFloor", new Color(0.45f, 0.44f, 0.42f), 0.65f);
        Material blueCarpetMat = PavilionPropBuilder.CreateRoyalBlueCarpetMaterial();
        Material walnutWoodMat = PavilionPropBuilder.CreateWalnutWoodMaterial();
        Material leatherBenchMat = PavilionPropBuilder.CreateTuftedLeatherMaterial();
        Material darkHelmetMat = CreateLitMaterial("Pavilion_DarkBlueHelmet", new Color(0.06f, 0.12f, 0.28f), 0.55f);
        Material padWhiteMat = CreateLitMaterial("Pavilion_BattingPadWhite", new Color(0.94f, 0.94f, 0.92f), 0.28f);
        Material clearDoorGlassMat = CreateTransparentGlassMaterial("Pavilion_ClearDoorGlass", new Color(0.86f, 0.93f, 0.98f, 0.18f));
        Material gripGreenMat = CreateLitMaterial("Pavilion_GripGreen", new Color(0.18f, 0.68f, 0.22f), 0.25f);
        Material gripYellowMat = CreateLitMaterial("Pavilion_GripYellow", new Color(0.92f, 0.78f, 0.14f), 0.25f);
        Material warmSpotColorMat = CreateEmissiveStripMaterial("Pavilion_WarmSpotlightDisc", new Color(1.0f, 0.894f, 0.710f), 2.8f); // #FFE4B5
        Material coveLightMat = CreateEmissiveStripMaterial("Pavilion_CoveLight", new Color(1.0f, 0.894f, 0.710f), 2.4f);

        // 1. Polished Concrete Floor + Royal-Blue Central Carpet Runner
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_Floor", new Vector3(0f, -0.04f, 0.0f), new Vector3(11.4f, 0.10f, 10.2f), concreteFloorMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_BlueCarpetRunner", new Vector3(0f, 0.015f, 0.6f), new Vector3(3.4f, 0.02f, 8.6f), blueCarpetMat);

        // 2. Warm Cream/Beige Enclosed Walls + Front Wall Framing Wide 4.6m x 3.55m Doorway
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_BackWall", new Vector3(0f, 2.15f, -4.95f), new Vector3(11.4f, 4.3f, 0.25f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_LeftWall", new Vector3(-5.6f, 2.15f, 0.0f), new Vector3(0.25f, 4.3f, 10.2f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_RightWall", new Vector3(5.6f, 2.15f, 0.0f), new Vector3(0.25f, 4.3f, 10.2f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_FrontLeft", new Vector3(-3.95f, 2.15f, 4.85f), new Vector3(3.3f, 4.3f, 0.28f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_FrontRight", new Vector3(3.95f, 2.15f, 4.85f), new Vector3(3.3f, 4.3f, 0.28f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_FrontHeader", new Vector3(0f, 3.92f, 4.85f), new Vector3(4.8f, 0.76f, 0.32f), creamWallMat);

        // 3. Recessed Coffered White Ceiling + Warm Cove Strip Lighting + Recessed LED Spotlights
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_CofferedCeiling", new Vector3(0f, 4.26f, 0.0f), new Vector3(11.4f, 0.18f, 10.2f), whiteConcreteMat);
        // Perimeter soffit & warm glowing cove strips
        CreatePavilionBox(pavRoot.transform, "Ceiling_SoffitLeft", new Vector3(-4.4f, 4.02f, 0.0f), new Vector3(2.4f, 0.30f, 10.0f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "Ceiling_SoffitRight", new Vector3(4.4f, 4.02f, 0.0f), new Vector3(2.4f, 0.30f, 10.0f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "Ceiling_SoffitFront", new Vector3(0f, 4.02f, 4.0f), new Vector3(6.6f, 0.30f, 1.8f), creamWallMat);
        CreatePavilionBox(pavRoot.transform, "Ceiling_SoffitBack", new Vector3(0f, 4.02f, -4.0f), new Vector3(6.6f, 0.30f, 1.8f), creamWallMat);
        // Coffer grid beams
        CreatePavilionBox(pavRoot.transform, "CofferBeam_X1", new Vector3(-1.1f, 4.10f, 0.0f), new Vector3(0.28f, 0.16f, 6.4f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "CofferBeam_X2", new Vector3(1.1f, 4.10f, 0.0f), new Vector3(0.28f, 0.16f, 6.4f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "CofferBeam_Z1", new Vector3(0f, 4.10f, -1.1f), new Vector3(6.4f, 0.16f, 0.28f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "CofferBeam_Z2", new Vector3(0f, 4.10f, 1.1f), new Vector3(6.4f, 0.16f, 0.28f), whiteConcreteMat);
        // Warm cove strips along inner recess
        CreatePavilionBox(pavRoot.transform, "CoveStrip_L", new Vector3(-3.16f, 4.14f, 0.0f), new Vector3(0.08f, 0.06f, 6.2f), coveLightMat);
        CreatePavilionBox(pavRoot.transform, "CoveStrip_R", new Vector3(3.16f, 4.14f, 0.0f), new Vector3(0.08f, 0.06f, 6.2f), coveLightMat);
        CreatePavilionBox(pavRoot.transform, "CoveStrip_F", new Vector3(0f, 4.14f, 3.06f), new Vector3(6.2f, 0.06f, 0.08f), coveLightMat);
        CreatePavilionBox(pavRoot.transform, "CoveStrip_B", new Vector3(0f, 4.14f, -3.06f), new Vector3(6.2f, 0.06f, 0.08f), coveLightMat);
        // Recessed warm LED spotlight discs (#FFE4B5) + 2 soft warm interior PointLights (shadowless for 90 FPS VR)
        float[] spotZ = { -2.8f, 0.0f, 2.8f };
        for (int sp = 0; sp < spotZ.Length; sp++)
        {
            CreatePavilionBox(pavRoot.transform, $"SpotLED_L_{sp}", new Vector3(-3.8f, 3.86f, spotZ[sp]), new Vector3(0.22f, 0.04f, 0.22f), warmSpotColorMat);
            CreatePavilionBox(pavRoot.transform, $"SpotLED_R_{sp}", new Vector3(3.8f, 3.86f, spotZ[sp]), new Vector3(0.22f, 0.04f, 0.22f), warmSpotColorMat);
        }
        for (int pl = 0; pl < 2; pl++)
        {
            GameObject lightObj = new GameObject($"DressingRoom_WarmPointLight_{pl}");
            lightObj.transform.SetParent(pavRoot.transform, false);
            lightObj.transform.localPosition = new Vector3(0f, 3.45f, pl == 0 ? -1.8f : 2.0f);
            Light pt = lightObj.AddComponent<Light>();
            pt.type = LightType.Point;
            pt.color = new Color(1.0f, 0.894f, 0.710f); // #FFE4B5
            pt.intensity = 2.0f;
            pt.range = 12f;
            pt.shadows = LightShadows.None;
        }

        // 4. Left & Right Dark Walnut-Wood Open Locker Cubbies (Detailed 3D Jerseys, Helmets with Grilles, Ribbed Pads & Bats!)
        string[] leftNumbers = { "1", "8", "18", "45" };
        string[] rightNumbers = { "18", "45", "8", "1" };
        float[] wallSigns = { -1f, 1f };
        for (int w = 0; w < wallSigns.Length; w++)
        {
            float ws = wallSigns[w]; // -1 = Left wall, +1 = Right wall
            float backX = ws * 5.42f;
            float centerX = ws * 4.96f;
            float faceX = ws * 4.52f;
            Quaternion inwardRot = Quaternion.Euler(0f, ws < 0f ? 90f : -90f, 0f);

            // Back panel, top cap & base plinth
            CreatePavilionBox(pavRoot.transform, $"LockerBack_{w}", new Vector3(backX, 1.65f, -0.35f), new Vector3(0.08f, 3.30f, 7.6f), walnutWoodMat);
            CreatePavilionBox(pavRoot.transform, $"LockerTop_{w}", new Vector3(centerX, 3.26f, -0.35f), new Vector3(0.95f, 0.10f, 7.6f), walnutWoodMat);
            CreatePavilionBox(pavRoot.transform, $"LockerBase_{w}", new Vector3(centerX, 0.08f, -0.35f), new Vector3(0.95f, 0.16f, 7.6f), walnutWoodMat);

            for (int c = 0; c < 4; c++)
            {
                float cz = -3.20f + c * 1.90f;
                // Vertical walnut cubby dividers
                CreatePavilionBox(pavRoot.transform, $"LockerDiv_{w}_{c}", new Vector3(centerX, 1.65f, cz - 0.95f), new Vector3(0.92f, 3.20f, 0.08f), walnutWoodMat);
                if (c == 3) CreatePavilionBox(pavRoot.transform, $"LockerDivEnd_{w}", new Vector3(centerX, 1.65f, cz + 0.95f), new Vector3(0.92f, 3.20f, 0.08f), walnutWoodMat);

                // Upper helmet shelf (Y = 2.55m) & lower bench shelf (Y = 1.15m)
                CreatePavilionBox(pavRoot.transform, $"LockerTopShelf_{w}_{c}", new Vector3(centerX, 2.55f, cz), new Vector3(0.88f, 0.06f, 1.82f), walnutWoodMat);
                CreatePavilionBox(pavRoot.transform, $"LockerMidShelf_{w}_{c}", new Vector3(centerX, 1.15f, cz), new Vector3(0.88f, 0.06f, 1.82f), walnutWoodMat);

                // Top Shelf: Detailed Navy-Blue Cricket Helmet (Peak + Wire Grille + Chin Cup) + Folded White Towels
                PavilionPropBuilder.BuildCricketHelmet(pavRoot.transform, $"LockerHelmet3D_{w}_{c}",
                    new Vector3(centerX, 2.71f, cz - 0.35f), inwardRot, darkHelmetMat, frameMat);
                CreatePavilionBox(pavRoot.transform, $"LockerTowel_{w}_{c}", new Vector3(centerX, 2.66f, cz + 0.35f), new Vector3(0.38f, 0.14f, 0.42f), padWhiteMat);

                // Middle Section: Contoured 3D Hanging Cricket Jersey on Coat Hanger with Player Number (1, 8, 18, 45)
                string num = (w == 0) ? leftNumbers[c] : rightNumbers[c];
                PavilionPropBuilder.BuildHangingJersey(pavRoot.transform, $"LockerJersey3D_{w}_{c}",
                    new Vector3(centerX + ws * 0.12f, 1.94f, cz), inwardRot, num, walnutWoodMat);
                CreatePavilionBox(pavRoot.transform, $"LockerFoldedKit_{w}_{c}", new Vector3(centerX, 1.24f, cz + 0.25f), new Vector3(0.42f, 0.14f, 0.48f), homeJerseyMat);

                // Lower Compartment: Sculpted Ribbed 3D Batting Leg Pads + Leaning Contoured Willow Cricket Bat
                PavilionPropBuilder.BuildCricketLegPadPair(pavRoot.transform, $"LockerPads3D_{w}_{c}",
                    new Vector3(centerX, 0.56f, cz - 0.18f), inwardRot, padWhiteMat, homeJerseyMat);
                PavilionPropBuilder.BuildContouredCricketBat(pavRoot.transform, $"LockerBat3D_{w}_{c}",
                    new Vector3(faceX + ws * 0.16f, 0.46f, cz + 0.46f),
                    inwardRot * Quaternion.Euler(-10f, 0f, 8f), willowMat, gripGreenMat);
            }
        }

        // 5. Center Brown Tufted Leather Bench (on Royal-Blue Carpet Runner) + 3D Padded Batting Gloves on top
        CreatePavilionBox(pavRoot.transform, "Center_LeatherBench_Seat", new Vector3(0f, 0.44f, 0.2f), new Vector3(1.28f, 0.22f, 3.6f), leatherBenchMat);
        CreatePavilionBox(pavRoot.transform, "Center_LeatherBench_Base", new Vector3(0f, 0.18f, 0.2f), new Vector3(1.12f, 0.34f, 3.3f), walnutWoodMat);
        CreatePavilionBox(pavRoot.transform, "Center_BenchTowel", new Vector3(0f, 0.56f, 1.05f), new Vector3(1.18f, 0.04f, 0.58f), creamWallMat);
        PavilionPropBuilder.BuildBattingGlovePair(pavRoot.transform, "Center_BenchGloves3D", new Vector3(0f, 0.58f, 1.05f), padWhiteMat, homeJerseyMat);

        // 6. Back-Left Wooden Cricket Bat Stand holding 6 Contoured 3D Willow Bats (next to left exit wall)
        CreatePavilionBox(pavRoot.transform, "PavilionRoom_BatRack", new Vector3(-3.15f, 0.44f, 4.18f), new Vector3(1.48f, 0.78f, 0.46f), walnutWoodMat);
        for (int rb = 0; rb < 6; rb++)
        {
            float bx = -3.72f + rb * 0.23f;
            Material gripMat = (rb % 3 == 0) ? gripGreenMat : ((rb % 3 == 1) ? tunnelDarkMat : gripYellowMat);
            PavilionPropBuilder.BuildContouredCricketBat(pavRoot.transform, $"StandBat3D_{rb}",
                new Vector3(bx, 0.46f, 4.22f), Quaternion.Euler(-6f, 0f, 0f), willowMat, gripMat);
        }

        // 7. Wide Wooden-Framed Clear Glass Double Exit Doors (already swung open outward for an uninterrupted pitch view!)
        // Outer walnut door frame + top clear transom bar
        CreatePavilionBox(pavRoot.transform, "ExitFrame_Top", new Vector3(0f, 3.56f, 4.86f), new Vector3(4.72f, 0.14f, 0.26f), walnutWoodMat);
        CreatePavilionBox(pavRoot.transform, "ExitFrame_TransomBar", new Vector3(0f, 2.95f, 4.86f), new Vector3(4.64f, 0.10f, 0.22f), walnutWoodMat);
        CreatePavilionBox(pavRoot.transform, "ExitFrame_LeftPost", new Vector3(-2.32f, 1.78f, 4.86f), new Vector3(0.14f, 3.56f, 0.26f), walnutWoodMat);
        CreatePavilionBox(pavRoot.transform, "ExitFrame_RightPost", new Vector3(2.32f, 1.78f, 4.86f), new Vector3(0.14f, 3.56f, 0.26f), walnutWoodMat);
        CreatePavilionBox(pavRoot.transform, "ExitFrame_TransomGlass", new Vector3(0f, 3.25f, 4.86f), new Vector3(4.52f, 0.52f, 0.06f), clearDoorGlassMat);

        // Left & Right wooden-framed clear glass double doors swung open (~72 deg) with metallic handles
        float[] doorSide = { -1f, 1f };
        for (int ds = 0; ds < doorSide.Length; ds++)
        {
            float s = doorSide[ds];
            GameObject doorPivot = new GameObject(ds == 0 ? "Pavilion_ExitDoor_Left" : "Pavilion_ExitDoor_Right");
            doorPivot.transform.SetParent(pavRoot.transform, false);
            doorPivot.transform.localPosition = new Vector3(s * 2.22f, 0f, 4.86f);
            // Swung open cleanly so the entire green stadium pitch is framed straight ahead!
            doorPivot.transform.localRotation = Quaternion.Euler(0f, s * -72f, 0f);

            float leafCenter = -s * 0.92f;
            CreatePavilionBox(doorPivot.transform, "DoorGlass", new Vector3(leafCenter, 1.48f, 0f), new Vector3(1.64f, 2.66f, 0.04f), clearDoorGlassMat);
            CreatePavilionBox(doorPivot.transform, "StileOuter", new Vector3(-s * 0.06f, 1.48f, 0f), new Vector3(0.12f, 2.92f, 0.09f), walnutWoodMat);
            CreatePavilionBox(doorPivot.transform, "StileInner", new Vector3(-s * 1.78f, 1.48f, 0f), new Vector3(0.12f, 2.92f, 0.09f), walnutWoodMat);
            CreatePavilionBox(doorPivot.transform, "RailTop", new Vector3(leafCenter, 2.88f, 0f), new Vector3(1.84f, 0.12f, 0.09f), walnutWoodMat);
            CreatePavilionBox(doorPivot.transform, "RailBottom", new Vector3(leafCenter, 0.10f, 0f), new Vector3(1.84f, 0.18f, 0.09f), walnutWoodMat);
            CreatePavilionBox(doorPivot.transform, "HandleBar", new Vector3(-s * 1.66f, 1.25f, 0.09f), new Vector3(0.05f, 0.62f, 0.05f), frameMat);
        }

        // Green walkway carpet leading straight out from the Dressing Room door to the boundary rope
        CreatePavilionBox(pavRoot.transform, "Players_Tunnel_Walkway", new Vector3(0f, 0.02f, 7.4f), new Vector3(5.6f, 0.05f, 5.4f), CreateLitMaterial("Tunnel_WalkwayMat", new Color(0.16f, 0.40f, 0.22f), 0.20f));

        // White metal / picket Walk-Out Gate wings opening directly onto the boundary rope
        float[] gateSide = { -1f, 1f };
        for (int g = 0; g < gateSide.Length; g++)
        {
            float gs = gateSide[g];
            float hingeX = gs * 3.15f;
            CreatePavilionBox(pavRoot.transform, $"WalkOutGate_Post_{g}", new Vector3(hingeX, 0.72f, 8.65f), new Vector3(0.16f, 1.44f, 0.16f), whiteConcreteMat);
            // Open gate rail angled outward toward pitch
            GameObject gateLeaf = new GameObject($"WalkOutGate_Wing_{g}");
            gateLeaf.transform.SetParent(pavRoot.transform, false);
            gateLeaf.transform.localPosition = new Vector3(hingeX, 0f, 8.65f);
            gateLeaf.transform.localRotation = Quaternion.Euler(0f, gs * -55f, 0f);
            CreatePavilionBox(gateLeaf.transform, "TopRail", new Vector3(-gs * 0.95f, 1.18f, 0f), new Vector3(1.9f, 0.08f, 0.06f), whiteConcreteMat);
            CreatePavilionBox(gateLeaf.transform, "BotRail", new Vector3(-gs * 0.95f, 0.28f, 0f), new Vector3(1.9f, 0.08f, 0.06f), whiteConcreteMat);
            for (int p = 0; p < 7; p++)
            {
                float px = -gs * (0.20f + p * 0.26f);
                CreatePavilionBox(gateLeaf.transform, $"Picket_{p}", new Vector3(px, 0.72f, 0f), new Vector3(0.06f, 1.15f, 0.05f), whiteConcreteMat);
            }
        }

        // Home & Away Covered Glass-Roofed Dugouts (seats, bat & helmet rack, drinks cooler, seated teammates)
        float[] dugoutOffsetsX = { -11.2f, 11.2f };
        for (int d = 0; d < dugoutOffsetsX.Length; d++)
        {
            float dx = dugoutOffsetsX[d];
            Material teamMat = d == 0 ? homeJerseyMat : awayJerseyMat;

            CreatePavilionBox(pavRoot.transform, $"Dugout_Base_{d}", new Vector3(dx, 0.22f, 6.4f), new Vector3(11.4f, 0.44f, 3.4f), whiteConcreteMat);
            // Glass-roofed dugout canopy + frame
            CreatePavilionBox(pavRoot.transform, $"Dugout_GlassRoof_{d}", new Vector3(dx, 2.88f, 6.7f), new Vector3(11.2f, 0.10f, 3.4f), railingGlassMat);
            CreatePavilionBox(pavRoot.transform, $"Dugout_RoofRim_{d}", new Vector3(dx, 2.88f, 8.38f), new Vector3(11.6f, 0.14f, 0.14f), frameMat);
            CreatePavilionBox(pavRoot.transform, $"Dugout_GlassShield_{d}", new Vector3(dx, 1.55f, 8.25f), new Vector3(11.2f, 1.25f, 0.08f), railingGlassMat);

            // 6 Cushioned Sports Seats + 4 Seated/Cheering Teammates in matching team jerseys
            for (int s = 0; s < 6; s++)
            {
                float sx = dx - 4.2f + s * 1.68f;
                CreatePavilionBox(pavRoot.transform, $"Dugout_SeatCushion_{d}_{s}", new Vector3(sx, 0.76f, 6.35f), new Vector3(0.92f, 0.18f, 0.82f), teamMat);
                CreatePavilionBox(pavRoot.transform, $"Dugout_SeatBack_{d}_{s}", new Vector3(sx, 1.30f, 5.98f), new Vector3(0.92f, 0.92f, 0.18f), teamMat);

                if (s == 1 || s == 2 || s == 4 || s == 5)
                {
                    BuildSeatedDugoutTeammate(pavRoot.transform, $"Dugout_Teammate_{d}_{s}", new Vector3(sx, 0.85f, 6.38f), teamMat, skinMat, trouserMat, s == 2);
                }
            }

            // Wooden Cricket Bat & Helmet Rack at inner end of dugout
            float rackX = dx + (d == 0 ? 5.15f : -5.15f);
            CreatePavilionBox(pavRoot.transform, $"BatRack_Frame_{d}", new Vector3(rackX, 0.98f, 6.2f), new Vector3(0.95f, 1.15f, 0.45f), woodMat);
            for (int b = 0; b < 3; b++)
            {
                CreatePavilionBox(pavRoot.transform, $"RackBat_{d}_{b}", new Vector3(rackX - 0.28f + b * 0.28f, 0.92f, 6.46f), new Vector3(0.11f, 0.82f, 0.06f), willowMat);
            }
            for (int h = 0; h < 2; h++)
            {
                GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                helmet.name = $"RackHelmet_{d}_{h}";
                helmet.transform.SetParent(pavRoot.transform, false);
                helmet.transform.localPosition = new Vector3(rackX - 0.22f + h * 0.44f, 1.68f, 6.2f);
                helmet.transform.localScale = new Vector3(0.28f, 0.26f, 0.30f);
                helmet.GetComponent<Renderer>().sharedMaterial = teamMat;
                SafeDestroy(helmet.GetComponent<Collider>());
            }

            // Drinks Cooler Barrel at outer end of dugout
            float coolerX = dx + (d == 0 ? -5.15f : 5.15f);
            GameObject cooler = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cooler.name = $"Drinks_Cooler_{d}";
            cooler.transform.SetParent(pavRoot.transform, false);
            cooler.transform.localPosition = new Vector3(coolerX, 0.84f, 6.55f);
            cooler.transform.localScale = new Vector3(0.55f, 0.42f, 0.55f);
            cooler.GetComponent<Renderer>().sharedMaterial = coolerMat;
            SafeDestroy(cooler.GetComponent<Collider>());
            CreatePavilionBox(pavRoot.transform, $"Drinks_CoolerLid_{d}", new Vector3(coolerX, 1.28f, 6.55f), new Vector3(0.58f, 0.08f, 0.58f), whiteConcreteMat);
        }

        // =========================================================================
        // FIRST FLOOR (Y: 4.5 -> 9.4m): Dressing Room Interior + Viewing Balcony + LED Clock
        // =========================================================================
        float f1Y = 4.5f;
        CreatePavilionBox(pavRoot.transform, "Floor1_FloorSlab", new Vector3(0f, f1Y, 4.0f), new Vector3(pavWidth + 1.2f, 0.42f, 9.4f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "Floor1_BackWall", new Vector3(0f, f1Y + 2.35f, 1.25f), new Vector3(pavWidth - 1.2f, 4.4f, 0.3f), interiorWallMat);

        // Dressing Room Interior (visible through tinted sliding glass): locker benches, spare kits, warm ceiling lights
        for (int b = -2; b <= 2; b++)
        {
            float bx = b * 6.0f;
            CreatePavilionBox(pavRoot.transform, $"DressingRoom_Bench_{b + 2}", new Vector3(bx, f1Y + 0.55f, 2.85f), new Vector3(3.4f, 0.45f, 0.85f), woodMat);
            CreatePavilionBox(pavRoot.transform, $"DressingRoom_Kitbag_{b + 2}", new Vector3(bx + 1.1f, f1Y + 0.98f, 2.85f), new Vector3(0.95f, 0.42f, 0.48f), (b % 2 == 0) ? homeJerseyMat : awayJerseyMat);
            CreatePavilionBox(pavRoot.transform, $"DressingRoom_WarmLight_{b + 2}", new Vector3(bx, f1Y + 4.35f, 3.1f), new Vector3(2.8f, 0.12f, 0.9f), warmLightMat);
        }

        // Tinted sliding glass doors + balcony glass railing
        CreatePavilionBox(pavRoot.transform, "Floor1_TintedSlidingGlass", new Vector3(0f, f1Y + 2.35f, 4.85f), new Vector3(pavWidth - 1.6f, 4.35f, 0.14f), tintedSlidingGlassMat);
        CreatePavilionBox(pavRoot.transform, "Floor1_BalconyGlassRail", new Vector3(0f, f1Y + 0.78f, 8.62f), new Vector3(pavWidth + 0.9f, 1.15f, 0.08f), railingGlassMat);
        CreatePavilionBox(pavRoot.transform, "Floor1_BalconyTopBar", new Vector3(0f, f1Y + 1.36f, 8.62f), new Vector3(pavWidth + 0.95f, 0.08f, 0.10f), frameMat);

        // Mounted Digital Match Clock / Run-Rate LED Strip along 1st-floor balcony fascia
        CreatePavilionBox(pavRoot.transform, "MatchClock_LED_Housing", new Vector3(0f, f1Y - 0.02f, 8.78f), new Vector3(14.5f, 0.62f, 0.22f), tunnelDarkMat);
        CreatePavilionBox(pavRoot.transform, "MatchClock_LED_Strip", new Vector3(0f, f1Y - 0.02f, 8.91f), new Vector3(13.6f, 0.30f, 0.05f), ledClockMat);

        // =========================================================================
        // SECOND FLOOR (Y: 9.5 -> 14.4m): Broadcast Commentary Box & VIP Lounge
        // =========================================================================
        float f2Y = 9.5f;
        CreatePavilionBox(pavRoot.transform, "Floor2_FloorSlab", new Vector3(0f, f2Y, 4.0f), new Vector3(pavWidth + 1.2f, 0.42f, 9.4f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "Floor2_BackWall", new Vector3(0f, f2Y + 2.35f, 1.25f), new Vector3(pavWidth - 1.2f, 4.4f, 0.3f), interiorWallMat);

        // Broadcast Commentary Desk, Glowing Monitors & 2 Broadcast TV Cameras inside the center booth
        CreatePavilionBox(pavRoot.transform, "Commentary_Desk", new Vector3(0f, f2Y + 0.92f, 4.0f), new Vector3(12.5f, 0.85f, 1.1f), woodMat);
        for (int m = -2; m <= 2; m++)
        {
            CreatePavilionBox(pavRoot.transform, $"Commentary_Monitor_{m + 2}", new Vector3(m * 2.2f, f2Y + 1.62f, 4.15f), new Vector3(0.95f, 0.56f, 0.08f), monitorGlowMat);
        }
        float[] camX = { -7.8f, 7.8f };
        for (int c = 0; c < camX.Length; c++)
        {
            CreatePavilionBox(pavRoot.transform, $"BroadcastCam_Tripod_{c}", new Vector3(camX[c], f2Y + 0.95f, 4.2f), new Vector3(0.24f, 1.5f, 0.24f), frameMat);
            CreatePavilionBox(pavRoot.transform, $"BroadcastCam_Body_{c}", new Vector3(camX[c], f2Y + 1.85f, 4.45f), new Vector3(0.45f, 0.42f, 0.85f), tunnelDarkMat);
        }
        for (int l = -2; l <= 2; l++)
        {
            CreatePavilionBox(pavRoot.transform, $"Floor2_WarmLight_{l + 2}", new Vector3(l * 6.0f, f2Y + 4.35f, 3.1f), new Vector3(2.8f, 0.12f, 0.9f), warmLightMat);
        }

        // Angled Anti-Glare Broadcast Glass Booth (-10 deg outward tilt at top to prevent stadium floodlight glare)
        GameObject antiGlareGlass = GameObject.CreatePrimitive(PrimitiveType.Cube);
        antiGlareGlass.name = "Floor2_AngledAntiGlareGlass";
        antiGlareGlass.isStatic = true;
        antiGlareGlass.transform.SetParent(pavRoot.transform, false);
        antiGlareGlass.transform.localPosition = new Vector3(0f, f2Y + 2.35f, 5.15f);
        antiGlareGlass.transform.localRotation = Quaternion.Euler(-10f, 0f, 0f);
        antiGlareGlass.transform.localScale = new Vector3(pavWidth - 1.6f, 4.45f, 0.14f);
        antiGlareGlass.GetComponent<Renderer>().sharedMaterial = antiGlareGlassMat;
        SafeDestroy(antiGlareGlass.GetComponent<Collider>());

        CreatePavilionBox(pavRoot.transform, "Floor2_BalconyGlassRail", new Vector3(0f, f2Y + 0.78f, 8.62f), new Vector3(pavWidth + 0.9f, 1.15f, 0.08f), railingGlassMat);
        CreatePavilionBox(pavRoot.transform, "Floor2_BalconyTopBar", new Vector3(0f, f2Y + 1.36f, 8.62f), new Vector3(pavWidth + 0.95f, 0.08f, 0.10f), frameMat);

        // Vertical glass mullions on both floors
        for (int m = -5; m <= 5; m++)
        {
            CreatePavilionBox(pavRoot.transform, $"Floor1_Mullion_{m + 5}", new Vector3(m * 3.1f, f1Y + 2.35f, 4.95f), new Vector3(0.14f, 4.35f, 0.14f), frameMat);
            CreatePavilionBox(pavRoot.transform, $"Floor2_Mullion_{m + 5}", new Vector3(m * 3.1f, f2Y + 2.35f, 5.25f), new Vector3(0.14f, 4.35f, 0.14f), frameMat);
        }

        // 4. Crisp White Architectural Columns spanning all 3 floors along the front balcony line
        float[] columnX = { -16.8f, -10.2f, -4.6f, 4.6f, 10.2f, 16.8f };
        for (int c = 0; c < columnX.Length; c++)
        {
            CreatePavilionBox(pavRoot.transform, $"Pavilion_Column_{c}", new Vector3(columnX[c], 7.35f, 8.35f), new Vector3(0.55f, 14.7f, 0.55f), whiteConcreteMat);
        }

        // 5. Flat White Overhang Roof Slab + Sponsor Fascia Banner (cleanly beneath 22.8m steel truss roof, zero clipping)
        CreatePavilionBox(pavRoot.transform, "Pavilion_OverhangRoof", new Vector3(0f, 15.05f, 1.4f), new Vector3(pavWidth + 2.6f, 0.85f, pavDepth + 7.2f), whiteConcreteMat);
        CreatePavilionBox(pavRoot.transform, "Pavilion_SponsorFasciaBanner", new Vector3(0f, 15.10f, 8.88f), new Vector3(pavWidth + 2.4f, 0.95f, 0.22f), sponsorBannerMat != null ? sponsorBannerMat : frameMat);
    }

    private static void BuildSeatedDugoutTeammate(Transform parent, string name, Vector3 localPos, Material jerseyMat, Material skinMat, Material trouserMat, bool cheering)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;

        CreatePavilionBox(root.transform, "Torso", new Vector3(0f, 0.42f, 0f), new Vector3(0.36f, 0.52f, 0.22f), jerseyMat);
        CreatePavilionBox(root.transform, "Thighs", new Vector3(0f, 0.12f, 0.22f), new Vector3(0.34f, 0.16f, 0.44f), trouserMat);
        CreatePavilionBox(root.transform, "LowerLegs", new Vector3(0f, -0.14f, 0.40f), new Vector3(0.30f, 0.42f, 0.14f), trouserMat);

        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Head";
        head.transform.SetParent(root.transform, false);
        head.transform.localPosition = new Vector3(0f, 0.80f, 0.02f);
        head.transform.localScale = new Vector3(0.22f, 0.25f, 0.22f);
        head.GetComponent<Renderer>().sharedMaterial = skinMat;
        SafeDestroy(head.GetComponent<Collider>());

        float armY = cheering ? 0.82f : 0.46f;
        CreatePavilionBox(root.transform, "LeftArm", new Vector3(-0.24f, armY, 0.06f), new Vector3(0.11f, 0.38f, 0.11f), jerseyMat);
        CreatePavilionBox(root.transform, "RightArm", new Vector3(0.24f, armY, 0.06f), new Vector3(0.11f, 0.38f, 0.11f), jerseyMat);
    }

    private static Material CreateEmissiveStripMaterial(string matName, Color col, float emissionMult)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        Material mat = new Material(shader);
        mat.name = matName;
        Color hdr = col * emissionMult;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", hdr);
        mat.color = hdr;
        return mat;
    }

    private static void CreatePavilionBox(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name = name;
        obj.isStatic = true;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        obj.transform.localScale = localScale;
        obj.GetComponent<Renderer>().sharedMaterial = mat;
        SafeDestroy(obj.GetComponent<Collider>());
    }

    private static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    private static Material CreateTransparentGlassMaterial(string matName, Color col)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material mat = new Material(shader);
        mat.name = matName;
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        mat.color = col;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.92f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = 3000;
        return mat;
    }

    private void BuildJumbotrons(Transform parent, Material displayMat, Material frameMat)
    {
        GameObject screenRoot = new GameObject("Scoreboard_Jumbotrons");
        screenRoot.transform.SetParent(parent, false);

        // Main live scoreboard tucked cleanly under the right-hand upper roof (clear of roof lip)
        Vector3 mainPos = new Vector3(42f, 17.8f, PitchCenterZ + 55f);
        Quaternion mainRot = Quaternion.LookRotation(mainPos - new Vector3(0f, 1.7f, 1.22f));
        CreateJumbotron(screenRoot.transform, "Main_Scoreboard_Jumbotron", mainPos, mainRot, displayMat, frameMat);

        // Symmetrical left-hand upper roof screen (hosts VR CRICKET CONTROLS UI, clear of roof lip)
        Vector3 leftPos = new Vector3(-42f, 17.8f, PitchCenterZ + 55f);
        Quaternion leftRot = Quaternion.LookRotation(leftPos - new Vector3(0f, 1.7f, 1.22f));
        CreateJumbotron(screenRoot.transform, "Jumbotron_LeftWing", leftPos, leftRot, displayMat, frameMat);
    }

    private void CreateJumbotron(Transform parent, string name, Vector3 position, Quaternion rotation, Material displayMat, Material frameMat)
    {
        GameObject jumbotron = new GameObject(name);
        jumbotron.transform.SetParent(parent, false);
        jumbotron.transform.position = position;
        jumbotron.transform.rotation = rotation;

        GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frame.name = "Frame";
        frame.transform.SetParent(jumbotron.transform, false);
        frame.transform.localScale = new Vector3(22f, 11f, 1.2f);
        frame.GetComponent<Renderer>().sharedMaterial = frameMat;
        SafeDestroy(frame.GetComponent<Collider>());

        GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
        screen.name = "Screen_Face";
        screen.transform.SetParent(jumbotron.transform, false);
        screen.transform.localPosition = new Vector3(0f, 0f, -0.61f);
        screen.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        screen.transform.localScale = new Vector3(20f, 9.5f, 1f);
        screen.GetComponent<Renderer>().sharedMaterial = displayMat;
        SafeDestroy(screen.GetComponent<Collider>());
    }

    /// <summary>
    /// Four tall corner LED floodlight towers positioned symmetrically outside the roof canopy.
    /// </summary>
    private void BuildFourCornerFloodlights(Transform parent, Material steelMat, Material frameMat, Material emissiveLightMat)
    {
        _floodlightSpots.Clear();
        _floodlightBeams.Clear();
        _floodlightCellMats.Clear();
        GameObject lightTowersRoot = new GameObject("Floodlight_Towers");
        lightTowersRoot.transform.SetParent(parent, false);

        float cornerOffset = 76f;
        float towerHeight = 58f;
        Material whiteLatticeMat = CreateLitMaterial("Floodlight_WhiteLattice", new Color(0.92f, 0.93f, 0.95f), 0.35f, 0.35f);

        Vector3[] towerPositions = new Vector3[]
        {
            new Vector3( cornerOffset, 0f, PitchCenterZ + cornerOffset),
            new Vector3(-cornerOffset, 0f, PitchCenterZ + cornerOffset),
            new Vector3( cornerOffset, 0f, PitchCenterZ - cornerOffset),
            new Vector3(-cornerOffset, 0f, PitchCenterZ - cornerOffset)
        };

        for (int i = 0; i < towerPositions.Length; i++)
        {
            Vector3 basePos = towerPositions[i];
            Vector3 headPos = new Vector3(basePos.x, towerHeight, basePos.z);
            Vector3 lookTarget = new Vector3(0f, 0f, PitchCenterZ);

            GameObject tower = new GameObject($"Floodlight_Tower_{i + 1}");
            tower.transform.SetParent(lightTowersRoot.transform, false);

            // Tall slender steel mast
            GameObject pylon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pylon.name = "Pylon_Mast";
            pylon.transform.SetParent(tower.transform, false);
            pylon.transform.position = new Vector3(basePos.x, towerHeight * 0.5f, basePos.z);
            pylon.transform.localScale = new Vector3(1.5f, towerHeight * 0.5f, 1.5f);
            pylon.GetComponent<Renderer>().sharedMaterial = whiteLatticeMat;
            SafeDestroy(pylon.GetComponent<Collider>());

            // LED Head Bank Frame
            GameObject head = new GameObject("Head_Frame");
            head.transform.SetParent(tower.transform, false);
            head.transform.position = headPos;
            head.transform.rotation = Quaternion.LookRotation(lookTarget - headPos);

            GameObject chassis = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chassis.transform.SetParent(head.transform, false);
            chassis.transform.localScale = new Vector3(10.5f, 5.8f, 0.7f);
            chassis.GetComponent<Renderer>().sharedMaterial = frameMat;
            SafeDestroy(chassis.GetComponent<Collider>());

            GameObject lampFace = GameObject.CreatePrimitive(PrimitiveType.Quad);
            lampFace.name = "LampBacking_Dark";
            lampFace.transform.SetParent(head.transform, false);
            lampFace.transform.localPosition = new Vector3(0f, 0f, 0.36f);
            lampFace.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            lampFace.transform.localScale = new Vector3(9.9f, 5.3f, 1f);
            lampFace.GetComponent<Renderer>().sharedMaterial = frameMat;
            SafeDestroy(lampFace.GetComponent<Collider>());

            // FRONT-FACING 6x4 grid of blindingly bright white LED lamp cells (HDR unlit emissive).
            // NOTE: Unity Quads face -Z, so cells are rotated 180 deg to face the pitch (+Z); previously they were back-face culled = dark panels!
            Material cellMat = CreateUnlitHdrMaterial($"Floodlight_LED_Cell_{i + 1}", isNightMode ? Color.white * 9.0f : new Color(0.55f, 0.57f, 0.60f));
            _floodlightCellMats.Add(cellMat);
            const int cols = 6, rowsN = 4;
            float cellW = 9.6f / cols, cellH = 5.0f / rowsN;
            for (int cy = 0; cy < rowsN; cy++)
            {
                for (int cx = 0; cx < cols; cx++)
                {
                    GameObject cell = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    cell.name = $"LED_Cell_{cx}_{cy}";
                    cell.transform.SetParent(head.transform, false);
                    cell.transform.localPosition = new Vector3(-4.8f + cellW * (cx + 0.5f), -2.5f + cellH * (cy + 0.5f), 0.37f);
                    cell.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    cell.transform.localScale = new Vector3(cellW * 0.86f, cellH * 0.82f, 1f);
                    Renderer cr = cell.GetComponent<Renderer>();
                    cr.sharedMaterial = cellMat;
                    cr.shadowCastingMode = ShadowCastingMode.Off;
                    cr.receiveShadows = false;
                    SafeDestroy(cell.GetComponent<Collider>());
                }
            }

            // Soft additive volumetric light beam frustum streaming from the lamp face down to the pitch
            GameObject beam = new GameObject($"Floodlight_Beam_{i + 1}");
            beam.transform.SetParent(head.transform, false);
            beam.transform.localPosition = new Vector3(0f, 0f, 0.4f);
            float beamLen = Vector3.Distance(headPos, lookTarget) * 0.97f;
            beam.AddComponent<MeshFilter>().sharedMesh = BuildLightBeamMesh(4.6f, 2.6f, 24f, beamLen, 20);
            MeshRenderer bmr = beam.AddComponent<MeshRenderer>();
            bmr.sharedMaterial = GetOrCreateBeamMaterial();
            bmr.shadowCastingMode = ShadowCastingMode.Off;
            bmr.receiveShadows = false;
            beam.SetActive(isNightMode);
            _floodlightBeams.Add(beam);

            // High-Output Shadowless VR-Optimized Stadium Floodlight Spot Light aimed at pitch center
            GameObject spotObj = new GameObject($"Floodlight_Spot_{i + 1}");
            spotObj.transform.SetParent(head.transform, false);
            Light spot = spotObj.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1.0f, 0.992f, 0.973f); // #FFFDF8 broadcast white LEDs
            spot.range = 260f;
            spot.spotAngle = 85f;
            spot.innerSpotAngle = 62f;
            spot.intensity = 12000f; // URP punctual falloff is inverse-square: ~1.0+ at 100m, reaches the whole 70m turf
            spot.shadows = LightShadows.None; // Critical for locked 90 FPS VR performance
            spot.enabled = isNightMode;
            _floodlightSpots.Add(spot);
        }
    }

    private Material GetOrCreateBeamMaterial()
    {
        if (_beamMat != null) return _beamMat;

        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Legacy Shaders/Particles/Additive");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        _beamMat = new Material(sh) { name = "Floodlight_VolumetricBeam_Additive" };
        if (_beamMat.HasProperty("_Surface")) _beamMat.SetFloat("_Surface", 1f);          // Transparent
        if (_beamMat.HasProperty("_Blend")) _beamMat.SetFloat("_Blend", 2f);              // Additive
        if (_beamMat.HasProperty("_SrcBlend")) _beamMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (_beamMat.HasProperty("_DstBlend")) _beamMat.SetFloat("_DstBlend", (float)BlendMode.One);
        if (_beamMat.HasProperty("_ZWrite")) _beamMat.SetFloat("_ZWrite", 0f);
        if (_beamMat.HasProperty("_Cull")) _beamMat.SetFloat("_Cull", 0f);                // Visible from inside & outside
        _beamMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        _beamMat.EnableKeyword("_ALPHABLEND_ON");
        _beamMat.SetOverrideTag("RenderType", "Transparent");
        _beamMat.renderQueue = (int)RenderQueue.Transparent + 5;

        Color beamCol = new Color(0.91f, 0.953f, 1.0f, 1f); // #E8F3FF
        if (_beamMat.HasProperty("_BaseColor")) _beamMat.SetColor("_BaseColor", beamCol);
        if (_beamMat.HasProperty("_TintColor")) _beamMat.SetColor("_TintColor", beamCol);
        _beamMat.color = beamCol;
        return _beamMat;
    }

    /// <summary>
    /// Tapered open frustum along local +Z. Vertex-color alpha: 0.08 at the bulbs, fading to 0.0 at the pitch end
    /// and softly fading at the silhouette edges (double-sided so it reads from inside the beam too).
    /// </summary>
    private static Mesh BuildLightBeamMesh(float startRadiusX, float startRadiusY, float endRadius, float length, int radialSegs)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        int rings = 6;

        for (int r = 0; r <= rings; r++)
        {
            float t = (float)r / rings;
            float rx = Mathf.Lerp(startRadiusX, endRadius, t);
            float ry = Mathf.Lerp(startRadiusY, endRadius, t);
            float alpha = Mathf.Lerp(0.08f, 0.0f, Mathf.SmoothStep(0f, 1f, t));
            for (int s = 0; s <= radialSegs; s++)
            {
                float ang = ((float)s / radialSegs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(ang) * rx, Mathf.Sin(ang) * ry, t * length));
                cols.Add(new Color(1f, 1f, 1f, alpha));
            }
        }

        int stride = radialSegs + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < radialSegs; s++)
            {
                int a = r * stride + s, b = (r + 1) * stride + s, c = b + 1, d = a + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(a); tris.Add(c); tris.Add(d);
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }
        }

        Mesh m = new Mesh();
        m.SetVertices(verts);
        m.SetColors(cols);
        m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }

    private static Material CreateUnlitHdrMaterial(string name, Color hdrColor)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        Material mat = new Material(sh) { name = name };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", hdrColor);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", hdrColor);
        mat.color = hdrColor;
        return mat;
    }

    /// <summary>
    /// Global Volume Bloom (Threshold 1.0, Intensity 0.6, Scatter 0.7) so HDR floodlight cells get a natural halo/glare.
    /// </summary>
    private void UpdateBloomForMode(bool night)
    {
        if (_bloomVolume == null)
        {
            GameObject volObj = new GameObject("Night_Bloom_GlobalVolume");
            volObj.transform.SetParent(transform, false);
            _bloomVolume = volObj.AddComponent<UnityEngine.Rendering.Volume>();
            _bloomVolume.isGlobal = true;
            _bloomVolume.priority = 10f;

            UnityEngine.Rendering.VolumeProfile profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
            _bloom = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
            _bloom.threshold.Override(1.0f);
            _bloom.intensity.Override(0.6f);
            _bloom.scatter.Override(0.7f);
            _bloomVolume.sharedProfile = profile;
        }
        _bloomVolume.weight = night ? 1f : 0f;

        // Make sure post-processing is enabled on the player's XR / main camera
        Camera cam = Camera.main;
        if (cam != null)
        {
            var uacd = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (uacd != null) uacd.renderPostProcessing = true;
        }
    }

    private void ConfigureAfternoonLighting(Transform parent)
    {
        // Align any pre-existing scene Directional Light so there is a single crisp afternoon sun
        Light[] existingLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
        Light primarySun = null;
        foreach (Light l in existingLights)
        {
            if (l.type == LightType.Directional)
            {
                if (primarySun == null)
                {
                    primarySun = l;
                }
                else
                {
                    l.enabled = false;
                }
            }
        }

        if (primarySun == null)
        {
            GameObject sunObj = new GameObject("Afternoon_Sun_DirectionalLight");
            sunObj.transform.SetParent(parent, false);
            primarySun = sunObj.AddComponent<Light>();
            primarySun.type = LightType.Directional;
        }

        _primarySunLight = primarySun;
        primarySun.transform.rotation = Quaternion.Euler(44f, -38f, 0f);
        SetNightMode(isNightMode);
    }

    // -------------------------------------------------------------------------
    // Procedural PBR Textures (Zero external asset dependencies, crisp in VR)
    // -------------------------------------------------------------------------

    private Texture2D GenerateMowedGrassTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.anisoLevel = 8;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float n1 = Mathf.PerlinNoise(x * 0.12f, y * 0.12f);
                float n2 = Mathf.PerlinNoise(x * 0.45f + 13.7f, y * 0.45f + 7.3f);
                float blade = 0.86f + (n1 * 0.14f) + ((n2 - 0.5f) * 0.10f);
                tex.SetPixel(x, y, new Color(blade * 0.96f, blade, blade * 0.94f, 1f));
            }
        }
        tex.Apply(true);
        return tex;
    }

    private Texture2D GenerateClayPitchTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.anisoLevel = 4;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float n = Mathf.PerlinNoise(x * 0.08f, y * 0.08f);
                float grain = Mathf.PerlinNoise(x * 0.35f + 5f, y * 0.35f + 9f);
                float v = 0.88f + n * 0.10f + (grain - 0.5f) * 0.08f;
                tex.SetPixel(x, y, new Color(v, v * 0.98f, v * 0.92f, 1f));
            }
        }
        tex.Apply(true);
        return tex;
    }

    /// <summary>
    /// Generates crisp rows of patterned green, blue, and white stadium seats
    /// separated by clean white concrete stair aisles.
    /// </summary>
    private Texture2D GenerateSeatTierTexture(int width, int height)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.anisoLevel = 8;

        Color concreteStep = new Color(0.84f, 0.86f, 0.86f);
        Color aisleWhite = new Color(0.92f, 0.93f, 0.92f);
        Color seatGreen = new Color(0.10f, 0.66f, 0.36f);
        Color seatTeal = new Color(0.08f, 0.56f, 0.48f);
        Color seatBlue = new Color(0.12f, 0.44f, 0.78f);
        Color seatWhite = new Color(0.94f, 0.95f, 0.96f);

        int rows = 14;
        int seatsPerRow = 32;

        for (int y = 0; y < height; y++)
        {
            float rowF = (float)y / height * rows;
            float rowFrac = rowF - Mathf.Floor(rowF);
            int rowIdx = Mathf.FloorToInt(rowF);

            for (int x = 0; x < width; x++)
            {
                float colF = (float)x / width * seatsPerRow;
                int colIdx = Mathf.FloorToInt(colF);
                float colFrac = colF - colIdx;

                // White concrete stair aisles at the left & right edges of each bay
                if (colIdx == 0 || colIdx == seatsPerRow - 1)
                {
                    float stepShade = (rowFrac < 0.25f) ? 0.88f : 1.0f;
                    tex.SetPixel(x, y, aisleWhite * stepShade);
                    continue;
                }

                // Concrete walkway/riser between rows
                if (rowFrac < 0.28f || colFrac < 0.14f || colFrac > 0.86f)
                {
                    tex.SetPixel(x, y, concreteStep * (rowFrac < 0.15f ? 0.82f : 1.0f));
                    continue;
                }

                // Patterned green, blue, and white seat mosaic matching the reference stadium
                int wave = (colIdx * 3 + rowIdx * 2) % 11;
                Color seatColor;
                if (wave == 0 || wave == 5)
                    seatColor = seatWhite;
                else if (wave == 2 || wave == 3 || wave == 8)
                    seatColor = seatBlue;
                else if (wave == 4 || wave == 9)
                    seatColor = seatTeal;
                else
                    seatColor = seatGreen;

                // Subtle seat backrest shading
                float shade = Mathf.Lerp(0.76f, 1.04f, (rowFrac - 0.28f) / 0.72f);
                tex.SetPixel(x, y, seatColor * shade);
            }
        }
        tex.Apply(true);
        return tex;
    }

    private Texture2D GenerateMidTierBannerTexture(int width, int height)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.anisoLevel = 8;

        Color[] panelBgs =
        {
            new Color(0.95f, 0.96f, 0.98f), // Crisp White/Blue panel
            new Color(0.08f, 0.56f, 0.30f), // Vibrant Emerald Green panel
            new Color(0.84f, 0.14f, 0.14f), // Bright Red panel
            new Color(0.96f, 0.96f, 0.94f)  // Clean White/Gold panel
        };
        Color[] accentColors =
        {
            new Color(0.08f, 0.24f, 0.62f), // Deep Navy Blue accent
            new Color(0.98f, 0.84f, 0.16f), // Bright Gold accent
            new Color(0.98f, 0.98f, 0.98f), // Crisp White accent
            new Color(0.88f, 0.56f, 0.10f)  // Amber Gold accent
        };

        int panels = 4;
        int panelW = width / panels;

        for (int y = 0; y < height; y++)
        {
            float v = (float)y / height;
            for (int x = 0; x < width; x++)
            {
                int p = Mathf.Clamp(x / panelW, 0, panels - 1);
                float u = (float)(x % panelW) / panelW;

                Color c = panelBgs[p];
                // Clean top/bottom trim border
                if (v < 0.08f || v > 0.92f || u < 0.015f || u > 0.985f)
                {
                    c = new Color(0.82f, 0.84f, 0.86f);
                }
                else
                {
                    // Stylized bold graphic sponsor emblem bars in center of each panel
                    bool inBar = v > 0.34f && v < 0.66f && u > 0.22f && u < 0.78f;
                    bool isGap = ((int)(u * 26f) % 4) == 0;
                    if (inBar && !isGap)
                    {
                        c = accentColors[p];
                    }
                    else if (u > 0.07f && u < 0.16f && v > 0.28f && v < 0.72f)
                    {
                        c = accentColors[p];
                    }
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply(true);
        return tex;
    }

    private Texture2D GeneratePerimeterLedTexture(int width, int height)
    {
        Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.anisoLevel = 8;

        for (int y = 0; y < height; y++)
        {
            float v = (float)y / height;
            for (int x = 0; x < width; x++)
            {
                float u = (float)x / width;
                int seg = Mathf.FloorToInt(u * 4f);

                Color bg = (seg == 0) ? new Color(0.10f, 0.12f, 0.15f)
                         : (seg == 1) ? new Color(0.08f, 0.42f, 0.22f)
                         : (seg == 2) ? new Color(0.76f, 0.14f, 0.14f)
                                      : new Color(0.92f, 0.94f, 0.96f);

                Color fg = (seg == 3) ? new Color(0.08f, 0.24f, 0.58f) : new Color(0.95f, 0.96f, 0.98f);

                float localU = (u * 4f) - seg;
                bool stripe = v > 0.32f && v < 0.68f && localU > 0.18f && localU < 0.82f && ((int)(localU * 18f) % 3 != 0);
                Color c = (v < 0.10f || v > 0.90f) ? new Color(0.12f, 0.14f, 0.16f) : (stripe ? fg : bg);
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply(true);
        return tex;
    }

    // -------------------------------------------------------------------------
    // Procedural Mesh & Material Helpers
    // -------------------------------------------------------------------------

    private Mesh GenerateRingMesh(float innerRadius, float outerRadius, int segments, float yOffset)
    {
        Mesh mesh = new Mesh();
        int vertCount = (segments + 1) * 2;
        Vector3[] vertices = new Vector3[vertCount];
        Vector2[] uvs = new Vector2[vertCount];
        int[] triangles = new int[segments * 6];

        float angleStep = (2f * Mathf.PI) / segments;
        int t = 0;

        for (int i = 0; i <= segments; i++)
        {
            float angle = i * angleStep;
            float cos = Mathf.Cos(angle);
            float sin = Mathf.Sin(angle);

            int vInner = i * 2;
            int vOuter = i * 2 + 1;

            vertices[vInner] = new Vector3(sin * innerRadius, yOffset, PitchCenterZ + cos * innerRadius);
            vertices[vOuter] = new Vector3(sin * outerRadius, yOffset, PitchCenterZ + cos * outerRadius);

            uvs[vInner] = new Vector2((float)i / segments, 0f);
            uvs[vOuter] = new Vector2((float)i / segments, 1f);

            if (i < segments)
            {
                triangles[t++] = vInner;
                triangles[t++] = vOuter;
                triangles[t++] = vInner + 2;

                triangles[t++] = vOuter;
                triangles[t++] = vOuter + 2;
                triangles[t++] = vInner + 2;
            }
        }

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private Mesh GenerateInvertedDomeMesh(float radius, float height, int lonSegments, int latSegments)
    {
        Mesh mesh = new Mesh();
        int vertCount = (lonSegments + 1) * (latSegments + 1);
        Vector3[] vertices = new Vector3[vertCount];
        Vector2[] uvs = new Vector2[vertCount];
        int[] triangles = new int[lonSegments * latSegments * 6];

        int v = 0;
        int t = 0;

        for (int lat = 0; lat <= latSegments; lat++)
        {
            float vNorm = (float)lat / latSegments;
            float phi = vNorm * Mathf.PI * 0.5f;

            float y = Mathf.Sin(phi) * height;
            float r = Mathf.Cos(phi) * radius;

            for (int lon = 0; lon <= lonSegments; lon++)
            {
                float uNorm = (float)lon / lonSegments;
                float theta = uNorm * Mathf.PI * 2f;

                float x = Mathf.Sin(theta) * r;
                float z = Mathf.Cos(theta) * r;

                vertices[v] = new Vector3(x, y - 5f, z);
                uvs[v] = new Vector2(uNorm, vNorm);
                v++;
            }
        }

        for (int lat = 0; lat < latSegments; lat++)
        {
            for (int lon = 0; lon < lonSegments; lon++)
            {
                int current = lat * (lonSegments + 1) + lon;
                int next = current + lonSegments + 1;

                triangles[t++] = current;
                triangles[t++] = next;
                triangles[t++] = current + 1;

                triangles[t++] = next;
                triangles[t++] = next + 1;
                triangles[t++] = current + 1;
            }
        }

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        return mesh;
    }

    private Material CreateLitMaterial(string name, Color color, float smoothness, float metallic = 0f)
    {
        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader == null) litShader = Shader.Find("Standard");

        Material mat = new Material(litShader);
        mat.name = name;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        mat.color = color;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        return mat;
    }

    private Material CreateTexturedLitMaterial(string name, Color tint, Texture2D tex, Vector2 tiling, float smoothness)
    {
        Material mat = CreateLitMaterial(name, tint, smoothness);
        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tex);
                mat.SetTextureScale("_BaseMap", tiling);
            }
            mat.mainTexture = tex;
            mat.mainTextureScale = tiling;
        }
        return mat;
    }

    private Material CreateEmissiveMaterial(string name, Color baseColor, Color emissiveColor)
    {
        Material mat = CreateLitMaterial(name, baseColor, 0.35f);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissiveColor);
        }
        return mat;
    }

    private Material CreateTexturedEmissiveMaterial(string name, Color tint, Texture2D tex, Color emissiveColor, float smoothness)
    {
        Material mat = CreateTexturedLitMaterial(name, tint, tex, Vector2.one, smoothness);
        if (mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissiveColor);
            if (mat.HasProperty("_EmissionMap") && tex != null)
            {
                mat.SetTexture("_EmissionMap", tex);
            }
        }
        return mat;
    }
}
