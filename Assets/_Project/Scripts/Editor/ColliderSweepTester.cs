using System;
using System.Collections.Generic;
using System.Text;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEngine;

namespace KalyanRush.EditorTools
{
    /// <summary>
    /// Strictly READ-ONLY automated collider & geometry sweep for KalyanLoop.
    /// Never modifies, creates, deletes, or saves any scene object, prefab, collider, or asset.
    /// </summary>
    public static class ColliderSweepTester
    {
        private const string SplineAssetPath = "Assets/_Project/Configs/KalyanLoop_BakedSpline.asset";
        private const float SweepStepMeters = 2.0f;
        private const float DefaultCapsuleRadius = 0.40f;
        private const float DefaultCapsuleHeight = 1.40f;
        private const float DefaultCapsuleBottomClearance = 0.25f;
        private const float EdgeInsetMeters = 0.65f;
        private const float MicroGapMinMeters = 0.03f;
        private const float MicroGapMaxMeters = 1.10f;
        private const float MaterialTolerance = 0.001f;
        private const int MaxLoggedPerCategory = 40;

        private sealed class SweepReport
        {
            public int TotalCollidersScanned;
            public int WallCandidateCount;
            public int BadMaterialCount;
            public int MissingMaterialCount;
            public int MeshColliderCount;
            public int NonConvexMeshColliderCount;
            public int LaneOverlapSnagCount;
            public int LaneCastSnagCount;
            public int MicroGapCount;
            public int ChowkSnagCount;
            public int SkippedIntentionalCount;

            public readonly List<string> BadMaterials = new List<string>();
            public readonly List<string> MeshColliders = new List<string>();
            public readonly List<string> LaneSnags = new List<string>();
            public readonly List<string> MicroGaps = new List<string>();
            public readonly List<string> ChowkSnags = new List<string>();

            public int TotalIssues =>
                BadMaterialCount +
                MissingMaterialCount +
                MeshColliderCount +
                LaneOverlapSnagCount +
                LaneCastSnagCount +
                MicroGapCount +
                ChowkSnagCount;
        }

        [MenuItem("Tools/Kalyan Rush/Run Collider Sweep (Read-Only)")]
        public static void RunSweepMenu()
        {
            RunSweep();
        }

