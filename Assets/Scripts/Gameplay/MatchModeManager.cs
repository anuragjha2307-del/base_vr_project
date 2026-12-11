using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Full Limited-Overs VR Cricket Match Mode (1, 5, 10 & 20 Overs Target Chase):
/// - Simulates realistic 1st-innings AI opponent target scaled by overs and Easy/Hard difficulty.
/// - Tracks 10 wickets, 6-ball overs, Free Hit / No-Ball / Wide extras, and striker/non-striker rotation.
/// - Automatically rotates a 5-bowler AI roster every over (ICC rule: never consecutive overs by same bowler)
///   and switches FieldingManager between Powerplay, Balanced, and Death Overs.
/// - Drives Victory (fireworks + celebratory commentary) / Defeat / Tied finale state & CSV telemetry tags.
/// </summary>
public class MatchModeManager : MonoBehaviour
{
    public enum GameModeType
    {
        Freestyle = 0,
        Match1Over = 1,
        Match5Overs = 2,
        Match10Overs = 3,
        Match20Overs = 4
    }

    public enum MatchPhaseState
    {
        NotStarted,
        Simulating1stInnings,
        LiveChase,
        Victory,
        Defeat,
        Tied
    }

    [Serializable]
    public struct BowlerRosterEntry
    {
        public string bowlerName;
        public int jerseyNumber;
        public string styleLabel;
        public BowlerController.BowlerStyle bowlerStyle;
        public BallSpawner.SwingType primarySwing;
        public float baseSpeedKmh;
        public bool isLeftArmFast;
        public bool isDeathSpecialist;
    }

    public static MatchModeManager Instance { get; private set; }

    [Header("Match Format & Chase State")]
    public GameModeType currentGameMode = GameModeType.Freestyle;
    public MatchPhaseState matchState = MatchPhaseState.NotStarted;
    public int targetRuns = 0;
    public int opponentRuns = 0;
    public int opponentWickets = 0;
    public bool nextDeliveryIsFreeHit = false;
    public int currentBowlerIndex = 0;
    public int currentOverRuns = 0;
    public int strikerBatsmanNumber = 1;
    public int nonStrikerBatsmanNumber = 2;
    public float topShotSpeedKmh = 0f;
    public string liveStatusNote = "";

    public event Action OnMatchStateChanged;

    private Coroutine _simCoroutine;

    private readonly BowlerRosterEntry[] _roster = new BowlerRosterEntry[]
    {
        new BowlerRosterEntry
        {
            bowlerName = "M. STARC",
            jerseyNumber = 56,
            styleLabel = "Left-Arm Fast",
            bowlerStyle = BowlerController.BowlerStyle.RightArmFast,
            primarySwing = BallSpawner.SwingType.Inswing,
            baseSpeedKmh = 144f,
            isLeftArmFast = true,
            isDeathSpecialist = true
        },
        new BowlerRosterEntry
        {
            bowlerName = "P. CUMMINS",
            jerseyNumber = 30,
            styleLabel = "Right-Arm Fast",
            bowlerStyle = BowlerController.BowlerStyle.RightArmFast,
            primarySwing = BallSpawner.SwingType.Outswing,
            baseSpeedKmh = 141f,
            isLeftArmFast = false,
            isDeathSpecialist = false
        },
        new BowlerRosterEntry
        {
            bowlerName = "N. LYON",
            jerseyNumber = 67,
            styleLabel = "Off-Spinner",
            bowlerStyle = BowlerController.BowlerStyle.RightArmSpin,
            primarySwing = BallSpawner.SwingType.OffSpin,
            baseSpeedKmh = 86f,
            isLeftArmFast = false,
            isDeathSpecialist = false
        },
        new BowlerRosterEntry
        {
            bowlerName = "A. ZAMPA",
            jerseyNumber = 88,
            styleLabel = "Leg-Spinner",
            bowlerStyle = BowlerController.BowlerStyle.LeftArmSpin,
            primarySwing = BallSpawner.SwingType.LegSpin,
            baseSpeedKmh = 84f,
            isLeftArmFast = false,
            isDeathSpecialist = false
        },
        new BowlerRosterEntry
        {
            bowlerName = "J. HAZLEWOOD",
            jerseyNumber = 38,
            styleLabel = "Death Yorker Specialist",
            bowlerStyle = BowlerController.BowlerStyle.RightArmFast,
            primarySwing = BallSpawner.SwingType.ReverseSwing,
            baseSpeedKmh = 139f,
            isLeftArmFast = false,
            isDeathSpecialist = true
        }
    };

