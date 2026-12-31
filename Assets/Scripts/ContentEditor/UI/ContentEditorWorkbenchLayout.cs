using System;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Owns the editor's pane widths and content zoom independently of its application menu.
/// </summary>
[ExecuteAlways]
public sealed class ContentEditorWorkbenchLayout : UIBehaviour
{
    private const float _readableScale = 0.9f;
    private const float _maximumZoom = 1.75f;

    [SerializeField]
    private RectTransform explorer;

    [SerializeField]
    private RectTransform inspector;

    [SerializeField]
    private RectTransform divider;

    [SerializeField]
    private RectTransform navigationBackground;

    [SerializeField]
    private SplitterView splitter;
    private float split = 0.205f;
    private bool readableComponentScale;
    public float Zoom { get; private set; } = 1;
    public float Split => split;
    public event Action Changed;

    /// <summary>
    /// Routes general divider gestures to the workspace's pane sizing policy.
    /// </summary>
    protected override void OnEnable()
    {
        base.OnEnable();
        if (splitter == null)
            return;
        splitter.PositionChanged += SetSplit;
        splitter.DragCompleted += CommitSplit;
    }

    /// <summary>
    /// Releases divider subscriptions while this workspace is hidden.
    /// </summary>
    protected override void OnDisable()
    {
        if (splitter != null)
        {
            splitter.PositionChanged -= SetSplit;
            splitter.DragCompleted -= CommitSplit;
        }
        base.OnDisable();
    }

    /// <summary>
    /// Changes the content scale while preserving the fixed application menu.
    /// </summary>
    /// <param name="scale">The requested content scale.</param>
    public void SetZoom(float scale)
    {
        float previous = Zoom;
        Zoom = Mathf.Clamp(scale, 0.65f, _maximumZoom);
        ApplyLayout();
        if (!Mathf.Approximately(previous, Zoom))
            Changed?.Invoke();
    }

    /// <summary>
    /// Sizes the centered Projects, Library and Browse pages. Each side leaves room for the
    /// eight-unit scrollbar and its eight-unit gap even at maximum zoom.
    /// </summary>
    /// <param name="available">The canvas area below the application menu.</param>
    /// <param name="zoom">The current content scale.</param>
    /// <returns>The usable page dimensions before scaling.</returns>
    internal static Vector2 PageSize(Rect available, float zoom) =>
        new(
            Mathf.Min(1120, Mathf.Max(1, available.width - 2 * 16 * _maximumZoom) / zoom),
            Mathf.Max(1, available.height - 64) / zoom
        );

    /// <summary>
    /// Keeps the Components workspace readable when the window shrinks.
    /// </summary>
    /// <param name="enabled">Whether the Components workspace is active.</param>
    internal void SetReadableComponentScale(bool enabled)
    {
        if (readableComponentScale == enabled)
            return;
        readableComponentScale = enabled;
        ApplyLayout();
    }

    /// <summary>
    /// Moves the divider while keeping both panes usable.
    /// </summary>
    /// <param name="fraction">The desired horizontal fraction of the workbench.</param>
    public void SetSplit(float fraction)
    {
        split = Mathf.Clamp(fraction, 0.15f, 0.65f);
        ApplyLayout();
    }

    /// <summary>
    /// Publishes the final divider position after a drag has completed.
    /// </summary>
    public void CommitSplit() => Changed?.Invoke();

    /// <summary>
    /// Reflows the panes after their parent window changes size.
    /// </summary>
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        ApplyLayout();
    }

    /// <summary>
    /// Fits logical content dimensions within the unscaled workbench margins.
    /// </summary>
    private void ApplyLayout()
    {
        if (explorer == null || inspector == null || divider == null)
            return;
        Rect bounds = ((RectTransform)transform).rect;
        float zoom = Zoom;
        if (readableComponentScale)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            float screenScale =
                canvas != null && canvas.renderMode != RenderMode.WorldSpace
                    ? canvas.scaleFactor
                    : 1f;
            zoom *= Mathf.Max(1f, _readableScale / Mathf.Max(0.01f, screenScale));
        }
        float minimum = Mathf.Min(bounds.width * 0.4f, 20 + 240 * zoom);
        float maximum = Mathf.Max(minimum, bounds.width - 28 - 400 * zoom);
        float x = Mathf.Clamp(bounds.width * split, minimum, maximum);
        if (navigationBackground != null)
            Place(navigationBackground, 0, 36, x + 8, bounds.height - 64, 1);
        Place(explorer, 20, 54, (x - 32) / zoom, (bounds.height - 98) / zoom, zoom);
        Place(
            inspector,
            x + 28,
            56,
            (bounds.width - x - 56) / zoom,
            (bounds.height - 100) / zoom,
            zoom
        );
        Place(divider, x - 4, 45, 9, bounds.height - 89, 1);
    }

    /// <summary>
    /// Places a pane in parent coordinates with independently scaled contents.
    /// </summary>
    /// <param name="rect">The pane.</param>
    /// <param name="x">The left margin.</param>
    /// <param name="y">The top margin.</param>
    /// <param name="width">The logical content width.</param>
    /// <param name="height">The logical content height.</param>
    /// <param name="scale">The content scale.</param>
    private static void Place(
        RectTransform rect,
        float x,
        float y,
        float width,
        float height,
        float scale
    )
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(Mathf.Max(1, width), Mathf.Max(1, height));
        rect.localScale = Vector3.one * scale;
    }
}
