using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent city-collider hardening utility for Kalyan Loop:
    /// - Reuses or creates PM_Scooty_LowFriction (0 friction, 0 bounce, Minimum combine).
    /// - Assigns it to every TrackWall, divider, median, barricade, chowk, and building boundary collider.
    /// - Eliminates micro-gaps between consecutive wall/divider/chowk BoxColliders.
    /// - Replaces any stray wall MeshCollider with a primitive BoxCollider.
    /// - Saves modified assets and the active scene cleanly.
    /// </summary>
    public static class KalyanColliderFixer
    {
        public const string WallPhysicsMaterialPath = "Assets/_Project/Art/Materials/PM_Scooty_LowFriction.physicMaterial";

        private static readonly string[] BoundaryNamePrefixes =
        {
            "WallL_",
            "WallR_",
            "DividerCol_",
            "ChowkWall_",
            "ChowkIslandCol_",
            "BarricadeWall_",
            "BarricadeCheek_",
            "DurgadiBarricade",
            "DurgadiEastMedianNoseCol",
            "DurgadiSwMedianNoseCol",
            "BarrierL_",
            "BarrierR_",
            "FlyoverPier_",
            "Arch_Pillar",
            "Arch_Banner"
        };

        private static readonly string[] AllowedRoadMeshColliderNames =
        {
            "RoadSurface",
            "SmallDividers",
            "KalyanChowkPlazas"
        };

        public static PhysicsMaterial GetOrCreateLowFrictionWallMaterial()
        {
            string dir = Path.GetDirectoryName(WallPhysicsMaterialPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            PhysicsMaterial mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(WallPhysicsMaterialPath);
            bool created = false;
            if (mat == null)
            {
                mat = new PhysicsMaterial("PM_Scooty_LowFriction");
                AssetDatabase.CreateAsset(mat, WallPhysicsMaterialPath);
                created = true;
            }

            bool changed = created;
            if (!Mathf.Approximately(mat.dynamicFriction, 0f)) { mat.dynamicFriction = 0f; changed = true; }
            if (!Mathf.Approximately(mat.staticFriction, 0f)) { mat.staticFriction = 0f; changed = true; }
            if (!Mathf.Approximately(mat.bounciness, 0f)) { mat.bounciness = 0f; changed = true; }
            if (mat.frictionCombine != PhysicsMaterialCombine.Minimum) { mat.frictionCombine = PhysicsMaterialCombine.Minimum; changed = true; }
            if (mat.bounceCombine != PhysicsMaterialCombine.Minimum) { mat.bounceCombine = PhysicsMaterialCombine.Minimum; changed = true; }

            if (changed)
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        [MenuItem("Tools/Kalyan Rush/Fix City Colliders")]
        public static void ApplyAndSaveMenu()
        {
            ApplyAndSave();
        }

        public static string ApplyAndSave()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.isLoaded)
            {
                string msg = "[KalyanColliderFixer] ERROR: No valid loaded active scene.";
                Debug.LogError(msg);
                return msg;
            }

            PhysicsMaterial wallMat = GetOrCreateLowFrictionWallMaterial();
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");

            Collider[] allColliders = UnityEngine.Object.FindObjectsByType<Collider>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            int replacedMeshColliders = 0;
            int materialsAssigned = 0;
            int wallLayerColliders = 0;
            int microGapsSealed = 0;
            int dividerOverlapsBumped = 0;

            var wallL = new List<(int idx, BoxCollider box)>();
            var wallR = new List<(int idx, BoxCollider box)>();
            var dividerCols = new List<(int idx, BoxCollider box)>();
            var chowkWalls = new Dictionary<string, List<(int idx, BoxCollider box)>>(StringComparer.Ordinal);

            for (int i = 0; i < allColliders.Length; i++)
            {
                Collider col = allColliders[i];
                if (col == null || col.gameObject.scene != activeScene) continue;
                if (col.isTrigger) continue;

                GameObject go = col.gameObject;
                string name = go.name;
                bool isWallTarget = (trackWallLayer >= 0 && go.layer == trackWallLayer) || HasBoundaryPrefix(name);
                if (!isWallTarget) continue;

                wallLayerColliders++;

                // Replace stray MeshColliders on wall/divider/barricade/building boundaries with BoxColliders
                if (col is MeshCollider mc && !IsAllowedRoadMeshCollider(name, go.layer, trackRoadLayer))
                {
                    Vector3 center = Vector3.zero;
                    Vector3 size = Vector3.one;
                    if (mc.sharedMesh != null)
                    {
                        Bounds b = mc.sharedMesh.bounds;
                        center = b.center;
                        size = new Vector3(
                            Mathf.Max(0.1f, b.size.x),
                            Mathf.Max(0.1f, b.size.y),
                            Mathf.Max(0.1f, b.size.z));
                    }

                    UnityEngine.Object.DestroyImmediate(mc);
                    BoxCollider replacement = go.AddComponent<BoxCollider>();
                    replacement.center = center;
                    replacement.size = size;
                    replacement.isTrigger = false;
                    col = replacement;
                    replacedMeshColliders++;
                    EditorUtility.SetDirty(go);
                }

                // Assign zero-friction wall PhysicsMaterial
                if (col.sharedMaterial != wallMat)
                {
                    col.sharedMaterial = wallMat;
                    EditorUtility.SetDirty(col);
                    materialsAssigned++;
                }

                // Collect indexed BoxCollider series for micro-gap sealing
                if (col is BoxCollider box)
                {
                    if (TryParseTrailingIndex(name, "WallL_", out int wlIdx))
                    {
                        wallL.Add((wlIdx, box));
                    }
                    else if (TryParseTrailingIndex(name, "WallR_", out int wrIdx))
                    {
                        wallR.Add((wrIdx, box));
                    }
                    else if (TryParseTrailingIndex(name, "DividerCol_", out int divIdx))
                    {
                        dividerCols.Add((divIdx, box));
                    }
                    else if (name.StartsWith("ChowkWall_", StringComparison.Ordinal))
                    {
                        int lastUs = name.LastIndexOf('_');
                        if (lastUs > 0 && int.TryParse(name.Substring(lastUs + 1), out int cwIdx))
                        {
                            string key = name.Substring(0, lastUs);
                            if (!chowkWalls.TryGetValue(key, out List<(int idx, BoxCollider box)> list))
                            {
                                list = new List<(int idx, BoxCollider box)>();
                                chowkWalls[key] = list;
                            }
                            list.Add((cwIdx, box));
                        }
                    }
                }
            }

            // Seal any micro-gaps between consecutive segments in WallL, WallR, ChowkWall_*
            microGapsSealed += SealConsecutiveSeries(wallL, requireConsecutiveIndex: true, desiredOverlap: 0.35f);
            microGapsSealed += SealConsecutiveSeries(wallR, requireConsecutiveIndex: true, desiredOverlap: 0.35f);
            foreach (KeyValuePair<string, List<(int idx, BoxCollider box)>> kvp in chowkWalls)
            {
                microGapsSealed += SealConsecutiveSeries(kvp.Value, requireConsecutiveIndex: true, desiredOverlap: 0.35f);
            }

            // Seal DividerCol_* curved-corner micro-notches using exact ClosestPoint gap check
            dividerOverlapsBumped += SealMicroGapsByClosestPoint(dividerCols, requireConsecutiveIndex: true, desiredOverlap: 0.35f);

            // Push any BarricadeWall_*, BarricadeCheek_*, WallL_*, or WallR_* colliders clear of drivable lanes
            int laneProtrusionsCleared = ClearLaneProtrusions(activeScene, trackWallLayer);
            laneProtrusionsCleared += EnsureDurgadiApproachClearance(wallR, wallL);

            // Re-seal any WallL/WallR/Divider micro-gaps after outward clearance shifts
            Physics.SyncTransforms();
            microGapsSealed += SealMicroGapsByClosestPoint(wallL, requireConsecutiveIndex: true, desiredOverlap: 0.35f);
            microGapsSealed += SealMicroGapsByClosestPoint(wallR, requireConsecutiveIndex: true, desiredOverlap: 0.35f);
            dividerOverlapsBumped += SealMicroGapsByClosestPoint(dividerCols, requireConsecutiveIndex: true, desiredOverlap: 0.35f);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(activeScene);
            bool saved = EditorSceneManager.SaveScene(activeScene);

            string summary =
                $"[KalyanColliderFixer] Done (saved={saved}, scene={activeScene.name}): " +
                $"wallColliders={wallLayerColliders}, materialsAssigned={materialsAssigned}, " +
                $"replacedMeshColliders={replacedMeshColliders}, microGapsSealed={microGapsSealed}, " +
                $"dividerOverlapsSealed={dividerOverlapsBumped}, laneProtrusionsCleared={laneProtrusionsCleared}, " +
                $"mat={WallPhysicsMaterialPath}";
            Debug.Log(summary);
            return summary;
        }

        private static bool HasBoundaryPrefix(string name)
        {
            for (int i = 0; i < BoundaryNamePrefixes.Length; i++)
            {
                if (name.StartsWith(BoundaryNamePrefixes[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsAllowedRoadMeshCollider(string name, int layer, int trackRoadLayer)
        {
            if (trackRoadLayer < 0 || layer != trackRoadLayer) return false;
            for (int i = 0; i < AllowedRoadMeshColliderNames.Length; i++)
            {
                if (string.Equals(name, AllowedRoadMeshColliderNames[i], StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryParseTrailingIndex(string name, string prefix, out int idx)
        {
            idx = -1;
            if (!name.StartsWith(prefix, StringComparison.Ordinal)) return false;
            return int.TryParse(name.Substring(prefix.Length), out idx);
        }

        private static int SealConsecutiveSeries(
            List<(int idx, BoxCollider box)> items,
            bool requireConsecutiveIndex,
            float desiredOverlap)
        {
            if (items.Count < 2) return 0;

            items.Sort((a, b) => a.idx.CompareTo(b.idx));
            int adjusted = 0;

            for (int i = 0; i < items.Count - 1; i++)
            {
                var a = items[i];
                var b = items[i + 1];
                if (requireConsecutiveIndex && b.idx != a.idx + 1) continue;
                if (a.box == null || b.box == null) continue;

                Transform ta = a.box.transform;
                Transform tb = b.box.transform;

                Vector3 pa = ta.TransformPoint(a.box.center);
                Vector3 pb = tb.TransformPoint(b.box.center);
                Vector3 fwdA = ta.forward; fwdA.y = 0f;
                Vector3 fwdB = tb.forward; fwdB.y = 0f;
                if (fwdA.sqrMagnitude < 1e-6f || fwdB.sqrMagnitude < 1e-6f) continue;
                fwdA.Normalize();
                fwdB.Normalize();

                float halfLenA = a.box.size.z * 0.5f * Mathf.Abs(ta.lossyScale.z);
                float halfLenB = b.box.size.z * 0.5f * Mathf.Abs(tb.lossyScale.z);

                Vector3 endA = new Vector3(pa.x, 0f, pa.z) + fwdA * halfLenA;
                Vector3 startB = new Vector3(pb.x, 0f, pb.z) - fwdB * halfLenB;
                Vector3 ab = new Vector3(pb.x - pa.x, 0f, pb.z - pa.z);
                if (ab.sqrMagnitude < 1e-6f) continue;

                // Ensure A->B points along the same direction even if a segment was flipped
                Vector3 abDir = ab.normalized;
                if (Vector3.Dot(fwdA, abDir) < 0f) endA = new Vector3(pa.x, 0f, pa.z) - fwdA * halfLenA;
                if (Vector3.Dot(fwdB, abDir) < 0f) startB = new Vector3(pb.x, 0f, pb.z) + fwdB * halfLenB;

                // Signed gap projected along A->B: > 0 is a real gap, < 0 is an overlap (100% idempotent)
                float signedEndpointGap = Vector3.Dot(startB - endA, abDir);

                // Ignore intentional wide road/chowk/median openings (> 1.5m)
                if (signedEndpointGap > 1.5f) continue;

                if (signedEndpointGap > -desiredOverlap)
                {
                    float addEach = (signedEndpointGap + desiredOverlap) * 0.55f;
                    float scaleZA = Mathf.Max(0.001f, Mathf.Abs(ta.lossyScale.z));
                    float scaleZB = Mathf.Max(0.001f, Mathf.Abs(tb.lossyScale.z));

                    Vector3 sa = a.box.size;
                    sa.z += addEach / scaleZA;
                    a.box.size = sa;
                    EditorUtility.SetDirty(a.box);

                    Vector3 sb = b.box.size;
                    sb.z += addEach / scaleZB;
                    b.box.size = sb;
                    EditorUtility.SetDirty(b.box);

                    adjusted++;
                }
            }

            return adjusted;
        }

        private static int SealMicroGapsByClosestPoint(
            List<(int idx, BoxCollider box)> items,
            bool requireConsecutiveIndex,
            float desiredOverlap)
        {
            if (items.Count < 2) return 0;

            items.Sort((a, b) => a.idx.CompareTo(b.idx));
            int adjusted = 0;

            Physics.SyncTransforms();

            for (int i = 0; i < items.Count - 1; i++)
            {
                var a = items[i];
                var b = items[i + 1];
                if (requireConsecutiveIndex && b.idx != a.idx + 1) continue;
                if (a.box == null || b.box == null) continue;

                // Iteratively bridge the exact horizontal ClosestPoint gap until < 0.01m (handles angled/lateral divider joints)
                float horizGap = ComputeHorizClosestGap(a.box, b.box);
                if (horizGap < 0.01f || horizGap > 1.25f) continue;

                bool modified = false;
                for (int tries = 0; tries < 6 && horizGap >= 0.01f; tries++)
                {
                    float prevGap = horizGap;
                    float addEachZ = horizGap * 0.65f + 0.25f;
                    ExtendBoxLocalZ(a.box, addEachZ);
                    ExtendBoxLocalZ(b.box, addEachZ);
                    Physics.SyncTransforms();

                    horizGap = ComputeHorizClosestGap(a.box, b.box);
                    modified = true;

                    // If extending Z barely closed the gap, the offset is lateral/perpendicular — widen X minimally
                    if (horizGap >= 0.01f && (prevGap - horizGap) < 0.02f)
                    {
                        float addEachX = horizGap * 0.65f + 0.15f;
                        ExtendBoxLocalX(a.box, addEachX);
                        ExtendBoxLocalX(b.box, addEachX);
                        Physics.SyncTransforms();
                        horizGap = ComputeHorizClosestGap(a.box, b.box);
                    }
                }

                if (modified)
                {
                    adjusted++;
                }
            }

            return adjusted;
        }

        private static float ComputeHorizClosestGap(Collider a, Collider b)
        {
            Vector3 cb = b.bounds.center;
            Vector3 ptOnA = a.ClosestPoint(cb);
            Vector3 ptOnB = b.ClosestPoint(ptOnA);
            float dx = ptOnA.x - ptOnB.x;
            float dz = ptOnA.z - ptOnB.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static void ExtendBoxLocalZ(BoxCollider box, float worldDelta)
        {
            float scaleZ = Mathf.Max(0.001f, Mathf.Abs(box.transform.lossyScale.z));
            Vector3 s = box.size;
            s.z += worldDelta / scaleZ;
            box.size = s;
            EditorUtility.SetDirty(box);
        }

        private static void ExtendBoxLocalX(BoxCollider box, float worldDelta)
        {
            float scaleX = Mathf.Max(0.001f, Mathf.Abs(box.transform.lossyScale.x));
            Vector3 s = box.size;
            s.x += worldDelta / scaleX;
            box.size = s;
            EditorUtility.SetDirty(box);
        }

        private static int ClearLaneProtrusions(Scene activeScene, int trackWallLayer)
        {
            if (trackWallLayer < 0) return 0;

            BakedSplineAsset spline = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(
                "Assets/_Project/Configs/KalyanLoop_BakedSpline.asset");
            if (spline == null || spline.TotalLength <= 1f) return 0;

            // Collect Chowk island exclusion zones (mirrors ColliderSweepTester)
            var islandCenters = new List<Vector3>();
            var islandExclusionRadii = new List<float>();
            Collider[] allCols = UnityEngine.Object.FindObjectsByType<Collider>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);
            for (int i = 0; i < allCols.Length; i++)
            {
                Collider wc = allCols[i];
                if (wc != null && wc.gameObject.scene == activeScene &&
                    wc.gameObject.name.StartsWith("ChowkIslandCol_", StringComparison.OrdinalIgnoreCase))
                {
                    Bounds b = wc.bounds;
                    islandCenters.Add(b.center);
                    islandExclusionRadii.Add(Mathf.Max(b.extents.x, b.extents.z) + 18.0f);
                }
            }

            const float radius = 0.36f;
            const float probeRadius = radius + 0.22f;
            const float height = 1.85f;
            const float bottomClearance = 0.15f;
            const float edgeInset = 0.65f;
            const float step = 0.5f;
            const int maxIterations = 4;
            float halfSeg = Mathf.Max(0.05f, (height - probeRadius * 2f) * 0.5f);
            float centerYOffset = bottomClearance + probeRadius + halfSeg;
            int wallMask = 1 << trackWallLayer;

            var overlapBuf = new Collider[24];
            var shiftedAccum = new Dictionary<int, float>();
            int cleared = 0;

            GameObject probeGo = new GameObject("__TempLaneClearanceProbe");
            probeGo.hideFlags = HideFlags.HideAndDontSave;
            CapsuleCollider probeCap = probeGo.AddComponent<CapsuleCollider>();
            probeCap.direction = 1;
            probeCap.radius = probeRadius;
            probeCap.height = height;

            try
            {
                for (int iter = 0; iter < maxIterations; iter++)
                {
                    int iterCleared = 0;
                    Physics.SyncTransforms();

                    for (float d = 0f; d < spline.TotalLength; d += step)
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
                        if (insideChowk) continue;

                        float halfDiv = divW * 0.5f;
                        float[] offsets =
                        {
                            -(halfDiv + leftW * BakedSplineAsset.OuterLaneCarriagewayFraction),
                            -(halfDiv + leftW * BakedSplineAsset.InnerLaneCarriagewayFraction),
                            +(halfDiv + rightW * BakedSplineAsset.InnerLaneCarriagewayFraction),
                            +(halfDiv + rightW * BakedSplineAsset.OuterLaneCarriagewayFraction),
                            -(halfDiv + Mathf.Max(0.5f, leftW - edgeInset)),
                            +(halfDiv + Mathf.Max(0.5f, rightW - edgeInset))
                        };

                        for (int l = 0; l < offsets.Length; l++)
                        {
                            float laneOff = offsets[l];
                            Vector3 basePos = centerPos + right * laneOff;
                            Vector3 capCenter = basePos + Vector3.up * centerYOffset;
                            Vector3 p1 = capCenter - Vector3.up * halfSeg;
                            Vector3 p2 = capCenter + Vector3.up * halfSeg;

                            // Compute outward push direction away from the spline centerline on this side
                            Vector3 outwardDir = (laneOff < 0f ? -right : right);
                            outwardDir.y = 0f;
                            if (outwardDir.sqrMagnitude < 1e-6f) continue;
                            outwardDir.Normalize();

                            int hitCount = Physics.OverlapCapsuleNonAlloc(
                                p1, p2, probeRadius, overlapBuf, wallMask, QueryTriggerInteraction.Ignore);
                            if (hitCount > 0)
                            {
                                probeGo.transform.SetPositionAndRotation(capCenter, Quaternion.identity);

                                for (int h = 0; h < hitCount; h++)
                                {
                                    Collider hitCol = overlapBuf[h];
                                    if (hitCol == null || hitCol.gameObject.scene != activeScene) continue;

                                    string n = hitCol.gameObject.name;
                                    bool isBarricade = n.StartsWith("BarricadeWall_", StringComparison.OrdinalIgnoreCase) ||
                                                       n.StartsWith("BarricadeCheek_", StringComparison.OrdinalIgnoreCase) ||
                                                       n.StartsWith("DurgadiBarricadeWall_", StringComparison.OrdinalIgnoreCase) ||
                                                       n.StartsWith("DurgadiBarricadeCheek_", StringComparison.OrdinalIgnoreCase);
                                    bool isSideWall = n.StartsWith("WallL_", StringComparison.OrdinalIgnoreCase) ||
                                                      n.StartsWith("WallR_", StringComparison.OrdinalIgnoreCase);
                                    if (!isBarricade && !isSideWall) continue;

                                    int id = hitCol.GetInstanceID();
                                    shiftedAccum.TryGetValue(id, out float alreadyShifted);
                                    float maxShift = isBarricade ? 8.0f : 3.5f;
                                    if (alreadyShifted >= maxShift) continue;

                                    if (Physics.ComputePenetration(
                                        probeCap, capCenter, Quaternion.identity,
                                        hitCol, hitCol.transform.position, hitCol.transform.rotation,
                                        out Vector3 penDir, out float penDist))
                                    {
                                        // Push collider outward away from the drivable lane (opposite of penDir projected on XZ)
                                        Vector3 pushDir = -penDir;
                                        pushDir.y = 0f;
                                        if (pushDir.sqrMagnitude < 1e-4f || Vector3.Dot(pushDir, outwardDir) < 0f)
                                        {
                                            pushDir = outwardDir;
                                        }
                                        else
                                        {
                                            pushDir.Normalize();
                                        }

                                        float shiftDist = Mathf.Min(penDist + 0.25f, maxShift - alreadyShifted);
                                        if (shiftDist <= 0.01f) continue;

                                        hitCol.transform.position += pushDir * shiftDist;
                                        EditorUtility.SetDirty(hitCol.transform);
                                        shiftedAccum[id] = alreadyShifted + shiftDist;
                                        iterCleared++;
                                        cleared++;
                                        Physics.SyncTransforms();
                                    }
                                }
                            }

                            // Also clear any wall clipped by the forward CapsuleCast (handles curve entries near Chowk rims)
                            if (Physics.CapsuleCast(
                                p1, p2, radius * 0.9f, tangent,
                                out RaycastHit castHit, 1.95f, wallMask, QueryTriggerInteraction.Ignore))
                            {
                                Collider castCol = castHit.collider;
                                if (castCol != null && castCol.gameObject.scene == activeScene)
                                {
                                    string cn = castCol.gameObject.name;
                                    bool isWallOrBar = cn.StartsWith("WallL_", StringComparison.OrdinalIgnoreCase) ||
                                                       cn.StartsWith("WallR_", StringComparison.OrdinalIgnoreCase) ||
                                                       cn.StartsWith("BarricadeWall_", StringComparison.OrdinalIgnoreCase) ||
                                                       cn.StartsWith("BarricadeCheek_", StringComparison.OrdinalIgnoreCase) ||
                                                       cn.StartsWith("DurgadiBarricade", StringComparison.OrdinalIgnoreCase);
                                    if (isWallOrBar)
                                    {
                                        int cid = castCol.GetInstanceID();
                                        shiftedAccum.TryGetValue(cid, out float cAlready);
                                        if (cAlready < 8.0f)
                                        {
                                            float push = 0.65f;
                                            castCol.transform.position += outwardDir * push;
                                            EditorUtility.SetDirty(castCol.transform);
                                            shiftedAccum[cid] = cAlready + push;
                                            iterCleared++;
                                            cleared++;
                                            Physics.SyncTransforms();
                                        }
                                    }
                                }
                            }
                        }
                    }

                    if (iterCleared == 0) break;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probeGo);
            }

            return cleared;
        }

        private static int EnsureDurgadiApproachClearance(
            List<(int idx, BoxCollider box)> wallR,
            List<(int idx, BoxCollider box)> wallL)
        {
            // Ensure WallR_1071 and WallL_1071 at Durgadi Circle SW approach taper never pinch the high-speed entry
            int nudged = 0;
            Vector3 refCenter = new Vector3(-11.49f, 1.40f, -23.07f);
            Vector3 rightDir = new Vector3(0.865f, 0f, -0.495f).normalized;
            const float minClearDistFromCenter = 10.6f;

            for (int i = 0; i < wallR.Count; i++)
            {
                if (wallR[i].idx != 1071 || wallR[i].box == null) continue;
                Vector3 pos = wallR[i].box.transform.position;
                float proj = Vector3.Dot(pos - refCenter, rightDir);
                if (proj < minClearDistFromCenter)
                {
                    float push = (minClearDistFromCenter - proj) + 0.25f;
                    wallR[i].box.transform.position = pos + rightDir * push;
                    EditorUtility.SetDirty(wallR[i].box.transform);
                    nudged++;
                }
            }

            for (int i = 0; i < wallL.Count; i++)
            {
                if ((wallL[i].idx != 1071 && wallL[i].idx != 1072) || wallL[i].box == null) continue;
                Vector3 pos = wallL[i].box.transform.position;
                float proj = Vector3.Dot(pos - refCenter, -rightDir);
                if (proj < minClearDistFromCenter)
                {
                    float push = (minClearDistFromCenter - proj) + 0.25f;
                    wallL[i].box.transform.position = pos - rightDir * push;
                    EditorUtility.SetDirty(wallL[i].box.transform);
                    nudged++;
                }
            }

            if (nudged > 0) Physics.SyncTransforms();
            return nudged;
        }
    }
}
