using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Pre-baked closed-circuit lookup table sampled at 1.0m intervals for zero-GC O(1) runtime evaluation.
    /// Stores asymmetric left/right carriageway widths and variable divider geometry per meter.
    /// </summary>
    [CreateAssetMenu(fileName = "BakedSpline", menuName = "Kalyan Rush/Baked Spline Asset", order = 11)]
    public sealed class BakedSplineAsset : ScriptableObject
    {
        public const float SampleIntervalMeters = 1.0f;
        public const float LeftSlowRatio = -0.28f;
        public const float RightFastRatio = 0.24f;
        public const float OuterLaneCarriagewayFraction = 0.72f;
        public const float InnerLaneCarriagewayFraction = 0.28f;

        [Header("1.0m Pre-Baked Track Samples")]
        public Vector3[] Positions;
        public Vector3[] Tangents;
        public Vector3[] RightVectors;
        public float[] RoadWidths;
        public float[] LeftCarriagewayWidths;
        public float[] RightCarriagewayWidths;
        public float[] DividerWidths;
        public float[] DividerHeights;
        public byte[] SectorIds;
        public bool[] IsFlyoverFlags;
        public float TotalLength;

        [Header("Adaptive Traffic Lane Offset Ratios")]
        [Tooltip("Legacy fallback fractions of RoadWidthMeters when per-carriageway arrays are absent.")]
        public float[] LaneOffsetRatios = new float[] { LeftSlowRatio, RightFastRatio };

        public int SampleCount => Positions != null ? Positions.Length : 0;
        public int LaneCount => HasVariableCarriagewayData ? 4 : (LaneOffsetRatios != null ? LaneOffsetRatios.Length : 0);

        private bool HasVariableCarriagewayData =>
            LeftCarriagewayWidths != null && RightCarriagewayWidths != null && DividerWidths != null &&
            Positions != null && LeftCarriagewayWidths.Length == Positions.Length &&
            RightCarriagewayWidths.Length == Positions.Length && DividerWidths.Length == Positions.Length;

        public bool IsSampleFlyover(int sampleIndex)
        {
            if (IsFlyoverFlags != null && sampleIndex >= 0 && sampleIndex < IsFlyoverFlags.Length)
            {
                return IsFlyoverFlags[sampleIndex];
            }

            if (Positions != null && sampleIndex >= 0 && sampleIndex < Positions.Length)
            {
                return Positions[sampleIndex].y > 0.25f;
            }

            return false;
        }

        public void SetBakedData(
            Vector3[] positions,
            Vector3[] tangents,
            Vector3[] rightVectors,
            float[] roadWidths,
            byte[] sectorIds,
            float totalLength,
            float[] laneOffsetRatios = null,
            float[] leftCarriagewayWidths = null,
            float[] rightCarriagewayWidths = null,
            float[] dividerWidths = null,
            float[] dividerHeights = null,
            bool[] isFlyoverFlags = null)
        {
            Positions = positions;
            Tangents = tangents;
            RightVectors = rightVectors;
            RoadWidths = roadWidths;
            SectorIds = sectorIds;
            TotalLength = totalLength;
            LaneOffsetRatios = (laneOffsetRatios != null && laneOffsetRatios.Length > 0)
                ? laneOffsetRatios
                : new float[] { LeftSlowRatio, RightFastRatio };

            int count = positions != null ? positions.Length : 0;
            if (leftCarriagewayWidths != null && rightCarriagewayWidths != null && dividerWidths != null &&
                leftCarriagewayWidths.Length == count && rightCarriagewayWidths.Length == count && dividerWidths.Length == count)
            {
                LeftCarriagewayWidths = leftCarriagewayWidths;
                RightCarriagewayWidths = rightCarriagewayWidths;
                DividerWidths = dividerWidths;
                DividerHeights = (dividerHeights != null && dividerHeights.Length == count)
                    ? dividerHeights
                    : new float[count];
            }
            else if (roadWidths != null && roadWidths.Length == count)
            {
                LeftCarriagewayWidths = new float[count];
                RightCarriagewayWidths = new float[count];
                DividerWidths = new float[count];
                DividerHeights = new float[count];
                for (int i = 0; i < count; i++)
                {
                    float w = roadWidths[i];
                    float half = w * 0.5f;
                    LeftCarriagewayWidths[i] = half;
                    RightCarriagewayWidths[i] = half;
                    DividerWidths[i] = 0f;
                    DividerHeights[i] = 0f;
                }
            }
            else
            {
                LeftCarriagewayWidths = null;
                RightCarriagewayWidths = null;
                DividerWidths = null;
                DividerHeights = null;
            }

            if (isFlyoverFlags != null && isFlyoverFlags.Length == count)
            {
                IsFlyoverFlags = isFlyoverFlags;
            }
            else if (positions != null && count > 0)
            {
                IsFlyoverFlags = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    IsFlyoverFlags[i] = positions[i].y > 0.25f;
                }
            }
            else
            {
                IsFlyoverFlags = null;
            }
        }

        /// <summary>
        /// Zero-GC O(1) lookup along the closed loop at distance dist (meters).
        /// </summary>
        public void EvaluateAtDistance(
            float dist,
            out Vector3 pos,
            out Vector3 tangent,
            out Vector3 right,
            out float width)
        {
            EvaluateCorridorAtDistance(dist, out pos, out tangent, out right, out float leftW, out float rightW, out float divW, out _);
            width = leftW + divW + rightW;
        }

        /// <summary>
        /// Zero-GC O(1) lookup returning asymmetric left/right carriageway widths and divider dimensions.
        /// </summary>
        public void EvaluateCorridorAtDistance(
            float dist,
            out Vector3 pos,
            out Vector3 tangent,
            out Vector3 right,
            out float leftCarriagewayWidth,
            out float rightCarriagewayWidth,
            out float dividerWidth,
            out float dividerHeight)
        {
            if (Positions == null || Positions.Length == 0 || TotalLength <= 0.0001f)
            {
                pos = Vector3.zero;
                tangent = Vector3.forward;
                right = Vector3.right;
                leftCarriagewayWidth = 6f;
                rightCarriagewayWidth = 6f;
                dividerWidth = 0f;
                dividerHeight = 0f;
                return;
            }

            int count = Positions.Length;
            bool hasVar = HasVariableCarriagewayData;
            bool hasDivH = DividerHeights != null && DividerHeights.Length == count;

            if (count == 1)
            {
                pos = Positions[0];
                tangent = (Tangents != null && Tangents.Length > 0) ? Tangents[0] : Vector3.forward;
                right = (RightVectors != null && RightVectors.Length > 0) ? RightVectors[0] : Vector3.right;
                if (hasVar)
                {
                    leftCarriagewayWidth = LeftCarriagewayWidths[0];
                    rightCarriagewayWidth = RightCarriagewayWidths[0];
                    dividerWidth = DividerWidths[0];
                    dividerHeight = hasDivH ? DividerHeights[0] : 0f;
                }
                else
                {
                    float w = (RoadWidths != null && RoadWidths.Length > 0) ? RoadWidths[0] : 12f;
                    leftCarriagewayWidth = w * 0.5f;
                    rightCarriagewayWidth = w * 0.5f;
                    dividerWidth = 0f;
                    dividerHeight = 0f;
                }
                return;
            }

            GetInterpolationIndices(dist, count, out int idx0, out int idx1, out float t);

            pos = Vector3.LerpUnclamped(Positions[idx0], Positions[idx1], t);

            Vector3 t0 = Tangents[idx0];
            Vector3 t1 = Tangents[idx1];
            tangent = Vector3.LerpUnclamped(t0, t1, t);
            if (tangent.sqrMagnitude > 0.00001f)
            {
                tangent.Normalize();
            }
            else
            {
                tangent = t0.sqrMagnitude > 0.00001f ? t0.normalized : Vector3.forward;
            }

            Vector3 r0 = RightVectors[idx0];
            Vector3 r1 = RightVectors[idx1];
            right = Vector3.LerpUnclamped(r0, r1, t);
            if (right.sqrMagnitude > 0.00001f)
            {
                right.Normalize();
            }
            else
            {
                right = Vector3.Cross(Vector3.up, tangent);
                if (right.sqrMagnitude > 0.00001f) right.Normalize();
                else right = Vector3.right;
            }

            if (hasVar)
            {
                leftCarriagewayWidth = Mathf.LerpUnclamped(LeftCarriagewayWidths[idx0], LeftCarriagewayWidths[idx1], t);
                rightCarriagewayWidth = Mathf.LerpUnclamped(RightCarriagewayWidths[idx0], RightCarriagewayWidths[idx1], t);
                dividerWidth = Mathf.LerpUnclamped(DividerWidths[idx0], DividerWidths[idx1], t);
                dividerHeight = hasDivH ? Mathf.LerpUnclamped(DividerHeights[idx0], DividerHeights[idx1], t) : 0f;
                if (dividerWidth <= 0.1f)
                {
                    dividerWidth = 0f;
                    dividerHeight = 0f;
                }
            }
            else
            {
                float w = Mathf.LerpUnclamped(RoadWidths[idx0], RoadWidths[idx1], t);
                leftCarriagewayWidth = w * 0.5f;
                rightCarriagewayWidth = w * 0.5f;
                dividerWidth = 0f;
                dividerHeight = 0f;
            }
        }

        /// <summary>
        /// Zero-GC O(1) adaptive 4-lane evaluation clear of variable center divider widths:
        /// Lane 0: Left Outer Slow  | Lane 1: Left Inner Fast
        /// Lane 2: Right Inner Oncoming | Lane 3: Right Outer Oncoming
        /// </summary>
        public void EvaluateTrafficLane(float dist, int laneIndex, out Vector3 pos, out Vector3 forward)
        {
            EvaluateCorridorAtDistance(
                dist,
                out Vector3 centerPos,
                out Vector3 tangent,
                out Vector3 right,
                out float leftW,
                out float rightW,
                out float divW,
                out _);

            float lateralOffset;
            if (HasVariableCarriagewayData)
            {
                float halfDiv = divW * 0.5f;
                switch (laneIndex)
                {
                    case 0:
                        lateralOffset = -(halfDiv + leftW * OuterLaneCarriagewayFraction);
                        break;
                    case 1:
                        lateralOffset = -(halfDiv + leftW * InnerLaneCarriagewayFraction);
                        break;
                    case 2:
                        lateralOffset = +(halfDiv + rightW * InnerLaneCarriagewayFraction);
                        break;
                    default:
                        lateralOffset = +(halfDiv + rightW * OuterLaneCarriagewayFraction);
                        break;
                }
            }
            else
            {
                float totalW = leftW + divW + rightW;
                lateralOffset = totalW * GetLaneOffsetRatio(laneIndex);
            }

            pos = centerPos + right * lateralOffset;
            forward = tangent;
        }

        public byte EvaluateSectorAtDistance(float dist)
        {
            if (SectorIds == null || SectorIds.Length == 0 || TotalLength <= 0.0001f)
            {
                return 0;
            }

            float wrapped = Mathf.Repeat(dist, TotalLength);
            int idx = Mathf.Clamp(Mathf.FloorToInt(wrapped / SampleIntervalMeters), 0, SectorIds.Length - 1);
            return SectorIds[idx];
        }

        public float GetLaneOffsetRatio(int laneIndex)
        {
            if (LaneOffsetRatios == null || LaneOffsetRatios.Length == 0)
            {
                return laneIndex <= 0 ? LeftSlowRatio : RightFastRatio;
            }

            if (laneIndex < 0) return LaneOffsetRatios[0];
            if (laneIndex >= LaneOffsetRatios.Length) return LaneOffsetRatios[LaneOffsetRatios.Length - 1];
            return LaneOffsetRatios[laneIndex];
        }

        private void GetInterpolationIndices(float dist, int count, out int idx0, out int idx1, out float t)
        {
            float wrapped = Mathf.Repeat(dist, TotalLength);
            int lastIdx = count - 1;
            idx0 = Mathf.FloorToInt(wrapped / SampleIntervalMeters);

            if (idx0 >= lastIdx)
            {
                idx0 = lastIdx;
                idx1 = 0;
                float remaining = TotalLength - lastIdx * SampleIntervalMeters;
                t = remaining > 0.0001f ? Mathf.Clamp01((wrapped - lastIdx * SampleIntervalMeters) / remaining) : 0f;
            }
            else
            {
                idx1 = idx0 + 1;
                t = Mathf.Clamp01((wrapped - idx0 * SampleIntervalMeters) / SampleIntervalMeters);
            }
        }
    }
}
