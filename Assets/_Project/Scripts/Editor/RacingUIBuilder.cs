using System.IO;
using KalyanRush.Core;
using KalyanRush.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent editor builder that constructs and wires <c>Canvas_RacingUI</c>
    /// (Home, In-Game HUD, Pause Overlay, Victory / Race Complete screens)
    /// inside <c>02_KalyanLoop.unity</c> while preserving the top-right minimap
    /// and mobile landscape touch zones.
    /// </summary>
    public static class RacingUIBuilder
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string CanvasName = "Canvas_RacingUI";
        private const string RoundedSpritePath = "Assets/_Project/Art/UI/RoundedPanel.png";
        private const string DefaultFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        // Palette — Dark Translucent Glass + Kalyan Saffron/Gold Accent
        private static readonly Color BackdropDim = new Color(0.03f, 0.05f, 0.09f, 0.68f);
        private static readonly Color CardBg = new Color(0.06f, 0.09f, 0.14f, 0.88f);
        private static readonly Color HudGlassBg = new Color(0.05f, 0.08f, 0.13f, 0.72f);
        private static readonly Color CardBorder = new Color(1.00f, 1.00f, 1.00f, 0.14f);
        private static readonly Color AccentSaffron = new Color(0.98f, 0.58f, 0.14f, 1.00f);
        private static readonly Color AccentSaffronDark = new Color(0.06f, 0.08f, 0.12f, 1.00f);
        private static readonly Color SecondaryButtonBg = new Color(0.14f, 0.21f, 0.30f, 0.94f);
        private static readonly Color SubtleButtonBg = new Color(1.00f, 1.00f, 1.00f, 0.08f);
        private static readonly Color TextPrimary = new Color(0.97f, 0.98f, 1.00f, 1.00f);
        private static readonly Color TextMuted = new Color(0.68f, 0.76f, 0.86f, 1.00f);
        private static readonly Color BarTrackBg = new Color(1.00f, 1.00f, 1.00f, 0.12f);
        private static readonly Color DangerBg = new Color(0.86f, 0.18f, 0.16f, 0.92f);
        private static readonly Color TestModeBadgeBg = new Color(0.10f, 0.52f, 0.64f, 0.92f);
        private static readonly Color GoldAccent = new Color(1.00f, 0.78f, 0.22f, 1.00f);

        [MenuItem("Tools/Kalyan Rush/Build Racing UI")]
        public static void BuildAndWire()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.isLoaded || activeScene.path != ScenePath)
            {
                if (File.Exists(ScenePath))
                {
                    activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
                else
                {
                    Debug.LogError($"[RacingUIBuilder] Scene not found at {ScenePath}");
                    return;
                }
            }

            // Ensure TMP font & 9-sliced rounded panel sprite
            TMP_FontAsset font = LoadDefaultFont();
            Sprite roundedSprite = EnsureRoundedPanelSprite();

            // Remove existing Canvas_RacingUI for strict idempotency
            GameObject existing = GameObject.Find(CanvasName);
            if (existing != null)
            {
                Object.DestroyImmediate(existing);
            }

            // Find SimulationRunner
            SimulationRunner simRunner = Object.FindFirstObjectByType<SimulationRunner>();

            // Create Canvas_RacingUI
            GameObject canvasGO = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGO.layer = 5; // UI

            Canvas canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            canvas.pixelPerfect = false;

            CanvasScaler scaler = canvasGO.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            // Controller on Canvas root
            RacingUIController controller = canvasGO.AddComponent<RacingUIController>();
            SerializedObject so = new SerializedObject(controller);
            so.FindProperty("_simulationRunner").objectReferenceValue = simRunner;

            // Safe area root
            RectTransform safeArea = CreateFullStretch("SafeAreaRoot", canvasGO.transform);
            safeArea.gameObject.AddComponent<SafeAreaFitter>();

            // Build all 4 screens
            BuildHomePanel(safeArea, font, roundedSprite, so);
            BuildHudPanel(safeArea, font, roundedSprite, so);
            BuildPauseOverlay(safeArea, font, roundedSprite, so);
            BuildVictoryPanel(safeArea, font, roundedSprite, so);

            so.ApplyModifiedPropertiesWithoutUndo();

            // Ensure Home is visible in edit/preview state, others hidden
            SetObjectActive(so, "_homePanel", true);
            SetObjectActive(so, "_hudPanel", false);
            SetObjectActive(so, "_pauseOverlay", false);
            SetObjectActive(so, "_victoryPanel", false);

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            Debug.Log("[RacingUIBuilder] Successfully built and wired Canvas_RacingUI in 02_KalyanLoop.unity.");
        }

        private static void SetObjectActive(SerializedObject so, string propName, bool active)
        {
            GameObject go = so.FindProperty(propName).objectReferenceValue as GameObject;
            if (go != null) go.SetActive(active);
        }

        // -------------------------------------------------------------------------
        // 1. HOME SCREEN
        // -------------------------------------------------------------------------
        private static void BuildHomePanel(RectTransform parent, TMP_FontAsset font, Sprite rounded, SerializedObject so)
        {
            RectTransform root = CreateFullStretch("Panel_Home", parent);
            Image dim = root.gameObject.AddComponent<Image>();
            dim.color = BackdropDim;
            dim.raycastTarget = true;

            // Centered glass card
            RectTransform card = CreateCenteredPanel("HomeCard", root, new Vector2(680f, 560f), rounded, CardBg, CardBorder);
            VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(44, 44, 40, 36);
            vlg.spacing = 18f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Accent top pill
            TMP_Text eyebrow = CreateTMP("Eyebrow", card, "KALYAN STREET CIRCUIT", 18, FontStyles.Bold, AccentSaffron, TextAlignmentOptions.Center, font);
            SetLayoutSize(eyebrow.rectTransform, 0f, 24f);
            eyebrow.characterSpacing = 6f;

            // Title
            TMP_Text title = CreateTMP("Title", card, "CITYDRIFT", 46, FontStyles.Bold | FontStyles.Italic, TextPrimary, TextAlignmentOptions.Center, font);
            SetLayoutSize(title.rectTransform, 0f, 58f);

            // Subtle divider
            RectTransform div = CreateRect("Divider", card);
            SetLayoutSize(div, 0f, 2f);
            Image divImg = div.gameObject.AddComponent<Image>();
            divImg.color = CardBorder;
            divImg.raycastTarget = false;

            // Lap count selector label
            TMP_Text lapLabel = CreateTMP("LapSelectorLabel", card, "RACE DISTANCE", 15, FontStyles.Bold, TextMuted, TextAlignmentOptions.Center, font);
            SetLayoutSize(lapLabel.rectTransform, 0f, 22f);
            lapLabel.characterSpacing = 4f;

            // Segmented 1 / 3 / 5 Laps row
            RectTransform lapRow = CreateRect("LapToggleRow", card);
            SetLayoutSize(lapRow, 0f, 54f);
            HorizontalLayoutGroup lapHlg = lapRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            lapHlg.spacing = 12f;
            lapHlg.childControlWidth = true;
            lapHlg.childControlHeight = true;
            lapHlg.childForceExpandWidth = true;
            lapHlg.childForceExpandHeight = true;

            Button lap1Btn = CreateStyledButton("Btn_Lap1", lapRow, "1 LAP", 20, rounded, SecondaryButtonBg, TextPrimary, font, out Image lap1Bg, out TMP_Text lap1Txt);
            Button lap3Btn = CreateStyledButton("Btn_Lap3", lapRow, "3 LAPS", 20, rounded, AccentSaffron, AccentSaffronDark, font, out Image lap3Bg, out TMP_Text lap3Txt);
            Button lap5Btn = CreateStyledButton("Btn_Lap5", lapRow, "5 LAPS", 20, rounded, SecondaryButtonBg, TextPrimary, font, out Image lap5Bg, out TMP_Text lap5Txt);

            // Primary Start Game button
            Button startBtn = CreateStyledButton("Btn_StartGame", card, "START GAME", 28, rounded, AccentSaffron, AccentSaffronDark, font, out _, out _);
            SetLayoutSize(startBtn.GetComponent<RectTransform>(), 0f, 68f);

            // Secondary Test Mode button
            Button testBtn = CreateStyledButton("Btn_TestMode", card, "TEST MODE  •  FREE DRIVE", 20, rounded, SecondaryButtonBg, TextPrimary, font, out _, out _);
            SetLayoutSize(testBtn.GetComponent<RectTransform>(), 0f, 54f);

            // Controls hint toggle button
            Button controlsBtn = CreateStyledButton("Btn_ControlsToggle", card, "CONTROLS", 16, rounded, SubtleButtonBg, TextMuted, font, out _, out _);
            SetLayoutSize(controlsBtn.GetComponent<RectTransform>(), 0f, 38f);

            // Expandable controls overview strip (placed right below card so layout stays tight)
            RectTransform hintCard = CreateAnchoredPanel("ControlsHintPanel", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -296f), new Vector2(680f, 108f), rounded, CardBg, CardBorder);
            TMP_Text hintTxt = CreateTMP("ControlsHintText", hintCard,
                "<b>KEYBOARD</b>   W/Up: Throttle   S/Down: Brake / Drift   A/D or Left/Right: Steer   Space: Boost\n<b>MOBILE TOUCH</b>   Left Zone: Steer   Right Top: Gas / Boost   Right Bottom: Brake / Drift",
                17, FontStyles.Normal, TextMuted, TextAlignmentOptions.Center, font);
            StretchWithPadding(hintTxt.rectTransform, 20f, 14f);
            hintCard.gameObject.SetActive(false);

            // Wire properties
            so.FindProperty("_homePanel").objectReferenceValue = root.gameObject;
            so.FindProperty("_lap1Button").objectReferenceValue = lap1Btn;
            so.FindProperty("_lap1ButtonBg").objectReferenceValue = lap1Bg;
            so.FindProperty("_lap1ButtonText").objectReferenceValue = lap1Txt;
            so.FindProperty("_lap3Button").objectReferenceValue = lap3Btn;
            so.FindProperty("_lap3ButtonBg").objectReferenceValue = lap3Bg;
            so.FindProperty("_lap3ButtonText").objectReferenceValue = lap3Txt;
            so.FindProperty("_lap5Button").objectReferenceValue = lap5Btn;
            so.FindProperty("_lap5ButtonBg").objectReferenceValue = lap5Bg;
            so.FindProperty("_lap5ButtonText").objectReferenceValue = lap5Txt;
            so.FindProperty("_startGameButton").objectReferenceValue = startBtn;
            so.FindProperty("_testModeButton").objectReferenceValue = testBtn;
            so.FindProperty("_controlsToggleButton").objectReferenceValue = controlsBtn;
            so.FindProperty("_controlsHintPanel").objectReferenceValue = hintCard.gameObject;
        }

        // -------------------------------------------------------------------------
        // 2. IN-GAME RACING HUD
        // -------------------------------------------------------------------------
        private static void BuildHudPanel(RectTransform parent, TMP_FontAsset font, Sprite rounded, SerializedObject so)
        {
            RectTransform root = CreateFullStretch("Panel_HUD", parent);

            // --- TOP-LEFT: Position + Lap / Test Mode + Timers ---
            RectTransform topLeft = CreateAnchoredPanel(
                "HudTopLeft", root,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(24f, -24f), new Vector2(360f, 122f),
                rounded, HudGlassBg, CardBorder);

            // Position Group (hidden in Test Mode)
            RectTransform posGroup = CreateAnchoredRect("PositionGroup", topLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -12f), new Vector2(138f, 54f));
            TMP_Text posRank = CreateTMP("PositionRank", posGroup, "1st", 44, FontStyles.Bold | FontStyles.Italic, TextPrimary, TextAlignmentOptions.Left, font);
            SetAnchoredRect(posRank.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(88f, 54f));
            TMP_Text posTotal = CreateTMP("PositionTotal", posGroup, "/ 5", 22, FontStyles.Bold, TextMuted, TextAlignmentOptions.Left, font);
            SetAnchoredRect(posTotal.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(86f, -6f), new Vector2(52f, 36f));

            // Lap Group (hidden in Test Mode)
            RectTransform lapGroup = CreateAnchoredRect("LapGroup", topLeft, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -18f), new Vector2(168f, 40f));
            Image lapPill = lapGroup.gameObject.AddComponent<Image>();
            lapPill.sprite = rounded;
            lapPill.type = Image.Type.Sliced;
            lapPill.color = SubtleButtonBg;
            lapPill.raycastTarget = false;
            TMP_Text lapVal = CreateTMP("LapValue", lapGroup, "LAP 1 / 3", 22, FontStyles.Bold, AccentSaffron, TextAlignmentOptions.Center, font);
            StretchWithPadding(lapVal.rectTransform, 8f, 2f);

            // Test Mode Badge (replaces Position/Lap in Test Mode)
            RectTransform testBadge = CreateAnchoredRect("TestModeBadge", topLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -18f), new Vector2(188f, 38f));
            Image testBadgeBg = testBadge.gameObject.AddComponent<Image>();
            testBadgeBg.sprite = rounded;
            testBadgeBg.type = Image.Type.Sliced;
            testBadgeBg.color = TestModeBadgeBg;
            testBadgeBg.raycastTarget = false;
            TMP_Text testBadgeTxt = CreateTMP("TestModeText", testBadge, "TEST MODE", 18, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center, font);
            testBadgeTxt.characterSpacing = 3f;
            StretchWithPadding(testBadgeTxt.rectTransform, 8f, 2f);
            testBadge.gameObject.SetActive(false);

            // Divider line
            RectTransform hudDiv = CreateAnchoredRect("TimerDivider", topLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -68f), new Vector2(-36f, 1.5f));
            Image hudDivImg = hudDiv.gameObject.AddComponent<Image>();
            hudDivImg.color = CardBorder;
            hudDivImg.raycastTarget = false;

            // Timer row
            TMP_Text raceTimer = CreateTMP("RaceTimer", topLeft, "00:00.00", 26, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Left, font);
            SetAnchoredRect(raceTimer.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(18f, 12f), new Vector2(150f, 34f));

            TMP_Text bestLabel = CreateTMP("BestLapLabel", topLeft, "BEST", 12, FontStyles.Bold, TextMuted, TextAlignmentOptions.Right, font);
            SetAnchoredRect(bestLabel.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-18f, 31f), new Vector2(90f, 16f));
            TMP_Text bestLap = CreateTMP("BestLapValue", topLeft, "--:--.--", 17, FontStyles.Bold, GoldAccent, TextAlignmentOptions.Right, font);
            SetAnchoredRect(bestLap.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-18f, 11f), new Vector2(110f, 22f));

            TMP_Text currentLap = CreateTMP("CurrentLapValue", topLeft, "00:00.00", 13, FontStyles.Normal, TextMuted, TextAlignmentOptions.Right, font);
            SetAnchoredRect(currentLap.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-128f, 12f), new Vector2(82f, 20f));

            // --- TOP-RIGHT (safely left of MinimapRoot at -24,-24 size 220x220): Pause Button ---
            Button pauseBtn = CreateStyledButton("Btn_Pause", root, "||", 24, rounded, HudGlassBg, TextPrimary, font, out _, out _);
            RectTransform pauseRect = pauseBtn.GetComponent<RectTransform>();
            SetAnchoredRect(pauseRect, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-264f, -24f), new Vector2(60f, 60f));
            Outline pauseOutline = pauseBtn.gameObject.AddComponent<Outline>();
            pauseOutline.effectColor = CardBorder;
            pauseOutline.effectDistance = new Vector2(1f, -1f);

            // --- BOTTOM-CENTER: Speedometer + Speed Bar + Boost Energy Bar ---
            // Leaves both left (steer) and right (gas/boost/drift) touch zones completely clear!
            RectTransform bottomCenter = CreateAnchoredPanel(
                "HudSpeedBoostCluster", root,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 22f), new Vector2(360f, 112f),
                rounded, HudGlassBg, CardBorder);

            TMP_Text speedVal = CreateTMP("SpeedValue", bottomCenter, "0", 54, FontStyles.Bold | FontStyles.Italic, TextPrimary, TextAlignmentOptions.Right, font);
            SetAnchoredRect(speedVal.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -6f), new Vector2(126f, 58f));

            TMP_Text speedUnit = CreateTMP("SpeedUnit", bottomCenter, "KM/H", 16, FontStyles.Bold, TextMuted, TextAlignmentOptions.Left, font);
            SetAnchoredRect(speedUnit.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(148f, -34f), new Vector2(68f, 24f));

            TMP_Text boostState = CreateTMP("BoostStateText", bottomCenter, "BOOST", 13, FontStyles.Bold, TextMuted, TextAlignmentOptions.Right, font);
            SetAnchoredRect(boostState.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -34f), new Vector2(140f, 20f));

            // Slim Speed Bar
            Image speedFill = CreateProgressBar("SpeedBar", bottomCenter, new Vector2(18f, 34f), new Vector2(324f, 10f), rounded, new Color(0.24f, 0.78f, 0.98f, 1f));

            // Boost Energy Bar
            Image boostFill = CreateProgressBar("BoostBar", bottomCenter, new Vector2(18f, 14f), new Vector2(324f, 12f), rounded, new Color(0.22f, 0.68f, 0.95f, 0.95f));

            // --- DYNAMIC CALLOUTS (all raycastTarget = false) ---
            RectTransform countdownGroup = CreateAnchoredRect("Callout_Countdown", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 80f), new Vector2(280f, 180f));
            TMP_Text countdownTxt = CreateTMP("CountdownText", countdownGroup, "3", 132, FontStyles.Bold | FontStyles.Italic, TextPrimary, TextAlignmentOptions.Center, font);
            StretchWithPadding(countdownTxt.rectTransform, 0f, 0f);
            countdownGroup.gameObject.SetActive(false);

            RectTransform finalLapBanner = CreateAnchoredPanel("Callout_FinalLap", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(360f, 64f), rounded, AccentSaffron, Color.clear);
            TMP_Text finalLapTxt = CreateTMP("FinalLapText", finalLapBanner, "FINAL LAP!", 32, FontStyles.Bold | FontStyles.Italic, AccentSaffronDark, TextAlignmentOptions.Center, font);
            StretchWithPadding(finalLapTxt.rectTransform, 12f, 4f);
            finalLapBanner.gameObject.SetActive(false);

            RectTransform wrongWayBanner = CreateAnchoredPanel("Callout_WrongWay", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -226f), new Vector2(340f, 56f), rounded, DangerBg, Color.clear);
            CanvasGroup wrongWayCg = wrongWayBanner.gameObject.AddComponent<CanvasGroup>();
            wrongWayCg.interactable = false;
            wrongWayCg.blocksRaycasts = false;
            TMP_Text wrongWayTxt = CreateTMP("WrongWayText", wrongWayBanner, "WRONG WAY", 28, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center, font);
            wrongWayTxt.characterSpacing = 4f;
            StretchWithPadding(wrongWayTxt.rectTransform, 12f, 4f);
            wrongWayBanner.gameObject.SetActive(false);

            // Wire properties
            so.FindProperty("_hudPanel").objectReferenceValue = root.gameObject;
            so.FindProperty("_positionGroup").objectReferenceValue = posGroup.gameObject;
            so.FindProperty("_positionRankText").objectReferenceValue = posRank;
            so.FindProperty("_positionTotalText").objectReferenceValue = posTotal;
            so.FindProperty("_lapGroup").objectReferenceValue = lapGroup.gameObject;
            so.FindProperty("_lapValueText").objectReferenceValue = lapVal;
            so.FindProperty("_testModeBadge").objectReferenceValue = testBadge.gameObject;
            so.FindProperty("_raceTimerText").objectReferenceValue = raceTimer;
            so.FindProperty("_bestLapText").objectReferenceValue = bestLap;
            so.FindProperty("_currentLapText").objectReferenceValue = currentLap;
            so.FindProperty("_pauseButton").objectReferenceValue = pauseBtn;
            so.FindProperty("_speedValueText").objectReferenceValue = speedVal;
            so.FindProperty("_speedBarFill").objectReferenceValue = speedFill;
            so.FindProperty("_boostBarFill").objectReferenceValue = boostFill;
            so.FindProperty("_boostStateText").objectReferenceValue = boostState;
            so.FindProperty("_countdownGroup").objectReferenceValue = countdownGroup.gameObject;
            so.FindProperty("_countdownText").objectReferenceValue = countdownTxt;
            so.FindProperty("_finalLapBanner").objectReferenceValue = finalLapBanner.gameObject;
            so.FindProperty("_finalLapText").objectReferenceValue = finalLapTxt;
            so.FindProperty("_wrongWayBanner").objectReferenceValue = wrongWayBanner.gameObject;
            so.FindProperty("_wrongWayCanvasGroup").objectReferenceValue = wrongWayCg;
        }

        // -------------------------------------------------------------------------
        // 3. PAUSE OVERLAY
        // -------------------------------------------------------------------------
        private static void BuildPauseOverlay(RectTransform parent, TMP_FontAsset font, Sprite rounded, SerializedObject so)
        {
            RectTransform root = CreateFullStretch("Panel_Pause", parent);
            Image dim = root.gameObject.AddComponent<Image>();
            dim.color = BackdropDim;
            dim.raycastTarget = true;

            RectTransform card = CreateCenteredPanel("PauseCard", root, new Vector2(460f, 440f), rounded, CardBg, CardBorder);
            VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(40, 40, 36, 36);
            vlg.spacing = 16f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            TMP_Text header = CreateTMP("PauseHeader", card, "PAUSED", 40, FontStyles.Bold | FontStyles.Italic, TextPrimary, TextAlignmentOptions.Center, font);
            SetLayoutSize(header.rectTransform, 0f, 48f);

            TMP_Text subtitle = CreateTMP("PauseModeSubtitle", card, "RACE MODE", 15, FontStyles.Bold, AccentSaffron, TextAlignmentOptions.Center, font);
            SetLayoutSize(subtitle.rectTransform, 0f, 22f);
            subtitle.characterSpacing = 4f;

            Button resumeBtn = CreateStyledButton("Btn_Resume", card, "RESUME", 22, rounded, AccentSaffron, AccentSaffronDark, font, out _, out _);
            SetLayoutSize(resumeBtn.GetComponent<RectTransform>(), 0f, 58f);

            Button restartBtn = CreateStyledButton("Btn_RestartRace", card, "RESTART RACE", 20, rounded, SecondaryButtonBg, TextPrimary, font, out _, out _);
            SetLayoutSize(restartBtn.GetComponent<RectTransform>(), 0f, 52f);

            Button switchModeBtn = CreateStyledButton("Btn_SwitchMode", card, "SWITCH TO TEST MODE", 18, rounded, SecondaryButtonBg, TextPrimary, font, out _, out TMP_Text switchModeTxt);
            SetLayoutSize(switchModeBtn.GetComponent<RectTransform>(), 0f, 52f);

            Button homeBtn = CreateStyledButton("Btn_PauseHome", card, "HOME SCREEN", 18, rounded, SubtleButtonBg, TextMuted, font, out _, out _);
            SetLayoutSize(homeBtn.GetComponent<RectTransform>(), 0f, 48f);

            so.FindProperty("_pauseOverlay").objectReferenceValue = root.gameObject;
            so.FindProperty("_pauseModeSubtitleText").objectReferenceValue = subtitle;
            so.FindProperty("_resumeButton").objectReferenceValue = resumeBtn;
            so.FindProperty("_restartButton").objectReferenceValue = restartBtn;
            so.FindProperty("_switchModeButton").objectReferenceValue = switchModeBtn;
            so.FindProperty("_switchModeButtonText").objectReferenceValue = switchModeTxt;
            so.FindProperty("_pauseHomeButton").objectReferenceValue = homeBtn;
        }

        // -------------------------------------------------------------------------
        // 4. VICTORY / RACE COMPLETE SCREEN
        // -------------------------------------------------------------------------
        private static void BuildVictoryPanel(RectTransform parent, TMP_FontAsset font, Sprite rounded, SerializedObject so)
        {
            RectTransform root = CreateFullStretch("Panel_Victory", parent);
            Image dim = root.gameObject.AddComponent<Image>();
            dim.color = BackdropDim;
            dim.raycastTarget = true;

            RectTransform card = CreateCenteredPanel("VictoryCard", root, new Vector2(740f, 640f), rounded, CardBg, CardBorder);
            VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(40, 40, 28, 32);
            vlg.spacing = 14f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Top accent stripe
            RectTransform accentBar = CreateRect("BannerAccent", card);
            SetLayoutSize(accentBar, 0f, 6f);
            Image accentImg = accentBar.gameObject.AddComponent<Image>();
            accentImg.sprite = rounded;
            accentImg.type = Image.Type.Sliced;
            accentImg.color = GoldAccent;
            accentImg.raycastTarget = false;

            // Banner text
            TMP_Text bannerTxt = CreateTMP("VictoryBannerText", card, "VICTORY! 1ST PLACE", 38, FontStyles.Bold | FontStyles.Italic, GoldAccent, TextAlignmentOptions.Center, font);
            SetLayoutSize(bannerTxt.rectTransform, 0f, 48f);

            // Stats row (Total Time | Best Lap | Laps)
            RectTransform statsRow = CreateRect("StatsRow", card);
            SetLayoutSize(statsRow, 0f, 76f);
            HorizontalLayoutGroup statsHlg = statsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            statsHlg.spacing = 12f;
            statsHlg.childControlWidth = true;
            statsHlg.childControlHeight = true;
            statsHlg.childForceExpandWidth = true;
            statsHlg.childForceExpandHeight = true;

            TMP_Text totalTimeVal = CreateStatTile("Stat_TotalTime", statsRow, "TOTAL TIME", "00:00.00", rounded, font);
            TMP_Text bestLapVal = CreateStatTile("Stat_BestLap", statsRow, "BEST LAP", "--:--.--", rounded, font);
            TMP_Text lapsVal = CreateStatTile("Stat_Laps", statsRow, "LAPS", "3", rounded, font);

            // Standings header
            TMP_Text standingsLabel = CreateTMP("StandingsHeader", card, "STANDINGS", 14, FontStyles.Bold, TextMuted, TextAlignmentOptions.Left, font);
            SetLayoutSize(standingsLabel.rectTransform, 0f, 20f);
            standingsLabel.characterSpacing = 4f;

            // Standings list (5 pre-allocated rows)
            RectTransform standingsContainer = CreateRect("StandingsList", card);
            SetLayoutSize(standingsContainer, 0f, 252f);
            VerticalLayoutGroup sVlg = standingsContainer.gameObject.AddComponent<VerticalLayoutGroup>();
            sVlg.spacing = 6f;
            sVlg.childControlWidth = true;
            sVlg.childControlHeight = true;
            sVlg.childForceExpandWidth = true;
            sVlg.childForceExpandHeight = false;

            SerializedProperty rowsProp = so.FindProperty("_standingRows");
            rowsProp.arraySize = 5;
            for (int i = 0; i < 5; i++)
            {
                RectTransform rowRect = CreateRect($"StandingRow_{i + 1}", standingsContainer);
                SetLayoutSize(rowRect, 0f, 45f);
                Image rowBg = rowRect.gameObject.AddComponent<Image>();
                rowBg.sprite = rounded;
                rowBg.type = Image.Type.Sliced;
                rowBg.color = (i & 1) == 0 ? new Color(1f, 1f, 1f, 0.05f) : new Color(1f, 1f, 1f, 0.02f);
                rowBg.raycastTarget = false;

                TMP_Text rankTxt = CreateTMP("Rank", rowRect, $"{i + 1}ST", 20, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Left, font);
                SetAnchoredRect(rankTxt.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(64f, 34f));

                RectTransform swatchRect = CreateAnchoredRect("Swatch", rowRect, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(84f, 0f), new Vector2(14f, 24f));
                Image swatchImg = swatchRect.gameObject.AddComponent<Image>();
                swatchImg.sprite = rounded;
                swatchImg.type = Image.Type.Sliced;
                swatchImg.color = AccentSaffron;
                swatchImg.raycastTarget = false;

                TMP_Text nameTxt = CreateTMP("Name", rowRect, $"RACER {i + 1}", 20, FontStyles.Bold, TextMuted, TextAlignmentOptions.Left, font);
                SetAnchoredRect(nameTxt.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(114f, 0f), new Vector2(360f, 34f));

                TMP_Text timeTxt = CreateTMP("Time", rowRect, "--:--.--", 19, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Right, font);
                SetAnchoredRect(timeTxt.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(140f, 34f));

                SerializedProperty rowProp = rowsProp.GetArrayElementAtIndex(i);
                rowProp.FindPropertyRelative("Root").objectReferenceValue = rowRect.gameObject;
                rowProp.FindPropertyRelative("Background").objectReferenceValue = rowBg;
                rowProp.FindPropertyRelative("ColorSwatch").objectReferenceValue = swatchImg;
                rowProp.FindPropertyRelative("RankText").objectReferenceValue = rankTxt;
                rowProp.FindPropertyRelative("NameText").objectReferenceValue = nameTxt;
                rowProp.FindPropertyRelative("TimeText").objectReferenceValue = timeTxt;
            }

            // Action buttons row
            RectTransform btnRow = CreateRect("ActionRow", card);
            SetLayoutSize(btnRow, 0f, 58f);
            HorizontalLayoutGroup btnHlg = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
            btnHlg.spacing = 14f;
            btnHlg.childControlWidth = true;
            btnHlg.childControlHeight = true;
            btnHlg.childForceExpandWidth = true;
            btnHlg.childForceExpandHeight = true;

            Button raceAgainBtn = CreateStyledButton("Btn_RaceAgain", btnRow, "RACE AGAIN", 22, rounded, AccentSaffron, AccentSaffronDark, font, out _, out _);
            Button homeBtn = CreateStyledButton("Btn_VictoryHome", btnRow, "HOME SCREEN", 20, rounded, SecondaryButtonBg, TextPrimary, font, out _, out _);

            so.FindProperty("_victoryPanel").objectReferenceValue = root.gameObject;
            so.FindProperty("_victoryBannerText").objectReferenceValue = bannerTxt;
            so.FindProperty("_victoryBannerAccent").objectReferenceValue = accentImg;
            so.FindProperty("_victoryTotalTimeText").objectReferenceValue = totalTimeVal;
            so.FindProperty("_victoryBestLapText").objectReferenceValue = bestLapVal;
            so.FindProperty("_victoryLapsText").objectReferenceValue = lapsVal;
            so.FindProperty("_raceAgainButton").objectReferenceValue = raceAgainBtn;
            so.FindProperty("_victoryHomeButton").objectReferenceValue = homeBtn;
        }

        // -------------------------------------------------------------------------
        // UI FACTORY HELPERS
        // -------------------------------------------------------------------------

        private static TMP_Text CreateStatTile(string name, RectTransform parent, string label, string value, Sprite rounded, TMP_FontAsset font)
        {
            RectTransform tile = CreateRect(name, parent);
            Image bg = tile.gameObject.AddComponent<Image>();
            bg.sprite = rounded;
            bg.type = Image.Type.Sliced;
            bg.color = SubtleButtonBg;
            bg.raycastTarget = false;

            TMP_Text lbl = CreateTMP("Label", tile, label, 12, FontStyles.Bold, TextMuted, TextAlignmentOptions.Center, font);
            SetAnchoredRect(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(-16f, 18f));
            lbl.characterSpacing = 3f;

            TMP_Text val = CreateTMP("Value", tile, value, 26, FontStyles.Bold, TextPrimary, TextAlignmentOptions.Center, font);
            SetAnchoredRect(val.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(-16f, 34f));
            return val;
        }

        private static Image CreateProgressBar(string name, RectTransform parent, Vector2 bottomLeftPos, Vector2 size, Sprite rounded, Color fillColor)
        {
            RectTransform track = CreateAnchoredRect(name, parent, Vector2.zero, Vector2.zero, Vector2.zero, bottomLeftPos, size);
            Image trackImg = track.gameObject.AddComponent<Image>();
            trackImg.sprite = rounded;
            trackImg.type = Image.Type.Sliced;
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            RectTransform fill = CreateFullStretch("Fill", track);
            Image fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.sprite = rounded;
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 0f;
            fillImg.color = fillColor;
            fillImg.raycastTarget = false;
            return fillImg;
        }

        private static Button CreateStyledButton(
            string name,
            RectTransform parent,
            string label,
            int fontSize,
            Sprite rounded,
            Color bgColor,
            Color textColor,
            TMP_FontAsset font,
            out Image bgImage,
            out TMP_Text labelText)
        {
            RectTransform rt = CreateRect(name, parent);
            bgImage = rt.gameObject.AddComponent<Image>();
            bgImage.sprite = rounded;
            bgImage.type = Image.Type.Sliced;
            bgImage.color = bgColor;
            bgImage.raycastTarget = true;

            Button btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bgImage;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.08f, 1.08f, 1.08f, 1f);
            cb.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
            cb.selectedColor = Color.white;
            btn.colors = cb;

            labelText = CreateTMP("Label", rt, label, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center, font);
            labelText.characterSpacing = 1.5f;
            StretchWithPadding(labelText.rectTransform, 10f, 4f);
            return btn;
        }

        private static TMP_Text CreateTMP(
            string name,
            RectTransform parent,
            string text,
            int fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment,
            TMP_FontAsset font)
        {
            RectTransform rt = CreateRect(name, parent);
            TextMeshProUGUI tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            return tmp;
        }

        private static RectTransform CreateCenteredPanel(string name, RectTransform parent, Vector2 size, Sprite rounded, Color bg, Color border)
        {
            return CreateAnchoredPanel(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, size, rounded, bg, border);
        }

        private static RectTransform CreateAnchoredPanel(
            string name,
            RectTransform parent,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size,
            Sprite rounded,
            Color bg,
            Color border)
        {
            RectTransform rt = CreateAnchoredRect(name, parent, anchorMin, anchorMax, pivot, anchoredPos, size);
            Image img = rt.gameObject.AddComponent<Image>();
            img.sprite = rounded;
            img.type = Image.Type.Sliced;
            img.color = bg;
            img.raycastTarget = false;

            if (border.a > 0.001f)
            {
                Outline outline = rt.gameObject.AddComponent<Outline>();
                outline.effectColor = border;
                outline.effectDistance = new Vector2(1.25f, -1.25f);
            }

            return rt;
        }

        private static RectTransform CreateFullStretch(string name, Transform parent)
        {
            RectTransform rt = CreateRect(name, parent);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            return rt;
        }

        private static void StretchWithPadding(RectTransform rt, float horizontal, float vertical)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(horizontal, vertical);
            rt.offsetMax = new Vector2(-horizontal, -vertical);
        }

        private static RectTransform CreateAnchoredRect(
            string name,
            Transform parent,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size)
        {
            RectTransform rt = CreateRect(name, parent);
            SetAnchoredRect(rt, anchorMin, anchorMax, pivot, anchoredPos, size);
            return rt;
        }

        private static void SetAnchoredRect(
            RectTransform rt,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPos,
            Vector2 size)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;
        }

        private static void SetLayoutSize(RectTransform rt, float width, float height)
        {
            LayoutElement le = rt.gameObject.GetComponent<LayoutElement>();
            if (le == null) le = rt.gameObject.AddComponent<LayoutElement>();
            if (width > 0f) le.preferredWidth = width;
            if (height > 0f) le.preferredHeight = height;
            rt.sizeDelta = new Vector2(width > 0f ? width : rt.sizeDelta.x, height > 0f ? height : rt.sizeDelta.y);
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.localScale = Vector3.one;
            return rt;
        }

        private static TMP_FontAsset LoadDefaultFont()
        {
            TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultFontPath);
            if (font != null) return font;
            return TMP_Settings.defaultFontAsset;
        }

        private static Sprite EnsureRoundedPanelSprite()
        {
            Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(RoundedSpritePath);
            if (existing != null) return existing;

            string dir = Path.GetDirectoryName(RoundedSpritePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            const int size = 64;
            const int radius = 16;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 clear = new Color32(255, 255, 255, 0);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float cx = x < radius ? radius : (x >= size - radius ? size - radius - 1 : x);
                    float cy = y < radius ? radius : (y >= size - radius ? size - radius - 1 : y);
                    float dist = Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
                    float alpha = Mathf.Clamp01(radius - dist + 0.5f);
                    Color32 col = white;
                    col.a = (byte)Mathf.RoundToInt(alpha * 255f);
                    tex.SetPixel(x, y, alpha > 0f ? col : clear);
                }
            }

            tex.Apply();
            File.WriteAllBytes(RoundedSpritePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(RoundedSpritePath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(RoundedSpritePath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spriteBorder = new Vector4(radius + 2, radius + 2, radius + 2, radius + 2);
                importer.mipmapEnabled = false;
                importer.alphaIsTransparency = true;
                importer.filterMode = FilterMode.Bilinear;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(RoundedSpritePath);
        }
    }
}
