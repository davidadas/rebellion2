using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static ContentEditorControlBuilder;

/// <summary>
/// Authors the audio inspector with the toolkit's standard inputs, buttons and palette.
/// </summary>
internal static class ContentEditorAudioBuilder
{
    /// <summary>
    /// Adds pinned search and filter controls above the existing property viewport.
    /// </summary>
    /// <param name="scroll">The form's shared property scroll area.</param>
    /// <returns>The bound audio library.</returns>
    internal static ContentEditorAudioView Build(ScrollAreaLayout scroll)
    {
        RectTransform root = Layer("AudioLibrary", scroll.transform);
        Stretch(root);
        ContentEditorAudioView view = root.gameObject.AddComponent<ContentEditorAudioView>();
        Assign(view, "_scroll", scroll);
        Assign(view, "_template", BuildRow(scroll.ScrollArea.ContentRoot));
        Assign(view, "_search", Input("AudioSearch", root, "Search by cue or filename"));
        TMP_Dropdown group = Dropdown("Group", root);
        group.captionText.textWrappingMode = TextWrappingModes.Normal;
        Assign(view, "_group", group);
        UICheckboxView local = Checkbox(root);
        local.name = "LocalOnly";
        local.gameObject.AddComponent<HelpTooltipView>();
        Assign(view, "_local", local);
        Assign(view, "_localLabel", local.GetComponentInChildren<TMP_Text>());
        Assign(view, "_empty", Label("Empty", root, "No clips match these filters.", 15, true));
        root.gameObject.SetActive(false);
        return view;
    }

    /// <summary>
    /// Authors one reusable clip row for the audio tabs and weapon inspector.
    /// </summary>
    /// <param name="parent">The scrollable form content.</param>
    /// <returns>The inactive row template.</returns>
    private static ContentEditorAudioRowView BuildRow(Transform parent)
    {
        RectTransform root = Layer("AudioRowTemplate", parent);
        ContentEditorAudioRowView row = root.gameObject.AddComponent<ContentEditorAudioRowView>();
        RawImage background = root.gameObject.AddComponent<RawImage>();
        BindColor(background, ContentEditorColorRole.Panel);
        Assign(row, "_background", background);
        RectTransform separator = Surface(
            "Separator",
            root,
            ContentEditorColorRole.Divider
        ).rectTransform;
        separator.anchorMin = Vector2.zero;
        separator.anchorMax = Vector2.right;
        separator.offsetMin = Vector2.zero;
        separator.offsetMax = Vector2.up;
        TextMeshProUGUI heading = Label("Heading", root, "", 16, bindColor: false);
        heading.fontStyle = FontStyles.Bold;
        BindColor(heading, ContentEditorColorRole.Accent);
        Assign(row, "_heading", heading);
        Assign(row, "_count", Label("Count", root, "", 14, true));
        RectTransform columns = Layer("ColumnHeaders", root);
        Assign(row, "_columns", columns);
        Assign(row, "_sortCue", SortButton("Cue", columns));
        Assign(row, "_sortFile", SortButton("File", columns));
        Assign(row, "_sortStatus", SortButton("Status", columns));
        TMP_Text cue = Column("Cue", root, false);
        Assign(row, "_cue", cue);
        Assign(row, "_help", BuildCaptionHelp(cue));
        Assign(row, "_file", Column("File", root, true));
        Assign(row, "_status", Label("Status", root, "", 14, true));
        Button play = Button("Play", root, "");
        Image disc = play.GetComponent<Image>();
        disc.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        disc.type = Image.Type.Simple;
        TMP_Text glyph = play.GetComponentInChildren<TMP_Text>();
        Stretch(glyph.rectTransform);
        glyph.alignment = TextAlignmentOptions.Center;
        glyph.fontSize = 18;
        play.gameObject.AddComponent<HelpTooltipView>();
        Assign(row, "_play", play);
        Assign(row, "_playGlyph", glyph);
        Button replace = Button("Replace", root, "Replace…");
        replace.gameObject.AddComponent<HelpTooltipView>();
        Assign(row, "_replace", replace);
        Button add = PlainButton("Add", root, "+");
        add.gameObject.AddComponent<HelpTooltipView>().Configure("Add a clip to this list.");
        Assign(row, "_add", add);
        Button remove = PlainButton("Remove", root, "×");
        remove
            .gameObject.AddComponent<HelpTooltipView>()
            .Configure("Remove this clip. Undo restores it.");
        Assign(row, "_remove", remove);
        Button restore = PlainButton("Restore", root, "Restore");
        restore
            .gameObject.AddComponent<HelpTooltipView>()
            .Configure("Restore the inherited clip. Undo brings back your change.");
        Assign(row, "_restore", restore);
        root.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Creates a column button with its label aligned to the values below it.
    /// </summary>
    /// <param name="column">The column's display name.</param>
    /// <param name="parent">The group header strip.</param>
    /// <returns>The sortable heading.</returns>
    private static Button SortButton(string column, Transform parent)
    {
        Button button = PlainButton("Sort" + column, parent, column);
        TMP_Text label = (TMP_Text)button.targetGraphic;
        Stretch(label.rectTransform);
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.fontSize = 14;
        button
            .gameObject.AddComponent<HelpTooltipView>()
            .Configure(
                $"Sort by {column.ToLowerInvariant()}. Click again to reverse, then again to restore the original order."
            );
        return button;
    }

    /// <summary>
    /// Keeps long cue names and filenames accessible on narrow screens.
    /// </summary>
    /// <param name="name">The column name.</param>
    /// <param name="parent">The recording row.</param>
    /// <param name="muted">Whether to use the secondary text color.</param>
    /// <returns>The wrapping label with full text available on hover.</returns>
    private static TMP_Text Column(string name, Transform parent, bool muted)
    {
        TextMeshProUGUI text = Label(name, parent, "", muted ? 14 : 15, muted);
        text.textWrappingMode = TextWrappingModes.Normal;
        text.raycastTarget = true;
        text.gameObject.AddComponent<HelpTooltipView>();
        return text;
    }
}
