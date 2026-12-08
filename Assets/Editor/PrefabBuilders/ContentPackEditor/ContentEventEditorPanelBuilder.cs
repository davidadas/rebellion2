using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static ContentEditorControlBuilder;

/// <summary>
/// Builds the event canvas, its palette and inspector, and the shared draft toolbar.
/// </summary>
internal static class ContentEventEditorPanelBuilder
{
    /// <summary>
    /// Authors the event workspace beneath the normal record header.
    /// </summary>
    /// <param name="editor">The workbench's record area.</param>
    /// <param name="xmlView">The shared raw draft editor.</param>
    /// <returns>The configured event workspace.</returns>
    internal static ContentEventEditorView Build(RectTransform editor, ContentEditorXmlView xmlView)
    {
        RectTransform root = Layer("EventEditor", editor);
        Stretch(root, 0, 80);
        ContentEventEditorView view = root.gameObject.AddComponent<ContentEventEditorView>();
        Assign(view, "xml", xmlView);
        BuildToolbar(root, view);

        RectTransform flow = Layer("EventWorkspace", root);
        Stretch(flow, 0, 54, 0, 10);
        Assign(view, "flow", flow);

        Assign(view, "canvas", BuildCanvas(flow));
        BuildPalette(flow, view);

        RectTransform drawer = Layer("BlockDetails", flow);
        drawer.anchorMin = new Vector2(0.62f, 0);
        drawer.anchorMax = Vector2.one;
        drawer.offsetMin = drawer.offsetMax = Vector2.zero;
        Assign(view, "drawer", drawer);
        Image panel = Surface("Panel", drawer, ContentEditorColorRole.Panel);
        Stretch(panel.rectTransform);
        BuildInspector(drawer, view);

        TMP_Dropdown activation = Dropdown("EventActivationType", root);
        LayoutElement activationLayout = activation.gameObject.AddComponent<LayoutElement>();
        activationLayout.minHeight = activationLayout.preferredHeight = 34;
        activation.gameObject.SetActive(false);
        Assign(view, "activationTemplate", activation);
        Assign(view, "rowTemplate", BuildRowTemplate(root));
        Assign(view, "fieldTemplate", BuildFieldTemplate(root));
        Assign(view, "previewTemplate", BuildPreviewTemplate(root));
        return view;
    }

    /// <summary>
    /// Places view switches and draft commands above both editing surfaces.
    /// </summary>
    /// <param name="root">The event workspace.</param>
    /// <param name="view">The view receiving the controls.</param>
    private static void BuildToolbar(RectTransform root, ContentEventEditorView view)
    {
        Image toolbar = Surface("EventToolbar", root, ContentEditorColorRole.Panel);
        Top(toolbar.rectTransform, 0, 42);
        Assign(view, "toolbar", toolbar.rectTransform);
        Button flow = PlainButton("EventFlowTab", toolbar.transform, "Canvas");
        Rect((RectTransform)flow.transform, 6, 4, 68, 34);
        Assign(view, "activeFlowTab", TabUnderline(flow));
        Button xml = PlainButton("EventXmlTab", toolbar.transform, "XML");
        Rect((RectTransform)xml.transform, 77, 4, 65, 34);
        Assign(view, "activeXmlTab", TabUnderline(xml));
        Button settings = Button("EventSettings", toolbar.transform, "Event settings");
        Rect((RectTransform)settings.transform, 150, 5, 125, 32);
        Button palette = PlainButton("EventPaletteToggle", toolbar.transform, "Blocks");
        Rect((RectTransform)palette.transform, 280, 4, 70, 34);
        Button apply = Button("ApplyEvent", toolbar.transform, "Apply event");
        UILayout.SetTopRightRect((RectTransform)apply.transform, 6, 5, 118, 32);
        Button discard = PlainButton("DiscardEvent", toolbar.transform, "Discard");
        UILayout.SetTopRightRect((RectTransform)discard.transform, 132, 4, 92, 34);
        TextMeshProUGUI status = Label("EventDraftState", toolbar.transform, "", 14);
        UILayout.SetTopRightRect(status.rectTransform, 230, 4, 165, 34);
        status.alignment = TextAlignmentOptions.MidlineRight;
        BindColor(status, ContentEditorColorRole.Accent);
        Assign(view, "flowButton", flow);
        Assign(view, "xmlButton", xml);
        Assign(view, "settingsButton", settings);
        Assign(view, "paletteButton", palette);
        Assign(view, "applyButton", apply);
        Assign(view, "discardButton", discard);
        Assign(view, "draftStatus", status);
    }

