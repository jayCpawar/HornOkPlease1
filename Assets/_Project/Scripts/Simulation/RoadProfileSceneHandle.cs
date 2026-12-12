using UnityEngine;

namespace KalyanRush.Simulation
{
    /// <summary>
    /// Lightweight runtime-safe anchor attached to KalyanTrack_Root holding references for the
    /// Editor Scene-View variable-width & center-divider handle overlay tool.
    /// Zero Update/FixedUpdate hooks and zero GC overhead.
    /// </summary>
    public sealed class RoadProfileSceneHandle : MonoBehaviour
    {
        public TrackCorridorConfigSO CorridorConfig;
        public BakedSplineAsset BakedSpline;
    }
}
