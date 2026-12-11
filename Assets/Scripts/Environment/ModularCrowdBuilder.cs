using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds a VR-optimized, GPU-instanced low-poly 3D seated stadium crowd (~87% seat occupancy)
/// using a single shared color-palette texture atlas on Universal Render Pipeline/Lit:
/// - Zero Unity primitives: sculpted low-poly human silhouettes (head, hair/cap, torso, arms, seated legs)
/// - Vibrant crowd clothing diversity (white, sky-blue, royal-blue, yellow, red, green, orange)
/// - Generates both SeatedIdle and HandsUpCheer combined section meshes for instant standing ovations
/// - ShadowCastingMode.Off, receiveShadows = false, enableInstancing = true, and LODGroup culling
/// </summary>
public static class ModularCrowdBuilder
{
    public struct CrowdSectionAssets
    {
        public Mesh seatedIdleMesh;
        public Mesh handsUpCheerMesh;
        public Material crowdAtlasMat;
    }

    // Atlas layout: 8 columns x 4 rows (32 vibrant swatches)
    // Row 0: Shirts (White, SkyBlue, RoyalBlue, Yellow, Red, Green, Orange, Navy)
    // Row 1: Trousers (Denim, Charcoal, Khaki, Navy, LightGrey, Black, Slate, White)
    // Row 2: Skin Tones (8 natural diverse skin tones)
    // Row 3: Hair & Caps (Black, DarkBrown, Brown, Auburn, Blonde, BlueCap, RedCap, WhiteCap)
    private const int AtlasCols = 8;
    private const int AtlasRows = 4;

    public static CrowdSectionAssets CreateCrowdSectionAssets(
        float sectionWidth,
        int rowCount,
        int seatsPerRow,
        float rowRise,
        float rowRun,
        float stairWidth,
        int seedOffset)
    {
        var assets = new CrowdSectionAssets();
        Texture2D atlasTex = GenerateCrowdColorAtlas();
        assets.crowdAtlasMat = CreateInstancedAtlasMat("Stadium_LowPolyCrowd_AtlasMat", atlasTex);

        assets.seatedIdleMesh = BuildCrowdMesh(sectionWidth, rowCount, seatsPerRow, rowRise, rowRun, stairWidth, seedOffset, false);
        assets.handsUpCheerMesh = BuildCrowdMesh(sectionWidth, rowCount, seatsPerRow, rowRise, rowRun, stairWidth, seedOffset, true);
        return assets;
    }

    public static StadiumCrowdSection InstantiateCrowdSection(
        Transform parent,
        string name,
        Vector3 position,
        Quaternion rotation,
        CrowdSectionAssets assets)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.position = position;
        root.transform.rotation = rotation;

        GameObject idleObj = new GameObject("Crowd_SeatedIdle");
        idleObj.transform.SetParent(root.transform, false);
        idleObj.AddComponent<MeshFilter>().sharedMesh = assets.seatedIdleMesh;
        MeshRenderer idleMr = idleObj.AddComponent<MeshRenderer>();
        idleMr.sharedMaterial = assets.crowdAtlasMat;
        idleMr.shadowCastingMode = ShadowCastingMode.Off;
        idleMr.receiveShadows = false;

        GameObject cheerObj = new GameObject("Crowd_HandsUpCheer");
        cheerObj.transform.SetParent(root.transform, false);
        cheerObj.AddComponent<MeshFilter>().sharedMesh = assets.handsUpCheerMesh;
        MeshRenderer cheerMr = cheerObj.AddComponent<MeshRenderer>();
        cheerMr.sharedMaterial = assets.crowdAtlasMat;
        cheerMr.shadowCastingMode = ShadowCastingMode.Off;
        cheerMr.receiveShadows = false;
        cheerObj.SetActive(false);

        // LODGroup for VR performance: renders full crowd across the stadium, culls cleanly at extreme distance
        LODGroup lod = root.AddComponent<LODGroup>();
        lod.SetLODs(new LOD[]
        {
            new LOD(0.015f, new Renderer[] { idleMr, cheerMr })
        });
        lod.RecalculateBounds();