    /// <summary>
    /// Builds the clipped canvas surface, graph layer, and zoom controls.
    /// </summary>
    /// <param name="parent">The event workspace.</param>
    /// <returns>The interactive event canvas.</returns>
    private static ContentEventCanvasView BuildCanvas(RectTransform parent)
    {
        Image background = Surface("EventCanvas", parent, ContentEditorColorRole.Background);
        RectTransform rect = background.rectTransform;
        Stretch(rect);
        background.raycastTarget = true;
        rect.gameObject.AddComponent<RectMask2D>();
        ContentEventCanvasView canvas = rect.gameObject.AddComponent<ContentEventCanvasView>();
        ContentEventCanvasViewport viewport =
            rect.gameObject.AddComponent<ContentEventCanvasViewport>();

        RectTransform grid = Layer("Grid", rect);
        Stretch(grid);
        ContentEventGrid dots = grid.gameObject.AddComponent<ContentEventGrid>();
        dots.raycastTarget = false;
        dots.color = new Color32(122, 128, 147, 42);

        RectTransform content = Layer("Graph", rect);
        Rect(content, 0, 0, 0, 0);
        RectTransform connections = Layer("Connections", content);
        Rect(connections, 0, 0, 0, 0);
        ContentEventConnector connector =
            connections.gameObject.AddComponent<ContentEventConnector>();
        connector.color = new Color32(137, 145, 165, 255);
        connector.raycastTarget = false;

        Image marquee = Surface("CardSelectionBox", content, ContentEditorColorRole.TextSelection);
        Rect(marquee.rectTransform, 0, 0, 0, 0);
        marquee.gameObject.AddComponent<CanvasGroup>().alpha = 0.32f;
        marquee.gameObject.SetActive(false);

        Image wireSurface = Surface("ConnectionSurface", rect, Color.clear);
        Stretch(wireSurface.rectTransform);
        wireSurface.raycastTarget = true;
        wireSurface.canvasRenderer.cullTransparentMesh = false;
        RectTransform wire = Layer("ConnectionPreview", wireSurface.rectTransform);
        Stretch(wire);
        ContentEventConnector wirePreview = wire.gameObject.AddComponent<ContentEventConnector>();
        wirePreview.raycastTarget = false;
        wireSurface.gameObject.SetActive(false);

        TextMeshProUGUI notice = Label("CanvasNotice", rect, "", 15, muted: true);
        Top(notice.rectTransform, 12, 32, 18, 18);
        notice.raycastTarget = false;
        BuildCanvasZoom(rect, viewport);
        Assign(viewport, "content", content);
        Assign(canvas, "viewport", viewport);
        Assign(canvas, "content", content);
        Assign(canvas, "connector", connector);
        Assign(canvas, "marquee", marquee.rectTransform);
        Assign(canvas, "wireSurface", wireSurface);
        Assign(canvas, "wirePreview", wirePreview);
        Assign(canvas, "cardTemplate", BuildCanvasCard(content));
        Assign(canvas, "notice", notice);
        return canvas;
    }

