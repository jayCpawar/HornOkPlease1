using System;
using System.Collections.Generic;
using KalyanRush.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Applies distinct body paint colors to a vehicle's target renderer/material slot
    /// defined by <see cref="VehicleDefinitionSO"/> using a static pooled Material cache.
    /// Avoids MaterialPropertyBlock entirely to preserve URP SRP Batcher compatibility,
    /// and cleanly releases all cached material instances on scene unload and domain reload.
    /// </summary>
    public sealed class VehicleAppearanceController : MonoBehaviour
    {
        private readonly struct ColorKey : IEquatable<ColorKey>
        {
            public readonly int BaseMaterialInstanceId;
            public readonly int ColorRgba;
            public readonly bool IsAggroVariant;

            public ColorKey(int baseMaterialInstanceId, Color color, bool isAggroVariant)
            {
                BaseMaterialInstanceId = baseMaterialInstanceId;
                int r = Mathf.Clamp(Mathf.RoundToInt(color.r * 255f), 0, 255);
                int g = Mathf.Clamp(Mathf.RoundToInt(color.g * 255f), 0, 255);
                int b = Mathf.Clamp(Mathf.RoundToInt(color.b * 255f), 0, 255);
                int a = Mathf.Clamp(Mathf.RoundToInt(color.a * 255f), 0, 255);
                ColorRgba = (r << 24) | (g << 16) | (b << 8) | a;
                IsAggroVariant = isAggroVariant;
            }

            public bool Equals(ColorKey other)
            {
                return BaseMaterialInstanceId == other.BaseMaterialInstanceId
                       && ColorRgba == other.ColorRgba
                       && IsAggroVariant == other.IsAggroVariant;
            }

            public override bool Equals(object obj)
            {
                return obj is ColorKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = BaseMaterialInstanceId;
                    hash = (hash * 397) ^ ColorRgba;
                    hash = (hash * 397) ^ (IsAggroVariant ? 1 : 0);
                    return hash;
                }
            }
        }

        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorPropertyId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorPropertyId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color AggroEmissionTint = new Color(1.0f, 0.28f, 0.10f, 1.0f);
        private const float AggroEmissionIntensity = 0.65f;

        private static readonly Dictionary<ColorKey, Material> s_materialCache = new Dictionary<ColorKey, Material>(32);
        private static readonly List<Material> s_tempDestroyList = new List<Material>(32);
        private static bool s_sceneHookRegistered;

        [Header("Target Paint Configuration")]
        [SerializeField] private string _bodyPaintRendererName = "VintagePinkScooter";
        [SerializeField] private int _bodyPaintMaterialSlot = 0;
        [SerializeField] private Color _defaultBodyColor = new Color(1.0f, 0.72f, 0.80f, 1.0f);

        private Renderer _targetRenderer;
        private Material _baseMaterial;
        private Material _normalCachedMaterial;
        private Material _aggroCachedMaterial;
        private Material[] _slotMaterialsBuffer;
        private Color _appliedBodyColor;
        private bool _isConfigured;
        private bool _isAggroActive;

        public Color AppliedBodyColor => _appliedBodyColor;
        public bool IsAggroVisualActive => _isAggroActive;
        public Renderer TargetBodyRenderer => _targetRenderer;
        public int TargetMaterialSlot => _bodyPaintMaterialSlot;
        public static int CachedMaterialCount => s_materialCache.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            if (s_sceneHookRegistered)
            {
                SceneManager.sceneUnloaded -= HandleSceneUnloaded;
                s_sceneHookRegistered = false;
            }

            ReleaseCachedMaterials();
        }

        private static void EnsureSceneUnloadHook()
        {
            if (s_sceneHookRegistered)
            {
                return;
            }

            SceneManager.sceneUnloaded += HandleSceneUnloaded;
            s_sceneHookRegistered = true;
        }

        private static void HandleSceneUnloaded(Scene unloadedScene)
        {
            ReleaseCachedMaterials();
        }

        /// <summary>
        /// Destroys all pooled body-paint Material instances created via this controller.
        /// Safe to call in both Play Mode and Edit Mode tests.
        /// </summary>
        public static void ReleaseCachedMaterials()
        {
            if (s_materialCache.Count == 0)
            {
                return;
            }

            s_tempDestroyList.Clear();
            foreach (KeyValuePair<ColorKey, Material> kvp in s_materialCache)
            {
                if (kvp.Value != null)
                {
                    s_tempDestroyList.Add(kvp.Value);
                }
            }

            s_materialCache.Clear();

            for (int i = 0; i < s_tempDestroyList.Count; i++)
            {
                Material mat = s_tempDestroyList[i];
                if (mat == null) continue;

                if (Application.isPlaying)
                {
                    Destroy(mat);
                }
                else
                {
                    DestroyImmediate(mat);
                }
            }

            s_tempDestroyList.Clear();
        }

        /// <summary>
        /// Configures renderer targeting from a <see cref="VehicleDefinitionSO"/> and applies the body color.
        /// </summary>
        public bool Configure(VehicleDefinitionSO definition, Color bodyColor)
        {
            if (definition != null)
            {
                _bodyPaintRendererName = definition.BodyPaintRendererName;
                _bodyPaintMaterialSlot = Mathf.Max(0, definition.BodyPaintMaterialSlot);
                _defaultBodyColor = definition.DefaultBodyColor;
            }

            return ApplyBodyColor(_bodyPaintRendererName, _bodyPaintMaterialSlot, bodyColor);
        }

        /// <summary>
        /// Applies a distinct body color to the currently configured renderer and material slot.
        /// </summary>
        public bool ApplyBodyColor(Color bodyColor)
        {
            return ApplyBodyColor(_bodyPaintRendererName, _bodyPaintMaterialSlot, bodyColor);
        }

        /// <summary>
        /// Resolves the target child renderer by name and swaps only the specified material slot
        /// to a cached Material instance sharing the exact same shader (no MaterialPropertyBlock).
        /// </summary>
        public bool ApplyBodyColor(string rendererName, int materialSlot, Color bodyColor)
        {
            EnsureSceneUnloadHook();

            _bodyPaintRendererName = rendererName;
            _bodyPaintMaterialSlot = Mathf.Max(0, materialSlot);
            _appliedBodyColor = bodyColor;

            _targetRenderer = ResolveTargetRenderer(transform, _bodyPaintRendererName);
            if (_targetRenderer == null)
            {
                _isConfigured = false;
                return false;
            }

            Material[] currentShared = _targetRenderer.sharedMaterials;
            if (currentShared == null || _bodyPaintMaterialSlot >= currentShared.Length)
            {
                _isConfigured = false;
                return false;
            }

            Material slotMat = currentShared[_bodyPaintMaterialSlot];
            if (slotMat == null)
            {
                _isConfigured = false;
                return false;
            }

            // Preserve original base material if re-applying color on an already-configured controller.
            if (_baseMaterial == null || _slotMaterialsBuffer == null || _slotMaterialsBuffer.Length != currentShared.Length)
            {
                _baseMaterial = slotMat;
                _slotMaterialsBuffer = new Material[currentShared.Length];
                for (int i = 0; i < currentShared.Length; i++)
                {
                    _slotMaterialsBuffer[i] = currentShared[i];
                }
            }

            _normalCachedMaterial = GetOrCreateCachedMaterial(_baseMaterial, bodyColor, isAggroVariant: false);
            _aggroCachedMaterial = GetOrCreateCachedMaterial(_baseMaterial, bodyColor, isAggroVariant: true);
            _isConfigured = _normalCachedMaterial != null;

            ApplyActiveSlotMaterial(_isAggroActive ? _aggroCachedMaterial : _normalCachedMaterial);
            return _isConfigured;
        }

        /// <summary>
        /// Zero-GC handler compatible with CompetitorUtilityBrain.OnAggroVisualStateChanged(bool).
        /// Swaps the target material slot between cached normal and subtle aggro emission variants.
        /// </summary>
        public void SetAggroVisualState(bool isAggro)
        {
            if (_isAggroActive == isAggro)
            {
                return;
            }

            _isAggroActive = isAggro;
            if (!_isConfigured || _targetRenderer == null)
            {
                return;
            }

            Material nextMat = isAggro ? _aggroCachedMaterial : _normalCachedMaterial;
            if (nextMat != null)
            {
                ApplyActiveSlotMaterial(nextMat);
            }
        }

        private void ApplyActiveSlotMaterial(Material targetMaterial)
        {
            if (_targetRenderer == null || _slotMaterialsBuffer == null || targetMaterial == null)
            {
                return;
            }

            if (_bodyPaintMaterialSlot < 0 || _bodyPaintMaterialSlot >= _slotMaterialsBuffer.Length)
            {
                return;
            }

            if (_slotMaterialsBuffer.Length == 1)
            {
                _slotMaterialsBuffer[0] = targetMaterial;
                _targetRenderer.sharedMaterial = targetMaterial;
                return;
            }

            _slotMaterialsBuffer[_bodyPaintMaterialSlot] = targetMaterial;
            _targetRenderer.sharedMaterials = _slotMaterialsBuffer;
        }

        private static Material GetOrCreateCachedMaterial(Material baseMaterial, Color bodyColor, bool isAggroVariant)
        {
            if (baseMaterial == null)
            {
                return null;
            }

            ColorKey key = new ColorKey(baseMaterial.GetInstanceID(), bodyColor, isAggroVariant);
            if (s_materialCache.TryGetValue(key, out Material cached) && cached != null)
            {
                return cached;
            }

            Material instance = new Material(baseMaterial)
            {
                name = isAggroVariant
                    ? $"{baseMaterial.name}_AI_{key.ColorRgba:X8}_Aggro"
                    : $"{baseMaterial.name}_AI_{key.ColorRgba:X8}",
                enableInstancing = baseMaterial.enableInstancing
            };

            if (instance.HasProperty(BaseColorPropertyId))
            {
                instance.SetColor(BaseColorPropertyId, bodyColor);
            }
            if (instance.HasProperty(LegacyColorPropertyId))
            {
                instance.SetColor(LegacyColorPropertyId, bodyColor);
            }

            if (isAggroVariant && instance.HasProperty(EmissionColorPropertyId))
            {
                instance.EnableKeyword("_EMISSION");
                Color emission = Color.Lerp(bodyColor, AggroEmissionTint, 0.65f) * AggroEmissionIntensity;
                emission.a = 1f;
                instance.SetColor(EmissionColorPropertyId, emission);
            }

            s_materialCache[key] = instance;
            return instance;
        }

        private static Renderer ResolveTargetRenderer(Transform root, string targetName)
        {
            if (root == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(targetName))
            {
                Renderer exact = FindRendererByName(root, targetName);
                if (exact != null)
                {
                    return exact;
                }
            }

            return root.GetComponentInChildren<MeshRenderer>(true);
        }

        private static Renderer FindRendererByName(Transform parent, string targetName)
        {
            if (string.Equals(parent.name, targetName, StringComparison.Ordinal))
            {
                Renderer direct = parent.GetComponent<Renderer>();
                if (direct != null)
                {
                    return direct;
                }
            }

            int childCount = parent.childCount;
            for (int i = 0; i < childCount; i++)
            {
                Renderer found = FindRendererByName(parent.GetChild(i), targetName);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
