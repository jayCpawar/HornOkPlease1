using System.Collections.Generic;
using KalyanRush.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Declarative scene gate that enables or disables AI spawners, race finish/position triggers,
    /// and failure-state objects according to <see cref="GameModeService"/>.
    /// Zero Update/FixedUpdate overhead; reacts strictly on enable and mode-change events.
    /// </summary>
    public sealed class GameModeSceneGate : MonoBehaviour
    {
        [Header("Mode-Gated Scene Objects")]
        [SerializeField] private GameObject[] _aiSpawnerObjects;
        [SerializeField] private GameObject[] _raceTriggerObjects;
        [SerializeField] private GameObject[] _raceFailureObjects;

        private void OnEnable()
        {
            GameModeService.OnGameModeChanged -= HandleGameModeChanged;
            GameModeService.OnGameModeChanged += HandleGameModeChanged;
            ApplyRules(GameModeService.CurrentRules);
        }

        private void OnDisable()
        {
            GameModeService.OnGameModeChanged -= HandleGameModeChanged;
        }

        private void HandleGameModeChanged(GameMode mode)
        {
            ApplyRules(GameModeRules.ForMode(mode));
        }

        private void ApplyRules(GameModeRules rules)
        {
            SetGroupActive(_aiSpawnerObjects, rules.SpawnAICompetitors);
            SetGroupActive(_raceTriggerObjects, rules.EnableRaceTriggers);
            SetGroupActive(_raceFailureObjects, rules.EnableRaceFailureStates);
        }

        private static void SetGroupActive(GameObject[] objects, bool active)
        {
            if (objects == null)
            {
                return;
            }

            int count = objects.Length;
            for (int i = 0; i < count; i++)
            {
                GameObject target = objects[i];
                if (target != null && target.activeSelf != active)
                {
                    target.SetActive(active);
                }
            }
        }
    }

    /// <summary>
    /// Event-driven safeguard that disables Checkpoint-layer trigger colliders when <see cref="GameMode.TestMode"/>
    /// is active—even in scenes where <see cref="GameModeSceneGate"/> has not yet been attached—and restores them
    /// if switching back to <see cref="GameMode.Race"/>. Performs zero work when Race mode is active by default
    /// and has zero per-frame cost.
    /// </summary>
    internal static class GameModeCheckpointEnforcer
    {
        private const string CheckpointLayerName = "Checkpoint";

        private static readonly List<Collider> DisabledCheckpointTriggers = new List<Collider>(32);
        private static int _checkpointLayer = -1;
        private static bool _isHooked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            if (_isHooked)
            {
                SceneManager.sceneLoaded -= HandleSceneLoaded;
                GameModeService.OnGameModeChanged -= HandleGameModeChanged;
                _isHooked = false;
            }

            DisabledCheckpointTriggers.Clear();
            _checkpointLayer = -1;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InitializeHooks()
        {
            if (_isHooked)
            {
                return;
            }

            _checkpointLayer = LayerMask.NameToLayer(CheckpointLayerName);
            SceneManager.sceneLoaded += HandleSceneLoaded;
            GameModeService.OnGameModeChanged += HandleGameModeChanged;
            _isHooked = true;
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            PruneDisabledCheckpointTriggers(scene, filterByScene: mode == LoadSceneMode.Single);

            if (!GameModeService.AreRaceTriggersEnabled)
            {
                DisableActiveCheckpointTriggers();
            }
        }

        private static void PruneDisabledCheckpointTriggers(Scene targetScene, bool filterByScene)
        {
            for (int i = DisabledCheckpointTriggers.Count - 1; i >= 0; i--)
            {
                Collider col = DisabledCheckpointTriggers[i];
                if (col == null || (filterByScene && col.gameObject.scene != targetScene))
                {
                    DisabledCheckpointTriggers.RemoveAt(i);
                }
            }
        }

        private static void HandleGameModeChanged(GameMode mode)
        {
            if (GameModeRules.ForMode(mode).EnableRaceTriggers)
            {
                RestoreDisabledCheckpointTriggers();
            }
            else
            {
                DisableActiveCheckpointTriggers();
            }
        }

        private static void DisableActiveCheckpointTriggers()
        {
            if (_checkpointLayer < 0)
            {
                _checkpointLayer = LayerMask.NameToLayer(CheckpointLayerName);
                if (_checkpointLayer < 0)
                {
                    return;
                }
            }

            Collider[] colliders = Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            int count = colliders.Length;
            for (int i = 0; i < count; i++)
            {
                Collider col = colliders[i];
                if (col == null || !col.enabled || !col.isTrigger)
                {
                    continue;
                }

                if (col.gameObject.layer == _checkpointLayer)
                {
                    col.enabled = false;
                    if (!DisabledCheckpointTriggers.Contains(col))
                    {
                        DisabledCheckpointTriggers.Add(col);
                    }
                }
            }
        }

        private static void RestoreDisabledCheckpointTriggers()
        {
            int count = DisabledCheckpointTriggers.Count;
            for (int i = 0; i < count; i++)
            {
                Collider col = DisabledCheckpointTriggers[i];
                if (col != null)
                {
                    col.enabled = true;
                }
            }

            DisabledCheckpointTriggers.Clear();
        }
    }
}
