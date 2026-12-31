using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Names the operations available on a recording in the editor.
/// </summary>
internal enum ContentEditorAudioAction
{
    Preview,
    Stop,
    Replace,
    Add,
    Remove,
    Restore,
    ResetList,
    RestoreOptions,
}

/// <summary>
/// Displays a group heading or one playable recording in a pooled audio list.
/// </summary>
public sealed class ContentEditorAudioRowView
    : SelectableListRowView,
        ISelectHandler,
        IDeselectHandler
{
    [SerializeField]
    private RawImage _background;

    [SerializeField]
    private TMP_Text _heading;

    [SerializeField]
    private TMP_Text _count;

    [SerializeField]
    private RectTransform _columns;

    [SerializeField]
    private Button _sortCue;

    [SerializeField]
    private Button _sortFile;

    [SerializeField]
    private Button _sortStatus;

    [SerializeField]
    private TMP_Text _playGlyph;

    [SerializeField]
    private TMP_Text _cue;

    [SerializeField]
    private HelpTooltipView _help;

    [SerializeField]
    private TMP_Text _file;

    [SerializeField]
    private TMP_Text _status;

    [SerializeField]
    private Button _play;

    [SerializeField]
    private Button _replace;

    [SerializeField]
    private Button _add;

    [SerializeField]
    private Button _remove;

    [SerializeField]
    private Button _restore;

    private Action<ContentEditorAudioClip, ContentEditorAudioAction> _request;
    private Action<string, ContentEditorAudioColumn> _sortRequested;
    private ContentEditorAudioAction _restoreAction;
    internal ContentEditorAudioClip Clip { get; private set; }
    internal bool IsHeading => _heading.gameObject.activeSelf;

    /// <summary>
    /// Releases the field and its document when the row returns to the pool.
    /// </summary>
    internal void Unbind() => Clip = null;

    /// <summary>
    /// Connects each button once, reading the current binding at click time.
    /// </summary>
    private void BindControls()
    {
        Activated += (_, _) => Preview();
        _play.onClick.AddListener(Preview);
        _sortCue.onClick.AddListener(() =>
            _sortRequested(Clip.Group, ContentEditorAudioColumn.Cue)
        );
        _sortFile.onClick.AddListener(() =>
            _sortRequested(Clip.Group, ContentEditorAudioColumn.File)
        );
        _sortStatus.onClick.AddListener(() =>
            _sortRequested(Clip.Group, ContentEditorAudioColumn.Status)
        );
        _replace.onClick.AddListener(() =>
            _request(
                Clip,
                Clip.Field.IsList && !Clip.IsSlot
                    ? ContentEditorAudioAction.Add
                    : ContentEditorAudioAction.Replace
            )
        );
        _add.onClick.AddListener(() => _request(Clip, ContentEditorAudioAction.Add));
        _remove.onClick.AddListener(() => _request(Clip, ContentEditorAudioAction.Remove));
        _restore.onClick.AddListener(() => _request(Clip, _restoreAction));
    }

    /// <summary>
    /// Routes button, double-click and keyboard activation through the same preview command.
    /// </summary>
    private void Preview()
    {
        if (!IsHeading && Clip?.FilePath != null)
            _request(Clip, ContentEditorAudioAction.Preview);
    }

    /// <summary>
    /// Measures the recording labels with this template's fonts.
    /// </summary>
    /// <param name="clips">The displayed catalog.</param>
    /// <returns>The preferred cue, file and status widths for each recording.</returns>
    internal IReadOnlyDictionary<ContentEditorAudioClip, Vector3Int> Measure(
        IEnumerable<ContentEditorAudioClip> clips
    )
    {
        Dictionary<ContentEditorAudioClip, Vector3Int> widths = new();
        int cueHeading = Mathf.CeilToInt(_cue.GetPreferredValues("Cue ▲").x);
        int fileHeading = Mathf.CeilToInt(_file.GetPreferredValues("File ▲").x);
        int statusHeading = Mathf.CeilToInt(_status.GetPreferredValues("Status ▲").x);
        foreach (ContentEditorAudioClip clip in clips)
            widths.Add(
                clip,
                new Vector3Int(
                    Mathf.Max(cueHeading, Mathf.CeilToInt(_cue.GetPreferredValues(clip.Cue).x))
                        + (string.IsNullOrEmpty(clip.CueHelp) ? 4 : 26),
                    Mathf.Max(
                        fileHeading,
                        Mathf.CeilToInt(_file.GetPreferredValues(clip.FileName).x)
                    ) + 4,
                    string.IsNullOrEmpty(clip.Status)
                        ? 0
                        : Mathf.Max(
                            statusHeading,
                            Mathf.CeilToInt(_status.GetPreferredValues(clip.Status).x)
                        ) + 4
                )
            );
        return widths;
    }

    /// <summary>
    /// Binds one group heading or clip to a reused row.
    /// </summary>
    /// <param name="index">The position in the displayed list.</param>
    /// <param name="groupSize">The filtered group size for a heading, or zero for a clip.</param>
    /// <param name="clip">The recording or the first entry in a group.</param>
    /// <param name="preview">The current preview, if any.</param>
    /// <param name="layout">The measured label and action geometry.</param>
    /// <param name="error">The validation message for this slot, if any.</param>
    /// <param name="onRequest">The workspace command handler.</param>
    /// <param name="sort">The current display order for a group heading.</param>
    /// <param name="sortRequested">The table's sort handler, omitted for inline clips.</param>
    internal void Render(
        int index,
        int groupSize,
        ContentEditorAudioClip clip,
        ContentEditorAudioClip preview,
        ContentEditorAudioRowLayout layout,
        string error,
        Action<ContentEditorAudioClip, ContentEditorAudioAction> onRequest,
        ContentEditorAudioSort sort = default,
        Action<string, ContentEditorAudioColumn> sortRequested = null
    )
    {
        if (_request == null)
            BindControls();
        _request = onRequest;
        _sortRequested = sortRequested;
        Clip = clip;
        bool header = groupSize > 0;
        ConfigureSelectableRow(index, _background);
        enabled = !header;
        _columns.gameObject.SetActive(header);
        _heading.gameObject.SetActive(header);
        _count.gameObject.SetActive(header);
        _cue.gameObject.SetActive(!header);
        _file.gameObject.SetActive(!header);
        _status.gameObject.SetActive(!header);
        _play.gameObject.SetActive(!header);
        _replace.gameObject.SetActive(!header);
        _add.gameObject.SetActive(
            header ? clip.HasListHeading && clip.IsSlot : layout.ShowAppend(clip)
        );
        _remove.gameObject.SetActive(!header && clip.CanRemove);
        bool resetList = header
            ? clip.HasListHeading && clip.ListLengthChanged
            : layout.ShowListReset(clip);
        bool restoreClip = !header && clip.CanRestore;
        _restore.gameObject.SetActive(resetList || restoreClip);
        _restoreAction =
            !resetList ? ContentEditorAudioAction.Restore
            : restoreClip ? ContentEditorAudioAction.RestoreOptions
            : ContentEditorAudioAction.ResetList;
        SetFocus(EventSystem.current?.currentSelectedGameObject == gameObject);
        if (header)
        {
            PlaceHeading(groupSize, layout.Width);
            layout.PlaceHeader(_columns, _sortCue, _sortFile, _sortStatus);
            SetColumn(_sortCue, ContentEditorAudioColumn.Cue, sort, groupSize);
            SetColumn(_sortFile, ContentEditorAudioColumn.File, sort, groupSize);
            SetColumn(_sortStatus, ContentEditorAudioColumn.Status, sort, groupSize);
            return;
        }

        _cue.text = clip.Cue;
        _help.gameObject.SetActive(!string.IsNullOrEmpty(clip.CueHelp));
        if (_help.gameObject.activeSelf)
            _help.Configure(clip.CueHelp, captionFont: _cue.font);
        SetValidationError(error);
        _file.text = clip.FileName;
        _file.fontStyle = clip.IsUnassigned ? FontStyles.Bold : FontStyles.Normal;
        _file
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                clip.IsUnassigned ? ContentEditorColorRole.Accent : ContentEditorColorRole.Muted
            );
        _file.GetComponent<HelpTooltipView>().Configure(clip.FileDetails, captionFont: _file.font);
        _status.text = clip.Status;
        _status
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                clip.Missing ? ContentEditorColorRole.Error
                : clip.Local ? ContentEditorColorRole.Success
                : ContentEditorColorRole.Muted
            );
        int height = layout.Height(clip);
        layout.PlaceColumns(
            _cue.rectTransform,
            _file.rectTransform,
            _status.rectTransform,
            height,
            clip
        );
        _play.interactable = clip.FilePath != null;
        SetPreview(preview);
        _replace.GetComponentInChildren<TMP_Text>().text =
            clip.Address == null ? "Add clip…"
            : clip.ReplacesSharedFile ? "Replace all…"
            : "Replace…";
        _replace
            .GetComponent<HelpTooltipView>()
            .Configure(clip.ReplacesSharedFile || clip.UsesDefault ? clip.FileDetails : null);
        if (_add.gameObject.activeSelf)
            SetAddCaption(true);
        if (_restore.gameObject.activeSelf)
            SetRestoreCaption("Reset list…");
        layout.PlaceActions(_play, _replace, _restore, _add, _remove, height);
    }

    /// <summary>
    /// Shows the sort direction only when there is more than one recording to order.
    /// </summary>
    /// <param name="button">The pooled heading control.</param>
    /// <param name="column">The column represented by the button.</param>
    /// <param name="sort">The selected order for this group.</param>
    /// <param name="groupSize">The number of matching recordings.</param>
    private static void SetColumn(
        Button button,
        ContentEditorAudioColumn column,
        ContentEditorAudioSort sort,
        int groupSize
    )
    {
        button.interactable = groupSize > 1;
        button.GetComponent<HelpTooltipView>().enabled = button.interactable;
        ((TMP_Text)button.targetGraphic).text = button.interactable
            ? sort.Caption(column)
            : column.ToString();
    }

    /// <summary>
    /// Keeps the group count beside its title and reserves space for track commands.
    /// </summary>
    /// <param name="groupSize">The number of matching recordings.</param>
    /// <param name="width">The available width.</param>
    private void PlaceHeading(int groupSize, int width)
    {
        _heading.text = Clip.Group;
        int preferred = Mathf.CeilToInt(_heading.GetPreferredValues(_heading.text).x) + 4;
        int right = width - 6;
        bool compact = preferred + 64 + (_restore.gameObject.activeSelf ? 240 : 118) > right;
        if (_add.gameObject.activeSelf)
        {
            int size = compact ? 36 : 118;
            SetAddCaption(compact);
            right -= size;
            UILayout.SetSourceRect((RectTransform)_add.transform, right, 2, size, 32);
        }
        if (_restore.gameObject.activeSelf)
        {
            int size = compact ? 78 : 122;
            SetRestoreCaption(
                compact ? "Reset…"
                : Clip.IsTrack ? "Reset tracks…"
                : "Reset list…"
            );
            right -= size;
            UILayout.SetSourceRect((RectTransform)_restore.transform, right, 2, size, 32);
        }
        int titleWidth = Mathf.Min(preferred, Mathf.Max(1, right - 64));
        UILayout.SetSourceRect(
            _heading.rectTransform,
            14,
            0,
            titleWidth,
            ContentEditorAudioRowLayout.TitleHeight
        );
        _count.text = groupSize.ToString();
        UILayout.SetSourceRect(
            _count.rectTransform,
            titleWidth + 21,
            0,
            42,
            ContentEditorAudioRowLayout.TitleHeight
        );
    }

    /// <summary>
    /// Switches the append button between its full and compact captions.
    /// </summary>
    /// <param name="compact">Whether only the add symbol fits in the command slot.</param>
    private void SetAddCaption(bool compact)
    {
        TMP_Text label = _add.GetComponentInChildren<TMP_Text>();
        label.fontSize = compact ? 21 : 15;
        label.text =
            compact ? "+"
            : Clip.IsTrack ? "+ Add track…"
            : "+ Add clip…";
        _add.GetComponent<HelpTooltipView>()
            .Configure(Clip.IsTrack ? "Add a track to this playlist." : "Add a clip to this list.");
    }

    /// <summary>
    /// Describes whether the action affects one recording or the entire assignment list.
    /// </summary>
    /// <param name="listCaption">The list reset label for this kind of row and width.</param>
    private void SetRestoreCaption(string listCaption)
    {
        (string caption, string help) = _restoreAction switch
        {
            ContentEditorAudioAction.ResetList => (
                listCaption,
                "The list length changed. Reset the entire list to its inherited assignments."
            ),
            ContentEditorAudioAction.RestoreOptions => (
                "Restore…",
                "Restore this recording or reset the entire list."
            ),
            _ when Clip.RestoresSharedFile => ("Restore…", Clip.FileDetails),
            _ when Clip.InheritedValue == null => (
                "Restore",
                "Remove the local file and use the next available recording. You can undo this change."
            ),
            _ => ("Restore", "Restore the inherited clip. Undo brings back your change."),
        };
        _restore.GetComponentInChildren<TMP_Text>().text = caption;
        _restore.GetComponent<HelpTooltipView>().Configure(help);
    }

    /// <summary>
    /// Displays keyboard focus using the editor's selection color.
    /// </summary>
    /// <param name="eventData">The selection event.</param>
    public void OnSelect(BaseEventData eventData) => SetFocus(true);

    /// <summary>
    /// Returns the row to its normal background when focus moves away.
    /// </summary>
    /// <param name="eventData">The deselection event.</param>
    public void OnDeselect(BaseEventData eventData) => SetFocus(false);

    /// <summary>
    /// Reapplies the appropriate background after pooling or a focus change.
    /// </summary>
    /// <param name="focused">Whether this row has input focus.</param>
    private void SetFocus(bool focused) =>
        _background
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                IsHeading ? ContentEditorColorRole.Background
                : focused ? ContentEditorColorRole.Selection
                : ContentEditorColorRole.Panel
            );

    /// <summary>
    /// Applies a validation message or restores the recording's cue and normal color.
    /// </summary>
    /// <param name="error">The current error, or null to clear it.</param>
    internal void SetValidationError(string error)
    {
        bool invalid = !string.IsNullOrWhiteSpace(error);
        _cue.GetComponent<ContentEditorColorBinding>()
            .SetRole(invalid ? ContentEditorColorRole.Error : ContentEditorColorRole.Text);
        _cue.GetComponent<HelpTooltipView>()
            .Configure(invalid ? error : _cue.text, captionFont: _cue.font);
    }

    /// <summary>
    /// Updates the active transport without changing scroll position.
    /// </summary>
    /// <param name="preview">The requested recording, or null after playback stops.</param>
    internal void SetPreview(ContentEditorAudioClip preview)
    {
        if (!_play.gameObject.activeSelf)
            return;
        bool playing = Clip.SameSlot(preview);
        _playGlyph.text = playing ? "■" : "▲";
        _playGlyph.rectTransform.localRotation = playing
            ? Quaternion.identity
            : Quaternion.Euler(0, 0, -90);
        _playGlyph.rectTransform.anchoredPosition = playing ? Vector2.zero : Vector2.right;
        _play.GetComponent<HelpTooltipView>().Configure(playing ? "Stop preview" : "Play preview");
    }
}
