using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Owns the authored controls and local scrolling behavior for a reusable vertical scroll area.
/// </summary>
public sealed class ScrollAreaView : MonoBehaviour
{
    private const float _scrollSnapDistance = 0.05f;

    [SerializeField]
    private ScrollRect scrollRect;

    [SerializeField]
    private RectTransform contentRoot;

    [SerializeField]
    private Scrollbar scrollbar;

    [SerializeField]
    private RectTransform trackBackgroundRoot;

    [SerializeField]
    private RectTransform slidingAreaRoot;

    [SerializeField]
    private Button scrollUpButton;

    [SerializeField]
    private Button scrollDownButton;

    [SerializeField]
    private ScrollAreaDragRelay dragRelay;

    [SerializeField]
    [Min(0f)]
    private float scrollSmoothingTime = 0.14f;

    [SerializeField]
    [Range(0.1f, 1f)]
    private float wheelStepScale = 0.5f;

    private float scrollStep;
    private float targetScrollOffset;
    private float scrollVelocity;
    private bool hasContentLayout;
    private float requestedContentHeight;
    private float? _alignedTop;
    private bool updatingScrollbar;
    private RectInt? sourceLayout;
    private RectInt sourceViewportLayout;
    private RectInt sourceScrollbarLayout;

    /// <summary>
    /// Occurs while the control is dragged.
    /// </summary>
    public event Action<PointerEventData> Dragged;

    /// <summary>
    /// Occurs when dragging the scroll area ends.
    /// </summary>
    public event Action<PointerEventData> DragEnded;

    /// <summary>
    /// Occurs when a pointer drop is received by the control.
    /// </summary>
    public event Action<PointerEventData> Dropped;

    /// <summary>
    /// Occurs when the visible content range can change.
    /// </summary>
    internal event Action ViewportChanged;

    public RectTransform ContentRoot
    {
        get
        {
            VerifyRequiredReferences();
            return contentRoot;
        }
    }

    public RectTransform ViewportRoot
    {
        get
        {
            VerifyRequiredReferences();
            return scrollRect.viewport;
        }
    }

    public RectTransform ScrollRoot
    {
        get
        {
            VerifyRequiredReferences();
            return scrollRect.transform as RectTransform;
        }
    }

    public float ViewportWidth
    {
        get
        {
            VerifyRequiredReferences();
            return GetRectWidth(scrollRect.viewport);
        }
    }

    public float ViewportHeight
    {
        get
        {
            VerifyRequiredReferences();
            return GetViewportHeight();
        }
    }

    public float VerticalNormalizedPosition
    {
        get
        {
            VerifyRequiredReferences();
            return scrollRect.verticalNormalizedPosition;
        }
        set
        {
            VerifyRequiredReferences();
            SetImmediateNormalizedScrollPosition(value);
        }
    }

    /// <summary>
    /// Saves or restores the top offset and any wheel movement still to be applied.
    /// Only a position reached by aligning a field may need space below the last row.
    /// </summary>
    public (float Offset, float PendingDelta, float? AlignedTop) VerticalScroll
    {
        get
        {
            VerifyRequiredReferences();
            float offset = contentRoot.anchoredPosition.y;
            return (offset, targetScrollOffset - offset, _alignedTop);
        }
        set
        {
            VerifyRequiredReferences();
            // A shorter form may no longer contain the field that was pinned to the top.
            if (value.AlignedTop is float top && top < requestedContentHeight)
                ReserveAlignmentSpace(top, value.Offset + Mathf.Max(0f, value.PendingDelta));
            float maximum = GetMaxScrollOffset();
            float offset = Mathf.Clamp(value.Offset, 0f, maximum);
            targetScrollOffset = Mathf.Clamp(offset + value.PendingDelta, 0f, maximum);
            if (Mathf.Approximately(targetScrollOffset, offset))
                scrollVelocity = 0f;
            ApplyScrollOffset(offset);
        }
    }

