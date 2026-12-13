using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Pre-baked 2D radar bounds and texture metadata for zero-GC world-to-minimap projection.
    /// Lives in KalyanRush.Core so both Simulation/Editor bakers and Presentation HUD can reference it cleanly.
    /// </summary>
    [CreateAssetMenu(fileName = "KalyanMinimap_Data", menuName = "Kalyan Rush/Minimap Data")]
    public sealed class MinimapDataSO : ScriptableObject
    {
        public Texture2D MapTexture;
        public Sprite MapSprite;

        [Header("Square World Bounds (Meters)")]
        public float WorldMinX = -400f;
        public float WorldMaxX = 1200f;
        public float WorldMinZ = -1600f;
        public float WorldMaxZ = 0f;

        [Header("Track Anchor")]
        public Vector2 StartFinishWorldXZ;

        public float WorldSpanMeters => Mathf.Max(1f, WorldMaxX - WorldMinX);

        /// <summary>
        /// Zero-GC projection from world (X, Z) coordinates to normalized [0..1, 0..1] radar UVs.
        /// </summary>
        public Vector2 WorldToNormalizedUV(Vector3 worldPos)
        {
            float spanX = WorldMaxX - WorldMinX;
            float spanZ = WorldMaxZ - WorldMinZ;
            float u = spanX > 0.0001f ? (worldPos.x - WorldMinX) / spanX : 0.5f;
            float v = spanZ > 0.0001f ? (worldPos.z - WorldMinZ) / spanZ : 0.5f;
            return new Vector2(u, v);
        }
    }
}
