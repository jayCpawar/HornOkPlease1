using System;
using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// GPS-referenced track waypoint descriptor used to generate the Kalyan West loop spline and city density.
    /// </summary>
    [Serializable]
    public struct TrackWaypointData
    {
        public string Name;
        public double Latitude;
        public double Longitude;
        public float ElevationMeters;
        public float RoadWidthMeters;
        [Range(0, 3)]
        public byte SectorIndex;
        [Range(0f, 1f)]
        public float BuildingDensity;
    }
}
