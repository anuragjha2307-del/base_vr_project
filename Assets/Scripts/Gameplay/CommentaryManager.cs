using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

/// <summary>
/// Centralized event-based live Hinglish / English cricket commentary engine.
/// Features randomized no-repeat line queues, custom AudioClip slots + optional Windows TTS voice
/// fallback, Jumbotron live commentary ticker events, smart crowd audio ducking, and strict
/// non-overlapping isSpeaking queue lock.
/// </summary>
public class CommentaryManager : MonoBehaviour
{
    public enum CommentaryLanguage
    {
        Hinglish,
        English,
        Off
    }

    public enum CommentaryEvent
    {
        Six,
        Four,
        Bowled,
        Yorker,
        LBW,
        Caught
    }

    public static CommentaryManager Instance { get; private set; }

    [Header("Commentary Mode")]
    public CommentaryLanguage language = CommentaryLanguage.Hinglish;
    [Tooltip("When no custom AudioClip is assigned, speaks lines aloud on Windows PCVR via async SAPI TTS (zero frame drop).")]
    public bool enableWindowsSpeechFallback = true;
    [Range(0.2f, 1.0f)]
    public float commentaryVolume = 0.95f;
    public float postLineCooldownSeconds = 0.35f;

    [Header("Optional Custom Voiceover AudioClips (Hinglish)")]
    public AudioClip[] sixHinglishClips;
    public AudioClip[] fourHinglishClips;
    public AudioClip[] bowledHinglishClips;
    public AudioClip[] yorkerHinglishClips;
    public AudioClip[] lbwHinglishClips;
    public AudioClip[] caughtHinglishClips;

    [Header("Optional Custom Voiceover AudioClips (English)")]
    public AudioClip[] sixEnglishClips;
    public AudioClip[] fourEnglishClips;
    public AudioClip[] bowledEnglishClips;
    public AudioClip[] yorkerEnglishClips;
    public AudioClip[] lbwEnglishClips;
    public AudioClip[] caughtEnglishClips;

    public bool IsSpeaking { get; private set; }
    public string CurrentCommentaryLine { get; private set; } = "";

    public event Action<CommentaryLanguage> OnLanguageChanged;
    public event Action<string> OnCommentaryLineSpoken;

    private AudioSource _voiceSource;
    private readonly Queue<CommentaryEvent> _pendingQueue = new Queue<CommentaryEvent>();
    private readonly Dictionary<CommentaryEvent, int> _lastLineIndex = new Dictionary<CommentaryEvent, int>();
    private Process _activeTtsProcess;
    private Coroutine _queueProcessor;

    private static readonly Dictionary<CommentaryEvent, string[]> HinglishPools = new Dictionary<CommentaryEvent, string[]>
    {
        {
            CommentaryEvent.Six, new[]
            {
                "Utha ke maar diya hai! Seedha boundary ke bahar, shandaar Chhakka!",
                "Kya timing thi! Ball gayi seedha darshakon ke beech, 6 runs!",
                "Lamba hit! Stadium ki chhat ko chhoota hua zabardast Six!"
            }
        },
        {
            CommentaryEvent.Four, new[]
            {
                "Gap dhoond nikala! Tez tarraar shot aur chaar runs!",
                "Behtareen drive, fielder ke paas koi mauka nahi, 4 runs!",
                "Kya karara shot! Ball goli ki tarah boundary par, 4 runs!"
            }
        },
        {
            CommentaryEvent.Bowled, new[]
            {
                "Clean bowled! Bails hawa mein ud gayi, zabardast delivery!",
                "Seedha stumps par! Batsman ke paas koi jawab nahi tha!",
                "Timber! Stumps bikhar gaye, shaandaar bowling!"
            }
        },
        {
            CommentaryEvent.Yorker, new[]
            {
                "Toe-crushing yorker! Bilkul jad mein dali hui ball!",
                "Kya sateek yorker thi, run lena namumkin!",
                "Pinpoint yorker! Seedha jooton ke neeche daali gayi gend!"
            }
        },
        {
            CommentaryEvent.LBW, new[]
            {
                "Zordaar appeal... aur umpire ki ungli khadi! Out, LBW!",
                "Pad par lagi ball, seedha stumps ke samne pakde gaye!",
                "Plumb in front! Umpire ne turant out diya, LBW!"
            }
        },
        {
            CommentaryEvent.Caught, new[]
            {
                "Hawa mein ball, fielder neeche... aur shandaar catch!",
                "Edge laga aur keeper ke gloves mein surakshit catch!",
                "Seedha haathon mein! Koi galti nahi ki aur wicket mila!"
            }
        }
    };