    /// <summary>
    /// Gets whether the content is at the bottom without queued movement away from it.
    /// </summary>
    public bool IsAtBottom
    {
        get
        {
            VerifyRequiredReferences();
            float maximumOffset = GetMaxScrollOffset();
            return !hasContentLayout
                || maximumOffset - contentRoot.anchoredPosition.y <= _scrollSnapDistance
                    && maximumOffset - targetScrollOffset <= _scrollSnapDistance;
        }
    }

    /// <summary>
    /// Reports whether one event target belongs to the authored scrollbar controls.
    /// </summary>
    /// <param name="target">The candidate event target.</param>
    /// <returns>True when the target is the scrollbar or one of its descendants.</returns>
    internal bool ContainsScrollControl(GameObject target)
    {
        VerifyRequiredReferences();
        return target != null
            && (
                target.transform == scrollbar.transform
                || target.transform.IsChildOf(scrollbar.transform)
            );
    }

    /// <summary>
    /// Applies feature-specific source-coordinate bounds to the shared scroll controls.
    /// </summary>
    /// <param name="viewportPosition">The viewport's top-left position.</param>
    /// <param name="viewportSize">The viewport size.</param>
    /// <param name="scrollbarPosition">The scrollbar's top-left position.</param>
    /// <param name="scrollbarSize">The scrollbar size.</param>
    public void SetLayout(
        Vector2 viewportPosition,
        Vector2 viewportSize,
        Vector2 scrollbarPosition,
        Vector2 scrollbarSize
    )
    {
        VerifyRequiredReferences();
        float previousHeight = GetViewportHeight();
        SetTopLeftRect(
            ScrollRoot,
            viewportPosition.x,
            viewportPosition.y,
            viewportSize.x,
            viewportSize.y
        );
        SetTopLeftRect(ViewportRoot, 0f, 0f, viewportSize.x, viewportSize.y);
        ApplyContentViewportWidth(viewportSize.x, viewportSize.y);
        if (hasContentLayout && !Mathf.Approximately(previousHeight, viewportSize.y))
            SetContentHeight(requestedContentHeight, scrollStep, false, preserveScrollOffset: true);

        if (scrollbar == null)
            return;

        SetTopLeftRect(
            scrollbar.transform as RectTransform,
            scrollbarPosition.x,
            scrollbarPosition.y,
            scrollbarSize.x,
            scrollbarSize.y
        );
        SetScrollbarChildrenLayout(scrollbarSize.x, scrollbarSize.y);
    }

    /// <summary>
    /// Moves and resizes the whole scroll region while preserving its authored scrollbar margins.
    /// </summary>
    /// <param name="layout">The optional source rectangle, or null to restore the authored region.</param>
    /// <param name="minimumViewportWidth">The width required by fixed-size content, when supplied.</param>
    public void ApplySourceLayout(SourceRectLayout layout, int minimumViewportWidth = 0)
    {
        VerifyRequiredReferences();
        RectTransform root = (RectTransform)transform;
        RectInt original = GetSourceLayout();
        int minimumWidth =
            minimumViewportWidth > 0
                ? Mathf.Max(1, minimumViewportWidth + original.width - sourceViewportLayout.width)
                : 1;
        RectInt area =
            layout == null
                ? original
                : new RectInt(
                    layout.X,
                    layout.Y,
                    Mathf.Max(minimumWidth, layout.Width),
                    Mathf.Max(1, layout.Height)
                );
        UILayout.SetSourceRect(root, area.x, area.y, area.width, area.height);
        FitSourceContents(area.size);
    }

    /// <summary>
    /// Captures the authored margins before a window or an interface layer resizes the list.
    /// </summary>
    /// <returns>The bounds of the original scroll area.</returns>
    private RectInt GetSourceLayout()
    {
        if (!sourceLayout.HasValue)
        {
            sourceLayout = UILayout.GetSourceRect((RectTransform)transform);
            sourceViewportLayout = UILayout.GetSourceRect(ScrollRoot);
            sourceScrollbarLayout = UILayout.GetSourceRect((RectTransform)scrollbar.transform);
        }
        return sourceLayout.Value;
    }

