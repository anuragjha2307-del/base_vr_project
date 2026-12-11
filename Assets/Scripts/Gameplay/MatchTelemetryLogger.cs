using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Continuous Match Telemetry Logger recording per-ball metadata, ball speed & bounce coordinates,
/// VR Eye-Tracking / Head-Gaze attention metrics, and batting swing/shot power into a crash-safe
/// incremental CSV file inside Desktop/CricketVR_MatchData/.
/// </summary>
public class MatchTelemetryLogger : MonoBehaviour
{
    public static MatchTelemetryLogger Instance { get; private set; }

    public string CurrentCsvFileName { get; private set; }
    public string CurrentCsvFilePath { get; private set; }
    public int LoggedBallsCount { get; private set; }

    private const string CsvHeader =
        "Timestamp_IST,Ball_Number,Over_Ball,Difficulty_Mode,Bowler_Type,Delivery_Length,Batsman_Stance," +
        "Ball_Release_Speed_KMPH,Ball_PostBounce_Speed_KMPH,Pitch_Bounce_X,Pitch_Bounce_Z,Delivery_Line,Crease_Arrival_Height_M," +
        "Eye_Gaze_Target_At_Release,Ball_Tracking_Lock_Ratio_%,First_Eye_Fixation_Latency_MS,Avg_Gaze_Error_Deg," +
        "Bat_Contact_Made,Bat_Swing_Speed_MPS,Bat_Contact_Zone,Shot_Power_Exit_Speed_KMPH,Shot_Launch_Angle_Deg,Shot_Direction_Zone,Ball_Outcome,DRS_Reviewed,Third_Umpire_Verdict," +
        "Game_Mode,Target_Score,Runs_Needed,Balls_Remaining,Bowler_Name_Style,Match_Result";

    // Active ball state
    private bool _trackingBall;
    private GameObject _activeBallObj;
    private Rigidbody _activeBallRb;
    private float _releaseTime;
    private int _ballNumber;
    private string _overBallStr;
    private string _difficultyModeStr;
    private string _bowlerType;
    private string _deliveryLength;
    private string _batsmanStance;
    private float _releaseSpeedKmh;
    private float _postBounceSpeedKmh;
    private float _pitchBounceX;
    private float _pitchBounceZ;
    private string _deliveryLine;
    private float _creaseArrivalHeightM;
    private bool _recordedCreaseHeight;

    // Eye tracking per-ball accumulators
    private string _gazeTargetAtRelease;
    private int _gazeSampleCount;
    private int _gazeLockedCount;
    private float _gazeErrorSumDeg;
    private float _firstFixationLatencyMs;

    // Bat impact accumulators
    private bool _batContactMade;
    private float _batSwingSpeedMps;
    private string _batContactZone;
    private float _shotExitSpeedKmh;
    private float _shotLaunchAngleDeg;
    private string _shotDirectionZone;
    private bool _drsReviewed;
    private string _thirdUmpireVerdict;

