using System;
using System.Collections.Generic;
using System.IO;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Modular builder for Kalyan West road textures, 4-lane sub-roads & curbs,
    /// 5 circular open Chowk plazas/islands/walls, exact-mouth crosswalks/barricades,
    /// and Option A divider split (crossable TrackRoad small curbs vs solid TrackWall barriers).
    /// </summary>
    public static partial class KalyanRoadAndChowkBuilder
    {
        public const string ArtTexturesFolder = "Assets/_Project/Art/Textures";
        public const string PaletteFolder = "Assets/_Project/Art/Materials/KalyanPalette";
        public const string MeshesFolder = KalyanMapRebuilder.MeshesFolder;

        public const string SubRoad2LaneTexPath = ArtTexturesFolder + "/Tex_SubRoad_2Lane.png";
        public const string SubRoad4LaneTexPath = ArtTexturesFolder + "/Tex_SubRoad_4Lane.png";
        public const string ChowkPlazaTexPath = ArtTexturesFolder + "/Tex_ChowkPlaza.png";
        public const string CrosswalkTexPath = ArtTexturesFolder + "/Tex_Crosswalk.png";
        public const string BarricadeHazardTexPath = ArtTexturesFolder + "/Tex_BarricadeHazard.png";
        public const string ChevronSignTexPath = ArtTexturesFolder + "/Tex_ChevronSign.png";

        public const string SubRoad2LaneMatPath = PaletteFolder + "/Mat_SubRoad_2Lane.mat";
        public const string SubRoad4LaneMatPath = PaletteFolder + "/Mat_SubRoad_4Lane.mat";
        public const string ChowkPlazaMatPath = PaletteFolder + "/Mat_ChowkPlaza.mat";
        public const string CrosswalkMatPath = PaletteFolder + "/Mat_Crosswalk.mat";
        public const string BarricadeHazardMatPath = PaletteFolder + "/Mat_BarricadeHazard.mat";
        public const string ChevronSignMatPath = PaletteFolder + "/Mat_ChevronSign.mat";

        public const string SmallDividersMeshPath = MeshesFolder + "/KalyanSmallDividers.asset";
        public const string SolidDividersMeshPath = MeshesFolder + "/KalyanSolidDividers.asset";
        public const string SubRoadsMeshPath = MeshesFolder + "/KalyanSubRoads.asset";
        public const string SubRoadFootpathsMeshPath = MeshesFolder + "/KalyanSubRoadFootpaths.asset";
        public const string ChowkPlazasMeshPath = MeshesFolder + "/KalyanChowkPlazas.asset";
        public const string ChowkIslandsMeshPath = MeshesFolder + "/KalyanChowkIslands.asset";
        public const string ChowkCurbsMeshPath = MeshesFolder + "/KalyanChowkCurbs.asset";
        public const string DurgadiRoadLayoutMeshPath = MeshesFolder + "/DurgadiRoadLayout.asset";

        public const float SmallDividerMaxWidth = 1.0f;
        public const float SmallDividerHeight = 0.16f;
        public const float ChowkDividerClearMargin = 4.0f;
        public const float ChowkFootpathClearMargin = 1.0f;
        public const float ChowkBuildingClearMargin = 4.0f;
        public const float FlyoverThresholdY = 1.0f;
        public const float SubRoadFlyoverThresholdY = 1.5f;
        public const float SubRoadY = -0.005f;
        public const float ChowkPlazaY = 0.004f;
        public const float CrosswalkY = 0.022f;

        public struct RoadVisualPalette
        {
            public Material SubRoad2Lane;
            public Material SubRoad4Lane;
            public Material ChowkPlaza;
            public Material Crosswalk;
            public Material BarricadeHazard;
            public Material ChevronSign;
        }

        public struct ResolvedChowk
        {
            public string Name;
            public string LinkedLandmarkName;
            public Vector3 Center;
            public Vector2 CenterXZ;
            public float PlazaRadius;
            public float IslandRadius;
            public float NearestSplineDist;
            public Vector2 ApproachTangentXZ;
        }

        public struct SubRoadStubData
        {
            public List<Vector3> Points3D;
            public float Width;
        }

        public struct SubRoadMouth
        {
            public Vector2 MouthXZ;
            public Vector2 OutwardDirXZ;
            public float RoadWidth;
            public float SplineDistance;
            public int MainSide;
            public float MainProjectedOpening;
            public bool IsChowkMouth;
        }

        // =========================================================================
        // 1. REAL SAVED PNG TEXTURES & SHARED URP LIT MATERIALS
        // =========================================================================

        public static RoadVisualPalette EnsureRoadTexturesAndMaterials(Shader urpLit)
        {
            EnsureFolder(ArtTexturesFolder);
            EnsureFolder(PaletteFolder);

            Texture2D tex2Lane = GenerateAndSaveSubRoad2LaneTexture();
            Texture2D tex4Lane = GenerateAndSaveSubRoad4LaneTexture();
            Texture2D texChowk = GenerateAndSaveChowkPlazaTexture();
            Texture2D texCross = GenerateAndSaveCrosswalkTexture();
            Texture2D texHazard = GenerateAndSaveBarricadeHazardTexture();
            Texture2D texChevron = GenerateAndSaveChevronSignTexture();

            return new RoadVisualPalette
            {
                SubRoad2Lane = CreateOrUpdateTexturedLitMaterial(SubRoad2LaneMatPath, urpLit, tex2Lane, 0.25f, alphaClip: false),
                SubRoad4Lane = CreateOrUpdateTexturedLitMaterial(SubRoad4LaneMatPath, urpLit, tex4Lane, 0.25f, alphaClip: false),
                ChowkPlaza = CreateOrUpdateTexturedLitMaterial(ChowkPlazaMatPath, urpLit, texChowk, 0.25f, alphaClip: false),
                Crosswalk = CreateOrUpdateTexturedLitMaterial(CrosswalkMatPath, urpLit, texCross, 0.20f, alphaClip: true),
                BarricadeHazard = CreateOrUpdateTexturedLitMaterial(BarricadeHazardMatPath, urpLit, texHazard, 0.30f, alphaClip: false),
                ChevronSign = CreateOrUpdateTexturedLitMaterial(ChevronSignMatPath, urpLit, texChevron, 0.30f, alphaClip: false)
            };
        }

        private static Color32 EvaluateAsphaltGrain(int x, int y)
        {
            // Identical deterministic dark charcoal asphalt grain used in Tex_RoadAsphalt_Dashed.png
            int grain = ((x * 73856093) ^ (y * 19349663)) & 7;
            byte baseVal = (byte)(40 + (grain - 3));
            return new Color32(baseVal, (byte)(baseVal + 2), (byte)(baseVal + 6), 255);
        }

        private static Texture2D GenerateAndSaveSubRoad2LaneTexture()
        {
            const int size = 512;
            Color32[] pixels = new Color32[size * size];
            Color32 lineWhite = new Color32(232, 232, 228, 255);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                bool dashOn = v < 0.48f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    Color32 col = EvaluateAsphaltGrain(x, y);

                    // Crisp white solid outer edge lines (U = 0.06 and U = 0.94) + dashed centerline (U = 0.50)
                    if (Mathf.Abs(u - 0.06f) <= 0.011f || Mathf.Abs(u - 0.94f) <= 0.011f)
                    {
                        col = lineWhite;
                    }
                    else if (dashOn && Mathf.Abs(u - 0.50f) <= 0.014f)
                    {
                        col = lineWhite;
                    }

                    pixels[row + x] = col;
                }
            }

            return WritePngAndImportTexture(SubRoad2LaneTexPath, pixels, size, size, alphaIsTransparency: false);
        }

        private static Texture2D GenerateAndSaveSubRoad4LaneTexture()
        {
            const int size = 512;
            Color32[] pixels = new Color32[size * size];
            Color32 lineWhite = new Color32(232, 232, 228, 255);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                bool dashOn = v < 0.48f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    Color32 col = EvaluateAsphaltGrain(x, y);

                    // Crisp outer edge lines + double centerline + dashed inner lane dividers
                    if (Mathf.Abs(u - 0.055f) <= 0.010f || Mathf.Abs(u - 0.945f) <= 0.010f)
                    {
                        col = lineWhite;
                    }
                    else if ((u >= 0.480f && u <= 0.492f) || (u >= 0.508f && u <= 0.520f))
                    {
                        col = lineWhite;
                    }
                    else if (dashOn && (Mathf.Abs(u - 0.275f) <= 0.009f || Mathf.Abs(u - 0.725f) <= 0.009f))
                    {
                        col = lineWhite;
                    }

                    pixels[row + x] = col;
                }
            }

            return WritePngAndImportTexture(SubRoad4LaneTexPath, pixels, size, size, alphaIsTransparency: false);
        }

        private static Texture2D GenerateAndSaveChowkPlazaTexture()
        {
            const int size = 512;
            Color32[] pixels = new Color32[size * size];
            Color32 lineWhite = new Color32(226, 226, 222, 255);
            Color32 edgeMuted = new Color32(198, 198, 192, 255);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                bool dashOn = v < 0.48f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    // U = normalized radius from Chowk center (0) to PlazaRadius (1)
                    float u = x / (float)size;
                    Color32 col = EvaluateAsphaltGrain(x, y);

                    if (u >= 0.950f && u <= 0.976f)
                    {
                        col = lineWhite; // Painted circular outer ring line
                    }
                    else if (dashOn && u >= 0.625f && u <= 0.642f)
                    {
                        col = edgeMuted; // Mid-rotary dashed circulating ring
                    }
                    else if (u >= 0.320f && u <= 0.335f)
                    {
                        col = edgeMuted; // Inner island perimeter line
                    }

                    pixels[row + x] = col;
                }
            }

            return WritePngAndImportTexture(ChowkPlazaTexPath, pixels, size, size, alphaIsTransparency: false);
        }

        private static Texture2D GenerateAndSaveCrosswalkTexture()
        {
            const int size = 256;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                bool insideV = v >= 0.08f && v <= 0.92f;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float barPhase = Mathf.Repeat(u * 6.0f, 1.0f);
                    bool barOn = insideV && barPhase >= 0.20f && barPhase <= 0.78f;

                    pixels[row + x] = barOn
                        ? new Color32(240, 240, 236, 255)
                        : new Color32(240, 240, 236, 0);
                }
            }

            return WritePngAndImportTexture(CrosswalkTexPath, pixels, size, size, alphaIsTransparency: true);
        }

        private static Texture2D GenerateAndSaveBarricadeHazardTexture()
        {
            const int size = 256;
            Color32[] pixels = new Color32[size * size];
            Color32 yellow = new Color32(245, 186, 16, 255);
            Color32 black = new Color32(22, 24, 30, 255);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float band = Mathf.Repeat(u * 3.0f + v * 3.0f, 1.0f);
                    pixels[row + x] = band < 0.50f ? yellow : black;
                }
            }

            return WritePngAndImportTexture(BarricadeHazardTexPath, pixels, size, size, alphaIsTransparency: false);
        }

        private static Texture2D GenerateAndSaveChevronSignTexture()
        {
            const int size = 256;
            Color32[] pixels = new Color32[size * size];
            Color32 redBg = new Color32(204, 28, 28, 255);
            Color32 whiteStripe = new Color32(246, 246, 244, 255);

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                float dy = Mathf.Abs(v - 0.5f);
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    bool border = u < 0.045f || u > 0.955f || v < 0.06f || v > 0.94f;

                    // Two bold directional chevrons pointing rightward along +U
                    float tip1 = 0.42f - dy * 0.56f;
                    float tip2 = 0.78f - dy * 0.56f;
                    bool chev1 = u >= (tip1 - 0.14f) && u <= tip1;
                    bool chev2 = u >= (tip2 - 0.14f) && u <= tip2;
                    bool insideY = dy <= 0.36f;

                    pixels[row + x] = (border || (insideY && (chev1 || chev2))) ? whiteStripe : redBg;
                }
            }

            return WritePngAndImportTexture(ChevronSignTexPath, pixels, size, size, alphaIsTransparency: false);
        }

        private static Texture2D WritePngAndImportTexture(
            string assetPath,
            Color32[] pixels,
            int width,
            int height,
            bool alphaIsTransparency)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: true);
            try
            {
                tex.SetPixels32(pixels);
                tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
                byte[] png = tex.EncodeToPNG();
                string fullPath = Path.GetFullPath(assetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
                File.WriteAllBytes(fullPath, png);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.sRGBTexture = true;
                importer.alphaIsTransparency = alphaIsTransparency;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Material CreateOrUpdateTexturedLitMaterial(
            string matPath,
            Shader urpLit,
            Texture2D tex,
            float smoothness,
            bool alphaClip)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(urpLit) { name = Path.GetFileNameWithoutExtension(matPath), enableInstancing = true };
                AssetDatabase.CreateAsset(mat, matPath);
            }

            mat.enableInstancing = true;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);

            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }

            if (alphaClip)
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
                if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.45f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.renderQueue = (int)RenderQueue.AlphaTest;
                mat.SetOverrideTag("RenderType", "TransparentCutout");
            }
            else
            {
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
                if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.renderQueue = -1;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        // =========================================================================
        // 2. CHOWK RESOLUTION & OPTION A DIVIDER SPLIT
        // =========================================================================

        public static List<ResolvedChowk> ResolveChowks(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked)
        {
            if (config == null || baked == null || baked.Positions == null || baked.SampleCount == 0)
            {
                return new List<ResolvedChowk>(0);
            }

            if (config.Chowks == null || config.Chowks.Count == 0)
            {
                config.PopulateDefaultKalyanChowks();
            }

            List<ResolvedChowk> resolved = new List<ResolvedChowk>(config.Chowks.Count);
            double cosLat = Math.Cos(config.OriginLatitude * (Math.PI / 180.0));
            Vector3[] positions = baked.Positions;
            Vector3[] tangents = baked.Tangents;
            int n = positions.Length;

            for (int i = 0; i < config.Chowks.Count; i++)
            {
                ChowkConfig c = config.Chowks[i];
                Vector2 xz;
                int nearIdx;

                if (Math.Abs(c.Latitude) > 0.0001 || Math.Abs(c.Longitude) > 0.0001)
                {
                    xz = new Vector2(
                        (float)((c.Longitude - config.OriginLongitude) * 111320.0 * cosLat * config.TrackScale),
                        (float)((c.Latitude - config.OriginLatitude) * 111132.0 * config.TrackScale));
                    nearIdx = FindNearestSampleIndexXZ(xz, positions);
                }
                else
                {
                    nearIdx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Repeat(c.NormalizedT, 1f) * (n - 1)), 0, n - 1);
                    xz = new Vector2(positions[nearIdx].x, positions[nearIdx].z);
                }

                Vector3 tan3 = tangents[nearIdx];
                Vector2 tanXZ = new Vector2(tan3.x, tan3.z);
                tanXZ = tanXZ.sqrMagnitude > 0.0001f ? tanXZ.normalized : Vector2.right;

                resolved.Add(new ResolvedChowk
                {
                    Name = c.Name,
                    LinkedLandmarkName = c.LinkedLandmarkName,
                    Center = new Vector3(xz.x, 0f, xz.y),
                    CenterXZ = xz,
                    PlazaRadius = c.PlazaRadiusMeters,
                    IslandRadius = c.IslandRadiusMeters,
                    NearestSplineDist = nearIdx * BakedSplineAsset.SampleIntervalMeters,
                    ApproachTangentXZ = tanXZ
                });
            }

            return resolved;
        }

        public static bool IsPointInsideAnyChowk(
            Vector2 ptXZ,
            List<ResolvedChowk> chowks,
            float extraRadius,
            out ResolvedChowk matchedChowk)
        {
            if (chowks != null)
            {
                for (int i = 0; i < chowks.Count; i++)
                {
                    float r = chowks[i].PlazaRadius + extraRadius;
                    if ((ptXZ - chowks[i].CenterXZ).sqrMagnitude <= r * r)
                    {
                        matchedChowk = chowks[i];
                        return true;
                    }
                }
            }

            matchedChowk = default;
            return false;
        }

        public static bool IsPointInsideAnyChowk(Vector2 ptXZ, List<ResolvedChowk> chowks, float extraRadius)
        {
            return IsPointInsideAnyChowk(ptXZ, chowks, extraRadius, out _);
        }

        /// <summary>
        /// Splits dividers cleanly per Option A:
        /// - Small/Thin ground dividers (!IsFlyover, 0.15m < w <= 1.0m): 0.16m sloped curb on Layer TrackRoad WITH MeshCollider.
        /// - Wide ground medians (!IsFlyover, w > 1.0m) & Flyover barriers (IsFlyover, w > 0.15m): tall barrier on Default, TrackWall BoxColliders.
        /// </summary>
        public static void BuildOptionADividerMeshes(
            Transform trackRoot,
            Vector3[] centers,
            Vector3[] rights,
            float[] divWidths,
            float[] divHeights,
            bool[] isFlyover,
            float[] dists,
            int sliceCount,
            float totalLength,
            Material dividerCurbMat)
        {
            BuildDividerSubsetMesh(
                trackRoot,
                centers,
                rights,
                divWidths,
                divHeights,
                isFlyover,
                dists,
                sliceCount,
                totalLength,
                dividerCurbMat,
                buildSmallCrossable: true);

            BuildDividerSubsetMesh(
                trackRoot,
                centers,
                rights,
                divWidths,
                divHeights,
                isFlyover,
                dists,
                sliceCount,
                totalLength,
                dividerCurbMat,
                buildSmallCrossable: false);
        }

        private static void BuildDividerSubsetMesh(
            Transform trackRoot,
            Vector3[] centers,
            Vector3[] rights,
            float[] divWidths,
            float[] divHeights,
            bool[] isFlyover,
            float[] dists,
            int sliceCount,
            float totalLength,
            Material dividerCurbMat,
            bool buildSmallCrossable)
        {
            List<Vector3> verts = new List<Vector3>(sliceCount * 8);
            List<Vector2> uvs = new List<Vector2>(sliceCount * 8);
            List<int> tris = new List<int>(sliceCount * 16);

            bool[] active = new bool[sliceCount];
            for (int i = 0; i < sliceCount; i++)
            {
                float w = divWidths[i];
                if (w <= KalyanMapRebuilder.DividerMinActiveWidth)
                {
                    active[i] = false;
                    continue;
                }

                bool fly = isFlyover != null && i < isFlyover.Length && isFlyover[i];
                bool isSmallGround = !fly && w <= SmallDividerMaxWidth;
                active[i] = buildSmallCrossable ? isSmallGround : !isSmallGround;
            }

            const float baseSink = -0.04f;
            float vScale = totalLength > 1f ? Mathf.Max(1f, Mathf.Round(totalLength * 0.5f)) / totalLength : 0.5f;

            for (int i = 0; i < sliceCount; i++)
            {
                int next = (i + 1) % sliceCount;
                if (!active[i] || !active[next]) continue;

                int prev = (i - 1 + sliceCount) % sliceCount;
                int next2 = (next + 1) % sliceCount;
                bool isRunStart = !active[prev];
                bool isRunEnd = !active[next2];

                bool fly0 = isFlyover != null && i < isFlyover.Length && isFlyover[i];
                bool fly1 = isFlyover != null && next < isFlyover.Length && isFlyover[next];

                GetOptionADividerRingPoints(centers[i], rights[i], divWidths[i], divHeights[i], fly0, buildSmallCrossable, baseSink,
                    out Vector3 aLB, out Vector3 aLT, out Vector3 aRT, out Vector3 aRB);
                GetOptionADividerRingPoints(centers[next], rights[next], divWidths[next], divHeights[next], fly1, buildSmallCrossable, baseSink,
                    out Vector3 bLB, out Vector3 bLT, out Vector3 bRT, out Vector3 bRB);

                float v0 = dists[i] * vScale;
                float v1 = (next == 0 ? totalLength : dists[next]) * vScale;

                float topU0, topU1;
                if (buildSmallCrossable)
                {
                    topU0 = 0.48f;
                    topU1 = 0.62f;
                }
                else
                {
                    bool bothGroundWide = !fly0 && !fly1 && Mathf.Min(divWidths[i], divWidths[next]) > SmallDividerMaxWidth;
                    topU0 = bothGroundWide ? 0.68f : 0.48f;
                    topU1 = bothGroundWide ? 0.98f : 0.62f;
                }

                EmitDividerQuad(verts, uvs, tris, aLB, bLB, bLT, aLT, 0.02f, 0.44f, v0, v1);
                EmitDividerQuad(verts, uvs, tris, aLT, bLT, bRT, aRT, topU0, topU1, v0, v1);
                EmitDividerQuad(verts, uvs, tris, aRT, bRT, bRB, aRB, 0.44f, 0.02f, v0, v1);

                if (isRunStart)
                {
                    EmitDividerQuad(verts, uvs, tris, aRB, aRT, aLT, aLB, 0.04f, 0.42f, 0f, 0.5f);
                }
                if (isRunEnd)
                {
                    EmitDividerQuad(verts, uvs, tris, bLB, bLT, bRT, bRB, 0.04f, 0.42f, 0f, 0.5f);
                }
            }

            string meshName = buildSmallCrossable ? "KalyanSmallDividers" : "KalyanSolidDividers";
            string meshPath = buildSmallCrossable ? SmallDividersMeshPath : SolidDividersMeshPath;
            string goName = buildSmallCrossable ? "SmallDividers" : "SolidDividers";

            Mesh mesh = new Mesh { name = meshName };
            if (verts.Count > 0)
            {
                if (verts.Count > 60000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
            }
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, meshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);

            if (saved == null || saved.vertexCount == 0) return;

            GameObject go = new GameObject(goName);
            go.transform.SetParent(trackRoot, false);
            go.isStatic = true;

            if (buildSmallCrossable)
            {
                int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
                go.layer = trackRoadLayer >= 0 ? trackRoadLayer : 0;
            }

            go.AddComponent<MeshFilter>().sharedMesh = saved;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = dividerCurbMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            if (buildSmallCrossable)
            {
                MeshCollider mc = go.AddComponent<MeshCollider>();
                mc.convex = false;
                mc.sharedMesh = saved;
            }
        }

        private static void GetOptionADividerRingPoints(
            Vector3 center,
            Vector3 right,
            float divW,
            float divH,
            bool isFlyover,
            bool isSmallCrossable,
            float baseSink,
            out Vector3 leftBase,
            out Vector3 leftTop,
            out Vector3 rightTop,
            out Vector3 rightBase)
        {
            float halfBase = divW * 0.5f;
            float h;
            float bevelInset;

            if (isSmallCrossable)
            {
                // Low, gently beveled sloped curb (0.16m high) so 2-point suspension hops cleanly across
                h = SmallDividerHeight;
                bevelInset = Mathf.Min(halfBase * 0.45f, 0.22f);
            }
            else if (isFlyover)
            {
                h = Mathf.Max(0.75f, divH);
                bevelInset = Mathf.Min(halfBase * 0.25f, 0.14f);
            }
            else
            {
                h = Mathf.Clamp(divH, 0.45f, 0.55f);
                bevelInset = Mathf.Min(halfBase * 0.14f, 0.10f);
            }

            float halfTop = Mathf.Max(0.05f, halfBase - bevelInset);
            leftBase = center - right * halfBase + Vector3.up * baseSink;
            rightBase = center + right * halfBase + Vector3.up * baseSink;
            leftTop = center - right * halfTop + Vector3.up * h;
            rightTop = center + right * halfTop + Vector3.up * h;
        }

        // =========================================================================
        // 3. FIVE OPEN CHOWK PLAZAS, ISLANDS, CURBS & ARC PERIMETER WALLS
        // =========================================================================

        public static void BuildChowkPlazasIslandsCurbsAndWalls(
            Transform trackRoot,
            Transform wallsRoot,
            BakedSplineAsset baked,
            TrackCorridorConfigSO corridorConfig,
            List<ResolvedChowk> chowks,
            List<SubRoadStubData> groundSubRoads,
            Material chowkPlazaMat,
            Material curbMat,
            Material greenMat,
            List<SubRoadMouth> subRoadMouths = null)
        {
            if (chowks == null || chowks.Count == 0) return;

            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            if (trackRoadLayer < 0) trackRoadLayer = 0;
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            BuildChowkPlazasObject(trackRoot, chowks, chowkPlazaMat, trackRoadLayer);
            BuildChowkFloorPads(trackRoot, chowks, trackRoadLayer);
            BuildChowkIslandsObject(trackRoot, wallsRoot, chowks, curbMat, greenMat, trackWallLayer);
            BuildChowkPerimeterCurbsAndWalls(trackRoot, wallsRoot, baked, corridorConfig, chowks, groundSubRoads, subRoadMouths, curbMat, trackWallLayer);
        }

        private static void BuildChowkPlazasObject(
            Transform trackRoot,
            List<ResolvedChowk> chowks,
            Material plazaMat,
            int trackRoadLayer)
        {
            const int sectors = 40;
            List<Vector3> verts = new List<Vector3>(chowks.Count * (sectors * 4 + 1));
            List<Vector2> uvs = new List<Vector2>(chowks.Count * (sectors * 4 + 1));
            List<int> tris = new List<int>(chowks.Count * sectors * 21);

            for (int c = 0; c < chowks.Count; c++)
            {
                ResolvedChowk ch = chowks[c];
                float rInner = Mathf.Min(ch.IslandRadius + 0.7f, ch.PlazaRadius * 0.42f);
                float rMid = Mathf.Lerp(rInner, ch.PlazaRadius, 0.50f);
                float rOuter = ch.PlazaRadius;

                int centerIdx = verts.Count;
                verts.Add(new Vector3(ch.CenterXZ.x, ChowkPlazaY, ch.CenterXZ.y));
                uvs.Add(new Vector2(0f, 0f));

                int ringStart = verts.Count;
                float[] radii = { rInner, rMid, rOuter };
                float[] uVals = { 0.328f, 0.633f, 1.0f };
                float ringPerimeterTiles = Mathf.Max(6f, Mathf.Round(2f * Mathf.PI * rMid / 8.0f));

                for (int s = 0; s <= sectors; s++)
                {
                    float frac = s / (float)sectors;
                    float ang = frac * Mathf.PI * 2f;
                    float cos = Mathf.Cos(ang);
                    float sin = Mathf.Sin(ang);
                    float v = frac * ringPerimeterTiles;

                    for (int r = 0; r < 3; r++)
                    {
                        float rad = radii[r];
                        verts.Add(new Vector3(ch.CenterXZ.x + cos * rad, ChowkPlazaY, ch.CenterXZ.y + sin * rad));
                        uvs.Add(new Vector2(uVals[r], v));
                    }
                }

                // Winding strictly +Y UP in Unity left-handed space:
                // Increasing angle (cos(a), sin(a)) moves CCW in XZ, so (center -> s+1 -> s) faces +Y up
                for (int s = 0; s < sectors; s++)
                {
                    int b0 = ringStart + s * 3;
                    int b1 = ringStart + (s + 1) * 3;

                    tris.Add(centerIdx);
                    tris.Add(b1 + 0);
                    tris.Add(b0 + 0);

                    AddQuad(tris, b0 + 0, b1 + 0, b1 + 1, b0 + 1);
                    AddQuad(tris, b0 + 1, b1 + 1, b1 + 2, b0 + 2);
                }
            }

            // Enforce strictly +Y upward winding on every Chowk plaza triangle BEFORE computing normals or saving asset
            for (int t = 0; t + 2 < tris.Count; t += 3)
            {
                Vector3 v0 = verts[tris[t]];
                Vector3 v1 = verts[tris[t + 1]];
                Vector3 v2 = verts[tris[t + 2]];
                Vector3 faceN = Vector3.Cross(v1 - v0, v2 - v0);
                if (faceN.y < 0f)
                {
                    int tmp = tris[t + 1];
                    tris[t + 1] = tris[t + 2];
                    tris[t + 2] = tmp;
                }
            }

            Mesh mesh = new Mesh { name = "KalyanChowkPlazas" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, ChowkPlazasMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(ChowkPlazasMeshPath);

            GameObject go = new GameObject("KalyanChowkPlazas");
            go.transform.SetParent(trackRoot, false);
            go.layer = trackRoadLayer;
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = saved;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = plazaMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            MeshCollider col = go.AddComponent<MeshCollider>();
            col.convex = false;
            col.sharedMesh = saved;
        }

        private static void BuildChowkFloorPads(
            Transform trackRoot,
            List<ResolvedChowk> chowks,
            int trackRoadLayer)
        {
            for (int c = 0; c < chowks.Count; c++)
            {
                ResolvedChowk ch = chowks[c];
                string safeName = SanitizeName(ch.Name);
                GameObject padGo = new GameObject($"ChowkFloorPad_{safeName}");
                padGo.transform.SetParent(trackRoot, false);
                padGo.layer = trackRoadLayer;
                padGo.isStatic = true;
                padGo.transform.position = new Vector3(ch.CenterXZ.x, ch.Center.y - 1.0f, ch.CenterXZ.y);

                float padWidth = ch.PlazaRadius * 2.3f;
                BoxCollider box = padGo.AddComponent<BoxCollider>();
                box.isTrigger = false;
                box.size = new Vector3(padWidth, 2.0f, padWidth);
            }
        }

        private static void BuildChowkIslandsObject(
            Transform trackRoot,
            Transform wallsRoot,
            List<ResolvedChowk> chowks,
            Material curbMat,
            Material greenMat,
            int trackWallLayer)
        {
            const int sectors = 32;
            const float curbWidth = 0.55f;
            const float curbTopY = 0.28f;
            const float lawnY = 0.24f;
            const float bottomY = -0.05f;

            List<Vector3> verts = new List<Vector3>(chowks.Count * (sectors * 6 + 1));
            List<Vector2> uvs = new List<Vector2>(chowks.Count * (sectors * 6 + 1));
            List<int> curbTris = new List<int>(chowks.Count * sectors * 18);
            List<int> lawnTris = new List<int>(chowks.Count * sectors * 3);

            GameObject islandColRoot = new GameObject("ChowkIslandColliders");
            islandColRoot.transform.SetParent(wallsRoot, false);
            islandColRoot.isStatic = true;

            for (int c = 0; c < chowks.Count; c++)
            {
                ResolvedChowk ch = chowks[c];
                float rOuter = ch.IslandRadius;
                float rInner = Mathf.Max(1.0f, rOuter - curbWidth);

                int lawnCenterIdx = verts.Count;
                verts.Add(new Vector3(ch.CenterXZ.x, lawnY, ch.CenterXZ.y));
                uvs.Add(new Vector2(0.5f, 0.5f));

                int curbBase = verts.Count;
                for (int s = 0; s <= sectors; s++)
                {
                    float frac = s / (float)sectors;
                    float ang = frac * Mathf.PI * 2f;
                    float cos = Mathf.Cos(ang);
                    float sin = Mathf.Sin(ang);

                    verts.Add(new Vector3(ch.CenterXZ.x + cos * rOuter, bottomY, ch.CenterXZ.y + sin * rOuter)); // +0 outBot
                    verts.Add(new Vector3(ch.CenterXZ.x + cos * rOuter, curbTopY, ch.CenterXZ.y + sin * rOuter)); // +1 outTop
                    verts.Add(new Vector3(ch.CenterXZ.x + cos * rInner, curbTopY, ch.CenterXZ.y + sin * rInner)); // +2 inTop
                    verts.Add(new Vector3(ch.CenterXZ.x + cos * rInner, lawnY, ch.CenterXZ.y + sin * rInner)); // +3 lawnEdge

                    uvs.Add(new Vector2(0f, frac * 6f));
                    uvs.Add(new Vector2(0.35f, frac * 6f));
                    uvs.Add(new Vector2(0.75f, frac * 6f));
                    uvs.Add(new Vector2(0.5f + cos * 0.45f, 0.5f + sin * 0.45f));
                }

                for (int s = 0; s < sectors; s++)
                {
                    int b0 = curbBase + s * 4;
                    int b1 = curbBase + (s + 1) * 4;

                    // Outer vertical curb ring facing outward (around circle center)
                    AddQuad(curbTris, b0 + 0, b0 + 1, b1 + 1, b1 + 0);
                    // Top white curb rim facing +Y up
                    AddQuad(curbTris, b0 + 1, b0 + 2, b1 + 2, b1 + 1);
                    // Inner drop to lawn facing inward
                    AddQuad(curbTris, b0 + 2, b0 + 3, b1 + 3, b1 + 2);
                    // Green lawn top facing +Y up
                    lawnTris.Add(lawnCenterIdx);
                    lawnTris.Add(b1 + 3);
                    lawnTris.Add(b0 + 3);
                }

                // ONE primitive circular CapsuleCollider per Chowk Island on Layer TrackWall
                string safeName = SanitizeName(ch.Name);
                GameObject colGo = new GameObject($"ChowkIslandCol_{c:00}_{safeName}");
                colGo.transform.SetParent(islandColRoot.transform, false);
                colGo.transform.SetPositionAndRotation(ch.Center, Quaternion.identity);
                colGo.layer = trackWallLayer;
                colGo.isStatic = true;

                CapsuleCollider cap = colGo.AddComponent<CapsuleCollider>();
                cap.direction = 1; // Vertical Y axis -> crisp circular XZ collision profile
                cap.radius = Mathf.Max(1.0f, rOuter - 0.12f);
                cap.height = 5.0f;
                cap.center = new Vector3(0f, 2.0f, 0f);
                cap.isTrigger = false;
                cap.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
            }

            Mesh mesh = new Mesh { name = "KalyanChowkIslands", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(curbTris, 0);
            mesh.SetTriangles(lawnTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, ChowkIslandsMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(ChowkIslandsMeshPath);

            GameObject go = new GameObject("KalyanChowkIslands");
            go.transform.SetParent(trackRoot, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = saved;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = new[] { curbMat, greenMat };
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void BuildChowkPerimeterCurbsAndWalls(
            Transform trackRoot,
            Transform wallsRoot,
            BakedSplineAsset baked,
            TrackCorridorConfigSO corridorConfig,
            List<ResolvedChowk> chowks,
            List<SubRoadStubData> groundSubRoads,
            List<SubRoadMouth> subRoadMouths,
            Material curbMat,
            int trackWallLayer)
        {
            const int sectors = 72;
            const float curbOutWidth = 1.40f;
            const float curbTopY = 0.26f;
            const float curbBotY = -0.25f;

            List<Vector3> verts = new List<Vector3>(chowks.Count * sectors * 8);
            List<Vector2> uvs = new List<Vector2>(chowks.Count * sectors * 8);
            List<int> tris = new List<int>(chowks.Count * sectors * 24);

            GameObject perimeterRoot = new GameObject("ChowkPerimeterWalls");
            perimeterRoot.transform.SetParent(wallsRoot, false);
            perimeterRoot.isStatic = true;

            for (int c = 0; c < chowks.Count; c++)
            {
                ResolvedChowk ch = chowks[c];
                bool isDurgadi = c == 0 || ch.Name.IndexOf("Durgadi", StringComparison.OrdinalIgnoreCase) >= 0;
                bool[] solidCurbSector = new bool[sectors];
                bool[] solidWallSector = new bool[sectors];

                for (int s = 0; s < sectors; s++)
                {
                    float angMid = ((s + 0.5f) / sectors) * Mathf.PI * 2f;
                    Vector2 radial = new Vector2(Mathf.Cos(angMid), Mathf.Sin(angMid));
                    Vector2 rimPt = ch.CenterXZ + radial * ch.PlazaRadius;
                    Vector2 outerPt = ch.CenterXZ + radial * (ch.PlazaRadius + 2.0f);
                    Vector2 probeExitPt = ch.CenterXZ + radial * (ch.PlazaRadius + 4.5f);

                    bool openVisualByRoad =
                        IsPointInsideGroundMainRoad(rimPt, baked, 0.9f) ||
                        IsPointInsideGroundMainRoad(outerPt, baked, 0.9f) ||
                        IsPointInsideAnyGroundSubRoad(rimPt, groundSubRoads, 0.7f) ||
                        IsPointInsideAnyGroundSubRoad(outerPt, groundSubRoads, 0.7f);

                    // Durgadi uses custom curved sidewalk corner aprons instead of legacy perimeter circle curbs
                    solidCurbSector[s] = !isDurgadi && !openVisualByRoad;

                    // Keep TrackWall colliders solid everywhere except verified ground main-road exits and barricaded mouths
                    bool isMainExitWallOpen =
                        IsPointInsideGroundMainRoadExact(rimPt, baked, isDurgadi ? -0.50f : -0.05f) &&
                        IsPointInsideGroundMainRoadExact(probeExitPt, baked, isDurgadi ? -0.15f : 0.20f);
                    bool isBarricadedMouthOpen = IsPointInsideChowkBarricadedMouth(radial, ch.CenterXZ, ch.PlazaRadius, subRoadMouths);
                    bool isDurgadiArmOpen = isDurgadi && corridorConfig != null &&
                                            IsPointInsideDurgadiNonRaceArmOpening(rimPt, ch, corridorConfig.DurgadiLayout);

                    solidWallSector[s] = !(isMainExitWallOpen || isBarricadedMouthOpen || isDurgadiArmOpen);
                }

                string safeName = SanitizeName(ch.Name);
                for (int s = 0; s < sectors; s++)
                {
                    float a0 = (s / (float)sectors) * Mathf.PI * 2f;
                    float a1 = ((s + 1) / (float)sectors) * Mathf.PI * 2f;

                    Vector2 r0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
                    Vector2 r1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));

                    if (solidCurbSector[s])
                    {
                        Vector2 in0 = ch.CenterXZ + r0 * ch.PlazaRadius;
                        Vector2 in1 = ch.CenterXZ + r1 * ch.PlazaRadius;
                        Vector2 out0 = ch.CenterXZ + r0 * (ch.PlazaRadius + curbOutWidth);
                        Vector2 out1 = ch.CenterXZ + r1 * (ch.PlazaRadius + curbOutWidth);

                        // Raised curved curb segment facing inward toward chowk + top + outer face
                        int b = verts.Count;
                        verts.Add(new Vector3(in0.x, curbBotY, in0.y));  // 0
                        verts.Add(new Vector3(in0.x, curbTopY, in0.y));  // 1
                        verts.Add(new Vector3(out0.x, curbTopY, out0.y)); // 2
                        verts.Add(new Vector3(out0.x, curbBotY, out0.y)); // 3
                        verts.Add(new Vector3(in1.x, curbBotY, in1.y));  // 4
                        verts.Add(new Vector3(in1.x, curbTopY, in1.y));  // 5
                        verts.Add(new Vector3(out1.x, curbTopY, out1.y)); // 6
                        verts.Add(new Vector3(out1.x, curbBotY, out1.y)); // 7

                        uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0.35f, 0f)); uvs.Add(new Vector2(0.75f, 0f)); uvs.Add(new Vector2(1f, 0f));
                        uvs.Add(new Vector2(0f, 0.5f)); uvs.Add(new Vector2(0.35f, 0.5f)); uvs.Add(new Vector2(0.75f, 0.5f)); uvs.Add(new Vector2(1f, 0.5f));

                        AddQuad(tris, b + 0, b + 4, b + 5, b + 1); // Inner curb riser facing inward toward plaza
                        AddQuad(tris, b + 1, b + 5, b + 6, b + 2); // Top curb facing +Y up
                        AddQuad(tris, b + 2, b + 6, b + 7, b + 3); // Outer drop

                        if (!solidCurbSector[(s - 1 + sectors) % sectors])
                        {
                            AddQuad(tris, b + 0, b + 1, b + 2, b + 3); // Cap arc start
                        }
                        if (!solidCurbSector[(s + 1) % sectors])
                        {
                            AddQuad(tris, b + 4, b + 7, b + 6, b + 5); // Cap arc end
                        }
                    }

                    if (solidWallSector[s])
                    {
                        // Primitive TrackWall BoxCollider along the solid curb arc (+0.65m end overlap seals micro-gaps)
                        Vector2 wall0 = ch.CenterXZ + r0 * (ch.PlazaRadius + 0.5f);
                        Vector2 wall1 = ch.CenterXZ + r1 * (ch.PlazaRadius + 0.5f);
                        Vector2 chord2 = wall1 - wall0;
                        float chordLen = chord2.magnitude;
                        if (chordLen > 0.25f)
                        {
                            GameObject wallGo = new GameObject($"ChowkWall_{safeName}_{s:00}");
                            wallGo.transform.SetParent(perimeterRoot.transform, false);
                            wallGo.layer = trackWallLayer;
                            wallGo.isStatic = true;

                            Vector3 mid = new Vector3((wall0.x + wall1.x) * 0.5f, 1.40f, (wall0.y + wall1.y) * 0.5f);
                            Quaternion rot = Quaternion.LookRotation(new Vector3(chord2.x / chordLen, 0f, chord2.y / chordLen), Vector3.up);
                            wallGo.transform.SetPositionAndRotation(mid, rot);

                            BoxCollider box = wallGo.AddComponent<BoxCollider>();
                            box.isTrigger = false;
                            box.size = new Vector3(1.0f, 3.5f, chordLen + 0.65f);
                            box.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
                        }
                    }
                }
            }

            if (verts.Count == 0) return;

            Mesh mesh = new Mesh { name = "KalyanChowkCurbs" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, ChowkCurbsMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(ChowkCurbsMeshPath);

            GameObject go = new GameObject("KalyanChowkCurbs");
            go.transform.SetParent(trackRoot, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = saved;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = curbMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        // =========================================================================
        // 4. TEXTURED SUB-ROADS, MATCHING CURBS & EXACT-MOUTH BARRICADES
        // =========================================================================

        public static void BuildTexturedSubRoadsAndCurbs(
            List<SubRoadStubData> stubs,
            BakedSplineAsset baked,
            List<ResolvedChowk> chowks,
            RoadVisualPalette roadPalette,
            Material curbMat)
        {
            if (stubs == null || stubs.Count == 0) return;

            // 1. Sub-Roads (KalyanSubRoads.asset, 2 submeshes: 2-lane & 4-lane, ZERO colliders)
            List<CombineInstance> parts2Lane = new List<CombineInstance>(stubs.Count);
            List<CombineInstance> parts4Lane = new List<CombineInstance>(stubs.Count);
            List<Mesh> tempMeshes = new List<Mesh>(stubs.Count);

            for (int i = 0; i < stubs.Count; i++)
            {
                Mesh m = ExtrudeSubRoadStripMesh(stubs[i]);
                if (m == null || m.vertexCount == 0) continue;
                tempMeshes.Add(m);

                CombineInstance ci = new CombineInstance { mesh = m, transform = Matrix4x4.identity };
                if (stubs[i].Width >= 10.0f) parts4Lane.Add(ci);
                else parts2Lane.Add(ci);
            }

            Mesh sub2Mesh = CombineMeshList(parts2Lane);
            Mesh sub4Mesh = CombineMeshList(parts4Lane);

            List<Material> matList = new List<Material>(2);
            List<CombineInstance> finalParts = new List<CombineInstance>(2);
            if (sub2Mesh != null)
            {
                finalParts.Add(new CombineInstance { mesh = sub2Mesh, transform = Matrix4x4.identity });
                matList.Add(roadPalette.SubRoad2Lane);
            }
            if (sub4Mesh != null)
            {
                finalParts.Add(new CombineInstance { mesh = sub4Mesh, transform = Matrix4x4.identity });
                matList.Add(roadPalette.SubRoad4Lane);
            }

            if (finalParts.Count > 0)
            {
                Mesh combinedSubRoads = new Mesh { name = "KalyanSubRoads" };
                combinedSubRoads.indexFormat = IndexFormat.UInt32;
                combinedSubRoads.CombineMeshes(finalParts.ToArray(), mergeSubMeshes: false, useMatrices: false);
                combinedSubRoads.RecalculateNormals();
                combinedSubRoads.RecalculateBounds();
                AssetDatabase.CreateAsset(combinedSubRoads, SubRoadsMeshPath);
                Mesh savedSub = AssetDatabase.LoadAssetAtPath<Mesh>(SubRoadsMeshPath);

                GameObject go = new GameObject("KalyanSubRoads");
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = savedSub;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = matList.ToArray();
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }

            if (sub2Mesh != null) UnityEngine.Object.DestroyImmediate(sub2Mesh);
            if (sub4Mesh != null) UnityEngine.Object.DestroyImmediate(sub4Mesh);
            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }

            // 2. Sub-Road Footpaths / Curbs (KalyanSubRoadFootpaths.asset, matching Mat_CurbBarrier, ZERO colliders)
            BuildSubRoadCurbsObject(stubs, baked, chowks, curbMat);
        }

        private static Mesh ExtrudeSubRoadStripMesh(SubRoadStubData stub)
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
                fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;

                Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                verts[i * 2] = pts[i] - right * halfW;
                verts[i * 2 + 1] = pts[i] + right * halfW;

                // Clean strip UVs: U=0 left edge, U=1 right edge, V = cumulativeDistance / 8.0m
                float v = accumDist / 8.0f;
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

        private static void BuildSubRoadCurbsObject(
            List<SubRoadStubData> stubs,
            BakedSplineAsset baked,
            List<ResolvedChowk> chowks,
            Material curbMat)
        {
            const float curbWidth = 1.65f;
            const float curbTopY = 0.24f;
            const float curbBotY = -0.25f;

            List<Vector3> verts = new List<Vector3>(stubs.Count * 32);
            List<Vector2> uvs = new List<Vector2>(stubs.Count * 32);
            List<int> tris = new List<int>(stubs.Count * 64);

            for (int s = 0; s < stubs.Count; s++)
            {
                SubRoadStubData stub = stubs[s];
                if (stub.Width < 5.0f || stub.Points3D == null || stub.Points3D.Count < 2) continue;

                List<Vector3> pts = stub.Points3D;
                int n = pts.Count;
                float halfW = stub.Width * 0.5f;

                Vector3[] rights = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 prev = pts[Mathf.Max(0, i - 1)];
                    Vector3 next = pts[Mathf.Min(n - 1, i + 1)];
                    Vector3 fwd = new Vector3(next.x - prev.x, 0f, next.z - prev.z);
                    fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
                    rights[i] = new Vector3(fwd.z, 0f, -fwd.x);
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    bool prevSegDrawn = false;
                    float accum = 0f;

                    for (int i = 0; i < n - 1; i++)
                    {
                        float segLen = Vector3.Distance(pts[i], pts[i + 1]);
                        float v0 = accum * 0.25f;
                        float v1 = (accum + segLen) * 0.25f;
                        accum += segLen;

                        Vector3 in0 = pts[i] + rights[i] * (side * halfW);
                        Vector3 out0 = pts[i] + rights[i] * (side * (halfW + curbWidth));
                        Vector3 in1 = pts[i + 1] + rights[i + 1] * (side * halfW);
                        Vector3 out1 = pts[i + 1] + rights[i + 1] * (side * (halfW + curbWidth));

                        Vector2 midInXZ = new Vector2((in0.x + in1.x) * 0.5f, (in0.z + in1.z) * 0.5f);
                        Vector2 midOutXZ = new Vector2((out0.x + out1.x) * 0.5f, (out0.z + out1.z) * 0.5f);
                        Vector2 midXZ = (midInXZ + midOutXZ) * 0.5f;

                        // Never draw sub-road curbs across Chowks, Main Ground Road mouths, or intersecting sub-roads
                        bool blocked =
                            IsPointInsideAnyChowk(midInXZ, chowks, 1.5f) ||
                            IsPointInsideAnyChowk(midOutXZ, chowks, 1.5f) ||
                            IsPointInsideGroundMainRoad(midInXZ, baked, 3.1f) ||
                            IsPointInsideGroundMainRoad(midXZ, baked, 2.8f) ||
                            IsPointInsideOtherSubRoad(midXZ, s, stubs, 0.45f) ||
                            IsPointInsideOtherSubRoad(midInXZ, s, stubs, 0.25f);

                        if (blocked)
                        {
                            prevSegDrawn = false;
                            continue;
                        }

                        float yBase0 = pts[i].y;
                        float yBase1 = pts[i + 1].y;

                        int b = verts.Count;
                        verts.Add(new Vector3(in0.x, yBase0 + curbBotY, in0.z));   // 0
                        verts.Add(new Vector3(in0.x, yBase0 + curbTopY, in0.z));   // 1
                        verts.Add(new Vector3(out0.x, yBase0 + curbTopY, out0.z)); // 2
                        verts.Add(new Vector3(out0.x, yBase0 + curbBotY, out0.z)); // 3
                        verts.Add(new Vector3(in1.x, yBase1 + curbBotY, in1.z));   // 4
                        verts.Add(new Vector3(in1.x, yBase1 + curbTopY, in1.z));   // 5
                        verts.Add(new Vector3(out1.x, yBase1 + curbTopY, out1.z)); // 6
                        verts.Add(new Vector3(out1.x, yBase1 + curbBotY, out1.z)); // 7

                        uvs.Add(new Vector2(0f, v0)); uvs.Add(new Vector2(0.35f, v0)); uvs.Add(new Vector2(0.75f, v0)); uvs.Add(new Vector2(1f, v0));
                        uvs.Add(new Vector2(0f, v1)); uvs.Add(new Vector2(0.35f, v1)); uvs.Add(new Vector2(0.75f, v1)); uvs.Add(new Vector2(1f, v1));

                        if (side < 0)
                        {
                            AddQuad(tris, b + 1, b + 5, b + 4, b + 0);
                            AddQuad(tris, b + 2, b + 6, b + 5, b + 1);
                            AddQuad(tris, b + 3, b + 7, b + 6, b + 2);
                            if (!prevSegDrawn) AddQuad(tris, b + 0, b + 3, b + 2, b + 1);
                        }
                        else
                        {
                            AddQuad(tris, b + 0, b + 4, b + 5, b + 1);
                            AddQuad(tris, b + 1, b + 5, b + 6, b + 2);
                            AddQuad(tris, b + 2, b + 6, b + 7, b + 3);
                            if (!prevSegDrawn) AddQuad(tris, b + 0, b + 1, b + 2, b + 3);
                        }

                        prevSegDrawn = true;
                    }
                }
            }

            if (verts.Count == 0) return;

            Mesh mesh = new Mesh { name = "KalyanSubRoadFootpaths" };
            if (verts.Count > 60000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, SubRoadFootpathsMeshPath);
            Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(SubRoadFootpathsMeshPath);

            GameObject go = new GameObject("KalyanSubRoadFootpaths");
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = saved;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = curbMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        public static List<SubRoadMouth> DetectExactSubRoadMouths(
            List<SubRoadStubData> stubs,
            BakedSplineAsset baked,
            List<ResolvedChowk> chowks)
        {
            List<SubRoadMouth> candidates = new List<SubRoadMouth>(64);
            if (stubs == null || stubs.Count == 0) return candidates;

            Vector3[] positions = baked.Positions;
            Vector3[] rights = baked.RightVectors;

            for (int s = 0; s < stubs.Count; s++)
            {
                SubRoadStubData stub = stubs[s];
                if (stub.Width < 5.0f || stub.Points3D == null || stub.Points3D.Count < 2) continue;

                List<Vector3> pts = stub.Points3D;
                for (int endIdx = 0; endIdx < 2; endIdx++)
                {
                    bool isStart = endIdx == 0;
                    int i0 = isStart ? 0 : pts.Count - 1;
                    int iNext = isStart ? Mathf.Min(pts.Count - 1, 1) : Mathf.Max(0, pts.Count - 2);
                    int step = isStart ? 1 : -1;

                    // Compute smooth outward direction along first ~8m heading away from junction
                    Vector2 pAnchor = new Vector2(pts[i0].x, pts[i0].z);
                    int reachIdx = i0;
                    for (int k = i0 + step; k >= 0 && k < pts.Count; k += step)
                    {
                        reachIdx = k;
                        if (Vector2.Distance(pAnchor, new Vector2(pts[k].x, pts[k].z)) >= 6.0f) break;
                    }

                    Vector2 outVec = new Vector2(pts[reachIdx].x - pAnchor.x, pts[reachIdx].z - pAnchor.y);
                    if (outVec.sqrMagnitude < 0.25f)
                    {
                        outVec = new Vector2(pts[iNext].x - pAnchor.x, pts[iNext].z - pAnchor.y);
                    }
                    if (outVec.sqrMagnitude < 0.01f) continue;
                    Vector2 outDir = outVec.normalized;

                    // Probe 4m further outward to make sure we do NOT point back onto ground main road or into a Chowk center
                    Vector2 probe4m = pAnchor + outDir * 4.5f;
                    if (IsPointInsideGroundMainRoad(probe4m, baked, 1.5f)) continue;
                    if (IsPointInsideAnyChowk(probe4m, chowks, 0.5f)) continue;

                    // Case A: Mouth exiting a Chowk plaza perimeter
                    if (IsPointInsideAnyChowk(pAnchor, chowks, 3.2f, out ResolvedChowk ch))
                    {
                        float distCenter = Vector2.Distance(pAnchor, ch.CenterXZ);
                        Vector2 radialDir = distCenter > 0.1f ? (pAnchor - ch.CenterXZ) / distCenter : outDir;
                        Vector2 exactRimXZ = ch.CenterXZ + radialDir * ch.PlazaRadius;

                        // Confirm the rim mouth is not overlapping a main race road exit
                        if (IsPointInsideGroundMainRoad(exactRimXZ + radialDir * 2.0f, baked, 1.8f)) continue;

                        candidates.Add(new SubRoadMouth
                        {
                            MouthXZ = exactRimXZ,
                            OutwardDirXZ = outDir,
                            RoadWidth = stub.Width,
                            SplineDistance = ch.NearestSplineDist,
                            MainSide = 0,
                            MainProjectedOpening = stub.Width + 2.0f,
                            IsChowkMouth = true
                        });
                        continue;
                    }

                    // Case B: Mouth exiting Main Ground Road outer curb
                    int mainIdx = FindNearestSampleIndexXZ(pAnchor, positions, out float distMain);
                    Vector3 mainPos = positions[mainIdx];
                    if (mainPos.y >= SubRoadFlyoverThresholdY) continue;

                    Vector2 mainRightXZ = new Vector2(rights[mainIdx].x, rights[mainIdx].z).normalized;
                    Vector2 mainPosXZ = new Vector2(mainPos.x, mainPos.z);
                    int sideSign = Vector2.Dot(probe4m - mainPosXZ, mainRightXZ) >= 0f ? 1 : -1;
                    float sideEdge = GetMainSideOuterExtent(baked, mainIdx, sideSign);

                    if (distMain > sideEdge + 4.5f) continue;

                    // Verify the sub-road continues meaningfully outside the main footpath
                    Vector2 probeFar = new Vector2(pts[reachIdx].x, pts[reachIdx].z);
                    FindNearestSampleIndexXZ(probeFar, positions, out float farDist);
                    if (farDist < distMain + 1.5f && farDist < sideEdge + 2.5f) continue;

                    float projDot = Mathf.Abs(Vector2.Dot(outDir, mainRightXZ));
                    float clampedSin = Mathf.Max(0.42f, projDot);
                    Vector2 edgeNormal = mainRightXZ * sideSign;
                    Vector2 exactMouthXZ = mainPosXZ + edgeNormal * sideEdge;

                    // Project anchor laterally onto exact curb edge line along outDir if nicely angled
                    if (projDot > 0.25f)
                    {
                        float tEdge = Vector2.Dot(exactMouthXZ - pAnchor, edgeNormal) / Vector2.Dot(outDir, edgeNormal);
                        exactMouthXZ = pAnchor + outDir * Mathf.Clamp(tEdge, -3.5f, 3.5f);
                    }

                    candidates.Add(new SubRoadMouth
                    {
                        MouthXZ = exactMouthXZ,
                        OutwardDirXZ = outDir,
                        RoadWidth = stub.Width,
                        SplineDistance = mainIdx * BakedSplineAsset.SampleIntervalMeters,
                        MainSide = sideSign,
                        MainProjectedOpening = stub.Width / clampedSin + 1.6f,
                        IsChowkMouth = false
                    });
                }
            }

            // Deduplicate nearby mouths (within 7.0m) keeping wider road
            List<SubRoadMouth> deduped = new List<SubRoadMouth>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                SubRoadMouth cand = candidates[i];
                bool merged = false;
                for (int j = 0; j < deduped.Count; j++)
                {
                    if ((deduped[j].MouthXZ - cand.MouthXZ).sqrMagnitude < 7.0f * 7.0f)
                    {
                        if (cand.RoadWidth > deduped[j].RoadWidth)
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

        public static int AddCrosswalksBarricadesAndWalls(
            List<SubRoadMouth> mouths,
            Transform wallsRoot,
            RoadVisualPalette roadPalette,
            Material stanchionMat,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<ResolvedChowk> chowks = null)
        {
            if (mouths == null || mouths.Count == 0) return 0;

            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            GameObject barWallsRoot = new GameObject("BarricadeWalls");
            barWallsRoot.transform.SetParent(wallsRoot, false);
            barWallsRoot.isStatic = true;

            int placed = 0;
            for (int i = 0; i < mouths.Count; i++)
            {
                SubRoadMouth m = mouths[i];
                ResolvedChowk ownerChowk = default;
                bool hasOwnerChowk = m.IsChowkMouth && IsPointInsideAnyChowk(m.MouthXZ, chowks, 2.5f, out ownerChowk);
                EmitMouthBarricadeVisualsAndCollider(
                    m,
                    barWallsRoot.transform,
                    $"BarricadeWall_{i:000}",
                    $"BarricadeCheek_{i:000}",
                    trackWallLayer,
                    roadPalette.Crosswalk,
                    roadPalette.BarricadeHazard,
                    roadPalette.ChevronSign,
                    stanchionMat,
                    buckets,
                    tempMeshes,
                    hasOwnerChowk,
                    ownerChowk,
                    emitCrosswalk: true,
                    crosswalkOffsetMeters: 1.45f,
                    barricadeOffsetMeters: 3.00f);
                placed++;
            }

            return placed;
        }

        private static void EmitMouthBarricadeVisualsAndCollider(
            SubRoadMouth m,
            Transform barWallsParent,
            string wallName,
            string cheekPrefix,
            int trackWallLayer,
            Material crosswalkMat,
            Material barricadeHazardMat,
            Material chevronSignMat,
            Material stanchionMat,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            bool hasOwnerChowk,
            ResolvedChowk ownerChowk,
            bool emitCrosswalk,
            float crosswalkOffsetMeters,
            float barricadeOffsetMeters)
        {
            Vector2 out2 = m.OutwardDirXZ;
            Vector2 side2 = new Vector2(-out2.y, out2.x);

            Vector3 facingRace = new Vector3(-out2.x, 0f, -out2.y);
            Quaternion rot = Quaternion.LookRotation(facingRace, Vector3.up);

            // 1. Crisp white Zebra Crosswalk quad at exact entrance mouth (Y = +0.016m..+0.022m, ZERO collider)
            if (emitCrosswalk && crosswalkMat != null)
            {
                Vector2 crossCenter2 = m.MouthXZ + out2 * crosswalkOffsetMeters;
                Vector3 crossCenter3 = new Vector3(crossCenter2.x, CrosswalkY, crossCenter2.y);
                Mesh crossQuad = BuildUpwardQuadMesh(crossCenter3, out2, side2, m.RoadWidth * 0.96f, 2.55f);
                AddCombinedTempMesh(buckets, tempMeshes, crosswalkMat, crossQuad);
            }

            // 2. Full-road-width Hazard Barricade aligned flush just behind the zebra crossing (96-100% of road width)
            Vector2 barCenter2 = m.MouthXZ + out2 * barricadeOffsetMeters;
            Vector3 barCenter3 = new Vector3(barCenter2.x, 0f, barCenter2.y);
            float barWidth = Mathf.Clamp(m.RoadWidth * 0.98f, 4.8f, 18.6f);

            int stanchionCount = barWidth >= 14.0f ? 5 : (barWidth >= 9.0f ? 4 : 3);
            for (int k = 0; k < stanchionCount; k++)
            {
                float frac = stanchionCount == 1 ? 0f : (k / (float)(stanchionCount - 1)) - 0.5f;
                float lx = frac * (barWidth * 0.92f);
                AddBox(buckets, tempMeshes, barCenter3, rot,
                    new Vector3(lx, 0.56f, 0f), new Vector3(0.18f, 1.12f, 0.24f), stanchionMat);
            }

            Mesh upperBeam = BuildTiledHazardBoxMesh(
                barCenter3 + rot * new Vector3(0f, 0.90f, 0f),
                rot,
                new Vector3(barWidth, 0.36f, 0.16f));
            AddCombinedTempMesh(buckets, tempMeshes, barricadeHazardMat, upperBeam);

            Mesh lowerBeam = BuildTiledHazardBoxMesh(
                barCenter3 + rot * new Vector3(0f, 0.40f, 0f),
                rot,
                new Vector3(barWidth, 0.28f, 0.14f));
            AddCombinedTempMesh(buckets, tempMeshes, barricadeHazardMat, lowerBeam);

            int boardCount = barWidth >= 14.0f ? 4 : (barWidth >= 9.0f ? 3 : 2);
            float boardW = Mathf.Clamp(barWidth / (boardCount + 1.0f), 1.45f, 2.15f);
            for (int b = 0; b < boardCount; b++)
            {
                float frac = (b / (float)(boardCount - 1)) - 0.5f;
                float lx = frac * (barWidth * 0.68f);

                AddBox(buckets, tempMeshes, barCenter3, rot,
                    new Vector3(lx, 1.10f, -0.04f), new Vector3(0.12f, 2.20f, 0.12f), stanchionMat);

                Mesh chevPanel = BuildChevronSignBoxMesh(
                    barCenter3 + rot * new Vector3(lx, 1.72f, 0.05f),
                    rot,
                    new Vector3(boardW, 0.88f, 0.10f));
                AddCombinedTempMesh(buckets, tempMeshes, chevronSignMat, chevPanel);
            }

            // 3. Primitive BoxCollider aligned flush at the barricade + side throat wings (Layer = TrackWall)
            GameObject colGo = new GameObject(wallName);
            colGo.transform.SetParent(barWallsParent, false);
            colGo.layer = trackWallLayer;
            colGo.isStatic = true;
            colGo.transform.SetPositionAndRotation(barCenter3 + Vector3.up * 1.60f, rot);

            PhysicsMaterial wallMat = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();

            BoxCollider mainBox = colGo.AddComponent<BoxCollider>();
            mainBox.isTrigger = false;
            mainBox.size = new Vector3(m.RoadWidth + 2.4f, 3.5f, 1.1f);
            mainBox.sharedMaterial = wallMat;

            for (int side = -1; side <= 1; side += 2)
            {
                GameObject cheekGo = new GameObject($"{cheekPrefix}_{(side < 0 ? "L" : "R")}");
                cheekGo.transform.SetParent(barWallsParent, false);
                cheekGo.layer = trackWallLayer;
                cheekGo.isStatic = true;

                if (hasOwnerChowk)
                {
                    Vector2 barEnd = barCenter2 + side2 * (side * (m.RoadWidth * 0.48f + 1.05f));
                    Vector2 radDir = (barEnd - ownerChowk.CenterXZ).normalized;
                    Vector2 rimAnchor = ownerChowk.CenterXZ + radDir * (ownerChowk.PlazaRadius + 0.35f);
                    Vector2 outerEnd = barEnd + out2 * 0.25f;
                    Vector2 span = outerEnd - rimAnchor;
                    float spanLen = span.magnitude;
                    if (spanLen > 0.2f)
                    {
                        Vector2 mid2 = (rimAnchor + outerEnd) * 0.5f;
                        Quaternion wingRot = Quaternion.LookRotation(new Vector3(span.x / spanLen, 0f, span.y / spanLen), Vector3.up);
                        cheekGo.transform.SetPositionAndRotation(new Vector3(mid2.x, 1.60f, mid2.y), wingRot);
                        BoxCollider wingBox = cheekGo.AddComponent<BoxCollider>();
                        wingBox.isTrigger = false;
                        wingBox.size = new Vector3(1.2f, 3.5f, spanLen + 1.20f);
                        wingBox.sharedMaterial = wallMat;
                        continue;
                    }
                }

                // Keep throat cheek wings flush behind the main road edge so they never snag lane edges
                float cheekLen = Mathf.Max(1.0f, barricadeOffsetMeters);
                Vector2 cheekPos2 = m.MouthXZ + out2 * (barricadeOffsetMeters * 0.5f + 0.35f) + side2 * (side * (m.RoadWidth * 0.48f + 0.65f));
                cheekGo.transform.SetPositionAndRotation(new Vector3(cheekPos2.x, 1.60f, cheekPos2.y), rot);

                BoxCollider cheekBox = cheekGo.AddComponent<BoxCollider>();
                cheekBox.isTrigger = false;
                cheekBox.size = new Vector3(1.0f, 3.5f, cheekLen);
                cheekBox.sharedMaterial = wallMat;
            }
        }

        // =========================================================================
        // 5. GEOMETRY & PROXIMITY HELPERS
        // =========================================================================

        public static bool IsPointInsideGroundMainRoad(Vector2 ptXZ, BakedSplineAsset baked, float extraMargin)
        {
            Vector3[] samples = baked.Positions;
            if (samples == null) return false;

            for (int s = 0; s < samples.Length; s += 2)
            {
                if (samples[s].y >= SubRoadFlyoverThresholdY) continue;
                float dx = ptXZ.x - samples[s].x;
                float dz = ptXZ.y - samples[s].z;
                float sideDot = (baked.RightVectors != null && s < baked.RightVectors.Length)
                    ? (dx * baked.RightVectors[s].x + dz * baked.RightVectors[s].z)
                    : 0f;
                float sideExtent = GetMainSideOuterExtent(baked, s, sideDot >= 0f ? 1 : -1) + extraMargin;
                if (dx * dx + dz * dz <= sideExtent * sideExtent)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool IsPointInsideGroundMainRoadExact(Vector2 ptXZ, BakedSplineAsset baked, float lateralMargin)
        {
            Vector3[] samples = baked != null ? baked.Positions : null;
            if (samples == null || samples.Length < 2) return false;

            int n = samples.Length;
            for (int s = 0; s < n; s++)
            {
                if (samples[s].y >= SubRoadFlyoverThresholdY) continue;

                int next = (s + 1) % n;
                Vector2 a = new Vector2(samples[s].x, samples[s].z);
                Vector2 b = new Vector2(samples[next].x, samples[next].z);
                Vector2 ab = b - a;
                float lenSq = ab.sqrMagnitude;
                if (lenSq < 1e-6f) continue;

                float t = Vector2.Dot(ptXZ - a, ab) / lenSq;
                if (t < -0.25f || t > 1.25f) continue;

                Vector2 proj = a + ab * Mathf.Clamp01(t);
                Vector2 delta = ptXZ - proj;
                float sideDot = (baked.RightVectors != null && s < baked.RightVectors.Length)
                    ? (delta.x * baked.RightVectors[s].x + delta.y * baked.RightVectors[s].z)
                    : 0f;
                float sideExtent = GetMainSideOuterExtent(baked, s, sideDot >= 0f ? 1 : -1) + lateralMargin;
                if (delta.sqrMagnitude <= sideExtent * sideExtent)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPointInsideChowkBarricadedMouth(
            Vector2 radialDir,
            Vector2 chCenterXZ,
            float chPlazaRadius,
            List<SubRoadMouth> mouths)
        {
            if (mouths == null) return false;
            float maxRimDistSq = (chPlazaRadius + 3.2f) * (chPlazaRadius + 3.2f);
            for (int i = 0; i < mouths.Count; i++)
            {
                SubRoadMouth m = mouths[i];
                if (!m.IsChowkMouth) continue;
                if ((m.MouthXZ - chCenterXZ).sqrMagnitude > maxRimDistSq) continue;

                Vector2 side2 = new Vector2(-m.OutwardDirXZ.y, m.OutwardDirXZ.x);
                Vector2 barCenter2 = m.MouthXZ + m.OutwardDirXZ * 3.00f;
                Vector2 barEndL = barCenter2 - side2 * (m.RoadWidth * 0.48f + 0.45f);
                Vector2 barEndR = barCenter2 + side2 * (m.RoadWidth * 0.48f + 0.45f);

                Vector2 vL = (barEndL - chCenterXZ).normalized;
                Vector2 vR = (barEndR - chCenterXZ).normalized;
                Vector2 vMid = vL + vR;
                if (vMid.sqrMagnitude < 1e-4f) continue;
                vMid.Normalize();

                float edgeCos = Mathf.Clamp(Mathf.Min(Vector2.Dot(vL, vMid), Vector2.Dot(vR, vMid)), -1f, 1f);
                float halfAng = Mathf.Acos(edgeCos);
                float insetCos = Mathf.Cos(Mathf.Max(0f, halfAng - 0.03f));
                if (Vector2.Dot(radialDir, vMid) > insetCos)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPointInsideAnyGroundSubRoad(Vector2 ptXZ, List<SubRoadStubData> stubs, float extraMargin)
        {
            if (stubs == null) return false;
            for (int s = 0; s < stubs.Count; s++)
            {
                SubRoadStubData stub = stubs[s];
                if (stub.Width < 4.5f || stub.Points3D == null) continue;
                float rSq = (stub.Width * 0.5f + extraMargin) * (stub.Width * 0.5f + extraMargin);
                List<Vector3> pts = stub.Points3D;
                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Vector2 a = new Vector2(pts[k].x, pts[k].z);
                    Vector2 b = new Vector2(pts[k + 1].x, pts[k + 1].z);
                    if (DistPointSegSq(ptXZ, a, b) <= rSq) return true;
                }
            }
            return false;
        }

        private static bool IsPointInsideOtherSubRoad(
            Vector2 ptXZ,
            int skipStubIdx,
            List<SubRoadStubData> stubs,
            float extraMargin)
        {
            for (int s = 0; s < stubs.Count; s++)
            {
                if (s == skipStubIdx) continue;
                SubRoadStubData stub = stubs[s];
                if (stub.Points3D == null) continue;
                float rSq = (stub.Width * 0.5f + extraMargin) * (stub.Width * 0.5f + extraMargin);
                List<Vector3> pts = stub.Points3D;
                for (int k = 0; k < pts.Count - 1; k++)
                {
                    Vector2 a = new Vector2(pts[k].x, pts[k].z);
                    Vector2 b = new Vector2(pts[k + 1].x, pts[k + 1].z);
                    if (DistPointSegSq(ptXZ, a, b) <= rSq) return true;
                }
            }
            return false;
        }

        private static float GetMainSideOuterExtent(BakedSplineAsset baked, int sampleIdx, int sideSign)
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

        private static int FindNearestSampleIndexXZ(Vector2 ptXZ, Vector3[] positions)
        {
            return FindNearestSampleIndexXZ(ptXZ, positions, out _);
        }

        private static int FindNearestSampleIndexXZ(Vector2 ptXZ, Vector3[] positions, out float outDist)
        {
            int count = positions.Length;
            int bestIdx = 0;
            float bestSq = float.MaxValue;

            for (int i = 0; i < count; i += 4)
            {
                float dx = positions[i].x - ptXZ.x;
                float dz = positions[i].z - ptXZ.y;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }

            int start = Mathf.Max(0, bestIdx - 4);
            int end = Mathf.Min(count - 1, bestIdx + 4);
            for (int i = start; i <= end; i++)
            {
                float dx = positions[i].x - ptXZ.x;
                float dz = positions[i].z - ptXZ.y;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }

            outDist = Mathf.Sqrt(bestSq);
            return bestIdx;
        }

        private static float DistPointSegSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 0.0001f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            return (p - (a + ab * t)).sqrMagnitude;
        }

        private static Mesh CombineMeshList(List<CombineInstance> parts)
        {
            if (parts == null || parts.Count == 0) return null;
            Mesh m = new Mesh();
            m.indexFormat = IndexFormat.UInt32;
            m.CombineMeshes(parts.ToArray(), mergeSubMeshes: true, useMatrices: false);
            return m;
        }

        private static Mesh BuildUpwardQuadMesh(Vector3 center, Vector2 fwd2, Vector2 right2, float width, float depth)
        {
            float hw = width * 0.5f;
            float hd = depth * 0.5f;

            Vector3 r = new Vector3(right2.x, 0f, right2.y);
            Vector3 f = new Vector3(fwd2.x, 0f, fwd2.y);

            Vector3[] verts =
            {
                center - r * hw - f * hd,
                center - r * hw + f * hd,
                center + r * hw + f * hd,
                center + r * hw - f * hd
            };
            Vector3[] norms = { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            Vector2[] uvs = { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            int[] tris = { 0, 1, 2, 0, 2, 3 };

            Mesh m = new Mesh();
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris;
            return m;
        }

        private static Mesh BuildTiledHazardBoxMesh(Vector3 worldCenter, Quaternion worldRot, Vector3 size)
        {
            float uTiles = Mathf.Max(1f, size.x / 1.8f);
            return BuildCustomUvBoxMesh(worldCenter, worldRot, size, uTiles, 1.0f);
        }

        private static Mesh BuildChevronSignBoxMesh(Vector3 worldCenter, Quaternion worldRot, Vector3 size)
        {
            return BuildCustomUvBoxMesh(worldCenter, worldRot, size, 1.0f, 1.0f);
        }

        private static Mesh BuildCustomUvBoxMesh(Vector3 worldCenter, Quaternion worldRot, Vector3 size, float uMax, float vMax)
        {
            Vector3 h = size * 0.5f;
            Vector3[] localCorners =
            {
                new Vector3(-h.x, -h.y, +h.z), new Vector3(+h.x, -h.y, +h.z), new Vector3(+h.x, +h.y, +h.z), new Vector3(-h.x, +h.y, +h.z), // Front (+Z, faces racers)
                new Vector3(+h.x, -h.y, -h.z), new Vector3(-h.x, -h.y, -h.z), new Vector3(-h.x, +h.y, -h.z), new Vector3(+h.x, +h.y, -h.z), // Back (-Z)
                new Vector3(-h.x, +h.y, +h.z), new Vector3(+h.x, +h.y, +h.z), new Vector3(+h.x, +h.y, -h.z), new Vector3(-h.x, +h.y, -h.z), // Top
                new Vector3(-h.x, -h.y, -h.z), new Vector3(+h.x, -h.y, -h.z), new Vector3(+h.x, -h.y, +h.z), new Vector3(-h.x, -h.y, +h.z), // Bottom
                new Vector3(+h.x, -h.y, +h.z), new Vector3(+h.x, -h.y, -h.z), new Vector3(+h.x, +h.y, -h.z), new Vector3(+h.x, +h.y, +h.z), // Right
                new Vector3(-h.x, -h.y, -h.z), new Vector3(-h.x, -h.y, +h.z), new Vector3(-h.x, +h.y, +h.z), new Vector3(-h.x, +h.y, -h.z)  // Left
            };
            Vector3[] localNorms =
            {
                Vector3.forward, Vector3.back, Vector3.up, Vector3.down, Vector3.right, Vector3.left
            };

            Vector3[] verts = new Vector3[24];
            Vector3[] norms = new Vector3[24];
            Vector2[] uvs = new Vector2[24];
            int[] tris = new int[36];

            for (int face = 0; face < 6; face++)
            {
                Vector3 wn = worldRot * localNorms[face];
                int vb = face * 4;
                for (int v = 0; v < 4; v++)
                {
                    verts[vb + v] = worldCenter + worldRot * localCorners[vb + v];
                    norms[vb + v] = wn;
                }

                uvs[vb + 0] = new Vector2(0f, 0f);
                uvs[vb + 1] = new Vector2(uMax, 0f);
                uvs[vb + 2] = new Vector2(uMax, vMax);
                uvs[vb + 3] = new Vector2(0f, vMax);

                int tb = face * 6;
                tris[tb + 0] = vb + 0; tris[tb + 1] = vb + 2; tris[tb + 2] = vb + 1;
                tris[tb + 3] = vb + 0; tris[tb + 4] = vb + 3; tris[tb + 5] = vb + 2;
            }

            Mesh m = new Mesh();
            m.vertices = verts;
            m.normals = norms;
            m.uv = uvs;
            m.triangles = tris;
            return m;
        }

        private static void AddBox(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector3 origin,
            Quaternion rot,
            Vector3 localCenter,
            Vector3 size,
            Material mat)
        {
            Mesh m = BuildCustomUvBoxMesh(origin + rot * localCenter, rot, size, 1f, 1f);
            AddCombinedTempMesh(buckets, tempMeshes, mat, m);
        }

        private static void AddCombinedTempMesh(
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

        private static void EmitDividerQuad(
            List<Vector3> verts,
            List<Vector2> uvs,
            List<int> tris,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3,
            float u0,
            float u1,
            float v0,
            float v1)
        {
            int b = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2); verts.Add(p3);
            uvs.Add(new Vector2(u0, v0));
            uvs.Add(new Vector2(u0, v1));
            uvs.Add(new Vector2(u1, v1));
            uvs.Add(new Vector2(u1, v0));
            AddQuad(tris, b + 0, b + 1, b + 2, b + 3);
        }

        private static void AddQuad(List<int> tris, int a, int b, int c, int d)
        {
            tris.Add(a); tris.Add(b); tris.Add(c);
            tris.Add(a); tris.Add(c); tris.Add(d);
        }

        // =========================================================================
        // 6. STEP 1 / STEP 3 CHOWK COLLIDER AUDIT UTILITY
        // =========================================================================

        [MenuItem("Tools/Kalyan Rush/Audit Chowk Colliders")]
        public static void AuditChowkCollidersMenuItem()
        {
            string report = RunChowkColliderAudit(verboseMisses: true);
            Debug.Log("[AuditChowkColliders]\n" + report);
        }

        public static string RunChowkColliderAudit(bool verboseMisses = false)
        {
            TrackCorridorConfigSO cfg = AssetDatabase.LoadAssetAtPath<TrackCorridorConfigSO>(KalyanMapRebuilder.CorridorConfigPath);
            BakedSplineAsset baked = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(KalyanMapRebuilder.BakedSplinePath);
            if (cfg == null || baked == null || baked.SampleCount == 0)
            {
                return "AUDIT FAILED: CorridorConfig or BakedSpline missing.";
            }

            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            int roadMask = trackRoadLayer >= 0 ? (1 << trackRoadLayer) : 0;
            int wallMask = trackWallLayer >= 0 ? (1 << trackWallLayer) : 0;

            System.Text.StringBuilder sb = new System.Text.StringBuilder(1024);

            // 1. Inspect KalyanChowkPlazas GameObject & Mesh
            GameObject plazasGo = GameObject.Find("KalyanChowkPlazas");
            if (plazasGo == null)
            {
                sb.AppendLine("PLAZA ERROR: KalyanChowkPlazas GameObject not found.");
            }
            else
            {
                MeshFilter mf = plazasGo.GetComponent<MeshFilter>();
                MeshCollider mc = plazasGo.GetComponent<MeshCollider>();
                Mesh shared = mf != null ? mf.sharedMesh : null;
                Mesh colMesh = mc != null ? mc.sharedMesh : null;

                int totalTris = 0;
                int invertedFaceTris = 0;
                int invertedVertNorms = 0;
                if (shared != null)
                {
                    Vector3[] verts = shared.vertices;
                    Vector3[] norms = shared.normals;
                    int[] tris = shared.triangles;
                    totalTris = tris.Length / 3;
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        Vector3 v0 = verts[tris[t]];
                        Vector3 v1 = verts[tris[t + 1]];
                        Vector3 v2 = verts[tris[t + 2]];
                        Vector3 faceN = Vector3.Cross(v1 - v0, v2 - v0);
                        if (faceN.sqrMagnitude > 1e-10f && Vector3.Dot(faceN.normalized, Vector3.up) <= 0f)
                        {
                            invertedFaceTris++;
                        }
                    }

                    if (norms != null)
                    {
                        for (int n = 0; n < norms.Length; n++)
                        {
                            if (Vector3.Dot(norms[n], Vector3.up) <= 0f)
                            {
                                invertedVertNorms++;
                            }
                        }
                    }
                }

                sb.AppendLine(
                    $"KalyanChowkPlazas: active={plazasGo.activeInHierarchy}, Layer={LayerMask.LayerToName(plazasGo.layer)}, " +
                    $"MFMesh={(shared != null ? shared.name : "NULL")}, MCMesh={(colMesh != null ? colMesh.name : "NULL")}, " +
                    $"SameMesh={(shared != null && shared == colMesh)}, Tris={totalTris}, " +
                    $"InvertedFaceTris={invertedFaceTris}, InvertedVertNorms={invertedVertNorms}");
            }

            // 2. Check ChowkFloorPad_* BoxColliders & ChowkIslandCol_* Colliders
            List<ResolvedChowk> chowks = ResolveChowks(cfg, baked);
            int floorPadsFound = 0;
            for (int c = 0; c < chowks.Count; c++)
            {
                string padName = "ChowkFloorPad_" + SanitizeName(chowks[c].Name);
                GameObject pad = GameObject.Find(padName);
                if (pad != null && pad.layer == trackRoadLayer && pad.GetComponent<BoxCollider>() != null)
                {
                    floorPadsFound++;
                }
            }
            sb.AppendLine($"ChowkFloorPads (TrackRoad BoxCollider): {floorPadsFound}/{chowks.Count}");

            // 3. Dense 1.5m downward Physics.Raycast grid across EVERY Chowk (radius = PlazaRadius + 2.0m) + 4. Perimeter gap check
            int grandTotalRays = 0;
            int grandMissedRays = 0;
            int grandMissedInsidePlaza = 0;
            int grandPerimeterGaps = 0;

            for (int c = 0; c < chowks.Count; c++)
            {
                ResolvedChowk ch = chowks[c];
                float scanR = ch.PlazaRadius + 2.0f;
                int rays = 0;
                int misses = 0;
                int missesInsidePlaza = 0;
                List<string> sampleMissCoords = new List<string>(12);

                for (float dx = -scanR; dx <= scanR + 0.01f; dx += 1.5f)
                {
                    for (float dz = -scanR; dz <= scanR + 0.01f; dz += 1.5f)
                    {
                        float r = Mathf.Sqrt(dx * dx + dz * dz);
                        if (r > scanR) continue;

                        rays++;
                        Vector3 origin = new Vector3(ch.CenterXZ.x + dx, ch.Center.y + 5.0f, ch.CenterXZ.y + dz);
                        if (!Physics.Raycast(origin, Vector3.down, out _, 10.0f, roadMask))
                        {
                            misses++;
                            if (r <= ch.PlazaRadius) missesInsidePlaza++;
                            if (sampleMissCoords.Count < 8 || verboseMisses && sampleMissCoords.Count < 16)
                            {
                                sampleMissCoords.Add($"({origin.x:F1},{origin.z:F1} r={r:F1}m)");
                            }
                        }
                    }
                }

                // Island check + floor ray directly under island center
                string islandColName = $"ChowkIslandCol_{c:00}_{SanitizeName(ch.Name)}";
                GameObject islandColGo = GameObject.Find(islandColName);
                Collider islandCol = islandColGo != null ? islandColGo.GetComponent<Collider>() : null;
                float islandColHeight = islandCol is CapsuleCollider cap ? cap.height : (islandCol is BoxCollider bx ? bx.size.y : 0f);
                bool islandWallValid = islandColGo != null && islandCol != null && islandColGo.layer == trackWallLayer && islandColHeight >= 3.0f;
                bool floorUnderIsland = Physics.Raycast(new Vector3(ch.CenterXZ.x, ch.Center.y + 5.0f, ch.CenterXZ.y), Vector3.down, 10.0f, roadMask);

                // Radial TrackWall escape check around perimeter (180 rays at Y = 1.2m from inside plaza outward past barricade/wall line)
                const int radialProbes = 180;
                float checkStartR = Mathf.Min(ch.IslandRadius + 1.5f, ch.PlazaRadius - 1.5f);
                float maxEscapeDist = (ch.PlazaRadius + 7.5f) - checkStartR;
                int escapeRunCount = 0;
                int gapCount = 0;
                float maxGapMeters = 0f;
                float stepArcMeters = (2f * Mathf.PI * ch.PlazaRadius) / radialProbes;
                List<string> gapLocations = new List<string>(8);

                for (int a = 0; a <= radialProbes; a++)
                {
                    float ang = ((a % radialProbes) / (float)radialProbes) * Mathf.PI * 2f;
                    Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    Vector3 start = new Vector3(ch.CenterXZ.x + dir.x * checkStartR, ch.Center.y + 1.2f, ch.CenterXZ.y + dir.y * checkStartR);
                    Vector2 probeOuter = ch.CenterXZ + dir * (ch.PlazaRadius + 4.5f);

                    bool isMainRoadExit = IsPointInsideGroundMainRoad(probeOuter, baked, 0.25f);
                    bool hitWall = Physics.SphereCast(start, 0.25f, new Vector3(dir.x, 0f, dir.y), out _, maxEscapeDist, wallMask);

                    bool escapedNonRoad = !isMainRoadExit && !hitWall && a < radialProbes;
                    if (escapedNonRoad)
                    {
                        escapeRunCount++;
                    }
                    else if (escapeRunCount > 0)
                    {
                        float gapMeters = escapeRunCount * stepArcMeters;
                        if (gapMeters > 0.5f)
                        {
                            gapCount++;
                            if (gapMeters > maxGapMeters) maxGapMeters = gapMeters;
                            float midAng = ((a - escapeRunCount * 0.5f) / radialProbes) * Mathf.PI * 2f;
                            Vector2 gp = ch.CenterXZ + new Vector2(Mathf.Cos(midAng), Mathf.Sin(midAng)) * ch.PlazaRadius;
                            if (gapLocations.Count < 4) gapLocations.Add($"({gp.x:F1},{gp.y:F1} w={gapMeters:F2}m)");
                        }
                        escapeRunCount = 0;
                    }
                }

                grandTotalRays += rays;
                grandMissedRays += misses;
                grandMissedInsidePlaza += missesInsidePlaza;
                grandPerimeterGaps += gapCount;

                sb.AppendLine(
                    $"  Chowk[{c}] '{ch.Name}': Rays={rays}, MissedTotal={misses} (InsidePlaza={missesInsidePlaza}), " +
                    $"IslandWallValid={islandWallValid} (H={islandColHeight:F1}m), FloorUnderIsland={floorUnderIsland}, " +
                    $"PerimeterGaps>0.5m={gapCount} (Max={maxGapMeters:F2}m)");
                if (sampleMissCoords.Count > 0)
                {
                    sb.AppendLine($"    MissSamples: {string.Join(", ", sampleMissCoords)}");
                }
                if (gapLocations.Count > 0)
                {
                    sb.AppendLine($"    GapSamples: {string.Join(", ", gapLocations)}");
                }
            }

            sb.AppendLine($"TOTAL: Rays={grandTotalRays}, MissedTotal={grandMissedRays}, MissedInsidePlaza={grandMissedInsidePlaza}, PerimeterGaps>0.5m={grandPerimeterGaps}");
            return sb.ToString();
        }

        private static string SanitizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Chowk";
            return name.Replace(" ", "_").Replace("(", "").Replace(")", "");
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
