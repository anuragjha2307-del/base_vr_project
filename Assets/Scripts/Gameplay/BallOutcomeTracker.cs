using UnityEngine;

/// <summary>
/// Attached to each live cricket ball to detect shot distance, boundary crossings (4 / 6),
/// infield runs (1 / 2 / 3), dot balls, and wides.
/// </summary>
public class BallOutcomeTracker : MonoBehaviour
{
    private Vector3 _pitchCenter = new Vector3(0f, 0f, 10.06f);
    private float _boundaryRadius = 58.0f;
    private Vector3 _hitOrigin = new Vector3(0f, 0f, 1.22f);

    private bool _wasHitByBat = false;
    private bool _hasBouncedAfterHit = false;
    private bool _outcomeFinalized = false;
    private float _hitTimestamp = 0f;
    private float _spawnTimestamp = 0f;
    private float _exitSpeedKmh = 0f;
    private bool _crossedCrease = false;
    private float _xAtBattingCrease = 0f;
    private Rigidbody _rb;

    [Header("Delivery & Dismissal Flags")]
    public bool touchedPad = false;
    public bool isNoBall = false;
    public bool isFreeHit = false;
    public bool ballDead = false;

    public bool WasHitByBat => _wasHitByBat;
    public bool touchedBat => _wasHitByBat;
    public bool HasBouncedAfterHit => _hasBouncedAfterHit;
    public bool bouncedAfterBat => _hasBouncedAfterHit;
    public bool IsFinalized => _outcomeFinalized;

    public void MarkTouchedPad()
    {
        if (_outcomeFinalized) return;
        touchedPad = true;
    }

    public void ForceHandledByKeeper()
    {
        _outcomeFinalized = true;
        ballDead = true;
    }

    public void ResetDeliveryFlags()
    {
        ballDead = false;
    }

    public void Initialize(Vector3 pitchCenter, float boundaryRadius)
    {
        _pitchCenter = pitchCenter;
        _boundaryRadius = boundaryRadius;
        _spawnTimestamp = Time.time;
        _rb = GetComponent<Rigidbody>();
    }

