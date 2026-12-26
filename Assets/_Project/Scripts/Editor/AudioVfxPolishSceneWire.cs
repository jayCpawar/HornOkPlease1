using System;
using System.Reflection;
using KalyanRush.Core;
using KalyanRush.Presentation;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Polish;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Phase 2 idempotent scene and prefab wiring tool for Audio, Pooled VFX, and Arcade Racing Polish.
    /// Wires <c>Scooty_Placeholder.prefab</c> sockets/components and <c>02_KalyanLoop.unity</c>
    /// (<c>AudioSystem</c>, <c>RacingVfxSystem</c>, <c>Canvas_GameFeel</c>, <c>PolishSystem</c>,
    /// <c>GameSettingsApplier</c>, and player instance overrides).
    /// </summary>
    public static class AudioVfxPolishSceneWire
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string ScootyPrefabPath = "Assets/_Project/Prefabs/Racers/Scooty_Placeholder.prefab";

        private static readonly Vector3 ExhaustSocketLocalPos = new Vector3(0f, -0.18f, -0.84f);
        private static readonly Vector3 RearWheelSocketLocalPos = new Vector3(0f, -0.39f, -0.70f);
        private static readonly Vector3 SkidTrailInSocketLocalPos = new Vector3(0f, -0.03f, 0.08f);

        [MenuItem("Tools/Kalyan Rush/Wire Audio VFX & Polish Scene")]
        public static void WireAll()
        {
            WireScootyPrefab();

            // BuildAndWire opens 02_KalyanLoop.unity, builds/wires RacingVfxSystem (PooledVfxLibrary + VFXPoolManager + SpeedWindPerimeter), and saves.
            RacingVfxPrefabBuilder.BuildAndWire();

            WireScene();
            Debug.Log("[AudioVfxPolishSceneWire] Completed idempotent prefab & scene wiring for Audio, VFX, and Polish.");
        }

        public static void WireScootyPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(ScootyPrefabPath);
            if (root == null)
            {
                throw new InvalidOperationException($"[AudioVfxPolishSceneWire] Could not load prefab at {ScootyPrefabPath}");
            }

            try
            {
                Transform visualPivot = FindDeepChild(root.transform, "VisualPivot");
                if (visualPivot == null) visualPivot = root.transform;
                ScootyMotor motor = root.GetComponent<ScootyMotor>();

                // Disable legacy duplicate particle emitters under VisualPivot (keep RideDust, WipeoutScrapeSparks, WindVFX_URP, CrashSparks/Dust)
                DeactivateLegacyChildIfPresent(visualPivot, "VFX_BoostFlame");
                DeactivateLegacyChildIfPresent(visualPivot, "VFX_DriftSmoke");
                DeactivateLegacyChildIfPresent(visualPivot, "VFX_DriftSparks");

                // 1. ExhaustBoostSocket under VisualPivot
                Transform exhaustSocket = EnsureChildTransform(visualPivot, "ExhaustBoostSocket", ExhaustSocketLocalPos);
                GameObject boostFlameGo = EnsurePrefabChildInstance(
                    exhaustSocket,
                    "VFX_BoostFlame",
                    RacingVfxPrefabBuilder.BoostFlamePrefabPath);
                GameObject boostHoloTrailGo = EnsurePrefabChildInstance(
                    exhaustSocket,
                    "VFX_BoostHoloTrail",
                    RacingVfxPrefabBuilder.BoostHoloTrailPrefabPath);

                ParticleSystem boostFlamePs = boostFlameGo != null ? boostFlameGo.GetComponent<ParticleSystem>() : null;
                ParticleSystem boostHoloPs = boostHoloTrailGo != null ? boostHoloTrailGo.GetComponent<ParticleSystem>() : null;
                TrailRenderer boostHoloTrail = boostHoloTrailGo != null ? boostHoloTrailGo.GetComponent<TrailRenderer>() : null;
                if (boostHoloTrail != null)
                {
                    boostHoloTrail.emitting = false;
                    boostHoloTrail.shadowCastingMode = ShadowCastingMode.Off;
                    boostHoloTrail.receiveShadows = false;
                }

                // 2. RearWheelContactSocket under VisualPivot
                Transform rearSocket = EnsureChildTransform(visualPivot, "RearWheelContactSocket", RearWheelSocketLocalPos);
                GameObject driftSmokeGo = EnsurePrefabChildInstance(
                    rearSocket,
                    "VFX_DriftSmoke",
                    RacingVfxPrefabBuilder.DriftSmokePrefabPath);
                GameObject driftSparksGo = EnsurePrefabChildInstance(
                    rearSocket,
                    "VFX_DriftSparks",
                    RacingVfxPrefabBuilder.DriftSparksPrefabPath);

                ParticleSystem driftSmokePs = driftSmokeGo != null ? driftSmokeGo.GetComponent<ParticleSystem>() : null;
                ParticleSystem driftSparksPs = driftSparksGo != null ? driftSparksGo.GetComponent<ParticleSystem>() : null;

                TrailRenderer driftSkidTrail = EnsureSkidTrailChild(visualPivot, rearSocket);

                // 3. Deduplicate ScootyView on prefab
                ScootyView scootyView = root.GetComponent<ScootyView>();
                if (scootyView != null)
                {
                    var viewSo = new SerializedObject(scootyView);
                    SetBoolProp(viewSo, "_legacyCameraJuiceEnabled", false);
                    SetBoolProp(viewSo, "_legacyVfxEnabled", false);
                    SetObjProp(viewSo, "_driftSkidTrail", driftSkidTrail);
                    viewSo.ApplyModifiedPropertiesWithoutUndo();
                }

                // 4. Attach & wire ScootyAudioEmitter
                ScootyAudioEmitter audioEmitter = GetOrAddComponent<ScootyAudioEmitter>(root);
                {
                    var so = new SerializedObject(audioEmitter);
                    SetObjProp(so, "_motor", motor);
                    SetBoolProp(so, "_isAI", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                // 5. Attach & wire CollisionVfxRelay
                CollisionVfxRelay collisionRelay = GetOrAddComponent<CollisionVfxRelay>(root);
                {
                    var so = new SerializedObject(collisionRelay);
                    SetObjProp(so, "_motor", motor);
                    SetBoolProp(so, "_isAI", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                // 6. Attach & wire ScootyVfxRig
                ScootyVfxRig vfxRig = GetOrAddComponent<ScootyVfxRig>(root);
                {
                    var so = new SerializedObject(vfxRig);
                    SetObjProp(so, "_motor", motor);
                    SetObjProp(so, "_visualPivot", visualPivot);
                    SetBoolProp(so, "_isAI", false);
                    SetObjProp(so, "_exhaustBoostSocket", exhaustSocket);
                    SetObjProp(so, "_rearWheelContactSocket", rearSocket);
                    SetObjProp(so, "_boostFlameVfx", boostFlamePs);
                    SetObjProp(so, "_boostHoloPulseVfx", boostHoloPs);
                    SetObjProp(so, "_boostHoloTrail", boostHoloTrail);
                    SetObjProp(so, "_driftSmokeVfx", driftSmokePs);
                    SetObjProp(so, "_driftSparksVfx", driftSparksPs);
                    SetObjProp(so, "_driftSkidTrail", driftSkidTrail);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                PrefabUtility.SaveAsPrefabAsset(root, ScootyPrefabPath);
                Debug.Log("[AudioVfxPolishSceneWire] Wired Scooty_Placeholder.prefab successfully.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        public static void WireScene()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            Camera mainCam = Camera.main;
            WebBridge webBridge = UnityEngine.Object.FindFirstObjectByType<WebBridge>(FindObjectsInactive.Include);
            GameFeelController gameFeel = UnityEngine.Object.FindFirstObjectByType<GameFeelController>(FindObjectsInactive.Include);
            RaceContextProvider raceContext = UnityEngine.Object.FindFirstObjectByType<RaceContextProvider>(FindObjectsInactive.Include);
            RacerFeedbackBridge feedbackBridge = UnityEngine.Object.FindFirstObjectByType<RacerFeedbackBridge>(FindObjectsInactive.Include);
            RacingUIController racingUi = UnityEngine.Object.FindFirstObjectByType<RacingUIController>(FindObjectsInactive.Include);
            SettingsPanelUI settingsUi = UnityEngine.Object.FindFirstObjectByType<SettingsPanelUI>(FindObjectsInactive.Include);
            GameSettingsApplier settingsApplier = UnityEngine.Object.FindFirstObjectByType<GameSettingsApplier>(FindObjectsInactive.Include);

            LocalScootyInput playerInput = UnityEngine.Object.FindFirstObjectByType<LocalScootyInput>(FindObjectsInactive.Include);
            GameObject playerGo = playerInput != null ? playerInput.gameObject : GameObject.Find("Scooty_Placeholder");
            ScootyMotor playerMotor = playerGo != null ? playerGo.GetComponent<ScootyMotor>() : null;
            Transform playerTransform = playerGo != null ? playerGo.transform : null;
            Rigidbody playerRb = playerGo != null ? playerGo.GetComponent<Rigidbody>() : null;

            // 1. Clean retired continuous VFX children under RacingVfxSystem
            GameObject vfxSystemGo = GameObject.Find("RacingVfxSystem");
            if (vfxSystemGo != null)
            {
                DestroyChildIfExists(vfxSystemGo.transform, "DriftSmokeContinuous");
                DestroyChildIfExists(vfxSystemGo.transform, "DriftSparksContinuous");
                DestroyChildIfExists(vfxSystemGo.transform, "BoostFlameContinuous");
            }

            // 2. AudioSystem + AudioManager
            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(AudioMixerBuilder.MixerAssetPath);
            AudioCueLibrarySO cueLibrary = AssetDatabase.LoadAssetAtPath<AudioCueLibrarySO>(AudioMixerBuilder.CueLibraryAssetPath);

            GameObject audioSystemGo = GameObject.Find("AudioSystem");
            if (audioSystemGo == null)
            {
                audioSystemGo = new GameObject("AudioSystem");
            }
            AudioManager audioManager = GetOrAddComponent<AudioManager>(audioSystemGo);
            {
                var so = new SerializedObject(audioManager);
                SetObjProp(so, "_simulationRunner", runner);
                SetObjProp(so, "_cueLibrary", cueLibrary);
                SetObjProp(so, "_audioMixer", mixer);
                SetObjProp(so, "_listenerTarget", mainCam != null ? mainCam.transform : null);
                SetObjProp(so, "_webBridge", webBridge);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 3. GameSettingsApplier
            if (settingsApplier != null)
            {
                var so = new SerializedObject(settingsApplier);
                SetObjProp(so, "_audioMixer", mixer);
                SetObjProp(so, "_gameFeelController", gameFeel);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 4. Deduplicate RacingUIController & RacerFeedbackBridge
            if (racingUi != null)
            {
                var so = new SerializedObject(racingUi);
                SetBoolProp(so, "_driveCountdownScale", false);
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            if (feedbackBridge != null)
            {
                var so = new SerializedObject(feedbackBridge);
                SetBoolProp(so, "_useCollisionRelayForBearable", true);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 5. Canvas_GameFeel (BoostSpeedLines + NearMissCallout)
            TMP_Text countdownText = ResolveCountdownText(racingUi);
            GameObject canvasGameFeel = EnsureCanvasGameFeel();
            WireBoostSpeedLines(canvasGameFeel, runner, playerMotor);
            WireNearMissCallout(canvasGameFeel, countdownText, out CanvasGroup nearMissCg, out TMP_Text nearMissText, out RectTransform nearMissRt);

            // 6. PolishSystem (CountdownSequencePolish, NearMissDetector, RaceResetGuard, UiSfxPanelBinder)
            GameObject polishGo = GameObject.Find("PolishSystem");
            if (polishGo == null)
            {
                polishGo = new GameObject("PolishSystem");
            }
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(polishGo);

            CountdownSequencePolish countdownPolish = GetOrAddComponent<CountdownSequencePolish>(polishGo);
            {
                var so = new SerializedObject(countdownPolish);
                SetObjProp(so, "_simulationRunner", runner);
                SetObjProp(so, "_countdownText", countdownText);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            NearMissDetector nearMissDetector = GetOrAddComponent<NearMissDetector>(polishGo);
            {
                var so = new SerializedObject(nearMissDetector);
                SetObjProp(so, "_simulationRunner", runner);
                SetObjProp(so, "_raceContextProvider", raceContext);
                SetObjProp(so, "_gameFeelController", gameFeel);
                SetObjProp(so, "_playerTransform", playerTransform);
                SetObjProp(so, "_playerRigidbody", playerRb);
                SetObjProp(so, "_calloutCanvasGroup", nearMissCg);
                SetObjProp(so, "_calloutText", nearMissText);
                SetObjProp(so, "_calloutRect", nearMissRt);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            RaceResetGuard resetGuard = GetOrAddComponent<RaceResetGuard>(polishGo);
            {
                var so = new SerializedObject(resetGuard);
                SetObjProp(so, "_nearMissDetector", nearMissDetector);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            UiSfxPanelBinder uiSfxBinder = GetOrAddComponent<UiSfxPanelBinder>(polishGo);
            {
                var so = new SerializedObject(uiSfxBinder);
                SetObjProp(so, "_racingUI", racingUi);
                SetObjProp(so, "_settingsUI", settingsUi);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // 7. Player Scooty scene instance references
            if (playerGo != null)
            {
                ScootyView playerView = playerGo.GetComponent<ScootyView>();
                if (playerView != null)
                {
                    var so = new SerializedObject(playerView);
                    SetBoolProp(so, "_legacyCameraJuiceEnabled", false);
                    SetBoolProp(so, "_legacyVfxEnabled", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                ScootyAudioEmitter playerAudio = playerGo.GetComponent<ScootyAudioEmitter>();
                if (playerAudio != null)
                {
                    var so = new SerializedObject(playerAudio);
                    SetObjProp(so, "_simulationRunner", runner);
                    SetObjProp(so, "_motor", playerMotor);
                    SetBoolProp(so, "_isAI", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                CollisionVfxRelay playerRelay = playerGo.GetComponent<CollisionVfxRelay>();
                if (playerRelay != null)
                {
                    var so = new SerializedObject(playerRelay);
                    SetObjProp(so, "_simulationRunner", runner);
                    SetObjProp(so, "_motor", playerMotor);
                    SetObjProp(so, "_feedbackBridge", feedbackBridge);
                    SetBoolProp(so, "_isAI", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }

                ScootyVfxRig playerRig = playerGo.GetComponent<ScootyVfxRig>();
                if (playerRig != null)
                {
                    var so = new SerializedObject(playerRig);
                    SetObjProp(so, "_simulationRunner", runner);
                    SetObjProp(so, "_motor", playerMotor);
                    SetBoolProp(so, "_isAI", false);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static GameObject EnsureCanvasGameFeel()
        {
            GameObject canvasGo = GameObject.Find("Canvas_GameFeel");
            if (canvasGo == null)
            {
                canvasGo = new GameObject("Canvas_GameFeel", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
                Canvas c = canvasGo.GetComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 15;

                CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }
            return canvasGo;
        }

        private static void WireBoostSpeedLines(GameObject canvasGameFeel, SimulationRunner runner, ScootyMotor playerMotor)
        {
            Transform existing = canvasGameFeel.transform.Find("BoostSpeedLines");
            GameObject go = existing != null ? existing.gameObject : new GameObject("BoostSpeedLines", typeof(RectTransform));
            if (existing == null)
            {
                go.transform.SetParent(canvasGameFeel.transform, false);
            }

            RectTransform rt = GetOrAddComponent<RectTransform>(go);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            rt.localScale = Vector3.one;

            Image img = GetOrAddComponent<Image>(go);
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(RacingVfxPrefabBuilder.BoostSpeedLinesSpritePath);
            img.sprite = sprite;
            img.color = new Color(0.75f, 0.96f, 1.0f, 0f);
            img.raycastTarget = false;
            img.preserveAspect = false;
            img.enabled = false;

            BoostSpeedLinesOverlay overlay = GetOrAddComponent<BoostSpeedLinesOverlay>(go);
            var so = new SerializedObject(overlay);
            SetObjProp(so, "_simulationRunner", runner);
            SetObjProp(so, "_speedLinesImage", img);
            SetObjProp(so, "_playerMotor", playerMotor);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WireNearMissCallout(
            GameObject canvasGameFeel,
            TMP_Text referenceText,
            out CanvasGroup canvasGroup,
            out TMP_Text tmpText,
            out RectTransform calloutRt)
        {
            Transform existing = canvasGameFeel.transform.Find("NearMissCallout");
            GameObject go = existing != null ? existing.gameObject : new GameObject("NearMissCallout", typeof(RectTransform));
            if (existing == null)
            {
                go.transform.SetParent(canvasGameFeel.transform, false);
            }

            calloutRt = GetOrAddComponent<RectTransform>(go);
            calloutRt.anchorMin = new Vector2(0.5f, 1f);
            calloutRt.anchorMax = new Vector2(0.5f, 1f);
            calloutRt.pivot = new Vector2(0.5f, 0.5f);
            calloutRt.anchoredPosition = new Vector2(0f, -155f);
            calloutRt.sizeDelta = new Vector2(440f, 70f);
            calloutRt.localScale = Vector3.one;

            canvasGroup = GetOrAddComponent<CanvasGroup>(go);
            canvasGroup.alpha = 0f;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.interactable = false;

            Transform textChild = go.transform.Find("NearMissText");
            GameObject textGo = textChild != null ? textChild.gameObject : new GameObject("NearMissText", typeof(RectTransform));
            if (textChild == null)
            {
                textGo.transform.SetParent(go.transform, false);
            }

            RectTransform textRt = GetOrAddComponent<RectTransform>(textGo);
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = Vector2.zero;
            textRt.offsetMax = Vector2.zero;
            textRt.localScale = Vector3.one;

            tmpText = GetOrAddComponent<TextMeshProUGUI>(textGo);
            tmpText.text = "NEAR MISS!";
            tmpText.fontSize = 42f;
            tmpText.fontStyle = FontStyles.Bold | FontStyles.Italic;
            tmpText.alignment = TextAlignmentOptions.Center;
            tmpText.color = new Color(0.0f, 0.898f, 1.0f, 1f); // Electric Cyan #00E5FF
            tmpText.raycastTarget = false;
            if (referenceText != null && referenceText.font != null)
            {
                tmpText.font = referenceText.font;
            }
            else if (TMP_Settings.defaultFontAsset != null)
            {
                tmpText.font = TMP_Settings.defaultFontAsset;
            }

            go.SetActive(false);
        }

        private static TMP_Text ResolveCountdownText(RacingUIController racingUi)
        {
            if (racingUi != null)
            {
                FieldInfo fi = typeof(RacingUIController).GetField("_countdownText", BindingFlags.Instance | BindingFlags.NonPublic);
                if (fi != null)
                {
                    TMP_Text txt = fi.GetValue(racingUi) as TMP_Text;
                    if (txt != null) return txt;
                }
            }

            GameObject countdownGo = GameObject.Find("CountdownText");
            return countdownGo != null ? countdownGo.GetComponent<TMP_Text>() : null;
        }

        private static Transform EnsureChildTransform(Transform parent, string childName, Vector3 localPosition)
        {
            Transform child = parent.Find(childName);
            if (child == null)
            {
                GameObject go = new GameObject(childName);
                child = go.transform;
                child.SetParent(parent, false);
            }

            child.localPosition = localPosition;
            child.localRotation = Quaternion.identity;
            child.localScale = Vector3.one;
            return child;
        }

        private static GameObject EnsurePrefabChildInstance(Transform parent, string expectedName, string prefabPath)
        {
            GameObject prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefabAsset == null)
            {
                Debug.LogError($"[AudioVfxPolishSceneWire] Missing VFX prefab at {prefabPath}");
                return null;
            }

            Transform existing = parent.Find(expectedName);
            if (existing != null)
            {
                GameObject existingAsset = PrefabUtility.GetCorrespondingObjectFromSource(existing.gameObject);
                if (existingAsset == prefabAsset)
                {
                    existing.localPosition = Vector3.zero;
                    existing.localRotation = Quaternion.identity;
                    existing.localScale = Vector3.one;
                    existing.gameObject.SetActive(true);
                    return existing.gameObject;
                }
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }

            GameObject inst = PrefabUtility.InstantiatePrefab(prefabAsset, parent) as GameObject;
            if (inst != null)
            {
                inst.name = expectedName;
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one;
            }
            return inst;
        }

        private static TrailRenderer EnsureSkidTrailChild(Transform visualPivot, Transform rearSocket)
        {
            Transform existingInSocket = rearSocket.Find("DriftSkidTrail");
            Transform legacyInPivot = visualPivot.Find("DriftSkidTrail");

            GameObject trailGo;
            if (existingInSocket != null)
            {
                trailGo = existingInSocket.gameObject;
                if (legacyInPivot != null && legacyInPivot != existingInSocket)
                {
                    UnityEngine.Object.DestroyImmediate(legacyInPivot.gameObject);
                }
            }
            else if (legacyInPivot != null)
            {
                trailGo = legacyInPivot.gameObject;
                trailGo.transform.SetParent(rearSocket, false);
            }
            else
            {
                trailGo = new GameObject("DriftSkidTrail");
                trailGo.transform.SetParent(rearSocket, false);
            }

            trailGo.transform.localPosition = SkidTrailInSocketLocalPos;
            trailGo.transform.localRotation = Quaternion.identity;
            trailGo.transform.localScale = Vector3.one;

            TrailRenderer tr = GetOrAddComponent<TrailRenderer>(trailGo);
            tr.emitting = false;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            tr.time = 0.85f;
            tr.minVertexDistance = 0.15f;
            tr.startWidth = 0.22f;
            tr.endWidth = 0.14f;

            Material skidMat = AssetDatabase.LoadAssetAtPath<Material>(RacingVfxPrefabBuilder.SkidTrailMatPath);
            if (skidMat != null)
            {
                tr.sharedMaterial = skidMat;
            }

            return tr;
        }

        private static void DeactivateLegacyChildIfPresent(Transform parent, string childName)
        {
            Transform child = parent.Find(childName);
            if (child == null) return;
            ParticleSystem ps = child.GetComponent<ParticleSystem>();
            if (ps != null)
            {
                ParticleSystem.EmissionModule em = ps.emission;
                em.rateOverTime = 0f;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            child.gameObject.SetActive(false);
        }

        private static void DestroyChildIfExists(Transform parent, string childName)
        {
            Transform child = parent.Find(childName);
            if (child != null)
            {
                UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
        }

        private static Transform FindDeepChild(Transform parent, string childName)
        {
            if (parent == null) return null;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform c = parent.GetChild(i);
                if (c.name == childName) return c;
                Transform nested = FindDeepChild(c, childName);
                if (nested != null) return nested;
            }
            return null;
        }

        private static T GetOrAddComponent<T>(GameObject go) where T : Component
        {
            T comp = go.GetComponent<T>();
            if (comp == null)
            {
                comp = go.AddComponent<T>();
            }
            return comp;
        }

        private static void SetObjProp(SerializedObject so, string propName, UnityEngine.Object value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
        }

        private static void SetBoolProp(SerializedObject so, string propName, bool value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.boolValue = value;
            }
        }
    }
}
