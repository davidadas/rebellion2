using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Edits a game's event draft through a draggable canvas and its block inspector.
/// </summary>
public sealed class ContentEventEditorView : UIBehaviour
{
    private const float _sideBySideWidth = 970;
    private const float _paletteWidth = 254;
    private const float _drawerWidth = 350;
    private const float _toolbarTop = 80;
    private const float _wideBodyTop = 54;
    private const float _narrowBodyTop = 87;
    private static readonly string[] _bodySections = { "Bindings", "Conditionals", "Actions" };

    [SerializeField]
    private ContentEditorXmlView xml;

    [SerializeField]
    private RectTransform toolbar;

    [SerializeField]
    private RectTransform flow;

    [SerializeField]
    private RectTransform drawer;

    [SerializeField]
    private ContentEventCanvasView canvas;

    [SerializeField]
    private RectTransform palette;

    [SerializeField]
    private Button paletteButton;

    [SerializeField]
    private TMP_Dropdown paletteSection;

    [SerializeField]
    private TMP_InputField paletteSearch;

    [SerializeField]
    private ScrollAreaLayout paletteScroll;

    [SerializeField]
    private ContentEventPaletteButton paletteTemplate;

    [SerializeField]
    private ScrollAreaLayout inspectorScroll;

    [SerializeField]
    private TextMeshProUGUI inspectorTitle;

    [SerializeField]
    private Button inspectorBack;

    [SerializeField]
    private TMP_InputField inspectorSearch;

    [SerializeField]
    private Button settingsButton;

    [SerializeField]
    private Button flowButton;

    [SerializeField]
    private Button xmlButton;

    [SerializeField]
    private Image activeFlowTab;

    [SerializeField]
    private Image activeXmlTab;

    [SerializeField]
    private Button applyButton;

    [SerializeField]
    private Button discardButton;

    [SerializeField]
    private TextMeshProUGUI draftStatus;

    [SerializeField]
    private Button earlierButton;

    [SerializeField]
    private Button laterButton;

    [SerializeField]
    private Button removeButton;

    [SerializeField]
    private ContentEventEditorRow rowTemplate;

    [SerializeField]
    private TMP_Dropdown activationTemplate;

    [SerializeField]
    private ContentEventFieldRow fieldTemplate;

    [SerializeField]
    private RawImage previewTemplate;

    private readonly Dictionary<XElement, bool> expansion = new();
    private EventScriptCatalog catalog;
    private EventScriptCatalog paletteCatalog;
    private ContentEventReferences references;
    private ContentAssets assets;
    private EventScriptAuthoring draft;
    private XElement selection;
    private ActionDialogView confirmation;
    private string contentRoot;
    private string projectRoot;
    private string recordKey;
    private ContentEventCanvasLayout layout;
    private (XElement Owner, EventScriptSlot Slot, string Title)? inspectorChoice;
    private EventScriptConnection[] connectionChoices;
    private bool wired;
    private bool showingXml;
    private bool writingDraft;
    private bool narrow;
    private bool inspecting;
    private bool compactPaletteOpen;

    internal bool HasOpenChoice =>
        isActiveAndEnabled
        && (
            paletteSection.IsExpanded
            || inspectorScroll
                .ScrollArea.ContentRoot.GetComponentsInChildren<TMP_Dropdown>()
                .Any(dropdown => dropdown.IsExpanded)
        );

    /// <summary>
    /// Opens the selected event using the owning project's data and validation schema.
    /// </summary>
    /// <param name="project">The project that will accept the draft.</param>
    /// <param name="record">The event whose draft is active in the XML view.</param>
    /// <param name="contentAssets">The current pack's media for previews.</param>
    /// <param name="dialog">The workspace's confirmation dialog.</param>
    internal void Show(
        ContentPackEditorProject project,
        ContentPackEditorRecord record,
        ContentAssets contentAssets,
        ActionDialogView dialog
    )
    {
        if (canvas == null)
            return;
        Wire();
        confirmation = dialog;
        assets = contentAssets;
        references = new ContentEventReferences(project);
        if (catalog == null || project.ContentRootPath != contentRoot)
        {
            contentRoot = project.ContentRootPath;
            try
            {
                catalog = new EventScriptCatalog(EventScriptCatalog.LoadSchemas(contentRoot));
            }
            catch (Exception exception)
                when (exception is IOException or XmlException or XmlSchemaException)
            {
                catalog = null;
            }
        }

        bool sameEvent = record.Key == recordKey && project.ProjectRootPath == projectRoot;
        recordKey = record.Key;
        if (!sameEvent)
        {
            projectRoot = project.ProjectRootPath;
            layout = new ContentEventCanvasLayout(projectRoot, recordKey);
            selection = null;
            draft = null;
            inspectorChoice = null;
            inspecting = false;
            compactPaletteOpen = false;
        }
        gameObject.SetActive(true);
        UpdateLayout();
        ShowMode(catalog == null || sameEvent && showingXml, reset: !sameEvent);
        UpdateDraftControls();
    }

