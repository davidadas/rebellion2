using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Pans and zooms the graph around the pointer and frames it with the Fit command.
/// </summary>
public sealed class ContentEventCanvasViewport : MonoBehaviour, IScrollHandler
{
    private const float _minZoom = 0.15f;
    private const float _maxZoom = 2.2f;
    private const float _wheelZoomFactor = 1.01f;
    private const float _buttonZoomFactor = 1.10f;
    private const float _panSpeed = 900f;
    private const float _defaultResponse = 16f;
    private const float _wheelResponse = 11f;

    [SerializeField]
    private RectTransform content;

    [SerializeField]
    private Button zoomInButton;

    [SerializeField]
    private Button zoomOutButton;

    [SerializeField]
    private Button fitButton;

    [SerializeField]
    private RectTransform compactPaletteButton;

    private Rect _bounds;
    private float _minimumZoom = _minZoom;
    private float _targetScale = 1f;
    private float _zoomResponse = _defaultResponse;
    private Vector2 _targetPosition;
    private Vector2 _zoomScreen;
    private bool _framing;
    private RectTransform Viewport => (RectTransform)transform;

    /// <summary>
    /// Connects the zoom and framing controls.
    /// </summary>
    private void Awake()
    {
        zoomInButton.onClick.AddListener(() => ZoomAtCenter(_buttonZoomFactor));
        zoomOutButton.onClick.AddListener(() => ZoomAtCenter(1f / _buttonZoomFactor));
        fitButton.onClick.AddListener(Fit);
    }

    /// <summary>
    /// Records the current bounds of the cards in graph coordinates.
    /// </summary>
    /// <param name="bounds">The bounds of the graph and its margins.</param>
    internal void SetBounds(Rect bounds) => _bounds = bounds;

    /// <summary>
    /// Opens the start of a graph at a readable scale.
    /// </summary>
    internal void ShowStart()
    {
        _minimumZoom = _minZoom;
        _targetScale = Mathf.Clamp(Viewport.rect.width / Mathf.Max(1f, _bounds.width), 0.75f, 1f);
        _targetPosition = new Vector2(
            Mathf.Max(0, (Viewport.rect.width - _bounds.width * _targetScale) * 0.5f)
                - _bounds.xMin * _targetScale,
            -_bounds.yMax * _targetScale
        );
        content.localScale = GraphScale(_targetScale);
        content.anchoredPosition = _targetPosition;
        _framing = false;
    }

    /// <summary>
    /// Pans to an offscreen point without changing the current zoom.
    /// </summary>
    /// <param name="point">The target in graph coordinates.</param>
    internal void Reveal(Vector2 point)
    {
        float scale = content.localScale.x;
        Vector2 location = content.anchoredPosition + point * scale;
        Vector2 size = Viewport.rect.size;
        if (new Rect(28f, -size.y + 28f, size.x - 56f, size.y - 56f).Contains(location))
            return;
        _targetScale = scale;
        _targetPosition = new Vector2(size.x * 0.5f, -size.y * 0.5f) - point * scale;
        _framing = true;
    }

