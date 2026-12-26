using System;
using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Economy;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UIImage = UnityEngine.UI.Image;

namespace KalyanRush.Presentation.UI
{
    /// <summary>
    /// Animated Victory Screen COINS breakdown popup:
    /// - Header ("COINS")
    /// - 3 top Star Challenge cards (1ST · NORMAL, WRECK 3, UNDER X:XX)
    /// - Pooled itemized reward rows with staggered ~0.12s reveal & coin-tick SFX
    /// - Dashed divider + animated TOTAL count-up (click/tap to skip)
    /// - Footer with mode label & 3-pip WIN STREAK indicator.
    /// </summary>
    public sealed class CoinsBreakdownPopupUI : MonoBehaviour, IPointerClickHandler
    {
        [Serializable]
        public struct StarCardUI
        {
            public UIImage StarIcon;
            public TMP_Text TitleText;
            public UIImage ProgressFill;
            public TMP_Text ProgressText;
        }

        [Serializable]
        public struct RewardRowUI
        {
            public GameObject Root;
            public TMP_Text LabelText;
            public TMP_Text MultiplierText;
            public TMP_Text CoinsText;
        }

        private const float RowRevealInterval = 0.12f;
        private const float TotalCountDuration = 0.45f;

        private static readonly Color GoldColor = new Color32(0xF5, 0xB8, 0x2E, 0xFF);
        private static readonly Color DimGreyColor = new Color32(0x6E, 0x76, 0x82, 0xFF);
        private static readonly Color CyanFillColor = new Color32(0x00, 0xE5, 0xFF, 0xFF);
        private static readonly Color PipEmptyColor = new Color32(0x3E, 0x45, 0x52, 0xFF);

        [Header("Star Challenge Cards (3)")]
        [SerializeField] private StarCardUI[] _starCards = new StarCardUI[3];

        [Header("Pooled Reward Rows")]
        [SerializeField] private RewardRowUI[] _rows = Array.Empty<RewardRowUI>();

        [Header("Total & Footer")]
        [SerializeField] private TMP_Text _totalCoinsText;
        [SerializeField] private TMP_Text _modeLabelText;
        [SerializeField] private UIImage[] _winStreakPips = new UIImage[3];

        private RaceCoinCalculator _calculator;
        private int _activeRowCount;
        private int _revealedRowCount;
        private float _revealTimer;
        private int _targetTotal;
        private float _countTimer;
        private bool _isAnimating;
        private bool _countingTotal;

        private void OnEnable()
        {
            if (_calculator == null)
            {
                _calculator = RaceCoinCalculator.Instance != null
                    ? RaceCoinCalculator.Instance
                    : FindFirstObjectByType<RaceCoinCalculator>();
            }

            if (_calculator != null)
            {
                _calculator.OnBreakdownReady -= HandleBreakdownReady;
                _calculator.OnBreakdownReady += HandleBreakdownReady;

                if (_calculator.LatestBreakdown != null && _calculator.LatestBreakdown.LineItems.Count > 0)
                {
                    BindBreakdown(_calculator.LatestBreakdown);
                }
            }
        }

        private void OnDisable()
        {
            if (_calculator != null)
            {
                _calculator.OnBreakdownReady -= HandleBreakdownReady;
            }
        }

