using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Data-driven vehicle entry consumed by <see cref="VehicleCatalogSO"/> and race spawners.
    /// </summary>
    [CreateAssetMenu(fileName = "VehicleDef_Default", menuName = "Kalyan Rush/Vehicles/Vehicle Definition")]
    public sealed class VehicleDefinitionSO : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string _vehicleId = "scooty_vintage_pink";
        [SerializeField] private string _displayName = "Vintage Commuter 125";

        [Header("Prefab & Visual Paint Target")]
        [SerializeField] private GameObject _vehiclePrefab;
        [SerializeField] private string _bodyPaintRendererName = "VintagePinkScooter";
        [SerializeField] private int _bodyPaintMaterialSlot = 0;
        [SerializeField] private Color _defaultBodyColor = new Color(1.0f, 0.72f, 0.80f, 1.0f);

        [Header("Optional Handling Override (e.g. ScootyStatsSO)")]
        [SerializeField] private ScriptableObject _handlingOverride;

        public string VehicleId => _vehicleId;
        public string DisplayName => _displayName;
        public GameObject VehiclePrefab => _vehiclePrefab;
        public string BodyPaintRendererName => _bodyPaintRendererName;
        public int BodyPaintMaterialSlot => _bodyPaintMaterialSlot;
        public Color DefaultBodyColor => _defaultBodyColor;
        public ScriptableObject HandlingOverride => _handlingOverride;
    }
}
