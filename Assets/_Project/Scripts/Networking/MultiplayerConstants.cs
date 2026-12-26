using UnityEngine;

namespace KalyanRush.Networking
{
    /// <summary>
    /// Shared configuration constants for 5-9 player Distributed Authority room-code sessions.
    /// </summary>
    public static class MultiplayerConstants
    {
        public const int RecommendedMinPlayers = 5;
        public const int MaxPlayers = 9;
        public const int DefaultMaxPlayers = 9;
        public const int RoomCodeLength = 6;
        public const int DefaultLapCount = 3;
        public const int CountdownSeconds = 3;
        public const int CountdownSyncLeadMs = 1500;

        // Player properties (stored on UGS Session player metadata)
        public const string PropPlayerName = "name";
        public const string PropPlayerReady = "ready";
        public const string PropPlayerColorIndex = "color";

        // Session properties (authoritative room state managed by Session Owner)
        public const string SessionRaceState = "race_state";
        public const string SessionLapCount = "laps";
        public const string SessionStartUtcMs = "start_utc_ms";
        public const string SessionSlotOrder = "slots";

        // Race state string values
        public const string RaceStateLobby = "lobby";
        public const string RaceStateCountdown = "countdown";
        public const string RaceStateRacing = "racing";
        public const string RaceStateFinished = "finished";

        // Distinct vibrant scooty paints for up to 9 multiplayer riders.
        public static readonly Color[] RacerColors =
        {
            new Color32(0x00, 0xE5, 0xFF, 0xFF), // 0 - Electric Cyan
            new Color32(0xF5, 0xB8, 0x2E, 0xFF), // 1 - Metallic Gold
            new Color32(0xFF, 0x5C, 0x8A, 0xFF), // 2 - Hot Pink
            new Color32(0xFF, 0x6B, 0x1A, 0xFF), // 3 - Fiery Orange
            new Color32(0x4C, 0xF0, 0x6E, 0xFF), // 4 - Neon Lime
            new Color32(0x9E, 0x7B, 0xFF, 0xFF), // 5 - Electric Violet
            new Color32(0xFF, 0x3B, 0x3B, 0xFF), // 6 - Crimson Red
            new Color32(0x36, 0xF1, 0xCD, 0xFF), // 7 - Mint Aqua
            new Color32(0xFF, 0xE4, 0x5E, 0xFF), // 8 - Sunbeam Yellow
        };

        public static Color GetRacerColor(int colorIndex)
        {
            if (RacerColors.Length == 0)
            {
                return Color.white;
            }

            int idx = Mathf.Abs(colorIndex) % RacerColors.Length;
            return RacerColors[idx];
        }

        public static string NormalizeRoomCode(string rawCode)
        {
            if (string.IsNullOrWhiteSpace(rawCode))
            {
                return string.Empty;
            }

            return rawCode.Trim().ToUpperInvariant();
        }

        public static string SanitizePlayerName(string rawName, string fallback)
        {
            if (string.IsNullOrWhiteSpace(rawName))
            {
                return fallback;
            }

            string cleaned = rawName.Trim().Replace("|", "").Replace(",", "");
            if (cleaned.Length == 0)
            {
                return fallback;
            }

            if (cleaned.Length > 14)
            {
                cleaned = cleaned.Substring(0, 14);
            }

            return cleaned;
        }
    }
}
