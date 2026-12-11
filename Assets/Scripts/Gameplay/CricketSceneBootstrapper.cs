using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Runtime bootstrapper that automatically guarantees that the VR Rig (XROrigin + Controllers),
/// XR Interaction Manager, EventSystem (XRUIInputModule), XR Interaction Simulator (when no HMD),
/// International Floodlit Stadium, 22-yard pitch, stumps, bowler, VR bat, and Cricket Game Manager
/// are all spawned and wired so the user can step into the stadium as a batsman and play immediately.
/// </summary>
[DefaultExecutionOrder(-100)]
public class CricketSceneBootstrapper : MonoBehaviour
{
    [Header("VR Rig & Simulator Prefabs")]
    [Tooltip("Assign Samples/XR Interaction Toolkit/3.6.1/Starter Assets/Prefabs/XR Origin (XR Rig).prefab")]
    public GameObject xrOriginPrefab;
    [Tooltip("Assign Samples/XR Interaction Toolkit/3.6.1/XR Interaction Simulator/XR Interaction Simulator.prefab")]
    public GameObject xrSimulatorPrefab;

    [Header("Physic Materials")]
    public PhysicsMaterial pitchTurfMaterial;
    public PhysicsMaterial batWillowMaterial;
    public PhysicsMaterial cricketBallMaterial;

    [Header("Auto-Spawn Settings")]
    public bool autoBuildOnPlay = true;
    public bool autoBowlOnStart = true;
    public float bowlerInitialPace = 140f; // km/h

    private BowlerController _activeBowler;
    private bool _isHmdRunning = false;
    private readonly List<XRDisplaySubsystem> _displays = new List<XRDisplaySubsystem>();

    private void Awake()
    {
        if (!autoBuildOnPlay) return;

        LoadOrAssignMaterials();
        EnsureXRCoreSystems();
        EnsureEnvironmentSetup();
        EnsureVRPlayerRig();
        EnsureGameSystems();
    }

    private void Start()
    {
        _activeBowler = FindAnyObjectByType<BowlerController>();

        _displays.Clear();
        SubsystemManager.GetSubsystems(_displays);
        foreach (var d in _displays)
        {
            if (d.running) { _isHmdRunning = true; break; }
        }
        if (!_isHmdRunning &&
            UnityEngine.XR.Management.XRGeneralSettings.Instance != null &&
            UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager != null &&
            UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager.activeLoader != null)
        {
            _isHmdRunning = true;
        }

        bool walkOutHoldingFirstBall = PavilionWalkOutSequence.Instance != null && PavilionWalkOutSequence.Instance.IsWalkOutActive;
        if (autoBowlOnStart && _activeBowler != null && !walkOutHoldingFirstBall)
        {
            _activeBowler.Invoke(nameof(BowlerController.StartDelivery), 2.0f);
        }
    }

    private void LoadOrAssignMaterials()
    {
        if (pitchTurfMaterial == null)
            pitchTurfMaterial = Resources.Load<PhysicsMaterial>("PhysicsMaterials/PitchTurf_PhysicMaterial");
        if (batWillowMaterial == null)
            batWillowMaterial = Resources.Load<PhysicsMaterial>("PhysicsMaterials/BatWillow_PhysicMaterial");
        if (cricketBallMaterial == null)
            cricketBallMaterial = Resources.Load<PhysicsMaterial>("PhysicsMaterials/CricketBall_PhysicMaterial");
    }

    private void EnsureXRCoreSystems()
    {
        if (FindAnyObjectByType<XRInteractionManager>() == null)
        {
            GameObject imObj = new GameObject("XR Interaction Manager");
            imObj.AddComponent<XRInteractionManager>();
        }

        EventSystem es = FindAnyObjectByType<EventSystem>();
        if (es == null)
        {
            GameObject esObj = new GameObject("EventSystem");
            esObj.AddComponent<EventSystem>();
            esObj.AddComponent<XRUIInputModule>();
        }
        else if (es.GetComponent<XRUIInputModule>() == null)
        {
            // Ensure VR controllers can click World-Space canvases
            var standalone = es.GetComponent<BaseInputModule>();
            if (standalone != null) Destroy(standalone);
            es.gameObject.AddComponent<XRUIInputModule>();
        }
    }

