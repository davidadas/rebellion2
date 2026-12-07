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
        IBeginDragHandler,
        IDragHandler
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

    private XElement _node;
    private Action<ContentEventCard> _selected;
    private Action _moved;
    private Vector2 _grab;

    /// <summary>
    /// Gets the serialized block this card represents.
    /// </summary>
    internal XElement Node => _node;

    /// <summary>
    /// Selects the card when it is pressed with the left button.
    /// </summary>
    /// <param name="eventData">The pointer press.</param>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            _selected?.Invoke(this);
    }

    /// <summary>
    /// Records where on the card the drag grabbed so it stays under the pointer.
    /// </summary>
    /// <param name="eventData">The initial drag position.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (
            eventData.button == PointerEventData.InputButton.Left
            && TryLocalPoint(eventData, out Vector2 point)
        )
            _grab = ((RectTransform)transform).anchoredPosition - point;
    }

    /// <summary>
    /// Moves the card with the pointer and reports the move so connections follow.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (
            eventData.button != PointerEventData.InputButton.Left
            || !TryLocalPoint(eventData, out Vector2 point)
        )
            return;
        ((RectTransform)transform).anchoredPosition = point + _grab;
        _moved?.Invoke();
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
    /// <param name="selected">Raised when the card is clicked.</param>
    /// <param name="moved">Raised while the card changes position.</param>
    /// <param name="toggle">The disclosure command and current expansion state.</param>
    internal void Bind(
        XElement node,
        string section,
        string title,
        string detail,
        Color accentColor,
        Action<ContentEventCard> selected,
        Action moved,
        (Action Toggle, bool Expanded) toggle
    )
    {
        _node = node;
        _selected = selected;
        _moved = moved;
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
    /// Switches the card border between its resting edge and a bright accent frame when selected.
    /// </summary>
    /// <param name="selected">Whether this card is selected.</param>
    internal void SetSelected(bool selected)
    {
        if (frameOutline == null)
            return;
        frameOutline.effectColor = selected
            ? new Color32(218, 178, 111, 255)
            : new Color32(68, 68, 70, 255);
        frameOutline.effectDistance = selected ? new Vector2(2, -2) : new Vector2(1, -1);
    }
}