        /// <summary>
        /// Entry point for unity-mcp read-only execution. Returns a full summary string and logs findings.
        /// </summary>
        public static string RunSweep()
        {
            Physics.SyncTransforms();

            var report = new SweepReport();
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int checkpointLayer = LayerMask.NameToLayer("Checkpoint");
            int pickupLayer = LayerMask.NameToLayer("Pickup");
            int trafficNearMissLayer = LayerMask.NameToLayer("TrafficNearMiss");
            int scootyLayer = LayerMask.NameToLayer("Scooty");

            float capsuleRadius = DefaultCapsuleRadius;
            float capsuleHeight = DefaultCapsuleHeight;
            float capsuleBottomClearance = DefaultCapsuleBottomClearance;
            TryReadScootyDimensions(ref capsuleRadius, ref capsuleHeight, ref capsuleBottomClearance);

            int wallMask = trackWallLayer >= 0 ? (1 << trackWallLayer) : ~0;
            if (trackWallLayer < 0)
            {
                int excludeMask = 0;
                if (trackRoadLayer >= 0) excludeMask |= (1 << trackRoadLayer);
                if (checkpointLayer >= 0) excludeMask |= (1 << checkpointLayer);
                if (pickupLayer >= 0) excludeMask |= (1 << pickupLayer);
                if (trafficNearMissLayer >= 0) excludeMask |= (1 << trafficNearMissLayer);
                if (scootyLayer >= 0) excludeMask |= (1 << scootyLayer);
                wallMask = ~excludeMask;
            }

            Collider[] allColliders = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            report.TotalCollidersScanned = allColliders.Length;

            var wallColliders = new List<Collider>(allColliders.Length);
            var chowkClusters = new Dictionary<string, List<Collider>>(StringComparer.Ordinal);
            var segmentGroups = new Dictionary<string, List<Collider>>(StringComparer.Ordinal);

            // 1. PhysicsMaterial & MeshCollider audit
            for (int i = 0; i < allColliders.Length; i++)
            {
                Collider col = allColliders[i];
                if (col == null || !col.enabled || col.isTrigger) continue;

                int layer = col.gameObject.layer;
                if (layer == trackRoadLayer || layer == scootyLayer || layer == checkpointLayer ||
                    layer == pickupLayer || layer == trafficNearMissLayer)
                {
                    continue;
                }

                string name = col.gameObject.name;
                bool isWallCandidate = (layer == trackWallLayer) || IsWallLikeName(name) ||
                                       (col.transform.parent != null && IsWallLikeName(col.transform.parent.name));
                if (!isWallCandidate) continue;

                report.WallCandidateCount++;
                wallColliders.Add(col);

                AuditMaterial(col, report);
                AuditMeshCollider(col, report);

                string chowkKey = ExtractChowkClusterKey(name);
                if (chowkKey != null)
                {
                    if (!chowkClusters.TryGetValue(chowkKey, out List<Collider> list))
                    {
                        list = new List<Collider>();
                        chowkClusters[chowkKey] = list;
                    }
                    list.Add(col);
                }

                string groupKey = ExtractSegmentGroupKey(name);
                if (groupKey != null)
                {
                    if (!segmentGroups.TryGetValue(groupKey, out List<Collider> list))
                    {
                        list = new List<Collider>();
                        segmentGroups[groupKey] = list;
                    }
                    list.Add(col);
                }
            }

            // 2. Spline lane & road-edge CapsuleCast / OverlapCapsule sweep
            BakedSplineAsset spline = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(SplineAssetPath);
            if (spline != null && spline.SampleCount > 0 && spline.TotalLength > 1f)
            {
                SweepSplineLanes(spline, wallColliders, wallMask, capsuleRadius, capsuleHeight, capsuleBottomClearance, report);
            }
            else
            {
                report.LaneSnags.Add($"ERROR: Could not load valid spline at '{SplineAssetPath}'.");
            }

            // 3. Adjacent wall/divider/barricade micro-gap check
            AuditMicroGaps(segmentGroups, report);

            // 4. Radial snag check around Chowk / Durgadi Circle clusters (centered on ChowkIslandCol_*)
            SweepChowkClusters(chowkClusters, wallColliders, wallMask, capsuleRadius, capsuleHeight, capsuleBottomClearance, report);

            // Format report
            string summary = FormatReport(report, trackWallLayer, capsuleRadius, capsuleHeight, capsuleBottomClearance, spline);
            if (report.TotalIssues == 0)
            {
                Debug.Log(summary);
            }
            else
            {
                Debug.LogWarning(summary);
            }

            return summary;
        }

        private static void TryReadScootyDimensions(ref float radius, ref float height, ref float bottomClearance)
        {
            ScootyMotor motor = UnityEngine.Object.FindFirstObjectByType<ScootyMotor>(FindObjectsInactive.Exclude);
            if (motor == null) return;

            CapsuleCollider cap = motor.GetComponentInChildren<CapsuleCollider>(false);
            if (cap != null)
            {
                radius = Mathf.Max(0.25f, cap.radius);
                height = Mathf.Max(radius * 2f + 0.1f, cap.height);
                bottomClearance = Mathf.Max(0.15f, cap.center.y - height * 0.5f);
            }
        }

        private static bool IsWallLikeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return ContainsIgnoreCase(name, "TrackWall") ||
                   ContainsIgnoreCase(name, "ChowkWall") ||
                   ContainsIgnoreCase(name, "Barricade") ||
                   ContainsIgnoreCase(name, "Divider") ||
                   ContainsIgnoreCase(name, "Median") ||
                   ContainsIgnoreCase(name, "Building") ||
                   ContainsIgnoreCase(name, "Boundary") ||
                   ContainsIgnoreCase(name, "Guardrail") ||
                   ContainsIgnoreCase(name, "CurbWall");
        }