        StadiumCrowdSection section = root.AddComponent<StadiumCrowdSection>();
        section.idleVisual = idleObj;
        section.cheerVisual = cheerObj;
        return section;
    }

    private static Mesh BuildCrowdMesh(
        float width,
        int rows,
        int seatsPerRow,
        float rowRise,
        float rowRun,
        float stairW,
        int seedOffset,
        bool handsUpCheer)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        float halfW = width * 0.5f;
        float xStart = -halfW + stairW + 0.42f;
        float xEnd = halfW - 0.42f;
        float usableW = Mathf.Max(1f, xEnd - xStart);
        float seatStep = seatsPerRow > 1 ? usableW / (seatsPerRow - 1) : 0f;

        System.Random rng = new System.Random(1337 + seedOffset * 97);

        for (int r = 0; r < rows; r++)
        {
            float riserTopY = 0.60f + (r + 1) * rowRise;
            float seatBaseZ = rowRun + r * rowRun + rowRun * 0.42f;

            for (int c = 0; c < seatsPerRow; c++)
            {
                // ~87% occupancy so ~13% of bright-blue stadium seats remain naturally visible!
                if (rng.NextDouble() > 0.87) continue;

                float sx = xStart + c * seatStep + (float)(rng.NextDouble() - 0.5) * 0.05f;
                float scale = 0.90f + (float)rng.NextDouble() * 0.18f;
                int shirtCol = rng.Next(0, AtlasCols);
                int pantCol = rng.Next(0, AtlasCols);
                int skinCol = rng.Next(0, AtlasCols);
                int hairCol = rng.Next(0, AtlasCols);

                // In HandsUpCheer pose, ~75% stand up & throw both arms skyward, ~25% clap seated
                bool cheerPose = handsUpCheer && (rng.NextDouble() < 0.78);
                Vector3 basePos = new Vector3(sx, riserTopY + (cheerPose ? 0.22f : 0.04f), seatBaseZ);

                AppendLowPolySpectator(verts, uvs, tris, basePos, scale, shirtCol, pantCol, skinCol, hairCol, cheerPose);
            }
        }

        Mesh m = new Mesh();
        m.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>
    /// Appends a stylized low-poly seated/cheering spectator facing -Z (toward the pitch).
    /// </summary>
    private static void AppendLowPolySpectator(
        List<Vector3> verts,
        List<Vector2> uvs,
        List<int> tris,
        Vector3 origin,
        float s,
        int shirtIdx,
        int pantIdx,
        int skinIdx,
        int hairIdx,
        bool handsUp)
    {
        Vector2 uvShirt = GetAtlasUV(shirtIdx, 0);
        Vector2 uvPants = GetAtlasUV(pantIdx, 1);
        Vector2 uvSkin = GetAtlasUV(skinIdx, 2);
        Vector2 uvHair = GetAtlasUV(hairIdx, 3);

        // 1. Seated Thighs & Lower Legs (facing -Z)
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3(-0.09f * s, 0.06f * s, -0.10f * s), 0.11f * s, 0.09f * s, 0.10f * s, 0.28f * s, uvPants);
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3( 0.09f * s, 0.06f * s, -0.10f * s), 0.11f * s, 0.09f * s, 0.10f * s, 0.28f * s, uvPants);
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3(-0.09f * s, -0.14f * s, -0.24f * s), 0.09f * s, 0.07f * s, 0.34f * s, 0.09f * s, uvPants);
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3( 0.09f * s, -0.14f * s, -0.24f * s), 0.09f * s, 0.07f * s, 0.34f * s, 0.09f * s, uvPants);

        // 2. Tapered Athletic Torso (T-shirt / Jersey)
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3(0f, 0.34f * s, 0.06f * s), 0.26f * s, 0.35f * s, 0.44f * s, 0.18f * s, uvShirt);

        // 3. Head & Hair / Cap
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3(0f, 0.67f * s, 0.05f * s), 0.14f * s, 0.16f * s, 0.18f * s, 0.16f * s, uvSkin);
        AddTaperedPrism(verts, uvs, tris, origin + new Vector3(0f, 0.77f * s, 0.05f * s), 0.165f * s, 0.12f * s, 0.08f * s, 0.17f * s, uvHair);

        // 4. Arms: Either resting/clapping forward (Idle) OR raised high overhead (HandsUpCheer!)
        if (handsUp)
        {
            // Both arms raised high overhead in celebration!
            AddTaperedPrism(verts, uvs, tris, origin + new Vector3(-0.22f * s, 0.72f * s, 0.02f * s), 0.08f * s, 0.065f * s, 0.42f * s, 0.08f * s, uvSkin);
            AddTaperedPrism(verts, uvs, tris, origin + new Vector3( 0.22f * s, 0.72f * s, 0.02f * s), 0.08f * s, 0.065f * s, 0.42f * s, 0.08f * s, uvSkin);
        }
        else
        {
            // Seated relaxed / clapping arms
            AddTaperedPrism(verts, uvs, tris, origin + new Vector3(-0.20f * s, 0.34f * s, 0.00f * s), 0.08f * s, 0.07f * s, 0.30f * s, 0.09f * s, uvShirt);
            AddTaperedPrism(verts, uvs, tris, origin + new Vector3( 0.20f * s, 0.34f * s, 0.00f * s), 0.08f * s, 0.07f * s, 0.30f * s, 0.09f * s, uvShirt);
        }
    }

    private static void AddTaperedPrism(
        List<Vector3> verts,
        List<Vector2> uvs,
        List<int> tris,
        Vector3 center,
        float bottomW,
        float topW,
        float height,
        float depth,
        Vector2 uv)
    {
        float hbw = bottomW * 0.5f;
        float htw = topW * 0.5f;
        float hh = height * 0.5f;
        float hd = depth * 0.5f;

        Vector3[] c =
        {
            center + new Vector3(-hbw, -hh, -hd),
            center + new Vector3( hbw, -hh, -hd),
            center + new Vector3( htw,  hh, -hd),
            center + new Vector3(-htw,  hh, -hd),
            center + new Vector3(-hbw, -hh,  hd),
            center + new Vector3( hbw, -hh,  hd),
            center + new Vector3( htw,  hh,  hd),
            center + new Vector3(-htw,  hh,  hd)
        };

        AddFlatQuad(verts, uvs, tris, c[0], c[3], c[2], c[1], uv); // Front
        AddFlatQuad(verts, uvs, tris, c[5], c[6], c[7], c[4], uv); // Back
        AddFlatQuad(verts, uvs, tris, c[3], c[7], c[6], c[2], uv); // Top
        AddFlatQuad(verts, uvs, tris, c[4], c[7], c[3], c[0], uv); // Left
        AddFlatQuad(verts, uvs, tris, c[1], c[2], c[6], c[5], uv); // Right
    }

    private static void AddFlatQuad(List<Vector3> verts, List<Vector2> uvs, List<int> tris,
        Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector2 uv)
    {
        int i = verts.Count;
        verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
        uvs.Add(uv); uvs.Add(uv); uvs.Add(uv); uvs.Add(uv);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
        tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
    }

    private static Vector2 GetAtlasUV(int col, int row)
    {
        return new Vector2((col + 0.5f) / AtlasCols, (row + 0.5f) / AtlasRows);
    }

    private static Texture2D GenerateCrowdColorAtlas()
    {
        int cell = 16;
        Texture2D tex = new Texture2D(AtlasCols * cell, AtlasRows * cell, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;

        Color[,] palette = new Color[AtlasRows, AtlasCols]
        {
            // Row 0: Vibrant Spectator Shirts & Cricket Jerseys
            {
                new Color(0.95f, 0.96f, 0.97f), // Crisp White
                new Color(0.24f, 0.66f, 0.96f), // Sky Blue
                new Color(0.12f, 0.32f, 0.84f), // Royal Blue
                new Color(0.96f, 0.80f, 0.14f), // Bright Yellow
                new Color(0.88f, 0.18f, 0.20f), // Vibrant Red
                new Color(0.16f, 0.68f, 0.30f), // Emerald Green
                new Color(0.96f, 0.48f, 0.12f), // Bright Orange
                new Color(0.14f, 0.22f, 0.42f)  // Navy Blue
            },
            // Row 1: Trousers & Jeans
            {
                new Color(0.18f, 0.28f, 0.46f),
                new Color(0.20f, 0.22f, 0.25f),
                new Color(0.68f, 0.62f, 0.50f),
                new Color(0.12f, 0.18f, 0.34f),
                new Color(0.45f, 0.48f, 0.52f),
                new Color(0.14f, 0.14f, 0.16f),
                new Color(0.28f, 0.34f, 0.42f),
                new Color(0.86f, 0.87f, 0.88f)
            },
            // Row 2: Diverse Natural Skin Tones
            {
                new Color(0.86f, 0.70f, 0.58f),
                new Color(0.78f, 0.58f, 0.44f),
                new Color(0.72f, 0.50f, 0.36f),
                new Color(0.64f, 0.44f, 0.31f),
                new Color(0.52f, 0.34f, 0.24f),
                new Color(0.40f, 0.26f, 0.18f),
                new Color(0.82f, 0.64f, 0.50f),
                new Color(0.68f, 0.48f, 0.35f)
            },
            // Row 3: Hair & Sun Caps
            {
                new Color(0.08f, 0.07f, 0.07f),
                new Color(0.18f, 0.12f, 0.08f),
                new Color(0.28f, 0.19f, 0.12f),
                new Color(0.45f, 0.28f, 0.15f),
                new Color(0.72f, 0.60f, 0.38f),
                new Color(0.10f, 0.36f, 0.82f), // Blue Cap
                new Color(0.84f, 0.16f, 0.18f), // Red Cap
                new Color(0.94f, 0.95f, 0.96f)  // White Cap
            }
        };

        for (int r = 0; r < AtlasRows; r++)
        {
            for (int c = 0; c < AtlasCols; c++)
            {
                Color col = palette[r, c];
                for (int py = 0; py < cell; py++)
                {
                    for (int px = 0; px < cell; px++)
                    {
                        tex.SetPixel(c * cell + px, r * cell + py, col);
                    }
                }
            }
        }
        tex.Apply(false);
        return tex;
    }

    private static Material CreateInstancedAtlasMat(string name, Texture2D atlas)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        Material mat = new Material(shader);
        mat.name = name;
        mat.enableInstancing = true;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        mat.color = Color.white;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlas);
        mat.mainTexture = atlas;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.16f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
        return mat;
    }
}

