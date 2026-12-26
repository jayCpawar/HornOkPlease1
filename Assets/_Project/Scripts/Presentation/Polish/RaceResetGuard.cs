using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.VFX;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Presentation.Polish
{
    /// <summary>
    /// Guarantees clean, leak-free transitions on <see cref="RaceState.Home"/>,
    /// <see cref="RaceState.Countdown"/>, and <see cref="SceneManager.sceneUnloaded"/>:
    /// resets audio loops/ducking, despawns pooled VFX, resets near-miss tracking,
    /// and clears player/AI <c>DriftSkidTrail</c> <see cref="TrailRenderer"/>s.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RaceResetGuard : MonoBehaviour
    {
        private const string DriftSkidTrailName = "DriftSkidTrail";

        [Header("Dependencies")]
        [SerializeField] private NearMissDetector _nearMissDetector;

        private IRaceFlowState _boundFlow;

        public void Configure(NearMissDetector nearMissDetector)
        {
            _nearMissDetector = nearMissDetector;
        }

        private void Awake()
        {
            if (_nearMissDetector == null)
            {
                _nearMissDetector = FindFirstObjectByType<NearMissDetector>(FindObjectsInactive.Include);
            }
        }

        private void OnEnable()
        {
            RaceFlowHub.OnFlowRegistered += HandleFlowRegistered;
            SceneManager.sceneUnloaded += HandleSceneUnloaded;
            BindFlow(RaceFlowHub.Flow);
        }

        private void OnDisable()
        {
            RaceFlowHub.OnFlowRegistered -= HandleFlowRegistered;
            SceneManager.sceneUnloaded -= HandleSceneUnloaded;
            UnbindFlow();
        }

        /// <summary>
        /// Performs a complete presentation cleanup across audio, VFX pools, near-miss state, and skid trails.
        /// </summary>
        public void ExecuteReset()
        {
            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.ResetForRaceTransition();
            }

            if (VFXPoolManager.Instance != null)
            {
                VFXPoolManager.Instance.DespawnAll();
            }

            if (_nearMissDetector == null)
            {
                _nearMissDetector = FindFirstObjectByType<NearMissDetector>(FindObjectsInactive.Include);
            }

            if (_nearMissDetector != null)
            {
                _nearMissDetector.ResetState();
            }

            ClearAllDriftSkidTrails();
        }

        private void ClearAllDriftSkidTrails()
        {
            TrailRenderer[] trails = FindObjectsByType<TrailRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (trails == null) return;

            for (int i = 0; i < trails.Length; i++)
            {
                TrailRenderer trail = trails[i];
                if (trail == null) continue;

                if (trail.name == DriftSkidTrailName || trail.GetComponentInParent<ScootyView>(true) != null)
                {
                    trail.emitting = false;
                    trail.Clear();
                }
            }
        }

        private void HandleFlowRegistered(IRaceFlowState flow)
        {
            BindFlow(flow);
        }

        private void HandleRaceStateChanged(RaceState newState)
        {
            if (newState == RaceState.Home || newState == RaceState.Countdown)
            {
                ExecuteReset();
            }
        }

        private void HandleSceneUnloaded(Scene unloadedScene)
        {
            ExecuteReset();
        }

        private void BindFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(_boundFlow, flow)) return;

            UnbindFlow();
            _boundFlow = flow;
            if (_boundFlow == null) return;

            _boundFlow.OnRaceStateChanged += HandleRaceStateChanged;
        }

        private void UnbindFlow()
        {
            if (_boundFlow == null) return;
            _boundFlow.OnRaceStateChanged -= HandleRaceStateChanged;
            _boundFlow = null;
        }
    }
}