    private readonly List<string> _writtenRows = new List<string>(128);
    private static Camera _cachedMainCamera;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Instance = null;
        _cachedMainCamera = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        InitializeCsvFile();
    }

    private void OnDestroy()
    {
        FlushPendingBallOnExit();
        if (Instance == this) Instance = null;
    }

    private void InitializeCsvFile()
    {
        try
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            if (string.IsNullOrEmpty(desktop)) desktop = Application.persistentDataPath;
            string folderPath = Path.Combine(desktop, "CricketVR_MatchData");
            Directory.CreateDirectory(folderPath);

            DateTime istNow = GetIstNow();
            CurrentCsvFileName = $"CricketVR_Telemetry_{istNow:yyyyMMdd_HHmmss}.csv";
            CurrentCsvFilePath = Path.Combine(folderPath, CurrentCsvFileName);

            File.WriteAllText(CurrentCsvFilePath, CsvHeader + Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[MatchTelemetryLogger] Failed to create Desktop CSV: {ex.Message}");
        }
    }

    private static DateTime GetIstNow()
    {
        return DateTime.UtcNow.AddHours(5).AddMinutes(30);
    }

    public void NotifyBallReleased(
        GameObject ballObj,
        bool isSpin,
        BallSpawner.DeliveryLength length,
        BallSpawner.DeliveryLine line,
        bool isLeftHanded,
        float releaseSpeedKmh,
        Vector3 bowlerHandPos,
        Vector3 plannedBouncePos)
    {
        // If previous ball never formally finalized, commit it safely before starting next ball
        if (_trackingBall)
        {
            NotifyBallFinalized("Dot");
        }

        _trackingBall = true;
        _activeBallObj = ballObj;
        _activeBallRb = ballObj != null ? ballObj.GetComponent<Rigidbody>() : null;
        _releaseTime = Time.time;

        var gm = CricketGameManager.Instance;
        int completedBalls = gm != null ? gm.ballsBowled : _ballNumber;
        _ballNumber = completedBalls + 1;
        _overBallStr = $"{completedBalls / 6}.{(completedBalls % 6) + 1}";
        _difficultyModeStr = (gm != null && gm.IsEasyMode) ? "Easy" : "Hard";

        _bowlerType = isSpin ? "Spin" : "Fast";
        _deliveryLength = length switch
        {
            BallSpawner.DeliveryLength.Yorker => "Yorker",
            BallSpawner.DeliveryLength.Full => "Full",
            BallSpawner.DeliveryLength.Short => "Bouncer",
            _ => "Good"
        };
        _batsmanStance = isLeftHanded ? "LH" : "RH";
        _releaseSpeedKmh = releaseSpeedKmh;
        _postBounceSpeedKmh = releaseSpeedKmh;
        _pitchBounceX = plannedBouncePos.x;
        _pitchBounceZ = plannedBouncePos.z;
        _deliveryLine = line switch
        {
            BallSpawner.DeliveryLine.OutsideOff => "OffSide",
            BallSpawner.DeliveryLine.LegSide => "LegSide",
            _ => "Middle"
        };
        _creaseArrivalHeightM = -1f;
        _recordedCreaseHeight = false;

        _gazeSampleCount = 0;
        _gazeLockedCount = 0;
        _gazeErrorSumDeg = 0f;
        _firstFixationLatencyMs = -1f;
        _gazeTargetAtRelease = ClassifyGazeTargetAtRelease(bowlerHandPos, plannedBouncePos, ballObj != null ? ballObj.transform.position : bowlerHandPos);

        _batContactMade = false;
        _batSwingSpeedMps = 0f;
        _batContactZone = "None";
        _shotExitSpeedKmh = 0f;
        _shotLaunchAngleDeg = 0f;
        _shotDirectionZone = "None";
        _drsReviewed = false;
        _thirdUmpireVerdict = "None";
    }

    public void NotifyDRSOutcome(string verdict)
    {
        _drsReviewed = true;
        _thirdUmpireVerdict = string.IsNullOrEmpty(verdict) ? "NONE" : verdict;
        if (!string.IsNullOrEmpty(CurrentCsvFilePath) && _writtenRows.Count > 0)
        {
            // Update the most recently logged LBW row with the Third Umpire verdict
            int last = _writtenRows.Count - 1;
            string oldRow = _writtenRows[last];
            int idx = oldRow.LastIndexOf(",False,None", StringComparison.Ordinal);
            if (idx >= 0)
            {
                _writtenRows[last] = oldRow.Substring(0, idx) + $",True,{_thirdUmpireVerdict}";
                ExportCsvAndNotify();
            }
        }
    }

    public void NotifyBallPitched(Vector3 pitchPt, float postBounceSpeedMs)
    {
        if (!_trackingBall) return;
        _pitchBounceX = pitchPt.x;
        _pitchBounceZ = pitchPt.z;
        _postBounceSpeedKmh = postBounceSpeedMs * 3.6f;
    }

    public void NotifyBatContact(
        float batSwingSpeedMps,
        string contactZone,
        Vector3 exitVelocityMs,
        string shotDirectionZone)
    {
        if (!_trackingBall) return;
        _batContactMade = true;
        _batSwingSpeedMps = batSwingSpeedMps;
        _batContactZone = string.IsNullOrEmpty(contactZone) ? "SweetSpot" : contactZone;
        _shotExitSpeedKmh = exitVelocityMs.magnitude * 3.6f;

        Vector2 horiz = new Vector2(exitVelocityMs.x, exitVelocityMs.z);
        _shotLaunchAngleDeg = Mathf.Atan2(exitVelocityMs.y, Mathf.Max(0.01f, horiz.magnitude)) * Mathf.Rad2Deg;
        _shotDirectionZone = string.IsNullOrEmpty(shotDirectionZone) ? "Straight" : shotDirectionZone;
    }

    public void NotifyBallFinalized(string rawOutcomeBanner)
    {
        if (!_trackingBall) return;
        _trackingBall = false;

        string outcome = NormalizeBallOutcome(rawOutcomeBanner);
        float lockRatio = _gazeSampleCount > 0 ? (_gazeLockedCount / (float)_gazeSampleCount) * 100f : 0f;
        float avgGazeErr = _gazeSampleCount > 0 ? (_gazeErrorSumDeg / _gazeSampleCount) : 0f;
        float arrivalHeight = _recordedCreaseHeight ? _creaseArrivalHeightM : 0f;
        float firstFixMs = _firstFixationLatencyMs >= 0f ? _firstFixationLatencyMs : -1f;

        var mm = MatchModeManager.Instance;
        string gameModeTag = mm != null ? mm.CsvGameModeTag : "Freestyle";
        int targetScore = mm != null ? mm.targetRuns : 0;
        int runsNeeded = mm != null ? mm.RunsNeeded : 0;
        int ballsRem = mm != null ? mm.BallsRemaining : 0;
        string bowlerNameStyle = (mm != null && mm.IsMatchMode)
            ? $"{mm.CurrentBowler.bowlerName} ({mm.CurrentBowler.styleLabel})"
            : _bowlerType;
        string matchResult = mm != null ? mm.CsvMatchResult : "Freestyle";

        string row = string.Format(
            CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4},{5},{6},{7:F2},{8:F2},{9:F3},{10:F3},{11},{12:F3},{13},{14:F1},{15:F1},{16:F2},{17},{18:F2},{19},{20:F2},{21:F1},{22},{23},{24},{25},{26},{27},{28},{29},{30},{31}",
            GetIstNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            _ballNumber,
            _overBallStr,
            _difficultyModeStr,
            _bowlerType,
            _deliveryLength,
            _batsmanStance,
            _releaseSpeedKmh,
            _postBounceSpeedKmh,
            _pitchBounceX,
            _pitchBounceZ,
            _deliveryLine,
            arrivalHeight,
            _gazeTargetAtRelease,
            lockRatio,
            firstFixMs,
            avgGazeErr,
            _batContactMade ? "True" : "False",
            _batSwingSpeedMps,
            _batContactZone,
            _shotExitSpeedKmh,
            _shotLaunchAngleDeg,
            _shotDirectionZone,
            outcome,
            _drsReviewed ? "True" : "False",
            _thirdUmpireVerdict,
            gameModeTag,
            targetScore,
            runsNeeded,
            ballsRem,
            bowlerNameStyle,
            matchResult);

        _writtenRows.Add(row);
        LoggedBallsCount++;

        if (!string.IsNullOrEmpty(CurrentCsvFilePath))
        {
            try
            {
                File.AppendAllText(CurrentCsvFilePath, row + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MatchTelemetryLogger] CSV append failed: {ex.Message}");
            }
        }
    }

    private void Update()
    {
        if (!_trackingBall || _activeBallObj == null) return;

        Vector3 ballPos = _activeBallObj.transform.position;

        // Record exact crease arrival height as ball crosses batting popping crease (Z <= 1.22m)
        if (!_recordedCreaseHeight && ballPos.z <= 1.22f)
        {
            _recordedCreaseHeight = true;
            _creaseArrivalHeightM = Mathf.Max(0f, ballPos.y);
        }

        // High-frequency VR Eye Tracking / Head-Gaze sampling while ball is traveling toward batsman
        if (!_batContactMade && ballPos.z > -0.5f)
        {
            GetActiveGazeRay(out Vector3 origin, out Vector3 dir);
            Vector3 toBall = (ballPos - origin).normalized;
            float errDeg = Vector3.Angle(dir, toBall);

            _gazeSampleCount++;
            _gazeErrorSumDeg += errDeg;
            if (errDeg < 5.0f)
            {
                _gazeLockedCount++;
                if (_firstFixationLatencyMs < 0f)
                {
                    _firstFixationLatencyMs = (Time.time - _releaseTime) * 1000f;
                }
            }
        }
    }

    public string ExportCsvAndNotify()
    {
        if (_trackingBall)
        {
            NotifyBallFinalized("Dot");
        }

        if (string.IsNullOrEmpty(CurrentCsvFilePath))
        {
            InitializeCsvFile();
        }

        // Rewrite full file cleanly to ensure zero missing rows
        if (!string.IsNullOrEmpty(CurrentCsvFilePath))
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(CsvHeader);
                for (int i = 0; i < _writtenRows.Count; i++)
                {
                    sb.AppendLine(_writtenRows[i]);
                }
                File.WriteAllText(CurrentCsvFilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MatchTelemetryLogger] CSV flush failed: {ex.Message}");
            }
        }

        string msg = $"CSV SAVED: {CurrentCsvFileName}";
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.lastOutcomeBanner = msg;
            var ui = FindAnyObjectByType<VRScoreboardUI>();
            if (ui != null) ui.RefreshUI();
        }
        Debug.Log($"<color=cyan>[MatchTelemetryLogger]</color> {msg} ({CurrentCsvFilePath})");
        return CurrentCsvFilePath;
    }

    public void SaveAndExitApplication()
    {
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.lastOutcomeBanner = "SAVING DATA & EXITING...";
            var ui = FindAnyObjectByType<VRScoreboardUI>();
            if (ui != null) ui.RefreshUI();
        }

        ExportCsvAndNotify();

