using System.IO;
using KalyanRush.Core;
using KalyanRush.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UIImage = UnityEngine.UI.Image;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Builds the official two-column Settings Panel prefab (Image 1 + Image 2 layout,
    /// NO Guide, NO Guide Language, NO Controller tab) and wires it into 02_KalyanLoop.unity
    /// with live Home & Pause buttons, URP Motion Blur Volume, zero-GC FPS overlay, and GameSettingsApplier.
    /// </summary>
    public static class SettingsPanelBuilder
    {
        private const string ThemePath = "Assets/_Project/Configs/UI/UIThemeConfig.asset";
        private const string PrefabDir = "Assets/_Project/Prefabs/UI/Settings";
        private const string PrefabPath = PrefabDir + "/Panel_Settings.prefab";

        [MenuItem("Tools/Kalyan Rush/UI/3. Build & Wire Settings Panel")]
        public static void BuildAndWire()
        {
            UIThemeConfigSO theme = AssetDatabase.LoadAssetAtPath<UIThemeConfigSO>(ThemePath);
            if (theme == null)
            {
                Debug.LogError($"[SettingsPanelBuilder] Missing {ThemePath}. Run Phase 1 Design System first.");
                return;
            }

            if (!AssetDatabase.IsValidFolder(PrefabDir))
            {
                Directory.CreateDirectory(PrefabDir);
                AssetDatabase.Refresh();
            }

            Sprite cardGold = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/UI/DesignSystem/Card_DarkGlass_Gold.png");
            Sprite cardCyan = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/_Project/Art/UI/DesignSystem/Card_DarkGlass_Cyan.png");

            // 1. Build Settings Panel root
            GameObject root = new GameObject("Panel_Settings", typeof(RectTransform), typeof(UIImage));
            RectTransform rootRt = root.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            UIImage backdrop = root.GetComponent<UIImage>();
            backdrop.color = new Color32(0x10, 0x13, 0x1A, 0xD4);
            backdrop.raycastTarget = true;

            // Main two-column glass frame
            GameObject frame = MakePanel(root.transform, "SettingsFrame", cardCyan != null ? cardCyan : theme.AngledPanelCyan, new Vector2(1580, 920));
            RectTransform frameRt = frame.GetComponent<RectTransform>();
            frameRt.anchorMin = new Vector2(0.5f, 0.5f);
            frameRt.anchorMax = new Vector2(0.5f, 0.5f);
            frameRt.anchoredPosition = Vector2.zero;

            // Top centered title
            TMP_Text title = MakeText(frame.transform, "Title_Settings", "SETTINGS", theme.Exo2ItalicFont, 54, theme.MetallicGold, TextAlignmentOptions.Center, FontStyles.Bold | FontStyles.Italic);
            PlaceRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -52), new Vector2(520, 74));

            // Left Column (X = -385)
            RectTransform leftCol = MakeEmpty(frame.transform, "LeftColumn", new Vector2(-385, -30), new Vector2(680, 760));
            // Right Column (X = +360)
            RectTransform rightCol = MakeEmpty(frame.transform, "RightColumn", new Vector2(360, -30), new Vector2(720, 760));

            SettingsPanelUI ui = root.AddComponent<SettingsPanelUI>();
            SerializedObject so = new SerializedObject(ui);
            so.FindProperty("_rootPanel").objectReferenceValue = root;
            so.FindProperty("_activeCyan").colorValue = theme.ElectricCyan;
            so.FindProperty("_activeOrange").colorValue = theme.FieryOrange;
            so.FindProperty("_activeGold").colorValue = theme.MetallicGold;
            so.FindProperty("_inactiveText").colorValue = theme.WarmSandCream;

            // === LEFT COLUMN ===
            float y = 350f;
            MakeSectionHeader(leftCol, "Hdr_Sound", "SOUND", theme, new Vector2(-340, y));
            y -= 58f;

            // Music row
            BuildVolumeRow(leftCol, "Music", "MUSIC", y, theme, out Button mMinus, out Button mPlus, out Button[] mBarBtns, out UIImage[] mBarImgs, out TMP_Text mPct);
            WireButtonArray(so, "_musicBarButtons", mBarBtns);
            WireImageArray(so, "_musicBarImages", mBarImgs);
            so.FindProperty("_musicMinusBtn").objectReferenceValue = mMinus;
            so.FindProperty("_musicPlusBtn").objectReferenceValue = mPlus;
            so.FindProperty("_musicPctText").objectReferenceValue = mPct;
            y -= 74f;

            // Effects row
            BuildVolumeRow(leftCol, "Effects", "EFFECTS", y, theme, out Button eMinus, out Button ePlus, out Button[] eBarBtns, out UIImage[] eBarImgs, out TMP_Text ePct);
            WireButtonArray(so, "_effectsBarButtons", eBarBtns);
            WireImageArray(so, "_effectsBarImages", eBarImgs);
            so.FindProperty("_effectsMinusBtn").objectReferenceValue = eMinus;
            so.FindProperty("_effectsPlusBtn").objectReferenceValue = ePlus;
            so.FindProperty("_effectsPctText").objectReferenceValue = ePct;
            y -= 62f;

            // ► CREDITS (expandable inline section — GUIDE & GUIDE TALKS IN intentionally omitted!)
            GameObject creditsBtnGo = MakePillButton(leftCol, "Btn_Credits", "► CREDITS", new Vector2(-230, y), new Vector2(220, 38), new Color32(0x2D, 0x32, 0x3A, 0x00), theme.Exo2BoldFont, 20, theme.WarmSandCream, out TMP_Text creditsArrow);
            so.FindProperty("_creditsToggleButton").objectReferenceValue = creditsBtnGo.GetComponent<Button>();
            so.FindProperty("_creditsArrowText").objectReferenceValue = creditsArrow;
            y -= 36f;

            GameObject creditsDrawer = MakePanel(leftCol, "CreditsDrawer", theme.AngledPanelNeutral, new Vector2(650, 72));
            PlaceRect(creditsDrawer.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, y - 10f), new Vector2(650, 62));
            TMP_Text creditsBody = MakeText(creditsDrawer.transform, "CreditsText", "CityDrift Kalyan  •  Built with Unity 6 URP\nFonts: Exo 2 & Chakra Petch (OFL-1.1)  •  VFX: Vefects Wind VFX URP", theme.ChakraPetchMediumFont, 15, theme.WarmSandCream, TextAlignmentOptions.Center, FontStyles.Normal);
            Stretch(creditsBody.rectTransform, 14, 4);
            creditsDrawer.SetActive(false);
            so.FindProperty("_creditsDrawer").objectReferenceValue = creditsDrawer;
            y -= 52f;

            // CAMERA (Low | Normal | High | Roof) + "[C] switches view" (NO controller Y badge!)
            MakeSectionHeader(leftCol, "Hdr_Camera", "CAMERA", theme, new Vector2(-340, y));
            y -= 52f;
            BuildSegmentedRow(leftCol, "CameraSeg", new[] { "Low", "Normal", "High", "Roof" }, new Vector2(0, y), new Vector2(660, 50), theme, out Button[] camBtns, out UIImage[] camBgs, out TMP_Text[] camLbls);
            WireButtonArray(so, "_cameraButtons", camBtns);
            WireImageArray(so, "_cameraButtonBgs", camBgs);
            WireTextArray(so, "_cameraButtonLabels", camLbls);
            y -= 44f;
            TMP_Text camHint = MakeText(leftCol, "CameraHint", "In a race,  [ C ]  switches view.", theme.ChakraPetchMediumFont, 18, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            PlaceRect(camHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-50, y), new Vector2(560, 32));
            y -= 48f;

            // GRAPHICS
            MakeSectionHeader(leftCol, "Hdr_Graphics", "GRAPHICS", theme, new Vector2(-340, y));
            y -= 52f;

            BuildOffOnRow(leftCol, "SkyHdri", "SKY LIGHTING (HDRI)", y, theme, out Button skyOff, out UIImage skyOffBg, out Button skyOn, out UIImage skyOnBg);
            so.FindProperty("_skyOffBtn").objectReferenceValue = skyOff;
            so.FindProperty("_skyOnBtn").objectReferenceValue = skyOn;
            so.FindProperty("_skyOffBg").objectReferenceValue = skyOffBg;
            so.FindProperty("_skyOnBg").objectReferenceValue = skyOnBg;
            y -= 42f;
            TMP_Text gpuSub = MakeText(leftCol, "GpuSubtext", "Real-sky light and reflections.", theme.ChakraPetchMediumFont, 15, new Color32(0xE6, 0xD5, 0xB8, 0xBB), TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            PlaceRect(gpuSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, y), new Vector2(660, 34));
            so.FindProperty("_gpuSubtext").objectReferenceValue = gpuSub;
            y -= 48f;

            BuildOffOnRow(leftCol, "MotionBlur", "MOTION BLUR", y, theme, out Button blurOff, out UIImage blurOffBg, out Button blurOn, out UIImage blurOnBg);
            so.FindProperty("_blurOffBtn").objectReferenceValue = blurOff;
            so.FindProperty("_blurOnBtn").objectReferenceValue = blurOn;
            so.FindProperty("_blurOffBg").objectReferenceValue = blurOffBg;
            so.FindProperty("_blurOnBg").objectReferenceValue = blurOnBg;
            y -= 38f;
            TMP_Text blurSub = MakeText(leftCol, "BlurSubtext", "Speed streaks; your scooty stays sharp.", theme.ChakraPetchMediumFont, 15, new Color32(0xE6, 0xD5, 0xB8, 0xBB), TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            PlaceRect(blurSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, y), new Vector2(660, 28));
            y -= 46f;

            BuildOffOnRow(leftCol, "ShowFps", "SHOW FRAME RATE", y, theme, out Button fpsOff, out UIImage fpsOffBg, out Button fpsOn, out UIImage fpsOnBg);
            so.FindProperty("_fpsOffBtn").objectReferenceValue = fpsOff;
            so.FindProperty("_fpsOnBtn").objectReferenceValue = fpsOn;
            so.FindProperty("_fpsOffBg").objectReferenceValue = fpsOffBg;
            so.FindProperty("_fpsOnBg").objectReferenceValue = fpsOnBg;

            // DONE button (full width at bottom-left)
            GameObject doneGo = MakePanel(leftCol, "Btn_Done", theme.ButtonPrimaryGold, new Vector2(660, 74));
            PlaceRect(doneGo.GetComponent<RectTransform>(), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 44), new Vector2(660, 74));
            UIImage doneImg = doneGo.GetComponent<UIImage>();
            doneImg.raycastTarget = true;
            Button doneBtn = doneGo.AddComponent<Button>();
            TMP_Text doneLbl = MakeText(doneGo.transform, "Label", "DONE", theme.Exo2ItalicFont, 32, theme.WarmSandCream, TextAlignmentOptions.Center, FontStyles.Bold | FontStyles.Italic);
            Stretch(doneLbl.rectTransform, 0, 0);
            so.FindProperty("_doneButton").objectReferenceValue = doneBtn;

            // === RIGHT COLUMN ===
            float ry = 350f;
            MakeSectionHeader(rightCol, "Hdr_Controls", "CONTROLS", theme, new Vector2(-360, ry));
            ry -= 58f;

            // 2-Tab Switcher ONLY: Keyboard | Touch (NO Controller tab!)
            BuildSegmentedRow(rightCol, "ControlsTabs", new[] { "Keyboard", "Touch" }, new Vector2(0, ry), new Vector2(700, 56), theme, out Button[] tabBtns, out UIImage[] tabBgs, out _);
            so.FindProperty("_tabKeyboardBtn").objectReferenceValue = tabBtns[0];
            so.FindProperty("_tabTouchBtn").objectReferenceValue = tabBtns[1];
            so.FindProperty("_tabKeyboardBg").objectReferenceValue = tabBgs[0];
            so.FindProperty("_tabTouchBg").objectReferenceValue = tabBgs[1];

            // Keyboard Tab Content (exact Image 2 rows)
            RectTransform kbContent = MakeEmpty(rightCol, "KeyboardTabContent", new Vector2(0, -45), new Vector2(700, 620));
            so.FindProperty("_keyboardTabContent").objectReferenceValue = kbContent.gameObject;
            string[,] kbRows =
            {
                { "Accelerate", "↑  or  W" },
                { "Brake / reverse", "↓  or  S" },
                { "Steer", "←  →  or  A  D" },
                { "Nitro", "Space  or  N" },
                { "Drift (hold)", "Shift" },
                { "Fire (hold)", "F" },
                { "Look behind (hold)", "B" },
                { "Horn", "H" },
                { "Camera", "C" },
                { "Back on the road", "R" },
                { "Pause", "P  or  Esc" },
                { "Mute", "M" },
                { "Next song", "Q" },
                { "Start / next race", "Enter" },
                { "Chat (online)", "T  or  Enter  in a race" },
                { "Mic on / off (online)", "V" }
            };
            float ky = 290f;
            for (int i = 0; i < kbRows.GetLength(0); i++)
            {
                TMP_Text action = MakeText(kbContent, $"KbAct_{i}", kbRows[i, 0], theme.Exo2BoldFont, 18, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
                PlaceRect(action.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-190, ky), new Vector2(280, 32));

                GameObject keyBox = MakePanel(kbContent, $"KbKey_{i}", theme.AngledPanelNeutral, new Vector2(270, 30));
                PlaceRect(keyBox.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(110, ky), new Vector2(270, 30));
                TMP_Text keyLbl = MakeText(keyBox.transform, "KeyText", kbRows[i, 1], theme.ChakraPetchBoldFont, 16, theme.ElectricCyan, TextAlignmentOptions.Center, FontStyles.Bold);
                Stretch(keyLbl.rectTransform, 6, 2);
                ky -= 36.5f;
            }

            // Touch Tab Content (exact Image 1 rows)
            RectTransform touchContent = MakeEmpty(rightCol, "TouchTabContent", new Vector2(0, -45), new Vector2(700, 620));
            so.FindProperty("_touchTabContent").objectReferenceValue = touchContent.gameObject;
            float ty = 250f;

            TMP_Text drvLbl = MakeText(touchContent, "Lbl_Driving", "DRIVING", theme.Exo2BoldFont, 20, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(drvLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-245, ty), new Vector2(180, 44));
            BuildSegmentedRow(touchContent, "DrivingSeg", new[] { "Arrows + GAS", "Auto-gas", "Tilt" }, new Vector2(110, ty), new Vector2(460, 48), theme, out Button[] drvBtns, out UIImage[] drvBgs, out _);
            WireButtonArray(so, "_drivingModeButtons", drvBtns);
            WireImageArray(so, "_drivingModeBgs", drvBgs);
            ty -= 46f;

            TMP_Text drvHint = MakeText(touchContent, "DrivingHint", "◄ ► steer on the left. GAS and BRAKE on the right.", theme.ChakraPetchMediumFont, 16, new Color32(0xE6, 0xD5, 0xB8, 0xCC), TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
            PlaceRect(drvHint.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, ty), new Vector2(680, 32));
            so.FindProperty("_drivingHintText").objectReferenceValue = drvHint;
            ty -= 62f;

            TMP_Text szLbl = MakeText(touchContent, "Lbl_Size", "SIZE", theme.Exo2BoldFont, 20, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(szLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-245, ty), new Vector2(180, 44));
            BuildSegmentedRow(touchContent, "SizeSeg", new[] { "S", "M", "L" }, new Vector2(110, ty), new Vector2(460, 48), theme, out Button[] szBtns, out UIImage[] szBgs, out _);
            WireButtonArray(so, "_touchSizeButtons", szBtns);
            WireImageArray(so, "_touchSizeBgs", szBgs);
            ty -= 72f;

            TMP_Text opLbl = MakeText(touchContent, "Lbl_Opacity", "OPACITY", theme.Exo2BoldFont, 20, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(opLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-245, ty), new Vector2(180, 44));
            BuildSegmentedRow(touchContent, "OpacitySeg", new[] { "25%", "40%", "60%", "80%" }, new Vector2(110, ty), new Vector2(460, 48), theme, out Button[] opBtns, out UIImage[] opBgs, out _);
            WireButtonArray(so, "_touchOpacityButtons", opBtns);
            WireImageArray(so, "_touchOpacityBgs", opBgs);
            ty -= 72f;

            TMP_Text lhLbl = MakeText(touchContent, "Lbl_LeftHanded", "LEFT-HANDED", theme.Exo2BoldFont, 20, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(lhLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-245, ty), new Vector2(180, 44));
            BuildSegmentedRow(touchContent, "LeftHandedSeg", new[] { "Off", "On" }, new Vector2(110, ty), new Vector2(460, 48), theme, out Button[] lhBtns, out UIImage[] lhBgs, out _);
            so.FindProperty("_leftHandedOffBtn").objectReferenceValue = lhBtns[0];
            so.FindProperty("_leftHandedOnBtn").objectReferenceValue = lhBtns[1];
            so.FindProperty("_leftHandedOffBg").objectReferenceValue = lhBgs[0];
            so.FindProperty("_leftHandedOnBg").objectReferenceValue = lhBgs[1];

            so.ApplyModifiedPropertiesWithoutUndo();

            // Save prefab
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);

            // === PHASE 3: WIRE INTO 02_KalyanLoop.unity ===
            GameObject racingCanvas = GameObject.Find("Canvas_RacingUI");
            if (racingCanvas == null) { Debug.LogError("[SettingsPanelBuilder] Canvas_RacingUI not found."); return; }
            Transform rSafe = racingCanvas.transform.Find("SafeAreaRoot");
            if (rSafe == null) rSafe = racingCanvas.transform;

            // Replace old Panel_Settings if re-running
            Transform oldSettings = rSafe.Find("Panel_Settings");
            if (oldSettings != null) Object.DestroyImmediate(oldSettings.gameObject);

            GameObject settingsInst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, rSafe);
            settingsInst.name = "Panel_Settings";
            settingsInst.SetActive(false);
            SettingsPanelUI settingsUI = settingsInst.GetComponent<SettingsPanelUI>();

            // Add clean FPS Overlay (zero-GC, top-center-left safe spot, hidden by default until toggle ON)
            Transform oldFps = rSafe.Find("FPS_Overlay");
            if (oldFps != null) Object.DestroyImmediate(oldFps.gameObject);
            GameObject fpsRoot = MakePanel(rSafe, "FPS_Overlay", theme.AngledPanelCyan, new Vector2(138, 42));
            PlaceRect(fpsRoot.GetComponent<RectTransform>(), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -32), new Vector2(138, 42));
            TMP_Text fpsTxt = MakeText(fpsRoot.transform, "FpsValue", "60 FPS", theme.ChakraPetchBoldFont, 20, theme.ElectricCyan, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(fpsTxt.rectTransform, 6, 2);
            fpsRoot.SetActive(false);

            // Add SETTINGS buttons to HomeCard & PauseCard
            EnsureSettingsButton(rSafe.Find("Panel_Home/HomeCard"), "Btn_HomeSettings", new Vector2(0, -238), new Vector2(240, 50), theme, settingsUI);
            EnsureSettingsButton(rSafe.Find("Panel_Pause/PauseCard"), "Btn_PauseSettings", new Vector2(0, -162), new Vector2(260, 50), theme, settingsUI);

            // Add lightweight URP Motion Blur Volume (enabled/disabled by GameSettingsApplier)
            GameObject volGo = GameObject.Find("GlobalVolume_Settings");
            if (volGo == null)
            {
                volGo = new GameObject("GlobalVolume_Settings");
            }
            Volume vol = volGo.GetComponent<Volume>();
            if (vol == null) vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 10f;
            vol.enabled = true;

            // Create/reuse MotionBlur VolumeProfile asset safely without needing extra asmdef
            string profilePath = "Assets/_Project/Configs/UI/SettingsMotionBlurProfile.asset";
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(profilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, profilePath);
            }
            vol.sharedProfile = profile;
            EditorUtility.SetDirty(vol);

            // Wire GameSettingsApplier onto SimulationRunner root
            SimulationRunner runner = Object.FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            ScootyView scootyView = Object.FindFirstObjectByType<ScootyView>(FindObjectsInactive.Include);
            LocalScootyInput localInput = Object.FindFirstObjectByType<LocalScootyInput>(FindObjectsInactive.Include);

            GameObject applierGo = GameObject.Find("GameSettingsApplier");
            if (applierGo == null) applierGo = new GameObject("GameSettingsApplier");
            GameSettingsApplier applier = applierGo.GetComponent<GameSettingsApplier>();
            if (applier == null) applier = applierGo.AddComponent<GameSettingsApplier>();

            SerializedObject appSo = new SerializedObject(applier);
            appSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            appSo.FindProperty("_playerScootyView").objectReferenceValue = scootyView;
            appSo.FindProperty("_localInput").objectReferenceValue = localInput;
            appSo.FindProperty("_motionBlurVolume").objectReferenceValue = vol;
            appSo.FindProperty("_fpsOverlayRoot").objectReferenceValue = fpsRoot;
            appSo.FindProperty("_fpsOverlayText").objectReferenceValue = fpsTxt;

            GameObject touchRoot = GameObject.Find("TouchControlsRoot");
            if (touchRoot != null)
            {
                CanvasGroup cg = touchRoot.GetComponent<CanvasGroup>();
                if (cg == null) cg = touchRoot.AddComponent<CanvasGroup>();
                appSo.FindProperty("_touchControlsCanvasGroup").objectReferenceValue = cg;
                appSo.FindProperty("_touchSteerCluster").objectReferenceValue = touchRoot.transform.Find("TouchSteerZone") as RectTransform;
                appSo.FindProperty("_touchForwardCluster").objectReferenceValue = touchRoot.transform.Find("Btn_Forward") as RectTransform;
                appSo.FindProperty("_touchBackDriftCluster").objectReferenceValue = touchRoot.transform.Find("Btn_BackDrift") as RectTransform;
            }
            appSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(applier);

            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            Debug.Log("[SettingsPanelBuilder] Built Panel_Settings.prefab and wired into 02_KalyanLoop.unity with GameSettingsApplier, FPS overlay, and Home/Pause Settings buttons.");
        }

        private static void EnsureSettingsButton(Transform parent, string name, Vector2 pos, Vector2 size, UIThemeConfigSO theme, SettingsPanelUI target)
        {
            if (parent == null) return;
            Transform old = parent.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);

            GameObject go = MakePanel(parent, name, theme.ButtonSecondaryCyan, size);
            PlaceRect(go.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            UIImage img = go.GetComponent<UIImage>();
            img.raycastTarget = true;
            Button btn = go.AddComponent<Button>();
            UnityEventTools.AddPersistentListener(btn.onClick, target.Open);
            TMP_Text lbl = MakeText(go.transform, "Label", "SETTINGS", theme.Exo2ItalicFont, 21, theme.WarmSandCream, TextAlignmentOptions.Center, FontStyles.Bold | FontStyles.Italic);
            Stretch(lbl.rectTransform, 6, 2);
            EditorUtility.SetDirty(go);
        }

        private static void BuildVolumeRow(Transform parent, string prefix, string label, float y, UIThemeConfigSO theme,
            out Button minusBtn, out Button plusBtn, out Button[] barBtns, out UIImage[] barImgs, out TMP_Text pctText)
        {
            TMP_Text lbl = MakeText(parent, $"Lbl_{prefix}", label, theme.Exo2BoldFont, 20, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(lbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-245, y), new Vector2(160, 44));

            GameObject mGo = MakePillButton(parent, $"Btn_{prefix}Minus", "−", new Vector2(-132, y), new Vector2(46, 46), theme.DarkCharcoal, theme.ChakraPetchBoldFont, 28, theme.WarmSandCream, out _);
            minusBtn = mGo.GetComponent<Button>();

            barBtns = new Button[10];
            barImgs = new UIImage[10];
            float startX = -82f;
            for (int i = 0; i < 10; i++)
            {
                float h = Mathf.Lerp(14f, 40f, i / 9f);
                float bx = startX + i * 24f;
                GameObject bGo = new GameObject($"Bar_{prefix}_{i}", typeof(RectTransform), typeof(UIImage), typeof(Button));
                bGo.transform.SetParent(parent, false);
                PlaceRect(bGo.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(bx, y - 20f + h * 0.5f), new Vector2(18f, h));
                UIImage bi = bGo.GetComponent<UIImage>();
                bi.sprite = theme.BarFillWhite;
                bi.color = theme.MetallicGold;
                barImgs[i] = bi;
                barBtns[i] = bGo.GetComponent<Button>();
            }

            GameObject pGo = MakePillButton(parent, $"Btn_{prefix}Plus", "+", new Vector2(168, y), new Vector2(46, 46), theme.DarkCharcoal, theme.ChakraPetchBoldFont, 28, theme.WarmSandCream, out _);
            plusBtn = pGo.GetComponent<Button>();

            pctText = MakeText(parent, $"Txt_{prefix}Pct", "80%", theme.ChakraPetchBoldFont, 22, theme.WarmSandCream, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            PlaceRect(pctText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(265, y), new Vector2(90, 44));
        }

        private static void BuildSegmentedRow(Transform parent, string name, string[] options, Vector2 pos, Vector2 size, UIThemeConfigSO theme,
            out Button[] btns, out UIImage[] bgs, out TMP_Text[] lbls)
        {
            GameObject wrap = MakePanel(parent, name, theme.AngledPanelNeutral, size);
            PlaceRect(wrap.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            float segW = (size.x - 16f) / options.Length;
            btns = new Button[options.Length];
            bgs = new UIImage[options.Length];
            lbls = new TMP_Text[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                float sx = -((options.Length - 1) * 0.5f) * segW + i * segW;
                GameObject seg = new GameObject($"Seg_{i}_{options[i]}", typeof(RectTransform), typeof(UIImage), typeof(Button));
                seg.transform.SetParent(wrap.transform, false);
                PlaceRect(seg.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(sx, 0), new Vector2(segW - 4f, size.y - 10f));
                UIImage si = seg.GetComponent<UIImage>();
                si.sprite = theme.BarFillWhite;
                si.color = theme.DarkCharcoal;
                bgs[i] = si;
                btns[i] = seg.GetComponent<Button>();
                lbls[i] = MakeText(seg.transform, "Lbl", options[i], theme.Exo2BoldFont, 18, theme.WarmSandCream, TextAlignmentOptions.Center, FontStyles.Bold);
                Stretch(lbls[i].rectTransform, 4, 2);
            }
        }

        private static void BuildOffOnRow(Transform parent, string prefix, string label, float y, UIThemeConfigSO theme,
            out Button offBtn, out UIImage offBg, out Button onBtn, out UIImage onBg)
        {
            TMP_Text lbl = MakeText(parent, $"Lbl_{prefix}", label, theme.Exo2BoldFont, 19, theme.WarmSandCream, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(lbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-145, y), new Vector2(360, 42));
            BuildSegmentedRow(parent, $"{prefix}Toggle", new[] { "Off", "On" }, new Vector2(180, y), new Vector2(280, 44), theme, out Button[] btns, out UIImage[] bgs, out _);
            offBtn = btns[0]; offBg = bgs[0];
            onBtn = btns[1]; onBg = bgs[1];
        }

        private static void MakeSectionHeader(Transform parent, string name, string text, UIThemeConfigSO theme, Vector2 leftPos)
        {
            TMP_Text t = MakeText(parent, name, text, theme.Exo2BoldFont, 22, theme.MetallicGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            PlaceRect(t.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(leftPos.x + 120f, leftPos.y), new Vector2(240, 34));
        }

        private static GameObject MakePillButton(Transform parent, string name, string text, Vector2 pos, Vector2 size, Color bgCol, TMP_FontAsset font, int fontSize, Color textCol, out TMP_Text lbl)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(UIImage), typeof(Button));
            go.transform.SetParent(parent, false);
            PlaceRect(go.GetComponent<RectTransform>(), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            UIImage img = go.GetComponent<UIImage>();
            img.color = bgCol;
            lbl = MakeText(go.transform, "Lbl", text, font, fontSize, textCol, TextAlignmentOptions.Center, FontStyles.Bold);
            Stretch(lbl.rectTransform, 2, 0);
            return go;
        }

        private static GameObject MakePanel(Transform parent, string name, Sprite spr, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(UIImage));
            go.transform.SetParent(parent, false);
            go.GetComponent<RectTransform>().sizeDelta = size;
            UIImage img = go.GetComponent<UIImage>();
            img.sprite = spr;
            img.type = UIImage.Type.Sliced;
            img.raycastTarget = false;
            return go;
        }

        private static RectTransform MakeEmpty(Transform parent, string name, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            PlaceRect(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
            return rt;
        }

        private static TMP_Text MakeText(Transform parent, string name, string text, TMP_FontAsset font, int size, Color col, TextAlignmentOptions align, FontStyles style)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
            t.text = text;
            t.font = font;
            t.fontSize = size;
            t.color = col;
            t.alignment = align;
            t.fontStyle = style;
            t.raycastTarget = false;
            return t;
        }

        private static void PlaceRect(RectTransform rt, Vector2 min, Vector2 max, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = min; rt.anchorMax = max; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos; rt.sizeDelta = size;
        }

        private static void Stretch(RectTransform rt, float padX, float padY)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, padY); rt.offsetMax = new Vector2(-padX, -padY);
        }

        private static void WireButtonArray(SerializedObject so, string propName, Button[] arr)
        {
            SerializedProperty p = so.FindProperty(propName);
            p.ClearArray();
            for (int i = 0; i < arr.Length; i++) { p.InsertArrayElementAtIndex(i); p.GetArrayElementAtIndex(i).objectReferenceValue = arr[i]; }
        }

        private static void WireImageArray(SerializedObject so, string propName, UIImage[] arr)
        {
            SerializedProperty p = so.FindProperty(propName);
            p.ClearArray();
            for (int i = 0; i < arr.Length; i++) { p.InsertArrayElementAtIndex(i); p.GetArrayElementAtIndex(i).objectReferenceValue = arr[i]; }
        }

        private static void WireTextArray(SerializedObject so, string propName, TMP_Text[] arr)
        {
            SerializedProperty p = so.FindProperty(propName);
            p.ClearArray();
            for (int i = 0; i < arr.Length; i++) { p.InsertArrayElementAtIndex(i); p.GetArrayElementAtIndex(i).objectReferenceValue = arr[i]; }
        }
    }
}
