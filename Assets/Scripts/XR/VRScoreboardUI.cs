using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Builds and updates the live 3D Stadium Jumbotron Scoreboard and
/// the interactive VR Crease Control Panel (clickable with VR controller rays).
/// </summary>
public class VRScoreboardUI : MonoBehaviour
{
    private Text _jumboScoreText;
    private Text _jumboDetailText;
    private Text _jumboOutcomeText;
    private Text _jumboCommentaryText;

    private Text _standStatusText;
    private Text _standPresetBtnText;
    private Text _fieldingPresetBtnText;
    private Text _dayNightBtnText;
    private Text _commentaryBtnText;
    private Text _difficultyBtnText;
    private Image _difficultyBtnImg;
    private Text _gameModeBtnText;
    private Text _drsReviewBtnText;
    private Image _drsReviewBtnImg;
    private Image _fastBowlerBtnImg;
    private Image _spinBowlerBtnImg;
    private GameObject _jumboDrsPanel;
    private Text _jumboDrsStepText;
    private Text _jumboDrsPitchBar;
    private Text _jumboDrsImpactBar;
    private Text _jumboDrsWicketsBar;
    private Text _jumboDrsVerdictText;
    private Text _jumboDrsUltraEdgeText;
    private GameObject _jumboFinalePanel;
    private Text _jumboFinaleTitleText;
    private Text _jumboFinaleScoreText;
    private Text _jumboFinaleStatsText;
    private Text _speedMeterValueText;
    private Text _speedMeterTierText;
    private Image _speedMeterBarFill;
    private Image[] _speedButtonImages;
    private Font _uiFont;

    private void Start()
    {
        _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_uiFont == null)
        {
            _uiFont = Font.CreateDynamicFontFromOSFont("Arial", 24);
        }

