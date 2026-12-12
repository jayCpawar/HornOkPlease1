using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Ticket 5C Editor Window (Tools -> Kalyan Rush -> Build Real Kalyan Corridor):
    /// imports exact GeoJSON route, OSM corridor buildings, and landmark pins from Assets/_Project/MapData/
    /// to build the ~4.17 km real-data Kalyan West circuit with WebGL-friendly batched geometry.
    /// </summary>
    public sealed class KalyanRealCorridorWindow : EditorWindow
    {
        public const string CorridorConfigAssetPath = "Assets/_Project/Configs/KalyanCorridor_Config.asset";
        public const string RouteGeoJsonPath = "Assets/_Project/MapData/kalyan_route.geojson";
        public const string OsmGeoJsonPath = "Assets/_Project/MapData/kalyan_osm.geojson";
        public const string SubRoadsGeoJsonPath = "Assets/_Project/MapData/kalyan_roads.geojson";
        public const string LandmarksJsonPath = "Assets/_Project/MapData/kalyan_landmarks.json";

        private const string TrackRootName = "KalyanLoopTrack";
        private const string SplineObjectName = "KalyanTrackSpline";
        private const float RouteDeduplicateMeters = 2.5f;
        private const float CorridorRoadMeshStepMeters = 2.0f;

        [SerializeField] private TrackCorridorConfigSO _corridorConfig;
        [SerializeField] private KalyanVisualStyleSO _visualStyle;
        private string _lastStatus = "Ready.";

        [MenuItem("Tools/Kalyan Rush/Build Real Kalyan Corridor")]
        public static void OpenWindow()
        {
            KalyanRealCorridorWindow window = GetWindow<KalyanRealCorridorWindow>("Real Kalyan Corridor");
            window.minSize = new Vector2(430f, 340f);
            window.EnsureConfigsLoaded();
            window.Show();
        }

        private void OnEnable()
        {
            EnsureConfigsLoaded();
        }

        private void EnsureConfigsLoaded()
        {
            if (_corridorConfig == null) _corridorConfig = LoadOrCreateCorridorConfigAsset();
            if (_visualStyle == null) _visualStyle = KalyanVisualDetailsTool.LoadOrCreateVisualStyleAsset();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Real-Data Kalyan Corridor Importer (Ticket 5C)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Parses kalyan_route.geojson, kalyan_osm.geojson (65m corridor + road auto-pushback + Mesh.CombineMeshes), " +
                "and kalyan_landmarks.json (uncombined KalyanHeroLandmarks), regenerates TrackRoad / TrackWalls / 20 Checkpoints, " +
                "and bakes KalyanLoop_BakedSpline.asset.",
                MessageType.Info);

            EditorGUILayout.Space(6f);
            _corridorConfig = (TrackCorridorConfigSO)EditorGUILayout.ObjectField(
                "Corridor Config", _corridorConfig, typeof(TrackCorridorConfigSO), false);
            _visualStyle = (KalyanVisualStyleSO)EditorGUILayout.ObjectField(
                "Visual Style Config", _visualStyle, typeof(KalyanVisualStyleSO), false);

            EditorGUILayout.LabelField("Route GeoJSON:", RouteGeoJsonPath, EditorStyles.miniLabel);
            EditorGUILayout.LabelField("OSM GeoJSON:", OsmGeoJsonPath, EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Landmarks JSON:", LandmarksJsonPath, EditorStyles.miniLabel);

            EditorGUILayout.Space(10f);

            if (GUILayout.Button("Build Real Kalyan Corridor", GUILayout.Height(36f)))
            {
                EnsureConfigsLoaded();
                _lastStatus = ExecuteBuildRealCorridorInActiveScene(rebuildSplineFromGeoJson: true);
            }

            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Rebuild Street Blocks & Heroes Only", GUILayout.Height(28f)))
                {
                    EnsureConfigsLoaded();
                    _lastStatus = ExecuteRebuildStreetAndHeroDetailsOnly();
                }

                if (GUILayout.Button("Place Map Reference Quad", GUILayout.Width(175f), GUILayout.Height(28f)))
                {
                    EnsureConfigsLoaded();
                    GameObject mapPlane = KalyanCorridorBuildingsAndLandmarks.CreateOrReplaceEditorMapReference(_corridorConfig);
                    Selection.activeGameObject = mapPlane;
                    _lastStatus = $"Placed {mapPlane.name} (Tag={mapPlane.tag}) @ {mapPlane.transform.position}.";
                }
            }

            EditorGUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Re-Bake From Edited Spline", GUILayout.Height(28f)))
                {
                    EnsureConfigsLoaded();
                    _lastStatus = ExecuteBuildRealCorridorInActiveScene(rebuildSplineFromGeoJson: false);
                }

                if (GUILayout.Button("Reset Corridor Config", GUILayout.Width(155f), GUILayout.Height(28f)))
                {
                    EnsureConfigsLoaded();
                    Undo.RecordObject(_corridorConfig, "Reset TrackCorridorConfigSO");
                    _corridorConfig.ResetToDefaultKalyanCorridor();
                    EditorUtility.SetDirty(_corridorConfig);
                    AssetDatabase.SaveAssets();
                    _lastStatus = "Corridor config reset to defaults.";
                }
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Result: " + _lastStatus, EditorStyles.wordWrappedMiniLabel);
        }

        /// <summary>
        /// Keeps the existing real GeoJSON road spline, road mesh, TrackWalls, Checkpoints, and BakedSplineAsset
        /// intact while regenerating GroundPlane, 2.8m Footpaths, Street Blocks, Dividers, Streetlights,
        /// Hero Landmarks, and EditorOnly_MapReference.
        /// </summary>
        public static string ExecuteRebuildStreetAndHeroDetailsOnly()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
            {
                return "Failed: No valid active scene.";
            }

            TrackCorridorConfigSO corridorConfig = LoadOrCreateCorridorConfigAsset();
            KalyanVisualStyleSO visualStyle = KalyanVisualDetailsTool.LoadOrCreateVisualStyleAsset();
            BakedSplineAsset baked = KalyanLoopTrackGeneratorWindow.LoadOrCreateBakedSplineAsset();
            if (baked == null || baked.Positions == null || baked.Positions.Length < 2)
            {
                return ExecuteBuildRealCorridorInActiveScene(rebuildSplineFromGeoJson: true);
            }

            ClearVisualCorridorObjectsOnly(activeScene);

            KalyanCorridorBuildingsAndLandmarks.BuildCorridorAndLandmarks(
                OsmGeoJsonPath,
                SubRoadsGeoJsonPath,
                LandmarksJsonPath,
                corridorConfig,
                baked,
                visualStyle,
                out int streetPlotCount,
                out int heroCount,
                out int combinedChunks,
                out int signCount,
                out int subRoadStubCount,
                out int junctionOpeningCount);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(activeScene);
            if (!string.IsNullOrEmpty(activeScene.path))
            {
                EditorSceneManager.SaveScene(activeScene);
            }

            string report =
                $"Rebuilt Street Details (Road/Spline/Walls untouched) | StreetPlots={streetPlotCount} (CombinedChunks={combinedChunks}, Signs={signCount}) | " +
                $"SubRoadStubs={subRoadStubCount} | JunctionOpenings={junctionOpeningCount} | HeroLandmarks={heroCount} | EditorMapPlane={KalyanCorridorBuildingsAndLandmarks.EditorMapPlaneName}";

            Debug.Log("[KalyanRealCorridorWindow] " + report);
            return report;
        }

        public static string ExecuteBuildRealCorridorInActiveScene(bool rebuildSplineFromGeoJson = true)
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
            {
                return "Failed: No valid active scene.";
            }

            TrackCorridorConfigSO corridorConfig = LoadOrCreateCorridorConfigAsset();
            KalyanVisualStyleSO visualStyle = KalyanVisualDetailsTool.LoadOrCreateVisualStyleAsset();

            List<Vector3> preservedKnotPositions = null;
            if (!rebuildSplineFromGeoJson)
            {
                SplineContainer existing = FindExistingSplineContainer();
                if (existing != null && existing.Spline != null && existing.Spline.Count >= 3)
                {
                    preservedKnotPositions = new List<Vector3>(existing.Spline.Count);
                    Vector3 offset = existing.transform.position;
                    for (int i = 0; i < existing.Spline.Count; i++)
                    {
                        preservedKnotPositions.Add(offset + (Vector3)existing.Spline[i].Position);
                    }
                }
                else
                {
                    rebuildSplineFromGeoJson = true;
                }
            }

            List<Vector2> routePointsXZ;
            if (rebuildSplineFromGeoJson)
            {
                routePointsXZ = ParseRouteGeoJson(RouteGeoJsonPath, corridorConfig);
                if (routePointsXZ == null || routePointsXZ.Count < 4)
                {
                    return "Failed: Could not parse at least 4 valid route vertices from " + RouteGeoJsonPath;
                }
            }
            else
            {
                routePointsXZ = new List<Vector2>(preservedKnotPositions.Count);
                for (int i = 0; i < preservedKnotPositions.Count; i++)
                {
                    routePointsXZ.Add(new Vector2(preservedKnotPositions[i].x, preservedKnotPositions[i].z));
                }
            }

            ClearSceneCorridorObjects(activeScene);

            GameObject trackRoot = new GameObject(TrackRootName);
            GameObject splineObj = new GameObject(SplineObjectName);
            splineObj.transform.SetParent(trackRoot.transform, false);

            SplineContainer splineContainer = splineObj.AddComponent<SplineContainer>();
            Spline spline = splineContainer.Spline;
            spline.Clear();

            PopulateAutoSmoothRouteSpline(routePointsXZ, preservedKnotPositions, corridorConfig, spline);

            BakedSplineAsset baked = KalyanLoopTrackGeneratorWindow.LoadOrCreateBakedSplineAsset();
            BakeCorridorSpline(spline, corridorConfig, baked, out float maxSlopeDeg, out float minY, out float maxY);

            KalyanLoopTrackGeneratorWindow.BlockoutMaterials blockMats = KalyanLoopTrackGeneratorWindow.EnsureBlockoutMaterials();
            KalyanLoopTrackGeneratorWindow.BuildRoadMeshes(trackRoot.transform, baked, blockMats, CorridorRoadMeshStepMeters);
            BuildFlyoverPiersInTrack(trackRoot.transform, baked, corridorConfig.PierSpacingMeters, blockMats.FlyoverConcrete);
            KalyanLoopTrackGeneratorWindow.BuildTrackWalls(trackRoot.transform, baked);
            KalyanLoopTrackGeneratorWindow.BuildCheckpoints(trackRoot.transform, baked, corridorConfig.CheckpointCount);

            KalyanCorridorBuildingsAndLandmarks.BuildCorridorAndLandmarks(
                OsmGeoJsonPath,
                SubRoadsGeoJsonPath,
                LandmarksJsonPath,
                corridorConfig,
                baked,
                visualStyle,
                out int extrudedOsmCount,
                out int heroCount,
                out int combinedChunks,
                out int osmSignCount,
                out int subRoadStubCount,
                out int junctionOpeningCount);

            KalyanLoopTrackGeneratorWindow.PositionPlayerScootyAndCamera(baked, spawnHeightOffset: 0.6f);

            EditorUtility.SetDirty(corridorConfig);
            EditorUtility.SetDirty(baked);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(activeScene);
            if (!string.IsNullOrEmpty(activeScene.path))
            {
                EditorSceneManager.SaveScene(activeScene);
            }

            string report =
                $"Built Real Kalyan Corridor | Length={baked.TotalLength:F2}m | Samples={baked.SampleCount} | " +
                $"Elev=[{minY:F2}..{maxY:F2}]m | MaxSlope={maxSlopeDeg:F2}deg | Checkpoints={corridorConfig.CheckpointCount} | " +
                $"SubRoadStubs={subRoadStubCount} | JunctionOpenings={junctionOpeningCount} | " +
                $"Buildings={extrudedOsmCount} (Chunks={combinedChunks}, Signs={osmSignCount}) | HeroLandmarks={heroCount}";

            Debug.Log("[KalyanRealCorridorWindow] " + report);
            return report;
        }

        public static TrackCorridorConfigSO LoadOrCreateCorridorConfigAsset()
        {
            EnsureFolderExists("Assets/_Project/Configs");
            TrackCorridorConfigSO existing = AssetDatabase.LoadAssetAtPath<TrackCorridorConfigSO>(CorridorConfigAssetPath);
            if (existing != null) return existing;

            TrackCorridorConfigSO created = CreateInstance<TrackCorridorConfigSO>();
            created.ResetToDefaultKalyanCorridor();
            AssetDatabase.CreateAsset(created, CorridorConfigAssetPath);
            AssetDatabase.SaveAssets();
            return created;
        }

        private static List<Vector2> ParseRouteGeoJson(string path, TrackCorridorConfigSO config)
        {
            if (!File.Exists(path)) return null;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            if (features == null || features.Count == 0) return null;

            List<object> rawCoordList = null;
            for (int f = 0; f < features.Count; f++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[f]);
                Dictionary<string, object> geom = GeoJsonMiniParser.AsDict(feat?["geometry"]);
                if (geom == null) continue;

                string gType = GeoJsonMiniParser.GetString(geom, "type");
                if (gType == "Polygon")
                {
                    List<object> rings = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (rings != null && rings.Count > 0)
                    {
                        rawCoordList = GeoJsonMiniParser.AsList(rings[0]);
                        break;
                    }
                }
                else if (gType == "LineString")
                {
                    rawCoordList = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (rawCoordList != null && rawCoordList.Count >= 3) break;
                }
            }

            if (rawCoordList == null || rawCoordList.Count < 3) return null;

            // Origin = first vertex (Durgadi Circle) with TrackScale = 1.0 for 1:1 OSM alignment
            if (!GeoJsonMiniParser.TryReadCoordPair(rawCoordList[0], out double firstLon, out double firstLat)) return null;
            config.OriginLatitude = firstLat;
            config.OriginLongitude = firstLon;
            config.TrackScale = 1.0f;

            double cosOriginLat = Math.Cos(firstLat * (Math.PI / 180.0));
            List<Vector2> rawXZ = new List<Vector2>(rawCoordList.Count);

            for (int i = 0; i < rawCoordList.Count; i++)
            {
                if (!GeoJsonMiniParser.TryReadCoordPair(rawCoordList[i], out double lon, out double lat)) continue;
                float z = (float)((lat - firstLat) * 111132.0 * config.TrackScale);
                float x = (float)((lon - firstLon) * 111320.0 * cosOriginLat * config.TrackScale);
                rawXZ.Add(new Vector2(x, z));
            }

            if (rawXZ.Count < 3) return null;

            // Deduplicate consecutive near-identical vertices (< 2.5m apart)
            List<Vector2> deduped = new List<Vector2>(rawXZ.Count) { rawXZ[0] };
            float minSepSq = RouteDeduplicateMeters * RouteDeduplicateMeters;

            for (int i = 1; i < rawXZ.Count; i++)
            {
                if ((rawXZ[i] - deduped[deduped.Count - 1]).sqrMagnitude >= minSepSq)
                {
                    deduped.Add(rawXZ[i]);
                }
            }

            // Strip redundant closing vertex before setting Closed = true
            if (deduped.Count > 3 && (deduped[0] - deduped[deduped.Count - 1]).sqrMagnitude < minSepSq)
            {
                deduped.RemoveAt(deduped.Count - 1);
            }

            return deduped;
        }

        private static void PopulateAutoSmoothRouteSpline(
            List<Vector2> pointsXZ,
            List<Vector3> preserved3D,
            TrackCorridorConfigSO config,
            Spline spline)
        {
            int count = pointsXZ.Count;
            float[] cumDist = new float[count + 1];
            for (int i = 0; i < count; i++)
            {
                Vector2 a = pointsXZ[i];
                Vector2 b = pointsXZ[(i + 1) % count];
                cumDist[i + 1] = cumDist[i] + Vector2.Distance(a, b);
            }

            float polyLength = Mathf.Max(1f, cumDist[count]);

            for (int i = 0; i < count; i++)
            {
                float t = cumDist[i] / polyLength;
                float y = preserved3D != null && i < preserved3D.Count
                    ? preserved3D[i].y
                    : config.EvaluateElevationAtT(t);

                Vector3 pos = new Vector3(pointsXZ[i].x, y, pointsXZ[i].y);
                spline.Add(new BezierKnot(new float3(pos.x, pos.y, pos.z)), TangentMode.AutoSmooth);
            }

            spline.Closed = true;
            spline.SetTangentMode(TangentMode.AutoSmooth);
        }

        private static void BakeCorridorSpline(
            Spline spline,
            TrackCorridorConfigSO config,
            BakedSplineAsset targetAsset,
            out float maxSlopeDeg,
            out float minY,
            out float maxY)
        {
            float totalLength = spline.GetLength();
            int sampleCount = Mathf.Max(2, Mathf.FloorToInt(totalLength / BakedSplineAsset.SampleIntervalMeters));

            Vector3[] positions = new Vector3[sampleCount];
            Vector3[] tangents = new Vector3[sampleCount];
            Vector3[] rights = new Vector3[sampleCount];
            float[] widths = new float[sampleCount];
            byte[] sectorIds = new byte[sampleCount];

            maxSlopeDeg = 0f;
            minY = float.MaxValue;
            maxY = float.MinValue;

            for (int i = 0; i < sampleCount; i++)
            {
                float dist = i * BakedSplineAsset.SampleIntervalMeters;
                float t = totalLength > 0.001f ? dist / totalLength : 0f;
                float splineNormT = spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                spline.Evaluate(splineNormT, out float3 p3, out float3 t3, out float3 _);

                Vector3 pos = new Vector3(p3.x, p3.y, p3.z);
                float profileElev = config.EvaluateElevationAtT(t);
                if (profileElev <= 0.01f && pos.y < 0f)
                {
                    pos.y = 0f;
                }

                Vector3 tangent = new Vector3(t3.x, t3.y, t3.z);
                tangent = tangent.sqrMagnitude > 0.00001f ? tangent.normalized : Vector3.forward;

                Vector3 right = Vector3.Cross(Vector3.up, tangent);
                right = right.sqrMagnitude > 0.00001f ? right.normalized : Vector3.right;

                positions[i] = pos;
                tangents[i] = tangent;
                rights[i] = right;
                widths[i] = config.EvaluateWidthAtT(t);
                sectorIds[i] = config.EvaluateSectorAtT(t);

                if (pos.y < minY) minY = pos.y;
                if (pos.y > maxY) maxY = pos.y;
            }

            // Recompute tangents & slope after any flat-ground clamping
            for (int i = 0; i < sampleCount; i++)
            {
                Vector3 prev = positions[(i - 1 + sampleCount) % sampleCount];
                Vector3 next = positions[(i + 1) % sampleCount];
                Vector3 delta = next - prev;
                if (delta.sqrMagnitude > 0.0001f)
                {
                    Vector3 t = delta.normalized;
                    tangents[i] = t;
                    Vector3 r = Vector3.Cross(Vector3.up, t);
                    rights[i] = r.sqrMagnitude > 0.00001f ? r.normalized : Vector3.right;
                }

                float slope = Mathf.Asin(Mathf.Clamp(Mathf.Abs(tangents[i].y), 0f, 1f)) * Mathf.Rad2Deg;
                if (slope > maxSlopeDeg) maxSlopeDeg = slope;
            }

            targetAsset.SetBakedData(
                positions,
                tangents,
                rights,
                widths,
                sectorIds,
                totalLength,
                new float[] { BakedSplineAsset.LeftSlowRatio, BakedSplineAsset.RightFastRatio });
        }

        private static void BuildFlyoverPiersInTrack(
            Transform trackRoot,
            BakedSplineAsset baked,
            float spacingMeters,
            Material pierMat)
        {
            float totalLength = baked.TotalLength;
            float step = Mathf.Max(10f, spacingMeters);

            List<CombineInstance> pierParts = new List<CombineInstance>(128);
            List<Mesh> tempMeshes = new List<Mesh>(128);

            for (float d = 0f; d < totalLength; d += step)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out _, out float width);
                if (pos.y <= 1.0f) continue;

                Vector3 flatFwd = new Vector3(tan.x, 0f, tan.z);
                Quaternion rot = flatFwd.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                    : Quaternion.identity;

                float deckBottom = Mathf.Max(0.3f, pos.y - 0.65f);

                Mesh capMesh = KalyanCorridorBuildingsAndLandmarks.BuildTransformedBoxMesh(
                    new Vector3(pos.x, Mathf.Max(0.25f, pos.y - 0.9f), pos.z),
                    rot,
                    new Vector3(width * 0.65f, 0.85f, 2.0f));
                pierParts.Add(new CombineInstance { mesh = capMesh, transform = Matrix4x4.identity });
                tempMeshes.Add(capMesh);

                Mesh colMesh = KalyanCorridorBuildingsAndLandmarks.BuildTransformedBoxMesh(
                    new Vector3(pos.x, deckBottom * 0.5f, pos.z),
                    rot,
                    new Vector3(2.2f, deckBottom, 1.9f));
                pierParts.Add(new CombineInstance { mesh = colMesh, transform = Matrix4x4.identity });
                tempMeshes.Add(colMesh);
            }

            if (pierParts.Count == 0) return;

            EnsureFolderExists(KalyanLoopTrackGeneratorWindow.ModelsFolder);
            const string piersMeshPath = KalyanLoopTrackGeneratorWindow.ModelsFolder + "/KalyanLoop_FlyoverPiersMesh.asset";
            Mesh existingMesh = AssetDatabase.LoadAssetAtPath<Mesh>(piersMeshPath);
            if (existingMesh != null) AssetDatabase.DeleteAsset(piersMeshPath);

            Mesh combinedPiers = new Mesh { name = "KalyanLoop_FlyoverPiersMesh" };
            combinedPiers.CombineMeshes(pierParts.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combinedPiers.RecalculateBounds();
            AssetDatabase.CreateAsset(combinedPiers, piersMeshPath);

            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) DestroyImmediate(tempMeshes[i]);
            }

            GameObject piersObj = new GameObject("FlyoverPiers");
            piersObj.transform.SetParent(trackRoot, false);
            piersObj.isStatic = true;
            piersObj.AddComponent<MeshFilter>().sharedMesh = combinedPiers;
            MeshRenderer mr = piersObj.AddComponent<MeshRenderer>();
            if (pierMat != null) mr.sharedMaterial = pierMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void ClearVisualCorridorObjectsOnly(Scene scene)
        {
            string[] visualNames =
            {
                "KalyanEnvironment",
                KalyanVisualDetailsTool.VisualDetailsRootName,
                KalyanCorridorBuildingsAndLandmarks.CombinedRootName,
                KalyanCorridorBuildingsAndLandmarks.SubRoadsRootName,
                KalyanCorridorBuildingsAndLandmarks.HeroLandmarksRootName,
                KalyanCorridorBuildingsAndLandmarks.EditorMapPlaneName,
                "GroundPlane"
            };

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject r = roots[i];
                if (r == null) continue;
                for (int n = 0; n < visualNames.Length; n++)
                {
                    if (string.Equals(r.name, visualNames[n], StringComparison.OrdinalIgnoreCase))
                    {
                        DestroyImmediate(r);
                        break;
                    }
                }
            }
        }

        private static void ClearSceneCorridorObjects(Scene scene)
        {
            string[] namesToClear =
            {
                TrackRootName,
                SplineObjectName,
                "KalyanEnvironment",
                KalyanVisualDetailsTool.VisualDetailsRootName,
                KalyanCorridorBuildingsAndLandmarks.CombinedRootName,
                KalyanCorridorBuildingsAndLandmarks.SubRoadsRootName,
                KalyanCorridorBuildingsAndLandmarks.HeroLandmarksRootName,
                KalyanCorridorBuildingsAndLandmarks.EditorMapPlaneName,
                "GroundPlane",
                "KalyanRaceTrack",
                "KalyanLandmarks",
                "RoadColliders",
                "RoadSurface",
                "RoadSurfaceMesh",
                "TrackBarriers",
                "TrackWalls",
                "Checkpoints",
                "FlyoverPiers",
                "StartFinishArch",
                "CombinedTrackVisuals",
                "CityGround",
                "GreyboxTrack",
                "GreyboxGround",
                "TrackPlaceholder"
            };

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject r = roots[i];
                if (r == null) continue;
                for (int n = 0; n < namesToClear.Length; n++)
                {
                    if (string.Equals(r.name, namesToClear[n], StringComparison.OrdinalIgnoreCase))
                    {
                        DestroyImmediate(r);
                        break;
                    }
                }
            }

            // Ensure no leftover SplineContainers remain anywhere in the active scene.
            SplineContainer[] remainingSplines = FindObjectsByType<SplineContainer>(FindObjectsSortMode.None);
            for (int i = 0; i < remainingSplines.Length; i++)
            {
                if (remainingSplines[i] != null && remainingSplines[i].gameObject != null)
                {
                    DestroyImmediate(remainingSplines[i].gameObject);
                }
            }
        }

        private static SplineContainer FindExistingSplineContainer()
        {
            GameObject obj = GameObject.Find(SplineObjectName);
            if (obj != null)
            {
                SplineContainer sc = obj.GetComponent<SplineContainer>();
                if (sc != null) return sc;
            }

            return FindFirstObjectByType<SplineContainer>();
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
