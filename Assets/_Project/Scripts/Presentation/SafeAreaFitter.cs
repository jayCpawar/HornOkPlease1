using UnityEngine;

namespace KalyanRush.Presentation
{
    /// <summary>
    /// Fits a UI RectTransform's normalized anchors to <see cref="Screen.safeArea"/>
    /// so notches, camera punch-holes, and home gesture bars never overlap HUD controls.
    /// Uses event-driven <see cref="OnRectTransformDimensionsChange"/> instead of per-frame Update().
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private RectTransform _rectTransform;
        private Rect _lastSafeArea;
        private int _lastScreenWidth;
        private int _lastScreenHeight;
        private bool _isInitialized;

        private void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
            _isInitialized = true;
            Refresh();
        }

        private void OnEnable()
        {
            if (!_isInitialized)
            {
                _rectTransform = GetComponent<RectTransform>();
                _isInitialized = true;
            }
            Refresh();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!_isInitialized) return;
            Refresh();
        }

        public void Refresh()
        {
            if (_rectTransform == null) return;

            int screenW = Screen.width;
            int screenH = Screen.height;
            if (screenW <= 0 || screenH <= 0) return;

            Rect safeArea = Screen.safeArea;
            if (safeArea.width <= 0f || safeArea.height <= 0f) return;
            if (safeArea == _lastSafeArea && screenW == _lastScreenWidth && screenH == _lastScreenHeight)
            {
                return;
            }

            _lastSafeArea = safeArea;
            _lastScreenWidth = screenW;
            _lastScreenHeight = screenH;

            float invW = 1f / screenW;
            float invH = 1f / screenH;

            Vector2 anchorMin = new Vector2(
                Mathf.Clamp01(safeArea.xMin * invW),
                Mathf.Clamp01(safeArea.yMin * invH));
            Vector2 anchorMax = new Vector2(
                Mathf.Clamp01(safeArea.xMax * invW),
                Mathf.Clamp01(safeArea.yMax * invH));

            _rectTransform.anchorMin = anchorMin;
            _rectTransform.anchorMax = anchorMax;
            _rectTransform.offsetMin = Vector2.zero;
            _rectTransform.offsetMax = Vector2.zero;
        }
    }
}
