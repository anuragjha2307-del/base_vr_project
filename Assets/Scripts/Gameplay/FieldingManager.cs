using System;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Manages all 9 distinct stadium fielders (11-player fielding team with Bowler & Wicket Keeper):
/// - Dynamic Fielding Presets: Powerplay (7 in / 2 out), Balanced (5 in / 4 out), Death Overs (4 in / 5 out)
///   with smooth jogging transitions and automatic X-axis mirroring on SWITCH RH/LH.
/// - VR Laser Pointer Drag-and-Drop: Point VR controller ray at any fielder before bowler run-up,
///   hold trigger to aim a glowing target marker on the green outfield, release to command the fielder to jog there.
/// - Single-Chaser + 1 Backup assignment on bat hits (zero clumping) + team catch celebration.
/// </summary>
public class FieldingManager : MonoBehaviour
{
    public enum FieldingPreset
    {
        Powerplay,
        Balanced,
        DeathOvers
    }

    public enum ShotZone
    {
        ThirdMan,
        Point,
        Cover,
        LongOff,
        LongOn,
        MidWicket,
        SquareLeg,
        FineLeg
    }

    public static FieldingManager Instance { get; private set; }

    [Header("Fielding Preset & Adaptive AI Captain")]
    public FieldingPreset currentPreset = FieldingPreset.Balanced;
    [Tooltip("When true, the AI Captain dynamically shifts fielders based on bowler plan & batsman Wagon-Wheel.")]
    public bool adaptiveCaptainAI = true;
    public string activeTacticStatus = "BALANCED FIELD SET";
    public int consecutiveDotBalls = 0;
    public int batsmanSpinStepOutCount = 0;

    public event Action<FieldingPreset> OnPresetChanged;
    public event Action<string> OnTacticStatusChanged;

    private readonly Dictionary<ShotZone, int> _zoneBoundaryCounts = new Dictionary<ShotZone, int>();
    private bool _recordedStepOutThisBall = false;

    private struct SlotSpec
    {
        public string name;
        public float rhX;
        public float z;
        public bool innerCircle;
    }

    private readonly List<FielderAI> _fielders = new List<FielderAI>();
    private readonly List<FielderVisualBuilder.PlayerAppearance> _appearances = new List<FielderVisualBuilder.PlayerAppearance>();
    private SlotSpec[] _activeSlots;

    private bool _lastWasLeftHanded = false;
    private bool _walkInTriggeredForDelivery = false;
    private BallPhysics _assignedHitBall;
    private BallOutcomeTracker _assignedBallTracker;
    private float _ballScanTimer = 0f;

