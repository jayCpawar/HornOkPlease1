using System;
using System.IO;
using KalyanRush.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent editor wiring tool for Game Feel config, CameraShakePivot,
    /// radial crash vignette overlay, and GameFeelController in 02_KalyanLoop.unity.
    /// Uses reflection/SerializedObject to keep KalyanRush.Editor decoupled from KalyanRush.Presentation.
    /// </summary>
    public static class GameFeelSceneWire
    {
        private const string ConfigFolder = "Assets/_Project/Configs";
        private const string ConfigAssetPath = ConfigFolder + "/GameFeelConfig.asset";
        private const string VignetteSpritePath = ConfigFolder + "/CrashVignetteSprite.png";
        private const string ConfigTypeName = "KalyanRush.Presentation.GameFeelConfigSO, KalyanRush.Presentation";
        private const string ControllerTypeName = "KalyanRush.Presentation.GameFeelController, KalyanRush.Presentation";
        private const string ScootyViewTypeName = "KalyanRush.Presentation.ScootyView, KalyanRush.Presentation";
        private const string RaceContextTypeName = "KalyanRush.Presentation.RaceContextProvider, KalyanRush.Presentation";

        [MenuItem("Tools/Kalyan Rush/Wire Game Feel")]
        public static void WireScene()
        {
            Type configType = Type.GetType(ConfigTypeName);
            Type controllerType = Type.GetType(ControllerTypeName);
            if (configType == null || controllerType == null)
            {
                throw new InvalidOperationException(
                    "GameFeelConfigSO or GameFeelController type not found. Ensure KalyanRush.Presentation compiled cleanly.");
            }

            EnsureFolder(ConfigFolder);

            ScriptableObject configAsset = LoadOrCreateConfig(configType);
            Sprite vignetteSprite = LoadOrCreateRadialVignetteSprite();

            Camera mainCam = Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = GameObject.Find("Main Camera");
                if (camGo != null) mainCam = camGo.GetComponent<Camera>();
            }
            if (mainCam == null)
            {
                throw new InvalidOperationException("Main Camera not found in the active scene.");
            }

            Transform shakePivot = EnsureCameraShakePivot(mainCam.transform);
            Image vignetteImage = EnsureCrashVignetteOverlay(vignetteSprite);

            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>();
            Component raceContext = FindFirstComponentOfTypeName(RaceContextTypeName);

            Transform playerTransform = null;
            Transform visualPivot = null;
            Component scootyView = FindFirstComponentOfTypeName(ScootyViewTypeName);
            if (scootyView != null)
            {
                playerTransform = scootyView.transform;
                SerializedObject viewSo = new SerializedObject(scootyView);
                SerializedProperty vpProp = viewSo.FindProperty("_visualPivot");
                if (vpProp != null && vpProp.objectReferenceValue is Transform vp)
                {
                    visualPivot = vp;
                }
            }

            GameObject controllerGo = GameObject.Find("GameFeelController");
            Component controller = null;
            if (controllerGo != null)
            {
                controller = controllerGo.GetComponent(controllerType);
            }
            if (controller == null)
            {
                controller = FindFirstComponentOfTypeName(ControllerTypeName);
                if (controller != null)
                {
                    controllerGo = controller.gameObject;
                }
            }
            if (controllerGo == null)
            {
                controllerGo = new GameObject("GameFeelController");
                Undo.RegisterCreatedObjectUndo(controllerGo, "Create GameFeelController");
            }
            if (controller == null)
            {
                controller = controllerGo.AddComponent(controllerType);
            }

            SerializedObject so = new SerializedObject(controller);
            SetObjectRef(so, "_config", configAsset);
            SetObjectRef(so, "_simulationRunner", runner);
            SetObjectRef(so, "_chaseCamera", mainCam);
            SetObjectRef(so, "_cameraShakePivot", shakePivot);
            SetObjectRef(so, "_playerTransform", playerTransform);
            SetObjectRef(so, "_visualPivot", visualPivot);
            SetObjectRef(so, "_crashVignetteImage", vignetteImage);
            SetObjectRef(so, "_raceContextProvider", raceContext);
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(controller);
            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
                EditorSceneManager.SaveScene(activeScene);
            }

            Debug.Log($"[GameFeelSceneWire] Wired GameFeelController in '{activeScene.name}' " +
                      $"(Config={ConfigAssetPath}, ShakePivot={shakePivot.name}, " +
                      $"Player={(playerTransform != null ? playerTransform.name : "null")}, " +
                      $"VisualPivot={(visualPivot != null ? visualPivot.name : "null")}, " +
                      $"Vignette={(vignetteImage != null ? vignetteImage.name : "null")}, " +
                      $"RaceContext={(raceContext != null ? raceContext.name : "null")}).");
        }

        private static ScriptableObject LoadOrCreateConfig(Type configType)
        {
            ScriptableObject existing = AssetDatabase.LoadAssetAtPath(ConfigAssetPath, configType) as ScriptableObject;
            if (existing != null)
            {
                return existing;
            }

            ScriptableObject created = ScriptableObject.CreateInstance(configType);
            AssetDatabase.CreateAsset(created, ConfigAssetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return created;
        }

        private static Sprite LoadOrCreateRadialVignetteSprite()
        {
            Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(VignetteSpritePath);
            if (existing != null)
            {
                return existing;
            }

            const int size = 256;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float edge = Mathf.InverseLerp(0.45f, 1.12f, dist);
                    float alpha = edge * edge;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, false);

            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            File.WriteAllBytes(VignetteSpritePath, png);

            AssetDatabase.ImportAsset(VignetteSpritePath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(VignetteSpritePath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(VignetteSpritePath);
        }

        private static Transform EnsureCameraShakePivot(Transform mainCamTransform)
        {
            Transform existing = mainCamTransform.Find("CameraShakePivot");
            if (existing != null)
            {
                existing.localPosition = Vector3.zero;
                existing.localRotation = Quaternion.identity;
                existing.localScale = Vector3.one;
                return existing;
            }

            GameObject pivotGo = new GameObject("CameraShakePivot");
            Undo.RegisterCreatedObjectUndo(pivotGo, "Create CameraShakePivot");
            pivotGo.transform.SetParent(mainCamTransform, false);
            pivotGo.transform.localPosition = Vector3.zero;
            pivotGo.transform.localRotation = Quaternion.identity;
            pivotGo.transform.localScale = Vector3.one;
            return pivotGo.transform;
        }

        private static Image EnsureCrashVignetteOverlay(Sprite vignetteSprite)
        {
            GameObject canvasGo = GameObject.Find("Canvas_GameFeel");
            Canvas canvas;
            if (canvasGo == null)
            {
                canvasGo = new GameObject("Canvas_GameFeel");
                Undo.RegisterCreatedObjectUndo(canvasGo, "Create Canvas_GameFeel");
                canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 15;

                CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
            }
            else
            {
                canvas = canvasGo.GetComponent<Canvas>();
                if (canvas == null) canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 15;
            }

            Transform existingImg = canvasGo.transform.Find("CrashVignetteOverlay");
            GameObject imgGo;
            if (existingImg != null)
            {
                imgGo = existingImg.gameObject;
            }
            else
            {
                imgGo = new GameObject("CrashVignetteOverlay", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                Undo.RegisterCreatedObjectUndo(imgGo, "Create CrashVignetteOverlay");
                imgGo.transform.SetParent(canvasGo.transform, false);
            }

            RectTransform rt = imgGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Image img = imgGo.GetComponent<Image>();
            img.sprite = vignetteSprite;
            img.type = Image.Type.Simple;
            img.preserveAspect = false;
            img.raycastTarget = false;
            img.color = new Color(1f, 1f, 1f, 0f);
            img.enabled = false;

            return img;
        }

        private static Component FindFirstComponentOfTypeName(string assemblyQualifiedName)
        {
            Type type = Type.GetType(assemblyQualifiedName);
            if (type == null) return null;
            return UnityEngine.Object.FindFirstObjectByType(type) as Component;
        }

        private static void SetObjectRef(SerializedObject so, string propName, UnityEngine.Object value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;

            string[] parts = assetPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
