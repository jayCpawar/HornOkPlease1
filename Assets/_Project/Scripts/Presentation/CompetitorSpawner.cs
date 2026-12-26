using System;
using System.Collections.Generic;
using System.Reflection;
using KalyanRush.Core;
using KalyanRush.Presentation.Audio;
using KalyanRush.Presentation.Collectibles;
using KalyanRush.Presentation.VFX;
using KalyanRush.Simulation;
using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Spawns AI race competitors using <see cref="VehicleCatalogSO"/> and <see cref="CompetitorArchetypeSO"/>.
    /// Respects <see cref="GameModeService"/> (0 competitors in TestMode, 5 unique random archetypes in Race mode).
    /// Keeps the exact same Rigidbody + ScootyMotor physics setup as the player, swapping only input to
    /// <see cref="AIInputProvider"/> and driving <see cref="CompetitorUtilityBrain"/> via <see cref="SimulationRunner"/>.
    /// </summary>
    public sealed class CompetitorSpawner : MonoBehaviour, IFixedTickable
    {
        public const int DefaultRaceCompetitorCount = 4;
        private const int MaxSpawnedCompetitors = 12;
        private const int PlayerRacerId = 0;

        // Cached reflection fields used ONLY once at spawn time to ensure ScootyView on AI scooters
        // never hijacks Camera.main or the player's wipeout fade overlay.
        private static readonly FieldInfo ScootyViewChaseCameraField =
            typeof(ScootyView).GetField("_chaseCamera", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo ScootyViewWipeoutFadeField =
            typeof(ScootyView).GetField("_wipeoutFadeImage", BindingFlags.Instance | BindingFlags.NonPublic);

        private sealed class SpawnedCompetitorAgent
        {
            public int RacerId;
            public GameObject Instance;
            public Rigidbody Rigidbody;
            public ScootyMotor Motor;
            public AIInputProvider InputProvider;
            public CompetitorUtilityBrain Brain;
            public VehicleAppearanceController Appearance;
            public CompetitorArchetypeSO Archetype;
            public Action<bool> AggroHandler;
            public int LastSplineIndex;
            public float LastSplineDistance;
            public float AccumulatedDistance;
            public bool HasInitialSample;
        }

        [Header("Catalog & Archetype Pool")]
        [SerializeField] private VehicleCatalogSO _vehicleCatalog;
        [SerializeField] private CompetitorArchetypeSO[] _archetypePool;
        [Min(0)]
        [SerializeField] private int _desiredCompetitorCount = DefaultRaceCompetitorCount;

        [Header("Scene Dependencies")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private RaceContextProvider _raceContext;
        [SerializeField] private BakedSplineAsset _bakedSpline;
        [SerializeField] private Transform _playerTransform;
        [SerializeField] private ScootyMotor _playerMotor;
        [SerializeField] private Transform _spawnedRoot;
        [SerializeField] private StartingPositionArea _startingPosition;

        [Header("Starting Grid Layout")]
        [SerializeField] private float _gridRowSpacingMeters = 4.2f;
        [SerializeField] private float _gridColumnOffsetMeters = 2.1f;
        [SerializeField] private float _gridSpawnHeightOffset = 0.05f;
        [SerializeField] private bool _spawnOnStart = true;

        private readonly List<CompetitorArchetypeSO> _selectedArchetypesBuffer = new List<CompetitorArchetypeSO>(MaxSpawnedCompetitors);
        private readonly SpawnedCompetitorAgent[] _agents = new SpawnedCompetitorAgent[MaxSpawnedCompetitors];
        private int _agentCount;
        private bool _isRegistered;
        private bool _hasSpawned;

        private IPickupScanner _pickupScanner;
        private IHazardDropper _hazardDropper;

        public int SpawnedCount => _agentCount;
        public VehicleCatalogSO VehicleCatalog => _vehicleCatalog;
        public IReadOnlyList<CompetitorArchetypeSO> ArchetypePool => _archetypePool;

        /// <summary>
        /// Zero-GC read-only access to a spawned AI competitor's world position and body color for minimap markers.
        /// </summary>
        public bool TryGetCompetitorMarker(int index, out Vector3 worldPosition, out Color bodyColor)
        {
            if ((uint)index >= (uint)_agentCount)
            {
                worldPosition = Vector3.zero;
                bodyColor = Color.white;
                return false;
            }

            SpawnedCompetitorAgent agent = _agents[index];
            if (agent == null || agent.Instance == null)
            {
                worldPosition = Vector3.zero;
                bodyColor = Color.white;
                return false;
            }

            worldPosition = agent.Rigidbody != null ? agent.Rigidbody.position : agent.Instance.transform.position;
            bodyColor = agent.Archetype != null ? agent.Archetype.PrimaryBodyColor : Color.white;
            return true;
        }

        /// <summary>
        /// Zero-GC read-only access to spawned AI motor & racerId for performance coin tracking (e.g. knockouts).
        /// </summary>
        public bool TryGetCompetitorMotor(int index, out int racerId, out ScootyMotor motor)
        {
            if ((uint)index >= (uint)_agentCount || _agents[index] == null)
            {
                racerId = -1;
                motor = null;
                return false;
            }

            racerId = _agents[index].RacerId;
            motor = _agents[index].Motor;
            return motor != null;
        }

        public bool TryGetSpawnedAgent(int index, out AIInputProvider aiInput, out ScootyMotor motor)
        {
            if ((uint)index >= (uint)_agentCount || _agents[index] == null)
            {
                aiInput = null;
                motor = null;
                return false;
            }

            aiInput = _agents[index].InputProvider;
            motor = _agents[index].Motor;
            return aiInput != null || motor != null;
        }

        public void Initialize(
            VehicleCatalogSO catalog,
            CompetitorArchetypeSO[] archetypes,
            SimulationRunner runner,
            RaceContextProvider raceContext,
            BakedSplineAsset bakedSpline,
            Transform playerTransform,
            ScootyMotor playerMotor,
            IPickupScanner pickupScanner = null,
            IHazardDropper hazardDropper = null)
        {
            if (catalog != null) _vehicleCatalog = catalog;
            if (archetypes != null) _archetypePool = archetypes;
            if (raceContext != null) _raceContext = raceContext;
            if (bakedSpline != null) _bakedSpline = bakedSpline;
            if (playerTransform != null) _playerTransform = playerTransform;
            if (playerMotor != null) _playerMotor = playerMotor;
            _pickupScanner = pickupScanner;
            _hazardDropper = hazardDropper;

            if (runner != null && runner != _simulationRunner)
            {
                UnregisterFromRunner();
                _simulationRunner = runner;
                if (isActiveAndEnabled)
                {
                    RegisterWithRunner();
                }
            }
        }

        private void Awake()
        {
            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>();
            }
            if (_raceContext == null)
            {
                _raceContext = FindFirstObjectByType<RaceContextProvider>();
            }
            if (_startingPosition == null)
            {
                _startingPosition = FindFirstObjectByType<StartingPositionArea>();
            }
            if (_pickupScanner == null)
            {
                _pickupScanner = TrackPickupScanner.Instance;
            }
            if (_hazardDropper == null)
            {
                _hazardDropper = new StubHazardDropper();
            }
        }

        private void OnEnable()
        {
            RegisterWithRunner();
        }

        private void Start()
        {
            if (_spawnOnStart && !_hasSpawned)
            {
                SpawnCompetitorsForCurrentMode();
            }
        }

        private void OnDisable()
        {
            UnregisterFromRunner();
        }

        private void OnDestroy()
        {
            DespawnAll();
        }

        /// <summary>
        /// Spawns competitors matching <see cref="GameModeService.CurrentMode"/>:
        /// 0 in TestMode, up to <see cref="_desiredCompetitorCount"/> unique random archetypes in Race mode.
        /// </summary>
        public int SpawnCompetitorsForCurrentMode(System.Random rng = null)
        {
            DespawnAll();
            _hasSpawned = true;

            int targetCount = ResolveTargetCompetitorCount(_desiredCompetitorCount);
            if (targetCount <= 0)
            {
                RegisterPlayerWithRaceContext();
                return 0;
            }

            if (_vehicleCatalog == null)
            {
                Debug.LogError("[CompetitorSpawner] Missing VehicleCatalogSO reference. Cannot spawn AI competitors.");
                return 0;
            }

            VehicleDefinitionSO vehicleDef = _vehicleCatalog.ResolveDefault();
            if (vehicleDef == null || vehicleDef.VehiclePrefab == null)
            {
                Debug.LogError("[CompetitorSpawner] VehicleCatalogSO default entry has no VehiclePrefab assigned.");
                return 0;
            }

            if (_archetypePool == null || _archetypePool.Length == 0)
            {
                Debug.LogWarning("[CompetitorSpawner] Archetype pool is empty; spawning 0 competitors.");
                return 0;
            }

            if (_raceContext != null)
            {
                _raceContext.Initialize(_simulationRunner, _bakedSpline);
                _raceContext.ResetRaceContext();
            }

            RegisterPlayerWithRaceContext();

            System.Random activeRng = rng ?? new System.Random(Environment.TickCount ^ GetInstanceID());
            int selectedCount = SelectUniqueArchetypes(
                _archetypePool,
                Mathf.Min(targetCount, MaxSpawnedCompetitors),
                activeRng,
                _selectedArchetypesBuffer);

            float playerSplineDist = 0f;
            float playerLaneOffset = 0f;
            bool hasSplineStart = false;
            if (_bakedSpline != null && _playerTransform != null && _raceContext != null)
            {
                hasSplineStart = _raceContext.EvaluateSplineAtWorldPosition(
                    _playerTransform.position,
                    out playerSplineDist,
                    out playerLaneOffset,
                    out _,
                    out _,
                    out _);
            }

            Transform parentRoot = _spawnedRoot != null ? _spawnedRoot : transform;

            for (int i = 0; i < selectedCount; i++)
            {
                CompetitorArchetypeSO archetype = _selectedArchetypesBuffer[i];
                if (archetype == null)
                {
                    continue;
                }

                ComputeGridSlotPose(
                    slotIndex: i,
                    hasSplineStart: hasSplineStart,
                    playerSplineDist: playerSplineDist,
                    playerLaneOffset: playerLaneOffset,
                    out Vector3 spawnPos,
                    out Quaternion spawnRot,
                    out float slotLaneOffset);

                SpawnedCompetitorAgent agent = SpawnSingleCompetitor(
                    racerId: i + 1,
                    archetype: archetype,
                    archetypeIndex: (int)archetype.ArchetypeId,
                    vehicleDef: vehicleDef,
                    spawnPos: spawnPos,
                    spawnRot: spawnRot,
                    baseLaneOffset: slotLaneOffset,
                    parentRoot: parentRoot);

                if (agent != null)
                {
                    _agents[_agentCount++] = agent;
                }
            }

            return _agentCount;
        }

        public void DespawnAll()
        {
            for (int i = 0; i < _agentCount; i++)
            {
                SpawnedCompetitorAgent agent = _agents[i];
                if (agent == null) continue;

                if (agent.Brain != null && agent.AggroHandler != null)
                {
                    agent.Brain.OnAggroVisualStateChanged -= agent.AggroHandler;
                }

                if (_raceContext != null)
                {
                    _raceContext.UnregisterRacer(agent.RacerId);
                }

                if (agent.Instance != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(agent.Instance);
                    }
                    else
                    {
                        DestroyImmediate(agent.Instance);
                    }
                }

                _agents[i] = null;
            }

            _agentCount = 0;

            // Also clean any orphaned/leaked children under _spawnedRoot so duplicates can never overlap on spawn.
            if (_spawnedRoot != null)
            {
                for (int i = _spawnedRoot.childCount - 1; i >= 0; i--)
                {
                    Transform child = _spawnedRoot.GetChild(i);
                    if (child == null) continue;
                    if (Application.isPlaying)
                    {
                        Destroy(child.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(child.gameObject);
                    }
                }
            }
        }

        public void FixedTick(float fixedDt)
        {
            if (_agentCount <= 0 || _raceContext == null)
            {
                return;
            }

            float trackLen = _raceContext.TrackLength;

            for (int i = 0; i < _agentCount; i++)
            {
                SpawnedCompetitorAgent agent = _agents[i];
                if (agent == null || agent.Instance == null || agent.InputProvider == null || agent.Brain == null)
                {
                    continue;
                }

                Vector3 pos = agent.Rigidbody != null ? agent.Rigidbody.position : agent.Instance.transform.position;
                Vector3 vel = agent.Rigidbody != null ? agent.Rigidbody.linearVelocity : Vector3.zero;
                float speed = agent.Motor != null ? Mathf.Abs(agent.Motor.ForwardSpeedMps) : vel.magnitude;

                float splineDist = agent.InputProvider.CurrentSplineDistance;
                float laneOffset = agent.InputProvider.CurrentLaneOffset;
                float normProgress = _raceContext.GetRaceProgress(agent.RacerId);

                CompetitorSnapshot selfSnapshot = new CompetitorSnapshot(
                    agent.RacerId,
                    isPlayer: false,
                    pos,
                    vel,
                    speed,
                    laneOffset,
                    normProgress,
                    splineDist,
                    agent.Archetype != null ? (int)agent.Archetype.ArchetypeId : -1);

                agent.Brain.Evaluate(
                    fixedDt,
                    in selfSnapshot,
                    out AIMotiveState activeMotive,
                    out float targetLaneOffset,
                    out float speedScale,
                    out bool forceDrift,
                    out bool forceBoost,
                    out bool hasAggroTarget,
                    out Vector3 aggroTargetPos);

                float aggressionBias = agent.Archetype != null ? agent.Archetype.CornerAggression : 0f;
                bool shouldHoldBoost = activeMotive == AIMotiveState.DraftSlingshot
                                       && agent.Archetype != null
                                       && agent.Archetype.ArchetypeId == CompetitorArchetypeId.Closer
                                       && normProgress < agent.Archetype.CloserSprintProgress;

                AIDriveIntent intent = new AIDriveIntent(
                    targetLaneOffset: targetLaneOffset,
                    speedScale: speedScale,
                    aggressionBias: aggressionBias,
                    forceDrift: forceDrift,
                    forceBoost: forceBoost,
                    shouldHoldBoost: shouldHoldBoost,
                    overrideSteerTarget: aggroTargetPos,
                    hasOverrideSteerTarget: hasAggroTarget);

                agent.InputProvider.SetDriveIntent(in intent);
            }
        }

        /// <summary>
        /// Resolves how many AI competitors should spawn for the active <see cref="GameModeService.CurrentMode"/>.
        /// TestMode always returns 0.
        /// </summary>
        public static int ResolveTargetCompetitorCount(int desiredRaceCount)
        {
            return GameModeService.ResolveAICompetitorCount(Mathf.Max(0, desiredRaceCount));
        }

        /// <summary>
        /// Pure Fisher-Yates shuffle selector guaranteeing no duplicate archetypes and no duplicate body colors.
        /// </summary>
        public static int SelectUniqueArchetypes(
            IReadOnlyList<CompetitorArchetypeSO> pool,
            int count,
            System.Random rng,
            List<CompetitorArchetypeSO> results)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            if (pool == null || pool.Count == 0 || count <= 0)
            {
                return 0;
            }

            int poolCount = pool.Count;
            List<CompetitorArchetypeSO> shuffled = new List<CompetitorArchetypeSO>(poolCount);
            for (int i = 0; i < poolCount; i++)
            {
                CompetitorArchetypeSO entry = pool[i];
                if (entry != null)
                {
                    shuffled.Add(entry);
                }
            }

            System.Random activeRng = rng ?? new System.Random();
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = activeRng.Next(0, i + 1);
                CompetitorArchetypeSO tmp = shuffled[i];
                shuffled[i] = shuffled[j];
                shuffled[j] = tmp;
            }

            HashSet<CompetitorArchetypeId> usedIds = new HashSet<CompetitorArchetypeId>();
            HashSet<int> usedColors = new HashSet<int>();

            for (int i = 0; i < shuffled.Count && results.Count < count; i++)
            {
                CompetitorArchetypeSO candidate = shuffled[i];
                int colorKey = PackColorRgba(candidate.PrimaryBodyColor);
                if (usedIds.Contains(candidate.ArchetypeId) || usedColors.Contains(colorKey))
                {
                    continue;
                }

                usedIds.Add(candidate.ArchetypeId);
                usedColors.Add(colorKey);
                results.Add(candidate);
            }

            return results.Count;
        }

        /// <summary>
        /// Strips or disables all player-only components on a spawned AI vehicle instance while
        /// preserving Rigidbody + ScootyMotor physics. Safe to call in Edit Mode tests.
        /// </summary>
        public static int StripPlayerOnlyComponents(GameObject instance)
        {
            if (instance == null)
            {
                return 0;
            }

            int strippedCount = 0;

            // 1. Disable & remove LocalScootyInput so AI never polls keyboard/gamepad/touch.
            LocalScootyInput[] localInputs = instance.GetComponentsInChildren<LocalScootyInput>(true);
            for (int i = 0; i < localInputs.Length; i++)
            {
                LocalScootyInput input = localInputs[i];
                if (input == null) continue;
                input.enabled = false;
                DestroyComponentSafe(input);
                strippedCount++;
            }

            // 2. Disable & remove any AudioListener on AI scooters.
            AudioListener[] listeners = instance.GetComponentsInChildren<AudioListener>(true);
            for (int i = 0; i < listeners.Length; i++)
            {
                AudioListener listener = listeners[i];
                if (listener == null) continue;
                listener.enabled = false;
                DestroyComponentSafe(listener);
                strippedCount++;
            }

            // 3. Disable & remove any child Camera objects/components.
            Camera[] cameras = instance.GetComponentsInChildren<Camera>(true);
            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null) continue;
                cam.enabled = false;
                if (cam.gameObject != instance)
                {
                    if (Application.isPlaying) Destroy(cam.gameObject);
                    else DestroyImmediate(cam.gameObject);
                }
                else
                {
                    DestroyComponentSafe(cam);
                }
                strippedCount++;
            }

            // 4. Strip any player HUD / touch / web bridge components if attached inside prefab.
            strippedCount += StripBehavioursOfType<TouchSteerZone>(instance);
            strippedCount += StripBehavioursOfType<TouchBackDriftButton>(instance);
            strippedCount += StripBehavioursOfType<TouchForwardBoostButton>(instance);
            strippedCount += StripBehavioursOfType<RaceDebugHUD>(instance);
            strippedCount += StripBehavioursOfType<MinimapController>(instance);
            strippedCount += StripBehavioursOfType<WebBridge>(instance);

            // 5. Detach/clear chase camera & wipeout fade overlay on ScootyView so AI never hijacks Camera.main.
            ScootyView[] views = instance.GetComponentsInChildren<ScootyView>(true);
            for (int i = 0; i < views.Length; i++)
            {
                ScootyView view = views[i];
                if (view == null) continue;
                if (ScootyViewChaseCameraField != null)
                {
                    ScootyViewChaseCameraField.SetValue(view, null);
                }
                if (ScootyViewWipeoutFadeField != null)
                {
                    ScootyViewWipeoutFadeField.SetValue(view, null);
                }
            }

            return strippedCount;
        }

        private SpawnedCompetitorAgent SpawnSingleCompetitor(
            int racerId,
            CompetitorArchetypeSO archetype,
            int archetypeIndex,
            VehicleDefinitionSO vehicleDef,
            Vector3 spawnPos,
            Quaternion spawnRot,
            float baseLaneOffset,
            Transform parentRoot)
        {
            GameObject prefab = vehicleDef.VehiclePrefab;
            GameObject instance = Instantiate(prefab, spawnPos, spawnRot, parentRoot);
            instance.name = $"AI_{racerId}_{archetype.ArchetypeId}";

            StripPlayerOnlyComponents(instance);

            Rigidbody rb = instance.GetComponent<Rigidbody>();
            ScootyMotor motor = instance.GetComponent<ScootyMotor>();
            if (motor == null)
            {
                Debug.LogError($"[CompetitorSpawner] Vehicle prefab '{prefab.name}' is missing ScootyMotor.");
                if (Application.isPlaying) Destroy(instance);
                else DestroyImmediate(instance);
                return null;
            }

            AIInputProvider aiInput = instance.GetComponent<AIInputProvider>();
            if (aiInput == null)
            {
                aiInput = instance.AddComponent<AIInputProvider>();
            }

            aiInput.Initialize(
                motor: motor,
                bakedSpline: _bakedSpline,
                raceContext: _raceContext,
                simulationRunner: _simulationRunner,
                baseLaneOffset: baseLaneOffset,
                racerId: racerId);

            ScootyStatsSO statsOverride = vehicleDef.HandlingOverride as ScootyStatsSO;
            motor.Initialize(aiInput, _simulationRunner, statsOverride);

            ScootyView view = instance.GetComponent<ScootyView>();
            if (view != null)
            {
                if (ScootyViewChaseCameraField != null) ScootyViewChaseCameraField.SetValue(view, null);
                if (ScootyViewWipeoutFadeField != null) ScootyViewWipeoutFadeField.SetValue(view, null);
                view.Initialize(_simulationRunner, motor, chaseCamera: null);
            }

            ScootyAudioEmitter audioEmitter = instance.GetComponent<ScootyAudioEmitter>();
            if (audioEmitter != null)
            {
                audioEmitter.Configure(true, _simulationRunner);
            }

            ScootyCollectibleReceiver collectibleReceiver = instance.GetComponent<ScootyCollectibleReceiver>();
            if (collectibleReceiver == null)
            {
                collectibleReceiver = instance.AddComponent<ScootyCollectibleReceiver>();
            }
            collectibleReceiver.Configure(isPlayer: false, motor: motor);

            CollisionVfxRelay collisionRelay = instance.GetComponent<CollisionVfxRelay>();
            if (collisionRelay != null)
            {
                collisionRelay.Configure(true, _simulationRunner);
            }

            ScootyVfxRig vfxRig = instance.GetComponent<ScootyVfxRig>();
            if (vfxRig != null)
            {
                vfxRig.Configure(true, _simulationRunner);
            }

            VehicleAppearanceController appearance = instance.GetComponent<VehicleAppearanceController>();
            if (appearance == null)
            {
                appearance = instance.AddComponent<VehicleAppearanceController>();
            }
            appearance.Configure(vehicleDef, archetype.PrimaryBodyColor);

            CompetitorUtilityBrain brain = new CompetitorUtilityBrain(
                archetype,
                _raceContext,
                _pickupScanner ?? NullPickupScanner.Instance,
                _hazardDropper ?? new StubHazardDropper());

            Action<bool> aggroHandler = appearance.SetAggroVisualState;
            brain.OnAggroVisualStateChanged += aggroHandler;

            if (_raceContext != null)
            {
                _raceContext.RegisterRacer(racerId, isPlayer: false, instance.transform, rb, motor, archetypeIndex);
            }

            return new SpawnedCompetitorAgent
            {
                RacerId = racerId,
                Instance = instance,
                Rigidbody = rb,
                Motor = motor,
                InputProvider = aiInput,
                Brain = brain,
                Appearance = appearance,
                Archetype = archetype,
                AggroHandler = aggroHandler
            };
        }

        public void CollectActiveAiInstances(HashSet<int> instanceIds)
        {
            if (instanceIds == null) return;
            for (int i = 0; i < _agentCount; i++)
            {
                SpawnedCompetitorAgent agent = _agents[i];
                if (agent != null && agent.Instance != null)
                {
                    instanceIds.Add(agent.Instance.GetInstanceID());
                }
            }
        }

        public void ComputeGridSlotPose(
            int slotIndex,
            bool hasSplineStart,
            float playerSplineDist,
            float playerLaneOffset,
            out Vector3 spawnPos,
            out Quaternion spawnRot,
            out float slotLaneOffset)
        {
            if (_startingPosition != null)
            {
                _startingPosition.GetSlotPose(slotIndex + 1, out spawnPos, out spawnRot);
                slotLaneOffset = playerLaneOffset;
                if (_raceContext != null && _raceContext.EvaluateSplineAtWorldPosition(
                    spawnPos,
                    out _,
                    out float projectedLane,
                    out _,
                    out _,
                    out _))
                {
                    slotLaneOffset = projectedLane;
                }
                return;
            }

            int row = (slotIndex / 2) + 1;
            float sideSign = (slotIndex % 2 == 0) ? -1f : 1f;
            float lateralDelta = sideSign * _gridColumnOffsetMeters;
            float behindDistance = row * _gridRowSpacingMeters;

            if (hasSplineStart && _bakedSpline != null && _bakedSpline.TotalLength > 1f)
            {
                // Avoid spawning behind Durgadi Circle wrap (where the center island sits).
                // On a straight launch stretch, stagger competitors slightly ahead/beside in safe carriageway lanes.
                float targetDist = playerSplineDist < 18f
                    ? Mathf.Repeat(Mathf.Max(38f, playerSplineDist + 38f) + (row - 1) * _gridRowSpacingMeters, _bakedSpline.TotalLength)
                    : Mathf.Repeat(playerSplineDist - behindDistance, _bakedSpline.TotalLength);

                _bakedSpline.EvaluateCorridorAtDistance(
                    targetDist,
                    out Vector3 centerPos,
                    out Vector3 tangent,
                    out Vector3 right,
                    out float leftWidth,
                    out float rightWidth,
                    out float dividerWidth,
                    out float dividerHeight);

                if (dividerWidth > 0.1f && dividerHeight > 0.05f)
                {
                    float halfDiv = dividerWidth * 0.5f;
                    bool onLeft = playerLaneOffset <= 0f;
                    float laneMin = onLeft ? -(halfDiv + Mathf.Max(1.2f, leftWidth - 2.0f)) : (halfDiv + 1.65f);
                    float laneMax = onLeft ? -(halfDiv + 1.65f) : (halfDiv + Mathf.Max(1.2f, rightWidth - 2.0f));
                    if (laneMin > laneMax) { laneMin = onLeft ? -(halfDiv + leftWidth * 0.5f) : (halfDiv + rightWidth * 0.5f); laneMax = laneMin; }
                    float laneCenter = (laneMin + laneMax) * 0.5f;
                    slotLaneOffset = Mathf.Clamp(laneCenter + lateralDelta * 0.85f, laneMin, laneMax);
                }
                else
                {
                    float minX = -Mathf.Max(1.2f, leftWidth - 2.0f);
                    float maxX = Mathf.Max(1.2f, rightWidth - 2.0f);
                    slotLaneOffset = Mathf.Clamp(playerLaneOffset + lateralDelta, minX, maxX);
                }

                spawnPos = centerPos + right * slotLaneOffset + Vector3.up * _gridSpawnHeightOffset;
                Vector3 flatFwd = new Vector3(tangent.x, 0f, tangent.z);
                spawnRot = flatFwd.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up) : Quaternion.identity;
                return;
            }

            if (_playerTransform != null)
            {
                slotLaneOffset = lateralDelta;
                spawnPos = _playerTransform.position
                           - _playerTransform.forward * behindDistance
                           + _playerTransform.right * lateralDelta
                           + Vector3.up * _gridSpawnHeightOffset;
                spawnRot = _playerTransform.rotation;
                return;
            }

            slotLaneOffset = lateralDelta;
            spawnPos = transform.position + new Vector3(lateralDelta, _gridSpawnHeightOffset, -behindDistance);
            spawnRot = transform.rotation;
        }

        private void RegisterPlayerWithRaceContext()
        {
            if (_raceContext == null || _playerTransform == null)
            {
                return;
            }

            Rigidbody playerRb = _playerTransform.GetComponent<Rigidbody>();
            ScootyMotor motor = _playerMotor != null ? _playerMotor : _playerTransform.GetComponent<ScootyMotor>();
            _raceContext.RegisterRacer(PlayerRacerId, isPlayer: true, _playerTransform, playerRb, motor, archetypeIndex: -1);
        }

        private static int StripBehavioursOfType<T>(GameObject root) where T : Behaviour
        {
            T[] behaviours = root.GetComponentsInChildren<T>(true);
            int count = 0;
            for (int i = 0; i < behaviours.Length; i++)
            {
                T b = behaviours[i];
                if (b == null) continue;
                b.enabled = false;
                DestroyComponentSafe(b);
                count++;
            }
            return count;
        }

        private static void DestroyComponentSafe(Component component)
        {
            if (component == null) return;
            if (Application.isPlaying)
            {
                Destroy(component);
            }
            else
            {
                DestroyImmediate(component);
            }
        }

        private static int PackColorRgba(Color c)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            int a = Mathf.Clamp(Mathf.RoundToInt(c.a * 255f), 0, 255);
            return (r << 24) | (g << 16) | (b << 8) | a;
        }

        private void RegisterWithRunner()
        {
            if (!_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Register(this);
                _isRegistered = true;
            }
        }

        private void UnregisterFromRunner()
        {
            if (_isRegistered && _simulationRunner != null)
            {
                _simulationRunner.Unregister(this);
                _isRegistered = false;
            }
        }
    }
}
