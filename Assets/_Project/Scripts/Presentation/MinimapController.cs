using KalyanRush.Core;
using KalyanRush.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Zero-GC top-right minimap controller running on SimulationRunner ITickable.
    /// Renders a pre-baked 2D map sprite in Rotating Follow Mode (GTA/racing style)
    /// or Full-Loop Overview Mode without a second Camera or RenderTexture.
    /// </summary>
    public sealed class MinimapController : MonoBehaviour, ITickable
    {
        public const int MaxMarkers = 16;

        [Header("Core References")]
        [SerializeField] private SimulationRunner _simulationRunner;
        [SerializeField] private MinimapDataSO mapData;
        [SerializeField] private Transform playerTransform;
        [SerializeField] private ScootyMotor playerMotor;
        [SerializeField] private CompetitorSpawner competitorSpawner;

        [Header("UI References")]
        [SerializeField] private RectTransform mapContainerRect;
        [SerializeField] private RectTransform mapImageRect;
        [SerializeField] private RectTransform playerArrowRect;
        [SerializeField] private RectTransform northBadgePivot;
        [SerializeField] private RectTransform northBadgeCounterRotate;
        [SerializeField] private Image mapImage;

        [Header("Marker Pool (Pre-Allocated, Zero-GC)")]
        [SerializeField] private RectTransform[] markerRects = new RectTransform[MaxMarkers];
        [SerializeField] private Image[] markerImages = new Image[MaxMarkers];

        [Header("Tuning")]
        [SerializeField] private bool startInOverviewMode;
        [SerializeField, Range(6f, 20f)] private float competitorMarkerSize = 11f;
        [SerializeField, Range(120f, 600f)] private float lowSpeedVisibleMeters = 280f;
        [SerializeField, Range(200f, 900f)] private float highSpeedVisibleMeters = 480f;
        [SerializeField, Range(20f, 220f)] private float maxSpeedForZoomKmh = 140f;
        [SerializeField, Range(0.5f, 1.0f)] private float overviewMapScale = 0.94f;
        [SerializeField, Range(1f, 20f)] private float zoomLerpSpeed = 5.5f;
        [SerializeField, Range(0f, 28f)] private float rimClampInsetPx = 10f;

        private readonly bool[] _markerActive = new bool[MaxMarkers];
        private readonly Vector3[] _markerWorldPositions = new Vector3[MaxMarkers];
        private readonly int[] _competitorMarkerHandles = new int[MaxMarkers];
        private bool _competitorHandlesInitialized;
        private bool _isOverviewMode;
        private float _currentZoom = 1f;
        private bool _registered;

        public bool IsOverviewMode => _isOverviewMode;

        public void BindPlayerTarget(Transform player, ScootyMotor motor)
        {
            playerTransform = player;
            playerMotor = motor;
            RefreshMinimap(0f, true);
        }

        private void Awake()
        {
            _isOverviewMode = startInOverviewMode;

            if (_simulationRunner == null)
            {
                _simulationRunner = FindFirstObjectByType<SimulationRunner>(FindObjectsInactive.Include);
            }

            if (competitorSpawner == null)
            {
                competitorSpawner = FindFirstObjectByType<CompetitorSpawner>(FindObjectsInactive.Include);
            }

            EnsureCompetitorHandlesInitialized();

            if (mapData != null)
            {
                _currentZoom = Mathf.Clamp(
                    mapData.WorldSpanMeters / Mathf.Max(40f, lowSpeedVisibleMeters),
                    1.0f,
                    16f);

                if (mapImage != null && mapData.MapSprite != null)
                {
                    mapImage.sprite = mapData.MapSprite;
                }
            }

            if (mapImage != null)
            {
                mapImage.raycastTarget = false;
            }

            if (markerRects != null)
            {
                int count = markerRects.Length < MaxMarkers ? markerRects.Length : MaxMarkers;
                for (int i = 0; i < count; i++)
                {
                    if (markerRects[i] != null && !_markerActive[i])
                    {
                        markerRects[i].gameObject.SetActive(false);
                    }

                    if (markerImages != null && i < markerImages.Length && markerImages[i] != null)
                    {
                        markerImages[i].raycastTarget = false;
                    }
                }
            }
        }

        private void OnEnable()
        {
            if (_simulationRunner != null && !_registered)
            {
                _simulationRunner.Register(this);
                _registered = true;
            }

            RefreshMinimap(0f, true);
        }

        private void OnDisable()
        {
            if (_simulationRunner != null && _registered)
            {
                _simulationRunner.Unregister(this);
                _registered = false;
            }
        }

        public void Tick(float dt)
        {
            Keyboard kb = Keyboard.current;
            if (kb != null && kb.mKey.wasPressedThisFrame)
            {
                ToggleMode();
                return;
            }

            RefreshCompetitorMarkers();
            RefreshMinimap(dt, false);
        }

        private void EnsureCompetitorHandlesInitialized()
        {
            if (_competitorHandlesInitialized) return;
            for (int i = 0; i < MaxMarkers; i++)
            {
                _competitorMarkerHandles[i] = -1;
            }
            _competitorHandlesInitialized = true;
        }

        private void RefreshCompetitorMarkers()
        {
            if (!_competitorHandlesInitialized)
            {
                EnsureCompetitorHandlesInitialized();
            }

            int activeCount = competitorSpawner != null ? competitorSpawner.SpawnedCount : 0;
            if (activeCount > MaxMarkers) activeCount = MaxMarkers;

            for (int i = 0; i < MaxMarkers; i++)
            {
                if (i < activeCount && competitorSpawner.TryGetCompetitorMarker(i, out Vector3 worldPos, out Color bodyColor))
                {
                    int handle = _competitorMarkerHandles[i];
                    if (handle < 0 || !_markerActive[handle])
                    {
                        handle = RegisterMarker(bodyColor, competitorMarkerSize);
                        _competitorMarkerHandles[i] = handle;
                    }
                    else if (markerImages != null && handle < markerImages.Length && markerImages[handle] != null)
                    {
                        Color current = markerImages[handle].color;
                        if (Mathf.Abs(current.r - bodyColor.r) > 0.01f ||
                            Mathf.Abs(current.g - bodyColor.g) > 0.01f ||
                            Mathf.Abs(current.b - bodyColor.b) > 0.01f)
                        {
                            bodyColor.a = 1f;
                            markerImages[handle].color = bodyColor;
                        }
                    }

                    if (handle >= 0)
                    {
                        UpdateMarkerPosition(handle, worldPos);
                    }
                }
                else
                {
                    int handle = _competitorMarkerHandles[i];
                    if (handle >= 0)
                    {
                        UnregisterMarker(handle);
                        _competitorMarkerHandles[i] = -1;
                    }
                }
            }
        }

        public void ToggleMode()
        {
            _isOverviewMode = !_isOverviewMode;
            RefreshMinimap(0f, true);
        }

        public void SetOverviewMode(bool overview)
        {
            if (_isOverviewMode == overview)
            {
                return;
            }

            _isOverviewMode = overview;
            RefreshMinimap(0f, true);
        }

        public int RegisterMarker(Color color, float size)
        {
            if (markerRects == null || markerImages == null)
            {
                return -1;
            }

            int capacity = markerRects.Length < markerImages.Length ? markerRects.Length : markerImages.Length;
            if (capacity > MaxMarkers)
            {
                capacity = MaxMarkers;
            }

            for (int i = 0; i < capacity; i++)
            {
                if (_markerActive[i])
                {
                    continue;
                }

                RectTransform rt = markerRects[i];
                Image img = markerImages[i];
                if (rt == null || img == null)
                {
                    continue;
                }

                _markerActive[i] = true;
                _markerWorldPositions[i] = Vector3.zero;
                img.color = color;
                img.raycastTarget = false;
                rt.sizeDelta = new Vector2(size, size);
                rt.gameObject.SetActive(true);
                return i;
            }

            return -1;
        }

        public void UpdateMarkerPosition(int handle, Vector3 worldPos)
        {
            if ((uint)handle >= MaxMarkers || !_markerActive[handle])
            {
                return;
            }

            _markerWorldPositions[handle] = worldPos;
        }

        public void UpdateMarkerColor(int handle, Color color)
        {
            if ((uint)handle >= MaxMarkers || !_markerActive[handle])
            {
                return;
            }

            if (markerImages != null && handle < markerImages.Length && markerImages[handle] != null)
            {
                markerImages[handle].color = color;
            }
        }

        public void UnregisterMarker(int handle)
        {
            if ((uint)handle >= MaxMarkers)
            {
                return;
            }

            _markerActive[handle] = false;
            if (markerRects != null && handle < markerRects.Length && markerRects[handle] != null)
            {
                markerRects[handle].gameObject.SetActive(false);
            }
        }

        private void RefreshMinimap(float dt, bool snap)
        {
            if (mapData == null || playerTransform == null || mapContainerRect == null || mapImageRect == null || playerArrowRect == null)
            {
                return;
            }

            float baseSize = mapContainerRect.rect.width;
            if (baseSize <= 1f)
            {
                baseSize = mapContainerRect.sizeDelta.x;
                if (baseSize <= 1f)
                {
                    baseSize = 220f;
                }
            }

            float maxRadius = Mathf.Max(8f, baseSize * 0.5f - rimClampInsetPx);
            float maxRadiusSqr = maxRadius * maxRadius;

            Vector3 playerPos = playerTransform.position;
            Vector2 playerUV = mapData.WorldToNormalizedUV(playerPos);
            Vector2 playerOffsetUnscaled = new Vector2((playerUV.x - 0.5f) * baseSize, (playerUV.y - 0.5f) * baseSize);

            Vector3 fwd = playerTransform.forward;
            fwd.y = 0f;
            float playerYawDeg = fwd.sqrMagnitude > 1e-6f ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg : 0f;

            if (_isOverviewMode)
            {
                float overviewZoom = Mathf.Clamp(overviewMapScale, 0.25f, 2f);
                mapImageRect.localScale = new Vector3(overviewZoom, overviewZoom, 1f);
                mapImageRect.localRotation = Quaternion.identity;
                mapImageRect.anchoredPosition = Vector2.zero;

                Vector2 arrowPos = new Vector2(playerOffsetUnscaled.x * overviewZoom, playerOffsetUnscaled.y * overviewZoom);
                float arrowDistSqr = arrowPos.sqrMagnitude;
                if (arrowDistSqr > maxRadiusSqr)
                {
                    float inv = maxRadius / Mathf.Sqrt(arrowDistSqr);
                    arrowPos.x *= inv;
                    arrowPos.y *= inv;
                }

                playerArrowRect.anchoredPosition = arrowPos;
                playerArrowRect.localRotation = Quaternion.Euler(0f, 0f, -playerYawDeg);

                if (northBadgePivot != null)
                {
                    northBadgePivot.localRotation = Quaternion.identity;
                }

                if (northBadgeCounterRotate != null)
                {
                    northBadgeCounterRotate.localRotation = Quaternion.identity;
                }

                UpdateMarkersOverview(baseSize, overviewZoom, maxRadius, maxRadiusSqr);
                return;
            }

            float spanMeters = mapData.WorldSpanMeters;
            float lowZoom = Mathf.Clamp(spanMeters / Mathf.Max(40f, lowSpeedVisibleMeters), 1.0f, 16f);
            float highZoom = Mathf.Clamp(spanMeters / Mathf.Max(lowSpeedVisibleMeters, highSpeedVisibleMeters), 1.0f, lowZoom);

            float speedKmh = playerMotor != null ? playerMotor.Telemetry.SpeedKmh : 0f;
            float speedT = Mathf.Clamp01(speedKmh / Mathf.Max(1f, maxSpeedForZoomKmh));
            float targetZoom = Mathf.Lerp(lowZoom, highZoom, speedT);

            if (snap || dt <= 0f)
            {
                _currentZoom = targetZoom;
            }
            else
            {
                _currentZoom = Mathf.Lerp(_currentZoom, targetZoom, 1f - Mathf.Exp(-zoomLerpSpeed * dt));
            }

            float zoom = _currentZoom;
            float rad = playerYawDeg * Mathf.Deg2Rad;
            float cosA = Mathf.Cos(rad);
            float sinA = Mathf.Sin(rad);

            float scaledX = playerOffsetUnscaled.x * zoom;
            float scaledY = playerOffsetUnscaled.y * zoom;
            float rotX = scaledX * cosA - scaledY * sinA;
            float rotY = scaledX * sinA + scaledY * cosA;

            mapImageRect.localScale = new Vector3(zoom, zoom, 1f);
            mapImageRect.localRotation = Quaternion.Euler(0f, 0f, playerYawDeg);
            mapImageRect.anchoredPosition = new Vector2(-rotX, -rotY);

            playerArrowRect.anchoredPosition = Vector2.zero;
            playerArrowRect.localRotation = Quaternion.identity;

            if (northBadgePivot != null)
            {
                northBadgePivot.localRotation = Quaternion.Euler(0f, 0f, playerYawDeg);
            }

            if (northBadgeCounterRotate != null)
            {
                northBadgeCounterRotate.localRotation = Quaternion.Euler(0f, 0f, -playerYawDeg);
            }

            UpdateMarkersFollow(playerUV, baseSize, zoom, cosA, sinA, maxRadius, maxRadiusSqr);
        }

        private void UpdateMarkersFollow(
            Vector2 playerUV,
            float baseSize,
            float zoom,
            float cosA,
            float sinA,
            float maxRadius,
            float maxRadiusSqr)
        {
            if (markerRects == null)
            {
                return;
            }

            int count = markerRects.Length < MaxMarkers ? markerRects.Length : MaxMarkers;
            for (int i = 0; i < count; i++)
            {
                if (!_markerActive[i])
                {
                    continue;
                }

                RectTransform rt = markerRects[i];
                if (rt == null)
                {
                    continue;
                }

                Vector2 mUV = mapData.WorldToNormalizedUV(_markerWorldPositions[i]);
                float dx = (mUV.x - playerUV.x) * baseSize * zoom;
                float dy = (mUV.y - playerUV.y) * baseSize * zoom;
                float rx = dx * cosA - dy * sinA;
                float ry = dx * sinA + dy * cosA;

                float sqrLen = rx * rx + ry * ry;
                if (sqrLen > maxRadiusSqr)
                {
                    float inv = maxRadius / Mathf.Sqrt(sqrLen);
                    rx *= inv;
                    ry *= inv;
                }

                rt.anchoredPosition = new Vector2(rx, ry);
            }
        }

        private void UpdateMarkersOverview(
            float baseSize,
            float overviewZoom,
            float maxRadius,
            float maxRadiusSqr)
        {
            if (markerRects == null)
            {
                return;
            }

            int count = markerRects.Length < MaxMarkers ? markerRects.Length : MaxMarkers;
            for (int i = 0; i < count; i++)
            {
                if (!_markerActive[i])
                {
                    continue;
                }

                RectTransform rt = markerRects[i];
                if (rt == null)
                {
                    continue;
                }

                Vector2 mUV = mapData.WorldToNormalizedUV(_markerWorldPositions[i]);
                float mx = (mUV.x - 0.5f) * baseSize * overviewZoom;
                float my = (mUV.y - 0.5f) * baseSize * overviewZoom;

                float sqrLen = mx * mx + my * my;
                if (sqrLen > maxRadiusSqr)
                {
                    float inv = maxRadius / Mathf.Sqrt(sqrLen);
                    mx *= inv;
                    my *= inv;
                }

                rt.anchoredPosition = new Vector2(mx, my);
            }
        }
    }
}