        BuildJumbotronCanvas();
        BuildVRCreaseControlStand();
        BuildVRSpeedMeterStand();
        ConfigureLongRangeVRRays();
        Invoke(nameof(ConfigureLongRangeVRRays), 1.0f);

        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.OnScoreChanged += RefreshUI;
        }
        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.OnAIDecisionGenerated += OnBowlerAIDecided;
        }
        if (FieldingManager.Instance != null)
        {
            FieldingManager.Instance.OnPresetChanged += OnFieldingPresetChanged;
        }
        if (StadiumBuilder.Instance != null)
        {
            StadiumBuilder.Instance.OnNightModeChanged += OnNightModeChanged;
        }
        if (CommentaryManager.Instance != null)
        {
            CommentaryManager.Instance.OnLanguageChanged += OnCommentaryLanguageChanged;
            CommentaryManager.Instance.OnCommentaryLineSpoken += OnCommentarySpoken;
        }
        if (ThirdUmpireDRSManager.Instance != null)
        {
            ThirdUmpireDRSManager.Instance.OnDRSStateChanged += RefreshUI;
            ThirdUmpireDRSManager.Instance.OnDRSJumbotronStepUpdated += OnDRSJumbotronStep;
        }
        if (MatchModeManager.Instance != null)
        {
            MatchModeManager.Instance.OnMatchStateChanged += RefreshUI;
        }
        RefreshUI();
    }

    private void OnDestroy()
    {
        if (CricketGameManager.Instance != null)
        {
            CricketGameManager.Instance.OnScoreChanged -= RefreshUI;
        }
        if (BowlerAIAgent.Instance != null)
        {
            BowlerAIAgent.Instance.OnAIDecisionGenerated -= OnBowlerAIDecided;
        }
        if (FieldingManager.Instance != null)
        {
            FieldingManager.Instance.OnPresetChanged -= OnFieldingPresetChanged;
        }
        if (StadiumBuilder.Instance != null)
        {
            StadiumBuilder.Instance.OnNightModeChanged -= OnNightModeChanged;
        }
        if (CommentaryManager.Instance != null)
        {
            CommentaryManager.Instance.OnLanguageChanged -= OnCommentaryLanguageChanged;
            CommentaryManager.Instance.OnCommentaryLineSpoken -= OnCommentarySpoken;
        }
        if (ThirdUmpireDRSManager.Instance != null)
        {
            ThirdUmpireDRSManager.Instance.OnDRSStateChanged -= RefreshUI;
            ThirdUmpireDRSManager.Instance.OnDRSJumbotronStepUpdated -= OnDRSJumbotronStep;
        }
        if (MatchModeManager.Instance != null)
        {
            MatchModeManager.Instance.OnMatchStateChanged -= RefreshUI;
        }
    }

    private void OnDRSJumbotronStep(string stepTitle, string pitch, string impact, string wickets, string verdict, float[] ultraEdgeBars)
    {
        if (_jumboDrsPanel == null) return;
        bool active = ThirdUmpireDRSManager.Instance != null && ThirdUmpireDRSManager.Instance.isDRSReviewActive;
        _jumboDrsPanel.SetActive(active);
        if (!active)
        {
            if (_jumboDrsStepText != null) _jumboDrsStepText.text = "";
            if (_jumboDrsPitchBar != null) _jumboDrsPitchBar.text = "";
            if (_jumboDrsImpactBar != null) _jumboDrsImpactBar.text = "";
            if (_jumboDrsWicketsBar != null) _jumboDrsWicketsBar.text = "";
            if (_jumboDrsVerdictText != null) _jumboDrsVerdictText.text = "";
            if (_jumboDrsUltraEdgeText != null) _jumboDrsUltraEdgeText.text = "";
            return;
        }

        if (_jumboDrsStepText != null) _jumboDrsStepText.text = stepTitle;

        if (_jumboDrsPitchBar != null)
        {
            _jumboDrsPitchBar.text = string.IsNullOrEmpty(pitch) ? "" : $"PITCHING: {pitch}";
            _jumboDrsPitchBar.color = pitch == "OUTSIDE LEG" ? new Color(1f, 0.25f, 0.25f) : new Color(0.25f, 0.95f, 0.35f);
        }
        if (_jumboDrsImpactBar != null)
        {
            _jumboDrsImpactBar.text = string.IsNullOrEmpty(impact) ? "" : $"IMPACT: {impact}";
            _jumboDrsImpactBar.color = impact == "UMPIRE'S CALL"
                ? new Color(1f, 0.72f, 0.15f)
                : (impact.Contains("OUTSIDE") && !impact.Contains("NO SHOT") ? new Color(1f, 0.25f, 0.25f) : new Color(0.25f, 0.95f, 0.35f));
        }
        if (_jumboDrsWicketsBar != null)
        {
            _jumboDrsWicketsBar.text = string.IsNullOrEmpty(wickets) ? "" : $"WICKETS: {wickets}";
            _jumboDrsWicketsBar.color = wickets == "HITTING"
                ? new Color(1f, 0.25f, 0.25f)
                : (wickets == "UMPIRE'S CALL" ? new Color(1f, 0.72f, 0.15f) : new Color(0.25f, 0.95f, 0.35f));
        }
        if (_jumboDrsVerdictText != null)
        {
            _jumboDrsVerdictText.text = verdict;
            _jumboDrsVerdictText.color = verdict.Contains("NOT OUT") ? new Color(0.25f, 0.95f, 0.35f) : new Color(1f, 0.22f, 0.22f);
        }
        if (_jumboDrsUltraEdgeText != null)
        {
            if (ultraEdgeBars != null && ultraEdgeBars.Length > 0)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder("ULTRAEDGE: ");
                for (int i = 0; i < ultraEdgeBars.Length; i++)
                {
                    sb.Append(ultraEdgeBars[i] > 0.5f ? "█" : (ultraEdgeBars[i] > 0.22f ? "▄" : "▁"));
                }
                _jumboDrsUltraEdgeText.text = sb.ToString();
            }
            else
            {
                _jumboDrsUltraEdgeText.text = "";
            }
        }
    }

    private void OnCommentaryLanguageChanged(CommentaryManager.CommentaryLanguage lang)
    {
        if (_commentaryBtnText != null && CommentaryManager.Instance != null)
        {
            _commentaryBtnText.text = CommentaryManager.Instance.GetLanguageButtonLabel();
        }
    }

    private void OnCommentarySpoken(string line)
    {
        if (_jumboCommentaryText != null)
        {
            _jumboCommentaryText.text = $"MIC: {line}";
        }
    }

    private void OnFieldingPresetChanged(FieldingManager.FieldingPreset preset)
    {
        RefreshUI();
    }

    private void OnNightModeChanged(bool isNight)
    {
        RefreshUI();
    }

    private void OnBowlerAIDecided(BowlerAIAgent.BowlerAIDecision decision, string json)
    {
        if (CricketGameManager.Instance != null && BowlerAIAgent.Instance != null && BowlerAIAgent.Instance.aiControlsSpeed)
        {
            CricketGameManager.Instance.selectedDeliverySpeedKmh = decision.speedKmh;
        }
        RefreshUI();
    }

    public void BuildAllEditModePreviewCanvases()
    {
        _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (_uiFont == null)
        {
            _uiFont = Font.CreateDynamicFontFromOSFont("Arial", 24);
        }

        BuildJumbotronCanvas();
        BuildVRCreaseControlStand();
        BuildVRSpeedMeterStand();
        RefreshUI();
    }

    private void BuildJumbotronCanvas()
    {
        GameObject jumboObj = GameObject.Find("Main_Scoreboard_Jumbotron");
        if (jumboObj == null) return;

        Transform existing = jumboObj.transform.Find("Jumbotron_LiveScore_Canvas");
        if (existing != null) DestroyImmediate(existing.gameObject);

        GameObject canvasObj = new GameObject("Jumbotron_LiveScore_Canvas");
        canvasObj.transform.SetParent(jumboObj.transform, false);
        canvasObj.transform.localPosition = new Vector3(0f, 0f, -0.65f);
        canvasObj.transform.localRotation = Quaternion.identity;

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvasObj.AddComponent<TrackedDeviceGraphicRaycaster>();

        RectTransform rt = canvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1000f, 475f);
        rt.localScale = new Vector3(0.02f, 0.02f, 0.02f); // 20m x 9.5m matching screen face

        // Dark stadium screen background
        GameObject bgObj = new GameObject("Background");
        bgObj.transform.SetParent(canvasObj.transform, false);
        Image bgImg = bgObj.AddComponent<Image>();
        bgImg.color = new Color(0.04f, 0.07f, 0.14f, 0.96f);
        RectTransform bgRt = bgObj.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        _jumboScoreText = CreateText(canvasObj.transform, "ScoreText", new Vector2(0f, 125f), new Vector2(920f, 150f), 94, FontStyle.Bold, Color.white);
        _jumboDetailText = CreateText(canvasObj.transform, "DetailText", new Vector2(0f, 10f), new Vector2(920f, 80f), 42, FontStyle.Normal, new Color(0.4f, 0.9f, 1f));
        _jumboOutcomeText = CreateText(canvasObj.transform, "OutcomeText", new Vector2(0f, -95f), new Vector2(920f, 95f), 54, FontStyle.Bold, new Color(1f, 0.85f, 0.2f));
        _jumboCommentaryText = CreateText(canvasObj.transform, "CommentaryTicker", new Vector2(0f, -185f), new Vector2(940f, 70f), 32, FontStyle.Italic, new Color(0.85f, 0.96f, 1f), "");

        // Third Umpire DRS Overlay Panel (hidden until DRS Review is triggered)
        _jumboDrsPanel = new GameObject("Jumbotron_DRS_Overlay");
        _jumboDrsPanel.transform.SetParent(canvasObj.transform, false);
        Image drsBg = _jumboDrsPanel.AddComponent<Image>();
        drsBg.color = new Color(0.03f, 0.06f, 0.14f, 1.0f);
        RectTransform drsRt = _jumboDrsPanel.GetComponent<RectTransform>();
        drsRt.anchorMin = Vector2.zero;
        drsRt.anchorMax = Vector2.one;
        drsRt.offsetMin = Vector2.zero;
        drsRt.offsetMax = Vector2.zero;

        CreateText(_jumboDrsPanel.transform, "DRSHeader", new Vector2(0f, 185f), new Vector2(920f, 60f), 44, FontStyle.Bold, new Color(1f, 0.82f, 0.18f), "THIRD UMPIRE • DRS BALL TRACKING");
        _jumboDrsStepText = CreateText(_jumboDrsPanel.transform, "DRSStep", new Vector2(0f, 120f), new Vector2(920f, 52f), 34, FontStyle.Bold, Color.white, "");
        _jumboDrsUltraEdgeText = CreateText(_jumboDrsPanel.transform, "UltraEdge", new Vector2(0f, 55f), new Vector2(920f, 56f), 38, FontStyle.Bold, new Color(0.35f, 0.95f, 1f), "");
        _jumboDrsPitchBar = CreateText(_jumboDrsPanel.transform, "PitchBar", new Vector2(0f, 20f), new Vector2(880f, 48f), 36, FontStyle.Bold, Color.white, "");
        _jumboDrsImpactBar = CreateText(_jumboDrsPanel.transform, "ImpactBar", new Vector2(0f, -35f), new Vector2(880f, 48f), 36, FontStyle.Bold, Color.white, "");
        _jumboDrsWicketsBar = CreateText(_jumboDrsPanel.transform, "WicketsBar", new Vector2(0f, -90f), new Vector2(880f, 48f), 36, FontStyle.Bold, Color.white, "");
        _jumboDrsVerdictText = CreateText(_jumboDrsPanel.transform, "DRSVerdict", new Vector2(0f, -165f), new Vector2(920f, 80f), 64, FontStyle.Bold, Color.red, "");
        _jumboDrsPanel.SetActive(false);

        // Match Mode Victory / Defeat Finale Overlay (hidden until chase ends)
        _jumboFinalePanel = new GameObject("Jumbotron_MatchFinale_Overlay");
        _jumboFinalePanel.transform.SetParent(canvasObj.transform, false);
        Image finBg = _jumboFinalePanel.AddComponent<Image>();
        finBg.color = new Color(0.03f, 0.06f, 0.14f, 1.0f);
        RectTransform finRt = _jumboFinalePanel.GetComponent<RectTransform>();
        finRt.anchorMin = Vector2.zero;
        finRt.anchorMax = Vector2.one;
        finRt.offsetMin = Vector2.zero;
        finRt.offsetMax = Vector2.zero;

        _jumboFinaleTitleText = CreateText(_jumboFinalePanel.transform, "FinaleTitle", new Vector2(0f, 155f), new Vector2(940f, 92f), 56, FontStyle.Bold, new Color(0.25f, 0.95f, 0.35f), "MATCH COMPLETE");
        _jumboFinaleScoreText = CreateText(_jumboFinalePanel.transform, "FinaleScore", new Vector2(0f, 65f), new Vector2(920f, 64f), 40, FontStyle.Bold, Color.white, "");
        _jumboFinaleStatsText = CreateText(_jumboFinalePanel.transform, "FinaleStats", new Vector2(0f, -10f), new Vector2(920f, 64f), 32, FontStyle.Normal, new Color(0.4f, 0.92f, 1f), "");

        CreateVRButton(_jumboFinalePanel.transform, "PlayAgainBtn", new Vector2(-190f, -140f), new Vector2(320f, 88f),
            new Color(0.133f, 0.773f, 0.369f), "PLAY AGAIN", () =>
            {
                if (MatchModeManager.Instance != null) MatchModeManager.Instance.RestartMatch();
            }, 30);

        CreateVRButton(_jumboFinalePanel.transform, "FinaleExportExitBtn", new Vector2(190f, -140f), new Vector2(340f, 88f),
            new Color(0.863f, 0.149f, 0.149f), "EXPORT CSV & EXIT", () =>
            {
                if (MatchTelemetryLogger.Instance != null) MatchTelemetryLogger.Instance.SaveAndExitApplication();
                else Application.Quit();
            }, 26);

        _jumboFinalePanel.SetActive(false);
    }

    private void BuildVRCreaseControlStand()
    {
        // Mount flush onto the upper-tier Stadium Jumbotron screen (detached from player rig / near-field stand)
        GameObject targetJumbotron = GameObject.Find("Jumbotron_LeftWing");
        if (targetJumbotron == null) targetJumbotron = GameObject.Find("Main_Scoreboard_Jumbotron");

        if (targetJumbotron != null)
        {
            Transform existing = targetJumbotron.transform.Find("VR_Control_Canvas");
            if (existing != null) DestroyImmediate(existing.gameObject);
        }
        else
        {
            GameObject stray = GameObject.Find("VR_Control_Canvas");
            if (stray != null) DestroyImmediate(stray);
        }

        GameObject canvasObj = new GameObject("VR_Control_Canvas");
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer == -1) uiLayer = 5;

        if (targetJumbotron != null)
        {
            canvasObj.transform.SetParent(targetJumbotron.transform, false);
            // Screen_Face is at local Z = -0.61 facing the crease; offset +0.05m toward crease (-0.66) to prevent Z-fighting
            canvasObj.transform.localPosition = new Vector3(0f, 0f, -0.66f);
            canvasObj.transform.localRotation = Quaternion.identity;
        }
        else
        {
            canvasObj.transform.position = new Vector3(-42f, 17.8f, 65.06f);
            canvasObj.transform.rotation = Quaternion.LookRotation(canvasObj.transform.position - new Vector3(0f, 1.7f, 1.22f));
        }

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvasObj.AddComponent<TrackedDeviceGraphicRaycaster>();
        canvas.worldCamera = Camera.main;
        canvasObj.AddComponent<TrackedDeviceGraphicRaycaster>();

        // Widescreen Jumbotron dimensions: 1100x520 * 0.0172 = 18.92m x 8.94m (~94% of 20m x 9.5m screen face)
        RectTransform rt = canvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(1100f, 520f);
        rt.localScale = new Vector3(0.0172f, 0.0172f, 0.0172f);

        GameObject bgObj = new GameObject("PanelBG");
        bgObj.transform.SetParent(canvasObj.transform, false);
        Image bg = bgObj.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.08f, 0.15f, 0.96f);
        RectTransform bgRt = bgObj.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        // Large, high-contrast header & live status readable from 65-75m away at the batting crease
        _commentaryBtnText = CreateVRButton(canvasObj.transform, "CommentaryBtn", new Vector2(-395f, 216f), new Vector2(240f, 54f), new Color(0.55f, 0.28f, 0.16f), "COMMENTARY: HINGLISH", () =>
        {
            if (CommentaryManager.Instance != null) CommentaryManager.Instance.CycleLanguage();
        }, 18);
        CreateText(canvasObj.transform, "Title", new Vector2(-10f, 218f), new Vector2(480f, 58f), 40, FontStyle.Bold, new Color(0.35f, 0.92f, 1f), "VR CRICKET CONTROLS");
        _drsReviewBtnText = CreateVRButton(canvasObj.transform, "DRSReviewBtn", new Vector2(215f, 216f), new Vector2(186f, 54f), new Color(0.24f, 0.28f, 0.36f), "REVIEW LBW [T] (2)", () =>
        {
            if (ThirdUmpireDRSManager.Instance != null) ThirdUmpireDRSManager.Instance.TriggerDRSReview();
        }, 17);
        _drsReviewBtnImg = _drsReviewBtnText.transform.parent.GetComponent<Image>();
        CreateVRButton(canvasObj.transform, "EyeLabBtn", new Vector2(416f, 216f), new Vector2(196f, 54f), new Color(0.18f, 0.48f, 0.68f), "EYE LAB [Y]", () =>
        {
            if (EyeTrackingLabUI.Instance != null) EyeTrackingLabUI.Instance.TogglePanel();
        }, 22);
        _standStatusText = CreateText(canvasObj.transform, "Status", new Vector2(0f, 158f), new Vector2(1040f, 52f), 34, FontStyle.Bold, Color.white);

        // Row 1: Fast Bowler | Spin Bowler | Bowl Next Ball
        Text fastLbl = CreateVRButton(canvasObj.transform, "FastBowlerBtn", new Vector2(-345f, 76f), new Vector2(320f, 82f), new Color(0.14f, 0.62f, 0.28f), "FAST BOWLER", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.SetSpinBowlerActive(false);
        }, 30);
        _fastBowlerBtnImg = fastLbl.transform.parent.GetComponent<Image>();

        Text spinLbl = CreateVRButton(canvasObj.transform, "SpinBowlerBtn", new Vector2(0f, 76f), new Vector2(320f, 82f), new Color(0.18f, 0.24f, 0.36f), "SPIN BOWLER [S]", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.SetSpinBowlerActive(true);
        }, 30);
        _spinBowlerBtnImg = spinLbl.transform.parent.GetComponent<Image>();

        CreateVRButton(canvasObj.transform, "BowlBtn", new Vector2(345f, 76f), new Vector2(320f, 82f), new Color(0.12f, 0.58f, 0.25f), "BOWL NEXT [SPACE]", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.BowlNextBall();
        }, 28);

        // Row 2: AI Tactical Readout + AI Toggle + Fielding Preset Switcher (POWERPLAY / BALANCED / DEATH)
        _standPresetBtnText = CreateVRButton(canvasObj.transform, "PresetBtn", new Vector2(-255f, -24f), new Vector2(500f, 82f), new Color(0.16f, 0.36f, 0.65f), "AI: Outswing • Fourth Stump", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.CycleDeliveryPreset();
        }, 26);

        CreateVRButton(canvasObj.transform, "AIToggleBtn", new Vector2(90f, -24f), new Vector2(160f, 82f), new Color(0.14f, 0.52f, 0.44f), "AI [A]", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.ToggleBowlerAI();
        }, 30);

        _fieldingPresetBtnText = CreateVRButton(canvasObj.transform, "FieldingPresetBtn", new Vector2(345f, -24f), new Vector2(320f, 82f), new Color(0.46f, 0.24f, 0.62f), "FIELDING: BALANCED", () =>
        {
            if (FieldingManager.Instance != null) FieldingManager.Instance.CycleFieldingPreset();
        }, 26);

        // Row 3: Hold Bat | Take Guard | Switch RH/LH | MODE: DAY/NIGHT | Reset Match
        CreateVRButton(canvasObj.transform, "EquipBatBtn", new Vector2(-416f, -124f), new Vector2(196f, 82f), new Color(0.65f, 0.42f, 0.12f), "HOLD BAT [G]", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.SummonOrEquipBat();
        }, 23);

        CreateVRButton(canvasObj.transform, "GuardBtn", new Vector2(-208f, -124f), new Vector2(196f, 82f), new Color(0.30f, 0.36f, 0.52f), "TAKE GUARD [R]", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.RecenterBatsman();
        }, 23);

        CreateVRButton(canvasObj.transform, "StanceBtn", new Vector2(0f, -124f), new Vector2(196f, 82f), new Color(0.28f, 0.28f, 0.36f), "SWITCH RH/LH", () =>
        {
            var rig = FindAnyObjectByType<VRCricketPlayerRig>();
            if (rig != null) rig.ToggleStance();
        }, 23);

        _dayNightBtnText = CreateVRButton(canvasObj.transform, "DayNightBtn", new Vector2(208f, -124f), new Vector2(196f, 82f), new Color(0.14f, 0.34f, 0.62f), "MODE: DAY", () =>
        {
            if (StadiumBuilder.Instance != null) StadiumBuilder.Instance.ToggleDayNightMode();
        }, 24);

        CreateVRButton(canvasObj.transform, "ResetBtn", new Vector2(416f, -124f), new Vector2(196f, 82f), new Color(0.60f, 0.16f, 0.16f), "RESET MATCH", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.ResetMatch();
        }, 23);

        CreateVRButton(canvasObj.transform, "ReplayLastBtn", new Vector2(416f, -210f), new Vector2(196f, 44f), new Color(0.32f, 0.24f, 0.58f), "REPLAY LAST [P]", () =>
        {
            if (MatchHighlightManager.Instance != null) MatchHighlightManager.Instance.ReplayLastHighlight();
        }, 17);

        _difficultyBtnText = CreateVRButton(canvasObj.transform, "DifficultyBtn", new Vector2(-416f, -210f), new Vector2(196f, 44f), new Color(0.133f, 0.773f, 0.369f), "DIFFICULTY: EASY", () =>
        {
            if (CricketGameManager.Instance != null) CricketGameManager.Instance.ToggleDifficulty();
        }, 16);
        _difficultyBtnImg = _difficultyBtnText.transform.parent.GetComponent<Image>();

        _gameModeBtnText = CreateVRButton(canvasObj.transform, "GameModeBtn", new Vector2(-208f, -210f), new Vector2(196f, 44f), new Color(0.961f, 0.620f, 0.043f), "MODE: FREESTYLE", () =>
        {
            if (MatchModeManager.Instance != null) MatchModeManager.Instance.CycleGameMode();
        }, 15);

        CreateText(canvasObj.transform, "SimHint", new Vector2(104f, -210f), new Vector2(400f, 44f), 17, FontStyle.Italic, new Color(0.82f, 0.88f, 0.95f), "[S] Fast/Spin • [G] Bat • [Space] Bowl • [T] DRS");

        SetLayerRecursively(canvasObj, uiLayer);
    }

    /// <summary>
    /// Extends all VR ray/laser interactors to >= 180m and enables UI layer interaction
    /// so the batsman can point and click buttons on the 70m-away Stadium Jumbotron from the crease.
    /// </summary>
    private void ConfigureLongRangeVRRays()
    {
        const float minJumbotronRayDistance = 180f;
        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer == -1) uiLayer = 5;
        int uiBit = 1 << uiLayer;

        XRRayInteractor[] rayInteractors = FindObjectsByType<XRRayInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var ray in rayInteractors)
        {
            ray.enableUIInteraction = true;
            if (ray.maxRaycastDistance < minJumbotronRayDistance)
                ray.maxRaycastDistance = minJumbotronRayDistance;
            ray.raycastMask |= uiBit;
        }

        NearFarInteractor[] nearFarInteractors = FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var nfi in nearFarInteractors)
        {
            nfi.enableUIInteraction = true;
        }

        CurveInteractionCaster[] curveCasters = FindObjectsByType<CurveInteractionCaster>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var caster in curveCasters)
        {
            if (caster.castDistance < minJumbotronRayDistance)
                caster.castDistance = minJumbotronRayDistance;
            caster.raycastMask |= uiBit;
        }

        XRInteractorLineVisual[] lineVisuals = FindObjectsByType<XRInteractorLineVisual>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var visual in lineVisuals)
        {
            if (visual.lineLength < minJumbotronRayDistance)
                visual.lineLength = minJumbotronRayDistance;
        }
    }

    private void SetLayerRecursively(GameObject obj, int layer)
    {
        if (obj == null) return;
        obj.layer = layer;
        foreach (Transform child in obj.transform)
        {
            SetLayerRecursively(child.gameObject, layer);
        }
    }

    private void BuildVRSpeedMeterStand()
    {
        GameObject existingStand = GameObject.Find("VR_Speed_Meter_Stand");
        if (existingStand != null) DestroyImmediate(existingStand);

        GameObject standObj = new GameObject("VR_Speed_Meter_Stand");
        standObj.transform.position = new Vector3(1.40f, 1.05f, 2.15f);
        standObj.transform.rotation = Quaternion.Euler(12f, 35f, 0f);

        GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pole.name = "SpeedStand_Pole";
        pole.transform.SetParent(standObj.transform, false);
        pole.transform.localPosition = new Vector3(0f, -0.55f, 0.05f);
        pole.transform.localScale = new Vector3(0.04f, 0.50f, 0.04f);
        Collider poleCol = pole.GetComponent<Collider>();
        if (poleCol != null)
        {
            if (Application.isPlaying) Destroy(poleCol);
            else DestroyImmediate(poleCol);
        }

        GameObject canvasObj = new GameObject("VR_SpeedMeter_Canvas");
        canvasObj.transform.SetParent(standObj.transform, false);

        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = Camera.main;
        canvasObj.AddComponent<TrackedDeviceGraphicRaycaster>();
        canvasObj.AddComponent<TrackedDeviceGraphicRaycaster>();

        RectTransform rt = canvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(560f, 560f);
        rt.localScale = new Vector3(0.0014f, 0.0014f, 0.0014f);

        GameObject bgObj = new GameObject("PanelBG");
        bgObj.transform.SetParent(canvasObj.transform, false);
        Image bg = bgObj.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.08f, 0.15f, 0.94f);
        RectTransform bgRt = bgObj.GetComponent<RectTransform>();
        bgRt.anchorMin = Vector2.zero;
        bgRt.anchorMax = Vector2.one;
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;

        CreateText(canvasObj.transform, "Header", new Vector2(0f, 236f), new Vector2(520f, 48f), 26, FontStyle.Bold, new Color(1f, 0.82f, 0.2f), "BOWLING SPEED METER");
        _speedMeterValueText = CreateText(canvasObj.transform, "SpeedReadout", new Vector2(0f, 174f), new Vector2(520f, 70f), 54, FontStyle.Bold, Color.white, "140 KM/H");
        _speedMeterTierText = CreateText(canvasObj.transform, "SpeedTier", new Vector2(0f, 124f), new Vector2(520f, 34f), 20, FontStyle.Bold, new Color(0.4f, 0.92f, 1f), "FAST BOWLING");

        // Speedometer gauge bar
        GameObject barBgObj = new GameObject("SpeedBarBG");
        barBgObj.transform.SetParent(canvasObj.transform, false);
        Image barBg = barBgObj.AddComponent<Image>();
        barBg.color = new Color(0.14f, 0.18f, 0.26f, 1f);
        RectTransform barBgRt = barBgObj.GetComponent<RectTransform>();
        barBgRt.anchoredPosition = new Vector2(0f, 90f);
        barBgRt.sizeDelta = new Vector2(460f, 18f);

        GameObject barFillObj = new GameObject("SpeedBarFill");
        barFillObj.transform.SetParent(barBgObj.transform, false);
        _speedMeterBarFill = barFillObj.AddComponent<Image>();
        _speedMeterBarFill.color = new Color(0.95f, 0.55f, 0.12f, 1f);
        RectTransform fillRt = barFillObj.GetComponent<RectTransform>();
        fillRt.anchorMin = new Vector2(0f, 0f);
        fillRt.anchorMax = new Vector2(0.85f, 1f);
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;

        // 8 Speed Selector Buttons (80, 90, 100, 110 / 120, 130, 140, 150)
        int[] speeds = CricketGameManager.SpeedOptionsKmh;
        _speedButtonImages = new Image[speeds.Length];

        for (int i = 0; i < speeds.Length; i++)
        {
            int speedValue = speeds[i];
            int row = i / 4;
            int col = i % 4;
            float x = -174f + col * 116f;
            float y = 12f - row * 92f;

            Text btnLabel = CreateVRButton(canvasObj.transform, $"SpeedBtn_{speedValue}", new Vector2(x, y), new Vector2(104f, 76f),
                new Color(0.16f, 0.22f, 0.34f), $"{speedValue}\nkm/h", () =>
                {
                    if (CricketGameManager.Instance != null)
                    {
                        CricketGameManager.Instance.SetDeliverySpeed(speedValue);
                    }
                });

            btnLabel.fontSize = 20;
            _speedButtonImages[i] = btnLabel.transform.parent.GetComponent<Image>();
        }

        // Telemetry Export CSV & Exit Buttons right alongside Speed Controls
        CreateVRButton(canvasObj.transform, "ExportCsvBtn", new Vector2(-120f, -172f), new Vector2(226f, 64f),
            new Color(0.14f, 0.52f, 0.62f), "EXPORT CSV", () =>
            {
                if (MatchTelemetryLogger.Instance != null) MatchTelemetryLogger.Instance.ExportCsvAndNotify();
            }, 22);

        CreateVRButton(canvasObj.transform, "ExitAppBtn", new Vector2(120f, -172f), new Vector2(226f, 64f),
            new Color(0.66f, 0.16f, 0.18f), "EXIT", () =>
            {
                if (MatchTelemetryLogger.Instance != null) MatchTelemetryLogger.Instance.SaveAndExitApplication();
                else Application.Quit();
            }, 24);

        CreateText(canvasObj.transform, "Hint", new Vector2(0f, -238f), new Vector2(520f, 40f), 17, FontStyle.Italic, new Color(0.8f, 0.85f, 0.9f), "VR: Point & Click Speed / Export / Exit | PC: [ or ] Speed");

        AdjustVRMenuDisplay adjust = standObj.AddComponent<AdjustVRMenuDisplay>();
        adjust.uiCanvasTransform = canvasObj.transform;
        adjust.backwardOffset = 1.5f;
        adjust.standMeshRenderer = pole.GetComponent<Renderer>();
    }

    private Text CreateText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color color, string initialText = "")
    {
        GameObject obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        Text txt = obj.AddComponent<Text>();
        txt.font = _uiFont;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.color = color;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.text = initialText;

        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return txt;
    }

    private Text CreateVRButton(Transform parent, string name, Vector2 pos, Vector2 size, Color btnColor, string label, UnityEngine.Events.UnityAction onClick, int fontSize = 20)
    {
        GameObject btnObj = new GameObject(name);
        btnObj.transform.SetParent(parent, false);

        Image img = btnObj.AddComponent<Image>();
        img.color = btnColor;

        Button btn = btnObj.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        RectTransform rt = btnObj.GetComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        return CreateText(btnObj.transform, "Label", Vector2.zero, size - new Vector2(12f, 8f), fontSize, FontStyle.Bold, Color.white, label);
    }

    public void RefreshUI()
    {
        var gm = CricketGameManager.Instance;
        if (gm == null) return;

        bool drsActive = ThirdUmpireDRSManager.Instance != null && ThirdUmpireDRSManager.Instance.isDRSReviewActive;
        if (_jumboDrsPanel != null && _jumboDrsPanel.activeSelf != drsActive)
        {
            _jumboDrsPanel.SetActive(drsActive);
        }

        var mm = MatchModeManager.Instance;
        bool matchMode = mm != null && mm.IsMatchMode;
        bool matchFinished = matchMode && mm.IsMatchFinished;

        if (_jumboFinalePanel != null && _jumboFinalePanel.activeSelf != matchFinished)
        {
            _jumboFinalePanel.SetActive(matchFinished);
        }

        if (matchMode)
        {
            int drsRem = ThirdUmpireDRSManager.Instance != null ? ThirdUmpireDRSManager.Instance.reviewsRemaining : 2;
            if (_jumboScoreText != null)
                _jumboScoreText.text = $"SCORE: {gm.runs} / {gm.wickets}  (Max {gm.maxWickets})";

            if (_jumboDetailText != null)
                _jumboDetailText.text = $"OVERS: {gm.OversFormatted}/{mm.MaxOvers}   |   TARGET: {mm.targetRuns}   |   CRR: {mm.CurrentRunRate:F2}   RRR: {mm.RequiredRunRate:F2}";

            if (_jumboOutcomeText != null)
            {
                if (mm.IsSimulatingInnings)
                    _jumboOutcomeText.text = mm.liveStatusNote;
                else if (mm.nextDeliveryIsFreeHit)
                    _jumboOutcomeText.text = $"FREE HIT!  •  NEED {mm.RunsNeeded} RUNS OFF {mm.BallsRemaining} BALLS";
                else
                    _jumboOutcomeText.text = $"NEED {mm.RunsNeeded} RUNS OFF {mm.BallsRemaining} BALLS  |  {mm.CurrentBowler.bowlerName} #{mm.CurrentBowler.jerseyNumber}  |  DRS: {drsRem}";
            }

            if (_standStatusText != null)
                _standStatusText.text = $"{gm.runs}/{gm.wickets} ({gm.OversFormatted}/{mm.MaxOvers}) • TARGET {mm.targetRuns} • NEED {mm.RunsNeeded} OFF {mm.BallsRemaining}";

            if (matchFinished)
            {
                if (_jumboFinaleTitleText != null)
                {
                    _jumboFinaleTitleText.text = mm.FinaleHeadline;
                    _jumboFinaleTitleText.color = mm.matchState == MatchModeManager.MatchPhaseState.Victory
                        ? new Color(0.25f, 0.95f, 0.35f)
                        : (mm.matchState == MatchModeManager.MatchPhaseState.Tied ? new Color(1f, 0.82f, 0.18f) : new Color(1f, 0.28f, 0.28f));
                }
                if (_jumboFinaleScoreText != null)
                    _jumboFinaleScoreText.text = $"FINAL: {gm.runs}/{gm.wickets} ({gm.OversFormatted}/{mm.MaxOvers} ov)  |  TARGET: {mm.targetRuns}";
                if (_jumboFinaleStatsText != null)
                    _jumboFinaleStatsText.text = $"TOP SHOT: {mm.topShotSpeedKmh:F0} KM/H   |   4s: {gm.fours}  •  6s: {gm.sixes}   |   SR: {mm.BattingStrikeRate:F1}";
            }
        }
        else
        {
            if (_jumboScoreText != null)
                _jumboScoreText.text = $"SCORE: {gm.runs} / {gm.wickets}";

            if (_jumboDetailText != null)
                _jumboDetailText.text = $"OVERS: {gm.OversFormatted}   |   4s: {gm.fours}   6s: {gm.sixes}   |   PACE: {gm.lastBallSpeedKmh:F0} KM/H";

            if (_jumboOutcomeText != null)
                _jumboOutcomeText.text = gm.lastOutcomeBanner;

            if (_standStatusText != null)
                _standStatusText.text = $"{gm.runs}/{gm.wickets} ({gm.OversFormatted} ov)  •  {gm.lastOutcomeBanner}";
        }

        if (_gameModeBtnText != null && mm != null)
        {
            _gameModeBtnText.text = $"MODE: {mm.ModeDisplayLabel}";
        }

        if (_standPresetBtnText != null)
        {
            var ai = BowlerAIAgent.Instance;
            if (ai != null && ai.aiEnabled && ai.lastDecision != null)
            {
                _standPresetBtnText.text = $"AI: {ai.lastDecision.deliveryType} • {ai.lastDecision.targetLine}";
            }
            else
            {
                _standPresetBtnText.text = $"PRESET: {gm.GetPresetLabel(gm.currentPreset)} [T]";
            }
        }

        bool isSpinActive = gm.bowlerController != null && gm.bowlerController.IsSpinBowler;
        if (_fastBowlerBtnImg != null)
        {
            _fastBowlerBtnImg.color = !isSpinActive
                ? new Color(0.92f, 0.52f, 0.12f)
                : new Color(0.18f, 0.24f, 0.36f);
        }
        if (_spinBowlerBtnImg != null)
        {
            _spinBowlerBtnImg.color = isSpinActive
                ? new Color(0.16f, 0.72f, 0.85f)
                : new Color(0.18f, 0.24f, 0.36f);
        }

        if (_fieldingPresetBtnText != null && FieldingManager.Instance != null)
        {
            _fieldingPresetBtnText.text = $"FIELDING: {FieldingManager.Instance.GetPresetDisplayName()}";
        }
        if (_dayNightBtnText != null && StadiumBuilder.Instance != null)
        {
            _dayNightBtnText.text = StadiumBuilder.Instance.isNightMode ? "MODE: NIGHT" : "MODE: DAY";
        }
        if (_difficultyBtnText != null)
        {
            bool easy = gm.IsEasyMode;
            _difficultyBtnText.text = easy ? "DIFFICULTY: EASY" : "DIFFICULTY: HARD";
            if (_difficultyBtnImg != null)
            {
                _difficultyBtnImg.color = easy
                    ? new Color(0.133f, 0.773f, 0.369f)
                    : new Color(0.937f, 0.267f, 0.267f);
            }
        }
        if (_drsReviewBtnText != null && ThirdUmpireDRSManager.Instance != null)
        {
            var drs = ThirdUmpireDRSManager.Instance;
            _drsReviewBtnText.text = drs.isDRSReviewActive
                ? "DRS IN PROGRESS..."
                : $"REVIEW LBW [T] ({drs.reviewsRemaining})";
            if (_drsReviewBtnImg != null)
            {
                _drsReviewBtnImg.color = drs.isReviewAvailable
                    ? new Color(0.92f, 0.62f, 0.12f)
                    : new Color(0.24f, 0.28f, 0.36f);
            }
        }

        RefreshSpeedMeterUI(gm);
    }

    private void RefreshSpeedMeterUI(CricketGameManager gm)
    {
        int selectedSpeed = Mathf.RoundToInt(gm.selectedDeliverySpeedKmh);
        float norm = Mathf.InverseLerp(70f, 155f, selectedSpeed);

        Color tierColor;
        string tierLabel;
        if (selectedSpeed <= 90)
        {
            tierColor = new Color(0.25f, 0.82f, 0.95f);
            tierLabel = "SPIN / SLOW PACE";
        }
        else if (selectedSpeed <= 120)
        {
            tierColor = new Color(0.30f, 0.88f, 0.42f);
            tierLabel = "MEDIUM PACE";
        }
        else if (selectedSpeed <= 140)
        {
            tierColor = new Color(0.98f, 0.65f, 0.14f);
            tierLabel = "FAST BOWLING";
        }
        else
        {
            tierColor = new Color(0.96f, 0.24f, 0.22f);
            tierLabel = "EXPRESS PACE!";
        }

        if (_speedMeterValueText != null)
            _speedMeterValueText.text = $"{selectedSpeed} KM/H";

        if (_speedMeterTierText != null)
        {
            _speedMeterTierText.text = tierLabel;
            _speedMeterTierText.color = tierColor;
        }

        if (_speedMeterBarFill != null)
        {
            _speedMeterBarFill.color = tierColor;
            RectTransform fillRt = _speedMeterBarFill.rectTransform;
            fillRt.anchorMax = new Vector2(Mathf.Clamp(norm, 0.12f, 1f), 1f);
        }

        if (_speedButtonImages != null)
        {
            int[] speeds = CricketGameManager.SpeedOptionsKmh;
            for (int i = 0; i < speeds.Length && i < _speedButtonImages.Length; i++)
            {
                if (_speedButtonImages[i] == null) continue;
                bool isSelected = speeds[i] == selectedSpeed;
                _speedButtonImages[i].color = isSelected
                    ? new Color(0.14f, 0.68f, 0.28f)
                    : new Color(0.16f, 0.22f, 0.34f);
            }
        }
    }
}
