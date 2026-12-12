using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Simulation;
using TMPro;
using UnityEditor;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Ticket 5E Builder: generates EditorOnly_MapReference, flat GroundPlane, continuous 2.8m raised footpaths,
    /// clean road-tangent-aligned street building plots, road center dividers, 30m streetlight poles,
    /// material-combined Static WebGL chunks (<= 60k verts), and perpendicular Hero Landmarks.
    /// </summary>
    public static class KalyanCorridorBuildingsAndLandmarks
    {
        public const string CombinedRootName = "KalyanCorridor_Combined";
        public const string SubRoadsRootName = "KalyanSubRoads_Combined";
        public const string HeroLandmarksRootName = "KalyanHeroLandmarks";
        public const string EditorMapPlaneName = "EditorOnly_MapReference";
        public const string CombinedModelsFolder = "Assets/_Project/Art/Models/CorridorCombined";
        public const string EditorMapMaterialPath = "Assets/_Project/Art/Materials/EditorOnly/Mat_EditorOnly_MapReference.mat";

        private const double MapMinLat = 19.2320;
        private const double MapMaxLat = 19.2485;
        private const double MapMinLon = 73.1160;
        private const double MapMaxLon = 73.1315;

        private const int MaxCombineVerticesPerChunk = 58000;
        private const float CurbOuterAnchorOffset = 0.35f;
        private const float FootpathWidthMeters = 2.8f;
        private const float FootpathHeightMeters = 0.22f;
        private const float FootpathOuterMargin = CurbOuterAnchorOffset + FootpathWidthMeters; // 3.15m from road half-width
        private const float GroundPlaneY = -0.05f;
        private const float SubRoadY = -0.02f;
        private const float MapRefY = -0.15f;
        private const float StreetlightSpacingMeters = 30.0f;
        private const float FlyoverThresholdY = 1.0f;
        private const float SubRoadFlyoverThresholdY = 1.5f;
        private const float SubRoadSearchRadiusMeters = 80.0f;
        private const float SubRoadClipRadiusMeters = 75.0f;
        private const float SubRoadBuildingClearanceMeters = 2.5f;
        private const float WideDividerMinRoadWidth = 12.5f;

        private struct SubRoadStub
        {
            public List<Vector3> Points3D;
            public float Width;
            public string Highway;
        }

        private struct JunctionOpening
        {
            public float SplineDistance;
            public int Side; // -1 Left, +1 Right
            public float SubRoadWidth;
            public float OpeningWidth;
            public float RoadHalfWidth;
            public Vector3 RoadPos;
            public Vector2 RoadTangentXZ;
            public Vector2 RoadRightXZ;
            public Vector2 OutwardDirXZ;
        }

        private struct NamedOsmLocation
        {
            public string Name;
            public Vector2 PosXZ;
            public bool Used;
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

        public static GameObject CreateOrReplaceEditorMapReference(TrackCorridorConfigSO config)
        {
            GameObject existing = GameObject.Find(EditorMapPlaneName);
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing);

            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            float zMin = (float)((MapMinLat - config.OriginLatitude) * 111132.0 * config.TrackScale);
            float zMax = (float)((MapMaxLat - config.OriginLatitude) * 111132.0 * config.TrackScale);
            float xMin = (float)((MapMinLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale);
            float xMax = (float)((MapMaxLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale);

            float sizeX = Mathf.Abs(xMax - xMin);
            float sizeZ = Mathf.Abs(zMax - zMin);
            Vector3 center = new Vector3((xMin + xMax) * 0.5f, MapRefY, (zMin + zMax) * 0.5f);

            GameObject mapPlane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            mapPlane.name = EditorMapPlaneName;
            mapPlane.tag = "EditorOnly";
            mapPlane.transform.SetPositionAndRotation(center, Quaternion.Euler(90f, 0f, 0f));
            mapPlane.transform.localScale = new Vector3(sizeX, sizeZ, 1f);

            Collider col = mapPlane.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            Material mapMat = EnsureEditorMapMaterial();
            MeshRenderer mr = mapPlane.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mapMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            return mapPlane;
        }

        public static void BuildCorridorAndLandmarks(
            string osmGeoJsonPath,
            string subRoadsGeoJsonPath,
            string landmarksJsonPath,
            TrackCorridorConfigSO corridorConfig,
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            out int streetPlotCount,
            out int heroLandmarksPlaced,
            out int combinedChunkCount,
            out int corridorSignCount,
            out int subRoadStubCount,
            out int junctionOpeningCount)
        {
            streetPlotCount = 0;
            heroLandmarksPlaced = 0;
            combinedChunkCount = 0;
            corridorSignCount = 0;
            subRoadStubCount = 0;
            junctionOpeningCount = 0;

            CreateOrReplaceEditorMapReference(corridorConfig);

            TMP_FontAsset sharedFont = style.SharedFontAsset;
            Material sharedFontMat = sharedFont != null ? sharedFont.material : null;

            List<NamedOsmLocation> osmNamedLocations = ParseOsmNamedLocations(osmGeoJsonPath, corridorConfig, baked);
            List<LandmarkRecord> landmarks = ParseLandmarksJson(landmarksJsonPath);
            List<SubRoadStub> subRoadStubs = ParseAndClipSubRoads(subRoadsGeoJsonPath, corridorConfig, baked);
            List<JunctionOpening> junctionOpenings = DetectGroundLevelJunctions(subRoadStubs, baked);

            subRoadStubCount = subRoadStubs.Count;
            junctionOpeningCount = junctionOpenings.Count;

            GameObject heroRoot = new GameObject(HeroLandmarksRootName);
            heroRoot.isStatic = true;

            GameObject combinedRoot = new GameObject(CombinedRootName);
            combinedRoot.isStatic = true;

            GameObject signLabelsRoot = new GameObject("Street_SignLabels");
            signLabelsRoot.transform.SetParent(combinedRoot.transform, false);
            signLabelsRoot.isStatic = true;

            List<HeroClearZone> heroClearZones = new List<HeroClearZone>(16);

            // 1. Place individually editable Hero Landmarks strictly perpendicular to road tangent behind 2.8m footpath
            for (int i = 0; i < landmarks.Count; i++)
            {
                LandmarkRecord lm = landmarks[i];
                if (Math.Abs(lm.Lat) < 0.0001 && Math.Abs(lm.Lon) < 0.0001) continue;

                HeroClearZone clearZone = BuildHeroLandmark(
                    lm, heroRoot.transform, corridorConfig, baked, style, sharedFont, sharedFontMat);
                heroClearZones.Add(clearZone);
                heroLandmarksPlaced++;
            }

            // 2. Build combine buckets for GroundPlane, Footpaths (with junction breaks), Barricades, Dividers, Streetlights, and Street Plots
            Dictionary<Material, List<CombineInstance>> buckets = new Dictionary<Material, List<CombineInstance>>(14);
            List<Mesh> tempMeshes = new List<Mesh>(2048);

            // Keep GroundPlane as a standalone Static collider-free child so Editor users can toggle it off
            // to inspect EditorOnly_MapReference (Y = -0.15m) underneath at any time.
            CreateGroundPlaneObject(combinedRoot.transform, corridorConfig);
            AddFootpathRibbonsToBuckets(baked, style.MatFacadeConcreteGrey, junctionOpenings, buckets, tempMeshes);
            AddJunctionBarricadesToBuckets(junctionOpenings, style, buckets, tempMeshes);
            AddCenterDividersToBuckets(baked, style, buckets, tempMeshes);
            AddStreetlightsToBuckets(baked, style, buckets, tempMeshes);

            List<PlotSignCandidate> signCandidates = new List<PlotSignCandidate>(128);
            List<Vector4> placedBounds = new List<Vector4>(360);
            streetPlotCount = AddRoadAlignedStreetPlotsToBuckets(
                corridorConfig,
                baked,
                style,
                heroClearZones,
                junctionOpenings,
                subRoadStubs,
                osmNamedLocations,
                placedBounds,
                buckets,
                tempMeshes,
                signCandidates);

            streetPlotCount += AddSubRoadFlankingBuildingsToBuckets(
                baked,
                style,
                heroClearZones,
                subRoadStubs,
                placedBounds,
                buckets,
                tempMeshes);

            corridorSignCount = PlaceRoadSignLabels(signCandidates, signLabelsRoot.transform, style, sharedFont, sharedFontMat);
            combinedChunkCount = EmitCombinedChunks(combinedRoot.transform, buckets, tempMeshes);

            // 3. Emit single combined zero-collider Static sub-road mesh (1 draw call)
            BuildCombinedSubRoadsObject(subRoadStubs, style);
        }

        private static void CreateGroundPlaneObject(Transform parent, TrackCorridorConfigSO config)
        {
            Material groundMat = AssetDatabase.LoadAssetAtPath<Material>(
                KalyanVisualDetailsTool.PaletteFolder + "/Mat_Fort_BasaltStone.mat");

            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            float zMin = (float)((MapMinLat - config.OriginLatitude) * 111132.0 * config.TrackScale) - 700f;
            float zMax = (float)((MapMaxLat - config.OriginLatitude) * 111132.0 * config.TrackScale) + 450f;
            float xMin = (float)((MapMinLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale) - 550f;
            float xMax = (float)((MapMaxLon - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale) + 550f;

            float sizeX = Mathf.Abs(xMax - xMin);
            float sizeZ = Mathf.Abs(zMax - zMin);
            Vector3 center = new Vector3((xMin + xMax) * 0.5f, GroundPlaneY, (zMin + zMax) * 0.5f);

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "GroundPlane";
            ground.transform.SetParent(parent, false);
            ground.transform.SetPositionAndRotation(center, Quaternion.Euler(90f, 0f, 0f));
            ground.transform.localScale = new Vector3(sizeX, sizeZ, 1f);

            Collider col = ground.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            MeshRenderer mr = ground.GetComponent<MeshRenderer>();
            if (mr != null && groundMat != null)
            {
                mr.sharedMaterial = groundMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            ground.isStatic = true;
        }

        private static void AddFootpathRibbonsToBuckets(
            BakedSplineAsset baked,
            Material fallback,
            List<JunctionOpening> junctionOpenings,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            Material footpathMat = AssetDatabase.LoadAssetAtPath<Material>(
                KalyanLoopTrackGeneratorWindow.BlockoutMaterialsFolder + "/Mat_CurbBarrier.mat");
            if (footpathMat == null) footpathMat = fallback;

            float totalLen = baked.TotalLength;
            const float step = 4.0f;
            int sliceCount = Mathf.Max(24, Mathf.CeilToInt(totalLen / step));

            Vector3[] centers = new Vector3[sliceCount];
            Vector3[] rights = new Vector3[sliceCount];
            float[] widths = new float[sliceCount];
            bool[] valid = new bool[sliceCount];

            for (int i = 0; i < sliceCount; i++)
            {
                float d = (i / (float)sliceCount) * totalLen;
                baked.EvaluateAtDistance(d, out centers[i], out _, out rights[i], out widths[i]);
                valid[i] = centers[i].y <= FlyoverThresholdY;
            }

            List<Vector3> verts = new List<Vector3>(sliceCount * 16);
            List<Vector2> uvs = new List<Vector2>(sliceCount * 16);
            List<int> tris = new List<int>(sliceCount * 36);

            const float bottomY = -0.35f;

            for (int i = 0; i < sliceCount; i++)
            {
                int next = (i + 1) % sliceCount;
                if (!valid[i] || !valid[next]) continue;

                float sliceMidDist = ((i + 0.5f) / sliceCount) * totalLen;
                float top0 = centers[i].y + FootpathHeightMeters;
                float top1 = centers[next].y + FootpathHeightMeters;
                float v0 = i * 0.25f;
                float v1 = (i + 1) * 0.25f;

                for (int side = -1; side <= 1; side += 2)
                {
                    if (IsInsideJunctionOpening(sliceMidDist, side, totalLen, junctionOpenings, extraHalfMargin: 0f))
                    {
                        continue;
                    }

                    float inOff0 = side * (widths[i] * 0.5f + CurbOuterAnchorOffset);
                    float outOff0 = side * (widths[i] * 0.5f + FootpathOuterMargin);
                    float inOff1 = side * (widths[next] * 0.5f + CurbOuterAnchorOffset);
                    float outOff1 = side * (widths[next] * 0.5f + FootpathOuterMargin);

                    Vector3 p0InBot = new Vector3(centers[i].x + rights[i].x * inOff0, bottomY, centers[i].z + rights[i].z * inOff0);
                    Vector3 p0InTop = new Vector3(p0InBot.x, top0, p0InBot.z);
                    Vector3 p0OutTop = new Vector3(centers[i].x + rights[i].x * outOff0, top0, centers[i].z + rights[i].z * outOff0);
                    Vector3 p0OutBot = new Vector3(p0OutTop.x, bottomY, p0OutTop.z);

                    Vector3 p1InBot = new Vector3(centers[next].x + rights[next].x * inOff1, bottomY, centers[next].z + rights[next].z * inOff1);
                    Vector3 p1InTop = new Vector3(p1InBot.x, top1, p1InBot.z);
                    Vector3 p1OutTop = new Vector3(centers[next].x + rights[next].x * outOff1, top1, centers[next].z + rights[next].z * outOff1);
                    Vector3 p1OutBot = new Vector3(p1OutTop.x, bottomY, p1OutTop.z);

                    int b = verts.Count;
                    verts.Add(p0InBot);  verts.Add(p0InTop);  verts.Add(p0OutTop);  verts.Add(p0OutBot);
                    verts.Add(p1InBot);  verts.Add(p1InTop);  verts.Add(p1OutTop);  verts.Add(p1OutBot);

                    uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(0.15f, v0)); uvs.Add(new Vector2(0.85f, v0)); uvs.Add(new Vector2(1f, v0));
                    uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(0.15f, v1)); uvs.Add(new Vector2(0.85f, v1)); uvs.Add(new Vector2(1f, v1));

                    if (side < 0)
                    {
                        AddQuad(tris, b + 1, b + 5, b + 4, b + 0); // inner
                        AddQuad(tris, b + 2, b + 6, b + 5, b + 1); // top (+up)
                        AddQuad(tris, b + 3, b + 7, b + 6, b + 2); // outer
                    }
                    else
                    {
                        AddQuad(tris, b + 0, b + 4, b + 5, b + 1); // inner
                        AddQuad(tris, b + 1, b + 5, b + 6, b + 2); // top (+up)
                        AddQuad(tris, b + 2, b + 6, b + 7, b + 3); // outer
                    }
                }
            }

            if (verts.Count == 0) return;

            Mesh m = new Mesh { name = "Corridor_Footpaths" };
            if (verts.Count > 60000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();

            AddCombineMesh(buckets, tempMeshes, footpathMat, m);
        }

        private static void AddCenterDividersToBuckets(
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            Material curbMat = AssetDatabase.LoadAssetAtPath<Material>(
                KalyanLoopTrackGeneratorWindow.BlockoutMaterialsFolder + "/Mat_CurbBarrier.mat");
            if (curbMat == null) curbMat = style.MatFacadeConcreteGrey;

            float totalLen = baked.TotalLength;
            const float blockStep = 6.0f;
            int idx = 0;

            for (float d = 14.0f; d < totalLen - 12.0f; d += blockStep)
            {
                // Leave clean 8m median opening every ~48m for authentic Indian median breaks
                if ((idx % 8) == 7) { idx++; continue; }

                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out _, out float width);
                if (width < WideDividerMinRoadWidth) { idx++; continue; }

                Quaternion rot = Quaternion.LookRotation(tan.normalized, Vector3.up);
                Vector3 center = pos + Vector3.up * 0.08f;
                Material mat = (idx % 2 == 0) ? curbMat : style.MatSignYellow;

                Mesh box = BuildTransformedBoxMesh(center, rot, new Vector3(0.42f, 0.16f, 5.2f));
                AddCombineMesh(buckets, tempMeshes, mat, box);
                idx++;
            }
        }

        private static void AddStreetlightsToBuckets(
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            float totalLen = baked.TotalLength;
            int poleIdx = 0;

            for (float d = 18.0f; d < totalLen - 12.0f; d += StreetlightSpacingMeters)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out Vector3 right, out float width);
                Vector3 flatTan = new Vector3(tan.x, 0f, tan.z).normalized;
                Quaternion rot = Quaternion.LookRotation(flatTan, Vector3.up);

                bool onFlyover = pos.y > FlyoverThresholdY;
                float side = (poleIdx % 2 == 0) ? -1f : +1f;

                float lateral = onFlyover
                    ? (width * 0.5f + 0.45f)
                    : (width * 0.5f + FootpathOuterMargin - 0.35f);

                float baseTopY = onFlyover ? (pos.y + 1.0f) : (pos.y + FootpathHeightMeters);
                float poleHeight = onFlyover ? 5.2f : 5.8f;

                Vector3 poleBase = new Vector3(pos.x + right.x * (side * lateral), baseTopY, pos.z + right.z * (side * lateral));
                Vector3 inward = new Vector3(-right.x * side, 0f, -right.z * side);

                AddCombineMesh(buckets, tempMeshes, style.MatFacadeConcreteGrey,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * (poleHeight * 0.5f), rot, new Vector3(0.20f, poleHeight, 0.20f)));

                AddCombineMesh(buckets, tempMeshes, style.MatFacadeConcreteGrey,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * poleHeight + inward * 0.95f, rot, new Vector3(1.9f, 0.14f, 0.16f)));

                AddCombineMesh(buckets, tempMeshes, style.MatSignYellow,
                    BuildTransformedBoxMesh(poleBase + Vector3.up * (poleHeight - 0.12f) + inward * 1.65f, rot, new Vector3(0.60f, 0.14f, 0.32f)));

                poleIdx++;
            }
        }

        private static int AddRoadAlignedStreetPlotsToBuckets(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            List<HeroClearZone> heroClearZones,
            List<JunctionOpening> junctionOpenings,
            List<SubRoadStub> subRoadStubs,
            List<NamedOsmLocation> osmNamedLocations,
            List<Vector4> placedBounds,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<PlotSignCandidate> signCandidates)
        {
            float totalLen = baked.TotalLength;
            System.Random rng = new System.Random(2026055);
            int plotCount = 0;

            Material[] signPalette = { style.MatSignRed, style.MatSignBlue, style.MatSignYellow, style.MatSignGreen };

            float d = 24.0f;
            while (d < totalLen - 20.0f)
            {
                float tNorm = d / totalLen;
                byte sectorId = config.EvaluateSectorAtT(tNorm);

                // Keep Flyover deck and ramps clear for clean skyline sightlines
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out Vector3 right, out float width);
                if (pos.y > FlyoverThresholdY || sectorId == 2)
                {
                    d += 14.0f;
                    continue;
                }

                bool isSector2OldTown = sectorId == 1;
                float stepAlong = isSector2OldTown ? 13.5f : 20.0f;

                Vector3 flatTan = new Vector3(tan.x, 0f, tan.z);
                if (flatTan.sqrMagnitude < 0.001f) { d += stepAlong; continue; }
                flatTan.Normalize();

                for (int side = -1; side <= 1; side += 2)
                {
                    float frontageW = isSector2OldTown
                        ? 11.2f + (float)rng.NextDouble() * 1.4f
                        : 14.5f + (float)rng.NextDouble() * 3.0f;
                    float depthZ = isSector2OldTown
                        ? 9.0f + (float)rng.NextDouble() * 2.5f
                        : 11.5f + (float)rng.NextDouble() * 4.0f;

                    // Sector 2 sits tightly flush behind 2.8m footpath; Sector 1 has crisp minor setback
                    float setbackExtra = isSector2OldTown ? 0.15f : (0.5f + (float)rng.NextDouble() * 1.6f);
                    float centerOffset = width * 0.5f + FootpathOuterMargin + setbackExtra + depthZ * 0.5f;

                    Vector3 plotCenter = new Vector3(
                        pos.x + right.x * (side * centerOffset),
                        0f,
                        pos.z + right.z * (side * centerOffset));

                    Vector2 plotXZ = new Vector2(plotCenter.x, plotCenter.z);

                    // Strictly perpendicular to road tangent, facing nearest spline point
                    Vector3 toRoad = new Vector3(-right.x * side, 0f, -right.z * side).normalized;
                    Quaternion plotRot = Quaternion.LookRotation(toRoad, Vector3.up);

                    // Skip around Hero Landmarks, junction openings, and any extruded sub-road stubs
                    if (OverlapsHeroZone(d, side, plotXZ, Mathf.Max(frontageW, depthZ) * 0.55f, totalLen, heroClearZones))
                    {
                        continue;
                    }

                    if (IsInsideJunctionOpening(d, side, totalLen, junctionOpenings, frontageW * 0.5f + 1.5f))
                    {
                        continue;
                    }

                    if (!IsPlotClearOfSubRoads(plotCenter, plotRot, frontageW, depthZ, subRoadStubs))
                    {
                        continue;
                    }

                    // Skip if any corner overlaps another track curve's road/footpath or neighboring street plot
                    if (!IsFootprintClearOfAllRoadCurves(plotCenter, plotRot, frontageW, depthZ, baked))
                    {
                        continue;
                    }

                    float overlapRad = Mathf.Min(frontageW, depthZ) * 0.44f;
                    if (OverlapsExistingPlot(plotXZ, overlapRad, placedBounds))
                    {
                        continue;
                    }

                    // Occasional open breathing slot in Sector 1 / Approach so skyline heroes show through
                    if (!isSector2OldTown && rng.NextDouble() > 0.84) continue;

                    placedBounds.Add(new Vector4(plotXZ.x, plotXZ.y, overlapRad, 0f));

                    int upperStoreys = isSector2OldTown
                        ? rng.Next(1, 4)  // 2–4 total storeys
                        : rng.Next(4, 8); // 5–8 total storeys along Agra Rd -> Sahajanand

                    Material facadeMat = PickSectorFacade(sectorId, style, rng);
                    Material fasciaMat = signPalette[(plotCount + (side > 0 ? 1 : 0)) % signPalette.Length];
                    Material chajjaMat = (plotCount % 3 == 0) ? style.MatRoofShedBlue : style.MatFacadeConcreteGrey;

                    const float groundH = 3.6f;
                    const float floorH = 3.1f;
                    float upperH = upperStoreys * floorH;
                    float nomFrontZ = depthZ * 0.5f;

                    // (a) Dark commercial shutter base + framing facade side piers
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH * 0.5f, -0.22f),
                        new Vector3(frontageW, groundH, depthZ - 0.44f), style.MatFacadeConcreteGrey);

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(-frontageW * 0.44f, groundH * 0.5f, nomFrontZ - 0.20f),
                        new Vector3(frontageW * 0.12f, groundH, 0.40f), facadeMat);

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(+frontageW * 0.44f, groundH * 0.5f, nomFrontZ - 0.20f),
                        new Vector3(frontageW * 0.12f, groundH, 0.40f), facadeMat);

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 1.40f, nomFrontZ - 0.32f),
                        new Vector3(frontageW * 0.76f, 2.65f, 0.24f), style.MatShopShutterDark);

                    // (b) Protruding chajja awning
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 3.75f, nomFrontZ + 0.45f),
                        new Vector3(frontageW, 0.22f, 1.10f), chajjaMat);

                    // (c) Colored fascia signboard facing the road
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, 3.22f, nomFrontZ + 0.08f),
                        new Vector3(frontageW * 0.86f, 0.72f, 0.20f), fasciaMat);

                    // (d) Upper residential storeys + window strips + roof parapet
                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH + upperH * 0.5f, -0.06f),
                        new Vector3(frontageW * 0.96f, upperH, depthZ - 0.12f), facadeMat);

                    int windowStep = upperStoreys > 4 ? 2 : 1;
                    for (int f = 0; f < upperStoreys; f += windowStep)
                    {
                        float winY = groundH + f * floorH + floorH * 0.52f;
                        AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                            new Vector3(0f, winY, nomFrontZ - 0.09f),
                            new Vector3(frontageW * 0.78f, 0.90f, 0.10f), style.MatShopShutterDark);
                    }

                    AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                        new Vector3(0f, groundH + upperH + 0.28f, -0.06f),
                        new Vector3(frontageW * 1.02f, 0.56f, depthZ), style.MatFacadeConcreteGrey);

                    // Match nearest named OSM POI/building within 35m if available
                    string matchedOsm = ConsumeNearestNamedOsm(plotXZ, 35.0f, osmNamedLocations);
                    Vector3 signWorldPos = plotCenter + plotRot * new Vector3(0f, 3.22f, nomFrontZ + 0.22f);
                    Quaternion signWorldRot = Quaternion.LookRotation(-toRoad, Vector3.up);

                    signCandidates.Add(new PlotSignCandidate
                    {
                        SignWorldPos = signWorldPos,
                        SignWorldRot = signWorldRot,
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

        private static int PlaceRoadSignLabels(
            List<PlotSignCandidate> candidates,
            Transform parent,
            KalyanVisualStyleSO style,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
        {
            if (sharedFont == null || sharedFontMat == null || candidates.Count == 0) return 0;

            Color32 darkInk = new Color32(28, 30, 36, 255);
            int placed = 0;

            // Prioritize real OSM named POIs first, then well-spaced Sector 2 shop boards up to ~22 labels
            for (int i = 0; i < candidates.Count; i++)
            {
                PlotSignCandidate cand = candidates[i];
                if (string.IsNullOrEmpty(cand.MatchedOsmName)) continue;

                Color textCol = (cand.SignMaterial == style.MatSignYellow) ? darkInk : Color.white;
                CreateSharedTmpLabel($"OSM_PlotSign_{placed:00}", parent,
                    cand.SignWorldPos, cand.SignWorldRot,
                    new Vector2(cand.BoardWidth, 0.60f), cand.MatchedOsmName.ToUpperInvariant(),
                    textCol, 1.0f, 4.4f, sharedFont, sharedFontMat);
                placed++;
            }

            string[] fallbackNames = style.ShopNames != null && style.ShopNames.Length > 0
                ? style.ShopNames
                : KalyanVisualStyleSO.CreateDefaultShopNames();

            int fallbackIdx = 0;
            for (int i = 0; i < candidates.Count && placed < 16; i++)
            {
                PlotSignCandidate cand = candidates[i];
                if (!string.IsNullOrEmpty(cand.MatchedOsmName)) continue;
                if (cand.SectorId != 1 && (i % 5 != 0)) continue;
                if (cand.SectorId == 1 && (i % 3 != 0)) continue;

                string shopName = fallbackNames[fallbackIdx % fallbackNames.Length];
                fallbackIdx++;

                Color textCol = (cand.SignMaterial == style.MatSignYellow) ? darkInk : Color.white;
                CreateSharedTmpLabel($"ShopSign_{placed:00}", parent,
                    cand.SignWorldPos, cand.SignWorldRot,
                    new Vector2(cand.BoardWidth, 0.60f), shopName,
                    textCol, 1.0f, 4.4f, sharedFont, sharedFontMat);
                placed++;
            }

            return placed;
        }

        private static HeroClearZone BuildHeroLandmark(
            LandmarkRecord lm,
            Transform heroRoot,
            TrackCorridorConfigSO corridorConfig,
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
        {
            Vector2 gpsXZ = GpsToUnityXZ(lm.Lat, lm.Lon, corridorConfig);
            int nearIdx = FindNearestSampleIndex(gpsXZ, baked, out float actualDist);

            Vector3 roadPos = baked.Positions[nearIdx];
            Vector3 roadRight = baked.RightVectors[nearIdx];
            float roadWidth = baked.RoadWidths[nearIdx];

            // Exact GPS side relative to road spline
            float sideSign = Vector3.Dot(new Vector3(gpsXZ.x - roadPos.x, 0f, gpsXZ.y - roadPos.z), roadRight) >= 0f ? 1f : -1f;
            Vector3 outward = new Vector3(roadRight.x * sideSign, 0f, roadRight.z * sideSign).normalized;
            Vector3 toRoadPerp = -outward; // Local Forward strictly perpendicular to tangent toward nearest spline point
            Quaternion lookRoad = Quaternion.LookRotation(toRoadPerp, Vector3.up);

            GetHeroFootprintDimensions(lm.Type, out float halfW, out float halfDepth);

            // Corridor heroes sit cleanly flush behind 2.8m footpath; skyline landmarks (> 120m) keep exact GPS XZ
            Vector3 heroPos;
            bool isSkylineFar = actualDist > 120.0f;
            if (isSkylineFar)
            {
                heroPos = new Vector3(gpsXZ.x, 0f, gpsXZ.y);
            }
            else
            {
                float flushOffset = roadWidth * 0.5f + FootpathOuterMargin + halfDepth + 0.25f;
                heroPos = new Vector3(roadPos.x + outward.x * flushOffset, 0f, roadPos.z + outward.z * flushOffset);
            }

            string safeName = "Hero_" + lm.Name.Replace(" ", "_").Replace("(", "").Replace(")", "");
            Transform root = new GameObject(safeName).transform;
            root.SetParent(heroRoot, false);
            root.SetPositionAndRotation(heroPos, lookRoad);
            root.gameObject.isStatic = true;

            Material facadeMat = MapHexToPaletteMaterial(lm.FacadeHex, style, style.MatFacadeCream);
            Material signMat = MapHexToPaletteMaterial(lm.SignHex, style, style.MatSignBlue);
            int floors = Mathf.Max(1, lm.Floors);
            float height = floors * 3.3f;

            Vector3 signLocalPos = new Vector3(0f, Mathf.Min(height * 0.6f, 6.2f), halfDepth + 0.25f);
            float signWidth = Mathf.Clamp(halfW * 1.6f, 8.0f, 18.0f);

            switch (lm.Type)
            {
                case "Fort":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_Base", root, new Vector3(0f, 1.2f, 0f), new Vector3(24f, 2.4f, 18f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_Rampart", root, new Vector3(0f, 4.4f, 0f), new Vector3(21f, 4.4f, 15f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_BastionL", root, new Vector3(-11f, 4.6f, 5f), new Vector3(6.2f, 4.6f, 6.2f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_BastionR", root, new Vector3(+11f, 4.6f, 5f), new Vector3(6.2f, 4.6f, 6.2f), style.MatFortBasaltStone);
                    for (int m = -3; m <= 3; m++)
                    {
                        CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Fort_Merlon_{m + 3}", root, new Vector3(m * 3.0f, 7.2f, 6.8f), new Vector3(1.6f, 1.2f, 1.0f), style.MatFortBasaltStone);
                    }
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_PoleL", root, new Vector3(-7.5f, 9.6f, 5f), new Vector3(0.24f, 3.0f, 0.24f), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_FlagL", root, new Vector3(-6.3f, 11.8f, 5f), new Vector3(2.3f, 1.3f, 0.16f), style.MatAccentSaffron);
                    CreateStaticLocalPrimitive(PrimitiveType.Cylinder, "Fort_PoleR", root, new Vector3(+7.5f, 9.6f, 5f), new Vector3(0.24f, 3.0f, 0.24f), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Fort_FlagR", root, new Vector3(+8.7f, 11.8f, 5f), new Vector3(2.3f, 1.3f, 0.16f), style.MatAccentSaffron);
                    signLocalPos = new Vector3(0f, 5.0f, 7.8f);
                    signWidth = 14.0f;
                    break;

                case "OpenGround":
                    float gW = halfW * 2f;
                    float gD = halfDepth * 2f;
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_TurfPad", root, new Vector3(0f, 0.20f, 0f), new Vector3(gW, 0.4f, gD), style.MatSignGreen);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallBack", root, new Vector3(0f, 1.0f, -halfDepth), new Vector3(gW, 1.8f, 0.7f), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallL", root, new Vector3(-halfW, 1.0f, 0f), new Vector3(0.7f, 1.8f, gD), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_WallR", root, new Vector3(+halfW, 1.0f, 0f), new Vector3(0.7f, 1.8f, gD), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_GatePierL", root, new Vector3(-5.0f, 2.8f, halfDepth), new Vector3(1.2f, 5.6f, 1.2f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Ground_GatePierR", root, new Vector3(+5.0f, 2.8f, halfDepth), new Vector3(1.2f, 5.6f, 1.2f), style.MatFortBasaltStone);
                    signLocalPos = new Vector3(0f, 5.2f, halfDepth + 0.2f);
                    signWidth = 12.0f;
                    break;

                case "ClockTower":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Plinth", root, new Vector3(0f, 0.9f, 0f), new Vector3(7.2f, 1.8f, 7.2f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Shaft", root, new Vector3(0f, 7.2f, 0f), new Vector3(4.2f, 10.8f, 4.2f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Belfry", root, new Vector3(0f, 13.6f, 0f), new Vector3(4.8f, 2.2f, 4.8f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialFront", root, new Vector3(0f, 11.2f, 2.15f), new Vector3(2.4f, 2.4f, 0.25f), style.MatSignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_DialBack", root, new Vector3(0f, 11.2f, -2.15f), new Vector3(2.4f, 2.4f, 0.25f), style.MatSignYellow);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Clock_Spire", root, new Vector3(0f, 16.0f, 0f), new Vector3(2.0f, 2.8f, 2.0f), style.MatAccentSaffron);
                    signLocalPos = new Vector3(0f, 4.2f, 3.7f);
                    signWidth = 9.5f;
                    break;

                case "Mall":
                    float mW = halfW * 2f;
                    float mD = halfDepth * 2f;
                    float mH = Mathf.Max(15f, height);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_GroundBase", root, new Vector3(0f, 1.9f, 0f), new Vector3(mW, 3.8f, mD), style.MatShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Body", root, new Vector3(0f, 3.8f + (mH - 3.8f) * 0.5f, 0f), new Vector3(mW * 0.96f, mH - 3.8f, mD * 0.96f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_GlassBand", root, new Vector3(0f, 7.5f, halfDepth - 0.1f), new Vector3(mW * 0.84f, 2.6f, 0.35f), style.MatShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Canopy", root, new Vector3(0f, 3.9f, halfDepth + 1.4f), new Vector3(mW * 0.55f, 0.45f, 2.8f), style.MatRoofShedBlue);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Mall_Parapet", root, new Vector3(0f, mH + 0.35f, 0f), new Vector3(mW * 1.02f, 0.7f, mD * 1.02f), style.MatFacadeConcreteGrey);
                    signLocalPos = new Vector3(0f, mH - 1.6f, halfDepth + 0.3f);
                    signWidth = mW * 0.78f;
                    break;

                case "Hotel":
                    float hW = halfW * 2f;
                    float hD = halfDepth * 2f;
                    float hH = Mathf.Max(13f, height);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Base", root, new Vector3(0f, 1.8f, 0f), new Vector3(hW, 3.6f, hD), style.MatShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Body", root, new Vector3(0f, 3.6f + (hH - 3.6f) * 0.5f, 0f), new Vector3(hW * 0.96f, hH - 3.6f, hD * 0.94f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Awning", root, new Vector3(0f, 3.6f, halfDepth + 1.2f), new Vector3(8.5f, 0.4f, 2.4f), signMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hotel_Blade", root, new Vector3(hW * 0.38f, hH * 0.62f, halfDepth + 0.65f), new Vector3(0.65f, hH * 0.52f, 1.3f), signMat);
                    signLocalPos = new Vector3(0f, 5.4f, halfDepth + 0.35f);
                    signWidth = 10.5f;
                    break;

                case "BridgeArch":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_Deck", root, new Vector3(0f, 7.6f, 0f), new Vector3(54f, 1.2f, 14f), style.MatFacadeConcreteGrey);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_PierL", root, new Vector3(-22f, 3.8f, 0f), new Vector3(3.2f, 7.6f, 12f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Patri_PierR", root, new Vector3(+22f, 3.8f, 0f), new Vector3(3.2f, 7.6f, 12f), style.MatFortBasaltStone);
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
                            GameObject rib = CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Patri_ArchRib_{archSide}_{seg + 4}", root, mid, new Vector3(len, 1.15f, 0.9f), style.MatFortBasaltStone);
                            rib.transform.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
                            if (seg % 2 == 0)
                            {
                                float hangerH = ((y0 + y1) * 0.5f) - 8.2f;
                                if (hangerH > 1.0f)
                                {
                                    CreateStaticLocalPrimitive(PrimitiveType.Cube, $"Patri_Hanger_{archSide}_{seg + 4}", root,
                                        new Vector3((x0 + x1) * 0.5f, 8.2f + hangerH * 0.5f, az),
                                        new Vector3(0.32f, hangerH, 0.32f), style.MatFacadeConcreteGrey);
                                }
                            }
                        }
                    }
                    signLocalPos = new Vector3(0f, 19.8f, 6.9f);
                    signWidth = 18.0f;
                    break;

                case "TwinTower":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Twin_Podium", root, new Vector3(0f, 3.2f, 0f), new Vector3(26f, 6.4f, 16f), style.MatShopShutterDark);
                    float towerH = Mathf.Max(28f, height);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Twin_TowerA", root, new Vector3(-6.8f, 6.4f + towerH * 0.5f, 0f), new Vector3(9.5f, towerH, 11f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Twin_TowerB", root, new Vector3(+6.8f, 6.4f + towerH * 0.5f, 0f), new Vector3(9.5f, towerH, 11f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Twin_CrownA", root, new Vector3(-6.8f, 6.4f + towerH + 0.6f, 0f), new Vector3(10.2f, 1.2f, 11.6f), signMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Twin_CrownB", root, new Vector3(+6.8f, 6.4f + towerH + 0.6f, 0f), new Vector3(10.2f, 1.2f, 11.6f), signMat);
                    signLocalPos = new Vector3(0f, 5.4f, 8.35f);
                    signWidth = 14.0f;
                    break;

                case "DMart":
                case "MarketGate":
                case "JunctionArch":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Gate_PierL", root, new Vector3(-7.0f, 3.4f, 0f), new Vector3(1.6f, 6.8f, 1.6f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Gate_PierR", root, new Vector3(+7.0f, 3.4f, 0f), new Vector3(1.6f, 6.8f, 1.6f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Gate_Header", root, new Vector3(0f, 6.8f, 0f), new Vector3(16.0f, 1.8f, 1.8f), facadeMat);
                    signLocalPos = new Vector3(0f, 6.8f, 1.05f);
                    signWidth = 14.5f;
                    break;

                case "StatuePedestal":
                case "ChowkMonument":
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Base", root, new Vector3(0f, 0.8f, 0f), new Vector3(6.2f, 1.6f, 6.2f), style.MatFortBasaltStone);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Col", root, new Vector3(0f, 3.6f, 0f), new Vector3(2.8f, 4.0f, 2.8f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Statue_Crown", root, new Vector3(0f, 6.2f, 0f), new Vector3(3.2f, 1.2f, 3.2f), signMat);
                    signLocalPos = new Vector3(0f, 2.8f, 3.2f);
                    signWidth = 8.5f;
                    break;

                default:
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Ground", root, new Vector3(0f, 1.8f, 0f), new Vector3(halfW * 2f, 3.6f, halfDepth * 2f), style.MatShopShutterDark);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Upper", root, new Vector3(0f, 3.6f + (height - 3.6f) * 0.5f, 0f), new Vector3(halfW * 1.92f, Mathf.Max(4f, height - 3.6f), halfDepth * 1.88f), facadeMat);
                    CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_Awning", root, new Vector3(0f, 3.7f, halfDepth + 0.9f), new Vector3(halfW * 1.6f, 0.35f, 1.8f), style.MatFacadeConcreteGrey);
                    break;
            }

            // Road-facing Hero Signboard + Single-Batch TMP Label
            const float signH = 1.65f;
            CreateStaticLocalPrimitive(PrimitiveType.Cube, "Hero_SignBoard", root,
                signLocalPos, new Vector3(signWidth, signH, 0.36f), signMat);

            if (sharedFont != null && sharedFontMat != null)
            {
                Color textCol = (signMat == style.MatSignYellow) ? new Color32(28, 30, 36, 255) : Color.white;
                CreateSharedTmpLabel("Hero_SignLabel", root,
                    root.TransformPoint(signLocalPos + new Vector3(0f, 0f, 0.24f)),
                    Quaternion.LookRotation(-toRoadPerp, Vector3.up),
                    new Vector2(signWidth * 0.92f, signH * 0.80f),
                    lm.Name, textCol, 1.4f, 8.0f, sharedFont, sharedFontMat);
            }

            return new HeroClearZone
            {
                CenterSplineDist = nearIdx * BakedSplineAsset.SampleIntervalMeters,
                CenterXZ = new Vector2(heroPos.x, heroPos.z),
                HalfSpanAlongRoad = halfW + 5.0f,
                FootprintRadius = Mathf.Max(halfW, halfDepth) + 6.0f,
                SideSign = sideSign >= 0f ? 1 : -1,
                IsCorridorHero = !isSkylineFar
            };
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

        private static bool OverlapsHeroZone(
            float distAlongSpline,
            int sideSign,
            Vector2 plotXZ,
            float plotRadius,
            float totalLen,
            List<HeroClearZone> zones)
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

        private static bool IsFootprintClearOfAllRoadCurves(
            Vector3 center,
            Quaternion rot,
            float widthX,
            float depthZ,
            BakedSplineAsset baked)
        {
            Vector3[] samples = baked.Positions;
            float[] widths = baked.RoadWidths;
            Vector3 rightX = rot * Vector3.right * (widthX * 0.48f);
            Vector3 fwdZ = rot * Vector3.forward * (depthZ * 0.48f);

            // Check centroid + 4 corners against every 3m spline sample so inside bends never overlap road/footpaths
            Vector2[] checkPts =
            {
                new Vector2(center.x, center.z),
                new Vector2(center.x - rightX.x + fwdZ.x, center.z - rightX.z + fwdZ.z),
                new Vector2(center.x + rightX.x + fwdZ.x, center.z + rightX.z + fwdZ.z),
                new Vector2(center.x - rightX.x - fwdZ.x, center.z - rightX.z - fwdZ.z),
                new Vector2(center.x + rightX.x - fwdZ.x, center.z + rightX.z - fwdZ.z)
            };

            for (int c = 0; c < checkPts.Length; c++)
            {
                Vector2 pt = checkPts[c];
                for (int s = 0; s < samples.Length; s += 3)
                {
                    float dx = samples[s].x - pt.x;
                    float dz = samples[s].z - pt.y;
                    float minClear = widths[s] * 0.5f + FootpathOuterMargin - 0.1f;
                    if (dx * dx + dz * dz < minClear * minClear) return false;
                }
            }

            return true;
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

        private static Material EnsureEditorMapMaterial()
        {
            EnsureFolderExists("Assets/_Project/Art/Materials/EditorOnly");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(EditorMapMaterialPath);
            if (mat != null) return mat;

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null) unlit = Shader.Find("Unlit/Texture");

            mat = new Material(unlit) { name = "Mat_EditorOnly_MapReference" };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            AssetDatabase.CreateAsset(mat, EditorMapMaterialPath);
            return mat;
        }

        private static int EmitCombinedChunks(
            Transform combinedRoot,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            ClearAndEnsureFolder(CombinedModelsFolder);
            int chunkTotal = 0;

            foreach (KeyValuePair<Material, List<CombineInstance>> kvp in buckets)
            {
                Material mat = kvp.Key;
                List<CombineInstance> items = kvp.Value;
                if (mat == null || items.Count == 0) continue;

                List<CombineInstance> currentChunk = new List<CombineInstance>(items.Count);
                int currentVerts = 0;
                int subIdx = 0;

                for (int i = 0; i < items.Count; i++)
                {
                    int vCount = items[i].mesh != null ? items[i].mesh.vertexCount : 0;
                    if (vCount == 0) continue;

                    if (currentChunk.Count > 0 && currentVerts + vCount > MaxCombineVerticesPerChunk)
                    {
                        CreateCombinedChunkObject(combinedRoot, mat, subIdx++, currentChunk);
                        chunkTotal++;
                        currentChunk.Clear();
                        currentVerts = 0;
                    }

                    currentChunk.Add(items[i]);
                    currentVerts += vCount;
                }

                if (currentChunk.Count > 0)
                {
                    CreateCombinedChunkObject(combinedRoot, mat, subIdx, currentChunk);
                    chunkTotal++;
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
            Mesh combined = new Mesh { name = $"Corridor_{safeMatName}_{chunkIndex:00}" };
            combined.CombineMeshes(instances.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combined.RecalculateBounds();

            AssetDatabase.CreateAsset(combined, $"{CombinedModelsFolder}/{combined.name}.asset");

            GameObject go = new GameObject($"Chunk_{safeMatName}_{chunkIndex:00}");
            go.transform.SetParent(parent, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            // Only cast directional shadows from primary building facade chunks; trim/shutters/signs/curbs skip shadow pass.
            bool castShadows = safeMatName.StartsWith("Mat_Facade_", StringComparison.Ordinal) &&
                               safeMatName != "Mat_Facade_ConcreteGrey";
            mr.shadowCastingMode = castShadows
                ? UnityEngine.Rendering.ShadowCastingMode.On
                : UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void AddLocalBoxToBucket(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector3 rootPos,
            Quaternion rootRot,
            Vector3 localCenter,
            Vector3 size,
            Material mat)
        {
            Vector3 worldPos = rootPos + rootRot * localCenter;
            AddCombineMesh(buckets, tempMeshes, mat, BuildTransformedBoxMesh(worldPos, rootRot, size));
        }

        public static Mesh BuildTransformedBoxMesh(Vector3 worldCenter, Quaternion worldRot, Vector3 size)
        {
            float hx = size.x * 0.5f;
            float hy = size.y * 0.5f;
            float hz = size.z * 0.5f;

            Vector3[] corners =
            {
                worldCenter + worldRot * new Vector3(-hx, -hy,  hz), // 0 FBL
                worldCenter + worldRot * new Vector3( hx, -hy,  hz), // 1 FBR
                worldCenter + worldRot * new Vector3( hx,  hy,  hz), // 2 FTR
                worldCenter + worldRot * new Vector3(-hx,  hy,  hz), // 3 FTL
                worldCenter + worldRot * new Vector3(-hx, -hy, -hz), // 4 BBL
                worldCenter + worldRot * new Vector3( hx, -hy, -hz), // 5 BBR
                worldCenter + worldRot * new Vector3( hx,  hy, -hz), // 6 BTR
                worldCenter + worldRot * new Vector3(-hx,  hy, -hz)  // 7 BTL
            };

            // 5 visible faces (front, back, left, right, top) -> 20 verts, 10 tris
            Vector3[] verts =
            {
                corners[0], corners[1], corners[2], corners[3], // +Z front
                corners[5], corners[4], corners[7], corners[6], // -Z back
                corners[4], corners[0], corners[3], corners[7], // -X left
                corners[1], corners[5], corners[6], corners[2], // +X right
                corners[3], corners[2], corners[6], corners[7]  // +Y top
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
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat)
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
                mr.shadowCastingMode = majorMass
                    ? UnityEngine.Rendering.ShadowCastingMode.On
                    : UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            go.isStatic = true;
            return go;
        }

        private static void CreateSharedTmpLabel(
            string name,
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector2 rectSize,
            string text,
            Color color,
            float minSize,
            float maxSize,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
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

            RectTransform rt = tmp.GetComponent<RectTransform>();
            if (rt != null) rt.sizeDelta = rectSize;

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = sharedFontMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
        }

        private static List<NamedOsmLocation> ParseOsmNamedLocations(
            string path,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked)
        {
            List<NamedOsmLocation> list = new List<NamedOsmLocation>(64);
            if (!File.Exists(path)) return list;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            if (features == null) return list;

            for (int i = 0; i < features.Count; i++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[i]);
                Dictionary<string, object> props = feat != null && feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat != null && feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (props == null || geom == null) continue;

                string name = GeoJsonMiniParser.GetString(props, "name");
                if (string.IsNullOrEmpty(name)) name = GeoJsonMiniParser.GetString(props, "name:en");
                if (string.IsNullOrEmpty(name)) continue;

                Vector2 posXZ = Vector2.zero;
                bool hasPos = false;
                string gType = GeoJsonMiniParser.GetString(geom, "type");

                if (gType == "Point")
                {
                    if (GeoJsonMiniParser.TryReadCoordPair(geom["coordinates"], out double lon, out double lat))
                    {
                        posXZ = GpsToUnityXZ(lat, lon, config);
                        hasPos = true;
                    }
                }
                else if (gType == "Polygon")
                {
                    List<object> rings = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    List<object> outer = (rings != null && rings.Count > 0) ? GeoJsonMiniParser.AsList(rings[0]) : null;
                    if (outer != null && outer.Count > 0)
                    {
                        Vector2 sum = Vector2.zero;
                        int cnt = 0;
                        for (int k = 0; k < outer.Count; k++)
                        {
                            if (GeoJsonMiniParser.TryReadCoordPair(outer[k], out double lon, out double lat))
                            {
                                sum += GpsToUnityXZ(lat, lon, config);
                                cnt++;
                            }
                        }

                        if (cnt > 0) { posXZ = sum / cnt; hasPos = true; }
                    }
                }

                if (!hasPos) continue;
                FindNearestSampleIndex(posXZ, baked, out float dist);
                if (dist <= config.CorridorRadiusMeters + 25.0f)
                {
                    list.Add(new NamedOsmLocation { Name = name, PosXZ = posXZ, Used = false });
                }
            }

            return list;
        }

        private static string ConsumeNearestNamedOsm(Vector2 posXZ, float maxRadius, List<NamedOsmLocation> list)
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
            NamedOsmLocation item = list[best];
            item.Used = true;
            list[best] = item;
            return item.Name;
        }

        private static List<LandmarkRecord> ParseLandmarksJson(string path)
        {
            List<LandmarkRecord> result = new List<LandmarkRecord>(24);
            if (!File.Exists(path)) return result;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> dict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> items = GeoJsonMiniParser.AsList(dict?["landmarks"]);
            if (items == null) return result;

            for (int i = 0; i < items.Count; i++)
            {
                Dictionary<string, object> item = GeoJsonMiniParser.AsDict(items[i]);
                if (item == null) continue;

                result.Add(new LandmarkRecord
                {
                    Name = GeoJsonMiniParser.GetString(item, "name"),
                    Lat = GeoJsonMiniParser.GetDouble(item, "lat", 0.0),
                    Lon = GeoJsonMiniParser.GetDouble(item, "lon", 0.0),
                    Type = GeoJsonMiniParser.GetString(item, "type"),
                    Floors = GeoJsonMiniParser.GetInt(item, "floors", 3),
                    FacadeHex = GeoJsonMiniParser.GetString(item, "facadeHex", "#EAE0CC"),
                    SignHex = GeoJsonMiniParser.GetString(item, "signHex", "#1C4E80")
                });
            }

            return result;
        }

        private static Material PickSectorFacade(byte sectorId, KalyanVisualStyleSO style, System.Random rng)
        {
            double roll = rng.NextDouble();
            if (sectorId == 1)
            {
                if (roll < 0.35) return style.MatFacadeOchre;
                if (roll < 0.65) return style.MatFacadeTerracotta;
                if (roll < 0.85) return style.MatFacadeConcreteGrey;
                return style.MatFacadeCream;
            }

            if (roll < 0.36) return style.MatFacadeCream;
            if (roll < 0.64) return style.MatFacadePastelBlue;
            if (roll < 0.86) return style.MatFacadeOchre;
            return style.MatFacadeConcreteGrey;
        }

        private static Material MapHexToPaletteMaterial(string hex, KalyanVisualStyleSO style, Material fallback)
        {
            if (!ColorUtility.TryParseHtmlString(hex, out Color target)) return fallback;

            Material[] palette =
            {
                style.MatFacadeCream,
                style.MatFacadeOchre,
                style.MatFacadeTerracotta,
                style.MatFacadePastelBlue,
                style.MatFacadeConcreteGrey,
                style.MatFortBasaltStone,
                style.MatShopShutterDark,
                style.MatRoofShedBlue,
                style.MatSignRed,
                style.MatSignBlue,
                style.MatSignGreen,
                style.MatSignYellow,
                style.MatAccentSaffron
            };

            Material best = fallback;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < palette.Length; i++)
            {
                Material m = palette[i];
                if (m == null || !m.HasProperty("_BaseColor")) continue;
                Color c = m.GetColor("_BaseColor");
                float dr = c.r - target.r;
                float dg = c.g - target.g;
                float db = c.b - target.b;
                float dSq = dr * dr + dg * dg + db * db;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = m;
                }
            }

            return best;
        }

        private static List<SubRoadStub> ParseAndClipSubRoads(
            string path,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked)
        {
            List<SubRoadStub> stubs = new List<SubRoadStub>(256);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return stubs;

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(path));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = GeoJsonMiniParser.AsList(rootDict?["features"]);
            if (features == null) return stubs;

            List<Vector2> rawLine = new List<Vector2>(64);
            List<Vector2> subdivLine = new List<Vector2>(128);

            for (int f = 0; f < features.Count; f++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[f]);
                Dictionary<string, object> props = feat != null && feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat != null && feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (geom == null) continue;

                string highway = GeoJsonMiniParser.GetString(props, "highway", "residential");
                float roadWidth = ResolveSubRoadWidth(highway);
                string gType = GeoJsonMiniParser.GetString(geom, "type");

                if (gType == "LineString")
                {
                    List<object> coords = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    ProcessSubRoadCoordList(coords, roadWidth, highway, config, baked, rawLine, subdivLine, stubs);
                }
                else if (gType == "MultiLineString")
                {
                    List<object> lines = GeoJsonMiniParser.AsList(geom["coordinates"]);
                    if (lines == null) continue;
                    for (int l = 0; l < lines.Count; l++)
                    {
                        List<object> coords = GeoJsonMiniParser.AsList(lines[l]);
                        ProcessSubRoadCoordList(coords, roadWidth, highway, config, baked, rawLine, subdivLine, stubs);
                    }
                }
            }

            return stubs;
        }

        private static float ResolveSubRoadWidth(string highway)
        {
            if (string.IsNullOrEmpty(highway)) return 6.0f;
            if (highway == "trunk" || highway == "primary" || highway.EndsWith("_link", StringComparison.Ordinal))
            {
                return 11.0f;
            }
            if (highway == "secondary" || highway == "tertiary")
            {
                return 8.5f;
            }
            return 6.0f;
        }

        private static void ProcessSubRoadCoordList(
            List<object> coords,
            float roadWidth,
            string highway,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            List<Vector2> rawLine,
            List<Vector2> subdivLine,
            List<SubRoadStub> stubs)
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

            // Subdivide long segments <= 4.0m so clipping at 75m and main-road stripping are exact
            subdivLine.Clear();
            for (int i = 0; i < rawLine.Count - 1; i++)
            {
                Vector2 a = rawLine[i];
                Vector2 b = rawLine[i + 1];
                float len = Vector2.Distance(a, b);
                int steps = Mathf.Max(1, Mathf.CeilToInt(len / 4.0f));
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

                int idxA = FindNearestSampleIndex(a, baked, out float distA);
                int idxB = FindNearestSampleIndex(b, baked, out float distB);

                if (distA > SubRoadSearchRadiusMeters && distB > SubRoadSearchRadiusMeters)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                    continue;
                }

                Vector2 segDelta = b - a;
                float segLen = segDelta.magnitude;
                if (segLen < 0.25f) continue;

                float localHalfW = Mathf.Max(baked.RoadWidths[idxA], baked.RoadWidths[idxB]) * 0.5f;
                Vector3 rawTan = baked.Tangents[idxA];
                Vector2 mainTanXZ = new Vector2(rawTan.x, rawTan.z);
                mainTanXZ = mainTanXZ.sqrMagnitude > 0.0001f ? mainTanXZ.normalized : Vector2.up;
                Vector2 segDir = segDelta / segLen;

                // Strip overlapping main-loop centerline segments
                if (distA <= localHalfW + 1.5f &&
                    distB <= localHalfW + 1.5f &&
                    Mathf.Abs(Vector2.Dot(segDir, mainTanXZ)) > 0.80f)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                    continue;
                }

                // Clip cleanly at 75m from main spline
                if (distA > SubRoadClipRadiusMeters && distB > SubRoadClipRadiusMeters)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                    continue;
                }

                Vector2 clippedA = a;
                Vector2 clippedB = b;
                bool breaksAfterB = false;

                if (distA > SubRoadClipRadiusMeters && distB <= SubRoadClipRadiusMeters)
                {
                    float u = (distA - SubRoadClipRadiusMeters) / Mathf.Max(0.01f, distA - distB);
                    clippedA = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                    FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                }
                else if (distB > SubRoadClipRadiusMeters && distA <= SubRoadClipRadiusMeters)
                {
                    float u = (SubRoadClipRadiusMeters - distA) / Mathf.Max(0.01f, distB - distA);
                    clippedB = Vector2.Lerp(a, b, Mathf.Clamp01(u));
                    breaksAfterB = true;
                }

                if ((clippedB - clippedA).sqrMagnitude >= 0.09f)
                {
                    if (currentStubXZ.Count == 0)
                    {
                        currentStubXZ.Add(clippedA);
                    }
                    else if ((currentStubXZ[currentStubXZ.Count - 1] - clippedA).sqrMagnitude > 0.25f)
                    {
                        FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                        currentStubXZ.Add(clippedA);
                    }

                    currentStubXZ.Add(clippedB);
                }

                if (breaksAfterB)
                {
                    FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
                }
            }

            FlushSubRoadStub(currentStubXZ, roadWidth, highway, baked, stubs);
        }

        private static void FlushSubRoadStub(
            List<Vector2> ptsXZ,
            float width,
            string highway,
            BakedSplineAsset baked,
            List<SubRoadStub> stubs)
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
                Vector2 p = ptsXZ[i];
                int nearIdx = FindNearestSampleIndex(p, baked, out float dist);
                Vector3 mainPos = baked.Positions[nearIdx];
                float halfW = baked.RoadWidths[nearIdx] * 0.5f;

                float y = SubRoadY;
                if (mainPos.y < SubRoadFlyoverThresholdY && dist < halfW + 8.0f)
                {
                    float blend = Mathf.Clamp01((dist - halfW) / 8.0f);
                    y = Mathf.Lerp(mainPos.y + SubRoadY, SubRoadY, blend);
                }

                pts3D.Add(new Vector3(p.x, y, p.y));
            }

            stubs.Add(new SubRoadStub
            {
                Points3D = pts3D,
                Width = width,
                Highway = highway
            });

            ptsXZ.Clear();
        }

        private static void BuildCombinedSubRoadsObject(List<SubRoadStub> stubs, KalyanVisualStyleSO style)
        {
            if (stubs == null || stubs.Count == 0) return;

            Material subRoadMat = style.MatSubRoadAsphalt != null
                ? style.MatSubRoadAsphalt
                : style.MatShopShutterDark;

            List<CombineInstance> parts = new List<CombineInstance>(stubs.Count);
            List<Mesh> tempMeshes = new List<Mesh>(stubs.Count);

            for (int s = 0; s < stubs.Count; s++)
            {
                Mesh ribbon = ExtrudeSubRoadRibbon(stubs[s]);
                if (ribbon == null || ribbon.vertexCount == 0) continue;
                parts.Add(new CombineInstance { mesh = ribbon, transform = Matrix4x4.identity });
                tempMeshes.Add(ribbon);
            }

            if (parts.Count == 0) return;

            EnsureFolderExists(CombinedModelsFolder);
            string meshPath = CombinedModelsFolder + "/KalyanSubRoads_Combined.asset";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (existing != null) AssetDatabase.DeleteAsset(meshPath);

            Mesh combined = new Mesh { name = "KalyanSubRoads_Combined" };
            int totalVerts = 0;
            for (int i = 0; i < parts.Count; i++) totalVerts += parts[i].mesh.vertexCount;
            if (totalVerts > 65000) combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

            combined.CombineMeshes(parts.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combined.RecalculateBounds();
            AssetDatabase.CreateAsset(combined, meshPath);

            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }

            GameObject go = new GameObject(SubRoadsRootName);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = combined;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            if (subRoadMat != null) mr.sharedMaterial = subRoadMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Mesh ExtrudeSubRoadRibbon(SubRoadStub stub)
        {
            List<Vector3> pts = stub.Points3D;
            if (pts == null || pts.Count < 2) return null;

            int n = pts.Count;
            float halfW = stub.Width * 0.5f;
            Vector3[] verts = new Vector3[n * 2];
            Vector2[] uvs = new Vector2[n * 2];
            int[] tris = new int[(n - 1) * 6];

            float accumDist = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) accumDist += Vector3.Distance(pts[i - 1], pts[i]);

                Vector3 prev = pts[Mathf.Max(0, i - 1)];
                Vector3 next = pts[Mathf.Min(n - 1, i + 1)];
                Vector3 fwd = new Vector3(next.x - prev.x, 0f, next.z - prev.z);
                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
                else fwd.Normalize();

                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                verts[i * 2] = pts[i] - right * halfW;
                verts[i * 2 + 1] = pts[i] + right * halfW;

                float v = accumDist * 0.12f;
                uvs[i * 2] = new Vector2(0f, v);
                uvs[i * 2 + 1] = new Vector2(1f, v);
            }

            for (int i = 0; i < n - 1; i++)
            {
                int l0 = i * 2;
                int r0 = i * 2 + 1;
                int l1 = (i + 1) * 2;
                int r1 = (i + 1) * 2 + 1;
                int t = i * 6;
                tris[t] = l0; tris[t + 1] = l1; tris[t + 2] = r1;
                tris[t + 3] = l0; tris[t + 4] = r1; tris[t + 5] = r0;
            }

            Mesh m = new Mesh();
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateNormals();
            return m;
        }

        private static List<JunctionOpening> DetectGroundLevelJunctions(
            List<SubRoadStub> stubs,
            BakedSplineAsset baked)
        {
            List<JunctionOpening> raw = new List<JunctionOpening>(64);
            if (stubs == null || stubs.Count == 0) return raw;

            float totalLen = baked.TotalLength;

            for (int s = 0; s < stubs.Count; s++)
            {
                SubRoadStub stub = stubs[s];
                List<Vector3> pts = stub.Points3D;
                if (pts == null || pts.Count < 2) continue;

                // Evaluate side exit on both forward and backward walks from main-road proximity points
                bool recordedLeft = false;
                bool recordedRight = false;

                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 ptXZ = new Vector2(pts[i].x, pts[i].z);
                    int idx = FindNearestSampleIndex(ptXZ, baked, out float dist);
                    Vector3 mainPos = baked.Positions[idx];
                    if (mainPos.y >= SubRoadFlyoverThresholdY) continue;

                    float mainHalfW = baked.RoadWidths[idx] * 0.5f;
                    if (dist > mainHalfW + FootpathOuterMargin + 4.5f) continue;

                    Vector3 mainRight = baked.RightVectors[idx];
                    Vector3 mainTan = baked.Tangents[idx];
                    Vector2 mainRightXZ = new Vector2(mainRight.x, mainRight.z).normalized;
                    Vector2 mainTanXZ = new Vector2(mainTan.x, mainTan.z).normalized;

                    // Scan nearby neighbor points on this stub to determine which side(s) it extends onto
                    for (int dir = -1; dir <= 1; dir += 2)
                    {
                        int probe = i + dir;
                        if (probe < 0 || probe >= pts.Count) continue;

                        // Walk outward along stub up to 4 vertices to verify genuine side branch
                        Vector2 farthestXZ = ptXZ;
                        float farthestDist = dist;
                        int stepLimit = Mathf.Min(pts.Count - 1, Mathf.Max(0, i + dir * 4));
                        for (int k = i; k != stepLimit + dir; k += dir)
                        {
                            if (k < 0 || k >= pts.Count) break;
                            Vector2 candXZ = new Vector2(pts[k].x, pts[k].z);
                            FindNearestSampleIndex(candXZ, baked, out float candDist);
                            if (candDist > farthestDist)
                            {
                                farthestDist = candDist;
                                farthestXZ = candXZ;
                            }
                        }

                        if (farthestDist < mainHalfW + FootpathOuterMargin + 2.0f) continue;

                        Vector2 relXZ = farthestXZ - new Vector2(mainPos.x, mainPos.z);
                        float signedSide = Vector2.Dot(relXZ, mainRightXZ);
                        int sideSign = signedSide >= 0f ? 1 : -1;

                        if (sideSign < 0 && recordedLeft) continue;
                        if (sideSign > 0 && recordedRight) continue;

                        if (sideSign < 0) recordedLeft = true;
                        else recordedRight = true;

                        Vector2 outward = relXZ.sqrMagnitude > 0.01f
                            ? relXZ.normalized
                            : mainRightXZ * sideSign;

                        raw.Add(new JunctionOpening
                        {
                            SplineDistance = idx * BakedSplineAsset.SampleIntervalMeters,
                            Side = sideSign,
                            SubRoadWidth = stub.Width,
                            OpeningWidth = stub.Width + 3.0f,
                            RoadHalfWidth = mainHalfW,
                            RoadPos = mainPos,
                            RoadTangentXZ = mainTanXZ,
                            RoadRightXZ = mainRightXZ,
                            OutwardDirXZ = outward
                        });
                    }
                }
            }

            // Deduplicate nearby junction openings on the same side
            List<JunctionOpening> deduped = new List<JunctionOpening>(raw.Count);
            for (int i = 0; i < raw.Count; i++)
            {
                JunctionOpening cand = raw[i];
                bool merged = false;
                for (int j = 0; j < deduped.Count; j++)
                {
                    JunctionOpening ex = deduped[j];
                    if (ex.Side != cand.Side) continue;

                    float delta = Mathf.Abs(ex.SplineDistance - cand.SplineDistance);
                    float wrapped = Mathf.Min(delta, totalLen - delta);
                    float mergeThresh = Mathf.Max(ex.OpeningWidth, cand.OpeningWidth) * 0.65f;
                    if (wrapped < mergeThresh)
                    {
                        if (cand.SubRoadWidth > ex.SubRoadWidth)
                        {
                            deduped[j] = cand;
                        }
                        merged = true;
                        break;
                    }
                }

                if (!merged) deduped.Add(cand);
            }

            return deduped;
        }

        private static bool IsInsideJunctionOpening(
            float distAlongSpline,
            int sideSign,
            float totalLen,
            List<JunctionOpening> openings,
            float extraHalfMargin)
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

        private static bool IsPlotClearOfSubRoads(
            Vector3 center,
            Quaternion rot,
            float widthX,
            float depthZ,
            List<SubRoadStub> stubs)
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
                SubRoadStub stub = stubs[s];
                float minClear = stub.Width * 0.5f + SubRoadBuildingClearanceMeters;
                float minClearSq = minClear * minClear;
                List<Vector3> pts = stub.Points3D;

                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Vector2 a = new Vector2(pts[k].x, pts[k].z);
                    Vector2 b = new Vector2(pts[k + 1].x, pts[k + 1].z);
                    for (int c = 0; c < checkPts.Length; c++)
                    {
                        if (DistancePointToSegmentSqXZ(checkPts[c], a, b) < minClearSq)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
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

        private static int AddSubRoadFlankingBuildingsToBuckets(
            BakedSplineAsset baked,
            KalyanVisualStyleSO style,
            List<HeroClearZone> heroClearZones,
            List<SubRoadStub> stubs,
            List<Vector4> placedBounds,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            if (stubs == null || stubs.Count == 0) return 0;

            System.Random rng = new System.Random(2026056);
            int added = 0;

            for (int s = 0; s < stubs.Count; s++)
            {
                SubRoadStub stub = stubs[s];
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
                        float minMainClear = baked.RoadWidths[nearMainIdx] * 0.5f + FootpathOuterMargin + 10.0f;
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

                                if (!IsFootprintClearOfAllRoadCurves(plotCenter, plotRot, frontageW, depthZ, baked)) continue;
                                if (!IsPlotClearOfSubRoads(plotCenter, plotRot, frontageW, depthZ, stubs)) continue;
                                if (OverlapsHeroZone(nearMainIdx * BakedSplineAsset.SampleIntervalMeters, side, plotXZ, Mathf.Max(frontageW, depthZ) * 0.55f, baked.TotalLength, heroClearZones)) continue;

                                float rad = Mathf.Min(frontageW, depthZ) * 0.45f;
                                if (OverlapsExistingPlot(plotXZ, rad, placedBounds)) continue;

                                placedBounds.Add(new Vector4(plotXZ.x, plotXZ.y, rad, 0f));

                                int storeys = rng.Next(2, 4);
                                float bHeight = storeys * 3.2f;
                                Material facadeMat = PickSectorFacade(1, style, rng);

                                AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                                    new Vector3(0f, bHeight * 0.5f, 0f),
                                    new Vector3(frontageW, bHeight, depthZ), facadeMat);
                                AddLocalBoxToBucket(buckets, tempMeshes, plotCenter, plotRot,
                                    new Vector3(0f, 1.35f, depthZ * 0.5f - 0.12f),
                                    new Vector3(frontageW * 0.72f, 2.5f, 0.25f), style.MatShopShutterDark);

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

        private static void AddJunctionBarricadesToBuckets(
            List<JunctionOpening> openings,
            KalyanVisualStyleSO style,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            if (openings == null || openings.Count == 0) return;

            for (int i = 0; i < openings.Count; i++)
            {
                JunctionOpening op = openings[i];
                if (op.SubRoadWidth < 6.0f) continue;

                // Sit 1.5m into the side-street mouth just behind TrackWall (TrackWall sits at RoadHalfWidth + 0.8m)
                float lateralOffset = op.RoadHalfWidth + 2.35f;
                Vector3 roadSideVec = new Vector3(op.RoadRightXZ.x * op.Side, 0f, op.RoadRightXZ.y * op.Side);
                Vector3 anchorPos = new Vector3(
                    op.RoadPos.x + roadSideVec.x * lateralOffset,
                    op.RoadPos.y,
                    op.RoadPos.z + roadSideVec.z * lateralOffset);

                Vector3 faceRoad = -roadSideVec.normalized;
                Quaternion rot = Quaternion.LookRotation(faceRoad, Vector3.up);

                float barWidth = Mathf.Clamp(op.SubRoadWidth * 0.82f, 4.4f, 9.2f);
                int stripes = Mathf.Max(4, Mathf.RoundToInt(barWidth / 1.15f));
                float segW = barWidth / stripes;

                // Support legs (zero colliders, Static combined)
                AddLocalBoxToBucket(buckets, tempMeshes, anchorPos, rot,
                    new Vector3(-barWidth * 0.42f, 0.55f, 0f), new Vector3(0.18f, 1.10f, 0.24f), style.MatShopShutterDark);
                AddLocalBoxToBucket(buckets, tempMeshes, anchorPos, rot,
                    new Vector3(+barWidth * 0.42f, 0.55f, 0f), new Vector3(0.18f, 1.10f, 0.24f), style.MatShopShutterDark);

                // Yellow-and-black striped roadblock rails
                for (int s = 0; s < stripes; s++)
                {
                    float lx = -barWidth * 0.5f + (s + 0.5f) * segW;
                    Material stripeMat = (s % 2 == 0) ? style.MatSignYellow : style.MatShopShutterDark;
                    AddLocalBoxToBucket(buckets, tempMeshes, anchorPos, rot,
                        new Vector3(lx, 0.92f, 0f), new Vector3(segW * 0.98f, 0.34f, 0.16f), stripeMat);
                    AddLocalBoxToBucket(buckets, tempMeshes, anchorPos, rot,
                        new Vector3(lx, 0.42f, 0f), new Vector3(segW * 0.98f, 0.26f, 0.14f), stripeMat);
                }

                // Bright chevron / arrow board pointing cleanly along main race tangent
                Vector3 mainTan3 = new Vector3(op.RoadTangentXZ.x, 0f, op.RoadTangentXZ.y);
                float signSign = Vector3.Dot(mainTan3, rot * Vector3.right) >= 0f ? 1f : -1f;

                AddLocalBoxToBucket(buckets, tempMeshes, anchorPos, rot,
                    new Vector3(0f, 1.65f, 0.04f), new Vector3(2.4f, 0.92f, 0.14f), style.MatSignRed);

                // Upper & lower angled chevron bars forming an unmistakable directional arrow
                Vector3 chevCenter = anchorPos + rot * new Vector3(0f, 1.65f, 0.13f);
                Quaternion topBarRot = rot * Quaternion.Euler(0f, 0f, signSign > 0f ? -32f : 32f);
                Quaternion botBarRot = rot * Quaternion.Euler(0f, 0f, signSign > 0f ? 32f : -32f);
                AddCombineMesh(buckets, tempMeshes, style.MatSignYellow,
                    BuildTransformedBoxMesh(chevCenter + Vector3.up * 0.15f, topBarRot, new Vector3(0.85f, 0.18f, 0.08f)));
                AddCombineMesh(buckets, tempMeshes, style.MatSignYellow,
                    BuildTransformedBoxMesh(chevCenter - Vector3.up * 0.15f, botBarRot, new Vector3(0.85f, 0.18f, 0.08f)));
            }
        }

        private static void AddCombineMesh(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Material mat,
            Mesh mesh)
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
            float z = (float)(dLat * 111132.0 * config.TrackScale);
            float x = (float)(dLon * 111320.0 * cosLat * config.TrackScale);
            return new Vector2(x, z);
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

        private static void ClearAndEnsureFolder(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath))
            {
                string[] existing = AssetDatabase.FindAssets("", new[] { assetFolderPath });
                for (int i = 0; i < existing.Length; i++)
                {
                    string p = AssetDatabase.GUIDToAssetPath(existing[i]);
                    if (!string.IsNullOrEmpty(p)) AssetDatabase.DeleteAsset(p);
                }

                return;
            }

            EnsureFolderExists(assetFolderPath);
        }

        private static void EnsureFolderExists(string assetFolderPath)
        {
            if (AssetDatabase.IsValidFolder(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
