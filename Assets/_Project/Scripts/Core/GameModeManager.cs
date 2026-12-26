using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Core
{
    /// <summary>
    /// Persistent DontDestroyOnLoad manager exposing Inspector- and UI-friendly entry points
    /// for switching between Race and TestMode and loading the target circuit scene.
    /// Has zero Update/FixedUpdate overhead.
    /// </summary>
    public sealed class GameModeManager : MonoBehaviour
    {
        private const string FallbackRaceSceneName = "02_KalyanLoop";

        [Header("Optional Config Asset")]
        [SerializeField] private GameModeConfigSO _config;

        [Header("Fallback Defaults (used when no config asset is assigned)")]
        [SerializeField] private GameMode _defaultMode = GameMode.Race;
        [SerializeField] private string _defaultRaceSceneName = FallbackRaceSceneName;
        [Min(0)]
        [SerializeField] private int _defaultAICompetitorCount = 5;
        [SerializeField] private bool _applyDefaultModeOnAwake = true;

        public static GameModeManager Instance { get; private set; }

        public event Action<GameMode> OnGameModeChanged;

        public GameMode CurrentMode => GameModeService.CurrentMode;
        public GameModeRules CurrentRules => GameModeService.CurrentRules;
        public bool IsRaceMode => GameModeService.IsRaceMode;
        public bool IsTestMode => GameModeService.IsTestMode;
        public GameModeConfigSO Config => _config;

        public string ActiveRaceSceneName
        {
            get
            {
                if (_config != null && !string.IsNullOrEmpty(_config.DefaultRaceSceneName))
                {
                    return _config.DefaultRaceSceneName;
                }

                return !string.IsNullOrEmpty(_defaultRaceSceneName)
                    ? _defaultRaceSceneName
                    : FallbackRaceSceneName;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Instance = null;
        }

        /// <summary>
        /// Returns the active persistent manager, lazily creating one marked DontDestroyOnLoad if absent.
        /// Safe to call from menu UI without requiring scene edits.
        /// </summary>
        public static GameModeManager EnsureInstance()
        {
            if (Instance != null)
            {
                return Instance;
            }

            GameObject go = new GameObject("GameModeManager");
            GameModeManager manager = go.AddComponent<GameModeManager>();
            manager._applyDefaultModeOnAwake = false;
            return manager;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            GameModeService.OnGameModeChanged -= HandleServiceModeChanged;
            GameModeService.OnGameModeChanged += HandleServiceModeChanged;

            if (_applyDefaultModeOnAwake)
            {
                GameMode startupMode = _config != null ? _config.DefaultMode : _defaultMode;
                GameModeService.SetGameMode(startupMode);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                GameModeService.OnGameModeChanged -= HandleServiceModeChanged;
                Instance = null;
            }
        }

        public void SetGameMode(GameMode mode)
        {
            GameModeService.SetGameMode(mode);
        }

        public void StartRaceMode()
        {
            StartRaceMode(ActiveRaceSceneName);
        }

        public void StartRaceMode(string sceneName)
        {
            GameModeService.SetGameMode(GameMode.Race);
            LoadSceneIfValid(sceneName);
        }

        public void StartTestMode()
        {
            StartTestMode(ActiveRaceSceneName);
        }

        public void StartTestMode(string sceneName)
        {
            GameModeService.SetGameMode(GameMode.TestMode);
            LoadSceneIfValid(sceneName);
        }

        public int GetAllowedAICompetitorCount()
        {
            if (_config != null)
            {
                return _config.GetAICompetitorCount(GameModeService.CurrentMode);
            }

            return GameModeService.ResolveAICompetitorCount(_defaultAICompetitorCount);
        }

        private void HandleServiceModeChanged(GameMode mode)
        {
            OnGameModeChanged?.Invoke(mode);
        }

        private static void LoadSceneIfValid(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
            {
                return;
            }

            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        }
    }
}
