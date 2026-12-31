using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// Identifies a visible column in one audio table.
/// </summary>
internal enum ContentEditorAudioColumn
{
    None,
    Cue,
    File,
    Status,
}

/// <summary>
/// Orders a single group for display. The catalog retains its authored order and slot identities.
/// </summary>
internal readonly struct ContentEditorAudioSort
{
    private readonly ContentEditorAudioColumn _column;
    private readonly bool _descending;

    /// <summary>
    /// Records the active column and its direction.
    /// </summary>
    /// <param name="column">The selected column.</param>
    /// <param name="descending">Whether larger values appear first.</param>
    private ContentEditorAudioSort(ContentEditorAudioColumn column, bool descending)
    {
        _column = column;
        _descending = descending;
    }

    /// <summary>
    /// Starts a new column in ascending order and restores authored order after descending.
    /// </summary>
    /// <param name="column">The clicked column.</param>
    /// <returns>The new display order.</returns>
    internal ContentEditorAudioSort Next(ContentEditorAudioColumn column) =>
        column == _column && _descending ? default : new(column, column == _column);

    /// <summary>
    /// Labels a column with its current direction or the option to sort.
    /// </summary>
    /// <param name="column">The column being drawn.</param>
    /// <returns>The visible caption and direction indicator.</returns>
    internal string Caption(ContentEditorAudioColumn column) =>
        column
        + (
            column != _column ? " ↕"
            : _descending ? " ▼"
            : " ▲"
        );

    /// <summary>
    /// Sorts only the filtered recordings in this group. Equal keys retain authored order.
    /// </summary>
    /// <param name="clips">The matching recordings in catalog order.</param>
    /// <returns>The same slots in display order.</returns>
    internal IEnumerable<ContentEditorAudioClip> Order(IEnumerable<ContentEditorAudioClip> clips)
    {
        if (_column == ContentEditorAudioColumn.None)
            return clips;
        Func<ContentEditorAudioClip, string> key = _column switch
        {
            ContentEditorAudioColumn.File => clip => clip.FileName,
            ContentEditorAudioColumn.Status => clip => clip.Status,
            _ => clip => clip.CueName,
        };
        IOrderedEnumerable<ContentEditorAudioClip> ordered = _descending
            ? clips.OrderByDescending(key, StringComparer.OrdinalIgnoreCase)
            : clips.OrderBy(key, StringComparer.OrdinalIgnoreCase);
        if (_column != ContentEditorAudioColumn.Cue)
            return ordered;
        return _descending
            ? ordered.ThenByDescending(clip => clip.Index)
            : ordered.ThenBy(clip => clip.Index);
    }
}
