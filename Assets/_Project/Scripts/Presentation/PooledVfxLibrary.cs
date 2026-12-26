using System;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Fixed set of pooled one-shot VFX kinds pre-warmed for zero-GC racing gameplay.
    /// </summary>
    public enum VfxPoolKind : byte
    {
        LightScrapeSparks = 0,
        HeavyCrashImpact = 1,
        RespawnFlash = 2,
        VictoryPodiumConfetti = 3,
        VictoryFinishFlare = 4
    }

    /// <summary>
    /// Lightweight zero-GC pre-warmed object pool for ParticleSystem prefabs.
    /// Pre-allocates fixed arrays in <see cref="Initialize"/> with zero runtime Instantiate/Destroy.
    /// </summary>
    public sealed class PooledVfxLibrary : MonoBehaviour
    {
        private const int KindCount = 5;

        [Serializable]
        public struct PoolEntry
        {
            public VfxPoolKind kind;
            public ParticleSystem prefab;
            [Min(1)] public int poolSize;
        }

        [Header("Pool Configuration")]
        [SerializeField] private bool _autoInitializeOnAwake = true;
        [SerializeField] private PoolEntry[] _entries = Array.Empty<PoolEntry>();

        // Fixed pre-allocated arrays indexed by (int)VfxPoolKind (zero dictionary/list churn at runtime).
        private readonly ParticleSystem[][] _pools = new ParticleSystem[KindCount][];
        private readonly Vector3[][] _baseScales = new Vector3[KindCount][];
        private readonly int[] _cursors = new int[KindCount];
        private readonly bool[] _warnedMissing = new bool[KindCount];

        private Transform _poolRoot;
        private bool _initialized;

        public bool IsInitialized => _initialized;

        private void Awake()
        {
            if (_autoInitializeOnAwake)
            {
                Initialize();
            }
        }

        /// <summary>
        /// Pre-warms fixed ParticleSystem arrays for every configured <see cref="VfxPoolKind"/>.
        /// Safe to call multiple times; subsequent calls are no-ops.
        /// </summary>
        public void Initialize()
        {
            if (_initialized) return;

            if (_poolRoot == null)
            {
                GameObject rootObj = new GameObject("PooledVfxInstances");
                _poolRoot = rootObj.transform;
                _poolRoot.SetParent(transform, false);
            }

            int entryCount = _entries != null ? _entries.Length : 0;
            for (int i = 0; i < entryCount; i++)
            {
                PoolEntry entry = _entries[i];
                int kindIndex = (int)entry.kind;
                if (kindIndex < 0 || kindIndex >= KindCount) continue;
                if (_pools[kindIndex] != null) continue;

                if (entry.prefab == null)
                {
                    if (!_warnedMissing[kindIndex])
                    {
                        _warnedMissing[kindIndex] = true;
                        Debug.LogWarning($"[PooledVfxLibrary] Missing prefab for {entry.kind}.");
                    }
                    continue;
                }

                int count = entry.poolSize > 0 ? entry.poolSize : 2;
                ParticleSystem[] instances = new ParticleSystem[count];
                Vector3[] scales = new Vector3[count];

                for (int s = 0; s < count; s++)
                {
                    ParticleSystem ps = Instantiate(entry.prefab, _poolRoot, false);
                    ps.name = $"{entry.prefab.name}_Pool_{s}";
                    ConfigureInstance(ps);
                    scales[s] = ps.transform.localScale;
                    ps.gameObject.SetActive(false);
                    instances[s] = ps;
                }

                _pools[kindIndex] = instances;
                _baseScales[kindIndex] = scales;
                _cursors[kindIndex] = 0;
            }

            _initialized = true;
        }

        /// <summary>
        /// Spawns a pre-warmed one-shot ParticleSystem from the pool using a zero-GC ring buffer.
        /// </summary>
        public ParticleSystem SpawnOneShot(VfxPoolKind kind, Vector3 position, Quaternion rotation, float scale = 1f)
        {
            if (!_initialized)
            {
                Initialize();
            }

            int kindIndex = (int)kind;
            if (kindIndex < 0 || kindIndex >= KindCount) return null;

            ParticleSystem[] instances = _pools[kindIndex];
            if (instances == null || instances.Length == 0)
            {
                return null;
            }

            int idx = _cursors[kindIndex];
            _cursors[kindIndex] = (idx + 1) % instances.Length;

            ParticleSystem ps = instances[idx];
            if (ps == null) return null;

            Transform t = ps.transform;
            t.SetPositionAndRotation(position, rotation);

            float safeScale = scale > 0.01f ? scale : 1f;
            Vector3 baseScale = _baseScales[kindIndex][idx];
            t.localScale = baseScale * safeScale;

            GameObject go = ps.gameObject;
            if (!go.activeSelf)
            {
                go.SetActive(true);
            }

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Play(true);
            return ps;
        }

        /// <summary>
        /// Stops, clears, and deactivates every pooled ParticleSystem instance. Zero allocations.
        /// </summary>
        public void DespawnAll()
        {
            for (int k = 0; k < KindCount; k++)
            {
                ParticleSystem[] instances = _pools[k];
                if (instances == null) continue;

                for (int i = 0; i < instances.Length; i++)
                {
                    ParticleSystem ps = instances[i];
                    if (ps == null) continue;

                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    GameObject go = ps.gameObject;
                    if (go.activeSelf)
                    {
                        go.SetActive(false);
                    }
                }

                _cursors[k] = 0;
            }
        }

        private static void ConfigureInstance(ParticleSystem root)
        {
            ParticleSystem.MainModule main = root.main;
            main.playOnAwake = false;
            main.loop = false;
            main.stopAction = ParticleSystemStopAction.Disable;

            // Ensure child emitters never auto-play on enable before the pool triggers them.
            ParticleSystem[] children = root.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < children.Length; i++)
            {
                ParticleSystem child = children[i];
                if (child == root) continue;
                ParticleSystem.MainModule childMain = child.main;
                childMain.playOnAwake = false;
                childMain.loop = false;
            }
        }
    }
}
