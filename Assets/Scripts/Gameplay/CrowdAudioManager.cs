using System.Collections;
using UnityEngine;

/// <summary>
/// Dynamic Match-Reactive 3D Stadium Crowd Audio & Visual Cheer Coordinator:
/// 1. Ambient Stadium Murmur (Continuous loop, Volume 0.25)
/// 2. Bowler Run-Up Clapping & tension drum build (OnBowlerRunUp)
/// 3. Near-Miss / Dot Ball collective "Oohh!" gasp (OnNearMiss)
/// 4. Boundary Roar: 4 Runs (Vol 0.85, 4s + airhorn) & 6 Runs (Vol 1.0, 6s + DJ horn + standing ovation)
/// 5. Wicket Celebration: Huge roar + chant (Vol 1.0, 5s) smoothly crossfading back to ambient murmur.
/// </summary>
public class CrowdAudioManager : MonoBehaviour
{
    public static CrowdAudioManager Instance { get; private set; }

    [Header("Volume Levels")]
    public float ambientMurmurVolume = 0.25f;
    public float runUpClapVolume = 0.45f;
    public float nearMissGaspVolume = 0.65f;
    public float fourRoarVolume = 0.85f;
    public float sixRoarVolume = 1.00f;
    public float wicketRoarVolume = 1.00f;

    private AudioSource _ambientSource;
    private AudioSource _reactionSource;
    private AudioSource _hornSource;

    private AudioClip _ambientClip;
    private AudioClip _runUpClapClip;
    private AudioClip _gaspClip;
    private AudioClip _fourCheerClip;
    private AudioClip _sixEruptionClip;
    private AudioClip _wicketRoarClip;
    private AudioClip _djAirhornClip;

    private Coroutine _fadeRoutine;
    private bool _commentaryDuckingActive;

