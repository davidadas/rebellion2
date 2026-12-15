using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Forwards one pointer surface to a shared overflow-text tooltip owner.
/// </summary>
public sealed class OverflowTextTooltipTrigger
    : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerMoveHandler
{
    [SerializeField]
    private OverflowTextTooltip _owner;

    [SerializeField]
    private RectTransform _hoverBounds;

    private bool _isHovering;

    /// <summary>
    /// Assigns the tooltip owner shared by this surface and any adjacent surfaces.
    /// </summary>
    /// <param name="owner">The shared overflow-tooltip owner.</param>
    /// <param name="hoverBounds">The optional area within the hit target where the tooltip can appear.</param>
    public void Configure(OverflowTextTooltip owner, RectTransform hoverBounds = null)
    {
        if (_owner != owner || _hoverBounds != hoverBounds)
            SetHover(false);
        _owner = owner;
        _hoverBounds = hoverBounds;
    }

    /// <summary>
    /// Starts the owner's delayed reveal.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        UpdateHover(eventData);
    }

    /// <summary>
    /// Rechecks the label bounds when the pointer moves within a larger clickable surface.
    /// </summary>
    /// <param name="eventData">The moving pointer.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        if (_hoverBounds != null)
            UpdateHover(eventData);
    }

    /// <summary>
    /// Cancels the owner's reveal.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        SetHover(false);
    }

    /// <summary>
    /// Cancels any tooltip owned by a hidden or recycled surface.
    /// </summary>
    private void OnDisable() => SetHover(false);

    /// <summary>
    /// Limits overflow help to the configured bounds when the click target extends beyond them.
    /// </summary>
    /// <param name="eventData">The pointer location and raycast camera.</param>
    private void UpdateHover(PointerEventData eventData)
    {
        SetHover(
            _hoverBounds == null
                || RectTransformUtility.RectangleContainsScreenPoint(
                    _hoverBounds,
                    eventData.position,
                    eventData.enterEventCamera
                )
        );
    }

    /// <summary>
    /// Updates the shared tooltip only when the pointer enters or leaves the allowed area.
    /// </summary>
    /// <param name="hovering">Whether the pointer is within the allowed area.</param>
    private void SetHover(bool hovering)
    {
        if (_isHovering == hovering)
            return;

        _isHovering = hovering;
        if (hovering)
            _owner?.BeginHover();
        else
            _owner?.EndHover();
    }
}
