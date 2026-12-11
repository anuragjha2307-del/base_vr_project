using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds realistic, non-primitive 3D cricket dressing-room props & PBR textures
/// matching the reference Players' Pavilion Dressing Room:
/// - Contoured 3D hanging cricket jerseys on wooden coat hangers with V-neck collar, sleeves, crest & printed numbers (1, 8, 18, 45)
/// - Detailed navy-blue cricket helmets with peak visor, metallic face grille & chin strap
/// - Sculpted ribbed 3D batting leg pads (curved shin bolsters, knee roll, instep & Velcro straps)
/// - Contoured willow cricket bats (curved blade, raised spine, sloped shoulders & colored rubber grip)
/// - 3D batting gloves on the center tufted leather bench
/// - Procedural PBR textures for walnut wood grain, royal-blue woven carpet & tufted brown leather.
/// </summary>
public static class PavilionPropBuilder
{
    private static Mesh _padMesh;
    private static Mesh _batBladeMesh;
    private static Mesh _helmetDomeMesh;
    private static Mesh _jerseyTorsoMesh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCaches()
    {
        _padMesh = null;
        _batBladeMesh = null;
        _helmetDomeMesh = null;
        _jerseyTorsoMesh = null;
    }

    // -------------------------------------------------------------------------
    // PBR Procedural Textures (Walnut Wood, Woven Carpet, Tufted Leather)
    // -------------------------------------------------------------------------

