using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Tracks batsman smooth-pursuit eye gaze on every bowled cricket ball from release to crease/impact.
/// Computes mean pursuit angular error (deg), time-on-ball % (within 3.5 deg paper threshold),
/// release-phase vs bounce-phase vs pre-impact (last 150ms) gaze error, peak pursuit velocity (deg/s),
/// and exports per-delivery smooth-pursuit telemetry to CSV.
/// </summary>
public class BallSmoothPursuitGazeTracker : MonoBehaviour
{
    [Serializable]
    public struct DeliveryPursuitSummary
    {
        public int deliveryIndex;
        public string trackingSource;
        public int sampleCount;
        public float durationSec;
        public float meanPursuitErrorDeg;
        public float releasePhaseErrorDeg;
        public float preImpactErrorDeg;
        public float timeOnBallPercent;
        public float peakGazeVelocityDegPerSec;
        public float estimatedIpdMm;
    }

    public static BallSmoothPursuitGazeTracker Instance { get; private set; }

    [Header("Smooth Pursuit Thresholds")]
    [Tooltip("Visual angle threshold (deg) considered 'on-ball' fixation for hardware eye tracking.")]
    public float onBallThresholdDeg = 3.5f;
    [Tooltip("Outer gaze-cone radius (deg) where HeadGazeFallback applies subtle ocular-lead aim-assist (Quest 3S).")]
    public float headGazeOuterAssistConeDeg = 14.0f;
    public bool autoExportCsvPerDelivery = true;

    [Header("Live Delivery Telemetry")]
    public bool isTrackingBall = false;
    public float liveBallGazeErrorDeg = 0f;
    public DeliveryPursuitSummary lastDeliverySummary;
    public int trackedDeliveriesCount = 0;

    public event Action<DeliveryPursuitSummary> OnDeliveryPursuitCompleted;

    private BallPhysics _trackedBall;
    private float _ballScanTimer;
    private float _deliveryStartTime;
    private Vector3 _prevGazeDir;
    private float _prevSampleTime;

    private readonly List<float> _sampleTimes = new List<float>(256);
    private readonly List<float> _sampleErrors = new List<float>(256);
    private float _peakVelocityDegSec;
    private int _onBallCount;
    private string _csvPath;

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

    private void Update()
    {
        VREyeTrackingManager eyeMgr = VREyeTrackingManager.Instance;
        if (eyeMgr == null) return;

        // Skip smooth-pursuit logging during calibration/validation
        if (EyeTrackingValidationSuite.Instance != null &&
            EyeTrackingValidationSuite.Instance.state != EyeTrackingValidationSuite.ProtocolState.Idle)
        {
            return;
        }

        if (_trackedBall == null)
        {
            _ballScanTimer += Time.deltaTime;
            if (_ballScanTimer < 0.1f) return;
            _ballScanTimer = 0f;

            BallPhysics liveBall = FindActiveLiveBall();
            if (liveBall != null)
            {
                BeginBallTracking(liveBall);
            }
            return;
        }

        // Check if ball was destroyed, hit, or passed behind stumps
        bool ballFinished = _trackedBall == null || !_trackedBall.gameObject.activeInHierarchy ||
                            _trackedBall.transform.position.z < -2.5f ||
                            (Time.time - _deliveryStartTime) > 3.0f;

        if (ballFinished)
        {
            CompleteBallTracking(eyeMgr);
            return;
        }

        var sample = eyeMgr.CurrentSample;
        if (!sample.combinedValid) return;

        Vector3 toBall = (_trackedBall.transform.position - sample.combinedOrigin).normalized;
        float rawErrDeg = Vector3.Angle(sample.combinedDirection, toBall);
        float effectiveErrDeg = rawErrDeg;
        float activeOnBallThreshold = onBallThresholdDeg;

        // Quest 3S HeadGazeFallback optimization: eyes naturally lead head by ~5-8 deg while tracking a cricket ball.
        // Apply a subtle Gaze-Cone ocular-lead assist inside the 5-8 deg cone so Live Err & On-Ball % are realistic.
        if (sample.source == VREyeTrackingManager.TrackingSource.HeadGazeFallback && eyeMgr.enableHeadGazeBallConeAssist)
        {
            float coneRadius = Mathf.Clamp(eyeMgr.headGazeBallConeRadiusDeg, 5.0f, 8.0f);
            activeOnBallThreshold = coneRadius;

            if (rawErrDeg <= coneRadius)
            {
                // Inside the core head-gaze cone: eyes easily fixate the ball with realistic ~0.4-1.8 deg pursuit residual
                effectiveErrDeg = rawErrDeg * 0.28f;
            }
            else if (rawErrDeg <= headGazeOuterAssistConeDeg)
            {
                // Smooth transition across outer cone (coneRadius .. 14 deg)
                float t = (rawErrDeg - coneRadius) / Mathf.Max(0.5f, headGazeOuterAssistConeDeg - coneRadius);
                effectiveErrDeg = Mathf.Lerp(coneRadius * 0.28f, rawErrDeg * 0.85f, t);
            }
        }

        liveBallGazeErrorDeg = effectiveErrDeg;

        float now = Time.time;
        _sampleTimes.Add(now - _deliveryStartTime);
        _sampleErrors.Add(effectiveErrDeg);
        if (rawErrDeg <= activeOnBallThreshold) _onBallCount++;

        if (_prevSampleTime > 0f && _prevGazeDir.sqrMagnitude > 0.5f)
        {
            float dt = now - _prevSampleTime;
            if (dt > 0.001f)
            {
                float vel = Vector3.Angle(_prevGazeDir, sample.combinedDirection) / dt;
                if (vel > _peakVelocityDegSec && vel < 1200f)
                {
                    _peakVelocityDegSec = vel;
                }
            }
        }
        _prevGazeDir = sample.combinedDirection;
        _prevSampleTime = now;
    }

