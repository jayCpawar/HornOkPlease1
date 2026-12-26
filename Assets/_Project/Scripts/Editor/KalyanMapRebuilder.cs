using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Core;
using KalyanRush.Simulation;
using TMPro;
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
    /// Headless one-click builder for the ~4.35 km Real Kalyan Loop map in 02_KalyanLoop.unity.
    /// Generates saved mesh assets under Assets/_Project/Generated/Meshes/, rebuilds spline + LUT,
    /// TrackRoad MeshCollider, TrackWall BoxColliders, 20 Checkpoints, sub-roads, footpaths,
    /// barricades, corridor buildings, and uncombined Hero Landmarks, then wires and snaps the Scooty.
    /// </summary>
    public static class KalyanMapRebuilder
    {
        public const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        public const string GeneratedRootFolder = "Assets/_Project/Generated";
        public const string MeshesFolder = "Assets/_Project/Generated/Meshes";

        public const string RouteGeoJsonPath = "Assets/_Project/MapData/kalyan_route.geojson";
        public const string DualLanesGeoJsonPrimaryPath = "Assets/_Project/MapData/kalyan_dual_lanes.geojson";
        public const string DualLanesGeoJsonFallbackPath = "Assets/_Project/MapData/kalyan_dual_lanes.geojson.geojson";
        public const string SubRoadsGeoJsonPath = "Assets/_Project/MapData/kalyan_roads.geojson";
        public const string OsmGeoJsonPath = "Assets/_Project/MapData/kalyan_osm.geojson";
        public const string LandmarksJsonPath = "Assets/_Project/MapData/kalyan_landmarks.json";

        public const string CorridorConfigPath = "Assets/_Project/Configs/KalyanCorridor_Config.asset";
        public const string BakedSplinePath = "Assets/_Project/Configs/KalyanLoop_BakedSpline.asset";
        public const string VisualStylePath = "Assets/_Project/Configs/KalyanVisualStyle.asset";
        public const string ScootyStatsPath = "Assets/_Project/Configs/Scooty_Commuter125.asset";

        private const string MainRoadMeshPath = MeshesFolder + "/KalyanMainRoad.asset";
        private const string DividerMeshPath = MeshesFolder + "/KalyanDivider.asset";
        private const string RoadCurbsMeshPath = MeshesFolder + "/KalyanRoadCurbs.asset";
        private const string FlyoverStructMeshPath = MeshesFolder + "/KalyanFlyoverStructure.asset";
        private const string FlyoverPiersMeshPath = MeshesFolder + "/KalyanFlyoverPiers.asset";
        private const string SubRoadsMeshPath = MeshesFolder + "/KalyanSubRoads.asset";
        private const string FootpathsMeshPath = MeshesFolder + "/KalyanFootpaths.asset";

        private const string PaletteFolder = "Assets/_Project/Art/Materials/KalyanPalette";
        private const string RoadMatPath = "Assets/_Project/Art/Materials/TrackBlockout/Mat_RoadAsphalt.mat";
        private const string DividerCurbMatPath = "Assets/_Project/Art/Materials/TrackBlockout/Mat_DividerCurb.mat";
        private const string DividerCurbTexPath = "Assets/_Project/Art/Textures/Tex_DividerCurb.png";
        private const string CurbMatPath = "Assets/_Project/Art/Materials/TrackBlockout/Mat_CurbBarrier.mat";
        private const string FlyoverMatPath = "Assets/_Project/Art/Materials/TrackBlockout/Mat_FlyoverConcrete.mat";
        private const string EditorMapMatPath = "Assets/_Project/Art/Materials/EditorOnly/Mat_EditorOnly_MapReference.mat";
        private const string DefaultFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        private const string TrackRootName = "KalyanTrack_Root";
        private const double MapMinLat = 19.2320;
        private const double MapMaxLat = 19.2485;
        private const double MapMinLon = 73.1160;
        private const double MapMaxLon = 73.1315;

        private const float RouteDeduplicateMeters = 2.5f;
        private const float RoadSliceStepMeters = 2.0f;
        private const float TrackWallSegmentMeters = 4.0f;
        private const float TrackWallHeightMeters = 3.5f;
        private const float TrackWallThicknessMeters = 1.0f;
        private const float GroundPlaneY = -0.08f;
        private const float MapReferenceY = -0.12f;
        private const float SubRoadY = -0.005f;
        private const float FootpathWidthMeters = 2.8f;
        private const float FootpathHeightMeters = 0.22f;
        private const float CurbOuterAnchorOffset = 0.35f;
        private const float FootpathOuterMargin = CurbOuterAnchorOffset + FootpathWidthMeters;
        private const float FlyoverThresholdY = 1.0f;
        private const float SubRoadFlyoverThresholdY = 1.5f;
        private const float SubRoadSearchRadius = 80.0f;
        private const float SubRoadClipRadius = 75.0f;
        private const float SubRoadBuildingClearance = 2.5f;
        private const float StreetlightSpacing = 30.0f;
        public const float DividerMinActiveWidth = 0.15f;
        private const int MaxCombineVertsPerChunk = 58000;

        private struct PaletteSet
        {
            public Material RoadAsphalt;
            public Material DividerCurb;
            public Material RoadCurb;
            public Material FlyoverConcrete;
            public KalyanRoadAndChowkBuilder.RoadVisualPalette RoadVisuals;
            public Material FacadeCream;
            public Material FacadeOchre;
            public Material FacadeTerracotta;
            public Material FacadePastelBlue;
            public Material FacadeConcreteGrey;
            public Material FortBasaltStone;
            public Material ShopShutterDark;
            public Material RoofShedBlue;
            public Material SignRed;
            public Material SignBlue;
            public Material SignGreen;
            public Material SignYellow;
            public TMP_FontAsset SharedFont;
            public Material SharedFontMat;
        }

        private struct JunctionOpening
        {
            public float SplineDistance;
            public int Side;
            public float SubRoadWidth;
            public float OpeningWidth;
            public float RoadHalfWidth;
            public Vector3 RoadPos;
            public Vector2 RoadTangentXZ;
            public Vector2 RoadRightXZ;
        }

        private struct OpenGroundZone
        {
            public Vector2 CenterXZ;
            public float Radius;
        }

        private struct NamedOsmPoi
        {
            public string Name;
            public Vector2 PosXZ;
            public bool Used;
        }

        private struct OsmPolygonRecord
        {
            public string OsmId;
            public string Name;
            public List<Vector2> OuterRingXZ;
            public int RingCount;
            public bool IsParkGround;
            public float HeightMeters;
            public Vector2 CenterXZ;
            public float Radius;
        }

        private struct LandmarkRecord
        {
            public string Name;
            public double Lat;
            public double Lon;
            public string Type;
            public int Floors;
            public string FacadeHex;
            public string SignHex;
        }

        private struct HeroClearZone
        {
            public float CenterSplineDist;
            public Vector2 CenterXZ;
            public float HalfSpanAlongRoad;
            public float FootprintRadius;
            public int SideSign;
            public bool IsCorridorHero;
        }

        private struct PlotSignCandidate
        {
            public Vector3 SignWorldPos;
            public Quaternion SignWorldRot;
            public float BoardWidth;
            public Material SignMaterial;
            public string MatchedOsmName;
            public byte SectorId;
        }

        [MenuItem("Tools/Kalyan Rush/1. Auto-Derive Spine & Widths From Dual Lanes")]
        public static void AutoDeriveSpineAndWidthsFromDualLanesMenuItem()
        {
            string summary = AutoDeriveSpineAndWidthsFromDualLanes();
            Debug.Log("[KalyanMapRebuilder] " + summary);
        }

        [MenuItem("Tools/Kalyan Rush/Rebuild And Save Real Kalyan Map NOW")]
        public static void RebuildAndSaveRealKalyanMapNow()
        {
            string summary = ExecuteFullRebuild();
            Debug.Log("[KalyanMapRebuilder] " + summary);
        }

        public static string ExecuteFullRebuild()
        {
            // 1. Open 02_KalyanLoop.unity if not active, and reset Assets/_Project/Generated/Meshes/
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !string.Equals(activeScene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (!activeScene.IsValid())
            {
                throw new InvalidOperationException($"Failed to open scene at {ScenePath}");
            }

            if (!File.Exists(RouteGeoJsonPath))
            {
                throw new FileNotFoundException($"Required route GeoJSON not found: {RouteGeoJsonPath}");
            }

            // Capture any existing SplineContainer knots (from Auto-Derive or manual Scene-View edits) BEFORE clearing old track objects
            List<BezierKnot> preservedKnots = null;
            List<TangentMode> preservedModes = null;
            bool preservedClosed = true;
            GameObject existingTrackRoot = GameObject.Find(TrackRootName);
            if (existingTrackRoot != null)
            {
                SplineContainer existingContainer = existingTrackRoot.GetComponent<SplineContainer>();
                if (existingContainer != null && existingContainer.Spline != null && existingContainer.Spline.Count >= 4)
                {
                    Spline s = existingContainer.Spline;
                    preservedKnots = new List<BezierKnot>(s.Count);
                    preservedModes = new List<TangentMode>(s.Count);
                    preservedClosed = s.Closed;
                    for (int i = 0; i < s.Count; i++)
                    {
                        preservedKnots.Add(s[i]);
                        preservedModes.Add(s.GetTangentMode(i));
                    }
                }
            }

            EnsureFolder(GeneratedRootFolder);
            ResetGeneratedMeshesFolder();

            // 2. Clean slate for track/environment/spline objects only (preserve gameplay, camera, HUD, WebBridge)
            ClearOldTrackObjects(activeScene);

            // 3. Load configs & materials; strictly keep existing SplineContainer + TrackCorridorConfigSO.Nodes if present
            TrackCorridorConfigSO corridorConfig = LoadOrCreateCorridorConfig();
            PaletteSet palette = LoadSharedMaterialsAndFont();

            GameObject trackRoot = new GameObject(TrackRootName);
            SplineContainer splineContainer = trackRoot.AddComponent<SplineContainer>();

            if (preservedKnots != null && preservedKnots.Count >= 4)
            {
                Spline targetSpline = splineContainer.Spline;
                targetSpline.Clear();
                for (int i = 0; i < preservedKnots.Count; i++)
                {
                    targetSpline.Add(preservedKnots[i], preservedModes[i]);
                }
                targetSpline.Closed = preservedClosed;
            }
            else
            {
                List<Vector2> routePointsXZ = ParseRouteGeoJson(RouteGeoJsonPath, corridorConfig);
                if (routePointsXZ == null || routePointsXZ.Count < 4)
                {
                    throw new InvalidOperationException($"Route GeoJSON must produce >= 4 valid vertices: {RouteGeoJsonPath}");
                }
                PopulateClosedRouteSpline(routePointsXZ, corridorConfig, splineContainer.Spline);
            }

            BakedSplineAsset baked = LoadOrCreateBakedSpline();
            BakeCorridorSpline(splineContainer.Spline, corridorConfig, baked, out float maxSlopeDeg, out float minY, out float maxY);

            List<KalyanRoadAndChowkBuilder.ResolvedChowk> resolvedChowks =
                KalyanRoadAndChowkBuilder.ResolveChowks(corridorConfig, baked);

            RoadProfileSceneHandle sceneHandle = trackRoot.AddComponent<RoadProfileSceneHandle>();
            sceneHandle.CorridorConfig = corridorConfig;
            sceneHandle.BakedSpline = baked;

            // Parse & clip sub-roads BEFORE road/curb/wall extrusion so Chowks and exact road mouths open cleanly
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs = ParseAndClipSubRoads(
                SubRoadsGeoJsonPath, corridorConfig, baked, resolvedChowks, out int skippedDriveways);
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> osmSubRoadMouths =
                KalyanRoadAndChowkBuilder.DetectExactSubRoadMouths(subRoadStubs, baked, resolvedChowks);
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> allMouthsForMainCuts =
                new List<KalyanRoadAndChowkBuilder.SubRoadMouth>(osmSubRoadMouths.Count + 1);
            allMouthsForMainCuts.AddRange(osmSubRoadMouths);
            if (resolvedChowks.Count > 0 &&
                KalyanRoadAndChowkBuilder.TryComputeDurgadiSouthEastSideRoadMouth(
                    corridorConfig, baked, resolvedChowks[0], out KalyanRoadAndChowkBuilder.SubRoadMouth durgadiSeMouth))
            {
                allMouthsForMainCuts.Add(durgadiSeMouth);
            }
            List<JunctionOpening> junctionOpenings = BuildJunctionOpeningsFromMouths(allMouthsForMainCuts, baked);

            // 4. Extrude Variable 4-Lane Road, Option A Dividers, Main Curbs (broken at Chowks & mouths), Flyover, Piers, GroundPlane
            BuildMainRoadCurbsAndFlyover(
                trackRoot.transform, baked, corridorConfig, palette, resolvedChowks, junctionOpenings, out int flippedRoadTris);
            CreateGroundPlane(corridorConfig, palette.FortBasaltStone);
            CreateEditorMapReference(corridorConfig);

            // 5. Generate TrackWall BoxColliders (outer cut at Chowks/mouths + solid divider colliders ONLY),
            //    plus 5 Chowk Plazas, Central Islands, Perimeter Curbs/Walls, Durgadi 5-Arm Road Network & 20 Checkpoints
            int wallColliderCount = BuildTrackWalls(trackRoot.transform, baked, resolvedChowks, allMouthsForMainCuts, junctionOpenings);
            int dividerColliderCount = BuildCenterDividerColliders(trackRoot.transform, baked);
            Transform wallsRoot = trackRoot.transform.Find("TrackWalls");
            Transform effectiveWallsRoot = wallsRoot != null ? wallsRoot : trackRoot.transform;
            Material grassParkMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/KalyanPalette/Mat_GrassPark.mat");
            if (grassParkMat == null) grassParkMat = palette.SignGreen;
            KalyanRoadAndChowkBuilder.BuildChowkPlazasIslandsCurbsAndWalls(
                trackRoot.transform,
                effectiveWallsRoot,
                baked,
                corridorConfig,
                resolvedChowks,
                subRoadStubs,
                palette.RoadVisuals.ChowkPlaza,
                palette.RoadCurb,
                grassParkMat,
                osmSubRoadMouths);
            KalyanRoadAndChowkBuilder.BuildDurgadiRoadLayout(
                trackRoot.transform,
                effectiveWallsRoot,
                corridorConfig,
                baked,
                resolvedChowks,
                palette.RoadAsphalt,
                palette.RoadCurb,
                grassParkMat,
                palette.FacadeCream,
                palette.RoadVisuals.Crosswalk,
                palette.RoadVisuals.BarricadeHazard,
                palette.RoadVisuals.ChevronSign,
                palette.ShopShutterDark);
            int checkpointCount = BuildCheckpoints(trackRoot.transform, baked, corridorConfig.CheckpointCount);

            // 6. Build Textured Sub-Roads (KalyanSubRoads.asset: 2-lane & 4-lane) & matching Sub-Road Curbs (KalyanSubRoadFootpaths.asset)
            KalyanRoadAndChowkBuilder.BuildTexturedSubRoadsAndCurbs(
                subRoadStubs, baked, resolvedChowks, palette.RoadVisuals, palette.RoadCurb);

            // 7. Footpaths (broken at Chowks & junctions), Open Ground/Park exclusions, OSM Buildings & Parks, Street Plots, Barricades, Hero Landmarks
            List<OpenGroundZone> openGrounds = new List<OpenGroundZone>(32);
            List<OsmPolygonRecord> osmParks = new List<OsmPolygonRecord>(32);
            List<OsmPolygonRecord> osmBuildings = new List<OsmPolygonRecord>(1024);
            List<NamedOsmPoi> osmPois = ParseOsmFeatures(
                OsmGeoJsonPath, corridorConfig, baked, openGrounds, osmParks, osmBuildings);
            List<LandmarkRecord> allLandmarks = ParseLandmarksJson(LandmarksJsonPath, out List<LandmarkRecord> pinnedLandmarks);

            BuildFootpathsObject(baked, corridorConfig, resolvedChowks, junctionOpenings, palette.FacadeConcreteGrey);

            int heroCount = BuildHeroLandmarks(
                pinnedLandmarks, allLandmarks, resolvedChowks, corridorConfig, baked, palette, openGrounds, out List<HeroClearZone> heroClearZones);

            List<KalyanRoadAndChowkBuilder.SubRoadStubData> durgadiClearanceStubs = resolvedChowks.Count > 0
                ? KalyanRoadAndChowkBuilder.GetDurgadiRoadFootprintStubs(corridorConfig, baked, resolvedChowks[0])
                : null;
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> buildingClearanceStubs =
                new List<KalyanRoadAndChowkBuilder.SubRoadStubData>(subRoadStubs.Count + (durgadiClearanceStubs != null ? durgadiClearanceStubs.Count : 0));
            buildingClearanceStubs.AddRange(subRoadStubs);
            if (durgadiClearanceStubs != null) buildingClearanceStubs.AddRange(durgadiClearanceStubs);

            int buildingCount = BuildCorridorBuildingsAndProps(
                corridorConfig,
                baked,
                palette,
                effectiveWallsRoot,
                resolvedChowks,
                heroClearZones,
                openGrounds,
                junctionOpenings,
                osmSubRoadMouths,
                subRoadStubs,
                buildingClearanceStubs,
                osmPois,
                osmParks,
                osmBuildings,
                out int combinedChunks,
                out int signLabelCount,
                out int osmBuildingsBuilt,
                out int multiRingExtruded,
                out int osmParksRendered,
                out int barricadesPlaced);

            // Step 3: Tune/Verify Scooty_Commuter125, snap Scooty & Camera cleanly at Durgadi Circle outer plaza, wire Minimap & HUD
            VerifyScootyStatsAsset();
            WireAndSnapPlayerScootyAndCamera(baked, resolvedChowks);
            MinimapDataSO minimapData = KalyanMinimapBaker.BakeMinimapAndWireScene(corridorConfig, baked, activeScene);
            VerifySceneGameplayReferences();

            // Step 4: Save assets & scene explicitly
            EditorUtility.SetDirty(corridorConfig);
            EditorUtility.SetDirty(baked);
            if (minimapData != null) EditorUtility.SetDirty(minimapData);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            return $"Rebuilt Real Kalyan Map | Length={baked.TotalLength:F2}m | Samples={baked.SampleCount} | Chowks={resolvedChowks.Count} | " +
                   $"Elev=[{minY:F2}..{maxY:F2}]m | MaxSlope={maxSlopeDeg:F2}deg | FlippedRoadTris={flippedRoadTris} | " +
                   $"TrackWalls={wallColliderCount} | SolidDividerColliders={dividerColliderCount} | Checkpoints={checkpointCount} | " +
                   $"SubRoadStubs={subRoadStubs.Count} (SkippedPrivate={skippedDriveways}) | ExactMouthBarricades={barricadesPlaced} | " +
                   $"JunctionOpenings={junctionOpenings.Count} | Buildings={buildingCount} (OsmBuildings={osmBuildingsBuilt}, MultiRingExtruded={multiRingExtruded}, OsmParks={osmParksRendered}, Chunks={combinedChunks}, Signs={signLabelCount}) | " +
                   $"HeroLandmarks={heroCount}";
        }

        private static void ResetGeneratedMeshesFolder()
        {
            EnsureFolder(MeshesFolder);
            string[] guids = AssetDatabase.FindAssets("", new[] { MeshesFolder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;
                string fileName = Path.GetFileName(path);
                if (fileName.StartsWith("Kalyan", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith("DurgadiRoadLayout", StringComparison.OrdinalIgnoreCase) ||
                    fileName.StartsWith("DurgadiCleanArms", StringComparison.OrdinalIgnoreCase))
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        private static void ClearOldTrackObjects(Scene activeScene)
        {
            HashSet<string> obsoleteNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                TrackRootName,
                "KalyanLoopTrack",
                "KalyanTrackSpline",
                "KalyanEnvironment",
                "KalyanVisualDetails",
                "KalyanCorridor_Combined",
                "KalyanSubRoads_Combined",
                "KalyanSubRoads",
                "KalyanSubRoadFootpaths",
                "KalyanChowkPlazas",
                "KalyanChowkIslands",
                "KalyanChowkCurbs",
                "DurgadiCleanArms",
                "DurgadiRoadLayout",
                "DurgadiRoadColliders",
                "DurgadiRoadWalls",
                "SmallDividers",
                "SolidDividers",
                "CenterDivider",
                "KalyanFootpaths",
                "KalyanHeroLandmarks",
                "EditorOnly_MapReference",
                "GroundPlane",
                "KalyanRaceTrack",
                "KalyanLandmarks",
                "RoadColliders",
                "RoadSurface",
                "RoadSurfaceMesh",
                "RoadCurbs",
                "FlyoverStructure",
                "TrackBarriers",
                "TrackWalls",
                "Checkpoints",
                "FlyoverPiers",
                "StartFinishArch",
                "CombinedTrackVisuals",
                "CityGround",
                "GreyboxTrack",
                "GreyboxGround",
                "TrackPlaceholder",
                "Street_SignLabels"
            };

            GameObject[] roots = activeScene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null) continue;

                if (obsoleteNames.Contains(root.name) || IsPreservedGameplayRoot(root) == false && root.GetComponentInChildren<SplineContainer>(true) != null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }

            SplineContainer[] leftoverSplines = UnityEngine.Object.FindObjectsByType<SplineContainer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < leftoverSplines.Length; i++)
            {
                if (leftoverSplines[i] != null && leftoverSplines[i].gameObject != null && !IsPreservedGameplayRoot(leftoverSplines[i].gameObject.transform.root.gameObject))
                {
                    UnityEngine.Object.DestroyImmediate(leftoverSplines[i].gameObject);
                }
            }
        }

        private static bool IsPreservedGameplayRoot(GameObject root)
        {
            if (root == null) return false;
            if (root.GetComponentInChildren<SimulationRunner>(true) != null) return true;
            if (root.GetComponentInChildren<ScootyMotor>(true) != null) return true;
            if (root.GetComponentInChildren<Camera>(true) != null) return true;
            if (root.GetComponentInChildren<Light>(true) != null) return true;
            if (root.GetComponentInChildren<Canvas>(true) != null) return true;
            if (root.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>(true) != null) return true;
            if (string.Equals(root.name, "WebBridge", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(root.name, "KalyanManualArt", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static TrackCorridorConfigSO LoadOrCreateCorridorConfig()
        {
            EnsureFolder("Assets/_Project/Configs");
            TrackCorridorConfigSO cfg = AssetDatabase.LoadAssetAtPath<TrackCorridorConfigSO>(CorridorConfigPath);
            if (cfg == null)
            {
                cfg = ScriptableObject.CreateInstance<TrackCorridorConfigSO>();
                cfg.ResetToDefaultKalyanCorridor();
                AssetDatabase.CreateAsset(cfg, CorridorConfigPath);
            }

            cfg.TrackScale = 1.0f;
            cfg.PierSpacingMeters = 25.0f;
            cfg.CheckpointCount = 20;
            if (cfg.Nodes == null || cfg.Nodes.Count < 4)
            {
                cfg.PopulateDefaultKalyanNodes();
            }
            else
            {
                cfg.SortAndSanitizeNodes();
            }
            if (cfg.Chowks == null || cfg.Chowks.Count == 0)
            {
                cfg.PopulateDefaultKalyanChowks();
            }
            else
            {
                cfg.SanitizeChowks();
            }
            cfg.SanitizeDurgadiLayout();
            EditorUtility.SetDirty(cfg);
            return cfg;
        }

        private static BakedSplineAsset LoadOrCreateBakedSpline()
        {
            EnsureFolder("Assets/_Project/Configs");
            BakedSplineAsset baked = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(BakedSplinePath);
            if (baked == null)
            {
                baked = ScriptableObject.CreateInstance<BakedSplineAsset>();
                AssetDatabase.CreateAsset(baked, BakedSplinePath);
            }
            return baked;
        }

        private static PaletteSet LoadSharedMaterialsAndFont()
        {
            KalyanVisualStyleSO style = AssetDatabase.LoadAssetAtPath<KalyanVisualStyleSO>(VisualStylePath);
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            PaletteSet p = new PaletteSet
            {
                RoadAsphalt = LoadRequiredMaterial(RoadMatPath, urpLit, new Color(0.18f, 0.19f, 0.22f)),
                DividerCurb = LoadOrCreateDividerCurbMaterial(urpLit),
                RoadCurb = LoadRequiredMaterial(CurbMatPath, urpLit, new Color(0.76f, 0.74f, 0.70f)),
                FlyoverConcrete = LoadRequiredMaterial(FlyoverMatPath, urpLit, new Color(0.52f, 0.54f, 0.58f)),
                RoadVisuals = KalyanRoadAndChowkBuilder.EnsureRoadTexturesAndMaterials(urpLit),

                FacadeCream = LoadPaletteMaterial("Mat_Facade_Cream", style != null ? style.MatFacadeCream : null, urpLit, "#EAE0CC"),
                FacadeOchre = LoadPaletteMaterial("Mat_Facade_Ochre", style != null ? style.MatFacadeOchre : null, urpLit, "#D9A95B"),
                FacadeTerracotta = LoadPaletteMaterial("Mat_Facade_Terracotta", style != null ? style.MatFacadeTerracotta : null, urpLit, "#C46D53"),
                FacadePastelBlue = LoadPaletteMaterial("Mat_Facade_PastelBlue", style != null ? style.MatFacadePastelBlue : null, urpLit, "#8AAEC2"),
                FacadeConcreteGrey = LoadPaletteMaterial("Mat_Facade_ConcreteGrey", style != null ? style.MatFacadeConcreteGrey : null, urpLit, "#9E9E98"),
                FortBasaltStone = LoadPaletteMaterial("Mat_Fort_BasaltStone", style != null ? style.MatFortBasaltStone : null, urpLit, "#585552"),
                ShopShutterDark = LoadPaletteMaterial("Mat_Shop_ShutterDark", style != null ? style.MatShopShutterDark : null, urpLit, "#383C42"),
                RoofShedBlue = LoadPaletteMaterial("Mat_Roof_ShedBlue", style != null ? style.MatRoofShedBlue : null, urpLit, "#3D5A73"),
                SignRed = LoadPaletteMaterial("Mat_Sign_Red", style != null ? style.MatSignRed : null, urpLit, "#C92A2A"),
                SignBlue = LoadPaletteMaterial("Mat_Sign_Blue", style != null ? style.MatSignBlue : null, urpLit, "#1C4E80"),
                SignGreen = LoadPaletteMaterial("Mat_Sign_Green", style != null ? style.MatSignGreen : null, urpLit, "#1E6B3A"),
                SignYellow = LoadPaletteMaterial("Mat_Sign_Yellow", style != null ? style.MatSignYellow : null, urpLit, "#EAB308"),
                SharedFont = style != null && style.SharedFontAsset != null
                    ? style.SharedFontAsset
                    : AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultFontPath)
            };

            p.SharedFontMat = p.SharedFont != null ? p.SharedFont.material : null;
            return p;
        }

        private static Material LoadOrCreateDividerCurbMaterial(Shader fallbackShader)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(DividerCurbMatPath);
            Texture2D tex = EnsureDividerCurbTexture();
            if (mat == null)
            {
                EnsureFolder(Path.GetDirectoryName(DividerCurbMatPath).Replace('\\', '/'));
                mat = new Material(fallbackShader) { name = "Mat_DividerCurb", enableInstancing = true };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
                AssetDatabase.CreateAsset(mat, DividerCurbMatPath);
            }
            else
            {
                bool dirty = false;
                if (!mat.enableInstancing) { mat.enableInstancing = true; dirty = true; }
                if (tex != null && mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != tex)
                {
                    mat.SetTexture("_BaseMap", tex);
                    dirty = true;
                }
                if (tex != null && mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != tex)
                {
                    mat.SetTexture("_MainTex", tex);
                    dirty = true;
                }
                if (dirty) EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Texture2D EnsureDividerCurbTexture()
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(DividerCurbTexPath);
            if (existing != null) return existing;

            EnsureFolder(Path.GetDirectoryName(DividerCurbTexPath).Replace('\\', '/'));
            const int w = 64;
            const int h = 128;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true)
            {
                name = "Tex_DividerCurb",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };

            Color32 yellow = new Color32(236, 178, 18, 255);
            Color32 darkSlate = new Color32(30, 32, 38, 255);
            Color32 concreteLight = new Color32(174, 174, 168, 255);
            Color32 planterEdge = new Color32(138, 140, 134, 255);
            Color32 planterGreen = new Color32(62, 126, 56, 255);

            Color32[] pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)h;
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)w;
                    Color32 col;
                    if (u < 0.45f)
                    {
                        // Yellow-black hazard curb sides (diagonal chevron pitch + clean band repeat)
                        float stripe = Mathf.Repeat(v * 2.0f + u * 0.45f, 1.0f);
                        col = stripe < 0.5f ? yellow : darkSlate;
                    }
                    else if (u < 0.65f)
                    {
                        // Smooth grey concrete top (thin divider & jersey barrier)
                        col = concreteLight;
                    }
                    else if (u < 0.72f || u > 0.96f)
                    {
                        // Concrete median coping lip around planter
                        col = planterEdge;
                    }
                    else
                    {
                        // Raised planter median center top
                        col = planterGreen;
                    }
                    pixels[y * w + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);

            string fullPath = Path.GetFullPath(DividerCurbTexPath);
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(DividerCurbTexPath, ImportAssetOptions.ForceSynchronousImport);

            TextureImporter importer = AssetImporter.GetAtPath(DividerCurbTexPath) as TextureImporter;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.sRGBTexture = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(DividerCurbTexPath);
        }

        private static Material LoadRequiredMaterial(string path, Shader fallbackShader, Color fallbackColor)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                mat = new Material(fallbackShader) { name = Path.GetFileNameWithoutExtension(path), enableInstancing = true };
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", fallbackColor);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (!mat.enableInstancing)
            {
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static Material LoadPaletteMaterial(string matName, Material styleRef, Shader fallbackShader, string fallbackHex)
        {
            string path = PaletteFolder + "/" + matName + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path) ?? styleRef;
            if (mat == null)
            {
                EnsureFolder(PaletteFolder);
                mat = new Material(fallbackShader) { name = matName, enableInstancing = true };
                if (ColorUtility.TryParseHtmlString(fallbackHex, out Color col) && mat.HasProperty("_BaseColor"))
                {
                    mat.SetColor("_BaseColor", col);
                }
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (!mat.enableInstancing)
            {
                mat.enableInstancing = true;
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static List<Vector2> ParseRouteGeoJson(string path, TrackCorridorConfigSO config)
        {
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
                if (string.Equals(gType, "Polygon", StringComparison.OrdinalIgnoreCase))
                {
                    List<object> rings = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (rings != null && rings.Count > 0)
                    {
                        rawCoordList = GeoJsonMiniParser.AsList(rings[0]);
                        if (rawCoordList != null && rawCoordList.Count >= 3) break;
                    }
                }
                else if (string.Equals(gType, "LineString", StringComparison.OrdinalIgnoreCase))
                {
                    rawCoordList = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (rawCoordList != null && rawCoordList.Count >= 3) break;
                }
            }

            if (rawCoordList == null || rawCoordList.Count < 3) return null;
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

            float minSepSq = RouteDeduplicateMeters * RouteDeduplicateMeters;
            List<Vector2> deduped = new List<Vector2>(rawXZ.Count) { rawXZ[0] };
            for (int i = 1; i < rawXZ.Count; i++)
            {
                if ((rawXZ[i] - deduped[deduped.Count - 1]).sqrMagnitude >= minSepSq)
                {
                    deduped.Add(rawXZ[i]);
                }
            }

            // Strip duplicate closing vertex before closing the spline
            while (deduped.Count > 3 && (deduped[0] - deduped[deduped.Count - 1]).sqrMagnitude < minSepSq)
            {
                deduped.RemoveAt(deduped.Count - 1);
            }

            // Clockwise Route Safety Guard: verify Durgadi Circle (index 0) heads EAST (+X) and signed area in XZ is CW (< 0)
            if (deduped.Count >= 3 && (deduped[1].x < deduped[0].x || GeoJsonMiniParser.ComputeSignedAreaXZ(deduped) > 0f))
            {
                deduped.Reverse(1, deduped.Count - 1);
                Debug.Log("[KalyanMapRebuilder] Auto-reversed kalyan_route vertices to Clockwise (+X East from Durgadi Circle).");
            }

            return deduped;
        }

        private struct DualLaneSegment
        {
            public Vector2 A;
            public Vector2 B;
            public Vector2 Dir;
            public float LenSq;
            public int WayId;
            public int Lanes;
            public float Width;
            public bool IsOneway;
            public bool IsBridge;
            public bool IsRoundabout;
        }

        private struct RoundaboutZone
        {
            public string Name;
            public Vector2 CenterXZ;
            public float RadiusMeters;
        }

        private struct ParallelWayHit
        {
            public int WayId;
            public Vector2 ClosestPt;
            public float LateralOffset;
            public float DistSq;
            public float DotSigned;
            public int Lanes;
            public float Width;
            public bool IsOneway;
            public bool IsBridge;
        }

        private static string ResolveDualLanesGeoJsonPath()
        {
            if (File.Exists(DualLanesGeoJsonPrimaryPath)) return DualLanesGeoJsonPrimaryPath;
            if (File.Exists(DualLanesGeoJsonFallbackPath)) return DualLanesGeoJsonFallbackPath;
            throw new FileNotFoundException(
                $"Dual-lanes GeoJSON not found at {DualLanesGeoJsonPrimaryPath} or {DualLanesGeoJsonFallbackPath}");
        }

        public static string AutoDeriveSpineAndWidthsFromDualLanes()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !string.Equals(activeScene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            if (!File.Exists(RouteGeoJsonPath))
            {
                throw new FileNotFoundException($"Required guide route GeoJSON not found: {RouteGeoJsonPath}");
            }

            string dualLanesPath = ResolveDualLanesGeoJsonPath();
            TrackCorridorConfigSO corridorConfig = LoadOrCreateCorridorConfig();
            BakedSplineAsset baked = LoadOrCreateBakedSpline();

            // 1. Parse kalyan_route.geojson strictly as Clockwise guide loop (Durgadi Circle -> East along Agra Rd)
            List<Vector2> guidePointsXZ = ParseRouteGeoJson(RouteGeoJsonPath, corridorConfig);
            if (guidePointsXZ == null || guidePointsXZ.Count < 4)
            {
                throw new InvalidOperationException($"Guide route GeoJSON must produce >= 4 valid vertices: {RouteGeoJsonPath}");
            }

            GameObject tempGuideGo = new GameObject("_TempGuideSpline");
            SplineContainer tempGuideContainer = tempGuideGo.AddComponent<SplineContainer>();
            Spline guideSpline = tempGuideContainer.Spline;
            PopulateClosedRouteSpline(guidePointsXZ, corridorConfig, guideSpline);

            float guideLength = Mathf.Max(10f, guideSpline.GetLength());
            const float walkStepMeters = 10.0f;
            int sampleCount = Mathf.Max(16, Mathf.FloorToInt(guideLength / walkStepMeters));

            // 2. Parse Dual Lanes, Roundabout chowks ("junction":"roundabout"), and GPS-locked "Kalyan Bypass Flyover" spans
            List<DualLaneSegment> segments = ParseDualLaneSegments(
                dualLanesPath,
                corridorConfig,
                out List<RoundaboutZone> roundabouts,
                out List<Vector2> flyoverBridgeVertsXZ);

            if (flyoverBridgeVertsXZ.Count < 2)
            {
                UnityEngine.Object.DestroyImmediate(tempGuideGo);
                throw new InvalidOperationException(
                    "Could not find 'Kalyan Bypass Flyover' bridge ways (bridge=yes, layer=1, len>=150m on West side) in dual_lanes GeoJSON.");
            }

            // 3. Walk the guide loop every 10m to auto-center spline & derive carriageway/divider widths
            Vector2[] rawCenteredXZ = new Vector2[sampleCount];
            float[] rawLeftW = new float[sampleCount];
            float[] rawRightW = new float[sampleCount];
            float[] rawDivW = new float[sampleCount];
            float[] rawDivH = new float[sampleCount];

            int dualSampleCount = 0;
            int singleSampleCount = 0;

            List<ParallelWayHit> parallelHits = new List<ParallelWayHit>(16);
            Dictionary<int, int> wayToHitIdx = new Dictionary<int, int>(16);
            HashSet<int> nonParallelWays = new HashSet<int>();

            try
            {
                for (int i = 0; i < sampleCount; i++)
                {
                    float dist = i * (guideLength / sampleCount);
                    float normT = guideSpline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                    guideSpline.Evaluate(normT, out float3 p3, out float3 t3, out _);

                    Vector2 P = new Vector2(p3.x, p3.z);
                    Vector2 T = new Vector2(t3.x, t3.z);
                    T = T.sqrMagnitude > 0.0001f ? T.normalized : Vector2.up;
                    Vector2 R = new Vector2(T.y, -T.x);

                    parallelHits.Clear();
                    wayToHitIdx.Clear();
                    nonParallelWays.Clear();

                    float nearestAnyDistSq = 25f * 25f;
                    Vector2 nearestAnyPt = P;
                    DualLaneSegment nearestAnySeg = default;
                    bool hasNearestAny = false;

                    for (int s = 0; s < segments.Count; s++)
                    {
                        DualLaneSegment seg = segments[s];
                        float u = Mathf.Clamp01(Vector2.Dot(P - seg.A, seg.B - seg.A) / seg.LenSq);
                        Vector2 Q = seg.A + (seg.B - seg.A) * u;
                        float dSq = (Q - P).sqrMagnitude;
                        if (dSq > 625f) continue; // > 25m

                        if (!seg.IsRoundabout && dSq < nearestAnyDistSq)
                        {
                            nearestAnyDistSq = dSq;
                            nearestAnyPt = Q;
                            nearestAnySeg = seg;
                            hasNearestAny = true;
                        }

                        float dotSigned = Vector2.Dot(seg.Dir, T);
                        float absDot = Mathf.Abs(dotSigned);
                        if (!seg.IsRoundabout && absDot > 0.75f)
                        {
                            float lat = Vector2.Dot(Q - P, R);
                            if (wayToHitIdx.TryGetValue(seg.WayId, out int existingIdx))
                            {
                                if (dSq < parallelHits[existingIdx].DistSq)
                                {
                                    parallelHits[existingIdx] = new ParallelWayHit
                                    {
                                        WayId = seg.WayId,
                                        ClosestPt = Q,
                                        LateralOffset = lat,
                                        DistSq = dSq,
                                        DotSigned = dotSigned,
                                        Lanes = seg.Lanes,
                                        Width = seg.Width,
                                        IsOneway = seg.IsOneway,
                                        IsBridge = seg.IsBridge
                                    };
                                }
                            }
                            else
                            {
                                wayToHitIdx[seg.WayId] = parallelHits.Count;
                                parallelHits.Add(new ParallelWayHit
                                {
                                    WayId = seg.WayId,
                                    ClosestPt = Q,
                                    LateralOffset = lat,
                                    DistSq = dSq,
                                    DotSigned = dotSigned,
                                    Lanes = seg.Lanes,
                                    Width = seg.Width,
                                    IsOneway = seg.IsOneway,
                                    IsBridge = seg.IsBridge
                                });
                            }
                        }
                        else if (dSq <= 18f * 18f && (seg.IsRoundabout || absDot <= 0.70f))
                        {
                            nonParallelWays.Add(seg.WayId);
                        }
                    }

                    if (TrySelectDualCarriagewayPair(parallelHits, out ParallelWayHit leftHit, out ParallelWayHit rightHit, out float separation))
                    {
                        float midLat = (leftHit.LateralOffset + rightHit.LateralOffset) * 0.5f;
                        rawCenteredXZ[i] = P + R * midLat;

                        rawLeftW[i] = DeriveCarriagewayWidth(leftHit.Lanes, leftHit.Width);
                        rawRightW[i] = DeriveCarriagewayWidth(rightHit.Lanes, rightHit.Width);

                        bool isGroundChowk = !leftHit.IsBridge && !rightHit.IsBridge && nonParallelWays.Count >= 3;
                        if (isGroundChowk)
                        {
                            rawDivW[i] = 0.0f;
                            rawDivH[i] = 0.0f;
                        }
                        else
                        {
                            float divW = Mathf.Clamp(separation - 7.5f, 0.45f, 4.0f);
                            rawDivW[i] = divW;
                            rawDivH[i] = (leftHit.IsBridge || rightHit.IsBridge || divW >= 1.0f) ? 0.75f : 0.35f;
                        }

                        dualSampleCount++;
                    }
                    else
                    {
                        if (parallelHits.Count > 0)
                        {
                            ParallelWayHit best = parallelHits[0];
                            for (int h = 1; h < parallelHits.Count; h++)
                            {
                                if (parallelHits[h].DistSq < best.DistSq) best = parallelHits[h];
                            }
                            rawCenteredXZ[i] = best.ClosestPt;
                            float w = DeriveCarriagewayWidth(best.Lanes, best.Width);
                            rawLeftW[i] = w;
                            rawRightW[i] = w;
                        }
                        else if (hasNearestAny)
                        {
                            rawCenteredXZ[i] = nearestAnyPt;
                            float w = DeriveCarriagewayWidth(nearestAnySeg.Lanes, nearestAnySeg.Width);
                            rawLeftW[i] = w;
                            rawRightW[i] = w;
                        }
                        else
                        {
                            rawCenteredXZ[i] = P;
                            rawLeftW[i] = 8.0f;
                            rawRightW[i] = 8.0f;
                        }

                        if (nonParallelWays.Count >= 2)
                        {
                            rawDivW[i] = 0.0f;
                            rawDivH[i] = 0.0f;
                        }
                        else
                        {
                            rawDivW[i] = 0.45f;
                            rawDivH[i] = 0.35f;
                        }

                        singleSampleCount++;
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tempGuideGo);
            }

            // 4. Smooth re-centered spline knots horizontally on XZ (3-neighbor circular moving average)
            Vector2[] smoothedXZ = new Vector2[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                Vector2 prev = rawCenteredXZ[(i - 1 + sampleCount) % sampleCount];
                Vector2 cur = rawCenteredXZ[i];
                Vector2 next = rawCenteredXZ[(i + 1) % sampleCount];
                smoothedXZ[i] = (prev + cur + next) / 3.0f;
            }

            SmoothSingleSampleGlitches(rawLeftW, rawRightW, rawDivW, rawDivH, sampleCount);

            // 5. Build centered XZ Spline first so GPS projection of "Kalyan Bypass Flyover" gives exact clockwise distances
            GameObject trackRoot = GameObject.Find(TrackRootName);
            if (trackRoot == null) trackRoot = new GameObject(TrackRootName);
            SplineContainer container = trackRoot.GetComponent<SplineContainer>() ?? trackRoot.AddComponent<SplineContainer>();
            Undo.RecordObject(container, "Auto-Derive Centered Dual-Lane Spline");
            Spline targetSpline = container.Spline;
            targetSpline.Clear();
            for (int i = 0; i < sampleCount; i++)
            {
                targetSpline.Add(new BezierKnot(new float3(smoothedXZ[i].x, 0f, smoothedXZ[i].y)), TangentMode.AutoSmooth);
            }
            targetSpline.Closed = true;
            targetSpline.SetTangentMode(TangentMode.AutoSmooth);

            float centeredLength = Mathf.Max(100f, targetSpline.GetLength());

            // Map each centered knot i to its exact cumulative clockwise distance along targetSpline
            float[] polyDist = new float[sampleCount + 1];
            for (int i = 0; i < sampleCount; i++)
            {
                polyDist[i + 1] = polyDist[i] + Vector2.Distance(smoothedXZ[i], smoothedXZ[(i + 1) % sampleCount]);
            }
            float polyTotal = Mathf.Max(1f, polyDist[sampleCount]);
            float[] sampleSplineDists = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                sampleSplineDists[i] = (polyDist[i] / polyTotal) * centeredLength;
            }

            // 6. Compute REAL GPS-Locked s_deckStart & s_deckEnd on WEST side strictly from "Kalyan Bypass Flyover" ways
            ComputeGpsFlyoverSpanDistances(
                targetSpline,
                centeredLength,
                flyoverBridgeVertsXZ,
                out float sDeckStart,
                out float sDeckEnd);

            const float rampLen = 95.0f;
            const float flyoverElev = 8.5f;
            float sClimbStart = Mathf.Max(0f, sDeckStart - rampLen);
            float sDescentEnd = Mathf.Min(centeredLength, sDeckEnd + rampLen);

            // 7. Compute exact Flyover elevation + enforce DividerWidth=0 across all roundabouts (including Durgadi Circle!)
            float[] sampleElevs = new float[sampleCount];
            bool[] sampleIsFly = new bool[sampleCount];
            int chowkSampleCount = 0;
            int roundaboutSampleCount = 0;

            for (int i = 0; i < sampleCount; i++)
            {
                float d = sampleSplineDists[i];
                float elev = EvaluateFlyoverElevationAtDistance(
                    d, sClimbStart, sDeckStart, sDeckEnd, sDescentEnd, flyoverElev, out bool isFly);
                sampleElevs[i] = elev;
                sampleIsFly[i] = isFly;

                if (isFly)
                {
                    // Flyover carries a continuous central barrier
                    if (rawDivW[i] < 0.45f) rawDivW[i] = 0.65f;
                    if (rawDivH[i] < 0.75f) rawDivH[i] = 0.80f;
                }
                else if (IsInsideRoundaboutZone(smoothedXZ[i], roundabouts, 9.0f))
                {
                    rawDivW[i] = 0.0f;
                    rawDivH[i] = 0.0f;
                    roundaboutSampleCount++;
                }

                if (rawDivW[i] <= 0.1f)
                {
                    chowkSampleCount++;
                }
            }

            // Rewrite Spline knots with exact GPS-locked Y elevation
            targetSpline.Clear();
            for (int i = 0; i < sampleCount; i++)
            {
                targetSpline.Add(
                    new BezierKnot(new float3(smoothedXZ[i].x, sampleElevs[i], smoothedXZ[i].y)),
                    TangentMode.AutoSmooth);
            }
            targetSpline.Closed = true;
            targetSpline.SetTangentMode(TangentMode.AutoSmooth);
            EditorUtility.SetDirty(container);

            // 8. Decimate RoadProfileNodes (~25-55 nodes) + explicitly emit (s_deckStart-95m), s_deckStart, s_deckEnd, (s_deckEnd+95m)
            List<RoadProfileNode> decimatedNodes = BuildDecimatedProfileNodes(
                sampleCount,
                sampleSplineDists,
                centeredLength,
                sClimbStart,
                sDeckStart,
                sDeckEnd,
                sDescentEnd,
                flyoverElev,
                rawLeftW,
                rawRightW,
                rawDivW,
                rawDivH,
                sampleElevs,
                sampleIsFly);

            Undo.RecordObject(corridorConfig, "Auto-Derive Decimated RoadProfileNodes");
            corridorConfig.FlyoverClimbStartT = sClimbStart / centeredLength;
            corridorConfig.FlyoverDeckStartT = sDeckStart / centeredLength;
            corridorConfig.FlyoverDeckEndT = sDeckEnd / centeredLength;
            corridorConfig.FlyoverDescentEndT = sDescentEnd / centeredLength;
            corridorConfig.FlyoverEndT = Mathf.Clamp01((sDescentEnd + 15.0f) / centeredLength);
            corridorConfig.Sector2EndT = Mathf.Clamp(corridorConfig.FlyoverClimbStartT, 0.55f, 0.75f);
            corridorConfig.FlyoverElevationMeters = flyoverElev;
            corridorConfig.Nodes = decimatedNodes;
            corridorConfig.SortAndSanitizeNodes();
            EditorUtility.SetDirty(corridorConfig);

            // 9. Re-bake BakedSplineAsset and keep RoadProfileSceneHandle wired
            BakeCorridorSpline(targetSpline, corridorConfig, baked, out float maxSlopeDeg, out float bakedMinY, out float bakedMaxY);
            EditorUtility.SetDirty(baked);

            RoadProfileSceneHandle sceneHandle = trackRoot.GetComponent<RoadProfileSceneHandle>() ?? trackRoot.AddComponent<RoadProfileSceneHandle>();
            sceneHandle.CorridorConfig = corridorConfig;
            sceneHandle.BakedSpline = baked;
            EditorUtility.SetDirty(sceneHandle);

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            return $"Auto-Derived Clockwise Dual-Lane Spine & GPS Flyover | Samples={sampleCount} (Dual={dualSampleCount}, Single={singleSampleCount}, Roundabouts={roundabouts.Count}, RoundaboutSamples={roundaboutSampleCount}, ChowkTotal={chowkSampleCount}) | " +
                   $"Flyover=[{sClimbStart:F1}m climb -> {sDeckStart:F1}m..{sDeckEnd:F1}m deck -> {sDescentEnd:F1}m] Elev=[{bakedMinY:F2}..{bakedMaxY:F2}]m MaxSlope={maxSlopeDeg:F2}deg | DecimatedNodes={corridorConfig.Nodes.Count}";
        }

        private static List<DualLaneSegment> ParseDualLaneSegments(
            string path,
            TrackCorridorConfigSO config,
            out List<RoundaboutZone> roundabouts,
            out List<Vector2> flyoverBridgeVertsXZ)
        {
            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            List<DualLaneSegment> segs = new List<DualLaneSegment>(2048);
            roundabouts = new List<RoundaboutZone>(8);
            flyoverBridgeVertsXZ = new List<Vector2>(64);
            if (features == null) return segs;

            int wayId = 0;

            for (int f = 0; f < features.Count; f++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[f]);
                Dictionary<string, object> props = feat != null && feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat != null && feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (geom == null) continue;

                string gType = GeoJsonMiniParser.GetString(geom, "type");
                if (!string.Equals(gType, "LineString", StringComparison.OrdinalIgnoreCase)) continue;

                List<object> coords = GeoJsonMiniParser.AsList(geom["coordinates"]);
                if (coords == null || coords.Count < 2) continue;

                int lanes = props != null ? GeoJsonMiniParser.ExtractFirstInt(GeoJsonMiniParser.GetString(props, "lanes"), 0) : 0;
                float width = 0f;
                if (props != null && props.ContainsKey("width"))
                {
                    width = (float)GeoJsonMiniParser.GetDouble(props, "width", 0.0);
                    if (width <= 0.01f) width = GeoJsonMiniParser.ExtractFirstInt(GeoJsonMiniParser.GetString(props, "width"), 0);
                }

                string nameStr = props != null ? GeoJsonMiniParser.GetString(props, "name") : "";
                string onewayStr = props != null ? GeoJsonMiniParser.GetString(props, "oneway") : "";
                bool isOneway = string.Equals(onewayStr, "yes", StringComparison.OrdinalIgnoreCase) || onewayStr == "1" || onewayStr == "-1";

                string bridgeStr = props != null ? GeoJsonMiniParser.GetString(props, "bridge") : "";
                bool isBridge = string.Equals(bridgeStr, "yes", StringComparison.OrdinalIgnoreCase) || string.Equals(bridgeStr, "true", StringComparison.OrdinalIgnoreCase) || bridgeStr == "1";

                string layerStr = props != null ? GeoJsonMiniParser.GetString(props, "layer") : "";
                string junctionStr = props != null ? GeoJsonMiniParser.GetString(props, "junction") : "";
                bool isRoundabout = string.Equals(junctionStr, "roundabout", StringComparison.OrdinalIgnoreCase);

                List<Vector2> pts = new List<Vector2>(coords.Count);
                for (int i = 0; i < coords.Count; i++)
                {
                    if (!GeoJsonMiniParser.TryReadCoordPair(coords[i], out double lon, out double lat)) continue;
                    pts.Add(GpsToUnityXZ(lat, lon, config));
                }

                if (pts.Count < 2) continue;

                float polyLen = 0f;
                Vector2 sumPts = Vector2.zero;
                int uniqueCount = (pts.Count > 2 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1.0f) ? pts.Count - 1 : pts.Count;
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    polyLen += Vector2.Distance(pts[i], pts[i + 1]);
                }
                for (int i = 0; i < uniqueCount; i++)
                {
                    sumPts += pts[i];
                }
                Vector2 avgPt = sumPts / Mathf.Max(1, uniqueCount);

                if (isRoundabout)
                {
                    float maxR = 6.0f;
                    for (int i = 0; i < uniqueCount; i++)
                    {
                        float r = Vector2.Distance(pts[i], avgPt);
                        if (r > maxR) maxR = r;
                    }
                    roundabouts.Add(new RoundaboutZone
                    {
                        Name = string.IsNullOrEmpty(nameStr) ? $"Roundabout_{wayId}" : nameStr,
                        CenterXZ = avgPt,
                        RadiusMeters = maxR
                    });
                }

                // Strictly match "Kalyan Bypass Flyover" (bridge=yes, layer=1, len>=150m, West side X < -20m); ignore short culverts & external Durgadi river bridge
                bool isMainBypassFlyover =
                    !string.IsNullOrEmpty(nameStr) &&
                    nameStr.IndexOf("Kalyan Bypass Flyover", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    isBridge &&
                    layerStr == "1" &&
                    polyLen >= 150.0f &&
                    avgPt.x < -20.0f;

                if (isMainBypassFlyover)
                {
                    for (int i = 0; i < pts.Count; i++)
                    {
                        flyoverBridgeVertsXZ.Add(pts[i]);
                    }
                }

                for (int i = 0; i < pts.Count - 1; i++)
                {
                    Vector2 ab = pts[i + 1] - pts[i];
                    float lenSq = ab.sqrMagnitude;
                    if (lenSq < 0.01f) continue;

                    segs.Add(new DualLaneSegment
                    {
                        A = pts[i],
                        B = pts[i + 1],
                        Dir = ab / Mathf.Sqrt(lenSq),
                        LenSq = lenSq,
                        WayId = wayId,
                        Lanes = lanes,
                        Width = width,
                        IsOneway = isOneway,
                        IsBridge = isBridge,
                        IsRoundabout = isRoundabout
                    });
                }

                wayId++;
            }

            return segs;
        }

        private static bool IsInsideRoundaboutZone(Vector2 ptXZ, List<RoundaboutZone> roundabouts, float extraMargin)
        {
            if (roundabouts == null) return false;
            for (int i = 0; i < roundabouts.Count; i++)
            {
                float lim = roundabouts[i].RadiusMeters + extraMargin;
                if ((ptXZ - roundabouts[i].CenterXZ).sqrMagnitude <= lim * lim)
                {
                    return true;
                }
            }
            return false;
        }

        private static void ComputeGpsFlyoverSpanDistances(
            Spline spline,
            float totalLen,
            List<Vector2> flyoverVertsXZ,
            out float sDeckStart,
            out float sDeckEnd)
        {
            int lutCount = Mathf.Max(64, Mathf.FloorToInt(totalLen));
            Vector2[] lutXZ = new Vector2[lutCount];
            for (int i = 0; i < lutCount; i++)
            {
                float d = (i / (float)lutCount) * totalLen;
                float normT = spline.ConvertIndexUnit(d, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                spline.Evaluate(normT, out float3 p3, out _, out _);
                lutXZ[i] = new Vector2(p3.x, p3.z);
            }

            float minS = float.MaxValue;
            float maxS = float.MinValue;
            for (int v = 0; v < flyoverVertsXZ.Count; v++)
            {
                Vector2 pt = flyoverVertsXZ[v];
                int bestIdx = 0;
                float bestSq = float.MaxValue;
                for (int i = 0; i < lutCount; i++)
                {
                    float sq = (lutXZ[i] - pt).sqrMagnitude;
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestIdx = i;
                    }
                }

                float s = (bestIdx / (float)lutCount) * totalLen;
                if (s < minS) minS = s;
                if (s > maxS) maxS = s;
            }

            sDeckStart = minS;
            sDeckEnd = maxS;

            if (sDeckEnd <= sDeckStart + 100.0f)
            {
                throw new InvalidOperationException(
                    $"Invalid West-side Kalyan Bypass Flyover span detected: [{sDeckStart:F1}..{sDeckEnd:F1}] out of {totalLen:F1}m.");
            }
        }

        private static float EvaluateFlyoverElevationAtDistance(
            float dist,
            float sClimbStart,
            float sDeckStart,
            float sDeckEnd,
            float sDescentEnd,
            float deckElev,
            out bool isFlyover)
        {
            if (dist < sClimbStart || dist > sDescentEnd)
            {
                isFlyover = false;
                return 0.0f;
            }

            isFlyover = true;
            if (dist < sDeckStart)
            {
                float u = Mathf.Clamp01((dist - sClimbStart) / Mathf.Max(1.0f, sDeckStart - sClimbStart));
                return Mathf.SmoothStep(0.0f, deckElev, u);
            }
            if (dist <= sDeckEnd)
            {
                return deckElev;
            }

            float uDesc = Mathf.Clamp01((dist - sDeckEnd) / Mathf.Max(1.0f, sDescentEnd - sDeckEnd));
            return Mathf.SmoothStep(deckElev, 0.0f, uDesc);
        }

        private static bool TrySelectDualCarriagewayPair(
            List<ParallelWayHit> hits,
            out ParallelWayHit bestLeft,
            out ParallelWayHit bestRight,
            out float bestSep)
        {
            bestLeft = default;
            bestRight = default;
            bestSep = 0f;
            if (hits == null || hits.Count < 2) return false;

            // Evaluate candidate pairs separated by 5.0m..26.0m; prefer opposite-direction oneway pairs near centerline
            bool found = false;
            float bestScore = float.MaxValue;

            for (int a = 0; a < hits.Count; a++)
            {
                for (int b = a + 1; b < hits.Count; b++)
                {
                    ParallelWayHit hA = hits[a];
                    ParallelWayHit hB = hits[b];
                    ParallelWayHit l = hA.LateralOffset <= hB.LateralOffset ? hA : hB;
                    ParallelWayHit r = hA.LateralOffset <= hB.LateralOffset ? hB : hA;

                    float sep = r.LateralOffset - l.LateralOffset;
                    if (sep < 5.0f || sep > 26.0f) continue;

                    float midAbs = Mathf.Abs((l.LateralOffset + r.LateralOffset) * 0.5f);
                    bool bothOnewayOpposite = l.IsOneway && r.IsOneway && (l.DotSigned * r.DotSigned < 0f);
                    float score = midAbs + 0.12f * sep - (bothOnewayOpposite ? 8.0f : 0f);

                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestLeft = l;
                        bestRight = r;
                        bestSep = sep;
                        found = true;
                    }
                }
            }

            return found;
        }

        private static float DeriveCarriagewayWidth(int lanes, float explicitWidth)
        {
            if (lanes > 0)
            {
                return Mathf.Clamp(3.5f * lanes + 1.0f, 6.5f, 11.0f);
            }
            if (explicitWidth >= 4.0f)
            {
                return Mathf.Clamp(explicitWidth, 6.5f, 11.0f);
            }
            return 8.0f;
        }

        private static void SmoothSingleSampleGlitches(
            float[] leftW,
            float[] rightW,
            float[] divW,
            float[] divH,
            int count)
        {
            if (count < 4) return;
            for (int i = 0; i < count; i++)
            {
                int prev = (i - 1 + count) % count;
                int next = (i + 1) % count;

                // If an isolated 10m sample disagrees sharply with both immediate neighbors, clean it up
                bool curZero = divW[i] <= 0.1f;
                bool prevZero = divW[prev] <= 0.1f;
                bool nextZero = divW[next] <= 0.1f;
                if (curZero != prevZero && prevZero == nextZero)
                {
                    divW[i] = (divW[prev] + divW[next]) * 0.5f;
                    divH[i] = (divH[prev] + divH[next]) * 0.5f;
                }
            }
        }

        private static List<RoadProfileNode> BuildDecimatedProfileNodes(
            int sampleCount,
            float[] sampleDists,
            float centeredLength,
            float sClimbStart,
            float sDeckStart,
            float sDeckEnd,
            float sDescentEnd,
            float flyoverElev,
            float[] leftW,
            float[] rightW,
            float[] divW,
            float[] divH,
            float[] elev,
            bool[] isFlyover)
        {
            List<RoadProfileNode> nodes = new List<RoadProfileNode>(64);
            if (sampleCount <= 0) return nodes;

            bool[] emit = new bool[sampleCount];
            emit[0] = true;

            int lastIdx = 0;
            float lastL = leftW[0];
            float lastR = rightW[0];
            float lastDivW = divW[0];
            bool lastZeroDiv = divW[0] <= 0.1f;

            // Mark width/divider changes > 0.65m and chowk/roundabout start/end toggles (skipping interior of 95m flyover ramps)
            for (int i = 1; i < sampleCount; i++)
            {
                float d = sampleDists[i];
                bool insideRamp = (d > sClimbStart + 3.0f && d < sDeckStart - 3.0f) ||
                                  (d > sDeckEnd + 3.0f && d < sDescentEnd - 3.0f);
                if (insideRamp) continue;

                bool curZeroDiv = divW[i] <= 0.1f;
                bool divToggled = curZeroDiv != lastZeroDiv;
                bool widthChanged = Mathf.Abs(leftW[i] - lastL) > 0.65f ||
                                    Mathf.Abs(rightW[i] - lastR) > 0.65f ||
                                    Mathf.Abs(divW[i] - lastDivW) > 0.65f;

                if (divToggled)
                {
                    if (i - 1 > lastIdx) emit[i - 1] = true;
                    emit[i] = true;
                }
                else if (widthChanged)
                {
                    emit[i] = true;
                }

                if (emit[i])
                {
                    lastIdx = i;
                    lastL = leftW[i];
                    lastR = rightW[i];
                    lastDivW = divW[i];
                    lastZeroDiv = curZeroDiv;
                }
            }

            if (divW[sampleCount - 1] <= 0.1f || (divW[sampleCount - 1] <= 0.1f) != (divW[0] <= 0.1f))
            {
                emit[sampleCount - 1] = true;
            }

            // Collapse adjacent non-chowk width tweaks closer than ~25m so node count stays tidy (~25-55 nodes)
            List<int> keptIndices = new List<int>(64);
            for (int i = 0; i < sampleCount; i++)
            {
                if (!emit[i]) continue;
                float d = sampleDists[i];
                // Keep space clean strictly around the 4 explicit flyover inflection nodes
                if (Mathf.Abs(d - sClimbStart) < 3.5f || Mathf.Abs(d - sDeckStart) < 3.5f ||
                    Mathf.Abs(d - sDeckEnd) < 3.5f || Mathf.Abs(d - sDescentEnd) < 3.5f)
                {
                    continue;
                }

                if (keptIndices.Count > 0)
                {
                    int prevIdx = keptIndices[keptIndices.Count - 1];
                    bool curZero = divW[i] <= 0.1f;
                    bool nextToggles = (i + 1 < sampleCount) && (curZero != (divW[i + 1] <= 0.1f));
                    bool prevWasBracket = prevIdx > 0 && ((divW[prevIdx] <= 0.1f) != (divW[prevIdx - 1] <= 0.1f));
                    bool isCriticalToggle = (curZero != (divW[prevIdx] <= 0.1f)) ||
                                            nextToggles ||
                                            prevWasBracket ||
                                            isFlyover[i] != isFlyover[prevIdx];
                    if (!isCriticalToggle && (i - prevIdx) < 3)
                    {
                        if (prevIdx != 0)
                        {
                            keptIndices[keptIndices.Count - 1] = i;
                        }
                        continue;
                    }
                }
                keptIndices.Add(i);
            }

            float invTotal = 1.0f / Mathf.Max(1.0f, centeredLength);
            for (int k = 0; k < keptIndices.Count; k++)
            {
                int idx = keptIndices[k];
                float d = sampleDists[idx];
                nodes.Add(new RoadProfileNode(
                    d * invTotal,
                    leftW[idx],
                    rightW[idx],
                    divW[idx],
                    divH[idx],
                    elev[idx],
                    isFlyover[idx]));
            }

            // Explicitly emit RoadProfileNodes at (s_deckStart - 95m), s_deckStart, s_deckEnd, and (s_deckEnd + 95m)
            EmitExactFlyoverNode(nodes, sClimbStart, invTotal, sampleDists, leftW, rightW, divW, divH, 0.0f, true);
            EmitExactFlyoverNode(nodes, sDeckStart, invTotal, sampleDists, leftW, rightW, divW, divH, flyoverElev, true);
            EmitExactFlyoverNode(nodes, sDeckEnd, invTotal, sampleDists, leftW, rightW, divW, divH, flyoverElev, true);
            EmitExactFlyoverNode(nodes, sDescentEnd, invTotal, sampleDists, leftW, rightW, divW, divH, 0.0f, true);

            // Mirror t=0 Durgadi Circle ground state cleanly at t=0.9999f so wrap-around stays continuous & divider-free
            nodes.Add(new RoadProfileNode(
                0.9999f,
                leftW[0],
                rightW[0],
                divW[0],
                divH[0],
                0.0f,
                false));

            return nodes;
        }

        private static void EmitExactFlyoverNode(
            List<RoadProfileNode> nodes,
            float targetDist,
            float invTotal,
            float[] sampleDists,
            float[] leftW,
            float[] rightW,
            float[] divW,
            float[] divH,
            float exactElev,
            bool isFlyover)
        {
            int bestIdx = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < sampleDists.Length; i++)
            {
                float diff = Mathf.Abs(sampleDists[i] - targetDist);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bestIdx = i;
                }
            }

            float dW = Mathf.Max(0.45f, divW[bestIdx]);
            float dH = Mathf.Max(0.75f, divH[bestIdx]);
            nodes.Add(new RoadProfileNode(
                Mathf.Clamp01(targetDist * invTotal),
                leftW[bestIdx],
                rightW[bestIdx],
                dW,
                dH,
                exactElev,
                isFlyover));
        }

        private static void PopulateClosedRouteSpline(List<Vector2> pointsXZ, TrackCorridorConfigSO config, Spline spline)
        {
            spline.Clear();
            int count = pointsXZ.Count;
            float[] cumDist = new float[count + 1];
            for (int i = 0; i < count; i++)
            {
                cumDist[i + 1] = cumDist[i] + Vector2.Distance(pointsXZ[i], pointsXZ[(i + 1) % count]);
            }

            float polyLength = Mathf.Max(1f, cumDist[count]);
            for (int i = 0; i < count; i++)
            {
                float t = cumDist[i] / polyLength;
                float y = config.EvaluateElevationAtT(t);
                spline.Add(new BezierKnot(new float3(pointsXZ[i].x, y, pointsXZ[i].y)), TangentMode.AutoSmooth);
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
            float[] leftWidths = new float[sampleCount];
            float[] rightWidths = new float[sampleCount];
            float[] divWidths = new float[sampleCount];
            float[] divHeights = new float[sampleCount];
            byte[] sectorIds = new byte[sampleCount];
            bool[] isFlyoverFlags = new bool[sampleCount];

            minY = float.MaxValue;
            maxY = float.MinValue;

            for (int i = 0; i < sampleCount; i++)
            {
                float dist = i * BakedSplineAsset.SampleIntervalMeters;
                float t = totalLength > 0.001f ? dist / totalLength : 0f;
                float normT = spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                spline.Evaluate(normT, out float3 p3, out float3 t3, out float3 _);

                config.EvaluateProfileAtT(
                    t,
                    out float leftW,
                    out float rightW,
                    out float divW,
                    out float divH,
                    out float elev,
                    out bool isFly);

                Vector3 pos = new Vector3(p3.x, isFly ? elev : 0.0f, p3.z);

                Vector3 tan = new Vector3(t3.x, t3.y, t3.z);
                tan = tan.sqrMagnitude > 0.00001f ? tan.normalized : Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, tan);
                right = right.sqrMagnitude > 0.00001f ? right.normalized : Vector3.right;

                positions[i] = pos;
                tangents[i] = tan;
                rights[i] = right;
                leftWidths[i] = leftW;
                rightWidths[i] = rightW;
                divWidths[i] = divW;
                divHeights[i] = divH;
                isFlyoverFlags[i] = isFly;
                widths[i] = leftW + divW + rightW;
                sectorIds[i] = config.EvaluateSectorAtT(t);

                if (pos.y < minY) minY = pos.y;
                if (pos.y > maxY) maxY = pos.y;
            }

            // Cut main road center dividers cleanly at least (PlazaRadius + 4.0m) around EVERY configured Chowk
            if (config.Chowks != null && config.Chowks.Count > 0)
            {
                double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
                Vector2[] chowkCenters = new Vector2[config.Chowks.Count];
                float[] chowkCutRadiiSq = new float[config.Chowks.Count];

                for (int c = 0; c < config.Chowks.Count; c++)
                {
                    ChowkConfig ch = config.Chowks[c];
                    Vector2 cXZ;
                    if (Math.Abs(ch.Latitude) > 0.0001 || Math.Abs(ch.Longitude) > 0.0001)
                    {
                        cXZ = new Vector2(
                            (float)((ch.Longitude - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale),
                            (float)((ch.Latitude - config.OriginLatitude) * 111132.0 * config.TrackScale));
                    }
                    else
                    {
                        int nearIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Repeat(ch.NormalizedT, 1f) * (sampleCount - 1)), 0, sampleCount - 1);
                        cXZ = new Vector2(positions[nearIdx].x, positions[nearIdx].z);
                    }

                    chowkCenters[c] = cXZ;
                    bool isDurgadi = c == 0 || ch.Name.IndexOf("Durgadi", StringComparison.OrdinalIgnoreCase) >= 0;
                    float extraDivMargin = isDurgadi
                        ? (config.DurgadiLayout.SplitterNoseOffsetMeters + config.DurgadiLayout.TaperLengthMeters)
                        : KalyanRoadAndChowkBuilder.ChowkDividerClearMargin;
                    float cutR = ch.PlazaRadiusMeters + extraDivMargin;
                    chowkCutRadiiSq[c] = cutR * cutR;
                }

                for (int i = 0; i < sampleCount; i++)
                {
                    if (isFlyoverFlags[i]) continue;
                    Vector2 pXZ = new Vector2(positions[i].x, positions[i].z);
                    bool insideChowkCut = false;
                    for (int c = 0; c < chowkCenters.Length; c++)
                    {
                        if ((pXZ - chowkCenters[c]).sqrMagnitude <= chowkCutRadiiSq[c])
                        {
                            insideChowkCut = true;
                            break;
                        }
                    }

                    if (insideChowkCut)
                    {
                        float halfRemoved = divWidths[i] * 0.5f;
                        leftWidths[i] += halfRemoved;
                        rightWidths[i] += halfRemoved;
                        divWidths[i] = 0f;
                        divHeights[i] = 0f;
                    }
                }
            }

            // Apply Option A divider heights cleanly across the loop
            for (int i = 0; i < sampleCount; i++)
            {
                if (divWidths[i] <= DividerMinActiveWidth)
                {
                    divWidths[i] = 0f;
                    divHeights[i] = 0f;
                }
                else if (isFlyoverFlags[i])
                {
                    divHeights[i] = Mathf.Max(0.85f, divHeights[i]);
                }
                else if (divWidths[i] <= KalyanRoadAndChowkBuilder.SmallDividerMaxWidth)
                {
                    divHeights[i] = KalyanRoadAndChowkBuilder.SmallDividerHeight;
                }
                else
                {
                    divHeights[i] = Mathf.Clamp(divHeights[i], 0.45f, 0.55f);
                }

                widths[i] = leftWidths[i] + divWidths[i] + rightWidths[i];
            }

            maxSlopeDeg = 0f;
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
                new float[] { BakedSplineAsset.LeftSlowRatio, BakedSplineAsset.RightFastRatio },
                leftWidths,
                rightWidths,
                divWidths,
                divHeights,
                isFlyoverFlags);
        }

        private static void BuildMainRoadCurbsAndFlyover(
            Transform trackRoot,
            BakedSplineAsset baked,
            TrackCorridorConfigSO corridorConfig,
            PaletteSet palette,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<JunctionOpening> junctionOpenings,
            out int flippedRoadTris)
        {
            float totalLength = baked.TotalLength;
            int sliceCount = Mathf.Max(24, Mathf.CeilToInt(totalLength / RoadSliceStepMeters));

            Vector3[] centers = new Vector3[sliceCount];
            Vector3[] tangents = new Vector3[sliceCount];
            Vector3[] rights = new Vector3[sliceCount];
            float[] leftWidths = new float[sliceCount];
            float[] rightWidths = new float[sliceCount];
            float[] divWidths = new float[sliceCount];
            float[] divHeights = new float[sliceCount];
            bool[] isFlyover = new bool[sliceCount];
            float[] dists = new float[sliceCount];

            float[] offLeftOuterRoad = new float[sliceCount];
            float[] offLeftInnerDiv = new float[sliceCount];
            float[] offRightInnerDiv = new float[sliceCount];
            float[] offRightOuterRoad = new float[sliceCount];
            float[] offLeftCurbInner = new float[sliceCount];
            float[] offRightCurbInner = new float[sliceCount];

            const float curbUnderlap = 0.25f;
            for (int i = 0; i < sliceCount; i++)
            {
                float d = (i / (float)sliceCount) * totalLength;
                dists[i] = d;
                baked.EvaluateCorridorAtDistance(
                    d,
                    out centers[i],
                    out tangents[i],
                    out rights[i],
                    out leftWidths[i],
                    out rightWidths[i],
                    out divWidths[i],
                    out divHeights[i]);

                int nearIdx = Mathf.Clamp(Mathf.RoundToInt(d / BakedSplineAsset.SampleIntervalMeters), 0, Mathf.Max(0, baked.SampleCount - 1));
                isFlyover[i] = baked.IsSampleFlyover(nearIdx);

                float halfDiv = divWidths[i] * 0.5f;
                float leftExtent = halfDiv + leftWidths[i];
                float rightExtent = halfDiv + rightWidths[i];

                offLeftOuterRoad[i] = -(leftExtent + curbUnderlap);
                offRightOuterRoad[i] = +(rightExtent + curbUnderlap);
                offLeftInnerDiv[i] = -halfDiv;
                offRightInnerDiv[i] = +halfDiv;
                offLeftCurbInner[i] = -leftExtent;
                offRightCurbInner[i] = +rightExtent;
            }

            // (a) Main Asphalt Surface (KalyanMainRoad.asset)
            Vector3[] leftOuterCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, offLeftOuterRoad);
            Vector3[] rightOuterCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, offRightOuterRoad);
            Vector3[] leftInnerCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, offLeftInnerDiv);
            Vector3[] rightInnerCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, offRightInnerDiv);

            Mesh roadMesh = BuildRoadRibbonMesh(
                leftOuterCurve,
                leftInnerCurve,
                rightInnerCurve,
                rightOuterCurve,
                divWidths,
                dists,
                sliceCount,
                totalLength,
                out flippedRoadTris);
            AssetDatabase.CreateAsset(roadMesh, MainRoadMeshPath);
            Mesh savedRoadMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MainRoadMeshPath);

            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            if (trackRoadLayer < 0) trackRoadLayer = 0;

            GameObject roadObj = new GameObject("RoadSurface");
            roadObj.transform.SetParent(trackRoot, false);
            roadObj.layer = trackRoadLayer;
            roadObj.isStatic = true;

            MeshFilter roadMf = roadObj.AddComponent<MeshFilter>();
            roadMf.sharedMesh = savedRoadMesh;

            MeshRenderer roadMr = roadObj.AddComponent<MeshRenderer>();
            roadMr.sharedMaterial = palette.RoadAsphalt;
            roadMr.shadowCastingMode = ShadowCastingMode.Off;

            MeshCollider roadCol = roadObj.AddComponent<MeshCollider>();
            roadCol.convex = false;
            roadCol.sharedMesh = savedRoadMesh;

            // (b) Option A Dividers: KalyanSmallDividers.asset (TrackRoad + MeshCollider) & KalyanSolidDividers.asset (Visual only, TrackWall BoxColliders)
            KalyanRoadAndChowkBuilder.BuildOptionADividerMeshes(
                trackRoot,
                centers,
                rights,
                divWidths,
                divHeights,
                isFlyover,
                dists,
                sliceCount,
                totalLength,
                palette.DividerCurb);

            // (c) Raised Curb Strips broken cleanly at Chowks & sub-road mouths (visual only, no collider)
            float durgadiCurbClearR = KalyanRoadAndChowkBuilder.GetDurgadiFilletClearRadius(corridorConfig, chowks);
            Mesh curbMesh = BuildCurbStripsMesh(
                centers, tangents, rights, offLeftCurbInner, offRightCurbInner, dists, sliceCount, totalLength, chowks, durgadiCurbClearR, junctionOpenings);
            AssetDatabase.CreateAsset(curbMesh, RoadCurbsMeshPath);
            Mesh savedCurbMesh = AssetDatabase.LoadAssetAtPath<Mesh>(RoadCurbsMeshPath);

            GameObject curbObj = new GameObject("RoadCurbs");
            curbObj.transform.SetParent(trackRoot, false);
            curbObj.isStatic = true;
            curbObj.AddComponent<MeshFilter>().sharedMesh = savedCurbMesh;
            MeshRenderer curbMr = curbObj.AddComponent<MeshRenderer>();
            curbMr.sharedMaterial = palette.RoadCurb;
            curbMr.shadowCastingMode = ShadowCastingMode.Off;

            // Flyover Parapets & Underside Deck Soffit where Elevation > 1.0m
            Mesh flyoverMesh = BuildFlyoverStructureMesh(
                centers, rights, offLeftCurbInner, offRightCurbInner, dists, sliceCount);
            AssetDatabase.CreateAsset(flyoverMesh, FlyoverStructMeshPath);
            Mesh savedFlyoverMesh = AssetDatabase.LoadAssetAtPath<Mesh>(FlyoverStructMeshPath);

            GameObject flyoverObj = new GameObject("FlyoverStructure");
            flyoverObj.transform.SetParent(trackRoot, false);
            flyoverObj.isStatic = true;
            flyoverObj.AddComponent<MeshFilter>().sharedMesh = savedFlyoverMesh;
            MeshRenderer flyMr = flyoverObj.AddComponent<MeshRenderer>();
            flyMr.sharedMaterial = palette.FlyoverConcrete;

            // Flyover Concrete Piers down to Y = 0 every 25m where Elevation > 1.0m
            BuildFlyoverPiers(trackRoot, baked, corridorConfig.PierSpacingMeters, palette.FlyoverConcrete);
        }

        private static Vector3[] BuildUnwrappedSignedOffsetCurve(
            Vector3[] centers,
            Vector3[] tangents,
            Vector3[] rights,
            float[] signedOffsets)
        {
            int n = centers.Length;
            Vector3[] pts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                pts[i] = centers[i] + rights[i] * signedOffsets[i];
            }

            // Detect and resolve any inner-bend cusps where consecutive vertices step backward against the spline tangent
            for (int pass = 0; pass < 5; pass++)
            {
                bool anyFixed = false;
                for (int i = 0; i < n; i++)
                {
                    int next = (i + 1) % n;
                    Vector2 fwd = new Vector2(tangents[i].x, tangents[i].z);
                    if (fwd.sqrMagnitude < 0.0001f) continue;
                    fwd.Normalize();

                    Vector2 delta = new Vector2(pts[next].x - pts[i].x, pts[next].z - pts[i].z);
                    if (Vector2.Dot(delta, fwd) < 0.12f)
                    {
                        int a = (i - 2 + n) % n;
                        int b = (i + 2) % n;
                        int safety = 0;
                        while (safety++ < 16)
                        {
                            int bNext = (b + 1) % n;
                            Vector2 fB = new Vector2(tangents[b].x, tangents[b].z).normalized;
                            Vector2 dB = new Vector2(pts[bNext].x - pts[b].x, pts[bNext].z - pts[b].z);
                            Vector2 span = new Vector2(pts[b].x - pts[a].x, pts[b].z - pts[a].z);
                            Vector2 avgTan = (new Vector2(tangents[a].x, tangents[a].z).normalized + fB).normalized;
                            if (Vector2.Dot(dB, fB) > 0.15f && Vector2.Dot(span, avgTan) > 0.25f)
                            {
                                break;
                            }
                            b = bNext;
                        }

                        int spanCount = (b - a + n) % n;
                        if (spanCount >= 2 && spanCount < n / 4)
                        {
                            int aPrev = (a - 1 + n) % n;
                            int bNext = (b + 1) % n;
                            Vector2 pA = new Vector2(pts[a].x, pts[a].z);
                            Vector2 dirA = (pA - new Vector2(pts[aPrev].x, pts[aPrev].z)).normalized;
                            Vector2 pB = new Vector2(pts[b].x, pts[b].z);
                            Vector2 dirB = (new Vector2(pts[bNext].x, pts[bNext].z) - pB).normalized;
                            Vector2 spanDir = (pB - pA).normalized;

                            Vector2 miter = Vector2.zero;
                            bool useMiter = pass < 3
                                            && TryIntersectRays2D(pA, dirA, pB, dirB, out float tA, out float tB, out miter)
                                            && tA > 0f && tA < 25f && tB < 0f && tB > -25f
                                            && Vector2.Dot(miter - pA, spanDir) > 0.05f
                                            && Vector2.Dot(pB - miter, spanDir) > 0.05f;

                            for (int k = 1; k < spanCount; k++)
                            {
                                int idx = (a + k) % n;
                                float u = k / (float)spanCount;
                                float y = Mathf.Lerp(pts[a].y, pts[b].y, u);
                                Vector2 xz = useMiter
                                    ? (u <= 0.5f ? Vector2.Lerp(pA, miter, u * 2f) : Vector2.Lerp(miter, pB, (u - 0.5f) * 2f))
                                    : Vector2.Lerp(pA, pB, u);
                                pts[idx] = new Vector3(xz.x, y, xz.y);
                            }

                            anyFixed = true;
                        }
                    }
                }

                if (!anyFixed) break;
            }

            return pts;
        }

        private static bool TryIntersectRays2D(
            Vector2 p1, Vector2 d1,
            Vector2 p2, Vector2 d2,
            out float t1, out float t2, out Vector2 hit)
        {
            float det = d1.x * (-d2.y) - d1.y * (-d2.x);
            if (Mathf.Abs(det) < 0.02f)
            {
                t1 = 0f;
                t2 = 0f;
                hit = Vector2.zero;
                return false;
            }

            Vector2 rhs = p2 - p1;
            t1 = (rhs.x * (-d2.y) - rhs.y * (-d2.x)) / det;
            t2 = (d1.x * rhs.y - d1.y * rhs.x) / det;
            hit = p1 + d1 * t1;
            return true;
        }

        private static Mesh BuildRoadRibbonMesh(
            Vector3[] leftOuterEdge,
            Vector3[] leftInnerEdge,
            Vector3[] rightInnerEdge,
            Vector3[] rightOuterEdge,
            float[] divWidths,
            float[] dists,
            int sliceCount,
            float totalLength,
            out int flippedTris)
        {
            Mesh mesh = new Mesh { name = "KalyanMainRoad" };
            int ringVertSlices = sliceCount + 1;
            const int vertsPerRing = 6; // vLO, vLI, vMedL, vMedR, vRI, vRO
            Vector3[] verts = new Vector3[ringVertSlices * vertsPerRing];
            Vector2[] uvs = new Vector2[ringVertSlices * vertsPerRing];
            List<int> tris = new List<int>(sliceCount * 18);

            float vScale = totalLength > 1f ? Mathf.Max(1f, Mathf.Round(totalLength * 0.1f)) / totalLength : 0.1f;

            for (int i = 0; i < ringVertSlices; i++)
            {
                int src = i < sliceCount ? i : 0;
                float d = i < sliceCount ? dists[i] : totalLength;
                float v = d * vScale;
                int b = i * vertsPerRing;

                verts[b + 0] = leftOuterEdge[src];
                verts[b + 1] = leftInnerEdge[src];
                verts[b + 2] = leftInnerEdge[src];
                verts[b + 3] = rightInnerEdge[src];
                verts[b + 4] = rightInnerEdge[src];
                verts[b + 5] = rightOuterEdge[src];

                // Per-carriageway [0..1] UVs keep 2-lane dashed markings centered on each carriageway as widths vary!
                uvs[b + 0] = new Vector2(0f, v);
                uvs[b + 1] = new Vector2(1f, v);
                uvs[b + 2] = new Vector2(0.22f, v); // Solid asphalt strip for median/chowk gap
                uvs[b + 3] = new Vector2(0.22f, v);
                uvs[b + 4] = new Vector2(0f, v);
                uvs[b + 5] = new Vector2(1f, v);
            }

            flippedTris = 0;
            for (int i = 0; i < sliceCount; i++)
            {
                int next = i + 1;
                int srcNext = next < sliceCount ? next : 0;
                int b0 = i * vertsPerRing;
                int b1 = next * vertsPerRing;

                // Left carriageway quad
                EmitRibbonQuadCheckUp(verts, tris, b0 + 0, b1 + 0, b1 + 1, b0 + 1, ref flippedTris);

                // Center median/gap strip (avoid zero-area degenerate triangles at chowk 0m endpoints)
                bool hasMed0 = divWidths[i] > 0.02f;
                bool hasMed1 = divWidths[srcNext] > 0.02f;
                if (hasMed0 && hasMed1)
                {
                    EmitRibbonQuadCheckUp(verts, tris, b0 + 2, b1 + 2, b1 + 3, b0 + 3, ref flippedTris);
                }
                else if (!hasMed0 && hasMed1)
                {
                    EmitRibbonTriCheckUp(verts, tris, b0 + 2, b1 + 2, b1 + 3, ref flippedTris);
                }
                else if (hasMed0)
                {
                    EmitRibbonTriCheckUp(verts, tris, b0 + 2, b1 + 2, b0 + 3, ref flippedTris);
                }

                // Right carriageway quad
                EmitRibbonQuadCheckUp(verts, tris, b0 + 4, b1 + 4, b1 + 5, b0 + 5, ref flippedTris);
            }

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateNormals();

            // Weld start/finish seam normals smoothly across all 6 ring slots
            Vector3[] norms = mesh.normals;
            if (norms != null && norms.Length == ringVertSlices * vertsPerRing)
            {
                int lastBase = sliceCount * vertsPerRing;
                for (int k = 0; k < vertsPerRing; k++)
                {
                    Vector3 avg = (norms[k] + norms[lastBase + k]).normalized;
                    norms[k] = avg;
                    norms[lastBase + k] = avg;
                }
                mesh.normals = norms;
            }

            mesh.RecalculateBounds();
            return mesh;
        }

        private static void EmitRibbonQuadCheckUp(
            Vector3[] verts,
            List<int> tris,
            int v0L,
            int v1L,
            int v1R,
            int v0R,
            ref int flippedTris)
        {
            tris.Add(v0L); tris.Add(v1L); tris.Add(v1R);
            tris.Add(v0L); tris.Add(v1R); tris.Add(v0R);

            Vector3 n1 = Vector3.Cross(verts[v1L] - verts[v0L], verts[v1R] - verts[v0L]);
            Vector3 n2 = Vector3.Cross(verts[v1R] - verts[v0L], verts[v0R] - verts[v0L]);
            if (n1.y <= 0f) flippedTris++;
            if (n2.y <= 0f) flippedTris++;
        }

        private static void EmitRibbonTriCheckUp(
            Vector3[] verts,
            List<int> tris,
            int a,
            int b,
            int c,
            ref int flippedTris)
        {
            tris.Add(a); tris.Add(b); tris.Add(c);
            Vector3 n = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (n.y <= 0f) flippedTris++;
        }

        private static Mesh BuildCurbStripsMesh(
            Vector3[] centers,
            Vector3[] tangents,
            Vector3[] rights,
            float[] leftSignedOffsets,
            float[] rightSignedOffsets,
            float[] dists,
            int sliceCount,
            float totalLength,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            float durgadiCurbClearR,
            List<JunctionOpening> junctionOpenings)
        {
            const float curbWidth = 0.5f;
            const float curbTopY = 0.28f;
            const float curbBottomY = -0.30f;

            float vScale = totalLength > 1f ? Mathf.Max(1f, Mathf.Round(totalLength * 0.2f)) / totalLength : 0.2f;

            List<Vector3> verts = new List<Vector3>(sliceCount * 16);
            List<Vector2> uvs = new List<Vector2>(sliceCount * 16);
            List<int> tris = new List<int>(sliceCount * 36);

            for (int side = -1; side <= 1; side += 2)
            {
                float[] baseOffs = side < 0 ? leftSignedOffsets : rightSignedOffsets;
                float[] outerOffs = new float[sliceCount];
                for (int i = 0; i < sliceCount; i++)
                {
                    outerOffs[i] = baseOffs[i] + side * curbWidth;
                }

                Vector3[] innerCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, baseOffs);
                Vector3[] outerCurve = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, outerOffs);

                bool[] activeSeg = new bool[sliceCount];
                for (int i = 0; i < sliceCount; i++)
                {
                    int next = (i + 1) % sliceCount;
                    float sliceMidDist = ((i + 0.5f) / sliceCount) * totalLength;
                    Vector2 midIn = new Vector2((innerCurve[i].x + innerCurve[next].x) * 0.5f, (innerCurve[i].z + innerCurve[next].z) * 0.5f);
                    Vector2 midOut = new Vector2((outerCurve[i].x + outerCurve[next].x) * 0.5f, (outerCurve[i].z + outerCurve[next].z) * 0.5f);

                    bool inChowk =
                        KalyanRoadAndChowkBuilder.IsPointInsideAnyChowkOrDurgadiFillet(midIn, chowks, KalyanRoadAndChowkBuilder.ChowkFootpathClearMargin, durgadiCurbClearR) ||
                        KalyanRoadAndChowkBuilder.IsPointInsideAnyChowkOrDurgadiFillet(midOut, chowks, KalyanRoadAndChowkBuilder.ChowkFootpathClearMargin, durgadiCurbClearR);
                    bool inJunction = centers[i].y < SubRoadFlyoverThresholdY &&
                                      IsInsideJunctionOpening(sliceMidDist, side, totalLen: totalLength, junctionOpenings, 0f);
                    activeSeg[i] = !inChowk && !inJunction;
                }

                for (int i = 0; i < sliceCount; i++)
                {
                    if (!activeSeg[i]) continue;
                    int next = (i + 1) % sliceCount;
                    int prev = (i - 1 + sliceCount) % sliceCount;
                    int next2 = (next + 1) % sliceCount;

                    Vector3 in0 = innerCurve[i];
                    Vector3 out0 = outerCurve[i];
                    Vector3 in1 = innerCurve[next];
                    Vector3 out1 = outerCurve[next];

                    float v0 = dists[i] * vScale;
                    float v1 = (next == 0 ? totalLength : dists[next]) * vScale;

                    int b = verts.Count;
                    verts.Add(in0 + Vector3.up * curbBottomY);  // 0
                    verts.Add(in0 + Vector3.up * curbTopY);     // 1
                    verts.Add(out0 + Vector3.up * curbTopY);    // 2
                    verts.Add(out0 + Vector3.up * curbBottomY); // 3
                    verts.Add(in1 + Vector3.up * curbBottomY);  // 4
                    verts.Add(in1 + Vector3.up * curbTopY);     // 5
                    verts.Add(out1 + Vector3.up * curbTopY);    // 6
                    verts.Add(out1 + Vector3.up * curbBottomY); // 7

                    uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(0.35f, v0)); uvs.Add(new Vector2(0.70f, v0)); uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(0.35f, v1)); uvs.Add(new Vector2(0.70f, v1)); uvs.Add(new Vector2(1f, v1));

                    if (side < 0)
                    {
                        AddQuad(tris, b + 1, b + 5, b + 4, b + 0);
                        AddQuad(tris, b + 2, b + 6, b + 5, b + 1);
                        AddQuad(tris, b + 3, b + 7, b + 6, b + 2);
                        if (!activeSeg[prev]) AddQuad(tris, b + 0, b + 3, b + 2, b + 1);
                        if (!activeSeg[next]) AddQuad(tris, b + 4, b + 5, b + 6, b + 7);
                    }
                    else
                    {
                        AddQuad(tris, b + 0, b + 4, b + 5, b + 1);
                        AddQuad(tris, b + 1, b + 5, b + 6, b + 2);
                        AddQuad(tris, b + 2, b + 6, b + 7, b + 3);
                        if (!activeSeg[prev]) AddQuad(tris, b + 0, b + 1, b + 2, b + 3);
                        if (!activeSeg[next]) AddQuad(tris, b + 4, b + 7, b + 6, b + 5);
                    }
                }
            }

            Mesh mesh = new Mesh { name = "KalyanRoadCurbs" };
            if (verts.Count > 60000) mesh.indexFormat = IndexFormat.UInt32;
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
            float[] leftOuterSignedOffsets,
            float[] rightOuterSignedOffsets,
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

            bool[] elevated = new bool[sliceCount];
            for (int i = 0; i < sliceCount; i++)
            {
                elevated[i] = centers[i].y > FlyoverThresholdY;
            }

            for (int i = 0; i < sliceCount; i++)
            {
                int next = (i + 1) % sliceCount;
                if (!elevated[i] && !elevated[next]) continue;

                float halfL0 = Mathf.Abs(leftOuterSignedOffsets[i]);
                float halfR0 = Mathf.Abs(rightOuterSignedOffsets[i]);
                float halfL1 = Mathf.Abs(leftOuterSignedOffsets[next]);
                float halfR1 = Mathf.Abs(rightOuterSignedOffsets[next]);
                Vector3 c0 = centers[i];
                Vector3 c1 = centers[next];
                Vector3 r0 = rights[i];
                Vector3 r1 = rights[next];
                float v0 = dists[i] * 0.1f;
                float v1 = dists[next] * 0.1f;

                for (int side = -1; side <= 1; side += 2)
                {
                    float e0 = side < 0 ? halfL0 : halfR0;
                    float e1 = side < 0 ? halfL1 : halfR1;
                    float inOff0 = side * (e0 + parapetInnerOffset);
                    float outOff0 = side * (e0 + parapetInnerOffset + parapetWidth);
                    float inOff1 = side * (e1 + parapetInnerOffset);
                    float outOff1 = side * (e1 + parapetInnerOffset + parapetWidth);

                    Vector3 p0InBot = c0 + r0 * inOff0 - Vector3.up * deckThickness;
                    Vector3 p0InTop = c0 + r0 * inOff0 + Vector3.up * parapetHeight;
                    Vector3 p0OutTop = c0 + r0 * outOff0 + Vector3.up * parapetHeight;
                    Vector3 p0OutBot = c0 + r0 * outOff0 - Vector3.up * deckThickness;

                    Vector3 p1InBot = c1 + r1 * inOff1 - Vector3.up * deckThickness;
                    Vector3 p1InTop = c1 + r1 * inOff1 + Vector3.up * parapetHeight;
                    Vector3 p1OutTop = c1 + r1 * outOff1 + Vector3.up * parapetHeight;
                    Vector3 p1OutBot = c1 + r1 * outOff1 - Vector3.up * deckThickness;

                    int vStart = verts.Count;
                    verts.Add(p0InBot); verts.Add(p0InTop); verts.Add(p0OutTop); verts.Add(p0OutBot);
                    verts.Add(p1InBot); verts.Add(p1InTop); verts.Add(p1OutTop); verts.Add(p1OutBot);

                    uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(0.5f, v0)); uvs.Add(new Vector2(0.8f, v0)); uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(0.5f, v1)); uvs.Add(new Vector2(0.8f, v1)); uvs.Add(new Vector2(1f, v1));

                    if (side < 0)
                    {
                        AddQuad(tris, vStart + 1, vStart + 5, vStart + 4, vStart + 0);
                        AddQuad(tris, vStart + 2, vStart + 6, vStart + 5, vStart + 1);
                        AddQuad(tris, vStart + 3, vStart + 7, vStart + 6, vStart + 2);
                    }
                    else
                    {
                        AddQuad(tris, vStart + 0, vStart + 4, vStart + 5, vStart + 1);
                        AddQuad(tris, vStart + 1, vStart + 5, vStart + 6, vStart + 2);
                        AddQuad(tris, vStart + 2, vStart + 6, vStart + 7, vStart + 3);
                    }
                }

                float deckL0 = halfL0 + parapetInnerOffset + parapetWidth;
                float deckR0 = halfR0 + parapetInnerOffset + parapetWidth;
                float deckL1 = halfL1 + parapetInnerOffset + parapetWidth;
                float deckR1 = halfR1 + parapetInnerOffset + parapetWidth;
                int sStart = verts.Count;
                verts.Add(c0 - r0 * deckL0 - Vector3.up * deckThickness);
                verts.Add(c0 + r0 * deckR0 - Vector3.up * deckThickness);
                verts.Add(c1 - r1 * deckL1 - Vector3.up * deckThickness);
                verts.Add(c1 + r1 * deckR1 - Vector3.up * deckThickness);

                uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(1f, v0));
                uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(1f, v1));
                AddQuad(tris, sStart + 0, sStart + 1, sStart + 3, sStart + 2);
            }

            Mesh mesh = new Mesh { name = "KalyanFlyoverStructure" };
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

        private static void BuildFlyoverPiers(Transform trackRoot, BakedSplineAsset baked, float spacingMeters, Material pierMat)
        {
            float totalLength = baked.TotalLength;
            float step = Mathf.Max(10f, spacingMeters);

            List<CombineInstance> pierParts = new List<CombineInstance>(128);
            List<Mesh> tempMeshes = new List<Mesh>(128);

            for (float d = 0f; d < totalLength; d += step)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out _, out float width);
                if (pos.y <= FlyoverThresholdY) continue;

                Vector3 flatFwd = new Vector3(tan.x, 0f, tan.z);
                Quaternion rot = flatFwd.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up)
                    : Quaternion.identity;

                float deckBottom = Mathf.Max(0.25f, pos.y - 0.65f);

                Mesh capMesh = BuildTransformedBoxMesh(
                    new Vector3(pos.x, Mathf.Max(0.25f, pos.y - 0.9f), pos.z),
                    rot,
                    new Vector3(width * 0.65f, 0.85f, 2.0f));
                pierParts.Add(new CombineInstance { mesh = capMesh, transform = Matrix4x4.identity });
                tempMeshes.Add(capMesh);

                // Column extends slightly below Y = 0 (-0.10m) so it seats solidly into GroundPlane
                float colHeight = deckBottom + 0.10f;
                Mesh colMesh = BuildTransformedBoxMesh(
                    new Vector3(pos.x, (deckBottom - 0.10f) * 0.5f, pos.z),
                    rot,
                    new Vector3(2.2f, colHeight, 1.9f));
                pierParts.Add(new CombineInstance { mesh = colMesh, transform = Matrix4x4.identity });
                tempMeshes.Add(colMesh);
            }

            if (pierParts.Count == 0) return;

            Mesh combinedPiers = new Mesh { name = "KalyanFlyoverPiers" };
            combinedPiers.CombineMeshes(pierParts.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combinedPiers.RecalculateBounds();
            AssetDatabase.CreateAsset(combinedPiers, FlyoverPiersMeshPath);
            Mesh savedPiers = AssetDatabase.LoadAssetAtPath<Mesh>(FlyoverPiersMeshPath);

            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }

            GameObject piersObj = new GameObject("FlyoverPiers");
            piersObj.transform.SetParent(trackRoot, false);
            piersObj.isStatic = true;
            piersObj.AddComponent<MeshFilter>().sharedMesh = savedPiers;
            MeshRenderer mr = piersObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = pierMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void CreateGroundPlane(TrackCorridorConfigSO config, Material groundMat)
        {
            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            float zMin = (float)((MapMinLat - config.OriginLatitude) * 111132.0 * config.TrackScale) - 700f;
            float zMax = (float)((MapMaxLat - config.OriginLatitude) * 111132.0 * config.TrackScale) + 450f;
            float xMin = (float)((MapMinLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale) - 550f;
            float xMax = (float)((MapMaxLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale) + 550f;

            Vector3 center = new Vector3((xMin + xMax) * 0.5f, GroundPlaneY, (zMin + zMax) * 0.5f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "GroundPlane";
            ground.layer = 0; // Default
            ground.isStatic = true;
            ground.transform.SetPositionAndRotation(center, Quaternion.Euler(90f, 0f, 0f));
            ground.transform.localScale = new Vector3(Mathf.Abs(xMax - xMin), Mathf.Abs(zMax - zMin), 1f);

            Collider col = ground.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            MeshRenderer mr = ground.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (groundMat != null) mr.sharedMaterial = groundMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private static void CreateEditorMapReference(TrackCorridorConfigSO config)
        {
            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            float zMin = (float)((MapMinLat - config.OriginLatitude) * 111132.0 * config.TrackScale);
            float zMax = (float)((MapMaxLat - config.OriginLatitude) * 111132.0 * config.TrackScale);
            float xMin = (float)((MapMinLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale);
            float xMax = (float)((MapMaxLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale);

            Vector3 center = new Vector3((xMin + xMax) * 0.5f, MapReferenceY, (zMin + zMax) * 0.5f);

            GameObject mapPlane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            mapPlane.name = "EditorOnly_MapReference";
            mapPlane.tag = "EditorOnly";
            mapPlane.transform.SetPositionAndRotation(center, Quaternion.Euler(90f, 0f, 0f));
            mapPlane.transform.localScale = new Vector3(Mathf.Abs(xMax - xMin), Mathf.Abs(zMax - zMin), 1f);

            Collider col = mapPlane.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            Material mapMat = AssetDatabase.LoadAssetAtPath<Material>(EditorMapMatPath);
            if (mapMat == null)
            {
                EnsureFolder("Assets/_Project/Art/Materials/EditorOnly");
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
                mapMat = new Material(unlit) { name = "Mat_EditorOnly_MapReference" };
                if (mapMat.HasProperty("_BaseColor")) mapMat.SetColor("_BaseColor", Color.white);
                AssetDatabase.CreateAsset(mapMat, EditorMapMatPath);
            }

            MeshRenderer mr = mapPlane.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mapMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private static int BuildTrackWalls(
            Transform trackRoot,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> subRoadMouths,
            List<JunctionOpening> junctionOpenings)
        {
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            GameObject wallsRoot = new GameObject("TrackWalls");
            wallsRoot.transform.SetParent(trackRoot, false);
            wallsRoot.isStatic = true;

            float totalLength = baked.TotalLength;
            int segCount = Mathf.Max(24, Mathf.CeilToInt(totalLength / TrackWallSegmentMeters));

            Vector3[] centers = new Vector3[segCount];
            Vector3[] tangents = new Vector3[segCount];
            Vector3[] rights = new Vector3[segCount];
            float[] leftOffsets = new float[segCount];
            float[] rightOffsets = new float[segCount];
            float halfThick = TrackWallThicknessMeters * 0.5f;

            for (int i = 0; i < segCount; i++)
            {
                float d = (i / (float)segCount) * totalLength;
                baked.EvaluateCorridorAtDistance(d, out centers[i], out tangents[i], out rights[i], out float leftW, out float rightW, out float divW, out _);
                float halfDiv = divW * 0.5f;
                leftOffsets[i] = -(halfDiv + leftW + halfThick);
                rightOffsets[i] = +(halfDiv + rightW + halfThick);
            }

            Vector3[] wallCenterL = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, leftOffsets);
            Vector3[] wallCenterR = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, rightOffsets);

            int created = 0;
            for (int i = 0; i < segCount; i++)
            {
                int next = (i + 1) % segCount;
                float segMidDist = ((i + 0.5f) / segCount) * totalLength;
                bool isGround = centers[i].y < SubRoadFlyoverThresholdY;

                Vector3 e0L = wallCenterL[i];
                Vector3 e1L = wallCenterL[next];
                if (!isGround || ClipWallSegmentOutsideChowks(ref e0L, ref e1L, chowks))
                {
                    Vector2 midLXZ = new Vector2((e0L.x + e1L.x) * 0.5f, (e0L.z + e1L.z) * 0.5f);
                    bool cutL = isGround && IsInsideMainMouthWallCutout(midLXZ, segMidDist, -1, totalLength, subRoadMouths, junctionOpenings);
                    if (!cutL && CreateWallBox(wallsRoot.transform, $"WallL_{i:0000}", e0L, e1L, trackWallLayer))
                    {
                        created++;
                    }
                }

                Vector3 e0R = wallCenterR[i];
                Vector3 e1R = wallCenterR[next];
                if (!isGround || ClipWallSegmentOutsideChowks(ref e0R, ref e1R, chowks))
                {
                    Vector2 midRXZ = new Vector2((e0R.x + e1R.x) * 0.5f, (e0R.z + e1R.z) * 0.5f);
                    bool cutR = isGround && IsInsideMainMouthWallCutout(midRXZ, segMidDist, +1, totalLength, subRoadMouths, junctionOpenings);
                    if (!cutR && CreateWallBox(wallsRoot.transform, $"WallR_{i:0000}", e0R, e1R, trackWallLayer))
                    {
                        created++;
                    }
                }
            }

            return created;
        }

        private static bool ClipWallSegmentOutsideChowks(
            ref Vector3 e0,
            ref Vector3 e1,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks)
        {
            if (chowks == null || chowks.Count == 0) return true;

            for (int c = 0; c < chowks.Count; c++)
            {
                KalyanRoadAndChowkBuilder.ResolvedChowk ch = chowks[c];
                float clipR = ch.PlazaRadius + 0.15f;
                float clipRSq = clipR * clipR;

                Vector2 p0 = new Vector2(e0.x, e0.z) - ch.CenterXZ;
                Vector2 p1 = new Vector2(e1.x, e1.z) - ch.CenterXZ;
                bool in0 = p0.sqrMagnitude < clipRSq;
                bool in1 = p1.sqrMagnitude < clipRSq;

                if (in0 && in1) return false;
                if (!in0 && !in1) continue;

                // One endpoint sits inside plaza while the other exits: snap inside endpoint strictly onto Chowk rim
                float lo = 0f;
                float hi = 1f;
                for (int iter = 0; iter < 12; iter++)
                {
                    float mid = (lo + hi) * 0.5f;
                    bool midInside = Vector2.LerpUnclamped(p0, p1, mid).sqrMagnitude < clipRSq;
                    if (in0)
                    {
                        if (midInside) lo = mid; else hi = mid;
                    }
                    else
                    {
                        if (midInside) hi = mid; else lo = mid;
                    }
                }

                float hitT = in0 ? hi : lo;
                Vector3 hitPt = Vector3.Lerp(e0, e1, hitT);
                if (in0) e0 = hitPt; else e1 = hitPt;
            }

            return true;
        }

        private static bool IsInsideMainMouthWallCutout(
            Vector2 wallMidXZ,
            float segMidDist,
            int sideSign,
            float totalLen,
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> mouths,
            List<JunctionOpening> junctionOpenings)
        {
            if (mouths != null)
            {
                for (int i = 0; i < mouths.Count; i++)
                {
                    KalyanRoadAndChowkBuilder.SubRoadMouth m = mouths[i];
                    if (m.IsChowkMouth || m.MainSide != sideSign) continue;

                    float clearR = m.RoadWidth * 0.42f;
                    if ((wallMidXZ - m.MouthXZ).sqrMagnitude <= clearR * clearR)
                    {
                        return true;
                    }
                }
            }

            return IsInsideJunctionOpening(segMidDist, sideSign, totalLen, junctionOpenings, -0.8f);
        }

        public static int BuildCenterDividerColliders(Transform trackRoot, BakedSplineAsset baked)
        {
            if (trackRoot == null || baked == null) return 0;

            Transform existing = trackRoot.Find("CenterDividerColliders");
            if (existing != null)
            {
                UnityEngine.Object.DestroyImmediate(existing.gameObject);
            }

            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            GameObject divRoot = new GameObject("CenterDividerColliders");
            divRoot.transform.SetParent(trackRoot, false);
            divRoot.isStatic = true;

            float totalLen = baked.TotalLength;
            const float step = 1.0f;
            const float maxMergedLen = 28.0f;
            const float maxSagitta = 0.12f;

            bool inRun = false;
            float runStartD = 0f;
            float runEndD = 0f;
            int created = 0;

            for (float d = 0f; d < totalLen; d += step)
            {
                float segStart = d;
                float segEnd = Mathf.Min(totalLen, d + step);
                float midD = (segStart + segEnd) * 0.5f;

                bool active = IsSolidDividerSample(baked, segStart) &&
                              IsSolidDividerSample(baked, midD) &&
                              IsSolidDividerSample(baked, segEnd);

                if (active)
                {
                    if (!inRun)
                    {
                        inRun = true;
                        runStartD = segStart;
                        runEndD = segEnd;
                    }
                    else
                    {
                        runEndD = segEnd;
                    }
                }
                else if (inRun)
                {
                    EmitConsolidatedDividerRun(divRoot.transform, baked, runStartD, runEndD, trackWallLayer, maxMergedLen, maxSagitta, ref created);
                    inRun = false;
                }
            }

            if (inRun)
            {
                EmitConsolidatedDividerRun(divRoot.transform, baked, runStartD, runEndD, trackWallLayer, maxMergedLen, maxSagitta, ref created);
            }

            return created;
        }

        private static bool IsSolidDividerSample(BakedSplineAsset baked, float dist)
        {
            baked.EvaluateCorridorAtDistance(dist, out Vector3 p, out _, out _, out _, out _, out float divW, out _);
            if (divW <= DividerMinActiveWidth) return false;
            int nearIdx = Mathf.Clamp(Mathf.RoundToInt(dist / BakedSplineAsset.SampleIntervalMeters), 0, Mathf.Max(0, baked.SampleCount - 1));
            bool isFly = baked.IsSampleFlyover(nearIdx) || p.y > 0.25f;
            return isFly || divW > KalyanRoadAndChowkBuilder.SmallDividerMaxWidth;
        }

        private static void EmitConsolidatedDividerRun(
            Transform parent,
            BakedSplineAsset baked,
            float runStartD,
            float runEndD,
            int layer,
            float maxMergedLen,
            float maxSagitta,
            ref int totalCreated)
        {
            float segStart = runStartD;
            float lastGood = runStartD;
            float cursor = Mathf.Min(runEndD, runStartD + 1.0f);

            while (cursor <= runEndD + 0.001f)
            {
                float testD = Mathf.Min(runEndD, cursor);
                baked.EvaluateCorridorAtDistance(segStart, out Vector3 p0, out _, out _, out _, out _, out float w0, out _);
                baked.EvaluateCorridorAtDistance(testD, out Vector3 p1, out _, out _, out _, out _, out float w1, out _);

                Vector3 chord = p1 - p0;
                float len = chord.magnitude;
                bool exceeded = len > maxMergedLen || Mathf.Abs(w1 - w0) > 0.35f;

                if (!exceeded && len > 0.5f)
                {
                    Vector3 dir = chord / len;
                    for (float sampleD = segStart + 1.5f; sampleD < testD - 0.5f; sampleD += 1.5f)
                    {
                        baked.EvaluateCorridorAtDistance(sampleD, out Vector3 pMid, out _, out _, out _, out _, out float wMid, out _);
                        Vector3 rel = pMid - p0;
                        float distFromLine = Vector3.Cross(rel, dir).magnitude;
                        if (distFromLine > maxSagitta || Mathf.Abs(wMid - w0) > 0.35f)
                        {
                            exceeded = true;
                            break;
                        }
                    }
                }

                if (exceeded && lastGood > segStart + 0.5f)
                {
                    CreateDividerBox(parent, totalCreated++, baked, segStart, lastGood, layer);
                    segStart = lastGood;
                    lastGood = testD;
                }
                else
                {
                    lastGood = testD;
                }

                if (testD >= runEndD - 0.001f) break;
                cursor += 2.0f;
            }

            if (runEndD > segStart + 0.4f)
            {
                CreateDividerBox(parent, totalCreated++, baked, segStart, runEndD, layer);
            }
        }

        private static void CreateDividerBox(
            Transform parent,
            int index,
            BakedSplineAsset baked,
            float d0,
            float d1,
            int layer)
        {
            baked.EvaluateCorridorAtDistance(d0, out Vector3 p0, out _, out _, out _, out _, out float divW0, out float divH0);
            baked.EvaluateCorridorAtDistance((d0 + d1) * 0.5f, out _, out _, out _, out _, out _, out float divWMid, out float divHMid);
            baked.EvaluateCorridorAtDistance(d1, out Vector3 p1, out _, out _, out _, out _, out float divW1, out float divH1);

            Vector3 chord = p1 - p0;
            float len = chord.magnitude;
            if (len < 0.25f) return;

            float minLocalDivW = Mathf.Min(divWMid, Mathf.Min(divW0, divW1));
            // Slightly inset by 0.08m on each side (0.16m total) for forgiving arcade grazing along solid medians & barriers
            float colWidth = Mathf.Max(0.15f, minLocalDivW - 0.16f);
            float colHeight = Mathf.Max(1.30f, Mathf.Max(divHMid, Mathf.Max(divH0, divH1)) + 0.70f);

            GameObject go = new GameObject($"DividerCol_{index:000}");
            go.transform.SetParent(parent, false);
            go.layer = layer;
            go.isStatic = true;

            Vector3 mid = (p0 + p1) * 0.5f + Vector3.up * (colHeight * 0.5f);
            go.transform.SetPositionAndRotation(mid, Quaternion.LookRotation(chord / len, Vector3.up));

            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.size = new Vector3(colWidth, colHeight, len + 0.35f);
            box.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
        }

        private static bool CreateWallBox(Transform parent, string name, Vector3 e0, Vector3 e1, int layer)
        {
            Vector3 chord = e1 - e0;
            float len = chord.magnitude;
            if (len < 0.05f) return false;

            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.layer = layer;
            go.isStatic = true;

            Vector3 mid = (e0 + e1) * 0.5f + Vector3.up * (TrackWallHeightMeters * 0.5f - 0.35f);
            go.transform.SetPositionAndRotation(mid, Quaternion.LookRotation(chord / len, Vector3.up));

            BoxCollider box = go.AddComponent<BoxCollider>();
            box.isTrigger = false;
            box.size = new Vector3(TrackWallThicknessMeters, TrackWallHeightMeters, len + 0.6f);
            box.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
            return true;
        }

        private static int BuildCheckpoints(Transform trackRoot, BakedSplineAsset baked, int checkpointCount)
        {
            int count = Mathf.Max(4, checkpointCount);
            int checkpointLayer = LayerMask.NameToLayer("Checkpoint");
            if (checkpointLayer < 0) checkpointLayer = 0;

            GameObject cpRoot = new GameObject("Checkpoints");
            cpRoot.transform.SetParent(trackRoot, false);

            float totalLength = baked.TotalLength;
            for (int i = 0; i < count; i++)
            {
                float dist = (i / (float)count) * totalLength;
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
                trigger.size = new Vector3(width + 2.0f, 6.0f, 3.0f);
            }

            return count;
        }

        private static List<KalyanRoadAndChowkBuilder.SubRoadStubData> ParseAndClipSubRoads(
            string path,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            out int skippedPrivateCount)
        {
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> stubs = new List<KalyanRoadAndChowkBuilder.SubRoadStubData>(256);
            skippedPrivateCount = 0;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return stubs;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            if (features == null) return stubs;

            List<Vector2> rawLine = new List<Vector2>(64);
            List<Vector2> subdivLine = new List<Vector2>(128);
            bool hasDurgadiExclusion = false;
            Vector2 durgadiCenterXZ = Vector2.zero;
            float durgadiExcludeR = Mathf.Max(185.0f, config.DurgadiLayout.DisableOsmSubRoadsRadiusMeters);
            if (chowks != null && chowks.Count > 0)
            {
                durgadiCenterXZ = chowks[0].CenterXZ;
                hasDurgadiExclusion = true;
            }
            else if (baked != null && baked.SampleCount > 0)
            {
                durgadiCenterXZ = new Vector2(baked.Positions[0].x, baked.Positions[0].z);
                hasDurgadiExclusion = true;
            }

            for (int f = 0; f < features.Count; f++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[f]);
                Dictionary<string, object> props = feat != null && feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat != null && feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (geom == null) continue;

                // Skip private apartment driveways, building passages, and sunken layer=-1 segments
                if (props != null)
                {
                    string access = GeoJsonMiniParser.GetString(props, "access");
                    string tunnel = GeoJsonMiniParser.GetString(props, "tunnel");
                    string layer = GeoJsonMiniParser.GetString(props, "layer");
                    if (string.Equals(access, "private", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tunnel, "building_passage", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(layer, "-1", StringComparison.OrdinalIgnoreCase))
                    {
                        skippedPrivateCount++;
                        continue;
                    }
                }

                string highway = GeoJsonMiniParser.GetString(props, "highway", "residential");
                int lanes = props != null ? GeoJsonMiniParser.ExtractFirstInt(GeoJsonMiniParser.GetString(props, "lanes"), 0) : 0;
                float explicitW = props != null && props.ContainsKey("width")
                    ? (float)GeoJsonMiniParser.GetDouble(props, "width", 0.0)
                    : 0f;
                float roadWidth = ResolveSubRoadWidth(highway, lanes, explicitW);
                string gType = GeoJsonMiniParser.GetString(geom, "type");

                if (string.Equals(gType, "LineString", StringComparison.OrdinalIgnoreCase))
                {
                    List<object> coords = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    ProcessSubRoadCoordList(coords, roadWidth, config, baked, chowks, hasDurgadiExclusion, durgadiCenterXZ, durgadiExcludeR, rawLine, subdivLine, stubs);
                }
                else if (string.Equals(gType, "MultiLineString", StringComparison.OrdinalIgnoreCase))
                {
                    List<object> lines = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (lines == null) continue;
                    for (int l = 0; l < lines.Count; l++)
                    {
                        List<object> coords = GeoJsonMiniParser.AsList(lines[l]);
                        ProcessSubRoadCoordList(coords, roadWidth, config, baked, chowks, hasDurgadiExclusion, durgadiCenterXZ, durgadiExcludeR, rawLine, subdivLine, stubs);
                    }
                }
            }

            return stubs;
        }

        private static float ResolveSubRoadWidth(string highway, int lanes, float explicitWidth)
        {
            if (explicitWidth >= 5.0f) return Mathf.Clamp(explicitWidth, 5.0f, 16.0f);
            if (lanes >= 4) return 12.0f;
            if (lanes == 3) return 10.5f;

            if (string.IsNullOrEmpty(highway)) return 6.0f;
            if (highway == "trunk" || highway == "primary" || highway.EndsWith("_link", StringComparison.Ordinal))
            {
                return 11.0f;
            }
            if (highway == "secondary" || highway == "tertiary")
            {
                return 8.5f;
            }
            if (highway == "footway" || highway == "path" || highway == "steps" || highway == "cycleway")
            {
                return 3.0f;
            }
            return 6.0f;
        }

        private static void ProcessSubRoadCoordList(
            List<object> coords,
            float roadWidth,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            bool hasDurgadiExclusion,
            Vector2 durgadiCenterXZ,
            float durgadiExcludeRadius,
            List<Vector2> rawLine,
            List<Vector2> subdivLine,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> stubs)
        {
            if (coords == null || coords.Count < 2) return;

            rawLine.Clear();
            for (int i = 0; i < coords.Count; i++)
            {
                if (GeoJsonMiniParser.TryReadCoordPair(coords[i], out double lon, out double lat))
                {
                    rawLine.Add(GpsToUnityXZ(lat, lon, config));
                }
            }

            if (rawLine.Count < 2) return;

            subdivLine.Clear();
            for (int i = 0; i < rawLine.Count - 1; i++)
            {
                Vector2 a = rawLine[i];
                Vector2 b = rawLine[i + 1];
                float len = Vector2.Distance(a, b);
                int steps = Mathf.Max(1, Mathf.CeilToInt(len / 3.0f));
                for (int s = 0; s < steps; s++)
                {
                    subdivLine.Add(Vector2.Lerp(a, b, s / (float)steps));
                }
            }
            subdivLine.Add(rawLine[rawLine.Count - 1]);

            List<Vector2> currentStubXZ = new List<Vector2>(32);
            for (int i = 0; i < subdivLine.Count - 1; i++)
            {
                Vector2 a = subdivLine[i];
                Vector2 b = subdivLine[i + 1];

                // Exclude ALL raw kalyan_roads.geojson segments within DisableOsmSubRoadsRadiusMeters (185m) of Durgadi Circle
                bool clipEndAtDurgadi = false;
                if (hasDurgadiExclusion)
                {
                    float dA = Vector2.Distance(a, durgadiCenterXZ);
                    float dB = Vector2.Distance(b, durgadiCenterXZ);
                    if (dA <= durgadiExcludeRadius + roadWidth * 0.5f && dB <= durgadiExcludeRadius + roadWidth * 0.5f)
                    {
                        FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                        continue;
                    }
                    float effExclude = durgadiExcludeRadius + roadWidth * 0.5f;
                    if (dA <= effExclude && dB > effExclude)
                    {
                        float u = (effExclude - dA) / Mathf.Max(0.01f, dB - dA);
                        a = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                        FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    }
                    else if (dB <= effExclude && dA > effExclude)
                    {
                        float u = (effExclude - dA) / Mathf.Max(0.01f, dB - dA);
                        b = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                        clipEndAtDurgadi = true;
                    }
                }

                int idxA = FindNearestSampleIndex(a, baked, out float distA);
                int idxB = FindNearestSampleIndex(b, baked, out float distB);

                if (distA > SubRoadSearchRadius && distB > SubRoadSearchRadius)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    continue;
                }

                Vector2 segDelta = b - a;
                float segLen = segDelta.magnitude;
                if (segLen < 0.20f) continue;

                float localHalfW = Mathf.Max(baked.RoadWidths[idxA], baked.RoadWidths[idxB]) * 0.5f;
                Vector3 rawTan = baked.Tangents[idxA];
                Vector2 mainTanXZ = new Vector2(rawTan.x, rawTan.z);
                mainTanXZ = mainTanXZ.sqrMagnitude > 0.0001f ? mainTanXZ.normalized : Vector2.up;
                Vector2 segDir = segDelta / segLen;

                bool onGroundMain = baked.Positions[idxA].y < SubRoadFlyoverThresholdY && baked.Positions[idxB].y < SubRoadFlyoverThresholdY;

                // Strip overlapping parallel main-road centerlines on ground level (keep under-flyover crossings intact!)
                if (onGroundMain &&
                    distA <= localHalfW + 1.5f &&
                    distB <= localHalfW + 1.5f &&
                    Mathf.Abs(Vector2.Dot(segDir, mainTanXZ)) > 0.78f)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    continue;
                }

                // Clip away segments deeply inside ANY Chowk Plaza center (allow 1.2m underlap under Plaza Y=+0.004m)
                bool aInChowkCore = KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(a, chowks, -1.2f);
                bool bInChowkCore = KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(b, chowks, -1.2f);
                if (aInChowkCore && bInChowkCore)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    continue;
                }

                // Clip away segments inside ground-level Main Road asphalt core (allow 0.9m underlap under Y=0.0m)
                float sideEdgeA = GetSideOuterExtent(baked, idxA, Vector2.Dot(a - new Vector2(baked.Positions[idxA].x, baked.Positions[idxA].z), new Vector2(baked.RightVectors[idxA].x, baked.RightVectors[idxA].z)) >= 0f ? 1 : -1);
                float sideEdgeB = GetSideOuterExtent(baked, idxB, Vector2.Dot(b - new Vector2(baked.Positions[idxB].x, baked.Positions[idxB].z), new Vector2(baked.RightVectors[idxB].x, baked.RightVectors[idxB].z)) >= 0f ? 1 : -1);
                bool aInMainCore = onGroundMain && distA <= sideEdgeA - 0.9f;
                bool bInMainCore = onGroundMain && distB <= sideEdgeB - 0.9f;
                if (aInMainCore && bInMainCore)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    continue;
                }

                if (distA > SubRoadClipRadius && distB > SubRoadClipRadius)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                    continue;
                }

                Vector2 clippedA = a;
                Vector2 clippedB = b;
                bool breaksAfterB = false;

                if (distA > SubRoadClipRadius && distB <= SubRoadClipRadius)
                {
                    float u = (distA - SubRoadClipRadius) / Mathf.Max(0.01f, distA - distB);
                    clippedA = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                }
                else if (distB > SubRoadClipRadius && distA <= SubRoadClipRadius)
                {
                    float u = (SubRoadClipRadius - distA) / Mathf.Max(0.01f, distB - distA);
                    clippedB = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                    breaksAfterB = true;
                }

                if (bInChowkCore && !aInChowkCore)
                {
                    breaksAfterB = true;
                }
                if (bInMainCore && !aInMainCore)
                {
                    breaksAfterB = true;
                }
                if ((aInChowkCore && !bInChowkCore) || (aInMainCore && !bInMainCore))
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                }

                if ((clippedB - clippedA).sqrMagnitude >= 0.04f)
                {
                    if (currentStubXZ.Count == 0)
                    {
                        currentStubXZ.Add(clippedA);
                    }
                    else if ((currentStubXZ[currentStubXZ.Count - 1] - clippedA).sqrMagnitude > 0.25f)
                    {
                        FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                        currentStubXZ.Add(clippedA);
                    }
                    currentStubXZ.Add(clippedB);
                }

                if (breaksAfterB || clipEndAtDurgadi)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
                }
            }

            FlushSubRoadStub(currentStubXZ, roadWidth, stubs);
        }

        private static void FlushSubRoadStub(
            List<Vector2> ptsXZ,
            float width,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> stubs)
        {
            if (ptsXZ.Count < 2)
            {
                ptsXZ.Clear();
                return;
            }

            float totalLen = 0f;
            for (int i = 0; i < ptsXZ.Count - 1; i++)
            {
                totalLen += Vector2.Distance(ptsXZ[i], ptsXZ[i + 1]);
            }

            if (totalLen < 2.0f)
            {
                ptsXZ.Clear();
                return;
            }

            List<Vector3> pts3D = new List<Vector3>(ptsXZ.Count);
            for (int i = 0; i < ptsXZ.Count; i++)
            {
                // Ground sub-roads & under-flyover roads strictly at Y = -0.005m (flush with 0.0m track & +0.004m plazas)
                pts3D.Add(new Vector3(ptsXZ[i].x, SubRoadY, ptsXZ[i].y));
            }

            stubs.Add(new KalyanRoadAndChowkBuilder.SubRoadStubData { Points3D = pts3D, Width = width });
            ptsXZ.Clear();
        }

        private static List<JunctionOpening> BuildJunctionOpeningsFromMouths(
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> mouths,
            BakedSplineAsset baked)
        {
            List<JunctionOpening> openings = new List<JunctionOpening>(mouths != null ? mouths.Count : 0);
            if (mouths == null) return openings;

            for (int i = 0; i < mouths.Count; i++)
            {
                KalyanRoadAndChowkBuilder.SubRoadMouth m = mouths[i];
                if (m.IsChowkMouth || m.MainSide == 0) continue;

                int idx = Mathf.Clamp(Mathf.RoundToInt(m.SplineDistance / BakedSplineAsset.SampleIntervalMeters), 0, Mathf.Max(0, baked.SampleCount - 1));
                Vector3 mainPos = baked.Positions[idx];
                Vector3 mainTan = baked.Tangents[idx];
                Vector3 mainRight = baked.RightVectors[idx];

                openings.Add(new JunctionOpening
                {
                    SplineDistance = m.SplineDistance,
                    Side = m.MainSide,
                    SubRoadWidth = m.RoadWidth,
                    OpeningWidth = m.MainProjectedOpening,
                    RoadHalfWidth = GetSideOuterExtent(baked, idx, m.MainSide),
                    RoadPos = mainPos,
                    RoadTangentXZ = new Vector2(mainTan.x, mainTan.z).normalized,
                    RoadRightXZ = new Vector2(mainRight.x, mainRight.z).normalized
                });
            }

            return openings;
        }

        private static void BuildFootpathsObject(
            BakedSplineAsset baked,
            TrackCorridorConfigSO corridorConfig,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<JunctionOpening> junctionOpenings,
            Material footpathMat)
        {
            float durgadiFilletClearR = KalyanRoadAndChowkBuilder.GetDurgadiFilletClearRadius(corridorConfig, chowks);
            float totalLen = baked.TotalLength;
            const float step = 4.0f;
            int sliceCount = Mathf.Max(24, Mathf.CeilToInt(totalLen / step));

            Vector3[] centers = new Vector3[sliceCount];
            Vector3[] tangents = new Vector3[sliceCount];
            Vector3[] rights = new Vector3[sliceCount];
            float[] leftInOff = new float[sliceCount];
            float[] leftOutOff = new float[sliceCount];
            float[] rightInOff = new float[sliceCount];
            float[] rightOutOff = new float[sliceCount];
            bool[] valid = new bool[sliceCount];

            for (int i = 0; i < sliceCount; i++)
            {
                float d = (i / (float)sliceCount) * totalLen;
                baked.EvaluateCorridorAtDistance(d, out centers[i], out tangents[i], out rights[i], out float leftW, out float rightW, out float divW, out _);
                valid[i] = centers[i].y <= FlyoverThresholdY;
                float halfDiv = divW * 0.5f;
                leftInOff[i] = -(halfDiv + leftW + CurbOuterAnchorOffset);
                leftOutOff[i] = -(halfDiv + leftW + FootpathOuterMargin);
                rightInOff[i] = +(halfDiv + rightW + CurbOuterAnchorOffset);
                rightOutOff[i] = +(halfDiv + rightW + FootpathOuterMargin);
            }

            Vector3[] leftIn = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, leftInOff);
            Vector3[] leftOut = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, leftOutOff);
            Vector3[] rightIn = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, rightInOff);
            Vector3[] rightOut = BuildUnwrappedSignedOffsetCurve(centers, tangents, rights, rightOutOff);

            List<Vector3> verts = new List<Vector3>(sliceCount * 16);
            List<Vector2> uvs = new List<Vector2>(sliceCount * 16);
            List<int> tris = new List<int>(sliceCount * 36);
            const float bottomY = -0.35f;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3[] curveIn = side < 0 ? leftIn : rightIn;
                Vector3[] curveOut = side < 0 ? leftOut : rightOut;

                bool[] activeSeg = new bool[sliceCount];
                for (int i = 0; i < sliceCount; i++)
                {
                    int next = (i + 1) % sliceCount;
                    if (!valid[i] || !valid[next])
                    {
                        activeSeg[i] = false;
                        continue;
                    }

                    float sliceMidDist = ((i + 0.5f) / sliceCount) * totalLen;
                    Vector2 inMidXZ = new Vector2((curveIn[i].x + curveIn[next].x) * 0.5f, (curveIn[i].z + curveIn[next].z) * 0.5f);
                    Vector2 outMidXZ = new Vector2((curveOut[i].x + curveOut[next].x) * 0.5f, (curveOut[i].z + curveOut[next].z) * 0.5f);

                    bool inChowk =
                        KalyanRoadAndChowkBuilder.IsPointInsideAnyChowkOrDurgadiFillet(inMidXZ, chowks, KalyanRoadAndChowkBuilder.ChowkFootpathClearMargin, durgadiFilletClearR) ||
                        KalyanRoadAndChowkBuilder.IsPointInsideAnyChowkOrDurgadiFillet(outMidXZ, chowks, KalyanRoadAndChowkBuilder.ChowkFootpathClearMargin, durgadiFilletClearR);
                    bool inJunction = IsInsideJunctionOpening(sliceMidDist, side, totalLen, junctionOpenings, 0f);
                    activeSeg[i] = !inChowk && !inJunction;
                }

                for (int i = 0; i < sliceCount; i++)
                {
                    if (!activeSeg[i]) continue;
                    int next = (i + 1) % sliceCount;
                    int prev = (i - 1 + sliceCount) % sliceCount;

                    float top0 = centers[i].y + FootpathHeightMeters;
                    float top1 = centers[next].y + FootpathHeightMeters;
                    float v0 = i * 0.25f;
                    float v1 = (i + 1) * 0.25f;

                    Vector3 in0 = curveIn[i];
                    Vector3 out0 = curveOut[i];
                    Vector3 in1 = curveIn[next];
                    Vector3 out1 = curveOut[next];

                    Vector3 p0InBot = new Vector3(in0.x, bottomY, in0.z);
                    Vector3 p0InTop = new Vector3(in0.x, top0, in0.z);
                    Vector3 p0OutTop = new Vector3(out0.x, top0, out0.z);
                    Vector3 p0OutBot = new Vector3(out0.x, bottomY, out0.z);

                    Vector3 p1InBot = new Vector3(in1.x, bottomY, in1.z);
                    Vector3 p1InTop = new Vector3(in1.x, top1, in1.z);
                    Vector3 p1OutTop = new Vector3(out1.x, top1, out1.z);
                    Vector3 p1OutBot = new Vector3(out1.x, bottomY, out1.z);

                    int b = verts.Count;
                    verts.Add(p0InBot); verts.Add(p0InTop); verts.Add(p0OutTop); verts.Add(p0OutBot);
                    verts.Add(p1InBot); verts.Add(p1InTop); verts.Add(p1OutTop); verts.Add(p1OutBot);

                    uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(0.15f, v0)); uvs.Add(new Vector2(0.85f, v0)); uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(0.15f, v1)); uvs.Add(new Vector2(0.85f, v1)); uvs.Add(new Vector2(1f, v1));

                    if (side < 0)
                    {
                        AddQuad(tris, b + 1, b + 5, b + 4, b + 0);
                        AddQuad(tris, b + 2, b + 6, b + 5, b + 1);
                        AddQuad(tris, b + 3, b + 7, b + 6, b + 2);
                        if (!activeSeg[prev]) AddQuad(tris, b + 0, b + 3, b + 2, b + 1);
                        if (!activeSeg[next]) AddQuad(tris, b + 4, b + 5, b + 6, b + 7);
                    }
                    else
                    {
                        AddQuad(tris, b + 0, b + 4, b + 5, b + 1);
                        AddQuad(tris, b + 1, b + 5, b + 6, b + 2);
                        AddQuad(tris, b + 2, b + 6, b + 7, b + 3);
                        if (!activeSeg[prev]) AddQuad(tris, b + 0, b + 1, b + 2, b + 3);
                        if (!activeSeg[next]) AddQuad(tris, b + 4, b + 7, b + 6, b + 5);
                    }
                }
            }

            if (verts.Count == 0) return;

            Mesh mesh = new Mesh { name = "KalyanFootpaths" };
            if (verts.Count > 60000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, FootpathsMeshPath);
            Mesh savedFootpaths = AssetDatabase.LoadAssetAtPath<Mesh>(FootpathsMeshPath);

            GameObject go = new GameObject("KalyanFootpaths");
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = savedFootpaths;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = footpathMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static List<NamedOsmPoi> ParseOsmFeatures(
            string path,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            List<OpenGroundZone> openGrounds,
            List<OsmPolygonRecord> osmParks,
            List<OsmPolygonRecord> osmBuildings)
        {
            List<NamedOsmPoi> pois = new List<NamedOsmPoi>(64);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return pois;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            if (features == null) return pois;

            for (int i = 0; i < features.Count; i++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[i]);
                Dictionary<string, object> props = feat != null && feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat != null && feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (props == null || geom == null) continue;

                string osmId = GeoJsonMiniParser.GetString(props, "@id");
                if (string.IsNullOrEmpty(osmId)) osmId = GeoJsonMiniParser.GetString(feat, "id", $"osm_{i}");

                string gType = GeoJsonMiniParser.GetString(geom, "type");
                string leisure = GeoJsonMiniParser.GetString(props, "leisure");
                string landuse = GeoJsonMiniParser.GetString(props, "landuse");
                string building = GeoJsonMiniParser.GetString(props, "building");

                bool isParkGround = string.Equals(leisure, "park", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(leisure, "garden", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(leisure, "recreation_ground", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(leisure, "pitch", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(leisure, "playground", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(landuse, "park", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(landuse, "grass", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(landuse, "recreation_ground", StringComparison.OrdinalIgnoreCase);

                bool isOpenGround = isParkGround ||
                                    string.Equals(leisure, "track", StringComparison.OrdinalIgnoreCase);

                Vector2 posXZ = Vector2.zero;
                float polyRadius = 15f;
                bool hasPos = false;

                if (string.Equals(gType, "Point", StringComparison.OrdinalIgnoreCase))
                {
                    if (GeoJsonMiniParser.TryReadCoordPair(geom["coordinates"], out double lon, out double lat))
                    {
                        posXZ = GpsToUnityXZ(lat, lon, config);
                        hasPos = true;
                    }
                }
                else if (string.Equals(gType, "Polygon", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(gType, "MultiPolygon", StringComparison.OrdinalIgnoreCase))
                {
                    // For multi-ring Polygons (courtyard holes like relation/5338551, relation/5341314, relation/5355598),
                    // read ONLY outer ring coordinates[0] so inner holes never corrupt triangulation or normals.
                    List<object> rings = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (string.Equals(gType, "MultiPolygon", StringComparison.OrdinalIgnoreCase) && rings != null && rings.Count > 0)
                    {
                        rings = GeoJsonMiniParser.AsList(rings[0]);
                    }

                    int ringCount = rings != null ? rings.Count : 0;
                    List<object> outer = (rings != null && rings.Count > 0) ? GeoJsonMiniParser.AsList(rings[0]) : null;
                    if (outer != null && outer.Count >= 3)
                    {
                        List<Vector2> outerXZ = new List<Vector2>(outer.Count);
                        for (int k = 0; k < outer.Count; k++)
                        {
                            if (GeoJsonMiniParser.TryReadCoordPair(outer[k], out double lon, out double lat))
                            {
                                outerXZ.Add(GpsToUnityXZ(lat, lon, config));
                            }
                        }

                        if (GeoJsonMiniParser.CleanAndOrientPolygonXZ(outerXZ, 0.25f))
                        {
                            Vector2 sum = Vector2.zero;
                            for (int k = 0; k < outerXZ.Count; k++) sum += outerXZ[k];
                            posXZ = sum / outerXZ.Count;
                            hasPos = true;

                            float maxSq = 0f;
                            for (int k = 0; k < outerXZ.Count; k++)
                            {
                                float sq = (outerXZ[k] - posXZ).sqrMagnitude;
                                if (sq > maxSq) maxSq = sq;
                            }
                            polyRadius = Mathf.Sqrt(maxSq);

                            string polyName = GeoJsonMiniParser.GetString(props, "name");
                            if (string.IsNullOrEmpty(polyName)) polyName = GeoJsonMiniParser.GetString(props, "name:en");

                            if (isParkGround)
                            {
                                osmParks?.Add(new OsmPolygonRecord
                                {
                                    OsmId = osmId,
                                    Name = polyName,
                                    OuterRingXZ = outerXZ,
                                    RingCount = ringCount,
                                    IsParkGround = true,
                                    HeightMeters = 0.02f,
                                    CenterXZ = posXZ,
                                    Radius = polyRadius
                                });
                            }
                            else if (!isOpenGround &&
                                     !string.IsNullOrEmpty(building) &&
                                     !string.Equals(building, "no", StringComparison.OrdinalIgnoreCase))
                            {
                                int levels = GeoJsonMiniParser.ExtractFirstInt(
                                    GeoJsonMiniParser.GetString(props, "building:levels"), 0);
                                float bHeight = levels > 0
                                    ? Mathf.Clamp(levels * 3.3f, 4.5f, 38.0f)
                                    : 7.2f + (Math.Abs(osmId.GetHashCode()) % 4) * 3.1f;

                                osmBuildings?.Add(new OsmPolygonRecord
                                {
                                    OsmId = osmId,
                                    Name = polyName,
                                    OuterRingXZ = outerXZ,
                                    RingCount = ringCount,
                                    IsParkGround = false,
                                    HeightMeters = bHeight,
                                    CenterXZ = posXZ,
                                    Radius = polyRadius
                                });
                            }
                        }
                    }
                }

                if (!hasPos) continue;
                if (isOpenGround)
                {
                    openGrounds.Add(new OpenGroundZone { CenterXZ = posXZ, Radius = polyRadius + 3.0f });
                }

                string name = GeoJsonMiniParser.GetString(props, "name");
                if (string.IsNullOrEmpty(name)) name = GeoJsonMiniParser.GetString(props, "name:en");
                if (!string.IsNullOrEmpty(name))
                {
                    FindNearestSampleIndex(posXZ, baked, out float dist);
                    if (dist <= config.CorridorRadiusMeters + 25.0f)
                    {
                        pois.Add(new NamedOsmPoi { Name = name, PosXZ = posXZ, Used = false });
                    }
                }
            }

            return pois;
        }

        private static List<LandmarkRecord> ParseLandmarksJson(string path, out List<LandmarkRecord> pinnedLandmarks)
        {
            List<LandmarkRecord> allRecords = new List<LandmarkRecord>(24);
            pinnedLandmarks = new List<LandmarkRecord>(24);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return allRecords;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> dict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> items = GeoJsonMiniParser.AsList(dict?["landmarks"]);
            if (items == null) return allRecords;

            List<string> unpinnedZeroEntries = new List<string>(16);

            for (int i = 0; i < items.Count; i++)
            {
                Dictionary<string, object> item = GeoJsonMiniParser.AsDict(items[i]);
                if (item == null) continue;

                string lmName = GeoJsonMiniParser.GetString(item, "name");
                double lat = GeoJsonMiniParser.GetDouble(item, "lat", 0.0);
                double lon = GeoJsonMiniParser.GetDouble(item, "lon", 0.0);

                LandmarkRecord rec = new LandmarkRecord
                {
                    Name = lmName,
                    Lat = lat,
                    Lon = lon,
                    Type = GeoJsonMiniParser.GetString(item, "type"),
                    Floors = GeoJsonMiniParser.GetInt(item, "floors", 3),
                    FacadeHex = GeoJsonMiniParser.GetString(item, "facadeHex", "#EAE0CC"),
                    SignHex = GeoJsonMiniParser.GetString(item, "signHex", "#1C4E80")
                };
                allRecords.Add(rec);

                if (Math.Abs(lat) < 0.00001 && Math.Abs(lon) < 0.00001)
                {
                    unpinnedZeroEntries.Add(lmName);
                    continue;
                }

                pinnedLandmarks.Add(rec);
            }

            if (unpinnedZeroEntries.Count > 0)
            {
                Debug.Log($"[KalyanMapRebuilder] Unpinned landmarks still at (0.0, 0.0) [{unpinnedZeroEntries.Count} entries awaiting Google Maps pins]: " +
                          string.Join(", ", unpinnedZeroEntries));
            }

            return allRecords;
        }

        private static int BuildHeroLandmarks(
            List<LandmarkRecord> pinnedLandmarks,
            List<LandmarkRecord> allLandmarkTemplates,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            TrackCorridorConfigSO corridorConfig,
            BakedSplineAsset baked,
            PaletteSet palette,
            List<OpenGroundZone> openGrounds,
            out List<HeroClearZone> heroClearZones)
        {
            heroClearZones = new List<HeroClearZone>(pinnedLandmarks.Count + (chowks != null ? chowks.Count : 0));
            GameObject heroRoot = new GameObject("KalyanHeroLandmarks");
            heroRoot.isStatic = true;

            Dictionary<string, LandmarkRecord> byName = new Dictionary<string, LandmarkRecord>(StringComparer.OrdinalIgnoreCase);
            if (allLandmarkTemplates != null)
            {
                for (int i = 0; i < allLandmarkTemplates.Count; i++)
                {
                    if (!string.IsNullOrEmpty(allLandmarkTemplates[i].Name) && !byName.ContainsKey(allLandmarkTemplates[i].Name))
                    {
                        byName[allLandmarkTemplates[i].Name] = allLandmarkTemplates[i];
                    }
                }
            }

            HashSet<string> linkedChowkNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int placed = 0;

            // 1. Place every ChowkConfig linked landmark DEAD-CENTER inside its circular island (Y = 0.24m)
            if (chowks != null)
            {
                for (int c = 0; c < chowks.Count; c++)
                {
                    KalyanRoadAndChowkBuilder.ResolvedChowk ch = chowks[c];
                    heroClearZones.Add(new HeroClearZone
                    {
                        CenterSplineDist = ch.NearestSplineDist,
                        CenterXZ = ch.CenterXZ,
                        HalfSpanAlongRoad = ch.PlazaRadius + KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin,
                        FootprintRadius = ch.PlazaRadius + KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin,
                        SideSign = 0,
                        IsCorridorHero = false
                    });

                    if (string.IsNullOrEmpty(ch.LinkedLandmarkName)) continue;
                    linkedChowkNames.Add(ch.LinkedLandmarkName);

                    if (!byName.TryGetValue(ch.LinkedLandmarkName, out LandmarkRecord lm))
                    {
                        lm = new LandmarkRecord
                        {
                            Name = ch.LinkedLandmarkName,
                            Type = "ChowkMonument",
                            Floors = 2,
                            FacadeHex = "#D9A95B",
                            SignHex = "#F97316"
                        };
                    }

                    Vector3 toApproach = new Vector3(-ch.ApproachTangentXZ.x, 0f, -ch.ApproachTangentXZ.y);
                    Quaternion lookApproach = toApproach.sqrMagnitude > 0.001f ? Quaternion.LookRotation(toApproach.normalized, Vector3.up) : Quaternion.identity;
                    Vector3 centerOnIsland = new Vector3(ch.Center.x, 0.24f, ch.Center.z);

                    GetHeroFootprintDimensions(lm.Type, out float halfW, out float halfDepth);
                    string safeName = "Hero_" + lm.Name.Replace(" ", "_").Replace("(", "").Replace(")", "");
                    Transform root = new GameObject(safeName).transform;
                    root.SetParent(heroRoot.transform, false);
                    root.SetPositionAndRotation(centerOnIsland, lookApproach);
                    root.gameObject.isStatic = true;

                    Material facadeMat = MapHexToPaletteMaterial(lm.FacadeHex, palette, palette.FacadeCream);
                    Material signMat = MapHexToPaletteMaterial(lm.SignHex, palette, palette.SignBlue);
                    float height = Mathf.Max(1, lm.Floors) * 3.3f;

                    Vector3 signLocalPos = new Vector3(0f, 1.8f, 1.65f);
                    float signWidth = 3.2f;

                    BuildHeroGeometry(lm.Type, root, halfW, halfDepth, height, facadeMat, signMat, palette, ref signLocalPos, ref signWidth);

                    const float signH = 0.90f;
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_SignBoard", root,
                        signLocalPos, new Vector3(signWidth, signH, 0.24f), signMat);

                    if (palette.SharedFont != null && palette.SharedFontMat != null)
                    {
                        Color textCol = (signMat == palette.SignYellow) ? new Color32(28, 30, 36, 255) : Color.white;
                        Vector3 signForwardWorld = root.rotation * Vector3.forward;
                        CreateSharedTmpLabel("Hero_SignLabel", root,
                            root.TransformPoint(signLocalPos + new Vector3(0f, 0f, 0.16f)),
                            Quaternion.LookRotation(-signForwardWorld, Vector3.up),
                            new Vector2(signWidth * 0.92f, signH * 0.80f),
                            lm.Name, textCol, 0.55f, 3.8f, palette.SharedFont, palette.SharedFontMat);
                    }

                    placed++;
                }
            }

            // 2. Place remaining pinned Hero Landmarks along the roadside (NEVER duplicate Chowk-linked landmarks)
            for (int i = 0; i < pinnedLandmarks.Count; i++)
            {
                LandmarkRecord lm = pinnedLandmarks[i];
                if (!string.IsNullOrEmpty(lm.Name) && linkedChowkNames.Contains(lm.Name))
                {
                    continue;
                }

                Vector2 gpsXZ = GpsToUnityXZ(lm.Lat, lm.Lon, corridorConfig);
                int nearIdx = FindNearestSampleIndex(gpsXZ, baked, out float actualDist);

                Vector3 roadPos = baked.Positions[nearIdx];
                Vector3 roadRight = baked.RightVectors[nearIdx];

                float sideSign = Vector3.Dot(new Vector3(gpsXZ.x - roadPos.x, 0f, gpsXZ.y - roadPos.z), roadRight) >= 0f ? 1f : -1f;
                float sideEdgeDist = GetSideOuterExtent(baked, nearIdx, sideSign >= 0f ? 1 : -1);
                Vector3 outward = new Vector3(roadRight.x * sideSign, 0f, roadRight.z * sideSign).normalized;
                Vector3 toRoadPerp = -outward;
                Quaternion lookRoad = Quaternion.LookRotation(toRoadPerp, Vector3.up);

                GetHeroFootprintDimensions(lm.Type, out float halfW, out float halfDepth);

                bool isSkylineFar = actualDist > 120.0f;
                Vector3 heroPos = isSkylineFar
                    ? new Vector3(gpsXZ.x, 0f, gpsXZ.y)
                    : new Vector3(
                        roadPos.x + outward.x * (sideEdgeDist + FootpathOuterMargin + halfDepth + 0.25f),
                        0f,
                        roadPos.z + outward.z * (sideEdgeDist + FootpathOuterMargin + halfDepth + 0.25f));

                if (!isSkylineFar && KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(
                        new Vector2(heroPos.x, heroPos.z), chowks, KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin, out KalyanRoadAndChowkBuilder.ResolvedChowk pushCh))
                {
                    Vector2 pushDir = (new Vector2(heroPos.x, heroPos.z) - pushCh.CenterXZ);
                    pushDir = pushDir.sqrMagnitude > 0.01f ? pushDir.normalized : new Vector2(outward.x, outward.z);
                    Vector2 pushed = pushCh.CenterXZ + pushDir * (pushCh.PlazaRadius + KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin + halfDepth);
                    heroPos = new Vector3(pushed.x, 0f, pushed.y);
                }

                if (string.Equals(lm.Type, "OpenGround", StringComparison.OrdinalIgnoreCase))
                {
                    openGrounds.Add(new OpenGroundZone
                    {
                        CenterXZ = new Vector2(heroPos.x, heroPos.z),
                        Radius = Mathf.Max(halfW, halfDepth) + 6.0f
                    });
                }

                string safeName = "Hero_" + lm.Name.Replace(" ", "_").Replace("(", "").Replace(")", "");
                Transform root = new GameObject(safeName).transform;
                root.SetParent(heroRoot.transform, false);
                root.SetPositionAndRotation(heroPos, lookRoad);
                root.gameObject.isStatic = true;

                Material facadeMat = MapHexToPaletteMaterial(lm.FacadeHex, palette, palette.FacadeCream);
                Material signMat = MapHexToPaletteMaterial(lm.SignHex, palette, palette.SignBlue);
                int floors = Mathf.Max(1, lm.Floors);
                float height = floors * 3.3f;

                Vector3 signLocalPos = new Vector3(0f, Mathf.Min(height * 0.6f, 6.2f), halfDepth + 0.25f);
                float signWidth = Mathf.Clamp(halfW * 1.6f, 8.0f, 18.0f);

                BuildHeroGeometry(lm.Type, root, halfW, halfDepth, height, facadeMat, signMat, palette, ref signLocalPos, ref signWidth);

                const float signH = 1.65f;
                CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_SignBoard", root,
                    signLocalPos, new Vector3(signWidth, signH, 0.36f), signMat);

                if (palette.SharedFont != null && palette.SharedFontMat != null)
                {
                    Color textCol = (signMat == palette.SignYellow) ? new Color32(28, 30, 36, 255) : Color.white;
                    CreateSharedTmpLabel("Hero_SignLabel", root,
                        root.TransformPoint(signLocalPos + new Vector3(0f, 0f, 0.24f)),
                        Quaternion.LookRotation(-toRoadPerp, Vector3.up),
                        new Vector2(signWidth * 0.92f, signH * 0.80f),
                        lm.Name, textCol, 1.4f, 8.0f, palette.SharedFont, palette.SharedFontMat);
                }

                heroClearZones.Add(new HeroClearZone
                {
                    CenterSplineDist = nearIdx * BakedSplineAsset.SampleIntervalMeters,
                    CenterXZ = new Vector2(heroPos.x, heroPos.z),
                    HalfSpanAlongRoad = halfW + 5.0f,
                    FootprintRadius = Mathf.Max(halfW, halfDepth) + 6.0f,
                    SideSign = sideSign >= 0f ? 1 : -1,
                    IsCorridorHero = !isSkylineFar
                });
                placed++;
            }

            return placed;
        }

        private static void BuildHeroGeometry(
            string type, Transform root, float halfW, float halfDepth, float height,
            Material facadeMat, Material signMat, PaletteSet palette,
            ref Vector3 signLocalPos, ref float signWidth)
        {
            switch (type)
            {
                case "Fort":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_Base", root, new Vector3(0f, 1.2f, 0f), new Vector3(24f, 2.4f, 18f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_Rampart", root, new Vector3(0f, 4.4f, 0f), new Vector3(21f, 4.4f, 15f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_BastionL", root, new Vector3(-11f, 4.6f, 5f), new Vector3(6.2f, 4.6f, 6.2f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_BastionR", root, new Vector3(+11f, 4.6f, 5f), new Vector3(6.2f, 4.6f, 6.2f), palette.FortBasaltStone);
                    for (int m = -3; m <= 3; m++)
                    {
                        CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Fort_Merlon_{m + 3}", root, new Vector3(m * 3.0f, 7.2f, 6.8f), new Vector3(1.6f, 1.2f, 1.0f), palette.FortBasaltStone);
                    }
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_PoleL", root, new Vector3(-7.5f, 9.6f, 5f), new Vector3(0.24f, 3.0f, 0.24f), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_FlagL", root, new Vector3(-6.3f, 11.8f, 5f), new Vector3(2.3f, 1.3f, 0.16f), palette.SignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_PoleR", root, new Vector3(+7.5f, 9.6f, 5f), new Vector3(0.24f, 3.0f, 0.24f), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_FlagR", root, new Vector3(+8.7f, 11.8f, 5f), new Vector3(2.3f, 1.3f, 0.16f), palette.SignYellow);
                    signLocalPos = new Vector3(0f, 5.0f, 7.8f);
                    signWidth = 14.0f;
                    break;

                case "OpenGround":
                    float gW = halfW * 2f;
                    float gD = halfDepth * 2f;
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_TurfPad", root, new Vector3(0f, 0.20f, 0f), new Vector3(gW, 0.4f, gD), palette.SignGreen);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallBack", root, new Vector3(0f, 1.0f, -halfDepth), new Vector3(gW, 1.8f, 0.7f), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallL", root, new Vector3(-halfW, 1.0f, 0f), new Vector3(0.7f, 1.8f, gD), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallR", root, new Vector3(+halfW, 1.0f, 0f), new Vector3(0.7f, 1.8f, gD), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_GatePierL", root, new Vector3(-5.0f, 2.8f, halfDepth), new Vector3(1.2f, 5.6f, 1.2f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_GatePierR", root, new Vector3(+5.0f, 2.8f, halfDepth), new Vector3(1.2f, 5.6f, 1.2f), palette.FortBasaltStone);
                    signLocalPos = new Vector3(0f, 5.2f, halfDepth + 0.2f);
                    signWidth = 12.0f;
                    break;

                case "ClockTower":
                    // Centered inside IslandRadius = 5.0m (diagonal <= 3.7m) with 4 illuminated clock dials
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Plinth", root, new Vector3(0f, 0.85f, 0f), new Vector3(5.2f, 1.7f, 5.2f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Shaft", root, new Vector3(0f, 6.8f, 0f), new Vector3(3.4f, 10.4f, 3.4f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Belfry", root, new Vector3(0f, 12.8f, 0f), new Vector3(4.0f, 2.0f, 4.0f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialFront", root, new Vector3(0f, 10.2f, 1.75f), new Vector3(2.0f, 2.0f, 0.22f), palette.SignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialBack", root, new Vector3(0f, 10.2f, -1.75f), new Vector3(2.0f, 2.0f, 0.22f), palette.SignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialLeft", root, new Vector3(-1.75f, 10.2f, 0f), new Vector3(0.22f, 2.0f, 2.0f), palette.SignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialRight", root, new Vector3(+1.75f, 10.2f, 0f), new Vector3(0.22f, 2.0f, 2.0f), palette.SignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Spire", root, new Vector3(0f, 15.1f, 0f), new Vector3(1.6f, 2.6f, 1.6f), palette.SignRed);
                    signLocalPos = new Vector3(0f, 2.75f, 1.84f);
                    signWidth = 3.25f;
                    break;

                case "StatuePedestal":
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Statue_BaseStep", root, new Vector3(0f, 0.45f, 0f), new Vector3(5.0f, 0.45f, 5.0f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Plinth", root, new Vector3(0f, 2.1f, 0f), new Vector3(3.2f, 2.4f, 3.6f), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Steed", root, new Vector3(0f, 4.1f, 0.2f), new Vector3(1.1f, 1.4f, 2.6f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Rider", root, new Vector3(0f, 5.5f, -0.1f), new Vector3(0.95f, 1.8f, 0.95f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_SwordBanner", root, new Vector3(0.45f, 6.7f, 0.4f), new Vector3(0.22f, 1.6f, 0.85f), signMat);
                    signLocalPos = new Vector3(0f, 1.95f, 1.92f);
                    signWidth = 3.10f;
                    break;

                case "ChowkMonument":
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Chowk_BaseStep", root, new Vector3(0f, 0.45f, 0f), new Vector3(4.6f, 0.45f, 4.6f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Chowk_Podium", root, new Vector3(0f, 1.6f, 0f), new Vector3(3.0f, 1.6f, 3.0f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Chowk_Pillar", root, new Vector3(0f, 4.4f, 0f), new Vector3(1.5f, 2.0f, 1.5f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Chowk_Crown", root, new Vector3(0f, 6.6f, 0f), new Vector3(2.4f, 0.7f, 2.4f), signMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Chowk_Finial", root, new Vector3(0f, 7.6f, 0f), new Vector3(0.55f, 0.8f, 0.55f), palette.SignYellow);
                    signLocalPos = new Vector3(0f, 1.60f, 1.64f);
                    signWidth = 2.85f;
                    break;

                case "JunctionArch":
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Chhatri_Base", root, new Vector3(0f, 0.40f, 0f), new Vector3(4.2f, 0.40f, 4.2f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Chhatri_Core", root, new Vector3(0f, 1.45f, 0f), new Vector3(2.8f, 1.3f, 2.8f), facadeMat);
                    for (int px = -1; px <= 1; px += 2)
                    {
                        for (int pz = -1; pz <= 1; pz += 2)
                        {
                            CreateStaticLocalPrimitive(PrimitiveType.Cylinder, $"Chhatri_Post_{px}_{pz}", root,
                                new Vector3(px * 1.05f, 3.4f, pz * 1.05f), new Vector3(0.32f, 1.4f, 0.32f), palette.FacadeCream);
                        }
                    }
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Chhatri_Canopy", root, new Vector3(0f, 4.95f, 0f), new Vector3(3.2f, 0.65f, 3.2f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Chhatri_Dome", root, new Vector3(0f, 5.8f, 0f), new Vector3(1.8f, 0.75f, 1.8f), palette.SignYellow);
                    signLocalPos = new Vector3(0f, 1.45f, 1.54f);
                    signWidth = 2.65f;
                    break;

                case "Mall":
                    float mW = halfW * 2f;
                    float mD = halfDepth * 2f;
                    float mH = Mathf.Max(15f, height);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_GroundBase", root, new Vector3(0f, 1.9f, 0f), new Vector3(mW, 3.8f, mD), palette.ShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Body", root, new Vector3(0f, 3.8f + (mH - 3.8f) * 0.5f, 0f), new Vector3(mW * 0.96f, mH - 3.8f, mD * 0.96f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_GlassBand", root, new Vector3(0f, 7.5f, halfDepth - 0.1f), new Vector3(mW * 0.84f, 2.6f, 0.35f), palette.ShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Canopy", root, new Vector3(0f, 3.9f, halfDepth + 1.4f), new Vector3(mW * 0.55f, 0.45f, 2.8f), palette.RoofShedBlue);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Parapet", root, new Vector3(0f, mH + 0.35f, 0f), new Vector3(mW * 1.02f, 0.7f, mD * 1.02f), palette.FacadeConcreteGrey);
                    signLocalPos = new Vector3(0f, mH - 1.6f, halfDepth + 0.3f);
                    signWidth = mW * 0.78f;
                    break;

                case "Hotel":
                    float hW = halfW * 2f;
                    float hD = halfDepth * 2f;
                    float hH = Mathf.Max(13f, height);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Base", root, new Vector3(0f, 1.8f, 0f), new Vector3(hW, 3.6f, hD), palette.ShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Body", root, new Vector3(0f, 3.6f + (hH - 3.6f) * 0.5f, 0f), new Vector3(hW * 0.96f, hH - 3.6f, hD * 0.94f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Awning", root, new Vector3(0f, 3.6f, halfDepth + 1.2f), new Vector3(8.5f, 0.4f, 2.4f), signMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Blade", root, new Vector3(hW * 0.38f, hH * 0.62f, halfDepth + 0.65f), new Vector3(0.65f, hH * 0.52f, 1.3f), signMat);
                    signLocalPos = new Vector3(0f, 5.4f, halfDepth + 0.35f);
                    signWidth = 10.5f;
                    break;

                case "BridgeArch":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_Deck", root, new Vector3(0f, 7.6f, 0f), new Vector3(54f, 1.2f, 14f), palette.FacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_PierL", root, new Vector3(-22f, 3.8f, 0f), new Vector3(3.2f, 7.6f, 12f), palette.FortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_PierR", root, new Vector3(+22f, 3.8f, 0f), new Vector3(3.2f, 7.6f, 12f), palette.FortBasaltStone);
                    for (int archSide = -1; archSide <= 1; archSide += 2)
                    {
                        float az = archSide * 6.4f;
                        for (int seg = -4; seg <= 4; seg++)
                        {
                            float t0 = seg / 4.5f;
                            float t1 = (seg + 1) / 4.5f;
                            float x0 = (seg - 0.5f) * 4.8f;
                            float x1 = (seg + 0.5f) * 4.8f;
                            float y0 = 8.2f + (1f - t0 * t0) * 11.5f;
                            float y1 = 8.2f + (1f - t1 * t1) * 11.5f;
                            Vector3 mid = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, az);
                            float len = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) + 0.5f;
                            float angleDeg = Mathf.Atan2(y1 - y0, x1 - x0) * Mathf.Rad2Deg;
                            GameObject rib = CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Patri_ArchRib_{archSide}_{seg + 4}", root, mid, new Vector3(len, 1.15f, 0.9f), palette.FortBasaltStone);
                            rib.transform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
                            if (seg % 2 == 0)
                            {
                                float hangerH = ((y0 + y1) * 0.5f) - 8.2f;
                                if (hangerH > 1.0f)
                                {
                                    CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Patri_Hanger_{archSide}_{seg + 4}", root,
                                        new Vector3((x0 + x1) * 0.5f, 8.2f + hangerH * 0.5f, az),
                                        new Vector3(0.32f, hangerH, 0.32f), palette.FacadeConcreteGrey);
                                }
                            }
                        }
                    }
                    signLocalPos = new Vector3(0f, 19.8f, 6.9f);
                    signWidth = 18.0f;
                    break;

                default:
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Ground", root, new Vector3(0f, 1.8f, 0f), new Vector3(halfW * 2f, 3.6f, halfDepth * 2f), palette.ShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Upper", root, new Vector3(0f, 3.6f + (height - 3.6f) * 0.5f, 0f), new Vector3(halfW * 1.92f, Mathf.Max(4f, height - 3.6f), halfDepth * 1.88f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Awning", root, new Vector3(0f, 3.7f, halfDepth + 0.9f), new Vector3(halfW * 1.6f, 0.35f, 1.8f), palette.FacadeConcreteGrey);
                    break;
            }
        }

        private static int BuildCorridorBuildingsAndProps(
            TrackCorridorConfigSO corridorConfig,
            BakedSplineAsset baked,
            PaletteSet palette,
            Transform wallsRoot,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<HeroClearZone> heroClearZones,
            List<OpenGroundZone> openGrounds,
            List<JunctionOpening> junctionOpenings,
            List<KalyanRoadAndChowkBuilder.SubRoadMouth> subRoadMouths,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> buildingClearanceStubs,
            List<NamedOsmPoi> osmPois,
            List<OsmPolygonRecord> osmParks,
            List<OsmPolygonRecord> osmBuildings,
            out int combinedChunkCount,
            out int signLabelCount,
            out int osmBuildingsBuilt,
            out int multiRingExtruded,
            out int osmParksRendered,
            out int barricadesPlaced)
        {
            GameObject combinedRoot = new GameObject("KalyanCorridor_Combined");
            combinedRoot.isStatic = true;

            GameObject signLabelsRoot = new GameObject("Street_SignLabels");
            signLabelsRoot.transform.SetParent(combinedRoot.transform, false);
            signLabelsRoot.isStatic = true;

            Dictionary<Material, List<CombineInstance>> buckets = new Dictionary<Material, List<CombineInstance>>(16);
            List<Mesh> tempMeshes = new List<Mesh>(2048);

            barricadesPlaced = KalyanRoadAndChowkBuilder.AddCrosswalksBarricadesAndWalls(
                subRoadMouths, wallsRoot, palette.RoadVisuals, palette.ShopShutterDark, buckets, tempMeshes, chowks);
            AddStreetlightsToBuckets(baked, chowks, palette, buckets, tempMeshes);

            List<PlotSignCandidate> signCandidates = new List<PlotSignCandidate>(128);
            List<Vector4> placedBounds = new List<Vector4>(1024);

            // Render "leisure": "park" polygons flat green at Y = 0.02m (zero collider, Static)
            osmParksRendered = AddOsmParksToBuckets(osmParks, baked, buildingClearanceStubs, chowks, palette, buckets, tempMeshes);

            // Extrude OSM Polygon buildings (outer ring coordinates[0] only -> safe for multi-ring courtyard relations)
            osmBuildingsBuilt = AddOsmBuildingsToBuckets(
                osmBuildings, baked, buildingClearanceStubs, chowks, heroClearZones, openGrounds,
                palette, placedBounds, buckets, tempMeshes, out multiRingExtruded);

            int mainPlots = AddRoadAlignedStreetPlotsToBuckets(
                corridorConfig, baked, palette, chowks, heroClearZones, openGrounds,
                junctionOpenings, buildingClearanceStubs, osmPois, placedBounds,
                buckets, tempMeshes, signCandidates);

            int subPlots = AddSubRoadFlankingBuildingsToBuckets(
                baked, palette, chowks, heroClearZones, openGrounds, subRoadStubs,
                placedBounds, buckets, tempMeshes);

            signLabelCount = PlaceRoadSignLabels(signCandidates, signLabelsRoot.transform, palette);
            combinedChunkCount = EmitCombinedChunks(combinedRoot.transform, buckets, tempMeshes);

            return osmBuildingsBuilt + mainPlots + subPlots;
        }

        private static int AddOsmParksToBuckets(
            List<OsmPolygonRecord> osmParks,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            PaletteSet palette,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            if (osmParks == null || osmParks.Count == 0) return 0;

            int built = 0;
            List<int> triScratch = new List<int>(128);

            for (int i = 0; i < osmParks.Count; i++)
            {
                OsmPolygonRecord park = osmParks[i];
                if (!IsOsmPolygonClear(park, baked, subRoadStubs, chowks, null, null, false, out _)) continue;

                Mesh pad = BuildOsmFlatPadMesh(park.OuterRingXZ, 0.02f, triScratch);
                if (pad == null) continue;

                AddCombineMesh(buckets, tempMeshes, palette.SignGreen, pad);
                built++;
            }

            return built;
        }

        private static int AddOsmBuildingsToBuckets(
            List<OsmPolygonRecord> osmBuildings,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<HeroClearZone> heroClearZones,
            List<OpenGroundZone> openGrounds,
            PaletteSet palette,
            List<Vector4> placedBounds,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            out int multiRingExtrudedCount)
        {
            multiRingExtrudedCount = 0;
            if (osmBuildings == null || osmBuildings.Count == 0) return 0;

            int built = 0;
            List<int> triScratch = new List<int>(128);
            System.Random rng = new System.Random(2026059);

            for (int i = 0; i < osmBuildings.Count; i++)
            {
                OsmPolygonRecord poly = osmBuildings[i];
                if (!IsOsmPolygonClear(poly, baked, subRoadStubs, chowks, heroClearZones, openGrounds, true, out float minRoadDist))
                {
                    continue;
                }

                Mesh bMesh = BuildOsmExtrudedBuildingMesh(poly.OuterRingXZ, poly.HeightMeters, triScratch);
                if (bMesh == null) continue;

                Material facadeMat = PickSectorFacade(minRoadDist < 120f ? (byte)1 : (byte)0, palette, rng);
                AddCombineMesh(buckets, tempMeshes, facadeMat, bMesh);

                if (minRoadDist <= 55.0f)
                {
                    placedBounds.Add(new Vector4(poly.CenterXZ.x, poly.CenterXZ.y, Mathf.Clamp(poly.Radius * 0.72f, 3.5f, 18.0f), 0f));
                }

                if (poly.RingCount > 1)
                {
                    multiRingExtrudedCount++;
                }

                built++;
            }

            return built;
        }

        private static bool IsOsmPolygonClear(
            OsmPolygonRecord poly,
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<HeroClearZone> heroClearZones,
            List<OpenGroundZone> openGrounds,
            bool checkOpenGrounds,
            out float outCentroidDistToRoad)
        {
            FindNearestSampleIndex(poly.CenterXZ, baked, out outCentroidDistToRoad);

            if (heroClearZones != null)
            {
                for (int h = 0; h < heroClearZones.Count; h++)
                {
                    HeroClearZone hz = heroClearZones[h];
                    float clearR = hz.FootprintRadius + Mathf.Min(poly.Radius * 0.45f, 8.0f);
                    if ((poly.CenterXZ - hz.CenterXZ).sqrMagnitude < clearR * clearR)
                    {
                        return false;
                    }
                }
            }

            if (checkOpenGrounds && openGrounds != null)
            {
                for (int g = 0; g < openGrounds.Count; g++)
                {
                    OpenGroundZone og = openGrounds[g];
                    float r = og.Radius + Mathf.Min(poly.Radius * 0.35f, 4.0f);
                    if ((poly.CenterXZ - og.CenterXZ).sqrMagnitude < r * r)
                    {
                        return false;
                    }
                }
            }

            List<Vector2> pts = poly.OuterRingXZ;
            Vector3[] samples = baked.Positions;
            Vector3[] rights = baked.RightVectors;

            // Validate centroid + all vertices + edge midpoints against main roadway/footpath, Chowks, & sub-road ribbons
            for (int v = -1; v < pts.Count; v++)
            {
                Vector2 testPt = v < 0 ? poly.CenterXZ : pts[v];
                if (KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(testPt, chowks, KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin))
                {
                    return false;
                }
                if (!IsPointClearOfRoadAndSubRoads(testPt, baked, samples, rights, subRoadStubs))
                {
                    return false;
                }

                if (v >= 0)
                {
                    Vector2 nextPt = pts[(v + 1) % pts.Count];
                    Vector2 midPt = (testPt + nextPt) * 0.5f;
                    if (KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(midPt, chowks, KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin))
                    {
                        return false;
                    }
                    if (!IsPointClearOfRoadAndSubRoads(midPt, baked, samples, rights, subRoadStubs))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool IsPointClearOfRoadAndSubRoads(
            Vector2 pt,
            BakedSplineAsset baked,
            Vector3[] samples,
            Vector3[] rights,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs)
        {
            for (int s = 0; s < samples.Length; s += 2)
            {
                float dx = pt.x - samples[s].x;
                float dz = pt.y - samples[s].z;
                float sideDot = (rights != null && s < rights.Length) ? (dx * rights[s].x + dz * rights[s].z) : 0f;
                int sideSign = sideDot >= 0f ? 1 : -1;
                float extra = samples[s].y > FlyoverThresholdY ? 3.5f : FootpathOuterMargin + 0.6f;
                float minClear = GetSideOuterExtent(baked, s, sideSign) + extra;
                if (dx * dx + dz * dz < minClear * minClear)
                {
                    return false;
                }
            }

            if (subRoadStubs != null)
            {
                for (int s = 0; s < subRoadStubs.Count; s++)
                {
                    KalyanRoadAndChowkBuilder.SubRoadStubData stub = subRoadStubs[s];
                    float minSubSq = (stub.Width * 0.5f + 1.8f) * (stub.Width * 0.5f + 1.8f);
                    List<Vector3> sPts = stub.Points3D;
                    for (int k = 0; k < sPts.Count - 1; k++)
                    {
                        Vector2 a = new Vector2(sPts[k].x, sPts[k].z);
                        Vector2 b = new Vector2(sPts[k + 1].x, sPts[k + 1].z);
                        if (DistancePointToSegmentSqXZ(pt, a, b) < minSubSq)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        private static Mesh BuildOsmFlatPadMesh(List<Vector2> outerCW, float yHeight, List<int> triScratch)
        {
            GeoJsonMiniParser.TriangulateClockwiseXZ(outerCW, triScratch);
            if (triScratch.Count < 3) return null;

            int n = outerCW.Count;
            Vector3[] verts = new Vector3[n];
            Vector3[] norms = new Vector3[n];
            Vector2[] uvs = new Vector2[n];

            for (int i = 0; i < n; i++)
            {
                Vector2 p = outerCW[i];
                verts[i] = new Vector3(p.x, yHeight, p.y);
                norms[i] = Vector3.up;
                uvs[i] = new Vector2(p.x * 0.08f, p.y * 0.08f);
            }

            Mesh m = new Mesh();
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = triScratch.ToArray();
            m.RecalculateBounds();
            return m;
        }

        private static Mesh BuildOsmExtrudedBuildingMesh(List<Vector2> outerCW, float height, List<int> triScratch)
        {
            GeoJsonMiniParser.TriangulateClockwiseXZ(outerCW, triScratch);
            if (triScratch.Count < 3) return null;

            int n = outerCW.Count;
            int totalVerts = n + n * 4;
            Vector3[] verts = new Vector3[totalVerts];
            Vector3[] norms = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];
            List<int> tris = new List<int>(triScratch.Count + n * 6);

            // Top roof vertices [0..n-1] facing +Y via CW ear-clipped triangles
            for (int i = 0; i < n; i++)
            {
                Vector2 p = outerCW[i];
                verts[i] = new Vector3(p.x, height, p.y);
                norms[i] = Vector3.up;
                uvs[i] = new Vector2(p.x * 0.12f, p.y * 0.12f);
            }
            for (int t = 0; t < triScratch.Count; t++)
            {
                tris.Add(triScratch[t]);
            }

            // Outward vertical wall quads for CW outer ring
            float accumU = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = outerCW[i];
                Vector2 p1 = outerCW[(i + 1) % n];
                Vector2 edge = p1 - p0;
                float edgeLen = edge.magnitude;
                Vector2 dir = edgeLen > 0.0001f ? edge / edgeLen : Vector2.right;
                Vector3 outN = new Vector3(-dir.y, 0f, dir.x);

                int vBase = n + i * 4;
                verts[vBase + 0] = new Vector3(p0.x, 0f, p0.y);
                verts[vBase + 1] = new Vector3(p1.x, 0f, p1.y);
                verts[vBase + 2] = new Vector3(p1.x, height, p1.y);
                verts[vBase + 3] = new Vector3(p0.x, height, p0.y);

                norms[vBase + 0] = outN;
                norms[vBase + 1] = outN;
                norms[vBase + 2] = outN;
                norms[vBase + 3] = outN;

                float u1 = accumU + edgeLen * 0.15f;
                float vH = height * 0.15f;
                uvs[vBase + 0] = new Vector2(accumU, 0f);
                uvs[vBase + 1] = new Vector2(u1, 0f);
                uvs[vBase + 2] = new Vector2(u1, vH);
                uvs[vBase + 3] = new Vector2(accumU, vH);
                accumU = u1;

                AddQuad(tris, vBase + 0, vBase + 1, vBase + 2, vBase + 3);
            }

            Mesh m = new Mesh();
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }

        private static void AddStreetlightsToBuckets(
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            PaletteSet palette,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            float totalLen = baked.TotalLength;
            int poleIdx = 0;

            for (float d = 18.0f; d < totalLen - 12.0f; d += StreetlightSpacing)
            {
                baked.EvaluateCorridorAtDistance(d, out Vector3 pos, out Vector3 tan, out Vector3 right, out float leftW, out float rightW, out float divW, out _);
                if (pos.y < SubRoadFlyoverThresholdY &&
                    KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(new Vector2(pos.x, pos.z), chowks, 2.5f))
                {
                    poleIdx++;
                    continue;
                }

                Vector3 flatTan = new Vector3(tan.x, 0f, tan.z).normalized;
                Quaternion rot = Quaternion.LookRotation(flatTan, Vector3.up);

                bool onFlyover = pos.y > FlyoverThresholdY;
                float side = (poleIdx % 2 == 0) ? -1f : +1f;
                float sideExtent = divW * 0.5f + (side < 0f ? leftW : rightW);
                float lateral = onFlyover
                    ? (sideExtent + 0.45f)
                    : (sideExtent + FootpathOuterMargin - 0.35f);

                float baseTopY = onFlyover ? (pos.y + 1.0f) : (pos.y + FootpathHeightMeters);
                float poleHeight = onFlyover ? 5.2f : 5.8f;

                Vector3 poleBase = new Vector3(pos.x + right.x * (side * lateral), baseTopY, pos.z + right.z * (side * lateral));
                Vector3 inward = new Vector3(-right.x * side, 0f, -right.z * side);

                AddCombineMesh(buckets, tempMeshes, palette.FacadeConcreteGrey,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * (poleHeight * 0.5f), rot, new Vector3(0.20f, poleHeight, 0.20f)));
                AddCombineMesh(buckets, tempMeshes, palette.FacadeConcreteGrey,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * poleHeight + inward * 0.95f, rot, new Vector3(1.9f, 0.14f, 0.16f)));
                AddCombineMesh(buckets, tempMeshes, palette.SignYellow,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * (poleHeight - 0.12f) + inward * 1.65f, rot, new Vector3(0.60f, 0.14f, 0.32f)));

                poleIdx++;
            }
        }

        private static int AddRoadAlignedStreetPlotsToBuckets(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            PaletteSet palette,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<HeroClearZone> heroClearZones,
            List<OpenGroundZone> openGrounds,
            List<JunctionOpening> junctionOpenings,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> subRoadStubs,
            List<NamedOsmPoi> osmPois,
            List<Vector4> placedBounds,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<PlotSignCandidate> signCandidates)
        {
            float totalLen = baked.TotalLength;
            System.Random rng = new System.Random(2026055);
            int plotCount = 0;

            Material[] signPalette = { palette.SignRed, palette.SignBlue, palette.SignYellow, palette.SignGreen };

            float d = 24.0f;
            while (d < totalLen - 20.0f)
            {
                float tNorm = d / totalLen;
                byte sectorId = config.EvaluateSectorAtT(tNorm);
                baked.EvaluateCorridorAtDistance(d, out Vector3 pos, out Vector3 tan, out Vector3 right, out float leftW, out float rightW, out float divW, out _);
                if (pos.y > FlyoverThresholdY)
                {
                    d += 14.0f;
                    continue;
                }

                bool isSector2OldTown = sectorId == 1;
                float stepAlong = isSector2OldTown ? 13.5f : 20.0f;
                Vector3 flatTan = new Vector3(tan.x, 0f, tan.z);
                if (flatTan.sqrMagnitude < 0.001f) { d += stepAlong; continue; }

                for (int side = -1; side <= 1; side += 2)
                {
                    float frontageW = isSector2OldTown
                        ? 11.2f + (float)rng.NextDouble() * 1.4f
                        : 14.5f + (float)rng.NextDouble() * 3.0f;
                    float depthZ = isSector2OldTown
                        ? 9.0f + (float)rng.NextDouble() * 2.5f
                        : 11.5f + (float)rng.NextDouble() * 4.0f;

                    float setbackExtra = isSector2OldTown ? 0.15f : (0.5f + (float)rng.NextDouble() * 1.6f);
                    float sideRoadEdge = divW * 0.5f + (side < 0 ? leftW : rightW);
                    float centerOffset = sideRoadEdge + Mathf.Max(FootpathOuterMargin, 2.8f) + setbackExtra + depthZ * 0.5f;

                    Vector3 plotCenter = new Vector3(
                        pos.x + right.x * (side * centerOffset),
                        0f,
                        pos.z + right.z * (side * centerOffset));
                    Vector2 plotXZ = new Vector2(plotCenter.x, plotCenter.z);

                    Vector3 toRoad = new Vector3(-right.x * side, 0f, -right.z * side).normalized;
                    Quaternion plotRot = Quaternion.LookRotation(toRoad, Vector3.up);
                    float plotRadius = Mathf.Max(frontageW, depthZ) * 0.55f;

                    if (KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(plotXZ, chowks, KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin + plotRadius)) continue;
                    if (OverlapsHeroZone(d, side, plotXZ, plotRadius, totalLen, heroClearZones)) continue;
                    if (OverlapsOpenGround(plotXZ, plotRadius, openGrounds)) continue;
                    if (IsInsideJunctionOpening(d, side, totalLen, junctionOpenings, frontageW * 0.5f + 1.5f)) continue;
                    if (!IsPlotClearOfSubRoads(plotCenter, plotRot, frontageW, depthZ, subRoadStubs)) continue;
                    if (!IsFootprintClearOfAllRoadCurves(plotCenter, plotRot, frontageW, depthZ, baked)) continue;

                    float overlapRad = Mathf.Min(frontageW, depthZ) * 0.44f;
                    if (OverlapsExistingPlot(plotXZ, overlapRad, placedBounds)) continue;
                    if (!isSector2OldTown && rng.NextDouble() > 0.84) continue;

                    placedBounds.Add(new Vector4(plotXZ.x, plotXZ.y, overlapRad, 0f));

                    int upperStoreys = isSector2OldTown ? rng.Next(1, 4) : rng.Next(4, 8);
                    Material facadeMat = PickSectorFacade(sectorId, palette, rng);
                    Material fasciaMat = signPalette[(plotCount + (side > 0 ? 1 : 0)) % signPalette.Length];
                    Material chajjaMat = (plotCount % 3 == 0) ? palette.RoofShedBlue : palette.FacadeConcreteGrey;

                    const float groundH = 3.6f;
                    const float floorH = 3.1f;
                    float upperH = upperStoreys * floorH;
                    float nomFrontZ = depthZ * 0.5f;

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH * 0.5f, -0.22f),
                        new Vector3(frontageW, groundH, depthZ - 0.44f), palette.FacadeConcreteGrey);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(-frontageW * 0.44f, groundH * 0.5f, nomFrontZ - 0.20f),
                        new Vector3(frontageW * 0.12f, groundH, 0.40f), facadeMat);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(+frontageW * 0.44f, groundH * 0.5f, nomFrontZ - 0.20f),
                        new Vector3(frontageW * 0.12f, groundH, 0.40f), facadeMat);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 1.40f, nomFrontZ - 0.32f),
                        new Vector3(frontageW * 0.76f, 2.65f, 0.24f), palette.ShopShutterDark);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 3.75f, nomFrontZ + 0.45f),
                        new Vector3(frontageW, 0.22f, 1.10f), chajjaMat);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 3.22f, nomFrontZ + 0.08f),
                        new Vector3(frontageW * 0.86f, 0.72f, 0.20f), fasciaMat);
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH + upperH * 0.5f, -0.06f),
                        new Vector3(frontageW * 0.96f, upperH, depthZ - 0.12f), facadeMat);

                    int windowStep = upperStoreys > 4 ? 2 : 1;
                    for (int f = 0; f < upperStoreys; f += windowStep)
                    {
                        float winY = groundH + f * floorH + floorH * 0.52f;
                        AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                            new Vector3(0f, winY, nomFrontZ - 0.09f),
                            new Vector3(frontageW * 0.78f, 0.90f, 0.10f), palette.ShopShutterDark);
                    }

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH + upperH + 0.28f, -0.06f),
                        new Vector3(frontageW * 1.02f, 0.56f, depthZ), palette.FacadeConcreteGrey);

                    string matchedOsm = ConsumeNearestNamedOsm(plotXZ, 35.0f, osmPois);
                    signCandidates.Add(new PlotSignCandidate
                    {
                        SignWorldPos = plotCenter + plotRot * new Vector3(0f, 3.22f, nomFrontZ + 0.22f),
                        SignWorldRot = Quaternion.LookRotation(-toRoad, Vector3.up),
                        BoardWidth = frontageW * 0.78f,
                        SignMaterial = fasciaMat,
                        MatchedOsmName = matchedOsm,
                        SectorId = sectorId
                    });

                    plotCount++;
                }

                d += stepAlong;
            }

            return plotCount;
        }

        private static int AddSubRoadFlankingBuildingsToBuckets(
            BakedSplineAsset baked,
            PaletteSet palette,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks,
            List<HeroClearZone> heroClearZones,
            List<OpenGroundZone> openGrounds,
            List<KalyanRoadAndChowkBuilder.SubRoadStubData> stubs,
            List<Vector4> placedBounds,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            if (stubs == null || stubs.Count == 0) return 0;

            System.Random rng = new System.Random(2026056);
            int added = 0;

            for (int s = 0; s < stubs.Count; s++)
            {
                KalyanRoadAndChowkBuilder.SubRoadStubData stub = stubs[s];
                if (stub.Width < 8.0f || stub.Points3D.Count < 2) continue;

                float accum = 0f;
                float nextSpawnDist = 18.0f;

                for (int k = 0; k < stub.Points3D.Count - 1; k++)
                {
                    Vector3 a = stub.Points3D[k];
                    Vector3 b = stub.Points3D[k + 1];
                    Vector2 segXZ = new Vector2(b.x - a.x, b.z - a.z);
                    float segLen = segXZ.magnitude;
                    if (segLen < 0.25f) continue;

                    while (accum + segLen >= nextSpawnDist && nextSpawnDist <= 46.0f)
                    {
                        float u = (nextSpawnDist - accum) / segLen;
                        Vector3 onRoad = Vector3.Lerp(a, b, Mathf.Clamp01(u));
                        Vector2 onRoadXZ = new Vector2(onRoad.x, onRoad.z);

                        int nearMainIdx = FindNearestSampleIndex(onRoadXZ, baked, out float distFromMain);
                        float minMainClear = GetMaxOuterExtent(baked, nearMainIdx) + FootpathOuterMargin + 10.0f;
                        if (distFromMain >= minMainClear && distFromMain <= 56.0f && baked.Positions[nearMainIdx].y < SubRoadFlyoverThresholdY)
                        {
                            Vector3 dir = new Vector3(segXZ.x / segLen, 0f, segXZ.y / segLen);
                            Vector3 right = Vector3.Cross(Vector3.up, dir).normalized;

                            for (int side = -1; side <= 1; side += 2)
                            {
                                float frontageW = 10.5f + (float)rng.NextDouble() * 2.5f;
                                float depthZ = 8.5f + (float)rng.NextDouble() * 2.0f;
                                float offset = stub.Width * 0.5f + 3.0f + depthZ * 0.5f;

                                Vector3 plotCenter = new Vector3(
                                    onRoad.x + right.x * (side * offset),
                                    0f,
                                    onRoad.z + right.z * (side * offset));
                                Vector2 plotXZ = new Vector2(plotCenter.x, plotCenter.z);
                                Quaternion plotRot = Quaternion.LookRotation(-right * side, Vector3.up);
                                float radCheck = Mathf.Max(frontageW, depthZ) * 0.55f;

                                if (KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(plotXZ, chowks, KalyanRoadAndChowkBuilder.ChowkBuildingClearMargin + radCheck)) continue;
                                if (!IsFootprintClearOfAllRoadCurves(plotCenter, plotRot, frontageW, depthZ, baked)) continue;
                                if (!IsPlotClearOfSubRoads(plotCenter, plotRot, frontageW, depthZ, stubs)) continue;
                                if (OverlapsHeroZone(nearMainIdx * BakedSplineAsset.SampleIntervalMeters, side, plotXZ, radCheck, baked.TotalLength, heroClearZones)) continue;
                                if (OverlapsOpenGround(plotXZ, radCheck, openGrounds)) continue;

                                float rad = Mathf.Min(frontageW, depthZ) * 0.45f;
                                if (OverlapsExistingPlot(plotXZ, rad, placedBounds)) continue;

                                placedBounds.Add(new Vector4(plotXZ.x, plotXZ.y, rad, 0f));

                                int storeys = rng.Next(2, 4);
                                float bHeight = storeys * 3.2f;
                                Material facadeMat = PickSectorFacade(1, palette, rng);

                                AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                                    new Vector3(0f, bHeight * 0.5f, 0f),
                                    new Vector3(frontageW, bHeight, depthZ), facadeMat);
                                AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                                    new Vector3(0f, 1.35f, depthZ * 0.5f - 0.12f),
                                    new Vector3(frontageW * 0.72f, 2.5f, 0.25f), palette.ShopShutterDark);

                                added++;
                            }
                        }

                        nextSpawnDist += 16.0f;
                    }

                    accum += segLen;
                }
            }

            return added;
        }

        private static int PlaceRoadSignLabels(List<PlotSignCandidate> candidates, Transform parent, PaletteSet palette)
        {
            if (palette.SharedFont == null || palette.SharedFontMat == null || candidates.Count == 0) return 0;

            Color32 darkInk = new Color32(28, 30, 36, 255);
            int placed = 0;

            for (int i = 0; i < candidates.Count; i++)
            {
                PlotSignCandidate cand = candidates[i];
                if (string.IsNullOrEmpty(cand.MatchedOsmName)) continue;

                Color textCol = (cand.SignMaterial == palette.SignYellow) ? darkInk : Color.white;
                CreateSharedTmpLabel($"OSM_PlotSign_{placed:00}", parent,
                    cand.SignWorldPos, cand.SignWorldRot,
                    new Vector2(cand.BoardWidth, 0.60f), cand.MatchedOsmName.ToUpperInvariant(),
                    textCol, 1.0f, 4.4f, palette.SharedFont, palette.SharedFontMat);
                placed++;
            }

            KalyanVisualStyleSO style = AssetDatabase.LoadAssetAtPath<KalyanVisualStyleSO>(VisualStylePath);
            string[] fallbackNames = (style != null && style.ShopNames != null && style.ShopNames.Length > 0)
                ? style.ShopNames
                : KalyanVisualStyleSO.CreateDefaultShopNames();

            int fallbackIdx = 0;
            for (int i = 0; i < candidates.Count && placed < 18; i++)
            {
                PlotSignCandidate cand = candidates[i];
                if (!string.IsNullOrEmpty(cand.MatchedOsmName)) continue;
                if (cand.SectorId != 1 && (i % 5 != 0)) continue;
                if (cand.SectorId == 1 && (i % 3 != 0)) continue;

                string shopName = fallbackNames[fallbackIdx % fallbackNames.Length];
                fallbackIdx++;

                Color textCol = (cand.SignMaterial == palette.SignYellow) ? darkInk : Color.white;
                CreateSharedTmpLabel($"ShopSign_{placed:00}", parent,
                    cand.SignWorldPos, cand.SignWorldRot,
                    new Vector2(cand.BoardWidth, 0.60f), shopName,
                    textCol, 1.0f, 4.4f, palette.SharedFont, palette.SharedFontMat);
                placed++;
            }

            return placed;
        }

        private static int EmitCombinedChunks(
            Transform combinedRoot,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            const float spatialTileMeters = 300.0f;
            int chunkTotal = 0;
            Dictionary<long, List<CombineInstance>> cellMap = new Dictionary<long, List<CombineInstance>>(64);
            List<CombineInstance> currentChunk = new List<CombineInstance>(128);

            foreach (KeyValuePair<Material, List<CombineInstance>> kvp in buckets)
            {
                Material mat = kvp.Key;
                List<CombineInstance> items = kvp.Value;
                if (mat == null || items.Count == 0) continue;

                cellMap.Clear();
                for (int i = 0; i < items.Count; i++)
                {
                    Mesh mesh = items[i].mesh;
                    if (mesh == null || mesh.vertexCount == 0) continue;

                    Vector3 c = mesh.bounds.center;
                    int gx = Mathf.FloorToInt(c.x / spatialTileMeters);
                    int gz = Mathf.FloorToInt(c.z / spatialTileMeters);
                    long key = ((long)gx << 32) ^ (uint)gz;
                    if (!cellMap.TryGetValue(key, out List<CombineInstance> cellList))
                    {
                        cellList = new List<CombineInstance>(32);
                        cellMap[key] = cellList;
                    }
                    cellList.Add(items[i]);
                }

                int subIdx = 0;
                foreach (KeyValuePair<long, List<CombineInstance>> cellKvp in cellMap)
                {
                    List<CombineInstance> cellItems = cellKvp.Value;
                    currentChunk.Clear();
                    int currentVerts = 0;

                    for (int i = 0; i < cellItems.Count; i++)
                    {
                        int vCount = cellItems[i].mesh.vertexCount;
                        if (currentChunk.Count > 0 && currentVerts + vCount > MaxCombineVertsPerChunk)
                        {
                            CreateCombinedChunkObject(combinedRoot, mat, subIdx++, currentChunk);
                            chunkTotal++;
                            currentChunk.Clear();
                            currentVerts = 0;
                        }

                        currentChunk.Add(cellItems[i]);
                        currentVerts += vCount;
                    }

                    if (currentChunk.Count > 0)
                    {
                        CreateCombinedChunkObject(combinedRoot, mat, subIdx++, currentChunk);
                        chunkTotal++;
                    }
                }
            }

            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }

            return chunkTotal;
        }

        private static void CreateCombinedChunkObject(
            Transform parent,
            Material mat,
            int chunkIndex,
            List<CombineInstance> instances)
        {
            string safeMatName = mat.name.Replace(" ", "_");
            Mesh combined = new Mesh { name = $"KalyanCombined_{safeMatName}_{chunkIndex:00}" };
            combined.CombineMeshes(instances.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combined.RecalculateBounds();

            string assetPath = $"{MeshesFolder}/{combined.name}.asset";
            AssetDatabase.CreateAsset(combined, assetPath);
            Mesh savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);

            GameObject go = new GameObject($"Chunk_{safeMatName}_{chunkIndex:00}");
            go.transform.SetParent(parent, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            bool castShadows = safeMatName.StartsWith("Mat_Facade_", StringComparison.Ordinal) &&
                               safeMatName != "Mat_Facade_ConcreteGrey";
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        private static void VerifyScootyStatsAsset()
        {
            ScootyStatsSO stats = AssetDatabase.LoadAssetAtPath<ScootyStatsSO>(ScootyStatsPath);
            if (stats == null)
            {
                throw new FileNotFoundException($"Missing Scooty stats asset at {ScootyStatsPath}");
            }

            SerializedObject so = new SerializedObject(stats);
            SerializedProperty topSpeed = so.FindProperty("_topSpeedKmh");
            SerializedProperty accel = so.FindProperty("_acceleration");
            SerializedProperty boostMult = so.FindProperty("_boostMultiplier");
            bool changed = false;

            if (topSpeed != null && topSpeed.floatValue < 120f)
            {
                topSpeed.floatValue = 125f;
                changed = true;
            }
            if (accel != null && accel.floatValue < 24f)
            {
                accel.floatValue = 28f;
                changed = true;
            }
            if (boostMult != null && boostMult.floatValue < 1.50f)
            {
                boostMult.floatValue = 1.55f;
                changed = true;
            }

            if (changed)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(stats);
            }
        }

        public static void WireAndSnapPlayerScootyAndCamera(
            BakedSplineAsset baked,
            List<KalyanRoadAndChowkBuilder.ResolvedChowk> chowks = null)
        {
            ScootyMotor motor = UnityEngine.Object.FindFirstObjectByType<ScootyMotor>(FindObjectsInactive.Include);
            if (motor == null)
            {
                throw new InvalidOperationException("No ScootyMotor found in 02_KalyanLoop.unity.");
            }

            // Spawn on TrackRoad at Durgadi Circle (t = 0) in Left Carriageway outside the circular Durgadi Statue Island
            baked.EvaluateCorridorAtDistance(0f, out Vector3 center0, out Vector3 tangent, out Vector3 right, out float leftW, out _, out float divW, out _);
            Vector3 flatFwd = new Vector3(tangent.x, 0f, tangent.z);
            flatFwd = flatFwd.sqrMagnitude > 0.0001f ? flatFwd.normalized : Vector3.forward;

            float lateralOffset = -(divW * 0.5f + leftW * 0.5f);
            Vector3 lanePos = center0 + right * lateralOffset;

            if (chowks != null && chowks.Count > 0)
            {
                Vector2 laneXZ = new Vector2(lanePos.x, lanePos.z);
                if (KalyanRoadAndChowkBuilder.IsPointInsideAnyChowk(laneXZ, chowks, 0f, out KalyanRoadAndChowkBuilder.ResolvedChowk ch))
                {
                    float minClearRadius = Mathf.Min(ch.PlazaRadius - 2.5f, ch.IslandRadius + 3.2f);
                    float distFromChowk = Vector2.Distance(laneXZ, ch.CenterXZ);
                    if (distFromChowk < minClearRadius)
                    {
                        Vector2 leftDir = new Vector2(-right.x, -right.z).normalized;
                        Vector2 safeXZ = ch.CenterXZ + leftDir * minClearRadius;
                        lanePos = new Vector3(safeXZ.x, center0.y, safeXZ.y);
                    }
                }
            }

            Quaternion startRot = Quaternion.LookRotation(flatFwd, Vector3.up);
            Vector3 scootyPos = lanePos + Vector3.up * 0.65f;

            motor.transform.SetPositionAndRotation(scootyPos, startRot);

            int scootyLayer = LayerMask.NameToLayer("Scooty");
            if (scootyLayer >= 0) motor.gameObject.layer = scootyLayer;

            Rigidbody rb = motor.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.useGravity = true;
                rb.isKinematic = false;
                rb.constraints |= RigidbodyConstraints.FreezeRotation;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                EditorUtility.SetDirty(rb);
            }

            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            ScootyStatsSO stats = AssetDatabase.LoadAssetAtPath<ScootyStatsSO>(ScootyStatsPath);
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int trackRoadMaskBit = trackRoadLayer >= 0 ? (1 << trackRoadLayer) : 0;

            MonoBehaviour localInput = FindMonoBehaviourByTypeName("LocalScootyInput", motor.gameObject);

            SerializedObject motorSo = new SerializedObject(motor);
            if (runner != null) motorSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            if (stats != null) motorSo.FindProperty("_stats").objectReferenceValue = stats;
            if (localInput != null) motorSo.FindProperty("_inputProviderBehaviour").objectReferenceValue = localInput;
            motorSo.FindProperty("_roadCenterNodesRoot").objectReferenceValue = null;
            motorSo.FindProperty("_bakedSpline").objectReferenceValue = baked;
            SerializedProperty maskProp = motorSo.FindProperty("_trackRoadMask");
            if (trackRoadMaskBit != 0 && (maskProp.intValue & trackRoadMaskBit) == 0)
            {
                maskProp.intValue |= trackRoadMaskBit;
            }
            motorSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(motor);

            Camera mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
            if (mainCam != null)
            {
                Vector3 camPos = scootyPos - flatFwd * 5.8f + Vector3.up * 2.55f;
                Vector3 lookTarget = scootyPos + flatFwd * 3.5f + Vector3.up * 1.05f;
                mainCam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation((lookTarget - camPos).normalized, Vector3.up));
                mainCam.useOcclusionCulling = false;
                if (mainCam.farClipPlane > 480f) mainCam.farClipPlane = 480f;
                EditorUtility.SetDirty(mainCam);
                EditorUtility.SetDirty(mainCam.transform);
            }
        }

        private static void VerifySceneGameplayReferences()
        {
            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            ScootyMotor motor = UnityEngine.Object.FindFirstObjectByType<ScootyMotor>(FindObjectsInactive.Include);
            Camera mainCam = Camera.main ?? UnityEngine.Object.FindFirstObjectByType<Camera>(FindObjectsInactive.Include);
            MonoBehaviour localInput = FindMonoBehaviourByTypeName("LocalScootyInput");
            MonoBehaviour scootyView = FindMonoBehaviourByTypeName("ScootyView");
            MonoBehaviour debugHud = FindMonoBehaviourByTypeName("RaceDebugHUD");
            MonoBehaviour webBridge = FindMonoBehaviourByTypeName("WebBridge");

            if (runner == null || motor == null || mainCam == null || localInput == null || scootyView == null || debugHud == null)
            {
                throw new InvalidOperationException("Required gameplay component missing in 02_KalyanLoop.unity.");
            }

            SerializedObject lsiSo = new SerializedObject(localInput);
            lsiSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            lsiSo.FindProperty("_motor").objectReferenceValue = motor;
            lsiSo.FindProperty("allowDebugHotkeys").boolValue = true;
            lsiSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(localInput);

            SerializedObject viewSo = new SerializedObject(scootyView);
            viewSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            viewSo.FindProperty("_motor").objectReferenceValue = motor;
            viewSo.FindProperty("_chaseCamera").objectReferenceValue = mainCam;
            viewSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(scootyView);
            AssertNoMissingSerializedRefs(scootyView, new[] { "_steeringPivot", "_frontWheel", "_rearWheel" });

            SerializedObject hudSo = new SerializedObject(debugHud);
            hudSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            hudSo.FindProperty("_motor").objectReferenceValue = motor;
            hudSo.FindProperty("_localInput").objectReferenceValue = localInput;
            hudSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(debugHud);
            AssertNoMissingSerializedRefs(debugHud, Array.Empty<string>());

            if (webBridge != null)
            {
                SerializedObject wbSo = new SerializedObject(webBridge);
                wbSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
                wbSo.FindProperty("_localInput").objectReferenceValue = localInput;
                wbSo.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(webBridge);
                AssertNoMissingSerializedRefs(webBridge, Array.Empty<string>());
            }

            AssertNoMissingSerializedRefs(motor, new[] { "_roadCenterNodesRoot" });
            AssertNoMissingSerializedRefs(localInput, Array.Empty<string>());

            MonoBehaviour minimapCtrl = FindMonoBehaviourByTypeName("MinimapController");
            if (minimapCtrl != null)
            {
                AssertNoMissingSerializedRefs(minimapCtrl, Array.Empty<string>());
            }
        }

        private static MonoBehaviour FindMonoBehaviourByTypeName(string typeName, GameObject preferOn = null)
        {
            if (preferOn != null)
            {
                MonoBehaviour[] local = preferOn.GetComponents<MonoBehaviour>();
                for (int i = 0; i < local.Length; i++)
                {
                    if (local[i] != null && local[i].GetType().Name == typeName) return local[i];
                }
            }

            MonoBehaviour[] all = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].GetType().Name == typeName) return all[i];
            }
            return null;
        }

        private static void AssertNoMissingSerializedRefs(MonoBehaviour mb, string[] optionalFieldNames)
        {
            SerializedObject so = new SerializedObject(mb);
            SerializedProperty prop = so.GetIterator();
            while (prop.NextVisible(true))
            {
                if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                bool isOptional = false;
                for (int i = 0; i < optionalFieldNames.Length; i++)
                {
                    if (prop.name == optionalFieldNames[i]) { isOptional = true; break; }
                }
                if (!isOptional && prop.objectReferenceValue == null)
                {
                    throw new InvalidOperationException($"Missing serialized reference {mb.GetType().Name}.{prop.name} on {mb.name}");
                }
            }
        }

        private static void GetHeroFootprintDimensions(string type, out float halfW, out float halfDepth)
        {
            switch (type)
            {
                case "Fort": halfW = 14f; halfDepth = 9f; break;
                case "OpenGround": halfW = 22f; halfDepth = 15f; break;
                case "ClockTower": halfW = 5f; halfDepth = 4f; break;
                case "Mall": halfW = 13f; halfDepth = 10f; break;
                case "Hotel": halfW = 9f; halfDepth = 7f; break;
                case "BridgeArch": halfW = 27f; halfDepth = 7f; break;
                case "TwinTower": halfW = 14f; halfDepth = 8f; break;
                default: halfW = 9f; halfDepth = 7f; break;
            }
        }

        private static bool IsInsideJunctionOpening(
            float distAlongSpline, int sideSign, float totalLen,
            List<JunctionOpening> openings, float extraHalfMargin)
        {
            if (openings == null || openings.Count == 0) return false;
            for (int i = 0; i < openings.Count; i++)
            {
                JunctionOpening op = openings[i];
                if (op.Side != sideSign) continue;
                float delta = Mathf.Abs(distAlongSpline - op.SplineDistance);
                float wrapped = Mathf.Min(delta, totalLen - delta);
                if (wrapped < op.OpeningWidth * 0.5f + extraHalfMargin) return true;
            }
            return false;
        }

        private static bool OverlapsHeroZone(
            float distAlongSpline, int sideSign, Vector2 plotXZ, float plotRadius,
            float totalLen, List<HeroClearZone> zones)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                HeroClearZone z = zones[i];
                float dx = z.CenterXZ.x - plotXZ.x;
                float dz = z.CenterXZ.y - plotXZ.y;
                float r = z.FootprintRadius + plotRadius;
                if (dx * dx + dz * dz < r * r) return true;

                if (z.IsCorridorHero && z.SideSign == sideSign)
                {
                    float delta = Mathf.Abs(distAlongSpline - z.CenterSplineDist);
                    float wrappedDelta = Mathf.Min(delta, totalLen - delta);
                    if (wrappedDelta < z.HalfSpanAlongRoad + 5.0f) return true;
                }
            }
            return false;
        }

        private static bool OverlapsOpenGround(Vector2 plotXZ, float plotRadius, List<OpenGroundZone> openGrounds)
        {
            for (int i = 0; i < openGrounds.Count; i++)
            {
                OpenGroundZone g = openGrounds[i];
                float dx = g.CenterXZ.x - plotXZ.x;
                float dz = g.CenterXZ.y - plotXZ.y;
                float r = g.Radius + plotRadius;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        private static bool IsPlotClearOfSubRoads(
            Vector3 center, Quaternion rot, float widthX, float depthZ, List<KalyanRoadAndChowkBuilder.SubRoadStubData> stubs)
        {
            if (stubs == null || stubs.Count == 0) return true;
            Vector3 rx = rot * Vector3.right * (widthX * 0.48f);
            Vector3 fz = rot * Vector3.forward * (depthZ * 0.48f);
            Vector2[] checkPts =
            {
                new Vector2(center.x, center.z),
                new Vector2(center.x - rx.x + fz.x, center.z - rx.z + fz.z),
                new Vector2(center.x + rx.x + fz.x, center.z + rx.z + fz.z),
                new Vector2(center.x - rx.x - fz.x, center.z - rx.z - fz.z),
                new Vector2(center.x + rx.x - fz.x, center.z + rx.z - fz.z)
            };

            for (int s = 0; s < stubs.Count; s++)
            {
                KalyanRoadAndChowkBuilder.SubRoadStubData stub = stubs[s];
                float minClearSq = (stub.Width * 0.5f + SubRoadBuildingClearance) * (stub.Width * 0.5f + SubRoadBuildingClearance);
                List<Vector3> pts = stub.Points3D;
                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Vector2 a = new Vector2(pts[k].x, pts[k].z);
                    Vector2 b = new Vector2(pts[k + 1].x, pts[k + 1].z);
                    for (int c = 0; c < checkPts.Length; c++)
                    {
                        if (DistancePointToSegmentSqXZ(checkPts[c], a, b) < minClearSq) return false;
                    }
                }
            }
            return true;
        }

        private static bool IsFootprintClearOfAllRoadCurves(
            Vector3 center, Quaternion rot, float widthX, float depthZ, BakedSplineAsset baked)
        {
            Vector3[] samples = baked.Positions;
            Vector3[] rights = baked.RightVectors;
            Vector3 rx = rot * Vector3.right * (widthX * 0.5f);
            Vector3 fz = rot * Vector3.forward * (depthZ * 0.5f);

            Vector2[] checkPts =
            {
                new Vector2(center.x, center.z),
                new Vector2(center.x - rx.x + fz.x, center.z - rx.z + fz.z),
                new Vector2(center.x + rx.x + fz.x, center.z + rx.z + fz.z),
                new Vector2(center.x - rx.x - fz.x, center.z - rx.z - fz.z),
                new Vector2(center.x + rx.x - fz.x, center.z + rx.z - fz.z),
                new Vector2(center.x + fz.x, center.z + fz.z),
                new Vector2(center.x - fz.x, center.z - fz.z),
                new Vector2(center.x - rx.x, center.z - rx.z),
                new Vector2(center.x + rx.x, center.z + rx.z)
            };

            for (int c = 0; c < checkPts.Length; c++)
            {
                Vector2 pt = checkPts[c];
                for (int s = 0; s < samples.Length; s += 2)
                {
                    float dx = pt.x - samples[s].x;
                    float dz = pt.y - samples[s].z;
                    float sideDot = (rights != null && s < rights.Length) ? (dx * rights[s].x + dz * rights[s].z) : 0f;
                    int sideSign = sideDot >= 0f ? 1 : -1;
                    float minClear = GetSideOuterExtent(baked, s, sideSign) + FootpathOuterMargin;
                    if (dx * dx + dz * dz < minClear * minClear) return false;
                }
            }
            return true;
        }

        private static float GetSideOuterExtent(BakedSplineAsset baked, int sampleIdx, int sideSign)
        {
            if (baked.LeftCarriagewayWidths != null && baked.RightCarriagewayWidths != null && baked.DividerWidths != null &&
                sampleIdx >= 0 && sampleIdx < baked.LeftCarriagewayWidths.Length)
            {
                float halfDiv = baked.DividerWidths[sampleIdx] * 0.5f;
                return halfDiv + (sideSign < 0 ? baked.LeftCarriagewayWidths[sampleIdx] : baked.RightCarriagewayWidths[sampleIdx]);
            }

            if (baked.RoadWidths != null && sampleIdx >= 0 && sampleIdx < baked.RoadWidths.Length)
            {
                return baked.RoadWidths[sampleIdx] * 0.5f;
            }
            return 8.5f;
        }

        private static float GetMaxOuterExtent(BakedSplineAsset baked, int sampleIdx)
        {
            return Mathf.Max(GetSideOuterExtent(baked, sampleIdx, -1), GetSideOuterExtent(baked, sampleIdx, +1));
        }

        private static bool OverlapsExistingPlot(Vector2 plotXZ, float rad, List<Vector4> placedBounds)
        {
            for (int i = 0; i < placedBounds.Count; i++)
            {
                Vector4 b = placedBounds[i];
                float dx = b.x - plotXZ.x;
                float dz = b.y - plotXZ.y;
                float minD = b.z + rad;
                if (dx * dx + dz * dz < minD * minD) return true;
            }
            return false;
        }

        private static float DistancePointToSegmentSqXZ(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 proj = a + ab * t;
            return (p - proj).sqrMagnitude;
        }

        private static string ConsumeNearestNamedOsm(Vector2 posXZ, float maxRadius, List<NamedOsmPoi> list)
        {
            int best = -1;
            float bestSq = maxRadius * maxRadius;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Used) continue;
                float sq = (list[i].PosXZ - posXZ).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            if (best < 0) return "";
            NamedOsmPoi item = list[best];
            item.Used = true;
            list[best] = item;
            return item.Name;
        }

        private static Material PickSectorFacade(byte sectorId, PaletteSet palette, System.Random rng)
        {
            double roll = rng.NextDouble();
            if (sectorId == 1)
            {
                if (roll < 0.35) return palette.FacadeOchre;
                if (roll < 0.65) return palette.FacadeTerracotta;
                if (roll < 0.85) return palette.FacadeConcreteGrey;
                return palette.FacadeCream;
            }
            if (roll < 0.36) return palette.FacadeCream;
            if (roll < 0.64) return palette.FacadePastelBlue;
            if (roll < 0.86) return palette.FacadeOchre;
            return palette.FacadeConcreteGrey;
        }

        private static Material MapHexToPaletteMaterial(string hex, PaletteSet palette, Material fallback)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color target)) return fallback;
            Material[] mats =
            {
                palette.FacadeCream, palette.FacadeOchre, palette.FacadeTerracotta,
                palette.FacadePastelBlue, palette.FacadeConcreteGrey, palette.FortBasaltStone,
                palette.ShopShutterDark, palette.RoofShedBlue, palette.SignRed,
                palette.SignBlue, palette.SignGreen, palette.SignYellow
            };

            Material best = fallback;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null || !m.HasProperty("_BaseColor")) continue;
                Color c = m.GetColor("_BaseColor");
                float dr = c.r - target.r;
                float dg = c.g - target.g;
                float db = c.b - target.b;
                float dSq = dr * dr + dg * dg + db * db;
                if (dSq < bestDistSq) { bestDistSq = dSq; best = m; }
            }
            return best;
        }

        private static void AddLocalBoxToBucket(
            Dictionary<Material, List<CombineInstance>> buckets, List<Mesh> tempMeshes,
            Vector3 rootPos, Quaternion rootRot, Vector3 localCenter, Vector3 size, Material mat)
        {
            Vector3 worldPos = rootPos + rootRot * localCenter;
            AddCombineMesh(buckets, tempMeshes, mat, BuildTransformedBoxMesh(worldPos, rootRot, size));
        }

        private static void AddCombineMesh(
            Dictionary<Material, List<CombineInstance>> buckets, List<Mesh> tempMeshes,
            Material mat, Mesh mesh)
        {
            if (mat == null || mesh == null || mesh.vertexCount == 0) return;
            if (!buckets.TryGetValue(mat, out List<CombineInstance> list))
            {
                list = new List<CombineInstance>(128);
                buckets[mat] = list;
            }
            list.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.identity });
            tempMeshes.Add(mesh);
        }

        private static Mesh BuildTransformedBoxMesh(Vector3 worldCenter, Quaternion worldRot, Vector3 size)
        {
            float hx = size.x * 0.5f;
            float hy = size.y * 0.5f;
            float hz = size.z * 0.5f;

            Vector3[] c =
            {
                worldCenter + worldRot * new Vector3(-hx, -hy,  hz),
                worldCenter + worldRot * new Vector3( hx, -hy,  hz),
                worldCenter + worldRot * new Vector3( hx,  hy,  hz),
                worldCenter + worldRot * new Vector3(-hx,  hy,  hz),
                worldCenter + worldRot * new Vector3(-hx, -hy, -hz),
                worldCenter + worldRot * new Vector3( hx, -hy, -hz),
                worldCenter + worldRot * new Vector3( hx,  hy, -hz),
                worldCenter + worldRot * new Vector3(-hx,  hy, -hz)
            };

            Vector3[] verts =
            {
                c[0], c[1], c[2], c[3],
                c[5], c[4], c[7], c[6],
                c[4], c[0], c[3], c[7],
                c[1], c[5], c[6], c[2],
                c[3], c[2], c[6], c[7]
            };

            Vector2[] uvs = new Vector2[20];
            for (int i = 0; i < 20; i += 4)
            {
                uvs[i] = new Vector2(0f, 0f);
                uvs[i + 1] = new Vector2(1f, 0f);
                uvs[i + 2] = new Vector2(1f, 1f);
                uvs[i + 3] = new Vector2(0f, 1f);
            }

            int[] tris =
            {
                0, 1, 2, 0, 2, 3,
                4, 5, 6, 4, 6, 7,
                8, 9, 10, 8, 10, 11,
                12, 13, 14, 12, 14, 15,
                16, 17, 18, 16, 18, 19
            };

            Mesh m = new Mesh();
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateNormals();
            return m;
        }

        private static GameObject CreateStaticLocalPrimitive(
            PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (mat != null) mr.sharedMaterial = mat;
                bool majorMass = localScale.y >= 2.5f && Mathf.Max(localScale.x, localScale.z) >= 3.5f;
                mr.shadowCastingMode = majorMass ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }

            go.isStatic = true;
            return go;
        }

        private static void CreateSharedTmpLabel(
            string name, Transform parent, Vector3 worldPos, Quaternion worldRot,
            Vector2 rectSize, string text, Color color, float minSize, float maxSize,
            TMP_FontAsset sharedFont, Material sharedFontMat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.isStatic = true;

            TextMeshPro tmp = go.AddComponent<TextMeshPro>();
            tmp.font = sharedFont;
            tmp.fontSharedMaterial = sharedFontMat;
            tmp.text = text;
            tmp.color = color;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Truncate;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = minSize;
            tmp.fontSizeMax = maxSize;
            tmp.raycastTarget = false;

            RectTransform rt = tmp.GetComponent<RectTransform>();
            if (rt != null) rt.sizeDelta = rectSize;

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = sharedFontMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
        }

        private static void AddQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a); tris.Add(b); tris.Add(c);
            tris.Add(a); tris.Add(c); tris.Add(d);
        }

        private static Vector2 GpsToUnityXZ(double lat, double lon, TrackCorridorConfigSO config)
        {
            double dLat = lat - config.OriginLatitude;
            double dLon = lon - config.OriginLongitude;
            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            return new Vector2(
                (float)(dLon * 111320.0 * cosLat * config.TrackScale),
                (float)(dLat * 111132.0 * config.TrackScale));
        }

        private static int FindNearestSampleIndex(Vector2 posXZ, BakedSplineAsset baked, out float outDist)
        {
            Vector3[] positions = baked.Positions;
            int count = positions.Length;
            int bestIdx = 0;
            float bestSq = float.MaxValue;

            for (int i = 0; i < count; i += 4)
            {
                float dx = positions[i].x - posXZ.x;
                float dz = positions[i].z - posXZ.y;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }

            int start = Mathf.Max(0, bestIdx - 4);
            int end = Mathf.Min(count - 1, bestIdx + 4);
            for (int i = start; i <= end; i++)
            {
                float dx = positions[i].x - posXZ.x;
                float dz = positions[i].z - posXZ.y;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }

            outDist = Mathf.Sqrt(bestSq);
            return bestIdx;
        }

        private static void EnsureFolder(string assetFolderPath)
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
