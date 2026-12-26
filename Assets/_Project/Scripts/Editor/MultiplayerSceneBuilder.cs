using System.Collections.Generic;
using KalyanRush.Core;
using KalyanRush.Networking;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Simulation;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent Editor setup utility that creates the networked scooty prefab,
    /// adds MultiplayerSystems (NGO Distributed Authority + WebSockets + Sessions),
    /// adds a MULTIPLAYER button to Panel_Home, and builds Panel_Multiplayer
    /// styled to match the existing Kalyan Rush dark-glass / gold / cyan theme.
    /// </summary>
    public static class MultiplayerSceneBuilder
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string SourceRacerPrefabPath = "Assets/_Project/Prefabs/Racers/Scooty_Placeholder.prefab";
        private const string NetworkRacerPrefabPath = "Assets/_Project/Prefabs/Racers/Scooty_NetworkRacer.prefab";
        private const string FontAssetPath = "Assets/_Project/Art/Fonts/TMP/Exo2_Italic_SDF.asset";
        private const string GoldButtonPrefabPath = "Assets/_Project/Prefabs/UI/Base/UI_ButtonPrimaryGold.prefab";
        private const string CyanButtonPrefabPath = "Assets/_Project/Prefabs/UI/Base/UI_ButtonSecondaryCyan.prefab";

        private static readonly Color CardBgColor = new Color32(0x16, 0x1A, 0x22, 0xEB);
        private static readonly Color GoldColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);
        private static readonly Color CyanColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);
        private static readonly Color CreamColor = new Color32(0xE6, 0xD5, 0xB8, 0xFF);
        private static readonly Color SlateColor = new Color32(0x2D, 0x32, 0x3A, 0xEE);
        private static readonly Color DarkTextColor = new Color32(0x14, 0x18, 0x1E, 0xFF);
        private static readonly Color DimTextColor = new Color32(0xB8, 0xB0, 0x9C, 0xFF);
        private static readonly Color RowBgColor = new Color32(0x23, 0x28, 0x32, 0xD8);

        [MenuItem("Tools/KalyanRush/Setup Multiplayer (NGO + Sessions)")]
        public static void SetupMultiplayerInActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.path != ScenePath)
            {
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            // 1. Create / update networked scooty prefab.
            GameObject netRacerPrefab = CreateOrUpdateNetworkRacerPrefab();

            // 2. Locate existing scene dependencies.
            SimulationRunner simRunner = Object.FindFirstObjectByType<SimulationRunner>();
            RaceStateManager rsm = Object.FindFirstObjectByType<RaceStateManager>();
            LapTracker lapTracker = Object.FindFirstObjectByType<LapTracker>();
            StartingPositionArea startPos = Object.FindFirstObjectByType<StartingPositionArea>();
            RacingUIController racingUi = Object.FindFirstObjectByType<RacingUIController>();
            LocalScootyInput spLocalInput = Object.FindFirstObjectByType<LocalScootyInput>();
            GameObject singlePlayerScooty = spLocalInput != null ? spLocalInput.gameObject : null;
            BakedSplineAsset bakedSpline = null;
            if (rsm != null)
            {
                SerializedObject rsmSo = new SerializedObject(rsm);
                bakedSpline = rsmSo.FindProperty("_bakedSpline").objectReferenceValue as BakedSplineAsset;
            }

            // 3. Create / update MultiplayerSystems object.
            GameObject mpRoot = GameObject.Find("MultiplayerSystems");
            if (mpRoot == null)
            {
                mpRoot = new GameObject("MultiplayerSystems");
                Undo.RegisterCreatedObjectUndo(mpRoot, "Create MultiplayerSystems");
            }

            NetworkManager netManager = GetOrAdd<NetworkManager>(mpRoot);
            UnityTransport transport = GetOrAdd<UnityTransport>(mpRoot);
            MultiplayerSessionService sessionService = GetOrAdd<MultiplayerSessionService>(mpRoot);
            MultiplayerRaceCoordinator coordinator = GetOrAdd<MultiplayerRaceCoordinator>(mpRoot);

            // WebGL builds automatically use WebSocketNetworkInterface (#if UNITY_WEBGL && !UNITY_EDITOR);
            // keep UseWebSockets enabled only for WebGL builds so Editor Play Mode matches DTLS on DistributedAuthorityTransport.
            transport.UseWebSockets = true;
            EditorUtility.SetDirty(transport);

            // Configure NetworkManager for Relay (WSS) so Editor Play Mode (WebGL target) and WebGL builds both work identically.
            if (netManager.NetworkConfig == null)
            {
                netManager.NetworkConfig = new NetworkConfig();
            }
            netManager.NetworkConfig.NetworkTransport = transport;
            netManager.NetworkConfig.NetworkTopology = NetworkTopologyTypes.ClientServer;
            netManager.NetworkConfig.EnableSceneManagement = false;
            netManager.NetworkConfig.ConnectionApproval = true;
            netManager.NetworkConfig.PlayerPrefab = netRacerPrefab;
            EditorUtility.SetDirty(netManager);

            // Register prefab in DefaultNetworkPrefabs list if present.
            RegisterPrefabInNetworkManager(netManager, netRacerPrefab);

            // Wire MultiplayerSessionService.
            SerializedObject svcSo = new SerializedObject(sessionService);
            svcSo.FindProperty("_networkManager").objectReferenceValue = netManager;
            svcSo.FindProperty("_topologyMode").enumValueIndex = (int)MultiplayerTopologyMode.RelayWebSockets;
            svcSo.FindProperty("_defaultMaxPlayers").intValue = MultiplayerConstants.DefaultMaxPlayers;
            svcSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(sessionService);

            // Wire MultiplayerRaceCoordinator.
            SerializedObject coordSo = new SerializedObject(coordinator);
            coordSo.FindProperty("_sessionService").objectReferenceValue = sessionService;
            coordSo.FindProperty("_networkManager").objectReferenceValue = netManager;
            coordSo.FindProperty("_networkRacerPrefab").objectReferenceValue = netRacerPrefab;
            coordSo.FindProperty("_simulationRunner").objectReferenceValue = simRunner;
            coordSo.FindProperty("_raceStateManager").objectReferenceValue = rsm;
            coordSo.FindProperty("_lapTracker").objectReferenceValue = lapTracker;
            coordSo.FindProperty("_startingPosition").objectReferenceValue = startPos;
            coordSo.FindProperty("_bakedSpline").objectReferenceValue = bakedSpline;
            coordSo.FindProperty("_singlePlayerScooty").objectReferenceValue = singlePlayerScooty;
            coordSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(coordinator);

            // 4. Add MULTIPLAYER button to HomeCard & build Panel_Multiplayer under SafeAreaRoot.
            if (racingUi != null)
            {
                SerializedObject uiSo = new SerializedObject(racingUi);
                GameObject homePanel = uiSo.FindProperty("_homePanel").objectReferenceValue as GameObject;
                if (homePanel != null)
                {
                    TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
                    Button openMpButton = EnsureHomeMultiplayerButton(homePanel, font);
                    BuildMultiplayerPanel(homePanel.transform.parent, homePanel, openMpButton, sessionService, coordinator, font);
                }

                EnsureVictoryNineStandingsRows(uiSo);
                uiSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(racingUi);
            }

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);
            AssetDatabase.SaveAssets();
            Debug.Log("[MultiplayerSceneBuilder] Successfully set up NGO Distributed Authority + Sessions room-code multiplayer (5-9 players) in 02_KalyanLoop.");
        }

        private static GameObject CreateOrUpdateNetworkRacerPrefab()
        {
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(NetworkRacerPrefabPath);
            if (existing == null)
            {
                if (!AssetDatabase.CopyAsset(SourceRacerPrefabPath, NetworkRacerPrefabPath))
                {
                    Debug.LogError($"[MultiplayerSceneBuilder] Failed to copy {SourceRacerPrefabPath} to {NetworkRacerPrefabPath}");
                    return null;
                }
                AssetDatabase.Refresh();
            }

            GameObject root = PrefabUtility.LoadPrefabContents(NetworkRacerPrefabPath);
            try
            {
                GetOrAdd<NetworkObject>(root);
                NetworkTransform netTransform = GetOrAdd<NetworkTransform>(root);
                netTransform.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
                netTransform.SyncScaleX = false;
                netTransform.SyncScaleY = false;
                netTransform.SyncScaleZ = false;
                netTransform.UseHalfFloatPrecision = true;
                netTransform.Interpolate = true;

                GetOrAdd<VehicleAppearanceController>(root);
                GetOrAdd<NetworkRacerAvatar>(root);
                ScootyCollectibleReceiver collectibleReceiver = GetOrAdd<ScootyCollectibleReceiver>(root);

                ScootyMotor motor = root.GetComponent<ScootyMotor>();
                if (collectibleReceiver != null && motor != null)
                {
                    SerializedObject recvSo = new SerializedObject(collectibleReceiver);
                    recvSo.FindProperty("_motor").objectReferenceValue = motor;
                    recvSo.FindProperty("_isPlayerReceiver").boolValue = true;
                    recvSo.ApplyModifiedPropertiesWithoutUndo();
                }

                BakedSplineAsset bakedSpline = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>("Assets/_Project/Configs/KalyanLoop_BakedSpline.asset");
                if (motor != null && bakedSpline != null)
                {
                    SerializedObject motorSo = new SerializedObject(motor);
                    motorSo.FindProperty("_bakedSpline").objectReferenceValue = bakedSpline;
                    motorSo.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, NetworkRacerPrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            AssetDatabase.Refresh();
            return AssetDatabase.LoadAssetAtPath<GameObject>(NetworkRacerPrefabPath);
        }

        private static void RegisterPrefabInNetworkManager(NetworkManager netManager, GameObject prefab)
        {
            if (netManager == null || prefab == null)
            {
                return;
            }

            NetworkPrefabsList list = null;
            if (netManager.NetworkConfig.Prefabs.NetworkPrefabsLists != null
                && netManager.NetworkConfig.Prefabs.NetworkPrefabsLists.Count > 0)
            {
                list = netManager.NetworkConfig.Prefabs.NetworkPrefabsLists[0];
            }

            if (list == null)
            {
                const string listPath = "Assets/DefaultNetworkPrefabs.asset";
                list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(listPath);
                if (list == null)
                {
                    list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
                    AssetDatabase.CreateAsset(list, listPath);
                }

                netManager.NetworkConfig.Prefabs.NetworkPrefabsLists.Clear();
                netManager.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
            }

            bool alreadyAdded = false;
            foreach (NetworkPrefab entry in list.PrefabList)
            {
                if (entry.Prefab == prefab)
                {
                    alreadyAdded = true;
                    break;
                }
            }

            if (!alreadyAdded)
            {
                list.Add(new NetworkPrefab { Prefab = prefab });
                EditorUtility.SetDirty(list);
            }

            EditorUtility.SetDirty(netManager);
        }

        private static Button EnsureHomeMultiplayerButton(GameObject homePanel, TMP_FontAsset font)
        {
            Transform homeCard = homePanel.transform.Find("HomeCard");
            if (homeCard == null)
            {
                Debug.LogWarning("[MultiplayerSceneBuilder] Could not find HomeCard under Panel_Home.");
                return null;
            }

            RectTransform cardRt = homeCard as RectTransform;
            if (cardRt != null && cardRt.sizeDelta.y < 648f)
            {
                cardRt.sizeDelta = new Vector2(cardRt.sizeDelta.x, 650f);
            }

            // Shift TestMode and Settings down slightly to make room for Multiplayer button.
            Transform testTr = homeCard.Find("Btn_TestMode");
            Transform settingsTr = homeCard.Find("Btn_HomeSettings");
            if (testTr is RectTransform testRt && testRt.anchoredPosition.y > -530f)
            {
                testRt.anchoredPosition = new Vector2(330f, -547f);
            }
            if (settingsTr is RectTransform settingsRt && settingsRt.anchoredPosition.y > -585f)
            {
                settingsRt.anchoredPosition = new Vector2(330f, -603f);
            }

            Transform existingBtn = homeCard.Find("Btn_Multiplayer");
            if (existingBtn != null)
            {
                return existingBtn.GetComponent<Button>();
            }

            GameObject cyanPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CyanButtonPrefabPath);
            GameObject btnGo;
            if (cyanPrefab != null)
            {
                btnGo = (GameObject)PrefabUtility.InstantiatePrefab(cyanPrefab, homeCard);
                btnGo.name = "Btn_Multiplayer";
            }
            else
            {
                btnGo = CreateSimpleButton("Btn_Multiplayer", homeCard, CyanColor, DarkTextColor, font, "MULTIPLAYER  (5-9)", 20f);
            }

            RectTransform btnRt = btnGo.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0f, 1f);
            btnRt.anchorMax = new Vector2(0f, 1f);
            btnRt.pivot = new Vector2(0.5f, 0.5f);
            btnRt.anchoredPosition = new Vector2(330f, -491f);
            btnRt.sizeDelta = new Vector2(580f, 50f);

            TMP_Text label = btnGo.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = "MULTIPLAYER  (5-9)";
                if (font != null) label.font = font;
                label.fontSize = 22f;
                label.fontStyle = FontStyles.Bold;
            }

            return btnGo.GetComponent<Button>();
        }

        private static void BuildMultiplayerPanel(
            Transform safeAreaRoot,
            GameObject homePanel,
            Button openMpButton,
            MultiplayerSessionService sessionService,
            MultiplayerRaceCoordinator coordinator,
            TMP_FontAsset font)
        {
            if (safeAreaRoot == null)
            {
                return;
            }

            Transform existing = safeAreaRoot.Find("Panel_Multiplayer");
            if (existing != null)
            {
                Object.DestroyImmediate(existing.gameObject);
            }

            GameObject panelGo = new GameObject("Panel_Multiplayer", typeof(RectTransform), typeof(Image));
            panelGo.transform.SetParent(safeAreaRoot, false);
            RectTransform panelRt = panelGo.GetComponent<RectTransform>();
            panelRt.anchorMin = Vector2.zero;
            panelRt.anchorMax = Vector2.one;
            panelRt.offsetMin = Vector2.zero;
            panelRt.offsetMax = Vector2.zero;
            panelGo.GetComponent<Image>().color = new Color32(0x09, 0x0C, 0x10, 0xB8);

            // Copy card visual sprite from HomeCard if available.
            Sprite cardSprite = null;
            Image homeCardImg = homePanel.transform.Find("HomeCard")?.GetComponent<Image>();
            if (homeCardImg != null)
            {
                cardSprite = homeCardImg.sprite;
            }

            // Central glass card
            GameObject cardGo = new GameObject("MultiplayerCard", typeof(RectTransform), typeof(Image));
            cardGo.transform.SetParent(panelGo.transform, false);
            RectTransform cardRt = cardGo.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(720f, 650f);
            Image cardImg = cardGo.GetComponent<Image>();
            if (cardSprite != null)
            {
                cardImg.sprite = cardSprite;
                cardImg.type = Image.Type.Sliced;
                cardImg.color = Color.white;
            }
            else
            {
                cardImg.color = CardBgColor;
            }

            // Title & Eyebrow
            CreateText("Eyebrow", cardGo.transform, "ONLINE ROOM  •  5-9 PLAYERS  •  JOIN BY CODE", font, 14f, CyanColor,
                new Vector2(0f, 286f), new Vector2(640f, 24f), TextAlignmentOptions.Center);
            CreateText("Title", cardGo.transform, "MULTIPLAYER LOBBY", font, 38f, GoldColor,
                new Vector2(0f, 244f), new Vector2(640f, 48f), TextAlignmentOptions.Center);

            // Shared Status Text at bottom
            TMP_Text statusText = CreateText("StatusText", cardGo.transform, "Create a room or enter a 6-character code.", font, 16f, DimTextColor,
                new Vector2(0f, -294f), new Vector2(640f, 34f), TextAlignmentOptions.Center);

            // ==================== ENTRY VIEW ====================
            GameObject entryView = new GameObject("EntryView", typeof(RectTransform));
            entryView.transform.SetParent(cardGo.transform, false);
            StretchFull(entryView.GetComponent<RectTransform>());

            CreateText("NameLabel", entryView.transform, "RIDER NAME", font, 14f, CreamColor,
                new Vector2(0f, 182f), new Vector2(600f, 22f), TextAlignmentOptions.Left);
            TMP_InputField nameInput = CreateInputField("Input_PlayerName", entryView.transform, "RIDER-101", font,
                new Vector2(0f, 144f), new Vector2(600f, 46f), 14);

            CreateText("MaxPlayersLabel", entryView.transform, "ROOM SIZE (PLAYERS)", font, 14f, CreamColor,
                new Vector2(-150f, 92f), new Vector2(300f, 22f), TextAlignmentOptions.Left);
            Button[] maxButtons = new Button[5];
            Image[] maxBgs = new Image[5];
            for (int i = 0; i < 5; i++)
            {
                int val = 5 + i;
                GameObject pill = CreateSimpleButton($"Btn_Max_{val}", entryView.transform,
                    val == 9 ? CyanColor : SlateColor, CreamColor, font, val.ToString(), 20f);
                RectTransform rt = pill.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(-246f + i * 62f, 52f);
                rt.sizeDelta = new Vector2(54f, 44f);
                maxButtons[i] = pill.GetComponent<Button>();
                maxBgs[i] = pill.GetComponent<Image>();
            }

            CreateText("LapsLabel", entryView.transform, "LAPS", font, 14f, CreamColor,
                new Vector2(180f, 92f), new Vector2(240f, 22f), TextAlignmentOptions.Left);
            int[] lapVals = { 1, 3, 5 };
            Button[] lapButtons = new Button[3];
            Image[] lapBgs = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                int lap = lapVals[i];
                GameObject pill = CreateSimpleButton($"Btn_Lap_{lap}", entryView.transform,
                    lap == 3 ? CyanColor : SlateColor, CreamColor, font, lap.ToString(), 20f);
                RectTransform rt = pill.GetComponent<RectTransform>();
                rt.anchoredPosition = new Vector2(102f + i * 76f, 52f);
                rt.sizeDelta = new Vector2(68f, 44f);
                lapButtons[i] = pill.GetComponent<Button>();
                lapBgs[i] = pill.GetComponent<Image>();
            }

            GameObject createBtnGo = CreateSimpleButton("Btn_CreateRoom", entryView.transform, GoldColor, DarkTextColor, font, "CREATE ROOM", 24f);
            RectTransform createRt = createBtnGo.GetComponent<RectTransform>();
            createRt.anchoredPosition = new Vector2(0f, -22f);
            createRt.sizeDelta = new Vector2(600f, 58f);

            CreateText("OrDivider", entryView.transform, "— OR JOIN WITH CODE —", font, 14f, DimTextColor,
                new Vector2(0f, -78f), new Vector2(600f, 24f), TextAlignmentOptions.Center);

            TMP_InputField codeInput = CreateInputField("Input_JoinCode", entryView.transform, "ENTER 6-CHAR CODE", font,
                new Vector2(-125f, -128f), new Vector2(350f, 52f), 8);
            codeInput.characterValidation = TMP_InputField.CharacterValidation.Alphanumeric;
            if (codeInput.textComponent != null)
            {
                codeInput.textComponent.alignment = TextAlignmentOptions.Center;
                codeInput.textComponent.fontSize = 24f;
            }

            GameObject joinBtnGo = CreateSimpleButton("Btn_JoinRoom", entryView.transform, CyanColor, DarkTextColor, font, "JOIN ROOM", 21f);
            RectTransform joinRt = joinBtnGo.GetComponent<RectTransform>();
            joinRt.anchoredPosition = new Vector2(180f, -128f);
            joinRt.sizeDelta = new Vector2(240f, 52f);

            GameObject backBtnGo = CreateSimpleButton("Btn_BackToHome", entryView.transform, SlateColor, CreamColor, font, "BACK TO HOME", 18f);
            RectTransform backRt = backBtnGo.GetComponent<RectTransform>();
            backRt.anchoredPosition = new Vector2(0f, -216f);
            backRt.sizeDelta = new Vector2(600f, 46f);

            // ==================== LOBBY VIEW ====================
            GameObject lobbyView = new GameObject("LobbyView", typeof(RectTransform));
            lobbyView.transform.SetParent(cardGo.transform, false);
            StretchFull(lobbyView.GetComponent<RectTransform>());
            lobbyView.SetActive(false);

            // Room Code Header Banner
            GameObject codeBanner = new GameObject("RoomCodeBanner", typeof(RectTransform), typeof(Image));
            codeBanner.transform.SetParent(lobbyView.transform, false);
            RectTransform cbRt = codeBanner.GetComponent<RectTransform>();
            cbRt.anchoredPosition = new Vector2(-68f, 178f);
            cbRt.sizeDelta = new Vector2(464f, 60f);
            codeBanner.GetComponent<Image>().color = SlateColor;

            TMP_Text roomCodeText = CreateText("RoomCodeValue", codeBanner.transform, "------", font, 34f, GoldColor,
                Vector2.zero, new Vector2(440f, 54f), TextAlignmentOptions.Center);

            GameObject copyBtnGo = CreateSimpleButton("Btn_CopyCode", lobbyView.transform, CyanColor, DarkTextColor, font, "COPY", 18f);
            RectTransform copyRt = copyBtnGo.GetComponent<RectTransform>();
            copyRt.anchoredPosition = new Vector2(236f, 178f);
            copyRt.sizeDelta = new Vector2(128f, 60f);

            TMP_Text playerCountText = CreateText("PlayerCountText", lobbyView.transform, "PLAYERS: 0 / 9", font, 16f, CyanColor,
                new Vector2(-150f, 130f), new Vector2(300f, 24f), TextAlignmentOptions.Left);
            TMP_Text lobbyHintText = CreateText("LobbyHintText", lobbyView.transform, "Share code to invite 5-9 players", font, 13f, DimTextColor,
                new Vector2(130f, 130f), new Vector2(340f, 24f), TextAlignmentOptions.Right);

            // 9 pre-allocated player slot rows in a 2-column-ish vertical list (single crisp column fits 9 at 30px height!)
            LobbyPlayerRowUI[] rows = new LobbyPlayerRowUI[MultiplayerConstants.MaxPlayers];
            for (int i = 0; i < rows.Length; i++)
            {
                float y = 94f - i * 33f;
                GameObject rowGo = new GameObject($"PlayerRow_{i + 1}", typeof(RectTransform), typeof(Image));
                rowGo.transform.SetParent(lobbyView.transform, false);
                RectTransform rowRt = rowGo.GetComponent<RectTransform>();
                rowRt.anchoredPosition = new Vector2(0f, y);
                rowRt.sizeDelta = new Vector2(600f, 29f);
                rowGo.GetComponent<Image>().color = RowBgColor;

                GameObject swatchGo = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
                swatchGo.transform.SetParent(rowGo.transform, false);
                RectTransform swatchRt = swatchGo.GetComponent<RectTransform>();
                swatchRt.anchoredPosition = new Vector2(-280f, 0f);
                swatchRt.sizeDelta = new Vector2(16f, 16f);
                Image swatchImg = swatchGo.GetComponent<Image>();
                swatchImg.color = MultiplayerConstants.GetRacerColor(i);

                TMP_Text slotTxt = CreateText("SlotNum", rowGo.transform, $"{i + 1}", font, 15f, DimTextColor,
                    new Vector2(-248f, 0f), new Vector2(30f, 24f), TextAlignmentOptions.Center);
                TMP_Text nameTxt = CreateText("PlayerName", rowGo.transform, "Open slot", font, 16f, CreamColor,
                    new Vector2(-30f, 0f), new Vector2(380f, 24f), TextAlignmentOptions.Left);
                TMP_Text statusTxt = CreateText("PlayerStatus", rowGo.transform, "---", font, 14f, DimTextColor,
                    new Vector2(236f, 0f), new Vector2(104f, 24f), TextAlignmentOptions.Right);

                rows[i] = new LobbyPlayerRowUI
                {
                    Root = rowGo,
                    ColorSwatch = swatchImg,
                    SlotText = slotTxt,
                    NameText = nameTxt,
                    StatusText = statusTxt
                };
            }

            GameObject startRaceBtnGo = CreateSimpleButton("Btn_StartMpRace", lobbyView.transform, GoldColor, DarkTextColor, font, "START RACE", 22f);
            RectTransform srRt = startRaceBtnGo.GetComponent<RectTransform>();
            srRt.anchoredPosition = new Vector2(-112f, -228f);
            srRt.sizeDelta = new Vector2(376f, 52f);

            GameObject readyBtnGo = CreateSimpleButton("Btn_ReadyToggle", lobbyView.transform, CyanColor, DarkTextColor, font, "READY UP", 20f);
            RectTransform rdRt = readyBtnGo.GetComponent<RectTransform>();
            rdRt.anchoredPosition = new Vector2(-112f, -228f);
            rdRt.sizeDelta = new Vector2(376f, 52f);
            readyBtnGo.SetActive(false);

            GameObject leaveBtnGo = CreateSimpleButton("Btn_LeaveRoom", lobbyView.transform, SlateColor, CreamColor, font, "LEAVE", 18f);
            RectTransform lvRt = leaveBtnGo.GetComponent<RectTransform>();
            lvRt.anchoredPosition = new Vector2(194f, -228f);
            lvRt.sizeDelta = new Vector2(212f, 52f);

            // Attach & wire MultiplayerRoomUIController on SafeAreaRoot or MultiplayerSystems (keep active so Awake always runs!)
            GameObject controllerHost = GameObject.Find("MultiplayerSystems") ?? panelGo;
            MultiplayerRoomUIController controller = GetOrAdd<MultiplayerRoomUIController>(controllerHost);

            SerializedObject cSo = new SerializedObject(controller);
            cSo.FindProperty("_sessionService").objectReferenceValue = sessionService;
            cSo.FindProperty("_raceCoordinator").objectReferenceValue = coordinator;
            cSo.FindProperty("_homePanel").objectReferenceValue = homePanel;
            cSo.FindProperty("_multiplayerPanel").objectReferenceValue = panelGo;
            cSo.FindProperty("_openMultiplayerButton").objectReferenceValue = openMpButton;
            cSo.FindProperty("_entryView").objectReferenceValue = entryView;
            cSo.FindProperty("_lobbyView").objectReferenceValue = lobbyView;
            cSo.FindProperty("_playerNameInput").objectReferenceValue = nameInput;
            cSo.FindProperty("_joinCodeInput").objectReferenceValue = codeInput;
            cSo.FindProperty("_createRoomButton").objectReferenceValue = createBtnGo.GetComponent<Button>();
            cSo.FindProperty("_joinRoomButton").objectReferenceValue = joinBtnGo.GetComponent<Button>();
            cSo.FindProperty("_backButton").objectReferenceValue = backBtnGo.GetComponent<Button>();
            cSo.FindProperty("_roomCodeText").objectReferenceValue = roomCodeText;
            cSo.FindProperty("_copyCodeButton").objectReferenceValue = copyBtnGo.GetComponent<Button>();
            cSo.FindProperty("_playerCountText").objectReferenceValue = playerCountText;
            cSo.FindProperty("_lobbyHintText").objectReferenceValue = lobbyHintText;
            cSo.FindProperty("_readyToggleButton").objectReferenceValue = readyBtnGo.GetComponent<Button>();
            cSo.FindProperty("_readyButtonText").objectReferenceValue = readyBtnGo.GetComponentInChildren<TMP_Text>();
            cSo.FindProperty("_startRaceButton").objectReferenceValue = startRaceBtnGo.GetComponent<Button>();
            cSo.FindProperty("_leaveRoomButton").objectReferenceValue = leaveBtnGo.GetComponent<Button>();
            cSo.FindProperty("_statusText").objectReferenceValue = statusText;

            SetObjectArray(cSo.FindProperty("_maxPlayerButtons"), maxButtons);
            SetObjectArray(cSo.FindProperty("_maxPlayerButtonBgs"), maxBgs);
            SetObjectArray(cSo.FindProperty("_lapButtons"), lapButtons);
            SetObjectArray(cSo.FindProperty("_lapButtonBgs"), lapBgs);

            SerializedProperty rowsProp = cSo.FindProperty("_playerRows");
            rowsProp.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                SerializedProperty el = rowsProp.GetArrayElementAtIndex(i);
                el.FindPropertyRelative("Root").objectReferenceValue = rows[i].Root;
                el.FindPropertyRelative("ColorSwatch").objectReferenceValue = rows[i].ColorSwatch;
                el.FindPropertyRelative("SlotText").objectReferenceValue = rows[i].SlotText;
                el.FindPropertyRelative("NameText").objectReferenceValue = rows[i].NameText;
                el.FindPropertyRelative("StatusText").objectReferenceValue = rows[i].StatusText;
            }

            cSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(controller);

            panelGo.SetActive(false);
        }

        private static void EnsureVictoryNineStandingsRows(SerializedObject uiSo)
        {
            SerializedProperty rowsProp = uiSo.FindProperty("_standingRows");
            if (rowsProp == null || rowsProp.arraySize == 0)
            {
                return;
            }

            GameObject templateRoot = rowsProp.GetArrayElementAtIndex(0).FindPropertyRelative("Root").objectReferenceValue as GameObject;
            if (templateRoot == null || templateRoot.transform.parent == null)
            {
                return;
            }

            Transform listParent = templateRoot.transform.parent;
            // Ensure template row has a LayoutElement so dynamic height scaling works cleanly.
            for (int i = 0; i < rowsProp.arraySize; i++)
            {
                GameObject r = rowsProp.GetArrayElementAtIndex(i).FindPropertyRelative("Root").objectReferenceValue as GameObject;
                if (r != null && r.GetComponent<LayoutElement>() == null)
                {
                    LayoutElement le = r.AddComponent<LayoutElement>();
                    le.preferredHeight = 45f;
                }
            }

            if (rowsProp.arraySize >= 9)
            {
                return;
            }

            // Capture relative child paths/names from row 0.
            SerializedProperty templateEl = rowsProp.GetArrayElementAtIndex(0);
            string colorPath = GetRelativePath(templateRoot.transform, (templateEl.FindPropertyRelative("ColorSwatch").objectReferenceValue as Component)?.transform);
            string rankPath = GetRelativePath(templateRoot.transform, (templateEl.FindPropertyRelative("RankText").objectReferenceValue as Component)?.transform);
            string namePath = GetRelativePath(templateRoot.transform, (templateEl.FindPropertyRelative("NameText").objectReferenceValue as Component)?.transform);
            string timePath = GetRelativePath(templateRoot.transform, (templateEl.FindPropertyRelative("TimeText").objectReferenceValue as Component)?.transform);

            for (int i = rowsProp.arraySize; i < 9; i++)
            {
                string rowName = $"StandingRow_{i + 1}";
                Transform existing = listParent.Find(rowName);
                GameObject clone = existing != null ? existing.gameObject : Object.Instantiate(templateRoot, listParent);
                clone.name = rowName;
                clone.SetActive(false);

                LayoutElement le = GetOrAdd<LayoutElement>(clone);
                le.preferredHeight = 45f;

                rowsProp.InsertArrayElementAtIndex(i);
                SerializedProperty el = rowsProp.GetArrayElementAtIndex(i);
                el.FindPropertyRelative("Root").objectReferenceValue = clone;
                el.FindPropertyRelative("Background").objectReferenceValue = clone.GetComponent<Image>();
                el.FindPropertyRelative("ColorSwatch").objectReferenceValue = FindChildComponent<Image>(clone.transform, colorPath);
                el.FindPropertyRelative("RankText").objectReferenceValue = FindChildComponent<TMP_Text>(clone.transform, rankPath);
                el.FindPropertyRelative("NameText").objectReferenceValue = FindChildComponent<TMP_Text>(clone.transform, namePath);
                el.FindPropertyRelative("TimeText").objectReferenceValue = FindChildComponent<TMP_Text>(clone.transform, timePath);
            }
        }

        private static string GetRelativePath(Transform root, Transform child)
        {
            if (root == null || child == null || child == root)
            {
                return string.Empty;
            }

            List<string> parts = new List<string>(4);
            Transform current = child;
            while (current != null && current != root)
            {
                parts.Add(current.name);
                current = current.parent;
            }

            parts.Reverse();
            return string.Join("/", parts);
        }

        private static T FindChildComponent<T>(Transform root, string relPath) where T : Component
        {
            if (root == null) return null;
            if (string.IsNullOrEmpty(relPath)) return root.GetComponent<T>();
            Transform t = root.Find(relPath);
            return t != null ? t.GetComponent<T>() : null;
        }

        private static void SetObjectArray<T>(SerializedProperty prop, T[] items) where T : Object
        {
            prop.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
            }
        }

        private static GameObject CreateSimpleButton(
            string name,
            Transform parent,
            Color bgColor,
            Color textColor,
            TMP_FontAsset font,
            string label,
            float fontSize)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.color = bgColor;

            Button btn = go.GetComponent<Button>();
            btn.targetGraphic = img;

            TMP_Text tmp = CreateText("Label", go.transform, label, font, fontSize, textColor, Vector2.zero, Vector2.zero, TextAlignmentOptions.Center);
            StretchFull(tmp.rectTransform);
            return go;
        }

        private static TMP_InputField CreateInputField(
            string name,
            Transform parent,
            string placeholder,
            TMP_FontAsset font,
            Vector2 pos,
            Vector2 size,
            int charLimit)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(TMP_InputField));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            go.GetComponent<Image>().color = SlateColor;

            GameObject area = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            area.transform.SetParent(go.transform, false);
            RectTransform areaRt = area.GetComponent<RectTransform>();
            areaRt.anchorMin = Vector2.zero;
            areaRt.anchorMax = Vector2.one;
            areaRt.offsetMin = new Vector2(14f, 4f);
            areaRt.offsetMax = new Vector2(-14f, -4f);

            TMP_Text ph = CreateText("Placeholder", area.transform, placeholder, font, 17f, DimTextColor, Vector2.zero, Vector2.zero, TextAlignmentOptions.Left);
            StretchFull(ph.rectTransform);

            TMP_Text txt = CreateText("Text", area.transform, string.Empty, font, 19f, CreamColor, Vector2.zero, Vector2.zero, TextAlignmentOptions.Left);
            StretchFull(txt.rectTransform);

            TMP_InputField field = go.GetComponent<TMP_InputField>();
            field.textViewport = areaRt;
            field.textComponent = txt;
            field.placeholder = ph;
            field.characterLimit = charLimit;
            field.fontAsset = font;
            return field;
        }

        private static TMP_Text CreateText(
            string name,
            Transform parent,
            string content,
            TMP_FontAsset font,
            float size,
            Color color,
            Vector2 pos,
            Vector2 sizeDelta,
            TextAlignmentOptions align)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = sizeDelta;

            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.text = content;
            if (font != null) tmp.font = font;
            tmp.fontSize = size;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = color;
            tmp.alignment = align;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            return tmp;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T comp = go.GetComponent<T>();
            if (comp == null)
            {
                comp = go.AddComponent<T>();
            }
            return comp;
        }
    }
}