    private void EnsureEnvironmentSetup()
    {
        // 0. Build (or upgrade legacy dusk / pre-pavilion) Modern Daytime International Cricket Stadium
        GameObject existingStadium = GameObject.Find("--- INTERNATIONAL CRICKET STADIUM ---");
        bool needsDaytimeUpgrade = existingStadium == null ||
                                   existingStadium.transform.Find("Daytime_SkyDome") == null ||
                                   existingStadium.transform.Find("SquareOfWicket_3Story_Pavilion/Center_BenchGloves3D") == null;
        if (needsDaytimeUpgrade)
        {
            StadiumBuilder builder = gameObject.GetComponent<StadiumBuilder>();
            if (builder == null) builder = gameObject.AddComponent<StadiumBuilder>();
            builder.BuildInternationalStadium();
        }

        // 1. Pitch & Crease Markings & Stumps
        if (GameObject.Find("Pitch_22Yards") == null && GameObject.FindWithTag("Pitch") == null)
        {
            BuildRuntimePitchAndCreases();
        }
        EnsureFlatPitchColliderAndPhysics();

        // 2. VR Cricket Bat
        BatCollision existingBat = FindAnyObjectByType<BatCollision>();
        if (existingBat == null)
        {
            BuildRuntimeBat();
        }
        else if (existingBat.GetComponent<BatGroundTapFeedback>() == null)
        {
            existingBat.gameObject.AddComponent<BatGroundTapFeedback>();
        }

        // 3. Animated Fast Bowler
        BowlerController existingBowler = FindAnyObjectByType<BowlerController>();
        if (existingBowler == null)
        {
            BuildRuntimeBowler();
        }
        else if (existingBowler.bowlerVisualRoot == null)
        {
            BallSpawner existingSpawner = existingBowler.GetComponent<BallSpawner>();
            AttachVisualRigToBowler(existingBowler.gameObject, existingBowler, existingSpawner);
        }

        // 4. 3D Wicket Keeper (Dynamic Spin/Fast Positioning, IK Ball Tracking, Caught Behind & Stumping)
        if (FindAnyObjectByType<WicketKeeperController>() == null)
        {
            GameObject keeperObj = new GameObject("Wicket_Keeper");
            keeperObj.AddComponent<WicketKeeperController>();
        }

        // 5. 9 Distinct 3D Stadium Fielders (Completes 11-Player Fielding Team)
        if (FindAnyObjectByType<FieldingManager>() == null)
        {
            GameObject fieldingObj = new GameObject("Fielding_Manager");
            fieldingObj.AddComponent<FieldingManager>();
        }

        // 6. Dynamic Match-Reactive 3D Stadium Crowd Audio Manager
        if (FindAnyObjectByType<CrowdAudioManager>() == null)
        {
            GameObject crowdAudioObj = new GameObject("Crowd_Audio_Manager");
            crowdAudioObj.AddComponent<CrowdAudioManager>();
        }

        // 7. Authentic MCC 5-Step LBW Rule Engine & Distinct Pad-Impact SFX
        if (FindAnyObjectByType<LBWSystem>() == null)
        {
            GameObject lbwObj = new GameObject("LBW_System");
            lbwObj.AddComponent<LBWSystem>();
        }

        // 8. Zero-Impact Broadcast Camera Rig, Bat-Hit Ball Tracker & Unified Wicket/Boundary Highlight Recorder
        if (FindAnyObjectByType<BroadcastCameraRig>() == null)
        {
            GameObject bcObj = new GameObject("Broadcast_And_Highlight_System");
            bcObj.AddComponent<BroadcastCameraRig>();
            bcObj.AddComponent<WicketHighlightRecorder>();
            bcObj.AddComponent<MatchHighlightManager>();
        }

        // 9. VR Eye Tracking, 5-Point Calibration, 74-Target Validation, Holmqvist Metrics & Ball Smooth Pursuit
        if (FindAnyObjectByType<VREyeTrackingManager>() == null)
        {
            GameObject eyeObj = new GameObject("Eye_Tracking_System");
            eyeObj.AddComponent<VREyeTrackingManager>();
            eyeObj.AddComponent<EyeTrackingValidationSuite>();
            eyeObj.AddComponent<BallSmoothPursuitGazeTracker>();
            eyeObj.AddComponent<EyeTrackingLabUI>();
        }

        // 10. Event-Based Hinglish/English Commentary + Night Match Fireworks & VR-Safe Floodlight Show
        if (FindAnyObjectByType<CommentaryManager>() == null)
        {
            GameObject commObj = new GameObject("Commentary_And_Pyro_System");
            commObj.AddComponent<CommentaryManager>();
            commObj.AddComponent<StadiumPyroAndLightShow>();
        }

        // 11. VR Player Pavilion Spawn & Walk-Out to Batting Crease Sequence
        if (FindAnyObjectByType<PavilionWalkOutSequence>() == null)
        {
            GameObject walkObj = new GameObject("Pavilion_WalkOut_Sequence");
            walkObj.AddComponent<PavilionWalkOutSequence>();
        }
    }