    public static Material CreateWalnutWoodMaterial()
    {
        const int w = 256, h = 256;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color darkGrain = new Color(0.19f, 0.10f, 0.05f);
        Color warmWalnut = new Color(0.32f, 0.18f, 0.10f);

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w;
                float v = y / (float)h;
                float ring = Mathf.Sin((u * 14f + Mathf.PerlinNoise(u * 4f, v * 2.5f) * 3.5f) * Mathf.PI);
                float grain = Mathf.Clamp01(0.5f + 0.35f * ring + 0.15f * Mathf.PerlinNoise(u * 32f, v * 8f));
                tex.SetPixel(x, y, Color.Lerp(darkGrain, warmWalnut, grain));
            }
        }
        tex.Apply(true);
        return CreatePbrMat("Pavilion_WalnutPBR", Color.white, tex, 0.38f, 0.0f);
    }

    public static Material CreateRoyalBlueCarpetMaterial()
    {
        const int w = 128, h = 128;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color baseBlue = new Color(0.17f, 0.29f, 0.46f);
        Color weaveBlue = new Color(0.22f, 0.35f, 0.54f);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float n = Mathf.PerlinNoise(x * 0.45f, y * 0.45f) * 0.7f + (((x + y) % 2 == 0) ? 0.3f : 0f);
                tex.SetPixel(x, y, Color.Lerp(baseBlue, weaveBlue, n));
            }
        }
        tex.Apply(true);
        return CreatePbrMat("Pavilion_CarpetPBR", Color.white, tex, 0.10f, 0.0f);
    }

    public static Material CreateTuftedLeatherMaterial()
    {
        const int w = 256, h = 256;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color darkLeather = new Color(0.24f, 0.13f, 0.08f);
        Color richLeather = new Color(0.38f, 0.22f, 0.13f);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float gx = Mathf.Abs(Mathf.Sin((x / (float)w) * Mathf.PI * 6f));
                float gy = Mathf.Abs(Mathf.Sin((y / (float)h) * Mathf.PI * 12f));
                float tuft = Mathf.Clamp01(gx * gy * 0.85f + Mathf.PerlinNoise(x * 0.15f, y * 0.15f) * 0.25f);
                tex.SetPixel(x, y, Color.Lerp(darkLeather, richLeather, tuft));
            }
        }
        tex.Apply(true);
        return CreatePbrMat("Pavilion_TuftedLeatherPBR", Color.white, tex, 0.48f, 0.02f);
    }

    // -------------------------------------------------------------------------
    // 1. Contoured 3D Hanging Cricket Jersey on Coat Hanger (Numbers: 1, 8, 18, 45)
    // -------------------------------------------------------------------------

    public static void BuildHangingJersey(Transform parent, string name, Vector3 localPos, Quaternion localRot, string playerNumber, Material woodMat)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = localRot;

        // Wooden Coat Hanger (angled shoulders + metal hook)
        CreateBoxPart(root.transform, "HangerLeft", new Vector3(-0.11f, 0.34f, 0f), Quaternion.Euler(0f, 0f, 22f), new Vector3(0.24f, 0.022f, 0.022f), woodMat);
        CreateBoxPart(root.transform, "HangerRight", new Vector3(0.11f, 0.34f, 0f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.24f, 0.022f, 0.022f), woodMat);
        CreateBoxPart(root.transform, "HangerHook", new Vector3(0f, 0.42f, 0f), Quaternion.identity, new Vector3(0.015f, 0.09f, 0.015f), CreatePbrMat("HangerMetal", new Color(0.75f, 0.77f, 0.80f), null, 0.85f, 0.9f));

        // Contoured 3D Jersey Torso Mesh with printed number & crest texture
        if (_jerseyTorsoMesh == null) _jerseyTorsoMesh = BuildContouredJerseyMesh();
        Material jerseyMat = CreateJerseyNumberMaterial(playerNumber);

        GameObject torso = new GameObject("JerseyBody");
        torso.transform.SetParent(root.transform, false);
        torso.AddComponent<MeshFilter>().sharedMesh = _jerseyTorsoMesh;
        MeshRenderer mr = torso.AddComponent<MeshRenderer>();
        mr.sharedMaterial = jerseyMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;

        // Angled 3D Sleeves with orange/navy trim stripes
        Material sleeveMat = CreatePbrMat("JerseySleeveMat", new Color(0.05f, 0.44f, 0.78f), null, 0.25f, 0f);
        CreateCylinderPart(root.transform, "LeftSleeve", new Vector3(-0.24f, 0.20f, 0f), Quaternion.Euler(0f, 0f, 38f), new Vector3(0.12f, 0.12f, 0.10f), sleeveMat);
        CreateCylinderPart(root.transform, "RightSleeve", new Vector3(0.24f, 0.20f, 0f), Quaternion.Euler(0f, 0f, -38f), new Vector3(0.12f, 0.12f, 0.10f), sleeveMat);

        // V-Neck Collar Trim
        Material collarMat = CreatePbrMat("JerseyCollarMat", new Color(0.92f, 0.38f, 0.10f), null, 0.25f, 0f);
        CreateBoxPart(root.transform, "CollarL", new Vector3(-0.045f, 0.29f, 0.045f), Quaternion.Euler(0f, 0f, -28f), new Vector3(0.09f, 0.025f, 0.03f), collarMat);
        CreateBoxPart(root.transform, "CollarR", new Vector3(0.045f, 0.29f, 0.045f), Quaternion.Euler(0f, 0f, 28f), new Vector3(0.09f, 0.025f, 0.03f), collarMat);
    }

    private static Mesh BuildContouredJerseyMesh()
    {
        // Tapered rounded torso loft (Y: -0.34 -> +0.32, wider shoulders, narrower waist, curved chest/back)
        int segs = 14;
        float[] ys = { -0.34f, -0.15f, 0.08f, 0.24f, 0.32f };
        float[] halfWidths = { 0.18f, 0.175f, 0.195f, 0.215f, 0.14f };
        float[] halfDepths = { 0.055f, 0.060f, 0.068f, 0.065f, 0.045f };

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int r = 0; r < ys.Length; r++)
        {
            float v = r / (float)(ys.Length - 1);
            for (int s = 0; s <= segs; s++)
            {
                float u = s / (float)segs;
                float ang = u * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Sin(ang) * halfWidths[r], ys[r], Mathf.Cos(ang) * halfDepths[r]));
                uvs.Add(new Vector2(u, v));
            }
        }

        int stride = segs + 1;
        for (int r = 0; r < ys.Length - 1; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int i0 = r * stride + s;
                int i1 = i0 + 1;
                int i2 = (r + 1) * stride + s;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
        }

        Mesh m = new Mesh { name = "ContouredCricketJerseyMesh" };
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        return m;
    }

    private static Material CreateJerseyNumberMaterial(string numberText)
    {
        const int w = 256, h = 256;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, true);
        Color blueBody = new Color(0.05f, 0.44f, 0.78f);
        Color navyShoulder = new Color(0.04f, 0.22f, 0.52f);
        Color orangeAccent = new Color(0.95f, 0.42f, 0.12f);
        Color goldCrest = new Color(0.95f, 0.80f, 0.22f);

        for (int y = 0; y < h; y++)
        {
            float v = y / (float)h;
            for (int x = 0; x < w; x++)
            {
                Color c = v > 0.76f ? navyShoulder : blueBody;
                // Side orange piping
                float u = x / (float)w;
                if (Mathf.Abs(u - 0.25f) < 0.015f || Mathf.Abs(u - 0.75f) < 0.015f) c = orangeAccent;
                // Gold chest crest circle on front (u ~ 0.08)
                float dxC = (u - 0.07f);
                float dyC = (v - 0.65f);
                if (dxC * dxC + dyC * dyC < 0.0014f) c = goldCrest;
                tex.SetPixel(x, y, c);
            }
        }

        // Draw crisp pixel-art player number (1, 8, 18, 45) on both front/back faces
        DrawNumberBlock(tex, numberText, 128, 118, orangeAccent);
        DrawNumberBlock(tex, numberText, 128, 118, Color.white, 1);
        tex.Apply(true);
        return CreatePbrMat($"Jersey_{numberText}_Mat", Color.white, tex, 0.25f, 0f);
    }

    private static void DrawNumberBlock(Texture2D tex, string num, int centerX, int centerY, Color col, int inset = 0)
    {
        if (string.IsNullOrEmpty(num)) return;
        int charW = 22;
        int startX = centerX - (num.Length * (charW + 6)) / 2;
        for (int i = 0; i < num.Length; i++)
        {
            DrawDigit7Seg(tex, num[i], startX + i * (charW + 6), centerY - 18, charW, 36, col, inset);
        }
    }

    private static void DrawDigit7Seg(Texture2D tex, char ch, int x0, int y0, int w, int h, Color col, int inset)
    {
        // 7-segment bitmask: A(top), B(topR), C(botR), D(bot), E(botL), F(topL), G(mid)
        int mask = ch switch
        {
            '1' => 0b0110000,
            '4' => 0b0110011,
            '5' => 0b1011011,
            '8' => 0b1111111,
            _ => 0b1111110
        };
        int t = Mathf.Max(2, 5 - inset);
        if ((mask & 64) != 0) FillRect(tex, x0 + inset, y0 + h - t, w - inset * 2, t, col);
        if ((mask & 32) != 0) FillRect(tex, x0 + w - t, y0 + h / 2, t, h / 2 - inset, col);
        if ((mask & 16) != 0) FillRect(tex, x0 + w - t, y0 + inset, t, h / 2, col);
        if ((mask & 8) != 0) FillRect(tex, x0 + inset, y0 + inset, w - inset * 2, t, col);
        if ((mask & 4) != 0) FillRect(tex, x0 + inset, y0 + inset, t, h / 2, col);
        if ((mask & 2) != 0) FillRect(tex, x0 + inset, y0 + h / 2, t, h / 2 - inset, col);
        if ((mask & 1) != 0) FillRect(tex, x0 + inset, y0 + h / 2 - t / 2, w - inset * 2, t, col);
    }

    private static void FillRect(Texture2D tex, int x0, int y0, int w, int h, Color col)
    {
        for (int y = Mathf.Max(0, y0); y < Mathf.Min(tex.height, y0 + h); y++)
        {
            for (int x = Mathf.Max(0, x0); x < Mathf.Min(tex.width, x0 + w); x++)
            {
                tex.SetPixel(x, y, col);
            }
        }
    }

    // -------------------------------------------------------------------------
    // 2. Detailed Navy-Blue Cricket Helmet (Dome + Visor Peak + Wire Grille + Chin Strap)
    // -------------------------------------------------------------------------

    public static void BuildCricketHelmet(Transform parent, string name, Vector3 localPos, Quaternion localRot, Material helmetMat, Material grilleMat)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = localRot;

        if (_helmetDomeMesh == null) _helmetDomeMesh = BuildHelmetDomeMesh();

        GameObject dome = new GameObject("HelmetShell");
        dome.transform.SetParent(root.transform, false);
        dome.AddComponent<MeshFilter>().sharedMesh = _helmetDomeMesh;
        MeshRenderer mr = dome.AddComponent<MeshRenderer>();
        mr.sharedMaterial = helmetMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;

        // Front peak visor
        CreateBoxPart(root.transform, "VisorPeak", new Vector3(0f, 0.055f, 0.145f), Quaternion.Euler(14f, 0f, 0f), new Vector3(0.16f, 0.015f, 0.065f), helmetMat);

        // Metallic wire face grille (3 horizontal bars + 2 vertical side struts)
        for (int b = 0; b < 3; b++)
        {
            CreateBoxPart(root.transform, $"GrilleBar_{b}", new Vector3(0f, -0.025f - b * 0.032f, 0.155f - b * 0.008f), Quaternion.identity, new Vector3(0.15f, 0.008f, 0.008f), grilleMat);
        }
        CreateBoxPart(root.transform, "GrilleSideL", new Vector3(-0.075f, -0.055f, 0.140f), Quaternion.Euler(-12f, 0f, 0f), new Vector3(0.009f, 0.105f, 0.009f), grilleMat);
        CreateBoxPart(root.transform, "GrilleSideR", new Vector3(0.075f, -0.055f, 0.140f), Quaternion.Euler(-12f, 0f, 0f), new Vector3(0.009f, 0.105f, 0.009f), grilleMat);
        CreateBoxPart(root.transform, "ChinCup", new Vector3(0f, -0.105f, 0.115f), Quaternion.identity, new Vector3(0.075f, 0.022f, 0.045f), helmetMat);
    }

    private static Mesh BuildHelmetDomeMesh()
    {
        // Upper hemisphere + ear-guard extension on sides/back
        int rings = 8, segs = 16;
        var verts = new List<Vector3>();
        var tris = new List<int>();

        for (int r = 0; r <= rings; r++)
        {
            float v = r / (float)rings;
            float phi = v * Mathf.PI * 0.62f; // Goes slightly below equator for ear protection
            float y = Mathf.Cos(phi) * 0.125f;
            float rad = Mathf.Sin(phi);

            for (int s = 0; s <= segs; s++)
            {
                float theta = (s / (float)segs) * Mathf.PI * 2f;
                float x = Mathf.Sin(theta) * rad * 0.112f;
                float z = Mathf.Cos(theta) * rad * 0.132f;
                // Carve face opening at the front (+Z) below equator
                if (y < 0.02f && z > 0.055f) y = 0.02f;
                verts.Add(new Vector3(x, y, z));
            }
        }

        int stride = segs + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int i0 = r * stride + s;
                int i1 = i0 + 1;
                int i2 = (r + 1) * stride + s;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i1); tris.Add(i2);
                tris.Add(i1); tris.Add(i3); tris.Add(i2);
            }
        }

        Mesh m = new Mesh { name = "CricketHelmetDomeMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        return m;
    }

    // -------------------------------------------------------------------------
    // 3. Sculpted Ribbed 3D Cricket Leg Pads (Bolsters + Knee Roll + Straps)
    // -------------------------------------------------------------------------

    public static void BuildCricketLegPadPair(Transform parent, string name, Vector3 localPos, Quaternion localRot, Material padWhiteMat, Material strapMat)
    {
        if (_padMesh == null) _padMesh = BuildSculptedPadMesh();

        GameObject pairRoot = new GameObject(name);
        pairRoot.transform.SetParent(parent, false);
        pairRoot.transform.localPosition = localPos;
        pairRoot.transform.localRotation = localRot;

        float[] offsets = { -0.10f, 0.10f };
        for (int i = 0; i < 2; i++)
        {
            GameObject pad = new GameObject($"Pad_{i}");
            pad.transform.SetParent(pairRoot.transform, false);
            pad.transform.localPosition = new Vector3(offsets[i], 0f, 0f);
            pad.AddComponent<MeshFilter>().sharedMesh = _padMesh;
            MeshRenderer mr = pad.AddComponent<MeshRenderer>();
            mr.sharedMaterial = padWhiteMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            // Horizontal ribbed knee roll & 2 Velcro straps
            CreateBoxPart(pad.transform, "KneeRoll", new Vector3(0f, 0.24f, 0.052f), Quaternion.identity, new Vector3(0.155f, 0.085f, 0.045f), padWhiteMat);
            CreateBoxPart(pad.transform, "StrapTop", new Vector3(0f, 0.14f, -0.02f), Quaternion.identity, new Vector3(0.14f, 0.026f, 0.09f), strapMat);
            CreateBoxPart(pad.transform, "StrapBot", new Vector3(0f, -0.16f, -0.02f), Quaternion.identity, new Vector3(0.13f, 0.026f, 0.085f), strapMat);
        }
    }

    private static Mesh BuildSculptedPadMesh()
    {
        // Curved front shin guard with 3 vertical ribs + top thigh wing
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float[] ys = { -0.34f, -0.15f, 0.08f, 0.28f, 0.40f };
        float[] halfW = { 0.070f, 0.082f, 0.088f, 0.085f, 0.072f };
        int segs = 10;

        for (int r = 0; r < ys.Length; r++)
        {
            for (int s = 0; s <= segs; s++)
            {
                float u = (s / (float)segs) * 2f - 1f; // -1..+1 across pad width
                float x = u * halfW[r];
                float rib = Mathf.Abs(Mathf.Sin(u * Mathf.PI * 1.5f)) * 0.012f;
                float z = Mathf.Cos(u * Mathf.PI * 0.45f) * 0.055f + rib;
                verts.Add(new Vector3(x, ys[r], z));
            }
        }

        int stride = segs + 1;
        for (int r = 0; r < ys.Length - 1; r++)
        {
            for (int s = 0; s < segs; s++)
            {
                int i0 = r * stride + s;
                int i1 = i0 + 1;
                int i2 = (r + 1) * stride + s;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
        }

        Mesh m = new Mesh { name = "SculptedCricketPadMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        return m;
    }

    // -------------------------------------------------------------------------
    // 4. Contoured Willow Cricket Bat (Curved Blade + Raised Spine + Rubber Grip)
    // -------------------------------------------------------------------------

    public static void BuildContouredCricketBat(Transform parent, string name, Vector3 localPos, Quaternion localRot, Material willowMat, Material gripMat)
    {
        if (_batBladeMesh == null) _batBladeMesh = BuildContouredBatBladeMesh();

        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;
        root.transform.localRotation = localRot;

        GameObject blade = new GameObject("WillowBlade");
        blade.transform.SetParent(root.transform, false);
        blade.AddComponent<MeshFilter>().sharedMesh = _batBladeMesh;
        MeshRenderer mr = blade.AddComponent<MeshRenderer>();
        mr.sharedMaterial = willowMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;

        // Ribbed rubber grip handle
        CreateCylinderPart(root.transform, "RubberGrip", new Vector3(0f, 0.42f, 0f), Quaternion.identity, new Vector3(0.032f, 0.145f, 0.032f), gripMat);
    }

    private static Mesh BuildContouredBatBladeMesh()
    {
        // Sculpted blade (Y: -0.28 -> +0.28, flat front face + raised back spine + curved toe)
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float[] ys = { -0.28f, -0.22f, -0.05f, 0.15f, 0.26f, 0.29f };
        float[] hw = { 0.045f, 0.056f, 0.056f, 0.055f, 0.042f, 0.018f };
        float[] spine = { 0.014f, 0.028f, 0.038f, 0.032f, 0.020f, 0.014f };

        for (int r = 0; r < ys.Length; r++)
        {
            float y = ys[r];
            float w = hw[r];
            float sp = spine[r];
            // 6-point cross-section loop: Front-L, Front-R, Back-R, Spine-Back, Back-L
            verts.Add(new Vector3(-w, y, 0.010f));
            verts.Add(new Vector3(w, y, 0.010f));
            verts.Add(new Vector3(w * 0.94f, y, -0.008f));
            verts.Add(new Vector3(0f, y, -sp));
            verts.Add(new Vector3(-w * 0.94f, y, -0.008f));
            verts.Add(new Vector3(-w, y, 0.010f));
        }

        int stride = 6;
        for (int r = 0; r < ys.Length - 1; r++)
        {
            for (int s = 0; s < stride - 1; s++)
            {
                int i0 = r * stride + s;
                int i1 = i0 + 1;
                int i2 = (r + 1) * stride + s;
                int i3 = i2 + 1;
                tris.Add(i0); tris.Add(i2); tris.Add(i1);
                tris.Add(i1); tris.Add(i2); tris.Add(i3);
            }
        }

        Mesh m = new Mesh { name = "ContouredBatBladeMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        return m;
    }

    // -------------------------------------------------------------------------
    // 5. 3D Padded Batting Gloves (For Tufted Center Bench)
    // -------------------------------------------------------------------------

    public static void BuildBattingGlovePair(Transform parent, string name, Vector3 localPos, Material leatherWhiteMat, Material accentMat)
    {
        GameObject root = new GameObject(name);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = localPos;

        for (int g = 0; g < 2; g++)
        {
            GameObject glove = new GameObject($"Glove_{g}");
            glove.transform.SetParent(root.transform, false);
            glove.transform.localPosition = new Vector3(g == 0 ? -0.14f : 0.14f, 0f, g == 0 ? 0.02f : -0.02f);
            glove.transform.localRotation = Quaternion.Euler(0f, g == 0 ? 18f : -22f, 0f);

            // Wrist cuff + palm + 4 padded finger sausage rolls + thumb
            CreateBoxPart(glove.transform, "WristCuff", new Vector3(0f, 0.025f, -0.08f), Quaternion.identity, new Vector3(0.085f, 0.042f, 0.065f), accentMat);
            CreateBoxPart(glove.transform, "Palm", new Vector3(0f, 0.028f, 0f), Quaternion.identity, new Vector3(0.095f, 0.044f, 0.105f), leatherWhiteMat);
            for (int f = 0; f < 4; f++)
            {
                CreateCylinderPart(glove.transform, $"Finger_{f}", new Vector3(-0.036f + f * 0.024f, 0.032f, 0.075f), Quaternion.Euler(90f, 0f, 0f), new Vector3(0.021f, 0.042f, 0.021f), leatherWhiteMat);
            }
            CreateCylinderPart(glove.transform, "Thumb", new Vector3(0.056f, 0.030f, 0.025f), Quaternion.Euler(70f, 30f, 0f), new Vector3(0.023f, 0.035f, 0.023f), leatherWhiteMat);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static void CreateBoxPart(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
    {
        GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = pos;
        obj.transform.localRotation = rot;
        obj.transform.localScale = scale;
        var mr = obj.GetComponent<Renderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        SafeDestroy(obj.GetComponent<Collider>());
    }

    private static void CreateCylinderPart(Transform parent, string name, Vector3 pos, Quaternion rot, Vector3 scale, Material mat)
    {
        GameObject obj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        obj.name = name;
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = pos;
        obj.transform.localRotation = rot;
        obj.transform.localScale = scale;
        var mr = obj.GetComponent<Renderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        SafeDestroy(obj.GetComponent<Collider>());
    }

    private static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Object.Destroy(obj);
        else Object.DestroyImmediate(obj);
    }

    private static Material CreatePbrMat(string name, Color col, Texture2D tex, float smoothness, float metallic)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        Material mat = new Material(shader) { name = name };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
        mat.color = col;
        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
        }
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        return mat;
    }
}
