using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>
/// Implements video/VR-based Temporal Occlusion Training (Müller et al., 2024):
/// controls exact visual occlusion windows, records ball trajectories for un-occluded
/// feedback replays, logs response accuracy & decision time (CSV), and supports
/// Point-Light Display, Above-Real-Time Speed, and Performance Pressure modes.
/// </summary>
public class TemporalOcclusionManager : MonoBehaviour
{
    public enum TrainingMode
    {
        Off,
        PerceptionOnly,     // Occlude -> Player predicts Line & Length -> Un-occluded Replay
        PerceptionAction    // Occlude -> Player swings VR bat -> Un-occluded Replay & Timing
    }

    public enum OcclusionWindow
    {
        None,
        PreReleaseMinus80ms,
        AtRelease0ms,
        PostRelease80ms,
        PostRelease160ms,
        PreBounce
    }

    public enum StudyPhase
    {
        PreTest,
        Training,
        PostTest,
        TransferTest
    }

    [Serializable]
    public struct TrialRecord
    {
        public int trialNumber;
        public StudyPhase phase;
        public OcclusionWindow occlusion;
        public string actualLength;
        public string actualLine;
        public string predictedLength;
        public string predictedLine;
        public bool lengthCorrect;
        public bool lineCorrect;
        public float decisionTimeMs;
        public bool pointLightMode;
        public float timeScale;
        public bool pressureMode;
    }

    public static TemporalOcclusionManager Instance { get; private set; }

    [Header("Training Configuration")]
    public TrainingMode trainingMode = TrainingMode.Off;
    public OcclusionWindow occlusionWindow = OcclusionWindow.AtRelease0ms;
    public StudyPhase currentPhase = StudyPhase.Training;
    [Tooltip("If true, blacks out the entire VR/monitor view during occlusion; if false, hides only the cricket ball.")]
    public bool fullScreenBlackout = true;
    public float blackoutDurationSeconds = 2.0f;

    [Header("Transfer & Stress Manipulations (PDF)")]
    public bool pointLightDisplayMode = false;
    [Range(1.0f, 1.5f)]
    public float aboveRealTimeScale = 1.0f;
    public bool simulatedPressureMode = false;

    [Header("Automatic Study Protocol (PreTest -> Training -> PostTest -> Transfer)")]
    public bool autoStudyProtocolActive = false;
    public int preTestTrialsCount = 4;
    public int trainingTrialsCount = 8;
    public int postTestTrialsCount = 4;
    public int transferTrialsCount = 4;
    private int _phaseTrialCounter = 0;

    [Header("Session Telemetry")]
    public int totalTrials = 0;
    public int correctTrials = 0;
    public float lastDecisionTimeMs = 0f;
    public string lastFeedbackText = "OCCLUSION TRAINING: OFF";

    public event Action OnTrainingStateChanged;

    private readonly List<TrialRecord> _trialHistory = new List<TrialRecord>();
    private readonly List<Vector3> _recordedBallPath = new List<Vector3>(128);

    private GameObject _blackoutVeilObj;
    private Renderer _blackoutVeilRenderer;
    private GameObject _activeBall;
    private BallSpawner.DeliveryLength _currentActualLength;
    private BallSpawner.DeliveryLine _currentActualLine;
    private float _occlusionStartTime;
    private bool _awaitingPrediction;
    private bool _trialGradedThisBall;
    private bool _ballHitByBatThisDelivery;
    private bool _isOccluded;
    private Coroutine _occlusionCoroutine;
    private Coroutine _replayCoroutine;
    private AudioSource _pressureAudio;
    private AudioClip _heartbeatClip;

    public float AccuracyPercent => totalTrials > 0 ? (correctTrials / (float)totalTrials) * 100f : 0f;
    public bool IsAwaitingPrediction => _awaitingPrediction;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticInstance()
    {
        Instance = null;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        _pressureAudio = gameObject.AddComponent<AudioSource>();
        _pressureAudio.spatialBlend = 0f;
        _pressureAudio.loop = true;
        _pressureAudio.playOnAwake = false;
        _heartbeatClip = CreateHeartbeatClip();
    }

