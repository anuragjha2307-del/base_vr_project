using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// Implements the complete Schuetz & Fiehler (2022) VR Eye-Tracking Calibration & Spatial Validation Protocol:
/// - 5-Point Eye Calibration + Multi-Session Calibration Reliability CSV log
/// - 74-Target Head-Locked Validation (37 Far @ 6.0m +/-15 deg, 37 Near @ 0.5m +/-10 deg) + Quick 12-Target Mode
/// - Constant medium-gray (#808080) backdrop to stabilize pupil size
/// - 0.1 deg black dot on 0.5 deg white disc, 2.0s fixation (first 0.5s saccade skip) + 0.2s green flash + 1.0s ISI
/// - Holmqvist Data Quality Metrics: Spatial Accuracy (deg), Precision SD (deg), Inter-Sample RMS (deg),
///   Data Loss %, Repeated Samples %, and Outlier Filtering (>= 5.0 deg or > 90% repeated samples)
/// - FOV Eccentricity & Upper/Lower Hemifield Error Heatmap (Texture2D + PNG export) + Raw & Summary CSV export.
/// </summary>
public class EyeTrackingValidationSuite : MonoBehaviour
{
    public enum ProtocolState
    {
        Idle,
        Running5PointCalibration,
        RunningValidation
    }

    [Serializable]
    public struct ValidationTargetSpec
    {
        public int index;
        public string planeName; // "Far_6m" or "Near_0.5m"
        public float distanceMeters;
        public float azimuthDeg;
        public float elevationDeg;
        public float eccentricityDeg;
    }

    [Serializable]
    public struct TargetQualityResult
    {
        public ValidationTargetSpec target;
        public int totalSamples;
        public int validSamples;
        public int repeatedSamples;
        public float dataLossPercent;
        public float repeatedPercent;
        public float accuracyDeg;
        public float precisionSdDeg;
        public float precisionRmsDeg;
        public float meanIpdMm;
        public bool excludedAsOutlier;
        public string exclusionReason;
    }

    public static EyeTrackingValidationSuite Instance { get; private set; }

    [Header("Schuetz & Fiehler (2022) Protocol Parameters")]
    public float farPlaneDistanceMeters = 6.0f;
    public float nearPlaneDistanceMeters = 0.5f;
    public float fixationDurationSec = 2.0f;
    public float saccadeSkipDurationSec = 0.5f;
    public float greenConfirmDurationSec = 0.2f;
    public float interStimulusIntervalSec = 1.0f;
    public float outerDiscAngleDeg = 0.5f;
    public float innerDotAngleDeg = 0.1f;

    [Header("Holmqvist Outlier Thresholds")]
    public float maxAccuracyOutlierDeg = 5.0f;
    public float maxRepeatedSamplesPercent = 90.0f;

    [Header("Live Status")]
    public ProtocolState state = ProtocolState.Idle;
    public int completedTargets;
    public int totalTargets;
    public float overallAccuracyDeg;
    public float overallPrecisionSdDeg;
    public float overallPrecisionRmsDeg;
    public float centralAccuracyDeg;
    public float peripheralAccuracyDeg;
    public float upperFovAccuracyDeg;
    public float lowerFovAccuracyDeg;
    public float nearPlaneAccuracyDeg;
    public float farPlaneAccuracyDeg;
    public int outlierCount;
    public string lastExportDirectory = "";
    public string statusMessage = "EYE LAB: IDLE";

    public Texture2D HeatmapTexture { get; private set; }
    public event Action OnValidationStateChanged;

    private Coroutine _activeCoroutine;
    private GameObject _stimulusRigRoot;
    private GameObject _grayBackdropObj;
    private GameObject _targetRoot;
    private GameObject _outerDiscObj;
    private GameObject _innerDotObj;
    private Renderer _outerDiscRenderer;
    private Renderer _innerDotRenderer;

