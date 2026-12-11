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

    [SerializeField]
    private Image openSocketCenter;

    [SerializeField]
    private Button bottomOutputSocket;

    [SerializeField]
    private Button leftOutputSocket;

    [SerializeField]
    private Button rightOutputSocket;

    [Flags]
    internal enum OutputSides
    {
        None = 0,
        Bottom = 1,
        Left = 2,
        Right = 4,
    }

    private XElement _node;
    private Action<ContentEventCard, bool, bool> _selected;
    private Action<Vector2> _moved;
    private Action _moveFinished;
    private bool _dragMoved;
    private bool _dragging;
    private bool _isSelected;
    private bool _extendSelection;
    private Color? _connectionHighlight;
    private Color? _inspectorHighlight;
    private Vector2 _grab;
    private OutputSides _usedOutputSides;

    /// <summary>
    /// Gets the serialized block this card represents.
    /// </summary>
    internal XElement Node => _node;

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
    /// Shows the wiring socket on a card that can be connected or moved.
    /// </summary>
    /// <param name="pick">Starts picking a target, or null for a preview socket.</param>
    internal void OfferConnection(Action pick)
    {
        bool connected = _node?.Parent != null;
        connectionSocket.enabled = pick != null;
        connectionSocket.GetComponent<Image>().raycastTarget = pick != null;
        openSocketCenter.gameObject.SetActive(!connected);
        connectionSocket
            .targetGraphic.GetComponent<ContentEditorColorBinding>()
            .SetRole(connected ? ContentEditorColorRole.Muted : ContentEditorColorRole.Accent);
        connectionSocket.gameObject.SetActive(true);
        if (pick != null)
        {
            connectionSocket
                .GetComponent<HelpTooltipView>()
                .Configure(connected ? "Pick up the incoming wire." : "Connect this block.");
            connectionSocket.onClick.AddListener(() => pick());
        }
    }

    /// <summary>
    /// Aligns the socket with the incoming link's endpoint on the card.
    /// </summary>
    /// <param name="point">The endpoint measured from the card's top-left corner.</param>
    internal void SetConnectionPoint(Vector2 point)
    {
        var socket = (RectTransform)connectionSocket.transform;
        socket.anchorMin = socket.anchorMax = Vector2.up;
        socket.anchoredPosition = point;
        socket.gameObject.SetActive(true);
    }

    /// <summary>
    /// Binds the visible output sockets to the canvas wiring gesture.
    /// </summary>
    /// <param name="pick">Receives the card and the edge holding the clicked socket.</param>
    internal void OfferOutputConnections(Action<XElement, OutputSides> pick)
    {
        bottomOutputSocket.onClick.AddListener(() => pick(_node, OutputSides.Bottom));
        leftOutputSocket.onClick.AddListener(() => pick(_node, OutputSides.Left));
        rightOutputSocket.onClick.AddListener(() => pick(_node, OutputSides.Right));
    }

    /// <summary>
    /// Marks the socket a link leaves and returns the corresponding point on the card.
    /// </summary>
    /// <param name="sideways">Whether the link leaves from the left or right edge.</param>
    /// <param name="toRight">Whether a sideways link heads to the right.</param>
    /// <returns>The socket's position relative to the card's pivot.</returns>
    internal Vector2 UseOutputSocket(bool sideways, bool toRight)
    {
        OutputSides side =
            !sideways ? OutputSides.Bottom
            : toRight ? OutputSides.Right
            : OutputSides.Left;
        _usedOutputSides |= side;
        Rect rect = ((RectTransform)transform).rect;
        return rect.min
            + Vector2.Scale(((RectTransform)OutputSocket(side).transform).anchorMin, rect.size);
    }

    /// <summary>
    /// Finds the output's location on the current card after any layout refresh.
    /// </summary>
    /// <param name="side">The edge holding the output socket.</param>
    /// <returns>The socket's center in world coordinates.</returns>
    internal Vector3 OutputConnectionPoint(OutputSides side) =>
        OutputSocket(side).transform.position;

    /// <summary>
    /// Resolves the button for one output edge.
    /// </summary>
    /// <param name="side">The edge whose socket is requested.</param>
    /// <returns>The corresponding socket control.</returns>
    private Button OutputSocket(OutputSides side) =>
        side switch
        {
            OutputSides.Bottom => bottomOutputSocket,
            OutputSides.Left => leftOutputSocket,
            OutputSides.Right => rightOutputSocket,
            _ => throw new ArgumentOutOfRangeException(nameof(side)),
        };

    /// <summary>
    /// Applies the output markers used by the current set of links.
    /// </summary>
    internal void RefreshOutputSockets()
    {
        bottomOutputSocket.gameObject.SetActive((_usedOutputSides & OutputSides.Bottom) != 0);
        leftOutputSocket.gameObject.SetActive((_usedOutputSides & OutputSides.Left) != 0);
        rightOutputSocket.gameObject.SetActive((_usedOutputSides & OutputSides.Right) != 0);
        _usedOutputSides = OutputSides.None;
    }

    /// <summary>
    /// Hit-tests the card and the portion of its connection socket outside the card.
    /// </summary>
    /// <param name="screen">The pointer in screen coordinates.</param>
    /// <param name="camera">The canvas event camera.</param>
    /// <returns>Whether the pointer is over the card or its socket.</returns>
    internal bool ContainsScreenPoint(Vector2 screen, Camera camera) =>
        RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, screen, camera)
        || ContainsSocket(connectionSocket, screen, camera)
        || ContainsSocket(bottomOutputSocket, screen, camera)
        || ContainsSocket(leftOutputSocket, screen, camera)
        || ContainsSocket(rightOutputSocket, screen, camera);

    /// <summary>
    /// Includes the visible socket's hit area when picking a card through the wiring overlay.
    /// </summary>
    /// <param name="socket">The socket to test.</param>
    /// <param name="screen">The pointer in screen coordinates.</param>
    /// <param name="camera">The canvas event camera.</param>
    /// <returns>Whether the pointer is over a visible, interactive socket.</returns>
    private static bool ContainsSocket(Button socket, Vector2 screen, Camera camera) =>
        socket.isActiveAndEnabled
        && RectTransformUtility.RectangleContainsScreenPoint(
            (RectTransform)socket.transform,
            screen,
            camera
        );

    /// <summary>
    /// Switches the card border between its resting edge and a bright accent frame when selected.
    /// </summary>
    /// <param name="selected">Whether this card is selected.</param>
    internal void SetSelected(bool selected)
    {
        _isSelected = selected;
        UpdateOutline();
    }

    /// <summary>
    /// Shows whether the hovered card can receive the wire and restores its ordinary border on exit.
    /// </summary>
    /// <param name="tint">The compatibility color, or null to restore the ordinary border.</param>
    internal void SetConnectionHighlight(Color? tint)
    {
        _connectionHighlight = tint;
        UpdateOutline();
    }

    /// <summary>
    /// Marks the card that corresponds to a hovered inspector row.
    /// </summary>
    /// <param name="tint">The hover color, or null when the row is no longer hovered.</param>
    internal void SetInspectorHighlight(Color? tint)
    {
        _inspectorHighlight = tint;
        UpdateOutline();
    }

    /// <summary>
    /// Draws feedback in connection, inspector hover, and selection priority.
    /// </summary>
    private void UpdateOutline()
    {
        if (frameOutline == null)
            return;
        Color? tint = _connectionHighlight ?? _inspectorHighlight;
        frameOutline.effectColor =
            tint ?? (_isSelected ? new Color32(218, 178, 111, 255) : new Color32(68, 68, 70, 255));
        frameOutline.effectDistance =
            _isSelected || tint != null ? new Vector2(2, -2) : new Vector2(1, -1);
    }
}
