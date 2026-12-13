using System;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Splines;
using KalyanRush.Simulation;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Interactive Scene-View width & center-divider editor handles and overlay controls for KalyanTrack_Root.
    /// Draws Cyan outer road edges, Yellow divider edges, and 3 draggable Handles.Slider gizmos per RoadProfileNode.
    /// </summary>
    [CustomEditor(typeof(RoadProfileSceneHandle))]
    public sealed class RoadProfileSceneHandleEditor : UnityEditor.Editor
    {
        private const int PreviewSamples = 240;

        private int _selectedNodeIndex;
        private readonly Vector3[] _leftLine = new Vector3[PreviewSamples + 1];
        private readonly Vector3[] _rightLine = new Vector3[PreviewSamples + 1];
        private readonly Vector3[] _divLeftLine = new Vector3[PreviewSamples + 1];
        private readonly Vector3[] _divRightLine = new Vector3[PreviewSamples + 1];
        private readonly bool[] _divActive = new bool[PreviewSamples + 1];

        private GUIStyle _panelStyle;
        private GUIStyle _headerStyle;

        public override void OnInspectorGUI()
        {
            RoadProfileSceneHandle handle = (RoadProfileSceneHandle)target;
            EnsureReferences(handle);

            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("CorridorConfig"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("BakedSpline"));
            serializedObject.ApplyModifiedProperties();

            TrackCorridorConfigSO cfg = handle.CorridorConfig;
            if (cfg == null)
            {
                EditorGUILayout.HelpBox("Assign TrackCorridorConfigSO to edit road profile nodes.", MessageType.Warning);
                return;
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField($"Profile Nodes: {(cfg.Nodes != null ? cfg.Nodes.Count : 0)}", EditorStyles.boldLabel);

            if (GUILayout.Button("+ Add Node At Scene Point"))
            {
                AddNodeAtScenePoint(handle, cfg);
            }

            if (cfg.Nodes != null && cfg.Nodes.Count > 0)
            {
                _selectedNodeIndex = Mathf.Clamp(_selectedNodeIndex, 0, cfg.Nodes.Count - 1);
                if (GUILayout.Button($"Set Selected Node #{_selectedNodeIndex} Divider = 0 (Chowk Gap)"))
                {
                    SetNodeDividerZero(cfg, _selectedNodeIndex);
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("1. Auto-Derive Spine & Widths", GUILayout.Height(28)))
            {
                AutoDeriveAndRepaint();
            }
            if (GUILayout.Button("Rebuild & Save Road Now", GUILayout.Height(28)))
            {
                RebuildAndSaveNow(handle);
            }
            EditorGUILayout.EndHorizontal();
        }

        private void OnSceneGUI()
        {
            if (Application.isPlaying) return;

            RoadProfileSceneHandle handle = (RoadProfileSceneHandle)target;
            if (handle == null) return;

            EnsureReferences(handle);
            TrackCorridorConfigSO cfg = handle.CorridorConfig;
            BakedSplineAsset baked = handle.BakedSpline;
            SplineContainer splineContainer = handle.GetComponent<SplineContainer>();
            Spline spline = splineContainer != null ? splineContainer.Spline : null;
            if (cfg == null || (baked == null && spline == null)) return;

            if (cfg.Nodes == null || cfg.Nodes.Count == 0)
            {
                DrawOverlayGui(handle, cfg, spline, baked);
                return;
            }

            _selectedNodeIndex = Mathf.Clamp(_selectedNodeIndex, 0, cfg.Nodes.Count - 1);

            DrawLiveCorridorPreviewLines(cfg, spline, baked);
            DrawNodeSliders(cfg, spline, baked);
            DrawOverlayGui(handle, cfg, spline, baked);
        }

        private void DrawLiveCorridorPreviewLines(TrackCorridorConfigSO cfg, Spline spline, BakedSplineAsset baked)
        {
            for (int i = 0; i <= PreviewSamples; i++)
            {
                float t = (i % PreviewSamples) / (float)PreviewSamples;
                EvaluateCenterAtT(spline, baked, t, out Vector3 center, out Vector3 tangent, out Vector3 right);
                cfg.EvaluateProfileAtT(t, out float leftW, out float rightW, out float divW, out float divH, out _, out _);

                float halfDiv = divW * 0.5f;
                Vector3 upRoad = Vector3.up * 0.12f;
                _leftLine[i] = center - right * (halfDiv + leftW) + upRoad;
                _rightLine[i] = center + right * (halfDiv + rightW) + upRoad;

                bool hasDiv = divW > 0.15f;
                _divActive[i] = hasDiv;
                Vector3 upDiv = Vector3.up * (hasDiv ? Mathf.Max(0.25f, divH + 0.05f) : 0.12f);
                _divLeftLine[i] = center - right * halfDiv + upDiv;
                _divRightLine[i] = center + right * halfDiv + upDiv;
            }

            Handles.color = Color.cyan;
            Handles.DrawAAPolyLine(3.0f, _leftLine);
            Handles.DrawAAPolyLine(3.0f, _rightLine);

            Handles.color = Color.yellow;
            for (int i = 0; i < PreviewSamples; i++)
            {
                if (_divActive[i] && _divActive[i + 1])
                {
                    Handles.DrawLine(_divLeftLine[i], _divLeftLine[i + 1]);
                    Handles.DrawLine(_divRightLine[i], _divRightLine[i + 1]);
                }
            }
        }

        private void DrawNodeSliders(TrackCorridorConfigSO cfg, Spline spline, BakedSplineAsset baked)
        {
            for (int i = 0; i < cfg.Nodes.Count; i++)
            {
                RoadProfileNode node = cfg.Nodes[i];
                EvaluateCenterAtT(spline, baked, node.NormalizedT, out Vector3 center, out _, out Vector3 right);

                float halfDiv = node.DividerWidth * 0.5f;
                float size = HandleUtility.GetHandleSize(center) * 0.16f;
                Vector3 leftPos = center - right * (halfDiv + node.LeftCarriagewayWidth) + Vector3.up * 0.45f;
                Vector3 rightPos = center + right * (halfDiv + node.RightCarriagewayWidth) + Vector3.up * 0.45f;
                Vector3 divPos = center + right * halfDiv + Vector3.up * Mathf.Max(0.55f, node.DividerHeight + 0.35f);

                bool isSelected = i == _selectedNodeIndex;

                // Node center selector disc
                Handles.color = isSelected ? Color.white : new Color(0.8f, 0.85f, 0.9f, 0.7f);
                if (Handles.Button(center + Vector3.up * 0.25f, Quaternion.LookRotation(Vector3.up), size * 0.85f, size * 0.95f, Handles.CircleHandleCap))
                {
                    _selectedNodeIndex = i;
                    Repaint();
                }

                // 1. Left Carriageway Outer Handle (Cyan)
                Handles.color = isSelected ? new Color(0.15f, 1f, 1f, 1f) : new Color(0f, 0.78f, 0.9f, 0.85f);
                EditorGUI.BeginChangeCheck();
                Vector3 nextLeftPos = Handles.Slider(leftPos, -right, size, Handles.CubeHandleCap, 0.25f);
                if (EditorGUI.EndChangeCheck())
                {
                    _selectedNodeIndex = i;
                    float distFromCenter = Vector3.Dot(nextLeftPos - center, -right);
                    Undo.RecordObject(cfg, "Adjust Left Carriageway Width");
                    node.LeftCarriagewayWidth = Mathf.Max(3.0f, distFromCenter - halfDiv);
                    cfg.Nodes[i] = node;
                    EditorUtility.SetDirty(cfg);
                }

                // 2. Right Carriageway Outer Handle (Cyan)
                Handles.color = isSelected ? new Color(0.15f, 1f, 1f, 1f) : new Color(0f, 0.78f, 0.9f, 0.85f);
                EditorGUI.BeginChangeCheck();
                Vector3 nextRightPos = Handles.Slider(rightPos, right, size, Handles.CubeHandleCap, 0.25f);
                if (EditorGUI.EndChangeCheck())
                {
                    _selectedNodeIndex = i;
                    float distFromCenter = Vector3.Dot(nextRightPos - center, right);
                    Undo.RecordObject(cfg, "Adjust Right Carriageway Width");
                    node.RightCarriagewayWidth = Mathf.Max(3.0f, distFromCenter - halfDiv);
                    cfg.Nodes[i] = node;
                    EditorUtility.SetDirty(cfg);
                }

                // 3. Divider Width Handle (Yellow; dragging to 0 creates an open chowk gap)
                Handles.color = node.DividerWidth <= 0.1f ? new Color(1f, 0.45f, 0.2f, 0.95f) : Color.yellow;
                EditorGUI.BeginChangeCheck();
                Vector3 nextDivPos = Handles.Slider(divPos, right, size * 0.95f, Handles.SphereHandleCap, 0.10f);
                if (EditorGUI.EndChangeCheck())
                {
                    _selectedNodeIndex = i;
                    float newHalf = Vector3.Dot(nextDivPos - center, right);
                    float nextDivW = newHalf <= 0.08f ? 0f : Mathf.Max(0f, newHalf * 2f);
                    Undo.RecordObject(cfg, "Adjust Divider Width");
                    node.DividerWidth = nextDivW;
                    if (nextDivW <= 0.1f)
                    {
                        node.DividerWidth = 0f;
                        node.DividerHeight = 0f;
                    }
                    else if (node.DividerHeight < 0.20f)
                    {
                        node.DividerHeight = 0.35f;
                    }
                    cfg.Nodes[i] = node;
                    EditorUtility.SetDirty(cfg);
                }

                if (isSelected)
                {
                    Handles.Label(
                        center + Vector3.up * 2.2f,
                        $"Node #{i} (t={node.NormalizedT:F3})\nL={node.LeftCarriagewayWidth:F1}m | R={node.RightCarriagewayWidth:F1}m | Div={node.DividerWidth:F1}m");
                }
            }
        }

        private void DrawOverlayGui(RoadProfileSceneHandle handle, TrackCorridorConfigSO cfg, Spline spline, BakedSplineAsset baked)
        {
            if (_panelStyle == null)
            {
                _panelStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(10, 10, 8, 8) };
                _headerStyle = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = Color.white } };
            }

            Handles.BeginGUI();
            GUILayout.BeginArea(new Rect(14f, 14f, 355f, 206f), _panelStyle);
            GUILayout.Label("Kalyan 4-Lane Profile Handles", _headerStyle);

            int nodeCount = cfg.Nodes != null ? cfg.Nodes.Count : 0;
            if (nodeCount > 0)
            {
                _selectedNodeIndex = Mathf.Clamp(_selectedNodeIndex, 0, nodeCount - 1);
                RoadProfileNode cur = cfg.Nodes[_selectedNodeIndex];

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("< Prev", GUILayout.Width(60)))
                {
                    _selectedNodeIndex = (_selectedNodeIndex - 1 + nodeCount) % nodeCount;
                    FocusNodeInScene(spline, baked, cfg.Nodes[_selectedNodeIndex].NormalizedT);
                }
                GUILayout.Label($"Node {_selectedNodeIndex + 1}/{nodeCount} (t={cur.NormalizedT:F3})", EditorStyles.centeredGreyMiniLabel);
                if (GUILayout.Button("Next >", GUILayout.Width(60)))
                {
                    _selectedNodeIndex = (_selectedNodeIndex + 1) % nodeCount;
                    FocusNodeInScene(spline, baked, cfg.Nodes[_selectedNodeIndex].NormalizedT);
                }
                GUILayout.EndHorizontal();

                GUILayout.Label($"Left: {cur.LeftCarriagewayWidth:F1}m   Right: {cur.RightCarriagewayWidth:F1}m   Div: {cur.DividerWidth:F1}m");
            }
            else
            {
                GUILayout.Label("No RoadProfileNodes configured.");
            }

            GUILayout.Space(4);
            if (GUILayout.Button("+ Add Node At Scene Point"))
            {
                AddNodeAtScenePoint(handle, cfg);
            }

            GUI.enabled = nodeCount > 0;
            if (GUILayout.Button("Set Divider = 0 (Chowk Gap)"))
            {
                SetNodeDividerZero(cfg, _selectedNodeIndex);
            }
            GUI.enabled = true;

            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("1. Auto-Derive Spine & Widths", GUILayout.Height(26)))
            {
                AutoDeriveAndRepaint();
            }
            if (GUILayout.Button("Rebuild & Save Road Now", GUILayout.Height(26)))
            {
                RebuildAndSaveNow(handle);
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
            Handles.EndGUI();
        }

        private void AddNodeAtScenePoint(RoadProfileSceneHandle handle, TrackCorridorConfigSO cfg)
        {
            SceneView sv = SceneView.lastActiveSceneView;
            Vector3 targetPos = sv != null ? sv.pivot : Vector3.zero;
            BakedSplineAsset baked = handle.BakedSpline;
            float normT = 0.05f;

            if (baked != null && baked.Positions != null && baked.Positions.Length > 0)
            {
                int bestIdx = 0;
                float bestSq = float.MaxValue;
                for (int i = 0; i < baked.Positions.Length; i++)
                {
                    Vector3 p = baked.Positions[i];
                    float sq = (p.x - targetPos.x) * (p.x - targetPos.x) + (p.z - targetPos.z) * (p.z - targetPos.z);
                    if (sq < bestSq)
                    {
                        bestSq = sq;
                        bestIdx = i;
                    }
                }
                normT = bestIdx / (float)baked.Positions.Length;
            }

            cfg.EvaluateProfileAtT(
                normT,
                out float leftW,
                out float rightW,
                out float divW,
                out float divH,
                out float elev,
                out bool isFlyover);

            Undo.RecordObject(cfg, "Add RoadProfileNode At Scene Point");
            RoadProfileNode newNode = new RoadProfileNode(normT, leftW, rightW, divW, divH, elev, isFlyover);
            cfg.Nodes.Add(newNode);
            cfg.SortAndSanitizeNodes();
            _selectedNodeIndex = Mathf.Max(0, cfg.Nodes.FindIndex(n => Mathf.Abs(n.NormalizedT - newNode.NormalizedT) < 0.0001f));
            EditorUtility.SetDirty(cfg);
            SceneView.RepaintAll();
        }

        private void SetNodeDividerZero(TrackCorridorConfigSO cfg, int index)
        {
            if (cfg.Nodes == null || index < 0 || index >= cfg.Nodes.Count) return;
            Undo.RecordObject(cfg, "Set Divider = 0 (Chowk Gap)");
            RoadProfileNode node = cfg.Nodes[index];
            node.DividerWidth = 0f;
            node.DividerHeight = 0f;
            cfg.Nodes[index] = node;
            EditorUtility.SetDirty(cfg);
            SceneView.RepaintAll();
        }

        private static void AutoDeriveAndRepaint()
        {
            EditorApplication.delayCall += () =>
            {
                string summary = KalyanMapRebuilder.AutoDeriveSpineAndWidthsFromDualLanes();
                Debug.Log("[RoadProfileSceneHandleEditor] " + summary);
                SceneView.RepaintAll();
            };
        }

        private static void RebuildAndSaveNow(RoadProfileSceneHandle handle)
        {
            TrackCorridorConfigSO cfg = handle != null ? handle.CorridorConfig : null;
            if (cfg != null)
            {
                cfg.SortAndSanitizeNodes();
                EditorUtility.SetDirty(cfg);
            }

            AssetDatabase.SaveAssets();
            EditorApplication.delayCall += () =>
            {
                string summary = KalyanMapRebuilder.ExecuteFullRebuild();
                AssetDatabase.SaveAssets();
                Scene active = SceneManager.GetActiveScene();
                if (active.IsValid())
                {
                    EditorSceneManager.SaveScene(active);
                }
                Debug.Log("[RoadProfileSceneHandleEditor] " + summary);
            };
        }

        private static void FocusNodeInScene(Spline spline, BakedSplineAsset baked, float normT)
        {
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv == null) return;
            EvaluateCenterAtT(spline, baked, normT, out Vector3 center, out _, out _);
            sv.LookAt(center, sv.rotation, Mathf.Max(28f, sv.size * 0.7f));
        }

        private static void EvaluateCenterAtT(
            Spline spline,
            BakedSplineAsset baked,
            float normalizedT,
            out Vector3 center,
            out Vector3 tangent,
            out Vector3 right)
        {
            float t = Mathf.Repeat(normalizedT, 1f);
            if (baked != null && baked.TotalLength > 1f)
            {
                baked.EvaluateAtDistance(t * baked.TotalLength, out center, out tangent, out right, out _);
                return;
            }

            if (spline != null)
            {
                spline.Evaluate(t, out float3 p3, out float3 t3, out _);
                center = new Vector3(p3.x, p3.y, p3.z);
                tangent = new Vector3(t3.x, t3.y, t3.z);
                tangent = tangent.sqrMagnitude > 0.0001f ? tangent.normalized : Vector3.forward;
                right = Vector3.Cross(Vector3.up, tangent);
                right = right.sqrMagnitude > 0.0001f ? right.normalized : Vector3.right;
                return;
            }

            center = Vector3.zero;
            tangent = Vector3.forward;
            right = Vector3.right;
        }

        private static void EnsureReferences(RoadProfileSceneHandle handle)
        {
            if (handle == null) return;
            if (handle.CorridorConfig == null)
            {
                handle.CorridorConfig = AssetDatabase.LoadAssetAtPath<TrackCorridorConfigSO>(KalyanMapRebuilder.CorridorConfigPath);
            }
            if (handle.BakedSpline == null)
            {
                handle.BakedSpline = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(KalyanMapRebuilder.BakedSplinePath);
            }
        }
    }
}
