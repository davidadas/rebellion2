using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

/// <summary>
/// Presents the inspector's audio library with a fixed toolbar and pooled, searchable rows.
/// </summary>
public sealed class ContentEditorAudioView : MonoBehaviour
{
    [SerializeField]
    private ScrollAreaLayout _scroll;

    [SerializeField]
    private ContentEditorAudioRowView _template;

    [SerializeField]
    private TMP_InputField _search;

    [SerializeField]
    private MenuDropdown _group;

    [SerializeField]
    private UICheckboxView _local;

    [SerializeField]
    private TMP_Text _localLabel;

    [SerializeField]
    private TMP_Text _empty;

    private SelectableListView<
        ContentEditorAudioRowView,
        (int GroupSize, ContentEditorAudioClip Clip)
    > _list;
    private IReadOnlyList<ContentEditorAudioClip> _clips;
    private readonly List<ContentEditorAudioRowView> _inlineRows = new();
    private readonly Dictionary<string, ContentEditorAudioSort> _sorts = new(
        StringComparer.Ordinal
    );
    private ContentEditorAudioClip _preview;
    private (string Folder, string Page) _selection;
    private ContentEditorAudioCatalog _catalog;
    private int _nextInlineRow;
    private IReadOnlyDictionary<ContentEditorAudioClip, Vector3Int> _widths;
    private int _groupMinimum;
    private RectTransform _scope;
    private string _changeFilter;
    private ContentEditorAudioClip _invalidClip;
    private string _validationError;
    internal bool HasOpenChoice => _group.IsExpanded;
    internal IEnumerable<ContentPackEditorField> InlineFields =>
        _inlineRows.Take(_nextInlineRow).Select(row => row.Clip.Field).Distinct();

    internal event Action<ContentEditorAudioClip, ContentEditorAudioAction> Requested;

    internal IReadOnlyList<ContentPackEditorField> Fields { get; private set; } =
        Array.Empty<ContentPackEditorField>();

    /// <summary>
    /// Binds the shared list and filters on first use.
    /// </summary>
    private void BindControls()
    {
        if (_list != null)
            return;
        _list = new(_scroll.ScrollArea, _template, "AudioRow", null, null, viewportOnly: true);
        _search.onValueChanged.AddListener(_ => Filter(true));
        _group.onValueChanged.AddListener(_ => Filter(true));
        _local.ValueChanged += _ => Filter(true);
    }

    /// <summary>
    /// Rebuilds recordings on selection or project changes and preserves the current filters on edits.
    /// </summary>
    /// <param name="project">The open project.</param>
    /// <param name="key">The selected page and tab.</param>
    /// <param name="fields">The audio members of the selected tab.</param>
    /// <param name="rebind">Whether the underlying documents have changed.</param>
    /// <param name="scope">The shared theme picker for screen audio, or null on a single record.</param>
    internal void Render(
        ContentPackEditorProject project,
        string key,
        IReadOnlyList<ContentPackEditorField> fields,
        bool rebind,
        RectTransform scope = null
    )
    {
        _scope = scope;
        gameObject.SetActive(true);
        BindControls();
        if (_group.IsExpanded)
            _group.Hide();
        bool reset = _selection != (project.ProjectRootPath, key);
        bool changedOwner =
            scope != null
            && Fields.FirstOrDefault()?.Record.Key != fields.FirstOrDefault()?.Record.Key;
        if (reset || changedOwner || rebind || _clips == null)
        {
            string previous =
                reset || _group.options.Count == 0 ? null : _group.options[_group.value].text;
            if (reset)
            {
                _search.SetTextWithoutNotify(string.Empty);
                _local.SetIsCheckedWithoutNotify(false);
                _sorts.Clear();
            }
            _selection = (project.ProjectRootPath, key);
            Fields = fields;
            _catalog = new ContentEditorAudioCatalog(project);
            _clips = _catalog.GetClips(fields);
            _widths = _template.Measure(_clips);
            _changeFilter = project.Mod == null ? "In this pack" : "In this mod";
            _local.GetComponent<HelpTooltipView>().Configure(_changeFilter);
            bool playlists = _clips.Any(clip => clip.IsTrack);
            bool voices =
                fields.Count > 0
                && ContentEditorAudioCatalog.Section(fields[0]) == ContentEditorAudioCatalog.Voices;
            List<TMP_Dropdown.OptionData> options = _clips
                .Select(clip => clip.Group)
                .Distinct()
                .Prepend(
                    playlists ? "All music"
                    : voices ? "All voice lines"
                    : "All sound effects"
                )
                .Select(name => new TMP_Dropdown.OptionData(name))
                .ToList();
            _group.SetOptions(options);
            _groupMinimum =
                Mathf.CeilToInt(
                    options.Max(option => _group.captionText.GetPreferredValues(option.text).x)
                ) + 56;
            int previousIndex = options.FindIndex(option => option.text == previous);
            bool chooseGroup = playlists || fields.Any(field => field.IsTacticalCue) && !voices;
            _group.SetValueWithoutNotify(
                previousIndex >= 0 ? previousIndex
                : chooseGroup && options.Count > 2 ? 1
                : 0
            );
            _group.RefreshShownValue();
            _group.gameObject.SetActive(options.Count > 2);
        }
        Filter(reset || changedOwner);
    }

