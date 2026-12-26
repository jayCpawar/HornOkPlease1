using System;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Top-level playable game loop state shared across Race Flow, UI, Game Feel, and VFX.
    /// </summary>
    public enum RaceState : byte
    {
        Home = 0,
        Countdown = 1,
        Racing = 2,
        Paused = 3,
        Finished = 4
    }

    /// <summary>
    /// Value-type standing snapshot for a single racer (player or AI competitor).
    /// Zero-GC friendly for HUD rankings and Victory results screen.
    /// </summary>
    public readonly struct RacerStandingEntry
    {
        public readonly int RacerId;
        public readonly string DisplayName;
        public readonly Color BodyColor;
        public readonly bool IsPlayer;
        public readonly int Rank;
        public readonly int CompletedLaps;
        public readonly float NormalizedProgress;
        public readonly float RaceProgressTotal;
        public readonly float TotalTimeSeconds;
        public readonly float BestLapSeconds;
        public readonly bool IsFinished;

        public RacerStandingEntry(
            int racerId,
            string displayName,
            Color bodyColor,
            bool isPlayer,
            int rank,
            int completedLaps,
            float normalizedProgress,
            float raceProgressTotal,
            float totalTimeSeconds,
            float bestLapSeconds,
            bool isFinished)
        {
            RacerId = racerId;
            DisplayName = displayName;
            BodyColor = bodyColor;
            IsPlayer = isPlayer;
            Rank = rank;
            CompletedLaps = completedLaps;
            NormalizedProgress = normalizedProgress;
            RaceProgressTotal = raceProgressTotal;
            TotalTimeSeconds = totalTimeSeconds;
            BestLapSeconds = bestLapSeconds;
            IsFinished = isFinished;
        }
    }

    /// <summary>
    /// Immutable summary payload broadcast when the player completes a Race.
    /// Full standings array is read zero-GC from <see cref="IRaceFlowState.GetStandingsNonAlloc"/>.
    /// </summary>
    public readonly struct RaceResultSummary
    {
        public readonly int FinalRank;
        public readonly int TotalRacers;
        public readonly int TotalLaps;
        public readonly float TotalTimeSeconds;
        public readonly float BestLapSeconds;
        public readonly GameMode ActiveGameMode;
        public readonly bool IsPodium;
        public readonly bool IsVictory;

        public RaceResultSummary(
            int finalRank,
            int totalRacers,
            int totalLaps,
            float totalTimeSeconds,
            float bestLapSeconds,
            GameMode activeGameMode)
        {
            FinalRank = finalRank;
            TotalRacers = totalRacers;
            TotalLaps = totalLaps;
            TotalTimeSeconds = totalTimeSeconds;
            BestLapSeconds = bestLapSeconds;
            ActiveGameMode = activeGameMode;
            IsPodium = finalRank >= 1 && finalRank <= 3;
            IsVictory = finalRank == 1;
        }
    }

    /// <summary>
    /// Read-only race flow state, events, and UI command surface.
    /// </summary>
    public interface IRaceFlowState
    {
        RaceState CurrentState { get; }
        GameMode ActiveGameMode { get; }
        int SelectedLapCount { get; }
        int CurrentLap { get; }
        int TotalLaps { get; }
        int CurrentPosition { get; }
        int TotalRacers { get; }
        float RaceElapsedTime { get; }
        float CurrentLapTime { get; }
        float BestLapTime { get; }
        bool IsWrongWay { get; }
        int CountdownSecondsRemaining { get; }
        RaceResultSummary LastResult { get; }

        event Action<RaceState> OnRaceStateChanged;
        event Action<int> OnCountdownTick;
        event Action OnFinalLapStarted;
        event Action<RaceResultSummary> OnRaceFinished;
        event Action<int, int> OnPositionChanged;

        int GetStandingsNonAlloc(RacerStandingEntry[] buffer);

        void SelectLapCount(int laps);
        void StartRace(int lapCount = -1);
        void StartTestMode();
        void TogglePause();
        void SetPaused(bool paused);
        void RestartRace();
        void ReturnToHome();
    }

    /// <summary>
    /// Decoupled read-only player vehicle telemetry and impact events consumed by VFX and Game Feel.
    /// Keeps presentation juice isolated from core vehicle physics.
    /// </summary>
    public interface IRacerFeedbackEvents
    {
        float SpeedNormalized { get; }
        float SpeedKmh { get; }
        bool IsDrifting { get; }
        float DriftDirection { get; }
        bool IsBoosting { get; }
        bool IsGrounded { get; }
        float BoostAmount { get; }

        /// <summary>
        /// Fired on wall/barrier/competitor impacts: (contactPoint, contactNormal, impactSpeed, hitCompetitor).
        /// </summary>
        event Action<Vector3, Vector3, float, bool> OnCollisionImpact;

        /// <summary>
        /// Fired when high-speed crash or manual reset triggers a respawn.
        /// </summary>
        event Action OnRespawnTriggered;
    }

    /// <summary>
    /// Lightweight static hub giving UI, Game Feel, and VFX zero-GC access to the active race flow
    /// and player feedback source without FindObjectOfType calls in hot loops.
    /// </summary>
    public static class RaceFlowHub
    {
        public static IRaceFlowState Flow { get; private set; }
        public static IRacerFeedbackEvents PlayerFeedback { get; private set; }

        public static event Action<IRaceFlowState> OnFlowRegistered;
        public static event Action<IRacerFeedbackEvents> OnPlayerFeedbackRegistered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Flow = null;
            PlayerFeedback = null;
            OnFlowRegistered = null;
            OnPlayerFeedbackRegistered = null;
        }

        public static void RegisterFlow(IRaceFlowState flow)
        {
            Flow = flow;
            OnFlowRegistered?.Invoke(flow);
        }

        public static void UnregisterFlow(IRaceFlowState flow)
        {
            if (ReferenceEquals(Flow, flow))
            {
                Flow = null;
            }
        }

        public static void RegisterPlayerFeedback(IRacerFeedbackEvents feedback)
        {
            PlayerFeedback = feedback;
            OnPlayerFeedbackRegistered?.Invoke(feedback);
        }

        public static void UnregisterPlayerFeedback(IRacerFeedbackEvents feedback)
        {
            if (ReferenceEquals(PlayerFeedback, feedback))
            {
                PlayerFeedback = null;
            }
        }
    }
}
