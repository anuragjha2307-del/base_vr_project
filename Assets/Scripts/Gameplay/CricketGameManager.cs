using System;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Central match controller for VR Cricket:
/// Tracks runs, wickets, overs, boundaries (4/6), delivery presets,
/// crowd celebration audio, and coordinates the bowler & stumps reset cycle.
/// </summary>
public class CricketGameManager : MonoBehaviour
{
    public enum DeliveryPreset
    {
        FastOutswing,
        FastInswing,
        Yorker,
        ShortBouncer,
        MediumStraight,
        OffSpin
    }

    public enum DifficultyMode
    {
        Easy,
        Hard
    }

    public static CricketGameManager Instance { get; private set; }

    [Header("Global Match Difficulty")]
    public DifficultyMode difficultyMode = DifficultyMode.Easy;
    public bool IsEasyMode => difficultyMode == DifficultyMode.Easy;
    public event Action<DifficultyMode> OnDifficultyChanged;

    [Header("Match Scoreboard State")]
    public int runs = 0;
    public int wickets = 0;
    public int ballsBowled = 0;
    public int fours = 0;
    public int sixes = 0;
    public int maxWickets = 10;

    [Header("Live Delivery & Shot Telemetry")]
    public static readonly int[] SpeedOptionsKmh = { 80, 90, 100, 110, 120, 130, 140, 150 };
    public DeliveryPreset currentPreset = DeliveryPreset.FastOutswing;
    public float selectedDeliverySpeedKmh = 140f;
    public bool useCustomSelectedSpeed = true;
    public string lastOutcomeBanner = "READY AT CREASE";
    public float lastBallSpeedKmh = 140f;
    public float lastShotExitSpeedKmh = 0f;
    public float lastShotDistanceMeters = 0f;

    [Header("Scene References")]
    public BowlerController bowlerController;
    public BallSpawner ballSpawner;
    public StumpsController battingStumps;
    public VRCricketPlayerRig playerRig;
    public TwoHandedVRBat vrBat;

    [Header("Pitch Geometry")]
    public Vector3 pitchCenter = new Vector3(0f, 0f, 10.06f);
    public float boundaryRadius = 58.0f;

    public event Action OnScoreChanged;
    public event Action<string, int> OnBallOutcome;

    private AudioSource _stadiumAudio;
    private AudioClip _cheerClip;
    private AudioClip _wicketClip;
    private bool _ballInPlay = false;

    public string OversFormatted => $"{ballsBowled / 6}.{ballsBowled % 6}";
    public bool IsBallInPlay => _ballInPlay;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        int savedDiff = PlayerPrefs.GetInt("VRCricket_DifficultyMode", (int)DifficultyMode.Easy);
        difficultyMode = (DifficultyMode)Mathf.Clamp(savedDiff, 0, 1);

        _stadiumAudio = GetComponent<AudioSource>();
        if (_stadiumAudio == null)
        {
            _stadiumAudio = gameObject.AddComponent<AudioSource>();
            _stadiumAudio.spatialBlend = 0f;
            _stadiumAudio.playOnAwake = false;
        }

        _cheerClip = CreateNoiseBurstClip("CrowdCheer", 1.6f, 0.35f);
        _wicketClip = CreateImpactToneClip("StumpsHit", 220f, 0.35f);
    }

    private void Start()
    {
        RefreshReferences();
        ApplyDeliveryPreset(currentPreset);
        NotifyScoreChanged();
    }

    private void Update()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.rKey.wasPressedThisFrame) RecenterBatsman();
            if (kb.gKey.wasPressedThisFrame) SummonOrEquipBat();
            if (kb.bKey.wasPressedThisFrame) BowlNextBall();
            if (kb.tKey.wasPressedThisFrame) CycleDeliveryPreset();
            if (kb.digit1Key.wasPressedThisFrame) SelectPreset(DeliveryPreset.FastOutswing);
            if (kb.digit2Key.wasPressedThisFrame) SelectPreset(DeliveryPreset.FastInswing);
            if (kb.digit3Key.wasPressedThisFrame) SelectPreset(DeliveryPreset.Yorker);
            if (kb.digit4Key.wasPressedThisFrame) SelectPreset(DeliveryPreset.ShortBouncer);
            if (kb.digit5Key.wasPressedThisFrame) SelectPreset(DeliveryPreset.OffSpin);
            if (kb.leftBracketKey.wasPressedThisFrame) StepDeliverySpeed(-1);
            if (kb.rightBracketKey.wasPressedThisFrame) StepDeliverySpeed(1);
            if (kb.aKey.wasPressedThisFrame) ToggleBowlerAI();
            if (kb.sKey.wasPressedThisFrame) ToggleSpinOrFastBowler();
        }