    public bool IsMatchMode => currentGameMode != GameModeType.Freestyle;
    public bool IsMatchFinished => matchState == MatchPhaseState.Victory || matchState == MatchPhaseState.Defeat || matchState == MatchPhaseState.Tied;
    public bool IsSimulatingInnings => matchState == MatchPhaseState.Simulating1stInnings;

    public int MaxOvers => currentGameMode switch
    {
        GameModeType.Match1Over => 1,
        GameModeType.Match5Overs => 5,
        GameModeType.Match10Overs => 10,
        GameModeType.Match20Overs => 20,
        _ => 0
    };

    public int TotalBallsAllowed => MaxOvers * 6;
    public BowlerRosterEntry CurrentBowler => _roster[Mathf.Clamp(currentBowlerIndex, 0, _roster.Length - 1)];

    public int RunsNeeded
    {
        get
        {
            if (!IsMatchMode || CricketGameManager.Instance == null) return 0;
            return Mathf.Max(0, targetRuns - CricketGameManager.Instance.runs);
        }
    }

    public int BallsRemaining
    {
        get
        {
            if (!IsMatchMode || CricketGameManager.Instance == null) return 0;
            return Mathf.Max(0, TotalBallsAllowed - CricketGameManager.Instance.ballsBowled);
        }
    }

    public float CurrentRunRate
    {
        get
        {
            var gm = CricketGameManager.Instance;
            if (gm == null || gm.ballsBowled <= 0) return 0f;
            return gm.runs / (gm.ballsBowled / 6f);
        }
    }

    public float RequiredRunRate
    {
        get
        {
            int rem = BallsRemaining;
            if (!IsMatchMode || rem <= 0) return 0f;
            return RunsNeeded / (rem / 6f);
        }
    }

    public float BattingStrikeRate
    {
        get
        {
            var gm = CricketGameManager.Instance;
            if (gm == null || gm.ballsBowled <= 0) return 0f;
            return (gm.runs * 100f) / gm.ballsBowled;
        }
    }

    public bool IsDeathOvers
    {
        get
        {
            var gm = CricketGameManager.Instance;
            if (!IsMatchMode || gm == null || TotalBallsAllowed <= 0) return false;
            return (gm.ballsBowled / (float)TotalBallsAllowed) >= 0.75f;
        }
    }

    public string CsvGameModeTag => currentGameMode switch
    {
        GameModeType.Match1Over => "Match_1Ov",
        GameModeType.Match5Overs => "Match_5Ov",
        GameModeType.Match10Overs => "Match_10Ov",
        GameModeType.Match20Overs => "Match_20Ov",
        _ => "Freestyle"
    };

    public string CsvMatchResult => !IsMatchMode ? "Freestyle" : matchState switch
    {
        MatchPhaseState.Victory => "Victory",
        MatchPhaseState.Defeat => "Defeat",
        MatchPhaseState.Tied => "Tied",
        _ => "InProgress"
    };

    public string ModeDisplayLabel => currentGameMode switch
    {
        GameModeType.Match1Over => "1 OVER",
        GameModeType.Match5Overs => "5 OVERS",
        GameModeType.Match10Overs => "10 OVERS",
        GameModeType.Match20Overs => "20 OVERS",
        _ => "FREESTYLE"
    };

