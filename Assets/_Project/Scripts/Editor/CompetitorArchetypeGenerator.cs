using KalyanRush.Simulation;
using UnityEditor;
using UnityEngine;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Generates all 9 distinct <see cref="CompetitorArchetypeSO"/> assets under
    /// <c>Assets/_Project/Configs/AI/Archetypes/</c>.
    /// </summary>
    public static class CompetitorArchetypeGenerator
    {
        public const string OutputFolder = "Assets/_Project/Configs/AI/Archetypes";

        [MenuItem("Tools/Kalyan Rush/Generate AI Archetypes")]
        public static void GenerateAll()
        {
            EnsureFolder(OutputFolder);

            // All 9 colors are high-contrast and distinct from player vintage pink (1.0, 0.72, 0.80, 1.0).
            CreateOrUpdate("Archetype_01_Purist.asset", so => so.Configure(
                displayName: "Purist",
                archetypeId: CompetitorArchetypeId.Purist,
                primaryBodyColor: new Color(0.14f, 0.42f, 0.88f, 1.0f), // Cobalt Blue
                basePaceScale: 1.02f,
                cornerAggression: 0.65f,
                overtakeDesire: 0.55f,
                pickupAffinity: 0.05f,
                raceLineWeight: 1.00f,
                scavengeWeight: 0.05f,
                ramWeight: 0.05f,
                blockWeight: 0.10f,
                nemesisWeight: 0.15f,
                draftWeight: 0.20f,
                closerWeight: 0.20f,
                daredevilWeight: 0.10f,
                saboteurWeight: 0.05f,
                bruiserAggroRadius: 16.0f,
                gatekeeperBlockRadius: 11.0f,
                nemesisGrudgeDuration: 15.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 8.0f,
                motiveCommitSeconds: 1.85f,
                hysteresisBonus: 0.22f));

            CreateOrUpdate("Archetype_02_Scavenger.asset", so => so.Configure(
                displayName: "Scavenger",
                archetypeId: CompetitorArchetypeId.Scavenger,
                primaryBodyColor: new Color(0.12f, 0.74f, 0.42f, 1.0f), // Emerald Green
                basePaceScale: 0.99f,
                cornerAggression: 0.45f,
                overtakeDesire: 0.50f,
                pickupAffinity: 0.98f,
                raceLineWeight: 0.55f,
                scavengeWeight: 1.05f,
                ramWeight: 0.08f,
                blockWeight: 0.12f,
                nemesisWeight: 0.20f,
                draftWeight: 0.22f,
                closerWeight: 0.18f,
                daredevilWeight: 0.15f,
                saboteurWeight: 0.10f,
                bruiserAggroRadius: 15.5f,
                gatekeeperBlockRadius: 11.5f,
                nemesisGrudgeDuration: 16.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 7.5f,
                pickupScanDistance: 42.0f,
                motiveCommitSeconds: 1.65f,
                hysteresisBonus: 0.18f));

            CreateOrUpdate("Archetype_03_Bruiser.asset", so => so.Configure(
                displayName: "Bruiser",
                archetypeId: CompetitorArchetypeId.Bruiser,
                primaryBodyColor: new Color(0.86f, 0.16f, 0.18f, 1.0f), // Crimson Red
                basePaceScale: 1.00f,
                cornerAggression: 0.62f,
                overtakeDesire: 0.78f,
                pickupAffinity: 0.20f,
                raceLineWeight: 0.50f,
                scavengeWeight: 0.12f,
                ramWeight: 1.15f,
                blockWeight: 0.28f,
                nemesisWeight: 0.45f,
                draftWeight: 0.18f,
                closerWeight: 0.18f,
                daredevilWeight: 0.25f,
                saboteurWeight: 0.12f,
                bruiserAggroRadius: 18.5f,
                gatekeeperBlockRadius: 12.0f,
                nemesisGrudgeDuration: 19.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 7.0f,
                motiveCommitSeconds: 1.75f,
                hysteresisBonus: 0.20f));

            CreateOrUpdate("Archetype_04_Gatekeeper.asset", so => so.Configure(
                displayName: "Gatekeeper",
                archetypeId: CompetitorArchetypeId.Gatekeeper,
                primaryBodyColor: new Color(0.95f, 0.68f, 0.10f, 1.0f), // Amber Gold
                basePaceScale: 1.01f,
                cornerAggression: 0.52f,
                overtakeDesire: 0.42f,
                pickupAffinity: 0.15f,
                raceLineWeight: 0.52f,
                scavengeWeight: 0.10f,
                ramWeight: 0.20f,
                blockWeight: 1.12f,
                nemesisWeight: 0.30f,
                draftWeight: 0.15f,
                closerWeight: 0.20f,
                daredevilWeight: 0.12f,
                saboteurWeight: 0.18f,
                bruiserAggroRadius: 16.0f,
                gatekeeperBlockRadius: 14.0f,
                nemesisGrudgeDuration: 16.5f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 6.5f,
                motiveCommitSeconds: 1.70f,
                hysteresisBonus: 0.20f));

            CreateOrUpdate("Archetype_05_Nemesis.asset", so => so.Configure(
                displayName: "Nemesis",
                archetypeId: CompetitorArchetypeId.Nemesis,
                primaryBodyColor: new Color(0.52f, 0.16f, 0.78f, 1.0f), // Deep Violet
                basePaceScale: 1.01f,
                cornerAggression: 0.70f,
                overtakeDesire: 0.85f,
                pickupAffinity: 0.22f,
                raceLineWeight: 0.54f,
                scavengeWeight: 0.12f,
                ramWeight: 0.30f,
                blockWeight: 0.20f,
                nemesisWeight: 1.25f,
                draftWeight: 0.26f,
                closerWeight: 0.22f,
                daredevilWeight: 0.22f,
                saboteurWeight: 0.12f,
                bruiserAggroRadius: 17.0f,
                gatekeeperBlockRadius: 12.0f,
                nemesisGrudgeDuration: 18.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 7.0f,
                motiveCommitSeconds: 1.80f,
                hysteresisBonus: 0.20f));

            CreateOrUpdate("Archetype_06_Shadow.asset", so => so.Configure(
                displayName: "Shadow",
                archetypeId: CompetitorArchetypeId.Shadow,
                primaryBodyColor: new Color(0.10f, 0.56f, 0.62f, 1.0f), // Slate Teal
                basePaceScale: 0.99f,
                cornerAggression: 0.58f,
                overtakeDesire: 0.65f,
                pickupAffinity: 0.18f,
                raceLineWeight: 0.52f,
                scavengeWeight: 0.10f,
                ramWeight: 0.08f,
                blockWeight: 0.10f,
                nemesisWeight: 0.22f,
                draftWeight: 1.15f,
                closerWeight: 0.35f,
                daredevilWeight: 0.16f,
                saboteurWeight: 0.08f,
                bruiserAggroRadius: 15.0f,
                gatekeeperBlockRadius: 10.5f,
                nemesisGrudgeDuration: 16.0f,
                closerSprintProgress: 0.72f,
                hazardCooldown: 8.0f,
                draftDistanceMin: 5.0f,
                draftDistanceMax: 20.0f,
                motiveCommitSeconds: 1.75f,
                hysteresisBonus: 0.20f));

            CreateOrUpdate("Archetype_07_Closer.asset", so => so.Configure(
                displayName: "Closer",
                archetypeId: CompetitorArchetypeId.Closer,
                primaryBodyColor: new Color(0.94f, 0.40f, 0.10f, 1.0f), // Burnt Orange
                basePaceScale: 1.00f,
                cornerAggression: 0.55f,
                overtakeDesire: 0.60f,
                pickupAffinity: 0.25f,
                raceLineWeight: 0.68f,
                scavengeWeight: 0.15f,
                ramWeight: 0.08f,
                blockWeight: 0.14f,
                nemesisWeight: 0.20f,
                draftWeight: 0.30f,
                closerWeight: 1.20f,
                daredevilWeight: 0.14f,
                saboteurWeight: 0.08f,
                bruiserAggroRadius: 15.0f,
                gatekeeperBlockRadius: 11.0f,
                nemesisGrudgeDuration: 15.5f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 8.0f,
                motiveCommitSeconds: 1.85f,
                hysteresisBonus: 0.22f));

            CreateOrUpdate("Archetype_08_Daredevil.asset", so => so.Configure(
                displayName: "Daredevil",
                archetypeId: CompetitorArchetypeId.Daredevil,
                primaryBodyColor: new Color(0.58f, 0.86f, 0.12f, 1.0f), // Electric Lime
                basePaceScale: 1.03f,
                cornerAggression: 0.96f,
                overtakeDesire: 0.92f,
                pickupAffinity: 0.28f,
                raceLineWeight: 0.48f,
                scavengeWeight: 0.18f,
                ramWeight: 0.18f,
                blockWeight: 0.08f,
                nemesisWeight: 0.26f,
                draftWeight: 0.24f,
                closerWeight: 0.20f,
                daredevilWeight: 1.10f,
                saboteurWeight: 0.10f,
                bruiserAggroRadius: 16.0f,
                gatekeeperBlockRadius: 10.5f,
                nemesisGrudgeDuration: 16.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 7.5f,
                motiveCommitSeconds: 1.55f,
                hysteresisBonus: 0.18f));

            CreateOrUpdate("Archetype_09_Saboteur.asset", so => so.Configure(
                displayName: "Saboteur",
                archetypeId: CompetitorArchetypeId.Saboteur,
                primaryBodyColor: new Color(0.22f, 0.24f, 0.34f, 1.0f), // Charcoal Indigo
                basePaceScale: 0.99f,
                cornerAggression: 0.60f,
                overtakeDesire: 0.56f,
                pickupAffinity: 0.32f,
                raceLineWeight: 0.50f,
                scavengeWeight: 0.18f,
                ramWeight: 0.12f,
                blockWeight: 0.32f,
                nemesisWeight: 0.24f,
                draftWeight: 0.18f,
                closerWeight: 0.16f,
                daredevilWeight: 0.20f,
                saboteurWeight: 1.18f,
                bruiserAggroRadius: 15.5f,
                gatekeeperBlockRadius: 12.5f,
                nemesisGrudgeDuration: 17.0f,
                closerSprintProgress: 0.70f,
                hazardCooldown: 5.5f,
                motiveCommitSeconds: 1.65f,
                hysteresisBonus: 0.18f));

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[CompetitorArchetypeGenerator] Generated 9 AI archetype assets in {OutputFolder}");
        }

        private static void CreateOrUpdate(string fileName, System.Action<CompetitorArchetypeSO> configure)
        {
            string path = $"{OutputFolder}/{fileName}";
            CompetitorArchetypeSO asset = AssetDatabase.LoadAssetAtPath<CompetitorArchetypeSO>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<CompetitorArchetypeSO>();
                configure(asset);
                AssetDatabase.CreateAsset(asset, path);
            }
            else
            {
                configure(asset);
                EditorUtility.SetDirty(asset);
            }
        }

        private static void EnsureFolder(string folderPath)
        {
            if (AssetDatabase.IsValidFolder(folderPath))
            {
                return;
            }

            string[] parts = folderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