    /// <summary>
    /// Hides the event presentation while the workspace switches records.
    /// </summary>
    internal void Hide()
    {
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Submits the focused inspector value before applying or leaving the draft.
    /// </summary>
    internal void CommitFocused()
    {
        if (!isActiveAndEnabled || showingXml)
            return;
        EventSystem events = EventSystem.current;
        GameObject focused = events ? events.currentSelectedGameObject : null;
        if (focused && focused.transform.IsChildOf(transform))
            focused.GetComponentInParent<ContentEventFieldRow>()?.CommitFocused();
    }

    /// <summary>
    /// Returns to the compact canvas when the workspace handles Escape.
    /// </summary>
    /// <returns>Whether an open pane was dismissed.</returns>
    internal bool TryCancel()
    {
        if (!isActiveAndEnabled)
            return false;
        if (
            !showingXml
            && (inspectorChoice != null || canvas.IsConnecting || connectionChoices != null)
        )
        {
            BackFromInspector();
            return true;
        }
        if (narrow && !showingXml && (inspecting || compactPaletteOpen))
        {
            ShowFlow();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Connects the toolbar, draft and palette before they are used.
    /// </summary>
    private void Wire()
    {
        if (wired)
            return;
        wired = true;
        flowButton.onClick.AddListener(ShowFlow);
        xmlButton.onClick.AddListener(() =>
        {
            if (!showingXml)
                ShowMode(true);
        });
        settingsButton.onClick.AddListener(() => Inspect(null));
        paletteButton.onClick.AddListener(TogglePalette);
        paletteSection.ClearOptions();
        paletteSection.AddOptions(new List<string> { "Bindings", "Conditions", "Actions" });
        paletteSection.SetValueWithoutNotify(2);
        paletteSection.onValueChanged.AddListener(_ => RenderPalette());
        paletteSearch.onValueChanged.AddListener(_ => RenderPalette());
        inspectorBack.onClick.AddListener(BackFromInspector);
        inspectorSearch.onValueChanged.AddListener(_ => RenderInspector());
        applyButton.onClick.AddListener(xml.ApplyDraft);
        discardButton.onClick.AddListener(xml.DiscardDraft);
        earlierButton.onClick.AddListener(() => Move(-1));
        laterButton.onClick.AddListener(() => Move(1));
        removeButton.onClick.AddListener(RemoveSelection);
        xml.DraftChanged += DraftChanged;
    }

    /// <summary>
    /// Releases the subscription to the shared draft.
    /// </summary>
    protected override void OnDestroy()
    {
        if (wired && xml != null)
            xml.DraftChanged -= DraftChanged;
        base.OnDestroy();
    }

    /// <summary>
    /// Adapts the event workspace when window size, zoom, or the navigation splitter changes.
    /// </summary>
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        if (wired && isActiveAndEnabled)
            UpdateLayout();
    }

    /// <summary>
    /// Fits the toolbar, flow, and details in the available authoring width.
    /// </summary>
    private void UpdateLayout()
    {
        narrow = ((RectTransform)transform).rect.width < _sideBySideWidth;
        toolbar.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, narrow ? 76 : 42);
        float bodyTop = narrow ? _narrowBodyTop : _wideBodyTop;
        flow.offsetMax = new Vector2(flow.offsetMax.x, -bodyTop);
        palette.anchorMax = narrow ? Vector2.one : Vector2.up;
        palette.offsetMin = Vector2.zero;
        palette.offsetMax = narrow ? Vector2.zero : new Vector2(_paletteWidth, 0);
        drawer.anchorMin = narrow ? Vector2.zero : Vector2.right;
        drawer.offsetMin = narrow ? Vector2.zero : new Vector2(-_drawerWidth, 0);
        drawer.offsetMax = Vector2.zero;
        int commandsTop = narrow ? 39 : 5;
        UILayout.SetTopRightRect((RectTransform)applyButton.transform, 6, commandsTop, 118, 32);
        UILayout.SetTopRightRect(
            (RectTransform)discardButton.transform,
            132,
            commandsTop - 1,
            92,
            34
        );
        RectTransform status = draftStatus.rectTransform;
        if (narrow)
        {
            status.anchorMin = Vector2.up;
            status.anchorMax = Vector2.one;
            status.offsetMin = new Vector2(10, -72);
            status.offsetMax = new Vector2(-230, -38);
            draftStatus.alignment = TextAlignmentOptions.MidlineLeft;
        }
        else
        {
            UILayout.SetTopRightRect(status, 230, 4, 165, 34);
            draftStatus.alignment = TextAlignmentOptions.MidlineRight;
        }
        if (showingXml && xml.gameObject.activeSelf)
            xml.SetEventTextVisible(true, _toolbarTop + bodyTop);
        UpdatePanes();
    }

    /// <summary>
    /// Shows one pane at a time when the available width cannot fit both.
    /// </summary>
    private void UpdatePanes()
    {
        bool details = inspecting;
        bool showPalette = !narrow || compactPaletteOpen;
        bool showCanvas = !narrow || !details && !showPalette;
        bool paletteWasOpen = palette.gameObject.activeInHierarchy;
        bool inspectorWasOpen = inspectorScroll.gameObject.activeInHierarchy;
        palette.gameObject.SetActive(showPalette);
        canvas.gameObject.SetActive(showCanvas);
        RectTransform canvasRect = (RectTransform)canvas.transform;
        canvasRect.offsetMin = new Vector2(!narrow && showPalette ? _paletteWidth + 8f : 0f, 0f);
        canvasRect.offsetMax = new Vector2(narrow ? 0f : -_drawerWidth - 8f, 0f);
        drawer.gameObject.SetActive(!narrow || details && !showPalette);
        if (!paletteWasOpen && palette.gameObject.activeInHierarchy)
        {
            if (paletteCatalog != catalog)
                RenderPalette();
            else
                Fit(paletteScroll, false);
        }
        if (!inspectorWasOpen && inspectorScroll.gameObject.activeInHierarchy)
            Fit(inspectorScroll, false);
        flowButton.GetComponentInChildren<TMP_Text>().text =
            !showCanvas && !showingXml ? "Back" : "Canvas";
        settingsButton.interactable =
            draft != null && (selection != null || narrow && (!details || showPalette));
        paletteButton.gameObject.SetActive(!showingXml && narrow);
    }

    /// <summary>
    /// Opens or closes the block palette and uses the available width for the canvas.
    /// </summary>
    private void TogglePalette()
    {
        compactPaletteOpen = !compactPaletteOpen;
        if (compactPaletteOpen)
            inspecting = false;
        UpdatePanes();
    }

    /// <summary>
    /// Returns to the flow from raw XML or the compact block inspector.
    /// </summary>
    private void ShowFlow()
    {
        if (!showingXml && !narrow)
            return;
        inspecting = false;
        compactPaletteOpen = false;
        ShowMode(false);
    }

    /// <summary>
    /// Chooses the visible surface while sharing one draft and toolbar.
    /// </summary>
    /// <param name="raw">Whether to show the editable XML.</param>
    /// <param name="reset">Whether to return the flow to its beginning.</param>
    private void ShowMode(bool raw, bool reset = false)
    {
        CommitFocused();
        showingXml = raw;
        inspectorChoice = null;
        canvas.CancelConnection();
        connectionChoices = null;
        UpdatePanes();
        flow.gameObject.SetActive(!raw);
        xml.SetEventTextVisible(raw, _toolbarTop + (narrow ? _narrowBodyTop : _wideBodyTop));
        flowButton.interactable = catalog != null;
        activeFlowTab.gameObject.SetActive(!raw);
        activeXmlTab.gameObject.SetActive(raw);
        settingsButton.gameObject.SetActive(!raw);
        if (!raw)
        {
            ReloadFlow(reset);
            if (paletteCatalog != catalog)
                RenderPalette();
        }
    }

    /// <summary>
    /// Updates controls after typing, discard, or draft history.
    /// </summary>
    private void DraftChanged()
    {
        if (!isActiveAndEnabled)
            return;
        UpdateDraftControls();
        if (!writingDraft && !showingXml)
            ReloadFlow(reset: false);
    }

    /// <summary>
    /// Updates persistent apply and discard feedback from the shared XML draft.
    /// </summary>
    private void UpdateDraftControls()
    {
        bool modified = xml.HasDraft;
        applyButton.interactable = modified;
        discardButton.interactable = modified;
        draftStatus.text = modified ? "Unapplied changes" : string.Empty;
    }

    /// <summary>
    /// Parses the current XML, retaining the selected position when it still identifies the same block.
    /// </summary>
    /// <param name="reset">Whether to reset the flow scroll position.</param>
    private void ReloadFlow(bool reset)
    {
        if (draft?.Event.ToString() == xml.Text)
        {
            RenderFlow(reset);
            RenderInspector();
            return;
        }
        expansion.Clear();
        XElement previous = selection;
        bool settings = previous == null && draft != null;
        bool staged = previous != null && layout.Staged.ContainsKey(previous);
        inspectorChoice = null;
        connectionChoices = null;
        int[] path = previous
            ?.AncestorsAndSelf()
            .Reverse()
            .Skip(1)
            .Select(element => element.ElementsBeforeSelf().Count())
            .ToArray();
        XElement parsed = null;
        try
        {
            parsed = XElement.Parse(xml.Text);
        }
        catch (XmlException) { }

        draft =
            parsed?.Name == "GameEvent" && catalog != null
                ? new EventScriptAuthoring(catalog, parsed)
                : null;
        XElement candidate = draft?.Event;
        foreach (int index in path ?? Array.Empty<int>())
            candidate = candidate?.Elements().ElementAtOrDefault(index);
        selection =
            settings ? null
            : staged && draft != null ? previous
            : candidate?.Name == previous?.Name ? candidate
            : draft?.Event;
        RenderFlow(reset);
        RenderInspector();
    }

    /// <summary>
    /// Lays out activation, then the event bindings, condition gate, and action sequence.
    /// </summary>
    /// <param name="reset">Whether to frame the beginning of a new event.</param>
    private void RenderFlow(bool reset)
    {
        layout.Bind(draft);
        canvas.Begin(
            layout.Positions,
            layout.Save,
            (node, open) => Inspect(node, keepGroup: true, openInspector: open),
            draft == null ? "Open XML to repair this event." : null
        );
        if (draft == null)
        {
            canvas.End(null, reset);
            return;
        }

        XElement root = draft.Event;
        canvas.Place(
            root,
            "WHEN",
            "Activation",
            ActivationSummary(),
            0,
            PhaseColor("Schedule"),
            null,
            default,
            fixedPosition: true
        );

        XElement previous = root;
        foreach (string slot in _bodySections)
        {
            XElement group = root.Element(slot);
            if (group == null)
                continue;
            IEnumerable<XElement> blocks =
                slot == "Conditionals" ? new[] { group } : group.Elements();
            foreach (XElement block in blocks)
            {
                RenderBlock(block, 0, slot);
                canvas.Connect(previous, block);
                previous = block;
            }
        }

        foreach (var (block, section) in layout.Staged)
        {
            canvas.Place(
                block,
                "UNCONNECTED",
                StagedCaption(block, section),
                string.Empty,
                0,
                PhaseColor(section),
                null,
                default
            );
            canvas.OfferConnection(block, () => PickConnection(block));
        }
        canvas.End(CanvasSelection(selection), reset);
    }

    /// <summary>
    /// Draws one authored block and connects its expanded children.
    /// </summary>
    /// <param name="node">The block to render.</param>
    /// <param name="depth">Its nesting within the canvas.</param>
    /// <param name="slot">The role of its containing collection.</param>
    /// <param name="label">An optional label for a branch or activation path.</param>
    private void RenderBlock(XElement node, int depth, string slot, string label = null)
    {
        string name = node.Name.LocalName;
        XmlSchemaType type = draft.TypeOf(node);
        XElement[] children = node.Elements()
            .Where(child =>
                catalog.Child(type, child.Name.LocalName) is not { IsScalar: true, Repeats: false }
            )
            .ToArray();

        (Action Toggle, bool Expanded) disclosure = children.Any(child =>
            catalog.Child(type, child.Name.LocalName) is not { } field
            || !catalog.IsSlotWrapper(field)
            || child.HasElements
        )
            ? Expansion(
                node,
                (depth == 0 || node.Parent?.Parent == draft.Event) && name != "SendMessage"
            )
            : default;
        XElement image = node.Element("BackgroundImage");
        string path = (string)image?.Attribute("Path") ?? (string)image?.Element("Path");
        Texture media = string.IsNullOrEmpty(path) ? null : assets?.GetTexture(path);
        canvas.Place(
            node,
            label ?? PhaseLabel(slot),
            BlockCaption(node),
            Summary(node, type),
            depth,
            PhaseColor(slot),
            media,
            disclosure
        );
        if (disclosure.Toggle != null && !disclosure.Expanded)
            return;

        foreach (XElement child in children)
        {
            EventScriptField field = catalog.Child(type, child.Name.LocalName);
            if (field != null && catalog.IsSlotWrapper(field))
            {
                XElement parent = node;
                bool runsActions = field.Type.Name == "ActionsType";
                foreach (XElement block in child.Elements())
                {
                    RenderBlock(
                        block,
                        depth + 1,
                        field.Name,
                        EventScriptNaming.Section(name, field.Name).ToUpperInvariant()
                    );
                    canvas.Connect(
                        parent,
                        block,
                        !runsActions ? ContentEventConnector.Kind.Member
                            : parent == node ? ContentEventConnector.Kind.Branch
                            : ContentEventConnector.Kind.Sequence
                    );
                    if (runsActions)
                        parent = block;
                }
            }
            else
            {
                string childRole = name switch
                {
                    "All" or "Any" or "Not" or "Xor" or "Conditionals" => "Conditionals",
                    _ => child.Name.LocalName,
                };
                RenderBlock(child, depth + 1, childRole, PhaseLabel(childRole));
                canvas.Connect(node, child, ContentEventConnector.Kind.Member);
            }
        }
    }

    /// <summary>
    /// Supplies the command to fold or reveal the block's connected cards.
    /// </summary>
    /// <param name="node">The branch or group card.</param>
    /// <param name="initiallyOpen">Its default expansion state.</param>
    /// <returns>The disclosure action and current state.</returns>
    private (Action, bool) Expansion(XElement node, bool initiallyOpen)
    {
        bool open = expansion.GetValueOrDefault(node, initiallyOpen);
        return (
            () =>
            {
                CommitFocused();
                expansion[node] = !open;
                if (open && selection?.Ancestors().Contains(node) == true)
                {
                    selection = node;
                    RenderInspector();
                }
                RenderFlow(false);
            },
            open
        );
    }

    /// <summary>
    /// Labels a card by its role in the event.
    /// </summary>
    /// <param name="slot">The owning collection or object.</param>
    /// <returns>The canvas label.</returns>
    private static string PhaseLabel(string slot) =>
        slot switch
        {
            "Conditionals" => "ONLY IF",
            "Until" => "STOP WHEN",
            "Actions" or "Else" or "OnSuccess" or "OnFailure" => "THEN",
            "Bindings" => "BIND",
            _ => "",
        };

    /// <summary>
    /// Identifies the block using the meaning of its concrete declaration.
    /// </summary>
    /// <param name="node">The authored block.</param>
    /// <returns>The card and inspector caption.</returns>
    private string BlockCaption(XElement node) =>
        node.Name.LocalName switch
        {
            "Bind" when draft.TypeOf(node)?.Name == "TriggerArgumentBindingType" =>
                "Capture result argument",
            "Triggers" => "Any trigger may match",
            "Conditionals" when node.Parent == draft.Event => "All event conditions must pass",
            _ => EventScriptNaming.Block(node.Name.LocalName),
        };

    /// <summary>
    /// Colors cards and palette entries according to their phase.
    /// </summary>
    /// <param name="slot">The owning collection or object.</param>
    /// <returns>The phase stripe color.</returns>
    private static Color PhaseColor(string slot) =>
        slot switch
        {
            "Schedule" or "Triggers" => new Color32(218, 178, 111, 255),
            "Conditionals" or "Until" => new Color32(143, 176, 207, 255),
            "Actions" or "Else" or "OnSuccess" or "OnFailure" => new Color32(168, 201, 160, 255),
            "Bindings" or "ForEach" => new Color32(150, 197, 193, 255),
            _ => new Color32(187, 162, 211, 255),
        };

    /// <summary>
    /// Lists the root binding, condition, or action blocks selected by the palette controls.
    /// </summary>
    private void RenderPalette()
    {
        if (!palette.gameObject.activeInHierarchy)
        {
            paletteCatalog = null;
            return;
        }
        paletteCatalog = catalog;
        Clear(paletteScroll);
        string name = _bodySections[paletteSection.value];
        EventScriptField container = catalog?.Child(catalog.EventType, name);
        if (container == null)
        {
            Fit(paletteScroll, true);
            return;
        }

        EventScriptSlot slot = new(container, catalog.Fields(container.Type));
        string query = paletteSearch.text.Trim();
        var groups = MatchingOptions("GameEvent", slot, query)
            .GroupBy(field => EventScriptNaming.Group(name, field.Name))
            .ToArray();
        foreach (var group in groups)
        {
            if (group.Key != null)
                Row(paletteScroll, group.Key, string.Empty, 27);
            foreach (EventScriptField field in group)
            {
                ContentEventPaletteButton item = Instantiate(
                    paletteTemplate,
                    paletteScroll.ScrollArea.ContentRoot
                );
                item.name = "Palette-" + field.Name;
                item.gameObject.SetActive(true);
                string title = EventScriptNaming.Option("GameEvent", name, field);
                Color color = PhaseColor(name);
                item.Configure(
                    title,
                    color,
                    () => InsertBlock(draft?.Event, slot, field),
                    pointer => canvas.PreviewPaletteCard(title, color, pointer),
                    pointer =>
                    {
                        if (canvas.TryDrop(pointer, out Vector2 point))
                            StageBlock(name, field, point);
                    },
                    canvas.ClearPalettePreview
                );
            }
        }
        if (groups.Length == 0)
            Row(paletteScroll, "No matching blocks", string.Empty, 40);
        Fit(paletteScroll, true);
    }

    /// <summary>
    /// Places a palette card on the canvas before choosing where it belongs in the event.
    /// </summary>
    /// <param name="section">The palette section the card came from.</param>
    /// <param name="field">The exact schema declaration of the block.</param>
    /// <param name="point">The position where the card was dropped.</param>
    private void StageBlock(string section, EventScriptField field, Vector2 point)
    {
        CommitFocused();
        if (draft == null)
            return;
        XElement block = draft.CreateBlock(field);
        layout.Staged.Add(block, section);
        RevealBlock(block, bringIntoView: false);
        canvas.MoveToDrop(block, point);
    }

    /// <summary>
    /// Finds a staged block's definition in the palette collection it came from.
    /// </summary>
    /// <param name="block">The staged block.</param>
    /// <param name="section">Its palette collection.</param>
    /// <returns>The schema field associated with the card.</returns>
    private EventScriptField StagedField(XElement block, string section) =>
        catalog.Child(catalog.Child(catalog.EventType, section)?.Type, block.Name.LocalName);

    /// <summary>
    /// Displays the palette name for a staged block on the canvas and in the inspector.
    /// </summary>
    /// <param name="block">The staged block.</param>
    /// <param name="section">Its palette collection.</param>
    /// <returns>The card's human-readable title.</returns>
    private string StagedCaption(XElement block, string section) =>
        EventScriptNaming.Option("GameEvent", section, StagedField(block, section));

    /// <summary>
    /// Lets the author connect a staged block by clicking its destination card.
    /// </summary>
    /// <param name="block">The staged block to wire.</param>
    private void PickConnection(XElement block)
    {
        if (canvas.IsConnecting)
            return;
        CommitFocused();
        if (draft == null || !layout.Staged.TryGetValue(block, out string section))
            return;
        SelectBlock(block);
        connectionChoices = null;
        if (narrow)
            inspecting = false;
        EventScriptField source = StagedField(block, section);
        canvas.StartConnection(
            block,
            target => draft.Connections(target, source).Any(),
            target => ConnectTo(block, target)
        );
        RenderInspector();
    }

    /// <summary>
    /// Connects a staged block to a destination or offers its available slots.
    /// </summary>
    /// <param name="block">The staged block to wire.</param>
    /// <param name="target">The card the author clicked while holding the wire.</param>
    private void ConnectTo(XElement block, XElement target)
    {
        if (draft == null || !layout.Staged.TryGetValue(block, out string section))
            return;
        EventScriptConnection[] choices = draft
            .Connections(target, StagedField(block, section))
            .ToArray();
        if (choices.Length == 0)
            return;
        canvas.CancelConnection();
        SelectBlock(block);
        connectionChoices = choices;
        if (connectionChoices.Length == 1)
            CompleteConnection(block, connectionChoices[0]);
        else
            RenderInspector();
    }

    /// <summary>
    /// Attaches the staged element and keeps its placement as the event flow is redrawn.
    /// </summary>
    /// <param name="block">The staged element to attach.</param>
    /// <param name="connection">The selected sequence position or slot.</param>
    private void CompleteConnection(XElement block, EventScriptConnection connection)
    {
        if (!layout.Staged.ContainsKey(block) || draft.Connect(connection, block) == null)
            return;
        layout.Staged.Remove(block);
        RefreshAfterEdit(block);
    }

    /// <summary>
    /// Searches a slot by its block titles, serialized names, and available groups.
    /// </summary>
    /// <param name="owner">The type of block owning the slot.</param>
    /// <param name="slot">The position whose options are displayed.</param>
    /// <param name="query">The current search text.</param>
    /// <returns>The matching declarations in schema order.</returns>
    private static IEnumerable<EventScriptField> MatchingOptions(
        string owner,
        EventScriptSlot slot,
        string query
    ) =>
        slot.Options.Where(field =>
            EventScriptNaming
                .Option(owner, slot.Name, field)
                .Contains(query, StringComparison.OrdinalIgnoreCase)
            || field.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || EventScriptNaming
                .Group(slot.Name, field.Name)
                ?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
        );

    /// <summary>
    /// Describes a slot's evaluation rule or the number of entries it requires.
    /// </summary>
    /// <param name="owner">The block declaring the slot.</param>
    /// <param name="slot">The position being described.</param>
    /// <returns>The constraint or evaluation rule to display.</returns>
    private string SlotDetail(XElement owner, EventScriptSlot slot)
    {
        if (!draft.CanOpenSlot(owner, slot))
            return "Requires a recurring schedule";
        string name = owner.Name.LocalName;
        string hint = EventScriptNaming.SlotHint(name, slot.Name);
        if (hint.Length > 0)
            return hint;
        if (slot.IsChoice)
            return "Choose one source";
        if (slot.Repeats && slot.Minimum > 0)
        {
            XElement parent = slot.Parent(owner);
            int count =
                parent
                    ?.Elements()
                    .Count(entry => slot.Options.Any(field => field.Name == entry.Name))
                ?? 0;
            if (count >= slot.Minimum)
                return string.Empty;
            string minimum =
                slot.Minimum == 1
                    ? "one"
                    : slot.Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return parent == null && slot.Container is { IsRequired: false }
                ? $"If used, add at least {minimum}"
                : $"Add at least {minimum}";
        }
        return slot.Minimum > 0 ? "Required" : string.Empty;
    }

    /// <summary>
    /// Adds a block through the receiving slot and confirms replacements.
    /// </summary>
    /// <param name="owner">The block receiving the addition.</param>
    /// <param name="slot">The receiving schema position.</param>
    /// <param name="field">Its schema declaration.</param>
    private void InsertBlock(XElement owner, EventScriptSlot slot, EventScriptField field)
    {
        CommitFocused();
        if (owner == null || draft == null || owner.AncestorsAndSelf().Last() != draft.Event)
            return;
        IReadOnlyList<XObject> replaced = draft.ReplacedByChoice(owner, slot, field);
        Action insert = () =>
        {
            XElement added = draft?.Choose(owner, slot, field);
            if (added != null)
                RefreshAfterEdit(
                    (owner == draft.Event && slot.Name == "ForEach")
                    || owner == draft.Event.Element("ForEach")
                        ? draft.Event
                        : added
                );
        };
        if (replaced.Count == 0)
            insert();
        else
            confirmation.Show(
                "Replace "
                    + string.Join(
                        " and ",
                        replaced.Select(entry =>
                            EventScriptNaming.Block(
                                entry is XElement element
                                    ? element.Name.LocalName
                                    : ((XAttribute)entry).Name.LocalName
                            )
                        )
                    )
                    + "?",
                "Replace",
                insert
            );
    }

    /// <summary>
    /// Summarizes the block's authored values with readable content names.
    /// </summary>
    /// <param name="node">The block whose summary is shown.</param>
    /// <param name="type">The block's schema type.</param>
    /// <returns>The compact summary.</returns>
    private string Summary(XElement node, XmlSchemaType type)
    {
        if (type?.Datatype != null)
            return node.Value;
        if (node.Name == "Outcome" && (string)node.Attribute("Weight") is { } weight)
            return "Weight " + weight;
        if (node.Name == "Bind" && (string)node.Attribute("As") is { Length: > 0 } alias)
            return (string)node.Attribute("Argument") is { Length: > 0 } argument
                ? EventScriptNaming.Humanize(argument) + " → " + alias
                : alias;
        string ticks = (string)node.Attribute("Ticks") ?? (string)node.Attribute("Tick");
        if (node.Name.LocalName is "At" or "Every" && !string.IsNullOrEmpty(ticks))
            return ticks + " ticks";
        string minimum = (string)node.Attribute("MinimumTicks");
        string maximum = (string)node.Attribute("MaximumTicks");
        if (minimum != null && maximum != null)
            return minimum + " to " + maximum + " ticks";
        string subject = (string)node.Element("Subject");
        if (!string.IsNullOrWhiteSpace(subject))
        {
            string recipient = references.NameOf(
                (string)node.Attribute("RecipientFactionInstanceID")
            );
            return string.IsNullOrWhiteSpace(recipient) ? subject : subject + "  ·  " + recipient;
        }
        return string.Join(
            "  ·  ",
            catalog
                .Fields(type)
                .Where(field => field.IsScalar && !field.Repeats)
                .Select(field => (field.Name, Value: EventScriptAuthoring.ReadValue(node, field)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Value))
                .Select(item =>
                    item.Name.EndsWith("ID", StringComparison.Ordinal)
                        ? references.NameOf(item.Value)
                        : item.Value
                )
                .Distinct(StringComparer.Ordinal)
                .Take(4)
        );
    }

    /// <summary>
    /// Selects a block while keeping the flow at its current scroll position.
    /// </summary>
    /// <param name="node">The inspected block, or null for the event settings.</param>
    /// <param name="keepGroup">Whether to retain the selection already made on the canvas.</param>
    /// <param name="openInspector">Whether to switch to details in the compact layout.</param>
    private void Inspect(XElement node, bool keepGroup = false, bool openInspector = true)
    {
        if (draft == null)
            return;
        CommitFocused();
        canvas.CancelConnection();
        connectionChoices = null;
        SelectBlock(node, keepGroup);
        if (narrow && !openInspector)
            inspecting = false;
        RenderInspector();
    }

    /// <summary>
    /// Changes the selected card and clears the inspector's schema picker.
    /// </summary>
    /// <param name="node">The inspected block, or null for event settings.</param>
    /// <param name="keepGroup">Whether to retain the current canvas selection.</param>
    private void SelectBlock(XElement node, bool keepGroup = false)
    {
        inspecting = true;
        compactPaletteOpen = false;
        inspectorChoice = null;
        selection = node;
        if (!keepGroup)
            canvas.SetSelection(CanvasSelection(node));
    }

    /// <summary>
    /// Displays the selected block's scalar fields, child slots, and ordering commands.
    /// </summary>
    private void RenderInspector()
    {
        Clear(inspectorScroll);
        earlierButton.gameObject.SetActive(false);
        laterButton.gameObject.SetActive(false);
        removeButton.gameObject.SetActive(false);
        inspectorBack.gameObject.SetActive(
            inspectorChoice != null
                || canvas.IsConnecting
                || connectionChoices != null
                || IsActivationDetail(selection)
        );
        inspectorSearch.gameObject.SetActive(inspectorChoice != null);
        UpdatePanes();
        RectTransform scrollRect = (RectTransform)inspectorScroll.transform;
        scrollRect.offsetMax = new Vector2(scrollRect.offsetMax.x, -54);
        if (inspectorChoice is { } choice)
        {
            scrollRect.offsetMax = new Vector2(scrollRect.offsetMax.x, -90);
            inspectorTitle.text = choice.Title;
            RenderChoices(choice.Owner, choice.Slot);
        }
        else if (selection == null)
        {
            inspectorTitle.text = "Event settings";
            if (draft != null)
                RenderFields(draft.Event, true);
        }
        else if (selection == draft.Event)
        {
            inspectorTitle.text = "Activation";
            RenderActivationInspector();
        }
        else if (layout.Staged.TryGetValue(selection, out string section))
        {
            scrollRect.offsetMax = new Vector2(scrollRect.offsetMax.x, -80);
            RenderStagedInspector(selection, section);
        }
        else
        {
            scrollRect.offsetMax = new Vector2(scrollRect.offsetMax.x, -80);
            RenderBlockInspector(selection);
        }
        Fit(inspectorScroll, true);
    }

    /// <summary>
    /// Gives a staged block instructions or an explicit choice of destination slot.
    /// </summary>
    /// <param name="block">The unconnected block.</param>
    /// <param name="section">Its palette collection.</param>
    private void RenderStagedInspector(XElement block, string section)
    {
        inspectorTitle.text = StagedCaption(block, section);
        removeButton.gameObject.SetActive(true);
        if (connectionChoices is { Length: > 0 })
        {
            foreach (EventScriptConnection connection in connectionChoices)
            {
                string caption =
                    connection.After != null ? "After " + BlockCaption(connection.After)
                    : connection.Container == null ? "Inside " + BlockCaption(connection.Owner)
                    : EventScriptNaming.Section(
                        connection.Owner.Name.LocalName,
                        connection.Container.Name
                    );
                Row(
                    inspectorScroll,
                    caption,
                    string.Empty,
                    42,
                    () => CompleteConnection(block, connection)
                );
            }
            return;
        }
        string hint = canvas.IsConnecting
            ? "Click a compatible card. Esc cancels."
            : "Click the dot to start a connection.";
        Row(inspectorScroll, "Unconnected", hint, 56);
    }

    /// <summary>
    /// Describes the configured activation on its fixed canvas card.
    /// </summary>
    /// <returns>The chosen schedule or the trigger list summary.</returns>
    private string ActivationSummary()
    {
        XElement root = draft.Event;
        if (root.Element("Triggers") is { } triggers)
        {
            XElement[] entries = triggers.Elements().ToArray();
            return entries.Length switch
            {
                0 => "Add a gameplay trigger",
                1 => BlockCaption(entries[0]),
                _ => $"Any of {entries.Length} gameplay triggers",
            };
        }
        XElement schedule = root.Element("Schedule")?.Elements().FirstOrDefault();
        if (schedule == null)
            return "Choose a schedule or gameplay trigger";
        string title = BlockCaption(schedule);
        string values = Summary(schedule, draft.TypeOf(schedule));
        if (!string.IsNullOrEmpty(values))
            title += " · " + values;
        if (root.Element("ForEach") != null)
            title += "\nOne schedule per target";
        return title;
    }

    /// <summary>
    /// Shows the activation mode and its configured schedule or alternative triggers.
    /// </summary>
    private void RenderActivationInspector()
    {
        XElement root = draft.Event;
        EventScriptSlot[] slots = draft.Slots(root).ToArray();
        EventScriptSlot scheduleSlot = slots.FirstOrDefault(slot => slot.Name == "Schedule");
        EventScriptSlot triggerSlot = slots.FirstOrDefault(slot => slot.Name == "Triggers");
        XElement schedule = root.Element("Schedule")?.Elements().FirstOrDefault();
        XElement triggers = root.Element("Triggers");
        RenderActivationDropdown(root, scheduleSlot, triggerSlot, triggers ?? schedule);
        if (triggers != null && triggerSlot != null)
        {
            Row(
                inspectorScroll,
                "Add trigger",
                string.Empty,
                38,
                () => OpenChoices(root, triggerSlot, "Choose a gameplay trigger")
            );
            foreach (XElement trigger in triggers.Elements())
                InspectRow(trigger);
            return;
        }
        if (schedule == null)
            return;
        RenderFields(schedule, false);
        RenderChildCommands(schedule);
        EventScriptSlot scope = slots.FirstOrDefault(slot => slot.Name == "ForEach");
        if (scope != null && draft.CanOpenSlot(root, scope))
            RenderScope(root, scope);
    }

    /// <summary>
    /// Offers the activation types directly above their settings.
    /// </summary>
    /// <param name="root">The event whose activation is being edited.</param>
    /// <param name="schedules">The available schedule declarations.</param>
    /// <param name="triggers">The gameplay trigger collection declaration.</param>
    /// <param name="configured">The activation currently in the draft.</param>
    private void RenderActivationDropdown(
        XElement root,
        EventScriptSlot schedules,
        EventScriptSlot triggers,
        XElement configured
    )
    {
        List<EventScriptField> modes = schedules?.Options.ToList() ?? new List<EventScriptField>();
        if (triggers != null)
            modes.Add(triggers.Container);
        int current = modes.FindIndex(field => field.Name == configured?.Name.LocalName);
        if (current < 0)
        {
            modes.Insert(0, null);
            current = 0;
        }

        TMP_Dropdown dropdown = Instantiate(
            activationTemplate,
            inspectorScroll.ScrollArea.ContentRoot
        );
        dropdown.name = activationTemplate.name;
        dropdown.ClearOptions();
        dropdown.AddOptions(
            modes.ConvertAll(field =>
                field == null ? "Choose activation"
                : field == triggers?.Container ? "Gameplay triggers"
                : EventScriptNaming.Block(field.Name)
            )
        );
        dropdown.SetValueWithoutNotify(current);
        dropdown.gameObject.SetActive(true);
        dropdown.onValueChanged.AddListener(index =>
        {
            EventScriptField mode = modes[index];
            if (mode == null || draft?.Event != root)
                return;
            CommitFocused();
            XElement activation =
                mode == triggers?.Container
                    ? draft.SetActivation(mode, null)
                    : draft.SetActivation(schedules.Container, mode);
            if (activation != null)
                RefreshAfterEdit(root);
        });
    }

    /// <summary>
    /// Configures the selector and alias for a per-target recurring schedule.
    /// </summary>
    /// <param name="root">The event whose activation is being configured.</param>
    /// <param name="slot">The optional scope position.</param>
    private void RenderScope(XElement root, EventScriptSlot slot)
    {
        XElement scope = root.Element(slot.Name);
        Row(
            inspectorScroll,
            "Run for each",
            "One timer per target",
            52,
            first: scope == null
                ? ("Enable", () => InsertBlock(root, slot, slot.Options[0]))
                : (
                    "Remove",
                    () =>
                        confirmation.Show(
                            "Remove this target scope?",
                            "Remove",
                            () =>
                            {
                                if (draft?.Event != root || scope.Parent != root)
                                    return;
                                draft.Remove(scope);
                                RefreshAfterEdit(root);
                            }
                        )
                )
        );
        if (scope == null)
            return;

        EventScriptSlot targets = draft.Slots(scope).FirstOrDefault(item => item.Name == "From");
        if (targets == null)
            return;
        XElement selector = targets.Parent(scope)?.Elements().FirstOrDefault();
        Row(
            inspectorScroll,
            "Target selector",
            selector == null ? "Choose matching targets" : BlockCaption(selector),
            52,
            first: (
                selector == null ? "Choose" : "Change",
                () => OpenChoices(scope, targets, "Choose a target selector")
            )
        );
        RenderFields(scope, false);
        if (selector != null)
            RenderFields(selector, false);
    }

    /// <summary>
    /// Opens the valid choices for one nested slot in the right inspector.
    /// </summary>
    /// <param name="owner">The block receiving the new entry.</param>
    /// <param name="slot">The receiving position.</param>
    /// <param name="title">The choice panel's caption.</param>
    private void OpenChoices(XElement owner, EventScriptSlot slot, string title)
    {
        CommitFocused();
        inspectorChoice = (owner, slot, title);
        inspectorSearch.SetTextWithoutNotify(string.Empty);
        inspectorSearch.GetComponent<TextInputHistory>().ClearHistory();
        RenderInspector();
    }

    /// <summary>
    /// Lists the permitted additions or replacements for the selected inspector slot.
    /// </summary>
    /// <param name="owner">The block declaring the slot.</param>
    /// <param name="slot">The requested position.</param>
    private void RenderChoices(XElement owner, EventScriptSlot slot)
    {
        XElement parent = slot.Parent(owner);
        EventScriptField[] options = MatchingOptions(
                owner.Name.LocalName,
                slot,
                inspectorSearch.text.Trim()
            )
            .Where(field => slot.Repeats || !EventScriptSlot.HasEntry(parent, field))
            .ToArray();
        foreach (
            var group in options.GroupBy(field => EventScriptNaming.Group(slot.Name, field.Name))
        )
        {
            if (group.Key != null)
                Row(inspectorScroll, group.Key, string.Empty, 28);
            foreach (EventScriptField field in group)
                Row(
                    inspectorScroll,
                    EventScriptNaming.Option(owner.Name.LocalName, slot.Name, field),
                    string.Empty,
                    38,
                    () => InsertBlock(owner, slot, field)
                );
        }
        if (options.Length == 0)
            Row(
                inspectorScroll,
                string.IsNullOrWhiteSpace(inspectorSearch.text)
                    ? "This slot is configured"
                    : "No matching choices",
                string.Empty,
                40
            );
    }

    /// <summary>
    /// Returns from the right-side chooser or a nested activation setting.
    /// </summary>
    private void BackFromInspector()
    {
        if (canvas.IsConnecting || connectionChoices != null)
        {
            canvas.CancelConnection();
            connectionChoices = null;
            RenderInspector();
        }
        else if (inspectorChoice != null)
        {
            inspectorChoice = null;
            RenderInspector();
        }
        else if (IsActivationDetail(selection))
            Inspect(InspectorParent(selection));
    }

    /// <summary>
    /// Finds the next visible inspector owner for a nested block.
    /// </summary>
    /// <param name="node">The currently inspected block.</param>
    /// <returns>The owning block or the event's activation.</returns>
    private XElement InspectorParent(XElement node)
    {
        XElement parent = node.Parent;
        while (
            parent != null
            && catalog.Child(draft.TypeOf(parent.Parent), parent.Name.LocalName) is { } field
            && catalog.IsSlotWrapper(field)
        )
            parent = parent.Parent;
        return parent == null || parent.Parent == draft.Event.Element("Schedule")
            ? draft.Event
            : parent;
    }

    /// <summary>
    /// Checks whether a block is configured through the activation inspector.
    /// </summary>
    /// <param name="node">The block being inspected.</param>
    /// <returns>Whether the block belongs to the activation.</returns>
    private bool IsActivationDetail(XElement node) =>
        node?.AncestorsAndSelf()
            .Any(entry =>
                entry.Parent == draft?.Event
                && entry.Name.LocalName is "Schedule" or "Triggers" or "ForEach"
            ) == true;

    /// <summary>
    /// Finds the canvas card to highlight for the selected inspector content.
    /// </summary>
    /// <param name="node">The inspected block.</param>
    /// <returns>The visible card's element.</returns>
    private XElement CanvasSelection(XElement node) =>
        IsActivationDetail(node) ? draft.Event : node;

    /// <summary>
    /// Renders a block's controls and its available structural edits.
    /// </summary>
    /// <param name="node">The block being inspected.</param>
    private void RenderBlockInspector(XElement node)
    {
        inspectorTitle.text = BlockCaption(node);
        XmlSchemaType parent = draft.TypeOf(node.Parent);
        bool ordered = catalog.Child(parent, node.Name.LocalName)?.Repeats == true;
        earlierButton.gameObject.SetActive(ordered);
        laterButton.gameObject.SetActive(ordered);
        earlierButton.interactable = draft.MoveTarget(node, -1) != null;
        laterButton.interactable = draft.MoveTarget(node, 1) != null;
        removeButton.gameObject.SetActive(true);
        XmlSchemaType type = draft.TypeOf(node);
        if (type == null)
            Row(
                inspectorScroll,
                "Edit in XML",
                "This element has no field definition in the event schema.",
                54
            );
        else if (type.Datatype != null)
            AddTextNodeField(node);
        else
        {
            RenderImagePreview(node);
            RenderFields(node, false);
            RenderChildCommands(node);
        }
    }

    /// <summary>
    /// Shows authored message artwork when the selected image has a resolvable pack path.
    /// </summary>
    /// <param name="node">The image block being inspected.</param>
    private void RenderImagePreview(XElement node)
    {
        if (node.Name.LocalName is not ("BackgroundImage" or "OverlayImage"))
            return;
        string path = (string)node.Attribute("Path") ?? (string)node.Element("Path");
        Texture2D texture = assets?.GetTexture(path);
        if (texture == null)
            return;
        Transform frame = Instantiate(
            previewTemplate.transform.parent,
            inspectorScroll.ScrollArea.ContentRoot
        );
        RawImage image = frame.GetComponentInChildren<RawImage>(true);
        image.texture = texture;
        image.GetComponent<AspectRatioFitter>().aspectRatio = (float)texture.width / texture.height;
        frame.gameObject.SetActive(true);
    }

    /// <summary>
    /// Creates controls for scalar fields available in the selected schema slot.
    /// </summary>
    /// <param name="node">The owning block.</param>
    /// <param name="eventSettings">Whether the owner is the event itself.</param>
    private void RenderFields(XElement node, bool eventSettings)
    {
        string owner = node.Name.LocalName;
        XmlSchemaType type = draft.TypeOf(node);
        IEnumerable<EventScriptField> fields = draft.ScalarFields(node);
        if (eventSettings)
            fields = fields.OrderBy(field => field.Name == "InstanceID" ? 0 : 1);
        if (owner == "SendMessage")
            fields = fields.OrderBy(field =>
                field.Name switch
                {
                    "Subject" => 0,
                    "Body" => 1,
                    "Type" => 2,
                    "RecipientFactionInstanceID" or "RecipientFactionBinding" => 3,
                    _ => 4,
                }
            );

        foreach (EventScriptField field in fields)
        {
            string value = EventScriptAuthoring.ReadValue(node, field);
            IReadOnlyList<ContentEventReferences.Entry> known =
                field.Name == "Argument" && type.Name == "TriggerArgumentBindingType"
                    ? references.ForTriggerArgument(node, field)
                : field.Type.Name == "BindingNameType" && field.Name != "As"
                    ? references.ForBindings(draft.Event, node)
                : field.Options.Count > 0
                    ? field
                        .Options.Select(option => new ContentEventReferences.Entry(
                            option,
                            EventScriptNaming.Humanize(option)
                        ))
                        .ToArray()
                : references.For(owner, field.Name);
            if (field.Type.Datatype.TypeCode == XmlTypeCode.Boolean)
                value =
                    value == "1" ? "true"
                    : value == "0" ? "false"
                    : value;
            ContentEventFieldRow row = Instantiate(
                fieldTemplate,
                inspectorScroll.ScrollArea.ContentRoot
            );
            row.name = "EventField-" + field.Name;
            row.gameObject.SetActive(true);
            row.Bind(
                EventScriptNaming.Field(owner, field.Name),
                value,
                field.DefaultValue != null ? "Default (" + field.DefaultValue + ")"
                    : value == string.Empty && field.Choice != null ? "Enter a value"
                    : field.IsRequired ? "Required"
                    : "Unset",
                known,
                field.Options.Count == 0 && known.Count > 0,
                field.Name is "Body" or "Text",
                changed =>
                {
                    if (!draft.SetValue(node, field, changed))
                        return;
                    WriteDraft();
                    if (IsActivationDetail(node))
                        canvas.SetSummary(draft.Event, ActivationSummary());
                    else
                        canvas.SetSummary(node, Summary(node, type));
                    if (owner is "BackgroundImage" or "OverlayImage")
                    {
                        RenderFlow(false);
                        RenderInspector();
                    }
                    if (
                        string.IsNullOrEmpty(changed)
                        && draft
                            .Slots(node)
                            .Any(slot => slot.IsChoice && slot.Options.Contains(field))
                    )
                    {
                        RenderInspector();
                    }
                }
            );
        }
    }

    /// <summary>
    /// Binds one scalar collection entry to its own editable value.
    /// </summary>
    /// <param name="node">The repeated scalar element.</param>
    private void AddTextNodeField(XElement node)
    {
        ContentEventFieldRow row = Instantiate(
            fieldTemplate,
            inspectorScroll.ScrollArea.ContentRoot
        );
        row.gameObject.SetActive(true);
        row.Bind(
            EventScriptNaming.Humanize(node.Name.LocalName),
            node.Value,
            "Enter a value",
            Array.Empty<ContentEventReferences.Entry>(),
            false,
            false,
            changed =>
            {
                node.Value = changed;
                WriteDraft();
                canvas.SetSummary(node, changed);
            }
        );
    }

    /// <summary>
    /// Shows the owning slots together with any configured child blocks.
    /// </summary>
    /// <param name="node">The inspected block.</param>
    private void RenderChildCommands(XElement node)
    {
        foreach (EventScriptSlot slot in draft.Slots(node))
        {
            string caption = EventScriptNaming.Section(node.Name.LocalName, slot.Name);
            Row(
                inspectorScroll,
                caption,
                SlotDetail(node, slot),
                44,
                () => OpenChoices(node, slot, caption)
            );
            XElement parent = slot.Parent(node);
            if (parent == null)
                continue;
            foreach (
                XElement entry in parent
                    .Elements()
                    .Where(entry =>
                        slot.Options.Any(field =>
                            field.Name == entry.Name && (!field.IsScalar || field.Repeats)
                        )
                    )
            )
            {
                InspectRow(entry);
            }
        }
    }

    /// <summary>
    /// Displays an existing block as a link to its inspector.
    /// </summary>
    /// <param name="node">The configured block.</param>
    private void InspectRow(XElement node) =>
        Row(
            inspectorScroll,
            BlockCaption(node),
            Summary(node, draft.TypeOf(node)),
            42,
            () => RevealBlock(node)
        );

    /// <summary>
    /// Moves the selected block within its ordered slot.
    /// </summary>
    /// <param name="direction">The direction, negative for earlier and positive for later.</param>
    private void Move(int direction)
    {
        if (selection != null && draft.Move(selection, direction))
            RefreshAfterEdit(selection);
    }

    /// <summary>
    /// Removes the selected block and its authored children.
    /// </summary>
    private void RemoveSelection()
    {
        XElement node = selection;
        if (node == null || node == draft.Event)
            return;
        if (layout.Staged.Remove(node))
        {
            layout.Positions.Remove(node);
            layout.Save();
            RevealBlock(draft.Event);
            return;
        }
        XElement target = IsActivationDetail(node)
            ? InspectorParent(node)
            : node.ElementsAfterSelf().FirstOrDefault(canvas.Contains)
                ?? node.ElementsBeforeSelf().LastOrDefault(canvas.Contains)
                ?? node.Ancestors().FirstOrDefault(canvas.Contains)
                ?? InspectorParent(node);
        foreach (XElement removed in node.DescendantsAndSelf())
        {
            expansion.Remove(removed);
            layout.Positions.Remove(removed);
        }
        draft.Remove(node);
        RefreshAfterEdit(target);
    }

    /// <summary>
    /// Synchronizes a structural edit and reveals the affected block in the flow.
    /// </summary>
    /// <param name="node">The block to inspect after the edit.</param>
    private void RefreshAfterEdit(XElement node)
    {
        if (node == null)
            return;
        WriteDraft();
        RevealBlock(node);
    }

    /// <summary>
    /// Opens the containing branches and brings the selected card into view.
    /// </summary>
    /// <param name="node">The block to inspect.</param>
    /// <param name="bringIntoView">Whether to pan to the card if it is outside the view.</param>
    private void RevealBlock(XElement node, bool bringIntoView = true)
    {
        selection = node;
        inspecting = true;
        compactPaletteOpen = false;
        inspectorChoice = null;
        connectionChoices = null;
        foreach (XElement ancestor in node.Ancestors())
            expansion[ancestor] = true;
        RenderFlow(false);
        RenderInspector();
        if (bringIntoView)
            canvas.Reveal(node);
    }

    /// <summary>
    /// Updates the XML draft through its existing apply and history boundary.
    /// </summary>
    private void WriteDraft()
    {
        writingDraft = true;
        try
        {
            xml.SetDraftText(draft.Event.ToString());
            layout.Save();
        }
        finally
        {
            writingDraft = false;
        }
    }

    /// <summary>
    /// Instantiates a row in the palette or inspector.
    /// </summary>
    /// <param name="scroll">The list receiving the row.</param>
    /// <param name="caption">The row title.</param>
    /// <param name="detail">The optional description.</param>
    /// <param name="height">The row height.</param>
    /// <param name="click">The optional row action.</param>
    /// <param name="first">The primary slot command.</param>
    private void Row(
        ScrollAreaLayout scroll,
        string caption,
        string detail,
        float height,
        Action click = null,
        (string, Action) first = default
    )
    {
        ContentEventEditorRow row = Instantiate(rowTemplate, scroll.ScrollArea.ContentRoot);
        row.gameObject.SetActive(true);
        row.Bind(caption, detail, height, click, first);
    }

    /// <summary>
    /// Clears a list before rebuilding its controls.
    /// </summary>
    /// <param name="scroll">The list to clear.</param>
    private static void Clear(ScrollAreaLayout scroll)
    {
        Transform content = scroll.ScrollArea.ContentRoot;
        for (int index = content.childCount - 1; index >= 0; index--)
        {
            GameObject child = content.GetChild(index).gameObject;
            child.SetActive(false);
            if (Application.isPlaying)
                Destroy(child);
            else
                DestroyImmediate(child);
        }
    }

    /// <summary>
    /// Sizes a scroll area to the laid-out controls it contains.
    /// </summary>
    /// <param name="scroll">The list whose height changed.</param>
    /// <param name="reset">Whether to scroll to its top.</param>
    private static void Fit(ScrollAreaLayout scroll, bool reset)
    {
        RectTransform content = scroll.ScrollArea.ContentRoot;
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        scroll.SetContentHeight(LayoutUtility.GetPreferredHeight(content), reset);
    }
}