    public string FinaleHeadline
    {
        get
        {
            var gm = CricketGameManager.Instance;
            int wkts = gm != null ? gm.wickets : 0;
            int runs = gm != null ? gm.runs : 0;
            int maxWkts = gm != null ? gm.maxWickets : 10;

            return matchState switch
            {
                MatchPhaseState.Victory => $"VICTORY! WON BY {Mathf.Max(1, maxWkts - wkts)} WICKETS",
                MatchPhaseState.Tied => "MATCH TIED!",
                MatchPhaseState.Defeat => $"MATCH OVER — LOST BY {Mathf.Max(1, targetRuns - 1 - runs)} RUNS",
                _ => "MATCH COMPLETE"
            };
        }
    }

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
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void CycleGameMode()
    {
        int next = ((int)currentGameMode + 1) % Enum.GetValues(typeof(GameModeType)).Length;
        SelectGameMode((GameModeType)next);
    }

    public void RestartMatch()
    {
        SelectGameMode(currentGameMode);
    }

    public void SelectGameMode(GameModeType mode)
    {
        if (_simCoroutine != null)
        {
            StopCoroutine(_simCoroutine);
            _simCoroutine = null;
        }

        currentGameMode = mode;
        var gm = CricketGameManager.Instance;
        if (gm != null) gm.ResetScoreForNewMatch();
        if (ThirdUmpireDRSManager.Instance != null) ThirdUmpireDRSManager.Instance.ResetInningsReviews();

        strikerBatsmanNumber = 1;
        nonStrikerBatsmanNumber = 2;
        currentOverRuns = 0;
        topShotSpeedKmh = 0f;
        nextDeliveryIsFreeHit = false;
        targetRuns = 0;
        opponentRuns = 0;
        opponentWickets = 0;

        if (mode == GameModeType.Freestyle)
        {
            matchState = MatchPhaseState.NotStarted;
            liveStatusNote = "FREESTYLE / NET PRACTICE";
            if (gm != null)
            {
                gm.lastOutcomeBanner = "FREESTYLE PRACTICE MODE";
                gm.NotifyScoreChanged();
            }
            OnMatchStateChanged?.Invoke();
            return;
        }

        _simCoroutine = StartCoroutine(SimulateFirstInningsRoutine());
    }

    private IEnumerator SimulateFirstInningsRoutine()
    {
        matchState = MatchPhaseState.Simulating1stInnings;
        var gm = CricketGameManager.Instance;
        bool isEasy = gm != null && gm.IsEasyMode;

        int finalTarget = currentGameMode switch
        {
            GameModeType.Match1Over => isEasy ? UnityEngine.Random.Range(12, 19) : UnityEngine.Random.Range(16, 25),
            GameModeType.Match5Overs => isEasy ? UnityEngine.Random.Range(45, 61) : UnityEngine.Random.Range(58, 79),
            GameModeType.Match10Overs => isEasy ? UnityEngine.Random.Range(85, 111) : UnityEngine.Random.Range(105, 141),
            GameModeType.Match20Overs => isEasy ? UnityEngine.Random.Range(155, 186) : UnityEngine.Random.Range(180, 226),
            _ => 20
        };

        int finalOpponentRuns = finalTarget - 1;
        int finalOpponentWickets = currentGameMode == GameModeType.Match1Over
            ? UnityEngine.Random.Range(1, 3)
            : UnityEngine.Random.Range(4, 9);

        const int steps = 8;
        for (int i = 1; i <= steps; i++)
        {
            float frac = i / (float)steps;
            opponentRuns = Mathf.RoundToInt(finalOpponentRuns * frac);
            opponentWickets = Mathf.RoundToInt(finalOpponentWickets * frac);
            liveStatusNote = $"SIMULATING 1ST INNINGS... AUS {opponentRuns}/{opponentWickets}";
            if (gm != null)
            {
                gm.lastOutcomeBanner = liveStatusNote;
                gm.NotifyScoreChanged();
            }
            OnMatchStateChanged?.Invoke();
            yield return new WaitForSeconds(0.16f);
        }

        targetRuns = finalTarget;
        opponentRuns = finalOpponentRuns;
        opponentWickets = finalOpponentWickets;
        matchState = MatchPhaseState.LiveChase;
        currentBowlerIndex = UnityEngine.Random.Range(0, 2); // Opening fast bowler

        ApplyBowlerToScene(CurrentBowler);
        ApplyPhaseFielding(0);

        liveStatusNote = $"TARGET: {targetRuns} | NEED {targetRuns} OFF {TotalBallsAllowed} BALLS";
        if (gm != null)
        {
            gm.lastOutcomeBanner = $"IND vs AUS ({ModeDisplayLabel}) • TARGET: {targetRuns}";
            gm.NotifyScoreChanged();
        }
        OnMatchStateChanged?.Invoke();
        _simCoroutine = null;
    }