    private void OnDestroy()
    {
        if (Time.timeScale != 1f) Time.timeScale = 1f;
    }

    private void FixedUpdate()
    {
        if (trainingMode == TrainingMode.Off) return;

        if (_activeBall != null && _activeBall.activeInHierarchy)
        {
            _recordedBallPath.Add(_activeBall.transform.position);
        }
    }

    public void CycleTrainingMode()
    {
        int next = ((int)trainingMode + 1) % Enum.GetValues(typeof(TrainingMode)).Length;
        SetTrainingMode((TrainingMode)next);
    }

    public void SetTrainingMode(TrainingMode mode)
    {
        trainingMode = mode;
        SetOcclusionActive(false);

        if (trainingMode == TrainingMode.Off)
        {
            Time.timeScale = 1f;
            lastFeedbackText = "OCCLUSION TRAINING: OFF";
        }
        else
        {
            Time.timeScale = aboveRealTimeScale;
            lastFeedbackText = $"MODE: {trainingMode} ({occlusionWindow})";
        }
        OnTrainingStateChanged?.Invoke();
    }

    public void CycleOcclusionWindow()
    {
        int next = ((int)occlusionWindow + 1) % Enum.GetValues(typeof(OcclusionWindow)).Length;
        occlusionWindow = (OcclusionWindow)next;
        lastFeedbackText = $"WINDOW: {occlusionWindow}";
        OnTrainingStateChanged?.Invoke();
    }

    public void TogglePointLightDisplay()
    {
        pointLightDisplayMode = !pointLightDisplayMode;
        var bowler = FindAnyObjectByType<BowlerController>();
        if (bowler != null)
        {
            BowlerVisualBuilder.SetPointLightMode(bowler.transform, pointLightDisplayMode);
        }
        lastFeedbackText = $"POINT-LIGHT: {(pointLightDisplayMode ? "ON" : "OFF")}";
        OnTrainingStateChanged?.Invoke();
    }

    public void ToggleAboveRealTime()
    {
        aboveRealTimeScale = aboveRealTimeScale > 1.05f ? 1.0f : 1.25f;
        if (trainingMode != TrainingMode.Off)
        {
            Time.timeScale = aboveRealTimeScale;
        }
        lastFeedbackText = $"SPEED SCALE: {aboveRealTimeScale:F2}x";
        OnTrainingStateChanged?.Invoke();
    }

    public void TogglePressureMode()
    {
        simulatedPressureMode = !simulatedPressureMode;
        if (simulatedPressureMode && _pressureAudio != null && _heartbeatClip != null)
        {
            _pressureAudio.clip = _heartbeatClip;
            _pressureAudio.volume = 0.45f;
            _pressureAudio.Play();
            lastFeedbackText = "PRESSURE MODE: 6 NEEDED OFF 1 BALL!";
        }
        else if (_pressureAudio != null)
        {
            _pressureAudio.Stop();
            lastFeedbackText = "PRESSURE MODE: OFF";
        }
        OnTrainingStateChanged?.Invoke();
    }

    /// <summary>
    /// Called by BowlerController when run-up starts so PreRelease (-80ms) occlusion can be scheduled.
    /// </summary>
    public void NotifyRunUpStarted(float estimatedTimeToRelease)
    {
        _ballHitByBatThisDelivery = false;
        if (trainingMode == TrainingMode.Off) return;
        _recordedBallPath.Clear();
        _awaitingPrediction = false;

        if (occlusionWindow == OcclusionWindow.PreReleaseMinus80ms && estimatedTimeToRelease > 0.1f)
        {
            if (_occlusionCoroutine != null) StopCoroutine(_occlusionCoroutine);
            _occlusionCoroutine = StartCoroutine(SchedulePreReleaseOcclusion(Mathf.Max(0.05f, estimatedTimeToRelease - 0.08f)));
        }
    }

