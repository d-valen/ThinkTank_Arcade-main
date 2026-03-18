using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Per-piece "game feel" for the individual square tiles that make up a
/// Master_Block_Piece prefab. Attach to the same GameObject as the piece's
/// Image component.
///
/// Features
///   • Magnetic Hover  — scale pops to 1.08 on pointer-enter, returns on exit.
///   • Jelly Drag      — measures canvas-space velocity each frame and applies
///                       a squash-and-stretch along the axis of movement.
///
/// Coexistence with DraggableBlock.cs
///   DraggableBlock sets canvasGroup.blocksRaycasts = false while dragging, so
///   pointer events never fire during a drag — hover and squash are naturally
///   mutually exclusive.  The DOKill safety guards handle any edge cases.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class MasterBlockJuice : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    // -----------------------------------------------------------------------
    // Inspector
    // -----------------------------------------------------------------------

    [Header("Magnetic Hover")]
    [Tooltip("Target uniform scale when the pointer is over this piece.")]
    [SerializeField] private float hoverScale    = 1.08f;
    [Tooltip("Duration of the pop-in and pop-out transitions.")]
    [SerializeField] private float hoverDuration = 0.15f;

    [Header("Jelly Drag — Velocity Squash")]
    [Tooltip("Canvas-space units/second below which no squash is applied.")]
    [SerializeField] private float velocityThreshold = 80f;
    [Tooltip("Speed at which squash reaches its maximum amount (canvas units/s).")]
    [SerializeField] private float velocityMax       = 600f;
    [Tooltip("Maximum non-uniform scale deviation applied at velocityMax.  " +
             "e.g. 0.12 → stretch axis becomes 1.12, squash axis becomes 0.94.")]
    [Range(0.01f, 0.4f)]
    [SerializeField] private float maxSquashAmount   = 0.12f;
    [Tooltip("How quickly the squash eases back to (1,1) once velocity drops.")]
    [SerializeField] private float settleDuration    = 0.08f;

    // -----------------------------------------------------------------------
    // Private state
    // -----------------------------------------------------------------------

    private RectTransform _rt;
    private bool          _isHovered;
    private bool          _isSettling;   // true while a settle-back tween is running

    // Velocity tracking — measured in anchoredPosition (canvas) space per second
    private Vector2 _prevAnchoredPos;
    private Vector2 _screenVelocity;

    // DOTween handles
    private Tween _hoverTween;
    private Tween _squashTween;

    // -----------------------------------------------------------------------
    // Unity lifecycle
    // -----------------------------------------------------------------------

    private void Awake()
    {
        _rt               = GetComponent<RectTransform>();
        _prevAnchoredPos  = _rt.anchoredPosition;
    }

    private void Update()
    {
        // Compute canvas-space velocity (units per second) using anchoredPosition
        // so it is independent of canvas scale mode and render mode.
        Vector2 currentPos = _rt.anchoredPosition;
        _screenVelocity    = (currentPos - _prevAnchoredPos) / Time.deltaTime;
        _prevAnchoredPos   = currentPos;

        ApplySquashStretch(_screenVelocity);
    }

    private void OnDestroy()
    {
        // Prevent callbacks firing on a destroyed object.
        _hoverTween?.Kill();
        _squashTween?.Kill();
        transform.DOKill();
    }

    // -----------------------------------------------------------------------
    // IPointerEnterHandler / IPointerExitHandler  (Magnetic Hover)
    // -----------------------------------------------------------------------

    public void OnPointerEnter(PointerEventData eventData)
    {
        _isHovered = true;

        // Kill any squash tween — the pointer can't hover while dragging in
        // practice, but this guards against edge cases.
        _squashTween?.Kill();
        _squashTween = null;

        _hoverTween?.Kill();
        _hoverTween = transform
            .DOScale(hoverScale, hoverDuration)
            .SetEase(Ease.OutBack);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        _isHovered = false;

        _hoverTween?.Kill();
        _hoverTween = transform
            .DOScale(1f, hoverDuration)
            .SetEase(Ease.OutQuad);
    }

    // -----------------------------------------------------------------------
    // Jelly Drag helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Each frame: if moving fast enough, stretches the piece along its
    /// velocity axis and squashes the perpendicular axis.  Once velocity
    /// drops below the threshold the piece settles back to (1, 1) via a
    /// single short tween so it doesn't bounce or flicker every frame.
    /// </summary>
    private void ApplySquashStretch(Vector2 velocity)
    {
        // Don't fight the hover animation.
        if (_isHovered)
            return;

        float speed = velocity.magnitude;

        if (speed < velocityThreshold)
        {
            // Only kick off one settle tween — not every frame the piece is still.
            if (!_isSettling)
            {
                _isSettling = true;
                _squashTween?.Kill();
                _squashTween = transform
                    .DOScale(Vector3.one, settleDuration)
                    .SetEase(Ease.OutQuad)
                    .OnComplete(() => _isSettling = false);
            }
            return;
        }

        // Piece is moving fast enough — compute squash/stretch axes.
        _isSettling = false;

        Vector2 dir = velocity.normalized;

        // t: 0 at threshold, 1 at velocityMax
        float t = Mathf.Clamp01((speed - velocityThreshold) /
                                 Mathf.Max(velocityMax - velocityThreshold, 1f));

        float stretch = t * maxSquashAmount;        // amount added to dominant axis
        float squash  = t * maxSquashAmount * 0.5f; // amount removed from minor axis
                                                    // (half of stretch preserves approx. area)

        float absX = Mathf.Abs(dir.x);
        float absY = Mathf.Abs(dir.y);

        float scaleX = 1f + absX * stretch - absY * squash;
        float scaleY = 1f + absY * stretch - absX * squash;

        // Apply as a very short tween rather than instant set so rapid direction
        // changes blend smoothly instead of popping.
        _squashTween?.Kill();
        _squashTween = transform
            .DOScale(new Vector3(scaleX, scaleY, 1f), 0.04f)
            .SetEase(Ease.OutQuad);
    }
}
