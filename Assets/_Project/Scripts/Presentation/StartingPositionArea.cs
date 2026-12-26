using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Movable race starting-grid anchor placed near the Start/Finish Gate.
    /// Moving or rotating this GameObject in the Scene View moves the entire
    /// Player + AI spawn formation cleanly with automatic road-surface height snapping.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class StartingPositionArea : MonoBehaviour
    {
        public const int DefaultSlotCount = 5;

        [Header("Grid Layout Settings")]
        [Min(1)] [SerializeField] private int _rows = 3;
        [Min(1)] [SerializeField] private int _columns = 2;
        [Min(1.5f)] [SerializeField] private float _longitudinalSpacing = 4.4f;
        [Min(1.2f)] [SerializeField] private float _lateralSpacing = 2.6f;
        [SerializeField] private float _staggerRowOffset = 1.6f;

        [Header("Road Surface Ground Snap")]
        [SerializeField] private float _groundSnapOffset = 0.55f;
        [SerializeField] private float _raycastUpOffset = 6.0f;
        [SerializeField] private float _raycastDistance = 18.0f;
        [SerializeField] private LayerMask _groundLayerMask = ~0;

        [Header("Optional Explicit Slot Transforms (Slot_01_Player .. Slot_05_AI)")]
        [SerializeField] private Transform[] _slotTransforms;

        [Header("Scene Gizmos")]
        [SerializeField] private bool _showGizmos = true;
        [SerializeField] private Vector3 _scooterGizmoSize = new Vector3(1.1f, 1.3f, 2.2f);

        private readonly RaycastHit[] _groundHitBuffer = new RaycastHit[4];

        public int SlotCount => _slotTransforms != null && _slotTransforms.Length > 0
            ? _slotTransforms.Length
            : Mathf.Max(DefaultSlotCount, _rows * _columns);

        public float GroundSnapOffset => _groundSnapOffset;
        public Transform[] SlotTransforms => _slotTransforms;

        public void SetSlotTransforms(Transform[] slots)
        {
            _slotTransforms = slots;
        }

        /// <summary>
        /// Computes the world-space spawn pose for a grid slot (0 = Player, 1..N = AI)
        /// using this anchor's current transform and road-surface raycast snapping.
        /// Zero-GC at runtime.
        /// </summary>
        public void GetSlotPose(int slotIndex, out Vector3 worldPos, out Quaternion worldRot)
        {
            if (_slotTransforms != null && slotIndex >= 0 && slotIndex < _slotTransforms.Length && _slotTransforms[slotIndex] != null)
            {
                Transform slot = _slotTransforms[slotIndex];
                worldRot = slot.rotation;
                worldPos = SnapToGround(slot.position);
                return;
            }

            Vector3 localOffset = ComputeLocalGridOffset(slotIndex);
            worldPos = SnapToGround(transform.TransformPoint(localOffset));
            worldRot = transform.rotation;
        }

        public Vector3 ComputeLocalGridOffset(int slotIndex)
        {
            int cols = Mathf.Max(1, _columns);
            int row = slotIndex / cols;
            int col = slotIndex % cols;

            float x = (col - (cols - 1) * 0.5f) * _lateralSpacing;
            float z = -row * _longitudinalSpacing - (col % 2 == 1 ? _staggerRowOffset : 0f);
            return new Vector3(x, 0f, z);
        }

        private Vector3 SnapToGround(Vector3 candidatePos)
        {
            int trackRoadLayer = LayerMask.NameToLayer("TrackRoad");
            int mask = trackRoadLayer >= 0 ? (1 << trackRoadLayer) : _groundLayerMask.value;

            Vector3 rayOrigin = candidatePos + Vector3.up * _raycastUpOffset;
            int hitCount = Physics.RaycastNonAlloc(
                rayOrigin,
                Vector3.down,
                _groundHitBuffer,
                _raycastDistance,
                mask,
                QueryTriggerInteraction.Ignore);

            if (hitCount <= 0 && mask != _groundLayerMask.value)
            {
                hitCount = Physics.RaycastNonAlloc(
                    rayOrigin,
                    Vector3.down,
                    _groundHitBuffer,
                    _raycastDistance,
                    _groundLayerMask,
                    QueryTriggerInteraction.Ignore);
            }

            if (hitCount > 0)
            {
                float bestY = float.NegativeInfinity;
                bool found = false;
                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit hit = _groundHitBuffer[i];
                    if (hit.collider == null || hit.collider.isTrigger) continue;
                    if (hit.point.y > bestY)
                    {
                        bestY = hit.point.y;
                        found = true;
                    }
                }

                if (found)
                {
                    return new Vector3(candidatePos.x, bestY + _groundSnapOffset, candidatePos.z);
                }
            }

            return new Vector3(candidatePos.x, candidatePos.y + _groundSnapOffset, candidatePos.z);
        }

        [ContextMenu("Rebuild Default Child Slots")]
        public void RebuildDefaultChildSlots()
        {
            string[] names =
            {
                "Slot_01_Player",
                "Slot_02_AI",
                "Slot_03_AI",
                "Slot_04_AI",
                "Slot_05_AI"
            };

            Transform[] slots = new Transform[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                Transform existing = transform.Find(names[i]);
                if (existing == null)
                {
                    GameObject go = new GameObject(names[i]);
                    go.transform.SetParent(transform, false);
                    existing = go.transform;
                }

                existing.localPosition = ComputeLocalGridOffset(i);
                existing.localRotation = Quaternion.identity;
                slots[i] = existing;
            }

            _slotTransforms = slots;
        }

        private void OnDrawGizmos()
        {
            if (!_showGizmos) return;

            Matrix4x4 prevMatrix = Gizmos.matrix;
            Color prevColor = Gizmos.color;

            int count = Mathf.Max(DefaultSlotCount, SlotCount);
            float maxBack = ((count - 1) / Mathf.Max(1, _columns)) * _longitudinalSpacing + _staggerRowOffset + _scooterGizmoSize.z;
            float areaWidth = Mathf.Max(1, _columns) * _lateralSpacing + _scooterGizmoSize.x + 1.0f;

            // Spawn area boundary
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(0.0f, 0.90f, 1.0f, 0.35f);
            Vector3 center = new Vector3(0f, 0.25f, -(maxBack - _scooterGizmoSize.z) * 0.5f);
            Vector3 areaSize = new Vector3(areaWidth, 0.4f, maxBack + 1.0f);
            Gizmos.DrawWireCube(center, areaSize);

            // Forward arrow
            Gizmos.color = new Color(0.0f, 1.0f, 0.5f, 0.95f);
            Vector3 arrowStart = new Vector3(0f, 0.6f, 0.5f);
            Vector3 arrowEnd = new Vector3(0f, 0.6f, 5.0f);
            Gizmos.DrawLine(arrowStart, arrowEnd);
            Gizmos.DrawLine(arrowEnd, arrowEnd + new Vector3(-0.8f, 0f, -1.2f));
            Gizmos.DrawLine(arrowEnd, arrowEnd + new Vector3(0.8f, 0f, -1.2f));

            // Individual slot boxes
            for (int i = 0; i < count; i++)
            {
                bool isPlayer = i == 0;
                Gizmos.color = isPlayer
                    ? new Color(0.0f, 0.90f, 1.0f, 0.90f)
                    : new Color(0.96f, 0.72f, 0.18f, 0.85f);

                if (_slotTransforms != null && i < _slotTransforms.Length && _slotTransforms[i] != null)
                {
                    Gizmos.matrix = _slotTransforms[i].localToWorldMatrix;
                    Gizmos.DrawWireCube(new Vector3(0f, _scooterGizmoSize.y * 0.5f, 0f), _scooterGizmoSize);
                    Gizmos.DrawLine(new Vector3(0f, _scooterGizmoSize.y * 0.5f, 0.2f), new Vector3(0f, _scooterGizmoSize.y * 0.5f, _scooterGizmoSize.z * 0.75f));
                }
                else
                {
                    Gizmos.matrix = transform.localToWorldMatrix;
                    Vector3 pos = ComputeLocalGridOffset(i) + new Vector3(0f, _scooterGizmoSize.y * 0.5f, 0f);
                    Gizmos.DrawWireCube(pos, _scooterGizmoSize);
                }
            }

            Gizmos.matrix = prevMatrix;
            Gizmos.color = prevColor;
        }
    }
}