    /// <summary>
    /// Places zoom and fitting commands over the bottom of the canvas.
    /// </summary>
    /// <param name="parent">The canvas surface.</param>
    /// <param name="viewport">The pan and zoom controller.</param>
    private static void BuildCanvasZoom(RectTransform parent, ContentEventCanvasViewport viewport)
    {
        RectTransform zoom = Layer("CanvasZoom", parent);
        zoom.anchorMin = zoom.anchorMax = zoom.pivot = Vector2.zero;
        zoom.anchoredPosition = new Vector2(12, 12);
        zoom.sizeDelta = new Vector2(124, 34);
        Image background = Surface("Background", zoom, ContentEditorColorRole.Panel);
        Stretch(background.rectTransform);
        Button minus = Button("CanvasZoomOut", zoom, "-");
        Rect((RectTransform)minus.transform, 3, 3, 31, 28);
        Button plus = Button("CanvasZoomIn", zoom, "+");
        Rect((RectTransform)plus.transform, 38, 3, 31, 28);
        Button fit = Button("CanvasFit", zoom, "Fit");
        Rect((RectTransform)fit.transform, 73, 3, 48, 28);
        Assign(viewport, "zoomInButton", plus);
        Assign(viewport, "zoomOutButton", minus);
        Assign(viewport, "fitButton", fit);
    }

    /// <summary>
    /// Builds the canvas card with phase color, readable summaries, and optional artwork.
    /// </summary>
    /// <param name="parent">The graph layer.</param>
    /// <returns>The inactive card template.</returns>
    private static ContentEventCard BuildCanvasCard(RectTransform parent)
    {
        Image frame = Surface("EventCardTemplate", parent, ContentEditorColorRole.Panel);
        Rect(frame.rectTransform, 0, 0, 280, 88);
        frame.raycastTarget = true;
        Outline outline = frame.gameObject.AddComponent<Outline>();
        ContentEventCard card = frame.gameObject.AddComponent<ContentEventCard>();
        Image stripe = Surface("Phase", frame.transform, Color.white);
        RectTransform accentRect = stripe.rectTransform;
        accentRect.anchorMin = Vector2.zero;
        accentRect.anchorMax = Vector2.up;
        accentRect.offsetMin = Vector2.zero;
        accentRect.offsetMax = new Vector2(4, 0);

        TextMeshProUGUI kind = Label("Kind", frame.transform, "", 10, muted: true);
        Top(kind.rectTransform, 8, 16, 14, 36);
        TextMeshProUGUI title = Label("Title", frame.transform, "", 16);
        Top(title.rectTransform, 25, 24, 14, 36);
        TextMeshProUGUI summary = Label("Summary", frame.transform, "", 13, muted: true);
        Top(summary.rectTransform, 49, 33, 14, 13);
        summary.textWrappingMode = TextWrappingModes.Normal;
        summary.alignment = TextAlignmentOptions.TopLeft;
        kind.raycastTarget = title.raycastTarget = summary.raycastTarget = false;

        Button disclosure = PlainButton("ToggleNestedBlocks", frame.transform, "+");
        UILayout.SetTopRightRect((RectTransform)disclosure.transform, 5, 7, 29, 28);
        RectTransform mediaFrame = Layer("ArtworkFrame", frame.transform);
        Top(mediaFrame, 86, 94, 12, 12);
        RawImage media = Layer("Artwork", mediaFrame).gameObject.AddComponent<RawImage>();
        Stretch(media.rectTransform);
        media.raycastTarget = false;
        AspectRatioFitter fitter = media.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        media.gameObject.SetActive(false);

        Assign(card, "kindLabel", kind);
        Assign(card, "nameLabel", title);
        Assign(card, "detailLabel", summary);
        Assign(card, "accent", stripe);
        Assign(card, "frameOutline", outline);
        Assign(card, "media", media);
        Assign(card, "disclosure", disclosure);
        Assign(card, "connectionSocket", BuildConnectionSocket(frame.transform));
        frame.gameObject.SetActive(false);
        return card;
    }