#endif
    }

    public void RefreshReferences()
    {
        if (bowlerController == null) bowlerController = FindAnyObjectByType<BowlerController>();
        if (ballSpawner == null) ballSpawner = FindAnyObjectByType<BallSpawner>();
        if (playerRig == null) playerRig = FindAnyObjectByType<VRCricketPlayerRig>();
        if (vrBat == null) vrBat = FindAnyObjectByType<TwoHandedVRBat>();

        if (battingStumps == null)
        {
            GameObject stumpsObj = GameObject.Find("Batting_Stumps");
            if (stumpsObj != null) battingStumps = stumpsObj.GetComponent<StumpsController>();
        }
    }

    public void NotifyBallReleased(float speedKmh)
    {
        _ballInPlay = true;
        lastBallSpeedKmh = speedKmh;
        lastOutcomeBanner = $"{speedKmh:F0} KM/H INCOMING!";
        if (CricketLBWManager.Instance != null) CricketLBWManager.Instance.ResetForNewDelivery();
        if (LBWSystem.Instance != null) LBWSystem.Instance.ResetForNewDelivery();
        NotifyScoreChanged();
    }

    public void BowlNextBall()
    {
        if (MatchModeManager.Instance != null &&
            (MatchModeManager.Instance.IsMatchFinished || MatchModeManager.Instance.IsSimulatingInnings))
        {
            return;
        }
        if (ThirdUmpireDRSManager.Instance != null)
        {
            ThirdUmpireDRSManager.Instance.ForceCloseDRSOverlay();
        }
        if (!string.IsNullOrEmpty(lastOutcomeBanner) &&
            (lastOutcomeBanner.Contains("DRS") || lastOutcomeBanner.Contains("LBW")))
        {
            lastOutcomeBanner = "BOWLING NEXT BALL...";
            NotifyScoreChanged();
        }
        if (MatchHighlightManager.Instance != null)
        {
            MatchHighlightManager.Instance.SkipReplayIfPlaying();
        }
        RefreshReferences();
        if (bowlerController != null && !bowlerController.IsBowling)
        {
            if (battingStumps != null) battingStumps.ResetStumpsImmediate();
            bowlerController.StartDelivery();
        }
    }

    public void SetDeliverySpeed(int speedKmh)
    {
        RefreshReferences();
        selectedDeliverySpeedKmh = Mathf.Clamp(speedKmh, 80, 150);
        useCustomSelectedSpeed = true;
        lastBallSpeedKmh = selectedDeliverySpeedKmh;

        if (ballSpawner != null)
        {
            ballSpawner.deliverySpeedKmh = selectedDeliverySpeedKmh;
        }
        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.aiControlsSpeed = false;
        }

        lastOutcomeBanner = $"SPEED SET: {selectedDeliverySpeedKmh:F0} KM/H";
        NotifyScoreChanged();
    }

    public void StepDeliverySpeed(int direction)
    {
        int current = Mathf.RoundToInt(selectedDeliverySpeedKmh);
        int idx = Array.IndexOf(SpeedOptionsKmh, current);
        if (idx < 0) idx = SpeedOptionsKmh.Length - 2; // Default near 140
        idx = Mathf.Clamp(idx + direction, 0, SpeedOptionsKmh.Length - 1);
        SetDeliverySpeed(SpeedOptionsKmh[idx]);
    }

    public void ToggleDifficulty()
    {
        SetDifficulty(difficultyMode == DifficultyMode.Easy ? DifficultyMode.Hard : DifficultyMode.Easy);
    }

    public void SetDifficulty(DifficultyMode mode)
    {
        difficultyMode = mode;
        PlayerPrefs.SetInt("VRCricket_DifficultyMode", (int)mode);
        PlayerPrefs.Save();

        lastOutcomeBanner = mode == DifficultyMode.Easy
            ? "DIFFICULTY: EASY (NEWBIE MODE)"
            : "DIFFICULTY: HARD (PRO MODE)";

        OnDifficultyChanged?.Invoke(difficultyMode);
        NotifyScoreChanged();
    }

    public void CycleDeliveryPreset()
    {
        int count = Enum.GetValues(typeof(DeliveryPreset)).Length;
        DeliveryPreset next = (DeliveryPreset)(((int)currentPreset + 1) % count);
        SelectPreset(next);
    }

    public void ToggleSpinOrFastBowler()
    {
        RefreshReferences();
        if (bowlerController == null) return;
        SetSpinBowlerActive(!bowlerController.IsSpinBowler);
    }

    public void SetSpinBowlerActive(bool enableSpinBowler)
    {
        RefreshReferences();
        if (bowlerController == null) return;

        var targetStyle = enableSpinBowler
            ? BowlerController.BowlerStyle.RightArmSpin
            : BowlerController.BowlerStyle.RightArmFast;

        bowlerController.SetBowlerStyle(targetStyle);

        selectedDeliverySpeedKmh = enableSpinBowler ? 86f : 140f;
        lastBallSpeedKmh = selectedDeliverySpeedKmh;
        useCustomSelectedSpeed = false;

        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.aiControlsSpeed = true;
            if (BowlerAIAgent.Instance.aiEnabled && ballSpawner != null)
            {
                BowlerAIAgent.Instance.PlanAndApplyNextDelivery(ballSpawner, bowlerController);
            }
        }
        else if (!enableSpinBowler)
        {
            SelectPreset(DeliveryPreset.FastOutswing);
        }
        else
        {
            SelectPreset(DeliveryPreset.OffSpin);
        }

        lastOutcomeBanner = enableSpinBowler
            ? "SPIN BOWLER ACTIVE (75-98 KM/H)"
            : "FAST BOWLER ACTIVE (130-155 KM/H)";
        NotifyScoreChanged();
    }

    public void ToggleBowlerAI()
    {
        if (BowlerAIAgent.Instance == null) return;
        BowlerAIAgent.Instance.aiEnabled = !BowlerAIAgent.Instance.aiEnabled;
        if (BowlerAIAgent.Instance.aiEnabled)
        {
            BowlerAIAgent.Instance.aiControlsSpeed = true;
            lastOutcomeBanner = "BOWLER AI AGENT: ENABLED";
        }
        else
        {
            ApplyDeliveryPreset(currentPreset);
            lastOutcomeBanner = $"MANUAL PRESET: {GetPresetLabel(currentPreset)}";
        }
        NotifyScoreChanged();
    }

    public void SelectPreset(DeliveryPreset preset)
    {
        if (BowlerAIAgent.Instance != null) BowlerAIAgent.Instance.aiEnabled = false;
        currentPreset = preset;
        ApplyDeliveryPreset(preset);
        lastOutcomeBanner = $"MODE: {GetPresetLabel(preset)}";
        NotifyScoreChanged();
    }

    public string GetPresetLabel(DeliveryPreset preset)
    {
        return preset switch
        {
            DeliveryPreset.FastOutswing => "140 km/h Outswing",
            DeliveryPreset.FastInswing => "142 km/h Inswing",
            DeliveryPreset.Yorker => "145 km/h Yorker",
            DeliveryPreset.ShortBouncer => "144 km/h Bouncer",
            DeliveryPreset.MediumStraight => "124 km/h Seam",
            DeliveryPreset.OffSpin => "88 km/h Off-Spin",
            _ => preset.ToString()
        };
    }

    public void ApplyDeliveryPreset(DeliveryPreset preset)
    {
        RefreshReferences();
        if (ballSpawner == null) return;

        switch (preset)
        {
            case DeliveryPreset.FastOutswing:
                ballSpawner.deliverySpeedKmh = 140f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.GoodLength;
                ballSpawner.swingType = BallSpawner.SwingType.Outswing;
                ballSpawner.lineOffset = -0.15f;
                ballSpawner.swingIntensity = 1.1f;
                break;

            case DeliveryPreset.FastInswing:
                ballSpawner.deliverySpeedKmh = 142f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.FullPitch;
                ballSpawner.swingType = BallSpawner.SwingType.Inswing;
                ballSpawner.lineOffset = 0.05f;
                ballSpawner.swingIntensity = 1.15f;
                break;

            case DeliveryPreset.Yorker:
                ballSpawner.deliverySpeedKmh = 145f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.Yorker;
                ballSpawner.swingType = BallSpawner.SwingType.Inswing;
                ballSpawner.lineOffset = 0.0f;
                ballSpawner.swingIntensity = 0.7f;
                break;

            case DeliveryPreset.ShortBouncer:
                ballSpawner.deliverySpeedKmh = 144f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.ShortBouncer;
                ballSpawner.swingType = BallSpawner.SwingType.None;
                ballSpawner.lineOffset = -0.05f;
                ballSpawner.swingIntensity = 0.2f;
                break;

            case DeliveryPreset.MediumStraight:
                ballSpawner.deliverySpeedKmh = 124f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.GoodLength;
                ballSpawner.swingType = BallSpawner.SwingType.None;
                ballSpawner.lineOffset = -0.10f;
                ballSpawner.swingIntensity = 0.3f;
                break;

            case DeliveryPreset.OffSpin:
                ballSpawner.deliverySpeedKmh = 88f;
                ballSpawner.deliveryLength = BallSpawner.DeliveryLength.FullPitch;
                ballSpawner.swingType = BallSpawner.SwingType.Inswing;
                ballSpawner.lineOffset = -0.22f;
                ballSpawner.swingIntensity = 1.4f;
                break;
        }

        if (useCustomSelectedSpeed)
        {
            ballSpawner.deliverySpeedKmh = selectedDeliverySpeedKmh;
        }
        else
        {
            selectedDeliverySpeedKmh = ballSpawner.deliverySpeedKmh;
        }
    }

    public void RegisterRuns(int scoredRuns, string banner, float exitSpeedKmh = 0f, float distanceM = 0f, bool isLegalDelivery = true)
    {
        if (!_ballInPlay) return;
        _ballInPlay = false;

        runs += scoredRuns;
        if (isLegalDelivery) ballsBowled++;
        if (scoredRuns == 4) fours++;
        if (scoredRuns == 6) sixes++;

        lastOutcomeBanner = banner;
        lastShotExitSpeedKmh = exitSpeedKmh;
        lastShotDistanceMeters = distanceM;

        if (CrowdAudioManager.Instance != null)
        {
            if (scoredRuns >= 6) CrowdAudioManager.Instance.OnSix();
            else if (scoredRuns >= 4) CrowdAudioManager.Instance.OnFour();
            else if (scoredRuns == 0 && isLegalDelivery) CrowdAudioManager.Instance.OnNearMiss();
        }
        else if (scoredRuns >= 4 && _stadiumAudio != null && _cheerClip != null)
        {
            _stadiumAudio.PlayOneShot(_cheerClip, scoredRuns == 6 ? 0.9f : 0.65f);
        }

        // Live Hinglish/English Commentary + Night Match Six Fireworks & Floodlight Show
        if (CommentaryManager.Instance != null)
        {
            if (scoredRuns >= 6) CommentaryManager.Instance.OnSix();
            else if (scoredRuns >= 4) CommentaryManager.Instance.OnFour();
            else if (scoredRuns == 0 && isLegalDelivery && ballSpawner != null && ballSpawner.deliveryLength == BallSpawner.DeliveryLength.Yorker)
                CommentaryManager.Instance.OnYorker();
        }
        if (scoredRuns >= 4 && MatchHighlightManager.Instance != null)
        {
            MatchHighlightManager.Instance.TriggerBoundaryHighlight(scoredRuns, exitSpeedKmh, distanceM);
        }
        if (scoredRuns >= 6 && StadiumPyroAndLightShow.Instance != null)
        {
            StadiumPyroAndLightShow.Instance.OnSix();
        }

        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.RecordBallOutcome(scoredRuns, false, banner);
        }
        if (MatchTelemetryLogger.Instance != null)
        {
            MatchTelemetryLogger.Instance.NotifyBallFinalized(banner);
        }

        OnBallOutcome?.Invoke(banner, scoredRuns);
        if (MatchModeManager.Instance != null)
        {
            MatchModeManager.Instance.OnDeliveryCompleted(scoredRuns, false, isLegalDelivery, exitSpeedKmh);
        }
        NotifyScoreChanged();
    }

    public void RegisterWicket(string dismissalReason = "BOWLED!")
    {
        if (!_ballInPlay) return;

        string upperReason = (dismissalReason ?? "").ToUpperInvariant();
        if (MatchModeManager.Instance != null &&
            MatchModeManager.Instance.nextDeliveryIsFreeHit &&
            !upperReason.Contains("RUN OUT"))
        {
            RegisterRuns(0, "FREE HIT! NOT OUT!", 0f, 0f, true);
            return;
        }

        _ballInPlay = false;

        wickets++;
        ballsBowled++;
        lastOutcomeBanner = dismissalReason;

        if (CrowdAudioManager.Instance != null)
        {
            CrowdAudioManager.Instance.OnWicket();
        }
        if (MatchHighlightManager.Instance != null)
        {
            MatchHighlightManager.Instance.TriggerWicketHighlight(dismissalReason, lastBallSpeedKmh);
        }
        else if (WicketHighlightRecorder.Instance != null)
        {
            WicketHighlightRecorder.Instance.TriggerWicketHighlight(dismissalReason);
        }
        if (CommentaryManager.Instance != null)
        {
            string upper = (dismissalReason ?? "").ToUpperInvariant();
            if (upper.Contains("LBW")) CommentaryManager.Instance.OnLBW();
            else if (upper.Contains("CAUGHT") || upper.Contains("CATCH")) CommentaryManager.Instance.OnCaught();
            else if (ballSpawner != null && ballSpawner.deliveryLength == BallSpawner.DeliveryLength.Yorker && UnityEngine.Random.value < 0.45f)
                CommentaryManager.Instance.OnYorker();
            else CommentaryManager.Instance.OnBowled();
        }
        if (StadiumPyroAndLightShow.Instance != null)
        {
            StadiumPyroAndLightShow.Instance.OnWicket();
        }
        if (_stadiumAudio != null && _wicketClip != null)
        {
            _stadiumAudio.PlayOneShot(_wicketClip, 0.9f);
        }

        if (wickets >= maxWickets)
        {
            lastOutcomeBanner = $"ALL OUT! FINAL: {runs}/{wickets}";
        }

        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.RecordBallOutcome(0, true, lastOutcomeBanner);
        }
        if (MatchTelemetryLogger.Instance != null)
        {
            MatchTelemetryLogger.Instance.NotifyBallFinalized(lastOutcomeBanner);
        }

        OnBallOutcome?.Invoke(lastOutcomeBanner, 0);
        if (MatchModeManager.Instance != null)
        {
            MatchModeManager.Instance.OnDeliveryCompleted(0, true, true, 0f);
        }
        NotifyScoreChanged();
    }

    public void RecenterBatsman()
    {
        RefreshReferences();
        if (playerRig != null)
        {
            playerRig.RecenterAtCrease();
            lastOutcomeBanner = "GUARD TAKEN AT CREASE";
            NotifyScoreChanged();
        }
    }

    public void SummonOrEquipBat()
    {
        RefreshReferences();
        if (vrBat != null)
        {
            vrBat.EquipOrSummonBat();
            lastOutcomeBanner = "BAT READY IN HAND";
            NotifyScoreChanged();
        }
    }

    public void ResetMatch()
    {
        if (MatchModeManager.Instance != null && MatchModeManager.Instance.IsMatchMode)
        {
            MatchModeManager.Instance.RestartMatch();
            return;
        }
        ResetScoreForNewMatch();
    }

    public void ResetScoreForNewMatch()
    {
        runs = 0;
        wickets = 0;
        ballsBowled = 0;
        fours = 0;
        sixes = 0;
        _ballInPlay = false;
        lastShotExitSpeedKmh = 0f;
        lastShotDistanceMeters = 0f;
        lastOutcomeBanner = "NEW INNINGS STARTED";

        if (battingStumps != null) battingStumps.ResetStumpsImmediate();
        NotifyScoreChanged();
    }

    public void NotifyScoreChanged()
    {
        OnScoreChanged?.Invoke();
    }

    private AudioClip CreateNoiseBurstClip(string clipName, float duration, float gain)
    {
        int sampleRate = 22050;
        int samplesCount = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create(clipName, samplesCount, 1, sampleRate, false);
        float[] data = new float[samplesCount];
        System.Random rng = new System.Random(42);
        for (int i = 0; i < samplesCount; i++)
        {
            float t = (float)i / samplesCount;
            float env = Mathf.Sin(t * Mathf.PI);
            data[i] = ((float)rng.NextDouble() * 2f - 1f) * env * gain;
        }
        clip.SetData(data, 0);
        return clip;
    }

    private AudioClip CreateImpactToneClip(string clipName, float freq, float duration)
    {
        int sampleRate = 22050;
        int samplesCount = (int)(sampleRate * duration);
        AudioClip clip = AudioClip.Create(clipName, samplesCount, 1, sampleRate, false);
        float[] data = new float[samplesCount];
        for (int i = 0; i < samplesCount; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 14f);
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.8f;
        }
        clip.SetData(data, 0);
        return clip;
    }
}