    /// <summary>
    /// Called by BallSpawner when the ball is released from the bowler's hand.
    /// </summary>
    public void NotifyBallReleased(GameObject ballObj, BallSpawner.DeliveryLength length, BallSpawner.DeliveryLine line)
    {
        _activeBall = ballObj;
        _currentActualLength = length;
        _currentActualLine = line;
        _trialGradedThisBall = false;
        _ballHitByBatThisDelivery = false;
        _occlusionStartTime = Time.unscaledTime;

        if (trainingMode == TrainingMode.Off) return;

        if (occlusionWindow != OcclusionWindow.PreReleaseMinus80ms && occlusionWindow != OcclusionWindow.None)
        {
            if (_occlusionCoroutine != null) StopCoroutine(_occlusionCoroutine);
            _occlusionCoroutine = StartCoroutine(SchedulePostReleaseOcclusion());
        }
        else if (occlusionWindow == OcclusionWindow.PreReleaseMinus80ms)
        {
            _awaitingPrediction = trainingMode == TrainingMode.PerceptionOnly;
        }
    }

    public void SubmitPrediction(string predictedLength, string predictedLine)
    {
        if (!_awaitingPrediction && trainingMode != TrainingMode.PerceptionOnly) return;

        _awaitingPrediction = false;
        SetOcclusionActive(false);

        lastDecisionTimeMs = Mathf.Max(50f, (Time.unscaledTime - _occlusionStartTime) * 1000f);

        string actualLenBucket = BucketLength(_currentActualLength);
        string actualLineStr = _currentActualLine.ToString();

        bool lenMatch = string.Equals(predictedLength, actualLenBucket, StringComparison.OrdinalIgnoreCase);
        bool lineMatch = string.Equals(predictedLine, actualLineStr, StringComparison.OrdinalIgnoreCase);
        bool bothCorrect = lenMatch && lineMatch;

        totalTrials++;
        if (bothCorrect) correctTrials++;

        var record = new TrialRecord
        {
            trialNumber = totalTrials,
            phase = currentPhase,
            occlusion = occlusionWindow,
            actualLength = actualLenBucket,
            actualLine = actualLineStr,
            predictedLength = predictedLength,
            predictedLine = predictedLine,
            lengthCorrect = lenMatch,
            lineCorrect = lineMatch,
            decisionTimeMs = lastDecisionTimeMs,
            pointLightMode = pointLightDisplayMode,
            timeScale = aboveRealTimeScale,
            pressureMode = simulatedPressureMode
        };
        _trialHistory.Add(record);

        lastFeedbackText = bothCorrect
            ? $"CORRECT! {actualLenBucket} {actualLineStr} ({lastDecisionTimeMs:F0}ms)"
            : $"MISSED! Actual: {actualLenBucket} {actualLineStr} ({lastDecisionTimeMs:F0}ms)";

        OnTrainingStateChanged?.Invoke();

        // Trigger un-occluded feedback replay (critical training step in PDF)
        if (_recordedBallPath.Count > 2)
        {
            if (_replayCoroutine != null) StopCoroutine(_replayCoroutine);
            _replayCoroutine = StartCoroutine(PlayUnoccludedReplayRoutine());
        }

        AdvanceStudyProtocolIfActive();
    }