    public void SetCommentaryDucking(bool duck)
    {
        _commentaryDuckingActive = duck;
        if (_ambientSource != null)
        {
            _ambientSource.volume = duck ? Mathf.Min(0.18f, ambientMurmurVolume * 0.65f) : ambientMurmurVolume;
        }
        if (_reactionSource != null && _reactionSource.isPlaying && duck)
        {
            _reactionSource.volume = Mathf.Min(_reactionSource.volume, 0.45f);
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;

        _ambientSource = CreateAudioSource("AmbientMurmur", true);
        _reactionSource = CreateAudioSource("ReactionLayer", false);
        _hornSource = CreateAudioSource("StadiumHorn", false);

        _ambientClip = CreateAmbientMurmurClip();
        _runUpClapClip = CreateRhythmicClapClip();
        _gaspClip = CreateCollectiveGaspClip();
        _fourCheerClip = CreateCrowdRoarClip("FourRoar", 4.2f, 0.85f);
        _sixEruptionClip = CreateCrowdRoarClip("SixEruption", 6.2f, 1.0f);
        _wicketRoarClip = CreateCrowdRoarClip("WicketCelebration", 5.2f, 1.0f);
        _djAirhornClip = CreateAirhornClip();
    }

    private void Start()
    {
        _ambientSource.clip = _ambientClip;
        _ambientSource.volume = ambientMurmurVolume;
        _ambientSource.Play();
    }

    public void OnBowlerRunUp()
    {
        if (_reactionSource == null || _runUpClapClip == null) return;
        if (_reactionSource.isPlaying && _reactionSource.volume > 0.7f) return; // Don't cut off a big cheer
        _reactionSource.clip = _runUpClapClip;
        _reactionSource.volume = runUpClapVolume;
        _reactionSource.Play();
    }

    public void OnNearMiss()
    {
        if (_reactionSource == null || _gaspClip == null) return;
        _reactionSource.PlayOneShot(_gaspClip, nearMissGaspVolume);
    }

    public void OnFour()
    {
        TriggerStadiumCrowdCheer(4.0f);
        PlayReactionWithCrossfade(_fourCheerClip, fourRoarVolume, 4.0f, true);
    }

    public void OnSix()
    {
        TriggerStadiumCrowdCheer(6.0f);
        PlayReactionWithCrossfade(_sixEruptionClip, sixRoarVolume, 6.0f, true);
    }

    public void OnWicket()
    {
        TriggerStadiumCrowdCheer(5.0f);
        PlayReactionWithCrossfade(_wicketRoarClip, wicketRoarVolume, 5.0f, false);
    }

    /// <summary>
    /// Plays an energetic welcoming stadium crowd cheer as the VR batsman walks out
    /// from the Pavilion tunnel across the boundary rope to the batting crease.
    /// </summary>
    public void PlayWalkOutCheer()
    {
        TriggerStadiumCrowdCheer(5.5f);
        PlayReactionWithCrossfade(_fourCheerClip, 0.90f, 5.0f, true);
    }

    private void PlayReactionWithCrossfade(AudioClip clip, float peakVolume, float holdDuration, bool playHorn)
    {
        if (_fadeRoutine != null) StopCoroutine(_fadeRoutine);
        _fadeRoutine = StartCoroutine(CrossfadeReactionRoutine(clip, peakVolume, holdDuration, playHorn));
    }

    private IEnumerator CrossfadeReactionRoutine(AudioClip clip, float peakVolume, float duration, bool playHorn)
    {
        if (_reactionSource != null && clip != null)
        {
            _reactionSource.Stop();
            _reactionSource.clip = clip;
            _reactionSource.volume = 0.05f;
            _reactionSource.Play();
        }

        if (playHorn && _hornSource != null && _djAirhornClip != null)
        {
            _hornSource.PlayOneShot(_djAirhornClip, peakVolume * 0.55f);
        }

        // Fast swell in (0.35s)
        float t = 0f;
        while (t < 0.35f)
        {
            t += Time.deltaTime;
            float u = t / 0.35f;
            if (_reactionSource != null) _reactionSource.volume = Mathf.Lerp(0.05f, peakVolume, u);
            if (_ambientSource != null) _ambientSource.volume = Mathf.Lerp(ambientMurmurVolume, ambientMurmurVolume * 0.5f, u);
            yield return null;
        }

        yield return new WaitForSeconds(Mathf.Max(0.5f, duration - 1.5f));

        // Smooth fade back to ambient stadium murmur
        float fadeOut = 1.15f;
        t = 0f;
        while (t < fadeOut)
        {
            t += Time.deltaTime;
            float u = t / fadeOut;
            if (_reactionSource != null) _reactionSource.volume = Mathf.Lerp(peakVolume, 0f, u);
            if (_ambientSource != null) _ambientSource.volume = Mathf.Lerp(ambientMurmurVolume * 0.5f, ambientMurmurVolume, u);
            yield return null;
        }

        if (_reactionSource != null) _reactionSource.Stop();
        if (_ambientSource != null) _ambientSource.volume = ambientMurmurVolume;
    }

    private void TriggerStadiumCrowdCheer(float durationSeconds)
    {
        StadiumCrowdSection[] sections = FindObjectsByType<StadiumCrowdSection>(FindObjectsSortMode.None);
        foreach (var sec in sections)
        {
            if (sec != null) sec.TriggerCheer(durationSeconds);
        }
    }

    private AudioSource CreateAudioSource(string name, bool loop)
    {
        GameObject child = new GameObject(name);
        child.transform.SetParent(transform, false);
        AudioSource src = child.AddComponent<AudioSource>();
        src.loop = loop;
        src.playOnAwake = false;
        src.spatialBlend = 0f; // Immersive 360-degree stadium surround
        return src;
    }

    // -------------------------------------------------------------------------
    // Procedural Realistic Stadium Crowd Audio Synthesis
    // -------------------------------------------------------------------------

    private static AudioClip CreateAmbientMurmurClip()
    {
        int sr = 44100;
        int len = sr * 6;
        float[] data = new float[len];
        float lp1 = 0f, lp2 = 0f;
        for (int i = 0; i < len; i++)
        {
            float n = Random.value * 2f - 1f;
            lp1 = Mathf.Lerp(lp1, n, 0.045f);
            lp2 = Mathf.Lerp(lp2, lp1, 0.08f);
            float swell = 0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * i / len);
            data[i] = Mathf.Clamp(lp2 * 2.2f * swell, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Stadium_AmbientMurmur", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateRhythmicClapClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 2.8f);
        float[] data = new float[len];
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float beatFreq = Mathf.Lerp(2.2f, 4.2f, t / 2.8f);
            float pulse = Mathf.Pow(Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * beatFreq * t)), 8f);
            float n = Random.value * 2f - 1f;
            lp = Mathf.Lerp(lp, n, 0.25f);
            float drum = Mathf.Sin(2f * Mathf.PI * 82f * t) * pulse * 0.40f;
            data[i] = Mathf.Clamp((lp * pulse * 0.75f + drum) * (0.6f + 0.4f * (t / 2.8f)), -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Stadium_RunUpClapping", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateCollectiveGaspClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 1.1f);
        float[] data = new float[len];
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float env = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 1.1f)) * Mathf.Exp(-t * 1.3f);
            float formant = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(360f, 210f, t / 1.1f) * t) * 0.35f;
            lp = Mathf.Lerp(lp, Random.value * 2f - 1f, 0.12f);
            data[i] = Mathf.Clamp((lp * 1.2f + formant) * env, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Stadium_OohGasp", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateCrowdRoarClip(string name, float duration, float intensity)
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * duration);
        float[] data = new float[len];
        float lp = 0f;
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            float attack = Mathf.Clamp01(t / 0.25f);
            float decay = Mathf.Exp(-Mathf.Max(0f, t - 0.6f) * (1.2f / duration));
            float n = Random.value * 2f - 1f;
            lp = Mathf.Lerp(lp, n, 0.16f);
            float chant = Mathf.Sin(2f * Mathf.PI * 310f * t) * 0.14f + Mathf.Sin(2f * Mathf.PI * 465f * t) * 0.08f;
            data[i] = Mathf.Clamp((lp * 1.45f + chant) * attack * decay * intensity, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create(name, len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateAirhornClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.95f);
        float[] data = new float[len];
        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sr;
            // Classic 2-blast cricket stadium horn
            bool blast = (t < 0.22f) || (t > 0.30f && t < 0.85f);
            float env = blast ? Mathf.Exp(-((t > 0.30f ? t - 0.30f : t) * 2.2f)) : 0f;
            float horn = Mathf.Sin(2f * Mathf.PI * 440f * t) * 0.45f +
                         Mathf.Sin(2f * Mathf.PI * 554f * t) * 0.35f +
                         Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.18f;
            data[i] = Mathf.Clamp(horn * env * 0.7f, -1f, 1f);
        }
        AudioClip clip = AudioClip.Create("Stadium_DJAirhorn", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }
}
