using System.Collections.Generic;
using UnityEngine;

namespace KalyanRush.Core
{
    /// <summary>
    /// Catalog of available CityDrift cities and the currently active city.
    /// </summary>
    [CreateAssetMenu(fileName = "CityCatalog", menuName = "Kalyan Rush/Cities/City Catalog")]
    public sealed class CityCatalogSO : ScriptableObject
    {
        [SerializeField] private List<CityDefinitionSO> _cities = new List<CityDefinitionSO>();
        [SerializeField] private int _activeCityIndex;

        public IReadOnlyList<CityDefinitionSO> Cities => _cities;
        public int ActiveCityIndex => _activeCityIndex;

        public CityDefinitionSO ActiveCity
        {
            get
            {
                if (_cities == null || _cities.Count == 0)
                {
                    return null;
                }

                int idx = Mathf.Clamp(_activeCityIndex, 0, _cities.Count - 1);
                return _cities[idx];
            }
        }

        public CityDefinitionSO ResolveById(string cityId)
        {
            if (_cities == null || string.IsNullOrEmpty(cityId))
            {
                return ActiveCity;
            }

            for (int i = 0; i < _cities.Count; i++)
            {
                CityDefinitionSO entry = _cities[i];
                if (entry != null && string.Equals(entry.CityId, cityId, System.StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return ActiveCity;
        }
    }
}
