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
    private Vector2 viewportInset;
    private Vector2 viewportEndInset;
    private float lastWidth;
    private float lastHeight;

    public event Action WidthChanged;
    public event Action HeightChanged;

    public ScrollAreaView ScrollArea => scrollArea;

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
        float scrollRight = rect.width - viewportEndInset.x;
        Vector2 viewportSize = new(
            Mathf.Max(1, scrollRight - viewportInset.x - scrollbarWidth - scrollbarGap),
            Mathf.Max(1, rect.height - viewportInset.y - viewportEndInset.y)
        );
        scrollArea.SetLayout(
            viewportInset,
            viewportSize,
            new Vector2(scrollRight - scrollbarWidth, viewportInset.y),
            new Vector2(scrollbarWidth, Mathf.Max(24, viewportSize.y))
        );
        scrollArea.SetContentHeight(contentHeight, scrollStep, false);
        // The caller lays out inset changes immediately. Only pane resizing requests a reflow.
        bool widthChanged = !Mathf.Approximately(lastWidth, rect.width);
        bool heightChanged = !Mathf.Approximately(lastHeight, rect.height);
        lastWidth = rect.width;
        lastHeight = rect.height;
        if (widthChanged)
            WidthChanged?.Invoke();
        if (heightChanged)
            HeightChanged?.Invoke();
    }

    /// <summary>
    /// Reserves space for fixed controls beside or above the scrolling viewport.
    /// </summary>
    /// <param name="inset">The nonnegative left and top offsets in layout coordinates.</param>
    /// <param name="endInset">The right and bottom padding around the viewport and scrollbar.</param>
    public void SetViewportInset(Vector2 inset, Vector2 endInset = default)
    {
        inset = Vector2.Max(Vector2.zero, inset);
        endInset = Vector2.Max(Vector2.zero, endInset);
        if (viewportInset == inset && viewportEndInset == endInset)
            return;
        viewportInset = inset;
        viewportEndInset = endInset;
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
