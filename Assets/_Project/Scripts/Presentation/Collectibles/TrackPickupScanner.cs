using System.Collections.Generic;
using KalyanRush.Core;
using UnityEngine;

namespace KalyanRush.Presentation.Collectibles
{
    /// <summary>
    /// Zero-GC track pickup scanner implementing <see cref="IPickupScanner"/> so AI racers
    /// (especially Scavenger archetypes) detect and steer toward active Boost pickups ahead.
    /// </summary>
    public sealed class TrackPickupScanner : IPickupScanner
    {
        public static readonly TrackPickupScanner Instance = new TrackPickupScanner();

        private static readonly List<CollectibleItem> RegisteredItems = new List<CollectibleItem>(128);

        private TrackPickupScanner() { }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            RegisteredItems.Clear();
        }

        internal static void RegisterItem(CollectibleItem item)
        {
            if (item != null && !RegisteredItems.Contains(item))
            {
                RegisteredItems.Add(item);
            }
        }

        internal static void UnregisterItem(CollectibleItem item)
        {
            if (item != null)
            {
                RegisteredItems.Remove(item);
            }
        }

        public static void RespawnAllItems()
        {
            for (int i = 0; i < RegisteredItems.Count; i++)
            {
                if (RegisteredItems[i] != null)
                {
                    RegisteredItems[i].ForceRespawnNow();
                }
            }
        }

        public bool TryFindNearestPickupAhead(
            Vector3 origin,
            Vector3 forward,
            float maxDistance,
            float maxLateralOffset,
            out PickupCandidate candidate)
        {
            candidate = default;
            float bestDistSq = maxDistance * maxDistance;
            bool found = false;

            Vector3 flatFwd = new Vector3(forward.x, 0f, forward.z);
            if (flatFwd.sqrMagnitude < 0.0001f)
            {
                return false;
            }
            flatFwd.Normalize();
            Vector3 flatRight = new Vector3(flatFwd.z, 0f, -flatFwd.x);

            for (int i = 0; i < RegisteredItems.Count; i++)
            {
                CollectibleItem item = RegisteredItems[i];
                if (item == null || !item.IsAvailable || item.Definition == null)
                {
                    continue;
                }

                if (!item.Definition.AllowAICollection)
                {
                    continue;
                }

                Vector3 delta = item.transform.position - origin;
                delta.y = 0f;

                float ahead = Vector3.Dot(delta, flatFwd);
                if (ahead <= 1.5f || ahead > maxDistance)
                {
                    continue;
                }

                float lateral = Vector3.Dot(delta, flatRight);
                if (Mathf.Abs(lateral) > maxLateralOffset)
                {
                    continue;
                }

                float dSq = delta.sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    candidate = new PickupCandidate(
                        item.GetInstanceID(),
                        item.transform.position,
                        ahead,
                        lateral,
                        (byte)item.Definition.Category);
                    found = true;
                }
            }

            return found;
        }
    }
}
