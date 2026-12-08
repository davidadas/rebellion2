using System;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One event block drawn as a canvas card: its kind, name, a summary of its values, selection, and
/// free dragging. Selection happens on pointer-down and movement through the drag handlers, matching
/// how the editor's other draggable canvas elements behave.
/// </summary>
public sealed class ContentEventCard
    : MonoBehaviour,
        IPointerDownHandler,
        IPointerClickHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
{
    [SerializeField]
    private TextMeshProUGUI kindLabel;

    [SerializeField]
    private TextMeshProUGUI nameLabel;

    [SerializeField]
    private TextMeshProUGUI detailLabel;

    [SerializeField]
    private Image accent;

    [SerializeField]
    private Outline frameOutline;

    [SerializeField]
    private RawImage media;

    [SerializeField]
    private Button disclosure;

    [SerializeField]
    private Button connectionSocket;

    private XElement _node;
    private Action<ContentEventCard, bool, bool> _selected;
    private Action<Vector2> _moved;
    private Action _moveFinished;
    private bool _dragMoved;
    private bool _dragging;
    private bool _isSelected;
    private bool _extendSelection;
    private Vector2 _grab;

    /// <summary>
    /// Gets the serialized block this card represents.
    /// </summary>
    internal XElement Node => _node;

    internal bool IsMovable => _moved != null;

    /// <summary>
    /// Gets the center of the wiring socket in world space.
    /// </summary>
    internal Vector3 ConnectionPoint => connectionSocket.transform.position;

    /// <summary>
    /// Selects the card when it is pressed with the left button.
    /// </summary>
    /// <param name="eventData">The pointer press.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        _extendSelection = ContentEventCanvasView.ExtendSelection;
        _selected?.Invoke(this, _extendSelection, false);
    }

    /// <summary>
    /// Completes a card selection after a click that did not turn into a drag.
    /// </summary>
    /// <param name="eventData">The released pointer.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && !eventData.dragging)
            _selected?.Invoke(this, _extendSelection, true);
    }

    /// <summary>
    /// Records where on the card the drag grabbed so it stays under the pointer.
    /// </summary>
    /// <param name="eventData">The initial drag position.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        _dragMoved = false;
        _dragging = false;
        if (
            _moved != null
            && eventData.button == PointerEventData.InputButton.Left
            && TryLocalPoint(eventData, out Vector2 point)
        )
        {
            _grab = ((RectTransform)transform).anchoredPosition - point;
            _dragging = true;
        }
    }

    /// <summary>
    /// Moves the card with the pointer and reports the move so connections follow.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (
            !_dragging
            || eventData.button != PointerEventData.InputButton.Left
            || !TryLocalPoint(eventData, out Vector2 point)
        )
            return;
        RectTransform rect = (RectTransform)transform;
        Vector2 position = point + _grab;
        Vector2 delta = position - rect.anchoredPosition;
        if (delta == Vector2.zero)
            return;
        rect.anchoredPosition = position;
        _dragMoved = true;
        _moved.Invoke(delta);
    }

    /// <summary>
    /// Persists the moved card once its position is final.
    /// </summary>
    /// <param name="eventData">The completed drag.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        _dragging = false;
        if (_dragMoved)
            _moveFinished?.Invoke();
        _dragMoved = false;
    }

    /// <summary>
    /// Converts a pointer position into the card parent's local space, which accounts for pan and
    /// zoom.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    /// <param name="point">Receives the local position.</param>
    /// <returns>Whether the point was resolved.</returns>
    private bool TryLocalPoint(PointerEventData eventData, out Vector2 point)
    {
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)transform.parent,
            eventData.position,
            eventData.pressEventCamera,
            out point
        );
    }

    /// <summary>
    /// Updates the detail summary after the block's values change.
    /// </summary>
    /// <param name="detail">The refreshed summary.</param>
    internal void SetDetail(string detail)
    {
        if (detailLabel != null)
            detailLabel.text = detail;
    }

    /// <summary>
    /// Shows a referenced media thumbnail, or hides the slot when there is none.
    /// </summary>
    /// <param name="texture">The resolved texture, or null.</param>
    internal void SetMedia(Texture texture)
    {
        if (media == null)
            return;
        media.texture = texture;
        if (texture != null)
            media.GetComponent<AspectRatioFitter>().aspectRatio =
                (float)texture.width / texture.height;
        media.gameObject.SetActive(texture != null);
    }

    /// <summary>
    /// Binds the card to one serialized block and a selection callback.
    /// </summary>
    /// <param name="node">The block element.</param>
    /// <param name="section">The uppercase section label (WHEN / ONLY IF / THEN).</param>
    /// <param name="title">The human-readable block name.</param>
    /// <param name="detail">A short summary of the block's values.</param>
    /// <param name="accentColor">The role color for the block's kind.</param>
    /// <param name="selected">Receives a card press or completed click with its selection modifier.</param>
    /// <param name="moved">Receives the displacement when the card moves.</param>
    /// <param name="toggle">The disclosure command and current expansion state.</param>
    /// <param name="moveFinished">Raised after a card was moved and released.</param>
    internal void Bind(
        XElement node,
        string section,
        string title,
        string detail,
        Color accentColor,
        Action<ContentEventCard, bool, bool> selected,
        Action<Vector2> moved,
        (Action Toggle, bool Expanded) toggle,
        Action moveFinished
    )
    {
        _node = node;
        _selected = selected;
        _moved = moved;
        _moveFinished = moveFinished;
        if (kindLabel != null)
            kindLabel.text = section;
        if (nameLabel != null)
            nameLabel.text = title;
        if (detailLabel != null)
            detailLabel.text = detail;
        if (accent != null)
            accent.color = accentColor;
        disclosure.gameObject.SetActive(toggle.Toggle != null);
        if (toggle.Toggle != null)
        {
            disclosure.GetComponentInChildren<TMP_Text>().text = toggle.Expanded ? "-" : "+";
            disclosure.onClick.AddListener(() => toggle.Toggle());
        }
        SetSelected(false);
    }

    /// <summary>
    /// Shows the wiring socket on an unconnected card.
    /// </summary>
    /// <param name="pick">Starts picking a target, or null for a preview socket.</param>
    internal void OfferConnection(Action pick)
    {
        connectionSocket.gameObject.SetActive(true);
        if (pick != null)
            connectionSocket.onClick.AddListener(() => pick());
    }

    /// <summary>
    /// Switches the card border between its resting edge and a bright accent frame when selected.
    /// </summary>
    /// <param name="selected">Whether this card is selected.</param>
    internal void SetSelected(bool selected)
    {
        _isSelected = selected;
        SetConnectionHighlight(null);
    }

    /// <summary>
    /// Shows whether the hovered card can receive the wire and restores its ordinary border on exit.
    /// </summary>
    /// <param name="tint">The compatibility color, or null to restore the ordinary border.</param>
    internal void SetConnectionHighlight(Color? tint)
    {
        if (frameOutline == null)
            return;
        frameOutline.effectColor =
            tint ?? (_isSelected ? new Color32(218, 178, 111, 255) : new Color32(68, 68, 70, 255));
        frameOutline.effectDistance =
            _isSelected || tint != null ? new Vector2(2, -2) : new Vector2(1, -1);
    }
}
