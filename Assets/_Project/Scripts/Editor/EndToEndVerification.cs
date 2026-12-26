using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using KalyanRush.Core;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Polish;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Read-only automated End-to-End Verification Suite covering:
    /// 1. Scene wiring audit (02_KalyanLoop.unity)
    /// 2. State machine & race loop checks (LapTracker anti-exploit, Final Lap, Finish, TestMode)
    /// 3. Game Feel & VFX safety checks (timeScale, MaterialPropertyBlock, hot-loop GC/Instantiate/LINQ)
    /// 4. UI layout safety checks (CanvasScaler, raycastTarget, 1920x1080 / 1280x720 / 2400x1080 unobstructed zones)
    /// </summary>
    public static class EndToEndVerification
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string CanvasName = "Canvas_RacingUI";
        private const int MaxParticlesBudget = 120;
        private const int ExpectedArchetypeCount = 9;
        private const int ExpectedRaceAiCount = 4;

        private static readonly string[] HotLoopFiles =
        {
            "Assets/_Project/Scripts/Presentation/GameFeelController.cs",
            "Assets/_Project/Scripts/Presentation/RacingVfxController.cs",
            "Assets/_Project/Scripts/Presentation/PooledVfxLibrary.cs",
            "Assets/_Project/Scripts/Presentation/Audio/AudioManager.cs",
            "Assets/_Project/Scripts/Presentation/Audio/ScootyAudioEmitter.cs",
            "Assets/_Project/Scripts/Presentation/VFX/VFXPoolManager.cs",
            "Assets/_Project/Scripts/Presentation/VFX/ScootyVfxRig.cs",
            "Assets/_Project/Scripts/Presentation/VFX/BoostSpeedLinesOverlay.cs",
            "Assets/_Project/Scripts/Presentation/Polish/NearMissDetector.cs",
            "Assets/_Project/Scripts/Presentation/Polish/CountdownSequencePolish.cs"
        };

        private static readonly string[] NoMaterialPropertyBlockFiles =
        {
            "Assets/_Project/Scripts/Presentation/GameFeelController.cs",
            "Assets/_Project/Scripts/Presentation/RacingVfxController.cs",
            "Assets/_Project/Scripts/Presentation/PooledVfxLibrary.cs",
            "Assets/_Project/Scripts/Presentation/VehicleAppearanceController.cs",
            "Assets/_Project/Scripts/Presentation/VFX/VFXPoolManager.cs",
            "Assets/_Project/Scripts/Presentation/VFX/ScootyVfxRig.cs",
            "Assets/_Project/Scripts/Presentation/VFX/CollisionVfxRelay.cs",
            "Assets/_Project/Scripts/Presentation/VFX/BoostSpeedLinesOverlay.cs",
            "Assets/_Project/Scripts/Presentation/Polish/NearMissDetector.cs",
            "Assets/_Project/Scripts/Presentation/Polish/CountdownSequencePolish.cs"
        };

        private static readonly string[] NoUnityUpdateLoopFiles =
        {
            "Assets/_Project/Scripts/Presentation/RaceStateManager.cs",
            "Assets/_Project/Scripts/Presentation/LapTracker.cs",
            "Assets/_Project/Scripts/Presentation/RacerFeedbackBridge.cs",
            "Assets/_Project/Scripts/Presentation/RacingVfxController.cs",
            "Assets/_Project/Scripts/Presentation/GameFeelController.cs",
            "Assets/_Project/Scripts/Presentation/RacingUIController.cs",
            "Assets/_Project/Scripts/Presentation/Audio/AudioManager.cs",
            "Assets/_Project/Scripts/Presentation/Audio/ScootyAudioEmitter.cs",
            "Assets/_Project/Scripts/Presentation/VFX/VFXPoolManager.cs",
            "Assets/_Project/Scripts/Presentation/VFX/ScootyVfxRig.cs",
            "Assets/_Project/Scripts/Presentation/VFX/BoostSpeedLinesOverlay.cs",
            "Assets/_Project/Scripts/Presentation/Polish/NearMissDetector.cs",
            "Assets/_Project/Scripts/Presentation/Polish/CountdownSequencePolish.cs"
        };

        private struct CheckResult
        {
            public bool Passed;
            public string Name;
            public string Detail;
        }

        [MenuItem("Tools/Kalyan Rush/Run E2E Verification")]
        public static void RunAllChecksMenu()
        {
            RunAllChecks();
        }

        public static bool RunAllChecks()
        {
            var results = new List<CheckResult>(48);

            // Ensure target scene is loaded read-only if needed
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.isLoaded || activeScene.path != ScenePath)
            {
                if (File.Exists(ScenePath))
                {
                    activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
            }

            // 1. Scene Wiring Audit
            RunSceneWiringChecks(results);

            // 2. State Machine & Race Loop Checks
            RunStateMachineAndLapChecks(results);

            // 3. Game Feel & VFX Safety Checks
            RunGameFeelAndVfxSafetyChecks(results);

            // 4. UI Layout Safety Checks
            RunUiLayoutSafetyChecks(results);

            int passed = 0;
            int failed = 0;
            var sb = new StringBuilder(2048);
            sb.AppendLine("=== KALYAN RUSH E2E VERIFICATION REPORT ===");

            for (int i = 0; i < results.Count; i++)
            {
                CheckResult r = results[i];
                if (r.Passed)
                {
                    passed++;
                    sb.Append("[PASS] ").AppendLine(r.Name);
                }
                else
                {
                    failed++;
                    sb.Append("[FAIL] ").Append(r.Name).Append(" -> ").AppendLine(r.Detail);
                }
            }

            sb.Append($"=== SUMMARY: {passed}/{results.Count} PASSED, {failed} FAILED ===");

            if (failed == 0)
            {
                Debug.Log(sb.ToString());
                return true;
            }

            Debug.LogError(sb.ToString());
            return false;
        }

        // ------------------------------------------------------------------
        // 1. SCENE WIRING AUDIT
        // ------------------------------------------------------------------
        private static void RunSceneWiringChecks(List<CheckResult> results)
        {
            // RaceStateManager
            RaceStateManager rsm = UnityEngine.Object.FindFirstObjectByType<RaceStateManager>();
            if (rsm == null)
            {
                Fail(results, "Scene.RaceStateManager", "RaceStateManager not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(rsm);
                CheckObjectRefs(results, "Scene.RaceStateManager.Refs", so, new[]
                {
                    "_simulationRunner", "_competitorSpawner", "_raceContext",
                    "_lapTracker", "_feedbackBridge", "_bakedSpline",
                    "_playerTransform", "_playerRigidbody", "_playerMotor", "_playerLocalInput"
                });
            }

            // LapTracker
            LapTracker lapTracker = UnityEngine.Object.FindFirstObjectByType<LapTracker>();
            if (lapTracker == null)
            {
                Fail(results, "Scene.LapTracker", "LapTracker not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(lapTracker);
                CheckObjectRefs(results, "Scene.LapTracker.Refs", so, new[] { "_bakedSpline" });
            }

            // RacerFeedbackBridge
            RacerFeedbackBridge feedbackBridge = UnityEngine.Object.FindFirstObjectByType<RacerFeedbackBridge>();
            if (feedbackBridge == null)
            {
                Fail(results, "Scene.RacerFeedbackBridge", "RacerFeedbackBridge not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(feedbackBridge);
                SerializedProperty motorProp = so.FindProperty("_playerMotor");
                if (motorProp != null && motorProp.objectReferenceValue != null)
                {
                    Pass(results, "Scene.RacerFeedbackBridge.Refs");
                }
                else
                {
                    Fail(results, "Scene.RacerFeedbackBridge.Refs", "_playerMotor reference is null or missing.");
                }
            }

            // CompetitorSpawner
            CompetitorSpawner spawner = UnityEngine.Object.FindFirstObjectByType<CompetitorSpawner>();
            if (spawner == null)
            {
                Fail(results, "Scene.CompetitorSpawner", "CompetitorSpawner not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(spawner);
                SerializedProperty countProp = so.FindProperty("_desiredCompetitorCount");
                int aiCount = countProp != null ? countProp.intValue : -1;
                if (aiCount == ExpectedRaceAiCount)
                {
                    Pass(results, "Scene.CompetitorSpawner.AiCount==4");
                }
                else
                {
                    Fail(results, "Scene.CompetitorSpawner.AiCount==4", $"Expected _desiredCompetitorCount == {ExpectedRaceAiCount}, got {aiCount}.");
                }

                SerializedProperty catalogProp = so.FindProperty("_vehicleCatalog");
                if (catalogProp != null && catalogProp.objectReferenceValue != null)
                {
                    Pass(results, "Scene.CompetitorSpawner.VehicleCatalog");
                }
                else
                {
                    Fail(results, "Scene.CompetitorSpawner.VehicleCatalog", "_vehicleCatalog is null.");
                }

                SerializedProperty poolProp = so.FindProperty("_archetypePool");
                int poolLen = poolProp != null && poolProp.isArray ? poolProp.arraySize : 0;
                int nonNull = 0;
                if (poolProp != null && poolProp.isArray)
                {
                    for (int i = 0; i < poolProp.arraySize; i++)
                    {
                        if (poolProp.GetArrayElementAtIndex(i).objectReferenceValue != null)
                        {
                            nonNull++;
                        }
                    }
                }
                if (poolLen == ExpectedArchetypeCount && nonNull == ExpectedArchetypeCount)
                {
                    Pass(results, "Scene.CompetitorSpawner.Archetypes9");
                }
                else
                {
                    Fail(results, "Scene.CompetitorSpawner.Archetypes9", $"Expected {ExpectedArchetypeCount} non-null archetypes, got {nonNull}/{poolLen}.");
                }
            }

            // PooledVfxLibrary
            PooledVfxLibrary vfxLib = UnityEngine.Object.FindFirstObjectByType<PooledVfxLibrary>();
            if (vfxLib == null)
            {
                Fail(results, "Scene.PooledVfxLibrary", "PooledVfxLibrary not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(vfxLib);
                SerializedProperty entries = so.FindProperty("_entries");
                var seenKinds = new HashSet<int>();
                var issues = new List<string>();
                if (entries != null && entries.isArray)
                {
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        SerializedProperty elem = entries.GetArrayElementAtIndex(i);
                        int kindVal = elem.FindPropertyRelative("kind").enumValueIndex;
                        ParticleSystem ps = elem.FindPropertyRelative("prefab").objectReferenceValue as ParticleSystem;
                        if (ps == null)
                        {
                            issues.Add($"Entry[{i}] kind={kindVal} has null prefab");
                            continue;
                        }
                        seenKinds.Add(kindVal);

                        ParticleSystem[] allPs = ps.GetComponentsInChildren<ParticleSystem>(true);
                        int maxSum = 0;
                        for (int p = 0; p < allPs.Length; p++)
                        {
                            int cap = allPs[p].main.maxParticles;
                            maxSum += cap;
                            if (cap > MaxParticlesBudget)
                            {
                                issues.Add($"{ps.name}/{allPs[p].name} maxParticles={cap} > {MaxParticlesBudget}");
                            }
                        }
                        if (maxSum > MaxParticlesBudget)
                        {
                            issues.Add($"{ps.name} total maxParticles={maxSum} > {MaxParticlesBudget}");
                        }
                    }
                }

                for (int k = 0; k < 5; k++)
                {
                    if (!seenKinds.Contains(k))
                    {
                        issues.Add($"Missing VfxPoolKind {(VfxPoolKind)k}");
                    }
                }

                if (issues.Count == 0)
                {
                    Pass(results, "Scene.PooledVfxLibrary.All5PrefabsAndCaps");
                }
                else
                {
                    Fail(results, "Scene.PooledVfxLibrary.All5PrefabsAndCaps", string.Join("; ", issues));
                }
            }

            // RacingVfxController
            RacingVfxController vfxCtrl = UnityEngine.Object.FindFirstObjectByType<RacingVfxController>();
            if (vfxCtrl == null)
            {
                Fail(results, "Scene.RacingVfxController", "RacingVfxController not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(vfxCtrl);
                CheckObjectRefs(results, "Scene.RacingVfxController.Refs", so, new[]
                {
                    "_simulationRunner", "_vfxLibrary", "_targetCamera", "_playerAnchor"
                });
            }

            // GameFeelController
            GameFeelController gameFeel = UnityEngine.Object.FindFirstObjectByType<GameFeelController>();
            if (gameFeel == null)
            {
                Fail(results, "Scene.GameFeelController", "GameFeelController not found in active scene.");
            }
            else
            {
                var so = new SerializedObject(gameFeel);
                CheckObjectRefs(results, "Scene.GameFeelController.Refs", so, new[]
                {
                    "_config", "_simulationRunner", "_chaseCamera", "_cameraShakePivot"
                });

                Camera cam = so.FindProperty("_chaseCamera")?.objectReferenceValue as Camera;
                Transform pivot = so.FindProperty("_cameraShakePivot")?.objectReferenceValue as Transform;
                if (cam != null && pivot != null && pivot != cam.transform)
                {
                    Pass(results, "Scene.GameFeelController.ShakePivotValid");
                }
                else
                {
                    Fail(results, "Scene.GameFeelController.ShakePivotValid", "CameraShakePivot is null or equals camera transform.");
                }
            }

            // Canvas_RacingUI & RacingUIController
            GameObject canvasGo = GameObject.Find(CanvasName);
            if (canvasGo == null)
            {
                Fail(results, "Scene.Canvas_RacingUI", $"{CanvasName} not found in active scene.");
            }
            else
            {
                RacingUIController ui = canvasGo.GetComponent<RacingUIController>();
                if (ui == null)
                {
                    Fail(results, "Scene.RacingUIController", $"RacingUIController missing on {CanvasName}.");
                }
                else
                {
                    var so = new SerializedObject(ui);
                    CheckObjectRefs(results, "Scene.RacingUIController.CriticalRefs", so, new[]
                    {
                        "_simulationRunner",
                        "_homePanel", "_hudPanel", "_pauseOverlay", "_victoryPanel",
                        "_lap1Button", "_lap3Button", "_lap5Button",
                        "_startGameButton", "_testModeButton",
                        "_pauseButton", "_resumeButton", "_restartButton",
                        "_switchModeButton", "_pauseHomeButton",
                        "_raceAgainButton", "_victoryHomeButton",
                        "_positionGroup", "_lapGroup", "_testModeBadge",
                        "_countdownGroup", "_finalLapBanner", "_wrongWayBanner"
                    });

                    SerializedProperty rows = so.FindProperty("_standingRows");
                    bool rowsOk = rows != null && rows.isArray && rows.arraySize >= 5;
                    if (rowsOk)
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            SerializedProperty elem = rows.GetArrayElementAtIndex(i);
                            if (elem.FindPropertyRelative("Root").objectReferenceValue == null ||
                                elem.FindPropertyRelative("RankText").objectReferenceValue == null ||
                                elem.FindPropertyRelative("NameText").objectReferenceValue == null ||
                                elem.FindPropertyRelative("TimeText").objectReferenceValue == null)
                            {
                                rowsOk = false;
                                break;
                            }
                        }
                    }

                    if (rowsOk)
                    {
                        Pass(results, "Scene.RacingUIController.StandingRows5");
                    }
                    else
                    {
                        Fail(results, "Scene.RacingUIController.StandingRows5", "StandingRows array missing entries or has null refs.");
                    }
                }
            }

            // AudioSystem (AudioManager + Mixer + AudioCueLibrary)
            AudioManager audioMgr = UnityEngine.Object.FindFirstObjectByType<AudioManager>(FindObjectsInactive.Include);
            if (audioMgr == null)
            {
                Fail(results, "Scene.AudioSystem.AudioManager", "AudioManager not found in active scene.");
            }
            else
            {
                var audioSo = new SerializedObject(audioMgr);
                CheckObjectRefs(results, "Scene.AudioSystem.Refs", audioSo, new[]
                {
                    "_simulationRunner", "_cueLibrary", "_audioMixer", "_listenerTarget"
                });

                AudioMixer mixer = audioSo.FindProperty("_audioMixer")?.objectReferenceValue as AudioMixer;
                if (mixer == null)
                {
                    Fail(results, "Scene.AudioSystem.MixerContract", "AudioMixer reference is null.");
                }
                else
                {
                    bool groupsOk =
                        mixer.FindMatchingGroups("Master/Music").Length > 0 &&
                        mixer.FindMatchingGroups("Master/Effects/SFX").Length > 0 &&
                        mixer.FindMatchingGroups("Master/Effects/Ambience").Length > 0;
                    bool paramsOk =
                        mixer.GetFloat("MusicVolume", out _) &&
                        mixer.GetFloat("EffectsVolume", out _) &&
                        mixer.GetFloat("MusicLowPassCutoff", out _);
                    if (groupsOk && paramsOk)
                    {
                        Pass(results, "Scene.AudioSystem.MixerContract");
                    }
                    else
                    {
                        Fail(results, "Scene.AudioSystem.MixerContract", $"groupsOk={groupsOk}, paramsOk={paramsOk}");
                    }
                }

                AudioCueLibrarySO cueLib = audioSo.FindProperty("_cueLibrary")?.objectReferenceValue as AudioCueLibrarySO;
                if (cueLib != null && cueLib.menuGrooveBgm != null && cueLib.arcadeRaceBgm != null &&
                    cueLib.urbanTrafficAmbience != null && cueLib.scootyEngineLoop != null &&
                    cueLib.windRushLoop != null && cueLib.driftScreechLoop != null &&
                    cueLib.boostIgnition != null && cueLib.boostSustainLoop != null)
                {
                    Pass(results, "Scene.AudioSystem.CueLibrary");
                }
                else
                {
                    Fail(results, "Scene.AudioSystem.CueLibrary", "AudioCueLibrarySO missing or has unassigned core clips.");
                }
            }

            // VFXPoolManager (all 10 extended entries 0..9 + <= 120 maxParticles)
            VFXPoolManager poolMgr = UnityEngine.Object.FindFirstObjectByType<VFXPoolManager>(FindObjectsInactive.Include);
            if (poolMgr == null)
            {
                Fail(results, "Scene.VFXPoolManager", "VFXPoolManager not found in active scene.");
            }
            else
            {
                var poolSo = new SerializedObject(poolMgr);
                CheckObjectRefs(results, "Scene.VFXPoolManager.Refs", poolSo, new[] { "_simulationRunner", "_coreLibrary" });

                var allKinds = new HashSet<int>();
                var vfxIssues = new List<string>();

                PooledVfxLibrary coreLibRef = poolSo.FindProperty("_coreLibrary")?.objectReferenceValue as PooledVfxLibrary;
                if (coreLibRef != null)
                {
                    var coreSo = new SerializedObject(coreLibRef);
                    SerializedProperty coreEntries = coreSo.FindProperty("_entries");
                    if (coreEntries != null && coreEntries.isArray)
                    {
                        for (int i = 0; i < coreEntries.arraySize; i++)
                        {
                            SerializedProperty elem = coreEntries.GetArrayElementAtIndex(i);
                            int kindVal = elem.FindPropertyRelative("kind").enumValueIndex;
                            ParticleSystem ps = elem.FindPropertyRelative("prefab").objectReferenceValue as ParticleSystem;
                            if (ps != null) allKinds.Add(kindVal);
                        }
                    }
                }

                SerializedProperty extEntries = poolSo.FindProperty("_extendedEntries");
                if (extEntries != null && extEntries.isArray)
                {
                    for (int i = 0; i < extEntries.arraySize; i++)
                    {
                        SerializedProperty elem = extEntries.GetArrayElementAtIndex(i);
                        int kindVal = elem.FindPropertyRelative("kind").enumValueIndex;
                        ParticleSystem ps = elem.FindPropertyRelative("prefab").objectReferenceValue as ParticleSystem;
                        if (ps == null)
                        {
                            vfxIssues.Add($"ExtendedEntry[{i}] kind={kindVal} has null prefab");
                            continue;
                        }
                        allKinds.Add(kindVal);

                        ParticleSystem[] allPs = ps.GetComponentsInChildren<ParticleSystem>(true);
                        int maxSum = 0;
                        for (int p = 0; p < allPs.Length; p++)
                        {
                            int cap = allPs[p].main.maxParticles;
                            maxSum += cap;
                            if (cap > MaxParticlesBudget)
                            {
                                vfxIssues.Add($"{ps.name}/{allPs[p].name} maxParticles={cap} > {MaxParticlesBudget}");
                            }
                        }
                        if (maxSum > MaxParticlesBudget)
                        {
                            vfxIssues.Add($"{ps.name} total maxParticles={maxSum} > {MaxParticlesBudget}");
                        }
                    }
                }

                for (int k = 0; k < 10; k++)
                {
                    if (!allKinds.Contains(k))
                    {
                        vfxIssues.Add($"Missing ExtendedVfxKind {(ExtendedVfxKind)k} ({k})");
                    }
                }

                if (vfxIssues.Count == 0)
                {
                    Pass(results, "Scene.VFXPoolManager.All10EntriesAndCaps");
                }
                else
                {
                    Fail(results, "Scene.VFXPoolManager.All10EntriesAndCaps", string.Join("; ", vfxIssues));
                }
            }

            // NearMissDetector
            NearMissDetector nearMiss = UnityEngine.Object.FindFirstObjectByType<NearMissDetector>(FindObjectsInactive.Include);
            if (nearMiss == null)
            {
                Fail(results, "Scene.NearMissDetector", "NearMissDetector not found in active scene.");
            }
            else
            {
                var nmSo = new SerializedObject(nearMiss);
                CheckObjectRefs(results, "Scene.NearMissDetector.Refs", nmSo, new[]
                {
                    "_simulationRunner", "_raceContextProvider", "_gameFeelController",
                    "_playerTransform", "_calloutCanvasGroup", "_calloutText", "_calloutRect"
                });
                Graphic nmGraphic = nmSo.FindProperty("_calloutText")?.objectReferenceValue as Graphic;
                CanvasGroup nmCg = nmSo.FindProperty("_calloutCanvasGroup")?.objectReferenceValue as CanvasGroup;
                if (nmGraphic != null && !nmGraphic.raycastTarget && nmCg != null && !nmCg.blocksRaycasts)
                {
                    Pass(results, "Scene.NearMissDetector.RaycastFalse");
                }
                else
                {
                    Fail(results, "Scene.NearMissDetector.RaycastFalse", "NearMiss callout Graphic.raycastTarget or CanvasGroup.blocksRaycasts is true or null.");
                }
            }

            // CountdownSequencePolish
            CountdownSequencePolish countdownPolish = UnityEngine.Object.FindFirstObjectByType<CountdownSequencePolish>(FindObjectsInactive.Include);
            if (countdownPolish == null)
            {
                Fail(results, "Scene.CountdownSequencePolish", "CountdownSequencePolish not found in active scene.");
            }
            else
            {
                var cdSo = new SerializedObject(countdownPolish);
                CheckObjectRefs(results, "Scene.CountdownSequencePolish.Refs", cdSo, new[] { "_simulationRunner", "_countdownText" });
            }

            // RaceResetGuard
            RaceResetGuard resetGuard = UnityEngine.Object.FindFirstObjectByType<RaceResetGuard>(FindObjectsInactive.Include);
            if (resetGuard == null)
            {
                Fail(results, "Scene.RaceResetGuard", "RaceResetGuard not found in active scene.");
            }
            else
            {
                var rgSo = new SerializedObject(resetGuard);
                CheckObjectRefs(results, "Scene.RaceResetGuard.Refs", rgSo, new[] { "_nearMissDetector" });
            }

            // UiSfxPanelBinder
            UiSfxPanelBinder uiSfxBinder = UnityEngine.Object.FindFirstObjectByType<UiSfxPanelBinder>(FindObjectsInactive.Include);
            if (uiSfxBinder == null)
            {
                Fail(results, "Scene.UiSfxPanelBinder", "UiSfxPanelBinder not found in active scene.");
            }
            else
            {
                var binderSo = new SerializedObject(uiSfxBinder);
                CheckObjectRefs(results, "Scene.UiSfxPanelBinder.Refs", binderSo, new[] { "_racingUI", "_settingsUI" });
            }

            // BoostSpeedLinesOverlay
            BoostSpeedLinesOverlay speedLines = UnityEngine.Object.FindFirstObjectByType<BoostSpeedLinesOverlay>(FindObjectsInactive.Include);
            if (speedLines == null)
            {
                Fail(results, "Scene.BoostSpeedLinesOverlay", "BoostSpeedLinesOverlay not found in active scene.");
            }
            else
            {
                var slSo = new SerializedObject(speedLines);
                CheckObjectRefs(results, "Scene.BoostSpeedLinesOverlay.Refs", slSo, new[]
                {
                    "_simulationRunner", "_speedLinesImage", "_playerMotor"
                });
                Image slImg = slSo.FindProperty("_speedLinesImage")?.objectReferenceValue as Image;
                if (slImg != null && !slImg.raycastTarget && slImg.sprite != null)
                {
                    Pass(results, "Scene.BoostSpeedLinesOverlay.RaycastFalseAndSprite");
                }
                else
                {
                    Fail(results, "Scene.BoostSpeedLinesOverlay.RaycastFalseAndSprite",
                        slImg == null ? "_speedLinesImage is null" : $"raycastTarget={slImg.raycastTarget}, sprite={slImg.sprite}");
                }
            }

            // Scooty_Placeholder.prefab wiring check
            const string scootyPrefabPath = "Assets/_Project/Prefabs/Racers/Scooty_Placeholder.prefab";
            GameObject scootyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(scootyPrefabPath);
            if (scootyPrefab == null)
            {
                Fail(results, "Prefab.Scooty_Placeholder", $"Prefab not found at {scootyPrefabPath}");
            }
            else
            {
                bool hasAudio = scootyPrefab.GetComponent<ScootyAudioEmitter>() != null;
                bool hasRelay = scootyPrefab.GetComponent<CollisionVfxRelay>() != null;
                bool hasRig = scootyPrefab.GetComponent<ScootyVfxRig>() != null;
                Transform exhaustSocket = FindChildRecursive(scootyPrefab.transform, "ExhaustBoostSocket");
                Transform rearSocket = FindChildRecursive(scootyPrefab.transform, "RearWheelContactSocket");
                if (hasAudio && hasRelay && hasRig && exhaustSocket != null && rearSocket != null)
                {
                    Pass(results, "Prefab.Scooty_Placeholder.AudioVfxComponentsAndSockets");
                }
                else
                {
                    Fail(results, "Prefab.Scooty_Placeholder.AudioVfxComponentsAndSockets",
                        $"audio={hasAudio}, relay={hasRelay}, rig={hasRig}, exhaust={exhaustSocket != null}, rear={rearSocket != null}");
                }
            }
        }

        private static Transform FindChildRecursive(Transform parent, string name)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c.name == name) return c;
                Transform nested = FindChildRecursive(c, name);
                if (nested != null) return nested;
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 2. STATE MACHINE & RACE LOOP CHECKS
        // ------------------------------------------------------------------
        private static void RunStateMachineAndLapChecks(List<CheckResult> results)
        {
            // CompetitorSpawner Race vs TestMode count resolution
            GameMode prevMode = GameModeService.CurrentMode;
            try
            {
                GameModeService.SetRaceMode();
                int raceCount = CompetitorSpawner.ResolveTargetCompetitorCount(ExpectedRaceAiCount);
                GameModeService.SetTestMode();
                int testCount = CompetitorSpawner.ResolveTargetCompetitorCount(ExpectedRaceAiCount);

                if (raceCount == ExpectedRaceAiCount && testCount == 0)
                {
                    Pass(results, "RaceLoop.ModeTargetCounts(Race=4,Test=0)");
                }
                else
                {
                    Fail(results, "RaceLoop.ModeTargetCounts(Race=4,Test=0)", $"Got Race={raceCount}, Test={testCount}.");
                }
            }
            finally
            {
                if (prevMode == GameMode.TestMode) GameModeService.SetTestMode();
                else GameModeService.SetRaceMode();
            }

            // Lap count selection check on RaceStateManager (in-memory on temp GO, never dirties scene)
            GameObject tempRsmGo = new GameObject("__E2E_TempRSM") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                RaceStateManager tempRsm = tempRsmGo.AddComponent<RaceStateManager>();
                tempRsm.SelectLapCount(1);
                bool l1 = tempRsm.SelectedLapCount == 1;
                tempRsm.SelectLapCount(3);
                bool l3 = tempRsm.SelectedLapCount == 3;
                tempRsm.SelectLapCount(5);
                bool l5 = tempRsm.SelectedLapCount == 5;
                tempRsm.SelectLapCount(99);
                bool fallback = tempRsm.SelectedLapCount == 3;
                bool bootsHome = tempRsm.CurrentState == RaceState.Home;

                if (bootsHome && l1 && l3 && l5 && fallback)
                {
                    Pass(results, "RaceLoop.HomeAndLapSelection(1,3,5)");
                }
                else
                {
                    Fail(results, "RaceLoop.HomeAndLapSelection(1,3,5)", $"bootsHome={bootsHome}, l1={l1}, l3={l3}, l5={l5}, fallback={fallback}.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempRsmGo);
            }

            // LapTracker sequential sector anti-exploit + Final Lap (3 & 5) + Finish summary
            BakedSplineAsset spline = FindBakedSplineAsset();
            if (spline == null)
            {
                Fail(results, "RaceLoop.LapTrackerTests", "No BakedSplineAsset found for in-memory LapTracker test.");
            }
            else
            {
                RunLapTrackerInMemorySuite(results, spline);
            }

            // Static contract verification for Countdown/Unlock/Finished/TestMode in RaceStateManager.cs
            string rsmPath = "Assets/_Project/Scripts/Presentation/RaceStateManager.cs";
            if (File.Exists(rsmPath))
            {
                string src = File.ReadAllText(rsmPath);
                bool hasCountdownState = src.Contains("RaceState.Countdown") && src.Contains("OnCountdownTick");
                bool hasRacingUnlock = src.Contains("RaceState.Racing") &&
                                       src.Contains("SetPlayerInputLocked(false)") &&
                                       src.Contains("SetAIInputLocked(false)");
                bool hasFinishedSummary = src.Contains("RaceState.Finished") && src.Contains("new RaceResultSummary(") && src.Contains("OnRaceFinished");
                bool hasTestModeSkip = src.Contains("StartTestMode()") && src.Contains("SetTestMode()");

                if (hasCountdownState && hasRacingUnlock && hasFinishedSummary && hasTestModeSkip)
                {
                    Pass(results, "RaceLoop.RaceStateManagerContracts");
                }
                else
                {
                    Fail(results, "RaceLoop.RaceStateManagerContracts",
                        $"countdown={hasCountdownState}, unlock={hasRacingUnlock}, finished={hasFinishedSummary}, testMode={hasTestModeSkip}");
                }
            }
            else
            {
                Fail(results, "RaceLoop.RaceStateManagerContracts", $"File not found: {rsmPath}");
            }
        }

        private static void RunLapTrackerInMemorySuite(List<CheckResult> results, BakedSplineAsset spline)
        {
            GameObject tempGo = new GameObject("__E2E_TempLapTracker") { hideFlags = HideFlags.HideAndDontSave };
            GameObject playerGo = new GameObject("__E2E_TempPlayer") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                LapTracker tracker = tempGo.AddComponent<LapTracker>();
                tracker.SetSpline(spline);

                int count = GetSplineSampleCount(spline);
                if (count < 16)
                {
                    Fail(results, "RaceLoop.LapTrackerTests", $"BakedSplineAsset has too few samples ({count}).");
                    return;
                }

                // 1) Reverse-crossing exploit check
                tracker.ResetTracker(3);
                Vector3 pStart = GetSplineSamplePosition(spline, 0);
                playerGo.transform.position = pStart;
                tracker.RegisterRacer(0, "YOU", Color.magenta, true, playerGo.transform);

                // Move backwards just behind start line (e.g. 95%) then back across start line (2%)
                playerGo.transform.position = GetSplineSamplePosition(spline, Mathf.FloorToInt(count * 0.95f));
                tracker.Step(0.05f, true);
                playerGo.transform.position = GetSplineSamplePosition(spline, Mathf.FloorToInt(count * 0.02f));
                tracker.Step(0.05f, true);

                if (tracker.PlayerCurrentLap == 1)
                {
                    Pass(results, "RaceLoop.LapTrackerBlocksReverseExploit");
                }
                else
                {
                    Fail(results, "RaceLoop.LapTrackerBlocksReverseExploit", $"Reverse cross incremented lap to {tracker.PlayerCurrentLap}.");
                }

                // 2) Sequential 3-lap completion + Final Lap event
                VerifyMultiLapRun(results, tracker, playerGo.transform, spline, count, 3);

                // 3) Sequential 5-lap completion + Final Lap event
                VerifyMultiLapRun(results, tracker, playerGo.transform, spline, count, 5);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(playerGo);
                UnityEngine.Object.DestroyImmediate(tempGo);
            }
        }

        private static void VerifyMultiLapRun(
            List<CheckResult> results,
            LapTracker tracker,
            Transform playerTransform,
            BakedSplineAsset spline,
            int sampleCount,
            int totalLaps)
        {
            int finalLapEvents = 0;
            int finalLapSeenAtLap = -1;
            int finishRank = -1;

            Action onFinal = () =>
            {
                finalLapEvents++;
                finalLapSeenAtLap = tracker.PlayerCurrentLap;
            };
            Action<int> onFinish = rank => finishRank = rank;

            tracker.ResetTracker(totalLaps);
            tracker.OnFinalLapStarted += onFinal;
            tracker.OnPlayerFinished += onFinish;

            try
            {
                playerTransform.position = GetSplineSamplePosition(spline, 0);
                tracker.RegisterRacer(0, "YOU", Color.magenta, true, playerTransform);

                // Step cleanly through sectors 0.25 -> 0.50 -> 0.75 -> 0.92 -> 0.04 for each lap
                float[] fractions = { 0.26f, 0.52f, 0.78f, 0.92f, 0.04f };
                for (int lap = 0; lap < totalLaps; lap++)
                {
                    for (int s = 0; s < fractions.Length; s++)
                    {
                        int idx = Mathf.Clamp(Mathf.FloorToInt(sampleCount * fractions[s]), 0, sampleCount - 1);
                        playerTransform.position = GetSplineSamplePosition(spline, idx);
                        tracker.Step(0.5f, true);
                    }
                }

                var standings = new RacerStandingEntry[5];
                int n = tracker.GetStandingsNonAlloc(standings);

                bool ok = finalLapEvents == 1 &&
                          finalLapSeenAtLap == totalLaps &&
                          finishRank == 1 &&
                          n == 1 &&
                          standings[0].IsFinished &&
                          standings[0].CompletedLaps == totalLaps;

                string name = $"RaceLoop.LapTracker_{totalLaps}Laps_FinalLapAndFinish";
                if (ok)
                {
                    Pass(results, name);
                }
                else
                {
                    Fail(results, name,
                        $"finalLapEvents={finalLapEvents} (atLap={finalLapSeenAtLap}), finishRank={finishRank}, standingsCount={n}.");
                }
            }
            finally
            {
                tracker.OnFinalLapStarted -= onFinal;
                tracker.OnPlayerFinished -= onFinish;
            }
        }

        // ------------------------------------------------------------------
        // 3. GAME FEEL & VFX SAFETY CHECKS
        // ------------------------------------------------------------------
        private static void RunGameFeelAndVfxSafetyChecks(List<CheckResult> results)
        {
            // Zero Time.timeScale mutations
            var tsIssues = new List<string>();
            for (int i = 0; i < HotLoopFiles.Length; i++)
            {
                string path = HotLoopFiles[i];
                if (!File.Exists(path))
                {
                    tsIssues.Add($"Missing {path}");
                    continue;
                }
                string src = StripComments(File.ReadAllText(path));
                if (src.Contains("Time.timeScale"))
                {
                    tsIssues.Add($"{Path.GetFileName(path)} references Time.timeScale");
                }
            }
            if (tsIssues.Count == 0) Pass(results, "Safety.ZeroTimeScaleMutation");
            else Fail(results, "Safety.ZeroTimeScaleMutation", string.Join("; ", tsIssues));

            // Zero MaterialPropertyBlock usage
            var mpbIssues = new List<string>();
            for (int i = 0; i < NoMaterialPropertyBlockFiles.Length; i++)
            {
                string path = NoMaterialPropertyBlockFiles[i];
                if (!File.Exists(path))
                {
                    mpbIssues.Add($"Missing {path}");
                    continue;
                }
                string src = StripComments(File.ReadAllText(path));
                if (src.Contains("MaterialPropertyBlock"))
                {
                    mpbIssues.Add($"{Path.GetFileName(path)} uses MaterialPropertyBlock");
                }
            }
            if (mpbIssues.Count == 0) Pass(results, "Safety.ZeroMaterialPropertyBlock");
            else Fail(results, "Safety.ZeroMaterialPropertyBlock", string.Join("; ", mpbIssues));

            // Zero Instantiate/Destroy and LINQ/closures inside hot loops (Tick/FixedTick)
            var hotIssues = new List<string>();
            for (int i = 0; i < HotLoopFiles.Length; i++)
            {
                string path = HotLoopFiles[i];
                if (!File.Exists(path)) continue;
                string raw = File.ReadAllText(path);
                string src = StripComments(raw);

                if (src.Contains("using System.Linq"))
                {
                    hotIssues.Add($"{Path.GetFileName(path)} imports System.Linq");
                }

                CheckMethodBodySafety(Path.GetFileName(path), src, "Tick", hotIssues);
                CheckMethodBodySafety(Path.GetFileName(path), src, "FixedTick", hotIssues);
            }
            if (hotIssues.Count == 0) Pass(results, "Safety.HotLoopsZeroInstDestroyLinqClosures");
            else Fail(results, "Safety.HotLoopsZeroInstDestroyLinqClosures", string.Join("; ", hotIssues));

            // Zero Update/FixedUpdate MonoBehaviour loops in new Presentation controllers
            var updateIssues = new List<string>();
            var updateRegex = new Regex(@"\bvoid\s+(Update|FixedUpdate)\s*\(\s*\)");
            for (int i = 0; i < NoUnityUpdateLoopFiles.Length; i++)
            {
                string path = NoUnityUpdateLoopFiles[i];
                if (!File.Exists(path)) continue;
                string src = StripComments(File.ReadAllText(path));
                Match m = updateRegex.Match(src);
                if (m.Success)
                {
                    updateIssues.Add($"{Path.GetFileName(path)} declares {m.Groups[1].Value}()");
                }
            }
            if (updateIssues.Count == 0) Pass(results, "Safety.ZeroScatteredUpdateFixedUpdate");
            else Fail(results, "Safety.ZeroScatteredUpdateFixedUpdate", string.Join("; ", updateIssues));
        }

        private static void CheckMethodBodySafety(string fileName, string src, string methodName, List<string> issues)
        {
            var sigRegex = new Regex($@"\bpublic\s+void\s+{methodName}\s*\([^)]*\)\s*\{{");
            Match m = sigRegex.Match(src);
            if (!m.Success) return;

            int bodyStart = m.Index + m.Length - 1;
            int depth = 0;
            int bodyEnd = bodyStart;
            for (int i = bodyStart; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        bodyEnd = i;
                        break;
                    }
                }
            }

            string body = src.Substring(bodyStart, Mathf.Max(0, bodyEnd - bodyStart + 1));
            if (Regex.IsMatch(body, @"\bInstantiate\s*[<(]"))
            {
                issues.Add($"{fileName}.{methodName} calls Instantiate");
            }
            if (Regex.IsMatch(body, @"\bDestroy(Immediate)?\s*\("))
            {
                issues.Add($"{fileName}.{methodName} calls Destroy");
            }
            if (body.Contains("=>"))
            {
                issues.Add($"{fileName}.{methodName} contains lambda/closure '=>'");
            }
            if (Regex.IsMatch(body, @"\.(Where|Select|OrderBy|OrderByDescending|ToList|ToArray|First|FirstOrDefault|Any|All)\s*\("))
            {
                issues.Add($"{fileName}.{methodName} contains LINQ call");
            }
        }

        // ------------------------------------------------------------------
        // 4. UI LAYOUT SAFETY CHECKS
        // ------------------------------------------------------------------
        private static void RunUiLayoutSafetyChecks(List<CheckResult> results)
        {
            GameObject canvasGo = GameObject.Find(CanvasName);
            if (canvasGo == null)
            {
                Fail(results, "UI.LayoutAudit", $"{CanvasName} not found.");
                return;
            }

            // CanvasScaler ScaleWithScreenSize (1920x1080)
            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            bool scalerOk = scaler != null &&
                            scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize &&
                            Mathf.Approximately(scaler.referenceResolution.x, 1920f) &&
                            Mathf.Approximately(scaler.referenceResolution.y, 1080f);
            if (scalerOk)
            {
                Pass(results, "UI.CanvasScaler_ScaleWithScreenSize_1920x1080");
            }
            else
            {
                Fail(results, "UI.CanvasScaler_ScaleWithScreenSize_1920x1080",
                    scaler == null ? "Missing CanvasScaler." : $"mode={scaler.uiScaleMode}, ref={scaler.referenceResolution}.");
            }

            // Non-interactive HUD elements must have raycastTarget == false
            RacingUIController ui = canvasGo.GetComponent<RacingUIController>();
            if (ui == null)
            {
                Fail(results, "UI.HudRaycastTargets", "Missing RacingUIController.");
                return;
            }

            var so = new SerializedObject(ui);
            GameObject hudPanel = so.FindProperty("_hudPanel")?.objectReferenceValue as GameObject;
            Button pauseBtn = so.FindProperty("_pauseButton")?.objectReferenceValue as Button;
            if (hudPanel == null)
            {
                Fail(results, "UI.HudRaycastTargets", "_hudPanel is null.");
                return;
            }

            Graphic[] hudGraphics = hudPanel.GetComponentsInChildren<Graphic>(true);
            var raycastViolations = new List<string>();
            for (int i = 0; i < hudGraphics.Length; i++)
            {
                Graphic g = hudGraphics[i];
                if (!g.raycastTarget) continue;
                Selectable parentSelectable = g.GetComponentInParent<Selectable>(true);
                if (parentSelectable == null)
                {
                    raycastViolations.Add(g.gameObject.name);
                }
            }
            if (raycastViolations.Count == 0)
            {
                Pass(results, "UI.NonInteractiveHudRaycastTargetFalse");
            }
            else
            {
                Fail(results, "UI.NonInteractiveHudRaycastTargetFalse",
                    $"raycastTarget=true on non-interactive HUD elements: {string.Join(", ", raycastViolations)}");
            }

            // Rect math checks across 1920x1080, 1280x720, and 2400x1080 for top-right minimap & bottom touch zones
            Vector2[] testResolutions =
            {
                new Vector2(1920f, 1080f),
                new Vector2(1280f, 720f),
                new Vector2(2400f, 1080f)
            };

            float match = scaler != null ? scaler.matchWidthOrHeight : 0.5f;
            var overlapIssues = new List<string>();

            // Collect HUD interactive & visible card RectTransforms (excluding full-stretch containers)
            RectTransform pauseRt = pauseBtn != null ? pauseBtn.GetComponent<RectTransform>() : null;

            for (int r = 0; r < testResolutions.Length; r++)
            {
                Vector2 screen = testResolutions[r];
                float logWidth = Mathf.Log(screen.x / 1920f, 2f);
                float logHeight = Mathf.Log(screen.y / 1080f, 2f);
                float scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, match));
                Vector2 canvasSize = new Vector2(screen.x / scale, screen.y / scale);

                // Reserved top-right minimap zone (~220x220 + 20 margin in reference space)
                Rect minimapReserve = new Rect(canvasSize.x - 240f, canvasSize.y - 240f, 240f, 240f);
                // Reserved bottom-left steering touch zone & bottom-right pedal/boost touch zone
                Rect touchLeftReserve = new Rect(0f, 0f, 380f, 260f);
                Rect touchRightReserve = new Rect(canvasSize.x - 380f, 0f, 380f, 260f);

                if (pauseRt != null)
                {
                    Rect pauseRect = ComputeCanvasRect(pauseRt, canvasSize);
                    if (pauseRect.Overlaps(minimapReserve))
                    {
                        overlapIssues.Add($"PauseButton overlaps minimap at {screen.x}x{screen.y} (pause={pauseRect}, minimap={minimapReserve})");
                    }
                    if (pauseRect.Overlaps(touchLeftReserve) || pauseRect.Overlaps(touchRightReserve))
                    {
                        overlapIssues.Add($"PauseButton overlaps touch zone at {screen.x}x{screen.y}");
                    }
                }

                // Check direct HUD corner widgets (Speedometer / TopLeft clusters) don't overlap reserved zones
                Transform hudT = hudPanel.transform;
                for (int c = 0; c < hudT.childCount; c++)
                {
                    RectTransform child = hudT.GetChild(c) as RectTransform;
                    if (child == null) continue;
                    // Skip full-stretch wrapper panels
                    if (Mathf.Approximately(child.anchorMin.x, 0f) && Mathf.Approximately(child.anchorMax.x, 1f) &&
                        Mathf.Approximately(child.anchorMin.y, 0f) && Mathf.Approximately(child.anchorMax.y, 1f))
                    {
                        continue;
                    }

                    Rect cr = ComputeCanvasRect(child, canvasSize);
                    if (cr.Overlaps(minimapReserve))
                    {
                        overlapIssues.Add($"{child.name} overlaps minimap at {screen.x}x{screen.y}");
                    }
                    if (cr.Overlaps(touchLeftReserve))
                    {
                        overlapIssues.Add($"{child.name} overlaps left touch zone at {screen.x}x{screen.y}");
                    }
                    if (cr.Overlaps(touchRightReserve))
                    {
                        overlapIssues.Add($"{child.name} overlaps right touch zone at {screen.x}x{screen.y}");
                    }
                }
            }

            if (overlapIssues.Count == 0)
            {
                Pass(results, "UI.UnobstructedZones_1920x1080_1280x720_2400x1080");
            }
            else
            {
                Fail(results, "UI.UnobstructedZones_1920x1080_1280x720_2400x1080", string.Join("; ", overlapIssues));
            }
        }

        private static Rect ComputeCanvasRect(RectTransform rt, Vector2 canvasSize)
        {
            Vector2 anchorMinPos = new Vector2(rt.anchorMin.x * canvasSize.x, rt.anchorMin.y * canvasSize.y);
            Vector2 anchorMaxPos = new Vector2(rt.anchorMax.x * canvasSize.x, rt.anchorMax.y * canvasSize.y);
            Vector2 min = anchorMinPos + rt.offsetMin;
            Vector2 max = anchorMaxPos + rt.offsetMax;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // ------------------------------------------------------------------
        // HELPERS
        // ------------------------------------------------------------------
        private static void CheckObjectRefs(List<CheckResult> results, string checkName, SerializedObject so, string[] props)
        {
            var missing = new List<string>();
            for (int i = 0; i < props.Length; i++)
            {
                SerializedProperty p = so.FindProperty(props[i]);
                if (p == null || p.objectReferenceValue == null)
                {
                    missing.Add(props[i]);
                }
            }

            if (missing.Count == 0) Pass(results, checkName);
            else Fail(results, checkName, $"Null/missing refs: {string.Join(", ", missing)}");
        }

        private static BakedSplineAsset FindBakedSplineAsset()
        {
            string[] guids = AssetDatabase.FindAssets("t:BakedSplineAsset");
            if (guids == null || guids.Length == 0) return null;
            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            return AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(path);
        }

        private static int GetSplineSampleCount(BakedSplineAsset spline)
        {
            PropertyInfo prop = typeof(BakedSplineAsset).GetProperty("SampleCount", BindingFlags.Public | BindingFlags.Instance);
            if (prop != null) return (int)prop.GetValue(spline);
            FieldInfo field = typeof(BakedSplineAsset).GetField("Positions", BindingFlags.Public | BindingFlags.Instance);
            if (field != null && field.GetValue(spline) is Vector3[] arr) return arr.Length;
            return spline.Positions != null ? spline.Positions.Length : 0;
        }

        private static Vector3 GetSplineSamplePosition(BakedSplineAsset spline, int index)
        {
            Vector3[] positions = spline.Positions;
            int clamped = Mathf.Clamp(index, 0, positions.Length - 1);
            return positions[clamped];
        }

        private static string StripComments(string source)
        {
            // Remove /* ... */ block comments and // line comments
            string noBlock = Regex.Replace(source, @"/\*[\s\S]*?\*/", string.Empty);
            return Regex.Replace(noBlock, @"//.*", string.Empty);
        }

        private static void Pass(List<CheckResult> results, string name)
        {
            results.Add(new CheckResult { Passed = true, Name = name, Detail = string.Empty });
        }

        private static void Fail(List<CheckResult> results, string name, string detail)
        {
            results.Add(new CheckResult { Passed = false, Name = name, Detail = detail });
        }
    }
}
