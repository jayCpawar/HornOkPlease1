using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Data-driven configuration asset for default startup mode, target track scene, and race AI count.
    /// </summary>
    [CreateAssetMenu(fileName = "GameModeConfig", menuName = "Kalyan Rush/Game Mode Config")]
    public sealed class GameModeConfigSO : ScriptableObject
    {
        [Header("Default Startup Mode")]
        [SerializeField] private GameMode _defaultMode = GameMode.Race;

        [Header("Target Track Scene")]
        [SerializeField] private string _defaultRaceSceneName = "02_KalyanLoop";

        [Header("Competitors (Race Mode Only)")]
        [Min(0)]
        [SerializeField] private int _defaultAICompetitorCount = 5;

        public GameMode DefaultMode => _defaultMode;
        public string DefaultRaceSceneName => _defaultRaceSceneName;
        public int DefaultAICompetitorCount => _defaultAICompetitorCount;

        public int GetAICompetitorCount(GameMode mode)
        {
            return mode == GameMode.TestMode ? 0 : Mathf.Max(0, _defaultAICompetitorCount);
        }
    }
}
