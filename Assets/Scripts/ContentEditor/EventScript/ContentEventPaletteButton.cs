using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// One add-block entry in the canvas palette: a labelled button with a role stripe. Clicking it adds
/// its block to the event; dragging it onto the canvas adds the block at the drop.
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

    private string _element;
    private Color _color;
    private Action<string> _clicked;
    private Action<string, PointerEventData> _dropped;
    private GameObject _ghost;

    /// <summary>
    /// Configures the entry with its block, display name, role color, and handlers.
    /// </summary>
    /// <param name="element">The serialized element added by this entry.</param>
    /// <param name="display">The block's human-readable name.</param>
    /// <param name="stripeColor">The role color shown on the left stripe.</param>
    /// <param name="clicked">Raised with the element when the entry is clicked.</param>
    /// <param name="dropped">Raised with the element and pointer when dragged onto the canvas.</param>
    internal void Configure(
        string element,
        string display,
        Color stripeColor,
        Action<string> clicked,
        Action<string, PointerEventData> dropped
    )
    {
        _element = element;
        _color = stripeColor;
        _clicked = clicked;
        _dropped = dropped;
        if (label != null)
            label.text = display;
        if (stripe != null)
            stripe.color = stripeColor;
        if (button != null)
        {
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => _clicked?.Invoke(_element));
        }
    }

    /// <summary>
    /// Starts a drag by spawning a floating label that follows the pointer.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas == null)
            return;
        eventData.eligibleForClick = false;
        _ghost = new GameObject("PaletteGhost", typeof(RectTransform), typeof(CanvasGroup));
        _ghost.transform.SetParent(canvas.transform, false);
        _ghost.transform.SetAsLastSibling();
        _ghost.GetComponent<CanvasGroup>().blocksRaycasts = false;
        RectTransform ghostRect = (RectTransform)_ghost.transform;
        ghostRect.sizeDelta = new Vector2(190, 34);
        Image background = _ghost.AddComponent<Image>();
        background.color = new Color(0.12f, 0.12f, 0.14f, 0.94f);
        RectTransform bar = new GameObject(
            "Stripe",
            typeof(RectTransform)
        ).GetComponent<RectTransform>();
        bar.SetParent(_ghost.transform, false);
        bar.anchorMin = new Vector2(0, 0);
        bar.anchorMax = new Vector2(0, 1);
        bar.sizeDelta = new Vector2(3, 0);
        bar.anchoredPosition = new Vector2(1.5f, 0);
        bar.gameObject.AddComponent<Image>().color = _color;
        TextMeshProUGUI ghostLabel = new GameObject(
            "Label",
            typeof(RectTransform)
        ).AddComponent<TextMeshProUGUI>();
        ghostLabel.transform.SetParent(_ghost.transform, false);
        RectTransform labelRect = ghostLabel.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(12, 0);
        labelRect.offsetMax = new Vector2(-6, 0);
        ghostLabel.text = label != null ? label.text : _element;
        if (label != null)
            ghostLabel.font = label.font;
        ghostLabel.fontSize = 12;
        ghostLabel.alignment = TextAlignmentOptions.Left;
        ghostLabel.color = new Color(0.82f, 0.77f, 0.66f, 1f);
        MoveGhost(eventData);
    }

    /// <summary>
    /// Moves the floating label with the pointer.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        MoveGhost(eventData);
    }

    /// <summary>
    /// Ends the drag, reporting the drop so the canvas can add the block.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (_ghost == null)
            return;
        ClearGhost();
        _dropped?.Invoke(_element, eventData);
    }

    /// <summary>
    /// Removes the drag preview if the palette is hidden.
    /// </summary>
    private void OnDisable() => ClearGhost();

    /// <summary>
    /// Releases the floating preview at the end of the drag.
    /// </summary>
    private void ClearGhost()
    {
        if (_ghost != null)
            Destroy(_ghost);
        _ghost = null;
    }

    /// <summary>
    /// Positions the floating label at the pointer.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    private void MoveGhost(PointerEventData eventData)
    {
        if (_ghost == null)
            return;
        Canvas canvas = GetComponentInParent<Canvas>();
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)canvas.transform,
            eventData.position,
            canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,
            out Vector2 point
        );
        ((RectTransform)_ghost.transform).anchoredPosition = point + new Vector2(14, -10);
    }
}
