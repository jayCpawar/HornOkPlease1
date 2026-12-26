using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Enforces WebGL audio compression, mono/stereo, and load-type presets across
    /// <c>Assets/_Project/Audio/</c> and the reused Vefects wind loop clip,
    /// and validates that total compressed WebGL audio payload remains under 10 MB.
    /// </summary>
    public sealed class WebGLAudioImportPreset : AssetPostprocessor
    {
        private const string AudioRootFolder = "Assets/_Project/Audio";
        private const string BgmFolderPrefix = "Assets/_Project/Audio/BGM/";
        private const string AmbienceFolderPrefix = "Assets/_Project/Audio/Ambience/";
        private const string SfxFolderPrefix = "Assets/_Project/Audio/SFX/";
        private const string ReusedWindLoopPath = "Assets/Vefects/Wind VFX URP/SFX/SFX_Vefects_Wind_VFX_Wind_Loop_01.wav";
        private const string WebGLPlatform = "WebGL";
        private const float MaxPayloadBudgetMb = 10.0f;

        private enum AudioPresetCategory : byte
        {
            None = 0,
            ShortSfx = 1,
            LoopingSfxOrAmbience = 2,
            Bgm = 3
        }

        private void OnPreprocessAudio()
        {
            AudioPresetCategory category = ClassifyAssetPath(assetPath);
            if (category == AudioPresetCategory.None)
            {
                return;
            }

            AudioImporter importer = assetImporter as AudioImporter;
            if (importer == null)
            {
                return;
            }

            ApplyCategorySettings(importer, category);
        }

        [MenuItem("Tools/Kalyan Rush/Audio/Apply WebGL Audio Import Presets")]
        public static void ApplyAllWebGLAudioPresets()
        {
            var clipPaths = new List<string>(32);

            if (AssetDatabase.IsValidFolder(AudioRootFolder))
            {
                string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { AudioRootFolder });
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!string.IsNullOrEmpty(path) && !clipPaths.Contains(path))
                    {
                        clipPaths.Add(path);
                    }
                }
            }

            if (File.Exists(ReusedWindLoopPath) && !clipPaths.Contains(ReusedWindLoopPath))
            {
                clipPaths.Add(ReusedWindLoopPath);
            }

            if (clipPaths.Count == 0)
            {
                Debug.LogWarning("[WebGLAudioImportPreset] No audio clips found under Assets/_Project/Audio or Vefects Wind Loop.");
                return;
            }

            int reimportedCount = 0;
            double totalEstimatedWebGLBytes = 0.0;
            double totalImportedBytes = 0.0;
            var report = new StringBuilder(1024);

            for (int i = 0; i < clipPaths.Count; i++)
            {
                string path = clipPaths[i];
                AudioPresetCategory category = ClassifyAssetPath(path);
                if (category == AudioPresetCategory.None)
                {
                    continue;
                }

                AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null)
                {
                    continue;
                }

                if (ApplyCategorySettings(importer, category))
                {
                    importer.SaveAndReimport();
                    reimportedCount++;
                }

                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                {
                    double estWebGLBytes = EstimateWebGLVorbisBytes(clip, importer, category);
                    totalEstimatedWebGLBytes += estWebGLBytes;

                    long soundSize = TryGetEditorSoundSize(clip);
                    if (soundSize > 0)
                    {
                        totalImportedBytes += soundSize;
                    }

                    report.Append("  - ")
                          .Append(Path.GetFileName(path))
                          .Append(" [").Append(category).Append("] ")
                          .Append(clip.length.ToString("0.00")).Append("s, ")
                          .Append((estWebGLBytes / (1024.0 * 1024.0)).ToString("0.000")).AppendLine(" MB (WebGL est)");
                }
            }

            double totalWebGLMb = totalEstimatedWebGLBytes / (1024.0 * 1024.0);
            double totalImportedMb = totalImportedBytes / (1024.0 * 1024.0);
            bool isWebGLTarget = EditorUserBuildSettings.activeBuildTarget == BuildTarget.WebGL;
            double budgetCheckMb = (isWebGLTarget && totalImportedMb > 0.001) ? totalImportedMb : totalWebGLMb;

            string summary =
                $"[WebGLAudioImportPreset] Processed {clipPaths.Count} clips (reimported {reimportedCount}). " +
                $"Estimated WebGL Vorbis Payload: {totalWebGLMb:0.00} MB" +
                (totalImportedMb > 0.001 ? $" | Active-Target SoundSize: {totalImportedMb:0.00} MB" : string.Empty) +
                $"\n{report}";

            if (budgetCheckMb < MaxPayloadBudgetMb)
            {
                Debug.Log(summary);
            }
            else
            {
                Debug.LogError($"[WebGLAudioImportPreset] WebGL audio payload {budgetCheckMb:0.00} MB exceeds {MaxPayloadBudgetMb:0.0} MB budget!\n{summary}");
            }

            Debug.Assert(budgetCheckMb < MaxPayloadBudgetMb,
                $"[WebGLAudioImportPreset] Total WebGL compressed audio payload ({budgetCheckMb:0.00} MB) must be < {MaxPayloadBudgetMb:0.0} MB.");
        }

        private static AudioPresetCategory ClassifyAssetPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return AudioPresetCategory.None;
            }

            string normalized = path.Replace('\\', '/');

            if (string.Equals(normalized, ReusedWindLoopPath, StringComparison.OrdinalIgnoreCase))
            {
                return AudioPresetCategory.LoopingSfxOrAmbience;
            }

            if (normalized.StartsWith(BgmFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return AudioPresetCategory.Bgm;
            }

            if (normalized.StartsWith(AmbienceFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return AudioPresetCategory.LoopingSfxOrAmbience;
            }

            if (normalized.StartsWith(SfxFolderPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string fileName = Path.GetFileNameWithoutExtension(normalized);
                if (fileName.IndexOf("_Engine", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("_Screech", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    fileName.IndexOf("_Sustain", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return AudioPresetCategory.LoopingSfxOrAmbience;
                }

                return AudioPresetCategory.ShortSfx;
            }

            return AudioPresetCategory.None;
        }

        private static bool ApplyCategorySettings(AudioImporter importer, AudioPresetCategory category)
        {
            bool desiredMono;
            float desiredQuality;
            AudioClipLoadType desiredLoadType;

            switch (category)
            {
                case AudioPresetCategory.ShortSfx:
                    desiredMono = true;
                    desiredQuality = 0.70f;
                    desiredLoadType = AudioClipLoadType.DecompressOnLoad;
                    break;

                case AudioPresetCategory.LoopingSfxOrAmbience:
                    desiredMono = true;
                    desiredQuality = 0.55f;
                    desiredLoadType = AudioClipLoadType.CompressedInMemory;
                    break;

                case AudioPresetCategory.Bgm:
                    desiredMono = false;
                    desiredQuality = 0.55f;
                    desiredLoadType = AudioClipLoadType.CompressedInMemory;
                    break;

                default:
                    return false;
            }

            bool dirty = false;

            if (importer.forceToMono != desiredMono)
            {
                importer.forceToMono = desiredMono;
                dirty = true;
            }

            AudioImporterSampleSettings webglSettings = importer.GetOverrideSampleSettings(WebGLPlatform);
            if (!importer.ContainsSampleSettingsOverride(WebGLPlatform) ||
                webglSettings.compressionFormat != AudioCompressionFormat.Vorbis ||
                Mathf.Abs(webglSettings.quality - desiredQuality) > 0.005f ||
                webglSettings.loadType != desiredLoadType ||
                webglSettings.sampleRateSetting != AudioSampleRateSetting.OptimizeSampleRate)
            {
                webglSettings.compressionFormat = AudioCompressionFormat.Vorbis;
                webglSettings.quality = desiredQuality;
                webglSettings.loadType = desiredLoadType;
                webglSettings.sampleRateSetting = AudioSampleRateSetting.OptimizeSampleRate;
                importer.SetOverrideSampleSettings(WebGLPlatform, webglSettings);
                dirty = true;
            }

            AudioImporterSampleSettings defaultSettings = importer.defaultSampleSettings;
            if (defaultSettings.compressionFormat != AudioCompressionFormat.Vorbis ||
                Mathf.Abs(defaultSettings.quality - desiredQuality) > 0.005f ||
                defaultSettings.loadType != desiredLoadType)
            {
                defaultSettings.compressionFormat = AudioCompressionFormat.Vorbis;
                defaultSettings.quality = desiredQuality;
                defaultSettings.loadType = desiredLoadType;
                importer.defaultSampleSettings = defaultSettings;
                dirty = true;
            }

            return dirty;
        }

        private static double EstimateWebGLVorbisBytes(AudioClip clip, AudioImporter importer, AudioPresetCategory category)
        {
            if (clip == null) return 0.0;

            int channels = importer.forceToMono ? 1 : Mathf.Max(1, clip.channels);
            float quality = category == AudioPresetCategory.ShortSfx ? 0.70f : 0.55f;

            // Approximate Vorbis bitrate per channel: quality 0.55 -> ~56 kbps/ch, quality 0.70 -> ~72 kbps/ch
            double kbpsPerChannel = Mathf.Lerp(32f, 112f, Mathf.Clamp01(quality));
            double totalBits = clip.length * channels * kbpsPerChannel * 1000.0;
            // Add modest Ogg container overhead (~2 KB)
            return (totalBits / 8.0) + 2048.0;
        }

        private static long TryGetEditorSoundSize(AudioClip clip)
        {
            if (clip == null) return -1;

            try
            {
                Assembly editorAsm = typeof(UnityEditor.Editor).Assembly;
                Type audioUtilType = editorAsm.GetType("UnityEditor.AudioUtil");
                if (audioUtilType == null) return -1;

                MethodInfo getSoundSize = audioUtilType.GetMethod(
                    "GetSoundSize",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(AudioClip) },
                    null);
                if (getSoundSize != null)
                {
                    object result = getSoundSize.Invoke(null, new object[] { clip });
                    if (result is int intSize) return intSize;
                    if (result is long longSize) return longSize;
                }
            }
            catch
            {
                // Fallback gracefully to analytical Vorbis estimate when internal AudioUtil signature differs
            }

            return -1;
        }
    }
}
