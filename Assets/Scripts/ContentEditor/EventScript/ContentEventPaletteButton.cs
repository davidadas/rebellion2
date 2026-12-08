using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One add-block entry in the canvas palette: a labelled button with a role stripe. Clicking it adds
/// its block to the event. Dragging it places an unconnected card on the canvas.
/// </summary>
public sealed class ContentEventPaletteButton
    : MonoBehaviour,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
{
    [SerializeField]
    private TextMeshProUGUI label;

    [SerializeField]
    private Image stripe;

    [SerializeField]
    private Button button;

    private Action<PointerEventData> _preview;
    private Action<PointerEventData> _dropped;
    private Action _clearPreview;
    private bool _dragging;

    /// <summary>
    /// Configures the entry with its block, display name, role color, and handlers.
    /// </summary>
    /// <param name="display">The block's human-readable name.</param>
    /// <param name="stripeColor">The role color shown on the left stripe.</param>
    /// <param name="clicked">Raised when the entry is clicked.</param>
    /// <param name="preview">Positions the card preview during a drag.</param>
    /// <param name="dropped">Receives the pointer at the end of a drag.</param>
    /// <param name="clearPreview">Releases the preview when the drag ends.</param>
    internal void Configure(
        string display,
        Color stripeColor,
        Action clicked,
        Action<PointerEventData> preview,
        Action<PointerEventData> dropped,
        Action clearPreview
    )
    {
        _preview = preview;
        _dropped = dropped;
        _clearPreview = clearPreview;
        if (label != null)
            label.text = display;
        if (stripe != null)
            stripe.color = stripeColor;
        if (button != null)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => clicked());
        }
    }

    /// <summary>
    /// Starts a drag and shows the event card that will be placed.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || _dropped == null)
            return;
        eventData.eligibleForClick = false;
        _dragging = true;
        _preview(eventData);
    }

    /// <summary>
    /// Moves the card preview with the pointer.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (_dragging)
            _preview(eventData);
    }

    /// <summary>
    /// Ends the drag, reporting the drop so the canvas can add the block.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (!_dragging)
            return;
        EndPreview();
        _dropped(eventData);
    }

    /// <summary>
    /// Removes the drag preview if the palette is hidden.
    /// </summary>
    private void OnDisable() => EndPreview();

    /// <summary>
    /// Ends the in-progress drag and releases its card preview.
    /// </summary>
    private void EndPreview()
    {
        if (!_dragging)
            return;
        _dragging = false;
        _clearPreview();
    }
}
