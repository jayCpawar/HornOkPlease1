using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Movable Victory Drift anchor placed in the clear open lane center past StartFinish_Gate.
    /// Draws Gizmos for entry alignment arrow, drift sweep arc, final hero footprint, and road clearance radius.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VictoryDriftZone : MonoBehaviour
    {
        [Header("Drift Arc & Hero Pose")]
        [Min(4f)] [SerializeField] private float _driftArcLength = 18.0f;
        [Range(75f, 115f)] [SerializeField] private float _driftAngleDeg = 96f;
        [Min(1.5f)] [SerializeField] private float _safetyRadius = 3.2f;
        [SerializeField] private float _preferredDriftSideSign = 1f;

        [Header("Road Surface Snap")]
        [SerializeField] private float _groundSnapOffset = 0.55f;
        [SerializeField] private float _raycastUp = 6.0f;
        [SerializeField] private float _raycastDistance = 16.0f;

        private readonly RaycastHit[] _groundHits = new RaycastHit[4];

        public float SafetyRadius => _safetyRadius;
        public float PreferredDriftSideSign => _preferredDriftSideSign >= 0f ? 1f : -1f;
        public float DriftArcLength => _driftArcLength;
        public float DriftAngleDeg => _driftAngleDeg;

        public void GetEntryPose(out Vector3 entryPos, out Vector3 entryFwd)
        {
            entryFwd = transform.forward;
            entryFwd.y = 0f;
            if (entryFwd.sqrMagnitude < 0.0001f) entryFwd = Vector3.forward;
            entryFwd.Normalize();
            entryPos = SnapToRoad(transform.position);
        }

        public void GetDriftPose(float t01, float sideSign, out Vector3 pos, out Quaternion rot)
        {
            GetDriftPose(t01, sideSign, _driftArcLength, _driftAngleDeg, out pos, out rot);
        }

        public void GetDriftPose(float t01, float sideSign, float arcLength, float driftAngleDeg, out Vector3 pos, out Quaternion rot, float yawFractionOverride = -1f)
        {
            float u = Mathf.Clamp01(t01);
            // Textbook constant-friction braking curve: x(u) = L * (1 - (1 - u)^2), v(u) = v0 * (1 - u)
            // Zero sluggish tail crawl; pairs seamlessly with constant du/dt = v0 / (2 * L)!
            float inv = 1f - u;
            float forwardEase = 1f - inv * inv;
            float lateralCurveT = SmoothStep(Mathf.Clamp01((u - 0.08f) / 0.84f));

            GetEntryPose(out Vector3 entryPos, out Vector3 entryFwd);
            Vector3 entryRight = new Vector3(entryFwd.z, 0f, -entryFwd.x);

            float forwardTravel = Mathf.Max(4f, arcLength) * forwardEase;
            float maxLateralOffset = Mathf.Min(1.85f, _safetyRadius * 0.56f);
            float lateralCurve = sideSign * Mathf.Sin(lateralCurveT * Mathf.PI * 0.5f) * maxLateralOffset;

            Vector3 candidate = entryPos + entryFwd * forwardTravel + entryRight * lateralCurve;
            pos = SnapToRoad(candidate);

            float baseYaw = Quaternion.LookRotation(entryFwd, Vector3.up).eulerAngles.y;
            float yawProgress = yawFractionOverride >= 0f ? Mathf.Clamp01(yawFractionOverride) : SmoothStep(u);
            float yaw = baseYaw + sideSign * driftAngleDeg * yawProgress;
            rot = Quaternion.Euler(0f, yaw, 0f);
        }

        public void GetFinalHeroPose(float sideSign, out Vector3 pos, out Quaternion rot)
        {
            GetDriftPose(1f, sideSign, _driftArcLength, _driftAngleDeg, out pos, out rot, 1f);
        }

        private Vector3 SnapToRoad(Vector3 candidate)
        {
            int trackRoad = LayerMask.NameToLayer("TrackRoad");
            int mask = trackRoad >= 0 ? (1 << trackRoad) : Physics.DefaultRaycastLayers;

            Vector3 origin = candidate + Vector3.up * _raycastUp;
            int hits = Physics.RaycastNonAlloc(origin, Vector3.down, _groundHits, _raycastDistance, mask, QueryTriggerInteraction.Ignore);
            if (hits > 0)
            {
                float bestY = float.NegativeInfinity;
                bool found = false;
                for (int i = 0; i < hits; i++)
                {
                    if (_groundHits[i].collider == null || _groundHits[i].collider.isTrigger) continue;
                    if (_groundHits[i].point.y > bestY) { bestY = _groundHits[i].point.y; found = true; }
                }
                if (found) return new Vector3(candidate.x, bestY + _groundSnapOffset, candidate.z);
            }

            return new Vector3(candidate.x, candidate.y + _groundSnapOffset, candidate.z);
        }

        private static float SmoothStep(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private void OnDrawGizmos()
        {
            Color prev = Gizmos.color;
            Matrix4x4 prevM = Gizmos.matrix;

            Vector3 entryPos = transform.position + Vector3.up * 0.25f;
            Vector3 fwd = transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
            float sign = PreferredDriftSideSign;

            // 1. Entry alignment green arrow
            Gizmos.color = new Color(0.15f, 0.95f, 0.45f, 0.95f);
            Gizmos.DrawLine(entryPos - fwd * 2.5f, entryPos + fwd * 2.0f);
            Gizmos.DrawLine(entryPos + fwd * 2.0f, entryPos + fwd * 1.1f + right * 0.6f);
            Gizmos.DrawLine(entryPos + fwd * 2.0f, entryPos + fwd * 1.1f - right * 0.6f);

            // 2. Drift sweep arc
            Gizmos.color = new Color(0.0f, 0.90f, 1.0f, 0.90f);
            Vector3 prevPt = entryPos;
            const int steps = 16;
            float maxLateralOffset = Mathf.Min(1.85f, _safetyRadius * 0.56f);
            for (int i = 1; i <= steps; i++)
            {
                float u = (float)i / steps;
                float inv = 1f - u;
                float forwardEase = 1f - inv * inv;
                float lateralCurveT = SmoothStep(Mathf.Clamp01((u - 0.08f) / 0.84f));
                Vector3 pt = entryPos + fwd * (_driftArcLength * forwardEase) + right * (sign * Mathf.Sin(lateralCurveT * Mathf.PI * 0.5f) * maxLateralOffset);
                Gizmos.DrawLine(prevPt, pt);
                prevPt = pt;
            }

            // 3. Final parked hero footprint box (gold)
            float baseYaw = Quaternion.LookRotation(fwd, Vector3.up).eulerAngles.y;
            Quaternion finalRot = Quaternion.Euler(0f, baseYaw + sign * _driftAngleDeg, 0f);
            Gizmos.matrix = Matrix4x4.TRS(prevPt + Vector3.up * 0.55f, finalRot, Vector3.one);
            Gizmos.color = new Color(0.96f, 0.72f, 0.18f, 0.95f);
            Gizmos.DrawWireCube(Vector3.zero, new Vector3(1.1f, 1.3f, 2.2f));
            Gizmos.matrix = prevM;

            // 4. Safety clearance radius around entry & final pose
            Gizmos.color = new Color(0.0f, 0.90f, 1.0f, 0.30f);
            Gizmos.DrawWireSphere(entryPos, _safetyRadius);
            Gizmos.DrawWireSphere(prevPt, _safetyRadius);

            Gizmos.color = prev;
            Gizmos.matrix = prevM;
        }
    }
}
