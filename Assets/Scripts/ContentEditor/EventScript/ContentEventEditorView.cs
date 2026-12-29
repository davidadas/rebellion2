using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Rebellion.Gameplay.Scripting;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Edits a game's event draft through a draggable canvas and its block inspector.
/// </summary>
public sealed partial class ContentEventEditorView : UIBehaviour
{
    private const float _sideBySideWidth = 970;
    private const float _paletteWidth = 254;
    private const float _drawerWidth = 350;
    private static readonly string[] _bodySections = { "Bindings", "Conditionals", "Actions" };

    [SerializeField]
    private ContentEditorXmlView xml;

    [SerializeField]
    private RectTransform flow;

    [SerializeField]
    private RectTransform drawer;

    [SerializeField]
    private ContentEventCanvasView canvas;

    [SerializeField]
    private Button arrangeButton;

    [SerializeField]
    private RectTransform branchControls;

    [SerializeField]
    private Button expandBranchesButton;

    [SerializeField]
    private Button collapseBranchesButton;

    [SerializeField]
    private RectTransform palette;

    [SerializeField]
    private Button paletteButton;

    [SerializeField]
    private Button paletteBack;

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
    private SortableRowView orderRowTemplate;

    [SerializeField]
    private TextMeshProUGUI inspectorTitle;

    [SerializeField]
    private TextMeshProUGUI inspectorDescription;

    [SerializeField]
    private RectTransform inspectorCommands;

    [SerializeField]
    private Button inspectorBack;

    [SerializeField]
    private TMP_InputField inspectorSearch;

    [SerializeField]
    private Button detailsButton;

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
    private readonly List<(
        LayoutElement Layout,
        SortableRowView[] Rows,
        RectTransform[] Details,
        int Inset
    )> orderGroups = new();
    private readonly Stack<(XElement Node, float Scroll)> inspectorHistory = new();
    private EventScriptCatalog catalog;
    private EventScriptCatalog paletteCatalog;
    private ContentEventReferences references;
    private ContentAssets assets;
    private ContentPackEditorProject currentProject;
    private Action<string> previewAudio;
    private EventScriptAuthoring draft;
    private XElement selection;
    private CardReorderDrag orderDrag;
    private CardReorderMenu orderMenu;
    private ActionDialogView confirmation;
    private string contentRoot;
    private string projectRoot;
    private string recordKey;
    private ContentEventCanvasLayout layout;
    private (
        XElement Owner,
        EventScriptSlot Slot,
        string Title,
        float ScrollOffset
    )? inspectorChoice;
    private EventScriptConnection[] connectionChoices;
    private bool wired;
    private bool showingSource;
    private bool writingDraft;
    private bool narrow;
    private bool inspecting;
    private bool compactPaletteOpen;
    private bool? defaultExpansion;

