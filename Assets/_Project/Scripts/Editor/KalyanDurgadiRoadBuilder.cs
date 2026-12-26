using System;
using System.Collections.Generic;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Dedicated procedural generator for the Durgadi Circle 5-arm arterial junction,
    /// tapered green splitter medians, curved concrete sidewalk fillets, West-NW slip-lane,
    /// western mini-roundabout loop, narrow SE side road, exact-mouth crosswalks & barricades.
    /// </summary>
    public static partial class KalyanRoadAndChowkBuilder
    {
        private const float DurgadiRoadY = 0.002f;
        private const float DurgadiFlareY = -0.001f;
        private const float DurgadiCrosswalkY = 0.018f;
        private const float DurgadiSidewalkTopY = 0.22f;
        private const float DurgadiSidewalkBotY = -0.25f;
        private const float DurgadiMedianCurbTopY = 0.28f;
        private const float DurgadiMedianLawnY = 0.24f;
        private const float DurgadiMedianCurbBorder = 0.30f;
        private const float DurgadiSidewalkEndWidth = 3.15f;

        private struct DurgadiArmFrame
        {
            public string Name;
            public bool IsRaceArm;
            public float BearingDeg;
            public Vector2 OutDirXZ;
            public Vector2 RightXZ;
            public float LeftWidth;
            public float RightWidth;
            public float MedianWidth;
            public float TotalWidth;
            public float ArmLength;
        }

        private struct DurgadiSplineArmEndpoint
        {
            public float SplineDistAtRim;
            public float SplineDistAtHandover;
            public float SplineDistAtTaperEnd;
            public Vector2 CenterAtRimXZ;
            public Vector2 OutDirAtRimXZ;
            public float HalfWidthAtRim;
            public float DividerWidthAtTaperEnd;
            public List<Vector2> OuterLeftPoints;   // Relative to looking OUTWARD from Durgadi Center
            public List<Vector2> OuterRightPoints;  // Relative to looking OUTWARD from Durgadi Center
            public List<Vector2> NoseCenterPoints;
            public List<Vector2> NoseTangentPoints;
        }

        public static float GetDurgadiFilletClearRadius(TrackCorridorConfigSO config, List<ResolvedChowk> chowks)
        {
            if (chowks == null || chowks.Count == 0) return 20.0f;
            float baseR = chowks[0].PlazaRadius + ChowkFootpathClearMargin;
            if (config == null) return baseR;
            return Mathf.Max(baseR, config.DurgadiLayout.FilletHandoverRadiusMeters);
        }

        public static bool IsPointInsideAnyChowkOrDurgadiFillet(
            Vector2 ptXZ,
            List<ResolvedChowk> chowks,
            float extraRadius,
            float durgadiFilletClearR)
        {
            if (chowks == null) return false;
            for (int i = 0; i < chowks.Count; i++)
            {
                bool isDurgadi = i == 0 || chowks[i].Name.IndexOf("Durgadi", StringComparison.OrdinalIgnoreCase) >= 0;
                float r = isDurgadi
                    ? Mathf.Max(chowks[i].PlazaRadius + extraRadius, durgadiFilletClearR)
                    : chowks[i].PlazaRadius + extraRadius;
                if ((ptXZ - chowks[i].CenterXZ).sqrMagnitude <= r * r)
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsPointInsideDurgadiNonRaceArmOpening(
            Vector2 rimPtXZ,
            ResolvedChowk durgadi,
            DurgadiRoadLayoutConfig dCfg)
        {
            Vector2 rel = rimPtXZ - durgadi.CenterXZ;
            float halfW = dCfg.ArterialCarriagewayWidth + dCfg.ArterialMedianWidth * 0.5f - 0.75f;
            float[] bearings = { dCfg.WestArmBearingDeg, dCfg.NorthWestArmBearingDeg, dCfg.NorthEastArmBearingDeg };
            for (int i = 0; i < bearings.Length; i++)
            {
                Vector2 dir = BearingToDirXZ(bearings[i]);
                float along = Vector2.Dot(rel, dir);
                if (along <= 4.0f) continue;
                Vector2 right = new Vector2(dir.y, -dir.x);
                float lat = Mathf.Abs(Vector2.Dot(rel, right));
                if (lat <= halfW) return true;
            }
            return false;
        }

        public static bool TryComputeDurgadiSouthEastSideRoadMouth(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            ResolvedChowk durgadi,
            out SubRoadMouth seMouth)
        {
            seMouth = default;
            if (config == null || baked == null || baked.SampleCount < 10) return false;

            DurgadiRoadLayoutConfig dCfg = config.DurgadiLayout;
            float totalLen = baked.TotalLength;
            float attachDist = Mathf.Clamp(totalLen - dCfg.SouthEastSideRoadAttachDistMeters, totalLen * 0.85f, totalLen - durgadi.PlazaRadius - 4.0f);

            baked.EvaluateCorridorAtDistance(attachDist, out Vector3 center, out Vector3 tan, out Vector3 right, out _, out float rightW, out float divW, out _);
            Vector2 rightXZ = new Vector2(right.x, right.z);
            rightXZ = rightXZ.sqrMagnitude > 1e-5f ? rightXZ.normalized : Vector2.right;

            // Looking along baked spline heading NE toward Durgadi Circle, +right is South-East
            float outerExtent = divW * 0.5f + rightW;
            Vector2 mouthXZ = new Vector2(center.x, center.z) + rightXZ * outerExtent;
            Vector2 outDir = BearingToDirXZ(dCfg.SouthEastSideRoadBearingDeg);

            seMouth = new SubRoadMouth
            {
                MouthXZ = mouthXZ,
                OutwardDirXZ = outDir,
                RoadWidth = dCfg.SouthEastSideRoadWidthMeters,
                SplineDistance = attachDist,
                MainSide = 1,
                MainProjectedOpening = dCfg.SouthEastSideRoadWidthMeters + 2.8f,
                IsChowkMouth = false
            };
            return true;
        }

        public static List<SubRoadStubData> GetDurgadiRoadFootprintStubs(
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            ResolvedChowk durgadi)
        {
            List<SubRoadStubData> list = new List<SubRoadStubData>(8);
            if (config == null) return list;

            DurgadiRoadLayoutConfig dCfg = config.DurgadiLayout;
            Vector2 c = durgadi.CenterXZ;
            float armTotalW = dCfg.ArterialCarriagewayWidth * 2f + dCfg.ArterialMedianWidth + 5.5f;

            // West, NW, NE non-race corridor clearances
            float[] nonRaceBearings = { dCfg.WestArmBearingDeg, dCfg.NorthWestArmBearingDeg, dCfg.NorthEastArmBearingDeg };
            for (int i = 0; i < nonRaceBearings.Length; i++)
            {
                Vector2 dir = BearingToDirXZ(nonRaceBearings[i]);
                Vector2 p0 = c + dir * (durgadi.PlazaRadius * 0.8f);
                Vector2 p1 = c + dir * dCfg.NonRaceArmLengthMeters;
                list.Add(new SubRoadStubData
                {
                    Width = armTotalW,
                    Points3D = new List<Vector3> { new Vector3(p0.x, 0f, p0.y), new Vector3(p1.x, 0f, p1.y) }
                });
            }

            // Slip-lane + mini-roundabout envelope
            Vector2 slipW = c + BearingToDirXZ(dCfg.WestArmBearingDeg) * dCfg.SlipLaneWestMergeDistMeters;
            Vector2 slipNW = c + BearingToDirXZ(dCfg.NorthWestArmBearingDeg) * dCfg.SlipLaneNorthWestMergeDistMeters;
            list.Add(new SubRoadStubData
            {
                Width = dCfg.SlipLaneWidthMeters + 8.0f,
                Points3D = new List<Vector3> { new Vector3(slipW.x, 0f, slipW.y), new Vector3(slipNW.x, 0f, slipNW.y) }
            });

            Vector2 miniC = ComputeSafeMiniRoundaboutCenter(c, dCfg);
            float miniClearW = (dCfg.MiniRoundaboutIslandRadiusMeters + dCfg.MiniRoundaboutRingWidthMeters + 4.5f) * 2f;
            list.Add(new SubRoadStubData
            {
                Width = miniClearW,
                Points3D = new List<Vector3>
                {
                    new Vector3(miniC.x - 1.0f, 0f, miniC.y),
                    new Vector3(miniC.x + 1.0f, 0f, miniC.y)
                }
            });

            // SE side road centerline
            if (TryComputeDurgadiSouthEastSideRoadMouth(config, baked, durgadi, out SubRoadMouth seMouth))
            {
                List<Vector2> sePts = BuildSouthEastSideRoadCenterline(seMouth.MouthXZ, dCfg);
                List<Vector3> pts3 = new List<Vector3>(sePts.Count);
                for (int i = 0; i < sePts.Count; i++) pts3.Add(new Vector3(sePts[i].x, 0f, sePts[i].y));
                list.Add(new SubRoadStubData { Width = dCfg.SouthEastSideRoadWidthMeters + 5.0f, Points3D = pts3 });
            }

            return list;
        }

        public static void BuildDurgadiRoadLayout(
            Transform trackRoot,
            Transform wallsRoot,
            TrackCorridorConfigSO config,
            BakedSplineAsset baked,
            List<ResolvedChowk> chowks,
            Material roadAsphaltMat,
            Material curbMat,
            Material grassMat,
            Material miniIslandMat,
            Material crosswalkMat,
            Material barricadeHazardMat,
            Material chevronSignMat,
            Material stanchionMat)
        {
            if (config == null || baked == null || chowks == null || chowks.Count == 0) return;

            ResolvedChowk durgadi = chowks[0];
            DurgadiRoadLayoutConfig dCfg = config.DurgadiLayout;
            Vector2 C = durgadi.CenterXZ;
            float R = durgadi.PlazaRadius;

            int trackWallLayer = LayerMask.NameToLayer("TrackWall");
            if (trackWallLayer < 0) trackWallLayer = 0;

            Dictionary<Material, List<CombineInstance>> buckets = new Dictionary<Material, List<CombineInstance>>(8);
            List<Mesh> tempMeshes = new List<Mesh>(128);

            GameObject wallRoot = new GameObject("DurgadiRoadColliders");
            wallRoot.transform.SetParent(wallsRoot, false);
            wallRoot.isStatic = true;

            // 1. Sample exact East & SW Race Arm spline geometry from BakedSplineAsset
            DurgadiSplineArmEndpoint eastSpline = SampleRaceArmFromSpline(baked, C, R, dCfg, forwardFromStart: true);
            DurgadiSplineArmEndpoint swSpline = SampleRaceArmFromSpline(baked, C, R, dCfg, forwardFromStart: false);

            // 2. Build 5 Arm Specifications in Clockwise order: NE -> East -> SW -> West -> NW
            DurgadiArmFrame armNE = MakeNonRaceArm("NorthEast", dCfg.NorthEastArmBearingDeg, dCfg);
            DurgadiArmFrame armEast = MakeRaceArm("East", eastSpline.OutDirAtRimXZ, eastSpline.HalfWidthAtRim * 2f, dCfg);
            DurgadiArmFrame armSW = MakeRaceArm("SouthWest", swSpline.OutDirAtRimXZ, swSpline.HalfWidthAtRim * 2f, dCfg);
            DurgadiArmFrame armWest = MakeNonRaceArm("West", dCfg.WestArmBearingDeg, dCfg);
            DurgadiArmFrame armNW = MakeNonRaceArm("NorthWest", dCfg.NorthWestArmBearingDeg, dCfg);

            // 3. Emit Non-Race Divided Arms (West, NW, NE) with same dark charcoal asphalt + 2-lane carriageways + planted green median
            EmitDividedNonRaceArm(buckets, tempMeshes, C, R, dCfg, armWest, roadAsphaltMat, curbMat, grassMat);
            EmitDividedNonRaceArm(buckets, tempMeshes, C, R, dCfg, armNW, roadAsphaltMat, curbMat, grassMat);
            EmitDividedNonRaceArm(buckets, tempMeshes, C, R, dCfg, armNE, roadAsphaltMat, curbMat, grassMat);

            // 4. Emit Tapered Green Splitter Median Noses for East & SW Race Arms (r = NoseTip -> TaperEnd, meeting SolidDividers flush!)
            EmitRaceSplineSplitterNose(buckets, tempMeshes, wallRoot.transform, trackWallLayer, C, R, dCfg, eastSpline, curbMat, grassMat, "DurgadiEastMedianNoseCol");
            EmitRaceSplineSplitterNose(buckets, tempMeshes, wallRoot.transform, trackWallLayer, C, R, dCfg, swSpline, curbMat, grassMat, "DurgadiSwMedianNoseCol");

            // 5. Emit under-corner flare asphalt triangles strictly outside circle & arm edges (Y = -0.001m, zero Z-fighting)
            DurgadiArmFrame[] cwArms = { armNE, armEast, armSW, armWest, armNW };
            for (int i = 0; i < cwArms.Length; i++)
            {
                DurgadiArmFrame a = cwArms[i];
                DurgadiArmFrame b = cwArms[(i + 1) % cwArms.Length];
                EmitCornerFlareAsphaltPatch(buckets, tempMeshes, C, R, a, b, roadAsphaltMat);
            }

            // 6. Emit Narrow 2-Lane SE Side Road off SW Arm's SE curve + its mouth Crosswalk & Barricade
            List<Vector2> seCenterline = null;
            SubRoadMouth seMouth = default;
            bool hasSeSideRoad = TryComputeDurgadiSouthEastSideRoadMouth(config, baked, durgadi, out seMouth);
            if (hasSeSideRoad)
            {
                seCenterline = EmitSouthEastSideRoad(
                    buckets, tempMeshes, wallRoot.transform, trackWallLayer,
                    baked, dCfg, seMouth, roadAsphaltMat, crosswalkMat, barricadeHazardMat, chevronSignMat, stanchionMat);
            }

            // 7. Emit West-NW Triangular Slip-Lane + Western Mini-Roundabout Loop + Curved Concrete Sidewalk Islands
            Vector2 miniCenter = ComputeSafeMiniRoundaboutCenter(C, dCfg);
            EmitWestNorthWestSlipLaneAndMiniRoundabout(
                buckets, tempMeshes, C, R, dCfg, armWest, armNW, miniCenter,
                roadAsphaltMat, curbMat, miniIslandMat != null ? miniIslandMat : curbMat, crosswalkMat);

            // 8. Emit Smooth Curved Light-Grey Concrete Sidewalk Corner Fillets around Durgadi Circle
            //    (NE->East, East->SW_Upper, SW_Lower->SE_SideRoad, SW->West, NW->NE)
            EmitStandardCornerSidewalkFillet(
                buckets, tempMeshes, C, R,
                GetArmRightRimCurvePoint(C, R, armNE, +1), armNE.OutDirXZ, 46f,
                GetRaceArmEdgeCurve(eastSpline, isLeftRelativeToOutward: true),
                DurgadiSidewalkEndWidth, 6.2f, curbMat, flipSide: false);

            EmitEastToSouthWestAndSeFillets(
                buckets, tempMeshes, C, R, dCfg,
                eastSpline, swSpline, hasSeSideRoad, seMouth, seCenterline, curbMat);

            EmitStandardCornerSidewalkFillet(
                buckets, tempMeshes, C, R,
                GetRaceArmEdgeCurve(swSpline, isLeftRelativeToOutward: false),
                GetArmLeftRimCurvePoint(C, R, armWest), armWest.OutDirXZ, 48f,
                DurgadiSidewalkEndWidth, 6.4f, curbMat);

            EmitStandardCornerSidewalkFillet(
                buckets, tempMeshes, C, R,
                GetArmRightRimCurvePoint(C, R, armNW, +1), armNW.OutDirXZ, 46f,
                GetArmLeftRimCurvePoint(C, R, armNE), armNE.OutDirXZ, 46f,
                DurgadiSidewalkEndWidth, 6.5f, curbMat);

            // 9. Emit Zebra Crosswalks on ALL 5 Radiating Arms (Y = +0.018m, ZERO colliders)
            EmitArmCrosswalk(buckets, tempMeshes, C, R + 1.25f, armEast.OutDirXZ, armEast.TotalWidth * 0.94f, crosswalkMat);
            EmitArmCrosswalk(buckets, tempMeshes, C, R + 1.25f, armSW.OutDirXZ, armSW.TotalWidth * 0.94f, crosswalkMat);
            EmitArmCrosswalk(buckets, tempMeshes, C, R + 1.25f, armWest.OutDirXZ, armWest.TotalWidth * 0.94f, crosswalkMat);
            EmitArmCrosswalk(buckets, tempMeshes, C, R + 1.25f, armNW.OutDirXZ, armNW.TotalWidth * 0.94f, crosswalkMat);
            EmitArmCrosswalk(buckets, tempMeshes, C, R + 1.25f, armNE.OutDirXZ, armNE.TotalWidth * 0.94f, crosswalkMat);

            // 10. Emit Exact-Mouth Barricades + Chevrons + TrackWall BoxColliders on West, NW, NE non-race arms
            DurgadiArmFrame[] barArms = { armWest, armNW, armNE };
            for (int i = 0; i < barArms.Length; i++)
            {
                DurgadiArmFrame arm = barArms[i];
                SubRoadMouth armMouth = new SubRoadMouth
                {
                    MouthXZ = C + arm.OutDirXZ * R,
                    OutwardDirXZ = arm.OutDirXZ,
                    RoadWidth = arm.TotalWidth,
                    IsChowkMouth = true
                };
                EmitMouthBarricadeVisualsAndCollider(
                    armMouth,
                    wallRoot.transform,
                    $"DurgadiBarricadeWall_{arm.Name}",
                    $"DurgadiBarricadeCheek_{arm.Name}",
                    trackWallLayer,
                    crosswalkMat,
                    barricadeHazardMat,
                    chevronSignMat,
                    stanchionMat,
                    buckets,
                    tempMeshes,
                    hasOwnerChowk: true,
                    ownerChowk: durgadi,
                    emitCrosswalk: false, // Already emitted at R + 1.25m above
                    crosswalkOffsetMeters: 1.25f,
                    barricadeOffsetMeters: 2.85f);
            }

            // 11. Combine all visual meshes by Material into ONE permanent .asset mesh + static GameObject
            FinalizeDurgadiCombinedAsset(trackRoot, buckets, tempMeshes);
        }

        // =========================================================================
        // INTERNAL HELPERS — ARM FRAMES, NON-RACE ARMS & SPLITTER MEDIANS
        // =========================================================================

        private static Vector2 BearingToDirXZ(float bearingDeg)
        {
            float rad = bearingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(rad), Mathf.Cos(rad));
        }

        private static Vector2 RightOfDirXZ(Vector2 dir)
        {
            return new Vector2(dir.y, -dir.x);
        }

        private static Vector2 ComputeSafeMiniRoundaboutCenter(Vector2 durgadiC, DurgadiRoadLayoutConfig dCfg)
        {
            float dist = Mathf.Max(dCfg.MiniRoundaboutDistMeters, 60.0f);
            return durgadiC + BearingToDirXZ(dCfg.MiniRoundaboutBearingDeg) * dist;
        }

        private static DurgadiArmFrame MakeNonRaceArm(string name, float bearingDeg, DurgadiRoadLayoutConfig dCfg)
        {
            Vector2 dir = BearingToDirXZ(bearingDeg);
            float cw = dCfg.ArterialCarriagewayWidth;
            float mw = dCfg.ArterialMedianWidth;
            return new DurgadiArmFrame
            {
                Name = name,
                IsRaceArm = false,
                BearingDeg = bearingDeg,
                OutDirXZ = dir,
                RightXZ = RightOfDirXZ(dir),
                LeftWidth = cw,
                RightWidth = cw,
                MedianWidth = mw,
                TotalWidth = cw * 2f + mw,
                ArmLength = dCfg.NonRaceArmLengthMeters
            };
        }

        private static DurgadiArmFrame MakeRaceArm(string name, Vector2 outDirXZ, float totalWidth, DurgadiRoadLayoutConfig dCfg)
        {
            float brg = Mathf.Atan2(outDirXZ.x, outDirXZ.y) * Mathf.Rad2Deg;
            if (brg < 0f) brg += 360f;
            float cw = Mathf.Max(5.0f, (totalWidth - dCfg.ArterialMedianWidth) * 0.5f);
            return new DurgadiArmFrame
            {
                Name = name,
                IsRaceArm = true,
                BearingDeg = brg,
                OutDirXZ = outDirXZ,
                RightXZ = RightOfDirXZ(outDirXZ),
                LeftWidth = cw,
                RightWidth = cw,
                MedianWidth = dCfg.ArterialMedianWidth,
                TotalWidth = totalWidth,
                ArmLength = dCfg.FilletHandoverRadiusMeters
            };
        }

        private static DurgadiSplineArmEndpoint SampleRaceArmFromSpline(
            BakedSplineAsset baked,
            Vector2 durgadiC,
            float plazaR,
            DurgadiRoadLayoutConfig dCfg,
            bool forwardFromStart)
        {
            float totalLen = baked.TotalLength;
            float noseTipR = plazaR + dCfg.SplitterNoseOffsetMeters;
            float taperEndR = noseTipR + dCfg.TaperLengthMeters;
            float handoverR = dCfg.FilletHandoverRadiusMeters;

            float rimD = forwardFromStart ? 0f : totalLen;
            float taperEndD = forwardFromStart ? 0f : totalLen;
            float handoverD = forwardFromStart ? 0f : totalLen;
            bool foundRim = false, foundTaper = false, foundHandover = false;

            float step = 0.5f;
            for (float s = 0f; s <= handoverR + 18f; s += step)
            {
                float d = forwardFromStart ? s : totalLen - s;
                baked.EvaluateCorridorAtDistance(d, out Vector3 p, out _, out _, out _, out _, out _, out _);
                float rDist = Vector2.Distance(new Vector2(p.x, p.z), durgadiC);

                if (!foundRim && rDist >= plazaR) { rimD = d; foundRim = true; }
                if (!foundTaper && rDist >= taperEndR) { taperEndD = d; foundTaper = true; }
                if (!foundHandover && rDist >= handoverR) { handoverD = d; foundHandover = true; break; }
            }

            if (!foundRim) rimD = forwardFromStart ? plazaR : totalLen - plazaR;
            if (!foundTaper) taperEndD = forwardFromStart ? taperEndR : totalLen - taperEndR;
            if (!foundHandover) handoverD = forwardFromStart ? handoverR : totalLen - handoverR;

            baked.EvaluateCorridorAtDistance(rimD, out Vector3 pRim, out Vector3 tRim, out Vector3 rRim, out float lwRim, out float rwRim, out float dwRim, out _);
            baked.EvaluateCorridorAtDistance(taperEndD, out _, out _, out _, out _, out _, out float dwTaper, out _);

            Vector2 outTan = new Vector2(tRim.x, tRim.z);
            outTan = outTan.sqrMagnitude > 1e-5f ? outTan.normalized : Vector2.right;
            if (!forwardFromStart) outTan = -outTan;

            DurgadiSplineArmEndpoint res = new DurgadiSplineArmEndpoint
            {
                SplineDistAtRim = rimD,
                SplineDistAtHandover = handoverD,
                SplineDistAtTaperEnd = taperEndD,
                CenterAtRimXZ = new Vector2(pRim.x, pRim.z),
                OutDirAtRimXZ = outTan,
                HalfWidthAtRim = (lwRim + rwRim + dwRim) * 0.5f,
                DividerWidthAtTaperEnd = Mathf.Max(1.6f, dwTaper),
                OuterLeftPoints = new List<Vector2>(16),
                OuterRightPoints = new List<Vector2>(16),
                NoseCenterPoints = new List<Vector2>(10),
                NoseTangentPoints = new List<Vector2>(10)
            };

            const int edgeSteps = 12;
            for (int i = 0; i <= edgeSteps; i++)
            {
                float frac = i / (float)edgeSteps;
                float d = Mathf.Lerp(rimD, handoverD, frac);
                baked.EvaluateCorridorAtDistance(d, out Vector3 pc, out Vector3 pt, out Vector3 pr, out float lw, out float rw, out float dw, out _);
                Vector2 pXZ = new Vector2(pc.x, pc.z);
                Vector2 splineRight = new Vector2(pr.x, pr.z).normalized;
                float halfDiv = dw * 0.5f;

                if (forwardFromStart)
                {
                    // Looking outward (+tangent): Left = -splineRight, Right = +splineRight
                    res.OuterLeftPoints.Add(pXZ - splineRight * (halfDiv + lw));
                    res.OuterRightPoints.Add(pXZ + splineRight * (halfDiv + rw));
                }
                else
                {
                    // Looking outward (-tangent): Left = +splineRight (SE side), Right = -splineRight (West side)
                    res.OuterLeftPoints.Add(pXZ + splineRight * (halfDiv + rw));
                    res.OuterRightPoints.Add(pXZ - splineRight * (halfDiv + lw));
                }
            }

            // Sample centerline along nose region [noseTipR .. taperEndR + 0.35m]
            float noseStartD = forwardFromStart ? Mathf.Max(0f, rimD + dCfg.SplitterNoseOffsetMeters) : Mathf.Min(totalLen, rimD - dCfg.SplitterNoseOffsetMeters);
            float noseEndD = forwardFromStart ? taperEndD + 0.35f : taperEndD - 0.35f;
            const int noseSteps = 8;
            for (int i = 0; i <= noseSteps; i++)
            {
                float frac = i / (float)noseSteps;
                float d = Mathf.Lerp(noseStartD, noseEndD, frac);
                baked.EvaluateCorridorAtDistance(d, out Vector3 pc, out Vector3 pt, out _, out _, out _, out _, out _);
                Vector2 dirXZ = new Vector2(pt.x, pt.z).normalized;
                if (!forwardFromStart) dirXZ = -dirXZ;
                res.NoseCenterPoints.Add(new Vector2(pc.x, pc.z));
                res.NoseTangentPoints.Add(dirXZ);
            }

            return res;
        }

        private static void EmitDividedNonRaceArm(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 durgadiC,
            float plazaR,
            DurgadiRoadLayoutConfig dCfg,
            DurgadiArmFrame arm,
            Material roadAsphaltMat,
            Material curbMat,
            Material grassMat)
        {
            float startR = plazaR - 0.55f;
            float endR = arm.ArmLength;
            float noseR = plazaR + dCfg.SplitterNoseOffsetMeters;
            float taperEndR = noseR + dCfg.TaperLengthMeters;

            List<float> stations = new List<float>(32) { startR, plazaR, noseR };
            for (int i = 1; i <= 4; i++) stations.Add(Mathf.Lerp(noseR, taperEndR, i / 4f));
            for (float s = taperEndR + 12f; s < endR - 0.5f; s += 12f) stations.Add(s);
            stations.Add(endR);

            int n = stations.Count;
            Vector3[] verts = new Vector3[n * 6];
            Vector2[] uvs = new Vector2[n * 6];
            List<int> tris = new List<int>(n * 18);

            float halfMed = arm.MedianWidth * 0.5f;
            float outerHalf = halfMed + arm.LeftWidth;
            const float vScale = 0.1f;

            for (int i = 0; i < n; i++)
            {
                float d = stations[i];
                Vector2 cXZ = durgadiC + arm.OutDirXZ * d;
                float v = d * vScale;
                int b = i * 6;

                Vector2 pLO = cXZ - arm.RightXZ * outerHalf;
                Vector2 pLI = cXZ - arm.RightXZ * halfMed;
                Vector2 pRI = cXZ + arm.RightXZ * halfMed;
                Vector2 pRO = cXZ + arm.RightXZ * outerHalf;

                verts[b + 0] = new Vector3(pLO.x, DurgadiRoadY, pLO.y);
                verts[b + 1] = new Vector3(pLI.x, DurgadiRoadY, pLI.y);
                verts[b + 2] = new Vector3(pLI.x, DurgadiRoadY, pLI.y);
                verts[b + 3] = new Vector3(pRI.x, DurgadiRoadY, pRI.y);
                verts[b + 4] = new Vector3(pRI.x, DurgadiRoadY, pRI.y);
                verts[b + 5] = new Vector3(pRO.x, DurgadiRoadY, pRO.y);

                uvs[b + 0] = new Vector2(0f, v);
                uvs[b + 1] = new Vector2(1f, v);
                uvs[b + 2] = new Vector2(0.22f, v);
                uvs[b + 3] = new Vector2(0.22f, v);
                uvs[b + 4] = new Vector2(0f, v);
                uvs[b + 5] = new Vector2(1f, v);
            }

            for (int i = 0; i < n - 1; i++)
            {
                int b0 = i * 6;
                int b1 = (i + 1) * 6;
                AddUpwardQuad(verts, tris, b0 + 0, b1 + 0, b1 + 1, b0 + 1);
                AddUpwardQuad(verts, tris, b0 + 2, b1 + 2, b1 + 3, b0 + 3);
                AddUpwardQuad(verts, tris, b0 + 4, b1 + 4, b1 + 5, b0 + 5);
            }

            Mesh roadMesh = new Mesh { name = $"DurgadiArm_{arm.Name}" };
            roadMesh.vertices = verts;
            roadMesh.uv = uvs;
            roadMesh.triangles = tris.ToArray();
            roadMesh.RecalculateNormals();
            roadMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, roadAsphaltMat, roadMesh);

            // Outer Concrete Sidewalk Strips along the straight body (beyond roundabout corner fillets & W-NW slip/mini-roundabout apron)
            for (int side = -1; side <= 1; side += 2)
            {
                float curbStart = 44.0f;
                if (arm.Name == "West" && side > 0) curbStart = 101.5f;       // Clear of Slip-Lane (68m) & Mini-Roundabout SW Chute (84m)
                else if (arm.Name == "NorthWest" && side < 0) curbStart = 85.5f; // Clear of Slip-Lane (38m) & Mini-Roundabout NE Chute (64m)

                if (endR <= curbStart + 2f) continue;

                List<Vector2> front = new List<Vector2>(8);
                List<Vector2> back = new List<Vector2>(8);
                int segs = 6;
                for (int i = 0; i <= segs; i++)
                {
                    float d = Mathf.Lerp(curbStart, endR, i / (float)segs);
                    Vector2 cXZ = durgadiC + arm.OutDirXZ * d;
                    front.Add(cXZ + arm.RightXZ * (side * outerHalf));
                    back.Add(cXZ + arm.RightXZ * (side * (outerHalf + DurgadiSidewalkEndWidth)));
                }
                if (side > 0)
                {
                    front.Reverse();
                    back.Reverse();
                }
                EmitSidewalkApronStrip(buckets, tempMeshes, front, back, curbMat);
            }

            // Planted Green Tapered Splitter Median (noseR .. endR)
            List<Vector2> medCenters = new List<Vector2>(16);
            List<Vector2> medTans = new List<Vector2>(16);
            List<float> medWidths = new List<float>(16);

            for (int i = 0; i <= 5; i++)
            {
                float t = i / 5f;
                float d = Mathf.Lerp(noseR, taperEndR, t);
                medCenters.Add(durgadiC + arm.OutDirXZ * d);
                medTans.Add(arm.OutDirXZ);
                float smoothT = t * t * (3f - 2f * t);
                medWidths.Add(Mathf.Lerp(0.62f, arm.MedianWidth, smoothT));
            }
            for (float d = taperEndR + 24f; d < endR - 1f; d += 24f)
            {
                medCenters.Add(durgadiC + arm.OutDirXZ * d);
                medTans.Add(arm.OutDirXZ);
                medWidths.Add(arm.MedianWidth);
            }
            medCenters.Add(durgadiC + arm.OutDirXZ * endR);
            medTans.Add(arm.OutDirXZ);
            medWidths.Add(arm.MedianWidth);

            EmitPlantedTaperedMedian(buckets, tempMeshes, medCenters, medTans, medWidths, curbMat, grassMat);
        }

        private static void EmitRaceSplineSplitterNose(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Transform wallRoot,
            int trackWallLayer,
            Vector2 durgadiC,
            float plazaR,
            DurgadiRoadLayoutConfig dCfg,
            DurgadiSplineArmEndpoint splineArm,
            Material curbMat,
            Material grassMat,
            string colName)
        {
            int count = splineArm.NoseCenterPoints.Count;
            if (count < 2) return;

            List<float> widths = new List<float>(count);
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)(count - 1);
                float smoothT = t * t * (3f - 2f * t);
                widths.Add(Mathf.Lerp(0.62f, splineArm.DividerWidthAtTaperEnd, smoothT));
            }

            EmitPlantedTaperedMedian(buckets, tempMeshes, splineArm.NoseCenterPoints, splineArm.NoseTangentPoints, widths, curbMat, grassMat);

            // Slim TrackWall BoxCollider along solid rear 65% of tapered splitter nose (forgiving sharp tip)
            int iStart = Mathf.Clamp(Mathf.FloorToInt(count * 0.35f), 0, count - 2);
            Vector2 p0 = splineArm.NoseCenterPoints[iStart];
            Vector2 p1 = splineArm.NoseCenterPoints[count - 1];
            Vector2 span = p1 - p0;
            float len = span.magnitude;
            if (len > 0.4f)
            {
                GameObject colGo = new GameObject(colName);
                colGo.transform.SetParent(wallRoot, false);
                colGo.layer = trackWallLayer;
                colGo.isStatic = true;
                Vector2 mid = (p0 + p1) * 0.5f;
                Quaternion rot = Quaternion.LookRotation(new Vector3(span.x / len, 0f, span.y / len), Vector3.up);
                colGo.transform.SetPositionAndRotation(new Vector3(mid.x, 0.85f, mid.y), rot);
                BoxCollider bx = colGo.AddComponent<BoxCollider>();
                bx.isTrigger = false;
                bx.size = new Vector3(Mathf.Max(0.8f, splineArm.DividerWidthAtTaperEnd * 0.65f), 1.8f, len + 0.25f);
                bx.sharedMaterial = KalyanColliderFixer.GetOrCreateLowFrictionWallMaterial();
            }
        }

        private static void EmitPlantedTaperedMedian(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<Vector2> centers,
            List<Vector2> tangents,
            List<float> widths,
            Material curbMat,
            Material grassMat)
        {
            int n = centers.Count;
            if (n < 2) return;

            List<Vector3> curbVerts = new List<Vector3>(n * 8);
            List<Vector2> curbUvs = new List<Vector2>(n * 8);
            List<int> curbTris = new List<int>(n * 24);

            List<Vector3> grassVerts = new List<Vector3>(n * 2);
            List<Vector2> grassUvs = new List<Vector2>(n * 2);
            List<int> grassTris = new List<int>(n * 6);

            const float botY = -0.04f;
            float accum = 0f;

            for (int i = 0; i < n; i++)
            {
                if (i > 0) accum += Vector2.Distance(centers[i - 1], centers[i]);
                Vector2 fwd = tangents[i].sqrMagnitude > 1e-5f ? tangents[i].normalized : Vector2.up;
                Vector2 rt = RightOfDirXZ(fwd);
                float hw = Mathf.Max(0.28f, widths[i] * 0.5f);
                float innerW = Mathf.Max(0.03f, hw - DurgadiMedianCurbBorder);
                float v = accum * 0.2f;

                Vector2 lOut = centers[i] - rt * hw;
                Vector2 lIn = centers[i] - rt * innerW;
                Vector2 rIn = centers[i] + rt * innerW;
                Vector2 rOut = centers[i] + rt * hw;

                // 8 curb verts per slice: LOutBot(0), LOutTop(1), LInTop(2), LInLawn(3), RInLawn(4), RInTop(5), ROutTop(6), ROutBot(7)
                curbVerts.Add(new Vector3(lOut.x, botY, lOut.y));
                curbVerts.Add(new Vector3(lOut.x, DurgadiMedianCurbTopY, lOut.y));
                curbVerts.Add(new Vector3(lIn.x, DurgadiMedianCurbTopY, lIn.y));
                curbVerts.Add(new Vector3(lIn.x, DurgadiMedianLawnY, lIn.y));
                curbVerts.Add(new Vector3(rIn.x, DurgadiMedianLawnY, rIn.y));
                curbVerts.Add(new Vector3(rIn.x, DurgadiMedianCurbTopY, rIn.y));
                curbVerts.Add(new Vector3(rOut.x, DurgadiMedianCurbTopY, rOut.y));
                curbVerts.Add(new Vector3(rOut.x, botY, rOut.y));

                for (int k = 0; k < 8; k++) curbUvs.Add(new Vector2(k / 7f, v));

                grassVerts.Add(new Vector3(lIn.x, DurgadiMedianLawnY, lIn.y));
                grassVerts.Add(new Vector3(rIn.x, DurgadiMedianLawnY, rIn.y));
                grassUvs.Add(new Vector2(0f, v));
                grassUvs.Add(new Vector2(1f, v));
            }

            for (int i = 0; i < n - 1; i++)
            {
                int a = i * 8;
                int b = (i + 1) * 8;
                AddQuad(curbTris, a + 0, b + 0, b + 1, a + 1); // Left outer curb wall
                AddQuad(curbTris, a + 1, b + 1, b + 2, a + 2); // Left top rim
                AddQuad(curbTris, a + 2, b + 2, b + 3, a + 3); // Left inner step down to grass
                AddQuad(curbTris, a + 4, b + 4, b + 5, a + 5); // Right inner step up from grass
                AddQuad(curbTris, a + 5, b + 5, b + 6, a + 6); // Right top rim
                AddQuad(curbTris, a + 6, b + 6, b + 7, a + 7); // Right outer curb wall

                int ga = i * 2;
                int gb = (i + 1) * 2;
                AddUpwardQuad(grassVerts, grassTris, ga + 0, gb + 0, gb + 1, ga + 1);
            }

            // Nose & tail concrete end caps
            AddQuad(curbTris, 0, 1, 6, 7);
            int last = (n - 1) * 8;
            AddQuad(curbTris, last + 7, last + 6, last + 1, last + 0);

            Mesh cMesh = new Mesh { name = "DurgadiMedianCurb" };
            cMesh.SetVertices(curbVerts);
            cMesh.SetUVs(0, curbUvs);
            cMesh.SetTriangles(curbTris, 0);
            cMesh.RecalculateNormals();
            cMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, curbMat, cMesh);

            Mesh gMesh = new Mesh { name = "DurgadiMedianLawn" };
            gMesh.SetVertices(grassVerts);
            gMesh.SetUVs(0, grassUvs);
            gMesh.SetTriangles(grassTris, 0);
            gMesh.RecalculateNormals();
            gMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, grassMat, gMesh);
        }

        // =========================================================================
        // INTERNAL HELPERS — CORNER FLARES, SLIP-LANE, MINI-ROUNDABOUT, SE ROAD
        // =========================================================================

        private static void EmitCornerFlareAsphaltPatch(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 durgadiC,
            float plazaR,
            DurgadiArmFrame cwPrevArm,
            DurgadiArmFrame cwNextArm,
            Material roadAsphaltMat)
        {
            // Fill small triangular corner pockets between roundabout outer circle and arm shoulder flares
            // strictly tucked underneath the +0.22m sidewalk corner aprons (Y = -0.001m, zero Z-fighting)
            Vector2 pA_rim = durgadiC + cwPrevArm.OutDirXZ * (plazaR - 1.2f) + cwPrevArm.RightXZ * (cwPrevArm.TotalWidth * 0.5f);
            Vector2 pA_out = durgadiC + cwPrevArm.OutDirXZ * (plazaR + 5.5f) + cwPrevArm.RightXZ * (cwPrevArm.TotalWidth * 0.5f);
            Vector2 pB_rim = durgadiC + cwNextArm.OutDirXZ * (plazaR - 1.2f) - cwNextArm.RightXZ * (cwNextArm.TotalWidth * 0.5f);
            Vector2 pB_out = durgadiC + cwNextArm.OutDirXZ * (plazaR + 5.5f) - cwNextArm.RightXZ * (cwNextArm.TotalWidth * 0.5f);

            Vector2 midDir = (cwPrevArm.OutDirXZ + cwNextArm.OutDirXZ);
            if (midDir.sqrMagnitude < 1e-4f) return;
            midDir.Normalize();
            Vector2 cornerApex = durgadiC + midDir * (plazaR + 4.5f);

            List<Vector3> verts = new List<Vector3>
            {
                new Vector3(durgadiC.x + cwPrevArm.OutDirXZ.x * (plazaR - 2.0f), DurgadiFlareY, durgadiC.y + cwPrevArm.OutDirXZ.y * (plazaR - 2.0f)),
                new Vector3(pA_rim.x, DurgadiFlareY, pA_rim.y),
                new Vector3(pA_out.x, DurgadiFlareY, pA_out.y),
                new Vector3(cornerApex.x, DurgadiFlareY, cornerApex.y),
                new Vector3(pB_out.x, DurgadiFlareY, pB_out.y),
                new Vector3(pB_rim.x, DurgadiFlareY, pB_rim.y),
                new Vector3(durgadiC.x + cwNextArm.OutDirXZ.x * (plazaR - 2.0f), DurgadiFlareY, durgadiC.y + cwNextArm.OutDirXZ.y * (plazaR - 2.0f))
            };
            Vector2[] uvs = new Vector2[verts.Count];
            for (int i = 0; i < uvs.Length; i++) uvs[i] = new Vector2(0.22f, i * 0.25f);

            List<int> tris = new List<int>(18);
            for (int i = 1; i < verts.Count - 1; i++)
            {
                AddUpwardTri(verts, tris, 0, i, i + 1);
            }

            Mesh m = new Mesh { name = "DurgadiCornerFlare" };
            m.SetVertices(verts);
            m.SetUVs(0, new List<Vector2>(uvs));
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, roadAsphaltMat, m);
        }

        private static List<Vector2> BuildSouthEastSideRoadCenterline(Vector2 startEdgeXZ, DurgadiRoadLayoutConfig dCfg)
        {
            const int segs = 20;
            List<Vector2> pts = new List<Vector2>(segs + 1);
            float startBrg = dCfg.SouthEastSideRoadBearingDeg;
            float endBrg = startBrg - 14.0f;
            float segLen = dCfg.SouthEastSideRoadLengthMeters / segs;

            Vector2 cur = startEdgeXZ;
            pts.Add(cur);
            for (int i = 1; i <= segs; i++)
            {
                float t = i / (float)segs;
                float brg = Mathf.LerpAngle(startBrg, endBrg, t * 0.75f);
                cur += BearingToDirXZ(brg) * segLen;
                pts.Add(cur);
            }
            return pts;
        }

        private static List<Vector2> EmitSouthEastSideRoad(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Transform wallRoot,
            int trackWallLayer,
            BakedSplineAsset baked,
            DurgadiRoadLayoutConfig dCfg,
            SubRoadMouth seMouth,
            Material roadAsphaltMat,
            Material crosswalkMat,
            Material barricadeHazardMat,
            Material chevronSignMat,
            Material stanchionMat)
        {
            List<Vector2> centerline = BuildSouthEastSideRoadCenterline(seMouth.MouthXZ, dCfg);
            float halfW = seMouth.RoadWidth * 0.5f;

            // Snap start vertices strictly along SW spline's outer SE edge line (zero overlap with RoadSurface!)
            baked.EvaluateCorridorAtDistance(seMouth.SplineDistance, out _, out Vector3 spTan, out _, out _, out _, out _, out _);
            Vector2 hostTanXZ = new Vector2(spTan.x, spTan.z).normalized;
            Vector2 startLeft, startRight;
            Vector2 startDir = (centerline[1] - centerline[0]).normalized;
            SnapStripStartToLine(centerline[0], startDir, halfW, hostTanXZ, out startLeft, out startRight);

            EmitBeveledRoadStripMesh(buckets, tempMeshes, centerline, halfW, startLeft, startRight, null, null, roadAsphaltMat, "DurgadiSeSideRoad");

            EmitMouthBarricadeVisualsAndCollider(
                seMouth,
                wallRoot,
                "DurgadiBarricadeWall_SE_SideRoad",
                "DurgadiBarricadeCheek_SE_SideRoad",
                trackWallLayer,
                crosswalkMat,
                barricadeHazardMat,
                chevronSignMat,
                stanchionMat,
                buckets,
                tempMeshes,
                hasOwnerChowk: false,
                ownerChowk: default,
                emitCrosswalk: true,
                crosswalkOffsetMeters: 1.45f,
                barricadeOffsetMeters: 3.10f);

            return centerline;
        }

        private static void EmitWestNorthWestSlipLaneAndMiniRoundabout(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            DurgadiRoadLayoutConfig dCfg,
            DurgadiArmFrame armWest,
            DurgadiArmFrame armNW,
            Vector2 miniC,
            Material roadAsphaltMat,
            Material curbMat,
            Material miniIslandMat,
            Material crosswalkMat)
        {
            float armHalfW = armWest.TotalWidth * 0.5f; // 9.25m

            // 1. West-NW Triangular Slip-Lane (NW arm SW edge -> West arm North edge, ZERO overlap!)
            Vector2 nwSwEdgeAnchor = C + armNW.OutDirXZ * dCfg.SlipLaneNorthWestMergeDistMeters - armNW.RightXZ * armHalfW;
            Vector2 westNorthEdgeAnchor = C + armWest.OutDirXZ * dCfg.SlipLaneWestMergeDistMeters + armWest.RightXZ * armHalfW;
            Vector2 slipMid = (nwSwEdgeAnchor + westNorthEdgeAnchor) * 0.5f;
            Vector2 slipChord = (westNorthEdgeAnchor - nwSwEdgeAnchor);
            Vector2 slipCtrl = slipMid + RightOfDirXZ(slipChord.normalized) * 5.2f; // Slight NW bow matching curve

            const int slipSteps = 12;
            List<Vector2> slipPts = new List<Vector2>(slipSteps + 1);
            for (int i = 0; i <= slipSteps; i++)
            {
                float t = i / (float)slipSteps;
                slipPts.Add(EvalQuadBezier(nwSwEdgeAnchor, slipCtrl, westNorthEdgeAnchor, t));
            }

            float slipHalfW = dCfg.SlipLaneWidthMeters * 0.5f;
            SnapStripStartToLine(slipPts[0], (slipPts[1] - slipPts[0]).normalized, slipHalfW, armNW.OutDirXZ, out Vector2 slipL0, out Vector2 slipR0);
            SnapStripStartToLine(slipPts[slipSteps], (slipPts[slipSteps] - slipPts[slipSteps - 1]).normalized, slipHalfW, armWest.OutDirXZ, out Vector2 slipL1, out Vector2 slipR1);
            EmitBeveledRoadStripMesh(buckets, tempMeshes, slipPts, slipHalfW, slipL0, slipR0, slipL1, slipR1, roadAsphaltMat, "DurgadiWestNwSlipLane");

            // Zebra Crosswalk at NW throat of Slip-Lane (Y = +0.018m, ZERO collider)
            Vector2 slipStartDir = (slipPts[2] - slipPts[0]).normalized;
            EmitUpwardCrosswalk(buckets, tempMeshes, slipPts[0] + slipStartDir * 2.8f, slipStartDir, dCfg.SlipLaneWidthMeters * 0.90f, 2.2f, crosswalkMat);

            // 2. Western Mini-Roundabout Loop (ring + center beige island + NE & SW chutes snapped edge-to-edge)
            float miniInR = dCfg.MiniRoundaboutIslandRadiusMeters;
            float miniOutR = miniInR + dCfg.MiniRoundaboutRingWidthMeters;
            EmitMiniRoundaboutRingAndIsland(buckets, tempMeshes, miniC, miniInR, miniOutR, roadAsphaltMat, curbMat, miniIslandMat);

            // Mini-Roundabout SW Chute -> snaps to West arm North edge (~84m West)
            Vector2 miniSwJoinWest = C + armWest.OutDirXZ * Mathf.Max(dCfg.SlipLaneWestMergeDistMeters + 20f, 84f) + armWest.RightXZ * armHalfW;
            Vector2 toWestDir = (miniSwJoinWest - miniC).normalized;
            Vector2 miniSwRimAnchor = miniC + toWestDir * miniOutR;
            Vector2 swChuteCtrl = (miniSwRimAnchor + miniSwJoinWest) * 0.5f - RightOfDirXZ(toWestDir) * 3.0f;
            List<Vector2> swChutePts = SampleQuadBezier(miniSwRimAnchor, swChuteCtrl, miniSwJoinWest, 8);
            float chuteHalfW = dCfg.MiniRoundaboutRingWidthMeters * 0.5f;
            SnapStripStartToLine(swChutePts[0], (swChutePts[1] - swChutePts[0]).normalized, chuteHalfW, RightOfDirXZ(toWestDir), out Vector2 swCL0, out Vector2 swCR0);
            SnapStripStartToLine(swChutePts[8], (swChutePts[8] - swChutePts[7]).normalized, chuteHalfW, armWest.OutDirXZ, out Vector2 swCL1, out Vector2 swCR1);
            EmitBeveledRoadStripMesh(buckets, tempMeshes, swChutePts, chuteHalfW, swCL0, swCR0, swCL1, swCR1, roadAsphaltMat, "DurgadiMiniSwChute");

            // Mini-Roundabout NE Chute -> snaps to NW arm SW edge (~64m NW)
            Vector2 miniNeJoinNw = C + armNW.OutDirXZ * Mathf.Max(dCfg.SlipLaneNorthWestMergeDistMeters + 30f, 64f) - armNW.RightXZ * armHalfW;
            Vector2 toNwDir = (miniNeJoinNw - miniC).normalized;
            Vector2 miniNeRimAnchor = miniC + toNwDir * miniOutR;
            Vector2 neChuteCtrl = (miniNeRimAnchor + miniNeJoinNw) * 0.5f - RightOfDirXZ(toNwDir) * 2.5f;
            List<Vector2> neChutePts = SampleQuadBezier(miniNeRimAnchor, neChuteCtrl, miniNeJoinNw, 8);
            SnapStripStartToLine(neChutePts[0], (neChutePts[1] - neChutePts[0]).normalized, chuteHalfW, RightOfDirXZ(toNwDir), out Vector2 neCL0, out Vector2 neCR0);
            SnapStripStartToLine(neChutePts[8], (neChutePts[8] - neChutePts[7]).normalized, chuteHalfW, armNW.OutDirXZ, out Vector2 neCL1, out Vector2 neCR1);
            EmitBeveledRoadStripMesh(buckets, tempMeshes, neChutePts, chuteHalfW, neCL0, neCR0, neCL1, neCR1, roadAsphaltMat, "DurgadiMiniNeChute");

            // 3. Curved Concrete Triangular Sidewalk Island (Roundabout W-NW Rim <-> West Edge <-> Slip-Lane SE Edge <-> NW Edge)
            List<Vector2> innerTriPoly = new List<Vector2>(28);
            Vector2 pW_rim = GetArmRightRimCurvePoint(C, R, armWest, +1);
            Vector2 pNW_rim = GetArmLeftRimCurvePoint(C, R, armNW);
            Vector2 pW_tip = C + armWest.OutDirXZ * (dCfg.SlipLaneWestMergeDistMeters - 6.0f) + armWest.RightXZ * armHalfW;
            Vector2 pNW_tip = C + armNW.OutDirXZ * (dCfg.SlipLaneNorthWestMergeDistMeters - 4.5f) - armNW.RightXZ * armHalfW;

            float angW_rim = Mathf.Atan2(pW_rim.y - C.y, pW_rim.x - C.x);
            float angNW_rim = Mathf.Atan2(pNW_rim.y - C.y, pNW_rim.x - C.x);
            float dAng = Mathf.Repeat(angW_rim - angNW_rim, Mathf.PI * 2f);
            // Trace clockwise along roundabout rim from pW_rim -> pNW_rim
            for (int i = 0; i <= 6; i++)
            {
                float ang = angW_rim - dAng * (i / 6f);
                innerTriPoly.Add(C + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * R);
            }
            innerTriPoly.Add(pNW_tip);
            // Going NW->West along slipPts, -RightOfDirXZ(tan) points SE (into the Durgadi inner triangle!)
            for (int i = 2; i <= slipSteps - 2; i++)
            {
                Vector2 tan = (slipPts[i + 1] - slipPts[i - 1]).normalized;
                Vector2 pt = slipPts[i] - RightOfDirXZ(tan) * (slipHalfW + 0.15f);
                innerTriPoly.Add(pt);
            }
            innerTriPoly.Add(pW_tip);
            SmoothClosedPolygonCorners(innerTriPoly, 1, lockFirstCount: 7);
            EmitClosedSidewalkPolygon(buckets, tempMeshes, innerTriPoly, curbMat);

            // 4. Small Curved Concrete Splitter Island between Slip-Lane (NW side), NW Arm, and Mini-Roundabout
            List<Vector2> outerTriPoly = new List<Vector2>(24);
            outerTriPoly.Add(C + armNW.OutDirXZ * (dCfg.SlipLaneNorthWestMergeDistMeters + 4.5f) - armNW.RightXZ * armHalfW);
            outerTriPoly.Add(C + armNW.OutDirXZ * (Mathf.Max(dCfg.SlipLaneNorthWestMergeDistMeters + 30f, 64f) - chuteHalfW - 4.0f) - armNW.RightXZ * armHalfW);
            Vector2 miniEastStart = miniNeRimAnchor - RightOfDirXZ(toNwDir) * (chuteHalfW + 0.45f);
            Vector2 miniSouthEnd = miniSwRimAnchor + RightOfDirXZ(toWestDir) * (chuteHalfW + 0.45f);
            float angMiniA = Mathf.Atan2(miniEastStart.y - miniC.y, miniEastStart.x - miniC.x);
            float angMiniB = Mathf.Atan2(miniSouthEnd.y - miniC.y, miniSouthEnd.x - miniC.x);
            float miniCwSweep = Mathf.Repeat(angMiniA - angMiniB, Mathf.PI * 2f);
            for (int i = 0; i <= 5; i++)
            {
                float ang = angMiniA - miniCwSweep * (i / 5f);
                outerTriPoly.Add(miniC + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (miniOutR + 0.15f));
            }
            outerTriPoly.Add(C + armWest.OutDirXZ * (Mathf.Max(dCfg.SlipLaneWestMergeDistMeters + 20f, 84f) - chuteHalfW - 4.0f) + armWest.RightXZ * armHalfW);
            outerTriPoly.Add(C + armWest.OutDirXZ * (dCfg.SlipLaneWestMergeDistMeters + 5.5f) + armWest.RightXZ * armHalfW);
            // Going West->NW backwards along slipPts (from slipSteps-2 down to 2), +RightOfDirXZ(tan) points NW (toward Mini-Roundabout!)
            for (int i = slipSteps - 2; i >= 2; i--)
            {
                Vector2 tan = (slipPts[i + 1] - slipPts[i - 1]).normalized;
                Vector2 pt = slipPts[i] + RightOfDirXZ(tan) * (slipHalfW + 0.15f);
                outerTriPoly.Add(pt);
            }
            SmoothClosedPolygonCorners(outerTriPoly, 1, lockFirstCount: 0);
            EmitClosedSidewalkPolygon(buckets, tempMeshes, outerTriPoly, curbMat);

            // 5. Outer Curved Concrete Sidewalk Apron wrapping West arm -> Mini-Roundabout outer west rim -> NW arm
            List<Vector2> miniOuterFront = new List<Vector2>(24);
            List<Vector2> miniOuterBack = new List<Vector2>(24);
            Vector2 westOutStart = C + armWest.OutDirXZ * 102f + armWest.RightXZ * armHalfW;
            Vector2 swOuterCorner = miniSwJoinWest + armWest.OutDirXZ * chuteHalfW;
            miniOuterFront.Add(westOutStart);
            miniOuterFront.Add(swOuterCorner);
            miniOuterFront.Add(miniSwRimAnchor - RightOfDirXZ(toWestDir) * chuteHalfW);

            float angFrom = Mathf.Atan2((miniSwRimAnchor - RightOfDirXZ(toWestDir) * chuteHalfW).y - miniC.y, (miniSwRimAnchor - RightOfDirXZ(toWestDir) * chuteHalfW).x - miniC.x);
            float angTo = Mathf.Atan2((miniNeRimAnchor + RightOfDirXZ(toNwDir) * chuteHalfW).y - miniC.y, (miniNeRimAnchor + RightOfDirXZ(toNwDir) * chuteHalfW).x - miniC.x);
            float sweepCW = Mathf.Repeat(angFrom - angTo, Mathf.PI * 2f);
            for (int i = 1; i < 10; i++)
            {
                float a = angFrom - sweepCW * (i / 10f);
                miniOuterFront.Add(miniC + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * miniOutR);
            }
            miniOuterFront.Add(miniNeRimAnchor + RightOfDirXZ(toNwDir) * chuteHalfW);
            miniOuterFront.Add(miniNeJoinNw + armNW.OutDirXZ * chuteHalfW);
            miniOuterFront.Add(C + armNW.OutDirXZ * 86f - armNW.RightXZ * armHalfW);

            SmoothPolyline(miniOuterFront, 1);
            for (int i = 0; i < miniOuterFront.Count; i++)
            {
                Vector2 t = GetPolylineTangent(miniOuterFront, i);
                Vector2 outN = -RightOfDirXZ(t); // Left of West->Mini->NW path faces West/outer park!
                miniOuterBack.Add(miniOuterFront[i] + outN * DurgadiSidewalkEndWidth);
            }
            EmitSidewalkApronStrip(buckets, tempMeshes, miniOuterFront, miniOuterBack, curbMat);
        }

        private static void EmitMiniRoundaboutRingAndIsland(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 miniC,
            float rIn,
            float rOut,
            Material roadAsphaltMat,
            Material curbMat,
            Material centerPadMat)
        {
            const int sectors = 32;
            List<Vector3> ringVerts = new List<Vector3>((sectors + 1) * 2);
            List<Vector2> ringUvs = new List<Vector2>((sectors + 1) * 2);
            List<int> ringTris = new List<int>(sectors * 6);

            float ringLen = 2f * Mathf.PI * ((rIn + rOut) * 0.5f);
            float perimTiles = Mathf.Max(4f, Mathf.Round(ringLen * 0.1f));

            for (int s = 0; s <= sectors; s++)
            {
                float frac = s / (float)sectors;
                float a = frac * Mathf.PI * 2f;
                Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                float v = frac * perimTiles;
                ringVerts.Add(new Vector3(miniC.x + dir.x * rIn, DurgadiRoadY, miniC.y + dir.y * rIn));
                ringVerts.Add(new Vector3(miniC.x + dir.x * rOut, DurgadiRoadY, miniC.y + dir.y * rOut));
                ringUvs.Add(new Vector2(0.02f, v));
                ringUvs.Add(new Vector2(0.98f, v));
            }
            for (int s = 0; s < sectors; s++)
            {
                int b0 = s * 2;
                int b1 = (s + 1) * 2;
                AddUpwardQuad(ringVerts, ringTris, b0 + 0, b1 + 0, b1 + 1, b0 + 1);
            }

            Mesh ringMesh = new Mesh { name = "DurgadiMiniRoundaboutRing" };
            ringMesh.SetVertices(ringVerts);
            ringMesh.SetUVs(0, ringUvs);
            ringMesh.SetTriangles(ringTris, 0);
            ringMesh.RecalculateNormals();
            ringMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, roadAsphaltMat, ringMesh);

            // Center beige circular island with white-grey concrete curb rim
            List<Vector3> curbV = new List<Vector3>((sectors + 1) * 4);
            List<Vector2> curbUv = new List<Vector2>((sectors + 1) * 4);
            List<int> curbT = new List<int>(sectors * 18);
            List<Vector3> padV = new List<Vector3>(sectors + 2);
            List<Vector2> padUv = new List<Vector2>(sectors + 2);
            List<int> padT = new List<int>(sectors * 3);

            float curbIn = Mathf.Max(1.0f, rIn - 0.45f);
            padV.Add(new Vector3(miniC.x, DurgadiMedianLawnY, miniC.y));
            padUv.Add(new Vector2(0.5f, 0.5f));

            for (int s = 0; s <= sectors; s++)
            {
                float frac = s / (float)sectors;
                float a = frac * Mathf.PI * 2f;
                Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                curbV.Add(new Vector3(miniC.x + d.x * rIn, -0.05f, miniC.y + d.y * rIn));
                curbV.Add(new Vector3(miniC.x + d.x * rIn, DurgadiMedianCurbTopY, miniC.y + d.y * rIn));
                curbV.Add(new Vector3(miniC.x + d.x * curbIn, DurgadiMedianCurbTopY, miniC.y + d.y * curbIn));
                curbV.Add(new Vector3(miniC.x + d.x * curbIn, DurgadiMedianLawnY, miniC.y + d.y * curbIn));
                for (int k = 0; k < 4; k++) curbUv.Add(new Vector2(k * 0.25f, frac * 4f));

                padV.Add(new Vector3(miniC.x + d.x * curbIn, DurgadiMedianLawnY, miniC.y + d.y * curbIn));
                padUv.Add(new Vector2(0.5f + d.x * 0.45f, 0.5f + d.y * 0.45f));
            }
            for (int s = 0; s < sectors; s++)
            {
                int b0 = s * 4;
                int b1 = (s + 1) * 4;
                AddQuad(curbT, b0 + 0, b0 + 1, b1 + 1, b1 + 0);
                AddQuad(curbT, b0 + 1, b0 + 2, b1 + 2, b1 + 1);
                AddQuad(curbT, b0 + 2, b0 + 3, b1 + 3, b1 + 2);
                AddUpwardTri(padV, padT, 0, s + 2, s + 1);
            }

            Mesh cMesh = new Mesh { name = "DurgadiMiniIslandCurb" };
            cMesh.SetVertices(curbV); cMesh.SetUVs(0, curbUv); cMesh.SetTriangles(curbT, 0);
            cMesh.RecalculateNormals(); cMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, curbMat, cMesh);

            Mesh pMesh = new Mesh { name = "DurgadiMiniIslandPad" };
            pMesh.SetVertices(padV); pMesh.SetUVs(0, padUv); pMesh.SetTriangles(padT, 0);
            pMesh.RecalculateNormals(); pMesh.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, centerPadMat, pMesh);
        }

        // =========================================================================
        // INTERNAL HELPERS — SIDEWALK CORNER FILLETS (EAST/SW/WEST/NW/NE/SE)
        // =========================================================================

        private static Vector2 GetArmRightRimCurvePoint(Vector2 C, float R, DurgadiArmFrame arm, int sign)
        {
            return C + arm.OutDirXZ * R + arm.RightXZ * (sign * arm.TotalWidth * 0.5f);
        }

        private static Vector2 GetArmLeftRimCurvePoint(Vector2 C, float R, DurgadiArmFrame arm)
        {
            return C + arm.OutDirXZ * R - arm.RightXZ * (arm.TotalWidth * 0.5f);
        }

        private static List<Vector2> GetRaceArmEdgeCurve(DurgadiSplineArmEndpoint sp, bool isLeftRelativeToOutward)
        {
            return isLeftRelativeToOutward ? sp.OuterLeftPoints : sp.OuterRightPoints;
        }

        private static void EmitStandardCornerSidewalkFillet(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            Vector2 armA_rimShoulder,
            Vector2 armA_dir,
            float armA_extendDist,
            List<Vector2> armB_outwardEdgeCurve,
            float endWidth,
            float cornerDepth,
            Material curbMat,
            bool flipSide)
        {
            List<Vector2> aCurve = BuildStraightShoulderOutward(C, R, armA_rimShoulder, armA_dir, armA_extendDist);
            EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, aCurve, armB_outwardEdgeCurve, endWidth, cornerDepth, curbMat);
        }

        private static void EmitStandardCornerSidewalkFillet(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            List<Vector2> armA_outwardEdgeCurve,
            Vector2 armB_rimShoulder,
            Vector2 armB_dir,
            float armB_extendDist,
            float endWidth,
            float cornerDepth,
            Material curbMat)
        {
            List<Vector2> bCurve = BuildStraightShoulderOutward(C, R, armB_rimShoulder, armB_dir, armB_extendDist);
            EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, armA_outwardEdgeCurve, bCurve, endWidth, cornerDepth, curbMat);
        }

        private static void EmitStandardCornerSidewalkFillet(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            Vector2 armA_rimShoulder,
            Vector2 armA_dir,
            float armA_extendDist,
            Vector2 armB_rimShoulder,
            Vector2 armB_dir,
            float armB_extendDist,
            float endWidth,
            float cornerDepth,
            Material curbMat)
        {
            List<Vector2> aCurve = BuildStraightShoulderOutward(C, R, armA_rimShoulder, armA_dir, armA_extendDist);
            List<Vector2> bCurve = BuildStraightShoulderOutward(C, R, armB_rimShoulder, armB_dir, armB_extendDist);
            EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, aCurve, bCurve, endWidth, cornerDepth, curbMat);
        }

        private static List<Vector2> BuildStraightShoulderOutward(Vector2 C, float R, Vector2 rimShoulder, Vector2 armDir, float extendDist)
        {
            // Project rimShoulder onto circle R along -armDir so it starts strictly at rim
            Vector2 lateral = rimShoulder - (C + armDir * Vector2.Dot(rimShoulder - C, armDir));
            float latLenSq = lateral.sqrMagnitude;
            float rAlong = Mathf.Sqrt(Mathf.Max(4.0f, R * R - latLenSq));
            Vector2 pRim = C + armDir * rAlong + lateral;
            Vector2 pFar = C + armDir * extendDist + lateral;

            List<Vector2> pts = new List<Vector2>(9);
            for (int i = 0; i <= 8; i++) pts.Add(Vector2.Lerp(pRim, pFar, i / 8f));
            return pts;
        }

        private static void EmitCornerFilletFromCurves(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            List<Vector2> armA_outwardEdge,
            List<Vector2> armB_outwardEdge,
            float endWidth,
            float cornerDepth,
            Material curbMat)
        {
            if (armA_outwardEdge == null || armB_outwardEdge == null || armA_outwardEdge.Count < 3 || armB_outwardEdge.Count < 3) return;

            List<Vector2> front = new List<Vector2>(32);

            // 1. Inward along Arm A outer edge (from far down to ~5m outside rim)
            int cutA = Mathf.Min(armA_outwardEdge.Count - 2, 2);
            for (int i = armA_outwardEdge.Count - 1; i >= cutA; i--) front.Add(armA_outwardEdge[i]);

            // 2. Smooth Bezier flare onto roundabout rim R
            Vector2 pA_rim = armA_outwardEdge[0];
            Vector2 pB_rim = armB_outwardEdge[0];
            float angA = Mathf.Atan2(pA_rim.y - C.y, pA_rim.x - C.x);
            float angB = Mathf.Atan2(pB_rim.y - C.y, pB_rim.x - C.x);
            float cwSweep = Mathf.Repeat(angA - angB, Mathf.PI * 2f);
            if (cwSweep > Mathf.PI) cwSweep -= Mathf.PI * 2f; // Shortest angular arc

            float filletArcInset = Mathf.Sign(cwSweep) * Mathf.Min(Mathf.Abs(cwSweep) * 0.24f, 0.22f);
            Vector2 pA_circ = C + new Vector2(Mathf.Cos(angA - filletArcInset), Mathf.Sin(angA - filletArcInset)) * R;
            Vector2 pB_circ = C + new Vector2(Mathf.Cos(angB + filletArcInset), Mathf.Sin(angB + filletArcInset)) * R;

            Vector2 aFilletStart = armA_outwardEdge[cutA];
            for (int i = 1; i <= 4; i++) front.Add(EvalQuadBezier(aFilletStart, pA_rim, pA_circ, i / 4f));

            // 3. Roundabout rim arc between Arm A flare and Arm B flare
            float innerAngA = angA - filletArcInset;
            float innerAngB = angB + filletArcInset;
            float innerSweep = Mathf.Repeat(innerAngA - innerAngB, Mathf.PI * 2f);
            if (innerSweep > Mathf.PI) innerSweep = -(Mathf.PI * 2f - innerSweep);
            for (int i = 1; i < 6; i++)
            {
                float a = innerAngA - innerSweep * (i / 6f);
                front.Add(C + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * R);
            }

            // 4. Flare from roundabout rim onto Arm B outer edge & run outward
            int cutB = Mathf.Min(armB_outwardEdge.Count - 2, 2);
            Vector2 bFilletEnd = armB_outwardEdge[cutB];
            for (int i = 0; i <= 4; i++) front.Add(EvalQuadBezier(pB_circ, pB_rim, bFilletEnd, i / 4f));
            for (int i = cutB + 1; i < armB_outwardEdge.Count; i++) front.Add(armB_outwardEdge[i]);

            // Ensure outward normal points away from C; build smooth sweeping pedestrian apron back curve
            List<Vector2> back = new List<Vector2>(front.Count);
            int n = front.Count;
            for (int i = 0; i < n; i++)
            {
                float frac = i / (float)(n - 1);
                Vector2 tan = GetPolylineTangent(front, i);
                Vector2 leftN = new Vector2(-tan.y, tan.x);
                Vector2 radialOut = (front[i] - C).normalized;
                if (Vector2.Dot(leftN, radialOut) < 0f) leftN = -leftN;

                // Blend gently toward radial outward around the tight center arc so back curve never pinches
                float bell = Mathf.Sin(frac * Mathf.PI);
                Vector2 nOut = Vector2.Lerp(leftN, radialOut, bell * 0.55f).normalized;
                float depth = Mathf.Lerp(endWidth, cornerDepth, bell * bell);
                back.Add(front[i] + nOut * depth);
            }

            EmitSidewalkApronStrip(buckets, tempMeshes, front, back, curbMat);
        }

        private static void EmitEastToSouthWestAndSeFillets(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float R,
            DurgadiRoadLayoutConfig dCfg,
            DurgadiSplineArmEndpoint eastSpline,
            DurgadiSplineArmEndpoint swSpline,
            bool hasSeSideRoad,
            SubRoadMouth seMouth,
            List<Vector2> seCenterline,
            Material curbMat)
        {
            List<Vector2> eastSouth = eastSpline.OuterRightPoints;
            List<Vector2> swSe = swSpline.OuterLeftPoints;

            if (!hasSeSideRoad || seCenterline == null || seCenterline.Count < 4)
            {
                EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, eastSouth, swSe, DurgadiSidewalkEndWidth, 6.2f, curbMat);
                return;
            }

            // Split SW's SE edge around the SE Side Road throat so NO curb crosses the SE Side Road asphalt!
            float halfSeW = dCfg.SouthEastSideRoadWidthMeters * 0.5f;
            Vector2 seDir0 = (seCenterline[1] - seCenterline[0]).normalized;
            Vector2 seRight0 = RightOfDirXZ(seDir0); // Right when heading SE = SW side; Left = East-NE side

            List<Vector2> swBeforeMouth = new List<Vector2>(swSe.Count);
            List<Vector2> swAfterMouth = new List<Vector2>(swSe.Count);
            for (int i = 0; i < swSe.Count; i++)
            {
                float dMouth = Vector2.Distance(swSe[i], seMouth.MouthXZ);
                if (dMouth <= halfSeW + 2.5f) continue;

                if (Vector2.Distance(swSe[i], C) < Vector2.Distance(seMouth.MouthXZ, C))
                    swBeforeMouth.Add(swSe[i]);
                else
                    swAfterMouth.Add(swSe[i]);
            }

            // Upper East -> SW -> SE Side Road NE edge
            if (swBeforeMouth.Count >= 2)
            {
                for (int s = 1; s <= 4; s++)
                {
                    Vector2 p = Vector2.Lerp(seCenterline[0], seCenterline[3], s / 4f) - seRight0 * halfSeW;
                    swBeforeMouth.Add(p);
                }
                EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, eastSouth, swBeforeMouth, DurgadiSidewalkEndWidth, 6.0f, curbMat);
            }
            else
            {
                EmitCornerFilletFromCurves(buckets, tempMeshes, C, R, eastSouth, swSe, DurgadiSidewalkEndWidth, 6.0f, curbMat);
            }

            // Lower SE Side Road SW edge -> SW arm continuation down to Handover
            if (swAfterMouth.Count >= 2)
            {
                List<Vector2> frontLower = new List<Vector2>(12);
                for (int s = 4; s >= 1; s--)
                {
                    Vector2 p = Vector2.Lerp(seCenterline[0], seCenterline[3], s / 4f) + seRight0 * halfSeW;
                    frontLower.Add(p);
                }
                Vector2 throatCorner = seMouth.MouthXZ + seRight0 * (halfSeW + 0.6f) + (swAfterMouth[0] - seMouth.MouthXZ).normalized * 0.6f;
                frontLower.Add(throatCorner);
                for (int i = 0; i < swAfterMouth.Count; i++) frontLower.Add(swAfterMouth[i]);

                List<Vector2> backLower = new List<Vector2>(frontLower.Count);
                for (int i = 0; i < frontLower.Count; i++)
                {
                    Vector2 tan = GetPolylineTangent(frontLower, i);
                    Vector2 nOut = RightOfDirXZ(tan);
                    if (Vector2.Dot(nOut, (frontLower[i] - C).normalized) < 0f) nOut = -nOut;
                    backLower.Add(frontLower[i] + nOut * DurgadiSidewalkEndWidth);
                }
                EmitSidewalkApronStrip(buckets, tempMeshes, frontLower, backLower, curbMat);
            }
        }

        // =========================================================================
        // INTERNAL HELPERS — MESH PRIMITIVES, WINDING & COMBINING
        // =========================================================================

        private static void EmitArmCrosswalk(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 C,
            float radiusFromCenter,
            Vector2 outDirXZ,
            float width,
            Material crosswalkMat)
        {
            Vector2 pos2 = C + outDirXZ * radiusFromCenter;
            EmitUpwardCrosswalk(buckets, tempMeshes, pos2, outDirXZ, width, 2.55f, crosswalkMat);
        }

        private static void EmitUpwardCrosswalk(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            Vector2 centerXZ,
            Vector2 fwdXZ,
            float width,
            float depth,
            Material crosswalkMat)
        {
            if (crosswalkMat == null) return;
            Vector2 sideXZ = RightOfDirXZ(fwdXZ);
            Mesh quad = BuildUpwardQuadMesh(new Vector3(centerXZ.x, DurgadiCrosswalkY, centerXZ.y), fwdXZ, sideXZ, width, depth);
            AddCombinedTempMesh(buckets, tempMeshes, crosswalkMat, quad);
        }

        private static void SnapStripStartToLine(
            Vector2 centerPt,
            Vector2 stripDir,
            float halfW,
            Vector2 hostLineDir,
            out Vector2 leftSnap,
            out Vector2 rightSnap)
        {
            Vector2 stripRight = RightOfDirXZ(stripDir);
            Vector2 defaultL = centerPt - stripRight * halfW;
            Vector2 defaultR = centerPt + stripRight * halfW;

            // Intersect ray (P + stripDir * t) with line (centerPt + hostLineDir * s)
            float det = stripDir.x * hostLineDir.y - stripDir.y * hostLineDir.x;
            if (Mathf.Abs(det) < 0.15f)
            {
                leftSnap = defaultL;
                rightSnap = defaultR;
                return;
            }

            leftSnap = IntersectLineWithHost(defaultL, stripDir, centerPt, hostLineDir, halfW * 2.5f);
            rightSnap = IntersectLineWithHost(defaultR, stripDir, centerPt, hostLineDir, halfW * 2.5f);
        }

        private static Vector2 IntersectLineWithHost(Vector2 p0, Vector2 dir, Vector2 hostPt, Vector2 hostDir, float maxShift)
        {
            float det = dir.x * (-hostDir.y) - dir.y * (-hostDir.x);
            if (Mathf.Abs(det) < 1e-4f) return p0;
            Vector2 rhs = hostPt - p0;
            float t = (rhs.x * (-hostDir.y) - rhs.y * (-hostDir.x)) / det;
            t = Mathf.Clamp(t, -maxShift, maxShift);
            return p0 + dir * t;
        }

        private static void EmitBeveledRoadStripMesh(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<Vector2> centerPts,
            float halfW,
            Vector2 snapStartL,
            Vector2 snapStartR,
            Vector2? snapEndL,
            Vector2? snapEndR,
            Material asphaltMat,
            string meshName)
        {
            int n = centerPts.Count;
            if (n < 2) return;

            Vector3[] verts = new Vector3[n * 2];
            Vector2[] uvs = new Vector2[n * 2];
            List<int> tris = new List<int>((n - 1) * 6);

            float accum = 0f;
            for (int i = 0; i < n; i++)
            {
                if (i > 0) accum += Vector2.Distance(centerPts[i - 1], centerPts[i]);
                Vector2 tan = GetPolylineTangent(centerPts, i);
                Vector2 rt = RightOfDirXZ(tan);
                Vector2 pL = centerPts[i] - rt * halfW;
                Vector2 pR = centerPts[i] + rt * halfW;

                if (i == 0)
                {
                    pL = snapStartL;
                    pR = snapStartR;
                }
                else if (i == n - 1 && snapEndL.HasValue && snapEndR.HasValue)
                {
                    pL = snapEndL.Value;
                    pR = snapEndR.Value;
                }

                // Ensure L/R orientation doesn't invert near sharp bevels
                if (Vector2.Dot(pR - pL, rt) < 0f)
                {
                    Vector2 tmp = pL; pL = pR; pR = tmp;
                }

                float v = accum * 0.1f;
                verts[i * 2 + 0] = new Vector3(pL.x, DurgadiRoadY, pL.y);
                verts[i * 2 + 1] = new Vector3(pR.x, DurgadiRoadY, pR.y);
                uvs[i * 2 + 0] = new Vector2(0f, v);
                uvs[i * 2 + 1] = new Vector2(1f, v);
            }

            for (int i = 0; i < n - 1; i++)
            {
                int b0 = i * 2;
                int b1 = (i + 1) * 2;
                AddUpwardQuad(verts, tris, b0 + 0, b1 + 0, b1 + 1, b0 + 1);
            }

            Mesh m = new Mesh { name = meshName };
            m.vertices = verts;
            m.uv = uvs;
            m.triangles = tris.ToArray();
            m.RecalculateNormals();
            m.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, asphaltMat, m);
        }

        private static void EmitSidewalkApronStrip(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<Vector2> frontEdge,
            List<Vector2> backEdge,
            Material curbMat)
        {
            int n = Mathf.Min(frontEdge.Count, backEdge.Count);
            if (n < 2) return;

            List<Vector3> verts = new List<Vector3>(n * 4);
            List<Vector2> uvs = new List<Vector2>(n * 4);
            List<int> tris = new List<int>(n * 18);
            float accum = 0f;

            for (int i = 0; i < n; i++)
            {
                if (i > 0) accum += Vector2.Distance(frontEdge[i - 1], frontEdge[i]);
                float v = accum * 0.25f;

                Vector2 f = frontEdge[i];
                Vector2 b = backEdge[i];
                verts.Add(new Vector3(f.x, DurgadiSidewalkBotY, f.y)); // +0 fBot
                verts.Add(new Vector3(f.x, DurgadiSidewalkTopY, f.y)); // +1 fTop
                verts.Add(new Vector3(b.x, DurgadiSidewalkTopY, b.y)); // +2 bTop
                verts.Add(new Vector3(b.x, DurgadiSidewalkBotY, b.y)); // +3 bBot

                uvs.Add(new Vector2(0f, v));
                uvs.Add(new Vector2(0.25f, v));
                uvs.Add(new Vector2(0.85f, v));
                uvs.Add(new Vector2(1f, v));
            }

            for (int i = 0; i < n - 1; i++)
            {
                int a = i * 4;
                int b = (i + 1) * 4;
                Vector3 f0 = verts[a + 1];
                Vector3 f1 = verts[b + 1];
                Vector3 bk0 = verts[a + 2];
                Vector3 cross = Vector3.Cross(f1 - f0, bk0 - f0);

                // Top sidewalk face guaranteed +Y UP regardless of strip direction
                AddUpwardQuad(verts, tris, a + 1, b + 1, b + 2, a + 2);

                if (cross.y >= 0f)
                {
                    AddQuad(tris, a + 0, a + 1, b + 1, b + 0); // Road-facing curb riser
                    AddQuad(tris, a + 2, a + 3, b + 3, b + 2); // Outer skirt
                }
                else
                {
                    AddQuad(tris, a + 0, b + 0, b + 1, a + 1); // Road-facing curb riser
                    AddQuad(tris, a + 2, b + 2, b + 3, a + 3); // Outer skirt
                }
            }

            // End caps
            AddQuad(tris, 0, 3, 2, 1);
            int last = (n - 1) * 4;
            AddQuad(tris, last + 0, last + 1, last + 2, last + 3);

            Mesh m = new Mesh { name = "DurgadiSidewalkApron" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, curbMat, m);
        }

        private static void EmitClosedSidewalkPolygon(
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes,
            List<Vector2> polyXZ,
            Material curbMat)
        {
            int n = polyXZ.Count;
            if (n < 3) return;

            // Ensure clockwise order in XZ (signedArea2 < 0) so ear clipping produces +Y upward faces cleanly
            float signedArea2 = 0f;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = polyXZ[i];
                Vector2 b = polyXZ[(i + 1) % n];
                signedArea2 += (a.x * b.y - b.x * a.y);
            }
            if (signedArea2 > 0f) polyXZ.Reverse();

            List<Vector3> verts = new List<Vector3>(n * 2);
            List<Vector2> uvs = new List<Vector2>(n * 2);
            List<int> tris = new List<int>(n * 9);

            for (int i = 0; i < n; i++)
            {
                Vector2 p = polyXZ[i];
                verts.Add(new Vector3(p.x, DurgadiSidewalkTopY, p.y)); // i*2 = top
                verts.Add(new Vector3(p.x, DurgadiSidewalkBotY, p.y)); // i*2 + 1 = bot
                uvs.Add(new Vector2(0.5f, 0.5f));
                uvs.Add(new Vector2(0f, 0.5f));
            }

            // Ear-clipping triangulation on clockwise 2D polygon (handles concave crescents with 0 overlaps!)
            List<int> rem = new List<int>(n);
            for (int i = 0; i < n; i++) rem.Add(i);

            int guard = n * n + 8;
            while (rem.Count >= 3 && guard-- > 0)
            {
                bool clipped = false;
                int mCount = rem.Count;
                for (int k = 0; k < mCount; k++)
                {
                    int iPrev = rem[(k - 1 + mCount) % mCount];
                    int iCurr = rem[k];
                    int iNext = rem[(k + 1) % mCount];

                    Vector2 a = polyXZ[iPrev];
                    Vector2 b = polyXZ[iCurr];
                    Vector2 c = polyXZ[iNext];

                    // Clockwise in XZ means right-turn: (b - a) x (c - a) <= 0
                    float cross2 = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (cross2 >= -1e-5f) continue;

                    bool containsOther = false;
                    for (int p = 0; p < mCount; p++)
                    {
                        int idx = rem[p];
                        if (idx == iPrev || idx == iCurr || idx == iNext) continue;
                        if (PointInTriangle2D(polyXZ[idx], a, b, c))
                        {
                            containsOther = true;
                            break;
                        }
                    }
                    if (containsOther) continue;

                    AddUpwardTri(verts, tris, iPrev * 2, iCurr * 2, iNext * 2);
                    rem.RemoveAt(k);
                    clipped = true;
                    break;
                }
                if (!clipped) break;
            }

            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                int t0 = i * 2;
                int b0 = t0 + 1;
                int t1 = next * 2;
                int b1 = t1 + 1;
                AddQuad(tris, b0, b1, t1, t0);
            }

            Mesh m = new Mesh { name = "DurgadiSidewalkIsland" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            AddCombinedTempMesh(buckets, tempMeshes, curbMat, m);
        }

        private static bool PointInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float c1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            float c2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            float c3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            return (c1 <= 0f && c2 <= 0f && c3 <= 0f) || (c1 >= 0f && c2 >= 0f && c3 >= 0f);
        }

        private static void SmoothClosedPolygonCorners(List<Vector2> poly, int iterations, int lockFirstCount)
        {
            if (poly == null || poly.Count < 4) return;
            for (int it = 0; it < iterations; it++)
            {
                int n = poly.Count;
                List<Vector2> next = new List<Vector2>(n * 2);
                for (int i = 0; i < n; i++)
                {
                    if (i < lockFirstCount)
                    {
                        next.Add(poly[i]);
                        continue;
                    }
                    Vector2 p = poly[i];
                    Vector2 q = poly[(i + 1) % n];
                    next.Add(Vector2.Lerp(p, q, 0.25f));
                    next.Add(Vector2.Lerp(p, q, 0.75f));
                }
                poly.Clear();
                poly.AddRange(next);
            }
        }

        private static void SmoothPolyline(List<Vector2> pts, int iterations)
        {
            if (pts == null || pts.Count < 3) return;
            for (int it = 0; it < iterations; it++)
            {
                List<Vector2> next = new List<Vector2>(pts.Count * 2);
                next.Add(pts[0]);
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    next.Add(Vector2.Lerp(pts[i], pts[i + 1], 0.25f));
                    next.Add(Vector2.Lerp(pts[i], pts[i + 1], 0.75f));
                }
                next.Add(pts[pts.Count - 1]);
                pts.Clear();
                pts.AddRange(next);
            }
        }

        private static Vector2 EvalQuadBezier(Vector2 a, Vector2 b, Vector2 c, float t)
        {
            float u = 1f - t;
            return u * u * a + 2f * u * t * b + t * t * c;
        }

        private static List<Vector2> SampleQuadBezier(Vector2 a, Vector2 b, Vector2 c, int steps)
        {
            List<Vector2> list = new List<Vector2>(steps + 1);
            for (int i = 0; i <= steps; i++) list.Add(EvalQuadBezier(a, b, c, i / (float)steps));
            return list;
        }

        private static Vector2 GetPolylineTangent(List<Vector2> pts, int i)
        {
            int prev = Mathf.Max(0, i - 1);
            int next = Mathf.Min(pts.Count - 1, i + 1);
            Vector2 d = pts[next] - pts[prev];
            return d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.up;
        }

        private static void AddUpwardQuad(IList<Vector3> verts, List<int> tris, int a, int b, int c, int d)
        {
            AddUpwardTri(verts, tris, a, b, c);
            AddUpwardTri(verts, tris, a, c, d);
        }

        private static void AddUpwardTri(IList<Vector3> verts, List<int> tris, int a, int b, int c)
        {
            Vector3 cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (cross.y >= 0f)
            {
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            else
            {
                tris.Add(a); tris.Add(c); tris.Add(b);
            }
        }

        private static void FinalizeDurgadiCombinedAsset(
            Transform trackRoot,
            Dictionary<Material, List<CombineInstance>> buckets,
            List<Mesh> tempMeshes)
        {
            List<Material> matList = new List<Material>(buckets.Count);
            List<CombineInstance> subCombined = new List<CombineInstance>(buckets.Count);
            List<Mesh> intermediateMeshes = new List<Mesh>(buckets.Count);

            foreach (KeyValuePair<Material, List<CombineInstance>> kvp in buckets)
            {
                if (kvp.Key == null || kvp.Value == null || kvp.Value.Count == 0) continue;
                Mesh m = CombineMeshList(kvp.Value);
                if (m == null || m.vertexCount == 0) continue;
                intermediateMeshes.Add(m);
                subCombined.Add(new CombineInstance { mesh = m, transform = Matrix4x4.identity });
                matList.Add(kvp.Key);
            }

            if (subCombined.Count > 0)
            {
                Mesh finalMesh = new Mesh { name = "DurgadiRoadLayout" };
                finalMesh.indexFormat = IndexFormat.UInt32;
                finalMesh.CombineMeshes(subCombined.ToArray(), mergeSubMeshes: false, useMatrices: false);
                finalMesh.RecalculateNormals();
                finalMesh.RecalculateBounds();

                AssetDatabase.CreateAsset(finalMesh, DurgadiRoadLayoutMeshPath);
                Mesh saved = AssetDatabase.LoadAssetAtPath<Mesh>(DurgadiRoadLayoutMeshPath);

                GameObject go = new GameObject("DurgadiRoadLayout");
                go.transform.SetParent(trackRoot, false);
                go.isStatic = true;
                go.AddComponent<MeshFilter>().sharedMesh = saved;
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = matList.ToArray();
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }

            for (int i = 0; i < intermediateMeshes.Count; i++)
            {
                if (intermediateMeshes[i] != null) UnityEngine.Object.DestroyImmediate(intermediateMeshes[i]);
            }
            for (int i = 0; i < tempMeshes.Count; i++)
            {
                if (tempMeshes[i] != null) UnityEngine.Object.DestroyImmediate(tempMeshes[i]);
            }
        }
    }
}