    private static readonly Dictionary<CommentaryEvent, string[]> EnglishPools = new Dictionary<CommentaryEvent, string[]>
    {
        {
            CommentaryEvent.Six, new[]
            {
                "Launched into the stands! Massive six!",
                "Clean as a whistle! That has gone all the way for six!",
                "Way up into the night sky and over the rope! Six runs!"
            }
        },
        {
            CommentaryEvent.Four, new[]
            {
                "Pierced the gap! Racing away to the boundary for four!",
                "Cracking shot through the covers, four runs!",
                "Timed to perfection! No chance for the fielder, four runs!"
            }
        },
        {
            CommentaryEvent.Bowled, new[]
            {
                "Clean bowled! Shattered the timber!",
                "Right through the defenses! What a delivery!",
                "Knocked him over! Stumps flying everywhere!"
            }
        },
        {
            CommentaryEvent.Yorker, new[]
            {
                "Pinpoint yorker right in the blockhole!",
                "Right at the base of the stumps, brilliant yorker!",
                "Unplayable toe-crusher right on the popping crease!"
            }
        },
        {
            CommentaryEvent.LBW, new[]
            {
                "Loud shout for LBW... and the finger goes up! Trapped right in front!",
                "Struck right on the pad in line with the stumps! Out, LBW!",
                "Stone dead! No doubt for the umpire, that is out LBW!"
            }
        },
        {
            CommentaryEvent.Caught, new[]
            {
                "In the air... taken! Safe hands in the field!",
                "Thin outside edge and safely into the gloves! Out!",
                "Straight down the throat of the fielder! Big wicket!"
            }
        }
    };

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

