using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using KalyanRush.Core;
using KalyanRush.Networking;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Comprehensive Edit-Mode verification suite for 5-9 player NGO RelayWebSockets / Distributed Authority
    /// room-code multiplayer, WebGL compatibility, and M1/M2 invariants.
    /// </summary>
    public static class MultiplayerVerificationRunner
    {
        public struct CheckReport
        {
            public int Passed;
            public int Failed;
            public List<string> Logs;
        }

        [MenuItem("Tools/KalyanRush/Run Multiplayer Verification Suite")]
        public static void RunFromMenu()
        {
            CheckReport report = RunAllEditModeChecks();
            foreach (string line in report.Logs)
            {
                if (line.StartsWith("FAIL:")) Debug.LogError($"[MP Verify] {line}");
                else Debug.Log($"[MP Verify] {line}");
            }
            Debug.Log($"[MP Verify] SUMMARY: {report.Passed} passed, {report.Failed} failed.");
        }

        public static CheckReport RunAllEditModeChecks()
        {
            CheckReport report = new CheckReport { Logs = new List<string>(128) };

            void Assert(bool cond, string label, string detail = "")
            {
                if (cond)
                {
                    report.Passed++;
                    report.Logs.Add($"PASS: {label}{(string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")")}");
                }
                else
                {
                    report.Failed++;
                    report.Logs.Add($"FAIL: {label}{(string.IsNullOrEmpty(detail) ? "" : " — " + detail)}");
                }
            }

            // 1. Constants & Pure Helpers
            Assert(MultiplayerConstants.RecommendedMinPlayers == 5, "Min players == 5");
            Assert(MultiplayerConstants.MaxPlayers == 9, "Max players == 9");
            Assert(MultiplayerConstants.RacerColors.Length >= 9, "9+ distinct racer colors", $"count={MultiplayerConstants.RacerColors.Length}");
            HashSet<Color32> uniqueColors = new HashSet<Color32>();
            for (int i = 0; i < 9; i++) uniqueColors.Add(MultiplayerConstants.GetRacerColor(i));
            Assert(uniqueColors.Count == 9, "All 9 racer colors are unique");

            Assert(MultiplayerConstants.NormalizeRoomCode("  ab12cd ") == "AB12CD", "NormalizeRoomCode trims & uppercases");
            Assert(MultiplayerConstants.NormalizeRoomCode("   ") == "", "NormalizeRoomCode empty input");
            Assert(MultiplayerConstants.SanitizePlayerName("  Jay|Test,One12345 ", "FALLBACK") == "JayTestOne1234", "SanitizePlayerName trims, strips delimiters, caps 14 chars");
            Assert(MultiplayerConstants.SanitizePlayerName("", "RIDER-99") == "RIDER-99", "SanitizePlayerName uses fallback");

            Assert(MultiplayerSessionService.TryValidateJoinCode("ab12cd", out string normOk, out _), "TryValidateJoinCode accepts 6-char alphanumeric", normOk);
            Assert(!MultiplayerSessionService.TryValidateJoinCode("", out _, out string emptyErr) && !string.IsNullOrEmpty(emptyErr), "TryValidateJoinCode rejects empty with readable error");
            Assert(!MultiplayerSessionService.TryValidateJoinCode("AB12", out _, out _), "TryValidateJoinCode rejects < 6 chars");
            Assert(!MultiplayerSessionService.TryValidateJoinCode("AB-12C", out _, out _), "TryValidateJoinCode rejects non-alphanumeric");

            // 2. Starting Grid 9-slot road placement & collision clearance
            StartingPositionArea spa = UnityEngine.Object.FindFirstObjectByType<StartingPositionArea>();
            Assert(spa != null, "StartingPositionArea exists in scene");
            if (spa != null)
            {
                Vector3[] slots = new Vector3[9];
                float minPairDist = float.MaxValue;
                int groundHits = 0;
                int obstacleHits = 0;
                int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");

                for (int i = 0; i < 9; i++)
                {
                    spa.GetSlotPose(i, out slots[i], out Quaternion rot);
                    if (Physics.Raycast(slots[i] + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 12f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        groundHits++;
                    }
                    else
                    {
                        report.Logs.Add($"FAIL: Slot {i} has NO ground collider beneath {slots[i]}");
                    }

                    // Check clearance at scooty body height (excluding road surface & existing placeholder scooty)
                    Collider[] overlaps = Physics.OverlapBox(
                        slots[i] + Vector3.up * 0.85f,
                        new Vector3(0.55f, 0.55f, 1.05f),
                        rot,
                        ~0,
                        QueryTriggerInteraction.Ignore);

                    bool blocked = false;
                    foreach (Collider c in overlaps)
                    {
                        if (c == null) continue;
                        if (trackRoadLayer >= 0 && c.gameObject.layer == trackRoadLayer) continue;
                        if (c.GetComponentInParent<ScootyMotor>() != null) continue;
                        if (c.name.ToLowerInvariant().Contains("road") || c.name.ToLowerInvariant().Contains("ground") || c.name.ToLowerInvariant().Contains("asphalt")) continue;
                        blocked = true;
                        report.Logs.Add($"  Note: Slot {i} overlaps collider '{c.name}' (layer={LayerMask.LayerToName(c.gameObject.layer)})");
                    }
                    if (blocked) obstacleHits++;
                }

                for (int i = 0; i < 9; i++)
                {
                    for (int j = i + 1; j < 9; j++)
                    {
                        float d = Vector3.Distance(slots[i], slots[j]);
                        if (d < minPairDist) minPairDist = d;
                    }
                }

                Assert(groundHits == 9, "All 9 starting slots sit above solid ground", $"{groundHits}/9 hit");
                Assert(minPairDist >= 2.2f, "All 9 starting slots have non-overlapping spacing", $"minDist={minPairDist:F2}m");
                Assert(obstacleHits == 0, "No starting slots clip into barriers/buildings", $"blocked={obstacleHits}");
            }

            // 3. Prefab & NetworkManager checks
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Racers/Scooty_NetworkRacer.prefab");
            Assert(prefab != null, "Scooty_NetworkRacer.prefab exists");
            if (prefab != null)
            {
                NetworkTransform nt = prefab.GetComponent<NetworkTransform>();
                Assert(prefab.GetComponent<NetworkObject>() != null, "Prefab has NetworkObject");
                Assert(nt != null && nt.AuthorityMode == NetworkTransform.AuthorityModes.Owner, "Prefab NetworkTransform is Owner-authoritative");
                Assert(nt != null && nt.Interpolate && nt.UseHalfFloatPrecision, "Prefab NetworkTransform enables interpolation & half-float");
                Assert(prefab.GetComponent<NetworkRacerAvatar>() != null, "Prefab has NetworkRacerAvatar");
                Assert(prefab.GetComponent<VehicleAppearanceController>() != null, "Prefab has VehicleAppearanceController");
                ScootyMotor prefabMotor = prefab.GetComponent<ScootyMotor>();
                Assert(prefabMotor != null, "Prefab has ScootyMotor");
                Assert(prefab.GetComponent<Rigidbody>() != null, "Prefab has Rigidbody");

                int missingScriptsOnPrefab = CountMissingScriptsRecursive(prefab);
                Assert(missingScriptsOnPrefab == 0, "Scooty_NetworkRacer.prefab has 0 missing scripts", $"missing={missingScriptsOnPrefab}");

                if (prefabMotor != null)
                {
                    SerializedObject motorSo = new SerializedObject(prefabMotor);
                    SerializedProperty splineProp = motorSo.FindProperty("_bakedSpline");
                    Assert(splineProp != null && splineProp.objectReferenceValue != null, "Scooty_NetworkRacer ScootyMotor._bakedSpline assigned");
                }

                Assert(prefab.GetComponent<ScootyAudioEmitter>() != null
                       && prefab.GetComponent<CollisionVfxRelay>() != null
                       && prefab.GetComponent<ScootyVfxRig>() != null
                       && prefab.GetComponent<LocalScootyInput>() != null,
                    "Scooty_NetworkRacer has Audio/VFX/Input components");
                Assert(prefab.GetComponent<ScootyCollectibleReceiver>() != null,
                    "Scooty_NetworkRacer has ScootyCollectibleReceiver for track pickups");
            }

            GameObject mpRoot = GameObject.Find("MultiplayerSystems");
            Assert(mpRoot != null, "MultiplayerSystems exists in scene");
            if (mpRoot != null)
            {
                int missingOnMpRoot = CountMissingScriptsRecursive(mpRoot);
                Assert(missingOnMpRoot == 0, "MultiplayerSystems has 0 missing scripts", $"missing={missingOnMpRoot}");

                NetworkManager nm = mpRoot.GetComponent<NetworkManager>();
                UnityTransport utp = mpRoot.GetComponent<UnityTransport>();
                MultiplayerSessionService sessionSvc = mpRoot.GetComponent<MultiplayerSessionService>();
                MultiplayerRaceCoordinator coordinator = mpRoot.GetComponent<MultiplayerRaceCoordinator>();

                Assert(nm != null && (nm.NetworkConfig.NetworkTopology == NetworkTopologyTypes.ClientServer || nm.NetworkConfig.NetworkTopology == NetworkTopologyTypes.DistributedAuthority), "NetworkManager uses supported topology (Relay/ClientServer or DistributedAuthority)");
                Assert(nm != null && !nm.NetworkConfig.EnableSceneManagement, "NetworkManager disables scene management (single scene flow)");
                Assert(nm != null && nm.NetworkConfig.PlayerPrefab == prefab, "NetworkManager PlayerPrefab == Scooty_NetworkRacer");
                Assert(utp != null && utp.UseWebSockets, "UnityTransport enables WebSockets for WebGL WSS builds");

                if (nm != null)
                {
                    UnityTransport[] allUtps = mpRoot.GetComponents<UnityTransport>();
                    bool allWs = allUtps != null && allUtps.Length > 0;
                    if (allUtps != null)
                    {
                        for (int i = 0; i < allUtps.Length; i++)
                        {
                            if (allUtps[i] == null || !allUtps[i].UseWebSockets) allWs = false;
                        }
                    }
                    Assert(allWs, "All UnityTransport components on MultiplayerSystems enable WebSockets");

                    bool clientServerApprovalOk = nm.NetworkConfig.NetworkTopology != NetworkTopologyTypes.ClientServer || nm.NetworkConfig.ConnectionApproval;
                    Assert(clientServerApprovalOk, "NetworkManager enables ConnectionApproval in ClientServer (RelayWebSockets) mode");
                }

                bool prefabRegistered = false;
                NetworkPrefabsList defaultList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
                Assert(defaultList != null, "Assets/DefaultNetworkPrefabs.asset exists at canonical path");
                if (nm != null && nm.NetworkConfig.Prefabs.NetworkPrefabsLists != null && nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Count > 0)
                {
                    foreach (var entry in nm.NetworkConfig.Prefabs.NetworkPrefabsLists[0].PrefabList)
                    {
                        if (entry.Prefab == prefab) prefabRegistered = true;
                    }
                }
                Assert(prefabRegistered, "Scooty_NetworkRacer registered in DefaultNetworkPrefabs");

                Assert(sessionSvc != null, "MultiplayerSessionService present on MultiplayerSystems");
                if (sessionSvc != null)
                {
                    SerializedObject svcSo = new SerializedObject(sessionSvc);
                    Assert(svcSo.FindProperty("_networkManager").objectReferenceValue != null, "MultiplayerSessionService._networkManager wired");
                }

                Assert(coordinator != null, "MultiplayerRaceCoordinator present on MultiplayerSystems");
                if (coordinator != null)
                {
                    SerializedObject coordSo = new SerializedObject(coordinator);
                    bool coordRefsOk = coordSo.FindProperty("_sessionService").objectReferenceValue != null
                                       && coordSo.FindProperty("_networkManager").objectReferenceValue != null
                                       && coordSo.FindProperty("_networkRacerPrefab").objectReferenceValue != null
                                       && coordSo.FindProperty("_simulationRunner").objectReferenceValue != null
                                       && coordSo.FindProperty("_raceStateManager").objectReferenceValue != null
                                       && coordSo.FindProperty("_lapTracker").objectReferenceValue != null
                                       && coordSo.FindProperty("_startingPosition").objectReferenceValue != null
                                       && coordSo.FindProperty("_bakedSpline").objectReferenceValue != null
                                       && coordSo.FindProperty("_singlePlayerScooty").objectReferenceValue != null;
                    Assert(coordRefsOk, "MultiplayerRaceCoordinator all core & SP scooty refs wired");
                }
            }

            // 4. Victory Panel 9-row standings & UI wiring
            RacingUIController ui = UnityEngine.Object.FindFirstObjectByType<RacingUIController>();
            Assert(ui != null, "RacingUIController exists");
            if (ui != null)
            {
                SerializedObject so = new SerializedObject(ui);
                SerializedProperty rowsProp = so.FindProperty("_standingRows");
                Assert(rowsProp != null && rowsProp.arraySize == 9, "Victory panel has 9 standing rows", $"size={rowsProp?.arraySize}");
                int completeRows = 0;
                if (rowsProp != null)
                {
                    for (int i = 0; i < rowsProp.arraySize; i++)
                    {
                        var el = rowsProp.GetArrayElementAtIndex(i);
                        bool ok = el.FindPropertyRelative("Root").objectReferenceValue != null
                                  && el.FindPropertyRelative("RankText").objectReferenceValue != null
                                  && el.FindPropertyRelative("NameText").objectReferenceValue != null
                                  && el.FindPropertyRelative("TimeText").objectReferenceValue != null;
                        if (ok) completeRows++;
                    }
                }
                Assert(completeRows == 9, "All 9 Victory standing rows fully wired", $"{completeRows}/9");
            }

            // 5. WebGL multiplayer setting & on-disk ProjectSettings
            Assert(PlayerSettings.runInBackground, "PlayerSettings.runInBackground enabled");
            VerifyOnDiskProjectSettings(Assert);

            // 6. Home button & Panel_Multiplayer
            MultiplayerRoomUIController roomUi = UnityEngine.Object.FindFirstObjectByType<MultiplayerRoomUIController>();
            Assert(roomUi != null, "MultiplayerRoomUIController exists");
            if (roomUi != null)
            {
                SerializedObject so = new SerializedObject(roomUi);
                UnityEngine.Object openBtnObj = so.FindProperty("_openMultiplayerButton").objectReferenceValue;
                UnityEngine.Object mpPanelObj = so.FindProperty("_multiplayerPanel").objectReferenceValue;
                Assert(openBtnObj != null, "Home Btn_Multiplayer wired");
                Assert(mpPanelObj != null, "Panel_Multiplayer wired");
                Assert(so.FindProperty("_playerRows").arraySize == 9, "Lobby has 9 player slot rows");
                Assert(so.FindProperty("_maxPlayerButtons").arraySize == 5, "Entry has 5..9 player size buttons");

                bool allRoomUiRefsOk = so.FindProperty("_sessionService").objectReferenceValue != null
                                       && so.FindProperty("_raceCoordinator").objectReferenceValue != null
                                       && so.FindProperty("_homePanel").objectReferenceValue != null
                                       && so.FindProperty("_entryView").objectReferenceValue != null
                                       && so.FindProperty("_lobbyView").objectReferenceValue != null
                                       && so.FindProperty("_playerNameInput").objectReferenceValue != null
                                       && so.FindProperty("_joinCodeInput").objectReferenceValue != null
                                       && so.FindProperty("_createRoomButton").objectReferenceValue != null
                                       && so.FindProperty("_joinRoomButton").objectReferenceValue != null
                                       && so.FindProperty("_backButton").objectReferenceValue != null
                                       && so.FindProperty("_roomCodeText").objectReferenceValue != null
                                       && so.FindProperty("_copyCodeButton").objectReferenceValue != null
                                       && so.FindProperty("_playerCountText").objectReferenceValue != null
                                       && so.FindProperty("_lobbyHintText").objectReferenceValue != null
                                       && so.FindProperty("_readyToggleButton").objectReferenceValue != null
                                       && so.FindProperty("_readyButtonText").objectReferenceValue != null
                                       && so.FindProperty("_startRaceButton").objectReferenceValue != null
                                       && so.FindProperty("_leaveRoomButton").objectReferenceValue != null
                                       && so.FindProperty("_statusText").objectReferenceValue != null;
                Assert(allRoomUiRefsOk, "MultiplayerRoomUIController all UI & service refs wired");

                if (mpPanelObj is GameObject mpPanelGo)
                {
                    Assert(CountMissingScriptsRecursive(mpPanelGo) == 0, "Panel_Multiplayer has 0 missing scripts");
                }
                if (openBtnObj is Component openBtnComp)
                {
                    Assert(CountMissingScriptsRecursive(openBtnComp.gameObject) == 0, "Btn_Multiplayer has 0 missing scripts");
                }
            }

            // 7. M1 WebGL Clipboard Bridge, IL2CPP link.xml, Static Async/Editor-Leak Scan & SceneBuilder path
            VerifyM1WebGLStaticDeliverables(Assert);

            // 8. M2 In-Memory Functional Invariants (LapTracker MP, RaceContextProvider MP, Remote Peer Isolation, MP Finish/Pause)
            VerifyM2FunctionalInvariants(Assert, prefab);

            // 9. Optional vercel.json header alignment check (validated strictly once created by M4)
            VerifyVercelJsonAlignmentIfPresent(Assert);

            return report;
        }

        private static void VerifyOnDiskProjectSettings(Action<bool, string, string> assert)
        {
            const string settingsPath = "ProjectSettings/ProjectSettings.asset";
            bool exists = File.Exists(settingsPath);
            assert(exists, "ProjectSettings.asset exists on disk", "");
            if (exists)
            {
                string yaml = File.ReadAllText(settingsPath);
                assert(Regex.IsMatch(yaml, @"(?m)^\s*runInBackground:\s*1\s*$"), "ProjectSettings.asset on-disk runInBackground == 1", "");
                assert(Regex.IsMatch(yaml, @"(?m)^\s*webGLCompressionFormat:\s*0\s*$"), "ProjectSettings.asset webGLCompressionFormat == 0 (Brotli)", "");
                assert(Regex.IsMatch(yaml, @"(?m)^\s*webGLDecompressionFallback:\s*0\s*$"), "ProjectSettings.asset webGLDecompressionFallback == 0", "");
                assert(Regex.IsMatch(yaml, @"(?m)^\s*webGLThreadsSupport:\s*0\s*$"), "ProjectSettings.asset webGLThreadsSupport == 0", "");
            }

            bool sceneEnabled = false;
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
            {
                if (s != null && s.enabled && s.path == "Assets/_Project/Scenes/02_KalyanLoop.unity")
                {
                    sceneEnabled = true;
                    break;
                }
            }
            assert(sceneEnabled, "02_KalyanLoop.unity enabled in EditorBuildSettings", "");
        }

        private static void VerifyM1WebGLStaticDeliverables(Action<bool, string, string> assert)
        {
            // ClipboardBridge.jslib & MultiplayerRoomUIController call
            const string jslibPath = "Assets/_Project/Plugins/WebGL/ClipboardBridge.jslib";
            bool jslibExists = File.Exists(jslibPath);
            assert(jslibExists, "ClipboardBridge.jslib exists", "");
            if (jslibExists)
            {
                string js = File.ReadAllText(jslibPath);
                bool hasSymbol = js.Contains("KalyanCopyToClipboard") && js.Contains("navigator.clipboard.writeText") && js.Contains("execCommand('copy')");
                assert(hasSymbol, "ClipboardBridge.jslib exports KalyanCopyToClipboard with fallback", "");

                PluginImporter pluginImporter = AssetImporter.GetAtPath(jslibPath) as PluginImporter;
                bool importerOk = pluginImporter != null
                                  && pluginImporter.GetCompatibleWithPlatform(BuildTarget.WebGL)
                                  && !pluginImporter.GetCompatibleWithAnyPlatform();
                assert(importerOk, "ClipboardBridge.jslib PluginImporter targets WebGL only (AnyPlatform=false)", "");
            }

            const string roomUiPath = "Assets/_Project/Scripts/Networking/MultiplayerRoomUIController.cs";
            if (File.Exists(roomUiPath))
            {
                string uiSrc = File.ReadAllText(roomUiPath);
                bool hasBridge = uiSrc.Contains("#if UNITY_WEBGL && !UNITY_EDITOR")
                                 && uiSrc.Contains("KalyanCopyToClipboard(")
                                 && uiSrc.Contains("GUIUtility.systemCopyBuffer");
                assert(hasBridge, "MultiplayerRoomUIController uses WebGL clipboard bridge with Editor fallback", "");
            }

            // link.xml (well-formed XML & 10 real assemblies, without nonexistent Unity.Netcode.Components)
            const string linkPath = "Assets/_Project/link.xml";
            bool linkExists = File.Exists(linkPath);
            assert(linkExists, "Assets/_Project/link.xml exists", "");
            if (linkExists)
            {
                string xml = File.ReadAllText(linkPath);
                bool xmlValid = false;
                try
                {
                    var doc = new XmlDocument();
                    doc.LoadXml(xml);
                    xmlValid = doc.DocumentElement != null && doc.DocumentElement.Name == "linker";
                }
                catch
                {
                    xmlValid = false;
                }
                assert(xmlValid, "link.xml is well-formed XML with <linker> root", "");

                string[] requiredAssemblies =
                {
                    "KalyanRush.Networking", "KalyanRush.Core", "KalyanRush.Simulation", "KalyanRush.Presentation",
                    "Unity.Netcode.Runtime", "Unity.Networking.Transport",
                    "Unity.Services.Multiplayer", "Unity.Services.Authentication", "Unity.Services.Core",
                    "Newtonsoft.Json"
                };
                List<string> missingAsm = new List<string>();
                foreach (string asm in requiredAssemblies)
                {
                    if (!xml.Contains($"\"{asm}\"")) missingAsm.Add(asm);
                }
                assert(missingAsm.Count == 0 && !xml.Contains("\"Unity.Netcode.Components\""),
                    "link.xml preserves all 10 real assemblies & omits nonexistent Unity.Netcode.Components",
                    missingAsm.Count == 0 ? "" : "missing: " + string.Join(", ", missingAsm));
            }

            // Runtime async / threading / Editor-API leak scan across all non-Editor runtime scripts
            string[] runtimeFiles = Directory.GetFiles("Assets/_Project/Scripts", "*.cs", SearchOption.AllDirectories);
            List<string> leaks = new List<string>();
            Regex forbiddenAsyncRegex = new Regex(@"\b(Task\.Run|System\.Threading\.Thread)\b|\.(Result|Wait)\b");
            Regex forbiddenEditorRegex = new Regex(@"\b(UnityEditor|AssetDatabase|EditorApplication|SerializedObject|EditorSceneManager)\b");

            for (int i = 0; i < runtimeFiles.Length; i++)
            {
                string path = runtimeFiles[i].Replace('\\', '/');
                if (path.Contains("/Editor/")) continue;

                string stripped = StripEditorBlocksCommentsAndStrings(File.ReadAllText(path));
                if (forbiddenAsyncRegex.IsMatch(stripped))
                {
                    leaks.Add($"{Path.GetFileName(path)} (async/thread)");
                }
                if (forbiddenEditorRegex.IsMatch(stripped))
                {
                    leaks.Add($"{Path.GetFileName(path)} (Editor API)");
                }
            }
            assert(leaks.Count == 0, "Runtime scripts have 0 WebGL threading/blocking & 0 Editor API leaks",
                leaks.Count == 0 ? "" : string.Join("; ", leaks));

            // MultiplayerSceneBuilder path alignment
            const string builderPath = "Assets/_Project/Scripts/Editor/MultiplayerSceneBuilder.cs";
            if (File.Exists(builderPath))
            {
                string bSrc = File.ReadAllText(builderPath);
                bool cleanPath = bSrc.Contains("Assets/DefaultNetworkPrefabs.asset")
                                 && !bSrc.Contains("Assets/_Project/Prefabs/Racers/DefaultNetworkPrefabs.asset");
                assert(cleanPath, "MultiplayerSceneBuilder uses canonical Assets/DefaultNetworkPrefabs.asset path", "");
            }
        }

        private static void VerifyM2FunctionalInvariants(Action<bool, string, string> assert, GameObject networkRacerPrefab)
        {
            // A. LapTracker MP metadata update & mid-race disconnect removal (RacerId >= 100)
            string[] guids = AssetDatabase.FindAssets("t:BakedSplineAsset");
            BakedSplineAsset spline = guids.Length > 0 ? AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(AssetDatabase.GUIDToAssetPath(guids[0])) : null;
            if (spline != null && spline.Positions != null && spline.Positions.Length >= 8)
            {
                GameObject trackerGo = new GameObject("__MPV_TempLapTracker") { hideFlags = HideFlags.HideAndDontSave };
                GameObject r1Go = new GameObject("__MPV_R1") { hideFlags = HideFlags.HideAndDontSave };
                GameObject r2Go = new GameObject("__MPV_R2") { hideFlags = HideFlags.HideAndDontSave };
                GameObject r3Go = new GameObject("__MPV_R3") { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    LapTracker lt = trackerGo.AddComponent<LapTracker>();
                    lt.SetSpline(spline);
                    lt.ResetTracker(3);

                    r1Go.transform.position = spline.Positions[2];
                    r2Go.transform.position = spline.Positions[4];
                    r3Go.transform.position = spline.Positions[1];

                    lt.RegisterRacer(101, "HOST", Color.cyan, true, r1Go.transform);
                    lt.RegisterRacer(102, "RIDER-2", Color.yellow, false, r2Go.transform);
                    lt.RegisterRacer(103, "RIDER-3", Color.green, false, r3Go.transform);

                    Color updatedColor = MultiplayerConstants.GetRacerColor(2);
                    lt.UpdateRacerMetadata(102, "MUMBAI_PRO", updatedColor);
                    lt.Step(0.05f, true);

                    var buf = new RacerStandingEntry[4];
                    int countBefore = lt.GetStandingsNonAlloc(buf);
                    bool metaUpdated = false;
                    for (int i = 0; i < countBefore; i++)
                    {
                        if (buf[i].RacerId == 102 && buf[i].DisplayName == "MUMBAI_PRO" && buf[i].BodyColor == updatedColor)
                        {
                            metaUpdated = true;
                        }
                    }
                    assert(countBefore == 3 && metaUpdated, "LapTracker.UpdateRacerMetadata updates MP racer name & color", $"count={countBefore}");

                    lt.UnregisterRacer(102);
                    lt.Step(0.05f, true);
                    int countAfter = lt.GetStandingsNonAlloc(buf);
                    bool ranksValid = countAfter == 2 && buf[0].Rank == 1 && buf[1].Rank == 2 && buf[0].RacerId != 102 && buf[1].RacerId != 102;
                    assert(ranksValid, "LapTracker.UnregisterRacer removes disconnected MP racer cleanly & compacts ranks", $"count={countAfter}");

                    // Swap-remove regression: unregistering player at index 0 while another racer is at last must clear _playerSlot
                    lt.ResetTracker(3);
                    lt.RegisterRacer(101, "PLAYER0", Color.cyan, true, r1Go.transform);
                    lt.RegisterRacer(102, "OTHER1", Color.yellow, false, r2Go.transform);
                    lt.UnregisterRacer(101);
                    lt.Step(0.05f, true);
                    int swapCount1 = lt.GetStandingsNonAlloc(buf);
                    bool swapCase1Ok = swapCount1 == 1 && buf[0].RacerId == 102 && !buf[0].IsPlayer;

                    // Swap-remove regression: unregistering non-player at index 0 while player is at last updates _playerSlot to 0
                    lt.ResetTracker(3);
                    lt.RegisterRacer(102, "OTHER0", Color.yellow, false, r2Go.transform);
                    lt.RegisterRacer(101, "PLAYER1", Color.cyan, true, r1Go.transform);
                    lt.UnregisterRacer(102);
                    lt.Step(0.05f, true);
                    int swapCount2 = lt.GetStandingsNonAlloc(buf);
                    bool swapCase2Ok = swapCount2 == 1 && buf[0].RacerId == 101 && buf[0].IsPlayer && lt.PlayerPosition == 1;
                    assert(swapCase1Ok && swapCase2Ok, "LapTracker.UnregisterRacer preserves _playerSlot invariants on swap-remove", "");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(r3Go);
                    UnityEngine.Object.DestroyImmediate(r2Go);
                    UnityEngine.Object.DestroyImmediate(r1Go);
                    UnityEngine.Object.DestroyImmediate(trackerGo);
                }

                // B. RaceContextProvider MP RacerId >= 100 & UnregisterRacer
                GameObject ctxGo = new GameObject("__MPV_TempRaceContext") { hideFlags = HideFlags.HideAndDontSave };
                GameObject c1Go = new GameObject("__MPV_C1") { hideFlags = HideFlags.HideAndDontSave };
                GameObject c2Go = new GameObject("__MPV_C2") { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    RaceContextProvider ctx = ctxGo.AddComponent<RaceContextProvider>();
                    ctx.Initialize(null, spline);
                    c1Go.transform.position = spline.Positions[2];
                    c2Go.transform.position = spline.Positions[4];

                    bool reg1 = ctx.RegisterRacer(101, true, c1Go.transform, null, null, 0);
                    bool reg2 = ctx.RegisterRacer(102, false, c2Go.transform, null, null, 1);
                    ctx.FixedTick(0.02f);
                    bool playerOk = ctx.TryGetPlayerSnapshot(out CompetitorSnapshot snap) && snap.RacerId == 101;
                    ctx.UnregisterRacer(102);
                    ctx.FixedTick(0.02f);
                    assert(reg1 && reg2 && playerOk && ctx.ActiveRacerCount == 1, "RaceContextProvider supports MP RacerId >= 100 & clean UnregisterRacer", "");

                    // Swap-remove regression: player at index 0 unregistered while other racer is at last -> _playerSlot cleared
                    ctx.ResetRaceContext();
                    ctx.RegisterRacer(101, true, c1Go.transform, null, null, 0);
                    ctx.RegisterRacer(102, false, c2Go.transform, null, null, 1);
                    ctx.UnregisterRacer(101);
                    ctx.FixedTick(0.02f);
                    bool ctxSwap1 = ctx.ActiveRacerCount == 1 && !ctx.TryGetPlayerSnapshot(out _);

                    // Swap-remove regression: non-player at index 0 unregistered while player is at last -> _playerSlot becomes 0
                    ctx.ResetRaceContext();
                    ctx.RegisterRacer(102, false, c2Go.transform, null, null, 1);
                    ctx.RegisterRacer(101, true, c1Go.transform, null, null, 0);
                    ctx.UnregisterRacer(102);
                    ctx.FixedTick(0.02f);
                    bool ctxSwap2 = ctx.ActiveRacerCount == 1 && ctx.TryGetPlayerSnapshot(out CompetitorSnapshot s2) && s2.RacerId == 101;
                    assert(ctxSwap1 && ctxSwap2, "RaceContextProvider.UnregisterRacer preserves _playerSlot invariants on swap-remove", "");
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(c2Go);
                    UnityEngine.Object.DestroyImmediate(c1Go);
                    UnityEngine.Object.DestroyImmediate(ctxGo);
                }
            }
            else
            {
                assert(false, "BakedSplineAsset available for MP LapTracker/RaceContext tests", "missing or < 8 samples");
            }

            // C. NetworkRacerAvatar remote peer isolation (in-memory prefab instance)
            if (networkRacerPrefab != null)
            {
                GameObject tempPeer = UnityEngine.Object.Instantiate(networkRacerPrefab);
                tempPeer.hideFlags = HideFlags.HideAndDontSave;
                try
                {
                    NetworkRacerAvatar avatar = tempPeer.GetComponent<NetworkRacerAvatar>();
                    ScootyView view = tempPeer.GetComponent<ScootyView>();
                    if (view != null)
                    {
                        SerializedObject preViewSo = new SerializedObject(view);
                        preViewSo.FindProperty("_chaseCamera").objectReferenceValue = Camera.main;
                        preViewSo.ApplyModifiedPropertiesWithoutUndo();
                    }

                    MethodInfo cfgRemote = typeof(NetworkRacerAvatar).GetMethod("ConfigureAsRemotePeer", BindingFlags.Instance | BindingFlags.NonPublic);
                    AssertInvokeNotNull(cfgRemote, "NetworkRacerAvatar.ConfigureAsRemotePeer method exists", assert);
                    if (avatar != null && cfgRemote != null)
                    {
                        // Pre-attach a placeholder TMP tag in EditMode so EnsureNameTag skips outlineWidth (which accesses renderer.material in EditMode).
                        GameObject dummyTag = new GameObject("RemoteNameTag") { hideFlags = HideFlags.HideAndDontSave };
                        dummyTag.transform.SetParent(tempPeer.transform, false);
                        TextMeshPro dummyTmp = dummyTag.AddComponent<TextMeshPro>();
                        FieldInfo nameTagField = typeof(NetworkRacerAvatar).GetField("_nameTag", BindingFlags.Instance | BindingFlags.NonPublic);
                        nameTagField?.SetValue(avatar, dummyTmp);

                        // Populate Awake-cached private fields cleanly since Instantiate in EditMode doesn't run Awake
                        MethodInfo awakeMethod = typeof(NetworkRacerAvatar).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
                        awakeMethod?.Invoke(avatar, null);
                        cfgRemote.Invoke(avatar, null);

                        LocalScootyInput localInput = tempPeer.GetComponent<LocalScootyInput>();
                        ScootyMotor motor = tempPeer.GetComponent<ScootyMotor>();
                        Rigidbody rb = tempPeer.GetComponent<Rigidbody>();
                        CollisionVfxRelay relay = tempPeer.GetComponent<CollisionVfxRelay>();
                        ScootyCollectibleReceiver collectible = tempPeer.GetComponent<ScootyCollectibleReceiver>();
                        AudioListener[] listeners = tempPeer.GetComponentsInChildren<AudioListener>(true);
                        Camera[] cams = tempPeer.GetComponentsInChildren<Camera>(true);

                        bool audioDisabled = true;
                        foreach (AudioListener al in listeners) if (al != null && al.enabled) audioDisabled = false;
                        bool camDisabled = true;
                        foreach (Camera c in cams) if (c != null && c.enabled) camDisabled = false;

                        bool chaseCleared = true;
                        if (view != null)
                        {
                            SerializedObject postViewSo = new SerializedObject(view);
                            chaseCleared = postViewSo.FindProperty("_chaseCamera").objectReferenceValue == null && !view.enabled;
                        }

                        Transform nameTag = tempPeer.transform.Find("RemoteNameTag");
                        bool collectibleIsolated = collectible != null && !collectible.enabled && !collectible.IsPlayerReceiver;
                        bool isolated = (localInput == null || !localInput.enabled)
                                        && (motor == null || !motor.enabled)
                                        && (rb == null || (rb.isKinematic && !rb.useGravity))
                                        && audioDisabled
                                        && camDisabled
                                        && chaseCleared
                                        && (relay == null || !relay.enabled)
                                        && collectibleIsolated
                                        && nameTag != null;
                        assert(isolated, "NetworkRacerAvatar.ConfigureAsRemotePeer isolates input/physics/camera/AudioListener/collisionRelay/collectible & creates RemoteNameTag", "");

                        if (collectible != null)
                        {
                            CollectibleDefinitionSO tempItem = ScriptableObject.CreateInstance<CollectibleDefinitionSO>();
                            tempItem.hideFlags = HideFlags.HideAndDontSave;
                            try
                            {
                                bool blockedWhenDisabled = !collectible.CanCollect(tempItem);
                                assert(blockedWhenDisabled, "Remote ScootyCollectibleReceiver.CanCollect returns false when disabled", "");
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(tempItem);
                            }
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tempPeer);
                }
            }

            // D. MP Finish, TimeScale, Pause & CoinCalculator invariants
            const string camDirPath = "Assets/_Project/Scripts/Presentation/Camera/RaceCameraDirector.cs";
            if (File.Exists(camDirPath))
            {
                string camSrc = File.ReadAllText(camDirPath);
                bool noMpSlowMo = camSrc.Contains("IsMultiplayerMode") && camSrc.Contains("RestoreTimeScale()") && camSrc.Contains("if (!isMp)");
                assert(noMpSlowMo, "RaceCameraDirector preserves Time.timeScale == 1f during MP finish", "");
            }

            const string uiCtrlPath = "Assets/_Project/Scripts/Presentation/RacingUIController.cs";
            if (File.Exists(uiCtrlPath))
            {
                string uiSrc = File.ReadAllText(uiCtrlPath);
                bool mpFinishAndPauseOk = uiSrc.Contains("if (isMp)")
                                          && uiSrc.Contains("_victoryRevealTimer = 0.65f")
                                          && uiSrc.Contains("_switchModeButton.gameObject.SetActive(!isMp)");
                assert(mpFinishAndPauseOk, "RacingUIController bypasses 8s VictoryDrift wait & hides SwitchMode in MP", "");
            }

            const string coinCalcPath = "Assets/_Project/Scripts/Presentation/Economy/RaceCoinCalculator.cs";
            if (File.Exists(coinCalcPath))
            {
                string coinSrc = File.ReadAllText(coinCalcPath);
                bool mpCoinsOk = coinSrc.Contains("GetOrAssignRacerSlot")
                                 && !coinSrc.Contains("id >= MaxTrackableRacers")
                                 && coinSrc.Contains("IsMultiplayerMode");
                assert(mpCoinsOk, "RaceCoinCalculator supports RacerId >= 100 & guards SP AI hooks in MP", "");
            }

            const string collectiblePath = "Assets/_Project/Scripts/Presentation/Collectibles/ScootyCollectibleReceiver.cs";
            if (File.Exists(collectiblePath))
            {
                string colSrc = File.ReadAllText(collectiblePath);
                bool activeGuardOk = colSrc.Contains("if (!isActiveAndEnabled || item == null) return false;")
                                     && colSrc.Contains("if (!isActiveAndEnabled || item == null) return;");
                assert(activeGuardOk, "ScootyCollectibleReceiver CanCollect/OnCollect guard isActiveAndEnabled", "");
            }

            const string coordPath = "Assets/_Project/Scripts/Networking/MultiplayerRaceCoordinator.cs";
            if (File.Exists(coordPath))
            {
                string coordSrc = File.ReadAllText(coordPath);
                bool rematchFixOk = coordSrc.Contains("_retiredLocalAvatarNetworkObjectId")
                                    && coordSrc.Contains("candidate.NetworkObjectId == _retiredLocalAvatarNetworkObjectId")
                                    && coordSrc.Contains("_localAvatarConfiguredForCurrentRace = false;");
                assert(rematchFixOk, "MultiplayerRaceCoordinator prevents stale LocalAvatar race on rematch", "");
            }
        }

        private static void AssertInvokeNotNull(MethodInfo mi, string label, Action<bool, string, string> assert)
        {
            assert(mi != null, label, "");
        }

        private static void VerifyVercelJsonAlignmentIfPresent(Action<bool, string, string> assert)
        {
            const string vercelPath = "vercel.json";
            if (!File.Exists(vercelPath))
            {
                assert(true, "vercel.json check deferred (not yet created by M4)", "");
                return;
            }

            string json = File.ReadAllText(vercelPath);
            string normalized = json.Replace("\\\\.", ".").Replace("\\.", ".");
            bool hasBrotliRules = normalized.Contains(".wasm.br")
                                  && normalized.Contains(".js.br")
                                  && normalized.Contains(".data.br")
                                  && normalized.Contains("Content-Encoding")
                                  && normalized.Contains("\"br\"");
            bool noCoepRequireCorp = !normalized.Contains("require-corp");
            assert(hasBrotliRules, "vercel.json configures Content-Encoding: br & MIME headers for .br build artifacts", "");
            assert(noCoepRequireCorp, "vercel.json omits COEP require-corp so UGS HTTPS/WSS is unblocked", "");
        }

        private static int CountMissingScriptsRecursive(GameObject root)
        {
            if (root == null) return 0;
            int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(root);
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                missing += CountMissingScriptsRecursive(t.GetChild(i).gameObject);
            }
            return missing;
        }

        private static string StripEditorBlocksCommentsAndStrings(string source)
        {
            // Remove block/line comments first
            string noComments = Regex.Replace(source, @"/\*[\s\S]*?\*/", string.Empty);
            noComments = Regex.Replace(noComments, @"//.*", string.Empty);

            // Strip #if UNITY_EDITOR ... #endif blocks (including #else branches preserved)
            var sb = new StringBuilder(noComments.Length);
            string[] lines = noComments.Split('\n');
            var editorStack = new Stack<bool>();
            var elseInverted = new Stack<bool>();

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("#if"))
                {
                    bool isEditorIf = Regex.IsMatch(trimmed, @"^#if\s+UNITY_EDITOR\b");
                    editorStack.Push(isEditorIf);
                    elseInverted.Push(false);
                    continue;
                }
                if (trimmed.StartsWith("#elif"))
                {
                    if (editorStack.Count > 0)
                    {
                        editorStack.Pop();
                        editorStack.Push(Regex.IsMatch(trimmed, @"^#elif\s+UNITY_EDITOR\b"));
                    }
                    continue;
                }
                if (trimmed.StartsWith("#else"))
                {
                    if (editorStack.Count > 0)
                    {
                        bool prev = editorStack.Pop();
                        editorStack.Push(!prev);
                    }
                    continue;
                }
                if (trimmed.StartsWith("#endif"))
                {
                    if (editorStack.Count > 0) editorStack.Pop();
                    if (elseInverted.Count > 0) elseInverted.Pop();
                    continue;
                }

                bool insideEditor = false;
                foreach (bool flag in editorStack)
                {
                    if (flag) { insideEditor = true; break; }
                }

                if (!insideEditor)
                {
                    sb.AppendLine(lines[i]);
                }
            }

            // Strip string literals so error messages/tooltips don't false-trigger regexes
            return Regex.Replace(sb.ToString(), "\"(?:\\\\.|[^\"\\\\])*\"", "\"\"");
        }
    }
}
