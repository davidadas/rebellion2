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
    private const float _sideBySideWidth = 930;
    private const float _paletteWidth = 220;
    private const float _drawerWidth = 350;
    private const float _toolbarTop = 80;
    private const float _wideBodyTop = 54;
    private const float _narrowBodyTop = 87;
    private static readonly string[] _paletteSlots =
    {
        "Schedule",
        "Triggers",
        "Conditionals",
        "Actions",
        "Bindings",
    };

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
    private RectTransform inspector;

    [SerializeField]
    private ScrollAreaLayout inspectorScroll;

    [SerializeField]
    private TextMeshProUGUI inspectorTitle;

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
    private RectTransform picker;

    [SerializeField]
    private TextMeshProUGUI pickerTitle;

    [SerializeField]
    private TMP_InputField pickerSearch;

    [SerializeField]
    private Button pickerBack;

    [SerializeField]
    private ScrollAreaLayout pickerScroll;

    [SerializeField]
    private ContentEventEditorRow rowTemplate;

    [SerializeField]
    private ContentEventFieldRow fieldTemplate;

    [SerializeField]
    private RawImage previewTemplate;

    private readonly Dictionary<XElement, bool> expansion = new();
    private EventScriptCatalog catalog;
    private ContentEventReferences references;
    private ContentAssets assets;
    private EventScriptAuthoring draft;
    private XElement selection;
    private ActionDialogView confirmation;
    private string contentRoot;
    private string recordKey;
    private string pickerSlot;
    private IReadOnlyList<EventScriptField> pickerFields;
    private Action<EventScriptField> pick;
    private bool wired;
    private bool showingXml;
    private bool writingDraft;
    private bool narrow;
    private bool inspecting;
    private bool paletteHidden;
    private bool compactPaletteOpen;

    internal bool HasOpenChoice =>
        isActiveAndEnabled
        && (
            paletteSection.IsExpanded
            || inspectorScroll
                .ScrollArea.ContentRoot.GetComponentsInChildren<ContentEventFieldRow>()
                .Any(row => row.HasOpenChoice)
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

        bool sameEvent = record.Key == recordKey;
        recordKey = record.Key;
        if (!sameEvent)
        {
            selection = null;
            draft = null;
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
        if (wired)
            ClosePicker();
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Submits the focused inspector value before applying or leaving the draft.
    /// </summary>
    internal void CommitFocused()
    {
        if (!isActiveAndEnabled || showingXml)
            return;
        GameObject focused = EventSystem.current?.currentSelectedGameObject;
        if (focused?.transform.IsChildOf(transform) == true)
            focused.GetComponentInParent<ContentEventFieldRow>()?.CommitFocused();
    }

    /// <summary>
    /// Closes an open block picker when the workspace handles Escape.
    /// </summary>
    /// <returns>Whether a picker was dismissed.</returns>
    internal bool TryCancel()
    {
        if (!isActiveAndEnabled)
            return false;
        if (picker.gameObject.activeSelf)
        {
            ClosePicker();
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
    /// Connects the toolbar, draft and picker before they are used.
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
        settingsButton.onClick.AddListener(() => Inspect(draft?.Event));
        paletteButton.onClick.AddListener(TogglePalette);
        paletteSection.ClearOptions();
        paletteSection.AddOptions(
            new List<string> { "Schedules", "Triggers", "Conditions", "Actions", "Bindings" }
        );
        paletteSection.SetValueWithoutNotify(3);
        paletteSection.onValueChanged.AddListener(_ => RenderPalette());
        paletteSearch.onValueChanged.AddListener(_ => RenderPalette());
        applyButton.onClick.AddListener(xml.ApplyDraft);
        discardButton.onClick.AddListener(xml.DiscardDraft);
        earlierButton.onClick.AddListener(() => Move(-1));
        laterButton.onClick.AddListener(() => Move(1));
        removeButton.onClick.AddListener(RemoveSelection);
        pickerSearch.onValueChanged.AddListener(_ => RenderPicker());
        pickerBack.onClick.AddListener(ClosePicker);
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
        bool picking = picker.gameObject.activeSelf;
        bool details = inspecting || picking;
        bool showPalette = narrow ? compactPaletteOpen : !paletteHidden;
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
            Fit(paletteScroll, false);
        if (!inspectorWasOpen && inspectorScroll.gameObject.activeInHierarchy)
            Fit(inspectorScroll, false);
        flowButton.GetComponentInChildren<TMP_Text>().text =
            !showCanvas && !showingXml ? "Back" : "Canvas";
        settingsButton.interactable =
            draft != null && (selection != draft.Event || narrow && (!details || showPalette));
    }

    /// <summary>
    /// Opens or closes the block palette and uses the available width for the canvas.
    /// </summary>
    private void TogglePalette()
    {
        if (narrow)
        {
            compactPaletteOpen = !compactPaletteOpen;
            if (compactPaletteOpen)
                inspecting = false;
            ClosePicker();
        }
        else
        {
            paletteHidden = !paletteHidden;
            UpdatePanes();
        }
        if (palette.gameObject.activeInHierarchy)
            RenderPalette();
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
        ClosePicker();
        flow.gameObject.SetActive(!raw);
        xml.SetEventTextVisible(raw, _toolbarTop + (narrow ? _narrowBodyTop : _wideBodyTop));
        flowButton.interactable = catalog != null;
        activeFlowTab.gameObject.SetActive(!raw);
        activeXmlTab.gameObject.SetActive(raw);
        settingsButton.gameObject.SetActive(!raw);
        paletteButton.gameObject.SetActive(!raw);
        if (!raw)
            ReloadFlow(reset);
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
            RenderPalette();
            RenderInspector();
            return;
        }
        expansion.Clear();
        XElement previous = selection;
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
        selection = candidate?.Name == previous?.Name ? candidate : draft?.Event;
        ClosePicker();
        RenderFlow(reset);
        RenderPalette();
        RenderInspector();
    }

    /// <summary>
    /// Lays out the activation paths, shared conditions, and ordered actions.
    /// </summary>
    /// <param name="reset">Whether to frame the beginning of a new event.</param>
    private void RenderFlow(bool reset)
    {
        canvas.Begin(draft?.Event, reset, draft == null ? "Open XML to repair this event." : null);
        if (draft == null)
        {
            canvas.End(null, reset);
            return;
        }

        XElement root = draft.Event;
        List<XElement> activation = new();
        foreach (string slot in new[] { "Schedule", "Triggers" })
        foreach (XElement block in root.Element(slot)?.Elements() ?? Enumerable.Empty<XElement>())
        {
            RenderBlock(block, 0, slot, slot == "Triggers" ? "WHEN ANY TRIGGER MATCHES" : "WHEN");
            activation.Add(block);
        }

        if (root.Element("ForEach") is { } scope)
        {
            RenderBlock(scope, 1, "ForEach", "TARGET SCOPE");
            canvas.Connect(activation.FirstOrDefault(), scope);
        }

        XElement previous = null;
        foreach (string slot in new[] { "Bindings", "Conditionals", "Actions" })
        foreach (XElement block in root.Element(slot)?.Elements() ?? Enumerable.Empty<XElement>())
        {
            RenderBlock(block, 0, slot);
            if (previous != null)
                canvas.Connect(previous, block);
            else
                foreach (XElement start in activation)
                    canvas.Connect(start, block);
            previous = block;
        }

        canvas.End(selection, reset);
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

        (Action Toggle, bool Expanded) disclosure =
            children.Length == 0 ? default : Expansion(node, depth == 0 && name != "SendMessage");
        string path = (string)node.Element("BackgroundImage")?.Attribute("Path");
        Texture media = string.IsNullOrEmpty(path) ? null : assets?.GetTexture(path);
        canvas.Place(
            node,
            label ?? PhaseLabel(slot),
            EventScriptNaming.Block(name),
            Summary(node, type),
            depth,
            PhaseColor(slot),
            media,
            Inspect,
            disclosure
        );
        if (disclosure.Toggle != null && !disclosure.Expanded)
            return;

        foreach (XElement child in children)
        {
            EventScriptField field = catalog.Child(type, child.Name.LocalName);
            if (field != null && EventScriptNaming.IsSection(field.Name))
            {
                XElement parent = node;
                foreach (XElement block in child.Elements())
                {
                    RenderBlock(
                        block,
                        depth + 1,
                        field.Name,
                        EventScriptNaming.Section(name, field.Name).ToUpperInvariant()
                    );
                    canvas.Connect(parent, block);
                    if (field.Name is "Actions" or "Else" or "OnSuccess" or "OnFailure")
                        parent = block;
                }
            }
            else
            {
                RenderBlock(
                    child,
                    depth + 1,
                    name is "All" or "Any" or "Not" or "Xor" ? "Conditionals" : child.Name.LocalName
                );
                canvas.Connect(node, child);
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
            "Schedule" or "Triggers" => "WHEN",
            "Conditionals" or "Until" => "ONLY IF",
            "Actions" or "Else" or "OnSuccess" or "OnFailure" => "THEN",
            "Bindings" => "BIND",
            _ => string.Empty,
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
    /// Populates the draggable palette from the selected event section and current search.
    /// </summary>
    private void RenderPalette()
    {
        if (!palette.gameObject.activeInHierarchy)
            return;
        Clear(paletteScroll);
        string slot = _paletteSlots[paletteSection.value];
        EventScriptField container = draft == null ? null : catalog.Child(catalog.EventType, slot);
        if (container == null)
        {
            Fit(paletteScroll, true);
            return;
        }
        XElement parent = draft.Event.Element(slot);
        string current =
            slot == "Schedule" ? parent?.Elements().FirstOrDefault()?.Name.LocalName : null;
        string query = paletteSearch.text.Trim();
        IGrouping<string, EventScriptField>[] groups = catalog
            .Fields(container.Type)
            .Where(field =>
                !field.IsAttribute && field.Name != current && MatchesSearch(field, slot, query)
            )
            .GroupBy(field => EventScriptNaming.Group(slot, field.Name))
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (IGrouping<string, EventScriptField> group in groups)
        {
            if (group.Key != null)
                Row(paletteScroll, group.Key, string.Empty, 30);
            foreach (
                EventScriptField field in group.OrderBy(
                    field => EventScriptNaming.Block(field.Name),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            {
                ContentEventPaletteButton item = Instantiate(
                    paletteTemplate,
                    paletteScroll.ScrollArea.ContentRoot
                );
                item.name = "Palette-" + field.Name;
                item.gameObject.SetActive(true);
                item.Configure(
                    field.Name,
                    EventScriptNaming.Block(field.Name),
                    PhaseColor(slot),
                    _ => InsertPaletteBlock(container, field),
                    (_, pointer) =>
                    {
                        if (canvas.TryDrop(pointer, out Vector2 point))
                            InsertPaletteBlock(container, field, point);
                    }
                );
            }
        }
        if (groups.Length == 0)
            Row(paletteScroll, "No matching blocks", string.Empty, 38);
        Fit(paletteScroll, true);
    }

    /// <summary>
    /// Matches a block's caption, serialized name, or category against a search.
    /// </summary>
    /// <param name="field">The block declaration.</param>
    /// <param name="slot">The collection being searched.</param>
    /// <param name="query">The entered search text.</param>
    /// <returns>Whether to display the block.</returns>
    private static bool MatchesSearch(EventScriptField field, string slot, string query) =>
        EventScriptNaming.Block(field.Name).Contains(query, StringComparison.OrdinalIgnoreCase)
        || field.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
        || EventScriptNaming
            .Group(slot, field.Name)
            ?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Adds a palette block through the event authoring rules and confirms activation replacements.
    /// </summary>
    /// <param name="container">The top-level event section receiving the block.</param>
    /// <param name="field">Its schema declaration.</param>
    /// <param name="point">The optional drop position on the canvas.</param>
    private void InsertPaletteBlock(
        EventScriptField container,
        EventScriptField field,
        Vector2? point = null
    )
    {
        CommitFocused();
        if (container.Name is not ("Schedule" or "Triggers"))
        {
            RefreshAfterEdit(draft.Add(draft.Event, container, field), point);
            return;
        }

        IReadOnlyList<XElement> replaced = draft.ReplacedByActivation(container, field);
        if (replaced.Count == 0)
            RefreshAfterEdit(draft.SetActivation(container, field), point);
        else
            confirmation.Show(
                "Replace "
                    + string.Join(
                        " and ",
                        replaced.Select(element =>
                            element.Name == "ForEach"
                                ? "the target scope"
                                : "the current " + element.Name.LocalName.ToLowerInvariant()
                        )
                    )
                    + "?",
                "Replace",
                () => RefreshAfterEdit(draft.SetActivation(container, field), point)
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
    /// <param name="node">The inspected block or event root.</param>
    private void Inspect(XElement node)
    {
        if (node == null)
            return;
        CommitFocused();
        inspecting = true;
        compactPaletteOpen = false;
        ClosePicker();
        canvas.SetSelected(selection, false);
        selection = node;
        canvas.SetSelected(node, true);
        RenderInspector();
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
        if (selection == null)
        {
            inspectorTitle.text = "Event settings";
            Fit(inspectorScroll, true);
            return;
        }
        XElement node = selection;
        bool root = node == draft.Event;
        RectTransform scrollRect = (RectTransform)inspectorScroll.transform;
        scrollRect.offsetMax = new Vector2(scrollRect.offsetMax.x, root ? -54 : -80);
        inspectorTitle.text = root
            ? "Event settings"
            : EventScriptNaming.Block(node.Name.LocalName);
        UpdatePanes();
        XmlSchemaType type = draft.TypeOf(node);
        if (!root)
        {
            XmlSchemaType parent = draft.TypeOf(node.Parent);
            bool ordered = catalog.Child(parent, node.Name.LocalName)?.Repeats == true;
            earlierButton.gameObject.SetActive(ordered);
            laterButton.gameObject.SetActive(ordered);
            earlierButton.interactable = draft.MoveTarget(node, -1) != null;
            laterButton.interactable = draft.MoveTarget(node, 1) != null;
            removeButton.gameObject.SetActive(true);
        }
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
            RenderFields(node, type, root);
            if (root)
                RenderScopeCommand(node);
            else
                RenderChildCommands(node, type);
        }
        Fit(inspectorScroll, true);
    }

    /// <summary>
    /// Shows authored message artwork when the selected image has a resolvable pack path.
    /// </summary>
    /// <param name="node">The image block being inspected.</param>
    private void RenderImagePreview(XElement node)
    {
        if (node.Name.LocalName is not ("BackgroundImage" or "OverlayImage"))
            return;
        string path = (string)node.Attribute("Path");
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
    /// <param name="type">The owner's schema type.</param>
    /// <param name="eventSettings">Whether the owner is the event itself.</param>
    private void RenderFields(XElement node, XmlSchemaType type, bool eventSettings)
    {
        string owner = node.Name.LocalName;
        IEnumerable<EventScriptField> fields = catalog
            .Fields(type)
            .Where(field =>
                field.IsScalar
                && !field.Repeats
                && (
                    field.IsAttribute
                    || node.Element(field.Name) != null
                    || draft.CanAdd(node, type, field)
                )
            );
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
                field.Options.Count > 0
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
                    canvas.SetSummary(node, Summary(node, type));
                    if (
                        field.Choice != null
                        || field.Name == "Path" && owner is ("BackgroundImage" or "OverlayImage")
                    )
                        RenderInspector();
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
    /// Makes per-target scheduling available for the supported recurring modes.
    /// </summary>
    /// <param name="node">The event draft.</param>
    private void RenderScopeCommand(XElement node)
    {
        EventScriptField field = catalog.Child(catalog.EventType, "ForEach");
        if (node.Element("ForEach") is { } scope)
            Row(inspectorScroll, "Target scope", string.Empty, 40, () => RevealBlock(scope));
        else if (
            field != null
            && node.Element("Triggers") == null
            && node.Element("Schedule")
                ?.Elements()
                .Any(mode => EventScriptAuthoring.SupportsScope(mode.Name.LocalName)) == true
        )
            Row(
                inspectorScroll,
                "Set a target scope",
                "Run this schedule separately for each selected target.",
                54,
                () => RefreshAfterEdit(draft.Add(node, null, field))
            );
    }

    /// <summary>
    /// Exposes schema-backed nested blocks and section additions in the inspector.
    /// </summary>
    /// <param name="node">The inspected block.</param>
    /// <param name="type">The block's schema type.</param>
    private void RenderChildCommands(XElement node, XmlSchemaType type)
    {
        foreach (
            IGrouping<int, EventScriptField> slot in catalog
                .Fields(type)
                .Where(field => !field.IsAttribute && (!field.IsScalar || field.Repeats))
                .GroupBy(field => field.Order)
        )
        {
            EventScriptField first = slot.First();
            if (slot.Count() == 1 && EventScriptNaming.IsSection(first.Name) && !first.Repeats)
            {
                string caption = EventScriptNaming.Section(node.Name.LocalName, first.Name);
                (string, Action) command = AddCommand(node, first, "Add…");
                if (command.Item2 != null)
                    Row(inspectorScroll, caption, string.Empty, 40, first: command);
                continue;
            }
            if (slot.Count() == 1 && !first.Repeats && node.Element(first.Name) is { } child)
            {
                Row(
                    inspectorScroll,
                    EventScriptNaming.Block(first.Name),
                    Summary(child, first.Type),
                    42,
                    () => RevealBlock(child)
                );
                continue;
            }
            EventScriptField[] available = slot.Where(field => draft.CanAdd(node, type, field))
                .ToArray();
            if (available.Length > 0)
            {
                string caption =
                    available.Length == 1
                        ? "Add " + EventScriptNaming.Block(available[0].Name)
                        : "Add child block";
                Row(
                    inspectorScroll,
                    caption,
                    string.Empty,
                    39,
                    () =>
                        ChooseOrAdd(
                            caption,
                            node.Name.LocalName,
                            available,
                            field => RefreshAfterEdit(draft.Add(node, null, field))
                        )
                );
            }
        }
    }

    /// <summary>
    /// Creates a command to insert a child into the requested collection.
    /// </summary>
    /// <param name="owner">The block containing the collection.</param>
    /// <param name="container">The collection declaration.</param>
    /// <param name="caption">The visible command label.</param>
    /// <returns>The available command, or an empty command for a full or unknown collection.</returns>
    private (string, Action) AddCommand(XElement owner, EventScriptField container, string caption)
    {
        if (container == null)
            return default;
        XElement parent = owner.Element(container.Name);
        if (parent == null && !draft.CanAdd(owner, draft.TypeOf(owner), container))
            return default;
        EventScriptField[] options = catalog
            .Fields(container.Type)
            .Where(field => !field.IsAttribute && draft.CanAdd(parent, container.Type, field))
            .ToArray();
        if (options.Length == 0)
            return default;
        string title =
            "Add to "
            + EventScriptNaming.Section(owner.Name.LocalName, container.Name).ToLowerInvariant();
        return (
            caption,
            () =>
                ChooseOrAdd(
                    title,
                    container.Name,
                    options,
                    option => RefreshAfterEdit(draft.Add(owner, container, option))
                )
        );
    }

    /// <summary>
    /// Inserts an unambiguous choice or lets the author choose among alternatives.
    /// </summary>
    /// <param name="title">The picker caption.</param>
    /// <param name="slot">The role of the child blocks.</param>
    /// <param name="options">The permissible child declarations.</param>
    /// <param name="add">The operation to perform on selection.</param>
    private void ChooseOrAdd(
        string title,
        string slot,
        IReadOnlyList<EventScriptField> options,
        Action<EventScriptField> add
    )
    {
        CommitFocused();
        if (options.Count == 1)
            add(options[0]);
        else
            OpenPicker(title, slot, options, add);
    }

    /// <summary>
    /// Shows the searchable list of choices for a specific insertion point.
    /// </summary>
    /// <param name="title">The picker title.</param>
    /// <param name="slot">The receiving slot.</param>
    /// <param name="options">The available choices.</param>
    /// <param name="selected">The insertion callback.</param>
    private void OpenPicker(
        string title,
        string slot,
        IReadOnlyList<EventScriptField> options,
        Action<EventScriptField> selected
    )
    {
        CommitFocused();
        pickerTitle.text = title;
        pickerSlot = slot;
        pickerFields = options;
        pick = selected;
        pickerSearch.SetTextWithoutNotify(string.Empty);
        pickerSearch.GetComponent<TextInputHistory>().ClearHistory();
        compactPaletteOpen = false;
        inspector.gameObject.SetActive(false);
        picker.gameObject.SetActive(true);
        UpdatePanes();
        RenderPicker();
    }

    /// <summary>
    /// Rebuilds the available choices for the current search.
    /// </summary>
    private void RenderPicker()
    {
        Clear(pickerScroll);
        string query = pickerSearch.text.Trim();
        IGrouping<string, (EventScriptField Field, string Caption, string Group)>[] groups =
            pickerFields
                .Select(field =>
                    (
                        Field: field,
                        Caption: EventScriptNaming.Block(field.Name),
                        Group: EventScriptNaming.Group(pickerSlot, field.Name)
                    )
                )
                .Where(option =>
                    option.Caption.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || option.Field.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || option.Group?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
                )
                .GroupBy(option => option.Group)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        foreach (
            IGrouping<
                string,
                (EventScriptField Field, string Caption, string Group)
            > group in groups
        )
        {
            if (group.Key != null)
                Row(pickerScroll, group.Key, string.Empty, 32);
            foreach (
                (EventScriptField Field, string Caption, string Group) option in group.OrderBy(
                    item => item.Caption,
                    StringComparer.OrdinalIgnoreCase
                )
            )
                Row(pickerScroll, option.Caption, string.Empty, 37, () => pick(option.Field));
        }
        if (groups.Length == 0)
            Row(pickerScroll, "No matching blocks", string.Empty, 44);
        Fit(pickerScroll, true);
    }

    /// <summary>
    /// Returns to the inspector without altering the current draft.
    /// </summary>
    private void ClosePicker()
    {
        picker.gameObject.SetActive(false);
        inspector.gameObject.SetActive(true);
        UpdatePanes();
    }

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
        XElement target =
            node.ElementsAfterSelf().FirstOrDefault(canvas.Contains)
            ?? node.ElementsBeforeSelf().LastOrDefault(canvas.Contains)
            ?? node.Ancestors().FirstOrDefault(canvas.Contains)
            ?? draft.Event;
        foreach (XElement removed in node.DescendantsAndSelf())
            expansion.Remove(removed);
        draft.Remove(node);
        RefreshAfterEdit(target);
    }

    /// <summary>
    /// Synchronizes a structural edit and reveals the affected block in the flow.
    /// </summary>
    /// <param name="node">The block to inspect after the edit.</param>
    /// <param name="point">The drop location, when the block was dragged from the palette.</param>
    private void RefreshAfterEdit(XElement node, Vector2? point = null)
    {
        if (node == null)
            return;
        WriteDraft();
        RenderPalette();
        RevealBlock(node, point);
    }

    /// <summary>
    /// Opens the containing branches and brings the selected card into view.
    /// </summary>
    /// <param name="node">The block to inspect.</param>
    /// <param name="point">The drop location, when the block was dragged from the palette.</param>
    private void RevealBlock(XElement node, Vector2? point = null)
    {
        selection = node;
        inspecting = true;
        compactPaletteOpen = false;
        foreach (XElement ancestor in node.Ancestors())
            expansion[ancestor] = true;
        ClosePicker();
        RenderFlow(false);
        RenderInspector();
        if (point is Vector2 dropped)
            canvas.MoveToDrop(node, dropped);
        else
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
        }
        finally
        {
            writingDraft = false;
        }
    }

    /// <summary>
    /// Instantiates a row in the palette, picker, or inspector.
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
