using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Presentation.Collectibles
{
    /// <summary>
    /// Designer-friendly placement helper for curved lines of 3-5 coins or single Boost Power-Ups.
    /// Draws clear Scene View Gizmos and auto-snaps child collectibles onto the TrackRoad surface.
    /// </summary>
    public sealed class CollectibleSpawnerLine : MonoBehaviour
    {
        [Header("Collectible Setup")]
        [SerializeField] private CollectibleDefinitionSO _definition;
        [SerializeField] private GameObject _itemPrefab;
        [Min(1)] [SerializeField] private int _itemCount = 4;
        [Min(1.0f)] [SerializeField] private float _spacingMeters = 4.2f;
        [SerializeField] private float _curveLateralArc = 0f;
        [SerializeField] private float _heightAboveRoad = 0.85f;
        [SerializeField] private float _raycastUp = 8.0f;

        [ContextMenu("Snap & Populate Collectibles")]
        public void PopulateAndSnap()
        {
            if (_itemPrefab == null) return;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (Application.isPlaying) Destroy(c.gameObject);
                else DestroyImmediate(c.gameObject);
            }

            int count = Mathf.Max(1, _itemCount);
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int mask = trackRoadLayer >= 0 ? (1 << trackRoadLayer) : Physics.DefaultRaycastLayers;

            for (int i = 0; i < count; i++)
            {
                Vector3 localPos = ComputeLocalPoint(i, count);
                Vector3 worldPos = transform.TransformPoint(localPos);
                if (Physics.Raycast(worldPos + Vector3.up * _raycastUp, Vector3.down, out RaycastHit hit, _raycastUp * 2.5f, mask, QueryTriggerInteraction.Ignore))
                {
                    worldPos.y = hit.point.y + _heightAboveRoad;
                }
                else
                {
                    worldPos.y += _heightAboveRoad;
                }

                GameObject go = Instantiate(_itemPrefab, worldPos, transform.rotation, transform);
                go.name = $"{_itemPrefab.name}_{i + 1:00}";
                CollectibleItem item = go.GetComponent<CollectibleItem>();
                if (item != null && _definition != null)
                {
                    item.SetDefinition(_definition);
                }
            }
        }

        private Vector3 ComputeLocalPoint(int index, int count)
        {
            float t = count <= 1 ? 0.5f : (float)index / (count - 1);
            float z = (index - (count - 1) * 0.5f) * _spacingMeters;
            float arc = Mathf.Sin(t * Mathf.PI) * _curveLateralArc;
            return new Vector3(arc, 0f, z);
        }

        private void OnDrawGizmos()
        {
            bool isBoost = _definition != null && _definition.Category == CollectibleCategory.Boost;
            Gizmos.color = isBoost ? new Color(0.0f, 0.9f, 1.0f, 0.9f) : new Color(0.96f, 0.72f, 0.18f, 0.9f);

            int count = Mathf.Max(1, _itemCount);
            Vector3 prev = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                Vector3 wp = transform.TransformPoint(ComputeLocalPoint(i, count) + Vector3.up * _heightAboveRoad);
                Gizmos.DrawWireSphere(wp, isBoost ? 0.75f : 0.45f);
                if (i > 0) Gizmos.DrawLine(prev, wp);
                prev = wp;
            }
        }
    }
}
