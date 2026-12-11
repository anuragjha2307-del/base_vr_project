using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds a sculpted, real-world English Willow cricket bat (flat face, raised back spine,
/// sloped shoulders, natural willow wood grain + black/gold stickers, and ribbed teal rubber grip).
/// Preserves existing physics colliders on Blade and Handle.
/// </summary>
public static class CricketBatVisualBuilder
{
    private static Material _cachedBladeMat;
    private static Material _cachedGripMat;
    private static Material _cachedGloveWhiteMat;
    private static Material _cachedGloveNavyMat;
    private static Material _cachedGloveGoldMat;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticCache()
    {
        _cachedBladeMat = null;
        _cachedGripMat = null;
        _cachedGloveWhiteMat = null;
        _cachedGloveNavyMat = null;
        _cachedGloveGoldMat = null;
    }

    public static void ApplyRealisticBatVisuals(Transform batRoot)
    {
        if (batRoot == null) return;

        // Hide primitive cube/cylinder renderers while keeping their BoxCollider / CapsuleCollider intact
        Transform oldBlade = batRoot.Find("Blade");
        if (oldBlade != null)
        {
            MeshRenderer mr = oldBlade.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;
        }

        Transform oldHandle = batRoot.Find("Handle");
        if (oldHandle != null)
        {
            MeshRenderer mr = oldHandle.GetComponent<MeshRenderer>();
            if (mr != null) mr.enabled = false;
        }

        Transform existingVisuals = batRoot.Find("Bat_RealVisuals");
        if (existingVisuals != null) Object.Destroy(existingVisuals.gameObject);

        GameObject visualsRoot = new GameObject("Bat_RealVisuals");
        visualsRoot.transform.SetParent(batRoot, false);
        // Flip 180 deg around local Y-axis (shaft axis) so +Z = Flat Willow Hitting Face (bowler-facing)
        // and -Z = Raised V-Shaped Spine with Stickers (keeper-facing)
        visualsRoot.transform.localEulerAngles = new Vector3(0f, 180f, 0f);

        // 1. Sculpted English Willow Blade
        GameObject bladeVisual = new GameObject("WillowBlade_Mesh");
        bladeVisual.transform.SetParent(visualsRoot.transform, false);
        bladeVisual.AddComponent<MeshFilter>().sharedMesh = BuildSculptedBladeMesh();
        bladeVisual.AddComponent<MeshRenderer>().sharedMaterial = GetOrCreateBladeMaterial();

        // 2. Ribbed Teal Rubber Grip Handle + Knob
        GameObject gripVisual = new GameObject("TealGrip_Mesh");
        gripVisual.transform.SetParent(visualsRoot.transform, false);
        gripVisual.AddComponent<MeshFilter>().sharedMesh = BuildHandleGripMesh();
        gripVisual.AddComponent<MeshRenderer>().sharedMaterial = GetOrCreateGripMaterial();
    }

    private static Mesh BuildSculptedBladeMesh()
    {
        // Cross-sections from toe (y = 0.00) to shoulder/splice (y = 0.60)
        // Profile points around perimeter: front-left, front-center, front-right, back-right, spine-peak, back-left
        var slices = new (float y, float halfW, float frontZ, float edgeZ, float spineZ)[]
        {
            (0.000f, 0.052f, -0.015f, 0.002f, 0.012f), // Wide rounded toe tip
            (0.018f, 0.068f, -0.020f, 0.005f, 0.020f), // Toe curve
            (0.060f, 0.072f, -0.020f, 0.008f, 0.030f), // Lower blade (14.4cm wide)
            (0.160f, 0.072f, -0.020f, 0.010f, 0.040f), // Lower sweet spot
            (0.250f, 0.072f, -0.020f, 0.011f, 0.044f), // Peak spine / sweet spot
            (0.380f, 0.072f, -0.020f, 0.010f, 0.036f), // Upper sweet spot
            (0.535f, 0.070f, -0.020f, 0.008f, 0.026f), // Broad top of blade
            (0.575f, 0.042f, -0.018f, 0.004f, 0.018f), // Shoulder taper
            (0.600f, 0.020f, -0.016f, 0.002f, 0.016f)  // Splice into handle
        };

        // 10-point closed perimeter per slice for crisp flat striking face + beveled edges + peaked back spine
        // UVs map horizontally (0..0.5 = front face, 0.5..1.0 = back spine) and vertically (v = y / 0.60)
        int ptsPerSlice = 11; // 10 segments wrapped (0 and 10 share position, differ in U)
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int i = 0; i < slices.Length; i++)
        {
            var s = slices[i];
            float v = s.y / 0.60f;
            float hw = s.halfW;

            Vector3[] ring = new Vector3[]
            {
                new Vector3(-hw,        s.y, s.frontZ), // 0: front-left edge
                new Vector3(-hw * 0.5f, s.y, s.frontZ), // 1: front-left-mid
                new Vector3( 0f,        s.y, s.frontZ), // 2: front-center
                new Vector3( hw * 0.5f, s.y, s.frontZ), // 3: front-right-mid
                new Vector3( hw,        s.y, s.frontZ), // 4: front-right edge
                new Vector3( hw,        s.y, s.edgeZ),  // 5: back-right edge
                new Vector3( hw * 0.45f,s.y, (s.edgeZ + s.spineZ) * 0.55f), // 6: right bevel
                new Vector3( 0f,        s.y, s.spineZ), // 7: spine peak
                new Vector3(-hw * 0.45f,s.y, (s.edgeZ + s.spineZ) * 0.55f), // 8: left bevel
                new Vector3(-hw,        s.y, s.edgeZ),  // 9: back-left edge
                new Vector3(-hw,        s.y, s.frontZ), // 10: wrap back to 0
            };

            float[] us = { 0.00f, 0.125f, 0.25f, 0.375f, 0.50f, 0.55f, 0.66f, 0.75f, 0.84f, 0.95f, 1.00f };

            for (int p = 0; p < ptsPerSlice; p++)
            {
                verts.Add(ring[p]);
                uvs.Add(new Vector2(us[p], v));
            }
        }

        for (int i = 0; i < slices.Length - 1; i++)
        {
            int rowA = i * ptsPerSlice;
            int rowB = (i + 1) * ptsPerSlice;
            for (int p = 0; p < ptsPerSlice - 1; p++)
            {
                int a = rowA + p;
                int b = rowA + p + 1;
                int c = rowB + p;
                int d = rowB + p + 1;

                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        // Bottom toe cap
        int botCenter = verts.Count;
        verts.Add(new Vector3(0f, slices[0].y, (slices[0].frontZ + slices[0].spineZ) * 0.5f));
        uvs.Add(new Vector2(0.25f, 0f));
        for (int p = 0; p < ptsPerSlice - 1; p++)
        {
            tris.Add(botCenter); tris.Add(p); tris.Add(p + 1);
        }

        // Top splice cap
        int topRow = (slices.Length - 1) * ptsPerSlice;
        int topCenter = verts.Count;
        verts.Add(new Vector3(0f, slices[slices.Length - 1].y, 0f));
        uvs.Add(new Vector2(0.25f, 1f));
        for (int p = 0; p < ptsPerSlice - 1; p++)
        {
            tris.Add(topCenter); tris.Add(topRow + p + 1); tris.Add(topRow + p);
        }

        Mesh mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildHandleGripMesh()
    {
        var rings = new (float y, float r)[]
        {
            (0.585f, 0.022f), // Rubber splice flare
            (0.605f, 0.0195f),
            (0.640f, 0.0175f),
            (0.750f, 0.0170f), // Mid grip
            (0.865f, 0.0175f),
            (0.882f, 0.0215f), // Top rubber knob
            (0.902f, 0.0205f),
            (0.910f, 0.0120f)
        };

        int segs = 18;
        int stride = segs + 1;
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int r = 0; r < rings.Length; r++)
        {
            float v = (rings[r].y - 0.585f) / 0.325f;
            for (int s = 0; s <= segs; s++)
            {
                float ang = (s / (float)segs) * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(ang) * rings[r].r, rings[r].y, Mathf.Sin(ang) * rings[r].r));
                uvs.Add(new Vector2(s / (float)segs, v));
            }
        }

        for (int r = 0; r < rings.Length - 1; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = (r + 1) * stride + s;
                int d = c + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }
        }

        int topStart = (rings.Length - 1) * stride;
        int topCenter = verts.Count;
        verts.Add(new Vector3(0f, 0.912f, 0f));
        uvs.Add(new Vector2(0.5f, 1f));
        for (int s = 0; s < segs; s++)
        {
            tris.Add(topCenter); tris.Add(topStart + s); tris.Add(topStart + s + 1);
        }

        Mesh mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Material GetOrCreateBladeMaterial()
    {
        if (_cachedBladeMat != null) return _cachedBladeMat;

        const int w = 512;
        const int h = 512;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Clamp;

        Color willowLight = new Color(0.90f, 0.82f, 0.68f, 1f);
        Color willowWarm = new Color(0.80f, 0.68f, 0.52f, 1f);
        Color willowGrain = new Color(0.72f, 0.59f, 0.43f, 1f);
        Color stickerBlack = new Color(0.08f, 0.08f, 0.09f, 1f);
        Color stickerGold = new Color(0.84f, 0.86f, 0.24f, 1f);

        for (int y = 0; y < h; y++)
        {
            float v = y / (float)(h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);

                // Vertical English willow wood grains + subtle sapwood/heartwood shading
                float grainFreq = Mathf.Sin(u * 130f + Mathf.PerlinNoise(u * 12f, v * 3f) * 3.5f) * 0.5f + 0.5f;
                float toneNoise = Mathf.PerlinNoise(u * 8f, v * 2.5f);
                Color col = Color.Lerp(willowLight, willowWarm, toneNoise * 0.7f);
                col = Color.Lerp(col, willowGrain, grainFreq * 0.22f);

                bool isFront = u <= 0.50f;
                float faceU = isFront ? (u / 0.50f) : ((u - 0.50f) / 0.50f);

                // Black splice collar at top (v > 0.92)
                if (v > 0.92f)
                {
                    col = stickerBlack;
                }
                else if (isFront)
                {
                    // Front face toe guard sticker (v < 0.14)
                    if (v < 0.14f && Mathf.Abs(faceU - 0.5f) < 0.42f)
                    {
                        col = (v > 0.125f || Mathf.Abs(faceU - 0.5f) > 0.39f) ? stickerGold : stickerBlack;
                    }
                    // Center vertical bold GLADIATOR-style black+gold stripe on front face
                    else if (v > 0.34f && v < 0.88f && Mathf.Abs(faceU - 0.5f) < 0.14f)
                    {
                        bool goldBorder = Mathf.Abs(faceU - 0.5f) > 0.115f || (Mathf.Repeat(v * 14f, 1f) < 0.12f);
                        col = goldBorder ? stickerGold : stickerBlack;
                    }
                }
                else
                {
                    // Back spine circular HEEGA/H crest badge (centered around faceU = 0.5, v = 0.62)
                    float dx = (faceU - 0.5f) * 1.1f;
                    float dy = (v - 0.62f) * 2.2f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < 0.22f)
                    {
                        col = dist > 0.195f ? stickerGold : stickerBlack;
                        // Gold 'H' bars inside crest
                        if (dist < 0.15f && (Mathf.Abs(dx) > 0.055f && Mathf.Abs(dx) < 0.095f || Mathf.Abs(dy) < 0.035f))
                        {
                            col = stickerGold;
                        }
                    }
                    // Upper & lower back brand bars
                    else if ((v > 0.78f && v < 0.85f || v > 0.40f && v < 0.46f) && Mathf.Abs(faceU - 0.5f) < 0.28f)
                    {
                        col = stickerBlack;
                    }
                }

                tex.SetPixel(x, y, col);
            }
        }
        tex.Apply(true);

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        Material mat = new Material(urpLit != null ? urpLit : Shader.Find("Standard"));
        mat.name = "RealEnglishWillowBat_Mat";
        mat.color = Color.white;
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.36f);

        _cachedBladeMat = mat;
        return _cachedBladeMat;
    }

    private static Material GetOrCreateGripMaterial()
    {
        if (_cachedGripMat != null) return _cachedGripMat;

        const int w = 256;
        const int h = 256;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Texture2D norm = new Texture2D(w, h, TextureFormat.RGBA32, true, true);
        float[,] hMap = new float[w, h];

        Color tealDark = new Color(0.04f, 0.24f, 0.28f, 1f);
        Color tealBright = new Color(0.09f, 0.42f, 0.46f, 1f);

        for (int y = 0; y < h; y++)
        {
            float v = y / (float)(h - 1);
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1);
                float pattern;
                if (v < 0.25f)
                {
                    // Lower diamond dimple grip
                    pattern = Mathf.Sin(u * 80f + v * 60f) * Mathf.Sin(u * 80f - v * 60f) * 0.5f + 0.5f;
                }
                else if (v < 0.62f)
                {
                    // Mid spiral ribbed grip
                    pattern = Mathf.Sin((v * 52f + u * 6f) * Mathf.PI) * 0.5f + 0.5f;
                }
                else
                {
                    // Upper fine dotted/knurled grip
                    pattern = Mathf.Sin(u * 100f) * Mathf.Sin(v * 90f) * 0.5f + 0.5f;
                }

                tex.SetPixel(x, y, Color.Lerp(tealDark, tealBright, pattern));
                hMap[x, y] = pattern;
            }
        }
        tex.Apply(true);

        for (int y = 0; y < h; y++)
        {
            int yp = Mathf.Max(0, y - 1);
            int yn = Mathf.Min(h - 1, y + 1);
            for (int x = 0; x < w; x++)
            {
                int xp = (x - 1 + w) % w;
                int xn = (x + 1) % w;
                float dx = (hMap[xn, y] - hMap[xp, y]) * 2.5f;
                float dy = (hMap[x, yn] - hMap[x, yp]) * 2.5f;
                Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                norm.SetPixel(x, y, new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f));
            }
        }
        norm.Apply(true);

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        Material mat = new Material(urpLit != null ? urpLit : Shader.Find("Standard"));
        mat.name = "TealRubberGrip_Mat";
        mat.color = Color.white;
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_BumpMap"))
        {
            mat.SetTexture("_BumpMap", norm);
            mat.SetFloat("_BumpScale", 1.1f);
            mat.EnableKeyword("_NORMALMAP");
        }
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.22f);

        _cachedGripMat = mat;
        return _cachedGripMat;
    }

    private static GameObject BuildBattingGloveHand(string name, Transform parent, float handleY, bool isLeftHand)
    {
        EnsureGloveMaterials();

        GameObject handRoot = new GameObject(name);
        handRoot.transform.SetParent(parent, false);
        handRoot.transform.localPosition = new Vector3(0f, handleY, 0f);

        // Side sign: Left hand wraps from -X side, Right hand wraps from +X (or both wrap around handle with V-thumb down -Y)
        float side = isLeftHand ? -1f : 1f;

        // Padded Wrist Cuff (navy + gold stripe)
        CreateGlovePart(PrimitiveType.Capsule, "WristCuff", handRoot.transform,
            new Vector3(side * 0.048f, 0.025f, 0.012f), new Vector3(0.062f, 0.038f, 0.052f),
            Quaternion.Euler(0f, 0f, side * -52f), _cachedGloveNavyMat);

        CreateGlovePart(PrimitiveType.Cylinder, "WristTrim", handRoot.transform,
            new Vector3(side * 0.036f, 0.015f, 0.010f), new Vector3(0.060f, 0.008f, 0.052f),
            Quaternion.Euler(0f, 0f, side * -52f), _cachedGloveGoldMat);

        // Padded Back of Hand / Knuckles
        CreateGlovePart(PrimitiveType.Cube, "PalmBackPad", handRoot.transform,
            new Vector3(side * 0.026f, 0.000f, 0.006f), new Vector3(0.030f, 0.072f, 0.056f),
            Quaternion.Euler(0f, side * -12f, side * -10f), _cachedGloveWhiteMat);

        // 4 Distinct Padded Fingers curled tightly around the handle (Index, Middle, Ring, Pinky)
        float[] fingerYOffsets = { 0.028f, 0.010f, -0.008f, -0.026f };
        float[] fingerThickness = { 0.017f, 0.018f, 0.017f, 0.015f };

        for (int i = 0; i < 4; i++)
        {
            float fy = fingerYOffsets[i];
            float ft = fingerThickness[i];

            // Proximal segment wrapping around front/side of handle
            CreateGlovePart(PrimitiveType.Capsule, $"Finger_{i}_Base", handRoot.transform,
                new Vector3(side * 0.012f, fy, -0.020f), new Vector3(ft, 0.020f, ft),
                Quaternion.Euler(85f, side * -25f, 0f), _cachedGloveWhiteMat);

            // Curled fingertip wrapping around opposite side of handle
            CreateGlovePart(PrimitiveType.Capsule, $"Finger_{i}_Tip", handRoot.transform,
                new Vector3(-side * 0.014f, fy, -0.016f), new Vector3(ft * 0.92f, 0.016f, ft * 0.92f),
                Quaternion.Euler(15f, 0f, side * 78f), _cachedGloveWhiteMat);

            // Dark knuckle accent ridge
            CreateGlovePart(PrimitiveType.Cube, $"Finger_{i}_Pad", handRoot.transform,
                new Vector3(side * 0.024f, fy, -0.010f), new Vector3(0.010f, 0.012f, 0.018f),
                Quaternion.identity, _cachedGloveNavyMat);
        }

        // Distinct V-Grip Thumb angled downward along the front/side of the handle
        CreateGlovePart(PrimitiveType.Capsule, "Thumb_Base", handRoot.transform,
            new Vector3(side * 0.016f, -0.020f, 0.018f), new Vector3(0.019f, 0.020f, 0.019f),
            Quaternion.Euler(-38f, 0f, side * 18f), _cachedGloveWhiteMat);

        CreateGlovePart(PrimitiveType.Capsule, "Thumb_Tip", handRoot.transform,
            new Vector3(side * 0.004f, -0.044f, 0.016f), new Vector3(0.017f, 0.016f, 0.017f),
            Quaternion.Euler(-18f, 0f, side * 8f), _cachedGloveWhiteMat);

        return handRoot;
    }

    private static void CreateGlovePart(
        PrimitiveType type,
        string name,
        Transform parent,
        Vector3 localPos,
        Vector3 localScale,
        Quaternion localRot,
        Material mat)
    {
        GameObject obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        obj.transform.localRotation = localRot;
        obj.transform.localScale = localScale;
        obj.GetComponent<Renderer>().sharedMaterial = mat;
        Collider col = obj.GetComponent<Collider>();
        if (col != null) Object.Destroy(col);
    }

    private static void EnsureGloveMaterials()
    {
        if (_cachedGloveWhiteMat != null) return;
        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
        Shader shader = urpLit != null ? urpLit : Shader.Find("Standard");

        _cachedGloveWhiteMat = new Material(shader) { color = new Color(0.93f, 0.94f, 0.96f) };
        if (_cachedGloveWhiteMat.HasProperty("_Smoothness")) _cachedGloveWhiteMat.SetFloat("_Smoothness", 0.30f);

        _cachedGloveNavyMat = new Material(shader) { color = new Color(0.05f, 0.24f, 0.30f) };
        if (_cachedGloveNavyMat.HasProperty("_Smoothness")) _cachedGloveNavyMat.SetFloat("_Smoothness", 0.25f);

        _cachedGloveGoldMat = new Material(shader) { color = new Color(0.88f, 0.78f, 0.18f) };
        if (_cachedGloveGoldMat.HasProperty("_Smoothness")) _cachedGloveGoldMat.SetFloat("_Smoothness", 0.35f);
    }
}