        _voiceSource = gameObject.AddComponent<AudioSource>();
        _voiceSource.spatialBlend = 0f; // Crisp broadcast commentary feed
        _voiceSource.playOnAwake = false;
        _voiceSource.volume = commentaryVolume;
    }

    private void OnDestroy()
    {
        KillActiveTtsProcess();
        if (CrowdAudioManager.Instance != null)
        {
            CrowdAudioManager.Instance.SetCommentaryDucking(false);
        }
        if (Instance == this) Instance = null;
    }

    public void CycleLanguage()
    {
        int next = ((int)language + 1) % Enum.GetValues(typeof(CommentaryLanguage)).Length;
        SetLanguage((CommentaryLanguage)next);
    }

    public void SetLanguage(CommentaryLanguage newLang)
    {
        language = newLang;
        if (language == CommentaryLanguage.Off)
        {
            _pendingQueue.Clear();
            KillActiveTtsProcess();
            if (_voiceSource != null && _voiceSource.isPlaying) _voiceSource.Stop();
            CurrentCommentaryLine = "";
        }
        OnLanguageChanged?.Invoke(language);
    }

    public string GetLanguageButtonLabel()
    {
        return $"COMMENTARY: {language.ToString().ToUpper()}";
    }

    public void OnSix() => EnqueueEvent(CommentaryEvent.Six);
    public void OnFour() => EnqueueEvent(CommentaryEvent.Four);
    public void OnBowled() => EnqueueEvent(CommentaryEvent.Bowled);
    public void OnYorker() => EnqueueEvent(CommentaryEvent.Yorker);
    public void OnLBW() => EnqueueEvent(CommentaryEvent.LBW);
    public void OnCaught() => EnqueueEvent(CommentaryEvent.Caught);

    public void PlayThirdUmpireOut()
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? "All three reds on Hawkeye! The Third Umpire confirms it is OUT!"
            : "Teeno laal batti! Third Umpire ka faisla: OUT!";
        SpeakCustomImmediateLine(line);
    }

    public void PlayThirdUmpireNotOut()
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? "Overturned by the Third Umpire! That is NOT OUT and the batsman survives!"
            : "Third Umpire ne faisla palat diya! Batsman surakshit, NOT OUT!";
        SpeakCustomImmediateLine(line);
    }

    public void PlayMatchVictory()
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? "Victory! What a sensational run chase!"
            : "Jeet gayi hai team! Shandaar chase aur zabardast jeet!";
        SpeakCustomImmediateLine(line);
    }

    public void PlayMatchDefeat()
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? "Match over! They fall just short of the target!"
            : "Match samapt! Target se thoda peeche reh gayi team!";
        SpeakCustomImmediateLine(line);
    }

    public void PlayEndOfOver(int overNum, int overRuns, string nextBowler)
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? $"End of over {overNum}, {overRuns} runs from it. {nextBowler} comes into the attack!"
            : $"Over {overNum} samapt, {overRuns} runs aaye! Ab aaye hain {nextBowler}!";
        SpeakCustomImmediateLine(line);
    }

    public void PlayFreeHit()
    {
        if (language == CommentaryLanguage.Off) return;
        string line = language == CommentaryLanguage.English
            ? "No ball! And the next delivery will be a Free Hit!"
            : "No ball! Agli gend hogi Free Hit!";
        SpeakCustomImmediateLine(line);
    }

    private void SpeakCustomImmediateLine(string line)
    {
        CurrentCommentaryLine = line;
        OnCommentaryLineSpoken?.Invoke(line);
        if (enableWindowsSpeechFallback) SpeakLineViaWindowsTts(line);
    }

    public void EnqueueEvent(CommentaryEvent evt)
    {
        if (language == CommentaryLanguage.Off) return;
        // Keep queue fresh (max 2 queued lines so commentary never lags behind live play)
        if (_pendingQueue.Count >= 2) _pendingQueue.Dequeue();
        _pendingQueue.Enqueue(evt);

        if (_queueProcessor == null)
        {
            _queueProcessor = StartCoroutine(ProcessCommentaryQueueRoutine());
        }
    }

    private IEnumerator ProcessCommentaryQueueRoutine()
    {
        while (_pendingQueue.Count > 0)
        {
            if (language == CommentaryLanguage.Off)
            {
                _pendingQueue.Clear();
                break;
            }

            CommentaryEvent evt = _pendingQueue.Dequeue();
            string line = PickNonRepeatingLine(evt, language);
            AudioClip clip = PickNonRepeatingClip(evt, language);

            IsSpeaking = true;
            CurrentCommentaryLine = line;
            OnCommentaryLineSpoken?.Invoke(line);

            // Smart Audio Ducking: lower ambient crowd while commentator speaks
            if (CrowdAudioManager.Instance != null)
            {
                CrowdAudioManager.Instance.SetCommentaryDucking(true);
            }

            if (clip != null && _voiceSource != null)
            {
                _voiceSource.volume = commentaryVolume;
                _voiceSource.PlayOneShot(clip, commentaryVolume);
                yield return new WaitForSecondsRealtime(Mathf.Max(0.8f, clip.length));
            }
            else
            {
                float estimatedDuration = Mathf.Clamp(line.Length * 0.055f, 2.2f, 4.4f);
                if (enableWindowsSpeechFallback)
                {
                    SpeakLineViaWindowsTts(line);
                }
                yield return new WaitForSecondsRealtime(estimatedDuration);
            }

            if (CrowdAudioManager.Instance != null)
            {
                CrowdAudioManager.Instance.SetCommentaryDucking(false);
            }

            IsSpeaking = false;
            yield return new WaitForSecondsRealtime(postLineCooldownSeconds);
        }

        _queueProcessor = null;
    }

    private string PickNonRepeatingLine(CommentaryEvent evt, CommentaryLanguage lang)
    {
        var dict = lang == CommentaryLanguage.English ? EnglishPools : HinglishPools;
        if (!dict.TryGetValue(evt, out string[] pool) || pool == null || pool.Length == 0)
        {
            return evt.ToString();
        }

        int lastIdx = _lastLineIndex.TryGetValue(evt, out int idx) ? idx : -1;
        int chosen = UnityEngine.Random.Range(0, pool.Length);
        if (pool.Length > 1 && chosen == lastIdx)
        {
            chosen = (chosen + 1) % pool.Length;
        }
        _lastLineIndex[evt] = chosen;
        return pool[chosen];
    }

    private AudioClip PickNonRepeatingClip(CommentaryEvent evt, CommentaryLanguage lang)
    {
        AudioClip[] clips = null;
        bool eng = lang == CommentaryLanguage.English;
        switch (evt)
        {
            case CommentaryEvent.Six: clips = eng ? sixEnglishClips : sixHinglishClips; break;
            case CommentaryEvent.Four: clips = eng ? fourEnglishClips : fourHinglishClips; break;
            case CommentaryEvent.Bowled: clips = eng ? bowledEnglishClips : bowledHinglishClips; break;
            case CommentaryEvent.Yorker: clips = eng ? yorkerEnglishClips : yorkerHinglishClips; break;
            case CommentaryEvent.LBW: clips = eng ? lbwEnglishClips : lbwHinglishClips; break;
            case CommentaryEvent.Caught: clips = eng ? caughtEnglishClips : caughtHinglishClips; break;
        }

        if (clips == null || clips.Length == 0) return null;
        return clips[UnityEngine.Random.Range(0, clips.Length)];
    }

    private void SpeakLineViaWindowsTts(string text)
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        try
        {
            KillActiveTtsProcess();
            string safeText = text.Replace("'", " ").Replace("\"", " ");
            string psCmd = $"Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; $s.Rate = 2; $s.Volume = 95; $s.Speak('{safeText}');";
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"{psCmd}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            _activeTtsProcess = Process.Start(psi);
        }
        catch
        {
            // Silently fall back to Jumbotron commentary ticker if OS TTS is unavailable
        }
#endif
    }

    private void KillActiveTtsProcess()
    {
        try
        {
            if (_activeTtsProcess != null && !_activeTtsProcess.HasExited)
            {
                _activeTtsProcess.Kill();
            }
            _activeTtsProcess?.Dispose();
            _activeTtsProcess = null;
        }
        catch { /* Ignore process cleanup errors */ }
    }
}
