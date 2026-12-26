using UnityEngine;

namespace KalyanRush.Presentation.Audio
{
    /// <summary>
    /// Central ScriptableObject catalog holding all CC0 BGM, Ambience, Scooty, Impact,
    /// Race Lifecycle, and UI AudioClips plus default mix gains and pitch envelopes.
    /// </summary>
    [CreateAssetMenu(menuName = "Kalyan Rush/Audio/Cue Library", fileName = "AudioCueLibrary")]
    public sealed class AudioCueLibrarySO : ScriptableObject
    {
        [Header("BGM Loops")]
        public AudioClip menuGrooveBgm;
        public AudioClip arcadeRaceBgm;
        [Range(0f, 1.5f)] public float menuBgmGain = 0.82f;
        [Range(0f, 1.5f)] public float raceBgmGain = 0.82f;

        [Header("Ambience")]
        public AudioClip urbanTrafficAmbience;
        [Range(0f, 1.5f)] public float ambienceGain = 0.38f;

        [Header("Scooty & Wind")]
        public AudioClip scootyEngineLoop;
        public AudioClip windRushLoop;
        public AudioClip driftScreechLoop;
        public AudioClip boostIgnition;
        public AudioClip boostSustainLoop;

        [Header("Scooty Mix Defaults")]
        [Range(0f, 1.5f)] public float playerEngineGain = 0.72f;
        [Range(0f, 1.5f)] public float aiEngineGain = 0.42f;
        [Range(0.4f, 1.2f)] public float engineIdlePitch = 0.78f;
        [Range(1.0f, 2.5f)] public float engineTopPitch = 1.68f;
        [Range(0f, 0.5f)] public float engineBoostPitchLift = 0.14f;
        [Range(0f, 1.5f)] public float windRushMaxGain = 0.45f;
        [Range(0f, 1.5f)] public float driftScreechMaxGain = 0.65f;
        [Range(0f, 1.5f)] public float boostIgnitionGain = 0.85f;
        [Range(0f, 1.5f)] public float boostSustainGain = 0.62f;

        [Header("Impacts, Respawn & Near-Miss")]
        public AudioClip[] crashScrapeVariations;
        public AudioClip[] crashHeavyVariations;
        public AudioClip respawnChime;
        public AudioClip nearMissWhoosh;
        [Range(0f, 1.5f)] public float lightScrapeGain = 0.72f;
        [Range(0f, 1.5f)] public float heavyCrashGain = 0.95f;
        [Range(0f, 0.25f)] public float impactPitchJitter = 0.08f;
        [Range(0f, 1.5f)] public float respawnGain = 0.82f;
        [Range(0f, 1.5f)] public float nearMissGain = 0.80f;

        [Header("Race Lifecycle")]
        public AudioClip countdownTick;
        public AudioClip countdownGo;
        public AudioClip lapComplete;
        public AudioClip finalLapStinger;
        public AudioClip victoryFanfare;
        [Range(0f, 1.5f)] public float countdownGain = 0.88f;
        [Range(0f, 1.5f)] public float lapStingerGain = 0.90f;
        [Range(0f, 1.5f)] public float victoryFanfareGain = 0.95f;

        [Header("Collectibles")]
        public AudioClip coinPickupChime;
        public AudioClip boostPickupChime;
        [Range(0f, 1.5f)] public float pickupSfxGain = 0.85f;

        [Header("UI Feedback")]
        public AudioClip uiHover;
        public AudioClip uiClick;
        public AudioClip uiPillSelect;
        public AudioClip uiToggle;
        public AudioClip uiSliderTick;
        public AudioClip uiBack;
        public AudioClip uiModalOpen;
        public AudioClip uiModalClose;
        [Range(0f, 1.5f)] public float uiSfxGain = 0.75f;
        [Range(0f, 1.5f)] public float uiHoverGain = 0.40f;
    }
}