    /// <summary>
    /// Automatically grades Perception-Action trials (VR bat swing under temporal occlusion)
    /// and plays an un-occluded trajectory replay.
    /// </summary>
    public void NotifyPerceptionActionOutcome(bool batConnected, float timingOffsetMs, string shotLabel)
    {
        if (trainingMode != TrainingMode.PerceptionAction || _trialGradedThisBall) return;
        _trialGradedThisBall = true;
        SetOcclusionActive(false);

        lastDecisionTimeMs = Mathf.Max(40f, (Time.unscaledTime - _occlusionStartTime) * 1000f);
        string actualLenBucket = BucketLength(_currentActualLength);
        string actualLineStr = _currentActualLine.ToString();

        bool goodTiming = batConnected && Mathf.Abs(timingOffsetMs) <= 180f;
        totalTrials++;
        if (goodTiming) correctTrials++;

        _trialHistory.Add(new TrialRecord
        {
            trialNumber = totalTrials,
            phase = currentPhase,
            occlusion = occlusionWindow,
            actualLength = actualLenBucket,
            actualLine = actualLineStr,
            predictedLength = goodTiming ? actualLenBucket : "MISS",
            predictedLine = shotLabel,
            lengthCorrect = goodTiming,
            lineCorrect = batConnected,
            decisionTimeMs = lastDecisionTimeMs,
            pointLightMode = pointLightDisplayMode,
            timeScale = aboveRealTimeScale,
            pressureMode = simulatedPressureMode
        });

        lastFeedbackText = batConnected
            ? $"HIT! {shotLabel} (Timing {timingOffsetMs:+0;-0;0}ms)"
            : $"MISSED! {actualLenBucket} {actualLineStr}";

        OnTrainingStateChanged?.Invoke();

        if (_recordedBallPath.Count > 2)
        {
            if (_replayCoroutine != null) StopCoroutine(_replayCoroutine);
            _replayCoroutine = StartCoroutine(PlayUnoccludedReplayRoutine());
        }

        AdvanceStudyProtocolIfActive();
    }

    public void ToggleStudyProtocol()
    {
        autoStudyProtocolActive = !autoStudyProtocolActive;
        if (autoStudyProtocolActive)
        {
            _phaseTrialCounter = 0;
            ApplyStudyPhase(StudyPhase.PreTest);
        }
        else
        {
            lastFeedbackText = "STUDY PROTOCOL PAUSED";
            OnTrainingStateChanged?.Invoke();
        }
    }

    private void AdvanceStudyProtocolIfActive()
    {
        if (!autoStudyProtocolActive) return;

        _phaseTrialCounter++;
        int targetCount = currentPhase switch
        {
            StudyPhase.PreTest => preTestTrialsCount,
            StudyPhase.Training => trainingTrialsCount,
            StudyPhase.PostTest => postTestTrialsCount,
            StudyPhase.TransferTest => transferTrialsCount,
            _ => 4
        };

        if (_phaseTrialCounter < targetCount) return;

        _phaseTrialCounter = 0;
        switch (currentPhase)
        {
            case StudyPhase.PreTest:
                ApplyStudyPhase(StudyPhase.Training);
                break;
            case StudyPhase.Training:
                ApplyStudyPhase(StudyPhase.PostTest);
                break;
            case StudyPhase.PostTest:
                ApplyStudyPhase(StudyPhase.TransferTest);
                break;
            case StudyPhase.TransferTest:
                autoStudyProtocolActive = false;
                ExportSessionCsv();
                lastFeedbackText = $"PROTOCOL COMPLETE! ACC: {AccuracyPercent:F0}% (CSV SAVED)";
                OnTrainingStateChanged?.Invoke();
                break;
        }
    }

