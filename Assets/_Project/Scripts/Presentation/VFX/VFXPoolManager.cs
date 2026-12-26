using System;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Presentation.VFX
{
    /// <summary>
    /// Unified VFX pool identifier wrapping the 5 core <see cref="VfxPoolKind"/> slots (0..4)
    /// and 5 extended/LOD slots (5..9).
    /// </summary>
    public enum ExtendedVfxKind : byte
    {
        LightScrapeSparks = 0,
        HeavyCrashImpact = 1,
        RespawnFlash = 2,
        VictoryPodiumConfetti = 3,
        VictoryFinishFlare = 4,
        LightScrapeSparksLod = 5,
        HeavyCrashImpactLod = 6,
        NearMissSpark = 7,
        BoostHoloPulse = 8,
        FinishGateConfetti = 9,
        BoostPickupBurst = 10,
        CoinPickupBurst = 11
    }

    /// <summary>
    /// Centralized zero-GC pooled VFX manager.
    /// Wraps <see cref="PooledVfxLibrary"/> for kinds 0..4 and manages pre-warmed ring-buffer pools
    /// for <see cref="ExtendedVfxKind"/> 5..9. Auto-routes AI crash requests to LOD variants.
    /// </summary>
    public sealed class VFXPoolManager : MonoBehaviour, ITickable
    {
        private const int ExtendedKindOffset = 5;
        private const int ExtendedKindCount = 7;

        [Serializable]
        public struct ExtendedPoolEntry
        {
            public ExtendedVfxKind kind;
            public ParticleSystem prefab;
            [Min(1)] public int poolSize;
        }

        public static VFXPoolManager Instance { get; private set; }

        [Header("Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private PooledVfxLibrary _coreLibrary;
        [SerializeField] private bool _autoInitializeOnAwake = true;

        [Header("Extended & LOD Pools (Kinds 5..9)")]
        [SerializeField] private ExtendedPoolEntry[] _extendedEntries = Array.Empty<ExtendedPoolEntry>();

        // Pre-allocated zero-GC ring-buffer pools indexed by (kind - 5).
        private readonly ParticleSystem[][] _extendedPools = new ParticleSystem[ExtendedKindCount][];
        private readonly Vector3[][] _extendedBaseScales = new Vector3[ExtendedKindCount][];
        private readonly int[] _extendedCursors = new int[ExtendedKindCount];

        private Transform _extendedPoolRoot;
        private IRaceFlowState _boundFlow;
        private RaceState _lastRaceState = RaceState.Home;
        private bool _isRegistered;
        private bool _initialized;

        public bool IsInitialized => _initialized;
        public PooledVfxLibrary CoreLibrary => _coreLibrary;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            Instance = this;

            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_coreLibrary == null)
            {
                _coreLibrary = GetComponent<PooledVfxLibrary>();
                if (_coreLibrary == null)
                {
                    _coreLibrary = FindFirstObjectByType<PooledVfxLibrary>();
                }
            }

            if (_autoInitializeOnAwake)
            {
                Initialize(_simulationRunner, _coreLibrary);
            }
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            BindFlow(RaceFlowHub.Flow);
            RegisterWithRunner();
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            UnbindFlow();
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Pre-warms core and extended ParticleSystem ring buffers and binds to <see cref="SimulationRunner"/>.
        /// Safe to invoke multiple times.
        /// </summary>
        public void Initialize(SimulationRunner runner, PooledVfxLibrary coreLibrary)
        {
            if (runner != null && runner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = runner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }
            else if (isActiveAndEnabled)
            {
                RegisterWithRunner();
            }

            if (coreLibrary != null)
            {
                _coreLibrary = coreLibrary;
            }

            if (_coreLibrary != null && !_coreLibrary.IsInitialized)
            {
                _coreLibrary.Initialize();
            }

            if (_initialized)
            {
                return;
            }

            if (_extendedPoolRoot == null)
            {
                GameObject rootObj = new GameObject("ExtendedVfxPoolInstances");
                _extendedPoolRoot = rootObj.transform;
                _extendedPoolRoot.SetParent(transform, false);
            }

            int entryCount = _extendedEntries != null ? _extendedEntries.Length : 0;
            for (int i = 0; i < entryCount; i++)
            {
                ExtendedPoolEntry entry = _extendedEntries[i];
                int slot = (int)entry.kind - ExtendedKindOffset;
                if (slot < 0 || slot >= ExtendedKindCount) continue;
                if (_extendedPools[slot] != null) continue;
                if (entry.prefab == null) continue;

                int count = entry.poolSize > 0 ? entry.poolSize : 2;
                ParticleSystem[] instances = new ParticleSystem[count];
                Vector3[] scales = new Vector3[count];

                for (int s = 0; s < count; s++)
                {
                    ParticleSystem ps = Instantiate(entry.prefab, _extendedPoolRoot, false);
                    ps.name = $"{entry.prefab.name}_Pool_{s}";
                    ConfigureInstance(ps);
                    scales[s] = ps.transform.localScale;
                    ps.gameObject.SetActive(false);
                    instances[s] = ps;
                }

                _extendedPools[slot] = instances;
                _extendedBaseScales[slot] = scales;
                _extendedCursors[slot] = 0;
            }

            _initialized = true;
        }

        /// <summary>
        /// Spawns a pooled one-shot ParticleSystem at the specified world pose.
        /// Automatically routes AI crash requests to LOD pools when configured.
        /// </summary>
        public ParticleSystem Spawn(ExtendedVfxKind kind, Vector3 position, Quaternion rotation, float scale = 1f, bool isAI = false)
        {
            if (!_initialized)
            {
                Initialize(_simulationRunner, _coreLibrary);
            }

            ExtendedVfxKind resolvedKind = kind;
            float resolvedScale = scale > 0.01f ? scale : 1f;

            if (isAI)
            {
                if (kind == ExtendedVfxKind.LightScrapeSparks)
                {
                    if (HasExtendedPool(ExtendedVfxKind.LightScrapeSparksLod))
                    {
                        resolvedKind = ExtendedVfxKind.LightScrapeSparksLod;
                    }
                    else
                    {
                        resolvedScale *= 0.65f;
                    }
                }
                else if (kind == ExtendedVfxKind.HeavyCrashImpact)
                {
                    if (HasExtendedPool(ExtendedVfxKind.HeavyCrashImpactLod))
                    {
                        resolvedKind = ExtendedVfxKind.HeavyCrashImpactLod;
                    }
                    else
                    {
                        resolvedScale *= 0.65f;
                    }
                }
            }

            int kindIndex = (int)resolvedKind;
            if (kindIndex < ExtendedKindOffset)
            {
                if (_coreLibrary == null)
                {
                    return null;
                }

                return _coreLibrary.SpawnOneShot((VfxPoolKind)(byte)resolvedKind, position, rotation, resolvedScale);
            }

            int slot = kindIndex - ExtendedKindOffset;
            if (slot < 0 || slot >= ExtendedKindCount)
            {
                return null;
            }

            ParticleSystem[] instances = _extendedPools[slot];
            if (instances == null || instances.Length == 0)
            {
                return null;
            }

            int idx = _extendedCursors[slot];
            _extendedCursors[slot] = (idx + 1) % instances.Length;

            ParticleSystem ps = instances[idx];
            if (ps == null)
            {
                return null;
            }

            Transform t = ps.transform;
            t.SetPositionAndRotation(position, rotation);

            Vector3 baseScale = _extendedBaseScales[slot][idx];
            t.localScale = baseScale * resolvedScale;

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
        /// Stops, clears, and deactivates all core and extended pooled VFX instances. Zero allocations.
        /// </summary>
        public void DespawnAll()
        {
            if (_coreLibrary != null)
            {
                _coreLibrary.DespawnAll();
            }

            for (int slot = 0; slot < ExtendedKindCount; slot++)
            {
                ParticleSystem[] instances = _extendedPools[slot];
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

                _extendedCursors[slot] = 0;
            }
        }

        public void Tick(float dt)
        {
            if (_boundFlow == null && RaceFlowHub.Flow != null)
            {
                BindFlow(RaceFlowHub.Flow);
            }
        }

        private bool HasExtendedPool(ExtendedVfxKind kind)
        {
            int slot = (int)kind - ExtendedKindOffset;
            return slot >= 0 && slot < ExtendedKindCount && _extendedPools[slot] != null && _extendedPools[slot].Length > 0;
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;
            UnbindFlow();

            _boundFlow = flow;
            if (_boundFlow != null)
            {
                _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
                _lastRaceState = _boundFlow.CurrentState;
            }
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow = null;
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            bool shouldDespawn = newState == RaceState.Home
                || (newState == RaceState.Countdown && _lastRaceState != RaceState.Countdown);

            if (shouldDespawn)
            {
                DespawnAll();
            }

            _lastRaceState = newState;
        }

        private void RegisterWithRunner()
        {
            if (_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Register(this);
            _isRegistered = true;
        }

        private void UnregisterFromRunner()
        {
            if (!_isRegistered || _simulationRunner == null) return;
            _simulationRunner.Unregister(this);
            _isRegistered = false;
        }

        private static void ConfigureInstance(ParticleSystem root)
        {
            ParticleSystem.MainModule main = root.main;
            main.playOnAwake = false;
            main.loop = false;
            main.stopAction = ParticleSystemStopAction.Disable;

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
