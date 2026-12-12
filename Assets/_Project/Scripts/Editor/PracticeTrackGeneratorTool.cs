using System;
using System.Collections.Generic;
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
    /// Generates Assets/_Project/Scenes/03_TestPractice.unity — a dedicated multi-curve
    /// race-course practice & tutorial circuit with Start straight, Turn 1 sweeper, S-bend chicane,
    /// wide drift hairpin, gentle overpass crest, and WebGL-batched Static surrounding buildings.
    /// </summary>
    public static class PracticeTrackGeneratorTool
    {
        public const string TemplateScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        public const string PracticeScenePath = "Assets/_Project/Scenes/03_TestPractice.unity";
        public const string PracticeBakedSplinePath = "Assets/_Project/Configs/TestPractice_BakedSpline.asset";
        public const string PracticeCombinedModelsFolder = "Assets/_Project/Art/Models/TestPracticeCombined";

        private const string TrackRootName = "KalyanLoopTrack";
        private const string SplineObjectName = "KalyanTrackSpline";
        private const string CombinedRootName = "TestPractice_Combined";
        private const string GantryRootName = "PracticeStartGantry";

        private struct PracticeNode
        {
            public Vector3 Position;
            public float Width;
            public byte SectorId;
        }

        private static readonly PracticeNode[] CircuitNodes =
        {
            new PracticeNode { Position = new Vector3(  0f, 0.0f,    0f), Width = 14.0f, SectorId = 0 }, // Start Grid (+Z)
            new PracticeNode { Position = new Vector3(  0f, 0.0f,  155f), Width = 14.0f, SectorId = 0 }, // End Start Straight
            new PracticeNode { Position = new Vector3( 85f, 0.0f,  275f), Width = 14.0f, SectorId = 0 }, // Turn 1 Fast Right Sweeper
            new PracticeNode { Position = new Vector3(235f, 0.0f,  285f), Width = 13.5f, SectorId = 0 }, // North High-Speed Sweep
            new PracticeNode { Position = new Vector3(325f, 0.0f,  200f), Width = 12.0f, SectorId = 1 }, // Chicane Entry
            new PracticeNode { Position = new Vector3(255f, 0.0f,  115f), Width = 10.5f, SectorId = 1 }, // S-Bend Left Apex
            new PracticeNode { Position = new Vector3(335f, 0.0f,   25f), Width = 10.5f, SectorId = 1 }, // S-Bend Right Apex
            new PracticeNode { Position = new Vector3(285f, 0.0f, -100f), Width = 13.5f, SectorId = 2 }, // Drift Hairpin Entry
            new PracticeNode { Position = new Vector3(145f, 0.0f, -145f), Width = 13.5f, SectorId = 2 }, // Drift Hairpin Exit
            new PracticeNode { Position = new Vector3( 25f, 3.8f, -140f), Width = 14.0f, SectorId = 2 }, // Practice Overpass Crest
            new PracticeNode { Position = new Vector3(-90f, 0.0f, -105f), Width = 14.0f, SectorId = 3 }, // Descent into Final Sweeper
            new PracticeNode { Position = new Vector3(-30f, 0.0f,  -70f), Width = 14.0f, SectorId = 3 }  // Final Entry onto Grid
        };

        [MenuItem("Tools/Kalyan Rush/Create Practice Test Scene")]
        public static void CreateOrRebuildPracticeTestSceneMenu()
        {
            string report = ExecuteBuildPracticeTestScene();
            Debug.Log("[PracticeTrackGeneratorTool] " + report);
        }

        public static string ExecuteBuildPracticeTestScene()
        {
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(PracticeScenePath))
            {
                if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(TemplateScenePath))
                {
                    return "Failed: Template scene missing at " + TemplateScenePath;
                }

                if (!AssetDatabase.CopyAsset(TemplateScenePath, PracticeScenePath))
                {
                    return "Failed: Could not copy template scene to " + PracticeScenePath;
                }

                AssetDatabase.SaveAssets();
            }

            Scene scene = EditorSceneManager.OpenScene(PracticeScenePath, OpenSceneMode.Single);
            if (!scene.IsValid())
            {
                return "Failed: Could not open " + PracticeScenePath;
            }

            ClearExistingTrackAndEnvironment(scene);

            GameObject trackRoot = new GameObject(TrackRootName);
            GameObject splineObj = new GameObject(SplineObjectName);
            splineObj.transform.SetParent(trackRoot.transform, false);

            SplineContainer splineContainer = splineObj.AddComponent<SplineContainer>();
            Spline spline = splineContainer.Spline;
            spline.Clear();

            for (int i = 0; i < CircuitNodes.Length; i++)
            {
                Vector3 p = CircuitNodes[i].Position;
                spline.Add(new BezierKnot(new float3(p.x, p.y, p.z)), TangentMode.AutoSmooth);
            }
            spline.Closed = true;
            spline.SetTangentMode(TangentMode.AutoSmooth);

            BakedSplineAsset baked = KalyanLoopTrackGeneratorWindow.LoadOrCreateBakedSplineAsset(PracticeBakedSplinePath);
            BakePracticeSpline(spline, baked, out float maxSlopeDeg);

            KalyanLoopTrackGeneratorWindow.BlockoutMaterials blockMats = KalyanLoopTrackGeneratorWindow.EnsureBlockoutMaterials();
            KalyanVisualStyleSO style = KalyanVisualDetailsTool.LoadOrCreateVisualStyleAsset();

            KalyanLoopTrackGeneratorWindow.BuildRoadMeshes(trackRoot.transform, baked, blockMats, 1.5f, "TestPractice");
            BuildOverpassPiers(trackRoot.transform, baked, blockMats.FlyoverConcrete);
            KalyanLoopTrackGeneratorWindow.BuildTrackWalls(trackRoot.transform, baked);
            KalyanLoopTrackGeneratorWindow.BuildCheckpoints(trackRoot.transform, baked, 16);

            BuildSurroundingEnvironment(baked, blockMats, style, out int buildingCount, out int chunkCount);
            BuildPracticeStartGantry(baked, style);

            KalyanLoopTrackGeneratorWindow.PositionPlayerScootyAndCamera(baked, spawnHeightOffset: 0.6f);

            AddPracticeSceneToBuildSettings();

            EditorUtility.SetDirty(baked);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return $"Built Practice Test Scene ({PracticeScenePath}) | Length={baked.TotalLength:F1}m | " +
                   $"MaxSlope={maxSlopeDeg:F1}deg | Buildings={buildingCount} (CombinedChunks={chunkCount})";
        }

        private static void BakePracticeSpline(Spline spline, BakedSplineAsset targetAsset, out float maxSlopeDeg)
        {
            float totalLength = spline.GetLength();
            int sampleCount = Mathf.Max(2, Mathf.FloorToInt(totalLength / BakedSplineAsset.SampleIntervalMeters));

            Vector3[] positions = new Vector3[sampleCount];
            Vector3[] tangents = new Vector3[sampleCount];
            Vector3[] rights = new Vector3[sampleCount];
            float[] widths = new float[sampleCount];
            byte[] sectorIds = new byte[sampleCount];
            int nodeCount = CircuitNodes.Length;

            maxSlopeDeg = 0f;

            for (int i = 0; i < sampleCount; i++)
            {
                float dist = i * BakedSplineAsset.SampleIntervalMeters;
                float normT = spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Normalized);
                spline.Evaluate(normT, out float3 p3, out float3 t3, out float3 _);

                float knotParam = spline.ConvertIndexUnit(dist, PathIndexUnit.Distance, PathIndexUnit.Knot);
                float wrapped = Mathf.Repeat(knotParam, nodeCount);
                int k0 = Mathf.FloorToInt(wrapped) % nodeCount;
                int k1 = (k0 + 1) % nodeCount;
                float localT = wrapped - Mathf.Floor(wrapped);

                Vector3 pos = new Vector3(p3.x, p3.y, p3.z);
                if (CircuitNodes[k0].Position.y <= 0.01f && CircuitNodes[k1].Position.y <= 0.01f && pos.y < 0f)
                {
                    pos.y = 0f;
                }

                Vector3 tan = new Vector3(t3.x, t3.y, t3.z);
                tan = tan.sqrMagnitude > 0.0001f ? tan.normalized : Vector3.forward;

                Vector3 right = Vector3.Cross(Vector3.up, tan);
                right = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;

                positions[i] = pos;
                tangents[i] = tan;
                rights[i] = right;
                widths[i] = Mathf.Lerp(CircuitNodes[k0].Width, CircuitNodes[k1].Width, Mathf.SmoothStep(0f, 1f, localT));
                sectorIds[i] = localT < 0.5f ? CircuitNodes[k0].SectorId : CircuitNodes[k1].SectorId;

                float slope = Mathf.Asin(Mathf.Clamp(Mathf.Abs(tan.y), 0f, 1f)) * Mathf.Rad2Deg;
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

        private static void BuildOverpassPiers(Transform trackRoot, BakedSplineAsset baked, Material pierMat)
        {
            List<CombineInstance> parts = new List<CombineInstance>(32);
            List<Mesh> temp = new List<Mesh>(32);

            for (float d = 0f; d < baked.TotalLength; d += 22f)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out _, out float width);
                if (pos.y <= 1.0f) continue;

                Vector3 flatFwd = new Vector3(tan.x, 0f, tan.z);
                Quaternion rot = flatFwd.sqrMagnitude > 0.001f ? Quaternion.LookRotation(flatFwd.normalized, Vector3.up) : Quaternion.identity;
                float deckBottom = Mathf.Max(0.3f, pos.y - 0.65f);

                Mesh cap = KalyanCorridorBuildingsAndLandmarks.BuildTransformedBoxMesh(
                    new Vector3(pos.x, Mathf.Max(0.25f, pos.y - 0.9f), pos.z), rot, new Vector3(width * 0.65f, 0.85f, 2.0f));
                Mesh col = KalyanCorridorBuildingsAndLandmarks.BuildTransformedBoxMesh(
                    new Vector3(pos.x, deckBottom * 0.5f, pos.z), rot, new Vector3(2.2f, deckBottom, 1.9f));

                parts.Add(new CombineInstance { mesh = cap, transform = Matrix4x4.identity });
                parts.Add(new CombineInstance { mesh = col, transform = Matrix4x4.identity });
                temp.Add(cap);
                temp.Add(col);
            }

            if (parts.Count == 0) return;

            KalyanLoopTrackGeneratorWindow.EnsureFolderExists(KalyanLoopTrackGeneratorWindow.ModelsFolder);
            Mesh combined = new Mesh { name = "TestPractice_OverpassPiersMesh" };
            combined.CombineMeshes(parts.ToArray(), mergeSubMeshes: true, useMatrices: false);
            combined.RecalculateBounds();
            combined = KalyanLoopTrackGeneratorWindow.SaveOrReplaceAsset(combined, KalyanLoopTrackGeneratorWindow.ModelsFolder + "/TestPractice_OverpassPiersMesh.asset");

            for (int i = 0; i < temp.Count; i++) UnityEngine.Object.DestroyImmediate(temp[i]);

            GameObject piersObj = new GameObject("FlyoverPiers");
            piersObj.transform.SetParent(trackRoot, false);
            piersObj.isStatic = true;
            piersObj.AddComponent<MeshFilter>().sharedMesh = combined;
            MeshRenderer mr = piersObj.AddComponent<MeshRenderer>();
            if (pierMat != null) mr.sharedMaterial = pierMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void BuildSurroundingEnvironment(
            BakedSplineAsset baked,
            KalyanLoopTrackGeneratorWindow.BlockoutMaterials blockMats,
            KalyanVisualStyleSO style,
            out int buildingCount,
            out int chunkCount)
        {
            GameObject combinedRoot = new GameObject(CombinedRootName);
            combinedRoot.isStatic = true;

            // Ground plane spanning the full practice circuit bounds
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Quad);
            ground.name = "GroundPlane";
            ground.transform.SetParent(combinedRoot.transform, false);
            ground.transform.SetPositionAndRotation(new Vector3(110f, -0.05f, 70f), Quaternion.Euler(90f, 0f, 0f));
            ground.transform.localScale = new Vector3(900f, 900f, 1f);
            Collider gCol = ground.GetComponent<Collider>();
            if (gCol != null) UnityEngine.Object.DestroyImmediate(gCol);
            MeshRenderer gMr = ground.GetComponent<MeshRenderer>();
            if (gMr != null)
            {
                gMr.sharedMaterial = style.MatFortBasaltStone != null ? style.MatFortBasaltStone : blockMats.RoadAsphalt;
                gMr.shadowCastingMode = ShadowCastingMode.Off;
            }
            ground.isStatic = true;

            Dictionary<Material, List<CombineInstance>> buckets = new Dictionary<Material, List<CombineInstance>>(10);
            List<Mesh> tempMeshes = new List<Mesh>(1024);
            List<Vector4> placedBounds = new List<Vector4>(256);
            System.Random rng = new System.Random(2026077);

            buildingCount = 0;
            float totalLen = baked.TotalLength;

            // Center dashed divider + corner apex markers + streetlights + surrounding buildings
            for (float d = 18f; d < totalLen - 16f; d += 18f)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out Vector3 right, out float width);
                if (pos.y > 1.0f) continue;

                Vector3 flatTan = new Vector3(tan.x, 0f, tan.z);
                if (flatTan.sqrMagnitude < 0.001f) continue;
                flatTan.Normalize();

                for (int side = -1; side <= 1; side += 2)
                {
                    float frontageW = 12f + (float)rng.NextDouble() * 4f;
                    float depthZ = 9f + (float)rng.NextDouble() * 3.5f;
                    float offset = width * 0.5f + 4.5f + depthZ * 0.5f;

                    Vector3 plotCenter = new Vector3(pos.x + right.x * (side * offset), 0f, pos.z + right.z * (side * offset));
                    Vector3 toRoad = new Vector3(-right.x * side, 0f, -right.z * side).normalized;
                    Quaternion rot = Quaternion.LookRotation(toRoad, Vector3.up);

                    if (!IsClearOfAllRoadCurves(plotCenter, rot, frontageW, depthZ, baked)) continue;

                    float rad = Mathf.Min(frontageW, depthZ) * 0.45f;
                    Vector2 xz = new Vector2(plotCenter.x, plotCenter.z);
                    if (OverlapsExisting(xz, rad, placedBounds)) continue;
                    placedBounds.Add(new Vector4(xz.x, xz.y, rad, 0f));

                    int storeys = rng.Next(2, 6);
                    float h = storeys * 3.2f;
                    Material facadeMat = PickBuildingFacade(rng, style, blockMats);
                    Material accentMat = (buildingCount % 2 == 0) ? style.MatSignBlue : style.MatSignYellow;

                    AddBoxToBucket(buckets, tempMeshes, plotCenter + Vector3.up * (h * 0.5f), rot, new Vector3(frontageW, h, depthZ), facadeMat);
                    AddBoxToBucket(buckets, tempMeshes, plotCenter + rot * new Vector3(0f, 1.35f, depthZ * 0.5f - 0.1f), rot, new Vector3(frontageW * 0.76f, 2.4f, 0.25f), style.MatShopShutterDark);
                    AddBoxToBucket(buckets, tempMeshes, plotCenter + rot * new Vector3(0f, 3.2f, depthZ * 0.5f + 0.06f), rot, new Vector3(frontageW * 0.85f, 0.65f, 0.18f), accentMat);
                    buildingCount++;
                }
            }

            // Combined chunks saved cleanly under TestPracticeCombined
            ClearAndEnsureFolder(PracticeCombinedModelsFolder);
            chunkCount = 0;
            foreach (KeyValuePair<Material, List<CombineInstance>> kvp in buckets)
            {
                if (kvp.Key == null || kvp.Value.Count == 0) continue;
                string safeName = kvp.Key.name.Replace(" ", "_");
                Mesh combined = new Mesh { name = $"Practice_{safeName}" };
                combined.CombineMeshes(kvp.Value.ToArray(), mergeSubMeshes: true, useMatrices: false);
                combined.RecalculateBounds();
                AssetDatabase.CreateAsset(combined, $"{PracticeCombinedModelsFolder}/{combined.name}.asset");

                GameObject go = new GameObject($"Chunk_{safeName}");
                go.transform.SetParent(combinedRoot.transform, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = combined;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = kvp.Key;
                bool cast = safeName.StartsWith("Mat_Facade_", StringComparison.Ordinal) && safeName != "Mat_Facade_ConcreteGrey";
                mr.shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
                chunkCount++;
            }

            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }
        }

        private static void BuildPracticeStartGantry(BakedSplineAsset baked, KalyanVisualStyleSO style)
        {
            baked.EvaluateAtDistance(4f, out Vector3 pos, out Vector3 tan, out _, out float width);
            Vector3 flatTan = new Vector3(tan.x, 0f, tan.z).normalized;
            Quaternion rot = Quaternion.LookRotation(flatTan, Vector3.up);

            GameObject root = new GameObject(GantryRootName);
            root.transform.SetPositionAndRotation(pos, rot);
            root.isStatic = true;

            float halfSpan = width * 0.5f + 1.0f;
            CreateStaticCube("PillarL", root.transform, new Vector3(-halfSpan, 3.2f, 0f), new Vector3(1.1f, 6.4f, 1.1f), style.MatFortBasaltStone);
            CreateStaticCube("PillarR", root.transform, new Vector3(+halfSpan, 3.2f, 0f), new Vector3(1.1f, 6.4f, 1.1f), style.MatFortBasaltStone);
            CreateStaticCube("Banner", root.transform, new Vector3(0f, 6.2f, 0f), new Vector3(halfSpan * 2f + 1.4f, 1.5f, 1.0f), style.MatSignBlue);

            TMP_FontAsset font = style.SharedFontAsset;
            if (font != null && font.material != null)
            {
                GameObject lbl = new GameObject("StartBannerLabel");
                lbl.transform.SetParent(root.transform, false);
                lbl.transform.localPosition = new Vector3(0f, 6.2f, -0.58f);
                lbl.transform.localRotation = Quaternion.identity;
                lbl.isStatic = true;

                TextMeshPro tmp = lbl.AddComponent<TextMeshPro>();
                tmp.font = font;
                tmp.fontSharedMaterial = font.material;
                tmp.text = "PRACTICE CIRCUIT";
                tmp.color = Color.white;
                tmp.fontStyle = FontStyles.Bold;
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.enableAutoSizing = true;
                tmp.fontSizeMin = 2f;
                tmp.fontSizeMax = 8f;
                RectTransform rt = tmp.GetComponent<RectTransform>();
                if (rt != null) rt.sizeDelta = new Vector2(width, 1.2f);
                MeshRenderer mr = lbl.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = font.material;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
        }

        private static void CreateStaticCube(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = scale;
            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                if (mat != null) mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            go.isStatic = true;
        }

        private static bool IsClearOfAllRoadCurves(Vector3 center, Quaternion rot, float w, float d, BakedSplineAsset baked)
        {
            Vector3[] samples = baked.Positions;
            float[] widths = baked.RoadWidths;
            Vector3 rx = rot * Vector3.right * (w * 0.48f);
            Vector3 fz = rot * Vector3.forward * (d * 0.48f);

            Vector2[] pts =
            {
                new Vector2(center.x, center.z),
                new Vector2(center.x - rx.x + fz.x, center.z - rx.z + fz.z),
                new Vector2(center.x + rx.x + fz.x, center.z + rx.z + fz.z),
                new Vector2(center.x - rx.x - fz.x, center.z - rx.z - fz.z),
                new Vector2(center.x + rx.x - fz.x, center.z + rx.z - fz.z)
            };

            for (int c = 0; c < pts.Length; c++)
            {
                for (int s = 0; s < samples.Length; s += 3)
                {
                    float dx = samples[s].x - pts[c].x;
                    float dz = samples[s].z - pts[c].y;
                    float minClear = widths[s] * 0.5f + 3.2f;
                    if (dx * dx + dz * dz < minClear * minClear) return false;
                }
            }
            return true;
        }

        private static bool OverlapsExisting(Vector2 xz, float rad, List<Vector4> placed)
        {
            for (int i = 0; i < placed.Count; i++)
            {
                float dx = placed[i].x - xz.x;
                float dz = placed[i].y - xz.y;
                float r = placed[i].z + rad;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        private static Material PickBuildingFacade(System.Random rng, KalyanVisualStyleSO style, KalyanLoopTrackGeneratorWindow.BlockoutMaterials blockMats)
        {
            double v = rng.NextDouble();
            if (v < 0.28) return style.MatFacadeCream;
            if (v < 0.56) return style.MatFacadePastelBlue;
            if (v < 0.80) return style.MatFacadeOchre;
            return style.MatFacadeTerracotta != null ? style.MatFacadeTerracotta : blockMats.BuildingWarm;
        }

        private static void AddBoxToBucket(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector3 center,
            Quaternion rot,
            Vector3 size,
            Material mat)
        {
            if (mat == null) return;
            Mesh box = KalyanCorridorBuildingsAndLandmarks.BuildTransformedBoxMesh(center, rot, size);
            if (!buckets.TryGetValue(mat, out List<CombineInstance> list))
            {
                list = new List<CombineInstance>(64);
                buckets[mat] = list;
            }
            list.Add(new CombineInstance { mesh = box, transform = Matrix4x4.identity });
            tempMeshes.Add(box);
        }

        private static void ClearExistingTrackAndEnvironment(Scene scene)
        {
            string[] names =
            {
                TrackRootName,
                SplineObjectName,
                CombinedRootName,
                GantryRootName,
                KalyanCorridorBuildingsAndLandmarks.CombinedRootName,
                KalyanCorridorBuildingsAndLandmarks.SubRoadsRootName,
                KalyanCorridorBuildingsAndLandmarks.HeroLandmarksRootName,
                KalyanCorridorBuildingsAndLandmarks.EditorMapPlaneName,
                KalyanVisualDetailsTool.VisualDetailsRootName,
                "KalyanEnvironment",
                "GroundPlane"
            };

            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject r = roots[i];
                if (r == null) continue;
                for (int n = 0; n < names.Length; n++)
                {
                    if (string.Equals(r.name, names[n], StringComparison.OrdinalIgnoreCase))
                    {
                        UnityEngine.Object.DestroyImmediate(r);
                        break;
                    }
                }
            }
        }

        private static void AddPracticeSceneToBuildSettings()
        {
            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                if (string.Equals(existing[i].path, PracticeScenePath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            List<EditorBuildSettingsScene> updated = new List<EditorBuildSettingsScene>(existing);
            updated.Add(new EditorBuildSettingsScene(PracticeScenePath, true));
            EditorBuildSettings.scenes = updated.ToArray();
        }

        private static void ClearAndEnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
            {
                string[] guids = AssetDatabase.FindAssets("", new[] { folder });
                for (int i = 0; i < guids.Length; i++)
                {
                    string p = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!string.IsNullOrEmpty(p)) AssetDatabase.DeleteAsset(p);
                }
                return;
            }
            KalyanLoopTrackGeneratorWindow.EnsureFolderExists(folder);
        }
    }
}
