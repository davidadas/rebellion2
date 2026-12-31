using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Reuses row instances and scroll geometry independently of row-specific interaction.
/// </summary>
/// <typeparam name="TRowView">The authored row component.</typeparam>
public sealed class ListView<TRowView>
    where TRowView : MonoBehaviour
{
    private readonly List<TRowView> rows = new();
    private readonly ScrollAreaView scroll;
    private readonly ScrollAreaLayout layout;
    private readonly TRowView template;
    private readonly string namePrefix;
    private readonly Action<TRowView, int> created;
    private readonly Action<TRowView> removed;
    private int nextRowNumber;

    public IReadOnlyList<TRowView> Rows => rows;

    /// <summary>
    /// Connects an authored list to its row lifecycle callbacks.
    /// </summary>
    /// <param name="scroll">The list viewport.</param>
    /// <param name="template">The reusable row template.</param>
    /// <param name="namePrefix">The runtime row-name prefix.</param>
    /// <param name="created">Binds a new row once.</param>
    /// <param name="removed">Releases a row's subscriptions.</param>
    public ListView(
        ScrollAreaView scroll,
        TRowView template,
        string namePrefix,
        Action<TRowView, int> created = null,
        Action<TRowView> removed = null
    )
    {
        this.scroll = scroll ?? throw new ArgumentNullException(nameof(scroll));
        layout = scroll.GetComponent<ScrollAreaLayout>();
        this.template = template ?? throw new ArgumentNullException(nameof(template));
        this.namePrefix = string.IsNullOrEmpty(namePrefix) ? typeof(TRowView).Name : namePrefix;
        this.created = created;
        this.removed = removed;
    }

    /// <summary>
    /// Rebinds visible rows and hides unused instances.
    /// </summary>
    /// <typeparam name="T">The projected row data.</typeparam>
    /// <param name="items">The visible data.</param>
    /// <param name="contentHeight">The scrollable content height.</param>
    /// <param name="scrollStep">The wheel-scroll distance.</param>
    /// <param name="resetScroll">Whether to return to the top.</param>
    /// <param name="rowPitch">The distance between row origins.</param>
    /// <param name="render">Applies row-specific content and layout.</param>
    public void Render<T>(
        IReadOnlyList<T> items,
        int contentHeight,
        int scrollStep,
        bool resetScroll,
        int rowPitch,
        Action<TRowView, T, int> render
    )
    {
        items ??= Array.Empty<T>();
        SetContentLayout(contentHeight, scrollStep, resetScroll);
        RenderRows(items, 0, items.Count, new ListRowLayout(contentHeight, rowPitch), render);
    }

    /// <summary>
    /// Sizes the full scroll extent independently of the instantiated rows.
    /// </summary>
    /// <param name="contentHeight">The scrollable content height.</param>
    /// <param name="scrollStep">The wheel-scroll distance.</param>
    /// <param name="resetScroll">Whether to return to the top.</param>
    /// <param name="preserveScrollOffset">Whether to retain the top-relative scroll offset.</param>
    internal void SetContentLayout(
        int contentHeight,
        int scrollStep,
        bool resetScroll,
        bool preserveScrollOffset = false
    )
    {
        scroll.gameObject.SetActive(true);
        if (layout)
            layout.SetContentHeight(contentHeight, scrollStep, resetScroll, preserveScrollOffset);
        else
            scroll.SetContentHeight(contentHeight, scrollStep, resetScroll, preserveScrollOffset);
    }

    /// <summary>
    /// Binds one range of the data to pooled rows at their full scroll positions.
    /// </summary>
    /// <typeparam name="T">The projected row data.</typeparam>
    /// <param name="items">The complete data set.</param>
    /// <param name="firstIndex">The first source index to render.</param>
    /// <param name="count">The number of rows to render.</param>
    /// <param name="geometry">Row positions and sizes in the full list.</param>
    /// <param name="render">Applies row-specific content and layout.</param>
    /// <param name="focusedRow">The row whose controls retain input focus, if any.</param>
    /// <param name="focusedIndex">The source index for the focused row.</param>
    /// <param name="headerIndex">The pinned section header, or a negative index for an ordinary list.</param>
    /// <returns>The view bound to the pinned header, if present.</returns>
    internal TRowView RenderRows<T>(
        IReadOnlyList<T> items,
        int firstIndex,
        int count,
        ListRowLayout geometry,
        Action<TRowView, T, int> render,
        TRowView focusedRow = null,
        int focusedIndex = -1,
        int headerIndex = -1
    )
    {
        int visibleCount = count;
        int headerSlot = headerIndex - firstIndex;
        if (headerIndex >= 0 && headerSlot < 0)
            headerSlot = count++;
        int focusedSlot = focusedRow == null ? -1 : focusedIndex - firstIndex;
        if (focusedRow != null && (focusedSlot < 0 || focusedSlot >= visibleCount))
            focusedSlot = focusedIndex == headerIndex ? headerSlot : count++;
        while (rows.Count < count)
        {
            TRowView row = UnityEngine.Object.Instantiate(template, scroll.ContentRoot);
            row.name = namePrefix + nextRowNumber++;
            rows.Add(row);
            created?.Invoke(row, rows.Count - 1);
        }
        if (focusedSlot >= 0)
        {
            int previousSlot = rows.IndexOf(focusedRow);
            (rows[previousSlot], rows[focusedSlot]) = (rows[focusedSlot], rows[previousSlot]);
        }

        int width = Mathf.RoundToInt(scroll.ViewportWidth);
        for (int slot = 0; slot < count; slot++)
        {
            int index =
                slot == headerSlot ? headerIndex
                : slot == focusedSlot ? focusedIndex
                : firstIndex + slot;
            TRowView current = rows[slot];
            current.gameObject.SetActive(true);
            UILayout.SetSourceRect(
                (RectTransform)current.transform,
                0,
                geometry.Top(index),
                width,
                geometry.Height(index)
            );
            render(current, items[index], index);
        }
        HideFrom(count);
        return headerIndex >= 0 ? rows[headerSlot] : null;
    }

    /// <summary>
    /// Hides all pooled rows.
    /// </summary>
    public void Hide()
    {
        ClearFocus();
        HideFrom(0);
    }

    /// <summary>
    /// Releases subscriptions and destroys owned rows.
    /// </summary>
    public void Clear() => ClearFrom(0);

    /// <summary>
    /// Releases rows from the first changed slot, keeping earlier controls and their focus.
    /// </summary>
    /// <param name="index">The first slot to release.</param>
    public void ClearFrom(int index)
    {
        if (index < 0 || index > rows.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        ClearFocusFrom(index);
        for (int i = index; i < rows.Count; i++)
            ReleaseRow(rows[i]);
        rows.RemoveRange(index, rows.Count - index);
        if (index == 0)
            nextRowNumber = 0;
    }

    /// <summary>
    /// Clears focus only for rows at or after the first affected slot.
    /// </summary>
    /// <param name="first">The first affected slot.</param>
    private void ClearFocusFrom(int first)
    {
        TRowView focused = GetFocusedRow();
        if (focused != null && (first == 0 || rows.IndexOf(focused) >= first))
            EventSystem.current.SetSelectedGameObject(null);
    }

    /// <summary>
    /// Finds the owned row containing the focused control.
    /// </summary>
    /// <returns>The focused row, or null when focus is outside this list.</returns>
    internal TRowView GetFocusedRow()
    {
        GameObject focused = EventSystem.current?.currentSelectedGameObject;
        if (focused == null)
            return null;
        TRowView row = focused.GetComponentInParent<TRowView>(true);
        return row != null && rows.Contains(row) ? row : null;
    }

    /// <summary>
    /// Retires a focused row whose item is no longer present.
    /// </summary>
    /// <param name="row">The row still associated with the removed item.</param>
    internal void RemoveFocusedRow(TRowView row)
    {
        EventSystem.current?.SetSelectedGameObject(null);
        rows.Remove(row);
        ReleaseRow(row);
    }

    /// <summary>
    /// Clears focus only when the selected object belongs to this list.
    /// </summary>
    internal void ClearFocus()
    {
        ClearFocusFrom(0);
    }

    /// <summary>
    /// Releases one row and its input handlers before destroying it.
    /// </summary>
    /// <param name="row">The owned row to release.</param>
    private void ReleaseRow(TRowView row)
    {
        if (row == null)
            return;
        removed?.Invoke(row);
        if (Application.isPlaying)
        {
            row.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(row.gameObject);
        }
        else
            UnityEngine.Object.DestroyImmediate(row.gameObject);
    }

    /// <summary>
    /// Hides rows beyond the visible data.
    /// </summary>
    /// <param name="index">The first unused row.</param>
    private void HideFrom(int index)
    {
        for (int item = index; item < rows.Count; item++)
            rows[item].gameObject.SetActive(false);
    }
}