    /// <summary>
    /// Applies keyboard panning and eases the canvas toward its current target.
    /// </summary>
    private void Update()
    {
        Vector2 key = KeyboardPan();
        if (key != Vector2.zero)
        {
            content.anchoredPosition += key * (_panSpeed * Time.unscaledDeltaTime);
            CancelFraming();
        }

        float response = _framing ? _defaultResponse : _zoomResponse;
        float step = 1f - Mathf.Exp(-Time.unscaledDeltaTime * response);
        float scale = content.localScale.x;
        float next =
            Mathf.Abs(scale - _targetScale) < 0.0005f
                ? _targetScale
                : scale * Mathf.Pow(_targetScale / scale, step);
        if (_framing)
        {
            content.localScale = GraphScale(next);
            content.anchoredPosition = Vector2.Lerp(
                content.anchoredPosition,
                _targetPosition,
                step
            );
            if (
                Mathf.Abs(next - _targetScale) < 0.001f
                && (content.anchoredPosition - _targetPosition).sqrMagnitude < 0.25f
            )
            {
                content.localScale = GraphScale(_targetScale);
                content.anchoredPosition = _targetPosition;
                _framing = false;
            }
        }
        else if (scale != next)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                content,
                _zoomScreen,
                CanvasCamera(),
                out Vector2 anchor
            );
            Vector3 before = content.TransformPoint(anchor);
            content.localScale = GraphScale(next);
            content.position += before - content.TransformPoint(anchor);
        }
    }

    /// <summary>
    /// Pans from an empty canvas region in the viewport's scaled coordinates.
    /// </summary>
    /// <param name="eventData">The drag pointer event.</param>
    internal void Pan(PointerEventData eventData)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            Viewport,
            eventData.position,
            eventData.pressEventCamera,
            out Vector2 now
        );
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            Viewport,
            eventData.position - eventData.delta,
            eventData.pressEventCamera,
            out Vector2 before
        );
        content.anchoredPosition += now - before;
        CancelFraming();
    }

    /// <summary>
    /// Zooms toward the pointer when the mouse wheel moves.
    /// </summary>
    /// <param name="eventData">The scroll pointer event.</param>
    public void OnScroll(PointerEventData eventData)
    {
        if (Mathf.Approximately(eventData.scrollDelta.y, 0f))
            return;
        SetZoom(
            eventData.position,
            Mathf.Pow(_wheelZoomFactor, eventData.scrollDelta.y),
            _wheelResponse
        );
    }

    /// <summary>
    /// Frames the current graph, including cards that have been moved.
    /// </summary>
    public void Fit()
    {
        Rect frame = FitFrame();
        if (_bounds.width <= 0f || _bounds.height <= 0f || frame.width <= 0f || frame.height <= 0f)
            return;
        _targetScale = Mathf.Min(
            1f,
            Mathf.Min(frame.width / _bounds.width, frame.height / _bounds.height)
        );
        _minimumZoom = Mathf.Min(_minZoom, _targetScale);
        _targetPosition = frame.center - _bounds.center * _targetScale;
        _framing = true;
    }

    /// <summary>
    /// Finds the area clear of canvas controls, measured from the graph's top-left anchor.
    /// </summary>
    /// <returns>The available area for framing cards.</returns>
    private Rect FitFrame()
    {
        Rect viewport = Viewport.rect;
        Rect frame = viewport;
        Bounds footer = RectTransformUtility.CalculateRelativeRectTransformBounds(
            Viewport,
            fitButton.transform.parent
        );
        frame.yMin = Mathf.Max(frame.yMin, footer.max.y);
        if (compactPaletteButton != null && compactPaletteButton.gameObject.activeInHierarchy)
        {
            Bounds header = RectTransformUtility.CalculateRelativeRectTransformBounds(
                Viewport,
                compactPaletteButton
            );
            frame.yMax = Mathf.Min(frame.yMax, header.min.y);
        }
        frame.position -= new Vector2(viewport.xMin, viewport.yMax);
        return frame;
    }

    /// <summary>
    /// Zooms around the viewport center for a button command.
    /// </summary>
    /// <param name="factor">The zoom multiplier.</param>
    private void ZoomAtCenter(float factor) =>
        SetZoom(
            RectTransformUtility.WorldToScreenPoint(
                CanvasCamera(),
                Viewport.TransformPoint(Viewport.rect.center)
            ),
            factor,
            _defaultResponse
        );

    /// <summary>
    /// Updates the zoom target and the screen point the zoom is centered on.
    /// </summary>
    /// <param name="screen">The anchor on screen.</param>
    /// <param name="factor">The zoom multiplier.</param>
    /// <param name="response">The rate at which the view approaches the new scale.</param>
    private void SetZoom(Vector2 screen, float factor, float response)
    {
        CancelFraming();
        _zoomScreen = screen;
        _zoomResponse = response;
        _targetScale = Mathf.Clamp(_targetScale * factor, _minimumZoom, _maxZoom);
    }

    /// <summary>
    /// Starts a manual gesture at the displayed scale when it interrupts automatic framing.
    /// </summary>
    private void CancelFraming()
    {
        if (!_framing)
            return;
        _targetScale = content.localScale.x;
        _framing = false;
    }

    /// <summary>
    /// Reads the canvas pan keys when a text control does not own them.
    /// </summary>
    /// <returns>The pan direction.</returns>
    private static Vector2 KeyboardPan()
    {
        EventSystem events = EventSystem.current;
        GameObject focused = events ? events.currentSelectedGameObject : null;
        if (focused && focused.TryGetComponent<TMP_InputField>(out _))
            return Vector2.zero;
        Vector2 move = Vector2.zero;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow))
            move.x += 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow))
            move.x -= 1f;
        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow))
            move.y -= 1f;
        if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow))
            move.y += 1f;
        return move;
    }

    /// <summary>
    /// Gets the camera used by the canvas for screen-space conversion.
    /// </summary>
    /// <returns>The camera, or null for an overlay canvas.</returns>
    private Camera CanvasCamera()
    {
        Canvas canvas = GetComponentInParent<Canvas>();
        return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;
    }

    /// <summary>
    /// Applies the same zoom along both canvas axes.
    /// </summary>
    /// <param name="scale">The magnification.</param>
    /// <returns>The scale vector.</returns>
    private static Vector3 GraphScale(float scale) => new(scale, scale, 1f);
}
