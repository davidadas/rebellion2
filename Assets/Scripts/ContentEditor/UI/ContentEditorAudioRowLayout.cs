using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Measures one audio catalog and fits its visible columns and commands to the inspector.
/// The same geometry positions the group headers, pooled rows and inline weapon sounds.
/// </summary>
internal sealed class ContentEditorAudioRowLayout
{
    internal const int TitleHeight = 36;
    private const int _columnHeight = 32;
    internal const int HeaderHeight = TitleHeight + _columnHeight;
    private const int _left = 56;
    private const int _gap = 10;
    private const int _replaceWidth = 94;
    private const int _iconWidth = 36;
    private readonly IReadOnlyDictionary<ContentEditorAudioClip, Vector3Int> _widths;
    private readonly Dictionary<ContentPackEditorField, ContentEditorAudioClip> _appendRows = new();
    private readonly Dictionary<ContentPackEditorField, ContentEditorAudioClip> _resetRows = new();
    private readonly int _cueWidth;
    private readonly int _statusWidth;
    private readonly int _actionsWidth;
    private readonly int _restoreWidth;
    private readonly bool _actionsBelow;
    private readonly bool _statusAboveActions;

    internal int Width { get; }
    internal int ScrollStep =>
        ShowColumns ? 54
        : _actionsBelow ? 88
        : 60;
    private bool ShowColumns { get; }

    /// <summary>
    /// Keeps the cue and filename on separate lines until both can fit side by side.
    /// Moves controls below the text when they would crowd either line.
    /// </summary>
    /// <param name="width">The available row width.</param>
    /// <param name="visible">The entries remaining after filtering.</param>
    /// <param name="widths">The measurements for the same catalog as the rows.</param>
    internal ContentEditorAudioRowLayout(
        int width,
        IEnumerable<ContentEditorAudioClip> visible,
        IReadOnlyDictionary<ContentEditorAudioClip, Vector3Int> widths
    )
    {
        _widths = widths;
        Width = width;
        Vector3Int columns = Vector3Int.zero;
        bool remove = false;
        _restoreWidth = 0;
        foreach (ContentEditorAudioClip clip in visible)
        {
            columns = Vector3Int.Max(columns, _widths[clip]);
            // A group can contain several lists. Offer each command once per visible list.
            if (clip.CanAppend)
                _appendRows.TryAdd(clip.Field, clip);
            remove |= clip.CanRemove;
            if (clip.CanRestore || clip.CanResetList)
                _restoreWidth = Mathf.Max(
                    _restoreWidth,
                    clip.RestoresSharedFile || clip.CanResetList ? 96 : 78
                );
            if (clip.CanResetList)
            {
                // Prefer a free button so file and list actions stay separate when possible.
                if (
                    !_resetRows.TryGetValue(clip.Field, out ContentEditorAudioClip current)
                    || current.CanRestore && !clip.CanRestore
                )
                    _resetRows[clip.Field] = clip;
            }
        }

        _cueWidth = columns.x;
        _statusWidth = columns.z;
        _actionsWidth =
            _replaceWidth
            + 8
            + (_restoreWidth > 0 ? _restoreWidth + 4 : 0)
            + (_appendRows.Count > 0 ? _iconWidth : 0)
            + (remove ? _iconWidth : 0);
        int textWidth = width - _left - _actionsWidth - _statusWidth - 2 * _gap;
        ShowColumns = textWidth >= _cueWidth + _gap + columns.y;
        _actionsBelow = textWidth < Mathf.Max(_cueWidth, columns.y);
        _statusAboveActions = _statusWidth > 0 && _actionsWidth + _statusWidth + 2 * _gap > width;
        if (_statusAboveActions && _restoreWidth > 0)
            _actionsWidth -= _restoreWidth + 4;
    }

    /// <summary>
    /// Identifies the visible variant that offers Add for its cue.
    /// </summary>
    /// <param name="clip">The row being bound.</param>
    /// <returns>Whether to show the append command on this row.</returns>
    internal bool ShowAppend(ContentEditorAudioClip clip) =>
        _appendRows.GetValueOrDefault(clip.Field) == clip;

    /// <summary>
    /// Identifies the visible variant that offers a full list reset.
    /// </summary>
    /// <param name="clip">The row being bound.</param>
    /// <returns>Whether to show the list reset command on this row.</returns>
    internal bool ShowListReset(ContentEditorAudioClip clip) =>
        _resetRows.GetValueOrDefault(clip.Field) == clip;

    /// <summary>
    /// Gives an extra line only to the individual labels that need it at this width.
    /// </summary>
    /// <param name="clip">The measured recording.</param>
    /// <returns>The label heights in the stacked layout.</returns>
    private (int Cue, int File) LabelHeights(ContentEditorAudioClip clip)
    {
        int available = Width - _left - _gap;
        Vector3Int measured = _widths[clip];
        return (measured.x > available ? 42 : 22, measured.y > available ? 40 : 22);
    }

