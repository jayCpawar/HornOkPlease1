using System;
using System.Collections.Generic;
using KalyanRush.Simulation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Ticket 5B Editor tool that populates KalyanVisualDetails inside 02_KalyanLoop.unity with
    /// stylized palette materials, 4-part commercial/residential buildings, single-batch 3D TMP signage,
    /// and 4 hero landmark gates/structures while keeping Road, TrackWall, Checkpoints, and Spline untouched.
    /// </summary>
    public static class KalyanVisualDetailsTool
    {
        public const string VisualStyleAssetPath = "Assets/_Project/Configs/KalyanVisualStyle.asset";
        public const string PaletteFolder = "Assets/_Project/Art/Materials/KalyanPalette";
        public const string DefaultFontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        public const string VisualDetailsRootName = "KalyanVisualDetails";
        private const string OldPlaceholderEnvironmentName = "KalyanEnvironment";

        private const float TrackWallThickness = 0.8f;
        private const int TargetShopSignsCount = 18;

        private struct ShopSignCandidate
        {
            public Transform FasciaParent;
            public float FrontageWidth;
            public float LocalFrontZ;
            public Material FasciaMaterial;
            public byte SectorId;
            public float TrackDistance;
        }

        private struct ExclusionZone
        {
            public Vector3 Center;
            public float Radius;
        }

        [MenuItem("Tools/Kalyan Rush/Apply Kalyan Visual Details")]
        public static void ApplyVisualDetailsMenu()
        {
            string summary = ApplyVisualDetailsInActiveScene();
            Debug.Log("[KalyanVisualDetailsTool] " + summary);
        }

        /// <summary>
        /// Reads existing BakedSplineAsset and TrackRouteConfigSO, ensures the stylized palette and
        /// KalyanVisualStyleSO exist, replaces only decorative buildings/landmarks under KalyanVisualDetails,
        /// and saves the active scene without touching Road, TrackWall, Checkpoints, or Spline.
        /// </summary>
        public static string ApplyVisualDetailsInActiveScene()
        {
            Scene activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
            {
                return "Failed: No valid active scene.";
            }

            BakedSplineAsset baked = AssetDatabase.LoadAssetAtPath<BakedSplineAsset>(KalyanLoopTrackGeneratorWindow.BakedSplineAssetPath);
            TrackRouteConfigSO routeConfig = AssetDatabase.LoadAssetAtPath<TrackRouteConfigSO>(KalyanLoopTrackGeneratorWindow.RouteConfigAssetPath);
            if (baked == null || baked.Positions == null || baked.Positions.Length < 2 || routeConfig == null)
            {
                return "Failed: Run Ticket 5 track generation first so KalyanLoop_BakedSpline.asset and KalyanLoop_RouteConfig.asset exist.";
            }

            KalyanVisualStyleSO style = LoadOrCreateVisualStyleAsset();
            TMP_FontAsset sharedFont = style.SharedFontAsset;
            Material sharedFontMat = sharedFont != null ? sharedFont.material : null;
            if (sharedFont == null || sharedFontMat == null)
            {
                return "Failed: Shared TMP_FontAsset missing at " + DefaultFontPath;
            }

            RemoveOldDecorativeRoots(activeScene);

            GameObject detailsRoot = new GameObject(VisualDetailsRootName);
            detailsRoot.isStatic = true;

            float[] waypointDistances = ComputeWaypointDistances(routeConfig, baked);
            Vector3 loopCentroid = ComputeLoopCentroid(baked);
            List<ExclusionZone> exclusions = new List<ExclusionZone>(16);

            Transform landmarksRoot = new GameObject("HeroLandmarks").transform;
            landmarksRoot.SetParent(detailsRoot.transform, false);
            landmarksRoot.gameObject.isStatic = true;

            BuildDurgadiCircleHero(landmarksRoot, baked, waypointDistances, loopCentroid, style, sharedFont, sharedFontMat, exclusions);
            BuildShivajiChowkHero(landmarksRoot, baked, waypointDistances, loopCentroid, style, sharedFont, sharedFontMat, exclusions);
            BuildApmcMarketHero(landmarksRoot, baked, waypointDistances, loopCentroid, style, sharedFont, sharedFontMat, exclusions);
            BuildFlyoverHero(landmarksRoot, baked, waypointDistances, style, sharedFont, sharedFontMat);

            Transform buildingsRoot = new GameObject("RoadsideBuildings").transform;
            buildingsRoot.SetParent(detailsRoot.transform, false);
            buildingsRoot.gameObject.isStatic = true;

            List<ShopSignCandidate> signCandidates = new List<ShopSignCandidate>(96);
            int buildingCount = BuildUpgradedCityBuildings(buildingsRoot, baked, exclusions, style, signCandidates);
            int shopSignsPlaced = PlaceSelectedShopSigns(signCandidates, style, sharedFont, sharedFontMat);

            Transform[] allChildren = detailsRoot.GetComponentsInChildren<Transform>(true);
            int totalObjects = allChildren.Length;

            EditorSceneManager.MarkSceneDirty(activeScene);
            if (!string.IsNullOrEmpty(activeScene.path))
            {
                EditorSceneManager.SaveScene(activeScene);
            }

            AssetDatabase.SaveAssets();

            return $"Applied KalyanVisualDetails: {totalObjects} objects ({buildingCount} multi-part buildings, {shopSignsPlaced} 3D TMP shop signs, 4 hero landmarks).";
        }

        public static KalyanVisualStyleSO LoadOrCreateVisualStyleAsset()
        {
            EnsureFolderExists("Assets/_Project/Configs");
            EnsureFolderExists(PaletteFolder);

            KalyanVisualStyleSO style = AssetDatabase.LoadAssetAtPath<KalyanVisualStyleSO>(VisualStyleAssetPath);
            bool created = style == null;
            if (created)
            {
                style = ScriptableObject.CreateInstance<KalyanVisualStyleSO>();
                style.ResetTextDefaults();
                AssetDatabase.CreateAsset(style, VisualStyleAssetPath);
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) urpLit = Shader.Find("Standard");

            style.MatFacadeCream = EnsurePaletteMaterial("Mat_Facade_Cream", "#EAE0CC", 0.12f, urpLit, style.MatFacadeCream);
            style.MatFacadeOchre = EnsurePaletteMaterial("Mat_Facade_Ochre", "#D9A95B", 0.12f, urpLit, style.MatFacadeOchre);
            style.MatFacadeTerracotta = EnsurePaletteMaterial("Mat_Facade_Terracotta", "#C46D53", 0.12f, urpLit, style.MatFacadeTerracotta);
            style.MatFacadePastelBlue = EnsurePaletteMaterial("Mat_Facade_PastelBlue", "#8AAEC2", 0.14f, urpLit, style.MatFacadePastelBlue);
            style.MatFacadeConcreteGrey = EnsurePaletteMaterial("Mat_Facade_ConcreteGrey", "#9E9E98", 0.10f, urpLit, style.MatFacadeConcreteGrey);

            style.MatFortBasaltStone = EnsurePaletteMaterial("Mat_Fort_BasaltStone", "#585552", 0.08f, urpLit, style.MatFortBasaltStone);
            style.MatShopShutterDark = EnsurePaletteMaterial("Mat_Shop_ShutterDark", "#383C42", 0.25f, urpLit, style.MatShopShutterDark);
            style.MatRoofShedBlue = EnsurePaletteMaterial("Mat_Roof_ShedBlue", "#3D5A73", 0.22f, urpLit, style.MatRoofShedBlue);
            style.MatSubRoadAsphalt = EnsurePaletteMaterial("Mat_SubRoadAsphalt", "#282B32", 0.14f, urpLit, style.MatSubRoadAsphalt);

            style.MatSignRed = EnsurePaletteMaterial("Mat_Sign_Red", "#C92A2A", 0.28f, urpLit, style.MatSignRed);
            style.MatSignBlue = EnsurePaletteMaterial("Mat_Sign_Blue", "#1C4E80", 0.28f, urpLit, style.MatSignBlue);
            style.MatSignGreen = EnsurePaletteMaterial("Mat_Sign_Green", "#1E6B3A", 0.28f, urpLit, style.MatSignGreen);
            style.MatSignYellow = EnsurePaletteMaterial("Mat_Sign_Yellow", "#EAB308", 0.28f, urpLit, style.MatSignYellow);
            style.MatAccentSaffron = EnsurePaletteMaterial("Mat_Accent_Saffron", "#F97316", 0.30f, urpLit, style.MatAccentSaffron);

            if (style.SharedFontAsset == null)
            {
                style.SharedFontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(DefaultFontPath);
            }

            if (style.ShopNames == null || style.ShopNames.Length == 0)
            {
                style.ShopNames = KalyanVisualStyleSO.CreateDefaultShopNames();
            }

            EditorUtility.SetDirty(style);
            AssetDatabase.SaveAssets();
            return style;
        }

        private static Material EnsurePaletteMaterial(
            string matName,
            string hexColor,
            float smoothness,
            Shader shader,
            Material existingRef)
        {
            string path = PaletteFolder + "/" + matName + ".mat";
            Material mat = existingRef != null ? existingRef : AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = matName };
                if (ColorUtility.TryParseHtmlString(hexColor, out Color col))
                {
                    if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                    if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
                }

                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                mat.enableInstancing = true;
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                bool dirty = false;
                if (!mat.enableInstancing)
                {
                    mat.enableInstancing = true;
                    dirty = true;
                }

                if (ColorUtility.TryParseHtmlString(hexColor, out Color col) && mat.HasProperty("_BaseColor"))
                {
                    if (mat.GetColor("_BaseColor") != col)
                    {
                        mat.SetColor("_BaseColor", col);
                        dirty = true;
                    }
                }

                if (dirty) EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static void BuildDurgadiCircleHero(
            Transform parent,
            BakedSplineAsset baked,
            float[] wpDists,
            Vector3 loopCentroid,
            KalyanVisualStyleSO style,
            TMP_FontAsset font,
            Material sharedFontMat,
            List<ExclusionZone> exclusions)
        {
            Transform root = new GameObject("Hero_Durgadi_Circle").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            // Place the gantry 12m ahead of Waypoint 0 so the Scooty start camera frames the entire arch immediately.
            float gantryDist = (wpDists.Length > 0 ? wpDists[0] : 0f) + 12.0f;
            baked.EvaluateAtDistance(gantryDist, out Vector3 gPos, out Vector3 gTan, out Vector3 gRight, out float gWidth);
            Vector3 flatFwd = new Vector3(gTan.x, 0f, gTan.z).normalized;
            Quaternion roadRot = Quaternion.LookRotation(flatFwd, Vector3.up);

            float pillarOffset = gWidth * 0.5f + 1.45f;
            float archHeight = 6.2f;

            // Side truss pillars (paired front/back columns + cross bracing per side)
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 sideCenter = gPos + gRight * (side * pillarOffset);
                string sTag = side < 0 ? "L" : "R";

                CreateStaticBlock($"Gantry_ColFront_{sTag}", PrimitiveType.Cube, root,
                    sideCenter + flatFwd * 0.65f + Vector3.up * (archHeight * 0.5f), roadRot,
                    new Vector3(0.75f, archHeight + 0.6f, 0.75f), style.MatFortBasaltStone);

                CreateStaticBlock($"Gantry_ColBack_{sTag}", PrimitiveType.Cube, root,
                    sideCenter - flatFwd * 0.65f + Vector3.up * (archHeight * 0.5f), roadRot,
                    new Vector3(0.75f, archHeight + 0.6f, 0.75f), style.MatFortBasaltStone);

                // Horizontal truss rungs
                for (int rung = 0; rung < 3; rung++)
                {
                    float rungY = 1.6f + rung * 1.9f;
                    CreateStaticBlock($"Gantry_Rung_{sTag}_{rung}", PrimitiveType.Cube, root,
                        sideCenter + Vector3.up * rungY, roadRot,
                        new Vector3(0.45f, 0.32f, 1.55f), style.MatFacadeConcreteGrey);
                }
            }

            // Overhead bridge truss & signboard (TopGirder sits cleanly above SignTrimTop)
            CreateStaticBlock("Gantry_TopGirder", PrimitiveType.Cube, root,
                gPos + Vector3.up * (archHeight + 1.38f), roadRot,
                new Vector3(gWidth + 4.4f, 0.72f, 2.0f), style.MatFacadeConcreteGrey);

            CreateStaticBlock("Gantry_SignBacking", PrimitiveType.Cube, root,
                gPos + Vector3.up * (archHeight + 0.10f), roadRot,
                new Vector3(gWidth + 1.2f, 1.45f, 1.75f), style.MatSignBlue);

            CreateStaticBlock("Gantry_SignTrimTop", PrimitiveType.Cube, root,
                gPos + Vector3.up * (archHeight + 0.90f), roadRot,
                new Vector3(gWidth + 1.4f, 0.22f, 1.90f), style.MatSignYellow);

            CreateStaticBlock("Gantry_SignTrimBot", PrimitiveType.Cube, root,
                gPos + Vector3.up * (archHeight - 0.68f), roadRot,
                new Vector3(gWidth + 1.4f, 0.22f, 1.90f), style.MatSignYellow);

            string durgadiTitle = string.IsNullOrWhiteSpace(style.DurgadiTitle) ? "DURGADI CIRCLE" : style.DurgadiTitle;
            Vector2 bannerSize = new Vector2(gWidth - 0.5f, 1.15f);

            // Front face (-flatFwd facing approaching start player) & back face (+flatFwd for lap finish approach)
            CreateSignText("Gantry_LabelFront", root,
                gPos + Vector3.up * (archHeight + 0.10f) - flatFwd * 0.92f,
                Quaternion.LookRotation(flatFwd, Vector3.up),
                bannerSize, durgadiTitle, Color.white, 1.5f, 10.5f, font, sharedFontMat);

            CreateSignText("Gantry_LabelBack", root,
                gPos + Vector3.up * (archHeight + 0.10f) + flatFwd * 0.92f,
                Quaternion.LookRotation(-flatFwd, Vector3.up),
                bannerSize, durgadiTitle, Color.white, 1.5f, 10.5f, font, sharedFontMat);

            // Stylized Durgadi Fort basalt rampart wall with battlements + 2 saffron flagpoles on outer curve
            float fortDist = gantryDist + 24f;
            baked.EvaluateAtDistance(fortDist, out Vector3 fPos, out Vector3 fTan, out Vector3 fRight, out float fWidth);
            Vector3 fFwd = new Vector3(fTan.x, 0f, fTan.z).normalized;
            Quaternion fRot = Quaternion.LookRotation(fFwd, Vector3.up);
            float outerSign = GetOuterSideSign(fPos, fRight, loopCentroid);
            Vector3 outerVec = fRight * outerSign;

            Vector3 fortCenter = fPos + outerVec * (fWidth * 0.5f + 16.5f);
            fortCenter.y = 0f;
            if (IsClearOfTrack(fortCenter, 13.0f, baked))
            {
                exclusions.Add(new ExclusionZone { Center = fortCenter, Radius = 24.0f });

                CreateStaticBlock("DurgadiFort_BasePlinth", PrimitiveType.Cube, root,
                    fortCenter + Vector3.up * 1.1f, fRot,
                    new Vector3(8.5f, 2.2f, 38.0f), style.MatFortBasaltStone);

                CreateStaticBlock("DurgadiFort_CurtainWall", PrimitiveType.Cube, root,
                    fortCenter + Vector3.up * 4.4f, fRot,
                    new Vector3(6.2f, 5.2f, 34.0f), style.MatFortBasaltStone);

                // Two bastion towers
                for (int b = -1; b <= 1; b += 2)
                {
                    Vector3 bPos = fortCenter + fFwd * (b * 16.5f);
                    CreateStaticBlock($"DurgadiFort_Bastion_{(b < 0 ? "S" : "N")}", PrimitiveType.Cylinder, root,
                        bPos + Vector3.up * 4.6f, Quaternion.identity,
                        new Vector3(6.8f, 4.6f, 6.8f), style.MatFortBasaltStone);

                    CreateStaticBlock($"DurgadiFort_BastionCrown_{(b < 0 ? "S" : "N")}", PrimitiveType.Cylinder, root,
                        bPos + Vector3.up * 9.35f, Quaternion.identity,
                        new Vector3(7.3f, 0.35f, 7.3f), style.MatFacadeConcreteGrey);
                }

                // Merlon battlements along top edge
                for (int m = -3; m <= 3; m++)
                {
                    Vector3 mPos = fortCenter - outerVec * 2.5f + fFwd * (m * 4.6f) + Vector3.up * 7.65f;
                    CreateStaticBlock($"DurgadiFort_Battlement_{m + 3}", PrimitiveType.Cube, root,
                        mPos, fRot, new Vector3(1.2f, 1.3f, 2.4f), style.MatFortBasaltStone);
                }

                // 2 Saffron flagpole blocks perched on rampart towers/wall
                for (int fp = 0; fp < 2; fp++)
                {
                    Vector3 poleBase = fortCenter - outerVec * 1.4f + fFwd * ((fp == 0 ? -9.5f : 9.5f)) + Vector3.up * 7.0f;
                    CreateStaticBlock($"DurgadiFort_Flagpole_{fp}", PrimitiveType.Cylinder, root,
                        poleBase + Vector3.up * 3.0f, Quaternion.identity,
                        new Vector3(0.24f, 3.0f, 0.24f), style.MatFacadeConcreteGrey);

                    CreateStaticBlock($"DurgadiFort_SaffronFlag_{fp}", PrimitiveType.Cube, root,
                        poleBase + Vector3.up * 5.2f + fFwd * 1.15f, fRot,
                        new Vector3(0.18f, 1.45f, 2.3f), style.MatAccentSaffron);
                }
            }
        }

        private static void BuildShivajiChowkHero(
            Transform parent,
            BakedSplineAsset baked,
            float[] wpDists,
            Vector3 loopCentroid,
            KalyanVisualStyleSO style,
            TMP_FontAsset font,
            Material sharedFontMat,
            List<ExclusionZone> exclusions)
        {
            if (wpDists.Length <= 3) return;

            Transform root = new GameObject("Hero_Shivaji_Maharaj_Chowk").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float d3 = wpDists[3];
            baked.EvaluateAtDistance(d3, out Vector3 pos, out Vector3 tan, out Vector3 right, out float width);
            Vector3 flatFwd = new Vector3(tan.x, 0f, tan.z).normalized;
            float outerSign = GetOuterSideSign(pos, right, loopCentroid);
            float innerSign = -outerSign;

            Vector3 pedCenter = pos + right * (innerSign * (width * 0.5f + 5.6f));
            pedCenter.y = 0f;
            if (!IsClearOfTrack(pedCenter, 4.2f, baked))
            {
                pedCenter = pos + right * (outerSign * (width * 0.5f + 5.6f));
                pedCenter.y = 0f;
            }

            if (IsClearOfTrack(pedCenter, 4.0f, baked))
            {
                exclusions.Add(new ExclusionZone { Center = pedCenter, Radius = 10.0f });

                Vector3 faceRoadDir = (pos - pedCenter);
                faceRoadDir.y = 0f;
                Quaternion lookRoad = faceRoadDir.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(faceRoadDir.normalized, Vector3.up)
                    : Quaternion.LookRotation(flatFwd, Vector3.up);

                // Multi-tiered monument pedestal (basalt + concrete + saffron crown)
                CreateStaticBlock("ShivajiChowk_StepBase", PrimitiveType.Cube, root,
                    pedCenter + Vector3.up * 0.65f, lookRoad,
                    new Vector3(6.6f, 1.3f, 6.6f), style.MatFortBasaltStone);

                CreateStaticBlock("ShivajiChowk_MidTier", PrimitiveType.Cube, root,
                    pedCenter + Vector3.up * 1.95f, lookRoad,
                    new Vector3(4.6f, 1.3f, 4.6f), style.MatFacadeConcreteGrey);

                CreateStaticBlock("ShivajiChowk_UpperShaft", PrimitiveType.Cube, root,
                    pedCenter + Vector3.up * 4.35f, lookRoad,
                    new Vector3(2.8f, 3.5f, 2.8f), style.MatFortBasaltStone);

                CreateStaticBlock("ShivajiChowk_SaffronCap", PrimitiveType.Cube, root,
                    pedCenter + Vector3.up * 6.55f, lookRoad,
                    new Vector3(3.3f, 1.0f, 3.3f), style.MatAccentSaffron);

                CreateStaticBlock("ShivajiChowk_SaffronSpire", PrimitiveType.Cube, root,
                    pedCenter + Vector3.up * 7.65f, lookRoad,
                    new Vector3(1.1f, 1.3f, 1.1f), style.MatAccentSaffron);

                // Monument landmark signboard oriented toward approaching road traffic (-flatFwd / road diagonal)
                Vector3 signBoardDir = (faceRoadDir.normalized - flatFwd * 0.5f).normalized;
                Quaternion signRot = Quaternion.LookRotation(signBoardDir, Vector3.up);
                Vector3 boardPos = pedCenter + signBoardDir * 2.55f + Vector3.up * 2.35f;

                CreateStaticBlock("ShivajiChowk_SignBoard", PrimitiveType.Cube, root,
                    boardPos, signRot, new Vector3(4.4f, 1.25f, 0.35f), style.MatSignBlue);

                CreateStaticBlock("ShivajiChowk_SignBorder", PrimitiveType.Cube, root,
                    boardPos + Vector3.up * 0.72f, signRot, new Vector3(4.6f, 0.22f, 0.42f), style.MatAccentSaffron);

                string title = string.IsNullOrWhiteSpace(style.ShivajiChowkTitle) ? "SHIVAJI MAHARAJ CHOWK" : style.ShivajiChowkTitle;
                CreateSignText("ShivajiChowk_Label", root,
                    boardPos + signBoardDir * 0.20f,
                    Quaternion.LookRotation(-signBoardDir, Vector3.up),
                    new Vector2(4.0f, 1.0f), title, Color.white, 1.2f, 4.8f, font, sharedFontMat);
            }
        }

        private static void BuildApmcMarketHero(
            Transform parent,
            BakedSplineAsset baked,
            float[] wpDists,
            Vector3 loopCentroid,
            KalyanVisualStyleSO style,
            TMP_FontAsset font,
            Material sharedFontMat,
            List<ExclusionZone> exclusions)
        {
            if (wpDists.Length <= 5) return;

            Transform root = new GameObject("Hero_APMC_Market").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float d5 = wpDists[5];
            baked.EvaluateAtDistance(d5, out Vector3 pos, out Vector3 tan, out Vector3 right, out float width);
            Vector3 flatFwd = new Vector3(tan.x, 0f, tan.z).normalized;
            float outerSign = GetOuterSideSign(pos, right, loopCentroid);
            Vector3 marketSide = right * outerSign;

            // Orient gate directly facing the road from the market side (+Z toward road center)
            Quaternion facingRoadRot = Quaternion.LookRotation(-marketSide, Vector3.up);

            // Grand wide double-pillar Entrance Gate beside the market edge
            Vector3 gateCenter = pos + marketSide * (width * 0.5f + 4.4f);
            gateCenter.y = 0f;
            if (IsClearOfTrack(gateCenter, 3.0f, baked))
            {
                exclusions.Add(new ExclusionZone { Center = gateCenter, Radius = 14.0f });

                for (int p = -1; p <= 1; p += 2)
                {
                    Vector3 pierBase = gateCenter + flatFwd * (p * 9.5f);
                    string tag = p < 0 ? "A" : "B";

                    CreateStaticBlock($"APMC_GateBase_{tag}", PrimitiveType.Cube, root,
                        pierBase + Vector3.up * 1.1f, facingRoadRot,
                        new Vector3(2.4f, 2.2f, 2.4f), style.MatFortBasaltStone);

                    CreateStaticBlock($"APMC_GatePillarInner_{tag}", PrimitiveType.Cube, root,
                        pierBase - flatFwd * 0.45f + Vector3.up * 4.4f, facingRoadRot,
                        new Vector3(0.85f, 4.6f, 1.45f), style.MatFacadeCream);

                    CreateStaticBlock($"APMC_GatePillarOuter_{tag}", PrimitiveType.Cube, root,
                        pierBase + flatFwd * 0.45f + Vector3.up * 4.4f, facingRoadRot,
                        new Vector3(0.85f, 4.6f, 1.45f), style.MatFacadeCream);
                }

                // Bold Green & Yellow APMC signboard spanning the double-pillar gate
                CreateStaticBlock("APMC_GateMainBoard", PrimitiveType.Cube, root,
                    gateCenter + Vector3.up * 6.5f, facingRoadRot,
                    new Vector3(21.4f, 2.1f, 1.5f), style.MatSignGreen);

                CreateStaticBlock("APMC_GateYellowTop", PrimitiveType.Cube, root,
                    gateCenter + Vector3.up * 7.72f, facingRoadRot,
                    new Vector3(21.8f, 0.38f, 1.65f), style.MatSignYellow);

                CreateStaticBlock("APMC_GateYellowBot", PrimitiveType.Cube, root,
                    gateCenter + Vector3.up * 5.28f, facingRoadRot,
                    new Vector3(21.8f, 0.34f, 1.65f), style.MatSignYellow);

                string apmcTitle = string.IsNullOrWhiteSpace(style.ApmcTitle) ? "APMC MARKET KALYAN" : style.ApmcTitle;
                CreateSignText("APMC_GateLabel", root,
                    gateCenter - marketSide * 0.78f + Vector3.up * 6.5f,
                    Quaternion.LookRotation(marketSide, Vector3.up),
                    new Vector2(19.5f, 1.65f), apmcTitle, Color.white, 1.5f, 10.5f, font, sharedFontMat);
            }

            // Flanking wholesale market sheds with Mat_Roof_ShedBlue
            for (int bay = -1; bay <= 1; bay++)
            {
                float bayDist = d5 + bay * 20.0f;
                baked.EvaluateAtDistance(bayDist, out Vector3 bPos, out Vector3 bTan, out Vector3 bRight, out float bW);
                Vector3 bFwd = new Vector3(bTan.x, 0f, bTan.z).normalized;
                float sideSign = GetOuterSideSign(bPos, bRight, loopCentroid);
                Vector3 outDir = bRight * sideSign;
                Quaternion shedRot = Quaternion.LookRotation(-outDir, Vector3.up);

                Vector3 shedCenter = bPos + outDir * (bW * 0.5f + 16.0f);
                shedCenter.y = 0f;
                if (!IsClearOfTrack(shedCenter, 10.5f, baked)) continue;

                exclusions.Add(new ExclusionZone { Center = shedCenter, Radius = 13.0f });

                // Concrete market floor slab
                CreateStaticBlock($"APMC_ShedPlatform_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter + Vector3.up * 0.35f, shedRot,
                    new Vector3(16.0f, 0.7f, 14.0f), style.MatFacadeConcreteGrey);

                // Dark steel support columns
                for (int cX = -1; cX <= 1; cX += 2)
                {
                    for (int cZ = -1; cZ <= 1; cZ += 2)
                    {
                        Vector3 colPos = shedCenter + bFwd * (cX * 6.6f) + outDir * (cZ * 5.6f) + Vector3.up * 2.5f;
                        CreateStaticBlock($"APMC_ShedCol_{bay + 1}_{cX}_{cZ}", PrimitiveType.Cube, root,
                            colPos, shedRot, new Vector3(0.55f, 4.4f, 0.55f), style.MatShopShutterDark);
                    }
                }

                // Mat_Roof_ShedBlue pitched canopy roof + overhang trim
                CreateStaticBlock($"APMC_ShedRoofMain_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter + Vector3.up * 5.1f, shedRot,
                    new Vector3(17.5f, 0.65f, 15.6f), style.MatRoofShedBlue);

                CreateStaticBlock($"APMC_ShedRoofCap_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter + Vector3.up * 5.75f, shedRot,
                    new Vector3(17.0f, 0.65f, 7.8f), style.MatRoofShedBlue);

                CreateStaticBlock($"APMC_ShedSignTrim_{bay + 1}", PrimitiveType.Cube, root,
                    shedCenter - outDir * 7.85f + Vector3.up * 4.9f, shedRot,
                    new Vector3(17.5f, 0.45f, 0.35f), style.MatSignYellow);
            }

            // 3 clusters of stacked produce crate cubes beside the market edge (zero colliders, safely outside TrackWall)
            Material[] crateMats = { style.MatAccentSaffron, style.MatSignGreen, style.MatFacadeOchre, style.MatSignRed };
            for (int cl = 0; cl < 3; cl++)
            {
                float cDist = d5 + (cl - 1) * 16.0f + 7.5f;
                baked.EvaluateAtDistance(cDist, out Vector3 cPos, out Vector3 cTan, out Vector3 cRight, out float cW);
                float sideSign = GetOuterSideSign(cPos, cRight, loopCentroid);
                Vector3 clusterBase = cPos + cRight * (sideSign * (cW * 0.5f + 3.2f));
                clusterBase.y = 0f;

                if (!IsClearOfTrack(clusterBase, 2.2f, baked)) continue;

                Quaternion cRot = Quaternion.LookRotation(new Vector3(cTan.x, 0f, cTan.z).normalized, Vector3.up);
                Transform cluster = new GameObject($"APMC_CrateCluster_{cl}").transform;
                cluster.SetParent(root, false);
                cluster.gameObject.isStatic = true;

                // Base row (4 crates) + top stacked row (2 crates)
                Vector3[] crateOffsets =
                {
                    new Vector3(-0.6f, 0.45f, -0.6f),
                    new Vector3( 0.6f, 0.45f, -0.55f),
                    new Vector3(-0.5f, 0.45f,  0.6f),
                    new Vector3( 0.6f, 0.45f,  0.55f),
                    new Vector3(-0.15f, 1.30f, -0.15f),
                    new Vector3( 0.55f, 1.25f,  0.40f)
                };

                for (int k = 0; k < crateOffsets.Length; k++)
                {
                    Vector3 worldOffset = cRot * crateOffsets[k];
                    Quaternion crateRot = cRot * Quaternion.Euler(0f, (k * 23f + cl * 17f) % 45f, 0f);
                    float sz = (k < 4) ? 0.92f : 0.80f;
                    CreateStaticBlock($"Crate_{cl}_{k}", PrimitiveType.Cube, cluster,
                        clusterBase + worldOffset, crateRot,
                        new Vector3(sz, sz * 0.95f, sz), crateMats[(cl + k) % crateMats.Length]);
                }
            }
        }

        private static void BuildFlyoverHero(
            Transform parent,
            BakedSplineAsset baked,
            float[] wpDists,
            KalyanVisualStyleSO style,
            TMP_FontAsset font,
            Material sharedFontMat)
        {
            Transform root = new GameObject("Hero_Flyover").transform;
            root.SetParent(parent, false);
            root.gameObject.isStatic = true;

            float totalLength = baked.TotalLength;

            // 1. Concrete support pier columns extending from elevated deck down to Y = 0 every 25m
            int pierIdx = 0;
            for (float d = 0f; d < totalLength; d += 25.0f)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tan, out _, out float width);
                if (pos.y < 1.5f) continue;

                Quaternion roadRot = Quaternion.LookRotation(new Vector3(tan.x, 0f, tan.z).normalized, Vector3.up);
                float deckBottomY = Mathf.Max(0.4f, pos.y - 0.65f);

                CreateStaticBlock($"FlyoverPier_Cap_{pierIdx:00}", PrimitiveType.Cube, root,
                    new Vector3(pos.x, Mathf.Max(0.3f, pos.y - 0.9f), pos.z), roadRot,
                    new Vector3(width * 0.68f, 0.9f, 2.0f), style.MatFacadeConcreteGrey);

                CreateStaticBlock($"FlyoverPier_Col_{pierIdx:00}", PrimitiveType.Cube, root,
                    new Vector3(pos.x, deckBottomY * 0.5f, pos.z), roadRot,
                    new Vector3(2.2f, deckBottomY, 1.9f), style.MatFacadeConcreteGrey);

                CreateStaticBlock($"FlyoverPier_Plinth_{pierIdx:00}", PrimitiveType.Cube, root,
                    new Vector3(pos.x, 0.45f, pos.z), roadRot,
                    new Vector3(3.1f, 0.9f, 2.8f), style.MatFortBasaltStone);

                pierIdx++;
            }

            // 2. Overhead highway-style green gantry sign ("DURGADI CIRCLE  ^  KALYAN WEST") on Flyover Deck
            float gantryDist = (wpDists.Length > 7) ? (wpDists[6] + wpDists[7]) * 0.5f : totalLength * 0.78f;
            baked.EvaluateAtDistance(gantryDist, out Vector3 hgPos, out Vector3 hgTan, out Vector3 hgRight, out float hgWidth);
            Vector3 hgFwd = new Vector3(hgTan.x, 0f, hgTan.z).normalized;
            Quaternion hgRot = Quaternion.LookRotation(hgFwd, Vector3.up);
            float hgLegOffset = hgWidth * 0.5f + 1.2f;
            float hgBeamHeight = 5.6f;

            CreateStaticBlock("FlyoverGantry_LegL", PrimitiveType.Cube, root,
                hgPos - hgRight * hgLegOffset + Vector3.up * ((hgBeamHeight + 1.5f) * 0.5f), hgRot,
                new Vector3(0.7f, hgBeamHeight + 1.8f, 0.7f), style.MatFacadeConcreteGrey);

            CreateStaticBlock("FlyoverGantry_LegR", PrimitiveType.Cube, root,
                hgPos + hgRight * hgLegOffset + Vector3.up * ((hgBeamHeight + 1.5f) * 0.5f), hgRot,
                new Vector3(0.7f, hgBeamHeight + 1.8f, 0.7f), style.MatFacadeConcreteGrey);

            // Top structural portal beam positioned above GreenBoard so nothing occludes the sign face
            CreateStaticBlock("FlyoverGantry_Beam", PrimitiveType.Cube, root,
                hgPos + Vector3.up * (hgBeamHeight + 1.25f), hgRot,
                new Vector3(hgWidth + 3.2f, 0.62f, 0.85f), style.MatFacadeConcreteGrey);

            CreateStaticBlock("FlyoverGantry_GreenBoard", PrimitiveType.Cube, root,
                hgPos + Vector3.up * (hgBeamHeight - 0.15f), hgRot,
                new Vector3(hgWidth - 0.8f, 2.05f, 0.45f), style.MatSignGreen);

            CreateStaticBlock("FlyoverGantry_YellowStrip", PrimitiveType.Cube, root,
                hgPos + Vector3.up * (hgBeamHeight + 0.92f), hgRot,
                new Vector3(hgWidth - 0.6f, 0.22f, 0.52f), style.MatSignYellow);

            // Upward highway arrow emblem mounted on the front face of the top portal beam
            Vector3 arrowBase = hgPos + Vector3.up * (hgBeamHeight + 1.15f) - hgFwd * 0.55f;
            CreateStaticBlock("FlyoverGantry_ArrowStem", PrimitiveType.Cube, root,
                arrowBase + Vector3.up * 0.18f, hgRot, new Vector3(0.30f, 0.52f, 0.22f), style.MatSignYellow);
            CreateStaticBlock("FlyoverGantry_ArrowHead", PrimitiveType.Cube, root,
                arrowBase + Vector3.up * 0.48f, hgRot * Quaternion.Euler(0f, 0f, 45f),
                new Vector3(0.52f, 0.52f, 0.24f), style.MatSignYellow);

            string flyoverTitle = string.IsNullOrWhiteSpace(style.FlyoverGantryTitle)
                ? "DURGADI CIRCLE  ^  KALYAN WEST"
                : style.FlyoverGantryTitle;

            CreateSignText("FlyoverGantry_Label", root,
                hgPos + Vector3.up * (hgBeamHeight - 0.15f) - hgFwd * 0.26f,
                Quaternion.LookRotation(hgFwd, Vector3.up),
                new Vector2(hgWidth - 1.6f, 1.55f), flyoverTitle, Color.white, 1.5f, 9.5f, font, sharedFontMat);

            // 3. Yellow-and-black striped ramp entry blocks along Flyover climb onset (Y between 0.35m and 3.8m)
            int stripeIdx = 0;
            for (float d = 0f; d < totalLength; d += 6.0f)
            {
                baked.EvaluateAtDistance(d, out Vector3 p, out Vector3 t, out Vector3 r, out float w);
                if (p.y < 0.35f || p.y > 3.8f || t.y <= 0.005f) continue;

                Quaternion rRot = Quaternion.LookRotation(t.normalized, Vector3.up);
                Material stripeMat = (stripeIdx % 2 == 0) ? style.MatSignYellow : style.MatShopShutterDark;
                float lat = w * 0.5f + 0.55f;

                CreateStaticBlock($"RampStripe_L_{stripeIdx:00}", PrimitiveType.Cube, root,
                    p - r * lat + Vector3.up * 0.95f, rRot, new Vector3(0.45f, 1.35f, 2.6f), stripeMat);

                CreateStaticBlock($"RampStripe_R_{stripeIdx:00}", PrimitiveType.Cube, root,
                    p + r * lat + Vector3.up * 0.95f, rRot, new Vector3(0.45f, 1.35f, 2.6f), stripeMat);

                stripeIdx++;
            }

            // 4. Minimalist native-primitive street lamp poles every 35m along elevated stretch (Y > 1.2m)
            int lampIdx = 0;
            for (float d = 0f; d < totalLength; d += 35.0f)
            {
                baked.EvaluateAtDistance(d, out Vector3 p, out Vector3 t, out Vector3 r, out float w);
                if (p.y <= 1.2f) continue;

                float sideSign = (lampIdx % 2 == 0) ? -1f : +1f;
                Vector3 flatT = new Vector3(t.x, 0f, t.z).normalized;
                Quaternion lRot = Quaternion.LookRotation(flatT, Vector3.up);
                float poleLat = w * 0.5f + 0.72f;
                Vector3 poleBase = p + r * (sideSign * poleLat);

                CreateStaticBlock($"FlyoverLamp_Pole_{lampIdx:00}", PrimitiveType.Cylinder, root,
                    poleBase + Vector3.up * 3.1f, Quaternion.identity,
                    new Vector3(0.22f, 2.8f, 0.22f), style.MatFacadeConcreteGrey);

                CreateStaticBlock($"FlyoverLamp_Arm_{lampIdx:00}", PrimitiveType.Cube, root,
                    poleBase - r * (sideSign * 0.85f) + Vector3.up * 5.85f, lRot,
                    new Vector3(1.8f, 0.16f, 0.18f), style.MatFacadeConcreteGrey);

                CreateStaticBlock($"FlyoverLamp_Head_{lampIdx:00}", PrimitiveType.Cube, root,
                    poleBase - r * (sideSign * 1.55f) + Vector3.up * 5.72f, lRot,
                    new Vector3(0.65f, 0.18f, 0.35f), style.MatSignYellow);

                lampIdx++;
            }
        }

        private static int BuildUpgradedCityBuildings(
            Transform parent,
            BakedSplineAsset baked,
            List<ExclusionZone> exclusions,
            KalyanVisualStyleSO style,
            List<ShopSignCandidate> signCandidates)
        {
            const float stepMeters = 16.5f;
            System.Random rng = new System.Random(2026052);
            float totalLength = baked.TotalLength;
            int buildingIdx = 0;

            Material[] signPalette =
            {
                style.MatSignRed,
                style.MatSignBlue,
                style.MatSignYellow,
                style.MatSignGreen
            };

            for (float d = 28.0f; d < totalLength - 28.0f; d += stepMeters)
            {
                baked.EvaluateAtDistance(d, out Vector3 pos, out Vector3 tangent, out Vector3 right, out float width);

                // Skip buildings on the elevated flyover deck for clean open sightlines.
                if (pos.y > 1.8f) continue;

                byte sectorId = baked.EvaluateSectorAtDistance(d);
                if (sectorId == 2) continue;

                Vector3 flatTan = new Vector3(tangent.x, 0f, tangent.z);
                if (flatTan.sqrMagnitude < 0.001f) continue;
                flatTan.Normalize();

                bool isSector2Squeeze = (sectorId == 1);
                float spawnChance = isSector2Squeeze ? 0.94f : (sectorId == 0 ? 0.80f : 0.55f);

                for (int side = -1; side <= 1; side += 2)
                {
                    if ((float)rng.NextDouble() > spawnChance) continue;

                    float frontageW = isSector2Squeeze
                        ? 7.5f + (float)rng.NextDouble() * 4.5f
                        : 9.0f + (float)rng.NextDouble() * 5.5f;
                    float depthZ = isSector2Squeeze
                        ? 7.5f + (float)rng.NextDouble() * 3.5f
                        : 9.0f + (float)rng.NextDouble() * 5.0f;

                    float setbackBehindWall = isSector2Squeeze
                        ? 1.9f + (float)rng.NextDouble() * 1.1f
                        : 3.3f + (float)rng.NextDouble() * 3.5f;

                    int upperStoreys = isSector2Squeeze
                        ? rng.Next(1, 3)  // 2 to 3 total storeys (tight bazaar street scale)
                        : rng.Next(3, 6); // 4 to 6 total storeys in Sector 1

                    float lateralOffset = width * 0.5f + TrackWallThickness + setbackBehindWall + depthZ * 0.5f;
                    Vector3 bPos = pos + right * (side * lateralOffset);
                    bPos.y = 0f;

                    float clearRadius = Mathf.Sqrt(frontageW * frontageW + depthZ * depthZ) * 0.5f + 0.6f;
                    if (!IsClearOfTrack(bPos, clearRadius, baked)) continue;
                    if (OverlapsExclusions(bPos, clearRadius, exclusions)) continue;

                    Vector3 toRoad = -right * side;
                    Quaternion lookRoad = Quaternion.LookRotation(toRoad, Vector3.up);

                    Material facadeMat = PickSectorWeightedFacade(rng, sectorId, style);
                    Material fasciaMat = signPalette[(buildingIdx + (side > 0 ? 1 : 0)) % signPalette.Length];

                    GameObject bRoot = new GameObject($"Bldg_{buildingIdx:000}_{(side < 0 ? "L" : "R")}_S{sectorId + 1}");
                    bRoot.transform.SetParent(parent, false);
                    bRoot.transform.SetPositionAndRotation(bPos, lookRoad);
                    bRoot.isStatic = true;

                    float nomFrontZ = depthZ * 0.5f;

                    // (a) Ground-floor commercial base + side piers framing recessed shutter
                    CreateStaticLocalCube("GroundCore", bRoot.transform,
                        new Vector3(0f, 1.9f, -0.25f),
                        new Vector3(frontageW, 3.8f, depthZ - 0.5f), style.MatFacadeConcreteGrey);

                    CreateStaticLocalCube("GroundPierL", bRoot.transform,
                        new Vector3(-frontageW * 0.44f, 1.9f, nomFrontZ - 0.22f),
                        new Vector3(frontageW * 0.12f, 3.8f, 0.44f), facadeMat);

                    CreateStaticLocalCube("GroundPierR", bRoot.transform,
                        new Vector3(+frontageW * 0.44f, 1.9f, nomFrontZ - 0.22f),
                        new Vector3(frontageW * 0.12f, 3.8f, 0.44f), facadeMat);

                    CreateStaticLocalCube("ShopShutter", bRoot.transform,
                        new Vector3(0f, 1.45f, nomFrontZ - 0.36f),
                        new Vector3(frontageW * 0.76f, 2.75f, 0.28f), style.MatShopShutterDark);

                    // (b) Protruding thin awning / chajja slab above ground floor
                    Material chajjaMat = (buildingIdx % 3 == 0) ? style.MatRoofShedBlue : style.MatFacadeConcreteGrey;
                    CreateStaticLocalCube("ChajjaAwning", bRoot.transform,
                        new Vector3(0f, 3.92f, nomFrontZ + 0.55f),
                        new Vector3(frontageW, 0.22f, 1.30f), chajjaMat);

                    // (d) Colored shop fascia board mounted above ground-floor shop facing the road
                    CreateStaticLocalCube("ShopFasciaBoard", bRoot.transform,
                        new Vector3(0f, 3.35f, nomFrontZ + 0.08f),
                        new Vector3(frontageW * 0.88f, 0.78f, 0.22f), fasciaMat);

                    // (c) Upper residential storeys + dark recessed window strips + top roof parapet rim
                    const float floorHeight = 3.15f;
                    float upperH = upperStoreys * floorHeight;
                    float upperFrontZ = nomFrontZ - 0.16f;

                    CreateStaticLocalCube("UpperFacade", bRoot.transform,
                        new Vector3(0f, 4.03f + upperH * 0.5f, -0.08f),
                        new Vector3(frontageW * 0.96f, upperH, depthZ - 0.16f), facadeMat);

                    for (int f = 0; f < upperStoreys; f++)
                    {
                        float winY = 4.03f + f * floorHeight + floorHeight * 0.52f;
                        CreateStaticLocalCube($"WindowStrip_{f}", bRoot.transform,
                            new Vector3(0f, winY, upperFrontZ + 0.03f),
                            new Vector3(frontageW * 0.76f, 0.95f, 0.10f), style.MatShopShutterDark);
                    }

                    CreateStaticLocalCube("RoofParapetRim", bRoot.transform,
                        new Vector3(0f, 4.03f + upperH + 0.30f, -0.08f),
                        new Vector3(frontageW * 1.02f, 0.60f, depthZ - 0.04f), style.MatFacadeConcreteGrey);

                    signCandidates.Add(new ShopSignCandidate
                    {
                        FasciaParent = bRoot.transform,
                        FrontageWidth = frontageW,
                        LocalFrontZ = nomFrontZ + 0.21f,
                        FasciaMaterial = fasciaMat,
                        SectorId = sectorId,
                        TrackDistance = d
                    });

                    exclusions.Add(new ExclusionZone { Center = bPos, Radius = clearRadius * 0.85f });
                    buildingIdx++;
                }
            }

            return buildingIdx;
        }

        private static int PlaceSelectedShopSigns(
            List<ShopSignCandidate> candidates,
            KalyanVisualStyleSO style,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
        {
            if (candidates.Count == 0 || style.ShopNames == null || style.ShopNames.Length == 0)
            {
                return 0;
            }

            // Separate Sector 2 (index 1: Shivaji Chowk -> Bail Bazar -> APMC) and other commercial strips
            List<ShopSignCandidate> sector2 = new List<ShopSignCandidate>(candidates.Count);
            List<ShopSignCandidate> otherSectors = new List<ShopSignCandidate>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].SectorId == 1) sector2.Add(candidates[i]);
                else otherSectors.Add(candidates[i]);
            }

            List<ShopSignCandidate> chosen = new List<ShopSignCandidate>(TargetShopSignsCount);

            // Concentrate ~15 labels inside Sector 2 and ~3 in Sector 1 for ~18 total signs
            int sector2Quota = Mathf.Min(15, sector2.Count);
            if (sector2Quota > 0)
            {
                float step = sector2.Count / (float)sector2Quota;
                for (int i = 0; i < sector2Quota; i++)
                {
                    chosen.Add(sector2[Mathf.Clamp(Mathf.FloorToInt(i * step), 0, sector2.Count - 1)]);
                }
            }

            int remainingQuota = Mathf.Min(TargetShopSignsCount - chosen.Count, otherSectors.Count);
            if (remainingQuota > 0)
            {
                float step = otherSectors.Count / (float)remainingQuota;
                for (int i = 0; i < remainingQuota; i++)
                {
                    chosen.Add(otherSectors[Mathf.Clamp(Mathf.FloorToInt(i * step), 0, otherSectors.Count - 1)]);
                }
            }

            Quaternion localFaceRoad = Quaternion.Euler(0f, 180f, 0f);
            Color32 darkInk = new Color32(28, 30, 36, 255);

            for (int i = 0; i < chosen.Count; i++)
            {
                ShopSignCandidate cand = chosen[i];
                string shopName = style.ShopNames[i % style.ShopNames.Length];
                Color textCol = (cand.FasciaMaterial == style.MatSignYellow) ? darkInk : Color.white;

                GameObject labelObj = new GameObject($"ShopSignLabel_{i:00}");
                labelObj.transform.SetParent(cand.FasciaParent, false);
                labelObj.transform.localPosition = new Vector3(0f, 3.35f, cand.LocalFrontZ);
                labelObj.transform.localRotation = localFaceRoad;
                labelObj.isStatic = true;

                ConfigureSharedTmpComponent(
                    labelObj,
                    new Vector2(cand.FrontageWidth * 0.80f, 0.64f),
                    shopName,
                    textCol,
                    1.1f,
                    5.2f,
                    sharedFont,
                    sharedFontMat);
            }

            return chosen.Count;
        }

        private static Material PickSectorWeightedFacade(System.Random rng, byte sectorId, KalyanVisualStyleSO style)
        {
            double roll = rng.NextDouble();
            if (sectorId == 0)
            {
                // Sector 1 (wide avenues): Cream, PastelBlue, Ochre dominant
                if (roll < 0.35) return style.MatFacadeCream;
                if (roll < 0.60) return style.MatFacadePastelBlue;
                if (roll < 0.85) return style.MatFacadeOchre;
                if (roll < 0.94) return style.MatFacadeConcreteGrey;
                return style.MatFacadeTerracotta;
            }

            if (sectorId == 1)
            {
                // Sector 2 (Shivaji Chowk -> Bail Bazar -> APMC): Ochre, Terracotta, ConcreteGrey dominant
                if (roll < 0.35) return style.MatFacadeOchre;
                if (roll < 0.65) return style.MatFacadeTerracotta;
                if (roll < 0.85) return style.MatFacadeConcreteGrey;
                return style.MatFacadeCream;
            }

            // Sector 4 descent / approach
            if (roll < 0.40) return style.MatFacadeCream;
            if (roll < 0.70) return style.MatFacadeConcreteGrey;
            if (roll < 0.90) return style.MatFacadePastelBlue;
            return style.MatFacadeOchre;
        }

        private static GameObject CreateStaticBlock(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector3 scale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = scale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;

            go.isStatic = true;
            return go;
        }

        private static GameObject CreateStaticLocalCube(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null && mat != null) mr.sharedMaterial = mat;

            go.isStatic = true;
            return go;
        }

        private static void CreateSignText(
            string name,
            Transform parent,
            Vector3 worldPos,
            Quaternion worldRot,
            Vector2 rectSize,
            string text,
            Color color,
            float minFontSize,
            float maxFontSize,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.isStatic = true;

            ConfigureSharedTmpComponent(go, rectSize, text, color, minFontSize, maxFontSize, sharedFont, sharedFontMat);
        }

        private static void ConfigureSharedTmpComponent(
            GameObject go,
            Vector2 rectSize,
            string text,
            Color color,
            float minFontSize,
            float maxFontSize,
            TMP_FontAsset sharedFont,
            Material sharedFontMat)
        {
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
            tmp.fontSizeMin = minFontSize;
            tmp.fontSizeMax = maxFontSize;

            RectTransform rt = tmp.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.sizeDelta = rectSize;
            }

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = sharedFontMat;
            }

            Collider col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
        }

        private static float[] ComputeWaypointDistances(TrackRouteConfigSO config, BakedSplineAsset baked)
        {
            List<TrackWaypointData> wps = config.Waypoints;
            float[] dists = new float[wps.Count];
            double originLat = config.OriginLatitude;
            double originLon = config.OriginLongitude;
            double cosLat = Math.Cos(originLat * Mathf.Deg2Rad);
            float scale = Mathf.Max(0.1f, config.TrackScale);
            Vector3[] positions = baked.Positions;

            for (int w = 0; w < wps.Count; w++)
            {
                TrackWaypointData wp = wps[w];
                float z = (float)((wp.Latitude - originLat) * 111132.0 * scale);
                float x = (float)((wp.Longitude - originLon) * 111320.0 * cosLat * scale);
                Vector3 wpPos = new Vector3(x, wp.ElevationMeters, z);

                int bestIdx = 0;
                float bestDistSq = float.MaxValue;
                for (int i = 0; i < positions.Length; i++)
                {
                    float dSq = (positions[i] - wpPos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestIdx = i;
                    }
                }

                dists[w] = bestIdx * BakedSplineAsset.SampleIntervalMeters;
            }

            return dists;
        }

        private static Vector3 ComputeLoopCentroid(BakedSplineAsset baked)
        {
            Vector3[] positions = baked.Positions;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < positions.Length; i++) sum += positions[i];
            return sum / positions.Length;
        }

        private static float GetOuterSideSign(Vector3 roadPos, Vector3 rightVec, Vector3 loopCentroid)
        {
            Vector3 toCenter = loopCentroid - roadPos;
            toCenter.y = 0f;
            return Vector3.Dot(rightVec, toCenter) > 0f ? -1f : +1f;
        }

        private static bool IsClearOfTrack(Vector3 worldPosXZ, float radius, BakedSplineAsset baked)
        {
            Vector3[] positions = baked.Positions;
            float[] widths = baked.RoadWidths;
            for (int i = 0; i < positions.Length; i += 3)
            {
                Vector3 sp = positions[i];
                float dx = sp.x - worldPosXZ.x;
                float dz = sp.z - worldPosXZ.z;
                float minClear = (widths[i] * 0.5f) + TrackWallThickness + radius;
                if (dx * dx + dz * dz < minClear * minClear) return false;
            }

            return true;
        }

        private static bool OverlapsExclusions(Vector3 worldPosXZ, float radius, List<ExclusionZone> exclusions)
        {
            for (int i = 0; i < exclusions.Count; i++)
            {
                ExclusionZone ez = exclusions[i];
                float dx = ez.Center.x - worldPosXZ.x;
                float dz = ez.Center.z - worldPosXZ.z;
                float minDist = ez.Radius + radius;
                if (dx * dx + dz * dz < minDist * minDist) return true;
            }

            return false;
        }

        private static void RemoveOldDecorativeRoots(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                GameObject root = roots[i];
                if (root == null) continue;

                if (string.Equals(root.name, OldPlaceholderEnvironmentName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(root.name, VisualDetailsRootName, StringComparison.OrdinalIgnoreCase))
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
        }

        private static void EnsureFolderExists(string assetFolderPath)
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