    private void EnsureVRPlayerRig()
    {
        XROrigin existingOrigin = FindAnyObjectByType<XROrigin>();

        if (existingOrigin == null && xrOriginPrefab != null)
        {
            // Remove flat fallback Main Camera so only the VR Head-Tracked Camera is active
            GameObject flatCam = GameObject.Find("Main Camera");
            if (flatCam != null && flatCam.GetComponentInParent<XROrigin>() == null)
            {
                Destroy(flatCam);
            }

            GameObject rigObj = Instantiate(xrOriginPrefab);
            rigObj.name = "XR Origin (XR Rig)";
            existingOrigin = rigObj.GetComponent<XROrigin>();
        }

        if (existingOrigin != null)
        {
            VRCricketPlayerRig playerRig = existingOrigin.GetComponent<VRCricketPlayerRig>();
            if (playerRig == null)
            {
                playerRig = existingOrigin.gameObject.AddComponent<VRCricketPlayerRig>();
            }

            GameObject creaseObj = GameObject.Find("PoppingCrease_Batsman");
            if (creaseObj != null)
            {
                playerRig.poppingCreaseMarker = creaseObj.transform;
            }
            playerRig.RecenterAtCrease();
        }

        // Spawn XR Interaction Simulator ONLY when no OpenXR loader / physical VR HMD is active
        bool hasActiveXrLoader = UnityEngine.XR.Management.XRGeneralSettings.Instance != null &&
                                 UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager != null &&
                                 UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager.activeLoader != null;

        if (!hasActiveXrLoader && xrSimulatorPrefab != null && FindAnyObjectByType<UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation.XRInteractionSimulator>(FindObjectsInactive.Include) == null)
        {
            GameObject simObj = Instantiate(xrSimulatorPrefab);
            simObj.name = "XR Interaction Simulator";
        }

        HideFloatingSimulatorOverlayPanels();
    }

    /// <summary>
    /// Hides the giant floating black/white "Input Selection" / XR Device Simulator UI canvas
    /// so it never hovers over the stadium stands or casts a shadow across the outfield.
    /// </summary>
    private void HideFloatingSimulatorOverlayPanels()
    {
        var simulators = FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation.XRInteractionSimulator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var sim in simulators)
        {
            if (sim == null) continue;
            Canvas[] canvases = sim.GetComponentsInChildren<Canvas>(true);
            foreach (Canvas c in canvases)
            {
                c.gameObject.SetActive(false);
            }
            Renderer[] rends = sim.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in rends)
            {
                r.enabled = false;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
    }