    /// <summary>
    /// Fits filters above the scrolling area.
    /// </summary>
    /// <param name="layout">The geometry for the currently filtered catalog.</param>
    private void PlaceToolbar(ContentEditorAudioRowLayout layout)
    {
        int width = layout.Width;
        int scopeWidth = Mathf.Min(244, width);
        const int gap = 10;
        int left = _scope != null ? scopeWidth + gap : 0;
        int filterWidth = Mathf.CeilToInt(_localLabel.GetPreferredValues(_changeFilter).x) + 38;
        _localLabel.text = width - left < filterWidth ? "Local" : _changeFilter;
        int localWidth = Mathf.CeilToInt(_localLabel.GetPreferredValues(_localLabel.text).x) + 38;
        int right = width - localWidth;
        bool hasGroups = _group.gameObject.activeSelf;
        TMP_Text placeholder = (TMP_Text)_search.placeholder;
        string prompt = _group.value == 0 ? "Search by cue or filename" : "Search this group";
        int searchMinimum = Mathf.CeilToInt(placeholder.GetPreferredValues(prompt).x) + 24;
        bool stacked = right - gap - left < searchMinimum + (hasGroups ? _groupMinimum + gap : 0);
        bool filterWithSearch = left > right;
        int y = stacked ? 54 : 8;
        if (_scope != null)
            UILayout.SetSourceRect(_scope, 0, 8, scopeWidth, 36);
        int x = stacked ? 0 : left;
        int end = stacked && !filterWithSearch ? width : right - gap;
        if (hasGroups)
        {
            int groupWidth = filterWithSearch
                ? width
                : Mathf.Min(_groupMinimum, end - x - gap - 100);
            UILayout.SetSourceRect((RectTransform)_group.transform, x, y, groupWidth, 36);
            if (filterWithSearch)
                y += 46;
            else
                x += groupWidth + gap;
        }
        UILayout.SetSourceRect(
            (RectTransform)_local.transform,
            right,
            filterWithSearch ? y + 6 : 14,
            localWidth,
            24
        );
        UILayout.SetSourceRect(_localLabel.rectTransform, 34, 0, localWidth - 34, 24);
        int searchWidth = Mathf.Min(480, end - x);
        placeholder.text = searchWidth < searchMinimum ? "Search…" : prompt;
        UILayout.SetSourceRect((RectTransform)_search.transform, x, y, searchWidth, 36);
        int top = y + 46;
        UILayout.SetSourceRect(_empty.rectTransform, 12, top + 12, Mathf.Max(1, width - 24), 50);
        _scroll.SetViewportInset(new Vector2(0, top));
    }

