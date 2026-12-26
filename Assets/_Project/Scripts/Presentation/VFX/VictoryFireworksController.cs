using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using UnityEngine;

namespace KalyanRush.Presentation.VFX
{
    /// <summary>
    /// Stylized, WebGL-safe Victory Fireworks controller in Electric Cyan, Metallic Gold,
    /// Fiery Orange, and Warm Cream. Runs on unscaled cadence + boosted simulationSpeed
    /// so rockets rise and burst gracefully during slow-motion. Zero runtime Instantiate/Destroy.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VictoryFireworksController : MonoBehaviour
    {
        [Header("Scene Dependencies")]
        [SerializeField] private RaceStateManager _raceStateManager;
        [SerializeField] private ParticleSystem[] _launchers = new ParticleSystem[0];

        [Header("Slow-Mo Pacing & SFX")]
        [SerializeField] private float _minBurstIntervalUnscaled = 0.65f;
        [SerializeField] private float _maxBurstIntervalUnscaled = 1.05f;
        [SerializeField] private float _slowMoSimulationSpeed = 2.6f;

        private bool _isPlaying;
        private float _nextBurstTimer;
        private int _launcherCursor;

        private void Awake()
        {
            if (_raceStateManager == null)
            {
                _raceStateManager = FindFirstObjectByType<RaceStateManager>();
            }
            StopAndClear();
        }

        private void OnEnable()
        {
            if (_raceStateManager == null) _raceStateManager = FindFirstObjectByType<RaceStateManager>();
            if (_raceStateManager != null)
            {
                _raceStateManager.OnRaceStateChanged -= HandleRaceStateChanged;
                _raceStateManager.OnRaceStateChanged += HandleRaceStateChanged;
            }
        }

        private void OnDisable()
        {
            if (_raceStateManager != null)
            {
                _raceStateManager.OnRaceStateChanged -= HandleRaceStateChanged;
            }
            StopAndClear();
        }

        private void OnDestroy()
        {
            StopAndClear();
        }

        private void Update()
        {
            if (!_isPlaying || _launchers == null || _launchers.Length == 0) return;

            _nextBurstTimer -= Time.unscaledDeltaTime;
            if (_nextBurstTimer <= 0f)
            {
                FireNextLauncher();
                _nextBurstTimer = Random.Range(_minBurstIntervalUnscaled, _maxBurstIntervalUnscaled);
            }
        }

        public void SetLaunchers(ParticleSystem[] launchers)
        {
            _launchers = launchers;
        }

        public void StartFireworks()
        {
            _isPlaying = true;
            _nextBurstTimer = 0.05f;
            _launcherCursor = 0;

            if (_launchers != null)
            {
                for (int i = 0; i < _launchers.Length; i++)
                {
                    ParticleSystem ps = _launchers[i];
                    if (ps == null) continue;
                    var main = ps.main;
                    main.simulationSpeed = _slowMoSimulationSpeed;
                }
            }
        }

        public void StopAndClear()
        {
            _isPlaying = false;
            if (_launchers == null) return;

            for (int i = 0; i < _launchers.Length; i++)
            {
                ParticleSystem ps = _launchers[i];
                if (ps == null) continue;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void HandleRaceStateChanged(RaceState nextState)
        {
            if (nextState == RaceState.Finished)
            {
                StartFireworks();
            }
            else
            {
                StopAndClear();
            }
        }

        private void FireNextLauncher()
        {
            if (_launchers == null || _launchers.Length == 0) return;

            ParticleSystem ps = _launchers[_launcherCursor % _launchers.Length];
            _launcherCursor++;
            if (ps == null) return;

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Play(true);

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayPickupSfx(null, isBoost: false, pitch: Random.Range(0.85f, 1.18f));
            }
        }
    }
}