    private void EnsureGameSystems()
    {
        CricketGameManager gm = FindAnyObjectByType<CricketGameManager>();
        if (gm == null)
        {
            GameObject gmObj = new GameObject("CricketGameManager");
            gm = gmObj.AddComponent<CricketGameManager>();
        }
        gm.RefreshReferences();

        if (FindAnyObjectByType<VRScoreboardUI>() == null)
        {
            gm.gameObject.AddComponent<VRScoreboardUI>();
        }

        if (FindAnyObjectByType<CricketLBWManager>() == null)
        {
            gm.gameObject.AddComponent<CricketLBWManager>();
        }

        if (FindAnyObjectByType<TemporalOcclusionManager>() == null)
        {
            gm.gameObject.AddComponent<TemporalOcclusionManager>();
        }

        if (FindAnyObjectByType<TemporalOcclusionTrainingUI>() == null)
        {
            gm.gameObject.AddComponent<TemporalOcclusionTrainingUI>();
        }

        if (FindAnyObjectByType<BowlerAIAgent>() == null)
        {
            gm.gameObject.AddComponent<BowlerAIAgent>();
        }

        if (FindAnyObjectByType<MatchTelemetryLogger>() == null)
        {
            gm.gameObject.AddComponent<MatchTelemetryLogger>();
        }

        if (FindAnyObjectByType<ThirdUmpireDRSManager>() == null)
        {
            gm.gameObject.AddComponent<ThirdUmpireDRSManager>();
        }

        if (FindAnyObjectByType<MatchModeManager>() == null)
        {
            gm.gameObject.AddComponent<MatchModeManager>();
        }
    }

