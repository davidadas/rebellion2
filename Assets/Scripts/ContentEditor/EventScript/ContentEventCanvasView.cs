using System;
using System.Collections.Generic;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Positions draggable event cards and draws their links in canvas space.
/// </summary>
public sealed class ContentEventCanvasView
    : MonoBehaviour,
        IPointerMoveHandler,
        IPointerExitHandler,
        IPointerClickHandler,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler
{
    private const float _cardWidth = 280f;
    private const float _cardHeight = 88f;
    private const float _mediaHeight = 190f;
    private const float _levelOffset = _cardWidth + 40f;
    private const float _margin = 30f;
    private const float _cardGap = 26f;

    [SerializeField]
    private RectTransform content;

    [SerializeField]
    private ContentEventCanvasViewport viewport;

    [SerializeField]
    private ContentEventConnector connector;

    [SerializeField]
    private RectTransform marquee;

    [SerializeField]
    private Image wireSurface;

    [SerializeField]
    private ContentEventConnector wirePreview;

    [SerializeField]
    private ContentEventCard cardTemplate;

    [SerializeField]
    private TextMeshProUGUI notice;

    private readonly Dictionary<XElement, ContentEventCard> _cards = new();
    private readonly Dictionary<XElement, Vector2> _defaultPositions = new();
    private readonly List<XElement> _selected = new();
    private readonly HashSet<XElement> _marqueeBase = new();
    private Dictionary<XElement, Vector2> _positions;
    private Action _saveLayout;
    private Action<XElement, bool> _inspect;
    private Vector2? _marqueeStart;
    private readonly List<(XElement From, XElement To, ContentEventConnector.Kind Kind)> _edges =
        new();
    private readonly List<ContentEventConnector.Link> _links = new();
    private XElement _activation;
    private ContentEventCard _wireSource;
    private ContentEventCard _inspectorHover;
    private ContentEventCard.OutputSides _wireOutputSide;
    private ContentEventCard _wireTarget;
    private Func<XElement, bool> _acceptsConnection;
    private Action<XElement> _pickTarget;
    private (Vector2 Screen, Camera Camera, bool OverWireSurface)? _wirePointer;
    private (Vector2 Screen, Camera Camera) _palettePointer;
    private ContentEventCard _palettePreview;
    private Matrix4x4 _graphToWorld;
    private Color _wireColor;
    private float _nextTop;
    private float _lastTop;
    private int _lastDepth;

    internal bool IsConnecting => _wireSource != null;

    internal bool IsWiringFromOutput => _wireOutputSide != ContentEventCard.OutputSides.None;

    internal IReadOnlyList<XElement> SelectedNodes => _selected;

    internal static bool ExtendSelection =>
        Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    /// <summary>
    /// Clears the cards before laying out the current event.
    /// </summary>
    /// <param name="activation">The authored event represented by the activation card.</param>
    /// <param name="positions">The absolute positions of manually placed cards.</param>
    /// <param name="saveLayout">Persists geometry after a move finishes.</param>
    /// <param name="inspect">Opens the current card's inspector when selection changes.</param>
    /// <param name="message">The message for an unavailable draft.</param>
    internal void Begin(
        XElement activation,
        Dictionary<XElement, Vector2> positions,
        Action saveLayout,
        Action<XElement, bool> inspect,
        string message
    )
    {
        CancelConnection();
        ClearPalettePreview();
        HideMarquee();
        HighlightInspectorCard(null);
        foreach (ContentEventCard card in _cards.Values)
        {
            card.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(card.gameObject);
            else
                DestroyImmediate(card.gameObject);
        }
        _cards.Clear();
        _defaultPositions.Clear();
        _edges.Clear();
        _nextTop = _margin;
        _lastTop = _margin;
        _lastDepth = 0;
        _activation = activation;
        _positions = positions;
        _saveLayout = saveLayout;
        _inspect = inspect;
        notice.text = message;
        notice.gameObject.SetActive(!string.IsNullOrEmpty(message));
    }

    /// <summary>
    /// Adds a card at its saved position or at the next automatic layout position.
    /// </summary>
    /// <param name="node">The authored block displayed on this card.</param>
    /// <param name="section">The phase or branch label.</param>
    /// <param name="title">The block caption.</param>
    /// <param name="summary">The block's current values.</param>
    /// <param name="depth">Its nesting within the flow.</param>
    /// <param name="color">The phase stripe color.</param>
    /// <param name="media">The referenced artwork, when available.</param>
    /// <param name="toggle">The optional disclosure callback and expanded state.</param>
    internal void Place(
        XElement node,
        string section,
        string title,
        string summary,
        int depth,
        Color color,
        Texture media,
        (Action Toggle, bool Expanded) toggle
    )
    {
        ContentEventCard card = Instantiate(cardTemplate, content);
        card.name =
            node == _activation ? "EventBlock-Activation" : "EventBlock-" + node.Name.LocalName;
        RectTransform rect = (RectTransform)card.transform;
        float height = media == null ? _cardHeight : _mediaHeight;
        float top = depth > _lastDepth ? _lastTop : _nextTop;
        Vector2 home = new(_margin + depth * _levelOffset, -top);
        _defaultPositions.Add(node, home);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.sizeDelta = new Vector2(_cardWidth, height);
        rect.anchoredPosition = _positions.GetValueOrDefault(node, home);
        _nextTop = Mathf.Max(_nextTop, top + height + _cardGap);
        _lastTop = top;
        _lastDepth = depth;
        card.gameObject.SetActive(true);
        card.Bind(
            node,
            section,
            title,
            summary,
            color,
            SelectCard,
            delta => MoveCards(card, delta),
            toggle,
            _saveLayout
        );
        card.SetMedia(media);
        _cards.Add(node, card);
    }

    /// <summary>
    /// Saves the dragged card's position and moves the rest of its selection by the same amount.
    /// </summary>
    /// <param name="card">The card under the pointer.</param>
    /// <param name="delta">Its displacement in graph coordinates.</param>
    private void MoveCards(ContentEventCard card, Vector2 delta)
    {
        _positions[card.Node] = ((RectTransform)card.transform).anchoredPosition;
        if (_selected.Contains(card.Node))
        {
            foreach (XElement node in _selected)
            {
                if (node == card.Node || !_cards.TryGetValue(node, out ContentEventCard peer))
                    continue;
                RectTransform rect = (RectTransform)peer.transform;
                rect.anchoredPosition += delta;
                _positions[node] = rect.anchoredPosition;
            }
        }
        UpdateLinks();
    }

    /// <summary>
    /// Connects an existing block to its successor or child.
    /// </summary>
    /// <param name="from">The source block.</param>
    /// <param name="to">The connected block.</param>
    /// <param name="kind">The DSL relationship between the blocks.</param>
    internal void Connect(
        XElement from,
        XElement to,
        ContentEventConnector.Kind kind = ContentEventConnector.Kind.Sequence
    )
    {
        if (from != null && to != null)
            _edges.Add((from, to, kind));
    }

    /// <summary>
    /// Updates layout bounds, connections, and selection after a structural edit.
    /// </summary>
    /// <param name="selected">The currently inspected block.</param>
    /// <param name="reset">Whether to frame the start of a new event.</param>
    internal void End(XElement selected, bool reset)
    {
        _selected.RemoveAll(node => !_cards.ContainsKey(node));
        if (selected == null || !_selected.Contains(selected))
            SetSelection(selected);
        else
            foreach (XElement node in _selected)
                _cards[node].SetSelected(true);
        UpdateLinks();
        if (reset)
            viewport.ShowStart();
    }

    /// <summary>
    /// Restores flow positions, stacks unconnected cards beside the flow, and fits the result.
    /// </summary>
    internal void Arrange()
    {
        if (_cards.Count == 0)
            return;
        _positions.Clear();
        float unconnectedTop = _margin;
        foreach (var (node, card) in _cards)
        {
            RectTransform rect = (RectTransform)card.transform;
            if (node == _activation || node.Parent != null)
            {
                rect.anchoredPosition = _defaultPositions[node];
                continue;
            }

            Vector2 position = new(_margin - _levelOffset, -unconnectedTop);
            rect.anchoredPosition = position;
            _positions.Add(node, position);
            unconnectedTop += rect.rect.height + _cardGap;
        }
        UpdateLinks();
        DrawWire();
        _saveLayout();
        viewport.Fit();
    }

    /// <summary>
    /// Identifies a block currently on the canvas.
    /// </summary>
    /// <param name="node">The authored element to locate.</param>
    /// <returns>Whether a card currently displays it.</returns>
    internal bool Contains(XElement node) => _cards.ContainsKey(node);

    /// <summary>
    /// Highlights the visible card associated with an inspector row.
    /// </summary>
    /// <param name="node">The hovered row's element, or null to clear the highlight.</param>
    internal void HighlightInspectorCard(XElement node)
    {
        ContentEventCard card = node == null ? null : _cards.GetValueOrDefault(node);
        if (card == _inspectorHover)
            return;
        _inspectorHover?.SetInspectorHighlight(null);
        _inspectorHover = card;
        card?.SetInspectorHighlight(ConnectionColor(ContentEditorColorRole.Text));
    }

    /// <summary>
    /// Reads the displayed position so a disconnected card can stay in place.
    /// </summary>
    /// <param name="block">A block currently on the canvas.</param>
    /// <returns>The card's top-left position in canvas coordinates.</returns>
    internal Vector2 PositionOf(XElement block) =>
        ((RectTransform)_cards[block].transform).anchoredPosition;

    /// <summary>
    /// Keeps the displayed cards in place when detaching a block changes the default flow layout.
    /// </summary>
    internal void RememberCardPositions()
    {
        foreach (var (node, card) in _cards)
            _positions[node] = ((RectTransform)card.transform).anchoredPosition;
    }

    /// <summary>
    /// Replaces the canvas selection with the requested cards.
    /// </summary>
    /// <param name="nodes">The blocks to highlight.</param>
    internal void SetSelection(params XElement[] nodes)
    {
        foreach (XElement node in _selected)
            if (_cards.TryGetValue(node, out ContentEventCard previous))
                previous.SetSelected(false);
        _selected.Clear();
        foreach (XElement node in nodes)
        {
            if (
                node == null
                || !_cards.TryGetValue(node, out ContentEventCard card)
                || _selected.Contains(node)
            )
                continue;
            _selected.Add(node);
            card.SetSelected(true);
        }
    }

    /// <summary>
    /// Toggles cards on Shift-click and preserves a group on press so it can be dragged.
    /// </summary>
    /// <param name="card">The card under the pointer.</param>
    /// <param name="extend">Whether Shift was held at the press.</param>
    /// <param name="clicked">Whether the press finished as a click.</param>
    private void SelectCard(ContentEventCard card, bool extend, bool clicked)
    {
        XElement node = card.Node;
        if (extend)
        {
            if (!clicked)
                return;
            bool added = !_selected.Remove(node);
            if (added)
                _selected.Add(node);
            card.SetSelected(added);
            InspectSelection(false);
            return;
        }

        bool defer = _selected.Count > 1 && _selected.Contains(node);
        if (defer != clicked)
            return;
        SetSelection(node);
        InspectSelection(true);
    }

    /// <summary>
    /// Inspects the latest selected card and retains the group if committing a field redraws it.
    /// </summary>
    /// <param name="openInspector">Whether to open details in the compact layout.</param>
    private void InspectSelection(bool openInspector)
    {
        XElement[] group = _selected.ToArray();
        _inspect(group.Length == 0 ? null : group[^1], openInspector);
        SetSelection(group);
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
    /// Positions a newly placed card under the drop point.
    /// </summary>
    /// <param name="node">The block just placed on the canvas.</param>
    /// <param name="point">The drop location in graph space.</param>
    internal void MoveToDrop(XElement node, Vector2 point)
    {
        if (!_cards.TryGetValue(node, out ContentEventCard card))
            return;
        RectTransform rect = (RectTransform)card.transform;
        Vector2 position = DropPosition(point);
        _positions[node] = position;
        rect.anchoredPosition = position;
        UpdateLinks();
        _saveLayout();
    }

    /// <summary>
    /// Shows the card being carried from the palette, including outside the clipped graph.
    /// </summary>
    /// <param name="title">The block's card caption.</param>
    /// <param name="color">The card's role color.</param>
    /// <param name="pointer">The palette drag's current position.</param>
    internal void PreviewPaletteCard(string title, Color color, PointerEventData pointer)
    {
        if (!isActiveAndEnabled)
            return;
        if (_palettePreview == null)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            _palettePreview = Instantiate(cardTemplate, canvas.rootCanvas.transform);
            _palettePreview.name = "PaletteCardPreview";
            _palettePreview.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            RectTransform rect = (RectTransform)_palettePreview.transform;
            rect.pivot = Vector2.up;
            rect.sizeDelta = new Vector2(_cardWidth, _cardHeight);
            _palettePreview.Bind(
                null,
                "UNCONNECTED",
                title,
                string.Empty,
                color,
                null,
                null,
                default,
                null
            );
            _palettePreview.OfferConnection(null);
            _palettePreview.SetSelected(true);
            _palettePreview.gameObject.SetActive(true);
        }
        _palettePointer = (pointer.position, pointer.pressEventCamera);
        PositionPalettePreview();
    }

    /// <summary>
    /// Removes the transient palette card when the drag ends or the canvas closes.
    /// </summary>
    internal void ClearPalettePreview()
    {
        if (_palettePreview == null)
            return;
        _palettePreview.gameObject.SetActive(false);
        if (Application.isPlaying)
            Destroy(_palettePreview.gameObject);
        else
            DestroyImmediate(_palettePreview.gameObject);
        _palettePreview = null;
    }

    /// <summary>
    /// Positions the palette card on the overlay using the graph's current scale and drop point.
    /// </summary>
    private void PositionPalettePreview()
    {
        if (_palettePreview == null)
            return;
        _graphToWorld = content.localToWorldMatrix;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            content,
            _palettePointer.Screen,
            _palettePointer.Camera,
            out Vector2 point
        );
        Transform preview = _palettePreview.transform;
        preview.position = content.TransformPoint(DropPosition(point));
        preview.localScale = preview.parent.InverseTransformVector(
            content.TransformVector(Vector3.one)
        );
    }

    /// <summary>
    /// Computes the shared placement of a dropped card and its preview.
    /// </summary>
    /// <param name="point">The pointer in graph coordinates.</param>
    /// <returns>The top-left card position in graph coordinates.</returns>
    private static Vector2 DropPosition(Vector2 point) =>
        point - new Vector2(_cardWidth * 0.5f, -20f);

    /// <summary>
    /// Shows the socket used to pick up a card's wire.
    /// </summary>
    /// <param name="node">The card to wire.</param>
    /// <param name="pick">Starts picking a target when the socket is clicked.</param>
    internal void OfferConnection(XElement node, Action pick) => _cards[node].OfferConnection(pick);

    /// <summary>
    /// Binds the card's output sockets to the authoring connection gesture.
    /// </summary>
    /// <param name="node">The card that can start outgoing wires.</param>
    /// <param name="pick">Receives the source card and the edge holding the clicked socket.</param>
    internal void OfferOutputConnections(
        XElement node,
        Action<XElement, ContentEventCard.OutputSides> pick
    ) => _cards[node].OfferOutputConnections(pick);

    /// <summary>
    /// Starts a wire from the clicked socket and intercepts canvas clicks while it is held.
    /// </summary>
    /// <param name="node">The card to wire.</param>
    /// <param name="accepts">Checks whether a destination can receive the block.</param>
    /// <param name="pick">Receives the clicked card or null for empty canvas space.</param>
    /// <param name="outputSide">The clicked output's edge when starting from an output.</param>
    internal void StartConnection(
        XElement node,
        Func<XElement, bool> accepts,
        Action<XElement> pick,
        ContentEventCard.OutputSides outputSide = ContentEventCard.OutputSides.None
    )
    {
        _wireSource = _cards[node];
        _wireOutputSide = outputSide;
        _acceptsConnection = accepts;
        _pickTarget = pick;
        _wireColor = ConnectionColor(ContentEditorColorRole.Accent);
        wireSurface.gameObject.SetActive(true);
        UpdateLinks();
        DrawWire(showAtSocket: true);
    }

    /// <summary>
    /// Releases the current wire and restores normal interaction with the cards.
    /// </summary>
    internal void CancelConnection()
    {
        if (!IsConnecting)
            return;
        ClearWirePointer();
        wireSurface.gameObject.SetActive(false);
        _wireSource = null;
        _wireOutputSide = ContentEventCard.OutputSides.None;
        _acceptsConnection = null;
        _pickTarget = null;
        UpdateLinks();
    }

    /// <summary>
    /// Clears active previews when the canvas is closed or replaced by another pane.
    /// </summary>
    private void OnDisable()
    {
        CancelConnection();
        ClearPalettePreview();
        HideMarquee();
        HighlightInspectorCard(null);
    }

    /// <summary>
    /// Repositions the previews during zooming and panning under a stationary pointer.
    /// </summary>
    private void LateUpdate()
    {
        if (
            (_wirePointer == null && _palettePreview == null)
            || _graphToWorld == content.localToWorldMatrix
        )
            return;
        DrawWire();
        PositionPalettePreview();
    }

    /// <summary>
    /// Draws the free end of a held wire at the pointer and checks the destination below it.
    /// </summary>
    /// <param name="eventData">The updated pointer and the topmost surface beneath it.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        if (!IsConnecting)
            return;
        _wirePointer = (
            eventData.position,
            eventData.enterEventCamera,
            eventData.pointerCurrentRaycast.gameObject == wireSurface.gameObject
        );
        DrawWire();
    }

    /// <summary>
    /// Hides the wire while the pointer is outside the canvas.
    /// </summary>
    /// <param name="eventData">The pointer leaving the canvas.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        if (IsConnecting)
            ClearWirePointer();
    }

    /// <summary>
    /// Connects a held wire or clears selection when the author clicks empty space.
    /// </summary>
    /// <param name="eventData">The pointer click on the canvas.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || eventData.dragging)
            return;
        if (IsConnecting)
        {
            OnPointerMove(eventData);
            if (eventData.pointerCurrentRaycast.gameObject == wireSurface.gameObject)
                _pickTarget(_wireTarget?.Node);
        }
        else if (_selected.Count > 0 && eventData.pointerCurrentRaycast.gameObject == gameObject)
        {
            SetSelection();
            InspectSelection(false);
        }
    }

    /// <summary>
    /// Starts a selection box when the author Shift-drags from the canvas background.
    /// </summary>
    /// <param name="eventData">The pointer starting the drag.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (
            IsConnecting
            || eventData.button != PointerEventData.InputButton.Left
            || !ExtendSelection
            || eventData.pointerPressRaycast.gameObject != gameObject
            || !TryMarqueePoint(
                eventData.pressPosition,
                eventData.pressEventCamera,
                out Vector2 point
            )
        )
            return;
        _marqueeStart = point;
        _marqueeBase.UnionWith(_selected);
        marquee.SetAsLastSibling();
        marquee.gameObject.SetActive(true);
        UpdateMarquee(eventData);
    }

    /// <summary>
    /// Drags the selection box or pans the canvas during an ordinary background drag.
    /// </summary>
    /// <param name="eventData">The moving pointer.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (_marqueeStart != null)
            UpdateMarquee(eventData);
        else
            viewport.Pan(eventData);
    }

    /// <summary>
    /// Completes a selection box and inspects the last selected card.
    /// </summary>
    /// <param name="eventData">The released pointer.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (_marqueeStart == null || eventData.button != PointerEventData.InputButton.Left)
            return;
        UpdateMarquee(eventData);
        HideMarquee();
        InspectSelection(false);
    }

    /// <summary>
    /// Resizes the selection box and highlights the movable cards that overlap it.
    /// </summary>
    /// <param name="eventData">The drag pointer.</param>
    private void UpdateMarquee(PointerEventData eventData)
    {
        if (
            _marqueeStart is not { } start
            || !TryMarqueePoint(eventData.position, eventData.pressEventCamera, out Vector2 end)
        )
            return;
        Vector2 lower = Vector2.Min(start, end);
        Vector2 upper = Vector2.Max(start, end);
        Rect bounds = new(lower, upper - lower);
        marquee.anchoredPosition = new Vector2(lower.x, upper.y);
        marquee.sizeDelta = bounds.size;
        _selected.Clear();
        foreach (var (node, card) in _cards)
        {
            RectTransform rect = (RectTransform)card.transform;
            Rect area = new(rect.anchoredPosition + rect.rect.min, rect.rect.size);
            bool selected = _marqueeBase.Contains(node) || bounds.Overlaps(area);
            card.SetSelected(selected);
            if (selected)
                _selected.Add(node);
        }
    }

    /// <summary>
    /// Converts the selection pointer to graph space at the visible canvas boundary.
    /// </summary>
    /// <param name="screen">The screen position to project.</param>
    /// <param name="camera">The pointer event camera.</param>
    /// <param name="point">Receives the clamped graph position.</param>
    /// <returns>Whether projection succeeded.</returns>
    private bool TryMarqueePoint(Vector2 screen, Camera camera, out Vector2 point)
    {
        RectTransform window = (RectTransform)transform;
        point = default;
        if (
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                window,
                screen,
                camera,
                out Vector2 local
            )
        )
            return false;
        Rect visible = window.rect;
        local.x = Mathf.Clamp(local.x, visible.xMin, visible.xMax);
        local.y = Mathf.Clamp(local.y, visible.yMin, visible.yMax);
        point = content.InverseTransformPoint(window.TransformPoint(local));
        return true;
    }

    /// <summary>
    /// Removes the selection box at the end of the drag.
    /// </summary>
    private void HideMarquee()
    {
        if (_marqueeStart == null)
            return;
        _marqueeStart = null;
        _marqueeBase.Clear();
        marquee.gameObject.SetActive(false);
    }

    /// <summary>
    /// Draws a live wire in the direction it will connect to the next card.
    /// </summary>
    /// <param name="showAtSocket">Whether to show a short arrow as soon as the socket is picked.</param>
    private void DrawWire(bool showAtSocket = false)
    {
        if (!IsConnecting || (_wirePointer == null && !showAtSocket))
            return;
        _graphToWorld = content.localToWorldMatrix;
        RectTransform wire = wirePreview.rectTransform;
        bool fromOutput = IsWiringFromOutput;
        Vector2 socket = wire.InverseTransformPoint(
            fromOutput
                ? _wireSource.OutputConnectionPoint(_wireOutputSide)
                : _wireSource.ConnectionPoint
        );
        var card = (RectTransform)_wireSource.transform;
        Vector2 cardCenter = wire.InverseTransformPoint(card.TransformPoint(card.rect.center));
        Vector2 normal = (socket - cardCenter).normalized;
        Vector2 freeEnd = socket + normal * 28f;
        if (_wirePointer is { } pointer)
        {
            SetWireTarget(pointer.OverWireSurface ? CardAt(pointer.Screen, pointer.Camera) : null);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                wire,
                pointer.Screen,
                pointer.Camera,
                out freeEnd
            );
        }
        wirePreview.SetPreview(
            new ContentEventConnector.Link
            {
                Kind = ContentEventConnector.Kind.Branch,
                From = fromOutput ? socket : freeEnd,
                To = fromOutput ? freeEnd : socket,
                InputNormal = fromOutput ? Vector2.zero : normal,
                OutputNormal = fromOutput ? normal : Vector2.zero,
            },
            _wireColor
        );
    }

    /// <summary>
    /// Finds the topmost card under the wire's transparent input surface.
    /// </summary>
    /// <param name="screen">The pointer in screen coordinates.</param>
    /// <param name="camera">The canvas event camera.</param>
    /// <returns>The card at the pointer, if any.</returns>
    private ContentEventCard CardAt(Vector2 screen, Camera camera)
    {
        ContentEventCard target = null;
        int top = -1;
        foreach (ContentEventCard card in _cards.Values)
        {
            int sibling = card.transform.GetSiblingIndex();
            if (sibling > top && card.ContainsScreenPoint(screen, camera))
            {
                target = card;
                top = sibling;
            }
        }
        return target;
    }

    /// <summary>
    /// Updates the target border and wire tint when the pointer crosses into a different card.
    /// </summary>
    /// <param name="target">The card at the pointer, if any.</param>
    private void SetWireTarget(ContentEventCard target)
    {
        if (target == _wireTarget)
            return;
        _wireTarget?.SetConnectionHighlight(null);
        _wireTarget = target;
        ContentEditorColorRole role =
            target == null ? ContentEditorColorRole.Accent
            : _acceptsConnection(target.Node) ? ContentEditorColorRole.Success
            : ContentEditorColorRole.Error;
        _wireColor = ConnectionColor(role);
        target?.SetConnectionHighlight(_wireColor);
    }

    /// <summary>
    /// Resolves a live wire color in the current editor theme.
    /// </summary>
    /// <param name="role">The idle, compatible, or incompatible wire state.</param>
    /// <returns>The theme color for that state.</returns>
    private Color ConnectionColor(ContentEditorColorRole role) =>
        GetComponentInParent<ContentEditorAppearance>()?.ColorFor(role)
        ?? ContentEditorAppearance.ColorFor(ContentEditorColorMode.Dark, role);

    /// <summary>
    /// Clears the pointer and border feedback while keeping the source ready to wire.
    /// </summary>
    private void ClearWirePointer()
    {
        _wirePointer = null;
        SetWireTarget(null);
        wirePreview.SetPreview(null, _wireColor);
    }

    /// <summary>
    /// Updates link endpoints and the camera bounds after a drag or layout change.
    /// </summary>
    private void UpdateLinks()
    {
        _links.Clear();
        foreach ((XElement from, XElement to, ContentEventConnector.Kind kind) in _edges)
        {
            ContentEventCard source = _cards[from];
            RectTransform start = (RectTransform)source.transform;
            ContentEventCard destination = _cards[to];
            RectTransform end = (RectTransform)destination.transform;
            bool sideways = kind != ContentEventConnector.Kind.Sequence;
            float direction = Mathf.Sign(end.anchoredPosition.x - start.anchoredPosition.x);
            Vector2 endPoint = sideways
                ? new Vector2(direction > 0f ? 0f : end.rect.width, -end.rect.height * 0.5f)
                : new Vector2(end.rect.width * 0.5f, 0f);
            destination.SetConnectionPoint(endPoint);
            if (destination == _wireSource && !IsWiringFromOutput)
                continue;
            _links.Add(
                new ContentEventConnector.Link
                {
                    Kind = kind,
                    From =
                        start.anchoredPosition + source.UseOutputSocket(sideways, direction > 0f),
                    To = end.anchoredPosition + endPoint,
                }
            );
        }

        Vector2 lower = Vector2.positiveInfinity;
        Vector2 upper = Vector2.negativeInfinity;
        foreach (ContentEventCard card in _cards.Values)
        {
            card.RefreshOutputSockets();
            RectTransform rect = (RectTransform)card.transform;
            lower = Vector2.Min(lower, rect.anchoredPosition + Vector2.down * rect.rect.height);
            upper = Vector2.Max(upper, rect.anchoredPosition + Vector2.right * rect.rect.width);
        }
        if (_cards.Count == 0)
            lower = upper = Vector2.zero;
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
