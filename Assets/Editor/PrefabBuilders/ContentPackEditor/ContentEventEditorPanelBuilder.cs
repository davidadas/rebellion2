using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static ContentEditorControlBuilder;

/// <summary>
/// Builds the event canvas, block palette, and contextual inspector.
/// </summary>
internal static class ContentEventEditorPanelBuilder
{
    /// <summary>
    /// Authors the event workspace beneath the shared inspector tabs.
    /// </summary>
    /// <param name="editor">The workbench's record area.</param>
    /// <param name="xmlView">The shared raw draft editor.</param>
    /// <returns>The configured event workspace.</returns>
    internal static ContentEventEditorView Build(RectTransform editor, ContentEditorXmlView xmlView)
    {
        RectTransform root = Layer("EventEditor", editor);
        Stretch(root);
        ContentEventEditorView view = root.gameObject.AddComponent<ContentEventEditorView>();
        Assign(view, "xml", xmlView);

        RectTransform flow = Layer("EventWorkspace", root);
        Stretch(flow, 0, 0, 0, ContentEditorXmlView.DraftFooterHeight);
        Assign(view, "flow", flow);

        Assign(view, "canvas", BuildCanvas(flow, view));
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
    /// Builds the clipped canvas surface, graph layer, and canvas controls.
    /// </summary>
    /// <param name="parent">The event workspace.</param>
    /// <param name="view">The event editor receiving the canvas commands.</param>
    /// <returns>The interactive event canvas.</returns>
    private static ContentEventCanvasView BuildCanvas(
        RectTransform parent,
        ContentEventEditorView view
    )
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
        BindColor(connector, ContentEditorColorRole.Muted);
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
        BuildCanvasControls(rect, viewport, view);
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
    /// Places viewport commands and access to the compact palette and inspector.
    /// </summary>
    /// <param name="parent">The canvas surface.</param>
    /// <param name="viewport">The pan and zoom controller.</param>
    /// <param name="view">The event editor receiving the card commands.</param>
    private static void BuildCanvasControls(
        RectTransform parent,
        ContentEventCanvasViewport viewport,
        ContentEventEditorView view
    )
    {
        RectTransform zoom = Layer("CanvasZoom", parent);
        zoom.anchorMin = zoom.anchorMax = zoom.pivot = Vector2.zero;
        zoom.anchoredPosition = new Vector2(12, 12);
        zoom.sizeDelta = new Vector2(211, 34);
        Image background = Surface("Background", zoom, ContentEditorColorRole.Panel);
        Stretch(background.rectTransform);
        Button minus = Button("CanvasZoomOut", zoom, "-");
        Rect((RectTransform)minus.transform, 3, 3, 31, 28);
        Button plus = Button("CanvasZoomIn", zoom, "+");
        Rect((RectTransform)plus.transform, 38, 3, 31, 28);
        Button fit = Button("CanvasFit", zoom, "Fit");
        Rect((RectTransform)fit.transform, 73, 3, 48, 28);
        Button arrange = Button("CanvasArrange", zoom, "Arrange");
        Rect((RectTransform)arrange.transform, 125, 3, 83, 28);
        Assign(viewport, "zoomInButton", plus);
        Assign(viewport, "zoomOutButton", minus);
        Assign(viewport, "fitButton", fit);
        Assign(view, "arrangeButton", arrange);

        RectTransform branches = Layer("CanvasBranches", zoom);
        branches.anchorMin = branches.anchorMax = branches.pivot = Vector2.zero;
        branches.anchoredPosition = new Vector2(zoom.rect.width + 6f, 0f);
        branches.sizeDelta = new Vector2(206, 34);
        Image branchBackground = Surface("Background", branches, ContentEditorColorRole.Panel);
        Stretch(branchBackground.rectTransform);
        Button expand = Button("CanvasExpandAll", branches, "Expand all");
        Rect((RectTransform)expand.transform, 3, 3, 94, 28);
        Button collapse = Button("CanvasCollapseAll", branches, "Collapse all");
        Rect((RectTransform)collapse.transform, 101, 3, 102, 28);
        Assign(view, "branchControls", branches);
        Assign(view, "expandBranchesButton", expand);
        Assign(view, "collapseBranchesButton", collapse);

        Button palette = Button("EventPaletteToggle", parent, "Blocks");
        UILayout.SetTopRightRect((RectTransform)palette.transform, 12, 10, 78, 32);
        Button details = PlainButton("EventDetails", parent, "Event details");
        UILayout.SetTopRightRect((RectTransform)details.transform, 96, 10, 112, 32);
        Assign(viewport, "compactPaletteButton", palette.transform);
        Assign(view, "paletteButton", palette);
        Assign(view, "detailsButton", details);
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
        BuildConnectionSocket(card);
        Assign(
            card,
            "bottomOutputSocket",
            BuildOutputSocket("BottomOutputSocket", card, new Vector2(0.5f, 0f))
        );
        Assign(
            card,
            "leftOutputSocket",
            BuildOutputSocket("LeftOutputSocket", card, new Vector2(0f, 0.5f))
        );
        Assign(
            card,
            "rightOutputSocket",
            BuildOutputSocket("RightOutputSocket", card, new Vector2(1f, 0.5f))
        );
        frame.gameObject.SetActive(false);
        return card;
    }

    /// <summary>
    /// Builds the incoming socket with an independent pointer hit area.
    /// </summary>
    /// <param name="card">The card that owns the socket.</param>
    private static void BuildConnectionSocket(ContentEventCard card)
    {
        Button button = BuildSocketButton("ConnectionSocket", card, new Vector2(0.5f, 1f), 11f);
        Image center = BuildSocketDot(
            "OpenSocketCenter",
            button.targetGraphic.transform,
            new Vector2(0.5f, 0.5f),
            6f,
            ContentEditorColorRole.Panel
        );
        center.gameObject.SetActive(false);
        button.enabled = false;
        Assign(card, "connectionSocket", button);
        Assign(card, "openSocketCenter", center);
    }

    /// <summary>
    /// Creates the socket used to connect from an edge of the card.
    /// </summary>
    /// <param name="name">The marker's object name.</param>
    /// <param name="card">The card that owns the marker.</param>
    /// <param name="anchor">The marker's location along the card edge.</param>
    /// <returns>The initially hidden output button.</returns>
    private static Button BuildOutputSocket(string name, ContentEventCard card, Vector2 anchor)
    {
        Button button = BuildSocketButton(name, card, anchor, 9f);
        button.GetComponent<Image>().raycastTarget = true;
        button.GetComponent<HelpTooltipView>().Configure("Connect a wire from here.");
        return button;
    }

    /// <summary>
    /// Builds a socket button whose hit area extends beyond the visible circle.
    /// </summary>
    /// <param name="name">The socket's object name.</param>
    /// <param name="card">The card that owns the socket.</param>
    /// <param name="anchor">The socket location along the card edge.</param>
    /// <param name="diameter">The circle's diameter in canvas units.</param>
    /// <returns>The initially hidden socket button.</returns>
    private static Button BuildSocketButton(
        string name,
        ContentEventCard card,
        Vector2 anchor,
        float diameter
    )
    {
        Image hit = Surface(name, card.transform, Color.clear);
        RectTransform rect = hit.rectTransform;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(28f, 28f);
        hit.canvasRenderer.cullTransparentMesh = false;
        Image dot = BuildSocketDot(
            "Dot",
            rect,
            new Vector2(0.5f, 0.5f),
            diameter,
            ContentEditorColorRole.Muted
        );
        Button button = hit.gameObject.AddComponent<Button>();
        button.targetGraphic = dot;
        BindColor(dot, ContentEditorColorRole.Muted, button);
        hit.gameObject.AddComponent<HelpTooltipView>();
        hit.gameObject.SetActive(false);
        return button;
    }

    /// <summary>
    /// Draws a themed circle centered at a socket's anchor.
    /// </summary>
    /// <param name="name">The circle's object name.</param>
    /// <param name="parent">The socket or card that owns the circle.</param>
    /// <param name="anchor">The center in normalized parent coordinates.</param>
    /// <param name="diameter">The circle's width and height in canvas units.</param>
    /// <param name="role">The editor palette color.</param>
    /// <returns>The circle graphic.</returns>
    private static Image BuildSocketDot(
        string name,
        Transform parent,
        Vector2 anchor,
        float diameter,
        ContentEditorColorRole role
    )
    {
        Image dot = Surface(name, parent, role);
        dot.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        RectTransform rect = dot.rectTransform;
        rect.anchorMin = rect.anchorMax = anchor;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.one * diameter;
        return dot;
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
        Top(title.rectTransform, 8, 28, 12, 76);
        Button back = PlainButton("EventPaletteBack", panel.transform, "Back");
        UILayout.SetTopRightRect((RectTransform)back.transform, 10, 8, 58, 30);
        TMP_Dropdown section = Dropdown("EventPaletteSection", panel.transform);
        Top((RectTransform)section.transform, 43, 32, 12, 12);
        TMP_InputField search = Input("SearchPaletteBlocks", panel.transform, "Find a block…");
        Top((RectTransform)search.transform, 83, 32, 12, 12);
        ScrollAreaLayout list = List("PaletteBlocks", panel.transform, 5);
        Stretch((RectTransform)list.transform, 10, 125, 6, 10);
        Assign(view, "palette", panel.rectTransform);
        Assign(view, "paletteBack", back);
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
    /// Builds the independently scrolling properties and block commands.
    /// </summary>
    /// <param name="drawer">The right-hand event pane.</param>
    /// <param name="view">The view receiving the controls.</param>
    private static void BuildInspector(RectTransform drawer, ContentEventEditorView view)
    {
        const int headerInset = 14;
        const int titleTop = 12;
        const int titleHeight = 27;
        const int commandHeight = 28;
        RectTransform inspector = Layer("Inspector", drawer);
        Stretch(inspector);
        TextMeshProUGUI title = Label("InspectorTitle", inspector, "Event details", 19);
        Top(title.rectTransform, titleTop, titleHeight, headerInset, headerInset);
        TextMeshProUGUI description = Label("BlockDescription", inspector, "", 14, muted: true);
        description.alignment = TextAlignmentOptions.TopLeft;
        description.textWrappingMode = TextWrappingModes.Normal;
        description.overflowMode = TextOverflowModes.Overflow;
        Top(description.rectTransform, titleTop + titleHeight, 0, headerInset, headerInset);
        description.gameObject.SetActive(false);

        RectTransform commands = Layer("InspectorCommands", inspector);
        Top(commands, titleTop + titleHeight + 4, commandHeight);
        Button back = PlainButton("EventInspectorBack", commands, "Back");
        Rect((RectTransform)back.transform, 10, 0, 58, commandHeight);
        TMP_InputField search = Input("SearchInspectorChoices", commands, "Find a choice…");
        Top((RectTransform)search.transform, -2, commandHeight + 4, 80, headerInset);
        search.gameObject.SetActive(false);

        Button remove = PlainButton("RemoveEventBlock", commands, "Remove");
        UILayout.SetTopRightRect((RectTransform)remove.transform, 10, 0, 90, commandHeight);

        ScrollAreaLayout scroll = List("BlockFields", inspector, 7);
        Stretch((RectTransform)scroll.transform, 14, 80, 9, 12);
        SortableRowView orderRow = SortableRowPrefabBuilder.Create(inspector);
        Button grip = orderRow.Grip.gameObject.AddComponent<Button>();
        grip.targetGraphic = orderRow.Grip;
        orderRow.Grip.raycastTarget = true;
        BindColor(orderRow.image, ContentEditorColorRole.Input, orderRow);
        BindColor(orderRow.Grip, ContentEditorColorRole.Muted, grip);
        BindColor(orderRow.Title, ContentEditorColorRole.Text);
        BindColor(orderRow.Details, ContentEditorColorRole.Muted);
        orderRow.gameObject.SetActive(false);
        Assign(view, "inspectorScroll", scroll);
        Assign(view, "orderRowTemplate", orderRow);
        Assign(view, "inspectorTitle", title);
        Assign(view, "inspectorDescription", description);
        Assign(view, "inspectorCommands", commands);
        Assign(view, "inspectorBack", back);
        Assign(view, "inspectorSearch", search);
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
        Assign(row, "help", BuildCaptionHelp(title));
        Assign(row, "detail", detail);
        Assign(row, "fill", surface.GetComponent<ContentEditorColorBinding>());
        Assign(row, "accent", accent);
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
        Top(label.rectTransform, 0, 18, 0, 20);
        HelpTooltipView help = BuildCaptionHelp(label);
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
        Button play = PlainButton("PreviewAudio", rect, "Play/stop");
        UILayout.SetTopRightRect((RectTransform)play.transform, 0, 20, 96, 32);

        Assign(row, "label", label);
        Assign(row, "help", help);
        Assign(row, "dropdown", dropdown);
        Assign(row, "input", input);
        Assign(row, "multiline", multiline);
        Assign(row, "mode", mode);
        Assign(row, "previewAudio", play);
        Assign(row, "layout", layout);
        rect.gameObject.SetActive(false);
        return row;
    }

    /// <summary>
    /// Places the shared help marker inside its caption so it follows the rendered text.
    /// </summary>
    /// <param name="caption">The label that owns this marker.</param>
    /// <returns>The inactive help target.</returns>
    private static HelpTooltipView BuildCaptionHelp(TMP_Text caption)
    {
        HelpTooltipView help = HelpIcon(caption.transform);
        Rect((RectTransform)help.transform, 0, 0, 16, 16);
        Assign(help, "parentCaption", caption);
        return help;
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