/// <summary>
/// Lightweight animation driver for each stadium crowd section:
/// subtle breathing/clapping motion in Idle, and full HandsUpCheer standing ovation on 4s, 6s, and Wickets!
/// </summary>
public class StadiumCrowdSection : MonoBehaviour
{
    public GameObject idleVisual;
    public GameObject cheerVisual;

    private float _phaseOffset;
    private float _cheerTimer = 0f;
    private float _idleUpdateTimer = 0f;

    private void Awake()
    {
        _phaseOffset = Random.Range(0f, Mathf.PI * 2f);
        _idleUpdateTimer = Random.Range(0f, 0.06f);
    }

    public void TriggerCheer(float durationSeconds)
    {
        _cheerTimer = Mathf.Max(_cheerTimer, durationSeconds);
        if (idleVisual != null) idleVisual.SetActive(false);
        if (cheerVisual != null) cheerVisual.SetActive(true);
    }

    private void Update()
    {
        if (_cheerTimer > 0f)
        {
            _cheerTimer -= Time.deltaTime;
            if (cheerVisual != null)
            {
                float hop = Mathf.Abs(Mathf.Sin(Time.time * 8.5f + _phaseOffset)) * 0.12f;
                cheerVisual.transform.localPosition = new Vector3(0f, hop, 0f);
            }
            if (_cheerTimer <= 0f)
            {
                if (cheerVisual != null)
                {
                    cheerVisual.transform.localPosition = Vector3.zero;
                    cheerVisual.SetActive(false);
                }
                if (idleVisual != null) idleVisual.SetActive(true);
            }
        }
        else if (idleVisual != null && idleVisual.activeInHierarchy)
        {
            // Throttled subtle breathing / seated clapping rhythm (zero Animator overhead)
            _idleUpdateTimer += Time.deltaTime;
            if (_idleUpdateTimer < 0.06f) return;
            _idleUpdateTimer = 0f;
            float breathe = Mathf.Sin(Time.time * 2.4f + _phaseOffset) * 0.015f;
            idleVisual.transform.localPosition = new Vector3(0f, breathe, 0f);
        }
    }
}