    private readonly List<TargetQualityResult> _results = new List<TargetQualityResult>();
    private readonly StringBuilder _rawCsvBuffer = new StringBuilder(65536);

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
        HeatmapTexture = new Texture2D(256, 256, TextureFormat.RGBA32, false);
        ClearHeatmapTexture();
    }

    private void OnDestroy()
    {
        StopProtocol();
        if (_stimulusRigRoot != null) Destroy(_stimulusRigRoot);
        if (HeatmapTexture != null) Destroy(HeatmapTexture);
        if (Instance == this) Instance = null;
    }

    public void Start5PointCalibration()
    {
        StopProtocol();
        _activeCoroutine = StartCoroutine(Run5PointCalibrationRoutine());
    }

    public void StartValidationProtocol(bool quick12TargetMode = false)
    {
        StopProtocol();
        _activeCoroutine = StartCoroutine(RunValidationRoutine(quick12TargetMode));
    }

    public void StopProtocol()
    {
        if (_activeCoroutine != null)
        {
            StopCoroutine(_activeCoroutine);
            _activeCoroutine = null;
        }
        HideStimulusRig();
        if (VREyeTrackingManager.Instance != null)
        {
            VREyeTrackingManager.Instance.SetSimulatedValidationTarget(null);
        }
        if (state != ProtocolState.Idle)
        {
            state = ProtocolState.Idle;
            statusMessage = "EYE LAB: STOPPED";
            OnValidationStateChanged?.Invoke();
        }
    }

    private IEnumerator Run5PointCalibrationRoutine()
    {
        VREyeTrackingManager eyeMgr = VREyeTrackingManager.Instance;
        if (eyeMgr == null || eyeMgr.GetVRCamera() == null)
        {
            statusMessage = "EYE LAB: NO VR CAMERA";
            yield break;
        }

        state = ProtocolState.Running5PointCalibration;
        completedTargets = 0;
        totalTargets = 5;
        statusMessage = "5-PT CALIBRATION: FIXATE ON BLACK DOT";
        OnValidationStateChanged?.Invoke();

        // Temporarily disable old calibration offset while measuring raw offset
        bool prevApply = eyeMgr.applyCalibrationOffset;
        eyeMgr.applyCalibrationOffset = false;

        EnsureStimulusRig(eyeMgr.GetVRCamera().transform);
        ShowStimulusRig(true);

        Vector2[] calPoints = new Vector2[]
        {
            new Vector2(0f, 0f),
            new Vector2(-10f, 10f),
            new Vector2(10f, 10f),
            new Vector2(10f, -10f),
            new Vector2(-10f, -10f)
        };

        List<Vector3> measuredLocalDirs = new List<Vector3>();
        List<Vector3> targetLocalDirs = new List<Vector3>();
        float preErrorSum = 0f;
        int preCount = 0;

        for (int i = 0; i < calPoints.Length; i++)
        {
            float az = calPoints[i].x;
            float el = calPoints[i].y;
            float dist = 3.0f;

            Vector3 localDir = AnglesToLocalDirection(az, el);
            PositionTarget(localDir, dist, false);
            eyeMgr.SetSimulatedValidationTarget(localDir);

            float elapsed = 0f;
            while (elapsed < 1.6f)
            {
                elapsed += Time.unscaledDeltaTime;
                if (elapsed >= saccadeSkipDurationSec)
                {
                    var s = eyeMgr.CurrentSample;
                    if (s.combinedValid)
                    {
                        measuredLocalDirs.Add(s.headLocalDirection.normalized);
                        targetLocalDirs.Add(localDir);
                        preErrorSum += Vector3.Angle(s.headLocalDirection, localDir);
                        preCount++;
                    }
                }
                yield return null;
            }

            SetTargetGreenConfirmation(true);
            yield return new WaitForSecondsRealtime(greenConfirmDurationSec);
            SetTargetGreenConfirmation(false);

            completedTargets = i + 1;
            statusMessage = $"5-PT CALIBRATION: {completedTargets}/5";
            OnValidationStateChanged?.Invoke();

            _targetRoot.SetActive(false);
            yield return new WaitForSecondsRealtime(0.45f);
        }

        // Compute average rotational correction from measured -> target
        Quaternion bestCorrection = Quaternion.identity;
        if (measuredLocalDirs.Count > 0)
        {
            Vector3 avgMeasured = Vector3.zero;
            Vector3 avgTarget = Vector3.zero;
            for (int i = 0; i < measuredLocalDirs.Count; i++)
            {
                avgMeasured += measuredLocalDirs[i];
                avgTarget += targetLocalDirs[i];
            }
            if (avgMeasured.sqrMagnitude > 0.0001f && avgTarget.sqrMagnitude > 0.0001f)
            {
                bestCorrection = Quaternion.FromToRotation(avgMeasured.normalized, avgTarget.normalized);
            }
        }

        float preErrorDeg = preCount > 0 ? preErrorSum / preCount : 0f;
        float postErrorSum = 0f;
        for (int i = 0; i < measuredLocalDirs.Count; i++)
        {
            Vector3 corrected = (bestCorrection * measuredLocalDirs[i]).normalized;
            postErrorSum += Vector3.Angle(corrected, targetLocalDirs[i]);
        }
        float postErrorDeg = measuredLocalDirs.Count > 0 ? postErrorSum / measuredLocalDirs.Count : 0f;

        eyeMgr.calibrationOffset = bestCorrection;
        eyeMgr.applyCalibrationOffset = true;
        if (!prevApply) eyeMgr.applyCalibrationOffset = true;

        LogCalibrationReliabilityCsv(eyeMgr, preErrorDeg, postErrorDeg);

        HideStimulusRig();
        eyeMgr.SetSimulatedValidationTarget(null);
        state = ProtocolState.Idle;
        statusMessage = $"CALIBRATION DONE | Pre: {preErrorDeg:F2} deg -> Post: {postErrorDeg:F2} deg";
        OnValidationStateChanged?.Invoke();
        _activeCoroutine = null;
    }

    private IEnumerator RunValidationRoutine(bool quick12TargetMode)
    {
        VREyeTrackingManager eyeMgr = VREyeTrackingManager.Instance;
        if (eyeMgr == null || eyeMgr.GetVRCamera() == null)
        {
            statusMessage = "EYE LAB: NO VR CAMERA";
            yield break;
        }

        state = ProtocolState.RunningValidation;
        _results.Clear();
        _rawCsvBuffer.Clear();
        _rawCsvBuffer.AppendLine(
            "Timestamp,ParticipantId,Session,VisionCorrection,TrackingSource,TargetIndex,Plane,DistanceM," +
            "AzimuthDeg,ElevationDeg,EccentricityDeg,TargetDirX,TargetDirY,TargetDirZ," +
            "LeftOriginX,LeftOriginY,LeftOriginZ,LeftDirX,LeftDirY,LeftDirZ,LeftValid," +
            "RightOriginX,RightOriginY,RightOriginZ,RightDirX,RightDirY,RightDirZ,RightValid," +
            "CombinedOriginX,CombinedOriginY,CombinedOriginZ,CombinedDirX,CombinedDirY,CombinedDirZ,CombinedValid," +
            "AngularErrorDeg,EstimatedIpdMm,IsRepeated");

        List<ValidationTargetSpec> targets = quick12TargetMode ? BuildQuick12Targets() : Build74PaperTargets();
        totalTargets = targets.Count;
        completedTargets = 0;
        statusMessage = $"VALIDATION ({totalTargets} TARGETS): STARTING...";
        OnValidationStateChanged?.Invoke();

        EnsureStimulusRig(eyeMgr.GetVRCamera().transform);
        ShowStimulusRig(true);

        List<Vector3> localGazeWindow = new List<Vector3>(256);
        List<float> angularErrorsWindow = new List<float>(256);

        for (int t = 0; t < targets.Count; t++)
        {
            ValidationTargetSpec spec = targets[t];
            Vector3 targetLocalDir = AnglesToLocalDirection(spec.azimuthDeg, spec.elevationDeg);
            PositionTarget(targetLocalDir, spec.distanceMeters, false);
            eyeMgr.SetSimulatedValidationTarget(targetLocalDir);

            localGazeWindow.Clear();
            angularErrorsWindow.Clear();

            int totalSamples = 0;
            int validSamples = 0;
            int repeatedSamples = 0;
            float ipdSum = 0f;

            float elapsed = 0f;
            while (elapsed < fixationDurationSec)
            {
                elapsed += Time.unscaledDeltaTime;

                // Paper rule: skip first 0.5s after target onset for saccade latency
                if (elapsed >= saccadeSkipDurationSec)
                {
                    var s = eyeMgr.CurrentSample;
                    totalSamples++;
                    if (s.isRepeatedSample) repeatedSamples++;

                    float errDeg = s.combinedValid ? Vector3.Angle(s.headLocalDirection, targetLocalDir) : -1f;
                    if (s.combinedValid)
                    {
                        validSamples++;
                        localGazeWindow.Add(s.headLocalDirection.normalized);
                        angularErrorsWindow.Add(errDeg);
                        ipdSum += s.estimatedIpdMm;
                    }

                    AppendRawSampleRow(eyeMgr, spec, targetLocalDir, s, errDeg);
                }
                yield return null;
            }

            // 0.2s Green confirmation flash
            SetTargetGreenConfirmation(true);
            yield return new WaitForSecondsRealtime(greenConfirmDurationSec);
            SetTargetGreenConfirmation(false);

            // Compute Holmqvist quality metrics for this target
            TargetQualityResult res = ComputeTargetMetrics(
                spec, totalSamples, validSamples, repeatedSamples,
                localGazeWindow, angularErrorsWindow,
                validSamples > 0 ? ipdSum / validSamples : eyeMgr.meanEstimatedIpdMm);

            _results.Add(res);
            completedTargets = t + 1;
            RecomputeAggregateStats();
            RebuildFovHeatmapTexture();

            statusMessage = $"VALIDATION {completedTargets}/{totalTargets} ({spec.planeName}) | Acc: {overallAccuracyDeg:F2} deg | RMS: {overallPrecisionRmsDeg:F2} deg";
            OnValidationStateChanged?.Invoke();

            // 1.0s Inter-Stimulus Interval (ISI) on constant gray screen
            _targetRoot.SetActive(false);
            yield return new WaitForSecondsRealtime(interStimulusIntervalSec);
        }

        HideStimulusRig();
        eyeMgr.SetSimulatedValidationTarget(null);
        ExportValidationResultsToDisk(eyeMgr);

        state = ProtocolState.Idle;
        statusMessage = $"DONE ({totalTargets} pts) | Acc: {overallAccuracyDeg:F2} deg | SD: {overallPrecisionSdDeg:F2} | RMS: {overallPrecisionRmsDeg:F2}";
        OnValidationStateChanged?.Invoke();
        _activeCoroutine = null;
    }

    private List<ValidationTargetSpec> Build74PaperTargets()
    {
        // Exact 74 targets = 37 Far (6.0m, +/-15 deg) + 37 Near (0.5m, +/-10 deg)
        var list = new List<ValidationTargetSpec>(74);
        int idx = 1;
        AddConcentricPlaneTargets(list, ref idx, "Far_6m", farPlaneDistanceMeters, 15.0f);
        AddConcentricPlaneTargets(list, ref idx, "Near_0.5m", nearPlaneDistanceMeters, 10.0f);
        return list;
    }

    private void AddConcentricPlaneTargets(List<ValidationTargetSpec> list, ref int idx, string planeName, float distM, float maxEccDeg)
    {
        // 1 center + 6 inner ring + 12 mid ring + 18 outer ring = 37 targets per depth plane
        list.Add(new ValidationTargetSpec
        {
            index = idx++,
            planeName = planeName,
            distanceMeters = distM,
            azimuthDeg = 0f,
            elevationDeg = 0f,
            eccentricityDeg = 0f
        });

        float[] ringRadii = { maxEccDeg * (1f / 3f), maxEccDeg * (2f / 3f), maxEccDeg };
        int[] ringCounts = { 6, 12, 18 };

        for (int r = 0; r < ringRadii.Length; r++)
        {
            float rad = ringRadii[r];
            int count = ringCounts[r];
            for (int k = 0; k < count; k++)
            {
                float angleRad = (k / (float)count) * Mathf.PI * 2f;
                float az = Mathf.Cos(angleRad) * rad;
                float el = Mathf.Sin(angleRad) * rad;
                list.Add(new ValidationTargetSpec
                {
                    index = idx++,
                    planeName = planeName,
                    distanceMeters = distM,
                    azimuthDeg = az,
                    elevationDeg = el,
                    eccentricityDeg = rad
                });
            }
        }
    }

    private List<ValidationTargetSpec> BuildQuick12Targets()
    {
        // Fast 12-target subset (6 Far @ 6m + 6 Near @ 0.5m) for quick VR / Editor verification
        var list = new List<ValidationTargetSpec>(12);
        Vector2[] farPts = { new Vector2(0, 0), new Vector2(-15, 0), new Vector2(15, 0), new Vector2(0, 15), new Vector2(0, -15), new Vector2(10, 10) };
        Vector2[] nearPts = { new Vector2(0, 0), new Vector2(-10, 0), new Vector2(10, 0), new Vector2(0, 10), new Vector2(0, -10), new Vector2(-7, -7) };
        int idx = 1;
        foreach (var p in farPts)
        {
            list.Add(new ValidationTargetSpec { index = idx++, planeName = "Far_6m", distanceMeters = farPlaneDistanceMeters, azimuthDeg = p.x, elevationDeg = p.y, eccentricityDeg = p.magnitude });
        }
        foreach (var p in nearPts)
        {
            list.Add(new ValidationTargetSpec { index = idx++, planeName = "Near_0.5m", distanceMeters = nearPlaneDistanceMeters, azimuthDeg = p.x, elevationDeg = p.y, eccentricityDeg = p.magnitude });
        }
        return list;
    }

    private TargetQualityResult ComputeTargetMetrics(
        ValidationTargetSpec spec,
        int totalSamples,
        int validSamples,
        int repeatedSamples,
        List<Vector3> gazeDirs,
        List<float> angularErrors,
        float meanIpdMm)
    {
        TargetQualityResult res = new TargetQualityResult
        {
            target = spec,
            totalSamples = totalSamples,
            validSamples = validSamples,
            repeatedSamples = repeatedSamples,
            dataLossPercent = totalSamples > 0 ? ((totalSamples - validSamples) / (float)totalSamples) * 100f : 100f,
            repeatedPercent = totalSamples > 0 ? (repeatedSamples / (float)totalSamples) * 100f : 100f,
            meanIpdMm = meanIpdMm,
            exclusionReason = "None"
        };

        if (validSamples == 0)
        {
            res.accuracyDeg = 99f;
            res.excludedAsOutlier = true;
            res.exclusionReason = "NoValidSamples";
            return res;
        }

        // 1. Spatial Accuracy: mean angular error (degrees)
        float errSum = 0f;
        Vector3 meanDir = Vector3.zero;
        for (int i = 0; i < validSamples; i++)
        {
            errSum += angularErrors[i];
            meanDir += gazeDirs[i];
        }
        res.accuracyDeg = errSum / validSamples;
        meanDir = meanDir.sqrMagnitude > 1e-6f ? meanDir.normalized : Vector3.forward;

        // 2. Spatial Precision (SD): standard deviation around mean gaze vector
        float sqDevSum = 0f;
        for (int i = 0; i < validSamples; i++)
        {
            float d = Vector3.Angle(gazeDirs[i], meanDir);
            sqDevSum += d * d;
        }
        res.precisionSdDeg = Mathf.Sqrt(sqDevSum / validSamples);

        // 3. Spatial Precision (RMS): root-mean-square of inter-sample angular distances
        if (validSamples > 1)
        {
            float sqStepSum = 0f;
            for (int i = 1; i < validSamples; i++)
            {
                float step = Vector3.Angle(gazeDirs[i], gazeDirs[i - 1]);
                sqStepSum += step * step;
            }
            res.precisionRmsDeg = Mathf.Sqrt(sqStepSum / (validSamples - 1));
        }

        // 4. Schuetz & Fiehler Outlier Exclusion Criteria (>= 5 deg OR > 90% repeated samples)
        if (res.accuracyDeg >= maxAccuracyOutlierDeg)
        {
            res.excludedAsOutlier = true;
            res.exclusionReason = "Accuracy>=5deg";
        }
        else if (res.repeatedPercent > maxRepeatedSamplesPercent)
        {
            res.excludedAsOutlier = true;
            res.exclusionReason = "Repeated>90%";
        }

        return res;
    }

    private void RecomputeAggregateStats()
    {
        float accSum = 0f, sdSum = 0f, rmsSum = 0f;
        int validTargets = 0;
        outlierCount = 0;

        float centralSum = 0f; int centralCnt = 0;
        float periphSum = 0f; int periphCnt = 0;
        float upperSum = 0f; int upperCnt = 0;
        float lowerSum = 0f; int lowerCnt = 0;
        float nearSum = 0f; int nearCnt = 0;
        float farSum = 0f; int farCnt = 0;

        for (int i = 0; i < _results.Count; i++)
        {
            var r = _results[i];
            if (r.excludedAsOutlier)
            {
                outlierCount++;
                continue;
            }

            validTargets++;
            accSum += r.accuracyDeg;
            sdSum += r.precisionSdDeg;
            rmsSum += r.precisionRmsDeg;

            if (r.target.eccentricityDeg <= 5.5f) { centralSum += r.accuracyDeg; centralCnt++; }
            else { periphSum += r.accuracyDeg; periphCnt++; }

            if (r.target.elevationDeg > 0.5f) { upperSum += r.accuracyDeg; upperCnt++; }
            else if (r.target.elevationDeg < -0.5f) { lowerSum += r.accuracyDeg; lowerCnt++; }

            if (r.target.distanceMeters < 2f) { nearSum += r.accuracyDeg; nearCnt++; }
            else { farSum += r.accuracyDeg; farCnt++; }
        }

        overallAccuracyDeg = validTargets > 0 ? accSum / validTargets : 0f;
        overallPrecisionSdDeg = validTargets > 0 ? sdSum / validTargets : 0f;
        overallPrecisionRmsDeg = validTargets > 0 ? rmsSum / validTargets : 0f;

        centralAccuracyDeg = centralCnt > 0 ? centralSum / centralCnt : 0f;
        peripheralAccuracyDeg = periphCnt > 0 ? periphSum / periphCnt : 0f;
        upperFovAccuracyDeg = upperCnt > 0 ? upperSum / upperCnt : 0f;
        lowerFovAccuracyDeg = lowerCnt > 0 ? lowerSum / lowerCnt : 0f;
        nearPlaneAccuracyDeg = nearCnt > 0 ? nearSum / nearCnt : 0f;
        farPlaneAccuracyDeg = farCnt > 0 ? farSum / farCnt : 0f;
    }

    private void ClearHeatmapTexture()
    {
        if (HeatmapTexture == null) return;
        Color32 bg = new Color32(18, 26, 42, 255);
        Color32[] pixels = new Color32[256 * 256];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = bg;
        HeatmapTexture.SetPixels32(pixels);
        HeatmapTexture.Apply();
    }

    private void RebuildFovHeatmapTexture()
    {
        if (HeatmapTexture == null) return;
        ClearHeatmapTexture();

        int w = HeatmapTexture.width;
        int h = HeatmapTexture.height;
        Color32[] pixels = HeatmapTexture.GetPixels32();

        // Draw subtle crosshair & eccentricity rings (5, 10, 15 deg)
        Color32 gridCol = new Color32(55, 75, 105, 255);
        for (int x = 0; x < w; x++) pixels[(h / 2) * w + x] = gridCol;
        for (int y = 0; y < h; y++) pixels[y * w + (w / 2)] = gridCol;

        // Plot each tested target as a soft radial heatmap blob (Green <= 0.5 deg -> Yellow 2 deg -> Red >= 5 deg)
        for (int i = 0; i < _results.Count; i++)
        {
            var r = _results[i];
            float nx = (r.target.azimuthDeg / 18f) * 0.5f + 0.5f;
            float ny = (r.target.elevationDeg / 18f) * 0.5f + 0.5f;
            int cx = Mathf.Clamp(Mathf.RoundToInt(nx * (w - 1)), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.RoundToInt(ny * (h - 1)), 0, h - 1);

            float t = Mathf.Clamp01(r.accuracyDeg / maxAccuracyOutlierDeg);
            Color c = t < 0.5f
                ? Color.Lerp(new Color(0.15f, 0.9f, 0.35f), new Color(1f, 0.85f, 0.15f), t * 2f)
                : Color.Lerp(new Color(1f, 0.85f, 0.15f), new Color(0.95f, 0.2f, 0.2f), (t - 0.5f) * 2f);

            int radius = 10;
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int px = cx + dx;
                    int py = cy + dy;
                    if (px < 0 || px >= w || py < 0 || py >= h) continue;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > radius) continue;
                    float alpha = 1f - (dist / radius);
                    Color existing = pixels[py * w + px];
                    Color blended = Color.Lerp(existing, c, alpha * 0.85f);
                    pixels[py * w + px] = blended;
                }
            }
        }

        HeatmapTexture.SetPixels32(pixels);
        HeatmapTexture.Apply();
    }

    public void ExportValidationResultsToDisk(VREyeTrackingManager eyeMgr = null)
    {
        if (eyeMgr == null) eyeMgr = VREyeTrackingManager.Instance;
        string dir = Path.Combine(Application.persistentDataPath, "EyeTrackingData");
        Directory.CreateDirectory(dir);
        lastExportDirectory = dir;

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        // 1. Summary CSV
        string summaryPath = Path.Combine(dir, $"eye_validation_summary_{stamp}.csv");
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("ParticipantId,Session,VisionCorrection,TrackingSource,TargetIndex,Plane,DistanceM,AzimuthDeg,ElevationDeg,EccentricityDeg,TotalSamples,ValidSamples,DataLossPct,RepeatedPct,AccuracyDeg,PrecisionSdDeg,PrecisionRmsDeg,MeanIpdMm,ExcludedOutlier,ExclusionReason");
        foreach (var r in _results)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "{0},{1},{2},{3},{4},{5},{6:F2},{7:F2},{8:F2},{9:F2},{10},{11},{12:F2},{13:F2},{14:F4},{15:F4},{16:F4},{17:F2},{18},{19}\n",
                eyeMgr != null ? eyeMgr.participantId : "P01",
                eyeMgr != null ? eyeMgr.sessionNumber : 1,
                eyeMgr != null ? eyeMgr.visionCorrection.ToString() : "Uncorrected",
                eyeMgr != null ? eyeMgr.activeSource.ToString() : "Unknown",
                r.target.index, r.target.planeName, r.target.distanceMeters,
                r.target.azimuthDeg, r.target.elevationDeg, r.target.eccentricityDeg,
                r.totalSamples, r.validSamples, r.dataLossPercent, r.repeatedPercent,
                r.accuracyDeg, r.precisionSdDeg, r.precisionRmsDeg, r.meanIpdMm,
                r.excludedAsOutlier, r.exclusionReason);
        }
        File.WriteAllText(summaryPath, sb.ToString());

        // 2. Raw Gaze CSV
        if (_rawCsvBuffer.Length > 0)
        {
            string rawPath = Path.Combine(dir, $"eye_validation_raw_{stamp}.csv");
            File.WriteAllText(rawPath, _rawCsvBuffer.ToString());
        }

        // 3. FOV Error Heatmap PNG
        if (HeatmapTexture != null)
        {
            string pngPath = Path.Combine(dir, $"fov_error_heatmap_{stamp}.png");
            File.WriteAllBytes(pngPath, HeatmapTexture.EncodeToPNG());
        }

        Debug.Log($"<color=cyan>[EyeTrackingLab]</color> Exported validation CSVs & FOV Heatmap PNG to: {dir}");
    }

    private void LogCalibrationReliabilityCsv(VREyeTrackingManager eyeMgr, float preErrorDeg, float postErrorDeg)
    {
        string dir = Path.Combine(Application.persistentDataPath, "EyeTrackingData");
        Directory.CreateDirectory(dir);
        lastExportDirectory = dir;

        string path = Path.Combine(dir, "calibration_reliability.csv");
        bool writeHeader = !File.Exists(path);

        StringBuilder sb = new StringBuilder();
        if (writeHeader)
        {
            sb.AppendLine("Timestamp,ParticipantId,Session,VisionCorrection,TrackingSource,PreCalErrorDeg,PostCalErrorDeg,EstimatedIpdMm,ReliabilityStatus");
        }
        string reliability = postErrorDeg < 1.5f ? "High" : (postErrorDeg < 3.0f ? "Moderate" : "RecalibrateRecommended");
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "{0},{1},{2},{3},{4},{5:F4},{6:F4},{7:F2},{8}\n",
            DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            eyeMgr.participantId, eyeMgr.sessionNumber, eyeMgr.visionCorrection, eyeMgr.activeSource,
            preErrorDeg, postErrorDeg, eyeMgr.meanEstimatedIpdMm, reliability);

        File.AppendAllText(path, sb.ToString());
    }

    private void AppendRawSampleRow(
        VREyeTrackingManager eyeMgr,
        ValidationTargetSpec spec,
        Vector3 targetLocalDir,
        VREyeTrackingManager.EyeGazeSample s,
        float errDeg)
    {
        _rawCsvBuffer.AppendFormat(CultureInfo.InvariantCulture,
            "{0:F4},{1},{2},{3},{4},{5},{6},{7:F2},{8:F2},{9:F2},{10:F2},{11:F4},{12:F4},{13:F4}," +
            "{14:F4},{15:F4},{16:F4},{17:F4},{18:F4},{19:F4},{20}," +
            "{21:F4},{22:F4},{23:F4},{24:F4},{25:F4},{26:F4},{27}," +
            "{28:F4},{29:F4},{30:F4},{31:F4},{32:F4},{33:F4},{34},{35:F4},{36:F2},{37}\n",
            s.timestamp, eyeMgr.participantId, eyeMgr.sessionNumber, eyeMgr.visionCorrection, s.source,
            spec.index, spec.planeName, spec.distanceMeters, spec.azimuthDeg, spec.elevationDeg, spec.eccentricityDeg,
            targetLocalDir.x, targetLocalDir.y, targetLocalDir.z,
            s.leftOrigin.x, s.leftOrigin.y, s.leftOrigin.z, s.leftDirection.x, s.leftDirection.y, s.leftDirection.z, s.leftValid,
            s.rightOrigin.x, s.rightOrigin.y, s.rightOrigin.z, s.rightDirection.x, s.rightDirection.y, s.rightDirection.z, s.rightValid,
            s.combinedOrigin.x, s.combinedOrigin.y, s.combinedOrigin.z, s.combinedDirection.x, s.combinedDirection.y, s.combinedDirection.z, s.combinedValid,
            errDeg, s.estimatedIpdMm, s.isRepeatedSample);
    }

    private static Vector3 AnglesToLocalDirection(float azimuthDeg, float elevationDeg)
    {
        Quaternion rot = Quaternion.Euler(-elevationDeg, azimuthDeg, 0f);
        return (rot * Vector3.forward).normalized;
    }

    private void EnsureStimulusRig(Transform vrCamTransform)
    {
        if (_stimulusRigRoot != null)
        {
            _stimulusRigRoot.transform.SetParent(vrCamTransform, false);
            return;
        }

        Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");

        _stimulusRigRoot = new GameObject("EyeTracking_HeadLocked_StimulusRig");
        _stimulusRigRoot.transform.SetParent(vrCamTransform, false);
        _stimulusRigRoot.transform.localPosition = Vector3.zero;
        _stimulusRigRoot.transform.localRotation = Quaternion.identity;

        // Constant medium-gray (#808080) head-locked backdrop plane at 7.5m (keeps pupil size constant)
        _grayBackdropObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        _grayBackdropObj.name = "MediumGray_PupilControl_Backdrop";
        Destroy(_grayBackdropObj.GetComponent<Collider>());
        _grayBackdropObj.transform.SetParent(_stimulusRigRoot.transform, false);
        _grayBackdropObj.transform.localPosition = new Vector3(0f, 0f, 7.5f);
        _grayBackdropObj.transform.localScale = new Vector3(30f, 30f, 1f);
        Renderer bgRend = _grayBackdropObj.GetComponent<Renderer>();
        if (unlit != null) bgRend.material = new Material(unlit);
        bgRend.material.color = new Color(0.5f, 0.5f, 0.5f, 1f);
        bgRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        _targetRoot = new GameObject("FixationTarget");
        _targetRoot.transform.SetParent(_stimulusRigRoot.transform, false);

        // Outer white disc (0.5 deg visual angle)
        _outerDiscObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _outerDiscObj.name = "OuterDisc_0.5deg";
        Destroy(_outerDiscObj.GetComponent<Collider>());
        _outerDiscObj.transform.SetParent(_targetRoot.transform, false);
        _outerDiscRenderer = _outerDiscObj.GetComponent<Renderer>();
        if (unlit != null) _outerDiscRenderer.material = new Material(unlit);
        _outerDiscRenderer.material.color = Color.white;
        _outerDiscRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // Inner black fixation dot (0.1 deg visual angle)
        _innerDotObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        _innerDotObj.name = "InnerDot_0.1deg";
        Destroy(_innerDotObj.GetComponent<Collider>());
        _innerDotObj.transform.SetParent(_targetRoot.transform, false);
        _innerDotRenderer = _innerDotObj.GetComponent<Renderer>();
        if (unlit != null) _innerDotRenderer.material = new Material(unlit);
        _innerDotRenderer.material.color = Color.black;
        _innerDotRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        _stimulusRigRoot.SetActive(false);
    }

    private void PositionTarget(Vector3 localDir, float distanceMeters, bool isGreen)
    {
        _targetRoot.SetActive(true);
        _targetRoot.transform.localPosition = localDir * distanceMeters;
        _targetRoot.transform.localRotation = Quaternion.LookRotation(localDir, Vector3.up);

        // Exact angular diameter formula: diameter = 2 * distance * tan(angleDeg / 2)
        float outerDiam = 2f * distanceMeters * Mathf.Tan(outerDiscAngleDeg * 0.5f * Mathf.Deg2Rad);
        float innerDiam = 2f * distanceMeters * Mathf.Tan(innerDotAngleDeg * 0.5f * Mathf.Deg2Rad);

        _outerDiscObj.transform.localPosition = Vector3.zero;
        _outerDiscObj.transform.localScale = new Vector3(outerDiam, outerDiam, outerDiam * 0.15f);

        _innerDotObj.transform.localPosition = new Vector3(0f, 0f, -outerDiam * 0.12f);
        _innerDotObj.transform.localScale = new Vector3(innerDiam, innerDiam, innerDiam * 0.15f);

        SetTargetGreenConfirmation(isGreen);
    }

    private void SetTargetGreenConfirmation(bool green)
    {
        if (_outerDiscRenderer != null)
        {
            _outerDiscRenderer.material.color = green ? new Color(0.15f, 0.95f, 0.25f) : Color.white;
        }
    }

    private void ShowStimulusRig(bool show)
    {
        if (_stimulusRigRoot != null) _stimulusRigRoot.SetActive(show);
    }

    private void HideStimulusRig()
    {
        if (_stimulusRigRoot != null) _stimulusRigRoot.SetActive(false);
    }
}