#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void FlushPendingBallOnExit()
    {
        if (_trackingBall)
        {
            NotifyBallFinalized("Dot");
        }
    }

    private static void GetActiveGazeRay(out Vector3 origin, out Vector3 dir)
    {
        if (VREyeTrackingManager.Instance != null && VREyeTrackingManager.Instance.CurrentSample.combinedValid)
        {
            var s = VREyeTrackingManager.Instance.CurrentSample;
            origin = s.combinedOrigin;
            dir = s.combinedDirection;
            return;
        }

        if (_cachedMainCamera == null) _cachedMainCamera = Camera.main;
        Camera cam = _cachedMainCamera;
        if (cam != null)
        {
            origin = cam.transform.position;
            dir = cam.transform.forward;
            return;
        }

        origin = Vector3.zero;
        dir = Vector3.forward;
    }

    private static string ClassifyGazeTargetAtRelease(Vector3 handPos, Vector3 pitchSpot, Vector3 ballPos)
    {
        GetActiveGazeRay(out Vector3 origin, out Vector3 dir);
        float handErr = Vector3.Angle(dir, (handPos - origin).normalized);
        float pitchErr = Vector3.Angle(dir, (pitchSpot - origin).normalized);
        float ballErr = Vector3.Angle(dir, (ballPos - origin).normalized);

        if (ballErr <= 6.5f && ballErr <= handErr && ballErr <= pitchErr) return "Ball";
        if (handErr <= 8.0f && handErr <= pitchErr) return "BowlerHand";
        if (pitchErr <= 9.0f) return "PitchSpot";
        return "Other";
    }

    private static string NormalizeBallOutcome(string banner)
    {
        if (string.IsNullOrEmpty(banner)) return "Dot";
        string u = banner.ToUpperInvariant();
        if (u.Contains("SIX") || u.Contains("6 RUN")) return "6";
        if (u.Contains("FOUR") || u.Contains("4 RUN")) return "4";
        if (u.Contains("3 RUN")) return "3";
        if (u.Contains("2 RUN")) return "2";
        if (u.Contains("1 RUN")) return "1";
        if (u.Contains("BOWLED")) return "Bowled";
        if (u.Contains("CAUGHT")) return "Caught";
        if (u.Contains("LBW")) return "LBW";
        if (u.Contains("STUMP")) return "Stumped";
        if (u.Contains("WIDE")) return "Wide";
        return "Dot";
    }
}
