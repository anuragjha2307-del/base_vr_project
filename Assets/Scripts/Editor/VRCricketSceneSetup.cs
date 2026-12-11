using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.UI;

[InitializeOnLoad]
public static class VRCricketSceneSetup
{
    private const string BALL_LAYER = "CricketBall";
    private const string BAT_LAYER = "Bat";
    private const string PITCH_LAYER = "Pitch";
    private const string PLAYER_LAYER = "PlayerVR";
    private const string STUMPS_LAYER = "Stumps";

    private const string XROriginPrefabPath = "Assets/Samples/XR Interaction Toolkit/3.6.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab";
    private const string XRSimulatorPrefabPath = "Assets/Samples/XR Interaction Toolkit/3.6.1/XR Interaction Simulator/XR Interaction Simulator.prefab";

    static VRCricketSceneSetup()
    {
        EditorApplication.delayCall += () =>
        {
            ConfigurePhysicsCollisionMatrix();
        };
    }

    [MenuItem("VR Cricket/Build Full VR Cricket Simulator", false, 1)]
    public static void RunFullSetup()
    {
        Debug.Log("<color=green>[VR Cricket]</color> Starting Automated VR Scene & Physics Setup...");

        ConfigureTagsAndLayers();
        ConfigurePhysicsCollisionMatrix();
        VRCricketXRAutoConfig.EnsureOpenXRConfigured(false);

        PhysicsMaterial ballMat = LoadOrCreateMaterial("CricketBall_PhysicMaterial", 0.38f, 0.45f, 0.60f);
        PhysicsMaterial pitchMat = LoadOrCreateMaterial("PitchTurf_PhysicMaterial", 0.55f, 0.65f, 0.50f);
        PhysicsMaterial batMat = LoadOrCreateMaterial("BatWillow_PhysicMaterial", 0.40f, 0.50f, 0.65f);

        GameObject ballPrefab = CreateBallPrefab(ballMat);
        GameObject batPrefab = CreateBatPrefab(batMat);

        BuildFullScene(ballPrefab, batPrefab, pitchMat);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("<color=green>[VR Cricket] Full VR Setup Completed!</color> Click Play (▶) with a VR Headset or Mouse+Keyboard Simulator.");
    }