    /// <summary>
    /// Captures the same filters for the list and the section reset warning.
    /// </summary>
    /// <returns>A predicate matching the current search, group and change filter.</returns>
    private Func<ContentEditorAudioClip, bool> ClipFilter()
    {
        string term = ContentEditorAudioClip.NormalizeSearch(_search.text);
        string category = _group.value > 0 ? _group.options[_group.value].text : null;
        bool local = _local.IsChecked;
        return clip =>
            (!local || clip.Local)
            && (category == null || clip.Group == category)
            && clip.Matches(term);
    }

    /// <summary>
    /// Changes the order of one table while keeping the current scroll position.
    /// </summary>
    /// <param name="group">The table whose header was clicked.</param>
    /// <param name="column">The column to sort.</param>
    private void Sort(string group, ContentEditorAudioColumn column)
    {
        _sorts[group] = _sorts.GetValueOrDefault(group).Next(column);
        Filter(false);
    }

    /// <summary>
    /// Filters the catalog before grouping so counts and action widths describe the visible clips.
    /// </summary>
    /// <param name="reset">Whether the filter changed and scrolling should return to the top.</param>
    /// <param name="focus">A clip to bring into view during validation.</param>
    private void Filter(bool reset, ContentEditorAudioClip focus = null)
    {
        if (_clips == null || !gameObject.activeSelf)
            return;
        ContentEditorAudioClip[] visible = _clips.Where(ClipFilter()).ToArray();
        List<(int GroupSize, ContentEditorAudioClip Clip)> rows = new();
        foreach (
            IGrouping<string, ContentEditorAudioClip> bucket in visible.GroupBy(clip => clip.Group)
        )
        {
            rows.Add((bucket.Count(), bucket.First()));
            foreach (
                ContentEditorAudioClip clip in _sorts.GetValueOrDefault(bucket.Key).Order(bucket)
            )
                rows.Add((0, clip));
        }
        _empty.gameObject.SetActive(visible.Length == 0);
        if (_preview != null && !visible.Any(clip => clip.SameSlot(_preview)))
            Request(_preview, ContentEditorAudioAction.Stop);
        int width = Mathf.RoundToInt(_scroll.AvailableWidth);
        // Updating the inset can redraw the previous viewport before the list receives its
        // next data. Each render callback must retain the layout measured for its own rows.
        ContentEditorAudioRowLayout layout = new(width, visible, _widths);
        PlaceToolbar(layout);
        _list.Render(
            rows,
            layout.ScrollStep,
            reset,
            data =>
                data.GroupSize > 0
                    ? ContentEditorAudioRowLayout.HeaderHeight
                    : layout.Height(data.Clip),
            (row, data, index) =>
                row.Render(
                    index,
                    data.GroupSize,
                    data.Clip,
                    _preview,
                    layout,
                    ErrorFor(data.Clip),
                    Request,
                    data.GroupSize > 0 ? _sorts.GetValueOrDefault(data.Clip.Group) : default,
                    Sort
                ),
            focus == null ? null : (data, _) => data.GroupSize == 0 && data.Clip == focus,
            isHeader: data => data.GroupSize > 0
        );
    }

    /// <summary>
    /// Counts edited settings that would be reset despite being partly or entirely filtered out.
    /// A list is a single setting, including when several of its slots have changed.
    /// </summary>
    /// <param name="fields">The section assignments that will be restored.</param>
    /// <returns>The number of affected settings with hidden changes.</returns>
    internal int CountHiddenChanges(IReadOnlyList<ContentPackEditorField> fields)
    {
        if (
            _clips == null
            || !gameObject.activeSelf
            || string.IsNullOrWhiteSpace(_search.text) && _group.value == 0 && !_local.IsChecked
        )
            return 0;

        Func<ContentEditorAudioClip, bool> matches = ClipFilter();
        HashSet<ContentPackEditorField> shown = new();
        HashSet<ContentPackEditorField> hidden = new();
        foreach (ContentEditorAudioClip clip in _clips)
        {
            if (clip.IsSlot && !clip.ListLengthChanged && clip.InheritedValue == null)
                continue;
            if (matches(clip))
                shown.Add(clip.Field);
            else
                hidden.Add(clip.Field);
        }
        return fields.Count(field => hidden.Contains(field) || !shown.Contains(field));
    }

