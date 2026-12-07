using System;
using System.Collections.Generic;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Positions draggable event cards and draws their links in canvas space.
/// </summary>
public sealed class ContentEventCanvasView : MonoBehaviour
{
    private const float _cardWidth = 280f;
    private const float _cardHeight = 88f;
    private const float _mediaHeight = 190f;
    private const float _levelOffset = 88f;
    private const float _margin = 30f;
    private const float _cardGap = 35f;

    [SerializeField]
    private RectTransform content;

    [SerializeField]
    private ContentEventCanvasViewport viewport;

    [SerializeField]
    private ContentEventConnector connector;

    [SerializeField]
    private ContentEventCard cardTemplate;

    [SerializeField]
    private TextMeshProUGUI notice;

    private readonly Dictionary<XElement, ContentEventCard> _cards = new();
    private readonly Dictionary<XElement, Vector2> _offsets = new();
    private readonly List<(XElement From, XElement To)> _edges = new();
    private readonly List<ContentEventConnector.Link> _links = new();
    private XElement _document;
    private float _nextTop;

    /// <summary>
    /// Clears the cards before laying out the current event.
    /// </summary>
    /// <param name="document">The authored draft being drawn.</param>
    /// <param name="reset">Whether the canvas is opening a new document.</param>
    /// <param name="message">The message for an unavailable draft.</param>
    internal void Begin(XElement document, bool reset, string message)
    {
        foreach (ContentEventCard card in _cards.Values)
        {
            card.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(card.gameObject);
            else
                DestroyImmediate(card.gameObject);
        }
        _cards.Clear();
        _edges.Clear();
        _nextTop = _margin;
        if (reset || document != _document)
            _offsets.Clear();
        _document = document;
        notice.text = message;
        notice.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    /// <summary>
    /// Adds a card at its authored position in the flow and restores any local drag offset.
    /// </summary>
    /// <param name="node">The authored block displayed on this card.</param>
    /// <param name="section">The phase or branch label.</param>
    /// <param name="title">The block caption.</param>
    /// <param name="summary">The block's current values.</param>
    /// <param name="depth">Its nesting within the flow.</param>
    /// <param name="color">The phase stripe color.</param>
    /// <param name="media">The referenced artwork, when available.</param>
    /// <param name="selected">The block selection callback.</param>
    /// <param name="toggle">The optional disclosure callback and expanded state.</param>
    internal void Place(
        XElement node,
        string section,
        string title,
        string summary,
        int depth,
        Color color,
        Texture media,
        Action<XElement> selected,
        (Action Toggle, bool Expanded) toggle
    )
    {
        ContentEventCard card = Instantiate(cardTemplate, content);
        card.name = "EventBlock-" + node.Name.LocalName;
        RectTransform rect = (RectTransform)card.transform;
        float height = media == null ? _cardHeight : _mediaHeight;
        Vector2 home = new(_margin + depth * _levelOffset, -_nextTop);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.sizeDelta = new Vector2(_cardWidth, height);
        rect.anchoredPosition = home + _offsets.GetValueOrDefault(node);
        _nextTop += height + _cardGap;
        card.gameObject.SetActive(true);
        card.Bind(
            node,
            section,
            title,
            summary,
            color,
            clicked => selected(clicked.Node),
            () =>
            {
                _offsets[node] = rect.anchoredPosition - home;
                UpdateLinks();
            },
            toggle
        );
        card.SetMedia(media);
        _cards.Add(node, card);
    }

    /// <summary>
    /// Connects an existing block to its successor or child.
    /// </summary>
    /// <param name="from">The source block.</param>
    /// <param name="to">The connected block.</param>
    internal void Connect(XElement from, XElement to)
    {
        if (from != null && to != null)
            _edges.Add((from, to));
    }

    /// <summary>
    /// Updates layout bounds, connections, and selection after a structural edit.
    /// </summary>
    /// <param name="selected">The currently inspected block.</param>
    /// <param name="reset">Whether to frame the start of a new event.</param>
    internal void End(XElement selected, bool reset)
    {
        if (selected != null && _cards.TryGetValue(selected, out ContentEventCard card))
            card.SetSelected(true);
        UpdateLinks();
        if (reset)
            viewport.ShowStart();
    }

    /// <summary>
    /// Identifies a block currently on the canvas.
    /// </summary>
    /// <param name="node">The authored element to locate.</param>
    /// <returns>Whether a card currently displays it.</returns>
    internal bool Contains(XElement node) => _cards.ContainsKey(node);

    /// <summary>
    /// Highlights the selected card.
    /// </summary>
    /// <param name="node">The block being highlighted.</param>
    /// <param name="selected">Whether to highlight the block.</param>
    internal void SetSelected(XElement node, bool selected)
    {
        if (node != null && _cards.TryGetValue(node, out ContentEventCard card))
            card.SetSelected(selected);
    }

    /// <summary>
    /// Refreshes a card summary after a field edit.
    /// </summary>
    /// <param name="node">The edited block.</param>
    /// <param name="summary">The updated summary.</param>
    internal void SetSummary(XElement node, string summary)
    {
        if (_cards.TryGetValue(node, out ContentEventCard card))
            card.SetDetail(summary);
    }

    /// <summary>
    /// Brings an offscreen card into view without resetting the zoom.
    /// </summary>
    /// <param name="node">The block to reveal.</param>
    internal void Reveal(XElement node)
    {
        if (_cards.TryGetValue(node, out ContentEventCard card))
        {
            RectTransform rect = (RectTransform)card.transform;
            viewport.Reveal(
                rect.anchoredPosition + new Vector2(rect.rect.width, -rect.rect.height) * 0.5f
            );
        }
    }

    /// <summary>
    /// Converts a palette drop into canvas coordinates.
    /// </summary>
    /// <param name="pointer">The drop event.</param>
    /// <param name="point">The location within the graph.</param>
    /// <returns>Whether the pointer was released inside the canvas.</returns>
    internal bool TryDrop(PointerEventData pointer, out Vector2 point)
    {
        point = default;
        return isActiveAndEnabled
            && RectTransformUtility.RectangleContainsScreenPoint(
                (RectTransform)viewport.transform,
                pointer.position,
                pointer.pressEventCamera
            )
            && RectTransformUtility.ScreenPointToLocalPointInRectangle(
                content,
                pointer.position,
                pointer.pressEventCamera,
                out point
            );
    }

    /// <summary>
    /// Positions a newly inserted card under the drop point.
    /// </summary>
    /// <param name="node">The block just added to the event.</param>
    /// <param name="point">The drop location in graph space.</param>
    internal void MoveToDrop(XElement node, Vector2 point)
    {
        if (!_cards.TryGetValue(node, out ContentEventCard card))
            return;
        RectTransform rect = (RectTransform)card.transform;
        Vector2 position = point - new Vector2(rect.rect.width * 0.5f, -20f);
        _offsets[node] = _offsets.GetValueOrDefault(node) + position - rect.anchoredPosition;
        rect.anchoredPosition = position;
        UpdateLinks();
    }

    /// <summary>
    /// Updates link endpoints and the camera bounds after a drag or layout change.
    /// </summary>
    private void UpdateLinks()
    {
        _links.Clear();
        foreach ((XElement from, XElement to) in _edges)
        {
            RectTransform start = (RectTransform)_cards[from].transform;
            RectTransform end = (RectTransform)_cards[to].transform;
            _links.Add(
                new ContentEventConnector.Link
                {
                    From =
                        start.anchoredPosition
                        + new Vector2(start.rect.width * 0.5f, -start.rect.height),
                    To = end.anchoredPosition + new Vector2(end.rect.width * 0.5f, 0f),
                }
            );
        }

        Vector2 lower = Vector2.zero;
        Vector2 upper = Vector2.zero;
        foreach (ContentEventCard card in _cards.Values)
        {
            RectTransform rect = (RectTransform)card.transform;
            lower = Vector2.Min(lower, rect.anchoredPosition + Vector2.down * rect.rect.height);
            upper = Vector2.Max(upper, rect.anchoredPosition + Vector2.right * rect.rect.width);
        }
        Rect bounds = Rect.MinMaxRect(
            lower.x - _margin,
            lower.y - _margin,
            upper.x + _margin,
            upper.y + _margin
        );
        RectTransform connectorRect = connector.rectTransform;
        connectorRect.anchoredPosition = new Vector2(bounds.xMin, bounds.yMax);
        connectorRect.sizeDelta = bounds.size;

        // The link coordinates are relative to the bounds so dragged cards can move left or above the layout.
        for (int index = 0; index < _links.Count; index++)
        {
            ContentEventConnector.Link link = _links[index];
            link.From -= connectorRect.anchoredPosition;
            link.To -= connectorRect.anchoredPosition;
            _links[index] = link;
        }
        connector.SetLinks(_links);
        viewport.SetBounds(bounds);
    }
}
