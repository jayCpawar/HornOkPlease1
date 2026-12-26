using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Lightweight city branding definition for the CityDrift umbrella.
    /// Allows adding future cities without editing UI prefabs or scenes.
    /// </summary>
    [CreateAssetMenu(fileName = "City_New", menuName = "Kalyan Rush/Cities/City Definition")]
    public sealed class CityDefinitionSO : ScriptableObject
    {
        [Header("City Identity")]
        [SerializeField] private string _cityId = "kalyan";
        [SerializeField] private string _cityDisplayName = "KALYAN";
        [SerializeField] private string _fullGameTitle = "CityDrift Kalyan";
        [SerializeField] private string _sceneName = "02_KalyanLoop";
        [SerializeField] private string _subtitleTag = "Durgadi Loop";

        public string CityId => _cityId;
        public string CityDisplayName => _cityDisplayName;
        public string FullGameTitle => _fullGameTitle;
        public string SceneName => _sceneName;
        public string SubtitleTag => _subtitleTag;
    }
}
