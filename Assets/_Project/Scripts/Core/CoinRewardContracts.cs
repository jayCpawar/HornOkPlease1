using System;
using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Extensible itemized receipt row for the Victory Screen COINS breakdown popup.
    /// </summary>
    [Serializable]
    public struct CoinRewardLineItem
    {
        public string Label;
        public int Count;
        public int Coins;
        public bool ShowMultiplier;

        public CoinRewardLineItem(string label, int count, int coins, bool showMultiplier)
        {
            Label = label;
            Count = count;
            Coins = coins;
            ShowMultiplier = showMultiplier;
        }
    }

    /// <summary>
    /// Per-star challenge card data displayed at the top of the COINS breakdown popup.
    /// </summary>
    [Serializable]
    public struct StarChallengeResult
    {
        public string Title;
        public float Progress01;
        public string ProgressText;
        public bool Earned;
        public bool NewlyUnlocked;

        public StarChallengeResult(string title, float progress01, string progressText, bool earned, bool newlyUnlocked)
        {
            Title = title;
            Progress01 = Mathf.Clamp01(progress01);
            ProgressText = progressText;
            Earned = earned;
            NewlyUnlocked = newlyUnlocked;
        }
    }

    /// <summary>
    /// Complete immutable-style summary produced by RaceCoinCalculator at race completion.
    /// </summary>
    public sealed class RaceCoinBreakdown
    {
        public readonly List<CoinRewardLineItem> LineItems = new List<CoinRewardLineItem>(12);
        public readonly StarChallengeResult[] Stars = new StarChallengeResult[3];
        public int TotalCoins;
        public int WinStreak;
        public string ModeLabel = "Normal rivals";
    }
}