        private static bool ContainsIgnoreCase(string source, string value)
        {
            return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AuditMaterial(Collider col, SweepReport report)
        {
            PhysicsMaterial mat = col.sharedMaterial;
            string layerName = LayerMask.LayerToName(col.gameObject.layer);
            Vector3 p = col.bounds.center;

            if (mat == null)
            {
                report.MissingMaterialCount++;
                if (report.BadMaterials.Count < MaxLoggedPerCategory)
                {
                    report.BadMaterials.Add($"[MISSING_MAT] '{col.gameObject.name}' layer={layerName} pos=({p.x:F2},{p.y:F2},{p.z:F2})");
                }
                return;
            }

            bool badDyn = Mathf.Abs(mat.dynamicFriction) > MaterialTolerance;
            bool badStat = Mathf.Abs(mat.staticFriction) > MaterialTolerance;
            bool badBounce = Mathf.Abs(mat.bounciness) > MaterialTolerance;
            bool badFCombine = mat.frictionCombine != PhysicsMaterialCombine.Minimum;
            bool badBCombine = mat.bounceCombine != PhysicsMaterialCombine.Minimum;

            if (badDyn || badStat || badBounce || badFCombine || badBCombine)
            {
                report.BadMaterialCount++;
                if (report.BadMaterials.Count < MaxLoggedPerCategory)
                {
                    report.BadMaterials.Add(
                        $"[BAD_MAT] '{col.gameObject.name}' layer={layerName} pos=({p.x:F2},{p.y:F2},{p.z:F2}) " +
                        $"mat='{mat.name}' dyn={mat.dynamicFriction:F3} stat={mat.staticFriction:F3} " +
                        $"bounce={mat.bounciness:F3} fComb={mat.frictionCombine} bComb={mat.bounceCombine}");
                }
            }
        }

        private static void AuditMeshCollider(Collider col, SweepReport report)
        {
            if (col is not MeshCollider mc) return;

            report.MeshColliderCount++;
            if (!mc.convex) report.NonConvexMeshColliderCount++;

            if (report.MeshColliders.Count < MaxLoggedPerCategory)
            {
                string layerName = LayerMask.LayerToName(col.gameObject.layer);
                Vector3 p = col.bounds.center;
                report.MeshColliders.Add(
                    $"[MESH_COL convex={mc.convex}] '{col.gameObject.name}' layer={layerName} pos=({p.x:F2},{p.y:F2},{p.z:F2})");
            }
        }

        private static void SweepSplineLanes(
            BakedSplineAsset spline,
            List<Collider> wallColliders,
            int wallMask,
            float radius,
            float height,
            float bottomClearance,
            SweepReport report)
        {
            float halfSeg = Mathf.Max(0.05f, (height - radius * 2f) * 0.5f);
            float centerYOffset = bottomClearance + radius + halfSeg;
            float totalLen = spline.TotalLength;

            // Collect ChowkIslandCol_* centers & radii so probes don't false-positive on the
            // roundabout island/perimeter where the straight baked spline passes through a chowk.
            var islandCenters = new List<Vector3>();
            var islandExclusionRadii = new List<float>();
            for (int i = 0; i < wallColliders.Count; i++)
            {
                Collider wc = wallColliders[i];
                if (wc != null && wc.gameObject.name.StartsWith("ChowkIslandCol_", StringComparison.OrdinalIgnoreCase))
                {
                    Bounds b = wc.bounds;
                    islandCenters.Add(b.center);
                    float approxR = Mathf.Max(b.extents.x, b.extents.z);
                    islandExclusionRadii.Add(approxR + 18.0f);
                }
            }

            var overlapSeen = new HashSet<int>();
            var castSeen = new HashSet<int>();
            var overlapBuf = new Collider[16];

            string[] laneNames = { "LeftOuter", "LeftInner", "RightInner", "RightOuter", "LeftEdge", "RightEdge", "Center" };

            for (float d = 0f; d < totalLen; d += SweepStepMeters)
            {
                spline.EvaluateCorridorAtDistance(
                    d,
                    out Vector3 centerPos,
                    out Vector3 tangent,
                    out Vector3 right,
                    out float leftW,
                    out float rightW,
                    out float divW,
                    out _);

                bool insideChowk = false;
                for (int c = 0; c < islandCenters.Count; c++)
                {
                    float dx = centerPos.x - islandCenters[c].x;
                    float dz = centerPos.z - islandCenters[c].z;
                    float er = islandExclusionRadii[c];
                    if (dx * dx + dz * dz <= er * er)
                    {
                        insideChowk = true;
                        break;
                    }
                }
                if (insideChowk)
                {
                    report.SkippedIntentionalCount++;
                    continue;
                }

                // Skip Center probe when a divider/median nose starts within +/-6m along the spline
                bool nearDivider = divW > 0.1f;
                if (!nearDivider)
                {
                    spline.EvaluateCorridorAtDistance(d + 6f, out _, out _, out _, out _, out _, out float divAhead, out _);
                    spline.EvaluateCorridorAtDistance(d - 6f, out _, out _, out _, out _, out _, out float divBehind, out _);
                    nearDivider = divAhead > 0.1f || divBehind > 0.1f;
                }

                float halfDiv = divW * 0.5f;
                float leftOuterOff = -(halfDiv + leftW * BakedSplineAsset.OuterLaneCarriagewayFraction);
                float leftInnerOff = -(halfDiv + leftW * BakedSplineAsset.InnerLaneCarriagewayFraction);
                float rightInnerOff = +(halfDiv + rightW * BakedSplineAsset.InnerLaneCarriagewayFraction);
                float rightOuterOff = +(halfDiv + rightW * BakedSplineAsset.OuterLaneCarriagewayFraction);
                float leftEdgeOff = -(halfDiv + Mathf.Max(0.5f, leftW - EdgeInsetMeters));
                float rightEdgeOff = +(halfDiv + Mathf.Max(0.5f, rightW - EdgeInsetMeters));

                float[] offsets =
                {
                    leftOuterOff,
                    leftInnerOff,
                    rightInnerOff,
                    rightOuterOff,
                    leftEdgeOff,
                    rightEdgeOff,
                    0f
                };

                int count = nearDivider ? 6 : 7;

                for (int l = 0; l < count; l++)
                {
                    Vector3 basePos = centerPos + right * offsets[l];
                    Vector3 capCenter = basePos + Vector3.up * centerYOffset;
                    Vector3 p1 = capCenter - Vector3.up * halfSeg;
                    Vector3 p2 = capCenter + Vector3.up * halfSeg;

                    // OverlapCapsule check (protruding collider inside drivable lane)
                    int hitCount = Physics.OverlapCapsuleNonAlloc(p1, p2, radius, overlapBuf, wallMask, QueryTriggerInteraction.Ignore);
                    for (int h = 0; h < hitCount; h++)
                    {
                        Collider hitCol = overlapBuf[h];
                        if (hitCol == null) continue;
                        if (IsIntentionalIslandOrChowkWall(hitCol.gameObject.name))
                        {
                            report.SkippedIntentionalCount++;
                            continue;
                        }
                        int id = hitCol.GetInstanceID();
                        if (overlapSeen.Add(id))
                        {
                            report.LaneOverlapSnagCount++;
                            if (report.LaneSnags.Count < MaxLoggedPerCategory)
                            {
                                string layerName = LayerMask.LayerToName(hitCol.gameObject.layer);
                                Vector3 hp = hitCol.bounds.center;
                                report.LaneSnags.Add(
                                    $"[LANE_OVERLAP {laneNames[l]} d={d:F0}m] '{hitCol.gameObject.name}' layer={layerName} " +
                                    $"colPos=({hp.x:F2},{hp.y:F2},{hp.z:F2}) probePos=({basePos.x:F2},{basePos.y:F2},{basePos.z:F2})");
                            }
                        }
                    }

                    // Forward CapsuleCast check along tangent
                    if (Physics.CapsuleCast(p1, p2, radius * 0.9f, tangent, out RaycastHit hit, SweepStepMeters * 0.95f, wallMask, QueryTriggerInteraction.Ignore))
                    {
                        if (IsIntentionalIslandOrChowkWall(hit.collider.gameObject.name))
                        {
                            report.SkippedIntentionalCount++;
                            continue;
                        }
                        int id = hit.collider.GetInstanceID();
                        if (castSeen.Add(id))
                        {
                            report.LaneCastSnagCount++;
                            if (report.LaneSnags.Count < MaxLoggedPerCategory)
                            {
                                string layerName = LayerMask.LayerToName(hit.collider.gameObject.layer);
                                Vector3 hp = hit.point;
                                report.LaneSnags.Add(
                                    $"[LANE_CAST {laneNames[l]} d={d:F0}m] '{hit.collider.gameObject.name}' layer={layerName} " +
                                    $"hit=({hp.x:F2},{hp.y:F2},{hp.z:F2}) normal=({hit.normal.x:F2},{hit.normal.y:F2},{hit.normal.z:F2})");
                            }
                        }
                    }
                }
            }
        }

        private static bool IsIntentionalIslandOrChowkWall(string name)
        {
            return name.StartsWith("ChowkIslandCol_", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("ChowkWall_", StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractChowkClusterKey(string name)
        {
            if (name.StartsWith("ChowkWall_", StringComparison.OrdinalIgnoreCase))
            {
                int lastUnderscore = name.LastIndexOf('_');
                if (lastUnderscore > "ChowkWall_".Length)
                {
                    return name.Substring(0, lastUnderscore);
                }
            }
            return null;
        }

        private static string ExtractSegmentGroupKey(string name)
        {
            int lastUnderscore = name.LastIndexOf('_');
            if (lastUnderscore <= 0) return null;

            string suffix = name.Substring(lastUnderscore + 1);
            if (!int.TryParse(suffix, out _)) return null;

            string prefix = name.Substring(0, lastUnderscore);
            if (prefix.StartsWith("ChowkWall_", StringComparison.OrdinalIgnoreCase) ||
                prefix.StartsWith("BarricadeWall", StringComparison.OrdinalIgnoreCase) ||
                prefix.StartsWith("TrackWall", StringComparison.OrdinalIgnoreCase) ||
                prefix.StartsWith("Divider", StringComparison.OrdinalIgnoreCase) ||
                prefix.StartsWith("Median", StringComparison.OrdinalIgnoreCase))
            {
                return prefix;
            }
            return null;
        }

        private static int ExtractTrailingIndex(string name)
        {
            int lastUnderscore = name.LastIndexOf('_');
            if (lastUnderscore > 0 && int.TryParse(name.Substring(lastUnderscore + 1), out int idx))
            {
                return idx;
            }
            return -1;
        }

        private static void AuditMicroGaps(Dictionary<string, List<Collider>> groups, SweepReport report)
        {
            foreach (var kvp in groups)
            {
                List<Collider> list = kvp.Value;
                if (list.Count < 2) continue;

                list.Sort((a, b) => ExtractTrailingIndex(a.gameObject.name).CompareTo(ExtractTrailingIndex(b.gameObject.name)));

                for (int i = 0; i < list.Count - 1; i++)
                {
                    Collider a = list[i];
                    Collider b = list[i + 1];
                    int idxA = ExtractTrailingIndex(a.gameObject.name);
                    int idxB = ExtractTrailingIndex(b.gameObject.name);
                    if (idxA < 0 || idxB < 0 || idxB - idxA != 1) continue;

                    Vector3 ca = a.bounds.center;
                    Vector3 cb = b.bounds.center;
                    Vector3 ptOnA = a.ClosestPoint(cb);
                    Vector3 ptOnB = b.ClosestPoint(ptOnA);

                    float dx = ptOnA.x - ptOnB.x;
                    float dz = ptOnA.z - ptOnB.z;
                    float horizGap = Mathf.Sqrt(dx * dx + dz * dz);

                    if (horizGap >= MicroGapMinMeters && horizGap <= MicroGapMaxMeters)
                    {
                        report.MicroGapCount++;
                        if (report.MicroGaps.Count < MaxLoggedPerCategory)
                        {
                            Vector3 mid = (ptOnA + ptOnB) * 0.5f;
                            string layerName = LayerMask.LayerToName(a.gameObject.layer);
                            report.MicroGaps.Add(
                                $"[MICRO_GAP {horizGap:F3}m] '{a.gameObject.name}' <-> '{b.gameObject.name}' " +
                                $"layer={layerName} mid=({mid.x:F2},{mid.y:F2},{mid.z:F2})");
                        }
                    }
                }
            }
        }

        private static void SweepChowkClusters(
            Dictionary<string, List<Collider>> chowkClusters,
            List<Collider> wallColliders,
            int wallMask,
            float radius,
            float height,
            float bottomClearance,
            SweepReport report)
        {
            float halfSeg = Mathf.Max(0.05f, (height - radius * 2f) * 0.5f);
            float centerYOffset = bottomClearance + radius + halfSeg;
            var seen = new HashSet<int>();

            foreach (var kvp in chowkClusters)
            {
                List<Collider> cols = kvp.Value;
                if (cols.Count < 4) continue;

                // Prefer the actual ChowkIslandCol_* center matching this chowk name so open road mouths
                // do not bias the centroid and create false-positive radius deltas.
                string suffix = kvp.Key.Substring("ChowkWall_".Length);
                Vector3 center = Vector3.zero;
                bool foundIsland = false;
                for (int i = 0; i < wallColliders.Count; i++)
                {
                    Collider wc = wallColliders[i];
                    if (wc != null &&
                        wc.gameObject.name.StartsWith("ChowkIslandCol_", StringComparison.OrdinalIgnoreCase) &&
                        wc.gameObject.name.IndexOf(suffix, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        center = wc.bounds.center;
                        foundIsland = true;
                        break;
                    }
                }
                if (!foundIsland)
                {
                    for (int i = 0; i < cols.Count; i++) center += cols[i].bounds.center;
                    center /= cols.Count;
                }

                var radii = new List<float>(cols.Count);
                for (int i = 0; i < cols.Count; i++)
                {
                    Vector3 d = cols[i].bounds.center - center;
                    d.y = 0f;
                    radii.Add(d.magnitude);
                }
                radii.Sort();
                float medianR = radii[radii.Count / 2];
                float probeRingR = Mathf.Max(2f, medianR - 1.5f);

                const int radialSteps = 16;
                for (int s = 0; s < radialSteps; s++)
                {
                    float ang = (s / (float)radialSteps) * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                    Vector3 p1 = center + dir * (probeRingR * 0.55f) + Vector3.up * (centerYOffset - halfSeg);
                    Vector3 p2 = p1 + Vector3.up * (halfSeg * 2f);

                    if (Physics.CapsuleCast(p1, p2, radius * 0.9f, dir, out RaycastHit hit, probeRingR * 0.45f, wallMask, QueryTriggerInteraction.Ignore))
                    {
                        if (hit.collider.gameObject.name.StartsWith("ChowkIslandCol_", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        float hitR = Vector3.Distance(
                            new Vector3(hit.point.x, 0f, hit.point.z),
                            new Vector3(center.x, 0f, center.z));

                        if (hitR < medianR - 2.0f && seen.Add(hit.collider.GetInstanceID()))
                        {
                            report.ChowkSnagCount++;
                            if (report.ChowkSnags.Count < MaxLoggedPerCategory)
                            {
                                string layerName = LayerMask.LayerToName(hit.collider.gameObject.layer);
                                report.ChowkSnags.Add(
                                    $"[CHOWK_PROTRUSION {kvp.Key}] '{hit.collider.gameObject.name}' layer={layerName} " +
                                    $"hit=({hit.point.x:F2},{hit.point.y:F2},{hit.point.z:F2}) r={hitR:F2}m (median={medianR:F2}m)");
                            }
                        }
                    }
                }
            }
        }

        private static string FormatReport(
            SweepReport report,
            int trackWallLayer,
            float capsuleRadius,
            float capsuleHeight,
            float bottomClearance,
            BakedSplineAsset spline)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("=== COLLIDER SWEEP REPORT (READ-ONLY) ===");
            sb.AppendLine($"Verdict: {(report.TotalIssues == 0 ? "PASS (0 issues)" : $"FAIL ({report.TotalIssues} issues)")}");
            sb.AppendLine($"TrackWallLayer={trackWallLayer} | Capsule(r={capsuleRadius:F2}, h={capsuleHeight:F2}, clearance={bottomClearance:F2})");
            sb.AppendLine($"Spline: {(spline != null ? $"{spline.SampleCount} samples, {spline.TotalLength:F1}m" : "MISSING")}");
            sb.AppendLine($"Colliders scanned={report.TotalCollidersScanned} | Wall candidates={report.WallCandidateCount}");
            sb.AppendLine($"Missing PhysicsMaterial: {report.MissingMaterialCount}");
            sb.AppendLine($"Bad PhysicsMaterial:     {report.BadMaterialCount}");
            sb.AppendLine($"Wall MeshColliders:      {report.MeshColliderCount} (non-convex={report.NonConvexMeshColliderCount})");
            sb.AppendLine($"Lane Overlap snags:      {report.LaneOverlapSnagCount}");
            sb.AppendLine($"Lane CapsuleCast snags:  {report.LaneCastSnagCount}");
            sb.AppendLine($"Micro-gaps (0.03-1.10m): {report.MicroGapCount}");
            sb.AppendLine($"Chowk protrusions:       {report.ChowkSnagCount}");
            sb.AppendLine($"Intentional skipped:     {report.SkippedIntentionalCount}");

            AppendSection(sb, "PhysicsMaterial Issues", report.BadMaterials);
            AppendSection(sb, "Wall MeshColliders", report.MeshColliders);
            AppendSection(sb, "Spline Lane Snags", report.LaneSnags);
            AppendSection(sb, "Micro-Gaps", report.MicroGaps);
            AppendSection(sb, "Chowk Protrusions", report.ChowkSnags);

            return sb.ToString();
        }

        private static void AppendSection(StringBuilder sb, string title, List<string> items)
        {
            if (items.Count == 0) return;
            sb.AppendLine($"--- {title} (showing {items.Count}) ---");
            for (int i = 0; i < items.Count; i++)
            {
                sb.AppendLine(items[i]);
            }
        }
    }
}