    /// <summary>
    /// Gets a validation message for a clip independently of its current pooled view.
    /// </summary>
    /// <param name="clip">The assignment being rendered.</param>
    /// <returns>The current error for this slot, if any.</returns>
    private string ErrorFor(ContentEditorAudioClip clip) =>
        clip.SameSlot(_invalidClip) ? _validationError : null;

    /// <summary>
    /// Clears the current recording error when its validation result is dismissed or replaced.
    /// </summary>
    internal void ClearValidationError()
    {
        if (_invalidClip == null)
            return;
        IReadOnlyList<ContentEditorAudioRowView> rows = _clips == null ? _inlineRows : _list.Rows;
        foreach (ContentEditorAudioRowView row in rows)
            if (row.gameObject.activeSelf && !row.IsHeading && row.Clip.SameSlot(_invalidClip))
                row.SetValidationError(null);
        _invalidClip = null;
        _validationError = null;
    }

    /// <summary>
    /// Reveals a reported or edited clip even when the current filters would hide it.
    /// Edits keep the current viewport when the target is already visible.
    /// </summary>
    /// <param name="field">The reported assignment.</param>
    /// <param name="error">The validation message for this slot.</param>
    /// <param name="slot">The edited list slot, or null to locate the reported issue.</param>
    /// <param name="address">The specific recording within a list or directory, if known.</param>
    /// <returns>Whether the corresponding recording could be focused.</returns>
    internal bool Reveal(
        ContentPackEditorField field,
        string error,
        int? slot = null,
        string address = null
    )
    {
        IReadOnlyList<ContentEditorAudioClip> choices =
            _clips ?? _inlineRows.Take(_nextInlineRow).Select(row => row.Clip).ToArray();
        // The catalog shows a directory entry only once, even when a named cue
        // references the same file through an explicit or extensionless path.
        ContentEditorAudioClip target;
        if (
            field.IsMediaDirectory
            && address != null
            && _catalog?.FindRecording(address, field) is string file
        )
            target = choices.FirstOrDefault(clip =>
                ContentEditorAudioFiles.SameRecording(file, clip.FilePath)
            );
        else
        {
            ContentEditorAudioClip[] matches = choices
                .Where(clip =>
                    clip.SameAssignment(field)
                    || field.IsMediaDirectory && clip.Field.MediaRoot == field.Value
                )
                .ToArray();
            target =
                slot.HasValue || address != null
                    ? matches.FirstOrDefault(clip =>
                        (!slot.HasValue || clip.Index == slot)
                        && (address == null || clip.Address == address)
                    )
                    : matches.FirstOrDefault(clip => clip.Missing)
                        ?? matches.FirstOrDefault(clip => clip.IsUnassigned)
                        ?? matches.FirstOrDefault();
        }
        if (target == null)
            return false;
        ClearValidationError();
        if (!string.IsNullOrWhiteSpace(error))
        {
            _invalidClip = target;
            _validationError = error;
        }
        if (_clips != null)
        {
            if (!target.Matches(ContentEditorAudioClip.NormalizeSearch(_search.text)))
                _search.SetTextWithoutNotify(string.Empty);
            if (_group.gameObject.activeSelf && _group.value != 0)
            {
                _group.SetValueWithoutNotify(
                    _group.options.FindIndex(option => option.text == target.Group)
                );
                _group.RefreshShownValue();
            }
            if (!target.Local)
                _local.SetIsCheckedWithoutNotify(false);
            Filter(reset: !slot.HasValue, focus: target);
        }
        ContentEditorAudioRowView row = (_clips == null ? _inlineRows : _list.Rows).FirstOrDefault(
            item => item.Clip == target && !item.IsHeading && item.gameObject.activeSelf
        );
        if (row == null)
            return false;
        if (_clips == null)
        {
            RectTransform rect = (RectTransform)row.transform;
            if (slot.HasValue)
                _scroll.ScrollArea.RevealContentRect(-rect.anchoredPosition.y, rect.rect.height);
            else
                _scroll.ScrollArea.AlignContentTop(-rect.anchoredPosition.y);
        }
        row.FocusForNavigation();
        if (_clips == null)
            row.SetValidationError(ErrorFor(target));
        return true;
    }

