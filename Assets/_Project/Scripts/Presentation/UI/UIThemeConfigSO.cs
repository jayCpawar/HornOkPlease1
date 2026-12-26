using TMPro;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Single Source of Truth for the official CityDrift Kalyan UI Design System.
    /// Holds the 5 exact sampled palette swatches, baked TMP SDF fonts (Exo 2 & Chakra Petch),
    /// and custom dark-glass cyan/gold rim sprites. Zero hardcoded hex colors elsewhere.
    /// </summary>
    [CreateAssetMenu(fileName = "UIThemeConfig", menuName = "Kalyan Rush/UI/UI Theme Config")]
    public sealed class UIThemeConfigSO : ScriptableObject
    {
        [Header("Official 5-Colour Palette (Sampled from Style Guide Card)")]
        [SerializeField] private Color _electricCyan = new Color32(0x00, 0xE5, 0xFF, 0xFF);   // #00E5FF
        [SerializeField] private Color _fieryOrange = new Color32(0xFF, 0x6B, 0x1A, 0xFF);    // #FF6B1A
        [SerializeField] private Color _metallicGold = new Color32(0xF5, 0xB8, 0x2E, 0xFF);   // #F5B82E
        [SerializeField] private Color _warmSandCream = new Color32(0xE6, 0xD5, 0xB8, 0xFF);  // #E6D5B8
        [SerializeField] private Color _darkCharcoal = new Color32(0x2D, 0x32, 0x3A, 0xFF);   // #2D323A

        [Header("Derived Translucent Fills")]
        [SerializeField] private Color _glassPanelFill = new Color32(0x2D, 0x32, 0x3A, 0xCC);
        [SerializeField] private Color _glassBackdropFill = new Color32(0x16, 0x1A, 0x20, 0xB8);
        [SerializeField] private Color _selectedCyanFill = new Color32(0x00, 0xE5, 0xFF, 0x42);
        [SerializeField] private Color _disabledSlateFill = new Color32(0x2D, 0x32, 0x3A, 0x73);

        [Header("Official Fonts (TMP SDF Static Assets)")]
        [SerializeField] private TMP_FontAsset _exo2BoldFont;
        [SerializeField] private TMP_FontAsset _exo2ItalicFont;
        [SerializeField] private TMP_FontAsset _chakraPetchBoldFont;
        [SerializeField] private TMP_FontAsset _chakraPetchMediumFont;

        [Header("Procedural Dark-Glass Sprites")]
        [SerializeField] private Sprite _angledPanelCyan;
        [SerializeField] private Sprite _angledPanelGold;
        [SerializeField] private Sprite _angledPanelOrange;
        [SerializeField] private Sprite _angledPanelNeutral;
        [SerializeField] private Sprite _angledPillSelectedCyan;
        [SerializeField] private Sprite _buttonPrimaryGold;
        [SerializeField] private Sprite _buttonSecondaryCyan;
        [SerializeField] private Sprite _speedGaugeDialBacking;
        [SerializeField] private Sprite _speedGaugeArcFill;
        [SerializeField] private Sprite _minimapCyanRing;
        [SerializeField] private Sprite _barTrackDarkGlass;
        [SerializeField] private Sprite _barFillWhite;

        public Color ElectricCyan => _electricCyan;
        public Color FieryOrange => _fieryOrange;
        public Color MetallicGold => _metallicGold;
        public Color WarmSandCream => _warmSandCream;
        public Color DarkCharcoal => _darkCharcoal;

        public Color GlassPanelFill => _glassPanelFill;
        public Color GlassBackdropFill => _glassBackdropFill;
        public Color SelectedCyanFill => _selectedCyanFill;
        public Color DisabledSlateFill => _disabledSlateFill;

        public TMP_FontAsset Exo2BoldFont => _exo2BoldFont;
        public TMP_FontAsset Exo2ItalicFont => _exo2ItalicFont;
        public TMP_FontAsset ChakraPetchBoldFont => _chakraPetchBoldFont;
        public TMP_FontAsset ChakraPetchMediumFont => _chakraPetchMediumFont;

        public Sprite AngledPanelCyan => _angledPanelCyan;
        public Sprite AngledPanelGold => _angledPanelGold;
        public Sprite AngledPanelOrange => _angledPanelOrange;
        public Sprite AngledPanelNeutral => _angledPanelNeutral;
        public Sprite AngledPillSelectedCyan => _angledPillSelectedCyan;
        public Sprite ButtonPrimaryGold => _buttonPrimaryGold;
        public Sprite ButtonSecondaryCyan => _buttonSecondaryCyan;
        public Sprite SpeedGaugeDialBacking => _speedGaugeDialBacking;
        public Sprite SpeedGaugeArcFill => _speedGaugeArcFill;
        public Sprite MinimapCyanRing => _minimapCyanRing;
        public Sprite BarTrackDarkGlass => _barTrackDarkGlass;
        public Sprite BarFillWhite => _barFillWhite;
    }
}
