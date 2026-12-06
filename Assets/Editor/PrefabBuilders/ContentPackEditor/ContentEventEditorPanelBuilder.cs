using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ContentEditorControlBuilder;

/// <summary>
/// Authors the visual game-event editor using the shared content-editor controls so it matches the
/// rest of the workspace instead of introducing its own styling.
/// </summary>
internal static class ContentEventEditorPanelBuilder
{
    /// <summary>
    /// Builds the event editor beside the XML draft and binds it to the shared draft view.
    /// </summary>
    /// <param name="editor">The inspector container the panel fills.</param>
    /// <param name="xmlView">The shared XML draft owner the editor commits through.</param>
    /// <returns>The authored event editor view.</returns>
    internal static ContentEventEditorView Build(RectTransform editor, ContentEditorXmlView xmlView)
    {
        RectTransform root = Layer("EventEditor", editor);
        Stretch(root);
        ContentEventEditorView view = root.gameObject.AddComponent<ContentEventEditorView>();
        Image background = Surface("Background", root, ContentEditorColorRole.Background);
        Stretch(background.rectTransform);
        Assign(view, "xml", xmlView);

        Rect(Label("Title", root, "Event", 17).rectTransform, 16, 12, 400, 26);

        RectTransform content = Column(Layer("Content", root), 8);
        content.anchorMin = new Vector2(0, 0);
        content.anchorMax = new Vector2(1, 1);
        content.pivot = new Vector2(0.5f, 1);
        content.offsetMin = new Vector2(20, 56);
        content.offsetMax = new Vector2(-20, -48);

        Section(content, "WHEN");
        TMP_Dropdown schedule = Dropdown("Schedule", content);
        Height((RectTransform)schedule.transform, 34);
        Assign(view, "scheduleDropdown", schedule);

        Section(content, "ONLY IF");
        RectTransform conditions = Column(Layer("Conditions", content), 4);
        Height(conditions, 0);
        Assign(view, "conditionsRoot", conditions);
        Button addCondition = Button("AddCondition", content, "Add condition");
        Height((RectTransform)addCondition.transform, 32);
        Assign(view, "addConditionButton", addCondition);

        Section(content, "THEN");
        RectTransform actions = Column(Layer("Actions", content), 4);
        Height(actions, 0);
        Assign(view, "actionsRoot", actions);
        Button addAction = Button("AddAction", content, "Add action");
        Height((RectTransform)addAction.transform, 32);
        Assign(view, "addActionButton", addAction);

        Section(content, "IN PLAIN ENGLISH");
        TextMeshProUGUI outline = Label("Outline", content, string.Empty, 14, muted: true);
        outline.textWrappingMode = TextWrappingModes.Normal;
        outline.alignment = TextAlignmentOptions.TopLeft;
        outline.overflowMode = TextOverflowModes.Overflow;
        Height(outline.rectTransform, 160);
        Assign(view, "outline", outline);

        Button apply = Button("ApplyEvent", root, "Apply");
        Rect((RectTransform)apply.transform, 8, 0, 120, 36);
        ((RectTransform)apply.transform).anchorMin = ((RectTransform)apply.transform).anchorMax =
            Vector2.zero;
        ((RectTransform)apply.transform).pivot = Vector2.zero;
        ((RectTransform)apply.transform).anchoredPosition = new Vector2(8, 8);
        Assign(view, "applyButton", apply);

        Button revert = PlainButton("RevertEvent", root, "Revert");
        Rect((RectTransform)revert.transform, 136, 0, 120, 36);
        ((RectTransform)revert.transform).anchorMin = ((RectTransform)revert.transform).anchorMax =
            Vector2.zero;
        ((RectTransform)revert.transform).pivot = Vector2.zero;
        ((RectTransform)revert.transform).anchoredPosition = new Vector2(136, 8);
        Assign(view, "revertButton", revert);

        Assign(view, "rowTemplate", BuildRowTemplate(root));
        return view;
    }

    /// <summary>
    /// Builds the inactive row template cloned once per condition or action.
    /// </summary>
    /// <param name="parent">The panel root that stores the template.</param>
    /// <returns>The row component bound to its controls.</returns>
    private static ContentEventEditorRow BuildRowTemplate(Transform parent)
    {
        Image surface = Surface("EventRowTemplate", parent, ContentEditorColorRole.Panel);
        Rect(surface.rectTransform, 0, 0, 480, 40);
        Height(surface.rectTransform, 40);
        ContentEventEditorRow row = surface.gameObject.AddComponent<ContentEventEditorRow>();

        TMP_Dropdown type = Dropdown("Type", surface.transform);
        Rect((RectTransform)type.transform, 8, 4, 200, 32);
        Assign(row, "typeDropdown", type);

        TextMeshProUGUI detail = Label("Detail", surface.transform, string.Empty, 13, muted: true);
        detail.rectTransform.anchorMin = new Vector2(0, 0);
        detail.rectTransform.anchorMax = new Vector2(1, 1);
        detail.rectTransform.offsetMin = new Vector2(216, 0);
        detail.rectTransform.offsetMax = new Vector2(-96, 0);
        detail.overflowMode = TextOverflowModes.Ellipsis;
        Assign(row, "detail", detail);

        Button remove = PlainButton("Remove", surface.transform, "Remove");
        RectTransform removeRect = (RectTransform)remove.transform;
        removeRect.anchorMin = removeRect.anchorMax = removeRect.pivot = Vector2.one;
        removeRect.anchoredPosition = new Vector2(-4, -4);
        removeRect.sizeDelta = new Vector2(84, 32);
        Assign(row, "removeButton", remove);

        surface.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Adds a vertical stacking layout that controls child height for scroll content.
    /// </summary>
    /// <param name="root">The container to lay out.</param>
    /// <param name="spacing">The gap between stacked children.</param>
    /// <returns>The laid-out container.</returns>
    private static RectTransform Column(RectTransform root, int spacing)
    {
        VerticalLayoutGroup layout = root.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return root;
    }

    /// <summary>
    /// Adds an accent section heading to the stacked content.
    /// </summary>
    /// <param name="content">The vertical content container.</param>
    /// <param name="text">The heading caption.</param>
    private static void Section(RectTransform content, string text)
    {
        TextMeshProUGUI header = Label(text, content, text, 13);
        header.color = new Color32(218, 178, 111, 255);
        BindColor(header, ContentEditorColorRole.Accent);
        Height(header.rectTransform, 24);
    }

    /// <summary>
    /// Gives a stacked child an explicit preferred height for the layout group.
    /// </summary>
    /// <param name="rect">The child rectangle.</param>
    /// <param name="height">The preferred height, or zero to size from nested content.</param>
    private static void Height(RectTransform rect, int height)
    {
        LayoutElement element = rect.gameObject.AddComponent<LayoutElement>();
        if (height > 0)
        {
            element.preferredHeight = height;
            element.minHeight = height;
        }
    }
}
