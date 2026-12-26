using System;
using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Control point along the normalized closed spline [0..1] defining asymmetric carriageway widths,
    /// center divider dimensions (0 = open chowk/crossing), and flyover elevation.
    /// </summary>
    [Serializable]
    public struct RoadProfileNode
    {
        [Range(0f, 1f)] public float NormalizedT;
        [Min(3.0f)] public float LeftCarriagewayWidth;
        [Min(3.0f)] public float RightCarriagewayWidth;
        [Min(0f)] public float DividerWidth;
        [Min(0f)] public float DividerHeight;
        [Min(0f)] public float ElevationMeters;
        public bool IsFlyover;

        public RoadProfileNode(
            float normalizedT,
            float leftCarriagewayWidth = 8.5f,
            float rightCarriagewayWidth = 8.5f,
            float dividerWidth = 0.5f,
            float dividerHeight = 0.35f,
            float elevationMeters = 0f,
            bool isFlyover = false)
        {
            NormalizedT = Mathf.Clamp01(normalizedT);
            LeftCarriagewayWidth = Mathf.Max(3.0f, leftCarriagewayWidth);
            RightCarriagewayWidth = Mathf.Max(3.0f, rightCarriagewayWidth);
            DividerWidth = Mathf.Max(0f, dividerWidth);
            DividerHeight = DividerWidth <= 0.05f ? 0f : Mathf.Max(0f, dividerHeight);
            ElevationMeters = Mathf.Max(0f, elevationMeters);
            IsFlyover = isFlyover;
        }

        public float TotalWidth => LeftCarriagewayWidth + DividerWidth + RightCarriagewayWidth;
    }

    /// <summary>
    /// Configurable public square (Chowk) along the Kalyan circuit featuring a 360-degree drivable circular plaza,
    /// central island monument, and perimeter road-arm cutouts.
    /// </summary>
    [Serializable]
    public struct ChowkConfig
    {
        public string Name;
        public string LinkedLandmarkName;
        [Range(0f, 1f)] public float NormalizedT;
        public double Latitude;
        public double Longitude;
        [Min(8.0f)] public float PlazaRadiusMeters;
        [Min(1.5f)] public float IslandRadiusMeters;

        public ChowkConfig(
            string name,
            string linkedLandmarkName,
            float normalizedT,
            double latitude,
            double longitude,
            float plazaRadiusMeters = 17.0f,
            float islandRadiusMeters = 4.5f)
        {
            Name = name;
            LinkedLandmarkName = linkedLandmarkName;
            NormalizedT = Mathf.Clamp01(normalizedT);
            Latitude = latitude;
            Longitude = longitude;
            PlazaRadiusMeters = Mathf.Max(8.0f, plazaRadiusMeters);
            IslandRadiusMeters = Mathf.Clamp(islandRadiusMeters, 1.5f, PlazaRadiusMeters - 3.0f);
        }
    }

    /// <summary>
    /// Inspector-tunable geometry for the Durgadi Circle 5-arm arterial junction,
    /// tapered splitter medians, curved sidewalk fillets, West-NW slip-lane,
    /// western mini-roundabout loop, and narrow SE side road.
    /// </summary>
    [Serializable]
    public struct DurgadiRoadLayoutConfig
    {
        [Min(50f)] public float DisableOsmSubRoadsRadiusMeters;
        [Min(30f)] public float NonRaceArmLengthMeters;
        [Min(1.5f)] public float SplitterNoseOffsetMeters;
        [Min(4.0f)] public float TaperLengthMeters;
        [Min(24.0f)] public float FilletHandoverRadiusMeters;

        [Header("Non-Race Arterial Arms (Bearings Deg, CW from North +Z)")]
        [Range(0f, 360f)] public float WestArmBearingDeg;
        [Range(0f, 360f)] public float NorthWestArmBearingDeg;
        [Range(0f, 360f)] public float NorthEastArmBearingDeg;

        [Header("Divided Arterial Widths (Meters)")]
        [Min(4.0f)] public float ArterialCarriagewayWidth;
        [Min(1.0f)] public float ArterialMedianWidth;

        [Header("West-NW Slip-Lane, Mini-Roundabout & SE Side Road")]
        [Min(3.0f)] public float SlipLaneWidthMeters;
        [Min(28.0f)] public float SlipLaneWestMergeDistMeters;
        [Min(22.0f)] public float SlipLaneNorthWestMergeDistMeters;
        [Min(28.0f)] public float MiniRoundaboutDistMeters;
        [Range(0f, 360f)] public float MiniRoundaboutBearingDeg;
        [Min(2.0f)] public float MiniRoundaboutIslandRadiusMeters;
        [Min(3.5f)] public float MiniRoundaboutRingWidthMeters;
        [Min(4.0f)] public float SouthEastSideRoadWidthMeters;
        [Min(30.0f)] public float SouthEastSideRoadLengthMeters;
        [Min(24.0f)] public float SouthEastSideRoadAttachDistMeters;
        [Range(0f, 360f)] public float SouthEastSideRoadBearingDeg;

        public static DurgadiRoadLayoutConfig CreateDefault()
        {
            return new DurgadiRoadLayoutConfig
            {
                DisableOsmSubRoadsRadiusMeters = 185.0f,
                NonRaceArmLengthMeters = 200.0f,
                SplitterNoseOffsetMeters = 3.5f,
                TaperLengthMeters = 7.5f,
                FilletHandoverRadiusMeters = 40.0f,
                WestArmBearingDeg = 262.0f,
                NorthWestArmBearingDeg = 325.0f,
                NorthEastArmBearingDeg = 35.0f,
                ArterialCarriagewayWidth = 8.0f,
                ArterialMedianWidth = 2.5f,
                SlipLaneWidthMeters = 6.2f,
                SlipLaneWestMergeDistMeters = 68.0f,
                SlipLaneNorthWestMergeDistMeters = 38.0f,
                MiniRoundaboutDistMeters = 64.0f,
                MiniRoundaboutBearingDeg = 296.0f,
                MiniRoundaboutIslandRadiusMeters = 4.6f,
                MiniRoundaboutRingWidthMeters = 5.4f,
                SouthEastSideRoadWidthMeters = 7.2f,
                SouthEastSideRoadLengthMeters = 175.0f,
                SouthEastSideRoadAttachDistMeters = 36.0f,
                SouthEastSideRoadBearingDeg = 160.0f
            };
        }
    }

    /// <summary>
    /// Normalized spline corridor profile for the 4+ km real-data Kalyan West loop:
    /// maps normalized loop progress t in [0..1] to variable 4-lane carriageway widths,
    /// center divider widths/heights, open chowk gaps, flyover elevation, and sector IDs.
    /// </summary>
    [CreateAssetMenu(fileName = "TrackCorridorConfig", menuName = "Kalyan Rush/Track Corridor Config", order = 13)]
    public sealed class TrackCorridorConfigSO : ScriptableObject
    {
        public const double DefaultOriginLatitude = 19.2467168;
        public const double DefaultOriginLongitude = 73.1201399;

        [Header("GPS Origin & 1:1 OSM Scale")]
        public double OriginLatitude = DefaultOriginLatitude;
        public double OriginLongitude = DefaultOriginLongitude;
        [Min(0.1f)]
        public float TrackScale = 1.0f;

        [Header("Variable 4-Lane Profile Nodes (t in [0..1])")]
        public List<RoadProfileNode> Nodes = new List<RoadProfileNode>();

        [Header("Open Public Squares (Chowks)")]
        public List<ChowkConfig> Chowks = new List<ChowkConfig>();

        [Header("Durgadi Circle 5-Arm Road Network Layout")]
        public DurgadiRoadLayoutConfig DurgadiLayout = DurgadiRoadLayoutConfig.CreateDefault();

        [Header("Legacy Sector Boundaries & Fallback Parameters")]
        [Range(0f, 1f)] public float Sector1EndT = 0.34f;
        [Range(0f, 1f)] public float NarrowStartT = 0.39f;
        [Range(0f, 1f)] public float NarrowEndT = 0.60f;
        [Range(0f, 1f)] public float Sector2EndT = 0.63f;
        [Range(0f, 1f)] public float FlyoverEndT = 0.96f;

        public float Sector1WidthMeters = 21.5f;
        public float Sector2NarrowWidthMeters = 14.5f;
        public float FlyoverApproachWidthMeters = 18.0f;

        [Header("Flyover Elevation Profile (Fallback)")]
        [Range(0f, 1f)] public float FlyoverClimbStartT = 0.66f;
        [Range(0f, 1f)] public float FlyoverDeckStartT = 0.73f;
        [Range(0f, 1f)] public float FlyoverDeckEndT = 0.88f;
        [Range(0f, 1f)] public float FlyoverDescentEndT = 0.95f;
        public float FlyoverElevationMeters = 8.5f;
        public float PierSpacingMeters = 25.0f;

        [Header("Corridor & Checkpoints")]
        public float CorridorRadiusMeters = 65.0f;
        public float SidewalkMarginMeters = 2.8f;
        [Min(4)] public int CheckpointCount = 20;

        private void Reset()
        {
            ResetToDefaultKalyanCorridor();
        }

        private void OnValidate()
        {
            if (Nodes != null && Nodes.Count > 0)
            {
                SortAndSanitizeNodes();
            }

            if (Chowks != null && Chowks.Count > 0)
            {
                SanitizeChowks();
            }

            SanitizeDurgadiLayout();
        }

        public void SanitizeDurgadiLayout()
        {
            if (DurgadiLayout.DisableOsmSubRoadsRadiusMeters < 10f ||
                DurgadiLayout.NonRaceArmLengthMeters < 10f ||
                DurgadiLayout.ArterialCarriagewayWidth < 1f)
            {
                DurgadiLayout = DurgadiRoadLayoutConfig.CreateDefault();
            }

            DurgadiLayout.DisableOsmSubRoadsRadiusMeters = Mathf.Max(50f, DurgadiLayout.DisableOsmSubRoadsRadiusMeters);
            DurgadiLayout.NonRaceArmLengthMeters = Mathf.Max(30f, DurgadiLayout.NonRaceArmLengthMeters);
            DurgadiLayout.SplitterNoseOffsetMeters = Mathf.Max(1.5f, DurgadiLayout.SplitterNoseOffsetMeters);
            DurgadiLayout.TaperLengthMeters = Mathf.Max(4.0f, DurgadiLayout.TaperLengthMeters);
            DurgadiLayout.FilletHandoverRadiusMeters = Mathf.Max(24.0f, DurgadiLayout.FilletHandoverRadiusMeters);
            DurgadiLayout.ArterialCarriagewayWidth = Mathf.Max(4.0f, DurgadiLayout.ArterialCarriagewayWidth);
            DurgadiLayout.ArterialMedianWidth = Mathf.Max(1.0f, DurgadiLayout.ArterialMedianWidth);
            DurgadiLayout.SlipLaneWidthMeters = Mathf.Max(3.0f, DurgadiLayout.SlipLaneWidthMeters);
            DurgadiLayout.MiniRoundaboutIslandRadiusMeters = Mathf.Max(2.0f, DurgadiLayout.MiniRoundaboutIslandRadiusMeters);
            DurgadiLayout.MiniRoundaboutRingWidthMeters = Mathf.Max(3.5f, DurgadiLayout.MiniRoundaboutRingWidthMeters);
            DurgadiLayout.SouthEastSideRoadWidthMeters = Mathf.Max(4.0f, DurgadiLayout.SouthEastSideRoadWidthMeters);
            DurgadiLayout.SouthEastSideRoadLengthMeters = Mathf.Max(30.0f, DurgadiLayout.SouthEastSideRoadLengthMeters);
        }

        public void ResetToDefaultKalyanCorridor()
        {
            OriginLatitude = DefaultOriginLatitude;
            OriginLongitude = DefaultOriginLongitude;
            TrackScale = 1.0f;

            Sector1EndT = 0.34f;
            NarrowStartT = 0.39f;
            NarrowEndT = 0.60f;
            Sector2EndT = 0.63f;
            FlyoverEndT = 0.96f;

            Sector1WidthMeters = 21.5f;
            Sector2NarrowWidthMeters = 14.5f;
            FlyoverApproachWidthMeters = 18.0f;

            FlyoverClimbStartT = 0.66f;
            FlyoverDeckStartT = 0.73f;
            FlyoverDeckEndT = 0.88f;
            FlyoverDescentEndT = 0.95f;
            FlyoverElevationMeters = 8.5f;
            PierSpacingMeters = 25.0f;

            CorridorRadiusMeters = 65.0f;
            SidewalkMarginMeters = 2.8f;
            CheckpointCount = 20;

            PopulateDefaultKalyanNodes();
            PopulateDefaultKalyanChowks();
            DurgadiLayout = DurgadiRoadLayoutConfig.CreateDefault();
        }

        public void PopulateDefaultKalyanChowks()
        {
            if (Chowks == null) Chowks = new List<ChowkConfig>(8);
            Chowks.Clear();

            Chowks.Add(new ChowkConfig("Durgadi Circle", "CHHATRAPATI SHIVAJI MAHARAJ STATUE", 0.000f, 19.246719, 73.120161, 19.0f, 5.5f));
            Chowks.Add(new ChowkConfig("Lal Chowki", "LAL CHOWKI", 0.079f, 19.246440, 73.123360, 16.0f, 4.0f));
            Chowks.Add(new ChowkConfig("Sahajanand Chowk (Ahilyabai Chowk)", "SAHAJANAND CHOWK (AHILYABAI CHOWK)", 0.251f, 19.243720, 73.129440, 17.0f, 4.5f));
            Chowks.Add(new ChowkConfig("Shivaji Maharaj Chowk", "SHIVAJI MAHARAJ CHOWK CLOCK TOWER", 0.351f, 19.239959, 73.129212, 18.0f, 5.0f));
            Chowks.Add(new ChowkConfig("Bail Bazar Chowk", "BAILBAZAR CHOWK STATUE", 0.464f, 19.237334, 73.125567, 16.0f, 4.5f));

            SanitizeChowks();
        }

        public void SanitizeChowks()
        {
            if (Chowks == null) return;
            for (int i = 0; i < Chowks.Count; i++)
            {
                ChowkConfig c = Chowks[i];
                c.NormalizedT = Mathf.Clamp01(c.NormalizedT);
                c.PlazaRadiusMeters = Mathf.Max(8.0f, c.PlazaRadiusMeters);
                c.IslandRadiusMeters = Mathf.Clamp(c.IslandRadiusMeters, 1.5f, c.PlazaRadiusMeters - 3.0f);
                Chowks[i] = c;
            }
        }

        public void PopulateDefaultKalyanNodes()
        {
            if (Nodes == null) Nodes = new List<RoadProfileNode>(24);
            Nodes.Clear();

            // Durgadi Circle -> Durgadi Fort Boulevard (21.5m -> 24.0m wide with 2.5m planter median)
            Nodes.Add(new RoadProfileNode(0.000f, 9.50f, 9.50f, 2.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.060f, 10.75f, 10.75f, 2.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.112f, 9.50f, 9.50f, 2.50f, 0.35f, 0.0f, false));

            // Lal Chowki (Open Chowk: 0m divider gap)
            Nodes.Add(new RoadProfileNode(0.120f, 10.50f, 10.50f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.142f, 10.50f, 10.50f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.152f, 9.25f, 9.25f, 2.50f, 0.35f, 0.0f, false));

            // Agra Road (20.5m wide with 2.5m median)
            Nodes.Add(new RoadProfileNode(0.245f, 9.00f, 9.00f, 2.50f, 0.35f, 0.0f, false));

            // Sahajanand Chowk (Open Chowk: 0m divider gap)
            Nodes.Add(new RoadProfileNode(0.258f, 10.00f, 10.00f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.280f, 10.00f, 10.00f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.292f, 8.50f, 8.50f, 2.50f, 0.35f, 0.0f, false));

            // Transition into Bail Bazar / Sarvoday Mall / APMC Market (tighter 14.5m-16.0m with 0.5m thin divider)
            Nodes.Add(new RoadProfileNode(0.340f, 8.25f, 8.25f, 1.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.390f, 7.00f, 7.00f, 0.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.450f, 7.75f, 7.75f, 0.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.560f, 7.00f, 7.00f, 0.50f, 0.35f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.594f, 7.50f, 7.50f, 0.50f, 0.35f, 0.0f, false));

            // Shivaji Maharaj Chowk Clock Tower (Open Chowk: 0m divider gap)
            Nodes.Add(new RoadProfileNode(0.602f, 8.50f, 8.50f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.622f, 8.50f, 8.50f, 0.00f, 0.00f, 0.0f, false));
            Nodes.Add(new RoadProfileNode(0.632f, 8.60f, 8.60f, 0.80f, 0.55f, 0.0f, false));

            // Kalyan Flyover Climb -> Deck -> Descent (18.0m wide with 0.8m x 0.85m concrete jersey barrier)
            Nodes.Add(new RoadProfileNode(0.660f, 8.60f, 8.60f, 0.80f, 0.85f, 0.0f, true));
            Nodes.Add(new RoadProfileNode(0.730f, 8.60f, 8.60f, 0.80f, 0.85f, 8.5f, true));
            Nodes.Add(new RoadProfileNode(0.880f, 8.60f, 8.60f, 0.80f, 0.85f, 8.5f, true));
            Nodes.Add(new RoadProfileNode(0.950f, 8.60f, 8.60f, 0.80f, 0.85f, 0.0f, true));

            // Approach back into Durgadi Circle
            Nodes.Add(new RoadProfileNode(0.968f, 9.25f, 9.25f, 2.00f, 0.35f, 0.0f, false));

            SortAndSanitizeNodes();
        }

        public void SortAndSanitizeNodes()
        {
            if (Nodes == null) return;
            for (int i = 0; i < Nodes.Count; i++)
            {
                RoadProfileNode n = Nodes[i];
                n.NormalizedT = Mathf.Clamp01(n.NormalizedT);
                n.LeftCarriagewayWidth = Mathf.Max(3.0f, n.LeftCarriagewayWidth);
                n.RightCarriagewayWidth = Mathf.Max(3.0f, n.RightCarriagewayWidth);
                n.DividerWidth = Mathf.Max(0f, n.DividerWidth);
                n.DividerHeight = n.DividerWidth <= 0.05f ? 0f : Mathf.Max(0f, n.DividerHeight);
                n.ElevationMeters = Mathf.Max(0f, n.ElevationMeters);
                Nodes[i] = n;
            }

            Nodes.Sort((a, b) => a.NormalizedT.CompareTo(b.NormalizedT));
        }

        public void EvaluateProfileAtT(
            float normalizedT,
            out float leftCarriagewayWidth,
            out float rightCarriagewayWidth,
            out float dividerWidth,
            out float dividerHeight,
            out float elevationMeters,
            out bool isFlyover)
        {
            float t = Mathf.Repeat(normalizedT, 1f);
            if (Nodes == null || Nodes.Count == 0)
            {
                float fallbackW = EvaluateLegacyWidthAtT(t);
                dividerWidth = fallbackW >= 12.5f ? 0.5f : 0f;
                dividerHeight = dividerWidth > 0.1f ? 0.35f : 0f;
                float side = (fallbackW - dividerWidth) * 0.5f;
                leftCarriagewayWidth = side;
                rightCarriagewayWidth = side;
                elevationMeters = EvaluateLegacyElevationAtT(t);
                isFlyover = elevationMeters > 0.1f;
                return;
            }

            if (Nodes.Count == 1)
            {
                RoadProfileNode only = Nodes[0];
                leftCarriagewayWidth = only.LeftCarriagewayWidth;
                rightCarriagewayWidth = only.RightCarriagewayWidth;
                dividerWidth = only.DividerWidth;
                dividerHeight = dividerWidth <= 0.1f ? 0f : only.DividerHeight;
                elevationMeters = only.ElevationMeters;
                isFlyover = only.IsFlyover;
                return;
            }

            int count = Nodes.Count;
            RoadProfileNode a;
            RoadProfileNode b;
            float span;
            float localT;

            int upper = -1;
            for (int i = 0; i < count; i++)
            {
                if (Nodes[i].NormalizedT >= t)
                {
                    upper = i;
                    break;
                }
            }

            if (upper == -1)
            {
                // Wrap from last node across t = 1.0 to Nodes[0]
                a = Nodes[count - 1];
                b = Nodes[0];
                span = (1f - a.NormalizedT) + b.NormalizedT;
                localT = t - a.NormalizedT;
            }
            else if (upper == 0)
            {
                // Wrap from last node to Nodes[0] before Nodes[0].NormalizedT
                a = Nodes[count - 1];
                b = Nodes[0];
                span = (1f - a.NormalizedT) + b.NormalizedT;
                localT = (1f - a.NormalizedT) + t;
            }
            else
            {
                a = Nodes[upper - 1];
                b = Nodes[upper];
                span = b.NormalizedT - a.NormalizedT;
                localT = t - a.NormalizedT;
            }

            float u = span > 0.0001f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(localT / span)) : 0f;

            leftCarriagewayWidth = Mathf.Lerp(a.LeftCarriagewayWidth, b.LeftCarriagewayWidth, u);
            rightCarriagewayWidth = Mathf.Lerp(a.RightCarriagewayWidth, b.RightCarriagewayWidth, u);
            dividerWidth = Mathf.Lerp(a.DividerWidth, b.DividerWidth, u);
            dividerHeight = Mathf.Lerp(a.DividerHeight, b.DividerHeight, u);
            elevationMeters = Mathf.Lerp(a.ElevationMeters, b.ElevationMeters, u);
            isFlyover = (a.IsFlyover && b.IsFlyover) || elevationMeters > 0.25f;

            // Crisp open chowk step-down whenever DividerWidth <= 0.1m
            if (dividerWidth <= 0.1f)
            {
                dividerWidth = 0f;
                dividerHeight = 0f;
            }
        }

        public float EvaluateWidthAtT(float normalizedT)
        {
            EvaluateProfileAtT(normalizedT, out float leftW, out float rightW, out float divW, out _, out _, out _);
            return leftW + divW + rightW;
        }

        public float EvaluateElevationAtT(float normalizedT)
        {
            EvaluateProfileAtT(normalizedT, out _, out _, out _, out _, out float elev, out _);
            return elev;
        }

        public byte EvaluateSectorAtT(float normalizedT)
        {
            float t = Mathf.Repeat(normalizedT, 1f);
            if (t < Sector1EndT) return 0;
            if (t < Sector2EndT) return 1;
            if (t < FlyoverEndT) return 2;
            return 3;
        }

        private float EvaluateLegacyWidthAtT(float t)
        {
            if (t < Sector1EndT) return Sector1WidthMeters;
            if (t < NarrowStartT) return Mathf.Lerp(Sector1WidthMeters, Sector2NarrowWidthMeters, SmoothFactor(t, Sector1EndT, NarrowStartT));
            if (t < NarrowEndT) return Sector2NarrowWidthMeters;
            if (t < Sector2EndT) return Mathf.Lerp(Sector2NarrowWidthMeters, FlyoverApproachWidthMeters, SmoothFactor(t, NarrowEndT, Sector2EndT));
            if (t > 0.985f) return Mathf.Lerp(FlyoverApproachWidthMeters, Sector1WidthMeters, SmoothFactor(t, 0.985f, 1.0f));
            return FlyoverApproachWidthMeters;
        }

        private float EvaluateLegacyElevationAtT(float t)
        {
            if (t < FlyoverClimbStartT || t >= FlyoverDescentEndT) return 0f;
            if (t < FlyoverDeckStartT) return Mathf.Lerp(0f, FlyoverElevationMeters, SmoothFactor(t, FlyoverClimbStartT, FlyoverDeckStartT));
            if (t <= FlyoverDeckEndT) return FlyoverElevationMeters;
            return Mathf.Lerp(FlyoverElevationMeters, 0f, SmoothFactor(t, FlyoverDeckEndT, FlyoverDescentEndT));
        }

        private static float SmoothFactor(float t, float startT, float endT)
        {
            float span = endT - startT;
            if (span <= 0.0001f) return 1f;
            return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - startT) / span));
        }
    }
}