    /// <summary>
    /// Fits the viewport and scrollbar to the list as one block, preserving the authored margins.
    /// </summary>
    /// <param name="size">The new outer dimensions in source pixels.</param>
    internal void FitSourceContents(Vector2Int size)
    {
        RectInt original = GetSourceLayout();
        int widthChange = size.x - original.width;
        int heightChange = size.y - original.height;
        SetLayout(
            sourceViewportLayout.position,
            new Vector2(
                Mathf.Max(1, sourceViewportLayout.width + widthChange),
                Mathf.Max(1, sourceViewportLayout.height + heightChange)
            ),
            new Vector2(sourceScrollbarLayout.x + widthChange, sourceScrollbarLayout.y),
            new Vector2(
                sourceScrollbarLayout.width,
                Mathf.Max(1, sourceScrollbarLayout.height + heightChange)
            )
        );
    }

    /// <summary>
    /// Fits content to the viewport width without discarding an established height or scroll
    /// offset.
    /// </summary>
    /// <param name="viewportWidth">The current viewport width.</param>
    /// <param name="initialHeight">The content height used before its first data layout.</param>
    private void ApplyContentViewportWidth(float viewportWidth, float initialHeight)
    {
        if (!hasContentLayout)
        {
            SetTopLeftRect(contentRoot, 0f, 0f, viewportWidth, initialHeight);
            return;
        }

        contentRoot.anchorMin = new Vector2(0f, 1f);
        contentRoot.anchorMax = new Vector2(0f, 1f);
        contentRoot.pivot = new Vector2(0f, 1f);
        contentRoot.anchoredPosition = new Vector2(0f, contentRoot.anchoredPosition.y);
        contentRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, viewportWidth);
        contentRoot.localScale = Vector3.one;
    }

    /// <summary>
    /// Updates the content extent, scroll increment, and scrollbar visibility.
    /// </summary>
    /// <param name="contentHeight">The required content height.</param>
    /// <param name="scrollStep">The source-unit distance moved by one scroll action.</param>
    /// <param name="resetScroll">Whether to return to the top of the content.</param>
    /// <param name="preserveScrollOffset">Whether non-resetting layouts keep their top-relative offset.</param>
    public void SetContentHeight(
        float contentHeight,
        float scrollStep,
        bool resetScroll,
        bool preserveScrollOffset = false
    )
    {
        VerifyRequiredReferences();
        ConfigureScrollRectForScrollbarOnly();
        this.scrollStep = scrollStep;
        _alignedTop = null;
        requestedContentHeight = contentHeight;
        scrollRect.scrollSensitivity = scrollStep;

        float viewportHeight = GetViewportHeight();
        float appliedContentHeight = Mathf.Max(viewportHeight, contentHeight);
        float normalizedPosition =
            resetScroll || !hasContentLayout
                ? 1f
                : Mathf.Clamp01(scrollRect.verticalNormalizedPosition);
        float pendingTargetOffset = targetScrollOffset;
        float previousOffset = contentRoot.anchoredPosition.y;
        hasContentLayout = true;

        contentRoot.sizeDelta = new Vector2(
            GetRectWidth(scrollRect.viewport),
            appliedContentHeight
        );
        SetTopLeftRect(
            contentRoot,
            0f,
            0f,
            GetRectWidth(scrollRect.viewport),
            appliedContentHeight
        );

        bool scrollbarVisible = appliedContentHeight > viewportHeight;
        SetOptionalScrollControlsActive(scrollbarVisible);

        if (scrollbarVisible)
        {
            if (scrollbar != null)
                scrollbar.size = Mathf.Clamp01(viewportHeight / appliedContentHeight);
            if (resetScroll)
            {
                SetImmediateNormalizedScrollPosition(normalizedPosition);
            }
            else
            {
                if (preserveScrollOffset)
                    ApplyScrollOffset(previousOffset);
                else
                {
                    ApplyNormalizedScrollPosition(normalizedPosition);
                    SetScrollbarValue(normalizedPosition);
                }
                targetScrollOffset = Mathf.Clamp(pendingTargetOffset, 0f, GetMaxScrollOffset());
            }
        }
        else
        {
            contentRoot.anchoredPosition = Vector2.zero;
            SetScrollbarValue(1f);
            SynchronizeScrollTarget();
            ViewportChanged?.Invoke();
        }
    }

    /// <summary>
    /// Scrolls the minimum distance required to expose a content rectangle.
    /// </summary>
    /// <param name="contentTop">The rectangle's top offset inside the content.</param>
    /// <param name="contentHeight">The rectangle's height.</param>
    public void RevealContentRect(float contentTop, float contentHeight)
    {
        VerifyRequiredReferences();

        float maxOffset = GetMaxScrollOffset();
        if (maxOffset <= 0f)
            return;

        float viewportHeight = GetViewportHeight();
        float currentOffset = Mathf.Clamp(contentRoot.anchoredPosition.y, 0f, maxOffset);
        float targetTop = Mathf.Max(0f, contentTop);
        float targetBottom = Mathf.Max(targetTop, contentTop + contentHeight);
        float nextOffset = currentOffset;

        if (targetTop < currentOffset)
            nextOffset = targetTop;
        else if (targetBottom > currentOffset + viewportHeight)
            nextOffset = targetBottom - viewportHeight;

        nextOffset = Mathf.Clamp(nextOffset, 0f, maxOffset);
        if (Mathf.Approximately(nextOffset, currentOffset))
            return;

        SetImmediateNormalizedScrollPosition(1f - nextOffset / maxOffset);
    }

    /// <summary>
    /// Aligns a content position with the top of the viewport.
    /// </summary>
    /// <param name="contentTop">The top offset to align inside the content.</param>
    public void AlignContentTop(float contentTop)
    {
        VerifyRequiredReferences();
        float targetTop = Mathf.Max(0f, contentTop);
        ReserveAlignmentSpace(targetTop);
        ApplyScrollOffset(targetTop);
        SynchronizeScrollTarget();
    }

    /// <summary>
    /// Extends a short list just enough for a focused row to stay at the top.
    /// </summary>
    /// <param name="top">The content offset to expose.</param>
    /// <param name="visibleTop">The offset that still needs space after scrolling away from the focused row.</param>
    private void ReserveAlignmentSpace(float top, float? visibleTop = null)
    {
        float viewport = GetViewportHeight();
        float height = GetContentHeight();
        float bottom = (visibleTop ?? top) + viewport;
        if (bottom <= height || Mathf.Approximately(bottom, height))
            return;
        SetContentHeight(
            Mathf.Max(top + viewport, bottom),
            scrollStep,
            false,
            preserveScrollOffset: true
        );
        _alignedTop = top;
    }

    /// <summary>
    /// Validates the authored control graph before runtime use.
    /// </summary>
    private void Awake()
    {
        if (!Application.isPlaying)
            return;

        VerifyRequiredReferences();
    }

    /// <summary>
    /// Binds local input controls while the scroll area is active.
    /// </summary>
    private void OnEnable()
    {
        if (!Application.isPlaying)
            return;

        VerifyRequiredReferences();
        ConfigureScrollRectForScrollbarOnly();
        dragRelay.Initialize(this);
        scrollbar.onValueChanged.AddListener(HandleScrollbarValueChanged);
        scrollUpButton.onClick.AddListener(ScrollUp);
        scrollDownButton.onClick.AddListener(ScrollDown);
    }

    /// <summary>
    /// Removes local input listeners when the scroll area is inactive.
    /// </summary>
    private void OnDisable()
    {
        if (!Application.isPlaying)
            return;

        if (scrollUpButton != null)
            scrollUpButton.onClick.RemoveListener(ScrollUp);
        if (scrollDownButton != null)
            scrollDownButton.onClick.RemoveListener(ScrollDown);
        if (scrollbar != null)
            scrollbar.onValueChanged.RemoveListener(HandleScrollbarValueChanged);
        if (dragRelay)
            dragRelay.Clear(this);
        SynchronizeScrollTarget();
    }

    /// <summary>
    /// Advances queued wheel and arrow scrolling using unscaled UI time.
    /// </summary>
    private void Update()
    {
        AdvanceScroll(Time.unscaledDeltaTime);
    }

    /// <summary>
    /// Forwards a drag from the authored relay to feature listeners.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    internal void RelayDrag(PointerEventData eventData)
    {
        Dragged?.Invoke(eventData);
    }

    /// <summary>
    /// Forwards the end of a drag to feature listeners.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    internal void RelayDragEnd(PointerEventData eventData)
    {
        DragEnded?.Invoke(eventData);
    }

    /// <summary>
    /// Forwards a drop to feature listeners.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    internal void RelayDrop(PointerEventData eventData)
    {
        Dropped?.Invoke(eventData);
    }

    /// <summary>
    /// Converts a pointer-wheel event into a local scroll step.
    /// </summary>
    /// <param name="eventData">The pointer event.</param>
    internal void RelayScroll(PointerEventData eventData)
    {
        if (eventData == null)
            return;

        QueueScrollBy(-eventData.scrollDelta.y * scrollStep * wheelStepScale);
    }

    /// <summary>
    /// Advances smooth scrolling by a caller-supplied time slice.
    /// </summary>
    /// <param name="deltaTime">The unscaled elapsed seconds.</param>
    internal void AdvanceScroll(float deltaTime)
    {
        float currentOffset = Mathf.Clamp(contentRoot.anchoredPosition.y, 0f, GetMaxScrollOffset());
        if (Mathf.Approximately(currentOffset, targetScrollOffset))
        {
            scrollVelocity = 0f;
            return;
        }

        if (scrollSmoothingTime <= 0f)
        {
            ApplyScrollOffset(targetScrollOffset);
            scrollVelocity = 0f;
            return;
        }

        if (deltaTime <= 0f)
            return;

        float nextOffset = Mathf.SmoothDamp(
            currentOffset,
            targetScrollOffset,
            ref scrollVelocity,
            scrollSmoothingTime,
            Mathf.Infinity,
            deltaTime
        );
        if (Mathf.Abs(nextOffset - targetScrollOffset) < _scrollSnapDistance)
        {
            nextOffset = targetScrollOffset;
            scrollVelocity = 0f;
        }

        ApplyScrollOffset(nextOffset);
    }

    /// <summary>
    /// Disables ScrollRect's direct dragging so the authored controls own vertical movement.
    /// </summary>
    private void ConfigureScrollRectForScrollbarOnly()
    {
        if (scrollRect == null)
            return;

        scrollRect.StopMovement();
        scrollRect.horizontal = false;
        scrollRect.vertical = false;
        scrollRect.verticalScrollbar = null;
    }

    /// <summary>
    /// Scrolls by the same distance as one press of a scrollbar arrow.
    /// </summary>
    /// <param name="down">Whether to move toward the end of the content.</param>
    internal void ScrollLine(bool down) => QueueScrollBy(down ? scrollStep : -scrollStep);

    /// <summary>
    /// Moves the content upward by one configured step.
    /// </summary>
    private void ScrollUp()
    {
        ScrollLine(false);
    }

    /// <summary>
    /// Moves the content downward by one configured step.
    /// </summary>
    private void ScrollDown()
    {
        ScrollLine(true);
    }

    /// <summary>
    /// Moves the content by a signed source-unit distance.
    /// </summary>
    /// <param name="delta">The signed content offset.</param>
    private void QueueScrollBy(float delta)
    {
        float maxOffset = GetMaxScrollOffset();
        if (maxOffset <= 0f || delta == 0f)
            return;

        targetScrollOffset = Mathf.Clamp(targetScrollOffset + delta, 0f, maxOffset);
    }

    /// <summary>
    /// Applies a user-selected scrollbar value to the content.
    /// </summary>
    /// <param name="value">The normalized scrollbar value.</param>
    private void HandleScrollbarValueChanged(float value)
    {
        if (updatingScrollbar)
            return;

        ApplyNormalizedScrollPosition(value);
        SynchronizeScrollTarget();
    }

    /// <summary>
    /// Synchronizes the content and scrollbar to a normalized position.
    /// </summary>
    /// <param name="value">The normalized scroll position.</param>
    private void SetImmediateNormalizedScrollPosition(float value)
    {
        value = Mathf.Clamp01(value);
        ApplyNormalizedScrollPosition(value);
        SetScrollbarValue(value);
        SynchronizeScrollTarget();
    }

    /// <summary>
    /// Applies a normalized position to the content without updating the scrollbar control.
    /// </summary>
    /// <param name="value">The normalized scroll position.</param>
    private void ApplyNormalizedScrollPosition(float value)
    {
        scrollRect.verticalNormalizedPosition = Mathf.Clamp01(value);
        ViewportChanged?.Invoke();
    }

    /// <summary>
    /// Applies one content offset and keeps the authored scrollbar synchronized.
    /// </summary>
    /// <param name="offset">The top-relative content offset.</param>
    private void ApplyScrollOffset(float offset)
    {
        float maxOffset = GetMaxScrollOffset();
        float clampedOffset = Mathf.Clamp(offset, 0f, maxOffset);
        float normalizedPosition = maxOffset <= 0f ? 1f : 1f - clampedOffset / maxOffset;
        ApplyNormalizedScrollPosition(normalizedPosition);
        SetScrollbarValue(normalizedPosition);
    }

    /// <summary>
    /// Cancels queued movement at the content's current offset.
    /// </summary>
    private void SynchronizeScrollTarget()
    {
        targetScrollOffset = Mathf.Clamp(
            contentRoot == null ? 0f : contentRoot.anchoredPosition.y,
            0f,
            GetMaxScrollOffset()
        );
        scrollVelocity = 0f;
    }

    /// <summary>
    /// Updates the scrollbar without re-entering its value-change callback.
    /// </summary>
    /// <param name="value">The normalized scrollbar value.</param>
    private void SetScrollbarValue(float value)
    {
        if (scrollbar == null)
            return;

        updatingScrollbar = true;
        scrollbar.value = value;
        updatingScrollbar = false;
    }

    /// <summary>
    /// Shows or hides the authored controls according to content overflow.
    /// </summary>
    /// <param name="active">Whether scrolling is available.</param>
    private void SetOptionalScrollControlsActive(bool active)
    {
        if (scrollbar != null)
            scrollbar.gameObject.SetActive(active);
        if (scrollUpButton != null)
            scrollUpButton.gameObject.SetActive(active);
        if (scrollDownButton != null)
            scrollDownButton.gameObject.SetActive(active);
    }

    /// <summary>
    /// Fits the authored scrollbar children to a feature-specific scrollbar rectangle.
    /// </summary>
    /// <param name="width">The scrollbar width.</param>
    /// <param name="height">The scrollbar height.</param>
    private void SetScrollbarChildrenLayout(float width, float height)
    {
        RectTransform upRect =
            scrollUpButton == null ? null : scrollUpButton.transform as RectTransform;
        RectTransform downRect =
            scrollDownButton == null ? null : scrollDownButton.transform as RectTransform;
        float upArrowHeight = GetRectHeight(upRect);
        float downArrowHeight = GetRectHeight(downRect);
        float trackHeight = Mathf.Max(0f, height - upArrowHeight - downArrowHeight);

        SetTopLeftRect(upRect, 0f, 0f, width, upArrowHeight);
        SetTopLeftRect(downRect, 0f, height - downArrowHeight, width, downArrowHeight);
        SetTopLeftRect(trackBackgroundRoot, 0f, upArrowHeight, width, trackHeight);
        SetTopLeftRect(slidingAreaRoot, 0f, upArrowHeight, width, trackHeight);
    }

    /// <summary>
    /// Applies a top-left anchored rectangle.
    /// </summary>
    /// <param name="rectTransform">The transform to update.</param>
    /// <param name="x">The left coordinate.</param>
    /// <param name="y">The top coordinate.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    private static void SetTopLeftRect(
        RectTransform rectTransform,
        float x,
        float y,
        float width,
        float height
    )
    {
        if (rectTransform == null)
            return;

        rectTransform.anchorMin = new Vector2(0f, 1f);
        rectTransform.anchorMax = new Vector2(0f, 1f);
        rectTransform.pivot = new Vector2(0f, 1f);
        rectTransform.anchoredPosition = new Vector2(x, -y);
        rectTransform.sizeDelta = new Vector2(width, height);
        rectTransform.localScale = Vector3.one;
    }

    /// <summary>
    /// Gets the maximum vertical content offset.
    /// </summary>
    /// <returns>The maximum vertical offset.</returns>
    private float GetMaxScrollOffset()
    {
        return Mathf.Max(0f, GetContentHeight() - GetViewportHeight());
    }

    /// <summary>
    /// Gets the current viewport height.
    /// </summary>
    /// <returns>The viewport height.</returns>
    private float GetViewportHeight()
    {
        return GetRectHeight(scrollRect.viewport);
    }

    /// <summary>
    /// Gets the current content height.
    /// </summary>
    /// <returns>The content height.</returns>
    private float GetContentHeight()
    {
        return GetRectHeight(contentRoot);
    }

    /// <summary>
    /// Gets a RectTransform height from its resolved rectangle or authored size.
    /// </summary>
    /// <param name="rectTransform">The transform to measure.</param>
    /// <returns>The measured height.</returns>
    private static float GetRectHeight(RectTransform rectTransform)
    {
        if (rectTransform == null)
            return 0f;

        float height = rectTransform.rect.height;
        return height > 0f ? height : Mathf.Abs(rectTransform.sizeDelta.y);
    }

    /// <summary>
    /// Gets a RectTransform width from its resolved rectangle or authored size.
    /// </summary>
    /// <param name="rectTransform">The transform to measure.</param>
    /// <returns>The measured width.</returns>
    private static float GetRectWidth(RectTransform rectTransform)
    {
        if (rectTransform == null)
            return 0f;

        float width = rectTransform.rect.width;
        return width > 0f ? width : Mathf.Abs(rectTransform.sizeDelta.x);
    }

    /// <summary>
    /// Verifies the complete authored hierarchy required for local scrolling.
    /// </summary>
    private void VerifyRequiredReferences()
    {
        if (scrollRect == null)
            throw new MissingReferenceException($"{name}/ScrollRect is missing.");
        if (scrollRect.viewport == null)
            throw new MissingReferenceException($"{name}/ScrollRect viewport is missing.");
        if (contentRoot == null)
            throw new MissingReferenceException($"{name}/ContentRoot is missing.");
        if (scrollbar == null)
            throw new MissingReferenceException($"{name}/Scrollbar is missing.");
        if (scrollUpButton == null || scrollDownButton == null)
            throw new MissingReferenceException($"{name} scroll buttons are missing.");
        if (dragRelay == null)
            throw new MissingReferenceException($"{name}/ScrollRect drag relay is missing.");
    }
}
