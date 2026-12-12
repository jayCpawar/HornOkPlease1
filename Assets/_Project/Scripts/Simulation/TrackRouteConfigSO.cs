using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Authoring configuration containing GPS origin, arcade scale factor, and ordered loop waypoints.
    /// </summary>
    [CreateAssetMenu(fileName = "TrackRouteConfig", menuName = "Kalyan Rush/Track Route Config", order = 10)]
    public sealed class TrackRouteConfigSO : ScriptableObject
    {
        public const double DefaultOriginLatitude = 19.2476;
        public const double DefaultOriginLongitude = 73.1198;
        public const float DefaultTrackScale = 0.85f;

        [Header("GPS Origin & Arcade Scaling")]
        public double OriginLatitude = DefaultOriginLatitude;
        public double OriginLongitude = DefaultOriginLongitude;

        [Tooltip("Scales horizontal X/Z while keeping RoadWidthMeters and ElevationMeters intact for snappy arcade pacing.")]
        [Min(0.1f)]
        public float TrackScale = DefaultTrackScale;

        [Header("Kalyan West Loop Waypoints")]
        public List<TrackWaypointData> Waypoints = CreateDefaultWaypoints();

        private void Reset()
        {
            ResetToDefaultKalyanLoop();
        }

        public void ResetToDefaultKalyanLoop()
        {
            OriginLatitude = DefaultOriginLatitude;
            OriginLongitude = DefaultOriginLongitude;
            TrackScale = DefaultTrackScale;
            Waypoints = CreateDefaultWaypoints();
        }

        public static List<TrackWaypointData> CreateDefaultWaypoints()
        {
            return new List<TrackWaypointData>(9)
            {
                new TrackWaypointData
                {
                    Name = "Durgadi_Circle",
                    Latitude = 19.2476,
                    Longitude = 73.1198,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 14.5f,
                    SectorIndex = 0,
                    BuildingDensity = 0.5f
                },
                new TrackWaypointData
                {
                    Name = "Lal_Chowki",
                    Latitude = 19.2446,
                    Longitude = 73.1243,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 14.0f,
                    SectorIndex = 0,
                    BuildingDensity = 0.7f
                },
                new TrackWaypointData
                {
                    Name = "Sahajanand_Chowk",
                    Latitude = 19.2412,
                    Longitude = 73.1270,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 12.5f,
                    SectorIndex = 0,
                    BuildingDensity = 0.85f
                },
                new TrackWaypointData
                {
                    Name = "Shivaji_Maharaj_Chowk",
                    Latitude = 19.2391,
                    Longitude = 73.1286,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 9.5f,
                    SectorIndex = 1,
                    BuildingDensity = 1.0f
                },
                new TrackWaypointData
                {
                    Name = "BailBazar_NarrowLane",
                    Latitude = 19.2375,
                    Longitude = 73.1245,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 9.0f,
                    SectorIndex = 1,
                    BuildingDensity = 1.0f
                },
                new TrackWaypointData
                {
                    Name = "APMC_Market",
                    Latitude = 19.2368,
                    Longitude = 73.1200,
                    ElevationMeters = 0.0f,
                    RoadWidthMeters = 10.5f,
                    SectorIndex = 1,
                    BuildingDensity = 0.8f
                },
                new TrackWaypointData
                {
                    Name = "Flyover_Climb",
                    Latitude = 19.2395,
                    Longitude = 73.1186,
                    ElevationMeters = 4.5f,
                    RoadWidthMeters = 14.0f,
                    SectorIndex = 2,
                    BuildingDensity = 0.1f
                },
                new TrackWaypointData
                {
                    Name = "Flyover_Deck",
                    Latitude = 19.2435,
                    Longitude = 73.1188,
                    ElevationMeters = 8.5f,
                    RoadWidthMeters = 14.5f,
                    SectorIndex = 2,
                    BuildingDensity = 0.0f
                },
                new TrackWaypointData
                {
                    Name = "Flyover_Descent",
                    Latitude = 19.2460,
                    Longitude = 73.1192,
                    ElevationMeters = 3.5f,
                    RoadWidthMeters = 14.5f,
                    SectorIndex = 3,
                    BuildingDensity = 0.3f
                }
            };
        }
    }
}
