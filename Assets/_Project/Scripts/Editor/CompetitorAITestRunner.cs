using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Automated Edit-Mode verification suite for the Competitor AI system.
    /// Does not modify or dirty any scenes, prefabs, or assets.
    /// </summary>
    public static class CompetitorAITestRunner
    {
        private const string VehicleCatalogPath = "Assets/_Project/Configs/Vehicles/VehicleCatalog.asset";
        private const string ArchetypesFolder = "Assets/_Project/Configs/AI/Archetypes";
        private const string SpawnerScriptPath = "Assets/_Project/Scripts/Presentation/CompetitorSpawner.cs";
        private const string CompetitorSpawnerTypeName = "KalyanRush.Presentation.CompetitorSpawner, KalyanRush.Presentation";
        private const string LocalScootyInputTypeName = "KalyanRush.Presentation.LocalScootyInput, KalyanRush.Presentation";

        [MenuItem("Tools/Kalyan Rush/Run Competitor AI Tests")]
        public static void RunAllTestsMenuItem()
        {
            RunAllTests();
        }

        public static string RunAllTests()
        {
            var sb = new StringBuilder();
            int passed = 0;
            int failed = 0;

            sb.AppendLine("=== COMPETITOR AI TEST SUITE ===");

            RunTest("1. VehicleCatalogSO Default & No Hardcoded Spawner Refs", TestVehicleCatalogAndSpawnerCleanliness, sb, ref passed, ref failed);
            RunTest("2. All 9 Archetypes Distinct Weights & Non-Player Colors", TestAllNineArchetypes, sb, ref passed, ref failed);
            RunTest("3. CompetitorSpawner Fisher-Yates (20 seeds) & TestMode=0", TestSpawnerSelectionAndGameMode, sb, ref passed, ref failed);
            RunTest("4. AI Scooter Setup & Player-Only Component Stripping", TestAIScooterSetupAndStripping, sb, ref passed, ref failed);
            RunTest("5a. Motive Trigger: Bruiser (RamTarget 15-20m)", TestBruiserMotive, sb, ref passed, ref failed);
            RunTest("5b. Motive Trigger: Gatekeeper (BlockLane 10-15m)", TestGatekeeperMotive, sb, ref passed, ref failed);
            RunTest("5c. Motive Trigger: Nemesis (Grudge 15-20s)", TestNemesisMotive, sb, ref passed, ref failed);
            RunTest("5d. Motive Trigger: Closer (0.70 EndgameSprint)", TestCloserMotive, sb, ref passed, ref failed);
            RunTest("5e. Motive Trigger: Saboteur (StubHazardDropper)", TestSaboteurMotive, sb, ref passed, ref failed);
            RunTest("6. Decision Hysteresis (No Flicker in 1.5-2.0s Window)", TestDecisionHysteresis, sb, ref passed, ref failed);
            RunTest("7. AIInputProvider Stuck Watchdog (3 Stages + Immunity)", TestStuckWatchdog, sb, ref passed, ref failed);

            sb.AppendLine($"SUMMARY: {passed} PASSED, {failed} FAILED (Total: {passed + failed})");
            string summary = sb.ToString();

            if (failed == 0)
            {
                Debug.Log(summary);
            }
            else
            {
                Debug.LogError(summary);
            }

            return summary;
        }

        private static void RunTest(string name, Action testAction, StringBuilder sb, ref int passed, ref int failed)
        {
            try
            {
                testAction();
                passed++;
                sb.AppendLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"{message} (expected={expected}, actual={actual})");
            }
        }

        // ------------------------------------------------------------------
        // Test 1: VehicleCatalogSO resolves default scooter & no hardcoded refs
        // ------------------------------------------------------------------
        private static void TestVehicleCatalogAndSpawnerCleanliness()
        {
            VehicleCatalogSO catalog = AssetDatabase.LoadAssetAtPath<VehicleCatalogSO>(VehicleCatalogPath);
            AssertTrue(catalog != null, $"Missing VehicleCatalogSO at '{VehicleCatalogPath}'.");

            VehicleDefinitionSO def = catalog.ResolveDefault();
            AssertTrue(def != null, "VehicleCatalogSO.ResolveDefault() returned null.");
            AssertTrue(def.VehiclePrefab != null, "Default VehicleDefinitionSO.VehiclePrefab is null.");
            AssertTrue(
                def.VehiclePrefab.name.IndexOf("Scooty_Placeholder", StringComparison.OrdinalIgnoreCase) >= 0,
                $"Expected default prefab 'Scooty_Placeholder', got '{def.VehiclePrefab.name}'.");

            if (File.Exists(SpawnerScriptPath))
            {
                string src = File.ReadAllText(SpawnerScriptPath);
                AssertTrue(!src.Contains("Resources.Load"), "CompetitorSpawner.cs must not use Resources.Load.");
                AssertTrue(!src.Contains("Assets/_Project/Prefabs/"), "CompetitorSpawner.cs must not hardcode prefab paths.");
                AssertTrue(!src.Contains("Scooty_Placeholder"), "CompetitorSpawner.cs must not hardcode Scooty_Placeholder.");
            }
        }

        // ------------------------------------------------------------------
        // Test 2: All 9 CompetitorArchetypeSO assets exist, distinct weights & colors
        // ------------------------------------------------------------------
        private static void TestAllNineArchetypes()
        {
            CompetitorArchetypeSO[] archetypes = LoadAllArchetypeAssets();
            AssertEqual(9, archetypes.Length, $"Expected 9 CompetitorArchetypeSO assets in '{ArchetypesFolder}'");

            var seenIds = new HashSet<CompetitorArchetypeId>();
            var seenColors = new List<Color>(9);
            var seenWeights = new List<string>(9);
            Color playerPink = CompetitorArchetypeSO.PlayerVintagePink;

            for (int i = 0; i < archetypes.Length; i++)
            {
                CompetitorArchetypeSO a = archetypes[i];
                AssertTrue(a != null, $"Null archetype at index {i}.");
                AssertTrue(seenIds.Add(a.ArchetypeId), $"Duplicate ArchetypeId: {a.ArchetypeId}.");

                float pinkDist = ColorRgbDistance(a.PrimaryBodyColor, playerPink);
                AssertTrue(
                    pinkDist > 0.25f,
                    $"Archetype '{a.name}' color {a.PrimaryBodyColor} is too close to player vintage pink {playerPink} (dist={pinkDist:F3}).");

                for (int j = 0; j < seenColors.Count; j++)
                {
                    float d = ColorRgbDistance(a.PrimaryBodyColor, seenColors[j]);
                    AssertTrue(
                        d > 0.12f,
                        $"Archetype '{a.name}' color {a.PrimaryBodyColor} conflicts with another archetype color {seenColors[j]} (dist={d:F3}).");
                }
                seenColors.Add(a.PrimaryBodyColor);

                string weightSig =
                    $"{a.RaceLineWeight:F2}|{a.ScavengeWeight:F2}|{a.RamWeight:F2}|{a.BlockWeight:F2}|" +
                    $"{a.NemesisWeight:F2}|{a.DraftWeight:F2}|{a.CloserWeight:F2}|{a.DaredevilWeight:F2}|{a.SaboteurWeight:F2}";
                AssertTrue(!seenWeights.Contains(weightSig), $"Archetype '{a.name}' shares identical motive weights with another archetype.");
                seenWeights.Add(weightSig);
            }
        }

        // ------------------------------------------------------------------
        // Test 3: CompetitorSpawner Fisher-Yates (multiple seeds) & TestMode=0
        // ------------------------------------------------------------------
        private static void TestSpawnerSelectionAndGameMode()
        {
            Type spawnerType = ResolveSpawnerType();
            MethodInfo resolveCountMethod = spawnerType.GetMethod(
                "ResolveTargetCompetitorCount",
                BindingFlags.Public | BindingFlags.Static);
            AssertTrue(resolveCountMethod != null, "CompetitorSpawner.ResolveTargetCompetitorCount not found.");

            GameMode originalMode = GameModeService.CurrentMode;
            try
            {
                GameModeService.SetGameMode(GameMode.TestMode);
                int testModeCount = (int)resolveCountMethod.Invoke(null, new object[] { 5 });
                AssertEqual(0, testModeCount, "TestMode must resolve 0 AI competitors");

                GameModeService.SetGameMode(GameMode.Race);
                int raceModeCount = (int)resolveCountMethod.Invoke(null, new object[] { 5 });
                AssertEqual(5, raceModeCount, "Race mode must resolve 5 AI competitors");
            }
            finally
            {
                GameModeService.SetGameMode(originalMode);
            }

            MethodInfo selectMethod = spawnerType.GetMethod(
                "SelectUniqueArchetypes",
                BindingFlags.Public | BindingFlags.Static);
            AssertTrue(selectMethod != null, "CompetitorSpawner.SelectUniqueArchetypes not found.");

            CompetitorArchetypeSO[] pool = LoadAllArchetypeAssets();
            var results = new List<CompetitorArchetypeSO>(5);
            var distinctOrders = new HashSet<string>();

            for (int seed = 1; seed <= 20; seed++)
            {
                var rng = new System.Random(seed * 7919);
                int selected = (int)selectMethod.Invoke(null, new object[] { pool, 5, rng, results });
                AssertEqual(5, selected, $"Seed {seed} should select 5 archetypes");
                AssertEqual(5, results.Count, $"Seed {seed} results list should have 5 items");

                var ids = new HashSet<CompetitorArchetypeId>();
                var colors = new HashSet<int>();
                var orderKey = new StringBuilder();

                for (int i = 0; i < results.Count; i++)
                {
                    CompetitorArchetypeSO a = results[i];
                    AssertTrue(a != null, $"Seed {seed} returned null archetype at slot {i}.");
                    AssertTrue(ids.Add(a.ArchetypeId), $"Seed {seed} returned duplicate archetype {a.ArchetypeId}.");
                    AssertTrue(colors.Add(PackColorRgba(a.PrimaryBodyColor)), $"Seed {seed} returned duplicate body color for {a.ArchetypeId}.");
                    orderKey.Append((int)a.ArchetypeId).Append(',');
                }

                distinctOrders.Add(orderKey.ToString());
            }

            AssertTrue(distinctOrders.Count > 5, $"Expected varied Fisher-Yates selections across 20 seeds, got only {distinctOrders.Count} unique orders.");
        }

        // ------------------------------------------------------------------
        // Test 4: AI scooter shares Rigidbody + ScootyMotor & strips player-only
        // ------------------------------------------------------------------
        private static void TestAIScooterSetupAndStripping()
        {
            VehicleCatalogSO catalog = AssetDatabase.LoadAssetAtPath<VehicleCatalogSO>(VehicleCatalogPath);
            AssertTrue(catalog != null, "VehicleCatalogSO missing.");
            VehicleDefinitionSO def = catalog.ResolveDefault();
            AssertTrue(def != null && def.VehiclePrefab != null, "Default VehicleDefinitionSO or prefab missing.");

            GameObject prefab = def.VehiclePrefab;
            Rigidbody prefabRb = prefab.GetComponent<Rigidbody>();
            ScootyMotor prefabMotor = prefab.GetComponent<ScootyMotor>();
            AssertTrue(prefabRb != null, "Default scooter prefab is missing Rigidbody.");
            AssertTrue(prefabMotor != null, "Default scooter prefab is missing ScootyMotor.");

            Type spawnerType = ResolveSpawnerType();
            MethodInfo stripMethod = spawnerType.GetMethod(
                "StripPlayerOnlyComponents",
                BindingFlags.Public | BindingFlags.Static);
            AssertTrue(stripMethod != null, "CompetitorSpawner.StripPlayerOnlyComponents not found.");

            Type localInputType = Type.GetType(LocalScootyInputTypeName, throwOnError: false);
            AssertTrue(localInputType != null, $"Could not resolve type '{LocalScootyInputTypeName}'.");

            GameObject tempGo = UnityEngine.Object.Instantiate(prefab);
            try
            {
                tempGo.hideFlags = HideFlags.HideAndDontSave;

                // Ensure player-only components exist so stripping is proven even if prefab is clean.
                if (tempGo.GetComponentInChildren(localInputType, true) == null)
                {
                    tempGo.AddComponent(localInputType);
                }
                if (tempGo.GetComponentInChildren<AudioListener>(true) == null)
                {
                    tempGo.AddComponent<AudioListener>();
                }
                if (tempGo.GetComponentInChildren<Camera>(true) == null)
                {
                    GameObject camChild = new GameObject("TempChaseCam");
                    camChild.transform.SetParent(tempGo.transform, false);
                    camChild.AddComponent<Camera>();
                }

                stripMethod.Invoke(null, new object[] { tempGo });

                AssertEqual(0, tempGo.GetComponentsInChildren(localInputType, true).Length, "LocalScootyInput must be stripped from AI scooter");
                AssertEqual(0, tempGo.GetComponentsInChildren<AudioListener>(true).Length, "AudioListener must be stripped from AI scooter");
                AssertEqual(0, tempGo.GetComponentsInChildren<Camera>(true).Length, "Child Camera must be stripped from AI scooter");

                Rigidbody aiRb = tempGo.GetComponent<Rigidbody>();
                ScootyMotor aiMotor = tempGo.GetComponent<ScootyMotor>();
                AssertTrue(aiRb != null, "AI scooter lost Rigidbody after stripping.");
                AssertTrue(aiMotor != null, "AI scooter lost ScootyMotor after stripping.");
                AssertTrue(Mathf.Approximately(aiRb.mass, prefabRb.mass), "AI Rigidbody mass differs from player prefab.");
                AssertEqual(prefabRb.useGravity, aiRb.useGravity, "AI Rigidbody useGravity differs from player prefab");
                AssertEqual(prefabRb.isKinematic, aiRb.isKinematic, "AI Rigidbody isKinematic differs from player prefab");

                AIInputProvider aiInput = tempGo.AddComponent<AIInputProvider>();
                AssertTrue(aiInput.IsAIControlled, "AIInputProvider.IsAIControlled must be true.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempGo);
            }
        }

        // ------------------------------------------------------------------
        // Test 5a: Bruiser activates RamTarget within 15-20m aggro radius
        // ------------------------------------------------------------------
        private static void TestBruiserMotive()
        {
            CompetitorArchetypeSO bruiser = CreateTempArchetype(CompetitorArchetypeId.Bruiser, so =>
            {
                so.Configure("Bruiser", CompetitorArchetypeId.Bruiser, Color.red,
                    1.0f, 0.6f, 0.8f, 0.2f,
                    raceLineWeight: 0.50f, scavengeWeight: 0.10f, ramWeight: 1.15f,
                    blockWeight: 0.15f, nemesisWeight: 0.30f, draftWeight: 0.10f,
                    closerWeight: 0.10f, daredevilWeight: 0.10f, saboteurWeight: 0.10f,
                    bruiserAggroRadius: 18.0f, motiveCommitSeconds: 1.75f, hysteresisBonus: 0.20f);
            });

            try
            {
                AssertTrue(bruiser.BruiserAggroRadius >= 15f && bruiser.BruiserAggroRadius <= 20f,
                    $"Bruiser aggro radius {bruiser.BruiserAggroRadius} must be within 15-20m.");

                var ctx = new FakeRaceContext();
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(1.5f, 0f, 110f), Vector3.forward * 20f, 20f, 1.5f, 0.2f, 110f));
                var self = new CompetitorSnapshot(1, false, new Vector3(0f, 0f, 100f), Vector3.forward * 20f, 20f, 0f, 0.19f, 100f);

                var brain = new CompetitorUtilityBrain(bruiser, ctx);
                brain.Evaluate(0.02f, in self, out AIMotiveState motive, out _, out _, out _, out _, out bool hasAggro, out _);

                AssertEqual(AIMotiveState.RamTarget, motive, "Bruiser should activate RamTarget when player is within aggro radius");
                AssertTrue(hasAggro, "Bruiser RamTarget must report hasAggroTarget == true.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bruiser);
            }
        }

        // ------------------------------------------------------------------
        // Test 5b: Gatekeeper mirrors rear player lane offset within 10-15m
        // ------------------------------------------------------------------
        private static void TestGatekeeperMotive()
        {
            CompetitorArchetypeSO gatekeeper = CreateTempArchetype(CompetitorArchetypeId.Gatekeeper, so =>
            {
                so.Configure("Gatekeeper", CompetitorArchetypeId.Gatekeeper, Color.yellow,
                    1.0f, 0.5f, 0.4f, 0.15f,
                    raceLineWeight: 0.50f, scavengeWeight: 0.10f, ramWeight: 0.15f,
                    blockWeight: 1.12f, nemesisWeight: 0.20f, draftWeight: 0.10f,
                    closerWeight: 0.10f, daredevilWeight: 0.10f, saboteurWeight: 0.10f,
                    gatekeeperBlockRadius: 13.0f, motiveCommitSeconds: 1.70f, hysteresisBonus: 0.20f);
            });

            try
            {
                AssertTrue(gatekeeper.GatekeeperBlockRadius >= 10f && gatekeeper.GatekeeperBlockRadius <= 15f,
                    $"Gatekeeper block radius {gatekeeper.GatekeeperBlockRadius} must be within 10-15m.");

                const float playerLane = -2.2f;
                var ctx = new FakeRaceContext();
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(playerLane, 0f, 92f), Vector3.forward * 22f, 22f, playerLane, 0.18f, 92f));
                var self = new CompetitorSnapshot(2, false, new Vector3(0.5f, 0f, 100f), Vector3.forward * 20f, 20f, 0.5f, 0.20f, 100f);

                var brain = new CompetitorUtilityBrain(gatekeeper, ctx);
                brain.Evaluate(0.02f, in self, out AIMotiveState motive, out float targetLane, out _, out _, out _, out _, out _);

                AssertEqual(AIMotiveState.BlockLane, motive, "Gatekeeper should activate BlockLane when player closes within 10-15m behind");
                AssertTrue(Mathf.Abs(targetLane - playerLane) < 0.05f,
                    $"Gatekeeper targetLaneOffset ({targetLane:F2}) should mirror player lane ({playerLane:F2}).");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gatekeeper);
            }
        }

        // ------------------------------------------------------------------
        // Test 5c: Nemesis grudge timer (15-20s) & RetaliateNemesis
        // ------------------------------------------------------------------
        private static void TestNemesisMotive()
        {
            CompetitorArchetypeSO nemesis = CreateTempArchetype(CompetitorArchetypeId.Nemesis, so =>
            {
                so.Configure("Nemesis", CompetitorArchetypeId.Nemesis, Color.magenta,
                    1.0f, 0.7f, 0.85f, 0.2f,
                    raceLineWeight: 0.50f, scavengeWeight: 0.10f, ramWeight: 0.20f,
                    blockWeight: 0.15f, nemesisWeight: 1.25f, draftWeight: 0.15f,
                    closerWeight: 0.15f, daredevilWeight: 0.15f, saboteurWeight: 0.10f,
                    nemesisGrudgeDuration: 18.0f, motiveCommitSeconds: 1.80f, hysteresisBonus: 0.20f);
            });

            try
            {
                var ctx = new FakeRaceContext();
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(1f, 0f, 130f), Vector3.forward * 22f, 22f, 1f, 0.30f, 130f));
                var self = new CompetitorSnapshot(3, false, new Vector3(0f, 0f, 100f), Vector3.forward * 20f, 20f, 0f, 0.25f, 100f);

                var brain = new CompetitorUtilityBrain(nemesis, ctx);
                brain.Evaluate(0.02f, in self, out AIMotiveState beforeMotive, out _, out _, out _, out _, out _, out _);
                AssertEqual(AIMotiveState.RaceLine, beforeMotive, "Nemesis should start in RaceLine before collision");

                brain.NotifyCollisionWithPlayer(5.0f);
                AssertTrue(brain.NemesisGrudgeRemaining >= 15f && brain.NemesisGrudgeRemaining <= 20f,
                    $"Nemesis grudge timer {brain.NemesisGrudgeRemaining:F2}s must be within 15-20s.");

                brain.Evaluate(0.02f, in self, out AIMotiveState afterMotive, out _, out _, out _, out _, out bool hasAggro, out _);
                AssertEqual(AIMotiveState.RetaliateNemesis, afterMotive, "Nemesis should immediately enter RetaliateNemesis after collision");
                AssertTrue(hasAggro, "Nemesis RetaliateNemesis must report hasAggroTarget == true.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(nemesis);
            }
        }

        // ------------------------------------------------------------------
        // Test 5d: Closer stays conservative before 0.70, sprints past 0.70
        // ------------------------------------------------------------------
        private static void TestCloserMotive()
        {
            CompetitorArchetypeSO closer = CreateTempArchetype(CompetitorArchetypeId.Closer, so =>
            {
                so.Configure("Closer", CompetitorArchetypeId.Closer, new Color(0.94f, 0.4f, 0.1f),
                    1.0f, 0.55f, 0.6f, 0.25f,
                    raceLineWeight: 0.68f, scavengeWeight: 0.10f, ramWeight: 0.08f,
                    blockWeight: 0.10f, nemesisWeight: 0.15f, draftWeight: 0.15f,
                    closerWeight: 1.20f, daredevilWeight: 0.10f, saboteurWeight: 0.08f,
                    closerSprintProgress: 0.70f, motiveCommitSeconds: 1.50f, hysteresisBonus: 0.20f);
            });

            try
            {
                var ctx = new FakeRaceContext();
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(0f, 0f, 50f), Vector3.forward * 20f, 20f, 0f, 0.50f, 50f));
                var earlySelf = new CompetitorSnapshot(4, false, new Vector3(0f, 0f, 500f), Vector3.forward * 20f, 20f, 0f, 0.50f, 500f);

                var brain = new CompetitorUtilityBrain(closer, ctx);
                brain.Evaluate(0.02f, in earlySelf, out AIMotiveState earlyMotive, out _, out float earlySpeed, out _, out bool earlyBoost, out _, out _);
                AssertTrue(earlyMotive != AIMotiveState.EndgameSprint, "Closer must not trigger EndgameSprint before 0.70 progress.");
                AssertTrue(!earlyBoost, "Closer must conserve boost before 0.70 progress.");
                AssertTrue(earlySpeed < closer.BasePaceScale, $"Closer should be conservative before 0.70 (speedScale={earlySpeed:F3}).");

                var lateSelf = new CompetitorSnapshot(4, false, new Vector3(0f, 0f, 760f), Vector3.forward * 20f, 20f, 0f, 0.76f, 760f);
                // Advance past commitment window
                for (int i = 0; i < 20; i++)
                {
                    brain.Evaluate(0.10f, in lateSelf, out _, out _, out _, out _, out _, out _, out _);
                }

                brain.Evaluate(0.02f, in lateSelf, out AIMotiveState lateMotive, out _, out float lateSpeed, out _, out bool lateBoost, out _, out _);
                AssertEqual(AIMotiveState.EndgameSprint, lateMotive, "Closer must switch to EndgameSprint past 0.70 progress");
                AssertTrue(lateBoost, "Closer must boost during EndgameSprint.");
                AssertTrue(lateSpeed > closer.BasePaceScale, $"Closer should sprint faster than BasePaceScale ({lateSpeed:F3}).");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(closer);
            }
        }

        // ------------------------------------------------------------------
        // Test 5e: Saboteur calls StubHazardDropper at choke point / sharp turn
        // ------------------------------------------------------------------
        private static void TestSaboteurMotive()
        {
            CompetitorArchetypeSO saboteur = CreateTempArchetype(CompetitorArchetypeId.Saboteur, so =>
            {
                so.Configure("Saboteur", CompetitorArchetypeId.Saboteur, new Color(0.22f, 0.24f, 0.34f),
                    1.0f, 0.6f, 0.55f, 0.2f,
                    raceLineWeight: 0.50f, scavengeWeight: 0.10f, ramWeight: 0.10f,
                    blockWeight: 0.20f, nemesisWeight: 0.20f, draftWeight: 0.10f,
                    closerWeight: 0.10f, daredevilWeight: 0.15f, saboteurWeight: 1.25f,
                    hazardCooldown: 5.5f, motiveCommitSeconds: 1.50f, hysteresisBonus: 0.20f);
            });

            try
            {
                var ctx = new FakeRaceContext { RoadWidth = 8.0f, RaceTimeSeconds = 10.0f }; // <= 9.0m choke point
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(0f, 0f, 90f), Vector3.forward * 20f, 20f, 0f, 0.20f, 90f));
                var self = new CompetitorSnapshot(5, false, new Vector3(0f, 0f, 110f), Vector3.forward * 20f, 20f, 0f, 0.25f, 110f);

                var dropper = new StubHazardDropper(cooldownSeconds: 5.0f);
                var brain = new CompetitorUtilityBrain(saboteur, ctx, NullPickupScanner.Instance, dropper);
                brain.Evaluate(0.02f, in self, out AIMotiveState motive, out _, out _, out _, out _, out _, out _);

                AssertEqual(AIMotiveState.DeployHazard, motive, "Saboteur should choose DeployHazard ahead at a choke point");
                AssertTrue(dropper.DropCount >= 1, $"Saboteur must call StubHazardDropper.TryDropHazard (DropCount={dropper.DropCount}).");
                AssertEqual(self.RacerId, dropper.LastOwnerRacerId, "Hazard dropper owner racer ID mismatch");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(saboteur);
            }
        }

        // ------------------------------------------------------------------
        // Test 6: Decision hysteresis prevents flickering in 1.5-2.0s window
        // ------------------------------------------------------------------
        private static void TestDecisionHysteresis()
        {
            CompetitorArchetypeSO bruiser = CreateTempArchetype(CompetitorArchetypeId.Bruiser, so =>
            {
                so.Configure("Bruiser", CompetitorArchetypeId.Bruiser, Color.red,
                    1.0f, 0.6f, 0.8f, 0.2f,
                    raceLineWeight: 0.50f, scavengeWeight: 0.10f, ramWeight: 1.15f,
                    blockWeight: 0.15f, nemesisWeight: 0.30f, draftWeight: 0.10f,
                    closerWeight: 0.10f, daredevilWeight: 0.10f, saboteurWeight: 0.10f,
                    bruiserAggroRadius: 18.0f, motiveCommitSeconds: 1.80f, hysteresisBonus: 0.20f);
            });

            try
            {
                var ctx = new FakeRaceContext();
                var self = new CompetitorSnapshot(1, false, new Vector3(0f, 0f, 100f), Vector3.forward * 20f, 20f, 0f, 0.20f, 100f);

                // Start outside aggro radius -> commits to RaceLine for 1.80s
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(0f, 0f, 130f), Vector3.forward * 20f, 20f, 0f, 0.25f, 130f));
                var brain = new CompetitorUtilityBrain(bruiser, ctx);
                brain.Evaluate(0.10f, in self, out AIMotiveState initial, out _, out _, out _, out _, out _, out _);
                AssertEqual(AIMotiveState.RaceLine, initial, "Initial motive should be RaceLine");

                // Oscillate across aggro boundary inside the 1.80s commitment window (1.4s total)
                int transitionsDuringLock = 0;
                AIMotiveState prev = initial;
                for (int i = 0; i < 14; i++)
                {
                    float dist = (i % 2 == 0) ? 10f : 25f;
                    ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(0f, 0f, 100f + dist), Vector3.forward * 20f, 20f, 0f, 0.22f, 100f + dist));
                    brain.Evaluate(0.10f, in self, out AIMotiveState current, out _, out _, out _, out _, out _, out _);
                    if (current != prev)
                    {
                        transitionsDuringLock++;
                        prev = current;
                    }
                }

                AssertEqual(0, transitionsDuringLock, "Motive must not flicker inside the 1.5-2.0s commitment window");

                // Now hold player inside aggro radius and advance past commitment window
                ctx.SetPlayer(new CompetitorSnapshot(0, true, new Vector3(0f, 0f, 108f), Vector3.forward * 20f, 20f, 0f, 0.22f, 108f));
                AIMotiveState finalMotive = prev;
                for (int i = 0; i < 10; i++)
                {
                    brain.Evaluate(0.10f, in self, out finalMotive, out _, out _, out _, out _, out _, out _);
                }

                AssertEqual(AIMotiveState.RamTarget, finalMotive, "Motive must transition cleanly to RamTarget after commitment window expires");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bruiser);
            }
        }

        // ------------------------------------------------------------------
        // Test 7: AIInputProvider stuck watchdog 3-stage transition
        // ------------------------------------------------------------------
        private static void TestStuckWatchdog()
        {
            GameObject tempGo = new GameObject("TempWatchdogTest");
            try
            {
                tempGo.hideFlags = HideFlags.HideAndDontSave;
                AIInputProvider ai = tempGo.AddComponent<AIInputProvider>();
                ai.ResetWatchdog();

                AssertEqual(WatchdogStage.Normal, ai.CurrentWatchdogStage, "Initial watchdog stage must be Normal");

                // 1.4s stalled -> still Normal
                WatchdogStage s1 = ai.StepWatchdog(1.4f, 0.5f, 1.0f);
                AssertEqual(WatchdogStage.Normal, s1, "At 1.4s stall watchdog must remain Normal");

                // +0.2s = 1.6s stalled -> ReverseUnwedge
                WatchdogStage s2 = ai.StepWatchdog(0.2f, 0.5f, 1.0f);
                AssertEqual(WatchdogStage.ReverseUnwedge, s2, "At 1.6s stall watchdog must enter ReverseUnwedge");

                // +3.0s = 4.6s stalled -> Respawned with 1.5s ghost immunity
                WatchdogStage s3 = ai.StepWatchdog(3.0f, 0.5f, 1.0f);
                AssertEqual(WatchdogStage.Respawned, s3, "At 4.6s stall watchdog must enter Respawned");
                AssertTrue(
                    Mathf.Abs(ai.GhostImmunityTimer - AIInputProvider.GhostImmunitySeconds) < 0.01f,
                    $"GhostImmunityTimer should be {AIInputProvider.GhostImmunitySeconds:F2}s, got {ai.GhostImmunityTimer:F2}s.");

                // Advance past ghost immunity while recovered
                WatchdogStage s4 = ai.StepWatchdog(1.6f, 10.0f, 1.0f);
                AssertEqual(WatchdogStage.Normal, s4, "Watchdog should return to Normal after recovery");
                AssertEqual(0f, ai.GhostImmunityTimer, "GhostImmunityTimer should expire to 0");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempGo);
            }
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------
        private static CompetitorArchetypeSO[] LoadAllArchetypeAssets()
        {
            string[] guids = AssetDatabase.FindAssets("t:CompetitorArchetypeSO", new[] { ArchetypesFolder });
            var list = new List<CompetitorArchetypeSO>(guids.Length);
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                CompetitorArchetypeSO asset = AssetDatabase.LoadAssetAtPath<CompetitorArchetypeSO>(path);
                if (asset != null)
                {
                    list.Add(asset);
                }
            }
            return list.ToArray();
        }

        private static CompetitorArchetypeSO CreateTempArchetype(CompetitorArchetypeId id, Action<CompetitorArchetypeSO> configure)
        {
            CompetitorArchetypeSO so = ScriptableObject.CreateInstance<CompetitorArchetypeSO>();
            so.name = $"Temp_{id}";
            so.hideFlags = HideFlags.HideAndDontSave;
            configure(so);
            return so;
        }

        private static Type ResolveSpawnerType()
        {
            Type t = Type.GetType(CompetitorSpawnerTypeName, throwOnError: false);
            AssertTrue(t != null, $"Could not resolve type '{CompetitorSpawnerTypeName}'.");
            return t;
        }

        private static float ColorRgbDistance(Color a, Color b)
        {
            float dr = a.r - b.r;
            float dg = a.g - b.g;
            float db = a.b - b.b;
            return Mathf.Sqrt(dr * dr + dg * dg + db * db);
        }

        private static int PackColorRgba(Color c)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            int a = Mathf.Clamp(Mathf.RoundToInt(c.a * 255f), 0, 255);
            return (r << 24) | (g << 16) | (b << 8) | a;
        }

        private sealed class FakeRaceContext : IRaceContext
        {
            private bool _hasPlayer;
            private CompetitorSnapshot _player;

            public float TrackLength { get; set; } = 1000f;
            public float RaceTimeSeconds { get; set; } = 0f;
            public int ActiveRacerCount => _hasPlayer ? 2 : 1;
            public float RoadWidth { get; set; } = 12f;

            public void SetPlayer(CompetitorSnapshot player)
            {
                _player = player;
                _hasPlayer = true;
            }

            public bool EvaluateSplineAtDistance(
                float distance,
                out Vector3 position,
                out Vector3 tangent,
                out Vector3 right,
                out float roadWidth)
            {
                position = new Vector3(0f, 0f, distance);
                tangent = Vector3.forward;
                right = Vector3.right;
                roadWidth = RoadWidth;
                return true;
            }

            public bool EvaluateSplineAtWorldPosition(
                Vector3 worldPosition,
                out float splineDistance,
                out float laneOffset,
                out Vector3 tangent,
                out Vector3 right,
                out float roadWidth)
            {
                splineDistance = worldPosition.z;
                laneOffset = worldPosition.x;
                tangent = Vector3.forward;
                right = Vector3.right;
                roadWidth = RoadWidth;
                return true;
            }

            public bool TryGetPlayerSnapshot(out CompetitorSnapshot player)
            {
                player = _player;
                return _hasPlayer;
            }

            public bool TryGetLeaderSnapshot(out CompetitorSnapshot leader)
            {
                leader = _player;
                return _hasPlayer;
            }

            public float GetRaceProgress(int racerId)
            {
                return 0f;
            }

            public int GetNearbyCompetitorsNonAlloc(
                int selfRacerId,
                Vector3 origin,
                float radius,
                CompetitorSnapshot[] results)
            {
                return 0;
            }
        }
    }
}