    public void NotifyNoBallTriggered()
    {
        nextDeliveryIsFreeHit = true;
        liveStatusNote = "NO BALL! (+1) • FREE HIT NEXT BALL!";
        if (CommentaryManager.Instance != null) CommentaryManager.Instance.PlayFreeHit();
        OnMatchStateChanged?.Invoke();
    }

    public void OnDeliveryCompleted(int runsScored, bool isWicket, bool isLegalDelivery, float exitSpeedKmh)
    {
        topShotSpeedKmh = Mathf.Max(topShotSpeedKmh, exitSpeedKmh);

        if (!IsMatchMode || IsMatchFinished)
        {
            if (isLegalDelivery) nextDeliveryIsFreeHit = false;
            return;
        }

        if (isLegalDelivery && nextDeliveryIsFreeHit)
        {
            nextDeliveryIsFreeHit = false;
        }

        currentOverRuns += runsScored;

        if (isWicket)
        {
            strikerBatsmanNumber = Mathf.Min(11, Mathf.Max(strikerBatsmanNumber, nonStrikerBatsmanNumber) + 1);
        }
        else if (runsScored == 1 || runsScored == 3)
        {
            int tmp = strikerBatsmanNumber;
            strikerBatsmanNumber = nonStrikerBatsmanNumber;
            nonStrikerBatsmanNumber = tmp;
        }

        var gm = CricketGameManager.Instance;
        if (gm == null) return;

        // 1. Victory Check
        if (gm.runs >= targetRuns)
        {
            matchState = MatchPhaseState.Victory;
            nextDeliveryIsFreeHit = false;
            liveStatusNote = FinaleHeadline;
            gm.lastOutcomeBanner = FinaleHeadline;

            if (StadiumPyroAndLightShow.Instance != null) StadiumPyroAndLightShow.Instance.OnSix();
            if (CrowdAudioManager.Instance != null) CrowdAudioManager.Instance.OnSix();
            if (CommentaryManager.Instance != null) CommentaryManager.Instance.PlayMatchVictory();

            gm.NotifyScoreChanged();
            OnMatchStateChanged?.Invoke();
            return;
        }

        // 2. All-Out or Overs Completed Check
        if (gm.wickets >= gm.maxWickets || gm.ballsBowled >= TotalBallsAllowed)
        {
            matchState = (gm.runs == targetRuns - 1) ? MatchPhaseState.Tied : MatchPhaseState.Defeat;
            nextDeliveryIsFreeHit = false;
            liveStatusNote = FinaleHeadline;
            gm.lastOutcomeBanner = FinaleHeadline;

            if (CommentaryManager.Instance != null) CommentaryManager.Instance.PlayMatchDefeat();

            gm.NotifyScoreChanged();
            OnMatchStateChanged?.Invoke();
            return;
        }

        // 3. End-of-Over Bowler Rotation & Fielding Phase Progression
        if (isLegalDelivery && gm.ballsBowled > 0 && (gm.ballsBowled % 6 == 0))
        {
            int completedOver = gm.ballsBowled / 6;
            int overRunsSnapshot = currentOverRuns;
            currentOverRuns = 0;

            int tmp = strikerBatsmanNumber;
            strikerBatsmanNumber = nonStrikerBatsmanNumber;
            nonStrikerBatsmanNumber = tmp;

            currentBowlerIndex = SelectNextBowlerIndex(completedOver);
            ApplyBowlerToScene(CurrentBowler);
            ApplyPhaseFielding(completedOver);

            liveStatusNote = $"END OF OVER {completedOver} ({overRunsSnapshot} RUNS) • BOWLER: {CurrentBowler.bowlerName} #{CurrentBowler.jerseyNumber}";
            gm.lastOutcomeBanner = liveStatusNote;

            if (CommentaryManager.Instance != null)
            {
                CommentaryManager.Instance.PlayEndOfOver(completedOver, overRunsSnapshot, CurrentBowler.bowlerName);
            }
        }
        else
        {
            liveStatusNote = $"NEED {RunsNeeded} OFF {BallsRemaining} • {CurrentBowler.bowlerName} #{CurrentBowler.jerseyNumber}";
        }

        OnMatchStateChanged?.Invoke();
    }