    public void MarkHitByBat(Vector3 contactPoint, float exitSpeedMs)
    {
        if (_outcomeFinalized) return;

        if (!_wasHitByBat)
        {
            _wasHitByBat = true;
            _hasBouncedAfterHit = false;
            _hitOrigin = contactPoint;
            _hitTimestamp = Time.time;
            _exitSpeedKmh = exitSpeedMs * 3.6f;
        }
        else if (exitSpeedMs * 3.6f > _exitSpeedKmh)
        {
            _exitSpeedKmh = exitSpeedMs * 3.6f;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (_outcomeFinalized) return;

        if (_wasHitByBat)
        {
            // Any ground/pitch bounce after leaving the bat makes a boundary a FOUR instead of a SIX
            if (collision.gameObject.CompareTag("Pitch") ||
                collision.gameObject.name.Contains("Outfield") ||
                collision.gameObject.name.Contains("GrassRing") ||
                collision.gameObject.name.Contains("Pitch"))
            {
                _hasBouncedAfterHit = true;
            }
        }
    }

    private void Update()
    {
        if (_outcomeFinalized) return;

        Vector3 pos = transform.position;

        if (_wasHitByBat)
        {
            float distFromCenterXZ = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(_pitchCenter.x, _pitchCenter.z));
            float shotDistanceM = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(_hitOrigin.x, _hitOrigin.z));

            // 1. Check Boundary Cross (FOUR or SIX)
            if (distFromCenterXZ >= _boundaryRadius)
            {
                if (!_hasBouncedAfterHit)
                {
                    FinalizeOutcome(6, $"SIX! {shotDistanceM:F0}m ({_exitSpeedKmh:F0} km/h)", _exitSpeedKmh, shotDistanceM, true);
                }
                else
                {
                    FinalizeOutcome(4, $"FOUR! {shotDistanceM:F0}m ({_exitSpeedKmh:F0} km/h)", _exitSpeedKmh, shotDistanceM, true);
                }
                return;
            }

            // 2. Check ball settled inside field or timeout after hit
            float elapsedSinceHit = Time.time - _hitTimestamp;
            float currentSpeed = _rb != null ? _rb.linearVelocity.magnitude : 0f;

            if ((elapsedSinceHit > 1.2f && currentSpeed < 1.8f) || elapsedSinceHit > 5.0f)
            {
                int runs = 0;
                if (shotDistanceM >= 40f) runs = 3;
                else if (shotDistanceM >= 24f) runs = 2;
                else if (shotDistanceM >= 10f) runs = 1;

                string label = runs > 0
                    ? $"{runs} {(runs == 1 ? "RUN" : "RUNS")} ({shotDistanceM:F0}m)"
                    : $"DOT BALL ({shotDistanceM:F0}m)";

                FinalizeOutcome(runs, label, _exitSpeedKmh, shotDistanceM, true);
            }
        }
        else
        {
            // Record lateral position right at the batting stumps (Z = 1.22m) for accurate wide judgement
            if (!_crossedCrease && pos.z <= 1.22f)
            {
                _crossedCrease = true;
                _xAtBattingCrease = pos.x;
            }

            // Check if a missed delivery (past the keeper) reaches the boundary for 4 Byes / 4 Leg Byes
            float distMissedXZ = Vector2.Distance(new Vector2(pos.x, pos.z), new Vector2(_pitchCenter.x, _pitchCenter.z));
            if (distMissedXZ >= _boundaryRadius)
            {
                string byeLabel = touchedPad ? "4 LEG BYES!" : "4 BYES!";
                FinalizeOutcome(4, byeLabel, 0f, distMissedXZ, !isNoBall);
                return;
            }

            // Untouched delivery passing behind the keeper's deep fast-bowling stance (Z < -19.5m)
            if (pos.z < -19.5f)
            {
                float checkX = _crossedCrease ? _xAtBattingCrease : pos.x;
                bool isWide = Mathf.Abs(checkX) > 0.75f;
                if (isWide)
                {
                    FinalizeOutcome(1, "WIDE BALL (+1)", 0f, 0f, false);
                }
                else
                {
                    FinalizeOutcome(0, "DOT BALL (PLAYED & MISSED)", 0f, 0f, true);
                }
                return;
            }

            // Safety timeout for untouched balls that stopped short
            if (Time.time - _spawnTimestamp > 5.0f)
            {
                FinalizeOutcome(0, "DEAD BALL", 0f, 0f, true);
            }
        }
    }

    private void FinalizeOutcome(int runs, string banner, float exitKmh, float shotDistanceM, bool isLegal)
    {
        if (_outcomeFinalized) return;
        _outcomeFinalized = true;

        if (!_wasHitByBat && TemporalOcclusionManager.Instance != null)
        {
            TemporalOcclusionManager.Instance.NotifyPerceptionActionOutcome(false, 0f, "NO_HIT");
        }

        if (CricketGameManager.Instance != null)
        {
            int totalRuns = runs;
            bool legal = isLegal;
            string finalBanner = banner;
            if (isNoBall)
            {
                totalRuns += 1;
                legal = false;
                finalBanner = $"NO BALL (+1) & {banner} • FREE HIT!";
                if (MatchModeManager.Instance != null)
                {
                    MatchModeManager.Instance.NotifyNoBallTriggered();
                }
            }
            CricketGameManager.Instance.RegisterRuns(totalRuns, finalBanner, exitKmh, shotDistanceM, legal);
        }

        if (FieldingManager.Instance != null)
        {
            Vector3 shotDirXZ = _wasHitByBat
                ? new Vector3(transform.position.x - _hitOrigin.x, 0f, transform.position.z - _hitOrigin.z)
                : Vector3.zero;
            FieldingManager.Instance.RecordDeliveryResult(_wasHitByBat, shotDirXZ, runs);
        }

        // Destroy ball cleanly after a short visual linger
        Destroy(gameObject, 2.0f);
    }

    public void ForceDismissedByStumps()
    {
        _outcomeFinalized = true;
        Destroy(gameObject, 2.5f);
    }
}
