using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Core;
using KalyanRush.Simulation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Bakes a dark-radar 1024x1024 stylized Kalyan minimap PNG from BakedSplineAsset + kalyan_roads.geojson,
    /// saves MinimapDataSO, and wires the top-right zero-GC MinimapController inside Canvas_HUD.
    /// </summary>
    public static class KalyanMinimapBaker
    {
        public const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        public const string TexturesFolder = "Assets/_Project/Generated/Textures";
        public const string MinimapPngPath = "Assets/_Project/Generated/Textures/KalyanMinimap.png";
        public const string MaskPngPath = "Assets/_Project/Generated/Textures/UI_MinimapMask.png";
        public const string RingPngPath = "Assets/_Project/Generated/Textures/UI_MinimapRing.png";
        public const string ArrowPngPath = "Assets/_Project/Generated/Textures/UI_MinimapArrow.png";
        public const string MarkerDotPngPath = "Assets/_Project/Generated/Textures/UI_MinimapMarkerDot.png";
        public const string MinimapDataPath = "Assets/_Project/Configs/KalyanMinimap_Data.asset";
        public const string CorridorConfigPath = KalyanMapRebuilder.CorridorConfigPath;
        public const string BakedSplinePath = KalyanMapRebuilder.BakedSplinePath;
        public const string SubRoadsGeoJsonPath = KalyanMapRebuilder.SubRoadsGeoJsonPath;
        private const string DefaultFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        private const int TextureSize = 1024;
        private const float WorldPaddingMeters = 160.0f;
        private const float MinimapOuterSizePx = 220.0f;
        private const float MinimapMaskSizePx = 212.0f;
        private const float MinimapInsetPx = 24.0f;
        private const float FlyoverElevationThreshold = 1.5f;

        private struct LineSeg2D
        {
            public Vector2 A;
            public Vector2 B;
            public float RadiusPx;
        }

        [MenuItem("Tools/Kalyan Rush/Bake Kalyan Minimap Texture")]
        public static void BakeMinimapMenuItem()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || activeScene.path != ScenePath)
            {
                activeScene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            TrackCorridorConfigSO config = AssetDatabase.LoadAssetAtPath<TrackCorridorConfigSO>(CorridorConfigPath);
            BakedSplineAsset baked = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(BakedSplinePath);

            if (config == null || baked == null || baked.Positions == null || baked.Positions.Length < 8)
            {
                throw new InvalidOperationException(
                    "BakedSplineAsset or TrackCorridorConfigSO missing/empty. Run 'Tools/Kalyan Rush/Rebuild And Save Real Kalyan Map NOW' first.");
            }

            MinimapDataSO data = BakeMinimapAndWireScene(config, baked, activeScene);

            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.MarkSceneDirty(activeScene);
            EditorSceneManager.SaveScene(activeScene);

            Debug.Log(
                $"[KalyanMinimapBaker] Baked {MinimapPngPath} ({TextureSize}x{TextureSize}), " +
                $"Bounds=[X:{data.WorldMinX:F1}..{data.WorldMaxX:F1}, Z:{data.WorldMinZ:F1}..{data.WorldMaxZ:F1}], " +
                $"Span={data.WorldSpanMeters:F1}m, wired MinimapController in {ScenePath}.");
        }

        public static MinimapDataSO BakeMinimapAndWireScene(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            Scene activeScene)
        {
            if (config == null || baked == null || baked.Positions == null || baked.Positions.Length < 4)
            {
                throw new ArgumentException("Valid TrackCorridorConfigSO and BakedSplineAsset are required to bake minimap.");
            }

            EnsureFolder("Assets/_Project/Generated");
            EnsureFolder(TexturesFolder);
            EnsureFolder("Assets/_Project/Configs");

            ComputeSquareBounds(
                baked.Positions,
                WorldPaddingMeters,
                out float worldMinX,
                out float worldMaxX,
                out float worldMinZ,
                out float worldMaxZ);

            float worldSpan = worldMaxX - worldMinX;
            float pxPerMeter = TextureSize / worldSpan;

            // Layer 0: Deep dark translucent navy-charcoal background (#0D1117, alpha ~0.88)
            Color32 bgColor = new Color32(13, 17, 23, 224);
            Color32[] pixels = new Color32[TextureSize * TextureSize];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = bgColor;
            }

            float[] covBuffer = new float[TextureSize * TextureSize];

            // Layer 1: Sub-roads from kalyan_roads.geojson (#3B4452)
            List<LineSeg2D> subRoadSegs = ParseSubRoadSegments(
                SubRoadsGeoJsonPath,
                config,
                worldMinX,
                worldMinZ,
                pxPerMeter);
            if (subRoadSegs.Count > 0)
            {
                RasterizeSegmentsToCoverage(subRoadSegs, covBuffer, TextureSize, 1.35f);
                CompositeCoverageOver(pixels, covBuffer, new Color32(59, 68, 82, 255), 1.0f);
            }

            // Layer 2a: Main Loop Outer Dark Slate Border (#1E293B)
            List<LineSeg2D> borderSegs = BuildMainLoopSegments(baked, worldMinX, worldMinZ, pxPerMeter, 1.0f, 2.35f, false);
            RasterizeSegmentsToCoverage(borderSegs, covBuffer, TextureSize, 1.35f);
            CompositeCoverageOver(pixels, covBuffer, new Color32(30, 41, 59, 255), 1.0f);

            // Layer 2b: Main Loop Flyover Warm Amber Halo (#F59E0B) where Y > 1.5m
            List<LineSeg2D> flyoverHaloSegs = BuildMainLoopSegments(baked, worldMinX, worldMinZ, pxPerMeter, 1.15f, 3.0f, true);
            if (flyoverHaloSegs.Count > 0)
            {
                RasterizeSegmentsToCoverage(flyoverHaloSegs, covBuffer, TextureSize, 1.8f);
                CompositeCoverageOver(pixels, covBuffer, new Color32(245, 158, 11, 255), 0.55f);
            }

            // Layer 2c: Main Loop High-Contrast Road Core (#F8FAFC)
            List<LineSeg2D> coreSegs = BuildMainLoopSegments(baked, worldMinX, worldMinZ, pxPerMeter, 0.80f, 0.0f, false);
            RasterizeSegmentsToCoverage(coreSegs, covBuffer, TextureSize, 1.25f);
            CompositeCoverageOver(pixels, covBuffer, new Color32(248, 250, 252, 255), 1.0f);

            // Layer 2d: Flyover Amber Deck Center/Rail Highlight (#F59E0B) where Y > 1.5m
            if (flyoverHaloSegs.Count > 0)
            {
                List<LineSeg2D> flyoverDeckTint = BuildMainLoopSegments(baked, worldMinX, worldMinZ, pxPerMeter, 0.52f, 0.0f, true);
                RasterizeSegmentsToCoverage(flyoverDeckTint, covBuffer, TextureSize, 1.2f);
                CompositeCoverageOver(pixels, covBuffer, new Color32(245, 158, 11, 255), 0.72f);
            }

            // Layer 3: Crisp Start/Finish Marker at Durgadi Circle (t = 0)
            DrawStartFinishBar(pixels, baked, worldMinX, worldMinZ, pxPerMeter);

            WritePngAndImportSprite(
                MinimapPngPath,
                pixels,
                TextureSize,
                TextureSize,
                TextureSize,
                FilterMode.Bilinear);

            // Generate crisp UI helper sprites (mask, outer ring, directional player arrow, pooled marker dot)
            EnsureHelperUiSprites();

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            Texture2D mapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(MinimapPngPath);
            Sprite mapSprite = AssetDatabase.LoadAssetAtPath<Sprite>(MinimapPngPath);
            if (mapTex == null || mapSprite == null)
            {
                throw new InvalidOperationException($"Failed to import minimap sprite at {MinimapPngPath}");
            }

            MinimapDataSO data = AssetDatabase.LoadAssetAtPath<MinimapDataSO>(MinimapDataPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<MinimapDataSO>();
                AssetDatabase.CreateAsset(data, MinimapDataPath);
            }

            data.MapTexture = mapTex;
            data.MapSprite = mapSprite;
            data.WorldMinX = worldMinX;
            data.WorldMaxX = worldMaxX;
            data.WorldMinZ = worldMinZ;
            data.WorldMaxZ = worldMaxZ;
            data.StartFinishWorldXZ = new Vector2(baked.Positions[0].x, baked.Positions[0].z);
            EditorUtility.SetDirty(data);

            WireTopRightMinimapUI(data, activeScene);

            return data;
        }

        private static void ComputeSquareBounds(
            Vector3[] positions,
            float paddingMeters,
            out float minX,
            out float maxX,
            out float minZ,
            out float maxZ)
        {
            float rawMinX = float.MaxValue;
            float rawMaxX = float.MinValue;
            float rawMinZ = float.MaxValue;
            float rawMaxZ = float.MinValue;

            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                if (p.x < rawMinX) rawMinX = p.x;
                if (p.x > rawMaxX) rawMaxX = p.x;
                if (p.z < rawMinZ) rawMinZ = p.z;
                if (p.z > rawMaxZ) rawMaxZ = p.z;
            }

            float cx = (rawMinX + rawMaxX) * 0.5f;
            float cz = (rawMinZ + rawMaxZ) * 0.5f;
            float halfSpan = Mathf.Max(rawMaxX - rawMinX, rawMaxZ - rawMinZ) * 0.5f + paddingMeters;

            minX = cx - halfSpan;
            maxX = cx + halfSpan;
            minZ = cz - halfSpan;
            maxZ = cz + halfSpan;
        }

        private static List<LineSeg2D> ParseSubRoadSegments(
            string geoJsonPath,
            TrackCorridorConfigSO config,
            float worldMinX,
            float worldMinZ,
            float pxPerMeter)
        {
            List<LineSeg2D> segs = new List<LineSeg2D>(1024);
            if (string.IsNullOrEmpty(geoJsonPath) || !File.Exists(geoJsonPath))
            {
                return segs;
            }

            object rootObj = GeoJsonMiniParser.Parse(File.ReadAllText(geoJsonPath));
            Dictionary<string, object> rootDict = GeoJsonMiniParser.AsDict(rootObj);
            List<object> features = rootDict != null && rootDict.ContainsKey("features")
                ? GeoJsonMiniParser.AsList(rootDict["features"])
                : null;
            if (features == null)
            {
                return segs;
            }

            double originLat = config.OriginLatitude;
            double originLon = config.OriginLongitude;
            double cosLat = Math.Cos(originLat * (Math.PI / 180.0));
            float scale = config.TrackScale;

            for (int f = 0; f < features.Count; f++)
            {
                Dictionary<string, object> feat = GeoJsonMiniParser.AsDict(features[f]);
                if (feat == null) continue;

                Dictionary<string, object> props = feat.ContainsKey("properties") ? GeoJsonMiniParser.AsDict(feat["properties"]) : null;
                Dictionary<string, object> geom = feat.ContainsKey("geometry") ? GeoJsonMiniParser.AsDict(feat["geometry"]) : null;
                if (geom == null) continue;

                if (props != null)
                {
                    string access = GeoJsonMiniParser.GetString(props, "access");
                    string tunnel = GeoJsonMiniParser.GetString(props, "tunnel");
                    string layer = GeoJsonMiniParser.GetString(props, "layer");
                    if (string.Equals(access, "private", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tunnel, "building_passage", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(layer, "-1", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }

                string highway = GeoJsonMiniParser.GetString(props, "highway", "residential");
                float radiusPx = ResolveSubRoadPixelRadius(highway, pxPerMeter);
                string gType = GeoJsonMiniParser.GetString(geom, "type");

                if (string.Equals(gType, "LineString", StringComparison.OrdinalIgnoreCase))
                {
                    List<object> coords = geom.ContainsKey("coordinates") ? GeoJsonMiniParser.AsList(geom["coordinates"]) : null;
                    AppendPolylineSegments(coords, originLat, originLon, cosLat, scale, worldMinX, worldMinZ, pxPerMeter, radiusPx, segs);
                }
                else if (string.Equals(gType, "MultiLineString", StringComparison.OrdinalIgnoreCase))
                {
                    List<object> lines = geom.ContainsKey("coordinates") ? GeoJsonMiniParser.AsList(geom["coordinates"]) : null;
                    if (lines == null) continue;
                    for (int l = 0; l < lines.Count; l++)
                    {
                        List<object> coords = GeoJsonMiniParser.AsList(lines[l]);
                        AppendPolylineSegments(coords, originLat, originLon, cosLat, scale, worldMinX, worldMinZ, pxPerMeter, radiusPx, segs);
                    }
                }
            }

            return segs;
        }

        private static float ResolveSubRoadPixelRadius(string highway, float pxPerMeter)
        {
            float widthMeters = 5.5f;
            if (!string.IsNullOrEmpty(highway))
            {
                if (highway == "trunk" || highway == "primary" || highway.EndsWith("_link", StringComparison.Ordinal))
                {
                    widthMeters = 9.0f;
                }
                else if (highway == "secondary" || highway == "tertiary")
                {
                    widthMeters = 7.2f;
                }
                else if (highway == "footway" || highway == "path" || highway == "service")
                {
                    widthMeters = 4.0f;
                }
            }

            return Mathf.Clamp(widthMeters * 0.5f * pxPerMeter, 1.4f, 4.5f);
        }

        private static void AppendPolylineSegments(
            List<object> coords,
            double originLat,
            double originLon,
            double cosLat,
            float scale,
            float worldMinX,
            float worldMinZ,
            float pxPerMeter,
            float radiusPx,
            List<LineSeg2D> outSegs)
        {
            if (coords == null || coords.Count < 2)
            {
                return;
            }

            bool hasPrev = false;
            Vector2 prevPx = Vector2.zero;

            for (int i = 0; i < coords.Count; i++)
            {
                if (!GeoJsonMiniParser.TryReadCoordPair(coords[i], out double lon, out double lat))
                {
                    continue;
                }

                float wx = (float)((lon - originLon) * 111320.0 * cosLat * scale);
                float wz = (float)((lat - originLat) * 111132.0 * scale);
                Vector2 px = new Vector2((wx - worldMinX) * pxPerMeter, (wz - worldMinZ) * pxPerMeter);

                if (hasPrev)
                {
                    if ((px.x >= -16f || prevPx.x >= -16f) &&
                        (px.x <= TextureSize + 16f || prevPx.x <= TextureSize + 16f) &&
                        (px.y >= -16f || prevPx.y >= -16f) &&
                        (px.y <= TextureSize + 16f || prevPx.y <= TextureSize + 16f))
                    {
                        outSegs.Add(new LineSeg2D
                        {
                            A = prevPx,
                            B = px,
                            RadiusPx = radiusPx
                        });
                    }
                }

                prevPx = px;
                hasPrev = true;
            }
        }

        private static List<LineSeg2D> BuildMainLoopSegments(
            BakedSplineAsset baked,
            float worldMinX,
            float worldMinZ,
            float pxPerMeter,
            float widthMultiplier,
            float extraRadiusPx,
            bool flyoverOnly)
        {
            Vector3[] positions = baked.Positions;
            int n = positions.Length;
            List<LineSeg2D> segs = new List<LineSeg2D>(n / 2 + 8);

            const int step = 2;
            for (int i = 0; i < n; i += step)
            {
                int next = (i + step) % n;
                Vector3 pA = positions[i];
                Vector3 pB = positions[next];

                if (flyoverOnly && pA.y <= FlyoverElevationThreshold && pB.y <= FlyoverElevationThreshold)
                {
                    continue;
                }

                float localWidth = GetSampleRoadWidth(baked, i);
                float radiusPx = Mathf.Max(1.6f, localWidth * 0.5f * pxPerMeter * widthMultiplier + extraRadiusPx);

                segs.Add(new LineSeg2D
                {
                    A = new Vector2((pA.x - worldMinX) * pxPerMeter, (pA.z - worldMinZ) * pxPerMeter),
                    B = new Vector2((pB.x - worldMinX) * pxPerMeter, (pB.z - worldMinZ) * pxPerMeter),
                    RadiusPx = radiusPx
                });
            }

            return segs;
        }

        private static float GetSampleRoadWidth(BakedSplineAsset baked, int idx)
        {
            if (baked.LeftCarriagewayWidths != null &&
                baked.RightCarriagewayWidths != null &&
                baked.DividerWidths != null &&
                idx < baked.LeftCarriagewayWidths.Length &&
                idx < baked.RightCarriagewayWidths.Length &&
                idx < baked.DividerWidths.Length)
            {
                return baked.LeftCarriagewayWidths[idx] + baked.DividerWidths[idx] + baked.RightCarriagewayWidths[idx];
            }

            if (baked.RoadWidths != null && idx < baked.RoadWidths.Length)
            {
                return baked.RoadWidths[idx];
            }

            return 17.0f;
        }

        private static void RasterizeSegmentsToCoverage(
            List<LineSeg2D> segs,
            float[] covBuffer,
            int texSize,
            float aaFeatherPx)
        {
            Array.Clear(covBuffer, 0, covBuffer.Length);
            float halfAa = aaFeatherPx * 0.5f;

            for (int s = 0; s < segs.Count; s++)
            {
                LineSeg2D seg = segs[s];
                float r = seg.RadiusPx;
                float rOuter = r + halfAa;
                float rOuterSq = rOuter * rOuter;

                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(seg.A.x, seg.B.x) - rOuter - 1f));
                int maxX = Mathf.Min(texSize - 1, Mathf.CeilToInt(Mathf.Max(seg.A.x, seg.B.x) + rOuter + 1f));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(seg.A.y, seg.B.y) - rOuter - 1f));
                int maxY = Mathf.Min(texSize - 1, Mathf.CeilToInt(Mathf.Max(seg.A.y, seg.B.y) + rOuter + 1f));

                float abX = seg.B.x - seg.A.x;
                float abY = seg.B.y - seg.A.y;
                float abLenSq = abX * abX + abY * abY;
                float invAbLenSq = abLenSq > 1e-6f ? 1f / abLenSq : 0f;

                for (int y = minY; y <= maxY; y++)
                {
                    int rowOffset = y * texSize;
                    float py = y + 0.5f;
                    float apY = py - seg.A.y;

                    for (int x = minX; x <= maxX; x++)
                    {
                        float px = x + 0.5f;
                        float apX = px - seg.A.x;

                        float t = invAbLenSq > 0f ? Mathf.Clamp01((apX * abX + apY * abY) * invAbLenSq) : 0f;
                        float dx = apX - abX * t;
                        float dy = apY - abY * t;
                        float distSq = dx * dx + dy * dy;
                        if (distSq >= rOuterSq)
                        {
                            continue;
                        }

                        float dist = Mathf.Sqrt(distSq);
                        float cov = Mathf.Clamp01((rOuter - dist) / aaFeatherPx);
                        int idx = rowOffset + x;
                        if (cov > covBuffer[idx])
                        {
                            covBuffer[idx] = cov;
                        }
                    }
                }
            }
        }

        private static void CompositeCoverageOver(Color32[] dst, float[] covBuffer, Color32 src, float maxAlpha)
        {
            for (int i = 0; i < dst.Length; i++)
            {
                float cov = covBuffer[i] * maxAlpha;
                if (cov <= 0.001f)
                {
                    continue;
                }

                Color32 d = dst[i];
                if (cov >= 0.999f)
                {
                    dst[i] = new Color32(src.r, src.g, src.b, (byte)Mathf.Max(d.a, src.a));
                    continue;
                }

                float inv = 1f - cov;
                byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(d.r * inv + src.r * cov), 0, 255);
                byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(d.g * inv + src.g * cov), 0, 255);
                byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(d.b * inv + src.b * cov), 0, 255);
                byte a = (byte)Mathf.Clamp(Mathf.Max(d.a, Mathf.RoundToInt(d.a + (src.a - d.a) * cov)), 0, 255);
                dst[i] = new Color32(r, g, b, a);
            }
        }

        private static void DrawStartFinishBar(
            Color32[] pixels,
            BakedSplineAsset baked,
            float worldMinX,
            float worldMinZ,
            float pxPerMeter)
        {
            Vector3 p0 = baked.Positions[0];
            Vector3 tangent3 = baked.Tangents != null && baked.Tangents.Length > 0 ? baked.Tangents[0] : Vector3.right;
            Vector3 right3 = baked.RightVectors != null && baked.RightVectors.Length > 0 ? baked.RightVectors[0] : Vector3.back;

            Vector2 t2 = new Vector2(tangent3.x, tangent3.z).normalized;
            Vector2 r2 = new Vector2(right3.x, right3.z).normalized;
            Vector2 centerPx = new Vector2((p0.x - worldMinX) * pxPerMeter, (p0.z - worldMinZ) * pxPerMeter);

            float halfWidthPx = Mathf.Max(6f, GetSampleRoadWidth(baked, 0) * 0.5f * pxPerMeter + 2.5f);
            float halfDepthPx = 3.2f;
            float bound = halfWidthPx + halfDepthPx + 2f;

            int minX = Mathf.Max(0, Mathf.FloorToInt(centerPx.x - bound));
            int maxX = Mathf.Min(TextureSize - 1, Mathf.CeilToInt(centerPx.x + bound));
            int minY = Mathf.Max(0, Mathf.FloorToInt(centerPx.y - bound));
            int maxY = Mathf.Min(TextureSize - 1, Mathf.CeilToInt(centerPx.y + bound));

            Color32 greenColor = new Color32(16, 185, 129, 255);
            Color32 whiteCheck = new Color32(255, 255, 255, 255);
            Color32 darkCheck = new Color32(15, 23, 42, 255);

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f - centerPx.y;
                int row = y * TextureSize;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f - centerPx.x;
                    float alongR = px * r2.x + py * r2.y;
                    float alongT = px * t2.x + py * t2.y;

                    float absR = Mathf.Abs(alongR);
                    float absT = Mathf.Abs(alongT);
                    if (absR > halfWidthPx || absT > halfDepthPx)
                    {
                        continue;
                    }

                    bool isGreenBorder = absR > halfWidthPx - 1.6f || absT > halfDepthPx - 1.1f;
                    if (isGreenBorder)
                    {
                        pixels[row + x] = greenColor;
                    }
                    else
                    {
                        int cellR = Mathf.FloorToInt((alongR + halfWidthPx) / 2.2f);
                        int cellT = Mathf.FloorToInt((alongT + halfDepthPx) / 2.2f);
                        pixels[row + x] = ((cellR + cellT) & 1) == 0 ? whiteCheck : darkCheck;
                    }
                }
            }
        }

        private static void EnsureHelperUiSprites()
        {
            GenerateCircleSprite(MaskPngPath, 256, 122f, new Color32(255, 255, 255, 255));
            GenerateRingSprite(RingPngPath, 256, 120.5f, 125.0f, new Color32(56, 189, 248, 225), new Color32(14, 165, 233, 90));
            GenerateArrowSprite(ArrowPngPath, 128);
            GenerateMarkerDotSprite(MarkerDotPngPath, 64);
        }

        private static void GenerateCircleSprite(string path, int size, float radiusPx, Color32 color)
        {
            Color32[] pixels = new Color32[size * size];
            float c = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - c;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01((radiusPx + 0.75f - dist) / 1.5f);
                    pixels[row + x] = new Color32(color.r, color.g, color.b, (byte)Mathf.RoundToInt(color.a * alpha));
                }
            }

            WritePngAndImportSprite(path, pixels, size, size, size, FilterMode.Bilinear);
        }

        private static void GenerateRingSprite(string path, int size, float innerR, float outerR, Color32 coreColor, Color32 glowColor)
        {
            Color32[] pixels = new Color32[size * size];
            float c = size * 0.5f;
            float midR = (innerR + outerR) * 0.5f;
            float halfThick = (outerR - innerR) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - c;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float bandDist = Mathf.Abs(dist - midR);

                    float coreCov = Mathf.Clamp01((halfThick + 0.6f - bandDist) / 1.2f);
                    float glowCov = Mathf.Clamp01((halfThick + 5.0f - bandDist) / 5.0f) * 0.6f;

                    float a = Mathf.Max(coreCov * (coreColor.a / 255f), glowCov * (glowColor.a / 255f));
                    byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(glowColor.r, coreColor.r, coreCov));
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(glowColor.g, coreColor.g, coreCov));
                    byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(glowColor.b, coreColor.b, coreCov));
                    pixels[row + x] = new Color32(r, g, b, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }

            WritePngAndImportSprite(path, pixels, size, size, size, FilterMode.Bilinear);
        }

        private static void GenerateArrowSprite(string path, int size)
        {
            Color32[] pixels = new Color32[size * size];
            Vector2 tip = new Vector2(0f, 0.72f);
            Vector2 leftWing = new Vector2(-0.56f, -0.58f);
            Vector2 notch = new Vector2(0f, -0.26f);
            Vector2 rightWing = new Vector2(0.56f, -0.58f);

            float invHalf = 2f / size;
            float pixelStep = invHalf;

            for (int y = 0; y < size; y++)
            {
                float ny = (y + 0.5f) * invHalf - 1f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) * invHalf - 1f;
                    Vector2 p = new Vector2(nx, ny);

                    float dLeft = SignedDistanceTriangle(p, tip, notch, leftWing);
                    float dRight = SignedDistanceTriangle(p, tip, rightWing, notch);
                    float sdf = Mathf.Min(dLeft, dRight);

                    float fillCov = Mathf.Clamp01((-sdf + pixelStep * 0.75f) / (pixelStep * 1.5f));
                    float outlineCov = Mathf.Clamp01(((-sdf + 0.08f) + pixelStep * 0.75f) / (pixelStep * 1.5f));

                    if (outlineCov <= 0.001f)
                    {
                        pixels[row + x] = new Color32(15, 23, 42, 0);
                        continue;
                    }

                    // Crisp white-cyan racing chevron with dark slate outline
                    byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(15f, 56f + 199f * 0.85f, fillCov));
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(23f, 240f, fillCov));
                    byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(42f, 255f, fillCov));
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(outlineCov * 255f), 0, 255);
                    pixels[row + x] = new Color32(r, g, b, a);
                }
            }

            WritePngAndImportSprite(path, pixels, size, size, size, FilterMode.Bilinear);
        }

        private static void GenerateMarkerDotSprite(string path, int size)
        {
            Color32[] pixels = new Color32[size * size];
            float c = size * 0.5f;
            float fillR = size * 0.36f;
            float outlineR = size * 0.45f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - c;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - c;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float fillCov = Mathf.Clamp01((fillR + 0.75f - dist) / 1.5f);
                    float outerCov = Mathf.Clamp01((outlineR + 0.75f - dist) / 1.5f);

                    byte r = (byte)Mathf.RoundToInt(Mathf.Lerp(15f, 255f, fillCov));
                    byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(23f, 255f, fillCov));
                    byte b = (byte)Mathf.RoundToInt(Mathf.Lerp(42f, 255f, fillCov));
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(outerCov * 255f), 0, 255);
                    pixels[row + x] = new Color32(r, g, b, a);
                }
            }

            WritePngAndImportSprite(path, pixels, size, size, size, FilterMode.Bilinear);
        }

        private static float SignedDistanceTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            Vector2 e0 = b - a; Vector2 v0 = p - a;
            Vector2 e1 = c - b; Vector2 v1 = p - b;
            Vector2 e2 = a - c; Vector2 v2 = p - c;

            Vector2 pq0 = v0 - e0 * Mathf.Clamp01(Vector2.Dot(v0, e0) / Mathf.Max(1e-6f, Vector2.Dot(e0, e0)));
            Vector2 pq1 = v1 - e1 * Mathf.Clamp01(Vector2.Dot(v1, e1) / Mathf.Max(1e-6f, Vector2.Dot(e1, e1)));
            Vector2 pq2 = v2 - e2 * Mathf.Clamp01(Vector2.Dot(v2, e2) / Mathf.Max(1e-6f, Vector2.Dot(e2, e2)));

            float s = Mathf.Sign(e0.x * e2.y - e0.y * e2.x);
            Vector2 d = Vector2.Min(
                Vector2.Min(
                    new Vector2(Vector2.Dot(pq0, pq0), s * (v0.x * e0.y - v0.y * e0.x)),
                    new Vector2(Vector2.Dot(pq1, pq1), s * (v1.x * e1.y - v1.y * e1.x))),
                new Vector2(Vector2.Dot(pq2, pq2), s * (v2.x * e2.y - v2.y * e2.x)));

            return -Mathf.Sqrt(d.x) * Mathf.Sign(d.y);
        }

        private static void WritePngAndImportSprite(
            string assetPath,
            Color32[] pixels,
            int width,
            int height,
            int maxTexSize,
            FilterMode filterMode)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(false, false);
                byte[] pngBytes = tex.EncodeToPNG();
                string fullPath = Path.GetFullPath(assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, pngBytes);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.mipmapEnabled = false;
                importer.filterMode = filterMode;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.maxTextureSize = maxTexSize;
                importer.alphaIsTransparency = true;
                importer.textureCompression = TextureImporterCompression.Compressed;
                importer.SaveAndReimport();
            }
        }

        private static void WireTopRightMinimapUI(MinimapDataSO minimapData, Scene activeScene)
        {
            Canvas hudCanvas = FindCanvasByName("Canvas_HUD");
            if (hudCanvas == null)
            {
                throw new InvalidOperationException("Canvas_HUD not found in 02_KalyanLoop.unity.");
            }

            // Ensure no Minimap exists inside Canvas_TouchControls
            Canvas touchCanvas = FindCanvasByName("Canvas_TouchControls");
            if (touchCanvas != null)
            {
                Transform staleTouchMinimap = touchCanvas.transform.Find("MinimapRoot");
                if (staleTouchMinimap != null)
                {
                    UnityEngine.Object.DestroyImmediate(staleTouchMinimap.gameObject);
                }
            }

            Transform safeArea = hudCanvas.transform.Find("SafeAreaRoot");
            Transform hudPanel = safeArea != null ? safeArea.Find("HUDPanel") : null;
            Transform parentTransform = hudPanel != null ? hudPanel : (safeArea != null ? safeArea : hudCanvas.transform);

            // Shift Btn_AutoAccel cleanly left of top-right 220x220 minimap so zero UI overlap occurs
            Transform autoAccel = parentTransform.Find("Btn_AutoAccel");
            if (autoAccel != null)
            {
                RectTransform autoRect = autoAccel.GetComponent<RectTransform>();
                if (autoRect != null)
                {
                    autoRect.anchorMin = new Vector2(1f, 1f);
                    autoRect.anchorMax = new Vector2(1f, 1f);
                    autoRect.pivot = new Vector2(1f, 1f);
                    autoRect.anchoredPosition = new Vector2(-(MinimapOuterSizePx + MinimapInsetPx + 20f), -28f);
                    EditorUtility.SetDirty(autoRect);
                }
            }

            // Remove old MinimapRoot to rebuild cleanly without stale children
            Transform existingRoot = parentTransform.Find("MinimapRoot");
            if (existingRoot != null)
            {
                UnityEngine.Object.DestroyImmediate(existingRoot.gameObject);
            }

            Sprite mapSprite = AssetDatabase.LoadAssetAtPath<Sprite>(MinimapPngPath);
            Sprite maskSprite = AssetDatabase.LoadAssetAtPath<Sprite>(MaskPngPath);
            Sprite ringSprite = AssetDatabase.LoadAssetAtPath<Sprite>(RingPngPath);
            Sprite arrowSprite = AssetDatabase.LoadAssetAtPath<Sprite>(ArrowPngPath);
            Sprite markerDotSprite = AssetDatabase.LoadAssetAtPath<Sprite>(MarkerDotPngPath);

            // 1. MinimapRoot (top-right inside Canvas_HUD/SafeAreaRoot/HUDPanel)
            GameObject rootGo = new GameObject("MinimapRoot", typeof(RectTransform));
            rootGo.layer = parentTransform.gameObject.layer;
            rootGo.transform.SetParent(parentTransform, false);
            RectTransform rootRect = rootGo.GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(1f, 1f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.pivot = new Vector2(1f, 1f);
            rootRect.anchoredPosition = new Vector2(-MinimapInsetPx, -MinimapInsetPx);
            rootRect.sizeDelta = new Vector2(MinimapOuterSizePx, MinimapOuterSizePx);

            // 2. Dark radar circular backing disc
            GameObject bgGo = CreateUiChild("MinimapBacking", rootRect, MinimapMaskSizePx, MinimapMaskSizePx);
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.sprite = maskSprite;
            bgImg.color = new Color32(13, 17, 23, 232);
            bgImg.raycastTarget = false;

            // 3. Circular Mask container (212x212 centered inside 220x220 frame)
            GameObject maskGo = CreateUiChild("MinimapMask", rootRect, MinimapMaskSizePx, MinimapMaskSizePx);
            RectTransform maskRect = maskGo.GetComponent<RectTransform>();
            Image maskImg = maskGo.AddComponent<Image>();
            maskImg.sprite = maskSprite;
            maskImg.color = Color.white;
            maskImg.raycastTarget = false;
            Mask uiMask = maskGo.AddComponent<Mask>();
            uiMask.showMaskGraphic = false;

            // 4. Baked Map Sprite RectTransform (rotates & pans smoothly around player)
            GameObject mapTexGo = CreateUiChild("MinimapTexture", maskRect, MinimapMaskSizePx, MinimapMaskSizePx);
            RectTransform mapImageRect = mapTexGo.GetComponent<RectTransform>();
            Image mapImage = mapTexGo.AddComponent<Image>();
            mapImage.sprite = mapSprite;
            mapImage.preserveAspect = true;
            mapImage.color = Color.white;
            mapImage.raycastTarget = false;

            // 5. Pooled Markers Container (16 pre-allocated inactive UI dots, zero GC)
            GameObject markersGo = CreateUiChild("MinimapMarkers", maskRect, MinimapMaskSizePx, MinimapMaskSizePx);
            RectTransform markersParent = markersGo.GetComponent<RectTransform>();
            const int maxMarkers = 16;
            RectTransform[] markerRects = new RectTransform[maxMarkers];
            Image[] markerImages = new Image[maxMarkers];
            for (int i = 0; i < maxMarkers; i++)
            {
                GameObject dotGo = CreateUiChild($"Marker_{i:00}", markersParent, 10f, 10f);
                RectTransform dotRect = dotGo.GetComponent<RectTransform>();
                Image dotImg = dotGo.AddComponent<Image>();
                dotImg.sprite = markerDotSprite;
                dotImg.color = Color.white;
                dotImg.raycastTarget = false;
                dotGo.SetActive(false);

                markerRects[i] = dotRect;
                markerImages[i] = dotImg;
            }

            // 6. Player Arrow centered & pointing UP in Follow Mode
            GameObject arrowGo = CreateUiChild("PlayerArrow", maskRect, 22f, 22f);
            RectTransform arrowRect = arrowGo.GetComponent<RectTransform>();
            Image arrowImg = arrowGo.AddComponent<Image>();
            arrowImg.sprite = arrowSprite;
            arrowImg.preserveAspect = true;
            arrowImg.color = Color.white;
            arrowImg.raycastTarget = false;

            // 7. Outer glowing border ring (outside mask so rim glow never clips)
            GameObject ringGo = CreateUiChild("MinimapRing", rootRect, MinimapOuterSizePx, MinimapOuterSizePx);
            Image ringImg = ringGo.AddComponent<Image>();
            ringImg.sprite = ringSprite;
            ringImg.color = Color.white;
            ringImg.raycastTarget = false;

            // 8. Orbiting North ("N") indicator on outer rim
            GameObject northPivotGo = CreateUiChild("NorthBadgePivot", rootRect, MinimapOuterSizePx, MinimapOuterSizePx);
            RectTransform northPivotRect = northPivotGo.GetComponent<RectTransform>();

            GameObject northBadgeGo = CreateUiChild("NorthBadge", northPivotRect, 24f, 24f);
            RectTransform northBadgeRect = northBadgeGo.GetComponent<RectTransform>();
            northBadgeRect.anchoredPosition = new Vector2(0f, MinimapOuterSizePx * 0.5f - 4f);
            Image northBg = northBadgeGo.AddComponent<Image>();
            northBg.sprite = markerDotSprite;
            northBg.color = new Color32(15, 23, 42, 245);
            northBg.raycastTarget = false;

            GameObject northTextGo = CreateUiChild("NorthLabel", northBadgeRect, 24f, 24f);
            TextMeshProUGUI northTmp = northTextGo.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset fontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultFontPath);
            if (fontAsset != null)
            {
                northTmp.font = fontAsset;
                northTmp.fontSharedMaterial = fontAsset.material;
            }
            northTmp.text = "N";
            northTmp.fontSize = 13f;
            northTmp.fontStyle = FontStyles.Bold;
            northTmp.alignment = TextAlignmentOptions.Center;
            northTmp.textWrappingMode = TextWrappingModes.NoWrap;
            northTmp.overflowMode = TextOverflowModes.Overflow;
            northTmp.color = new Color32(56, 189, 248, 255);
            northTmp.raycastTarget = false;

            // 9. Attach & serialize MinimapController without coupling KalyanRush.Editor to KalyanRush.Presentation
            Type controllerType = FindRuntimeType("KalyanRush.Presentation.MinimapController");
            if (controllerType == null)
            {
                throw new InvalidOperationException("Type KalyanRush.Presentation.MinimapController not found. Ensure scripts compiled cleanly.");
            }

            Component controllerComp = rootGo.AddComponent(controllerType);
            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            ScootyMotor motor = UnityEngine.Object.FindFirstObjectByType<ScootyMotor>(FindObjectsInactive.Include);
            if (runner == null || motor == null)
            {
                throw new InvalidOperationException("SimulationRunner or ScootyMotor missing in 02_KalyanLoop.unity.");
            }

            SerializedObject ctrlSo = new SerializedObject(controllerComp);
            ctrlSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            ctrlSo.FindProperty("mapData").objectReferenceValue = minimapData;
            ctrlSo.FindProperty("playerTransform").objectReferenceValue = motor.transform;
            ctrlSo.FindProperty("playerMotor").objectReferenceValue = motor;
            ctrlSo.FindProperty("mapContainerRect").objectReferenceValue = maskRect;
            ctrlSo.FindProperty("mapImageRect").objectReferenceValue = mapImageRect;
            ctrlSo.FindProperty("playerArrowRect").objectReferenceValue = arrowRect;
            ctrlSo.FindProperty("northBadgePivot").objectReferenceValue = northPivotRect;
            ctrlSo.FindProperty("northBadgeCounterRotate").objectReferenceValue = northBadgeRect;
            ctrlSo.FindProperty("mapImage").objectReferenceValue = mapImage;

            SerializedProperty rectsProp = ctrlSo.FindProperty("markerRects");
            rectsProp.arraySize = maxMarkers;
            SerializedProperty imgsProp = ctrlSo.FindProperty("markerImages");
            imgsProp.arraySize = maxMarkers;
            for (int i = 0; i < maxMarkers; i++)
            {
                rectsProp.GetArrayElementAtIndex(i).objectReferenceValue = markerRects[i];
                imgsProp.GetArrayElementAtIndex(i).objectReferenceValue = markerImages[i];
            }

            ctrlSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(controllerComp);

            // Enforce raycastTarget = false on EVERY Graphic under MinimapRoot
            Graphic[] graphics = rootGo.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                if (graphics[i] != null)
                {
                    graphics[i].raycastTarget = false;
                    EditorUtility.SetDirty(graphics[i]);
                }
            }

            EditorUtility.SetDirty(rootGo);
            if (activeScene.IsValid())
            {
                EditorSceneManager.MarkSceneDirty(activeScene);
            }
        }

        private static GameObject CreateUiChild(string name, RectTransform parent, float width, float height)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(width, height);
            return go;
        }

        private static Canvas FindCanvasByName(string canvasName)
        {
            Canvas[] canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < canvases.Length; i++)
            {
                if (canvases[i] != null && string.Equals(canvases[i].name, canvasName, StringComparison.Ordinal))
                {
                    return canvases[i];
                }
            }

            return null;
        }

        private static Type FindRuntimeType(string fullName)
        {
            System.Reflection.Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(fullName, false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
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
