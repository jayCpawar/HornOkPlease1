using System.Collections.Generic;
using KalyanRush.Core;
using KalyanRush.Presentation;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent scene wiring tool that ensures RaceContextProvider, CompetitorSpawner,
    /// RacerFeedbackBridge, LapTracker, and RaceStateManager exist and are cleanly wired
    /// in the active scene (02_KalyanLoop.unity) without modifying Scooty_Placeholder.prefab physics.
    /// </summary>
    public static class RaceFlowSceneWire
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string VehicleCatalogPath = "Assets/_Project/Configs/Vehicles/VehicleCatalog.asset";
        private const string BakedSplinePath = "Assets/_Project/Configs/KalyanLoop_BakedSpline.asset";
        private const string ArchetypesFolder = "Assets/_Project/Configs/AI/Archetypes";
        private const int RaceCompetitorCount = 4;

        [MenuItem("Tools/Kalyan Rush/Wire Race Flow")]
        public static void WireScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.path != ScenePath && System.IO.File.Exists(ScenePath))
            {
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            SimulationRunner runner = Object.FindFirstObjectByType<SimulationRunner>();
            if (runner == null)
            {
                Debug.LogError("[RaceFlowSceneWire] SimulationRunner not found in scene. Aborting.");
                return;
            }

            LocalScootyInput playerInput = Object.FindFirstObjectByType<LocalScootyInput>();
            if (playerInput == null)
            {
                Debug.LogError("[RaceFlowSceneWire] Player LocalScootyInput not found in scene. Aborting.");
                return;
            }

            Transform playerTransform = playerInput.transform;
            Rigidbody playerRb = playerInput.GetComponent<Rigidbody>();
            ScootyMotor playerMotor = playerInput.GetComponent<ScootyMotor>();

            VehicleCatalogSO vehicleCatalog = AssetDatabase.LoadAssetAtPath<VehicleCatalogSO>(VehicleCatalogPath);
            BakedSplineAsset bakedSpline = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(BakedSplinePath);
            CompetitorArchetypeSO[] archetypes = LoadAllArchetypes();

            // 1. Ensure RaceSystems root object
            GameObject raceSystemsGo = GameObject.Find("RaceSystems");
            if (raceSystemsGo == null)
            {
                raceSystemsGo = new GameObject("RaceSystems");
                Undo.RegisterCreatedObjectUndo(raceSystemsGo, "Create RaceSystems");
            }

            // 2. RaceContextProvider
            RaceContextProvider raceContext = Object.FindFirstObjectByType<RaceContextProvider>();
            if (raceContext == null)
            {
                raceContext = Undo.AddComponent<RaceContextProvider>(raceSystemsGo);
            }
            WireSerializedRef(raceContext, "_simulationRunner", runner);
            WireSerializedRef(raceContext, "_bakedSpline", bakedSpline);

            // 3. CompetitorSpawner (4 unique random AI competitors + 1 Player = 5 total)
            CompetitorSpawner spawner = Object.FindFirstObjectByType<CompetitorSpawner>();
            if (spawner == null)
            {
                spawner = Undo.AddComponent<CompetitorSpawner>(raceSystemsGo);
            }

            GameObject spawnedRootGo = GameObject.Find("SpawnedCompetitors");
            if (spawnedRootGo == null)
            {
                spawnedRootGo = new GameObject("SpawnedCompetitors");
                spawnedRootGo.transform.SetParent(raceSystemsGo.transform, false);
                Undo.RegisterCreatedObjectUndo(spawnedRootGo, "Create SpawnedCompetitors");
            }

            SerializedObject spawnerSO = new SerializedObject(spawner);
            SetObjectRef(spawnerSO, "_vehicleCatalog", vehicleCatalog);
            SetArrayRef(spawnerSO, "_archetypePool", archetypes);
            SetInt(spawnerSO, "_desiredCompetitorCount", RaceCompetitorCount);
            SetObjectRef(spawnerSO, "_simulationRunner", runner);
            SetObjectRef(spawnerSO, "_raceContext", raceContext);
            SetObjectRef(spawnerSO, "_bakedSpline", bakedSpline);
            SetObjectRef(spawnerSO, "_playerTransform", playerTransform);
            SetObjectRef(spawnerSO, "_playerMotor", playerMotor);
            SetObjectRef(spawnerSO, "_spawnedRoot", spawnedRootGo.transform);
            SetBool(spawnerSO, "_spawnOnStart", false); // RaceStateManager owns spawning on StartRace
            spawnerSO.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(spawner);

            // 4. RacerFeedbackBridge
            RacerFeedbackBridge feedbackBridge = Object.FindFirstObjectByType<RacerFeedbackBridge>();
            if (feedbackBridge == null)
            {
                feedbackBridge = Undo.AddComponent<RacerFeedbackBridge>(raceSystemsGo);
            }
            SerializedObject bridgeSO = new SerializedObject(feedbackBridge);
            SetObjectRef(bridgeSO, "_playerMotor", playerMotor);
            SetObjectRef(bridgeSO, "_playerTransform", playerTransform);
            bridgeSO.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(feedbackBridge);

            // 5. LapTracker
            LapTracker lapTracker = Object.FindFirstObjectByType<LapTracker>();
            if (lapTracker == null)
            {
                lapTracker = Undo.AddComponent<LapTracker>(raceSystemsGo);
            }
            WireSerializedRef(lapTracker, "_bakedSpline", bakedSpline);

            // 6. RaceStateManager
            RaceStateManager stateManager = Object.FindFirstObjectByType<RaceStateManager>();
            if (stateManager == null)
            {
                stateManager = Undo.AddComponent<RaceStateManager>(raceSystemsGo);
            }
            SerializedObject mgrSO = new SerializedObject(stateManager);
            SetObjectRef(mgrSO, "_simulationRunner", runner);
            SetObjectRef(mgrSO, "_competitorSpawner", spawner);
            SetObjectRef(mgrSO, "_raceContext", raceContext);
            SetObjectRef(mgrSO, "_lapTracker", lapTracker);
            SetObjectRef(mgrSO, "_feedbackBridge", feedbackBridge);
            SetObjectRef(mgrSO, "_bakedSpline", bakedSpline);
            SetObjectRef(mgrSO, "_playerTransform", playerTransform);
            SetObjectRef(mgrSO, "_playerRigidbody", playerRb);
            SetObjectRef(mgrSO, "_playerMotor", playerMotor);
            SetObjectRef(mgrSO, "_playerLocalInput", playerInput);
            SetInt(mgrSO, "_selectedLapCount", 3);
            SetBool(mgrSO, "_bootToHome", true);
            mgrSO.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(stateManager);

            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            Debug.Log($"[RaceFlowSceneWire] Wired Race Flow cleanly in '{activeScene.name}' " +
                      $"(Archetypes: {archetypes.Length}, RaceAI: {RaceCompetitorCount}, Catalog: {(vehicleCatalog != null ? vehicleCatalog.name : "MISSING")}, " +
                      $"Spline: {(bakedSpline != null ? bakedSpline.name : "MISSING")}).");
        }

        private static CompetitorArchetypeSO[] LoadAllArchetypes()
        {
            string[] guids = AssetDatabase.FindAssets("t:CompetitorArchetypeSO", new[] { ArchetypesFolder });
            List<CompetitorArchetypeSO> list = new List<CompetitorArchetypeSO>(guids.Length);
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                CompetitorArchetypeSO asset = AssetDatabase.LoadAssetAtPath<CompetitorArchetypeSO>(path);
                if (asset != null)
                {
                    list.Add(asset);
                }
            }

            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list.ToArray();
        }

        private static void WireSerializedRef(Object target, string propertyName, Object value)
        {
            SerializedObject so = new SerializedObject(target);
            SetObjectRef(so, propertyName, value);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetObjectRef(SerializedObject so, string propertyName, Object value)
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
        }

        private static void SetInt(SerializedObject so, string propertyName, int value)
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop != null)
            {
                prop.intValue = value;
            }
        }

        private static void SetBool(SerializedObject so, string propertyName, bool value)
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop != null)
            {
                prop.boolValue = value;
            }
        }

        private static void SetArrayRef<T>(SerializedObject so, string propertyName, T[] values) where T : Object
        {
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.arraySize = values != null ? values.Length : 0;
            if (values == null) return;
            for (int i = 0; i < values.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
        }
    }
}