    /// <summary>
    /// Places a round wiring socket at the top edge of an unconnected card.
    /// </summary>
    /// <param name="parent">The event card.</param>
    /// <returns>The socket button with a larger pointer hit area.</returns>
    private static Button BuildConnectionSocket(Transform parent)
    {
        Image hit = Surface("ConnectionSocket", parent, Color.clear);
        RectTransform rect = hit.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(28f, 28f);
        hit.raycastTarget = true;
        hit.canvasRenderer.cullTransparentMesh = false;

        Image dot = Surface("Dot", rect, Color.white);
        dot.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        dot.rectTransform.sizeDelta = new Vector2(14f, 14f);
        Button button = hit.gameObject.AddComponent<Button>();
        button.targetGraphic = dot;
        BindColor(dot, ContentEditorColorRole.Accent, button);
        hit.gameObject.SetActive(false);
        return button;
    }

    /// <summary>
    /// Builds the catalog of draggable blocks beside the canvas.
    /// </summary>
    /// <param name="parent">The event workspace.</param>
    /// <param name="view">The view receiving the palette controls.</param>
    private static void BuildPalette(RectTransform parent, ContentEventEditorView view)
    {
        Image panel = Surface("EventPalette", parent, ContentEditorColorRole.Panel);
        Stretch(panel.rectTransform);
        TextMeshProUGUI title = Label("PaletteTitle", panel.transform, "Blocks", 17);
        Top(title.rectTransform, 8, 28, 12, 12);
        TMP_Dropdown section = Dropdown("EventPaletteSection", panel.transform);
        Top((RectTransform)section.transform, 43, 32, 12, 12);
        TMP_InputField search = Input("SearchPaletteBlocks", panel.transform, "Find a block…");
        Top((RectTransform)search.transform, 83, 32, 12, 12);
        ScrollAreaLayout list = List("PaletteBlocks", panel.transform, 5);
        Stretch((RectTransform)list.transform, 10, 125, 6, 10);
        Assign(view, "palette", panel.rectTransform);
        Assign(view, "paletteSection", section);
        Assign(view, "paletteSearch", search);
        Assign(view, "paletteScroll", list);
        Assign(view, "paletteTemplate", BuildPaletteEntry(panel.rectTransform));
    }

    /// <summary>
    /// Builds one palette button that supports both clicking and dragging a block.
    /// </summary>
    /// <param name="parent">The palette storing its inactive entry template.</param>
    /// <returns>The draggable palette entry.</returns>
    private static ContentEventPaletteButton BuildPaletteEntry(RectTransform parent)
    {
        Button button = Button("PaletteBlockTemplate", parent, "");
        TextMeshProUGUI label = button.GetComponentInChildren<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.MidlineLeft;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        Stretch(label.rectTransform, 10, 2, 6, 2);
        LayoutElement layout = button.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = layout.preferredHeight = 33;
        Image stripe = Surface("Phase", button.transform, Color.white);
        stripe.rectTransform.anchorMin = Vector2.zero;
        stripe.rectTransform.anchorMax = Vector2.up;
        stripe.rectTransform.offsetMin = Vector2.zero;
        stripe.rectTransform.offsetMax = new Vector2(3, 0);
        ContentEventPaletteButton entry =
            button.gameObject.AddComponent<ContentEventPaletteButton>();
        Assign(entry, "label", label);
        Assign(entry, "stripe", stripe);
        Assign(entry, "button", button);
        button.gameObject.SetActive(false);
        return entry;
    }

    /// <summary>
    /// Marks the active authoring surface below its tab label.
    /// </summary>
    /// <param name="tab">The owning tab.</param>
    /// <returns>The selection underline.</returns>
    private static Image TabUnderline(Button tab)
    {
        Image underline = Surface("Active", tab.transform, ContentEditorColorRole.Accent);
        RectTransform rect = underline.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.right;
        rect.offsetMin = new Vector2(9, 0);
        rect.offsetMax = new Vector2(-9, 2);
        return underline;
    }

