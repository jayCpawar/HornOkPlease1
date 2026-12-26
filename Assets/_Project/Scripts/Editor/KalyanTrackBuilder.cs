using System.Collections.Generic;
using System.IO;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Splines;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Generates the closed-loop Kalyan test race track spline, textured road mesh,
    /// primitive BoxCollider roadbed & side barriers (zero MeshColliders), and landmarks.
    /// </summary>
    public static class KalyanTrackBuilder
    {
        private const string RoadTexPath = "Assets/_Project/Art/Atlases/Tex_RaceRoadAsphalt.png";
        private const string RoadMatPath = "Assets/_Project/Art/Materials/Mat_RaceRoad_Asphalt.mat";
        private const string BarrierRedMatPath = "Assets/_Project/Art/Materials/Mat_TrackCurb_Red.mat";
        private const string BarrierWhiteMatPath = "Assets/_Project/Art/Materials/Mat_TrackCurb_White.mat";
        private const string GroundMatPath = "Assets/_Project/Art/Materials/Mat_CityGround_Base.mat";
        private const string BuildingMatPath = "Assets/_Project/Art/Materials/Mat_Greybox_Building.mat";
        private const string AccentMatPath = "Assets/_Project/Art/Materials/Mat_Greybox_Accent.mat";
        private const string RoadMeshPath = "Assets/_Project/Art/Models/Mesh_KalyanLoopRoad.asset";
        private const string BarriersRedMeshPath = "Assets/_Project/Art/Models/Mesh_TrackBarriersRed.asset";
        private const string BarriersWhiteMeshPath = "Assets/_Project/Art/Models/Mesh_TrackBarriersWhite.asset";
        private const string StructuresMeshPath = "Assets/_Project/Art/Models/Mesh_TrackStructures.asset";
        private const string ArchAccentMeshPath = "Assets/_Project/Art/Models/Mesh_TrackArchAccent.asset";
        private const string CheckRedMeshPath = "Assets/_Project/Art/Models/Mesh_StartCheckRed.asset";
        private const string CheckWhiteMeshPath = "Assets/_Project/Art/Models/Mesh_StartCheckWhite.asset";

        public static GameObject BuildRaceTrackInActiveScene(Transform parentForCleanReplace = null)
        {
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            int defaultLayer = 0;

            EnsureDirectories();
            Texture2D roadTex = CreateOrUpdateRoadTexture();

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Standard");

            Material matRoad = CreateOrUpdateMaterial(RoadMatPath, urpLit, Color.white, 0.16f, roadTex);
            Material matRed = CreateOrUpdateMaterial(BarrierRedMatPath, urpLit, new Color(0.86f, 0.20f, 0.20f), 0.25f, null);
            Material matWhite = CreateOrUpdateMaterial(BarrierWhiteMatPath, urpLit, new Color(0.92f, 0.94f, 0.96f), 0.25f, null);
            Material matGround = CreateOrUpdateMaterial(GroundMatPath, urpLit, new Color(0.14f, 0.16f, 0.19f), 0.08f, null);
            Material matBuilding = CreateOrUpdateMaterial(BuildingMatPath, urpLit, new Color(0.32f, 0.38f, 0.46f), 0.15f, null);
            Material matAccent = CreateOrUpdateMaterial(AccentMatPath, urpLit, new Color(0.95f, 0.72f, 0.08f), 0.35f, null);

            GameObject existing = GameObject.Find("KalyanRaceTrack");
            if (existing != null) Object.DestroyImmediate(existing);
            GameObject oldGreybox = GameObject.Find("GreyboxTrack");
            if (oldGreybox != null) Object.DestroyImmediate(oldGreybox);

            var trackRoot = new GameObject("KalyanRaceTrack");
            if (parentForCleanReplace != null)
            {
                trackRoot.transform.SetParent(parentForCleanReplace, false);
            }

            // 1. Surrounding ground plane (Default layer, shadows off, solid safety floor collider)
            CreateGroundBox("CityGround", trackRoot.transform, new Vector3(90f, -0.6f, 0f), new Vector3(520f, 1f, 520f), Quaternion.identity, matGround, defaultLayer, true);

            var redWallCombines = new List<CombineInstance>(200);
            var whiteWallCombines = new List<CombineInstance>(200);
            var structCombines = new List<CombineInstance>(64);
            var accentCombines = new List<CombineInstance>(8);
            var checkRedCombines = new List<CombineInstance>(8);
            var checkWhiteCombines = new List<CombineInstance>(8);

            // 2. Closed-loop Kalyan Test Spline (clockwise loop starting at (0,0,0) heading +Z North)
            var splineGo = new GameObject("KalyanTrackSpline");
            splineGo.transform.SetParent(trackRoot.transform, false);
            var splineContainer = splineGo.AddComponent<SplineContainer>();
            var spline = splineContainer.Spline;
            spline.Clear();
            spline.Closed = true;

            Vector3[] waypoints =
            {
                new Vector3(0f, 0f, -55f),
                new Vector3(0f, 0f, 20f),
                new Vector3(5f, 0f, 70f),
                new Vector3(32f, 0f, 130f),
                new Vector3(95f, 0f, 155f),
                new Vector3(165f, 0f, 115f),
                new Vector3(185f, 0f, 45f),
                new Vector3(140f, 0f, 5f),
                new Vector3(180f, 0f, -55f),
                new Vector3(145f, 0f, -125f),
                new Vector3(105f, 4.0f, -150f),
                new Vector3(50f, 8.0f, -160f),
                new Vector3(5f, 4.0f, -135f),
                new Vector3(0f, 0f, -95f)
            };

            for (int i = 0; i < waypoints.Length; i++)
            {
                spline.Add(new BezierKnot(waypoints[i]), TangentMode.AutoSmooth);
            }

            float totalLength = spline.GetLength();

            // 3. Build continuous asphalt road visual mesh (saved as asset)
            Mesh roadMesh = BuildRoadMesh(spline, totalLength, 2.0f);
            SaveOrReplaceMeshAsset(roadMesh, RoadMeshPath);

            var roadMeshGo = new GameObject("RoadSurfaceMesh");
            roadMeshGo.transform.SetParent(trackRoot.transform, false);
            roadMeshGo.layer = trackRoadLayer;
            roadMeshGo.isStatic = true;
            var mf = roadMeshGo.AddComponent<MeshFilter>();
            mf.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(RoadMeshPath);
            var mr = roadMeshGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = matRoad;
            mr.shadowCastingMode = ShadowCastingMode.Off;

            // 4. Overlapping BoxColliders for Road (TrackRoad) and Side Barriers (TrackWall) - zero MeshColliders
            var roadColGroup = new GameObject("RoadColliders");
            roadColGroup.transform.SetParent(trackRoot.transform, false);
            var barrierGroup = new GameObject("TrackBarriers");
            barrierGroup.transform.SetParent(trackRoot.transform, false);
            var pierGroup = new GameObject("FlyoverPiers");
            pierGroup.transform.SetParent(trackRoot.transform, false);

            const float stepMeters = 3.0f;
            int segCount = Mathf.Max(64, Mathf.CeilToInt(totalLength / stepMeters));

            for (int i = 0; i < segCount; i++)
            {
                float t0 = i / (float)segCount;
                float t1 = ((i + 1) % segCount) / (float)segCount;

                EvaluateTrackFrame(spline, t0, out Vector3 c0, out Vector3 tan0, out Vector3 r0, out Vector3 u0, out float halfW0);
                EvaluateTrackFrame(spline, t1, out Vector3 c1, out Vector3 tan1, out Vector3 r1, out Vector3 u1, out float halfW1);

                float wallOffset0 = halfW0 + 0.45f;
                float wallOffset1 = halfW1 + 0.45f;
                Vector3 barrierPos0L = c0 - r0 * wallOffset0;
                Vector3 barrierPos1L = c1 - r1 * wallOffset1;
                Vector3 barrierPos0R = c0 + r0 * wallOffset0;
                Vector3 barrierPos1R = c1 + r1 * wallOffset1;

                Vector3 centerMid = (c0 + c1) * 0.5f;
                Vector3 segDirC = c1 - c0;
                float lenC = segDirC.magnitude;
                Vector3 dirC = lenC > 0.001f ? (segDirC / lenC) : Vector3.forward;
                Vector3 flatFwdMid = new Vector3(dirC.x, 0f, dirC.z).normalized;
                if (flatFwdMid.sqrMagnitude < 0.001f) flatFwdMid = Vector3.forward;
                Vector3 rightMid = Vector3.Cross(Vector3.up, flatFwdMid).normalized;
                Vector3 upMid = Vector3.Cross(dirC, rightMid).normalized;
                Quaternion rotRoad = Quaternion.LookRotation(dirC, upMid);

                float lenEdgeL = Vector3.Distance(barrierPos0L, barrierPos1L);
                float lenEdgeR = Vector3.Distance(barrierPos0R, barrierPos1R);
                float segOverlapLen = Mathf.Max(lenC, Mathf.Max(lenEdgeL, lenEdgeR)) + 1.4f;
                float maxHalfW = Mathf.Max(halfW0, halfW1);

                // Roadbed BoxCollider: extends beneath both side barriers and overlaps consecutive segments at every curve
                var roadSeg = new GameObject("RoadCol_" + i);
                roadSeg.transform.SetParent(roadColGroup.transform, false);
                roadSeg.layer = trackRoadLayer;
                roadSeg.isStatic = true;
                roadSeg.transform.position = centerMid - rotRoad * new Vector3(0f, 0.7f, 0f);
                roadSeg.transform.rotation = rotRoad;
                var box = roadSeg.AddComponent<BoxCollider>();
                box.size = new Vector3(maxHalfW * 2f + 2.8f, 1.4f, segOverlapLen);

                // Side Barrier Walls: exact endpoint-to-endpoint chords with generous corner overlap so zero edge gaps occur on hairpins
                List<CombineInstance> wallList = (i % 2 == 0) ? redWallCombines : whiteWallCombines;
                float zFightOffset = (i % 2 == 0) ? 0.01f : 0f;

                Vector3 segDirL = barrierPos1L - barrierPos0L;
                float lenL = segDirL.magnitude;
                Vector3 dirL = lenL > 0.001f ? (segDirL / lenL) : dirC;
                Quaternion rotL = Quaternion.LookRotation(dirL, upMid);
                Vector3 wallSizeL = new Vector3(0.95f + zFightOffset, 2.15f + zFightOffset, lenL + 0.90f);
                AddBoxWithOptionalCollider("BarrierL_" + i, barrierGroup.transform, (barrierPos0L + barrierPos1L) * 0.5f + upMid * 0.72f, wallSizeL, rotL, trackWallLayer, true, wallList);

                Vector3 segDirR = barrierPos1R - barrierPos0R;
                float lenR = segDirR.magnitude;
                Vector3 dirR = lenR > 0.001f ? (segDirR / lenR) : dirC;
                Quaternion rotR = Quaternion.LookRotation(dirR, upMid);
                Vector3 wallSizeR = new Vector3(0.95f + zFightOffset, 2.15f + zFightOffset, lenR + 0.90f);
                AddBoxWithOptionalCollider("BarrierR_" + i, barrierGroup.transform, (barrierPos0R + barrierPos1R) * 0.5f + upMid * 0.72f, wallSizeR, rotR, trackWallLayer, true, wallList);

                // Flyover support piers under elevated deck
                if (centerMid.y > 1.8f && i % 6 == 0)
                {
                    float pierH = Mathf.Max(0.5f, centerMid.y - 0.1f);
                    AddBoxWithOptionalCollider("FlyoverPier_" + i, pierGroup.transform, new Vector3(centerMid.x, pierH * 0.5f - 0.6f, centerMid.z), new Vector3(3.0f, pierH, 3.0f), Quaternion.identity, trackWallLayer, true, structCombines);
                }
            }

            // 5. Start/Finish Arch & Checkered Line aligned perpendicular to start straight (~16m ahead of origin)
            float archT = FindTNearStartStraight(spline, totalLength, 16f);
            SplineUtility.Evaluate(spline, archT, out float3 archPosF, out float3 archTanF, out float3 _);
            Vector3 archCenter = (Vector3)archPosF;
            Vector3 archFwd = new Vector3(archTanF.x, 0f, archTanF.z).normalized;
            if (archFwd.sqrMagnitude < 0.001f) archFwd = Vector3.forward;
            Vector3 archRight = Vector3.Cross(Vector3.up, archFwd).normalized;
            Quaternion archRot = Quaternion.LookRotation(archFwd, Vector3.up);

            var archGroup = new GameObject("StartFinishArch");
            archGroup.transform.SetParent(trackRoot.transform, false);
            float startHalfW = GetRoadHalfWidthAtT(archT);
            AddBoxWithOptionalCollider("Arch_PillarLeft", archGroup.transform, archCenter - archRight * (startHalfW + 1.15f) + Vector3.up * 3.2f, new Vector3(1.3f, 6.4f, 1.3f), archRot, trackWallLayer, true, accentCombines);
            AddBoxWithOptionalCollider("Arch_PillarRight", archGroup.transform, archCenter + archRight * (startHalfW + 1.15f) + Vector3.up * 3.2f, new Vector3(1.3f, 6.4f, 1.3f), archRot, trackWallLayer, true, accentCombines);
            AddBoxWithOptionalCollider("Arch_Banner", archGroup.transform, archCenter + Vector3.up * 6.0f, new Vector3((startHalfW + 1.85f) * 2f, 1.3f, 1.5f), archRot, trackWallLayer, true, redWallCombines);

            for (int c = -3; c <= 3; c++)
            {
                List<CombineInstance> checkList = (c % 2 == 0) ? checkWhiteCombines : checkRedCombines;
                AddBoxWithOptionalCollider("StartCheck_" + (c + 3), archGroup.transform, archCenter + archRight * (c * 2.0f) + Vector3.up * 0.02f, new Vector3(1.9f, 0.02f, 1.6f), archRot, defaultLayer, false, checkList);
            }

            // 6. Landmark & City Silhouette Blocks outside the road for sense of speed/parallax
            var skylineGroup = new GameObject("KalyanLandmarks");
            skylineGroup.transform.SetParent(trackRoot.transform, false);
            Vector4[] landmarks =
            {
                new Vector4(-32f, 12f, 35f, 16f),   // Durgadi Fort Bastion
                new Vector4(55f, 15f, 60f, 20f),    // Central Plaza Tower
                new Vector4(95f, 18f, 95f, 22f),
                new Vector4(225f, 16f, 80f, 24f),   // APMC Warehouse 1
                new Vector4(225f, 14f, -15f, 24f),  // APMC Warehouse 2
                new Vector4(115f, 11f, -35f, 18f),  // Market Inner Block
                new Vector4(75f, 14f, 35f, 16f),
                new Vector4(-45f, 20f, -110f, 24f), // Skyline West
                new Vector4(140f, 22f, -195f, 26f),
                new Vector4(40f, 25f, -205f, 24f),
                new Vector4(95f, 19f, 200f, 26f)
            };

            for (int i = 0; i < landmarks.Length; i++)
            {
                Vector4 lm = landmarks[i];
                AddBoxWithOptionalCollider("Landmark_" + i, skylineGroup.transform, new Vector3(lm.x, lm.y * 0.5f - 0.5f, lm.z), new Vector3(lm.w, lm.y, lm.w), Quaternion.identity, defaultLayer, false, structCombines);
            }

            // 7. Merge all static track visual cubes by material into 6 draw calls total
            var visualsGroup = new GameObject("CombinedTrackVisuals");
            visualsGroup.transform.SetParent(trackRoot.transform, false);
            CreateCombinedRenderer("Visuals_BarriersRed", visualsGroup.transform, redWallCombines, BarriersRedMeshPath, matRed, trackWallLayer, ShadowCastingMode.On);
            CreateCombinedRenderer("Visuals_BarriersWhite", visualsGroup.transform, whiteWallCombines, BarriersWhiteMeshPath, matWhite, trackWallLayer, ShadowCastingMode.On);
            CreateCombinedRenderer("Visuals_Structures", visualsGroup.transform, structCombines, StructuresMeshPath, matBuilding, defaultLayer, ShadowCastingMode.On);
            CreateCombinedRenderer("Visuals_ArchAccent", visualsGroup.transform, accentCombines, ArchAccentMeshPath, matAccent, trackWallLayer, ShadowCastingMode.On);
            CreateCombinedRenderer("Visuals_CheckRed", visualsGroup.transform, checkRedCombines, CheckRedMeshPath, matRed, defaultLayer, ShadowCastingMode.Off);
            CreateCombinedRenderer("Visuals_CheckWhite", visualsGroup.transform, checkWhiteCombines, CheckWhiteMeshPath, matWhite, defaultLayer, ShadowCastingMode.Off);

            AssetDatabase.SaveAssets();
            return trackRoot;
        }

        private static void EvaluateTrackFrame(
            Spline spline,
            float t,
            out Vector3 center,
            out Vector3 tangent,
            out Vector3 right,
            out Vector3 up,
            out float halfWidth)
        {
            SplineUtility.Evaluate(spline, Mathf.Repeat(t, 1f), out float3 posF, out float3 tanF, out float3 _);
            center = (Vector3)posF;
            tangent = ((Vector3)tanF).normalized;
            if (tangent.sqrMagnitude < 0.001f) tangent = Vector3.forward;

            Vector3 flatForward = new Vector3(tangent.x, 0f, tangent.z).normalized;
            if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;
            right = Vector3.Cross(Vector3.up, flatForward).normalized;
            up = Vector3.Cross(tangent, right).normalized;
            halfWidth = GetRoadHalfWidthAtT(Mathf.Repeat(t, 1f));
        }

        private static float GetRoadHalfWidthAtT(float t)
        {
            // Wide 16m on start/sweeper/flyover, narrower 11.5m through APMC Sector 2 (t ~ 0.35..0.58)
            float narrowBlend = Mathf.SmoothStep(0f, 1f, Mathf.Sin(Mathf.Clamp01((t - 0.32f) / 0.28f) * Mathf.PI));
            if (t < 0.32f || t > 0.60f) narrowBlend = 0f;
            return Mathf.Lerp(8.0f, 5.75f, narrowBlend);
        }

        private static Mesh BuildRoadMesh(Spline spline, float totalLength, float stepMeters)
        {
            int ringCount = Mathf.Max(32, Mathf.CeilToInt(totalLength / stepMeters));
            var verts = new List<Vector3>(ringCount * 2 + 2);
            var uvs = new List<Vector2>(ringCount * 2 + 2);
            var norms = new List<Vector3>(ringCount * 2 + 2);
            var tris = new List<int>(ringCount * 6);

            for (int i = 0; i <= ringCount; i++)
            {
                float dist = (i / (float)ringCount) * totalLength;
                float t = (i == ringCount) ? 0f : (i / (float)ringCount);

                EvaluateTrackFrame(spline, t, out Vector3 center, out Vector3 _, out Vector3 right, out Vector3 up, out float halfW);

                float visualHalfW = halfW + 0.12f;
                verts.Add(center - right * visualHalfW + Vector3.up * 0.01f);
                verts.Add(center + right * visualHalfW + Vector3.up * 0.01f);

                float vCoord = dist / 12f;
                uvs.Add(new Vector2(0f, vCoord));
                uvs.Add(new Vector2(1f, vCoord));

                norms.Add(up);
                norms.Add(up);

                if (i < ringCount)
                {
                    int b = i * 2;
                    tris.Add(b);
                    tris.Add(b + 2);
                    tris.Add(b + 1);

                    tris.Add(b + 1);
                    tris.Add(b + 2);
                    tris.Add(b + 3);
                }
            }

            var mesh = new Mesh
            {
                name = "Mesh_KalyanLoopRoad"
            };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void SaveOrReplaceMeshAsset(Mesh mesh, string path)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                existing.Clear();
                EditorUtility.CopySerialized(mesh, existing);
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(mesh);
            }
            else
            {
                AssetDatabase.CreateAsset(mesh, path);
            }
        }

        private static Texture2D CreateOrUpdateRoadTexture()
        {
            const int width = 256;
            const int height = 256;
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color32[width * height];

            Color32 asphaltA = new Color32(44, 48, 56, 255);
            Color32 asphaltB = new Color32(52, 57, 66, 255);
            Color32 shoulder = new Color32(66, 72, 84, 255);
            Color32 whiteLine = new Color32(236, 240, 245, 255);
            Color32 centerYellow = new Color32(245, 185, 25, 255);

            for (int y = 0; y < height; y++)
            {
                bool dashOn = (y % 128) < 76;
                bool crossBand = (y % 64) < 3;
                for (int x = 0; x < width; x++)
                {
                    Color32 col = crossBand ? asphaltB : asphaltA;
                    if (x < 12 || x >= width - 12)
                    {
                        col = shoulder;
                    }
                    else if ((x >= 14 && x < 21) || (x >= width - 21 && x < width - 14))
                    {
                        col = whiteLine;
                    }
                    else if (dashOn && x >= (width / 2 - 3) && x < (width / 2 + 3))
                    {
                        col = centerYellow;
                    }
                    else if ((x + y * 7) % 29 == 0)
                    {
                        col = asphaltB;
                    }

                    pixels[y * width + x] = col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(RoadTexPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(RoadTexPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(RoadTexPath) as TextureImporter;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 8;
                importer.mipmapEnabled = true;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(RoadTexPath);
        }

        private static Material CreateOrUpdateMaterial(string path, Shader shader, Color color, float smoothness, Texture2D mainTex)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            if (mainTex != null)
            {
                mat.SetTexture("_BaseMap", mainTex);
                mat.SetTextureScale("_BaseMap", Vector2.one);
            }
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh _cachedUnitCubeMesh;

        private static Mesh GetUnitCubeMesh()
        {
            if (_cachedUnitCubeMesh == null)
            {
                var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _cachedUnitCubeMesh = Object.Instantiate(tempCube.GetComponent<MeshFilter>().sharedMesh);
                Object.DestroyImmediate(tempCube);
            }
            return _cachedUnitCubeMesh;
        }

        private static void CreateGroundBox(
            string name,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Quaternion rot,
            Material mat,
            int layer,
            bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.layer = layer;
            go.isStatic = true;
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.rotation = rot;
            go.transform.localScale = scale;

            if (!keepCollider)
            {
                var col = go.GetComponent<Collider>();
                if (col != null) Object.DestroyImmediate(col);
            }

            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void AddBoxWithOptionalCollider(
            string name,
            Transform parent,
            Vector3 pos,
            Vector3 scale,
            Quaternion rot,
            int layer,
            bool keepCollider,
            List<CombineInstance> targetMeshList)
        {
            targetMeshList.Add(new CombineInstance
            {
                mesh = GetUnitCubeMesh(),
                transform = Matrix4x4.TRS(pos, rot, scale)
            });

            if (keepCollider)
            {
                var colGo = new GameObject(name);
                colGo.layer = layer;
                colGo.isStatic = true;
                colGo.transform.SetParent(parent, false);
                colGo.transform.position = pos;
                colGo.transform.rotation = rot;
                var box = colGo.AddComponent<BoxCollider>();
                box.size = scale;
                if (layer == LayerMask.NameToLayer("TrackWall"))
                {
                    box.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
                }
            }
        }

        private static void CreateCombinedRenderer(
            string name,
            Transform parent,
            List<CombineInstance> combines,
            string meshAssetPath,
            Material mat,
            int layer,
            ShadowCastingMode shadowMode)
        {
            if (combines == null || combines.Count == 0) return;

            var combined = new Mesh
            {
                name = Path.GetFileNameWithoutExtension(meshAssetPath),
                indexFormat = IndexFormat.UInt32
            };
            combined.CombineMeshes(combines.ToArray(), true, true);
            combined.RecalculateBounds();
            SaveOrReplaceMeshAsset(combined, meshAssetPath);

            var go = new GameObject(name);
            go.layer = layer;
            go.isStatic = true;
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshAssetPath);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadowMode;
        }

        private static float FindTNearStartStraight(Spline spline, float totalLength, float targetZ)
        {
            float bestT = 0.08f;
            float bestDistSq = float.MaxValue;
            int samples = 400;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)samples;
                SplineUtility.Evaluate(spline, t, out float3 posF, out float3 tanF, out float3 _);
                if (tanF.z <= 0.5f) continue;
                float dx = posF.x;
                float dz = posF.z - targetZ;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestT = t;
                }
            }
            return bestT;
        }

        private static void EnsureDirectories()
        {
            string[] dirs =
            {
                "Assets/_Project/Art/Atlases",
                "Assets/_Project/Art/Materials",
                "Assets/_Project/Art/Models"
            };
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d)) Directory.CreateDirectory(d);
            }
        }
    }
}
