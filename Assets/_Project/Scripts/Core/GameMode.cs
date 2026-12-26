using System;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// High-level gameplay mode controlling AI competitor spawning and race trigger/failure systems.
    /// Defaults to <see cref="Race"/> so existing startup behavior remains unchanged unless <see cref="TestMode"/> is selected.
    /// </summary>
    public enum GameMode : byte
    {
        Race = 0,
        TestMode = 1
    }

    /// <summary>
    /// Immutable value-type ruleset resolved for a <see cref="GameMode"/> with zero heap allocations.
    /// </summary>
    public readonly struct GameModeRules
    {
        public readonly GameMode Mode;
        public readonly bool SpawnAICompetitors;
        public readonly bool EnableRaceTriggers;
        public readonly bool EnableRaceFailureStates;

        public GameModeRules(
            GameMode mode,
            bool spawnAICompetitors,
            bool enableRaceTriggers,
            bool enableRaceFailureStates)
        {
            Mode = mode;
            SpawnAICompetitors = spawnAICompetitors;
            EnableRaceTriggers = enableRaceTriggers;
            EnableRaceFailureStates = enableRaceFailureStates;
        }

        public static GameModeRules ForMode(GameMode mode)
        {
            return mode == GameMode.TestMode
                ? new GameModeRules(
                    GameMode.TestMode,
                    spawnAICompetitors: false,
                    enableRaceTriggers: false,
                    enableRaceFailureStates: false)
                : new GameModeRules(
                    GameMode.Race,
                    spawnAICompetitors: true,
                    enableRaceTriggers: true,
                    enableRaceFailureStates: true);
        }
    }

    /// <summary>
    /// Zero-GC, dependency-free runtime source of truth for the active <see cref="GameMode"/>.
    /// Survives scene loads and works with or without a scene-placed <see cref="GameModeManager"/>.
    /// </summary>
    public static class GameModeService
    {
        private static GameMode _currentMode = GameMode.Race;
        private static GameModeRules _currentRules = GameModeRules.ForMode(GameMode.Race);

        public static event Action<GameMode> OnGameModeChanged;

        public static GameMode CurrentMode => _currentMode;
        public static GameModeRules CurrentRules => _currentRules;
        public static bool IsRaceMode => _currentMode == GameMode.Race;
        public static bool IsTestMode => _currentMode == GameMode.TestMode;
        public static bool ShouldSpawnAICompetitors => _currentRules.SpawnAICompetitors;
        public static bool AreRaceTriggersEnabled => _currentRules.EnableRaceTriggers;
        public static bool AreRaceFailureStatesEnabled => _currentRules.EnableRaceFailureStates;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _currentMode = GameMode.Race;
            _currentRules = GameModeRules.ForMode(GameMode.Race);
            OnGameModeChanged = null;
        }

        public static void SetGameMode(GameMode mode)
        {
            GameMode normalized = mode == GameMode.TestMode ? GameMode.TestMode : GameMode.Race;
            if (_currentMode == normalized)
            {
                return;
            }

            _currentMode = normalized;
            _currentRules = GameModeRules.ForMode(normalized);
            OnGameModeChanged?.Invoke(_currentMode);
        }

        public static void SetRaceMode()
        {
            SetGameMode(GameMode.Race);
        }

        public static void SetTestMode()
        {
            SetGameMode(GameMode.TestMode);
        }

        /// <summary>
        /// Returns 0 in <see cref="GameMode.TestMode"/> and clamps non-negative counts in <see cref="GameMode.Race"/>.
        /// </summary>
        public static int ResolveAICompetitorCount(int requestedRaceCount)
        {
            if (!_currentRules.SpawnAICompetitors)
            {
                return 0;
            }

            return requestedRaceCount > 0 ? requestedRaceCount : 0;
        }
    }
}
