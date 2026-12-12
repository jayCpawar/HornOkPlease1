using System;
using UnityEditor;

namespace JayPortfolio.EditorTools
{
    /// <summary>
    /// Ensures Unity's cached WebGLTemplateManager refreshes cleanly whenever WebGL templates
    /// are imported or modified (since Unity caches WebGL templates per AppDomain).
    /// Also provides quick menu actions to refresh or select the JayPortfolio template.
    /// </summary>
    public class JayPortfolioTemplateRefresh : AssetPostprocessor
    {
        private const string PrefCooldownKey = "JayPortfolio_WebGL_LastReload";
        private const string TemplateId = "PROJECT:JayPortfolio";

        private static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || BuildPipeline.isBuildingPlayer)
                return;

            bool touchedWebGLTemplate =
                HasWebGLTemplatePath(importedAssets) ||
                HasWebGLTemplatePath(deletedAssets) ||
                HasWebGLTemplatePath(movedAssets) ||
                HasWebGLTemplatePath(movedFromAssetPaths);

            if (!touchedWebGLTemplate) return;

            // Cooldown prevents repeated reloads when batch-importing multiple template files.
            double now = EditorApplication.timeSinceStartup;
            float last = SessionState.GetFloat(PrefCooldownKey, -100f);
            if (now - last < 3.0) return;

            SessionState.SetFloat(PrefCooldownKey, (float)now);
            EditorApplication.delayCall += () =>
            {
                if (!EditorApplication.isCompiling && !BuildPipeline.isBuildingPlayer)
                    EditorUtility.RequestScriptReload();
            };
        }

        private static bool HasWebGLTemplatePath(string[] paths)
        {
            if (paths == null) return false;
            for (int i = 0; i < paths.Length; i++)
            {
                string p = paths[i];
                if (string.IsNullOrEmpty(p)) continue;
                if (p.StartsWith("Assets/WebGLTemplates/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        [MenuItem("Tools/Jay Portfolio/Select JayPortfolio WebGL Template", false, 100)]
        public static void SelectJayPortfolioTemplate()
        {
            PlayerSettings.WebGL.template = TemplateId;
            AssetDatabase.SaveAssets();
            SettingsService.OpenProjectSettings("Project/Player");
            EditorUtility.RequestScriptReload();
        }

        [MenuItem("Tools/Jay Portfolio/Refresh WebGL Template List", false, 101)]
        public static void RefreshTemplateList()
        {
            EditorUtility.RequestScriptReload();
        }
    }
}
