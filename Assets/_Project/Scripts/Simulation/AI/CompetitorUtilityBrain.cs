using System;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Zero-GC Utility AI brain shared by all 9 competitor archetypes.
    /// Driven purely by <see cref="CompetitorArchetypeSO"/>, <see cref="IRaceContext"/>,
    /// <see cref="IPickupScanner"/>, and <see cref="IHazardDropper"/>.
    /// </summary>
    public sealed class CompetitorUtilityBrain
    {
        private const int NearbyBufferCapacity = 12;
        private const float LookaheadDistance = 14.0f;
        private const float LaneEdgePadding = 1.15f;
        private const float MinUsableHalfWidth = 1.25f;
        private const float ChokePointRoadWidth = 9.0f;
        private const float SharpTurnThreshold = 0.20f;

        private readonly CompetitorArchetypeSO _archetype;
        private readonly CompetitorSnapshot[] _nearbyBuffer;

        private IRaceContext _raceContext;
        private IPickupScanner _pickupScanner;
        private IHazardDropper _hazardDropper;

        private AIMotiveState _activeMotive;
        private bool _hasInitializedMotive;
        private float _motiveCommitTimer;
        private float _nemesisGrudgeRemaining;
        private float _lastCollisionTime = -999f;
        private bool _urgentNemesisOverride;
        private float _hazardCooldownRemaining;
        private float _internalClock;
        private float _weavePhase;
        private float _currentDraftCharge;
        private float _storedBoostCharge;
        private bool _isAggroVisualActive;

        /// <summary>
        /// Fires only when the subtle aggro/grudge visual cue transitions between inactive and active.
        /// </summary>
        public event Action<bool> OnAggroVisualStateChanged;

        public CompetitorArchetypeSO Archetype => _archetype;
        public AIMotiveState ActiveMotive => _activeMotive;
        public float MotiveCommitTimer => _motiveCommitTimer;
        public float NemesisGrudgeRemaining => _nemesisGrudgeRemaining;
        public float CurrentDraftCharge => _currentDraftCharge;
        public float StoredBoostCharge => _storedBoostCharge;
        public bool IsAggroVisualActive => _isAggroVisualActive;

        public CompetitorUtilityBrain(
            CompetitorArchetypeSO archetype,
            IRaceContext raceContext,
            IPickupScanner pickupScanner = null,
            IHazardDropper hazardDropper = null)
        {
            if (archetype == null)
            {
                throw new ArgumentNullException(nameof(archetype));
            }

            _archetype = archetype;
            _raceContext = raceContext;
            _pickupScanner = pickupScanner ?? NullPickupScanner.Instance;
            _hazardDropper = hazardDropper;
            _nearbyBuffer = new CompetitorSnapshot[NearbyBufferCapacity];
            _activeMotive = AIMotiveState.RaceLine;
        }

        public void SetDependencies(
            IRaceContext raceContext,
            IPickupScanner pickupScanner = null,
            IHazardDropper hazardDropper = null)
        {
            _raceContext = raceContext;
            _pickupScanner = pickupScanner ?? NullPickupScanner.Instance;
            _hazardDropper = hazardDropper;
        }

        /// <summary>
        /// Triggers the Nemesis grudge timer (15-20s from archetype config) after a bump or aggressive overtake.
        /// </summary>
        public void NotifyCollisionWithPlayer(float currentTimeSeconds)
        {
            bool wasInactive = _nemesisGrudgeRemaining <= 0f;
            _lastCollisionTime = currentTimeSeconds;
            _nemesisGrudgeRemaining = Mathf.Clamp(_archetype.NemesisGrudgeDuration, 15f, 20f);

            if (wasInactive && _archetype.ArchetypeId == CompetitorArchetypeId.Nemesis)
            {
                _urgentNemesisOverride = true;
            }
        }

        public void Reset()
        {
            _activeMotive = AIMotiveState.RaceLine;
            _hasInitializedMotive = false;
            _motiveCommitTimer = 0f;
            _nemesisGrudgeRemaining = 0f;
            _lastCollisionTime = -999f;
            _urgentNemesisOverride = false;
            _hazardCooldownRemaining = 0f;
            _internalClock = 0f;
            _weavePhase = 0f;
            _currentDraftCharge = 0f;
            _storedBoostCharge = 0f;
            SetAggroVisualActive(false);
        }

        /// <summary>
        /// Zero-GC utility evaluation returning desired motive, target lane offset, speed scale,
        /// drift/boost requests, and optional aggro target position.
        /// </summary>
        public void Evaluate(
            float dt,
            in CompetitorSnapshot self,
            out AIMotiveState activeMotive,
            out float targetLaneOffset,
            out float speedScale,
            out bool forceDrift,
            out bool forceBoost,
            out bool hasAggroTarget,
            out Vector3 aggroTargetPos)
        {
            float safeDt = dt > 0f ? dt : 0f;
            _internalClock += safeDt;
            float now = _raceContext != null ? _raceContext.RaceTimeSeconds : _internalClock;

            if (_motiveCommitTimer > 0f)
            {
                _motiveCommitTimer = Mathf.Max(0f, _motiveCommitTimer - safeDt);
            }

            if (_nemesisGrudgeRemaining > 0f)
            {
                _nemesisGrudgeRemaining = Mathf.Max(0f, _nemesisGrudgeRemaining - safeDt);
            }

            if (_hazardCooldownRemaining > 0f)
            {
                _hazardCooldownRemaining = Mathf.Max(0f, _hazardCooldownRemaining - safeDt);
            }

            // Default spline frame if no race context is attached.
            Vector3 selfForward = self.Velocity.sqrMagnitude > 0.01f ? self.Velocity.normalized : Vector3.forward;
            float roadWidth = 10.0f;
            float trackLength = 0f;
            float cornerSharpness = 0f;
            float apexLaneOffset = 0f;

            if (_raceContext != null)
            {
                trackLength = _raceContext.TrackLength;
                if (_raceContext.EvaluateSplineAtDistance(
                        self.SplineDistance,
                        out Vector3 _,
                        out Vector3 tangent,
                        out Vector3 _,
                        out float sampledWidth))
                {
                    if (tangent.sqrMagnitude > 0.0001f)
                    {
                        selfForward = tangent.normalized;
                    }

                    roadWidth = sampledWidth > 1f ? sampledWidth : 10.0f;

                    if (_raceContext.EvaluateSplineAtDistance(
                            self.SplineDistance + LookaheadDistance,
                            out Vector3 _,
                            out Vector3 aheadTangent,
                            out Vector3 _,
                            out float _))
                    {
                        if (aheadTangent.sqrMagnitude > 0.0001f)
                        {
                            Vector3 aheadFwd = aheadTangent.normalized;
                            float dot = Vector3.Dot(selfForward, aheadFwd);
                            cornerSharpness = Mathf.Clamp01((1.0f - dot) * 4.0f);
                            float turnSign = (selfForward.x * aheadFwd.z) - (selfForward.z * aheadFwd.x);
                            float halfWidth = Mathf.Max(MinUsableHalfWidth, roadWidth * 0.5f - LaneEdgePadding);
                            // Steer toward the inside apex of upcoming turns.
                            apexLaneOffset = Mathf.Clamp(-turnSign * halfWidth * 1.4f, -halfWidth * 0.65f, halfWidth * 0.65f);
                        }
                    }
                }
            }

            float halfUsableWidth = Mathf.Max(MinUsableHalfWidth, roadWidth * 0.5f - LaneEdgePadding);

            // Query player and leader snapshots (zero-GC value types).
            CompetitorSnapshot player = default;
            bool hasPlayer = _raceContext != null && _raceContext.TryGetPlayerSnapshot(out player);
            CompetitorSnapshot leader = default;
            bool hasLeader = _raceContext != null && _raceContext.TryGetLeaderSnapshot(out leader);

            float signedPlayerDelta = 0f;
            float playerEuclidDist = float.MaxValue;
            if (hasPlayer)
            {
                playerEuclidDist = Vector3.Distance(self.Position, player.Position);
                signedPlayerDelta = ComputeSignedSplineDelta(self.SplineDistance, player.SplineDistance, trackLength);
                if (Mathf.Abs(trackLength) <= 1f)
                {
                    signedPlayerDelta = Vector3.Dot(player.Position - self.Position, selfForward);
                }
            }

            bool playerIsBehind = hasPlayer && signedPlayerDelta < 0f;
            float playerBehindDist = playerIsBehind ? -signedPlayerDelta : float.MaxValue;

            // Query nearby racers for Daredevil tight-gap cuts (pre-allocated buffer).
            int nearbyCount = 0;
            bool hasNearbyRacer = false;
            CompetitorSnapshot nearestRacer = default;
            float nearestRacerDistSqr = float.MaxValue;
            if (_raceContext != null && _archetype.DaredevilWeight > 0.25f)
            {
                nearbyCount = _raceContext.GetNearbyCompetitorsNonAlloc(
                    self.RacerId,
                    self.Position,
                    12.0f,
                    _nearbyBuffer);

                for (int i = 0; i < nearbyCount; i++)
                {
                    Vector3 diff = _nearbyBuffer[i].Position - self.Position;
                    float dSqr = diff.sqrMagnitude;
                    if (dSqr < nearestRacerDistSqr)
                    {
                        nearestRacerDistSqr = dSqr;
                        nearestRacer = _nearbyBuffer[i];
                        hasNearbyRacer = true;
                    }
                }
            }

            // Query pickup scanner only when relevant to this archetype.
            PickupCandidate pickup = default;
            bool hasPickup = false;
            if (_pickupScanner != null && _archetype.PickupAffinity > 0.05f && _archetype.ScavengeWeight > 0.05f)
            {
                hasPickup = _pickupScanner.TryFindNearestPickupAhead(
                    self.Position,
                    selfForward,
                    _archetype.PickupScanDistance,
                    halfUsableWidth,
                    out pickup);
            }

            // Determine draft target (prefer player, fall back to leader).
            bool hasDraftTarget = false;
            CompetitorSnapshot draftTarget = default;
            float draftDistAhead = float.MaxValue;
            if (hasPlayer && signedPlayerDelta > 0f &&
                signedPlayerDelta >= _archetype.DraftDistanceMin &&
                signedPlayerDelta <= _archetype.DraftDistanceMax)
            {
                hasDraftTarget = true;
                draftTarget = player;
                draftDistAhead = signedPlayerDelta;
            }
            else if (hasLeader && leader.RacerId != self.RacerId)
            {
                float leaderDelta = ComputeSignedSplineDelta(self.SplineDistance, leader.SplineDistance, trackLength);
                if (leaderDelta >= _archetype.DraftDistanceMin && leaderDelta <= _archetype.DraftDistanceMax)
                {
                    hasDraftTarget = true;
                    draftTarget = leader;
                    draftDistAhead = leaderDelta;
                }
            }

            // Compute utility score for each of the 9 motives without allocating.
            float scoreRaceLine = _archetype.RaceLineWeight;

            float scoreScavenge = 0f;
            if (hasPickup)
            {
                float distFactor = 1f - Mathf.Clamp01(pickup.DistanceAhead / Mathf.Max(1f, _archetype.PickupScanDistance));
                scoreScavenge = _archetype.ScavengeWeight * (0.65f + 0.35f * _archetype.PickupAffinity) * (0.70f + 0.30f * distFactor);
            }

            float scoreRam = 0f;
            if (hasPlayer && playerEuclidDist <= _archetype.BruiserAggroRadius)
            {
                float proximity = 1f - Mathf.Clamp01(playerEuclidDist / Mathf.Max(1f, _archetype.BruiserAggroRadius));
                scoreRam = _archetype.RamWeight * (0.80f + 0.30f * proximity);
            }

            float scoreBlock = 0f;
            if (playerIsBehind && playerBehindDist <= _archetype.GatekeeperBlockRadius)
            {
                float proximity = 1f - Mathf.Clamp01(playerBehindDist / Mathf.Max(1f, _archetype.GatekeeperBlockRadius));
                scoreBlock = _archetype.BlockWeight * (0.80f + 0.30f * proximity);
            }

            float scoreNemesis = 0f;
            if (hasPlayer && _nemesisGrudgeRemaining > 0f)
            {
                scoreNemesis = _archetype.NemesisWeight * 1.25f;
            }

            float scoreDraft = 0f;
            if (hasDraftTarget)
            {
                float range = Mathf.Max(1f, _archetype.DraftDistanceMax - _archetype.DraftDistanceMin);
                float sweetSpot = 1f - Mathf.Abs((draftDistAhead - (_archetype.DraftDistanceMin + range * 0.5f)) / range);
                scoreDraft = _archetype.DraftWeight * (0.80f + 0.25f * Mathf.Clamp01(sweetSpot));
            }

            float scoreCloser = 0f;
            if (self.NormalizedProgress >= _archetype.CloserSprintProgress)
            {
                float remaining = Mathf.Max(0.05f, 1.0f - _archetype.CloserSprintProgress);
                float sprintRamp = Mathf.Clamp01((self.NormalizedProgress - _archetype.CloserSprintProgress) / remaining);
                scoreCloser = _archetype.CloserWeight * (1.05f + 0.30f * sprintRamp);
            }

            float scoreDaredevil = 0f;
            if (cornerSharpness > 0.15f || hasNearbyRacer)
            {
                float gapFactor = hasNearbyRacer ? 0.35f : 0f;
                scoreDaredevil = _archetype.DaredevilWeight * (0.75f + 0.35f * cornerSharpness + gapFactor);
            }

            float scoreSaboteur = 0f;
            bool isChokeOrTurn = cornerSharpness >= SharpTurnThreshold || roadWidth <= ChokePointRoadWidth;
            bool canDropHazard = _hazardDropper != null &&
                                 _hazardCooldownRemaining <= 0f &&
                                 _hazardDropper.CanDropHazard(now);
            if (playerIsBehind && isChokeOrTurn && canDropHazard)
            {
                scoreSaboteur = _archetype.SaboteurWeight * (0.95f + 0.30f * cornerSharpness);
            }

            // Pick highest-scoring motive (explicit comparisons, zero allocations).
            AIMotiveState bestMotive = AIMotiveState.RaceLine;
            float bestScore = scoreRaceLine;

            if (scoreScavenge > bestScore) { bestScore = scoreScavenge; bestMotive = AIMotiveState.ScavengePickup; }
            if (scoreRam > bestScore) { bestScore = scoreRam; bestMotive = AIMotiveState.RamTarget; }
            if (scoreBlock > bestScore) { bestScore = scoreBlock; bestMotive = AIMotiveState.BlockLane; }
            if (scoreNemesis > bestScore) { bestScore = scoreNemesis; bestMotive = AIMotiveState.RetaliateNemesis; }
            if (scoreDraft > bestScore) { bestScore = scoreDraft; bestMotive = AIMotiveState.DraftSlingshot; }
            if (scoreCloser > bestScore) { bestScore = scoreCloser; bestMotive = AIMotiveState.EndgameSprint; }
            if (scoreDaredevil > bestScore) { bestScore = scoreDaredevil; bestMotive = AIMotiveState.DaredevilCut; }
            if (scoreSaboteur > bestScore) { bestScore = scoreSaboteur; bestMotive = AIMotiveState.DeployHazard; }

            float currentScore = GetScoreForMotive(
                _activeMotive,
                scoreRaceLine,
                scoreScavenge,
                scoreRam,
                scoreBlock,
                scoreNemesis,
                scoreDraft,
                scoreCloser,
                scoreDaredevil,
                scoreSaboteur);

            // Apply strict commitment timer & hysteresis bonus to eliminate flickering.
            if (!_hasInitializedMotive)
            {
                _activeMotive = bestMotive;
                _motiveCommitTimer = _archetype.MotiveCommitSeconds;
                _hasInitializedMotive = true;
                _urgentNemesisOverride = false;
            }
            else if (bestMotive != _activeMotive)
            {
                bool allowUrgentNemesis = _urgentNemesisOverride && bestMotive == AIMotiveState.RetaliateNemesis;
                bool canPreempt = _motiveCommitTimer <= 0f && bestScore > (currentScore + _archetype.HysteresisBonus);
                if (allowUrgentNemesis || canPreempt)
                {
                    _activeMotive = bestMotive;
                    _motiveCommitTimer = _archetype.MotiveCommitSeconds;
                    _urgentNemesisOverride = false;
                }
            }

            // Compute motive outputs.
            targetLaneOffset = apexLaneOffset;
            speedScale = _archetype.BasePaceScale;
            forceDrift = false;
            forceBoost = false;
            hasAggroTarget = false;
            aggroTargetPos = Vector3.zero;

            switch (_activeMotive)
            {
                case AIMotiveState.RaceLine:
                    targetLaneOffset = apexLaneOffset;
                    float cornerSlow = Mathf.Lerp(0.14f, 0.04f, _archetype.CornerAggression);
                    speedScale = _archetype.BasePaceScale * (1.0f - cornerSharpness * cornerSlow);
                    if (_archetype.ArchetypeId == CompetitorArchetypeId.Closer &&
                        self.NormalizedProgress < _archetype.CloserSprintProgress)
                    {
                        speedScale = Mathf.Min(speedScale, _archetype.BasePaceScale * 0.94f);
                        _storedBoostCharge = Mathf.Clamp01(_storedBoostCharge + safeDt * 0.12f);
                    }
                    break;

                case AIMotiveState.ScavengePickup:
                    if (hasPickup)
                    {
                        targetLaneOffset = Mathf.Clamp(pickup.LaneOffset, -halfUsableWidth, halfUsableWidth);
                        speedScale = _archetype.BasePaceScale + 0.03f;
                    }
                    break;

                case AIMotiveState.RamTarget:
                    if (hasPlayer)
                    {
                        targetLaneOffset = Mathf.Clamp(player.LaneOffset, -halfUsableWidth, halfUsableWidth);
                        hasAggroTarget = true;
                        aggroTargetPos = player.Position;
                        if (signedPlayerDelta > 1.5f)
                        {
                            speedScale = _archetype.BasePaceScale + 0.07f;
                        }
                        else if (signedPlayerDelta < -1.5f)
                        {
                            speedScale = Mathf.Max(0.86f, _archetype.BasePaceScale - 0.06f);
                        }
                        else
                        {
                            speedScale = _archetype.BasePaceScale;
                        }
                    }
                    break;

                case AIMotiveState.BlockLane:
                    if (hasPlayer)
                    {
                        targetLaneOffset = Mathf.Clamp(player.LaneOffset, -halfUsableWidth, halfUsableWidth);
                        speedScale = Mathf.Max(0.90f, _archetype.BasePaceScale * 0.97f);
                    }
                    break;

                case AIMotiveState.RetaliateNemesis:
                    if (hasPlayer)
                    {
                        targetLaneOffset = Mathf.Clamp(player.LaneOffset, -halfUsableWidth, halfUsableWidth);
                        speedScale = _archetype.BasePaceScale + 0.09f;
                        forceBoost = signedPlayerDelta > 5.0f;
                        hasAggroTarget = true;
                        aggroTargetPos = player.Position;
                    }
                    break;

                case AIMotiveState.DraftSlingshot:
                    if (hasDraftTarget)
                    {
                        _currentDraftCharge = Mathf.Clamp01(_currentDraftCharge + safeDt * 0.35f);
                        bool readyToSlingshot =
                            (_currentDraftCharge >= 0.65f && cornerSharpness < 0.08f) ||
                            self.NormalizedProgress >= 0.78f;

                        if (readyToSlingshot)
                        {
                            float passDir = draftTarget.LaneOffset >= 0f ? -1f : 1f;
                            targetLaneOffset = Mathf.Clamp(
                                draftTarget.LaneOffset + passDir * 2.1f,
                                -halfUsableWidth,
                                halfUsableWidth);
                            speedScale = _archetype.BasePaceScale + 0.11f;
                            forceBoost = true;
                            _currentDraftCharge = Mathf.Max(0f, _currentDraftCharge - safeDt * 0.5f);
                        }
                        else
                        {
                            targetLaneOffset = Mathf.Clamp(draftTarget.LaneOffset, -halfUsableWidth, halfUsableWidth);
                            speedScale = _archetype.BasePaceScale * 0.98f;
                        }
                    }
                    break;

                case AIMotiveState.EndgameSprint:
                    targetLaneOffset = apexLaneOffset;
                    speedScale = Mathf.Min(1.20f, _archetype.BasePaceScale + 0.14f);
                    forceBoost = true;
                    _storedBoostCharge = Mathf.Max(0f, _storedBoostCharge - safeDt * 0.25f);
                    break;

                case AIMotiveState.DaredevilCut:
                    if (hasNearbyRacer)
                    {
                        float cutSide = nearestRacer.LaneOffset >= 0f ? -1f : 1f;
                        targetLaneOffset = Mathf.Clamp(
                            nearestRacer.LaneOffset + cutSide * 1.5f,
                            -halfUsableWidth,
                            halfUsableWidth);
                    }
                    else
                    {
                        targetLaneOffset = Mathf.Clamp(apexLaneOffset * 1.35f, -halfUsableWidth, halfUsableWidth);
                    }
                    speedScale = _archetype.BasePaceScale + 0.06f;
                    forceDrift = cornerSharpness >= 0.22f;
                    break;

                case AIMotiveState.DeployHazard:
                    _weavePhase += safeDt * 3.8f;
                    targetLaneOffset = Mathf.Clamp(
                        Mathf.Sin(_weavePhase) * halfUsableWidth * 0.55f,
                        -halfUsableWidth,
                        halfUsableWidth);
                    speedScale = _archetype.BasePaceScale + 0.02f;

                    if (playerIsBehind && _hazardDropper != null && _hazardCooldownRemaining <= 0f)
                    {
                        Vector3 dropPos = self.Position - selfForward * 1.4f;
                        if (_hazardDropper.TryDropHazard(self.RacerId, dropPos, selfForward, now))
                        {
                            _hazardCooldownRemaining = _archetype.HazardCooldown;
                        }
                    }
                    break;
            }

            // Ensure Closer conserves boost during the first 70% of the race regardless of transient motive.
            if (_archetype.ArchetypeId == CompetitorArchetypeId.Closer &&
                self.NormalizedProgress < _archetype.CloserSprintProgress)
            {
                forceBoost = false;
            }

            bool showAggro = hasAggroTarget &&
                             (_activeMotive == AIMotiveState.RamTarget ||
                              _activeMotive == AIMotiveState.RetaliateNemesis);
            SetAggroVisualActive(showAggro);

            activeMotive = _activeMotive;
        }

        private void SetAggroVisualActive(bool active)
        {
            if (_isAggroVisualActive == active)
            {
                return;
            }

            _isAggroVisualActive = active;
            OnAggroVisualStateChanged?.Invoke(active);
        }

        private static float ComputeSignedSplineDelta(float selfDist, float targetDist, float trackLength)
        {
            float delta = targetDist - selfDist;
            if (trackLength > 1.0f)
            {
                float half = trackLength * 0.5f;
                if (delta > half)
                {
                    delta -= trackLength;
                }
                else if (delta < -half)
                {
                    delta += trackLength;
                }
            }

            return delta;
        }

        private static float GetScoreForMotive(
            AIMotiveState motive,
            float raceLine,
            float scavenge,
            float ram,
            float block,
            float nemesis,
            float draft,
            float closer,
            float daredevil,
            float saboteur)
        {
            switch (motive)
            {
                case AIMotiveState.RaceLine: return raceLine;
                case AIMotiveState.ScavengePickup: return scavenge;
                case AIMotiveState.RamTarget: return ram;
                case AIMotiveState.BlockLane: return block;
                case AIMotiveState.RetaliateNemesis: return nemesis;
                case AIMotiveState.DraftSlingshot: return draft;
                case AIMotiveState.EndgameSprint: return closer;
                case AIMotiveState.DaredevilCut: return daredevil;
                case AIMotiveState.DeployHazard: return saboteur;
                default: return raceLine;
            }
        }
    }
}