    /// <summary>
    /// Builds the independently scrolling properties and block commands.
    /// </summary>
    /// <param name="drawer">The right-hand event pane.</param>
    /// <param name="view">The view receiving the controls.</param>
    private static void BuildInspector(RectTransform drawer, ContentEventEditorView view)
    {
        RectTransform inspector = Layer("Inspector", drawer);
        Stretch(inspector);
        TextMeshProUGUI title = Label("InspectorTitle", inspector, "Event settings", 19);
        Top(title.rectTransform, 8, 35, 14, 76);
        Button back = PlainButton("EventInspectorBack", inspector, "Back");
        UILayout.SetTopRightRect((RectTransform)back.transform, 10, 9, 58, 30);
        TMP_InputField search = Input("SearchInspectorChoices", inspector, "Find a choice…");
        Top((RectTransform)search.transform, 46, 32, 14, 14);
        search.gameObject.SetActive(false);

        Button earlier = PlainButton("MoveEventBlockUp", inspector, "Move up");
        Rect((RectTransform)earlier.transform, 7, 43, 93, 28);
        Button later = PlainButton("MoveEventBlockDown", inspector, "Move down");
        Rect((RectTransform)later.transform, 100, 43, 108, 28);
        Button remove = PlainButton("RemoveEventBlock", inspector, "Remove");
        UILayout.SetTopRightRect((RectTransform)remove.transform, 10, 43, 90, 28);

        ScrollAreaLayout scroll = List("BlockFields", inspector, 7);
        Stretch((RectTransform)scroll.transform, 14, 80, 9, 12);
        Assign(view, "inspectorScroll", scroll);
        Assign(view, "inspectorTitle", title);
        Assign(view, "inspectorBack", back);
        Assign(view, "inspectorSearch", search);
        Assign(view, "earlierButton", earlier);
        Assign(view, "laterButton", later);
        Assign(view, "removeButton", remove);
    }