        private void Update()
        {
            if (!_isAnimating) return;

            float dt = Time.unscaledDeltaTime;
            if (_revealedRowCount < _activeRowCount)
            {
                _revealTimer -= dt;
                if (_revealTimer <= 0f)
                {
                    RevealNextRow();
                    _revealTimer = RowRevealInterval;
                }
                return;
            }

            if (!_countingTotal)
            {
                _countingTotal = true;
                _countTimer = 0f;
            }

            _countTimer += dt;
            float t = TotalCountDuration > 0.001f ? Mathf.Clamp01(_countTimer / TotalCountDuration) : 1f;
            int displayed = Mathf.RoundToInt(Mathf.Lerp(0f, _targetTotal, 1f - (1f - t) * (1f - t)));
            SetFormattedInt(_totalCoinsText, displayed, plusPrefix: false);

            if (t >= 1f)
            {
                _isAnimating = false;
                _countingTotal = false;
                SetFormattedInt(_totalCoinsText, _targetTotal, plusPrefix: false);
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            SkipAnimation();
        }

        public void SkipAnimation()
        {
            if (!_isAnimating) return;

            while (_revealedRowCount < _activeRowCount)
            {
                if (_revealedRowCount < _rows.Length && _rows[_revealedRowCount].Root != null)
                {
                    _rows[_revealedRowCount].Root.SetActive(true);
                }
                _revealedRowCount++;
            }

            _isAnimating = false;
            _countingTotal = false;
            SetFormattedInt(_totalCoinsText, _targetTotal, plusPrefix: false);
        }

        public void BindBreakdown(RaceCoinBreakdown breakdown)
        {
            if (breakdown == null) return;

            // 1. Star Challenge Cards
            for (int i = 0; i < _starCards.Length && i < breakdown.Stars.Length; i++)
            {
                StarChallengeResult star = breakdown.Stars[i];
                StarCardUI card = _starCards[i];
                if (card.StarIcon != null)
                {
                    card.StarIcon.color = star.Earned ? GoldColor : DimGreyColor;
                }
                if (card.TitleText != null)
                {
                    card.TitleText.text = star.Title;
                }
                if (card.ProgressFill != null)
                {
                    card.ProgressFill.fillAmount = star.Progress01;
                    card.ProgressFill.color = star.Earned ? GoldColor : CyanFillColor;
                }
                if (card.ProgressText != null)
                {
                    card.ProgressText.text = star.ProgressText;
                }
            }

            // 2. Populate Pooled Rows (initially hidden for staggered reveal)
            _activeRowCount = Mathf.Min(breakdown.LineItems.Count, _rows.Length);
            for (int i = 0; i < _rows.Length; i++)
            {
                RewardRowUI row = _rows[i];
                if (row.Root == null) continue;

                if (i < _activeRowCount)
                {
                    CoinRewardLineItem item = breakdown.LineItems[i];
                    if (row.LabelText != null) row.LabelText.text = item.Label;
                    if (row.MultiplierText != null)
                    {
                        if (item.ShowMultiplier && item.Count > 0)
                        {
                            row.MultiplierText.gameObject.SetActive(true);
                            row.MultiplierText.SetText("\u00D7{0}", item.Count);
                        }
                        else
                        {
                            row.MultiplierText.gameObject.SetActive(false);
                        }
                    }
                    if (row.CoinsText != null)
                    {
                        SetFormattedInt(row.CoinsText, item.Coins, plusPrefix: true);
                    }
                }

                row.Root.SetActive(false);
            }

            // 3. Footer & Win Streak Pips
            if (_modeLabelText != null)
            {
                _modeLabelText.text = breakdown.ModeLabel;
            }
            for (int i = 0; i < _winStreakPips.Length; i++)
            {
                if (_winStreakPips[i] != null)
                {
                    _winStreakPips[i].color = i < breakdown.WinStreak ? GoldColor : PipEmptyColor;
                }
            }

            // 4. Start Staggered Reveal
            _targetTotal = breakdown.TotalCoins;
            _revealedRowCount = 0;
            _revealTimer = 0.08f;
            _countingTotal = false;
            _isAnimating = _activeRowCount > 0 || _targetTotal > 0;
            SetFormattedInt(_totalCoinsText, 0, plusPrefix: false);
        }

        private void HandleBreakdownReady(RaceCoinBreakdown breakdown)
        {
            BindBreakdown(breakdown);
        }

        private void RevealNextRow()
        {
            if (_revealedRowCount < _rows.Length && _rows[_revealedRowCount].Root != null)
            {
                _rows[_revealedRowCount].Root.SetActive(true);
            }

            if (AudioManager.Instance != null)
            {
                AudioManager.Instance.PlayPickupSfx(null, isBoost: false, pitch: 0.95f + _revealedRowCount * 0.05f);
            }

            _revealedRowCount++;
        }

        private static void SetFormattedInt(TMP_Text target, int value, bool plusPrefix)
        {
            if (target == null) return;
            target.text = plusPrefix ? $"+{value:N0}" : $"{value:N0}";
        }
    }
}
