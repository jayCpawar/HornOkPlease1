using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Single centralized Update/FixedUpdate driver for the active scene.
    /// Eliminates per-MonoBehaviour C++-to-WASM interop overhead in WebGL.
    /// </summary>
    public sealed class SimulationRunner : MonoBehaviour
    {
        private const int DefaultCapacity = 64;

        private readonly List<ITickable> _tickables = new List<ITickable>(DefaultCapacity);
        private readonly List<IFixedTickable> _fixedTickables = new List<IFixedTickable>(DefaultCapacity);

        private readonly List<ITickable> _pendingAddTickables = new List<ITickable>(16);
        private readonly List<ITickable> _pendingRemoveTickables = new List<ITickable>(16);
        private readonly List<IFixedTickable> _pendingAddFixedTickables = new List<IFixedTickable>(16);
        private readonly List<IFixedTickable> _pendingRemoveFixedTickables = new List<IFixedTickable>(16);

        private bool _isTicking;
        private bool _isFixedTicking;

        public bool IsPaused { get; set; }

        private void Awake()
        {
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
            // Cap D3D12 queued frames to 1 with vSyncCount=1 so WaitForLastPresentation never escalates into single-digit freezes.
            if (QualitySettings.maxQueuedFrames != 1)
            {
                QualitySettings.maxQueuedFrames = 1;
            }
            if (QualitySettings.vSyncCount == 0)
            {
                QualitySettings.vSyncCount = 1;
            }
#endif
        }

        public void Register(ITickable tickable)
        {
            RegisterInternal(tickable, _isTicking, _tickables, _pendingAddTickables, _pendingRemoveTickables);
        }

        public void Unregister(ITickable tickable)
        {
            UnregisterInternal(tickable, _isTicking, _tickables, _pendingAddTickables, _pendingRemoveTickables);
        }

        public void Register(IFixedTickable fixedTickable)
        {
            RegisterInternal(fixedTickable, _isFixedTicking, _fixedTickables, _pendingAddFixedTickables, _pendingRemoveFixedTickables);
        }

        public void Unregister(IFixedTickable fixedTickable)
        {
            UnregisterInternal(fixedTickable, _isFixedTicking, _fixedTickables, _pendingAddFixedTickables, _pendingRemoveFixedTickables);
        }

        private void Update()
        {
            if (IsPaused) return;

            float dt = Time.deltaTime;
            _isTicking = true;

            int count = _tickables.Count;
            for (int i = 0; i < count; i++)
            {
                _tickables[i].Tick(dt);
            }

            _isTicking = false;
            FlushPending(_tickables, _pendingRemoveTickables, _pendingAddTickables);
        }

        private void FixedUpdate()
        {
            if (IsPaused) return;

            float fixedDt = Time.fixedDeltaTime;
            _isFixedTicking = true;

            int count = _fixedTickables.Count;
            for (int i = 0; i < count; i++)
            {
                _fixedTickables[i].FixedTick(fixedDt);
            }

            _isFixedTicking = false;
            FlushPending(_fixedTickables, _pendingRemoveFixedTickables, _pendingAddFixedTickables);
        }

        private static void RegisterInternal<T>(
            T item,
            bool isIterating,
            List<T> active,
            List<T> pendingAdd,
            List<T> pendingRemove) where T : class
        {
            if (item == null) return;

            if (isIterating)
            {
                pendingRemove.Remove(item);
                if (!active.Contains(item) && !pendingAdd.Contains(item))
                {
                    pendingAdd.Add(item);
                }
                return;
            }

            if (!active.Contains(item))
            {
                active.Add(item);
            }
        }

        private static void UnregisterInternal<T>(
            T item,
            bool isIterating,
            List<T> active,
            List<T> pendingAdd,
            List<T> pendingRemove) where T : class
        {
            if (item == null) return;

            if (isIterating)
            {
                pendingAdd.Remove(item);
                if (active.Contains(item) && !pendingRemove.Contains(item))
                {
                    pendingRemove.Add(item);
                }
                return;
            }

            active.Remove(item);
        }

        private static void FlushPending<T>(List<T> active, List<T> pendingRemove, List<T> pendingAdd) where T : class
        {
            int removeCount = pendingRemove.Count;
            if (removeCount > 0)
            {
                for (int i = 0; i < removeCount; i++)
                {
                    active.Remove(pendingRemove[i]);
                }
                pendingRemove.Clear();
            }

            int addCount = pendingAdd.Count;
            if (addCount > 0)
            {
                for (int i = 0; i < addCount; i++)
                {
                    T item = pendingAdd[i];
                    if (!active.Contains(item))
                    {
                        active.Add(item);
                    }
                }
                pendingAdd.Clear();
            }
        }
    }
}
