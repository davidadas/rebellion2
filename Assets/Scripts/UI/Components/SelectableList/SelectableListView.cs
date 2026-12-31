using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Describes a keyboard move within a list, independent of the bound key.
/// </summary>
internal enum ListNavigation
{
    Up,
    Down,
    PageUp,
    PageDown,
    First,
    Last,
}

/// <summary>
/// Reuses authored row templates to render and navigate a scrollable selectable list.
/// </summary>
/// <typeparam name="TRowView">The authored row-view type.</typeparam>
/// <typeparam name="TRowData">The projected row-data type.</typeparam>
public sealed class SelectableListView<TRowView, TRowData>
    where TRowView : SelectableListRowView
{
    private readonly ListView<TRowView> list;
    private readonly ScrollAreaView scrollArea;
    private readonly Action<TRowView, PointerEventData> rowSelected;
    private readonly Action<TRowView, PointerEventData> rowActivated;
    private readonly Action<TRowView, PointerEventData> rowContextRequested;
    private readonly Func<bool> canNavigate;
    private readonly Transform navigationScope;
    private readonly bool viewportOnly;
    private IReadOnlyList<TRowData> viewportRows;
    private Action<TRowView, TRowData, int> viewportRenderRow;
    private ListRowLayout _layout;
    private TRowView _pinnedHeader;
    private int selectedIndex;
    private int firstRowIndex;
    private int renderedRowCount;
    private int renderedWidth;

    /// <summary>
    /// Gets the pooled row views for artwork updates and feature-specific row sizing.
    /// </summary>
    public IReadOnlyList<TRowView> Rows => list.Rows;

    /// <summary>
    /// Creates a reusable list renderer around an authored scroll area and row template.
    /// </summary>
    /// <param name="scrollArea">The authored scroll area.</param>
    /// <param name="rowTemplate">The inactive authored row template.</param>
    /// <param name="rowNamePrefix">The runtime row name prefix.</param>
    /// <param name="rowSelected">Handles row selection.</param>
    /// <param name="rowActivated">Handles row activation.</param>
    /// <param name="rowContextRequested">Handles row context requests.</param>
    /// <param name="canNavigate">Determines whether keyboard navigation is currently allowed.</param>
    /// <param name="navigationScope">The selection scope used when restoring keyboard focus.</param>
    /// <param name="viewportOnly">Whether to instantiate only rows near the viewport.</param>
    public SelectableListView(
        ScrollAreaView scrollArea,
        TRowView rowTemplate,
        string rowNamePrefix,
        Action<TRowView, PointerEventData> rowSelected,
        Action<TRowView, PointerEventData> rowActivated,
        Action<TRowView, PointerEventData> rowContextRequested = null,
        Func<bool> canNavigate = null,
        Transform navigationScope = null,
        bool viewportOnly = false
    )
    {
        this.scrollArea = scrollArea ?? throw new ArgumentNullException(nameof(scrollArea));
        this.rowSelected = rowSelected;
        this.rowActivated = rowActivated;
        this.rowContextRequested = rowContextRequested;
        this.canNavigate = canNavigate;
        this.navigationScope = navigationScope;
        this.viewportOnly = viewportOnly;
        list = new ListView<TRowView>(scrollArea, rowTemplate, rowNamePrefix, BindRow, UnbindRow);
    }

    /// <summary>
    /// Renders projected rows, reusing existing row instances and preserving scroll position.
    /// </summary>
    /// <param name="rows">The projected rows.</param>
    /// <param name="contentHeight">The complete content height.</param>
    /// <param name="scrollStep">The distance moved by one scroll action.</param>
    /// <param name="resetScroll">Whether to return the list to its top.</param>
    /// <param name="rowPitch">The vertical distance between row origins.</param>
    /// <param name="renderRow">Applies one projected row to one row view.</param>
    /// <param name="isSelected">Determines which row should be revealed for navigation.</param>
    public void Render(
        IReadOnlyList<TRowData> rows,
        int contentHeight,
        int scrollStep,
        bool resetScroll,
        int rowPitch,
        Action<TRowView, TRowData, int> renderRow,
        Func<TRowData, int, bool> isSelected = null
    )
    {
        Render(
            rows ?? Array.Empty<TRowData>(),
            new ListRowLayout(contentHeight, rowPitch),
            scrollStep,
            resetScroll,
            renderRow,
            isSelected
        );
    }

    /// <summary>
    /// Renders rows with individual heights, retaining the top visible item across reflow.
    /// </summary>
    /// <param name="rows">The projected rows.</param>
    /// <param name="scrollStep">The distance moved by one scroll action.</param>
    /// <param name="resetScroll">Whether to return to the top.</param>
    /// <param name="rowHeight">Measures the vertical space for one row.</param>
    /// <param name="renderRow">Applies one projected row to one row view.</param>
    /// <param name="isSelected">Determines which row should be revealed for navigation.</param>
    /// <param name="isHeader">Identifies section headers to pin while scrolling a virtualized list.</param>
    public void Render(
        IReadOnlyList<TRowData> rows,
        int scrollStep,
        bool resetScroll,
        Func<TRowData, int> rowHeight,
        Action<TRowView, TRowData, int> renderRow,
        Func<TRowData, int, bool> isSelected = null,
        Func<TRowData, bool> isHeader = null
    )
    {
        rows ??= Array.Empty<TRowData>();
        ListRowLayout geometry = new(
            rows.Count,
            index => rowHeight(rows[index]),
            viewportOnly && isHeader != null ? index => isHeader(rows[index]) : null
        );
        Render(rows, geometry, scrollStep, resetScroll, renderRow, isSelected);
    }

    /// <summary>
    /// Uses the same geometry for pooling, focus, and scroll position.
    /// </summary>
    /// <param name="safeRows">The projected rows.</param>
    /// <param name="geometry">Positions and heights in content coordinates.</param>
    /// <param name="scrollStep">The wheel increment.</param>
    /// <param name="resetScroll">Whether to return to the top.</param>
    /// <param name="renderRow">Applies the data to a row view.</param>
    /// <param name="isSelected">Identifies the row to reveal, when requested.</param>
    private void Render(
        IReadOnlyList<TRowData> safeRows,
        ListRowLayout geometry,
        int scrollStep,
        bool resetScroll,
        Action<TRowView, TRowData, int> renderRow,
        Func<TRowData, int, bool> isSelected
    )
    {
        if (viewportOnly)
        {
            TRowView focused = list.GetFocusedRow();
            int focusedIndex = focused == null ? -1 : FindRetainedIndex(safeRows, focused.Index);
            if (focused != null && focusedIndex < 0)
            {
                list.RemoveFocusedRow(focused);
                focused = null;
            }
            float? anchor =
                resetScroll || isSelected != null ? null : ReflowOffset(safeRows, geometry);
            StopRenderingViewport();
            _layout = geometry;
            list.SetContentLayout(
                geometry.ContentHeight,
                scrollStep,
                resetScroll,
                preserveScrollOffset: isSelected == null
            );
            selectedIndex = FindSelectedIndex(safeRows, isSelected);
            if (selectedIndex >= 0)
                RevealRowBounds(selectedIndex);
            else if (anchor.HasValue)
                scrollArea.RevealContentRect(anchor.Value, scrollArea.ViewportHeight);
            viewportRows = safeRows;
            viewportRenderRow = renderRow;
            firstRowIndex = -1;
            scrollArea.ViewportChanged += RefreshViewport;
            RefreshViewport(focused, focusedIndex);
            FocusRow(selectedIndex);
            return;
        }
        // Reused row objects can represent different records after a filter or removal.
        // Drop the old row focus before restoring the selection from the new data.
        if (resetScroll && isSelected != null)
            list.ClearFocus();
        _layout = geometry;
        list.SetContentLayout(geometry.ContentHeight, scrollStep, resetScroll);
        list.RenderRows(safeRows, 0, safeRows.Count, geometry, renderRow);
        renderedRowCount = safeRows.Count;
        selectedIndex = FindSelectedIndex(safeRows, isSelected);
        if (selectedIndex >= 0 && Rows[selectedIndex].gameObject.activeInHierarchy)
        {
            RevealRowBounds(selectedIndex);
            FocusRow(selectedIndex);
        }
    }

    /// <summary>
    /// Keeps the first visible row at the same fractional offset when its layout changes.
    /// </summary>
    /// <param name="rows">The incoming rows.</param>
    /// <param name="geometry">The new positions and heights.</param>
    /// <returns>The adjusted offset, or null when the visible row has no new position.</returns>
    private float? ReflowOffset(IReadOnlyList<TRowData> rows, ListRowLayout geometry)
    {
        if (viewportRows == null || viewportRows.Count == 0 || rows.Count == 0)
            return null;
        float offset = scrollArea.ContentRoot.anchoredPosition.y;
        // The next heading can push the current one partway out of the viewport.
        // Anchor at its actual lower edge so the same part of the row remains exposed.
        float exposedTop =
            _pinnedHeader == null
                ? offset
                : _layout.Height(_pinnedHeader.Index)
                    - ((RectTransform)_pinnedHeader.transform).anchoredPosition.y;
        int index = _layout.IndexAt(exposedTop);
        if (index < 0 || index >= rows.Count || index >= viewportRows.Count)
            return null;
        int top = _layout.Top(index);
        int height = _layout.Height(index);
        int header = geometry.HeaderAt(index, scrollArea.ViewportHeight).Index;
        float inset =
            header < 0 ? 0
            : header == index ? exposedTop - offset
            : geometry.Height(header);
        if (
            geometry.Top(index) == top
            && geometry.Height(index) == height
            && Mathf.Approximately(inset, exposedTop - offset)
        )
            return null;
        if (
            !ReferenceEquals(rows, viewportRows)
            && !EqualityComparer<TRowData>.Default.Equals(rows[index], viewportRows[index])
        )
            return null;
        return geometry.Top(index) + (exposedTop - top) * geometry.Height(index) / height - inset;
    }

    /// <summary>
    /// Hides all instantiated rows without releasing them.
    /// </summary>
    public void Hide()
    {
        StopRenderingViewport();
        list.Hide();
    }

    /// <summary>
    /// Releases the list's rows and selection handlers.
    /// </summary>
    public void Clear()
    {
        StopRenderingViewport();
        list.Clear();
    }

    /// <summary>
    /// Releases the data and scroll listener when the list is hidden or cleared.
    /// </summary>
    private void StopRenderingViewport()
    {
        renderedRowCount = 0;
        _layout = default;
        if (viewportRows == null)
            return;
        scrollArea.ViewportChanged -= RefreshViewport;
        viewportRows = null;
        viewportRenderRow = null;
        _pinnedHeader = null;
    }

    /// <summary>
    /// Rebinds the rows that intersect the viewport, with one neighboring row for keyboard movement.
    /// </summary>
    private void RefreshViewport()
    {
        TRowView focused = list.GetFocusedRow();
        RefreshViewport(focused, focused == null ? -1 : focused.Index);
    }

    /// <summary>
    /// Binds the current viewport while preserving the logical item under focus.
    /// </summary>
    /// <param name="focused">The row with focus, including focus on a child control.</param>
    /// <param name="focusedIndex">The source index to keep bound to that row.</param>
    private void RefreshViewport(TRowView focused, int focusedIndex)
    {
        if (viewportRows == null)
            return;

        float offset = scrollArea.ContentRoot.anchoredPosition.y;
        int topRow = _layout.IndexAt(offset);
        int first = Mathf.Clamp(topRow - 1, 0, viewportRows.Count);
        (int header, int lastTop) = _layout.HeaderAt(topRow, scrollArea.ViewportHeight);
        int end = Mathf.Clamp(
            _layout.IndexAt(Mathf.CeilToInt(offset + scrollArea.ViewportHeight) - 1) + 2,
            first,
            viewportRows.Count
        );
        int count = end - first;
        int width = Mathf.RoundToInt(scrollArea.ViewportWidth);
        if (
            first != firstRowIndex
            || count != renderedRowCount
            || width != renderedWidth
            || header != (_pinnedHeader == null ? -1 : _pinnedHeader.Index)
        )
        {
            firstRowIndex = first;
            renderedRowCount = count;
            renderedWidth = width;
            _pinnedHeader = list.RenderRows(
                viewportRows,
                first,
                count,
                _layout,
                viewportRenderRow,
                focused,
                focusedIndex,
                header
            );
            if (_pinnedHeader != null)
                _pinnedHeader.transform.SetAsLastSibling();
        }
        if (_pinnedHeader != null)
            ((RectTransform)_pinnedHeader.transform).anchoredPosition =
                Vector2.down * Mathf.Min(offset, lastTop);
    }

    /// <summary>
    /// Keeps navigation and explicitly revealed rows clear of their pinned header.
    /// </summary>
    /// <param name="index">The row to reveal.</param>
    private void RevealRowBounds(int index)
    {
        int header = _layout.HeaderAt(index, scrollArea.ViewportHeight).Index;
        int inset = header >= 0 && header < index ? _layout.Height(header) : 0;
        scrollArea.RevealContentRect(_layout.Top(index) - inset, _layout.Height(index) + inset);
    }

    /// <summary>
    /// Binds selection behavior to a newly allocated row.
    /// </summary>
    /// <param name="row">The new row.</param>
    /// <param name="index">Its pooled position.</param>
    private void BindRow(TRowView row, int index)
    {
        row.Selected += HandleRowSelected;
        row.Activated += HandleRowActivated;
        row.ContextRequested += HandleRowContextRequested;
        row.SetNavigationGate(CanNavigate);
        if (viewportOnly)
            row.SetNavigationTarget(RevealRow);
    }

    /// <summary>
    /// Releases selection handlers before a row is destroyed.
    /// </summary>
    /// <param name="row">The removed row.</param>
    private void UnbindRow(TRowView row)
    {
        row.Selected -= HandleRowSelected;
        row.Activated -= HandleRowActivated;
        row.ContextRequested -= HandleRowContextRequested;
        row.SetNavigationTarget(null);
    }

    /// <summary>
    /// Forwards a base-row selection through the typed list callback.
    /// </summary>
    /// <param name="row">The selected row.</param>
    /// <param name="eventData">The pointer or navigation event.</param>
    private void HandleRowSelected(SelectableListRowView row, PointerEventData eventData)
    {
        if (row is TRowView typedRow)
            rowSelected?.Invoke(typedRow, eventData);
    }

    /// <summary>
    /// Forwards a base-row activation through the typed list callback.
    /// </summary>
    /// <param name="row">The activated row.</param>
    /// <param name="eventData">The pointer or navigation event.</param>
    private void HandleRowActivated(SelectableListRowView row, PointerEventData eventData)
    {
        if (row is TRowView typedRow)
            rowActivated?.Invoke(typedRow, eventData);
    }

    /// <summary>
    /// Forwards a base-row context request through the typed list callback.
    /// </summary>
    /// <param name="row">The requesting row.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleRowContextRequested(SelectableListRowView row, PointerEventData eventData)
    {
        if (row is TRowView typedRow)
            rowContextRequested?.Invoke(typedRow, eventData);
    }

    /// <summary>
    /// Finds the selected data index when the list can restore keyboard focus.
    /// </summary>
    /// <param name="rows">The projected rows.</param>
    /// <param name="isSelected">Determines whether a projected row is selected.</param>
    /// <returns>The selected source index, or negative one if none should be revealed.</returns>
    private int FindSelectedIndex(
        IReadOnlyList<TRowData> rows,
        Func<TRowData, int, bool> isSelected
    )
    {
        if (isSelected == null || !CanNavigate() || !scrollArea.gameObject.activeInHierarchy)
            return -1;
        for (int i = 0; i < rows.Count; i++)
            if (isSelected(rows[i], i))
                return i;
        return -1;
    }

    /// <summary>
    /// Moves focus and selection together, including when the list has no focused row yet.
    /// </summary>
    /// <param name="movement">The movement in displayed row order.</param>
    internal void Navigate(ListNavigation movement)
    {
        int count = viewportRows?.Count ?? renderedRowCount;
        if (count == 0 || !CanNavigate() || !scrollArea.gameObject.activeInHierarchy)
            return;

        TRowView focused = list.GetFocusedRow();
        // An unselected list starts at its first row before applying the movement.
        int current = focused == null ? Mathf.Max(0, selectedIndex) : focused.Index;
        int index = movement switch
        {
            ListNavigation.First => 0,
            ListNavigation.Last => count - 1,
            ListNavigation.PageUp => PageIndex(current, count, false),
            ListNavigation.PageDown => PageIndex(current, count, true),
            _ => SelectableListSelection.GetMovedIndex(
                current,
                count,
                movement == ListNavigation.Down ? 1 : -1
            ),
        };

        SelectableListRowView target = RevealRow(index);
        if (!target || target == focused || !target.gameObject.activeInHierarchy)
            return;
        target.FocusForNavigation();
        HandleRowSelected(target, null);
    }

    /// <summary>
    /// Moves by one viewport of whole rows, or one row when it exceeds the viewport.
    /// </summary>
    /// <param name="current">The current source index.</param>
    /// <param name="count">The number of displayed rows.</param>
    /// <param name="down">Whether to move toward the end of the list.</param>
    /// <returns>The bounded destination in display order.</returns>
    private int PageIndex(int current, int count, bool down)
    {
        float height = scrollArea.ViewportHeight;
        float offset = _layout.Top(current) + (down ? height : -height);
        int index = _layout.IndexAt(offset);
        if (down)
            return Mathf.Min(count - 1, Mathf.Max(current + 1, index));

        // A partially visible row at the start of the preceding page is outside the move.
        if (index >= 0 && _layout.Top(index) < offset)
            index++;
        return Mathf.Max(0, Mathf.Min(current - 1, index));
    }

    /// <summary>
    /// Restores navigation focus to a revealed source row.
    /// </summary>
    /// <param name="index">The source index to focus.</param>
    private void FocusRow(int index)
    {
        int slot = viewportOnly ? index - firstRowIndex : index;
        int count = viewportOnly ? renderedRowCount : Rows.Count;
        if (slot >= 0 && slot < count && Rows[slot].gameObject.activeInHierarchy)
            SelectableListRowView.FocusRowForNavigation(navigationScope, true, Rows[slot]);
    }

    /// <summary>
    /// Finds the focused item in a replacement data set.
    /// </summary>
    /// <param name="rows">The replacement rows.</param>
    /// <param name="previousIndex">The focused index before replacement.</param>
    /// <returns>The new index, or negative one when the item was removed.</returns>
    private int FindRetainedIndex(IReadOnlyList<TRowData> rows, int previousIndex)
    {
        if (viewportRows == null || previousIndex < 0 || previousIndex >= viewportRows.Count)
            return -1;
        if (ReferenceEquals(rows, viewportRows))
            return previousIndex;
        TRowData item = viewportRows[previousIndex];
        var comparer = EqualityComparer<TRowData>.Default;
        if (previousIndex < rows.Count && comparer.Equals(item, rows[previousIndex]))
            return previousIndex;
        for (int index = 0; index < rows.Count; index++)
            if (comparer.Equals(item, rows[index]))
                return index;
        return -1;
    }

    /// <summary>
    /// Reveals the next logical row even when the focused row is outside the viewport.
    /// </summary>
    /// <param name="index">The requested source index.</param>
    /// <returns>The row that now represents that index, or null at the end of the list.</returns>
    private SelectableListRowView RevealRow(int index)
    {
        if (index < 0 || index >= (viewportRows?.Count ?? renderedRowCount))
            return null;
        RevealRowBounds(index);
        int slot = viewportOnly ? index - firstRowIndex : index;
        return slot >= 0 && slot < renderedRowCount ? Rows[slot] : null;
    }

    /// <summary>
    /// Evaluates the optional keyboard-navigation gate.
    /// </summary>
    /// <returns>True when keyboard navigation is permitted.</returns>
    private bool CanNavigate()
    {
        return canNavigate?.Invoke() != false;
    }
}