    private void BuildRuntimePitchAndCreases()
    {
        GameObject envRoot = new GameObject("--- VR CRICKET ENVIRONMENT ---");

        // Pitch (22 yards = 20.12m between stumps, 22.56m total length, 3.05m width)
        GameObject pitch = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pitch.name = "Pitch_22Yards";
        pitch.tag = "Pitch";
        int pitchLayer = LayerMask.NameToLayer("Pitch");
        if (pitchLayer != -1) pitch.layer = pitchLayer;

        pitch.transform.SetParent(envRoot.transform, false);
        pitch.transform.position = new Vector3(0f, -0.05f, 10.06f);
        pitch.transform.localScale = new Vector3(3.05f, 0.10f, 22.56f);

        BoxCollider pitchCol = pitch.GetComponent<BoxCollider>();
        pitchCol.sharedMaterial = BallPhysics.GetOrCreateCricketPitchPhysicsMaterial();

        Renderer pitchRend = pitch.GetComponent<Renderer>();
        pitchRend.material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.76f, 0.68f, 0.50f)
        };

        // Outfield Collider + TeleportationArea so VR player can teleport/explore stadium
        GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Stadium_Outfield";
        if (pitchLayer != -1) ground.layer = pitchLayer;
        ground.transform.SetParent(envRoot.transform, false);
        ground.transform.position = new Vector3(0f, -0.06f, 10.06f);
        ground.transform.localScale = new Vector3(15f, 1f, 15f);
        ground.GetComponent<Renderer>().material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            color = new Color(0.22f, 0.46f, 0.14f)
        };
        ground.AddComponent<TeleportationArea>();

        // Crease Markings
        GameObject creases = new GameObject("Crease_Markings");
        creases.transform.SetParent(envRoot.transform, false);
        Material whiteMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.white };

        CreateLineMarker("PoppingCrease_Batsman", creases.transform, new Vector3(0f, 0.002f, 1.22f), new Vector3(3.66f, 0.002f, 0.03f), whiteMat);
        CreateLineMarker("BowlingCrease_Batsman", creases.transform, new Vector3(0f, 0.002f, 0.00f), new Vector3(2.64f, 0.002f, 0.03f), whiteMat);
        CreateLineMarker("ReturnCrease_Left", creases.transform, new Vector3(-1.32f, 0.002f, 0.00f), new Vector3(0.03f, 0.002f, 2.44f), whiteMat);
        CreateLineMarker("ReturnCrease_Right", creases.transform, new Vector3(1.32f, 0.002f, 0.00f), new Vector3(0.03f, 0.002f, 2.44f), whiteMat);

        CreateLineMarker("BowlingCrease_Bowler", creases.transform, new Vector3(0f, 0.002f, 20.12f), new Vector3(2.64f, 0.002f, 0.03f), whiteMat);
        CreateLineMarker("PoppingCrease_Bowler", creases.transform, new Vector3(0f, 0.002f, 18.90f), new Vector3(3.66f, 0.002f, 0.03f), whiteMat);

        // Stumps with real physics breakup
        GameObject batStumps = CreateStumpsSet("Batting_Stumps", envRoot.transform, new Vector3(0f, 0f, 0f));
        StumpsController batStumpCtrl = batStumps.AddComponent<StumpsController>();
        batStumpCtrl.isBattingEnd = true;

        GameObject bowlStumps = CreateStumpsSet("Bowling_Stumps", envRoot.transform, new Vector3(0f, 0f, 20.12f));
        StumpsController bowlStumpCtrl = bowlStumps.AddComponent<StumpsController>();
        bowlStumpCtrl.isBattingEnd = false;
    }

    /// <summary>
    /// Enforces 120 Hz physics timestep and guarantees the playable cricket pitch uses a single,
    /// perfectly flat BoxCollider with CricketPitchMaterial (no bumpy MeshColliders).
    /// </summary>
    private void EnsureFlatPitchColliderAndPhysics()
    {
        Time.fixedDeltaTime = 0.0111f; // 90 Hz VR-synced physics timestep (prevents spiral-of-death)

        GameObject pitch = GameObject.Find("Pitch_22Yards");
        if (pitch == null) pitch = GameObject.FindWithTag("Pitch");
        if (pitch == null) return;

        // Remove any bumpy MeshCollider on the clay strip
        MeshCollider meshCol = pitch.GetComponent<MeshCollider>();
        if (meshCol != null) Destroy(meshCol);

        BoxCollider boxCol = pitch.GetComponent<BoxCollider>();
        if (boxCol == null) boxCol = pitch.AddComponent<BoxCollider>();
        boxCol.isTrigger = false;
        boxCol.sharedMaterial = BallPhysics.GetOrCreateCricketPitchPhysicsMaterial();
    }

    private void BuildRuntimeBat()
    {
        GameObject batRoot = new GameObject("CricketBat");
        batRoot.tag = "Bat";
        int batLayer = LayerMask.NameToLayer("Bat");
        if (batLayer != -1) batRoot.layer = batLayer;

        batRoot.transform.position = new Vector3(0.08f, 0.55f, 1.22f);
        batRoot.transform.rotation = Quaternion.identity;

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
        batCol.sweetSpotHitClip = CreateSyntheticAudioClip("BatSweetSpotCrack", 340f, 0.14f);
        batCol.edgeHitClip = CreateSyntheticAudioClip("BatEdgeSnick", 760f, 0.08f);
        batCol.handleHitClip = CreateSyntheticAudioClip("BatHandleThud", 190f, 0.12f);
        if (batRoot.GetComponent<BatGroundTapFeedback>() == null)
        {
            batRoot.AddComponent<BatGroundTapFeedback>();
        }

        // Blade
        GameObject blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
        blade.name = "Blade";
        blade.transform.SetParent(batRoot.transform, false);
        blade.transform.localPosition = new Vector3(0f, 0.30f, 0f);
        blade.transform.localScale = new Vector3(0.144f, 0.60f, 0.075f);
        if (batLayer != -1) blade.layer = batLayer;
        BoxCollider bCol = blade.GetComponent<BoxCollider>();
        if (batWillowMaterial != null) bCol.sharedMaterial = batWillowMaterial;
        blade.GetComponent<Renderer>().material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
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
        Destroy(handle.GetComponent<Collider>());
        CapsuleCollider hCol = handle.AddComponent<CapsuleCollider>();
        hCol.radius = 1.25f;
        hCol.height = 2.2f;
        hCol.direction = 1;
        if (batWillowMaterial != null) hCol.sharedMaterial = batWillowMaterial;
        handle.GetComponent<Renderer>().material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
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
    }

    private void BuildRuntimeBowler()
    {
        GameObject bowlerRoot = new GameObject("--- BOWLER SYSTEM ---");
        GameObject bowlerObj = new GameObject("FastBowler");
        bowlerObj.transform.SetParent(bowlerRoot.transform, false);
        bowlerObj.transform.position = new Vector3(0.5f, 0f, 28.0f);
        bowlerObj.transform.rotation = Quaternion.Euler(0f, 180f, 0f);

        BallSpawner spawner = bowlerObj.AddComponent<BallSpawner>();
        spawner.ballPrefab = BuildRuntimeBallPrefab();
        spawner.deliverySpeedKmh = bowlerInitialPace;
        spawner.deliveryLength = BallSpawner.DeliveryLength.GoodLength;
        spawner.swingType = BallSpawner.SwingType.Outswing;

        BowlerController bController = bowlerObj.AddComponent<BowlerController>();
        bController.ballSpawner = spawner;
        bController.autoRepeatDeliveries = true;
        bController.deliveryInterval = 15.0f;

        AttachVisualRigToBowler(bowlerObj, bController, spawner);
    }

    private void AttachVisualRigToBowler(GameObject bowlerObj, BowlerController bController, BallSpawner spawner)
    {
        Transform staleSocket = bowlerObj.transform.Find("RightHandSocket");
        if (staleSocket != null) Destroy(staleSocket.gameObject);

        var rig = BowlerVisualBuilder.BuildArticulatedBowler(bowlerObj.transform);

        if (spawner != null)
        {
            spawner.bowlerHandSocket = rig.handSocket;
            if (spawner.battingStumpBase == null)
            {
                GameObject battingStumps = GameObject.Find("Batting_Stumps");
                if (battingStumps != null) spawner.battingStumpBase = battingStumps.transform;
            }
            spawner.PrepareBallInHand();
        }

        bController.bowlerVisualRoot = rig.visualRoot;
        bController.torsoPivot = rig.torsoPivot;
        bController.headPivot = rig.headPivot;
        bController.bowlingArmPivot = rig.bowlingShoulderPivot;
        bController.bowlingElbowPivot = rig.bowlingElbowPivot;
        bController.bowlingWristPivot = rig.bowlingWristPivot;
        bController.nonBowlingArmPivot = rig.nonBowlingShoulderPivot;
        bController.nonBowlingElbowPivot = rig.nonBowlingElbowPivot;
        bController.leftLegTransform = rig.leftHipPivot;
        bController.leftKneePivot = rig.leftKneePivot;
        bController.rightLegTransform = rig.rightHipPivot;
        bController.rightKneePivot = rig.rightKneePivot;
    }

    private GameObject BuildRuntimeBallPrefab()
    {
        GameObject ballObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ballObj.name = "CricketBall_Prefab";
        ballObj.tag = "Ball";
        int ballLayer = LayerMask.NameToLayer("CricketBall");
        if (ballLayer != -1) ballObj.layer = ballLayer;

        ballObj.transform.localScale = Vector3.one * 0.072f;
        SphereCollider col = ballObj.GetComponent<SphereCollider>();
        col.radius = 0.5f;
        if (cricketBallMaterial != null) col.sharedMaterial = cricketBallMaterial;

        Rigidbody rb = ballObj.AddComponent<Rigidbody>();
        rb.mass = 0.16f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        BallPhysics bp = ballObj.AddComponent<BallPhysics>();
        bp.ballMass = 0.16f;
        bp.ballRadius = 0.036f;
        bp.pitchBounceClip = CreateSyntheticAudioClip("PitchBounce", 180f, 0.09f);

        TrailRenderer trail = ballObj.AddComponent<TrailRenderer>();
        trail.time = 0.25f;
        trail.startWidth = 0.02f;
        trail.endWidth = 0.0f;
        trail.enabled = false; // Disabled in live VR gameplay (no red trajectory line)
        bp.ballTrail = trail;

        ballObj.GetComponent<Renderer>().sharedMaterial = BallPhysics.GetOrCreateLeatherMaterial();

        ballObj.SetActive(false);
        return ballObj;
    }

    private void CreateLineMarker(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
    {
        GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
        line.name = name;
        line.transform.SetParent(parent, false);
        line.transform.localPosition = localPos;
        line.transform.localScale = localScale;
        line.GetComponent<Renderer>().material = mat;
        Destroy(line.GetComponent<Collider>());
    }

    private GameObject CreateStumpsSet(string name, Transform parent, Vector3 worldPos)
    {
        GameObject stumpsRoot = new GameObject(name);
        stumpsRoot.tag = "Stumps";
        int stumpsLayer = LayerMask.NameToLayer("Stumps");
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
            stump.GetComponent<Renderer>().material = woodMat;
            if (stumpsLayer != -1) stump.layer = stumpsLayer;
            stump.tag = "Stumps";
        }

        GameObject bails = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bails.name = "Bails";
        bails.transform.SetParent(stumpsRoot.transform, false);
        bails.transform.localPosition = new Vector3(0f, 0.72f, 0f);
        bails.transform.localScale = new Vector3(0.24f, 0.02f, 0.025f);
        bails.GetComponent<Renderer>().material = woodMat;
        if (stumpsLayer != -1) bails.layer = stumpsLayer;
        bails.tag = "Stumps";

        BoxCollider boxCol = stumpsRoot.AddComponent<BoxCollider>();
        boxCol.center = new Vector3(0f, 0.36f, 0f);
        boxCol.size = new Vector3(0.24f, 0.72f, 0.06f);

        return stumpsRoot;
    }

    private AudioClip CreateSyntheticAudioClip(string clipName, float freq, float duration)
    {
        int sampleRate = 44100;
        int sampleCount = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create(clipName, sampleCount, 1, sampleRate, false);
        float[] samples = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            float t = (float)i / sampleRate;
            float envelope = Mathf.Exp(-t * 32f);
            samples[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * envelope;
        }
        clip.SetData(samples, 0);
        return clip;
    }

    private void OnGUI()
    {
        if (_isHmdRunning) return;

        var gm = CricketGameManager.Instance;
        string scoreLine = gm != null ? $"{gm.runs}/{gm.wickets} ({gm.OversFormatted} ov) • {gm.lastOutcomeBanner}" : "Initializing...";
        string bowlerStatus = (_activeBowler != null && _activeBowler.IsBowling) ? "<color=orange>BOWLING...</color>" : "<color=lime>READY</color>";

        GUIStyle boxStyle = new GUIStyle(GUI.skin.box)
        {
            fontSize = 13,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };

        float width = 580f;
        float height = 74f;
        float x = (Screen.width - width) * 0.5f;
        float y = 12f;

        string hudText = $"<b>VR CRICKET SIMULATOR</b>  |  {scoreLine}\n" +
                         $"Bowler: {bowlerStatus} | <b>[SPACE]</b> Bowl  <b>[G]</b> Hold Bat  <b>[R]</b> Guard  <b>[T]</b> Delivery Mode  <b>[1-5]</b> Presets";

        GUI.Box(new Rect(x, y, width, height), hudText, boxStyle);
    }
}
