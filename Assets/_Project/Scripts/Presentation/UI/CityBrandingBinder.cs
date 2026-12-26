using KalyanRush.Core;
using TMPro;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Binds separate CityDrift wordmark, city badge, and optional Credits header
    /// TMP elements directly to a <see cref="CityDefinitionSO"/> (or <see cref="CityCatalogSO"/>)
    /// so future cities swap cleanly at runtime with zero per-frame allocations.
    /// </summary>
    [ExecuteAlways]
    public sealed class CityBrandingBinder : MonoBehaviour
    {
        private const string WordmarkText = "CITYDRIFT";
        private const string CreditsDetailsLine = "Built with Unity 6 URP\nFonts: Exo 2 & Chakra Petch (OFL-1.1)  \u2022  VFX: Vefects Wind VFX URP";

        [Header("City Data Source")]
        [SerializeField] private CityDefinitionSO _cityDefinition;
        [SerializeField] private CityCatalogSO _cityCatalog;

        [Header("Separate TMP Branding Targets")]
        [SerializeField] private TMP_Text _wordmarkText;
        [SerializeField] private TMP_Text _cityBadgeText;
        [SerializeField] private TMP_Text _subtitleTagText;
        [SerializeField] private TMP_Text _creditsText;

        public CityDefinitionSO ActiveCity => _cityDefinition != null ? _cityDefinition : (_cityCatalog != null ? _cityCatalog.ActiveCity : null);

        private void Awake()
        {
            ApplyBranding();
        }

        private void OnEnable()
        {
            ApplyBranding();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            ApplyBranding();
        }
#endif

        public void SetCity(CityDefinitionSO city)
        {
            _cityDefinition = city;
            ApplyBranding();
        }

        public void ApplyBranding()
        {
            if (_wordmarkText != null)
            {
                _wordmarkText.SetText(WordmarkText);
            }

            CityDefinitionSO city = ActiveCity;
            if (city == null)
            {
                return;
            }

            if (_cityBadgeText != null)
            {
                _cityBadgeText.SetText(city.CityDisplayName);
            }

            if (_subtitleTagText != null)
            {
                _subtitleTagText.SetText(city.SubtitleTag);
            }

            if (_creditsText != null)
            {
                _creditsText.text = $"{city.FullGameTitle}  \u2022  {CreditsDetailsLine}";
            }
        }
    }
}