    /// <summary>
    /// Builds the clonable row shared by phases, choices and nested blocks.
    /// </summary>
    /// <param name="root">The workspace storing the inactive template.</param>
    /// <returns>The authored row.</returns>
    private static ContentEventEditorRow BuildRowTemplate(RectTransform root)
    {
        RectTransform rect = Layer("EventRowTemplate", root);
        LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
        ContentEventEditorRow row = rect.gameObject.AddComponent<ContentEventEditorRow>();
        Image surface = Surface("RowSurface", rect, ContentEditorColorRole.Panel);
        Stretch(surface.rectTransform);
        Button select = surface.gameObject.AddComponent<Button>();
        select.targetGraphic = surface;
        BindColor(surface, ContentEditorColorRole.Panel, select);
        Image accent = Surface("Accent", surface.transform, ContentEditorColorRole.Accent);
        RectTransform strip = accent.rectTransform;
        strip.anchorMin = Vector2.zero;
        strip.anchorMax = Vector2.up;
        strip.offsetMin = Vector2.zero;
        strip.offsetMax = new Vector2(3, 0);

        TextMeshProUGUI title = Label("Title", surface.transform, "", 15);
        Stretch(title.rectTransform, 12, 2, 14, 2);
        title.textWrappingMode = TextWrappingModes.NoWrap;
        title.raycastTarget = false;
        TextMeshProUGUI detail = Label("Summary", surface.transform, "", 13, muted: true);
        RectTransform summary = detail.rectTransform;
        summary.anchorMin = Vector2.zero;
        summary.anchorMax = Vector2.right;
        summary.offsetMin = new Vector2(12, 3);
        summary.offsetMax = new Vector2(-14, 23);
        detail.textWrappingMode = TextWrappingModes.NoWrap;
        detail.raycastTarget = false;

        Button primary = Button("Add", surface.transform, "");
        CenterRight((RectTransform)primary.transform, 8, 116);
        Assign(row, "layout", layout);
        Assign(row, "select", select);
        Assign(row, "primary", primary);
        Assign(row, "title", title);
        Assign(row, "detail", detail);
        Assign(row, "fill", surface.GetComponent<ContentEditorColorBinding>());
        rect.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Builds a bounded image preview for authored message artwork.
    /// </summary>
    /// <param name="root">The workspace storing the inactive template.</param>
    /// <returns>The image graphic inside its layout frame.</returns>
    private static RawImage BuildPreviewTemplate(RectTransform root)
    {
        RectTransform frame = Layer("EventImagePreview", root);
        LayoutElement layout = frame.gameObject.AddComponent<LayoutElement>();
        layout.minHeight = layout.preferredHeight = 146;
        RawImage preview = Layer("Image", frame).gameObject.AddComponent<RawImage>();
        preview.raycastTarget = false;
        AspectRatioFitter fitter = preview.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        frame.gameObject.SetActive(false);
        return preview;
    }

    /// <summary>
    /// Builds the clonable scalar-field controls.
    /// </summary>
    /// <param name="root">The workspace storing the inactive template.</param>
    /// <returns>The authored field row.</returns>
    private static ContentEventFieldRow BuildFieldTemplate(RectTransform root)
    {
        RectTransform rect = Layer("EventFieldTemplate", root);
        LayoutElement layout = rect.gameObject.AddComponent<LayoutElement>();
        ContentEventFieldRow row = rect.gameObject.AddComponent<ContentEventFieldRow>();

        TextMeshProUGUI label = Label("Label", rect, "", 14, muted: true);
        Top(label.rectTransform, 0, 18);
        TMP_Dropdown dropdown = Dropdown("Choice", rect);
        Top((RectTransform)dropdown.transform, 20, 32);
        TMP_InputField input = Input("Value", rect, "");
        Top((RectTransform)input.transform, 20, 32);
        TMP_InputField multiline = Input("MultilineValue", rect, "");
        Top((RectTransform)multiline.transform, 20, 94);
        multiline.lineType = TMP_InputField.LineType.MultiLineNewline;
        multiline.textComponent.alignment = TextAlignmentOptions.TopLeft;
        multiline.textComponent.textWrappingMode = TextWrappingModes.Normal;
        ((TMP_Text)multiline.placeholder).alignment = TextAlignmentOptions.TopLeft;
        AddInputScrollbar(multiline);
        Button mode = PlainButton("ReferenceMode", rect, "Edit ID");
        UILayout.SetTopRightRect((RectTransform)mode.transform, 0, 20, 77, 32);

        Assign(row, "label", label);
        Assign(row, "dropdown", dropdown);
        Assign(row, "input", input);
        Assign(row, "multiline", multiline);
        Assign(row, "mode", mode);
        Assign(row, "layout", layout);
        rect.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Creates one responsive scrolling column with fixed-height authored controls.
    /// </summary>
    /// <param name="name">The column's object name.</param>
    /// <param name="parent">The surrounding pane.</param>
    /// <param name="spacing">The gap between rows in editor units.</param>
    /// <returns>The scroll layout.</returns>
    private static ScrollAreaLayout List(string name, Transform parent, int spacing)
    {
        ScrollAreaLayout scroll = Scroll(name, parent, 12, 8);
        VerticalLayoutGroup layout =
            scroll.ScrollArea.ContentRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.padding = new RectOffset(1, 1, 1, 2);
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return scroll;
    }

    /// <summary>
    /// Stretches a control horizontally at a fixed offset from the top.
    /// </summary>
    /// <param name="rect">The control rectangle.</param>
    /// <param name="top">The top inset.</param>
    /// <param name="height">The reserved height.</param>
    /// <param name="left">The left inset.</param>
    /// <param name="right">The right inset.</param>
    private static void Top(
        RectTransform rect,
        float top,
        float height,
        float left = 0,
        float right = 0
    )
    {
        rect.anchorMin = Vector2.up;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 1);
        rect.offsetMin = new Vector2(left, -top - height);
        rect.offsetMax = new Vector2(-right, -top);
    }

    /// <summary>
    /// Places a command at the right edge of a variable height flow row.
    /// </summary>
    /// <param name="rect">The command button rectangle.</param>
    /// <param name="right">The right inset.</param>
    /// <param name="width">The button width.</param>
    private static void CenterRight(RectTransform rect, float right, float width)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 0.5f);
        rect.anchoredPosition = new Vector2(-right, 0);
        rect.sizeDelta = new Vector2(width, 27);
    }
}