    [MenuItem("VR Cricket/Bake Latest Stadium & UI Into Scene (Edit Mode)", false, 4)]
    public static void BakeLatestStadiumAndUIIntoScene()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[VR Cricket] Stop Play Mode first before baking Stadium & UI into the scene.");
            return;
        }

        // 1. Rebuild latest Wankhede Day/Night Stadium + 3-Story Pavilion Dressing Room in Edit Mode
        StadiumBuilder builder = Object.FindAnyObjectByType<StadiumBuilder>();
        if (builder == null)
        {
            CricketSceneBootstrapper bootstrapper = Object.FindAnyObjectByType<CricketSceneBootstrapper>();
            if (bootstrapper != null)
            {
                builder = bootstrapper.gameObject.AddComponent<StadiumBuilder>();
            }
            else
            {
                GameObject temp = new GameObject("StadiumBuilder_Host");
                builder = temp.AddComponent<StadiumBuilder>();
            }
        }
        builder.BuildInternationalStadium();

        // 2. Bake Jumbotron Live Scoreboard & VR Control Panel Canvases in Edit Mode
        VRScoreboardUI ui = Object.FindAnyObjectByType<VRScoreboardUI>();
        bool createdTempUi = false;
        if (ui == null)
        {
            CricketGameManager gm = Object.FindAnyObjectByType<CricketGameManager>();
            GameObject host = gm != null ? gm.gameObject : new GameObject("VRScoreboardUI_Host");
            ui = host.AddComponent<VRScoreboardUI>();
            createdTempUi = gm == null;
        }
        ui.BuildAllEditModePreviewCanvases();
        if (createdTempUi && ui != null)
        {
            Object.DestroyImmediate(ui);
        }

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("<color=green>[VR Cricket]</color> Latest Stadium, 3-Story Pavilion Dressing Room & Jumbotron UI baked and saved into Scene!");
    }

    [MenuItem("VR Cricket/Configure Physics & Layers Only", false, 2)]
    public static void ConfigurePhysicsCollisionMatrix()
    {
        int ballLayer = LayerMask.NameToLayer(BALL_LAYER);
        int batLayer = LayerMask.NameToLayer(BAT_LAYER);
        int pitchLayer = LayerMask.NameToLayer(PITCH_LAYER);
        int playerLayer = LayerMask.NameToLayer(PLAYER_LAYER);
        int stumpsLayer = LayerMask.NameToLayer(STUMPS_LAYER);

        if (ballLayer == -1 || batLayer == -1 || pitchLayer == -1)
        {
            ConfigureTagsAndLayers();
            ballLayer = LayerMask.NameToLayer(BALL_LAYER);
            batLayer = LayerMask.NameToLayer(BAT_LAYER);
            pitchLayer = LayerMask.NameToLayer(PITCH_LAYER);
            playerLayer = LayerMask.NameToLayer(PLAYER_LAYER);
            stumpsLayer = LayerMask.NameToLayer(STUMPS_LAYER);
        }

        if (ballLayer != -1)
        {
            for (int i = 0; i < 32; i++)
            {
                // Ball collides with Default (0, e.g. cushions/outfield), Bat, Pitch, and Stumps; ignores PlayerVR/UI
                bool shouldCollide = (i == 0 || i == batLayer || i == pitchLayer || (stumpsLayer != -1 && i == stumpsLayer));
                Physics.IgnoreLayerCollision(ballLayer, i, !shouldCollide);
            }

            if (playerLayer != -1)
            {
                Physics.IgnoreLayerCollision(playerLayer, ballLayer, true);
            }
        }
    }

    public static void ConfigureTagsAndLayers()
    {
        SerializedObject tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);

        SerializedProperty tagsProp = tagManager.FindProperty("tags");
        AddTagIfMissing(tagsProp, "Ball");
        AddTagIfMissing(tagsProp, "Bat");
        AddTagIfMissing(tagsProp, "Pitch");
        AddTagIfMissing(tagsProp, "Stumps");

        SerializedProperty layersProp = tagManager.FindProperty("layers");
        SetLayerIfAvailable(layersProp, 8, BALL_LAYER);
        SetLayerIfAvailable(layersProp, 9, BAT_LAYER);
        SetLayerIfAvailable(layersProp, 10, PITCH_LAYER);
        SetLayerIfAvailable(layersProp, 11, PLAYER_LAYER);
        SetLayerIfAvailable(layersProp, 12, STUMPS_LAYER);

        tagManager.ApplyModifiedProperties();
    }

    private static void AddTagIfMissing(SerializedProperty tagsProp, string tag)
    {
        for (int i = 0; i < tagsProp.arraySize; i++)
        {
            if (tagsProp.GetArrayElementAtIndex(i).stringValue.Equals(tag))
                return;
        }
        int index = tagsProp.arraySize;
        tagsProp.InsertArrayElementAtIndex(index);
        tagsProp.GetArrayElementAtIndex(index).stringValue = tag;
    }

    private static void SetLayerIfAvailable(SerializedProperty layersProp, int index, string layerName)
    {
        SerializedProperty elem = layersProp.GetArrayElementAtIndex(index);
        if (elem != null && string.IsNullOrEmpty(elem.stringValue))
        {
            elem.stringValue = layerName;
        }
    }

    private static PhysicsMaterial LoadOrCreateMaterial(string name, float dynFriction, float statFriction, float bounciness)
    {
        string path = $"Assets/PhysicsMaterials/{name}.physicMaterial";
        PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (mat == null)
        {
            mat = new PhysicsMaterial(name)
            {
                dynamicFriction = dynFriction,
                staticFriction = statFriction,
                bounciness = bounciness,
                frictionCombine = PhysicsMaterialCombine.Multiply,
                bounceCombine = PhysicsMaterialCombine.Average
            };
            if (!Directory.Exists("Assets/PhysicsMaterials"))
            {
                Directory.CreateDirectory("Assets/PhysicsMaterials");
            }
            AssetDatabase.CreateAsset(mat, path);
        }
        return mat;
    }

    public static GameObject CreateBallPrefab(PhysicsMaterial ballMat)
    {
        if (!Directory.Exists("Assets/Prefabs")) Directory.CreateDirectory("Assets/Prefabs");
        string prefabPath = "Assets/Prefabs/CricketBall.prefab";

        GameObject ballObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ballObj.name = "CricketBall";
        ballObj.tag = "Ball";
        int layer = LayerMask.NameToLayer(BALL_LAYER);
        if (layer != -1) ballObj.layer = layer;

        ballObj.transform.localScale = Vector3.one * 0.072f;

        SphereCollider col = ballObj.GetComponent<SphereCollider>();
        col.radius = 0.5f;
        col.sharedMaterial = ballMat;

        Rigidbody rb = ballObj.AddComponent<Rigidbody>();
        rb.mass = 0.16f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        BallPhysics bp = ballObj.AddComponent<BallPhysics>();
        bp.ballMass = 0.16f;
        bp.ballRadius = 0.036f;

        TrailRenderer trail = ballObj.AddComponent<TrailRenderer>();
        trail.time = 0.25f;
        trail.startWidth = 0.02f;
        trail.endWidth = 0.0f;
        trail.enabled = false; // Disabled in live VR gameplay (no red trajectory line)
        bp.ballTrail = trail;

        Renderer rend = ballObj.GetComponent<Renderer>();
        rend.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.75f, 0.10f, 0.10f)
        };

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(ballObj, prefabPath);
        Object.DestroyImmediate(ballObj);
        return prefab;
    }

    public static GameObject CreateBatPrefab(PhysicsMaterial batMat)
    {
        if (!Directory.Exists("Assets/Prefabs")) Directory.CreateDirectory("Assets/Prefabs");
        string prefabPath = "Assets/Prefabs/CricketBat.prefab";

        GameObject batRoot = new GameObject("CricketBat");
        batRoot.tag = "Bat";
        int batLayer = LayerMask.NameToLayer(BAT_LAYER);
        if (batLayer != -1) batRoot.layer = batLayer;

        Rigidbody rb = batRoot.AddComponent<Rigidbody>();
        rb.mass = 1.2f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        XRGrabInteractable grab = batRoot.AddComponent<XRGrabInteractable>();
        grab.selectMode = InteractableSelectMode.Multiple;
        grab.movementType = XRBaseInteractable.MovementType.VelocityTracking;
        grab.throwOnDetach = false;

        TwoHandedVRBat twoHanded = batRoot.AddComponent<TwoHandedVRBat>();
        BatCollision batCol = batRoot.AddComponent<BatCollision>();
        batCol.grabInteractable = grab;
        batCol.batMass = 1.2f;
        batCol.sweetSpotRestitution = 0.68f;
        batCol.edgeRestitution = 0.35f;
        if (batRoot.GetComponent<BatGroundTapFeedback>() == null)
        {
            batRoot.AddComponent<BatGroundTapFeedback>();
        }

        // Blade
        GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
        blade.name = "Blade";
        blade.transform.SetParent(batRoot.transform, false);
        blade.transform.localPosition = new Vector3(0f, 0.30f, 0f);
        blade.transform.localScale = new Vector3(0.108f, 0.60f, 0.065f);
        if (batLayer != -1) blade.layer = batLayer;

        BoxCollider bladeCol = blade.GetComponent<BoxCollider>();
        bladeCol.sharedMaterial = batMat;

        Renderer bladeRend = blade.GetComponent<Renderer>();
        bladeRend.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.88f, 0.74f, 0.52f)
        };

        // Handle
        GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        handle.name = "Handle";
        handle.transform.SetParent(batRoot.transform, false);
        handle.transform.localPosition = new Vector3(0f, 0.75f, 0f);
        handle.transform.localScale = new Vector3(0.036f, 0.15f, 0.036f);
        if (batLayer != -1) handle.layer = batLayer;

        Object.DestroyImmediate(handle.GetComponent<Collider>());
        CapsuleCollider handleCol = handle.AddComponent<CapsuleCollider>();
        handleCol.radius = 0.5f;
        handleCol.height = 2.0f;
        handleCol.direction = 1;
        handleCol.sharedMaterial = batMat;

        Renderer handleRend = handle.GetComponent<Renderer>();
        handleRend.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.12f, 0.12f, 0.14f)
        };

        // Attach Points
        GameObject topAttach = new GameObject("PrimaryAttachTop");
        topAttach.transform.SetParent(batRoot.transform, false);
        topAttach.transform.localPosition = new Vector3(0f, 0.85f, 0f);

        GameObject bottomAttach = new GameObject("SecondaryAttachBottom");
        bottomAttach.transform.SetParent(batRoot.transform, false);
        bottomAttach.transform.localPosition = new Vector3(0f, 0.68f, 0f);

        grab.attachTransform = topAttach.transform;
        grab.secondaryAttachTransform = bottomAttach.transform;
        twoHanded.primaryAttachTop = topAttach.transform;
        twoHanded.secondaryAttachBottom = bottomAttach.transform;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(batRoot, prefabPath);
        Object.DestroyImmediate(batRoot);
        return prefab;
    }

    public static void BuildFullScene(GameObject ballPrefab, GameObject batPrefab, PhysicsMaterial pitchMat)
    {
        Scene scene = EditorSceneManager.GetActiveScene();

        // Clean up previous generated objects
        foreach (string objName in new[]
        {
            "--- VR CRICKET ENVIRONMENT ---",
            "--- INTERNATIONAL CRICKET STADIUM ---",
            "--- BOWLER SYSTEM ---",
            "XR Origin (XR Rig)",
            "XR Interaction Simulator",
            "XR Interaction Manager",
            "CricketGameManager",
            "CricketBat_InHand"
        })
        {
            GameObject existing = GameObject.Find(objName);
            if (existing != null) Object.DestroyImmediate(existing);
        }

        // Remove non-XR Main Camera if present
        GameObject flatCam = GameObject.Find("Main Camera");
        if (flatCam != null && flatCam.GetComponentInParent<XROrigin>() == null)
        {
            Object.DestroyImmediate(flatCam);
        }

        // 1. XR Interaction Manager & EventSystem
        GameObject imObj = new GameObject("XR Interaction Manager");
        imObj.AddComponent<XRInteractionManager>();

        EventSystem existingEs = Object.FindAnyObjectByType<EventSystem>();
        if (existingEs == null)
        {
            GameObject esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
            esObj.AddComponent<XRUIInputModule>();
        }

        // 2. International Floodlit Stadium
        GameObject stadiumHost = new GameObject("StadiumBuilderHost");
        StadiumBuilder builder = stadiumHost.AddComponent<StadiumBuilder>();
        builder.BuildInternationalStadium();
        Object.DestroyImmediate(stadiumHost);

        // 3. Pitch, Outfield TeleportationArea, Creases, Stumps
        GameObject envRoot = new GameObject("--- VR CRICKET ENVIRONMENT ---");

        GameObject pitch = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pitch.name = "Pitch_22Yards";
        pitch.tag = "Pitch";
        int pitchLayer = LayerMask.NameToLayer(PITCH_LAYER);
        if (pitchLayer != -1) pitch.layer = pitchLayer;

        pitch.transform.SetParent(envRoot.transform, false);
        pitch.transform.position = new Vector3(0f, -0.05f, 10.06f);
        pitch.transform.localScale = new Vector3(3.05f, 0.10f, 22.56f);
        pitch.GetComponent<BoxCollider>().sharedMaterial = pitchMat;
        pitch.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.76f, 0.68f, 0.50f)
        };

        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Stadium_Outfield";
        if (pitchLayer != -1) ground.layer = pitchLayer;
        ground.transform.SetParent(envRoot.transform, false);
        ground.transform.position = new Vector3(0f, -0.06f, 10.06f);
        ground.transform.localScale = new Vector3(15f, 1f, 15f);
        ground.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.22f, 0.46f, 0.14f)
        };
        ground.AddComponent<TeleportationArea>();

        GameObject creases = new GameObject("Crease_Markings");
        creases.transform.SetParent(envRoot.transform, false);
        Material whiteLineMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.white };

        GameObject poppingCrease = CreateLineMarker("PoppingCrease_Batsman", creases.transform, new Vector3(0f, 0.002f, 1.22f), new Vector3(3.66f, 0.002f, 0.03f), whiteLineMat);
        CreateLineMarker("BowlingCrease_Batsman", creases.transform, new Vector3(0f, 0.002f, 0.00f), new Vector3(2.64f, 0.002f, 0.03f), whiteLineMat);
        CreateLineMarker("ReturnCrease_Left", creases.transform, new Vector3(-1.32f, 0.002f, 0.00f), new Vector3(0.03f, 0.002f, 2.44f), whiteLineMat);
        CreateLineMarker("ReturnCrease_Right", creases.transform, new Vector3(1.32f, 0.002f, 0.00f), new Vector3(0.03f, 0.002f, 2.44f), whiteLineMat);
        CreateLineMarker("BowlingCrease_Bowler", creases.transform, new Vector3(0f, 0.002f, 20.12f), new Vector3(2.64f, 0.002f, 0.03f), whiteLineMat);
        CreateLineMarker("PoppingCrease_Bowler", creases.transform, new Vector3(0f, 0.002f, 18.90f), new Vector3(3.66f, 0.002f, 0.03f), whiteLineMat);

        GameObject battingStumps = CreateStumpsSet("Batting_Stumps", envRoot.transform, new Vector3(0f, 0f, 0f));
        StumpsController batStumpCtrl = battingStumps.AddComponent<StumpsController>();
        batStumpCtrl.isBattingEnd = true;

        GameObject bowlingStumps = CreateStumpsSet("Bowling_Stumps", envRoot.transform, new Vector3(0f, 0f, 20.12f));
        StumpsController bowlStumpCtrl = bowlingStumps.AddComponent<StumpsController>();
        bowlStumpCtrl.isBattingEnd = false;

        // 4. Bowler System
        GameObject bowlerRoot = new GameObject("--- BOWLER SYSTEM ---");
        GameObject bowlerObj = new GameObject("FastBowler");
        bowlerObj.transform.SetParent(bowlerRoot.transform, false);
        bowlerObj.transform.position = new Vector3(0.5f, 0f, 28.0f);
        bowlerObj.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        GameObject handSocket = new GameObject("RightHandSocket");
        handSocket.transform.SetParent(bowlerObj.transform, false);
        handSocket.transform.localPosition = new Vector3(0.35f, 2.15f, 0.2f);

        BallSpawner spawner = bowlerObj.AddComponent<BallSpawner>();
        spawner.ballPrefab = ballPrefab;
        spawner.bowlerHandSocket = handSocket.transform;
        spawner.battingStumpBase = battingStumps.transform;
        spawner.deliverySpeedKmh = 140f;
        spawner.deliveryLength = BallSpawner.DeliveryLength.GoodLength;
        spawner.swingType = BallSpawner.SwingType.Outswing;

        BowlerController bController = bowlerObj.AddComponent<BowlerController>();
        bController.ballSpawner = spawner;

        // 5. Official XRI 3.6.1 XR Origin (XR Rig) + XR Interaction Simulator
        GameObject xrOriginAsset = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefabPath);
        GameObject xrSimAsset = AssetDatabase.LoadAssetAtPath<GameObject>(XRSimulatorPrefabPath);

        VRCricketPlayerRig playerRig = null;
        if (xrOriginAsset != null)
        {
            GameObject xrRigInstance = (GameObject)PrefabUtility.InstantiatePrefab(xrOriginAsset);
            xrRigInstance.name = "XR Origin (XR Rig)";
            playerRig = xrRigInstance.AddComponent<VRCricketPlayerRig>();
            playerRig.poppingCreaseMarker = poppingCrease.transform;
            playerRig.stance = VRCricketPlayerRig.BatsmanStance.RightHanded;
            playerRig.RecenterAtCrease();
        }

        if (xrSimAsset != null)
        {
            GameObject simInstance = (GameObject)PrefabUtility.InstantiatePrefab(xrSimAsset);
            simInstance.name = "XR Interaction Simulator";
        }

        // 6. Cricket Bat
        GameObject liveBat = (GameObject)PrefabUtility.InstantiatePrefab(batPrefab);
        liveBat.name = "CricketBat_InHand";
        liveBat.transform.position = new Vector3(0.08f, 0.55f, 1.22f);

        BatCollision liveBatCol = liveBat.GetComponent<BatCollision>();
        if (liveBatCol != null)
        {
            liveBatCol.sweetSpotHitClip = CreateSyntheticAudioClip("BatSweetSpotCrack", 340f, 0.14f);
            liveBatCol.edgeHitClip = CreateSyntheticAudioClip("BatEdgeSnick", 760f, 0.08f);
        }

        // 7. Cricket Game Manager & VR Scoreboard UI
        GameObject gmObj = new GameObject("CricketGameManager");
        CricketGameManager gm = gmObj.AddComponent<CricketGameManager>();
        gm.bowlerController = bController;
        gm.ballSpawner = spawner;
        gm.battingStumps = batStumpCtrl;
        gm.playerRig = playerRig;
        gm.vrBat = liveBat.GetComponent<TwoHandedVRBat>();
        gmObj.AddComponent<VRScoreboardUI>();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    private static GameObject CreateLineMarker(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
        line.name = name;
        line.transform.SetParent(parent, false);
        line.transform.localPosition = localPos;
        line.transform.localScale = localScale;
        line.GetComponent<Renderer>().sharedMaterial = mat;
        Object.DestroyImmediate(line.GetComponent<Collider>());
        return line;
    }

    private static GameObject CreateStumpsSet(string name, Transform parent, Vector3 worldPos)
    {
        GameObject stumpsRoot = new GameObject(name);
        stumpsRoot.tag = "Stumps";
        int stumpsLayer = LayerMask.NameToLayer(STUMPS_LAYER);
        if (stumpsLayer != -1) stumpsRoot.layer = stumpsLayer;
        stumpsRoot.transform.SetParent(parent, false);
        stumpsRoot.transform.position = worldPos;

        Material woodMat = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.88f, 0.72f, 0.40f)
        };

        float[] xOffsets = new float[] { -0.10f, 0.00f, 0.10f };
        for (int i = 0; i < xOffsets.Length; i++)
        {
            GameObject stump = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stump.name = $"Stump_{i}";
            stump.transform.SetParent(stumpsRoot.transform, false);
            stump.transform.localPosition = new Vector3(xOffsets[i], 0.355f, 0f);
            stump.transform.localScale = new Vector3(0.035f, 0.355f, 0.035f);
            stump.GetComponent<Renderer>().sharedMaterial = woodMat;
            if (stumpsLayer != -1) stump.layer = stumpsLayer;
            stump.tag = "Stumps";
        }

        GameObject bails = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bails.name = "Bails";
        bails.transform.SetParent(stumpsRoot.transform, false);
        bails.transform.localPosition = new Vector3(0f, 0.72f, 0f);
        bails.transform.localScale = new Vector3(0.24f, 0.02f, 0.025f);
        bails.GetComponent<Renderer>().sharedMaterial = woodMat;
        if (stumpsLayer != -1) bails.layer = stumpsLayer;
        bails.tag = "Stumps";

        BoxCollider boxCol = stumpsRoot.AddComponent<BoxCollider>();
        boxCol.center = new Vector3(0f, 0.36f, 0f);
        boxCol.size = new Vector3(0.24f, 0.72f, 0.06f);

        return stumpsRoot;
    }

    private static AudioClip CreateSyntheticAudioClip(string name, float freq, float duration)
    {
        int sampleRate = 44100;
        int sampleCount = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create(name, sampleCount, 1, sampleRate, false);
        float[] samples = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float envelope = Mathf.Exp(-t * 32f);
            samples[i] = Mathf.Sin(2 * Mathf.PI * freq * t) * envelope;
        }
        clip.SetData(samples, 0);
        return clip;
    }
}