    private int SelectNextBowlerIndex(int completedOvers)
    {
        float progress = MaxOvers > 0 ? completedOvers / (float)MaxOvers : 0f;
        bool powerplay = MaxOvers == 1 || progress < 0.30f;
        bool death = progress >= 0.75f;

        // ICC rule: strictly never pick the same bowler for consecutive overs
        int[] candidates = death
            ? new[] { 0, 4, 1, 3, 2 }
            : (powerplay ? new[] { 0, 1, 4, 2, 3 } : new[] { 2, 3, 1, 0, 4 });

        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] != currentBowlerIndex)
            {
                return candidates[i];
            }
        }
        return (currentBowlerIndex + 1) % _roster.Length;
    }

    private void ApplyBowlerToScene(BowlerRosterEntry entry)
    {
        var gm = CricketGameManager.Instance;
        BowlerController bowler = gm != null && gm.bowlerController != null ? gm.bowlerController : FindAnyObjectByType<BowlerController>();
        BallSpawner spawner = gm != null && gm.ballSpawner != null ? gm.ballSpawner : FindAnyObjectByType<BallSpawner>();

        if (bowler != null)
        {
            bowler.SetBowlerStyle(entry.bowlerStyle);
            if (entry.isLeftArmFast)
            {
                bowler.bowlerMarkPosition = new Vector3(-0.65f, 0f, 32.90f);
                bowler.deliveryCreasePosition = new Vector3(-0.65f, 0f, 19.35f);
                bowler.followThroughPosition = new Vector3(-1.55f, 0f, 16.0f);
                if (bowler.bowlerVisualRoot != null) bowler.bowlerVisualRoot.localScale = new Vector3(-1f, 1f, 1f);
                if (!bowler.IsBowling) bowler.transform.position = bowler.bowlerMarkPosition;
            }
        }

        if (spawner != null)
        {
            spawner.swingType = entry.primarySwing;
            spawner.deliverySpeedKmh = entry.baseSpeedKmh;
        }
    }

    private void ApplyPhaseFielding(int completedOvers)
    {
        if (FieldingManager.Instance == null) return;

        float progress = MaxOvers > 0 ? completedOvers / (float)MaxOvers : 0f;
        if (MaxOvers == 1 || progress < 0.30f)
        {
            FieldingManager.Instance.ApplyFieldingPreset(FieldingManager.FieldingPreset.Powerplay, true);
        }
        else if (progress >= 0.75f)
        {
            FieldingManager.Instance.ApplyFieldingPreset(FieldingManager.FieldingPreset.DeathOvers, true);
        }
        else
        {
            FieldingManager.Instance.ApplyFieldingPreset(FieldingManager.FieldingPreset.Balanced, true);
        }
    }
}