    /// <summary>
    /// Gets the space needed for one clip and its visible actions.
    /// </summary>
    /// <param name="clip">The measured recording.</param>
    /// <returns>The height consumed by the row in the inspector.</returns>
    internal int Height(ContentEditorAudioClip clip)
    {
        if (!_actionsBelow)
            return ScrollStep;
        (int cue, int file) = LabelHeights(clip);
        return cue + file + 44 + (_statusAboveActions ? 36 : 0);
    }

    /// <summary>
    /// Aligns sort controls with the recordings, or distributes them across a compact strip
    /// when the cue and filename are stacked.
    /// </summary>
    /// <param name="columns">The strip below the group title.</param>
    /// <param name="cue">The cue sort control.</param>
    /// <param name="file">The filename sort control.</param>
    /// <param name="status">The status sort control.</param>
    internal void PlaceHeader(RectTransform columns, Button cue, Button file, Button status)
    {
        UILayout.SetSourceRect(columns, 0, TitleHeight, Width, _columnHeight);
        PlaceColumns(
            (RectTransform)cue.transform,
            (RectTransform)file.transform,
            (RectTransform)status.transform,
            _columnHeight,
            null
        );
    }

    /// <summary>
    /// Positions the recording values and the corresponding column headings.
    /// </summary>
    /// <param name="cue">The recording's purpose.</param>
    /// <param name="file">The filename.</param>
    /// <param name="status">The change, sharing or error status.</param>
    /// <param name="height">The row or header height.</param>
    /// <param name="clip">The recording, or null for a column heading.</param>
    internal void PlaceColumns(
        RectTransform cue,
        RectTransform file,
        RectTransform status,
        int height,
        ContentEditorAudioClip clip
    )
    {
        status.gameObject.SetActive(_statusWidth != 0);
        if (clip == null && !ShowColumns)
        {
            int width = (Width - 2 * _gap) / (_statusWidth > 0 ? 3 : 2);
            UILayout.SetSourceRect(cue, _gap, 0, width, height);
            UILayout.SetSourceRect(file, _gap + width, 0, width, height);
            UILayout.SetSourceRect(status, _gap + 2 * width, 0, width, height);
            return;
        }
        int statusX = Width - _actionsWidth - _gap - _statusWidth;
        if (ShowColumns)
        {
            int fileX = _left + _cueWidth + _gap;
            UILayout.SetSourceRect(cue, _left, 0, _cueWidth, height);
            UILayout.SetSourceRect(file, fileX, 0, statusX - _gap - fileX, height);
        }
        else
        {
            int width = (_actionsBelow ? Width : statusX) - _gap - _left;
            (int cueHeight, int fileHeight) = LabelHeights(clip);
            UILayout.SetSourceRect(cue, _left, 5, width, cueHeight);
            UILayout.SetSourceRect(file, _left, 5 + cueHeight, width, fileHeight);
        }
        if (_actionsBelow)
        {
            int left = _statusAboveActions || statusX < _left ? _gap : _left;
            UILayout.SetSourceRect(
                status,
                left,
                height - (_statusAboveActions ? 72 : 36),
                _statusWidth,
                32
            );
        }
        else
            UILayout.SetSourceRect(status, statusX, 0, _statusWidth, height);
    }

    /// <summary>
    /// Aligns the action columns while leaving the preview beside the cue.
    /// </summary>
    /// <param name="play">The preview transport.</param>
    /// <param name="replace">The recording picker.</param>
    /// <param name="restore">The inherited assignment action.</param>
    /// <param name="add">The optional append command.</param>
    /// <param name="remove">The optional removal command.</param>
    /// <param name="height">The height of this clip's row.</param>
    internal void PlaceActions(
        Button play,
        Button replace,
        Button restore,
        Button add,
        Button remove,
        int height
    )
    {
        int y = _actionsBelow ? height - 36 : (height - 32) / 2;
        int x = Width - _actionsWidth;
        UILayout.SetSourceRect(
            (RectTransform)play.transform,
            10,
            _actionsBelow ? 9 : (height - 34) / 2,
            34,
            34
        );
        UILayout.SetSourceRect((RectTransform)replace.transform, x, y, _replaceWidth, 32);
        if (restore.gameObject.activeSelf)
            UILayout.SetSourceRect(
                (RectTransform)restore.transform,
                _statusAboveActions ? Width - _restoreWidth - 4 : x + _replaceWidth + 4,
                _statusAboveActions ? y - 36 : y,
                _restoreWidth,
                32
            );
        if (remove.gameObject.activeSelf)
            UILayout.SetSourceRect(
                (RectTransform)remove.transform,
                Width - _iconWidth - 4,
                y,
                32,
                32
            );
        if (add.gameObject.activeSelf)
            UILayout.SetSourceRect(
                (RectTransform)add.transform,
                Width - (remove.gameObject.activeSelf ? 2 : 1) * _iconWidth - 4,
                y,
                32,
                32
            );
    }
}