    // VR Laser Pointer Drag-and-Drop Custom Placement state
    private Transform _rightController;
    private Transform _leftController;
    private FielderAI _selectedFielder;
    private bool _wasTriggerHeld = false;
    private GameObject _placementMarker;
    private Vector3 _pendingDropPos;
    private bool _hasValidDropPos = false;
    private readonly Vector3 _pitchCenter = new Vector3(0f, 0f, 10.06f);

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        foreach (ShotZone z in Enum.GetValues(typeof(ShotZone))) _zoneBoundaryCounts[z] = 0;
        InitPlayerAppearances();
        _activeSlots = GetSlotsForPreset(currentPreset);
    }

    /// <summary>
    /// Called by BowlerController before run-up: shifts all 9 fielders smoothly to match
    /// Fast vs Spin, Short/Bouncer vs Full/Yorker/Outswing, PLUS Batsman Wagon-Wheel & Step-Out counters!
    /// </summary>
    public void OnBowlerPlanSelected(bool isSpinBowler, BallSpawner.DeliveryLength length, BallSpawner.SwingType swing)
    {
        _recordedStepOutThisBall = false;
        if (!adaptiveCaptainAI || _fielders.Count == 0) return;

        SlotSpec[] tacticalSlots;
        string statusMsg;

        if (isSpinBowler)
        {
            // Spin Bowler: 1st Slip at 2.8m behind stumps & 1.95m OffSide (off clay pitch), close catchers + deep Long-On & Mid-Wicket
            tacticalSlots = new SlotSpec[]
            {
                new SlotSpec { name = "1st Slip",         rhX =   1.95f, z =  -2.8f, innerCircle = true },
                new SlotSpec { name = "Silly Point",      rhX =   4.2f,  z =   3.8f, innerCircle = true },
                new SlotSpec { name = "Short Cover",      rhX =  14.5f,  z =  10.5f, innerCircle = true },
                new SlotSpec { name = "Mid-Off",          rhX =   9.5f,  z =  26.5f, innerCircle = true },
                new SlotSpec { name = "Short Mid-Wicket", rhX = -11.5f,  z =  11.0f, innerCircle = true },
                new SlotSpec { name = "Square Leg",       rhX = -20.0f,  z =   1.0f, innerCircle = true },
                new SlotSpec { name = "Deep Point",       rhX =  42.0f,  z =   6.0f, innerCircle = false },
                new SlotSpec { name = "Long-On",          rhX = -16.0f,  z =  54.0f, innerCircle = false },
                new SlotSpec { name = "Deep Mid-Wicket",  rhX = -44.0f,  z =  24.0f, innerCircle = false }
            };
            statusMsg = "SPIN TRAP: CLOSE CATCHERS & LONG-ON";

            // Step-Out / Charge Counter: if batsman stepped out 2+ times vs spin, push Long-On & Long-Off straight & deep
            if (batsmanSpinStepOutCount >= 2)
            {
                tacticalSlots[3] = new SlotSpec { name = "Long-Off", rhX = 11.0f, z = 56.0f, innerCircle = false };
                tacticalSlots[7] = new SlotSpec { name = "Long-On",  rhX = -11.0f, z = 56.0f, innerCircle = false };
                statusMsg = "FIELD ADJUSTED: STRAIGHT SIXES PROTECTED";
            }
        }
        else if (length == BallSpawner.DeliveryLength.ShortBouncer)
        {
            // Fast Bouncer Plan: 1st Slip deep behind keeper (-14.2m, +2.55m OffSide) + Gully + Hook/Pull boundary trap
            tacticalSlots = new SlotSpec[]
            {
                new SlotSpec { name = "1st Slip",         rhX =   2.55f, z = -14.2f, innerCircle = true },
                new SlotSpec { name = "Gully",            rhX =   7.6f,  z = -11.5f, innerCircle = true },
                new SlotSpec { name = "Point",            rhX =  21.0f,  z =   1.5f, innerCircle = true },
                new SlotSpec { name = "Cover",            rhX =  21.5f,  z =  12.0f, innerCircle = true },
                new SlotSpec { name = "Mid-Off",          rhX =   9.0f,  z =  27.0f, innerCircle = true },
                new SlotSpec { name = "Short Mid-Wicket", rhX = -13.5f,  z =  10.5f, innerCircle = true },
                new SlotSpec { name = "Third Man",        rhX =  36.0f,  z = -26.0f, innerCircle = false },
                new SlotSpec { name = "Deep Square Leg",  rhX = -48.0f,  z =   1.5f, innerCircle = false },
                new SlotSpec { name = "Fine Leg",         rhX = -32.0f,  z = -30.0f, innerCircle = false }
            };
            statusMsg = "SHORT BALL TRAP: HOOK & PULL PROTECTED";
        }
        else
        {
            // Fast Full / Yorker / Outswing Plan: Diagonal Slip Cordon deep behind keeper (1st Slip -14.2m, 2nd Slip -15.2m)
            tacticalSlots = new SlotSpec[]
            {
                new SlotSpec { name = "1st Slip",        rhX =   2.55f, z = -14.2f, innerCircle = true },
                new SlotSpec { name = "2nd Slip",        rhX =   4.05f, z = -15.2f, innerCircle = true },
                new SlotSpec { name = "Point",           rhX =  22.0f,  z =   1.5f, innerCircle = true },
                new SlotSpec { name = "Cover",           rhX =  21.5f,  z =  11.0f, innerCircle = true },
                new SlotSpec { name = "Extra Cover",     rhX =  16.8f,  z =  20.5f, innerCircle = true },
                new SlotSpec { name = "Mid-Off",         rhX =   8.8f,  z =  26.5f, innerCircle = true },
                new SlotSpec { name = "Long-Off",        rhX =  18.0f,  z =  54.0f, innerCircle = false },
                new SlotSpec { name = "Third Man",       rhX =  36.0f,  z = -26.0f, innerCircle = false },
                new SlotSpec { name = "Deep Mid-Wicket", rhX = -42.0f,  z =  22.0f, innerCircle = false }
            };
            statusMsg = "ATTACKING SLIP CORDON & OFF-SIDE RING";
        }

        // Apply Batsman Wagon-Wheel Boundary Gap-Plugging (2+ boundaries in any zone -> send nearest ring fielder deep!)
        ShotZone hotZone = ShotZone.Cover;
        int maxZoneHits = 0;
        foreach (var kv in _zoneBoundaryCounts)
        {
            if (kv.Value > maxZoneHits)
            {
                maxZoneHits = kv.Value;
                hotZone = kv.Key;
            }
        }
        if (maxZoneHits >= 2)
        {
            Vector2 boundarySpot = GetBoundaryPointForZone(hotZone);
            int bestInnerIdx = FindNearestInnerSlotIndex(tacticalSlots, boundarySpot);
            if (bestInnerIdx >= 0)
            {
                tacticalSlots[bestInnerIdx] = new SlotSpec
                {
                    name = $"Deep {hotZone}",
                    rhX = boundarySpot.x,
                    z = boundarySpot.y,
                    innerCircle = false
                };
                statusMsg = $"FIELD ADJUSTED: {hotZone.ToString().ToUpperInvariant()} BOUNDARY PROTECTED";
            }
        }

        // Apply Defensive / Dot-Ball Squeeze (after 3+ consecutive dot balls -> bring inner-ring fielders 3.5m closer!)
        if (consecutiveDotBalls >= 3)
        {
            for (int i = 0; i < tacticalSlots.Length; i++)
            {
                if (tacticalSlots[i].innerCircle && !tacticalSlots[i].name.Contains("Slip") && !tacticalSlots[i].name.Contains("Silly"))
                {
                    Vector2 v = new Vector2(tacticalSlots[i].rhX, tacticalSlots[i].z);
                    float dist = v.magnitude;
                    if (dist > 10f)
                    {
                        v = v.normalized * Mathf.Max(8.5f, dist - 3.5f);
                        tacticalSlots[i].rhX = v.x;
                        tacticalSlots[i].z = v.y;
                    }
                }
            }
            statusMsg = "PRESSURE SQUEEZE: INNER RING IN 3.5M";
        }

        _activeSlots = tacticalSlots;
        float mirror = IsBatsmanLeftHanded() ? -1f : 1f;
        for (int i = 0; i < _fielders.Count && i < _activeSlots.Length; i++)
        {
            var slot = _activeSlots[i];
            _fielders[i].UpdateBasePosition(ResolveSlotWorldPosition(slot, mirror), false, slot.name, slot.innerCircle);
        }

        activeTacticStatus = statusMsg;
        OnTacticStatusChanged?.Invoke(activeTacticStatus);
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.lastOutcomeBanner = activeTacticStatus;
            var ui = FindAnyObjectByType<VRScoreboardUI>();
            if (ui != null) ui.RefreshUI();
        }
    }

    /// <summary>
    /// Records every delivery outcome into the 8-zone Wagon Wheel and dot-ball streak counter.
    /// </summary>
    public void RecordDeliveryResult(bool wasHitByBat, Vector3 shotDirXZ, int scoredRuns)
    {
        if (scoredRuns == 0)
        {
            consecutiveDotBalls++;
        }
        else
        {
            consecutiveDotBalls = 0;
        }

        if (wasHitByBat && scoredRuns >= 4 && shotDirXZ.sqrMagnitude > 0.25f)
        {
            // Normalize X into Right-Handed off-side (+X) / leg-side (-X) frame for consistent Wagon-Wheel zones
            float mirror = IsBatsmanLeftHanded() ? -1f : 1f;
            float offX = shotDirXZ.x * mirror;
            float fwdZ = shotDirXZ.z;
            ShotZone zone = ClassifyWagonWheelZone(offX, fwdZ);
            _zoneBoundaryCounts[zone] = _zoneBoundaryCounts.TryGetValue(zone, out int c) ? c + 1 : 1;
        }
    }

    private static ShotZone ClassifyWagonWheelZone(float offX, float fwdZ)
    {
        // Angle in degrees: 0 = straight down ground (+Z), +90 = square off-side (+X), -90 = square leg (-X)
        float deg = Mathf.Atan2(offX, fwdZ) * Mathf.Rad2Deg;
        if (deg >= 0f)
        {
            if (deg < 30f) return ShotZone.LongOff;
            if (deg < 72f) return ShotZone.Cover;
            if (deg < 118f) return ShotZone.Point;
            return ShotZone.ThirdMan;
        }
        else
        {
            float absDeg = -deg;
            if (absDeg < 30f) return ShotZone.LongOn;
            if (absDeg < 75f) return ShotZone.MidWicket;
            if (absDeg < 120f) return ShotZone.SquareLeg;
            return ShotZone.FineLeg;
        }
    }

    private static Vector2 GetBoundaryPointForZone(ShotZone zone)
    {
        return zone switch
        {
            ShotZone.ThirdMan  => new Vector2( 36f, -26f),
            ShotZone.Point     => new Vector2( 50f,   4f),
            ShotZone.Cover     => new Vector2( 44f,  26f),
            ShotZone.LongOff   => new Vector2( 16f,  56f),
            ShotZone.LongOn    => new Vector2(-16f,  56f),
            ShotZone.MidWicket => new Vector2(-44f,  26f),
            ShotZone.SquareLeg => new Vector2(-50f,   2f),
            ShotZone.FineLeg   => new Vector2(-34f, -28f),
            _                  => new Vector2( 44f,  26f)
        };
    }

    private static int FindNearestInnerSlotIndex(SlotSpec[] slots, Vector2 targetXZ)
    {
        int bestIdx = -1;
        float bestDist = float.MaxValue;
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].innerCircle || slots[i].name.Contains("Slip")) continue;
            float d = Vector2.Distance(new Vector2(slots[i].rhX, slots[i].z), targetXZ);
            if (d < bestDist)
            {
                bestDist = d;
                bestIdx = i;
            }
        }
        return bestIdx;
    }

    private void Start()
    {
        SpawnNineFielders();
        LocateVRControllers();
        CreatePlacementMarker();
    }

    public string GetPresetDisplayName()
    {
        return currentPreset switch
        {
            FieldingPreset.Powerplay => "POWERPLAY",
            FieldingPreset.Balanced => "BALANCED",
            FieldingPreset.DeathOvers => "DEATH",
            _ => currentPreset.ToString().ToUpperInvariant()
        };
    }

    public void CycleFieldingPreset()
    {
        FieldingPreset next = currentPreset switch
        {
            FieldingPreset.Powerplay => FieldingPreset.Balanced,
            FieldingPreset.Balanced => FieldingPreset.DeathOvers,
            _ => FieldingPreset.Powerplay
        };
        ApplyFieldingPreset(next, true);
    }

    /// <summary>
    /// MCC Cricket Rule Lock: Returns true ONLY when all 9 fielders and the Wicket Keeper are
    /// within 0.25m of their assigned positions and settled into ReadyStance/Idle facing the batsman.
    /// </summary>
    public bool AreAllFieldersSet()
    {
        if (WicketKeeperController.Instance != null && !WicketKeeperController.Instance.IsSettledAtStance)
            return false;

        foreach (var f in _fielders)
        {
            if (f != null && !f.IsSettledAtPosition)
                return false;
        }
        return true;
    }

    private float GetLiveBoundaryRadius()
    {
        if (StadiumBuilder.Instance != null && StadiumBuilder.Instance.boundaryRadius > 20f)
            return StadiumBuilder.Instance.boundaryRadius;
        if (CricketGameManager.Instance != null && CricketGameManager.Instance.boundaryRadius > 20f)
            return CricketGameManager.Instance.boundaryRadius;
        return 58.0f;
    }

    /// <summary>
    /// Projects all deep boundary fielders (!innerCircle) cleanly to (boundaryRadius - 2.5m)
    /// just inside the stadium's white boundary rope so they never cluster inside the 30-yard circle.
    /// </summary>
    private Vector3 ResolveSlotWorldPosition(SlotSpec slot, float mirror)
    {
        float wx = slot.rhX * mirror;
        float wz = slot.z;

        if (!slot.innerCircle)
        {
            float targetR = GetLiveBoundaryRadius() - 2.5f;
            Vector2 fromCenter = new Vector2(wx - _pitchCenter.x, wz - _pitchCenter.z);
            if (fromCenter.sqrMagnitude > 1f)
            {
                fromCenter = fromCenter.normalized * targetR;
                wx = _pitchCenter.x + fromCenter.x;
                wz = _pitchCenter.z + fromCenter.y;
            }
        }
        return ValidateFielderTarget(new Vector3(wx, 0f, wz), _pitchCenter);
    }

    /// <summary>
    /// Enforces MCC Cricket Law Pitch Keep-Out Zone covering all 3 central clay strips:
    /// |X| &lt; 5.5m and |Z - pitchCenter.z| &lt; 12.5m -&gt; pushes target.x safely onto green turf (+/-5.8m).
    /// </summary>
    public static Vector3 ValidateFielderTarget(Vector3 target, Vector3 pitchCenter)
    {
        const float keepOutHalfX = 5.5f;
        const float keepOutHalfZ = 12.5f;
        const float safeTurfX = 5.8f;

        float dx = target.x - pitchCenter.x;
        float dz = target.z - pitchCenter.z;
        if (Mathf.Abs(dx) < keepOutHalfX && Mathf.Abs(dz) < keepOutHalfZ)
        {
            target.x = pitchCenter.x + (dx >= 0f ? safeTurfX : -safeTurfX);
        }
        target.y = 0f;
        return target;
    }

    public void ApplyFieldingPreset(FieldingPreset preset, bool smoothJog = true)
    {
        currentPreset = preset;
        _activeSlots = GetSlotsForPreset(preset);
        float mirror = IsBatsmanLeftHanded() ? -1f : 1f;

        for (int i = 0; i < _fielders.Count && i < _activeSlots.Length; i++)
        {
            var slot = _activeSlots[i];
            Vector3 target = ResolveSlotWorldPosition(slot, mirror);
            _fielders[i].UpdateBasePosition(target, !smoothJog, slot.name, slot.innerCircle);
        }

        OnPresetChanged?.Invoke(currentPreset);
    }

    private static SlotSpec[] GetSlotsForPreset(FieldingPreset preset)
    {
        switch (preset)
        {
            case FieldingPreset.Powerplay:
                // 7 inside 30-yard circle (2 Slips deep behind fast keeper in diagonal arc) + 2 on boundary
                return new SlotSpec[]
                {
                    new SlotSpec { name = "1st Slip",   rhX =  2.55f, z = -14.2f, innerCircle = true },
                    new SlotSpec { name = "2nd Slip",   rhX =  4.05f, z = -15.2f, innerCircle = true },
                    new SlotSpec { name = "Point",      rhX = 22.0f,  z =   1.5f, innerCircle = true },
                    new SlotSpec { name = "Cover",      rhX = 21.5f,  z =  11.0f, innerCircle = true },
                    new SlotSpec { name = "Mid-Off",    rhX =  8.8f,  z =  26.5f, innerCircle = true },
                    new SlotSpec { name = "Mid-On",     rhX = -8.8f,  z =  26.5f, innerCircle = true },
                    new SlotSpec { name = "Square Leg", rhX = -21.0f, z =   0.5f, innerCircle = true },
                    new SlotSpec { name = "Third Man",  rhX = 36.0f,  z = -26.0f, innerCircle = false },
                    new SlotSpec { name = "Fine Leg",   rhX = -34.0f, z = -26.0f, innerCircle = false }
                };

            case FieldingPreset.DeathOvers:
                // 5 fielders deep on boundary rope (Long-Off, Long-On, Deep Mid-Wicket, Deep Square Leg, Third Man) + 4 inside circle
                return new SlotSpec[]
                {
                    new SlotSpec { name = "Short Third",     rhX =  14.0f, z = -14.0f, innerCircle = true },
                    new SlotSpec { name = "Point",           rhX =  22.0f, z =   1.5f, innerCircle = true },
                    new SlotSpec { name = "Extra Cover",     rhX =  18.5f, z =  18.0f, innerCircle = true },
                    new SlotSpec { name = "Short Fine Leg",  rhX = -16.0f, z = -12.0f, innerCircle = true },
                    new SlotSpec { name = "Long-Off",        rhX =  18.0f, z =  56.0f, innerCircle = false },
                    new SlotSpec { name = "Long-On",         rhX = -18.0f, z =  56.0f, innerCircle = false },
                    new SlotSpec { name = "Deep Mid-Wicket", rhX = -45.0f, z =  26.0f, innerCircle = false },
                    new SlotSpec { name = "Deep Square Leg", rhX = -50.0f, z =   2.0f, innerCircle = false },
                    new SlotSpec { name = "Third Man",       rhX =  38.0f, z = -26.0f, innerCircle = false }
                };

            case FieldingPreset.Balanced:
            default:
                // 5 inside 30-yard circle (1st Slip deep behind fast keeper) + 4 on boundary
                return new SlotSpec[]
                {
                    new SlotSpec { name = "1st Slip",         rhX =   2.55f, z = -14.2f, innerCircle = true },
                    new SlotSpec { name = "Point",            rhX =  22.0f,  z =   1.5f, innerCircle = true },
                    new SlotSpec { name = "Cover",            rhX =  21.5f,  z =  11.0f, innerCircle = true },
                    new SlotSpec { name = "Mid-Off",          rhX =   8.8f,  z =  27.0f, innerCircle = true },
                    new SlotSpec { name = "Mid-On",           rhX =  -8.8f,  z =  27.0f, innerCircle = true },
                    new SlotSpec { name = "Third Man",        rhX =  36.0f,  z = -26.0f, innerCircle = false },
                    new SlotSpec { name = "Deep Extra Cover", rhX =  42.0f,  z =  25.0f, innerCircle = false },
                    new SlotSpec { name = "Deep Mid-Wicket",  rhX = -42.0f,  z =  24.0f, innerCircle = false },
                    new SlotSpec { name = "Deep Square Leg",  rhX = -44.0f,  z =  -4.0f, innerCircle = false }
                };
        }
    }

    private void InitPlayerAppearances()
    {
        _appearances.Clear();
        _appearances.Add(MakeLook(1.02f, new Color(0.75f, 0.54f, 0.40f), new Color(0.08f, 0.06f, 0.05f), false, true));
        _appearances.Add(MakeLook(0.98f, new Color(0.68f, 0.47f, 0.34f), new Color(0.06f, 0.05f, 0.05f), true, true));
        _appearances.Add(MakeLook(0.97f, new Color(0.78f, 0.58f, 0.44f), new Color(0.10f, 0.08f, 0.06f), false, true));
        _appearances.Add(MakeLook(1.01f, new Color(0.72f, 0.51f, 0.38f), new Color(0.07f, 0.06f, 0.05f), true, false));
        _appearances.Add(MakeLook(1.04f, new Color(0.66f, 0.45f, 0.33f), new Color(0.09f, 0.07f, 0.06f), false, false));
        _appearances.Add(MakeLook(1.05f, new Color(0.76f, 0.55f, 0.41f), new Color(0.06f, 0.05f, 0.05f), true, false));
        _appearances.Add(MakeLook(0.99f, new Color(0.70f, 0.49f, 0.36f), new Color(0.08f, 0.06f, 0.05f), false, true));
        _appearances.Add(MakeLook(1.03f, new Color(0.74f, 0.53f, 0.39f), new Color(0.07f, 0.06f, 0.05f), true, true));
        _appearances.Add(MakeLook(0.96f, new Color(0.69f, 0.48f, 0.35f), new Color(0.06f, 0.05f, 0.05f), true, false));
    }

    private void SpawnNineFielders()
    {
        _fielders.Clear();
        bool isLH = IsBatsmanLeftHanded();
        _lastWasLeftHanded = isLH;
        float mirror = isLH ? -1f : 1f;

        GameObject teamRoot = new GameObject("--- FIELDING_TEAM_9_PLAYERS ---");
        teamRoot.transform.SetParent(transform, false);

        for (int i = 0; i < _activeSlots.Length; i++)
        {
            var slot = _activeSlots[i];
            Vector3 pos = ResolveSlotWorldPosition(slot, mirror);

            GameObject fObj = new GameObject($"Fielder_{i + 1}_{slot.name.Replace(' ', '_')}");
            fObj.transform.SetParent(teamRoot.transform, false);

            FielderAI ai = fObj.AddComponent<FielderAI>();
            ai.Initialize(slot.name, pos, slot.innerCircle, i + 1, _appearances[i]);
            _fielders.Add(ai);
        }
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
        {
            CycleFieldingPreset();
        }
#endif

        // 1. Dynamically mirror & smoothly jog all 9 fielders along X-Axis when SWITCH RH/LH toggles
        bool isLH = IsBatsmanLeftHanded();
        if (isLH != _lastWasLeftHanded)
        {
            _lastWasLeftHanded = isLH;
            ApplyFieldingPreset(currentPreset, true);
        }

        // 2. Trigger Pre-Delivery Walk-In when bowler starts run-up & track Step-Out count vs Spin
        var gm = CricketGameManager.Instance;
        bool bowlerRunningIn = gm != null && gm.bowlerController != null && gm.bowlerController.IsBowling;
        if (bowlerRunningIn && !_walkInTriggeredForDelivery)
        {
            _walkInTriggeredForDelivery = true;
            CancelCustomPlacement();
            foreach (var f in _fielders) f.StartPreDeliveryWalkIn();
        }
        else if (!bowlerRunningIn && _walkInTriggeredForDelivery)
        {
            _walkInTriggeredForDelivery = false;
        }

        // Track if batsman physically steps out against a Spin Bowler (triggers straight-boundary protection after 2+ times)
        if (bowlerRunningIn && !_recordedStepOutThisBall && gm != null && gm.bowlerController != null && gm.bowlerController.IsSpinBowler)
        {
            if (VRBatsmanAvatarController.Instance != null && VRBatsmanAvatarController.Instance.isOutOfCrease)
            {
                _recordedStepOutThisBall = true;
                batsmanSpinStepOutCount++;
            }
        }

        // 3. VR Laser Pointer Drag-and-Drop Custom Fielder Placement (when bowler is not running in)
        if (!bowlerRunningIn)
        {
            UpdateLaserFielderPlacement();
        }

        // 4. Detect bat hit and assign 1 Primary Chaser + 1 Backup (prevents clumping!)
        MonitorHitBallsAndAssignChasers();
    }

    private void UpdateLaserFielderPlacement()
    {
        if (_rightController == null && _leftController == null) LocateVRControllers();
        Transform pointer = _rightController != null ? _rightController : _leftController;
        if (pointer == null) return;

        bool triggerHeld = ReadTriggerHeld(XRNode.RightHand) || ReadTriggerHeld(XRNode.LeftHand);
        Ray ray = new Ray(pointer.position, pointer.forward);

        if (triggerHeld && !_wasTriggerHeld)
        {
            // Trigger just pressed -> check if pointing at a FielderAI
            RaycastHit[] hits = Physics.RaycastAll(ray, 120f, ~0, QueryTriggerInteraction.Collide);
            float bestDist = float.MaxValue;
            FielderAI hitFielder = null;
            foreach (var h in hits)
            {
                FielderAI f = h.collider.GetComponentInParent<FielderAI>();
                if (f != null && h.distance < bestDist)
                {
                    bestDist = h.distance;
                    hitFielder = f;
                }
            }
            if (hitFielder != null)
            {
                _selectedFielder = hitFielder;
                _hasValidDropPos = false;
            }
        }
        else if (triggerHeld && _selectedFielder != null)
        {
            // Holding trigger -> intersect ray with ground plane (Y = 0) on the green outfield
            Plane ground = new Plane(Vector3.up, Vector3.zero);
            if (ground.Raycast(ray, out float enter) && enter > 2f && enter < 110f)
            {
                Vector3 hitPt = ray.GetPoint(enter);
                // Clamp inside boundary rope & keep clear of the center pitch corridor
                Vector2 fromCenter = new Vector2(hitPt.x - _pitchCenter.x, hitPt.z - _pitchCenter.z);
                if (fromCenter.magnitude > 56.5f)
                {
                    fromCenter = fromCenter.normalized * 56.5f;
                    hitPt = new Vector3(_pitchCenter.x + fromCenter.x, 0f, _pitchCenter.z + fromCenter.y);
                }
                hitPt = ValidateFielderTarget(hitPt, _pitchCenter);

                _pendingDropPos = hitPt;
                _hasValidDropPos = true;
                if (_placementMarker != null)
                {
                    _placementMarker.SetActive(true);
                    _placementMarker.transform.position = new Vector3(hitPt.x, 0.05f, hitPt.z);
                }
            }
        }
        else if (!triggerHeld && _wasTriggerHeld && _selectedFielder != null)
        {
            // Released trigger -> command fielder to jog to custom target spot!
            if (_hasValidDropPos)
            {
                _selectedFielder.CommandCustomPosition(_pendingDropPos);
            }
            CancelCustomPlacement();
        }

        _wasTriggerHeld = triggerHeld;
    }

    private void CancelCustomPlacement()
    {
        _selectedFielder = null;
        _hasValidDropPos = false;
        if (_placementMarker != null) _placementMarker.SetActive(false);
    }

    private void CreatePlacementMarker()
    {
        _placementMarker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        _placementMarker.name = "Fielder_Drop_Marker";
        _placementMarker.transform.SetParent(transform, false);
        _placementMarker.transform.localScale = new Vector3(1.5f, 0.03f, 1.5f);
        Destroy(_placementMarker.GetComponent<Collider>());

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        if (unlit == null) unlit = Shader.Find("Unlit/Color");
        Material mat = new Material(unlit);
        mat.color = new Color(0.15f, 0.95f, 1.0f, 0.9f);
        _placementMarker.GetComponent<Renderer>().sharedMaterial = mat;
        _placementMarker.SetActive(false);
    }

    private void LocateVRControllers()
    {
        XROrigin origin = FindAnyObjectByType<XROrigin>();
        if (origin == null) return;
        foreach (Transform t in origin.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name.ToLowerInvariant();
            if (_leftController == null && (n == "left controller" || n == "lefthand controller")) _leftController = t;
            else if (_rightController == null && (n == "right controller" || n == "righthand controller")) _rightController = t;
        }
    }

    private static bool ReadTriggerHeld(XRNode node)
    {
        UnityEngine.XR.InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        if (!dev.isValid) return false;
        if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float val) && val > 0.65f) return true;
        return false;
    }

    private void MonitorHitBallsAndAssignChasers()
    {
        if (_assignedHitBall != null)
        {
            if (!_assignedHitBall.gameObject.activeInHierarchy || (_assignedBallTracker != null && _assignedBallTracker.IsFinalized))
            {
                _assignedHitBall = null;
                _assignedBallTracker = null;
                ResetAllFieldersToMarks();
            }
            return;
        }

        _ballScanTimer += Time.deltaTime;
        if (_ballScanTimer < 0.1f) return;
        _ballScanTimer = 0f;

        BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        for (int i = 0; i < balls.Length; i++)
        {
            BallPhysics ball = balls[i];
            if (ball == null || ball.Rb == null || ball.Rb.isKinematic) continue;
            BallOutcomeTracker tracker = ball.GetComponent<BallOutcomeTracker>();
            if (tracker != null && tracker.touchedBat && !tracker.IsFinalized)
            {
                _assignedHitBall = ball;
                _assignedBallTracker = tracker;
                AssignBestChaserAndBackup(ball);
                break;
            }
        }
    }

    private void AssignBestChaserAndBackup(BallPhysics ball)
    {
        if (_fielders.Count == 0 || ball == null) return;

        Vector3 ballPos = ball.transform.position;
        Vector3 ballVel = ball.Rb != null ? ball.Rb.linearVelocity : Vector3.forward * 15f;

        FielderAI primary = null;
        FielderAI backup = null;
        float bestTime = float.MaxValue;
        float secondTime = float.MaxValue;
        Vector3 primaryIntercept = ballPos;

        foreach (var f in _fielders)
        {
            Vector3 intercept = FielderAI.ComputeInterceptPoint(f.transform.position, ballPos, ballVel, f.sprintSpeed);
            float dist = Vector2.Distance(new Vector2(f.transform.position.x, f.transform.position.z), new Vector2(intercept.x, intercept.z));
            float estTime = dist / Mathf.Max(1f, f.sprintSpeed);

            if (estTime < bestTime)
            {
                secondTime = bestTime;
                backup = primary;
                bestTime = estTime;
                primary = f;
                primaryIntercept = intercept;
            }
            else if (estTime < secondTime)
            {
                secondTime = estTime;
                backup = f;
            }
        }

        if (primary != null) primary.AssignChase(ball);

        if (backup != null && backup != primary)
        {
            Vector3 flatVelDir = new Vector3(ballVel.x, 0f, ballVel.z);
            if (flatVelDir.sqrMagnitude < 0.1f) flatVelDir = (primaryIntercept - ballPos).normalized;
            else flatVelDir.Normalize();

            backup.AssignBackup(ball, primaryIntercept + flatVelDir * 6.5f);
        }
    }

    public void NotifyCatchCelebration(FielderAI catcher)
    {
        foreach (var f in _fielders)
        {
            if (f != null && f != catcher) f.TriggerTeamCelebration();
        }
    }

    public void ResetAllFieldersToMarks()
    {
        foreach (var f in _fielders)
        {
            if (f != null) f.ReturnToBaseMark();
        }
    }

    private static bool IsBatsmanLeftHanded()
    {
        var gm = CricketGameManager.Instance;
        VRCricketPlayerRig rig = gm != null && gm.playerRig != null ? gm.playerRig : FindAnyObjectByType<VRCricketPlayerRig>();
        return rig != null && rig.stance == VRCricketPlayerRig.BatsmanStance.LeftHanded;
    }

    private static FielderVisualBuilder.PlayerAppearance MakeLook(float height, Color skin, Color hair, bool cap, bool glasses)
    {
        return new FielderVisualBuilder.PlayerAppearance
        {
            heightScale = height,
            skinTone = skin,
            hairColor = hair,
            wearSunCap = cap,
            wearSunglasses = glasses
        };
    }
}
