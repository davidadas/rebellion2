using System;
using UnityEngine;

/// <summary>
/// Fits a shared scroll area to a resizable UI pane.
/// </summary>
public sealed class ScrollAreaLayout : MonoBehaviour
{
    [SerializeField]
    private ScrollAreaView scrollArea;

    [SerializeField, Min(1)]
    private float scrollbarWidth = 18;

    [SerializeField, Min(0)]
    private float scrollbarGap = 6;

    [SerializeField, Min(1)]
    private float scrollStep = 38;
    private float contentHeight;
    private float lastWidth;
    private Vector2 viewportInset;

    public event Action WidthChanged;

    public ScrollAreaView ScrollArea => scrollArea;

    /// <summary>
    /// Gets the usable width from the current pane bounds before the next scroll layout.
    /// </summary>
    public float ViewportWidth =>
        Mathf.Max(
            1,
            ((RectTransform)transform).rect.width - viewportInset.x - scrollbarWidth - scrollbarGap
        );

    /// <summary>
    /// Associates the responsive layout with an authored scroll control.
    /// </summary>
    /// <param name="view">The reusable scrolling control.</param>
    public void Configure(ScrollAreaView view)
    {
        scrollArea = view ?? throw new ArgumentNullException(nameof(view));
        OnRectTransformDimensionsChange();
    }

    /// <summary>
    /// Fits the authored control after the window changes size.
    /// </summary>
    private void OnRectTransformDimensionsChange()
    {
        if (scrollArea == null || !gameObject.activeInHierarchy)
            return;
        Rect rect = ((RectTransform)transform).rect;
        scrollArea.SetLayout(
            viewportInset,
            new Vector2(ViewportWidth, Mathf.Max(1, rect.height - viewportInset.y)),
            new Vector2(rect.width - scrollbarWidth, viewportInset.y),
            new Vector2(scrollbarWidth, Mathf.Max(24, rect.height - viewportInset.y))
        );
        scrollArea.SetContentHeight(contentHeight, scrollStep, false);
        if (!Mathf.Approximately(lastWidth, rect.width))
        {
            lastWidth = rect.width;
            WidthChanged?.Invoke();
        }
    }

    /// <summary>
    /// Reserves space for fixed controls beside or above the scrolling viewport.
    /// </summary>
    /// <param name="inset">The nonnegative left and top offsets in layout coordinates.</param>
    public void SetViewportInset(Vector2 inset)
    {
        inset = Vector2.Max(Vector2.zero, inset);
        if (viewportInset == inset)
            return;
        viewportInset = inset;
        OnRectTransformDimensionsChange();
    }

    /// <summary>
    /// Sizes the scroll content after records or form fields change.
    /// </summary>
    /// <param name="height">The complete content height.</param>
    /// <param name="reset">Whether to return to the top.</param>
    public void SetContentHeight(float height, bool reset = false)
    {
        contentHeight = height;
        OnRectTransformDimensionsChange();
        scrollArea.SetContentHeight(height, scrollStep, reset);
    }
}
