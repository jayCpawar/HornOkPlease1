using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Central ScriptableObject catalog of playable/AI vehicles.
    /// Spawners resolve prefabs solely from this catalog so future vehicles require zero code changes.
    /// </summary>
    [CreateAssetMenu(fileName = "VehicleCatalog", menuName = "Kalyan Rush/Vehicles/Vehicle Catalog")]
    public sealed class VehicleCatalogSO : ScriptableObject
    {
        [SerializeField] private List<VehicleDefinitionSO> _vehicles = new List<VehicleDefinitionSO>();
        [SerializeField] private int _defaultVehicleIndex = 0;

        public IReadOnlyList<VehicleDefinitionSO> Vehicles => _vehicles;
        public int Count => _vehicles != null ? _vehicles.Count : 0;

        public VehicleDefinitionSO ResolveDefault()
        {
            if (_vehicles == null || _vehicles.Count == 0)
            {
                return null;
            }

            if (_defaultVehicleIndex >= 0 && _defaultVehicleIndex < _vehicles.Count && _vehicles[_defaultVehicleIndex] != null)
            {
                return _vehicles[_defaultVehicleIndex];
            }

            for (int i = 0; i < _vehicles.Count; i++)
            {
                if (_vehicles[i] != null)
                {
                    return _vehicles[i];
                }
            }

            return null;
        }

        public VehicleDefinitionSO ResolveRandom(System.Random rng = null)
        {
            if (_vehicles == null || _vehicles.Count == 0)
            {
                return null;
            }

            int count = _vehicles.Count;
            int startIndex = rng != null ? rng.Next(0, count) : Random.Range(0, count);
            for (int offset = 0; offset < count; offset++)
            {
                VehicleDefinitionSO candidate = _vehicles[(startIndex + offset) % count];
                if (candidate != null)
                {
                    return candidate;
                }
            }

            return null;
        }

        public VehicleDefinitionSO ResolveById(string vehicleId)
        {
            if (string.IsNullOrEmpty(vehicleId) || _vehicles == null)
            {
                return ResolveDefault();
            }

            for (int i = 0; i < _vehicles.Count; i++)
            {
                VehicleDefinitionSO entry = _vehicles[i];
                if (entry != null && string.Equals(entry.VehicleId, vehicleId, System.StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return ResolveDefault();
        }
    }
}