    private void ApplyStudyPhase(StudyPhase phase)
    {
        currentPhase = phase;
        var bowler = FindAnyObjectByType<BowlerController>();

        switch (phase)
        {
            case StudyPhase.PreTest:
                trainingMode = TrainingMode.PerceptionOnly;
                occlusionWindow = OcclusionWindow.AtRelease0ms;
                if (bowler != null) bowler.SetBowlerStyle(BowlerController.BowlerStyle.RightArmFast);
                break;
            case StudyPhase.Training:
                trainingMode = TrainingMode.PerceptionAction;
                occlusionWindow = OcclusionWindow.PostRelease80ms;
                if (bowler != null) bowler.SetBowlerStyle(BowlerController.BowlerStyle.RightArmFast);
                break;
            case StudyPhase.PostTest:
                trainingMode = TrainingMode.PerceptionOnly;
                occlusionWindow = OcclusionWindow.AtRelease0ms;
                if (bowler != null) bowler.SetBowlerStyle(BowlerController.BowlerStyle.RightArmFast);
                break;
            case StudyPhase.TransferTest:
                trainingMode = TrainingMode.PerceptionAction;
                occlusionWindow = OcclusionWindow.AtRelease0ms;
                if (bowler != null) bowler.SetBowlerStyle(BowlerController.BowlerStyle.LeftArmSpin);
                break;
        }

        lastFeedbackText = $"PHASE: {phase} ({trainingMode}, {occlusionWindow})";
        OnTrainingStateChanged?.Invoke();
    }

    public string ExportSessionCsv()
    {
        string fileName = $"TemporalOcclusion_Session_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
        string path = Path.Combine(Application.persistentDataPath, fileName);

        var sb = new StringBuilder();
        sb.AppendLine("Trial,Phase,OcclusionWindow,ActualLength,ActualLine,PredictedLength,PredictedLine,LengthCorrect,LineCorrect,DecisionTimeMs,PointLight,TimeScale,PressureMode");
        foreach (var t in _trialHistory)
        {
            sb.AppendLine($"{t.trialNumber},{t.phase},{t.occlusion},{t.actualLength},{t.actualLine},{t.predictedLength},{t.predictedLine},{t.lengthCorrect},{t.lineCorrect},{t.decisionTimeMs:F1},{t.pointLightMode},{t.timeScale:F2},{t.pressureMode}");
        }

        File.WriteAllText(path, sb.ToString());
        lastFeedbackText = $"SAVED CSV ({_trialHistory.Count} trials)";
        OnTrainingStateChanged?.Invoke();
        Debug.Log($"<color=green>[TemporalOcclusion]</color> Exported session data to: {path}");
        return path;
    }

    private IEnumerator SchedulePreReleaseOcclusion(float waitSeconds)
    {
        yield return new WaitForSeconds(waitSeconds);
        TriggerOcclusion();
    }

    private IEnumerator SchedulePostReleaseOcclusion()
    {
        float delay = occlusionWindow switch
        {
            OcclusionWindow.AtRelease0ms => 0f,
            OcclusionWindow.PostRelease80ms => 0.08f,
            OcclusionWindow.PostRelease160ms => 0.16f,
            OcclusionWindow.PreBounce => 0.28f,
            _ => 0f
        };

        if (delay > 0f) yield return new WaitForSeconds(delay);
        TriggerOcclusion();
    }

    /// <summary>
    /// Guarantees Temporal Occlusion cancels immediately and never hides the cricket ball after bat contact.
    /// </summary>
    public void NotifyBatHit(GameObject ballObj)
    {
        _ballHitByBatThisDelivery = true;
        if (_occlusionCoroutine != null)
        {
            StopCoroutine(_occlusionCoroutine);
            _occlusionCoroutine = null;
        }

        SetOcclusionActive(false);

        if (ballObj != null)
        {
            ballObj.SetActive(true);
            Renderer r = ballObj.GetComponent<Renderer>();
            if (r != null) r.enabled = true;
        }
    }

    private void TriggerOcclusion()
    {
        if (_ballHitByBatThisDelivery) return;
        _occlusionStartTime = Time.unscaledTime;
        _awaitingPrediction = trainingMode == TrainingMode.PerceptionOnly;
        SetOcclusionActive(true);
        OnTrainingStateChanged?.Invoke();

        StartCoroutine(AutoClearBlackoutRoutine());
    }

    private IEnumerator AutoClearBlackoutRoutine()
    {
        yield return new WaitForSecondsRealtime(blackoutDurationSeconds);
        if (_isOccluded)
        {
            SetOcclusionActive(false);
        }
    }