    internal bool CanShowCanvas => catalog != null;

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
    /// <param name="showSource">Whether the Advanced tab is selected.</param>
    /// <param name="top">The bottom of the shared inspector tabs.</param>
    /// <param name="onPreviewAudio">Plays or stops a clip through the workspace's media preview.</param>
    internal void Show(
        ContentPackEditorProject project,
        ContentPackEditorRecord record,
        ContentAssets contentAssets,
        ActionDialogView dialog,
        bool showSource,
        float top,
        Action<string> onPreviewAudio
    )
    {
        if (canvas == null)
            return;
        Wire();
        confirmation = dialog;
        assets = contentAssets;
        currentProject = project;
        previewAudio = onPreviewAudio;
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
            inspectorHistory.Clear();
            messageExpansion.Clear();
            projectRoot = project.ProjectRootPath;
            selection = null;
            draft = null;
            inspectorChoice = null;
            inspecting = false;
            compactPaletteOpen = false;
            defaultExpansion = null;
        }
        if (!sameEvent || !layout.Matches(projectRoot, recordKey, record.Element))
            layout = new ContentEventCanvasLayout(projectRoot, recordKey, record.Element);
        gameObject.SetActive(true);
        UpdateLayout();
        ShowSection(showSource, top, reset: !sameEvent);
    }

    /// <summary>
    /// Hides the event presentation while the workspace switches records.
    /// </summary>
    internal void Hide()
    {
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Releases temporary inspector interactions when the editor is hidden.
    /// </summary>
    protected override void OnDisable()
    {
        inspectorHistory.Clear();
        CancelOrder();
        base.OnDisable();
    }

    /// <summary>
    /// Submits the focused inspector value before applying or leaving the draft.
    /// </summary>
    internal void CommitFocused()
    {
        if (!isActiveAndEnabled || showingSource)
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
        if (orderDrag?.IsDragging == true)
        {
            orderDrag.Cancel();
            FitOrderRows();
            return true;
        }
        if (orderMenu?.TryCancel() == true)
            return true;
        if (
            !showingSource
            && (inspectorChoice != null || canvas.IsConnecting || connectionChoices != null)
        )
        {
            BackFromInspector();
            return true;
        }
        if (narrow && !showingSource && (inspecting || compactPaletteOpen))
        {
            ShowFlow();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Deletes the selected cards or opens confirmation for a deletion affecting multiple blocks.
    /// </summary>
    /// <returns>Whether the current canvas selection handled Delete.</returns>
    internal bool TryDeleteSelectedCards()
    {
        return isActiveAndEnabled
            && !showingSource
            && !(narrow && compactPaletteOpen)
            && !HasOpenChoice
            && orderDrag?.IsDragging != true
            && !canvas.IsConnecting
            && connectionChoices == null
            && RequestRemoval(canvas.SelectedNodes, revealNeighbor: false);
    }

    /// <summary>
    /// Checks the live or saved canvas for blocks awaiting a connection.
    /// </summary>
    /// <param name="project">The owning project.</param>
    /// <param name="record">The event to check.</param>
    /// <returns>Whether the event has an unconnected card.</returns>
    internal bool HasUnconnectedCards(
        ContentPackEditorProject project,
        ContentPackEditorRecord record
    ) =>
        (
            project.ProjectRootPath == projectRoot && record.Key == recordKey
                ? layout
                : new ContentEventCanvasLayout(project.ProjectRootPath, record.Key, record.Element)
        ).HasUnconnectedCards;

    /// <summary>
    /// Carries the current placements to the XML revision the workspace is about to accept.
    /// </summary>
    /// <param name="record">The previous event record.</param>
    /// <param name="accepted">The validated replacement XML.</param>
    internal void StoreAppliedLayout(ContentPackEditorRecord record, XElement accepted)
    {
        if (catalog == null || layout == null || record.Key != recordKey)
            return;
        string nextKey =
            record.Catalog.Document.Address + "#" + (string)accepted.Element("InstanceID");
        layout.StoreApplied(projectRoot, nextKey, new EventScriptAuthoring(catalog, accepted));
    }

    /// <summary>
    /// Goes to the first card that is blocking the event from being saved.
    /// </summary>
    internal void RevealUnconnectedCard()
    {
        if (showingSource)
            return;
        XElement block = layout.Staged.Keys.FirstOrDefault();
        if (block == null || !canvas.Contains(block))
            return;
        Inspect(block, openInspector: false);
        canvas.Reveal(block);
    }

    /// <summary>
    /// Opens the inspector field at a rejected attribute's source position.
    /// </summary>
    /// <param name="line">The one-based line in the event XML.</param>
    /// <param name="position">The one-based column on that line.</param>
    /// <param name="message">The schema validation error.</param>
    /// <returns>The field error to display, or null when the position needs the XML editor.</returns>
    internal string RevealValidationField(int line, int position, string message)
    {
        if (showingSource || draft == null || line <= 0)
            return null;

        // Read positions from the rejected text. Canvas edits can move elements between lines.
        XElement source;
        try
        {
            source = XElement.Parse(xml.Text, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return null;
        }
        if (!XNode.DeepEquals(source, draft.Event))
            return null;
        foreach (
            var (element, owner) in source
                .DescendantsAndSelf()
                .Zip(draft.Event.DescendantsAndSelf(), (element, owner) => (element, owner))
        )
        {
            XAttribute attribute = element.Attributes().FirstOrDefault(AtError);
            bool missing = attribute == null;
            if (missing && !AtError(element))
                continue;

            EventScriptField field = draft
                .ScalarFields(owner)
                .FirstOrDefault(candidate =>
                    candidate.IsAttribute
                    && (
                        missing
                            ? candidate.IsRequired && owner.Attribute(candidate.Name) == null
                            : candidate.Name == attribute.Name
                    )
                );
            if (field == null)
                return null;

            canvas.CancelConnection();
            if (owner == draft.Event)
                Inspect(null);
            else if (owner.Parent == draft.Event.Element("Schedule"))
                RevealBlock(draft.Event);
            else
            {
                RevealBlock(owner, bringIntoView: false);
                canvas.Reveal(CanvasSelection(owner));
            }

            ScrollAreaView scroll = inspectorScroll.ScrollArea;
            ContentEventFieldRow row = scroll
                .ContentRoot.GetComponentsInChildren<ContentEventFieldRow>()
                .FirstOrDefault(item =>
                    item.Owner == owner && item.name == "EventField-" + field.Name
                );
            if (row == null)
                return null;
            Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                scroll.ContentRoot,
                row.transform
            );
            scroll.RevealContentRect(scroll.ContentRoot.rect.yMax - bounds.max.y, bounds.size.y);
            row.Focus();
            return missing
                ? $"Enter a value for {EventScriptNaming.Field(owner.Name.LocalName, field.Name)} under “{EventScriptNaming.Block(owner.Name.LocalName)}”."
                : message;
        }
        return null;

        bool AtError(IXmlLineInfo location) =>
            location.LineNumber == line && location.LinePosition == position;
    }

    /// <summary>
    /// Connects the workspace commands, draft, and palette before they are used.
    /// </summary>
    private void Wire()
    {
        if (wired)
            return;
        wired = true;
        detailsButton.onClick.AddListener(() => Inspect(null));
        paletteButton.onClick.AddListener(OpenPalette);
        paletteBack.onClick.AddListener(ShowFlow);
        arrangeButton.onClick.AddListener(canvas.Arrange);
        expandBranchesButton.onClick.AddListener(() => SetBranchExpansion(true));
        collapseBranchesButton.onClick.AddListener(() => SetBranchExpansion(false));
        paletteSection.ClearOptions();
        paletteSection.AddOptions(new List<string> { "Bindings", "Conditions", "Actions" });
        paletteSection.SetValueWithoutNotify(2);
        paletteSection.onValueChanged.AddListener(_ => RenderPalette());
        paletteSearch.onValueChanged.AddListener(_ => RenderPalette());
        inspectorBack.onClick.AddListener(BackFromInspector);
        inspectorSearch.onValueChanged.AddListener(_ => RenderInspector());
        inspectorScroll.WidthChanged += FitOrderRows;
        removeButton.onClick.AddListener(() =>
            RequestRemoval(new[] { selection }, revealNeighbor: true)
        );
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
    /// Animates the shared row drag preview while the order inspector is open.
    /// </summary>
    private void Update() => orderDrag?.Update(Time.unscaledDeltaTime);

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
    /// Fits the palette, canvas, and inspector in the available authoring width.
    /// </summary>
    private void UpdateLayout()
    {
        narrow = ((RectTransform)transform).rect.width < _sideBySideWidth;
        palette.anchorMax = narrow ? Vector2.one : Vector2.up;
        palette.offsetMin = Vector2.zero;
        palette.offsetMax = narrow ? Vector2.zero : new Vector2(_paletteWidth, 0);
        drawer.anchorMin = narrow ? Vector2.zero : Vector2.right;
        drawer.offsetMin = narrow ? Vector2.zero : new Vector2(-_drawerWidth, 0);
        drawer.offsetMax = Vector2.zero;
        paletteButton.gameObject.SetActive(narrow);
        paletteBack.gameObject.SetActive(narrow);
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
        RectTransform zoomControls = (RectTransform)branchControls.parent;
        float nextControlX = zoomControls.rect.width + 6f;
        float controlsWidth =
            nextControlX + branchControls.rect.width + zoomControls.anchoredPosition.x * 2f;
        branchControls.anchoredPosition =
            canvasRect.rect.width >= controlsWidth
                ? new Vector2(nextControlX, 0f)
                : new Vector2(0f, zoomControls.rect.height + 6f);
        drawer.gameObject.SetActive(!narrow || details && !showPalette);
        bool canGoBack =
            narrow
            || inspectorChoice != null
            || canvas.IsConnecting
            || connectionChoices != null
            || inspectorHistory.Count > 0
            || IsActivationDetail(selection);
        inspectorBack.gameObject.SetActive(canGoBack);
        LayoutInspector(canGoBack);
        if (!paletteWasOpen && palette.gameObject.activeInHierarchy)
        {
            if (paletteCatalog != catalog)
                RenderPalette();
            else
                Fit(paletteScroll, false);
        }
        if (!inspectorWasOpen && inspectorScroll.gameObject.activeInHierarchy)
            Fit(inspectorScroll, false);
        detailsButton.gameObject.SetActive(narrow && draft != null);
    }

    /// <summary>
    /// Fits the wrapped description below the title and places the controls beneath it.
    /// </summary>
    /// <param name="canGoBack">Whether the inspector shows a Back button.</param>
    private void LayoutInspector(bool canGoBack)
    {
        RectTransform descriptionRect = inspectorDescription.rectTransform;
        float descriptionHeight = inspectorDescription.gameObject.activeSelf
            ? Mathf.Ceil(
                inspectorDescription
                    .GetPreferredValues(
                        Mathf.Max(1, descriptionRect.rect.width),
                        float.PositiveInfinity
                    )
                    .y
            )
            : 0f;
        descriptionRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, descriptionHeight);
        inspectorCommands.anchoredPosition = new Vector2(0, descriptionRect.offsetMin.y - 4f);
        bool hasBlockCommands = selection != null && selection != draft?.Event;
        float inspectorTop =
            inspectorChoice != null ? 90f
            : canGoBack || hasBlockCommands ? 80f
            : 54f;
        RectTransform inspectorRect = (RectTransform)inspectorScroll.transform;
        inspectorRect.offsetMax = new Vector2(
            inspectorRect.offsetMax.x,
            -inspectorTop - descriptionHeight
        );
    }

    /// <summary>
    /// Opens the block palette in the compact workspace.
    /// </summary>
    private void OpenPalette()
    {
        compactPaletteOpen = true;
        inspecting = false;
        UpdatePanes();
    }

    /// <summary>
    /// Returns to the canvas from a compact pane.
    /// </summary>
    private void ShowFlow()
    {
        CommitFocused();
        inspecting = false;
        compactPaletteOpen = false;
        canvas.CancelConnection();
        connectionChoices = null;
        UpdatePanes();
    }

    /// <summary>
    /// Displays the canvas or source for the selected inspector tab.
    /// </summary>
    /// <param name="showSource">Whether to show the editable event source.</param>
    /// <param name="top">The bottom of the shared inspector tabs.</param>
    /// <param name="reset">Whether to return the flow to its beginning.</param>
    internal void ShowSection(bool showSource, float top, bool reset = false)
    {
        CommitFocused();
        CancelOrder();
        showingSource = showSource || !CanShowCanvas;
        if (showingSource)
        {
            inspecting = false;
            compactPaletteOpen = false;
        }
        inspectorChoice = null;
        canvas.CancelConnection();
        connectionChoices = null;
        ((RectTransform)transform).offsetMax = new Vector2(0, -top);
        flow.gameObject.SetActive(!showingSource);
        UpdatePanes();
        xml.ShowEventDraft(showingSource, () => layout.HasUnappliedStaging);
        if (!showingSource)
        {
            ReloadFlow(reset);
            if (paletteCatalog != catalog)
                RenderPalette();
        }
    }

    /// <summary>
    /// Refreshes the canvas after source edits, discard, or draft history.
    /// </summary>
    private void DraftChanged()
    {
        if (isActiveAndEnabled && !writingDraft && !showingSource)
            ReloadFlow(reset: false);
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
        messageExpansion.Clear();
        inspectorHistory.Clear();
        XElement previous = selection;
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
            previous == null ? null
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
        arrangeButton.interactable = draft != null;
        expandBranchesButton.interactable = draft != null;
        collapseBranchesButton.interactable = draft != null;
        layout.Bind(draft);
        canvas.Begin(
            draft?.Event,
            layout.Positions,
            () =>
            {
                if (!xml.HasDraft)
                    layout.Save();
            },
            (node, open) => Inspect(node, keepGroup: true, openInspector: open),
            draft == null ? "Open Advanced to repair this event." : null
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
            default
        );
        canvas.OfferOutputConnections(root, PickOutputConnection);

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

        foreach (var (block, slotPath) in layout.Staged)
        {
            EventScriptField field = StagedField(block, slotPath);
            canvas.Place(
                block,
                "UNCONNECTED",
                StagedCaption(block, slotPath, field),
                Summary(block, field?.Type),
                0,
                PhaseColor(
                    slotPath == ContentEventCanvasLayout.EventRootSlot
                        ? block.Name.LocalName
                        : slotPath.Split('/')[0]
                ),
                BlockMedia(block),
                default
            );
            if (field != null)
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
        var children = BlockChildren(node, type).ToArray();

        (Action Toggle, bool Expanded) disclosure = children.Any(child =>
            child.Field is not { } field
            || !catalog.IsSlotWrapper(field)
            || child.Element.HasElements
        )
            ? Expansion(node, depth == 0 || node.Parent?.Parent == draft.Event)
            : default;
        canvas.Place(
            node,
            label ?? PhaseLabel(slot),
            BlockCaption(node),
            Summary(node, type),
            depth,
            PhaseColor(slot),
            BlockMedia(node),
            disclosure
        );
        canvas.OfferConnection(node, () => PickConnection(node));
        canvas.OfferOutputConnections(node, PickOutputConnection);
        if (disclosure.Toggle != null && !disclosure.Expanded)
            return;

        foreach (var (child, field) in children)
        {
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
    /// Finds direct background or overlay artwork for the card's thumbnail.
    /// </summary>
    /// <param name="node">The block displayed on the canvas.</param>
    /// <returns>The referenced image, or null when the block has none.</returns>
    private Texture BlockMedia(XElement node)
    {
        string background = MessageAssetPath(node.Element("BackgroundImage"));
        string overlay = MessageAssetPath(node.Element("OverlayImage"));
        return TryGetArtwork(background) ?? TryGetArtwork(overlay);
    }

    /// <summary>
    /// Resolves authored artwork while keeping a draft with an invalid address editable.
    /// </summary>
    /// <param name="address">The authored content address.</param>
    /// <returns>The available texture, or null when its address is incomplete or invalid.</returns>
    private Texture2D TryGetArtwork(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;
        try
        {
            return assets?.GetTexture(address);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Finds nested block entries and surfaces their declarations, skipping inline scalar fields.
    /// </summary>
    /// <param name="node">The block owning the entries.</param>
    /// <param name="type">The block's schema declaration.</param>
    /// <param name="includeInlineDetails">Whether to include entries edited inside the owning card.</param>
    /// <returns>The child blocks and slot wrappers.</returns>
    private IEnumerable<(XElement Element, EventScriptField Field)> BlockChildren(
        XElement node,
        XmlSchemaType type,
        bool includeInlineDetails = false
    ) =>
        (
            !includeInlineDetails && EventScriptAuthoring.UsesInlineInspector(node)
                ? Enumerable.Empty<XElement>()
                : node.Elements()
        )
            .Select(child => (Element: child, Field: catalog.Child(type, child.Name.LocalName)))
            .Where(child => child.Field is not { IsScalar: true, Repeats: false });

    /// <summary>
    /// Folds or reveals all nested canvas cards and keeps the inspector on a visible card.
    /// </summary>
    /// <param name="expanded">Whether to open all branches.</param>
    private void SetBranchExpansion(bool expanded)
    {
        CommitFocused();
        defaultExpansion = expanded;
        expansion.Clear();
        inspectorChoice = null;
        connectionChoices = null;
        RenderFlow(false);
        XElement inspectedCard = CanvasSelection(selection);
        if (!expanded && inspectedCard != null && !canvas.Contains(inspectedCard))
        {
            selection = inspectedCard.Ancestors().FirstOrDefault(canvas.Contains);
            canvas.SetSelection(selection);
        }
        RenderInspector();
    }

    /// <summary>
    /// Supplies the command to fold or reveal the block's connected cards.
    /// </summary>
    /// <param name="node">The branch or group card.</param>
    /// <param name="initiallyOpen">Its default expansion state.</param>
    /// <returns>The disclosure action and current state.</returns>
    private (Action, bool) Expansion(XElement node, bool initiallyOpen)
    {
        bool open = expansion.GetValueOrDefault(node, defaultExpansion ?? initiallyOpen);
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
            "Conditionals"
                when node.Parent == draft.Event
                    || layout.Staged.GetValueOrDefault(node)
                        == ContentEventCanvasLayout.EventRootSlot =>
                "All event conditions must pass",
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
        var groups = ChoiceGroups("GameEvent", name, slot.Options, query);
        foreach (var group in groups)
        {
            if (group.Key != null)
                Row(paletteScroll, group.Key, string.Empty, 27);
            foreach (var (title, field) in group)
            {
                ContentEventPaletteButton item = Instantiate(
                    paletteTemplate,
                    paletteScroll.ScrollArea.ContentRoot
                );
                item.name = "Palette-" + field.Name;
                item.gameObject.SetActive(true);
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
        bool pending = xml.HasDraft;
        XElement block = draft.CreateBlock(field);
        layout.Staged.Add(block, section);
        RevealBlock(block, bringIntoView: false);
        canvas.MoveToDrop(block, point);
        if (pending)
            WriteStagedChange(new[] { (block, section, layout.Positions[block]) }, park: true);
        else if (!layout.Save())
        {
            layout.Unstage(block);
            RevealBlock(draft.Event, bringIntoView: false);
            ReportLayoutWriteFailure();
        }
    }

    /// <summary>
    /// Finds the definition a staged block uses for reconnecting.
    /// </summary>
    /// <param name="block">The staged block.</param>
    /// <param name="slotPath">The schema path of its parent.</param>
    /// <returns>The schema field associated with the card.</returns>
    private EventScriptField StagedField(XElement block, string slotPath) =>
        ContentEventCanvasLayout.StagedField(catalog, slotPath, block.Name.LocalName);

    /// <summary>
    /// Displays the caption for an unconnected block.
    /// </summary>
    /// <param name="block">The staged block.</param>
    /// <param name="slotPath">The schema path of its parent.</param>
    /// <param name="field">The staged block's schema declaration, if available.</param>
    /// <returns>The card's human-readable title.</returns>
    private string StagedCaption(XElement block, string slotPath, EventScriptField field) =>
        field != null
        && slotPath != ContentEventCanvasLayout.EventRootSlot
        && !slotPath.Contains('/')
            ? EventScriptNaming.Option("GameEvent", slotPath, field)
            : BlockCaption(block);

    /// <summary>
    /// Resolves the schema declaration for an editable incoming wire.
    /// </summary>
    /// <param name="block">The source card's element.</param>
    /// <returns>The block's declaration, or null for a card without a schema slot.</returns>
    private EventScriptField ConnectionField(XElement block) =>
        layout.Staged.TryGetValue(block, out string slotPath) ? StagedField(block, slotPath)
        : block.Parent is { } parent ? catalog.Child(draft.TypeOf(parent), block.Name.LocalName)
        : null;

    /// <summary>
    /// Parks a block with its full XML when its wire is dropped on empty canvas space.
    /// </summary>
    /// <param name="block">The attached block whose wire was released.</param>
    private void DisconnectBlock(XElement block)
    {
        string slotPath =
            block.Parent == draft.Event
                ? ContentEventCanvasLayout.EventRootSlot
                : string.Join(
                    "/",
                    block
                        .Ancestors()
                        .TakeWhile(parent => parent != draft.Event)
                        .Reverse()
                        .Select(parent => parent.Name.LocalName)
                );
        XElement parked = new(block);
        Vector2 position = canvas.PositionOf(block);
        canvas.RememberCardPositions();
        ForgetBlockLayout(block);
        draft.Remove(block);
        layout.Staged.Add(parked, slotPath);
        layout.Positions.Add(parked, position);
        selection = parked;
        WriteStagedChange(new[] { (parked, slotPath, position) }, park: true);
        RenderFlow(reset: false);
        RenderInspector();
    }

    /// <summary>
    /// Picks up a block's wire while its authored placement stays available for Escape.
    /// </summary>
    /// <param name="block">The source block.</param>
    private void PickConnection(XElement block)
    {
        if (canvas.IsConnecting)
            return;
        CommitFocused();
        if (draft == null)
            return;
        BeginWire(
            block,
            target => Connections(target, block).Any(),
            target => DropConnection(block, target)
        );
    }

    /// <summary>
    /// Starts a new connection from a card's sequence or branch output.
    /// </summary>
    /// <param name="source">The card that will precede or contain the chosen block.</param>
    /// <param name="side">The edge holding the clicked output.</param>
    private void PickOutputConnection(XElement source, ContentEventCard.OutputSides side)
    {
        if (canvas.IsConnecting)
            return;
        CommitFocused();
        if (draft == null)
            return;
        bool sideways = side != ContentEventCard.OutputSides.Bottom;
        BeginWire(
            source,
            block => OutputConnections(source, block, sideways).Any(),
            block =>
            {
                if (block != null)
                    PlaceConnection(block, OutputConnections(source, block, sideways));
                else
                {
                    canvas.CancelConnection();
                    RenderInspector();
                }
            },
            side
        );
    }

    /// <summary>
    /// Filters compatible placements by the role of the chosen output.
    /// </summary>
    /// <param name="source">The card holding the outgoing wire.</param>
    /// <param name="block">The block under the pointer.</param>
    /// <param name="sideways">Whether the output accepts child blocks.</param>
    /// <returns>The compatible positions reached from the socket.</returns>
    private IEnumerable<EventScriptConnection> OutputConnections(
        XElement source,
        XElement block,
        bool sideways
    ) =>
        Connections(source, block)
            .Where(connection =>
                sideways
                    ? connection.After == null
                        && (
                            connection.Owner == source
                            || EventScriptAuthoring.InlineOwner(connection.Owner) == source
                        )
                    : connection.After == source || connection.Owner == draft.Event
            );

    /// <summary>
    /// Finds canvas placements, including message settings parked by an earlier layout.
    /// </summary>
    /// <param name="target">The canvas card receiving the wire.</param>
    /// <param name="block">The card being connected.</param>
    /// <returns>The available positions in the event draft.</returns>
    private IEnumerable<EventScriptConnection> Connections(XElement target, XElement block)
    {
        EventScriptField field = ConnectionField(block);
        XElement moving = block.Parent != null ? block : null;
        return draft
            .Connections(target, field, moving)
            .Concat(draft.InlineConnections(target, field, layout.Staged.GetValueOrDefault(block)));
    }

    /// <summary>
    /// Selects the fixed end of a wire and starts tracking its free end.
    /// </summary>
    /// <param name="anchor">The card supplying the fixed end of the wire.</param>
    /// <param name="accepts">Checks compatibility with the card under the pointer.</param>
    /// <param name="pick">Applies the click on a card or in empty space.</param>
    /// <param name="outputSide">The clicked output's edge, or none when picking up an input.</param>
    private void BeginWire(
        XElement anchor,
        Func<XElement, bool> accepts,
        Action<XElement> pick,
        ContentEventCard.OutputSides outputSide = ContentEventCard.OutputSides.None
    )
    {
        SelectBlock(anchor);
        connectionChoices = null;
        if (narrow)
            inspecting = false;
        canvas.StartConnection(anchor, accepts, pick, outputSide);
        RenderInspector();
    }

    /// <summary>
    /// Releases a wire into a compatible slot or drops it on empty canvas space.
    /// </summary>
    /// <param name="block">The source block.</param>
    /// <param name="target">The clicked card, or null for empty canvas space.</param>
    private void DropConnection(XElement block, XElement target)
    {
        if (draft == null)
            return;
        if (target == null)
        {
            canvas.CancelConnection();
            if (block.Parent != null && ConnectionField(block) != null)
                DisconnectBlock(block);
            else
                RenderInspector();
            return;
        }
        PlaceConnection(block, Connections(target, block));
    }

    /// <summary>
    /// Commits a compatible wire or presents the available positions for choosing a slot.
    /// </summary>
    /// <param name="block">The block that will move into the chosen position.</param>
    /// <param name="positions">The schema-compatible placements at the clicked card.</param>
    private void PlaceConnection(XElement block, IEnumerable<EventScriptConnection> positions)
    {
        EventScriptConnection[] choices = positions.ToArray();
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
    /// Places the block at the chosen position and updates the draft as one edit.
    /// </summary>
    /// <param name="block">The source block.</param>
    /// <param name="connection">The selected sequence position or slot.</param>
    private void CompleteConnection(XElement block, EventScriptConnection connection)
    {
        bool staged = layout.Staged.TryGetValue(block, out string slotPath);
        XElement attached = staged ? new XElement(block) : block;
        if (draft.Connect(connection, attached) == null)
            return;
        canvas.RememberCardPositions();
        if (!staged)
        {
            RefreshAfterEdit(attached);
            return;
        }

        Vector2 position = layout.Positions[block];
        layout.Unstage(block);
        if (CanvasSelection(attached) == attached)
            layout.Positions[attached] = position;
        WriteStagedChange(new[] { (block, slotPath, position) }, park: false);
        RevealBlock(attached);
    }

    /// <summary>
    /// Records the local card transfer together with the authored XML change.
    /// </summary>
    /// <param name="cards">The detached blocks, their original slots, and their placements.</param>
    /// <param name="park">Whether this edit created the unconnected cards.</param>
    private void WriteStagedChange(
        (XElement Block, string Slot, Vector2 Position)[] cards,
        bool park
    )
    {
        if (cards.Length == 0)
        {
            WriteDraft();
            return;
        }
        ContentEventCanvasLayout editedLayout = layout;
        void PutBack()
        {
            foreach (var (block, slot, position) in cards)
            {
                editedLayout.Staged[block] = slot;
                editedLayout.Positions[block] = position;
            }
        }
        void TakeOut()
        {
            for (int index = 0; index < cards.Length; index++)
            {
                XElement block = cards[index].Block;
                if (editedLayout.Positions.TryGetValue(block, out Vector2 current))
                    cards[index].Position = current;
                editedLayout.Unstage(block);
            }
        }
        WriteDraft(park ? TakeOut : PutBack, park ? PutBack : TakeOut);
    }

    /// <summary>
    /// Reports a profile write failure while leaving the event draft available for retry.
    /// </summary>
    private void ReportLayoutWriteFailure() =>
        confirmation.Show(
            "Could not save the local event layout.",
            "Close",
            () => { },
            allowCancel: false
        );

    /// <summary>
    /// Builds the same browse and search lists for the palette and inspector.
    /// </summary>
    /// <param name="owner">The type of block owning the slot.</param>
    /// <param name="slot">The name of the position receiving the choice.</param>
    /// <param name="options">The choices available in this position.</param>
    /// <param name="query">The trimmed search text.</param>
    /// <returns>The visible choices, grouped only when a heading helps distinguish them.</returns>
    private static IGrouping<string, (string Title, EventScriptField Field)>[] ChoiceGroups(
        string owner,
        string slot,
        IEnumerable<EventScriptField> options,
        string query
    )
    {
        var choices = options
            .Select(field =>
                (
                    Field: field,
                    Title: EventScriptNaming.Option(owner, slot, field),
                    Topic: EventScriptNaming.Group(slot, field.Name)
                )
            )
            .Where(choice =>
                choice.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.Field.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || choice.Topic?.Contains(query, StringComparison.OrdinalIgnoreCase) == true
            )
            .ToArray();
        var topics = choices.ToLookup(choice => choice.Topic);
        return choices
            .OrderBy(
                choice => choice.Topic != null || query.Length > 0 ? choice.Title : null,
                StringComparer.OrdinalIgnoreCase
            )
            .GroupBy(
                choice =>
                    query.Length == 0 && topics[choice.Topic].Count() > 1 ? choice.Topic : null,
                choice => (choice.Title, choice.Field)
            )
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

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
            return string.Empty;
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
        if (node.Name == "SendMessage")
        {
            string subject = (string)node.Element("Subject");
            string recipient =
                MessageRecipientBinding(node)
                ?? references.NameOf((string)node.Attribute("RecipientFactionInstanceID"));
            return string.Join(
                "  ·  ",
                new[] { subject, recipient }.Where(value => !string.IsNullOrWhiteSpace(value))
            );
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
    /// <param name="node">The inspected block, or null for event details.</param>
    /// <param name="keepGroup">Whether to retain the selection already made on the canvas.</param>
    /// <param name="openInspector">Whether to switch to details in the compact layout.</param>
    private void Inspect(XElement node, bool keepGroup = false, bool openInspector = true)
    {
        if (draft == null)
            return;
        CommitFocused();
        if (node != selection)
            inspectorHistory.Clear();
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
    /// <param name="node">The inspected block, or null for event details.</param>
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
    /// Displays the selected block's fields, child slots, and inline block lists.
    /// </summary>
    /// <param name="resetScroll">Whether to return the inspector to its top.</param>
    private void RenderInspector(bool resetScroll = true)
    {
        canvas.HighlightInspectorCard(null);
        CancelOrder();
        orderGroups.Clear();
        while (inspectorHistory.TryPeek(out var previous))
        {
            XElement node = previous.Node;
            if (
                node != selection
                && (node == null || node.AncestorsAndSelf().Last() == draft?.Event)
            )
                break;
            inspectorHistory.Pop();
        }
        Clear(inspectorScroll);
        removeButton.gameObject.SetActive(false);
        inspectorSearch.gameObject.SetActive(inspectorChoice != null);
        RenderInspectorDescription();
        UpdatePanes();
        if (inspectorChoice is { } choice)
        {
            inspectorTitle.text = choice.Title;
            RenderChoices(choice.Owner, choice.Slot);
        }
        else if (selection == null)
        {
            inspectorTitle.text = "Event details";
            if (draft != null)
            {
                RenderFields(draft.Event, true);
                RenderChildCommands(draft.Event);
            }
        }
        else if (
            canvas.IsConnecting
            || connectionChoices != null
            || layout.Staged.ContainsKey(selection)
        )
        {
            RenderConnectionInspector(selection);
        }
        else if (selection == draft.Event)
        {
            inspectorTitle.text = "Activation";
            RenderActivationInspector();
        }
        else
        {
            RenderBlockInspector(selection);
        }
        PositionOrderRows();
        Fit(inspectorScroll, resetScroll);
    }

    /// <summary>
    /// Shows the available slots or the instructions for picking up and dropping a wire.
    /// </summary>
    /// <param name="block">The block being wired.</param>
    private void RenderConnectionInspector(XElement block)
    {
        bool staged = layout.Staged.TryGetValue(block, out string slotPath);
        EventScriptField field = ConnectionField(block);
        inspectorTitle.text =
            staged ? StagedCaption(block, slotPath, field)
            : block == draft.Event ? "Activation"
            : BlockCaption(block);
        removeButton.gameObject.SetActive(
            staged && !canvas.IsConnecting && connectionChoices == null
        );
        if (connectionChoices is { Length: > 0 })
        {
            foreach (EventScriptConnection connection in connectionChoices)
            {
                bool inline =
                    EventScriptAuthoring.InlineOwner(connection.Owner) is { } owner
                    && owner != connection.Owner;
                string caption =
                    connection.After != null ? "After " + BlockCaption(connection.After)
                    : inline ? MessageConnectionCaption(connection)
                    : connection.Container == null ? "Inside " + BlockCaption(connection.Owner)
                    : EventScriptNaming.Section(
                        connection.Owner.Name.LocalName,
                        connection.Container.Name
                    );
                Row(
                    inspectorScroll,
                    caption,
                    inline ? MessageConnectionSummary(connection.Owner) : string.Empty,
                    42,
                    () => CompleteConnection(block, connection)
                );
            }
            return;
        }
        string hint =
            canvas.IsWiringFromOutput ? "Click a compatible card. Esc cancels."
            : canvas.IsConnecting && field == null
                ? "This block needs a matching schema declaration. Esc cancels."
            : canvas.IsConnecting ? "Click a compatible card or empty space. Esc cancels."
            : field != null ? "Click the dot to pick up the wire."
            : "This block needs a matching schema declaration to reconnect.";
        Row(inspectorScroll, canvas.IsConnecting ? "Wire held" : "Unconnected", hint, 56);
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
                "Gameplay triggers",
                string.Empty,
                38,
                first: ("Add trigger", () => OpenChoices(root, triggerSlot, "Add trigger")),
                section: true
            );
            InspectRows(triggers.Elements().ToArray());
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
            bool useTriggers = mode == triggers?.Container;
            EventScriptField container = useTriggers ? mode : schedules.Container;
            EventScriptField choice = useTriggers ? null : mode;
            int replaced = draft
                .ReplacedByActivation(container, choice)
                .Sum(element =>
                    element.Name == "ForEach"
                        ? CountRemovableBlocks(element)
                        : element.Elements().Sum(CountRemovableBlocks)
                );
            void ChangeActivation()
            {
                if (draft?.Event == root && draft.SetActivation(container, choice) != null)
                    RefreshAfterEdit(root);
            }

            if (replaced > 1)
            {
                dropdown.SetValueWithoutNotify(current);
                confirmation.Show(
                    $"Change activation and remove {replaced} blocks?",
                    "Change",
                    ChangeActivation,
                    focusCancel: true
                );
            }
            else
                ChangeActivation();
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
        inspectorChoice = (owner, slot, title, InspectorOffset());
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
        var groups = ChoiceGroups(
            owner.Name.LocalName,
            slot.Name,
            slot.Options.Where(field => slot.Repeats || !EventScriptSlot.HasEntry(parent, field)),
            inspectorSearch.text.Trim()
        );
        foreach (var group in groups)
        {
            if (group.Key != null)
                Row(inspectorScroll, group.Key, string.Empty, 28);
            foreach (var (title, field) in group)
                Row(
                    inspectorScroll,
                    title,
                    string.Empty,
                    38,
                    () => InsertBlock(owner, slot, field)
                );
        }
        if (groups.Length == 0)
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
    /// Returns from a chooser, to the previous inspector list, or to the compact canvas.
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
            var choice = inspectorChoice.Value;
            inspectorChoice = null;
            RenderInspector();
            if (EventScriptAuthoring.InlineOwner(choice.Owner) != null)
                RestoreInspectorOffset(choice.ScrollOffset);
        }
        else if (inspectorHistory.TryPop(out var previous))
        {
            CommitFocused();
            SelectBlock(previous.Node);
            RenderInspector();
            inspectorScroll.ScrollArea.VerticalNormalizedPosition = previous.Scroll;
            if (CanvasSelection(previous.Node) is { } card)
                canvas.Reveal(card);
        }
        else if (IsActivationDetail(selection))
            Inspect(InspectorParent(selection));
        else if (narrow)
            ShowFlow();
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
        IsActivationDetail(node) ? draft.Event : EventScriptAuthoring.InlineOwner(node) ?? node;

    /// <summary>
    /// Renders a block's controls and its available structural edits.
    /// </summary>
    /// <param name="node">The block being inspected.</param>
    private void RenderBlockInspector(XElement node)
    {
        inspectorTitle.text = BlockCaption(node);
        removeButton.gameObject.SetActive(true);
        XmlSchemaType type = draft.TypeOf(node);
        if (type == null)
            Row(
                inspectorScroll,
                "Edit in XML",
                "This element has no field definition in the event schema.",
                54
            );
        else if (EventScriptAuthoring.UsesInlineInspector(node))
            RenderMessageInspector(node);
        else if (type.Datatype != null)
            AddTextNodeField(node);
        else
        {
            RenderFields(node, false, preview: RenderImagePreview(node));
            RenderChildCommands(node);
        }
    }

    /// <summary>
    /// Updates the description under the selected block's title.
    /// </summary>
    private void RenderInspectorDescription()
    {
        string text = null;
        XElement node = selection;
        if (
            node != null
            && inspectorChoice == null
            && !canvas.IsConnecting
            && connectionChoices == null
        )
        {
            if (node == draft.Event)
                node =
                    node.Element("Triggers")
                    ?? node.Element("Schedule")?.Elements().FirstOrDefault()
                    ?? node;
            text = EventScriptDescriptions.Describe(node, ConnectionField(node));
        }
        inspectorDescription.text = text ?? string.Empty;
        inspectorDescription.gameObject.SetActive(!string.IsNullOrWhiteSpace(text));
    }

    /// <summary>
    /// Shows authored message artwork when the selected image has a resolvable pack path.
    /// </summary>
    /// <param name="node">The image block being inspected.</param>
    /// <param name="content">The column containing the image controls.</param>
    /// <returns>The preview, or null for a block with no artwork preview.</returns>
    private RawImage RenderImagePreview(XElement node, RectTransform content = null)
    {
        if (node.Name.LocalName is not ("BackgroundImage" or "OverlayImage"))
            return null;
        Transform frame = Instantiate(
            previewTemplate.transform.parent,
            content ?? inspectorScroll.ScrollArea.ContentRoot
        );
        RawImage image = frame.GetComponentInChildren<RawImage>(true);
        UpdateImagePreview(node, image);
        return image;
    }

    /// <summary>
    /// Updates the preview beside an artwork field after its source changes.
    /// </summary>
    /// <param name="node">The authored image settings.</param>
    /// <param name="image">The preview surface in the inspector.</param>
    private void UpdateImagePreview(XElement node, RawImage image)
    {
        Texture2D texture = TryGetArtwork(MessageAssetPath(node));
        image.texture = texture;
        if (texture != null)
            image.GetComponent<AspectRatioFitter>().aspectRatio =
                (float)texture.width / texture.height;
        image.transform.parent.gameObject.SetActive(texture != null);
    }

    /// <summary>
    /// Creates controls for scalar fields available in the selected schema slot.
    /// </summary>
    /// <param name="node">The owning block.</param>
    /// <param name="eventSettings">Whether the owner is the event itself.</param>
    /// <param name="content">The nested inspector column, when supplied.</param>
    /// <param name="include">An optional filter for the fields in this section.</param>
    /// <param name="preview">The optional artwork preview beside these fields.</param>
    private void RenderFields(
        XElement node,
        bool eventSettings,
        RectTransform content = null,
        Func<EventScriptField, bool> include = null,
        RawImage preview = null
    )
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
                    "RecipientFactionInstanceID" or "RecipientFactionBinding" => 1,
                    "Body" => 2,
                    _ => 3,
                }
            );
        if (include != null)
            fields = fields.Where(include);

        foreach (EventScriptField field in fields)
        {
            string value = EventScriptAuthoring.ReadValue(node, field);
            IReadOnlyList<ContentEventReferences.Entry> known =
                field.Name == "Argument" && type.Name == "TriggerArgumentBindingType"
                    ? references.ForTriggerArgument(node, field)
                : field.Type.Name == "BindingNameType" && field.Name != "As"
                    ? references.ForBindings(
                        draft.Event,
                        node,
                        field.Name switch
                        {
                            "OfficerBinding" => GameBindingResolver.IsOfficerBinding,
                            "RecipientFactionBinding" =>
                                GameBindingResolver.IsMessageRecipientBinding,
                            "Binding"
                                when type.Name is "BackgroundImageType" or "MessageAudioType" =>
                                GameBindingResolver.IsTextBinding,
                            _ => null,
                        }
                    )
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
                content ?? inspectorScroll.ScrollArea.ContentRoot
            );
            row.name = "EventField-" + field.Name;
            row.Owner = node;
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
                    XElement message = EventScriptAuthoring.InlineOwner(node);
                    if (IsActivationDetail(node))
                        canvas.SetSummary(draft.Event, ActivationSummary());
                    else if (message != null)
                        canvas.SetSummary(message, Summary(message, draft.TypeOf(message)));
                    else
                        canvas.SetSummary(node, Summary(node, type));
                    if (preview != null)
                    {
                        float offset = InspectorOffset();
                        UpdateImagePreview(node, preview);
                        if (message != null)
                            RenderFlow(false);
                        PositionOrderRows();
                        Fit(inspectorScroll, false);
                        RestoreInspectorOffset(offset);
                    }
                    if (
                        node == message
                        && (
                            field.Name == "RecipientFactionInstanceID"
                            || field.Name == "RecipientFactionBinding"
                                && string.IsNullOrWhiteSpace(value)
                                    != string.IsNullOrWhiteSpace(changed)
                        )
                    )
                        RefreshMessageInspector(InspectorOffset());
                    else if (
                        string.IsNullOrEmpty(changed)
                        && draft
                            .Slots(node)
                            .Any(slot =>
                                slot.IsChoice
                                && slot.Options.Any(option => option.Name == field.Name)
                            )
                    )
                    {
                        RefreshInspectorAfterSetting(message);
                    }
                },
                GetAudioPreview(node, type, field.Name),
                EventScriptDescriptions.DescribeField(node, field)
            );
        }
    }

    /// <summary>
    /// Binds one scalar collection entry to its own editable value.
    /// </summary>
    /// <param name="node">The repeated scalar element.</param>
    /// <param name="content">The nested inspector column, when supplied.</param>
    private void AddTextNodeField(XElement node, RectTransform content = null)
    {
        bool audioPath = node.Name == "Path" && draft.TypeOf(node.Parent)?.Name == "PathListType";
        ContentEventFieldRow row = Instantiate(
            fieldTemplate,
            content ?? inspectorScroll.ScrollArea.ContentRoot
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
                if (EventScriptAuthoring.InlineOwner(node) == null)
                    canvas.SetSummary(node, changed);
            },
            audioPath ? previewAudio : null,
            audioPath
                ? "Choose a sound file the officer can use for this voice line."
                : EventScriptDescriptions.Describe(node, ConnectionField(node))
        );
    }

    /// <summary>
    /// Resolves audio fields using either their explicit file or the receiving faction's advisor theme.
    /// </summary>
    /// <param name="node">The inspected event block.</param>
    /// <param name="type">Its schema type.</param>
    /// <param name="field">The authored field name.</param>
    /// <returns>The playback action when the editor can identify a clip.</returns>
    private Action<string> GetAudioPreview(XElement node, XmlSchemaType type, string field)
    {
        if (
            field == "AudioPath"
            || field == "Path" && type.Name is "MessageAudioType" or "OfficerVoiceType"
        )
            return previewAudio;
        if (type.Name != "AdvisorAnimationType" || field != "Audio")
            return null;
        XElement message = EventScriptAuthoring.InlineOwner(node);
        string recipient = (string)message?.Attribute("RecipientFactionInstanceID");
        if (string.IsNullOrWhiteSpace(recipient) || MessageRecipientBinding(message) != null)
            return null;
        StrategyAdvisorTheme advisor = ContentEditorPresentation
            .GetFactionThemes(currentProject)
            .FirstOrDefault(pair => pair.Theme.FactionInstanceID == recipient)
            .Theme?.StrategyAdvisor;
        return string.IsNullOrWhiteSpace(advisor?.AudioRoot)
            ? null
            : clip => previewAudio(advisor.GetAudioPath(clip));
    }

    /// <summary>
    /// Shows the inspected owner's child collections and their authoring commands.
    /// </summary>
    /// <param name="node">The inspected block.</param>
    private void RenderChildCommands(XElement node)
    {
        string type = draft.TypeOf(node)?.Name;
        foreach (EventScriptSlot slot in draft.Slots(node))
        {
            if (node == draft.Event && slot.Name is not ("Bindings" or "Actions"))
                continue;

            string caption = EventScriptNaming.Section(node.Name.LocalName, slot.Name);
            XElement parent = slot.Parent(node);
            XElement[] entries = SlotEntries(node, slot);
            bool canAdd =
                slot.Repeats || slot.Options.Any(field => !EventScriptSlot.HasEntry(parent, field));
            string action = (slot.Container?.Type?.Name ?? type) switch
            {
                "ConditionalGroupType" or "ConditionalsType" => "Add condition",
                "ActionsType" => "Add action",
                "EventBindingsType" or "TriggerArgumentBindingsType" => "Add binding",
                _ => "Add",
            };
            if (slot.IsChoice)
                action = slot.Options.Any(field => EventScriptSlot.HasEntry(parent, field))
                    ? "Change"
                    : "Choose";
            string chooserTitle = action is "Add" or "Choose" or "Change" ? caption : action;
            string detail = SlotDetail(node, slot);
            Row(
                inspectorScroll,
                caption,
                detail,
                detail.Length == 0 ? 38 : 44,
                first: canAdd ? (action, () => OpenChoices(node, slot, chooserTitle)) : default,
                section: true
            );
            InspectRows(entries);
        }
    }

    /// <summary>
    /// Gets the blocks or repeatable values stored in an author's slot.
    /// </summary>
    /// <param name="owner">The block declaring the slot.</param>
    /// <param name="slot">The position containing the values.</param>
    /// <returns>The authored entries in display order.</returns>
    private static XElement[] SlotEntries(XElement owner, EventScriptSlot slot) =>
        slot.Parent(owner)
            ?.Elements()
            .Where(entry =>
                slot.Options.Any(field =>
                    field.Name == entry.Name && (!field.IsScalar || field.Repeats)
                )
            )
            .ToArray()
        ?? Array.Empty<XElement>();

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
            () => InspectChild(node),
            hover: entered => HoverInspectorBlock(node, entered)
        );

    /// <summary>
    /// Opens a child from the current inspector and records where its list was scrolled.
    /// </summary>
    /// <param name="node">The block opened from the inspector list.</param>
    private void InspectChild(XElement node)
    {
        var previous = (selection, inspectorScroll.ScrollArea.VerticalNormalizedPosition);
        CommitFocused();
        if (node.AncestorsAndSelf().Last() != draft?.Event)
            return;
        inspectorHistory.Push(previous);
        RevealBlock(node);
    }

    /// <summary>
    /// Shows authored children as links, with drag grips for each reorderable sequence.
    /// </summary>
    /// <param name="entries">The visible children in their authored order.</param>
    private void InspectRows(XElement[] entries)
    {
        for (int index = 0; index < entries.Length; )
        {
            List<XElement> siblings = draft.OrderedSiblings(entries[index]);
            if (
                siblings.Count > 1
                && siblings.SequenceEqual(entries.Skip(index).Take(siblings.Count))
            )
            {
                RenderOrderRows(siblings);
                index += siblings.Count;
            }
            else
                InspectRow(entries[index++]);
        }
    }

    /// <summary>
    /// Embeds a sortable sequence in the same scroll area as the block fields.
    /// </summary>
    /// <param name="siblings">All movable blocks in one schema slot.</param>
    /// <param name="content">The message column receiving an inline list, when supplied.</param>
    /// <param name="inset">The width occupied by the column's nested insets.</param>
    private void RenderOrderRows(
        IReadOnlyList<XElement> siblings,
        RectTransform content = null,
        int inset = 0
    )
    {
        var group = new GameObject("Ordered blocks", typeof(RectTransform), typeof(LayoutElement));
        group.transform.SetParent(content ?? inspectorScroll.ScrollArea.ContentRoot, false);
        var rows = new SortableRowView[siblings.Count];
        RectTransform[] details = content == null ? null : new RectTransform[siblings.Count];
        for (int index = 0; index < siblings.Count; index++)
        {
            int origin = index;
            XElement node = siblings[index];
            SortableRowView row = Instantiate(orderRowTemplate, group.transform);
            row.Render(
                node.Name.LocalName,
                details != null ? MessageItemCaption(node) : BlockCaption(node),
                string.Empty,
                details != null ? MessageItemSummary(node) : Summary(node, draft.TypeOf(node)),
                true
            );
            row.HoverChanged += entered => HoverInspectorBlock(node, entered);
            row.DragStarted += input =>
            {
                if (
                    details != null
                    && input.pointerPressRaycast.gameObject?.transform.IsChildOf(row.Grip.transform)
                        != true
                )
                    return;
                orderMenu?.Hide();
                orderDrag ??= new CardReorderDrag(inspectorScroll.ScrollArea, drawer);
                orderDrag.Accent = OrderColor(ContentEditorColorRole.Accent);
                orderDrag.Begin(rows, origin, input);
            };
            row.Dragged += input => orderDrag?.PointAt(row.Rect, input.position);
            row.DragEnded += input =>
            {
                int destination = orderDrag?.Drop(row.Rect, input.position) ?? -1;
                if (destination >= 0)
                    ApplyOrder(node, destination - origin);
                else
                    FitOrderRows();
            };
            if (details == null)
                row.onClick.AddListener(() => InspectChild(node));
            else
            {
                row.onClick.AddListener(() => ToggleMessageEntry(node));
                if (MessageEntryExpanded(node))
                {
                    AddMessageRemoveButton(row, node);
                    details[index] = BuildMessageEntryEditor(row.Rect, node, inset);
                }
            }
            Button grip = row.Grip.GetComponent<Button>();
            grip.onClick.AddListener(() =>
            {
                orderMenu ??= new CardReorderMenu(drawer, inspectorBack, 122, 28);
                orderMenu.Show(
                    grip,
                    origin,
                    siblings.Count,
                    OrderColor(ContentEditorColorRole.Panel),
                    destination => ApplyOrder(node, destination - origin)
                );
            });
            row.gameObject.SetActive(true);
            rows[index] = row;
        }
        orderGroups.Add((group.GetComponent<LayoutElement>(), rows, details, inset));
    }

    /// <summary>
    /// Sizes the inline sequences to the inspector column.
    /// </summary>
    private void PositionOrderRows()
    {
        if (orderGroups.Count == 0 || orderDrag?.IsDragging == true)
            return;
        ScrollAreaView scroll = inspectorScroll.ScrollArea;
        int inset = scroll.ContentRoot.GetComponent<VerticalLayoutGroup>().padding.horizontal;
        int width = Mathf.Max(1, Mathf.FloorToInt(scroll.ViewportWidth) - inset);
        foreach (var (layout, rows, details, nestedInset) in orderGroups)
        {
            int top = 0;
            int rowWidth = Mathf.Max(1, width - nestedInset);
            for (int index = 0; index < rows.Length; index++)
            {
                SortableRowView row = rows[index];
                RectTransform editor = details?[index];
                int height = row.Place(0, top, rowWidth, editor == null ? 0 : _messageRemoveWidth);
                if (editor != null)
                {
                    UILayout.SetSourceRect(editor, 0, height, rowWidth, 0);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(editor);
                    int editorHeight = Mathf.CeilToInt(LayoutUtility.GetPreferredHeight(editor));
                    editor.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, editorHeight);
                    height += editorHeight;
                    row.Rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                }
                top += height + SortableRowView.Gap;
            }
            layout.preferredHeight = top - SortableRowView.Gap;
        }
    }

    /// <summary>
    /// Updates the inspector layout after a resize or a cancelled drag.
    /// </summary>
    private void FitOrderRows()
    {
        if (orderGroups.Count == 0 || orderDrag?.IsDragging == true)
            return;
        PositionOrderRows();
        Fit(inspectorScroll, false);
    }

    /// <summary>
    /// Applies one authored move and refreshes the flow and the order list.
    /// </summary>
    /// <param name="node">The block being moved.</param>
    /// <param name="offset">The number of positions to move, negative for earlier.</param>
    private void ApplyOrder(XElement node, int offset)
    {
        if (!draft.Move(node, offset))
            return;
        WriteDraft();
        RenderFlow(false);
        RenderInspector(resetScroll: false);
    }

    /// <summary>
    /// Shows the canvas card represented by the row under the pointer.
    /// </summary>
    /// <param name="node">The block shown on the row.</param>
    /// <param name="entered">Whether the pointer entered the row.</param>
    private void HoverInspectorBlock(XElement node, bool entered) =>
        canvas.HighlightInspectorCard(entered ? CanvasSelection(node) : null);

    /// <summary>
    /// Resolves a row interaction color in the current editor theme.
    /// </summary>
    /// <param name="role">The role of the color.</param>
    /// <returns>The active theme color.</returns>
    private Color OrderColor(ContentEditorColorRole role) =>
        GetComponentInParent<ContentEditorAppearance>()?.ColorFor(role)
        ?? ContentEditorAppearance.ColorFor(ContentEditorColorMode.Dark, role);

    /// <summary>
    /// Releases the current row interaction before the inspector changes.
    /// </summary>
    private void CancelOrder()
    {
        orderDrag?.Cancel();
        orderMenu?.Hide();
    }

    /// <summary>
    /// Captures the blocks to remove and asks for confirmation if more than one card will be lost.
    /// </summary>
    /// <param name="nodes">The card selection or the single inspected block.</param>
    /// <param name="revealNeighbor">Whether to follow the removed block in the inspector.</param>
    /// <returns>Whether at least one removable block was selected.</returns>
    private bool RequestRemoval(IEnumerable<XElement> nodes, bool revealNeighbor)
    {
        if (draft == null)
            return false;
        XElement root = draft.Event;
        HashSet<XElement> selected = nodes
            .Where(node =>
                node != null && (layout.Staged.ContainsKey(node) || node.Ancestors().Contains(root))
            )
            .ToHashSet();
        if (selected.Count == 0)
            return false;
        XElement[] blocks = selected
            .Where(node => !node.Ancestors().Any(selected.Contains))
            .ToArray();

        int count = blocks.Sum(CountRemovableBlocks);
        XElement gate = root.Element("Conditionals");
        if (
            gate?.HasElements == true
            && !selected.Contains(gate)
            && gate.Elements().All(selected.Contains)
            && draft.PrunesEmptySlot(gate)
        )
            count++;

        Action remove = () =>
        {
            if (isActiveAndEnabled && draft?.Event == root)
                RemoveBlocks(blocks, revealNeighbor);
        };
        if (count > 1)
            confirmation.Show($"Delete {count} blocks?", "Delete", remove, focusCancel: true);
        else
            remove();
        return true;
    }

    /// <summary>
    /// Counts the blocks affected by a deletion, including entries edited inside a message.
    /// </summary>
    /// <param name="node">The block whose subtree will be removed.</param>
    /// <returns>The number of blocks represented by the subtree.</returns>
    private int CountRemovableBlocks(XElement node) =>
        CountRemovableBlocks(node, ConnectionField(node)?.Type ?? draft.TypeOf(node));

    /// <summary>
    /// Counts an authored subtree using its attached or saved declaration.
    /// </summary>
    /// <param name="node">The edited block or collection.</param>
    /// <param name="type">The block's declaration.</param>
    /// <returns>The number of authored blocks lost by removing this subtree.</returns>
    private int CountRemovableBlocks(XElement node, XmlSchemaType type) =>
        1
        + BlockChildren(node, type, includeInlineDetails: true)
            .Sum(child =>
                child.Field != null && catalog.IsSlotWrapper(child.Field)
                    ? child
                        .Element.Elements()
                        .Sum(entry =>
                            CountRemovableBlocks(
                                entry,
                                catalog.Child(child.Field.Type, entry.Name.LocalName)?.Type
                            )
                        )
                    : CountRemovableBlocks(child.Element, child.Field?.Type)
            );

    /// <summary>
    /// Removes the selected subtrees and publishes the resulting event draft as one edit.
    /// </summary>
    /// <param name="blocks">The distinct roots of the subtrees to remove.</param>
    /// <param name="revealNeighbor">Whether to select a nearby block after removing one block.</param>
    private void RemoveBlocks(XElement[] blocks, bool revealNeighbor)
    {
        XElement target = null;
        if (revealNeighbor)
        {
            XElement node = blocks[0];
            target =
                IsActivationDetail(node) || layout.Staged.ContainsKey(node)
                    ? InspectorParent(node)
                    : node.ElementsAfterSelf().FirstOrDefault(canvas.Contains)
                        ?? node.ElementsBeforeSelf().LastOrDefault(canvas.Contains)
                        ?? node.Ancestors().FirstOrDefault(canvas.Contains)
                        ?? InspectorParent(node);
        }

        bool pending = xml.HasDraft;
        var removedStaging = blocks
            .Where(layout.Staged.ContainsKey)
            .Select(block => (block, layout.Staged[block], layout.Positions[block]))
            .ToArray();
        bool changedDraft = false;
        foreach (XElement block in blocks)
        {
            ForgetBlockLayout(block);
            if (layout.Staged.Remove(block))
                continue;
            draft.Remove(block);
            changedDraft = true;
        }
        if (changedDraft || pending)
            WriteStagedChange(removedStaging, park: false);
        else if (!layout.Save())
        {
            foreach (var (block, slot, position) in removedStaging)
            {
                layout.Staged[block] = slot;
                layout.Positions[block] = position;
            }
            ReportLayoutWriteFailure();
        }

        if (revealNeighbor)
        {
            RevealBlock(
                target?.AncestorsAndSelf().Contains(draft.Event) == true ? target : draft.Event
            );
            return;
        }

        selection = null;
        inspectorChoice = null;
        connectionChoices = null;
        inspecting = false;
        RenderFlow(false);
        RenderInspector();
    }

    /// <summary>
    /// Clears the canvas state for a block that is leaving its authored position.
    /// </summary>
    /// <param name="block">The root of the subtree leaving the event.</param>
    private void ForgetBlockLayout(XElement block)
    {
        foreach (XElement element in block.DescendantsAndSelf())
        {
            expansion.Remove(element);
            messageExpansion.Remove(element);
            layout.Positions.Remove(element);
        }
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
        if (
            node != selection
            && selection != null
            && EventScriptAuthoring.InlineOwner(node) == selection
        )
        {
            float offset = inspectorChoice?.ScrollOffset ?? InspectorOffset();
            inspectorChoice = null;
            ExpandMessageDetails(node, selection);
            if (IsMessageArtwork(node))
                RenderFlow(false);
            RefreshMessageInspector(offset);
            return;
        }
        RevealBlock(node);
    }

    /// <summary>
    /// Opens the containing branches and brings the selected card into view.
    /// </summary>
    /// <param name="node">The block to inspect.</param>
    /// <param name="bringIntoView">Whether to pan to the card if it is outside the view.</param>
    private void RevealBlock(XElement node, bool bringIntoView = true)
    {
        if (EventScriptAuthoring.InlineOwner(node) is { } message && message != node)
        {
            ExpandMessageDetails(node, message);
            node = message;
        }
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
    /// <param name="undoEdit">Restores local state when undoing the draft edit.</param>
    /// <param name="redoEdit">Restores local state when redoing the draft edit.</param>
    private void WriteDraft(Action undoEdit = null, Action redoEdit = null)
    {
        writingDraft = true;
        try
        {
            xml.SetDraftText(draft.Event.ToString(), undoEdit, redoEdit);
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
    /// <param name="hover">The optional pointer enter and exit callback.</param>
    /// <param name="section">Whether the row labels a child collection.</param>
    /// <param name="content">The nested column receiving the row, when supplied.</param>
    /// <param name="guidance">Optional help beside the row title.</param>
    private void Row(
        ScrollAreaLayout scroll,
        string caption,
        string detail,
        float height,
        Action click = null,
        (string, Action) first = default,
        Action<bool> hover = null,
        bool section = false,
        RectTransform content = null,
        string guidance = null
    )
    {
        ContentEventEditorRow row = Instantiate(
            rowTemplate,
            content ?? scroll.ScrollArea.ContentRoot
        );
        row.gameObject.SetActive(true);
        row.Bind(caption, detail, height, click, first, hover, section, guidance);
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
