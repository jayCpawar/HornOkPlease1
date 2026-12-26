using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Simulation;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Editor tool that generates the Kalyan West closed circuit from TrackRouteConfigSO,
    /// extrudes variable-width procedural road geometry + curbs + flyover parapets,
    /// builds continuous BoxCollider TrackWalls, places Static collider-free blockouts,
    /// creates 16 checkpoints, and bakes a zero-GC 1.0m BakedSplineAsset.
    /// </summary>
    public sealed class KalyanLoopTrackGeneratorWindow : EditorWindow
    {
        public const string RouteConfigAssetPath = "Assets/_Project/Configs/KalyanLoop_RouteConfig.asset";
        public const string BakedSplineAssetPath = "Assets/_Project/Configs/KalyanLoop_BakedSpline.asset";
        public const string BlockoutMaterialsFolder = "Assets/_Project/Art/Materials/TrackBlockout";
        public const string ModelsFolder = "Assets/_Project/Art/Models";

        private const string RoadSurfaceMeshPath = ModelsFolder + "/KalyanLoop_RoadSurfaceMesh.asset";
        private const string CurbMeshPath = ModelsFolder + "/KalyanLoop_CurbMesh.asset";
        private const string FlyoverMeshPath = ModelsFolder + "/KalyanLoop_FlyoverStructureMesh.asset";

        private const string TrackRootName = "KalyanLoopTrack";
        private const string SplineObjectName = "KalyanTrackSpline";
        private const string EnvironmentRootName = "KalyanEnvironment";

        private const float RoadMeshStepMeters = 1.5f;
        private const float TrackWallSegmentLengthMeters = 4.0f;
        private const float TrackWallHeightMeters = 3.0f;
        private const float TrackWallThicknessMeters = 0.8f;
        private const float FlyoverElevationThreshold = 1.0f;
        private const float PierElevationThreshold = 1.5f;
        private const float PierSpacingMeters = 25.0f;
        private const int CheckpointCount = 16;

        [SerializeField] private TrackRouteConfigSO _routeConfig;
        [SerializeField] private BakedSplineAsset _bakedSplineAsset;
        private string _lastStatusMessage = "Ready.";

        internal struct BlockoutMaterials
        {
            public Material RoadAsphalt;
            public Material CurbBarrier;
            public Material FlyoverConcrete;
            public Material BuildingWarm;
            public Material BuildingCool;
            public Material LandmarkAccent;
        }

        [MenuItem("Tools/Kalyan Rush/Generate Kalyan Loop Track")]
        public static void OpenWindow()
        {
            KalyanLoopTrackGeneratorWindow window = GetWindow<KalyanLoopTrackGeneratorWindow>("Kalyan Loop Generator");
            window.minSize = new Vector2(400f, 320f);
            window.EnsureAssetsLoaded();
            window.Show();
        }

        /// <summary>
        /// Programmatic / batch entrypoint that generates the full track from KalyanLoop_RouteConfig.asset.
        /// </summary>
        public static string ExecuteGenerateInActiveScene()
        {
            TrackRouteConfigSO config = LoadOrCreateRouteConfigAsset();
            BakedSplineAsset baked = GenerateOrRebuildTrack(config, buildSplineFromConfig: true);
            return baked != null
                ? $"Generated Kalyan Loop Track: {baked.SampleCount} samples, TotalLength={baked.TotalLength:F2}m."
                : "Generation failed.";
        }

        /// <summary>
        /// Programmatic / batch entrypoint that re-bakes from the existing edited SplineContainer in scene.
        /// </summary>
        public static string ExecuteRebakeFromEditedSplineInActiveScene()
        {
            TrackRouteConfigSO config = LoadOrCreateRouteConfigAsset();
            BakedSplineAsset baked = GenerateOrRebuildTrack(config, buildSplineFromConfig: false);
            return baked != null
                ? $"Re-baked Kalyan Loop Track from edited spline: {baked.SampleCount} samples, TotalLength={baked.TotalLength:F2}m."
                : "Re-bake failed.";
        }

        private void OnEnable()
        {
            EnsureAssetsLoaded();
        }

        private void EnsureAssetsLoaded()
        {
            if (_routeConfig == null)
            {
                _routeConfig = LoadOrCreateRouteConfigAsset();
            }

            if (_bakedSplineAsset == null)
            {
                _bakedSplineAsset = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(BakedSplineAssetPath);
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Kalyan West Closed Circuit Generator", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Generates GPS-referenced AutoSmooth SplineContainer, variable-width TrackRoad MeshCollider, " +
                "continuous TrackWall BoxColliders, Static collider-free KalyanEnvironment blockouts, " +
                "16 Checkpoints, and 1.0m zero-GC BakedSplineAsset.",
                MessageType.Info);

            EditorGUILayout.Space(6f);
            _routeConfig = (TrackRouteConfigSO)EditorGUILayout.ObjectField(
                "Route Config Asset", _routeConfig, typeof(TrackRouteConfigSO), false);
            _bakedSplineAsset = (BakedSplineAsset)EditorGUILayout.ObjectField(
                "Baked Spline Output", _bakedSplineAsset, typeof(BakedSplineAsset), false);

            if (_routeConfig != null)
            {
                int wpCount = _routeConfig.Waypoints != null ? _routeConfig.Waypoints.Count : 0;
                EditorGUILayout.LabelField(
                    $"Waypoints: {wpCount} | Origin: ({_routeConfig.OriginLatitude:F4}, {_routeConfig.OriginLongitude:F4}) | Scale: {_routeConfig.TrackScale:F2}",
                    EditorStyles.miniLabel);
            }

            if (_bakedSplineAsset != null && _bakedSplineAsset.SampleCount > 0)
            {
                EditorGUILayout.LabelField(
                    $"Baked Samples (1.0m): {_bakedSplineAsset.SampleCount} | Loop Length: {_bakedSplineAsset.TotalLength:F2} m",
                    EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(10f);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate Track From Route Config", GUILayout.Height(36f)))
                {
                    if (_routeConfig == null)
                    {
                        _routeConfig = LoadOrCreateRouteConfigAsset();
                    }

                    BakedSplineAsset result = GenerateOrRebuildTrack(_routeConfig, buildSplineFromConfig: true);
                    if (result != null)
                    {
                        _bakedSplineAsset = result;
                        _lastStatusMessage = $"Generated track ({result.TotalLength:F1} m, {result.SampleCount} samples).";
                    }
                }
            }

            EditorGUILayout.Space(4f);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Re-Bake From Edited Spline", GUILayout.Height(30f)))
                {
                    if (_routeConfig == null)
                    {
                        _routeConfig = LoadOrCreateRouteConfigAsset();
                    }

                    BakedSplineAsset result = GenerateOrRebuildTrack(_routeConfig, buildSplineFromConfig: false);
                    if (result != null)
                    {
                        _bakedSplineAsset = result;
                        _lastStatusMessage = $"Re-baked edited spline ({result.TotalLength:F1} m, {result.SampleCount} samples).";
                    }
                }

                if (GUILayout.Button("Reset 9 Waypoints", GUILayout.Width(135f), GUILayout.Height(30f)))
                {
                    if (_routeConfig == null)
                    {
                        _routeConfig = LoadOrCreateRouteConfigAsset();
                    }

                    Undo.RecordObject(_routeConfig, "Reset Kalyan Loop Waypoints");
                    _routeConfig.ResetToDefaultKalyanLoop();
                    EditorUtility.SetDirty(_routeConfig);
                    AssetDatabase.SaveAssets();
                    _lastStatusMessage = "Route config reset to default 9 Kalyan West waypoints.";
                }
            }

            EditorGUILayout.Space(8f);
            EditorGUILayout.LabelField("Status: " + _lastStatusMessage, EditorStyles.wordWrappedMiniLabel);
        }

        public static TrackRouteConfigSO LoadOrCreateRouteConfigAsset()
        {
            EnsureFolderExists("Assets/_Project/Configs");
            TrackRouteConfigSO existing = AssetDatabase.LoadAssetAtPath<TrackRouteConfigSO>(RouteConfigAssetPath);
            if (existing != null)
            {
                if (existing.Waypoints == null || existing.Waypoints.Count == 0)
                {
                    existing.ResetToDefaultKalyanLoop();
                    EditorUtility.SetDirty(existing);
                    AssetDatabase.SaveAssets();
                }

                return existing;
            }

            TrackRouteConfigSO created = CreateInstance<TrackRouteConfigSO>();
            created.ResetToDefaultKalyanLoop();
            AssetDatabase.CreateAsset(created, RouteConfigAssetPath);
            AssetDatabase.SaveAssets();
            return created;
        }

        private static BakedSplineAsset GenerateOrRebuildTrack(TrackRouteConfigSO config, bool buildSplineFromConfig)
        {
            if (config == null || config.Waypoints == null || config.Waypoints.Count < 3)
            {
                Debug.LogError("[KalyanLoopTrackGenerator] RouteConfigSO must contain at least 3 waypoints.");
                return null;
            }

            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
            {
                Debug.LogError("[KalyanLoopTrackGenerator] No active valid scene loaded.");
                return null;
            }

            BlockoutMaterials materials = EnsureBlockoutMaterials();

            // Preserve any manually edited spline knots if re-baking from Scene View.
            SplineContainer existingEditedContainer = null;
            if (!buildSplineFromConfig)
            {
                existingEditedContainer = FindExistingSplineContainer();
                if (existingEditedContainer == null || existingEditedContainer.Spline == null || existingEditedContainer.Spline.Count < 3)
                {
                    Debug.LogWarning("[KalyanLoopTrackGenerator] Existing SplineContainer not found; falling back to RouteConfig GPS generation.");
                    buildSplineFromConfig = true;
                }
            }

            List<BezierKnot> preservedKnots = null;
            List<TangentMode> preservedModes = null;
            bool preservedClosed = true;
            if (!buildSplineFromConfig && existingEditedContainer != null)
            {
                Spline src = existingEditedContainer.Spline;
                int count = src.Count;
                preservedKnots = new List<BezierKnot>(count);
                preservedModes = new List<TangentMode>(count);
                Vector3 splineOriginOffset = existingEditedContainer.transform.position;
                Quaternion splineRot = existingEditedContainer.transform.rotation;
                for (int i = 0; i < count; i++)
                {
                    BezierKnot k = src[i];
                    k.Position = splineOriginOffset + splineRot * (Vector3)k.Position;
                    k.TangentIn = splineRot * (Vector3)k.TangentIn;
                    k.TangentOut = splineRot * (Vector3)k.TangentOut;
                    preservedKnots.Add(k);
                    preservedModes.Add(src.GetTangentMode(i));
                }

                preservedClosed = src.Closed;
            }

            RemoveObsoleteTrackObjects(activeScene);

            GameObject trackRoot = new GameObject(TrackRootName);
            GameObject envRoot = new GameObject(EnvironmentRootName);

            GameObject splineObj = new GameObject(SplineObjectName);
            splineObj.transform.SetParent(trackRoot.transform, false);
            SplineContainer splineContainer = splineObj.AddComponent<SplineContainer>();
            Spline spline = splineContainer.Spline;
            spline.Clear();

            if (buildSplineFromConfig)
            {
                BuildAutoSmoothClosedSplineFromConfig(config, spline);
            }
            else
            {
                for (int i = 0; i < preservedKnots.Count; i++)
                {
                    spline.Add(preservedKnots[i], preservedModes[i]);
                }

                spline.Closed = preservedClosed;
            }

            BakedSplineAsset bakedAsset = LoadOrCreateBakedSplineAsset();
            BakeSplineData(
                spline,
                config,
                bakedAsset,
                out float[] buildingDensities,
                out float[] waypointDistances,
                out float maxSlopeDeg,
                out float minY,
                out float maxY);

            BuildRoadMeshes(trackRoot.transform, bakedAsset, materials);
            BuildTrackWalls(trackRoot.transform, bakedAsset);
            BuildCheckpoints(trackRoot.transform, bakedAsset);
            BuildKalyanEnvironment(envRoot.transform, bakedAsset, config, buildingDensities, waypointDistances, materials);
            PositionPlayerScootyAndCamera(bakedAsset);

            EditorUtility.SetDirty(bakedAsset);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(activeScene);
            if (!string.IsNullOrEmpty(activeScene.path))
            {
                EditorSceneManager.SaveScene(activeScene);
            }

            Debug.Log(
                $"[KalyanLoopTrackGenerator] Track ready | Length={bakedAsset.TotalLength:F2}m | " +
                $"Samples={bakedAsset.SampleCount} | Elev=[{minY:F2}m..{maxY:F2}m] | MaxSlope={maxSlopeDeg:F2} deg.");

            return bakedAsset;
        }

        private static void BuildAutoSmoothClosedSplineFromConfig(TrackRouteConfigSO config, Spline spline)
        {
            double originLat = config.OriginLatitude;
            double originLon = config.OriginLongitude;
            double cosOriginLat = Math.Cos(originLat * Mathf.Deg2Rad);
            float scale = Mathf.Max(0.1f, config.TrackScale);

            List<TrackWaypointData> waypoints = config.Waypoints;
            for (int i = 0; i < waypoints.Count; i++)
            {
                TrackWaypointData wp = waypoints[i];
                double dLat = wp.Latitude - originLat;
                double dLon = wp.Longitude - originLon;

                float z = (float)(dLat * 111132.0 * scale);
                float x = (float)(dLon * 111320.0 * cosOriginLat * scale);
                float y = wp.ElevationMeters;

                spline.Add(new BezierKnot(new float3(x, y, z)), TangentMode.AutoSmooth);
            }

            spline.Closed = true;
            spline.SetTangentMode(TangentMode.AutoSmooth);
        }

        private static void BakeSplineData(
            Spline spline,
            TrackRouteConfigSO config,
            BakedSplineAsset targetAsset,
            out float[] buildingDensities,
            out float[] waypointDistances,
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
            buildingDensities = new float[sampleCount];

            List<TrackWaypointData> waypoints = config.Waypoints;
            int wpCount = waypoints.Count;
            bool matchByKnot = spline.Count == wpCount;

            waypointDistances = new float[wpCount];
            for (int w = 0; w < wpCount; w++)
            {
                if (matchByKnot)
                {
                    waypointDistances[w] = spline.ConvertIndexUnit((float)w, PathIndexUnit.Knot, PathIndexUnit.Distance);
                }
                else
                {
                    waypointDistances[w] = (w / (float)wpCount) * totalLength;
                }
            }

            maxSlopeDeg = 0f;
            minY = float.MaxValue;
            maxY = float.MinValue;

            for (int i = 0; i < sampleCount; i++)
            {
                float dist = i * BakedSplineAsset.SampleIntervalMeters;
                float normT = spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                spline.Evaluate(normT, out float3 p3, out float3 t3, out float3 _);

                Vector3 pos = new Vector3(p3.x, p3.y, p3.z);
                Vector3 tangent = new Vector3(t3.x, t3.y, t3.z);
                if (tangent.sqrMagnitude > 0.00001f)
                {
                    tangent.Normalize();
                }
                else
                {
                    tangent = Vector3.forward;
                }

                // Clamp negligible spline overshoot on flat ground segments just below Y=0 so roadbed doesn't dip underground.
                float knotParam = matchByKnot
                    ? spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Knot)
                    : normT * wpCount;

                float wrappedParam = Mathf.Repeat(knotParam, wpCount);
                int k0 = Mathf.FloorToInt(wrappedParam) % wpCount;
                int k1 = (k0 + 1) % wpCount;
                float localT = wrappedParam - Mathf.Floor(wrappedParam);

                TrackWaypointData wp0 = waypoints[k0];
                TrackWaypointData wp1 = waypoints[k1];

                if (wp0.ElevationMeters <= 0.01f && wp1.ElevationMeters <= 0.01f && pos.y < 0f)
                {
                    pos.y = 0f;
                }

                Vector3 right = Vector3.Cross(Vector3.up, tangent);
                if (right.sqrMagnitude > 0.00001f)
                {
                    right.Normalize();
                }
                else
                {
                    right = Vector3.right;
                }

                float smoothT = Mathf.SmoothStep(0f, 1f, localT);
                float width = Mathf.Lerp(wp0.RoadWidthMeters, wp1.RoadWidthMeters, smoothT);
                float density = Mathf.Lerp(wp0.BuildingDensity, wp1.BuildingDensity, localT);
                byte sector = localT < 0.5f ? wp0.SectorIndex : wp1.SectorIndex;

                positions[i] = pos;
                tangents[i] = tangent;
                rights[i] = right;
                widths[i] = width;
                sectorIds[i] = sector;
                buildingDensities[i] = density;

                float slopeDeg = Mathf.Asin(Mathf.Clamp(Mathf.Abs(tangent.y), 0f, 1f)) * Mathf.Rad2Deg;
                if (slopeDeg > maxSlopeDeg) maxSlopeDeg = slopeDeg;
                if (pos.y < minY) minY = pos.y;
                if (pos.y > maxY) maxY = pos.y;
            }

            // Recompute vertical tangent components cleanly after ground clamping so tangents track surface slope accurately.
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

        internal static void BuildRoadMeshes(
            Transform trackRoot,
            BakedSplineAsset baked,
            BlockoutMaterials mats,
            float sliceStepMeters = RoadMeshStepMeters,
            string meshPrefix = "KalyanLoop")
        {
            EnsureFolderExists(ModelsFolder);

            float totalLength = baked.TotalLength;
            int sliceCount = Mathf.Max(24, Mathf.CeilToInt(totalLength / sliceStepMeters));

            Vector3[] centers = new Vector3[sliceCount];
            Vector3[] rights = new Vector3[sliceCount];
            float[] widths = new float[sliceCount];
            float[] dists = new float[sliceCount];

            for (int i = 0; i < sliceCount; i++)
            {
                float d = (i / (float)sliceCount) * totalLength;
                dists[i] = d;
                baked.EvaluateAtDistance(d, out centers[i], out _, out rights[i], out widths[i]);
            }

            // 1. Road Surface Mesh (Single static MeshCollider on TrackRoad layer)
            Mesh roadMesh = BuildRoadRibbonMesh(centers, rights, widths, dists, sliceCount, totalLength);
            roadMesh = SaveOrReplaceAsset(roadMesh, $"{ModelsFolder}/{meshPrefix}_RoadSurfaceMesh.asset");

            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            if (trackRoadLayer < 0) trackRoadLayer = 0;

            GameObject roadObj = new GameObject("RoadSurface");
            roadObj.transform.SetParent(trackRoot, false);
            roadObj.layer = trackRoadLayer;
            roadObj.isStatic = true;
            MeshFilter roadMf = roadObj.AddComponent<MeshFilter>();
            roadMf.sharedMesh = roadMesh;
            MeshRenderer roadMr = roadObj.AddComponent<MeshRenderer>();
            roadMr.sharedMaterial = mats.RoadAsphalt;
            roadMr.shadowCastingMode = ShadowCastingMode.Off;
            MeshCollider roadCol = roadObj.AddComponent<MeshCollider>();
            roadCol.sharedMesh = roadMesh;

            // 2. Raised Curb Strips Mesh (Static visual only, no collider)
            Mesh curbMesh = BuildCurbStripsMesh(centers, rights, widths, dists, sliceCount, totalLength);
            curbMesh = SaveOrReplaceAsset(curbMesh, $"{ModelsFolder}/{meshPrefix}_CurbMesh.asset");

            GameObject curbObj = new GameObject("RoadCurbs");
            curbObj.transform.SetParent(trackRoot, false);
            curbObj.isStatic = true;
            MeshFilter curbMf = curbObj.AddComponent<MeshFilter>();
            curbMf.sharedMesh = curbMesh;
            MeshRenderer curbMr = curbObj.AddComponent<MeshRenderer>();
            curbMr.sharedMaterial = mats.CurbBarrier;
            curbMr.shadowCastingMode = ShadowCastingMode.Off;

            // 3. Flyover Parapets & Underside Deck Soffit (where Elevation > 1.0m, Static visual only, no collider)
            Mesh flyoverMesh = BuildFlyoverStructureMesh(centers, rights, widths, dists, sliceCount);
            flyoverMesh = SaveOrReplaceAsset(flyoverMesh, $"{ModelsFolder}/{meshPrefix}_FlyoverStructureMesh.asset");

            GameObject flyoverObj = new GameObject("FlyoverStructure");
            flyoverObj.transform.SetParent(trackRoot, false);
            flyoverObj.isStatic = true;
            MeshFilter flyMf = flyoverObj.AddComponent<MeshFilter>();
            flyMf.sharedMesh = flyoverMesh;
            MeshRenderer flyMr = flyoverObj.AddComponent<MeshRenderer>();
            flyMr.sharedMaterial = mats.FlyoverConcrete;
        }

        private static Mesh BuildRoadRibbonMesh(
            Vector3[] centers,
            Vector3[] rights,
            float[] widths,
            float[] dists,
            int sliceCount,
            float totalLength)
        {
            Mesh mesh = new Mesh { name = "KalyanLoop_RoadSurfaceMesh" };
            int ringVertSlices = sliceCount + 1;
            Vector3[] verts = new Vector3[ringVertSlices * 2];
            Vector2[] uvs = new Vector2[ringVertSlices * 2];
            int[] tris = new int[sliceCount * 6];

            // Extend the road ribbon 0.25m under each curb and align total UV repeats to an integer cycle so start/finish has zero UV wrap seam.
            const float curbUnderlap = 0.25f;
            float vScale = totalLength > 1f ? Mathf.Max(1f, Mathf.Round(totalLength * 0.1f)) / totalLength : 0.1f;

            for (int i = 0; i < ringVertSlices; i++)
            {
                int src = i < sliceCount ? i : 0;
                float d = i < sliceCount ? dists[i] : totalLength;
                float halfW = widths[src] * 0.5f + curbUnderlap;
                Vector3 c = centers[src];
                Vector3 r = rights[src];

                verts[i * 2] = c - r * halfW;
                verts[i * 2 + 1] = c + r * halfW;

                float v = d * vScale;
                uvs[i * 2] = new Vector2(0f, v);
                uvs[i * 2 + 1] = new Vector2(1f, v);
            }

            for (int i = 0; i < sliceCount; i++)
            {
                int v0L = i * 2;
                int v0R = i * 2 + 1;
                int v1L = (i + 1) * 2;
                int v1R = (i + 1) * 2 + 1;

                int t = i * 6;
                tris[t] = v0L;
                tris[t + 1] = v1L;
                tris[t + 2] = v1R;
                tris[t + 3] = v0L;
                tris[t + 4] = v1R;
                tris[t + 5] = v0R;
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildCurbStripsMesh(
            Vector3[] centers,
            Vector3[] rights,
            float[] widths,
            float[] dists,
            int sliceCount,
            float totalLength)
        {
            const float curbWidth = 0.5f;
            const float curbTopY = 0.28f;
            const float curbBottomY = -0.30f;

            int ringVertSlices = sliceCount + 1;
            float vScale = totalLength > 1f ? Mathf.Max(1f, Mathf.Round(totalLength * 0.2f)) / totalLength : 0.2f;

            List<Vector3> verts = new List<Vector3>(ringVertSlices * 8);
            List<Vector2> uvs = new List<Vector2>(ringVertSlices * 8);
            List<int> tris = new List<int>(sliceCount * 36);

            for (int side = -1; side <= 1; side += 2)
            {
                int baseOffset = verts.Count;
                for (int i = 0; i < ringVertSlices; i++)
                {
                    int src = i < sliceCount ? i : 0;
                    float d = i < sliceCount ? dists[i] : totalLength;
                    float halfW = widths[src] * 0.5f;
                    Vector3 r = rights[src];
                    Vector3 innerEdge = centers[src] + r * (side * halfW);
                    Vector3 outerEdge = centers[src] + r * (side * (halfW + curbWidth));
                    float v = d * vScale;

                    verts.Add(innerEdge + Vector3.up * curbBottomY);
                    verts.Add(innerEdge + Vector3.up * curbTopY);
                    verts.Add(outerEdge + Vector3.up * curbTopY);
                    verts.Add(outerEdge + Vector3.up * curbBottomY);

                    uvs.Add(new Vector2(0f, v));
                    uvs.Add(new Vector2(0.35f, v));
                    uvs.Add(new Vector2(0.70f, v));
                    uvs.Add(new Vector2(1f, v));
                }

                for (int i = 0; i < sliceCount; i++)
                {
                    int a = baseOffset + i * 4;
                    int b = baseOffset + (i + 1) * 4;

                    if (side < 0)
                    {
                        AddQuad(tris, a + 1, b + 1, b + 0, a + 0); // inner (+right)
                        AddQuad(tris, a + 2, b + 2, b + 1, a + 1); // top (+up)
                        AddQuad(tris, a + 3, b + 3, b + 2, a + 2); // outer (-right)
                    }
                    else
                    {
                        AddQuad(tris, a + 0, b + 0, b + 1, a + 1); // inner (-right)
                        AddQuad(tris, a + 1, b + 1, b + 2, a + 2); // top (+up)
                        AddQuad(tris, a + 2, b + 2, b + 3, a + 3); // outer (+right)
                    }
                }
            }

            Mesh mesh = new Mesh { name = "KalyanLoop_CurbMesh" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildFlyoverStructureMesh(
            Vector3[] centers,
            Vector3[] rights,
            float[] widths,
            float[] dists,
            int sliceCount)
        {
            const float parapetInnerOffset = 0.25f;
            const float parapetWidth = 0.40f;
            const float parapetHeight = 1.05f;
            const float deckThickness = 0.65f;

            List<Vector3> verts = new List<Vector3>(sliceCount * 16);
            List<Vector2> uvs = new List<Vector2>(sliceCount * 16);
            List<int> tris = new List<int>(sliceCount * 48);

            // Walk continuous elevated spans where center.y > FlyoverElevationThreshold.
            bool[] elevated = new bool[sliceCount];
            for (int i = 0; i < sliceCount; i++)
            {
                elevated[i] = centers[i].y > FlyoverElevationThreshold;
            }

            for (int i = 0; i < sliceCount; i++)
            {
                int next = (i + 1) % sliceCount;
                if (!elevated[i] && !elevated[next]) continue;

                float halfW0 = widths[i] * 0.5f;
                float halfW1 = widths[next] * 0.5f;

                Vector3 c0 = centers[i];
                Vector3 c1 = centers[next];
                Vector3 r0 = rights[i];
                Vector3 r1 = rights[next];

                float v0 = dists[i] * 0.1f;
                float v1 = dists[next] * 0.1f;

                // Parapet side walls on Left (-1) and Right (+1)
                for (int side = -1; side <= 1; side += 2)
                {
                    float inOff0 = side * (halfW0 + parapetInnerOffset);
                    float outOff0 = side * (halfW0 + parapetInnerOffset + parapetWidth);
                    float inOff1 = side * (halfW1 + parapetInnerOffset);
                    float outOff1 = side * (halfW1 + parapetInnerOffset + parapetWidth);

                    Vector3 p0InBot = c0 + r0 * inOff0 - Vector3.up * deckThickness;
                    Vector3 p0InTop = c0 + r0 * inOff0 + Vector3.up * parapetHeight;
                    Vector3 p0OutTop = c0 + r0 * outOff0 + Vector3.up * parapetHeight;
                    Vector3 p0OutBot = c0 + r0 * outOff0 - Vector3.up * deckThickness;

                    Vector3 p1InBot = c1 + r1 * inOff1 - Vector3.up * deckThickness;
                    Vector3 p1InTop = c1 + r1 * inOff1 + Vector3.up * parapetHeight;
                    Vector3 p1OutTop = c1 + r1 * outOff1 + Vector3.up * parapetHeight;
                    Vector3 p1OutBot = c1 + r1 * outOff1 - Vector3.up * deckThickness;

                    int vStart = verts.Count;
                    verts.Add(p0InBot);  verts.Add(p0InTop);  verts.Add(p0OutTop);  verts.Add(p0OutBot);
                    verts.Add(p1InBot);  verts.Add(p1InTop);  verts.Add(p1OutTop);  verts.Add(p1OutBot);

                    uvs.Add(new Vector2(0f, v0));   uvs.Add(new Vector2(0.5f, v0)); uvs.Add(new Vector2(0.8f, v0)); uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(0f, v1));   uvs.Add(new Vector2(0.5f, v1)); uvs.Add(new Vector2(0.8f, v1)); uvs.Add(new Vector2(1f, v1));

                    if (side < 0)
                    {
                        AddQuad(tris, vStart + 1, vStart + 5, vStart + 4, vStart + 0); // inner (+right)
                        AddQuad(tris, vStart + 2, vStart + 6, vStart + 5, vStart + 1); // top (+up)
                        AddQuad(tris, vStart + 3, vStart + 7, vStart + 6, vStart + 2); // outer (-right)
                    }
                    else
                    {
                        AddQuad(tris, vStart + 0, vStart + 4, vStart + 5, vStart + 1); // inner (-right)
                        AddQuad(tris, vStart + 1, vStart + 5, vStart + 6, vStart + 2); // top (+up)
                        AddQuad(tris, vStart + 2, vStart + 6, vStart + 7, vStart + 3); // outer (+right)
                    }
                }

                // Flyover deck soffit (underside slab beneath roadbed)
                float deckHalf0 = halfW0 + parapetInnerOffset + parapetWidth;
                float deckHalf1 = halfW1 + parapetInnerOffset + parapetWidth;

                int sStart = verts.Count;
                verts.Add(c0 - r0 * deckHalf0 - Vector3.up * deckThickness);
                verts.Add(c0 + r0 * deckHalf0 - Vector3.up * deckThickness);
                verts.Add(c1 - r1 * deckHalf1 - Vector3.up * deckThickness);
                verts.Add(c1 + r1 * deckHalf1 - Vector3.up * deckThickness);

                uvs.Add(new Vector2(0f, v0));
                uvs.Add(new Vector2(1f, v0));
                uvs.Add(new Vector2(0f, v1));
                uvs.Add(new Vector2(1f, v1));

                // Facing downward (-Y)
                AddQuad(tris, sStart + 0, sStart + 1, sStart + 3, sStart + 2);
            }

            Mesh mesh = new Mesh { name = "KalyanLoop_FlyoverStructureMesh" };
            if (verts.Count > 0)
            {
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
            tris.Add(a);
            tris.Add(c);
            tris.Add(d);
        }

        internal static void BuildTrackWalls(Transform trackRoot, BakedSplineAsset baked)
        {
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            GameObject wallsRoot = new GameObject("TrackWalls");
            wallsRoot.transform.SetParent(trackRoot, false);
            wallsRoot.isStatic = true;

            float totalLength = baked.TotalLength;
            int segCount = Mathf.Max(16, Mathf.CeilToInt(totalLength / TrackWallSegmentLengthMeters));

            for (int i = 0; i < segCount; i++)
            {
                float d0 = (i / (float)segCount) * totalLength;
                float d1 = (((i + 1) % segCount) / (float)segCount) * totalLength;

                baked.EvaluateAtDistance(d0, out Vector3 p0, out _, out Vector3 r0, out float w0);
                baked.EvaluateAtDistance(d1, out Vector3 p1, out _, out Vector3 r1, out float w1);

                CreateWallSegment(wallsRoot.transform, $"WallL_{i:000}", p0, r0, w0, p1, r1, w1, -1f, trackWallLayer);
                CreateWallSegment(wallsRoot.transform, $"WallR_{i:000}", p0, r0, w0, p1, r1, w1, +1f, trackWallLayer);
            }
        }

        private static void CreateWallSegment(
            Transform parent,
            string name,
            Vector3 p0,
            Vector3 r0,
            float w0,
            Vector3 p1,
            Vector3 r1,
            float w1,
            float sideSign,
            int layer)
        {
            float halfThick = TrackWallThicknessMeters * 0.5f;
            Vector3 e0 = p0 + r0 * (sideSign * (w0 * 0.5f + halfThick));
            Vector3 e1 = p1 + r1 * (sideSign * (w1 * 0.5f + halfThick));

            Vector3 chord = e1 - e0;
            float len = chord.magnitude;
            if (len < 0.05f) return;

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.layer = layer;
            go.isStatic = true;

            Vector3 mid = (e0 + e1) * 0.5f + Vector3.up * (TrackWallHeightMeters * 0.5f - 0.35f);
            go.transform.SetPositionAndRotation(mid, Quaternion.LookRotation(chord / len, Vector3.up));

            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(TrackWallThicknessMeters, TrackWallHeightMeters, len + 0.5f);
            box.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
        }

        internal static void BuildCheckpoints(
            Transform trackRoot,
            BakedSplineAsset baked,
            int checkpointCount = CheckpointCount)
        {
            int checkpointLayer = LayerMask.NameToLayer("Checkpoint");
            if (checkpointLayer < 0) checkpointLayer = 0;

            GameObject cpRoot = new GameObject("Checkpoints");
            cpRoot.transform.SetParent(trackRoot, false);

            float totalLength = baked.TotalLength;
            for (int i = 0; i < checkpointCount; i++)
            {
                float dist = (i / (float)checkpointCount) * totalLength;
                baked.EvaluateAtDistance(dist, out Vector3 pos, out Vector3 tangent, out _, out float width);

                GameObject cp = new GameObject($"Checkpoint_{i:00}");
                cp.transform.SetParent(cpRoot.transform, false);
                cp.layer = checkpointLayer;

                Vector3 flatFwd = new Vector3(tangent.x, 0f, tangent.z);
                Quaternion rot = flatFwd.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                    : Quaternion.identity;

                cp.transform.SetPositionAndRotation(pos + Vector3.up * 2.5f, rot);

                BoxCollider trigger = cp.AddComponent<BoxCollider>();
                trigger.isTrigger = true;
                trigger.size = new Vector3(width, 5.0f, 2.0f);
            }
        }

        private static void BuildKalyanEnvironment(
            Transform envRoot,
            BakedSplineAsset baked,
            TrackRouteConfigSO config,
            float[] buildingDensities,
            float[] waypointDistances,
            BlockoutMaterials mats)
        {
            envRoot.gameObject.isStatic = true;

            // Compute loop XZ centroid so landmarks can orient inward/outward relative to the circuit automatically.
            Vector3 loopCentroid = ComputeLoopCentroid(baked);

            Transform landmarksRoot = new GameObject("Landmarks").transform;
            landmarksRoot.SetParent(envRoot, false);
            landmarksRoot.gameObject.isStatic = true;

            BuildDurgadiCircleLandmark(landmarksRoot, baked, waypointDistances, loopCentroid, mats);
            BuildShivajiChowkLandmark(landmarksRoot, baked, config, waypointDistances, loopCentroid, mats);
            BuildApmcMarketLandmark(landmarksRoot, baked, config, waypointDistances, loopCentroid, mats);
            BuildFlyoverPiersAndAccents(landmarksRoot, baked, mats);

            Transform cityRoot = new GameObject("RoadsideCity").transform;
            cityRoot.SetParent(envRoot, false);
            cityRoot.gameObject.isStatic = true;

            BuildRoadsideBuildings(cityRoot, baked, buildingDensities, mats);
        }

        private static void BuildDurgadiCircleLandmark(
            Transform parent,
            BakedSplineAsset baked,
            float[] waypointDistances,
            Vector3 loopCentroid,
            BlockoutMaterials mats)
        {
            Transform root = new GameObject("Durgadi_Circle").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float d0 = waypointDistances.Length > 0 ? waypointDistances[0] : 0f;
            baked.EvaluateAtDistance(d0, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);

            Quaternion roadRot = Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.z).normalized, Vector3.up);
            float pillarOffset = width * 0.5f + 1.4f;
            float gantryHeight = 6.2f;

            // Start/Finish Gantry Arch spanning the road
            CreateStaticBlock("StartGantry_PillarL", PrimitiveType.Cube, root,
                pos - right * pillarOffset + Vector3.up * (gantryHeight * 0.5f), roadRot,
                new Vector3(1.4f, gantryHeight + 0.6f, 1.8f), mats.FlyoverConcrete);

            CreateStaticBlock("StartGantry_PillarR", PrimitiveType.Cube, root,
                pos + right * pillarOffset + Vector3.up * (gantryHeight * 0.5f), roadRot,
                new Vector3(1.4f, gantryHeight + 0.6f, 1.8f), mats.FlyoverConcrete);

            CreateStaticBlock("StartGantry_CrossBeam", PrimitiveType.Cube, root,
                pos + Vector3.up * (gantryHeight + 0.4f), roadRot,
                new Vector3(width + 4.2f, 1.3f, 1.9f), mats.FlyoverConcrete);

            CreateStaticBlock("StartGantry_BannerAccent", PrimitiveType.Cube, root,
                pos + Vector3.up * (gantryHeight + 0.4f), roadRot,
                new Vector3(width + 0.6f, 0.72f, 2.05f), mats.LandmarkAccent);

            // Stylized Durgadi Fort wall block silhouette on the outer side of the loop
            float outerSign = GetOuterSideSign(pos, right, loopCentroid);
            Vector3 outerRight = right * outerSign;
            Vector3 fortCenter = pos + outerRight * (width * 0.5f + 16f);

            if (IsClearOfTrack(fortCenter, 12f, baked))
            {
                CreateStaticBlock("DurgadiFort_CurtainWall", PrimitiveType.Cube, root,
                    fortCenter + Vector3.up * 3.8f, roadRot,
                    new Vector3(7.5f, 8.2f, 34f), mats.BuildingWarm);

                CreateStaticBlock("DurgadiFort_BastionNorth", PrimitiveType.Cylinder, root,
                    fortCenter + roadRot * Vector3.forward * 15f + Vector3.up * 5.0f, Quaternion.identity,
                    new Vector3(6.2f, 5.2f, 6.2f), mats.BuildingWarm);

                CreateStaticBlock("DurgadiFort_BastionSouth", PrimitiveType.Cylinder, root,
                    fortCenter - roadRot * Vector3.forward * 15f + Vector3.up * 5.0f, Quaternion.identity,
                    new Vector3(6.2f, 5.2f, 6.2f), mats.BuildingWarm);

                CreateStaticBlock("DurgadiFort_GateCrown", PrimitiveType.Cube, root,
                    fortCenter - outerRight * 2.5f + Vector3.up * 8.6f, roadRot,
                    new Vector3(3.2f, 2.2f, 10.5f), mats.LandmarkAccent);
            }
        }

        private static void BuildShivajiChowkLandmark(
            Transform parent,
            BakedSplineAsset baked,
            TrackRouteConfigSO config,
            float[] waypointDistances,
            Vector3 loopCentroid,
            BlockoutMaterials mats)
        {
            if (waypointDistances.Length <= 3) return;

            Transform root = new GameObject("Shivaji_Maharaj_Chowk").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float d3 = waypointDistances[3];
            baked.EvaluateAtDistance(d3, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);

            Vector3 flatFwd = new Vector3(tangent.x, 0f, tangent.z).normalized;
            Quaternion roadRot = Quaternion.LookRotation(flatFwd, Vector3.up);
            float outerSign = GetOuterSideSign(pos, right, loopCentroid);
            float innerSign = -outerSign;

            // Central chowk monument pedestal on the inner corner
            Vector3 pedPos = pos + right * (innerSign * (width * 0.5f + 5.2f));
            if (IsClearOfTrack(pedPos, 3.8f, baked))
            {
                CreateStaticBlock("Chowk_PedestalBase", PrimitiveType.Cube, root,
                    pedPos + Vector3.up * 0.65f, roadRot,
                    new Vector3(6.0f, 1.3f, 6.0f), mats.FlyoverConcrete);

                CreateStaticBlock("Chowk_MonumentColumn", PrimitiveType.Cube, root,
                    pedPos + Vector3.up * 3.1f, roadRot,
                    new Vector3(2.4f, 3.8f, 2.4f), mats.BuildingWarm);

                CreateStaticBlock("Chowk_MonumentCap", PrimitiveType.Cube, root,
                    pedPos + Vector3.up * 5.4f, roadRot,
                    new Vector3(3.0f, 1.1f, 3.0f), mats.LandmarkAccent);
            }

            // Tight flanking market buildings around Shivaji Chowk
            int seedIdx = 0;
            for (int along = -18; along <= 18; along += 12)
            {
                baked.EvaluateAtDistance(d3 + along, out Vector3 sPos, out Vector3 sTan, out Vector3 sRight, out float sWidth);
                Quaternion sRot = Quaternion.LookRotation(new Vector3(sTan.x, 0f, sTan.z).normalized, Vector3.up);

                for (int side = -1; side <= 1; side += 2)
                {
                    float bWidth = 8.5f;
                    float bDepth = 9.5f;
                    float bHeight = (seedIdx % 2 == 0) ? 10.5f : 13.5f;
                    Vector3 bCenter = sPos + sRight * (side * (sWidth * 0.5f + 2.5f + bWidth * 0.5f));
                    bCenter.y = 0f;

                    if (IsClearOfTrack(bCenter, bWidth * 0.5f + 0.5f, baked))
                    {
                        Material wallMat = (seedIdx % 2 == 0) ? mats.BuildingWarm : mats.BuildingCool;
                        CreateStaticBlock($"ShivajiFlank_{seedIdx}", PrimitiveType.Cube, root,
                            bCenter + Vector3.up * (bHeight * 0.5f), sRot,
                            new Vector3(bWidth, bHeight, bDepth), wallMat);
                    }

                    seedIdx++;
                }
            }
        }

        private static void BuildApmcMarketLandmark(
            Transform parent,
            BakedSplineAsset baked,
            TrackRouteConfigSO config,
            float[] waypointDistances,
            Vector3 loopCentroid,
            BlockoutMaterials mats)
        {
            if (waypointDistances.Length <= 5) return;

            Transform root = new GameObject("APMC_Market").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float d5 = waypointDistances[5];
            baked.EvaluateAtDistance(d5, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);

            Quaternion roadRot = Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.z).normalized, Vector3.up);
            float outerSign = GetOuterSideSign(pos, right, loopCentroid);
            Vector3 marketSide = right * outerSign;

            // Entry gate arch blocks beside the road
            Vector3 gateCenter = pos + marketSide * (width * 0.5f + 3.2f);
            if (IsClearOfTrack(gateCenter, 2.2f, baked))
            {
                CreateStaticBlock("APMC_GatePillarA", PrimitiveType.Cube, root,
                    gateCenter - roadRot * Vector3.forward * 5.0f + Vector3.up * 3.0f, roadRot,
                    new Vector3(1.6f, 6.0f, 1.6f), mats.FlyoverConcrete);

                CreateStaticBlock("APMC_GatePillarB", PrimitiveType.Cube, root,
                    gateCenter + roadRot * Vector3.forward * 5.0f + Vector3.up * 3.0f, roadRot,
                    new Vector3(1.6f, 6.0f, 1.6f), mats.FlyoverConcrete);

                CreateStaticBlock("APMC_GateLintel", PrimitiveType.Cube, root,
                    gateCenter + Vector3.up * 6.3f, roadRot,
                    new Vector3(1.9f, 1.4f, 12.2f), mats.LandmarkAccent);
            }

            // Wide low-profile market shed roofs (3 bays alongside APMC stretch)
            for (int bay = -1; bay <= 1; bay++)
            {
                baked.EvaluateAtDistance(d5 + bay * 20f, out Vector3 bayPos, out Vector3 bayTan, out Vector3 bayRight, out float bayW);
                Quaternion bayRot = Quaternion.LookRotation(new Vector3(bayTan.x, 0f, bayTan.z).normalized, Vector3.up);
                float sideSign = GetOuterSideSign(bayPos, bayRight, loopCentroid);
                Vector3 shedCenter = bayPos + bayRight * (sideSign * (bayW * 0.5f + 13.5f));
                shedCenter.y = 0f;

                if (!IsClearOfTrack(shedCenter, 9.0f, baked)) continue;

                CreateStaticBlock($"APMC_ShedRoof_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter + Vector3.up * 5.2f, bayRot,
                    new Vector3(16.0f, 1.0f, 15.0f), mats.BuildingCool);

                CreateStaticBlock($"APMC_ShedFascia_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter - bayRight * (sideSign * 7.6f) + Vector3.up * 4.9f, bayRot,
                    new Vector3(1.1f, 0.9f, 15.2f), mats.LandmarkAccent);

                CreateStaticBlock($"APMC_ShedCore_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter + Vector3.up * 2.4f, bayRot,
                    new Vector3(12.5f, 4.8f, 12.5f), mats.BuildingWarm);
            }
        }

        private static void BuildFlyoverPiersAndAccents(
            Transform parent,
            BakedSplineAsset baked,
            BlockoutMaterials mats)
        {
            Transform root = new GameObject("Flyover_Piers_And_Accents").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float totalLength = baked.TotalLength;

            // Support pier columns extending down to Y = 0 every 25m
            int pierIdx = 0;
            for (float d = 0f; d < totalLength; d += PierSpacingMeters)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tangent, out _, out float width);
                if (pos.y < PierElevationThreshold) continue;

                Quaternion roadRot = Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.z).normalized, Vector3.up);
                float deckBottomY = Mathf.Max(0.4f, pos.y - 0.65f);

                // Hammerhead cap beam immediately under the flyover deck soffit
                CreateStaticBlock($"FlyoverPier_Cap_{pierIdx:00}", PrimitiveType.Cube, root,
                    new Vector3(pos.x, Mathf.Max(0.3f, pos.y - 0.9f), pos.z), roadRot,
                    new Vector3(width * 0.68f, 0.9f, 2.0f), mats.FlyoverConcrete);

                // Vertical support column extending cleanly down to Y = 0
                CreateStaticBlock($"FlyoverPier_Col_{pierIdx:00}", PrimitiveType.Cube, root,
                    new Vector3(pos.x, deckBottomY * 0.5f, pos.z), roadRot,
                    new Vector3(2.2f, deckBottomY, 1.9f), mats.FlyoverConcrete);

                pierIdx++;
            }

            // Yellow/black alternating side barrier blocks atop flyover parapet caps
            const float accentStep = 8.0f;
            int blockIdx = 0;
            for (float d = 0f; d < totalLength; d += accentStep)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);
                if (pos.y <= FlyoverElevationThreshold) continue;

                Quaternion roadRot = Quaternion.LookRotation(tangent.normalized, Vector3.up);
                float lateralOffset = width * 0.5f + 0.45f;
                Material accentMat = (blockIdx % 2 == 0) ? mats.LandmarkAccent : mats.RoadAsphalt;

                CreateStaticBlock($"FlyoverAccentL_{blockIdx:000}", PrimitiveType.Cube, root,
                    pos - right * lateralOffset + Vector3.up * 1.18f, roadRot,
                    new Vector3(0.36f, 0.28f, 2.2f), accentMat);

                CreateStaticBlock($"FlyoverAccentR_{blockIdx:000}", PrimitiveType.Cube, root,
                    pos + right * lateralOffset + Vector3.up * 1.18f, roadRot,
                    new Vector3(0.36f, 0.28f, 2.2f), accentMat);

                blockIdx++;
            }
        }

        private static void BuildRoadsideBuildings(
            Transform parent,
            BakedSplineAsset baked,
            float[] buildingDensities,
            BlockoutMaterials mats)
        {
            const float stepMeters = 18.0f;
            System.Random rng = new System.Random(202605);
            float totalLength = baked.TotalLength;
            int sampleCount = baked.SampleCount;
            int count = 0;

            for (float d = 24f; d < totalLength - 24f; d += stepMeters)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);

                // Skip roadside buildings on the elevated flyover deck for open sky sightlines.
                if (pos.y > 1.8f) continue;

                int sampleIdx = Mathf.Clamp(Mathf.FloorToInt(d / BakedSplineAsset.SampleIntervalMeters), 0, sampleCount - 1);
                float density = (buildingDensities != null && sampleIdx < buildingDensities.Length)
                    ? buildingDensities[sampleIdx]
                    : 0.5f;

                if (density < 0.15f) continue;

                Vector3 flatTan = new Vector3(tangent.x, 0f, tangent.z);
                if (flatTan.sqrMagnitude < 0.001f) continue;
                Quaternion roadRot = Quaternion.LookRotation(flatTan.normalized, Vector3.up);

                bool narrowSector = width <= 11.0f;

                for (int side = -1; side <= 1; side += 2)
                {
                    if ((float)rng.NextDouble() > Mathf.Clamp01(density + 0.12f)) continue;

                    float bWidth = 7.5f + (float)rng.NextDouble() * 6.5f;
                    float bDepth = 9.0f + (float)rng.NextDouble() * 7.0f;
                    float bHeight = narrowSector
                        ? 8.5f + (float)rng.NextDouble() * 10.5f
                        : 7.5f + (float)rng.NextDouble() * 18.5f;

                    float setbackBehindWall = narrowSector
                        ? 2.2f + (float)rng.NextDouble() * 1.4f
                        : 3.4f + (float)rng.NextDouble() * 4.5f;

                    float lateralDist = width * 0.5f + TrackWallThicknessMeters + setbackBehindWall + bWidth * 0.5f;
                    Vector3 bCenter = pos + right * (side * lateralDist);
                    bCenter.y = 0f;

                    float clearanceRadius = Mathf.Sqrt(bWidth * bWidth + bDepth * bDepth) * 0.5f + 0.5f;
                    if (!IsClearOfTrack(bCenter, clearanceRadius, baked)) continue;

                    Material wallMat = ((count + (side > 0 ? 1 : 0)) % 2 == 0) ? mats.BuildingWarm : mats.BuildingCool;
                    CreateStaticBlock($"CityBlock_{count:000}_{(side < 0 ? "L" : "R")}", PrimitiveType.Cube, parent,
                        bCenter + Vector3.up * (bHeight * 0.5f), roadRot,
                        new Vector3(bWidth, bHeight, bDepth), wallMat);

                    // Occasional shopfront accent fascia along ground floor in high-density sectors
                    if (density >= 0.7f && (count % 3 == 0))
                    {
                        Vector3 signPos = bCenter - right * (side * (bWidth * 0.5f + 0.25f)) + Vector3.up * 3.4f;
                        CreateStaticBlock($"CityShopAwning_{count:000}", PrimitiveType.Cube, parent,
                            signPos, roadRot,
                            new Vector3(0.6f, 0.75f, bDepth * 0.85f), mats.LandmarkAccent);
                    }

                    count++;
                }
            }
        }

        private static GameObject CreateStaticBlock(
            string name,
            PrimitiveType primitiveType,
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 worldScale,
            Material material)
        {
            GameObject go = GameObject.CreatePrimitive(primitiveType);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = worldScale;

            // Mandatory: NO colliders on decorative blocks.
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                DestroyImmediate(col);
            }

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && material != null)
            {
                mr.sharedMaterial = material;
            }

            go.isStatic = true;
            return go;
        }

        private static bool IsClearOfTrack(Vector3 worldPosXZ, float radius, BakedSplineAsset baked)
        {
            Vector3[] positions = baked.Positions;
            float[] widths = baked.RoadWidths;
            if (positions == null || positions.Length == 0) return true;

            // Check every 3m sample across the closed spline to keep buildings out of neighboring curves and ramps.
            for (int i = 0; i < positions.Length; i += 3)
            {
                Vector3 sp = positions[i];
                float dx = sp.x - worldPosXZ.x;
                float dz = sp.z - worldPosXZ.z;
                float minClear = (widths[i] * 0.5f) + TrackWallThicknessMeters + radius;
                if (dx * dx + dz * dz < minClear * minClear)
                {
                    return false;
                }
            }

            return true;
        }

        private static Vector3 ComputeLoopCentroid(BakedSplineAsset baked)
        {
            Vector3[] positions = baked.Positions;
            if (positions == null || positions.Length == 0) return Vector3.zero;

            Vector3 sum = Vector3.zero;
            for (int i = 0; i < positions.Length; i++)
            {
                sum += positions[i];
            }

            return sum / positions.Length;
        }

        private static float GetOuterSideSign(Vector3 roadPos, Vector3 rightVec, Vector3 loopCentroid)
        {
            Vector3 toCenter = loopCentroid - roadPos;
            toCenter.y = 0f;
            float dot = Vector3.Dot(rightVec, toCenter);
            return dot > 0f ? -1f : +1f;
        }

        internal static void PositionPlayerScootyAndCamera(BakedSplineAsset baked, float spawnHeightOffset = 0.5f)
        {
            baked.EvaluateAtDistance(0f, out Vector3 startPos, out Vector3 startForward, out _, out _);
            Vector3 flatFwd = new Vector3(startForward.x, 0f, startForward.z);
            if (flatFwd.sqrMagnitude < 0.0001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            Quaternion startRot = Quaternion.LookRotation(flatFwd, Vector3.up);
            Vector3 scootySpawnPos = startPos + Vector3.up * spawnHeightOffset;

            ScootyMotor motor = FindFirstObjectByType<ScootyMotor>();
            if (motor != null)
            {
                Undo.RecordObject(motor.transform, "Position Scooty at Durgadi Circle");
                motor.transform.SetPositionAndRotation(scootySpawnPos, startRot);

                SerializedObject so = new SerializedObject(motor);
                SerializedProperty bakedProp = so.FindProperty("_bakedSpline");
                if (bakedProp != null)
                {
                    bakedProp.objectReferenceValue = baked;
                }

                SerializedProperty nodesProp = so.FindProperty("_roadCenterNodesRoot");
                if (nodesProp != null)
                {
                    nodesProp.objectReferenceValue = null;
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(motor);
            }

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                Undo.RecordObject(mainCam.transform, "Frame Camera behind Scooty Start");
                Vector3 camPos = scootySpawnPos - flatFwd * 5.8f + Vector3.up * 2.55f;
                Vector3 lookTarget = scootySpawnPos + flatFwd * 3.5f + Vector3.up * 1.05f;
                mainCam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((lookTarget - camPos).normalized, Vector3.up));
            }
        }

        private static void RemoveObsoleteTrackObjects(Scene activeScene)
        {
            string[] obsoleteNames =
            {
                TrackRootName,
                EnvironmentRootName,
                "KalyanRaceTrack",
                "GreyboxTrack",
                "GreyboxGround",
                "TrackPlaceholder"
            };

            GameObject[] roots = activeScene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null) continue;

                for (int n = 0; n < obsoleteNames.Length; n++)
                {
                    if (string.Equals(root.name, obsoleteNames[n], StringComparison.OrdinalIgnoreCase))
                    {
                        DestroyImmediate(root);
                        break;
                    }
                }
            }
        }

        private static SplineContainer FindExistingSplineContainer()
        {
            GameObject existingObj = GameObject.Find(SplineObjectName);
            if (existingObj != null)
            {
                SplineContainer sc = existingObj.GetComponent<SplineContainer>();
                if (sc != null) return sc;
            }

            return FindFirstObjectByType<SplineContainer>();
        }

        internal static BakedSplineAsset LoadOrCreateBakedSplineAsset(string assetPath = BakedSplineAssetPath)
        {
            EnsureFolderExists("Assets/_Project/Configs");
            BakedSplineAsset existing = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(assetPath);
            if (existing != null) return existing;

            BakedSplineAsset created = CreateInstance<BakedSplineAsset>();
            AssetDatabase.CreateAsset(created, assetPath);
            AssetDatabase.SaveAssets();
            return created;
        }

        internal static BlockoutMaterials EnsureBlockoutMaterials()
        {
            EnsureFolderExists(BlockoutMaterialsFolder);
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Standard");

            Texture2D roadTex = EnsureDashedRoadAsphaltTexture();
            Material roadMat = EnsureInstancedMaterial("Mat_RoadAsphalt", urpLit, Color.white, 0.25f);
            ApplyRoadTexture(roadMat, roadTex);

            return new BlockoutMaterials
            {
                RoadAsphalt = roadMat,
                CurbBarrier = EnsureInstancedMaterial("Mat_CurbBarrier", urpLit, new Color(0.76f, 0.74f, 0.70f), 0.20f),
                FlyoverConcrete = EnsureInstancedMaterial("Mat_FlyoverConcrete", urpLit, new Color(0.52f, 0.54f, 0.58f), 0.15f),
                BuildingWarm = EnsureInstancedMaterial("Mat_BuildingWarm", urpLit, new Color(0.72f, 0.50f, 0.36f), 0.10f),
                BuildingCool = EnsureInstancedMaterial("Mat_BuildingCool", urpLit, new Color(0.45f, 0.52f, 0.60f), 0.10f),
                LandmarkAccent = EnsureInstancedMaterial("Mat_LandmarkAccent", urpLit, new Color(0.86f, 0.53f, 0.16f), 0.30f)
            };
        }

        private static Texture2D EnsureDashedRoadAsphaltTexture()
        {
            const string texFolder = "Assets/_Project/Art/Textures";
            const string texPath = texFolder + "/Tex_RoadAsphalt_Dashed.png";
            EnsureFolderExists(texFolder);

            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (existing != null) return existing;

            const int w = 128;
            const int h = 128;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true);
            Color32[] pixels = new Color32[w * h];
            Color32 lineWhite = new Color32(232, 232, 228, 255);
            Color32 edgeMuted = new Color32(185, 185, 178, 255);

            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                bool dashOn = v < 0.48f;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    // Subtle deterministic asphalt aggregate speckle
                    int grain = ((x * 73856093) ^ (y * 19349663)) & 7;
                    byte baseVal = (byte)(40 + (grain - 3));
                    Color32 col = new Color32(baseVal, (byte)(baseVal + 2), (byte)(baseVal + 6), 255);

                    // Crisp outer lane shoulder lines & dashed center line
                    if ((u >= 0.025f && u <= 0.042f) || (u >= 0.958f && u <= 0.975f))
                    {
                        col = edgeMuted;
                    }
                    else if (dashOn && u >= 0.486f && u <= 0.514f)
                    {
                        col = lineWhite;
                    }

                    pixels[y * w + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(texPath, tex.EncodeToPNG());
            DestroyImmediate(tex);

            AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        }

        private static void ApplyRoadTexture(Material roadMat, Texture2D tex)
        {
            if (roadMat == null || tex == null) return;
            bool dirty = false;
            if (roadMat.HasProperty("_BaseMap") && roadMat.GetTexture("_BaseMap") != tex)
            {
                roadMat.SetTexture("_BaseMap", tex);
                dirty = true;
            }

            if (roadMat.HasProperty("_BaseColor") && roadMat.GetColor("_BaseColor") != Color.white)
            {
                roadMat.SetColor("_BaseColor", Color.white);
                dirty = true;
            }

            if (dirty) EditorUtility.SetDirty(roadMat);
        }

        private static Material EnsureInstancedMaterial(string matName, Shader shader, Color baseColor, float smoothness)
        {
            string path = BlockoutMaterialsFolder + "/" + matName + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = matName };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", baseColor);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                mat.enableInstancing = true;
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (!mat.enableInstancing)
            {
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        internal static Mesh SaveOrReplaceAsset(Mesh generatedMesh, string assetPath)
        {
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
            if (existing != null)
            {
                existing.Clear();
                existing.indexFormat = generatedMesh.indexFormat;
                existing.SetVertices(generatedMesh.vertices);
                existing.SetNormals(generatedMesh.normals);
                existing.SetUVs(0, generatedMesh.uv);
                existing.SetTriangles(generatedMesh.triangles, 0);
                existing.RecalculateBounds();
                existing.UploadMeshData(false);
                DestroyImmediate(generatedMesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }

            AssetDatabase.CreateAsset(generatedMesh, assetPath);
            return generatedMesh;
        }

        internal static void EnsureFolderExists(string assetFolderPath)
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