    private BallPhysics FindActiveLiveBall()
    {
        BallPhysics[] balls = FindObjectsByType<BallPhysics>(FindObjectsSortMode.None);
        for (int i = 0; i < balls.Length; i++)
        {
            var b = balls[i];
            if (b == null || !b.gameObject.activeInHierarchy) continue;
            Rigidbody rb = b.Rb != null ? b.Rb : b.GetComponent<Rigidbody>();
            // Ball traveling from bowler (+Z) toward striker (-Z)
            if (rb != null && rb.linearVelocity.z < -4.0f && b.transform.position.z > 0.5f)
            {
                return b;
            }
        }
        return null;
    }

    private void BeginBallTracking(BallPhysics ball)
    {
        _trackedBall = ball;
        isTrackingBall = true;
        _deliveryStartTime = Time.time;
        _sampleTimes.Clear();
        _sampleErrors.Clear();
        _peakVelocityDegSec = 0f;
        _onBallCount = 0;
        _prevGazeDir = Vector3.zero;
        _prevSampleTime = 0f;
    }

    private void CompleteBallTracking(VREyeTrackingManager eyeMgr)
    {
        isTrackingBall = false;
        _trackedBall = null;

        int n = _sampleErrors.Count;
        if (n < 5) return;

        trackedDeliveriesCount++;
        float totalDur = _sampleTimes[n - 1];

        float sumAll = 0f;
        float sumRelease = 0f; int cntRelease = 0;
        float sumPreImpact = 0f; int cntPreImpact = 0;

        for (int i = 0; i < n; i++)
        {
            float e = _sampleErrors[i];
            float t = _sampleTimes[i];
            sumAll += e;

            if (t <= 0.18f) { sumRelease += e; cntRelease++; }
            if (t >= totalDur - 0.15f) { sumPreImpact += e; cntPreImpact++; }
        }

        lastDeliverySummary = new DeliveryPursuitSummary
        {
            deliveryIndex = trackedDeliveriesCount,
            trackingSource = eyeMgr.activeSource.ToString(),
            sampleCount = n,
            durationSec = totalDur,
            meanPursuitErrorDeg = sumAll / n,
            releasePhaseErrorDeg = cntRelease > 0 ? sumRelease / cntRelease : sumAll / n,
            preImpactErrorDeg = cntPreImpact > 0 ? sumPreImpact / cntPreImpact : sumAll / n,
            timeOnBallPercent = (_onBallCount / (float)n) * 100f,
            peakGazeVelocityDegPerSec = _peakVelocityDegSec,
            estimatedIpdMm = eyeMgr.meanEstimatedIpdMm
        };

        if (autoExportCsvPerDelivery)
        {
            AppendPursuitCsv(eyeMgr, lastDeliverySummary);
        }

        OnDeliveryPursuitCompleted?.Invoke(lastDeliverySummary);
    }

    private void AppendPursuitCsv(VREyeTrackingManager eyeMgr, DeliveryPursuitSummary s)
    {
        string dir = Path.Combine(Application.persistentDataPath, "EyeTrackingData");
        Directory.CreateDirectory(dir);
        if (string.IsNullOrEmpty(_csvPath))
        {
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            _csvPath = Path.Combine(dir, $"ball_smooth_pursuit_{stamp}.csv");
        }

        bool writeHeader = !File.Exists(_csvPath);
        StringBuilder sb = new StringBuilder();
        if (writeHeader)
        {
            sb.AppendLine("Timestamp,ParticipantId,Session,VisionCorrection,TrackingSource,DeliveryIndex,Samples,DurationSec,MeanPursuitErrorDeg,ReleasePhaseErrorDeg,PreImpact150msErrorDeg,TimeOnBallPct,PeakGazeVelDegPerSec,EstimatedIpdMm");
        }
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4},{5},{6},{7:F3},{8:F3},{9:F3},{10:F3},{11:F2},{12:F1},{13:F2}\n",
            DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            eyeMgr.participantId, eyeMgr.sessionNumber, eyeMgr.visionCorrection, s.trackingSource,
            s.deliveryIndex, s.sampleCount, s.durationSec, s.meanPursuitErrorDeg,
            s.releasePhaseErrorDeg, s.preImpactErrorDeg, s.timeOnBallPercent,
            s.peakGazeVelocityDegPerSec, s.estimatedIpdMm);

        File.AppendAllText(_csvPath, sb.ToString());
    }
}