    private void SetOcclusionActive(bool active)
    {
        if (active && _ballHitByBatThisDelivery) return;

        _isOccluded = active;

        if (fullScreenBlackout)
        {
            EnsureBlackoutVeil();
            if (_blackoutVeilObj != null) _blackoutVeilObj.SetActive(active);
        }
        else if (_activeBall != null)
        {
            Renderer r = _activeBall.GetComponent<Renderer>();
            if (r != null) r.enabled = !active;
            if (active)
            {
                TrailRenderer tr = _activeBall.GetComponent<TrailRenderer>();
                if (tr != null) tr.enabled = false;
            }
        }
    }

    private void EnsureBlackoutVeil()
    {
        if (_blackoutVeilObj != null) return;

        XROrigin origin = FindAnyObjectByType<XROrigin>();
        Camera cam = origin != null && origin.Camera != null ? origin.Camera : Camera.main;
        if (cam == null) return;

        _blackoutVeilObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _blackoutVeilObj.name = "TemporalOcclusion_BlackoutVeil";
        Destroy(_blackoutVeilObj.GetComponent<Collider>());
        _blackoutVeilObj.transform.SetParent(cam.transform, false);
        _blackoutVeilObj.transform.localPosition = new Vector3(0f, 0f, 0.25f);
        _blackoutVeilObj.transform.localScale = new Vector3(2.5f, 2.5f, 1f);

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        _blackoutVeilRenderer = _blackoutVeilObj.GetComponent<Renderer>();
        _blackoutVeilRenderer.sharedMaterial = new Material(unlit != null ? unlit : Shader.Find("Unlit/Color"))
        {
            color = Color.black
        };
        _blackoutVeilObj.SetActive(false);
    }

    private IEnumerator PlayUnoccludedReplayRoutine()
    {
        GameObject ghostBall = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ghostBall.name = "Occlusion_Feedback_ReplayBall";
        Destroy(ghostBall.GetComponent<Collider>());
        ghostBall.transform.localScale = Vector3.one * 0.082f;

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
        ghostBall.GetComponent<Renderer>().sharedMaterial = new Material(unlit != null ? unlit : Shader.Find("Standard"))
        {
            color = new Color(0.2f, 1f, 0.45f)
        };

        TrailRenderer tr = ghostBall.AddComponent<TrailRenderer>();
        tr.time = 1.2f;
        tr.startWidth = 0.05f;
        tr.endWidth = 0.01f;

        for (int i = 0; i < _recordedBallPath.Count; i++)
        {
            ghostBall.transform.position = _recordedBallPath[i];
            yield return new WaitForFixedUpdate();
        }

        yield return new WaitForSecondsRealtime(1.2f);
        Destroy(ghostBall);
    }

    private static string BucketLength(BallSpawner.DeliveryLength len)
    {
        return len switch
        {
            BallSpawner.DeliveryLength.Yorker => "Full",
            BallSpawner.DeliveryLength.Full => "Full",
            BallSpawner.DeliveryLength.Good => "Good",
            _ => "Short"
        };
    }

    private static AudioClip CreateHeartbeatClip()
    {
        const int sr = 44100;
        const float dur = 0.85f;
        int count = (int)(sr * dur);
        AudioClip clip = AudioClip.Create("PressureHeartbeat", count, 1, sr, false);
        float[] data = new float[count];
        for (int i = 0; i < count; i++)
        {
            float t = i / (float)sr;
            float beat1 = Mathf.Exp(-t * 25f) * Mathf.Sin(2f * Mathf.PI * 58f * t);
            float t2 = t - 0.22f;
            float beat2 = t2 > 0f ? Mathf.Exp(-t2 * 28f) * Mathf.Sin(2f * Mathf.PI * 52f * t2) * 0.7f : 0f;
            data[i] = (beat1 + beat2) * 0.55f;
        }
        clip.SetData(data, 0);
        return clip;
    }
}
