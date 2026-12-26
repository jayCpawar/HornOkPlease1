using System;
using System.IO;
using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Idempotent builder that generates lightweight, WebGL-safe URP pooled VFX prefabs,
    /// LOD variants, per-scooty socket prefabs, materials, and the BoostSpeedLines UI sprite.
    /// Call <see cref="BuildPrefabsOnly"/> in Phase 1 / asset generation without opening any scene,
    /// or <see cref="BuildAndWire"/> in Phase 2 to wire <c>02_KalyanLoop.unity</c>.
    /// </summary>
    public static class RacingVfxPrefabBuilder
    {
        private const string ScenePath = "Assets/_Project/Scenes/02_KalyanLoop.unity";
        private const string PrefabFolder = "Assets/_Project/Prefabs/VFX";
        private const string MaterialsFolder = "Assets/_Project/Art/Materials/VFX";
        private const string ConfigsVfxFolder = "Assets/_Project/Configs/VFX";
        private const string SystemRootName = "RacingVfxSystem";
        private const int MaxParticlesBudget = 120;

        // Core 5 pooled prefabs (VfxPoolKind 0..4)
        public const string LightScrapePrefabPath = PrefabFolder + "/VFX_LightScrapeSparks.prefab";
        public const string HeavyCrashPrefabPath = PrefabFolder + "/VFX_HeavyCrashImpact.prefab";
        public const string RespawnFlashPrefabPath = PrefabFolder + "/VFX_RespawnFlash.prefab";
        public const string VictoryConfettiPrefabPath = PrefabFolder + "/VFX_VictoryConfetti.prefab";
        public const string VictoryFlarePrefabPath = PrefabFolder + "/VFX_VictoryFlare.prefab";

        // Extended & LOD pooled prefabs (ExtendedVfxKind 5..9)
        public const string LightScrapeLodPrefabPath = PrefabFolder + "/VFX_LightScrapeSparks_LOD.prefab";
        public const string HeavyCrashLodPrefabPath = PrefabFolder + "/VFX_HeavyCrashImpact_LOD.prefab";
        public const string NearMissSparkPrefabPath = PrefabFolder + "/VFX_NearMissSpark.prefab";
        public const string BoostHoloPulsePrefabPath = PrefabFolder + "/VFX_BoostHoloPulse.prefab";
        public const string FinishGateConfettiPrefabPath = PrefabFolder + "/VFX_FinishGateConfetti.prefab";

        // Per-scooty socket prefabs
        public const string BoostFlamePrefabPath = PrefabFolder + "/VFX_BoostFlame.prefab";
        public const string BoostHoloTrailPrefabPath = PrefabFolder + "/VFX_BoostHoloTrail.prefab";
        public const string DriftSmokePrefabPath = PrefabFolder + "/VFX_DriftSmoke.prefab";
        public const string DriftSparksPrefabPath = PrefabFolder + "/VFX_DriftSparks.prefab";

        // Materials & Textures
        private const string SparkMatPath = MaterialsFolder + "/Mat_VFX_CrashSpark.mat";
        private const string AdditiveStreakMatPath = MaterialsFolder + "/Mat_VFX_AdditiveStreak.mat";
        private const string SmokeMatPath = MaterialsFolder + "/Mat_VFX_DriftSmoke.mat";
        private const string WindMatPath = MaterialsFolder + "/Mat_VFX_BoostWind.mat";
        private const string HoloCyanMatPath = MaterialsFolder + "/Mat_VFX_HoloCyan.mat";
        private const string FlashGlowMatPath = MaterialsFolder + "/Mat_VFX_FlashGlow.mat";
        private const string DebrisChunkMatPath = MaterialsFolder + "/Mat_VFX_DebrisChunk.mat";
        private const string ConfettiMatPath = MaterialsFolder + "/Mat_VFX_Confetti.mat";
        public const string BoostHoloTrailMatPath = MaterialsFolder + "/Mat_VFX_BoostHoloTrail.mat";
        public const string SkidTrailMatPath = MaterialsFolder + "/Mat_VFX_SkidTrail.mat";

        private const string SoftSmokeTexPath = MaterialsFolder + "/Tex_Particle_SoftSmoke.png";
        private const string StreakTexPath = MaterialsFolder + "/Tex_Particle_Streak.png";
        private const string HoloRingTexPath = MaterialsFolder + "/Tex_Particle_HoloRing.png";
        private const string DebrisChunkTexPath = MaterialsFolder + "/Tex_Particle_DebrisChunk.png";
        private const string ConfettiTexPath = MaterialsFolder + "/Tex_Particle_Confetti.png";
        public const string BoostSpeedLinesSpritePath = ConfigsVfxFolder + "/BoostSpeedLinesSprite.png";

        private const string PooledLibraryTypeName = "KalyanRush.Presentation.PooledVfxLibrary, KalyanRush.Presentation";
        private const string RacingVfxControllerTypeName = "KalyanRush.Presentation.RacingVfxController, KalyanRush.Presentation";
        private const string VfxPoolManagerTypeName = "KalyanRush.Presentation.VFX.VFXPoolManager, KalyanRush.Presentation";

        // Metallic Gold #F5B82E + Electric Cyan #00E5FF palette
        private static readonly Color MetallicGoldColor = new Color(0.961f, 0.722f, 0.180f, 1f);
        private static readonly Color BrightGoldColor = new Color(1.0f, 0.88f, 0.42f, 1f);
        private static readonly Color ElectricCyanColor = new Color(0.0f, 0.898f, 1.0f, 1f);
        private static readonly Color SoftCyanColor = new Color(0.55f, 0.96f, 1.0f, 1f);

        private struct BuiltVfxAssets
        {
            public GameObject LightScrape;
            public GameObject HeavyCrash;
            public GameObject RespawnFlash;
            public GameObject VictoryConfetti;
            public GameObject VictoryFlare;
            public GameObject LightScrapeLod;
            public GameObject HeavyCrashLod;
            public GameObject NearMissSpark;
            public GameObject BoostHoloPulse;
            public GameObject FinishGateConfetti;
            public GameObject BoostFlame;
            public GameObject BoostHoloTrail;
            public GameObject DriftSmoke;
            public GameObject DriftSparks;
            public Material WindMat;
        }

        [MenuItem("Tools/Kalyan Rush/VFX/Build VFX Prefabs Only")]
        public static void BuildPrefabsOnly()
        {
            BuildPrefabsInternal();
            Debug.Log("[RacingVfxPrefabBuilder] Built & validated all 14 URP VFX prefabs, materials, and BoostSpeedLinesSprite without modifying any scene.");
        }

        [MenuItem("Tools/Kalyan Rush/Build Racing VFX Prefabs")]
        public static void BuildAndWire()
        {
            BuiltVfxAssets assets = BuildPrefabsInternal();

            WireIntoScene(
                assets.LightScrape.GetComponent<ParticleSystem>(),
                assets.HeavyCrash.GetComponent<ParticleSystem>(),
                assets.RespawnFlash.GetComponent<ParticleSystem>(),
                assets.VictoryConfetti.GetComponent<ParticleSystem>(),
                assets.VictoryFlare.GetComponent<ParticleSystem>(),
                assets.LightScrapeLod.GetComponent<ParticleSystem>(),
                assets.HeavyCrashLod.GetComponent<ParticleSystem>(),
                assets.NearMissSpark.GetComponent<ParticleSystem>(),
                assets.BoostHoloPulse.GetComponent<ParticleSystem>(),
                assets.FinishGateConfetti.GetComponent<ParticleSystem>(),
                assets.WindMat);

            Debug.Log("[RacingVfxPrefabBuilder] Built all URP pooled/LOD VFX prefabs and wired RacingVfxSystem into 02_KalyanLoop.unity.");
        }

        private static BuiltVfxAssets BuildPrefabsInternal()
        {
            EnsureFolder(PrefabFolder);
            EnsureFolder(MaterialsFolder);
            EnsureFolder(ConfigsVfxFolder);

            Texture2D softSmokeTex = AssetDatabase.LoadAssetAtPath<Texture2D>(SoftSmokeTexPath);
            Texture2D streakTex = AssetDatabase.LoadAssetAtPath<Texture2D>(StreakTexPath);
            Texture2D holoRingTex = LoadOrCreateHoloRingTexture(HoloRingTexPath);
            Texture2D debrisTex = LoadOrCreateDebrisChunkTexture(DebrisChunkTexPath);
            Texture2D confettiTex = LoadOrCreateConfettiTexture(ConfettiTexPath);
            Sprite boostLinesSprite = LoadOrCreateBoostSpeedLinesSprite(BoostSpeedLinesSpritePath);
            if (boostLinesSprite == null)
            {
                Debug.LogError("[RacingVfxPrefabBuilder] Failed to load or create BoostSpeedLinesSprite.png.");
            }

            Material sparkMat = LoadOrCreateParticleMaterial(SparkMatPath, additive: true, streakTex, Color.white);
            Material additiveStreakMat = LoadOrCreateParticleMaterial(AdditiveStreakMatPath, additive: true, streakTex, Color.white);
            Material smokeMat = LoadOrCreateParticleMaterial(SmokeMatPath, additive: false, softSmokeTex, Color.white);
            Material windMat = LoadOrCreateParticleMaterial(WindMatPath, additive: true, streakTex, Color.white);
            Material holoCyanMat = LoadOrCreateParticleMaterial(HoloCyanMatPath, additive: true, holoRingTex, ElectricCyanColor);
            Material flashGlowMat = LoadOrCreateParticleMaterial(FlashGlowMatPath, additive: true, softSmokeTex, Color.white);
            Material debrisMat = LoadOrCreateParticleMaterial(DebrisChunkMatPath, additive: false, debrisTex, new Color(0.28f, 0.30f, 0.34f, 1f));
            Material confettiMat = LoadOrCreateParticleMaterial(ConfettiMatPath, additive: false, confettiTex, Color.white, doubleSided: true);
            Material boostHoloTrailMat = LoadOrCreateParticleMaterial(BoostHoloTrailMatPath, additive: true, streakTex, ElectricCyanColor, doubleSided: true);
            LoadOrCreateParticleMaterial(SkidTrailMatPath, additive: false, softSmokeTex, new Color(0.10f, 0.10f, 0.12f, 0.72f), doubleSided: true);

            BuiltVfxAssets assets = new BuiltVfxAssets
            {
                LightScrape = BuildLightScrapeSparksPrefab(sparkMat, LightScrapePrefabPath, "VFX_LightScrapeSparks", maxParticles: 36, minBurst: 14, maxBurst: 22),
                HeavyCrash = BuildHeavyCrashImpactPrefab(sparkMat, smokeMat, flashGlowMat, debrisMat),
                RespawnFlash = BuildRespawnFlashPrefab(holoCyanMat, windMat),
                VictoryConfetti = BuildVictoryConfettiPrefab(confettiMat),
                VictoryFlare = BuildVictoryFlarePrefab(additiveStreakMat),
                LightScrapeLod = BuildLightScrapeSparksPrefab(sparkMat, LightScrapeLodPrefabPath, "VFX_LightScrapeSparks_LOD", maxParticles: 12, minBurst: 5, maxBurst: 8),
                HeavyCrashLod = BuildHeavyCrashImpactLodPrefab(sparkMat, smokeMat),
                NearMissSpark = BuildNearMissSparkPrefab(additiveStreakMat, holoCyanMat),
                BoostHoloPulse = BuildBoostHoloPulsePrefab(holoCyanMat, windMat),
                FinishGateConfetti = BuildFinishGateConfettiPrefab(confettiMat, additiveStreakMat),
                BoostFlame = BuildBoostFlamePrefab(additiveStreakMat),
                BoostHoloTrail = BuildBoostHoloTrailPrefab(holoCyanMat, boostHoloTrailMat),
                DriftSmoke = BuildDriftSmokePrefab(smokeMat),
                DriftSparks = BuildDriftSparksPrefab(sparkMat),
                WindMat = windMat
            };

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            ValidatePrefabBudget(assets.LightScrape, isOneShotPool: true);
            ValidatePrefabBudget(assets.HeavyCrash, isOneShotPool: true);
            ValidatePrefabBudget(assets.RespawnFlash, isOneShotPool: true);
            ValidatePrefabBudget(assets.VictoryConfetti, isOneShotPool: true);
            ValidatePrefabBudget(assets.VictoryFlare, isOneShotPool: true);
            ValidatePrefabBudget(assets.LightScrapeLod, isOneShotPool: true);
            ValidatePrefabBudget(assets.HeavyCrashLod, isOneShotPool: true);
            ValidatePrefabBudget(assets.NearMissSpark, isOneShotPool: true);
            ValidatePrefabBudget(assets.BoostHoloPulse, isOneShotPool: true);
            ValidatePrefabBudget(assets.FinishGateConfetti, isOneShotPool: true);
            ValidatePrefabBudget(assets.BoostFlame, isOneShotPool: false);
            ValidatePrefabBudget(assets.BoostHoloTrail, isOneShotPool: false);
            ValidatePrefabBudget(assets.DriftSmoke, isOneShotPool: false);
            ValidatePrefabBudget(assets.DriftSparks, isOneShotPool: false);

            return assets;
        }

        private static GameObject BuildLightScrapeSparksPrefab(
            Material sparkMat,
            string path,
            string goName,
            int maxParticles,
            int minBurst,
            int maxBurst)
        {
            GameObject go = new GameObject(goName);
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 0.45f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = maxParticles;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.34f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5.5f, 12.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.055f, 0.115f);
            main.gravityModifier = 1.65f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.88f, 0.42f, 1f),
                new Color(1.0f, 0.46f, 0.12f, 1f));

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)minBurst, (short)maxBurst) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.08f;

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.08f;
            psr.lengthScale = 2.6f;
            ConfigureRendererCommon(psr, sparkMat);

            return SaveAsPrefab(go, path);
        }

        private static GameObject BuildHeavyCrashImpactPrefab(
            Material sparkMat,
            Material smokeMat,
            Material flashGlowMat,
            Material debrisMat)
        {
            // Total maxParticles: 48 (sparks) + 24 (dust) + 4 (flash) + 18 (debris) = 94 <= 120
            GameObject root = new GameObject("VFX_HeavyCrashImpact");
            ParticleSystem sparks = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer sparksRenderer = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = sparks.main;
            main.duration = 0.78f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 48;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.56f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 15.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
            main.gravityModifier = 1.9f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.94f, 0.55f, 1f),
                new Color(1.0f, 0.34f, 0.08f, 1f));

            ParticleSystem.EmissionModule emission = sparks.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32, 42) });

            ParticleSystem.ShapeModule shape = sparks.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.22f;

            ConfigureSizeOverLifetimeFadeOut(sparks);
            ConfigureAlphaFadeOut(sparks);

            sparksRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparksRenderer.velocityScale = 0.09f;
            sparksRenderer.lengthScale = 3.2f;
            ConfigureRendererCommon(sparksRenderer, sparkMat);

            // Child 1: Dust puff (24)
            GameObject dustObj = new GameObject("CrashDustPuff");
            dustObj.transform.SetParent(root.transform, false);
            ParticleSystem dust = dustObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer dustRenderer = dustObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule dustMain = dust.main;
            dustMain.duration = 0.85f;
            dustMain.loop = false;
            dustMain.playOnAwake = false;
            dustMain.simulationSpace = ParticleSystemSimulationSpace.World;
            dustMain.maxParticles = 24;
            dustMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.78f);
            dustMain.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 4.2f);
            dustMain.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            dustMain.gravityModifier = -0.1f;
            dustMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.86f, 0.80f, 0.72f, 0.58f),
                new Color(0.62f, 0.56f, 0.50f, 0.42f));

            ParticleSystem.EmissionModule dustEm = dust.emission;
            dustEm.rateOverTime = 0f;
            dustEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 14, 18) });

            ParticleSystem.ShapeModule dustShape = dust.shape;
            dustShape.enabled = true;
            dustShape.shapeType = ParticleSystemShapeType.Sphere;
            dustShape.radius = 0.35f;

            ConfigureSizeOverLifetimeGrowThenFade(dust);
            ConfigureAlphaFadeOut(dust);

            dustRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(dustRenderer, smokeMat);

            // Child 2: Brief bright impact flash (4)
            GameObject flashObj = new GameObject("CrashFlash");
            flashObj.transform.SetParent(root.transform, false);
            ParticleSystem flash = flashObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer flashRenderer = flashObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule flashMain = flash.main;
            flashMain.duration = 0.25f;
            flashMain.loop = false;
            flashMain.playOnAwake = false;
            flashMain.simulationSpace = ParticleSystemSimulationSpace.World;
            flashMain.maxParticles = 4;
            flashMain.startLifetime = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
            flashMain.startSpeed = 0f;
            flashMain.startSize = new ParticleSystem.MinMaxCurve(1.25f, 1.85f);
            flashMain.startColor = new Color(1.0f, 0.88f, 0.55f, 0.95f);

            ParticleSystem.EmissionModule flashEm = flash.emission;
            flashEm.rateOverTime = 0f;
            flashEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 2) });

            ParticleSystem.ShapeModule flashShape = flash.shape;
            flashShape.enabled = false;

            ConfigureSizeOverLifetimeFadeOut(flash);
            ConfigureAlphaFadeOut(flash);

            flashRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(flashRenderer, flashGlowMat);

            // Child 3: Plastic/metal debris chunks (18)
            GameObject debrisObj = new GameObject("CrashDebrisChunks");
            debrisObj.transform.SetParent(root.transform, false);
            ParticleSystem debris = debrisObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer debrisRenderer = debrisObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule debrisMain = debris.main;
            debrisMain.duration = 0.85f;
            debrisMain.loop = false;
            debrisMain.playOnAwake = false;
            debrisMain.simulationSpace = ParticleSystemSimulationSpace.World;
            debrisMain.maxParticles = 18;
            debrisMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.80f);
            debrisMain.startSpeed = new ParticleSystem.MinMaxCurve(4.2f, 9.8f);
            debrisMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.17f);
            debrisMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            debrisMain.gravityModifier = 2.4f;
            debrisMain.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.24f, 0.26f, 0.30f, 1f),
                new Color(0.62f, 0.65f, 0.70f, 1f));

            ParticleSystem.EmissionModule debrisEm = debris.emission;
            debrisEm.rateOverTime = 0f;
            debrisEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 10, 15) });

            ParticleSystem.ShapeModule debrisShape = debris.shape;
            debrisShape.enabled = true;
            debrisShape.shapeType = ParticleSystemShapeType.Hemisphere;
            debrisShape.radius = 0.25f;

            ParticleSystem.RotationOverLifetimeModule debrisRot = debris.rotationOverLifetime;
            debrisRot.enabled = true;
            debrisRot.z = new ParticleSystem.MinMaxCurve(-9f, 9f);

            ConfigureSizeOverLifetimeFadeOut(debris);
            ConfigureAlphaFadeOut(debris);

            debrisRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(debrisRenderer, debrisMat);

            return SaveAsPrefab(root, HeavyCrashPrefabPath);
        }

        private static GameObject BuildHeavyCrashImpactLodPrefab(Material sparkMat, Material smokeMat)
        {
            // AI LOD <= 35% of 94 -> 20 sparks + 8 dust = 28
            GameObject root = new GameObject("VFX_HeavyCrashImpact_LOD");
            ParticleSystem sparks = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer sparksRenderer = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = sparks.main;
            main.duration = 0.6f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 20;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.44f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6.0f, 12.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
            main.gravityModifier = 1.85f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.90f, 0.48f, 1f),
                new Color(1.0f, 0.36f, 0.10f, 1f));

            ParticleSystem.EmissionModule emission = sparks.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 12, 16) });

            ParticleSystem.ShapeModule shape = sparks.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 0.2f;

            ConfigureSizeOverLifetimeFadeOut(sparks);
            ConfigureAlphaFadeOut(sparks);

            sparksRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparksRenderer.velocityScale = 0.08f;
            sparksRenderer.lengthScale = 2.8f;
            ConfigureRendererCommon(sparksRenderer, sparkMat);

            GameObject dustObj = new GameObject("CrashDustPuff_LOD");
            dustObj.transform.SetParent(root.transform, false);
            ParticleSystem dust = dustObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer dustRenderer = dustObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule dustMain = dust.main;
            dustMain.duration = 0.65f;
            dustMain.loop = false;
            dustMain.playOnAwake = false;
            dustMain.simulationSpace = ParticleSystemSimulationSpace.World;
            dustMain.maxParticles = 8;
            dustMain.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.60f);
            dustMain.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 3.2f);
            dustMain.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.75f);
            dustMain.gravityModifier = -0.08f;
            dustMain.startColor = new Color(0.80f, 0.75f, 0.68f, 0.48f);

            ParticleSystem.EmissionModule dustEm = dust.emission;
            dustEm.rateOverTime = 0f;
            dustEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 5, 7) });

            ParticleSystem.ShapeModule dustShape = dust.shape;
            dustShape.enabled = true;
            dustShape.shapeType = ParticleSystemShapeType.Sphere;
            dustShape.radius = 0.28f;

            ConfigureSizeOverLifetimeGrowThenFade(dust);
            ConfigureAlphaFadeOut(dust);

            dustRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(dustRenderer, smokeMat);

            return SaveAsPrefab(root, HeavyCrashLodPrefabPath);
        }

        private static GameObject BuildRespawnFlashPrefab(Material holoCyanMat, Material windMat)
        {
            GameObject root = new GameObject("VFX_RespawnFlash");
            ParticleSystem ps = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 0.62f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 28;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.30f, 0.50f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.2f, 6.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.36f);
            main.gravityModifier = -0.25f;
            main.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, SoftCyanColor);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 20, 26) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Donut;
            shape.radius = 0.78f;
            shape.donutRadius = 0.14f;

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(psr, windMat);

            // Child cyan holographic ring pulse (12 -> total 40 <= 120)
            GameObject ringObj = new GameObject("RespawnHoloRings");
            ringObj.transform.SetParent(root.transform, false);
            ParticleSystem rings = ringObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer ringsRenderer = ringObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule ringMain = rings.main;
            ringMain.duration = 0.55f;
            ringMain.loop = false;
            ringMain.playOnAwake = false;
            ringMain.simulationSpace = ParticleSystemSimulationSpace.World;
            ringMain.maxParticles = 12;
            ringMain.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.46f);
            ringMain.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            ringMain.startSize = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
            ringMain.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, Color.white);

            ParticleSystem.EmissionModule ringEm = rings.emission;
            ringEm.rateOverTime = 0f;
            ringEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 4) });

            ParticleSystem.ShapeModule ringShape = rings.shape;
            ringShape.enabled = true;
            ringShape.shapeType = ParticleSystemShapeType.Circle;
            ringShape.radius = 0.2f;
            ringShape.rotation = new Vector3(90f, 0f, 0f);

            ConfigureSizeOverLifetimeGrowThenFade(rings);
            ConfigureAlphaFadeOut(rings);

            ringsRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(ringsRenderer, holoCyanMat);

            return SaveAsPrefab(root, RespawnFlashPrefabPath);
        }

        private static GameObject BuildVictoryConfettiPrefab(Material confettiMat)
        {
            GameObject go = new GameObject("VFX_VictoryConfetti");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 2.4f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5.2f, 11.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.25f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.55f;
            main.startColor = new ParticleSystem.MinMaxGradient(CreateGoldCyanConfettiGradient());

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.0f, 48),
                new ParticleSystem.Burst(0.18f, 38)
            });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 48f;
            shape.radius = 0.9f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            ParticleSystem.RotationOverLifetimeModule rotLife = ps.rotationOverLifetime;
            rotLife.enabled = true;
            rotLife.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            ParticleSystem.NoiseModule noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.65f;
            noise.frequency = 1.4f;
            noise.quality = ParticleSystemNoiseQuality.Low;

            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(psr, confettiMat);

            return SaveAsPrefab(go, VictoryConfettiPrefabPath);
        }

        private static GameObject BuildVictoryFlarePrefab(Material additiveStreakMat)
        {
            GameObject go = new GameObject("VFX_VictoryFlare");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 1.2f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 45;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.8f, 8.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.26f);
            main.gravityModifier = 0.35f;
            main.startColor = new ParticleSystem.MinMaxGradient(MetallicGoldColor, ElectricCyanColor);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28, 36) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.45f;

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.08f;
            psr.lengthScale = 2.4f;
            ConfigureRendererCommon(psr, additiveStreakMat);

            return SaveAsPrefab(go, VictoryFlarePrefabPath);
        }

        private static GameObject BuildNearMissSparkPrefab(Material additiveStreakMat, Material holoCyanMat)
        {
            // 20 sparks + 8 cyan holo bursts = 28 <= 120
            GameObject root = new GameObject("VFX_NearMissSpark");
            ParticleSystem ps = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 0.40f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 20;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.30f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 14.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.12f);
            main.gravityModifier = 0.4f;
            main.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, BrightGoldColor);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 12, 16) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 24f;
            shape.radius = 0.12f;

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.08f;
            psr.lengthScale = 3.4f;
            ConfigureRendererCommon(psr, additiveStreakMat);

            GameObject holoObj = new GameObject("NearMissHoloBurst");
            holoObj.transform.SetParent(root.transform, false);
            ParticleSystem holo = holoObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer holoRenderer = holoObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule holoMain = holo.main;
            holoMain.duration = 0.35f;
            holoMain.loop = false;
            holoMain.playOnAwake = false;
            holoMain.simulationSpace = ParticleSystemSimulationSpace.World;
            holoMain.maxParticles = 8;
            holoMain.startLifetime = new ParticleSystem.MinMaxCurve(0.16f, 0.26f);
            holoMain.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.2f);
            holoMain.startSize = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            holoMain.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, SoftCyanColor);

            ParticleSystem.EmissionModule holoEm = holo.emission;
            holoEm.rateOverTime = 0f;
            holoEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 4) });

            ParticleSystem.ShapeModule holoShape = holo.shape;
            holoShape.enabled = true;
            holoShape.shapeType = ParticleSystemShapeType.Cone;
            holoShape.angle = 18f;
            holoShape.radius = 0.08f;

            ConfigureSizeOverLifetimeGrowThenFade(holo);
            ConfigureAlphaFadeOut(holo);

            holoRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(holoRenderer, holoCyanMat);

            return SaveAsPrefab(root, NearMissSparkPrefabPath);
        }

        private static GameObject BuildBoostHoloPulsePrefab(Material holoCyanMat, Material windMat)
        {
            // 16 holo rings + 8 cyan streaks = 24 <= 120
            GameObject root = new GameObject("VFX_BoostHoloPulse");
            ParticleSystem rings = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer ringsRenderer = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = rings.main;
            main.duration = 0.42f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 16;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.36f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.4f, 4.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.55f, 1.05f);
            main.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, SoftCyanColor);

            ParticleSystem.EmissionModule emission = rings.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 4) });

            ParticleSystem.ShapeModule shape = rings.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 8f;
            shape.radius = 0.06f;

            ConfigureSizeOverLifetimeGrowThenFade(rings);
            ConfigureAlphaFadeOut(rings);

            ringsRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(ringsRenderer, holoCyanMat);

            GameObject streakObj = new GameObject("BoostHoloStreaks");
            streakObj.transform.SetParent(root.transform, false);
            ParticleSystem streaks = streakObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer streakRenderer = streakObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule streakMain = streaks.main;
            streakMain.duration = 0.38f;
            streakMain.loop = false;
            streakMain.playOnAwake = false;
            streakMain.simulationSpace = ParticleSystemSimulationSpace.World;
            streakMain.maxParticles = 8;
            streakMain.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
            streakMain.startSpeed = new ParticleSystem.MinMaxCurve(7.5f, 12.0f);
            streakMain.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.11f);
            streakMain.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, Color.white);

            ParticleSystem.EmissionModule streakEm = streaks.emission;
            streakEm.rateOverTime = 0f;
            streakEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 6) });

            ParticleSystem.ShapeModule streakShape = streaks.shape;
            streakShape.enabled = true;
            streakShape.shapeType = ParticleSystemShapeType.Cone;
            streakShape.angle = 14f;
            streakShape.radius = 0.08f;

            ConfigureSizeOverLifetimeFadeOut(streaks);
            ConfigureAlphaFadeOut(streaks);

            streakRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            streakRenderer.velocityScale = 0.08f;
            streakRenderer.lengthScale = 3.2f;
            ConfigureRendererCommon(streakRenderer, windMat);

            return SaveAsPrefab(root, BoostHoloPulsePrefabPath);
        }

        private static GameObject BuildFinishGateConfettiPrefab(Material confettiMat, Material sparkMat)
        {
            // 90 confetti + 20 gold/cyan flare sparks = 110 <= 120
            GameObject root = new GameObject("VFX_FinishGateConfetti");
            ParticleSystem confetti = root.AddComponent<ParticleSystem>();
            ParticleSystemRenderer confettiRenderer = root.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = confetti.main;
            main.duration = 2.6f;
            main.loop = false;
            main.playOnAwake = false;
            main.stopAction = ParticleSystemStopAction.Disable;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 90;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4.5f, 10.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.16f, 0.28f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 0.45f;
            main.startColor = new ParticleSystem.MinMaxGradient(CreateGoldCyanConfettiGradient());

            ParticleSystem.EmissionModule emission = confetti.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[]
            {
                new ParticleSystem.Burst(0.0f, 50),
                new ParticleSystem.Burst(0.20f, 36)
            });

            ParticleSystem.ShapeModule shape = confetti.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(7.5f, 0.5f, 0.8f);

            ParticleSystem.RotationOverLifetimeModule rotLife = confetti.rotationOverLifetime;
            rotLife.enabled = true;
            rotLife.z = new ParticleSystem.MinMaxCurve(-6f, 6f);

            ParticleSystem.NoiseModule noise = confetti.noise;
            noise.enabled = true;
            noise.strength = 0.7f;
            noise.frequency = 1.3f;
            noise.quality = ParticleSystemNoiseQuality.Low;

            ConfigureAlphaFadeOut(confetti);

            confettiRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(confettiRenderer, confettiMat);

            GameObject shimmerObj = new GameObject("FinishGateShimmer");
            shimmerObj.transform.SetParent(root.transform, false);
            ParticleSystem shimmer = shimmerObj.AddComponent<ParticleSystem>();
            ParticleSystemRenderer shimmerRenderer = shimmerObj.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule shimmerMain = shimmer.main;
            shimmerMain.duration = 1.4f;
            shimmerMain.loop = false;
            shimmerMain.playOnAwake = false;
            shimmerMain.simulationSpace = ParticleSystemSimulationSpace.World;
            shimmerMain.maxParticles = 20;
            shimmerMain.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.90f);
            shimmerMain.startSpeed = new ParticleSystem.MinMaxCurve(4.0f, 9.0f);
            shimmerMain.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            shimmerMain.gravityModifier = 0.35f;
            shimmerMain.startColor = new ParticleSystem.MinMaxGradient(MetallicGoldColor, ElectricCyanColor);

            ParticleSystem.EmissionModule shimmerEm = shimmer.emission;
            shimmerEm.rateOverTime = 0f;
            shimmerEm.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });

            ParticleSystem.ShapeModule shimmerShape = shimmer.shape;
            shimmerShape.enabled = true;
            shimmerShape.shapeType = ParticleSystemShapeType.Box;
            shimmerShape.scale = new Vector3(6.5f, 0.4f, 0.5f);

            ConfigureSizeOverLifetimeFadeOut(shimmer);
            ConfigureAlphaFadeOut(shimmer);

            shimmerRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            shimmerRenderer.velocityScale = 0.08f;
            shimmerRenderer.lengthScale = 2.6f;
            ConfigureRendererCommon(shimmerRenderer, sparkMat);

            return SaveAsPrefab(root, FinishGateConfettiPrefabPath);
        }

        private static GameObject BuildBoostFlamePrefab(Material sparkMat)
        {
            GameObject go = new GameObject("VFX_BoostFlame");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 36;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(6.0f, 10.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.56f, 0.14f, 0.96f),
                new Color(0.22f, 0.86f, 1.0f, 0.96f));

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.08f;
            shape.rotation = new Vector3(0f, 180f, 0f);

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.07f;
            psr.lengthScale = 2.8f;
            ConfigureRendererCommon(psr, sparkMat);

            return SaveAsPrefab(go, BoostFlamePrefabPath);
        }

        private static GameObject BuildBoostHoloTrailPrefab(Material holoCyanMat, Material trailMat)
        {
            GameObject go = new GameObject("VFX_BoostHoloTrail");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();

            ParticleSystem.MainModule main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 24;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.30f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 6.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.62f);
            main.startColor = new ParticleSystem.MinMaxGradient(ElectricCyanColor, SoftCyanColor);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 10f;
            shape.radius = 0.06f;
            shape.rotation = new Vector3(0f, 180f, 0f);

            ConfigureSizeOverLifetimeGrowThenFade(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(psr, holoCyanMat);

            TrailRenderer tr = go.AddComponent<TrailRenderer>();
            tr.emitting = false;
            tr.time = 0.28f;
            tr.minVertexDistance = 0.14f;
            tr.startWidth = 0.14f;
            tr.endWidth = 0.01f;
            tr.sharedMaterial = trailMat;
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
            Gradient trailGrad = new Gradient();
            trailGrad.SetKeys(
                new[] { new GradientColorKey(ElectricCyanColor, 0f), new GradientColorKey(SoftCyanColor, 1f) },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = trailGrad;

            return SaveAsPrefab(go, BoostHoloTrailPrefabPath);
        }

        private static GameObject BuildDriftSmokePrefab(Material smokeMat)
        {
            GameObject go = new GameObject("VFX_DriftSmoke");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            ConfigureDriftSmokeEmitter(ps, psr, smokeMat);
            return SaveAsPrefab(go, DriftSmokePrefabPath);
        }

        private static GameObject BuildDriftSparksPrefab(Material sparkMat)
        {
            GameObject go = new GameObject("VFX_DriftSparks");
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            ConfigureDriftSparksEmitter(ps, psr, sparkMat);
            return SaveAsPrefab(go, DriftSparksPrefabPath);
        }

        private static void WireIntoScene(
            ParticleSystem lightScrapePrefab,
            ParticleSystem heavyCrashPrefab,
            ParticleSystem respawnFlashPrefab,
            ParticleSystem victoryConfettiPrefab,
            ParticleSystem victoryFlarePrefab,
            ParticleSystem lightScrapeLodPrefab,
            ParticleSystem heavyCrashLodPrefab,
            ParticleSystem nearMissSparkPrefab,
            ParticleSystem boostHoloPulsePrefab,
            ParticleSystem finishGateConfettiPrefab,
            Material windMat)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (!string.Equals(scene.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            Type libraryType = Type.GetType(PooledLibraryTypeName);
            Type controllerType = Type.GetType(RacingVfxControllerTypeName);
            Type poolMgrType = Type.GetType(VfxPoolManagerTypeName);
            if (libraryType == null || controllerType == null || poolMgrType == null)
            {
                Debug.LogError("[RacingVfxPrefabBuilder] Could not resolve PooledVfxLibrary, RacingVfxController, or VFXPoolManager types.");
                return;
            }

            GameObject root = GameObject.Find(SystemRootName);
            if (root == null)
            {
                root = new GameObject(SystemRootName);
                Undo.RegisterCreatedObjectUndo(root, "Create RacingVfxSystem");
            }

            Component libraryComp = root.GetComponent(libraryType) ?? Undo.AddComponent(root, libraryType);
            Component controllerComp = root.GetComponent(controllerType) ?? Undo.AddComponent(root, controllerType);
            Component poolMgrComp = root.GetComponent(poolMgrType) ?? Undo.AddComponent(root, poolMgrType);

            // Configure PooledVfxLibrary entries (0..4)
            SerializedObject libSo = new SerializedObject(libraryComp);
            SerializedProperty entriesProp = libSo.FindProperty("_entries");
            entriesProp.arraySize = 5;
            SetPoolEntry(entriesProp.GetArrayElementAtIndex(0), 0, lightScrapePrefab, 6);
            SetPoolEntry(entriesProp.GetArrayElementAtIndex(1), 1, heavyCrashPrefab, 3);
            SetPoolEntry(entriesProp.GetArrayElementAtIndex(2), 2, respawnFlashPrefab, 3);
            SetPoolEntry(entriesProp.GetArrayElementAtIndex(3), 3, victoryConfettiPrefab, 2);
            SetPoolEntry(entriesProp.GetArrayElementAtIndex(4), 4, victoryFlarePrefab, 2);
            libSo.ApplyModifiedPropertiesWithoutUndo();

            SimulationRunner runner = UnityEngine.Object.FindFirstObjectByType<SimulationRunner>();
            Camera mainCam = Camera.main;
            ScootyMotor playerMotor = UnityEngine.Object.FindFirstObjectByType<ScootyMotor>();

            // Configure VFXPoolManager (wraps coreLibrary + extended pools 5..9)
            SerializedObject mgrSo = new SerializedObject(poolMgrComp);
            mgrSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            mgrSo.FindProperty("_coreLibrary").objectReferenceValue = libraryComp;
            SerializedProperty extProp = mgrSo.FindProperty("_extendedEntries");
            extProp.arraySize = 5;
            SetPoolEntry(extProp.GetArrayElementAtIndex(0), 5, lightScrapeLodPrefab, 6);
            SetPoolEntry(extProp.GetArrayElementAtIndex(1), 6, heavyCrashLodPrefab, 4);
            SetPoolEntry(extProp.GetArrayElementAtIndex(2), 7, nearMissSparkPrefab, 4);
            SetPoolEntry(extProp.GetArrayElementAtIndex(3), 8, boostHoloPulsePrefab, 6);
            SetPoolEntry(extProp.GetArrayElementAtIndex(4), 9, finishGateConfettiPrefab, 2);
            mgrSo.ApplyModifiedPropertiesWithoutUndo();

            // Scene-level SpeedWind only (per-scooty drift/boost emitters are retired to ScootyVfxRig)
            ParticleSystem speedWind = GetOrCreateChildPs(root.transform, "SpeedWindPerimeter", ConfigureSpeedWindEmitter, windMat);

            SerializedObject ctrlSo = new SerializedObject(controllerComp);
            ctrlSo.FindProperty("_simulationRunner").objectReferenceValue = runner;
            ctrlSo.FindProperty("_vfxLibrary").objectReferenceValue = libraryComp;
            ctrlSo.FindProperty("_targetCamera").objectReferenceValue = mainCam;
            ctrlSo.FindProperty("_playerAnchor").objectReferenceValue = playerMotor != null ? playerMotor.transform : null;
            ctrlSo.FindProperty("_speedWindVfx").objectReferenceValue = speedWind;
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        private static void SetPoolEntry(SerializedProperty element, int kindValue, ParticleSystem prefab, int poolSize)
        {
            element.FindPropertyRelative("kind").enumValueIndex = kindValue;
            element.FindPropertyRelative("prefab").objectReferenceValue = prefab;
            element.FindPropertyRelative("poolSize").intValue = poolSize;
        }

        private static ParticleSystem GetOrCreateChildPs(
            Transform parent,
            string childName,
            Action<ParticleSystem, ParticleSystemRenderer, Material> configure,
            Material material)
        {
            Transform existing = parent.Find(childName);
            GameObject go = existing != null ? existing.gameObject : new GameObject(childName);
            if (existing == null)
            {
                go.transform.SetParent(parent, false);
            }

            ParticleSystem ps = go.GetComponent<ParticleSystem>() ?? go.AddComponent<ParticleSystem>();
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            configure(ps, psr, material);
            return ps;
        }

        private static void ConfigureSpeedWindEmitter(ParticleSystem ps, ParticleSystemRenderer psr, Material windMat)
        {
            ParticleSystem.MainModule main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 48;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.24f, 0.42f);
            main.startSpeed = 24f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
            main.startColor = new Color(0.88f, 0.96f, 1.0f, 0f);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Donut;
            shape.radius = 4.6f;
            shape.donutRadius = 0.85f;
            shape.arc = 360f;
            shape.randomDirectionAmount = 0f;

            ConfigureAlphaFadeInOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.06f;
            psr.lengthScale = 3.2f;
            ConfigureRendererCommon(psr, windMat);
        }

        private static void ConfigureDriftSmokeEmitter(ParticleSystem ps, ParticleSystemRenderer psr, Material smokeMat)
        {
            ParticleSystem.MainModule main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 32;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.32f, 0.56f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.56f);
            main.gravityModifier = -0.08f;
            main.startColor = new Color(0.90f, 0.89f, 0.86f, 0.52f);

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 22f;
            shape.radius = 0.14f;

            ConfigureSizeOverLifetimeGrowThenFade(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Billboard;
            ConfigureRendererCommon(psr, smokeMat);
        }

        private static void ConfigureDriftSparksEmitter(ParticleSystem ps, ParticleSystemRenderer psr, Material sparkMat)
        {
            ParticleSystem.MainModule main = ps.main;
            main.duration = 1f;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 28;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.28f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4.2f, 8.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.gravityModifier = 1.8f;
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.92f, 0.45f, 1f),
                new Color(1.0f, 0.52f, 0.12f, 1f));

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 0f;

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 24f;
            shape.radius = 0.06f;

            ConfigureSizeOverLifetimeFadeOut(ps);
            ConfigureAlphaFadeOut(ps);

            psr.renderMode = ParticleSystemRenderMode.Stretch;
            psr.velocityScale = 0.08f;
            psr.lengthScale = 2.4f;
            ConfigureRendererCommon(psr, sparkMat);
        }

        private static Gradient CreateGoldCyanConfettiGradient()
        {
            Gradient g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(MetallicGoldColor, 0.00f),
                    new GradientColorKey(BrightGoldColor, 0.30f),
                    new GradientColorKey(ElectricCyanColor, 0.60f),
                    new GradientColorKey(SoftCyanColor, 0.85f),
                    new GradientColorKey(MetallicGoldColor, 1.00f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(1f, 1f)
                });
            return g;
        }

        private static void ConfigureRendererCommon(ParticleSystemRenderer psr, Material mat)
        {
            psr.sharedMaterial = mat;
            psr.shadowCastingMode = ShadowCastingMode.Off;
            psr.receiveShadows = false;
            psr.enableGPUInstancing = false;
        }

        private static void ConfigureSizeOverLifetimeFadeOut(ParticleSystem ps)
        {
            ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
            sol.enabled = true;
            AnimationCurve curve = new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(1f, 0.15f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }

        private static void ConfigureSizeOverLifetimeGrowThenFade(ParticleSystem ps)
        {
            ParticleSystem.SizeOverLifetimeModule sol = ps.sizeOverLifetime;
            sol.enabled = true;
            AnimationCurve curve = new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.45f, 1.25f),
                new Keyframe(1f, 0.4f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }

        private static void ConfigureAlphaFadeOut(ParticleSystem ps)
        {
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.75f, 0.55f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }

        private static void ConfigureAlphaFadeInOut(ParticleSystem ps)
        {
            ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
            col.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
        }

        private static void ValidatePrefabBudget(GameObject prefab, bool isOneShotPool)
        {
            if (prefab == null)
            {
                throw new InvalidOperationException("[RacingVfxPrefabBuilder] Prefab asset is null after save.");
            }

            ParticleSystem[] allPs = prefab.GetComponentsInChildren<ParticleSystem>(true);
            int totalMaxParticles = 0;

            for (int i = 0; i < allPs.Length; i++)
            {
                ParticleSystem ps = allPs[i];
                totalMaxParticles += ps.main.maxParticles;

                if (ps.main.playOnAwake)
                {
                    Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name}/{ps.name} has playOnAwake=true!");
                }
                if (isOneShotPool && i == 0 && ps.main.stopAction != ParticleSystemStopAction.Disable)
                {
                    Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name} root must use StopAction.Disable!");
                }

                ParticleSystemRenderer psr = ps.GetComponent<ParticleSystemRenderer>();
                if (psr != null)
                {
                    if (psr.enableGPUInstancing)
                    {
                        Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name}/{ps.name} has enableGPUInstancing=true!");
                    }
                    if (psr.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name}/{ps.name} must have shadowCastingMode=Off!");
                    }
                }
            }

            if (totalMaxParticles > MaxParticlesBudget)
            {
                Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name} exceeds budget: {totalMaxParticles} > {MaxParticlesBudget}.");
            }

            TrailRenderer[] trails = prefab.GetComponentsInChildren<TrailRenderer>(true);
            for (int i = 0; i < trails.Length; i++)
            {
                TrailRenderer tr = trails[i];
                if (tr.emitting)
                {
                    Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name}/{tr.name} has TrailRenderer.emitting=true!");
                }
                if (tr.shadowCastingMode != ShadowCastingMode.Off)
                {
                    Debug.LogError($"[RacingVfxPrefabBuilder] {prefab.name}/{tr.name} must have TrailRenderer.shadowCastingMode=Off!");
                }
            }
        }

        private static GameObject SaveAsPrefab(GameObject tempGo, string path)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(tempGo, path);
            UnityEngine.Object.DestroyImmediate(tempGo);
            return prefab;
        }

        private static Material LoadOrCreateParticleMaterial(string path, bool additive, Texture2D mainTex, Color baseColor, bool doubleSided = false)
        {
            Material existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null)
            {
                return existing;
            }

            EnsureFolder(MaterialsFolder);
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Particles/Standard Unlit");
            }

            Material mat = new Material(shader);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", additive ? 2f : 0f);
            mat.SetFloat("_AlphaClip", 0f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            mat.SetInt("_DstBlendAlpha", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            mat.SetInt("_ZWrite", 0);
            if (doubleSided && mat.HasProperty("_Cull"))
            {
                mat.SetInt("_Cull", (int)CullMode.Off);
            }
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.renderQueue = 3000;
            if (mainTex != null && mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", mainTex);
            }
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", baseColor);
            }
            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", baseColor);
            }

            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static Texture2D LoadOrCreateHoloRingTexture(string path)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 128;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ring = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.11f, 2f));
                    float inner = Mathf.Exp(-Mathf.Pow(r / 0.35f, 2f)) * 0.35f;
                    float edgeFade = 1f - Mathf.SmoothStep(0.86f, 1.0f, r);
                    float alpha = Mathf.Clamp01((ring + inner) * edgeFade);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, false);

            WriteTexturePng(tex, path, isSprite: false);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D LoadOrCreateDebrisChunkTexture(string path)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size - 0.5f;
                    float v = (y + 0.5f) / size - 0.5f;
                    bool inside = Mathf.Abs(u) * 1.15f + Mathf.Abs(v) * 0.9f < 0.44f;
                    float shade = 0.75f + 0.25f * (0.5f - v);
                    tex.SetPixel(x, y, inside ? new Color(shade, shade, shade, 1f) : new Color(0f, 0f, 0f, 0f));
                }
            }
            tex.Apply(false, false);

            WriteTexturePng(tex, path, isSprite: false);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Texture2D LoadOrCreateConfettiTexture(string path)
        {
            Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (existing != null) return existing;

            const int size = 32;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool inside = x >= 5 && x <= 26 && y >= 9 && y <= 22;
                    tex.SetPixel(x, y, inside ? Color.white : new Color(1f, 1f, 1f, 0f));
                }
            }
            tex.Apply(false, false);

            WriteTexturePng(tex, path, isSprite: false);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Sprite LoadOrCreateBoostSpeedLinesSprite(string path)
        {
            Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (existing != null) return existing;

            const int size = 512;
            const int rayCount = 48;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float radialMask = Mathf.SmoothStep(0.46f, 0.96f, dist);

                    float angle = Mathf.Atan2(ny, nx);
                    float wave = Mathf.Abs(Mathf.Sin(angle * rayCount * 0.5f));
                    float sharpRay = Mathf.Pow(wave, 7f);

                    float secondary = Mathf.Pow(Mathf.Abs(Mathf.Sin(angle * (rayCount * 0.5f) + 0.8f)), 10f) * 0.55f;
                    float alpha = Mathf.Clamp01(radialMask * (sharpRay + secondary));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply(false, false);

            WriteTexturePng(tex, path, isSprite: true);
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void WriteTexturePng(Texture2D tex, string assetPath, bool isSprite)
        {
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            File.WriteAllBytes(assetPath, png);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = isSprite ? TextureImporterType.Sprite : TextureImporterType.Default;
                if (isSprite)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                }
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = !isSprite;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;

            string[] parts = assetPath.Split('/');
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
