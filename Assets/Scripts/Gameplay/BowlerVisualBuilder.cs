using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds a smooth, anatomically contoured human fast bowler using lofted procedural meshes
/// (seamless torso, sculpted head/jaw/nose/hair/beard, muscular tapered limbs, hands, and shoes).
/// </summary>
public static class BowlerVisualBuilder
{
    public struct BowlerRigRefs
    {
        public Transform visualRoot;
        public Transform torsoPivot;
        public Transform headPivot;
        public Transform bowlingShoulderPivot;
        public Transform bowlingElbowPivot;
        public Transform bowlingWristPivot;
        public Transform nonBowlingShoulderPivot;
        public Transform nonBowlingElbowPivot;
        public Transform leftHipPivot;
        public Transform leftKneePivot;
        public Transform rightHipPivot;
        public Transform rightKneePivot;
        public Transform handSocket;
    }

    public static BowlerRigRefs BuildArticulatedBowler(Transform bowlerRoot)
    {
        BowlerRigRefs refs = new BowlerRigRefs();

        Transform oldVisuals = bowlerRoot.Find("Bowler_Visuals");
        if (oldVisuals != null) Object.Destroy(oldVisuals.gameObject);

        GameObject visualRoot = new GameObject("Bowler_Visuals");
        visualRoot.transform.SetParent(bowlerRoot, false);
        refs.visualRoot = visualRoot.transform;

        // Optional Humanoid .fbx / .glb drop-in from Resources/Characters/BowlerHumanoid or Assets/Models/Bowler/
        GameObject importedPrefab = Resources.Load<GameObject>("Characters/BowlerHumanoid");
#if UNITY_EDITOR
        if (importedPrefab == null && UnityEditor.AssetDatabase.IsValidFolder("Assets/Models/Bowler"))
        {
            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:Model t:Prefab", new[] { "Assets/Models/Bowler" });
            foreach (string guid in guids)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                GameObject cand = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (cand != null) { importedPrefab = cand; break; }
            }
        }
#endif
        if (importedPrefab != null)
        {
            GameObject modelInst = Object.Instantiate(importedPrefab, visualRoot.transform);
            modelInst.name = "Bowler_HumanoidModel";
            Animator anim = modelInst.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman)
            {
                Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightMiddleProximal) ?? anim.GetBoneTransform(HumanBodyBones.RightHand);
                if (rHand != null)
                {
                    GameObject sock = new GameObject("BowlerHandSocket");
                    sock.transform.SetParent(rHand, false);
                    sock.transform.localPosition = new Vector3(0f, -0.04f, 0.015f);
                    refs.handSocket = sock.transform;
                }
                return refs;
            }
        }

        Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

        // Sky-blue & royal-blue Indian team kit matching attached bowler image, Wicket Keeper & Fielders
        Color skyBlue = new Color(0.22f, 0.60f, 0.91f);    // #3898E8
        Color royalBlue = new Color(0.07f, 0.27f, 0.71f);  // #1245B5
        Color orangeAccent = new Color(0.95f, 0.42f, 0.12f);

        Material jerseyMat = CreateLitMaterial(urpLit, Color.white, CreateGradientTexture(
            royalBlue, // Royal-blue collar/shoulder yoke
            skyBlue,   // Sky-blue chest
            skyBlue    // Sky-blue lower torso
        ), 0.16f);

        Material pantsMat = CreateLitMaterial(urpLit, Color.white, CreateGradientTexture(
            royalBlue,
            royalBlue,
            new Color(0.05f, 0.22f, 0.60f)
        ), 0.14f);

        Material royalSleeveMat = CreateLitMaterial(urpLit, royalBlue, null, 0.18f);
        Material skinMat = CreateLitMaterial(urpLit, new Color(0.66f, 0.46f, 0.34f), null, 0.22f);
        Material hairMat = CreateLitMaterial(urpLit, new Color(0.07f, 0.06f, 0.06f), null, 0.10f);
        Material eyeMat = CreateLitMaterial(urpLit, new Color(0.05f, 0.05f, 0.05f), null, 0.6f);
        Material shoeMat = CreateLitMaterial(urpLit, new Color(0.95f, 0.96f, 0.98f), null, 0.32f);
        Material shoeSoleMat = CreateLitMaterial(urpLit, new Color(0.80f, 0.12f, 0.14f), null, 0.24f); // White & red spiked cricket shoes
        Material crestMat = CreateLitMaterial(urpLit, new Color(0.95f, 0.80f, 0.24f), null, 0.35f);

        // Pelvis (sculpted hip block)
        CreateMeshObject("Pelvis", visualRoot.transform, new Vector3(0f, 0.92f, 0f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.10f, 0.155f, 0.110f, 0.00f),
                ( 0.00f, 0.165f, 0.118f, -0.005f),
                ( 0.09f, 0.152f, 0.105f, 0.00f)
            }, 18, true, true), pantsMat);

        // Torso Pivot
        GameObject torsoPivot = new GameObject("Torso_Pivot");
        torsoPivot.transform.SetParent(visualRoot.transform, false);
        torsoPivot.transform.localPosition = new Vector3(0f, 0.97f, 0f);
        refs.torsoPivot = torsoPivot.transform;

        // Continuous sculpted athletic torso (waist -> ribcage -> broad shoulders -> collar -> neck)
        CreateMeshObject("Torso_Mesh", torsoPivot.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.02f, 0.145f, 0.102f, 0.00f),  // Hip transition
                ( 0.10f, 0.138f, 0.098f, 0.005f), // Athletic narrow waist
                ( 0.24f, 0.162f, 0.114f, 0.012f), // Lower ribcage
                ( 0.38f, 0.195f, 0.128f, 0.016f), // Broad chest / pectorals
                ( 0.48f, 0.215f, 0.118f, 0.008f), // Shoulders / deltoid base
                ( 0.54f, 0.140f, 0.092f, 0.004f), // Trapezius slope
                ( 0.57f, 0.068f, 0.068f, 0.005f)  // Base of neck
            }, 22, true, true), jerseyMat);

        // Royal-blue Collar + Team Crest + Neck
        CreateMeshObject("Collar", torsoPivot.transform, new Vector3(0f, 0.535f, 0.005f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (0.00f, 0.088f, 0.086f, 0.002f),
                (0.03f, 0.078f, 0.078f, 0.004f)
            }, 16, false, false), royalSleeveMat);

        CreateMeshObject("TeamCrest", torsoPivot.transform, new Vector3(-0.085f, 0.38f, 0.138f),
            BuildSphereMesh(0.022f, 10), crestMat);

        CreateMeshObject("Neck", torsoPivot.transform, new Vector3(0f, 0.55f, 0.005f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (0.00f, 0.058f, 0.058f, 0.00f),
                (0.06f, 0.053f, 0.054f, 0.004f),
                (0.11f, 0.055f, 0.058f, 0.008f)
            }, 14, false, true), skinMat);

        // Head Pivot + Sculpted Human Head + Hair + Beard + Facial Features
        GameObject headPivot = new GameObject("Head_Pivot");
        headPivot.transform.SetParent(torsoPivot.transform, false);
        headPivot.transform.localPosition = new Vector3(0f, 0.65f, 0.01f);
        refs.headPivot = headPivot.transform;

        CreateMeshObject("Head_Mesh", headPivot.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.01f, 0.048f, 0.054f, 0.010f), // Jaw base / chin
                ( 0.03f, 0.068f, 0.082f, 0.016f), // Jawline / mouth
                ( 0.08f, 0.078f, 0.092f, 0.010f), // Cheekbones
                ( 0.13f, 0.082f, 0.098f, 0.002f), // Brow / temples
                ( 0.18f, 0.076f, 0.092f, -0.006f),// Forehead / crown
                ( 0.22f, 0.045f, 0.055f, -0.008f) // Top skull
            }, 18, true, true), skinMat);

        // Nose bridge
        CreateMeshObject("Nose", headPivot.transform, new Vector3(0f, 0.092f, 0.098f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.022f, 0.013f, 0.016f, 0.004f),
                ( 0.000f, 0.010f, 0.014f, 0.002f),
                ( 0.024f, 0.008f, 0.008f, -0.004f)
            }, 10, true, true), skinMat);

        // Eyes
        CreateMeshObject("LeftEye", headPivot.transform, new Vector3(-0.028f, 0.118f, 0.086f),
            BuildSphereMesh(0.011f, 8), eyeMat);
        CreateMeshObject("RightEye", headPivot.transform, new Vector3(0.028f, 0.118f, 0.086f),
            BuildSphereMesh(0.011f, 8), eyeMat);

        // Bumrah-style short dark hair + trimmed beard
        CreateMeshObject("Hair", headPivot.transform, new Vector3(0f, 0.11f, -0.01f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (0.00f, 0.084f, 0.094f, -0.014f),
                (0.05f, 0.086f, 0.096f, -0.008f),
                (0.09f, 0.076f, 0.088f, -0.004f),
                (0.12f, 0.042f, 0.052f, -0.006f)
            }, 16, true, true), hairMat);

        CreateMeshObject("Beard", headPivot.transform, new Vector3(0f, 0.015f, 0.022f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.022f, 0.052f, 0.058f, 0.005f),
                ( 0.015f, 0.070f, 0.076f, 0.004f),
                ( 0.045f, 0.072f, 0.072f, 0.000f)
            }, 14, true, true), hairMat);

        // Right Bowling Arm (Shoulder -> Upper Arm -> Elbow -> Forearm -> Wrist -> Hand)
        GameObject rShoulder = new GameObject("BowlingShoulder_Pivot");
        rShoulder.transform.SetParent(torsoPivot.transform, false);
        rShoulder.transform.localPosition = new Vector3(0.225f, 0.46f, 0.005f);
        refs.bowlingShoulderPivot = rShoulder.transform;

        // Royal-Blue Sleeve + Deltoid + Upper Arm
        CreateMeshObject("RightSleeve", rShoulder.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.02f, 0.068f, 0.068f, 0f),
                ( 0.06f, 0.064f, 0.064f, 0f),
                ( 0.12f, 0.056f, 0.056f, 0f)
            }, 14, true, false), royalSleeveMat);

        CreateMeshObject("RightUpperArm", rShoulder.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (0.08f, 0.052f, 0.052f, 0f),
                (0.20f, 0.048f, 0.050f, 0f),
                (0.31f, 0.040f, 0.040f, 0f)
            }, 14, true, true), skinMat);

        GameObject rElbow = new GameObject("BowlingElbow_Pivot");
        rElbow.transform.SetParent(rShoulder.transform, false);
        rElbow.transform.localPosition = new Vector3(0f, 0.31f, 0f);
        refs.bowlingElbowPivot = rElbow.transform;

        CreateMeshObject("RightForearm", rElbow.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.02f, 0.040f, 0.040f, 0f),
                ( 0.08f, 0.042f, 0.042f, 0f),
                ( 0.20f, 0.032f, 0.032f, 0f),
                ( 0.27f, 0.026f, 0.024f, 0f)
            }, 14, true, true), skinMat);

        GameObject rWrist = new GameObject("BowlingWrist_Pivot");
        rWrist.transform.SetParent(rElbow.transform, false);
        rWrist.transform.localPosition = new Vector3(0f, 0.27f, 0f);
        refs.bowlingWristPivot = rWrist.transform;

        CreateMeshObject("RightHand", rWrist.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.01f, 0.026f, 0.022f, 0f),
                ( 0.05f, 0.036f, 0.018f, 0f),
                ( 0.11f, 0.032f, 0.014f, 0f),
                ( 0.15f, 0.018f, 0.010f, 0f)
            }, 12, true, true), skinMat);

        GameObject handSocket = new GameObject("BowlerHandSocket");
        handSocket.transform.SetParent(rWrist.transform, false);
        handSocket.transform.localPosition = new Vector3(0f, 0.11f, 0.04f);
        refs.handSocket = handSocket.transform;

        // Left Non-Bowling Arm (hanging downward in local -Y so flexion rotates cleanly)
        GameObject lShoulder = new GameObject("NonBowlingShoulder_Pivot");
        lShoulder.transform.SetParent(torsoPivot.transform, false);
        lShoulder.transform.localPosition = new Vector3(-0.225f, 0.46f, 0.005f);
        refs.nonBowlingShoulderPivot = lShoulder.transform;

        CreateMeshObject("LeftSleeve", lShoulder.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                ( 0.02f, 0.068f, 0.068f, 0f),
                (-0.06f, 0.064f, 0.064f, 0f),
                (-0.12f, 0.056f, 0.056f, 0f)
            }, 14, true, false), royalSleeveMat);

        CreateMeshObject("LeftUpperArm", lShoulder.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.08f, 0.052f, 0.052f, 0f),
                (-0.20f, 0.048f, 0.050f, 0f),
                (-0.31f, 0.040f, 0.040f, 0f)
            }, 14, true, true), skinMat);

        GameObject lElbow = new GameObject("NonBowlingElbow_Pivot");
        lElbow.transform.SetParent(lShoulder.transform, false);
        lElbow.transform.localPosition = new Vector3(0f, -0.31f, 0f);
        refs.nonBowlingElbowPivot = lElbow.transform;

        CreateMeshObject("LeftForearm", lElbow.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                ( 0.02f, 0.040f, 0.040f, 0f),
                (-0.08f, 0.042f, 0.042f, 0f),
                (-0.20f, 0.032f, 0.032f, 0f),
                (-0.27f, 0.026f, 0.024f, 0f)
            }, 14, true, true), skinMat);

        CreateMeshObject("LeftHand", lElbow.transform, new Vector3(0f, -0.27f, 0f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                ( 0.01f, 0.026f, 0.022f, 0f),
                (-0.05f, 0.036f, 0.018f, 0f),
                (-0.12f, 0.026f, 0.012f, 0f)
            }, 12, true, true), skinMat);

        // Articulated Human Legs (Left & Right)
        BuildLeg("Left", new Vector3(-0.105f, 0.90f, 0f), visualRoot.transform, pantsMat, shoeMat, shoeSoleMat,
            out refs.leftHipPivot, out refs.leftKneePivot);
        BuildLeg("Right", new Vector3(0.105f, 0.90f, 0f), visualRoot.transform, pantsMat, shoeMat, shoeSoleMat,
            out refs.rightHipPivot, out refs.rightKneePivot);

        return refs;
    }

    private static void BuildLeg(
        string side,
        Vector3 hipLocalPos,
        Transform parent,
        Material pantsMat,
        Material shoeMat,
        Material soleMat,
        out Transform hipPivot,
        out Transform kneePivot)
    {
        GameObject hip = new GameObject($"{side}Hip_Pivot");
        hip.transform.SetParent(parent, false);
        hip.transform.localPosition = hipLocalPos;
        hipPivot = hip.transform;

        // Contoured Thigh (glute/quad fullness -> knee)
        CreateMeshObject($"{side}Thigh", hip.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                ( 0.03f, 0.082f, 0.085f, 0.00f),
                (-0.12f, 0.086f, 0.090f, 0.005f),
                (-0.28f, 0.070f, 0.074f, 0.002f),
                (-0.42f, 0.056f, 0.058f, 0.000f)
            }, 16, true, true), pantsMat);

        GameObject knee = new GameObject($"{side}Knee_Pivot");
        knee.transform.SetParent(hip.transform, false);
        knee.transform.localPosition = new Vector3(0f, -0.42f, 0f);
        kneePivot = knee.transform;

        // Contoured Calf / Shin -> Ankle
        CreateMeshObject($"{side}Shin", knee.transform, Vector3.zero,
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                ( 0.02f, 0.056f, 0.058f, 0.000f),
                (-0.14f, 0.062f, 0.066f, -0.006f), // Calf muscle curve
                (-0.30f, 0.048f, 0.050f, -0.002f),
                (-0.41f, 0.044f, 0.046f, 0.000f)
            }, 16, true, true), pantsMat);

        // Sculpted Athletic Cricket Shoe
        CreateMeshObject($"{side}ShoeUpper", knee.transform, new Vector3(0f, -0.455f, 0.045f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.02f, 0.055f, 0.132f, 0.00f),
                ( 0.02f, 0.050f, 0.120f, -0.008f),
                ( 0.05f, 0.040f, 0.078f, -0.030f)
            }, 14, true, true), shoeMat);

        CreateMeshObject($"{side}ShoeSole", knee.transform, new Vector3(0f, -0.478f, 0.045f),
            BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
                (-0.012f, 0.058f, 0.136f, 0f),
                ( 0.012f, 0.056f, 0.134f, 0f)
            }, 14, true, true), soleMat);
    }

    private static GameObject CreateMeshObject(string name, Transform parent, Vector3 localPos, Mesh mesh, Material mat)
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        obj.transform.localPosition = localPos;
        obj.AddComponent<MeshFilter>().sharedMesh = mesh;
        obj.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return obj;
    }

    /// <summary>
    /// Generates a smooth, watertight lofted mesh from elliptical anatomical cross-sections.
    /// </summary>
    private static Mesh BuildLoftedTube(
        (float y, float rx, float rz, float zOff)[] rings,
        int segments,
        bool capBottom,
        bool capTop)
    {
        int ringCount = rings.Length;
        int stride = segments + 1;
        var verts = new List<Vector3>(ringCount * stride + 2);
        var uvs = new List<Vector2>(ringCount * stride + 2);
        var tris = new List<int>((ringCount - 1) * segments * 6 + segments * 6);

        float minY = rings[0].y;
        float maxY = rings[ringCount - 1].y;
        float spanY = Mathf.Abs(maxY - minY);
        if (spanY < 0.0001f) spanY = 1f;

        for (int r = 0; r < ringCount; r++)
        {
            float v = Mathf.Abs(rings[r].y - minY) / spanY;
            for (int s = 0; s <= segments; s++)
            {
                float angle = (s / (float)segments) * Mathf.PI * 2f;
                float x = Mathf.Cos(angle) * rings[r].rx;
                float z = Mathf.Sin(angle) * rings[r].rz + rings[r].zOff;
                verts.Add(new Vector3(x, rings[r].y, z));
                uvs.Add(new Vector2(s / (float)segments, v));
            }
        }

        bool ascending = rings[ringCount - 1].y >= rings[0].y;
        for (int r = 0; r < ringCount - 1; r++)
        {
            for (int s = 0; s < segments; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = (r + 1) * stride + s;
                int d = c + 1;

                if (ascending)
                {
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
                else
                {
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(b); tris.Add(c); tris.Add(d);
                }
            }
        }

        if (capBottom)
        {
            int centerIdx = verts.Count;
            verts.Add(new Vector3(0f, rings[0].y, rings[0].zOff));
            uvs.Add(new Vector2(0.5f, 0f));
            for (int s = 0; s < segments; s++)
            {
                if (ascending)
                {
                    tris.Add(centerIdx); tris.Add(s + 1); tris.Add(s);
                }
                else
                {
                    tris.Add(centerIdx); tris.Add(s); tris.Add(s + 1);
                }
            }
        }

        if (capTop)
        {
            int topRingStart = (ringCount - 1) * stride;
            int centerIdx = verts.Count;
            verts.Add(new Vector3(0f, rings[ringCount - 1].y, rings[ringCount - 1].zOff));
            uvs.Add(new Vector2(0.5f, 1f));
            for (int s = 0; s < segments; s++)
            {
                if (ascending)
                {
                    tris.Add(centerIdx); tris.Add(topRingStart + s); tris.Add(topRingStart + s + 1);
                }
                else
                {
                    tris.Add(centerIdx); tris.Add(topRingStart + s + 1); tris.Add(topRingStart + s);
                }
            }
        }

        Mesh mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildSphereMesh(float radius, int segments)
    {
        return BuildLoftedTube(new (float y, float rx, float rz, float zOff)[] {
            (-radius, 0.001f, 0.001f, 0f),
            (-radius * 0.6f, radius * 0.8f, radius * 0.8f, 0f),
            (0f, radius, radius, 0f),
            (radius * 0.6f, radius * 0.8f, radius * 0.8f, 0f),
            (radius, 0.001f, 0.001f, 0f)
        }, segments, true, true);
    }

    private static Material CreateLitMaterial(Shader shader, Color color, Texture2D mainTex, float smoothness)
    {
        Material mat = new Material(shader);
        mat.color = color;
        if (mainTex != null)
        {
            mat.mainTexture = mainTex;
        }
        if (mat.HasProperty("_Smoothness"))
        {
            mat.SetFloat("_Smoothness", smoothness);
        }
        return mat;
    }

    private static Texture2D CreateGradientTexture(Color top, Color mid, Color bottom)
    {
        Texture2D tex = new Texture2D(16, 64, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < 64; y++)
        {
            float t = y / 63f;
            Color c = t < 0.5f
                ? Color.Lerp(bottom, mid, t * 2f)
                : Color.Lerp(mid, top, (t - 0.5f) * 2f);
            for (int x = 0; x < 16; x++)
            {
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        return tex;
    }

    /// <summary>
    /// Toggles Point-Light Display mode (Brenton et al., 2019) on the bowler rig,
    /// hiding the full body mesh and displaying glowing joint markers for anticipation training.
    /// </summary>
    public static void SetPointLightMode(Transform bowlerRoot, bool enabled)
    {
        if (bowlerRoot == null) return;
        Transform visualRoot = bowlerRoot.Find("Bowler_Visuals");
        if (visualRoot == null) return;

        foreach (MeshRenderer mr in visualRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (mr.gameObject.name.StartsWith("PointLightMarker")) continue;
            mr.enabled = !enabled;
        }

        string[] jointNames =
        {
            "Head_Pivot",
            "BowlingShoulder_Pivot", "BowlingElbow_Pivot", "RightHandSocket",
            "NonBowlingShoulder_Pivot", "NonBowlingElbow_Pivot",
            "LeftHip_Pivot", "LeftKnee_Pivot",
            "RightHip_Pivot", "RightKnee_Pivot"
        };

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        Material dotMat = null;

        foreach (string jointName in jointNames)
        {
            Transform joint = FindDeepChild(visualRoot, jointName);
            if (joint == null) continue;

            Transform marker = joint.Find("PointLightMarker");
            if (enabled && marker == null)
            {
                if (dotMat == null)
                {
                    dotMat = new Material(unlit != null ? unlit : Shader.Find("Unlit/Color"))
                    {
                        color = Color.white
                    };
                }
                GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "PointLightMarker";
                Object.Destroy(dot.GetComponent<Collider>());
                dot.transform.SetParent(joint, false);
                dot.transform.localScale = Vector3.one * 0.085f;
                dot.GetComponent<Renderer>().sharedMaterial = dotMat;
                marker = dot.transform;
            }

            if (marker != null)
            {
                marker.gameObject.SetActive(enabled);
            }
        }
    }

    private static Transform FindDeepChild(Transform parent, string name)
    {
        foreach (Transform child in parent)
        {
            if (child.name == name) return child;
            Transform found = FindDeepChild(child, name);
            if (found != null) return found;
        }
        return null;
    }
}