    /// <summary>
    /// Presents a short weapon-sound list inside the current inspector card.
    /// </summary>
    /// <param name="project">The open project.</param>
    /// <param name="field">A firing or impact sound list.</param>
    /// <param name="x">The left edge of the row.</param>
    /// <param name="y">The top of the list.</param>
    /// <param name="width">The available row width.</param>
    /// <returns>The height consumed by all variants.</returns>
    internal int PlaceInline(
        ContentPackEditorProject project,
        ContentPackEditorField field,
        float x,
        float y,
        float width
    )
    {
        _catalog ??= new ContentEditorAudioCatalog(project);
        int height = 0;
        ContentEditorAudioClip[] entries = _catalog.GetFieldClips(field).ToArray();
        ContentEditorAudioRowLayout inlineLayout = new(
            Mathf.RoundToInt(width),
            entries,
            _template.Measure(entries)
        );
        foreach (ContentEditorAudioClip clip in entries)
        {
            int pitch = inlineLayout.Height(clip);
            if (_nextInlineRow == _inlineRows.Count)
                _inlineRows.Add(Instantiate(_template, _scroll.ScrollArea.ContentRoot));
            ContentEditorAudioRowView row = _inlineRows[_nextInlineRow++];
            row.gameObject.SetActive(true);
            row.transform.SetAsLastSibling();
            UILayout.SetSourceRect(
                (RectTransform)row.transform,
                Mathf.RoundToInt(x),
                Mathf.RoundToInt(y) + height,
                Mathf.RoundToInt(width),
                pitch
            );
            row.Render(
                _nextInlineRow - 1,
                0,
                clip,
                _preview,
                inlineLayout,
                ErrorFor(clip),
                Request
            );
            height += pitch;
        }
        return height;
    }

    /// <summary>
    /// Releases pooled rows on navigation and before reflowing the weapon inspector.
    /// </summary>
    internal void Hide()
    {
        if (gameObject.activeSelf)
        {
            _list.Hide();
            foreach (ContentEditorAudioRowView row in _list.Rows)
                row.Unbind();
            _scroll.SetViewportInset(Vector2.zero);
            gameObject.SetActive(false);
        }
        Fields = Array.Empty<ContentPackEditorField>();
        _clips = null;
        _scope = null;
        _widths = null;
        _catalog = null;
        for (int i = 0; i < _nextInlineRow; i++)
        {
            _inlineRows[i].Unbind();
            _inlineRows[i].gameObject.SetActive(false);
        }
        _nextInlineRow = 0;
    }

    /// <summary>
    /// Routes a row action to the workspace that owns the current project.
    /// </summary>
    /// <param name="clip">The selected recording.</param>
    /// <param name="action">The requested operation.</param>
    private void Request(ContentEditorAudioClip clip, ContentEditorAudioAction action) =>
        Requested?.Invoke(clip, action);

    /// <summary>
    /// Updates only visible transport controls as preview playback changes.
    /// </summary>
    /// <param name="clip">The active preview, or null to clear it.</param>
    internal void SetPreview(ContentEditorAudioClip clip)
    {
        if (clip == _preview)
            return;
        _preview = clip;
        if (_list != null)
            foreach (ContentEditorAudioRowView row in _list.Rows)
                if (row.gameObject.activeSelf)
                    row.SetPreview(clip);
        for (int i = 0; i < _nextInlineRow; i++)
            _inlineRows[i].SetPreview(clip);
    }
}
