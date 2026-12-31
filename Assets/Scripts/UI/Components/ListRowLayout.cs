using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Maps list indices to content coordinates. Uniform rows need no index. For mixed heights,
/// the final entry in the offsets array marks the end of the last row.
/// </summary>
internal readonly struct ListRowLayout
{
    private readonly int _pitch;
    private readonly int[] _offsets;
    private readonly List<int> _headers;
    private readonly int _tallestItem;

    internal int ContentHeight { get; }

    /// <summary>
    /// Describes a list with a fixed distance between row origins.
    /// </summary>
    /// <param name="contentHeight">The full height including any trailing padding.</param>
    /// <param name="pitch">The distance between successive row origins.</param>
    internal ListRowLayout(int contentHeight, int pitch)
    {
        _pitch = pitch;
        _offsets = null;
        _headers = null;
        _tallestItem = pitch;
        ContentHeight = contentHeight;
    }

    /// <summary>
    /// Measures each row once so scrolling and navigation can find rows by binary search.
    /// </summary>
    /// <param name="count">The number of rows.</param>
    /// <param name="height">Returns the positive height at a given index.</param>
    /// <param name="isHeader">Optionally identifies rows that start a section.</param>
    internal ListRowLayout(int count, Func<int, int> height, Func<int, bool> isHeader = null)
    {
        _pitch = 0;
        _headers = isHeader == null ? null : new List<int>();
        _tallestItem = 0;
        _offsets = new int[count + 1];
        for (int index = 0; index < count; index++)
        {
            int size = height(index);
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(height));
            _offsets[index + 1] = _offsets[index] + size;
            if (_headers != null)
            {
                if (isHeader(index))
                    _headers.Add(index);
                else
                    _tallestItem = Math.Max(_tallestItem, size);
            }
        }
        ContentHeight = _offsets[count];
    }

    /// <summary>
    /// Locates a row from the top of the list.
    /// </summary>
    /// <param name="index">The row index.</param>
    /// <returns>The row's top edge.</returns>
    internal int Top(int index) => _offsets == null ? index * _pitch : _offsets[index];

    /// <summary>
    /// Gets the vertical space occupied by a row.
    /// </summary>
    /// <param name="index">The row index.</param>
    /// <returns>The distance to the next row.</returns>
    internal int Height(int index) => Top(index + 1) - Top(index);

    /// <summary>
    /// Finds the header for a row and the last position before the next section pushes it away.
    /// Short viewports leave the header in the flow so a complete item can remain visible.
    /// </summary>
    /// <param name="index">A row in the measured list.</param>
    /// <param name="viewportHeight">The visible height in content coordinates.</param>
    /// <returns>The header index and its maximum offset, or a negative index if unpinned.</returns>
    internal (int Index, int LastTop) HeaderAt(int index, float viewportHeight)
    {
        if (_headers == null || _headers.Count == 0)
            return (-1, 0);
        int section = _headers.BinarySearch(index);
        if (section < 0)
            section = ~section - 1;
        if (section < 0)
            return (-1, 0);

        int header = _headers[section];
        int height = Height(header);
        if (height + _tallestItem > viewportHeight)
            return (-1, 0);
        int end = section + 1 < _headers.Count ? Top(_headers[section + 1]) : ContentHeight;
        return (header, end - height);
    }

    /// <summary>
    /// Finds the row containing a content coordinate.
    /// </summary>
    /// <param name="offset">The vertical offset from the top of the list.</param>
    /// <returns>The row index, or the row count at the end of a measured list.</returns>
    internal int IndexAt(float offset)
    {
        if (_offsets == null)
            return Mathf.FloorToInt(offset / _pitch);
        int index = Array.BinarySearch(_offsets, Mathf.FloorToInt(offset));
        return index >= 0 ? index : ~index - 1;
    }
}
