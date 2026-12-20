using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Serialization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Owns responsive authored forms, field bindings, artwork and table presentation.
/// </summary>
public sealed partial class ContentEditorFormView : MonoBehaviour
{
    private const string _defaultFactionArtworkCategory = "Planet sector";
    private const int _inspectorPadding = ContentEditorCardView.ContentInset;
    private const int _sectionGap = 12;
    private const int _inspectorRowHeight = 48;
    private const int _fieldColumnWidth = 540;
    private const int _columnGap = 24;
    private const int _formWidth = 2 * _fieldColumnWidth + _columnGap;
    private const int _captionWidth = 180;
    private const int _previewMargin = 20;
    private int selectedModelDetail;

    [SerializeField]
    private GameObject previewPane;

    [SerializeField]
    private RawImage previewImage;

    [SerializeField]
    private ContentEditorShipModelPreview modelPreview;

    [SerializeField]
    private ContentEditorCardView modelCard;

    [SerializeField]
    private RectTransform modelViewport;

    [SerializeField]
    private RawImage modelImage;

    [SerializeField]
    private TMP_Text modelStatus;

    [SerializeField]
    private TMP_Text modelHelp;

    [SerializeField]
    private RectTransform modelActions;

    [SerializeField]
    private Button previewWeaponButton;

    [SerializeField]
    private Button drawArcButton;

    [SerializeField]
    private TMP_Text drawArcLabel;

    [SerializeField]
    private TMP_Text modelZoomLabel;

    [SerializeField]
    private Button resetModelViewButton;

    [SerializeField]
    private TMP_Text resetModelViewLabel;

    [SerializeField]
    private Button fitCombatMapButton;

    [SerializeField]
    private TMP_Text fitCombatMapLabel;

    [SerializeField]
    private TMP_Text modelFileName;

    [SerializeField]
    private Button changeModelButton;

    [SerializeField]
    private TMP_Text changeModelLabel;

    [SerializeField]
    private Button addMessageButton;

    [SerializeField]
    private TMP_Dropdown collectionDropdown;

    [SerializeField]
    private TMP_Dropdown shipDesignDropdown;

    [SerializeField]
    private Button[] artworkStateSizeButtons;

    private int artworkStateSize;
    private readonly List<int> artworkStateChoices = new();

    private ContentPackEditorRecord[] shipNameDesigns = Array.Empty<ContentPackEditorRecord>();
    private string selectedShipNameDesignID;

    [SerializeField]
    private GameObject presentationScopeRow;

    [SerializeField]
    private MenuDropdown presentationScopeDropdown;

    [SerializeField]
    private Button missionReportsToggle;

    private string missionScopePageKey;
    private string missionThemeKey;
    private bool showMissionReports;
    private ContentEditorMissionPresentation[] availableMissionPresentations =
        Array.Empty<ContentEditorMissionPresentation>();

    private ContentEditorMissionPresentation ActiveMissionPresentation =>
        availableMissionPresentations.FirstOrDefault(scope => scope.Theme?.Key == missionThemeKey)
        ?? availableMissionPresentations.FirstOrDefault();

    private bool IsMissionReportSection =>
        section == "General" && showMissionReports && ActiveMissionPresentation?.Reports.Count > 0;

    [SerializeField]
    private Button removeMessageButton;

    [SerializeField]
    private LineChartGraphic curveGraphic;

    [SerializeField]
    private TMP_Dropdown curveDropdown;

    [SerializeField]
    private TMP_InputField scoreInput;

    [SerializeField]
    private Button addScoreButton;

    [SerializeField]
    private Button removeRowTemplate;

    private readonly List<Button> removeRowButtons = new();
    private int selectedCurve;

    private XElement selectedCollection;
    private string selectedMissionReportKey;
    private XElement[] collectionItems = Array.Empty<XElement>();

    [SerializeField]
    private TextMeshProUGUI groupTemplate;

    [SerializeField]
    private RawImage tableRowTemplate;

    [SerializeField]
    private RawImage articleImageTemplate;

    [SerializeField]
    private ScrollAreaLayout fieldScroll;

    [SerializeField]
    private ContentEditorFieldView fieldTemplate;

    [SerializeField]
    private ContentEditorColorPickerView colorPickerTemplate;

    [SerializeField]
    private RawImage artworkPanelTemplate;

    [SerializeField]
    private UICheckboxView outputBackgroundToggle;

    [SerializeField]
    private UICheckboxView stateBackgroundToggle;

    private readonly List<TextMeshProUGUI> groupLabels = new List<TextMeshProUGUI>();

    private readonly List<ContentEditorFieldView> fieldViews = new List<ContentEditorFieldView>();
    private readonly Dictionary<XElement, int> artworkFieldTops = new();

    private readonly List<ContentEditorColorPickerView> colorPickers = new();

    private readonly List<ContentEditorCardView> inspectorCards = new();

    private ContentEditorCardView activeInspectorCard;
    private int activeInspectorCardTop;
    private const int _inspectorCardLeft = 4;

    private bool reflowingFields;
    private bool showOutputArtworkBackground = true;
    private bool showIllustrationBackground = true;
    private bool showStateArtworkBackground = true;
    private FactionTheme artworkTheme;

    private ContentEditorNumericGrid probabilityGrid;

    private readonly List<RawImage> articleImages = new List<RawImage>();
    private readonly Dictionary<GameObject, ContentPackEditorField> imageDropTargets = new();

    private readonly List<RawImage> tableRows = new List<RawImage>();
    private int nextTableSurface;

    private ContentPackEditorProject project;
    private ContentAssets assets;
    private ContentEditorShipModelPreview.ViewState? componentViewToRestore;
    private ContentPackEditorRecord selectedRecord;
    private ContentEditorTreeNode selectedPage;
    private IReadOnlyList<ContentPackEditorCatalog> catalogs;
    private string section;
    private bool bound;

    [SerializeField]
    private TMP_Dropdown generationTask;

    [SerializeField]
    private CollectionEditorView setupCollectionTemplate;

    [SerializeField]
    private Button setupUnitsTemplate;

    [SerializeField]
    private TMP_Dropdown artworkViewSelector;

    internal IReadOnlyList<string> ArtworkViewOptions { get; private set; } = Array.Empty<string>();

    internal string ArtworkViewSelection => selectedFactionArtworkCategory;

    [SerializeField]
    private ContentEditorSectorPreview artworkSectorPreview;

    [SerializeField]
    private ContentEditorArtworkWindowPreview artworkWindowPreview;

    [SerializeField]
    private ContentEditorArtworkWindowPreview artworkDisabledWindowPreview;

    [SerializeField]
    private ContentEditorMainMenuPreview mainMenuPreviewTemplate;

    private ContentEditorMainMenuPreview mainMenuPreview;
    private readonly List<(
        RawImage Thumbnail,
        Graphic Source,
        Rect Bounds
    )> interfaceArtworkThumbnails = new();
    private Button screenPlaybackButton;
    private bool strategyPreviewPlaying;
    private readonly List<TMP_Dropdown> traitModifierTypes = new();
    private readonly List<CollectionEditorView> setupCollections = new();
    private readonly List<Button> setupUnitButtons = new();
    private readonly List<Button> inspectorActionButtons = new();
    private int inspectorActionCount;
    private readonly Dictionary<string, Button> officerStatusApplyButtons = new();
    private Button artworkCutsButton;
    private Button gameplayLayersButton;
    private UICheckboxView illustrationBackgroundToggle;
    private readonly Dictionary<string, int> setupTasks = new();
    private readonly Dictionary<string, int> setupEntries = new();
    private string selectedFactionArtworkCategory = _defaultFactionArtworkCategory;
    public event Action<ContentPackEditorField> SelectionRequested;
    public event Action<ContentPackEditorCollection> UnitSelectionRequested;
    public event Action<ContentPackEditorCollection, XElement> CollectionAddRequested;
    public event Action<ContentPackEditorCollection, int> CollectionRemoveRequested;
    internal event Action<ContentPackEditorRecord, XElement, bool> TraitModifierTypeRequested;
    internal event Func<
        ContentPackEditorRecord,
        string,
        System.Numerics.Vector3?,
        float,
        XElement
    > ShipComponentAddRequested;
    internal event Action<ContentPackEditorRecord, XElement, Action> ShipComponentRemoveRequested;
    internal event Action<
        ContentPackEditorRecord,
        XElement,
        System.Numerics.Vector3?,
        string
    > ShipComponentMoved;
    internal event Action<ContentPackEditorRecord, XElement, ComponentBounds> ShipBoundsSubmitted;
    internal event Action<
        ContentPackEditorRecord,
        XElement,
        IReadOnlyList<FiringArcSector>
    > HardpointArcSubmitted;

    public event Action Changed;
    public event Action PresentationChanged;
    public event Action<ContentPackEditorField, IReadOnlyList<string>> FieldSubmitted;
    public event Action<ContentPackEditorField> FieldValidationRequested;
    public event Action LayoutChanged;
    public event Action<Button> AddMessageRequested;
    internal event Action<Button> AddShipComponentMenuRequested;
    internal event Action<AudioClip> WeaponPreviewSoundRequested;
    internal event Action ModelSectionRequested;
    internal event Action<
        ContentPackEditorRecord,
        ContentEditorMissionReport,
        bool
    > MissionReportOverrideRequested;
    public event Action AddNamePoolRequested;
    public event Action<ContentPackEditorField> RemoveMessageRequested;
    public event Action<IReadOnlyList<ContentPackEditorField>> ClearFieldsRequested;
    public event Action<ContentPackEditorField> ImportRequested;
    internal event Action<ContentPackEditorField> MediaReplacementRequested;
    internal event Action<ContentPackEditorField, int> AudioClipRemovalRequested;
    internal event Action<ContentPackEditorField> OfficerStatusArtworkRequested;
    public event Action<
        ContentPackEditorField,
        IReadOnlyList<ContentPackEditorField>
    > ArtworkCutsRequested;
    internal event Action<
        ContentPackEditorField,
        ContentEditorArtworkEffect,
        bool
    > ArtworkEffectRequested;
    internal event Action<
        ContentPackEditorRecord,
        ArtworkEffectPreviewFrame
    > GameplayArtworkRequested;
    public event Action<ContentPackEditorField, string, Vector2Int?> PreviewRequested;
    public event Action<ContentPackEditorField> AssetEditRequested;
    public event Action<string> SectionRequested;
    internal event Action<Action> NavigationRequested;
    internal event Action<ContentEditorModRule> ModRuleRequested;
    public event Action<
        IReadOnlyList<ContentEditorArtworkPlacementChange>
    > ArtworkPlacementSubmitted;
    public event Action<string> ValidationFailed;
    public bool HasOpenChoice =>
        generationTask.IsExpanded
        || artworkViewSelector.IsExpanded
        || interfaceScopeSelector.IsExpanded
        || interfaceElementSelector.IsExpanded
        || interfaceWindowSelector.IsExpanded
        || interfaceStateSelector.IsExpanded
        || traitModifierTypes.Any(type => type.gameObject.activeSelf && type.IsExpanded)
        || componentFilterDropdown.IsExpanded
        || setupCollections.Any(view => view.gameObject.activeSelf && view.HasOpenChoice)
        || collectionDropdown.IsExpanded
        || shipDesignDropdown.IsExpanded
        || presentationScopeDropdown.IsExpanded
        || curveDropdown.IsExpanded
        || fieldViews.Any(view => view.gameObject.activeSelf && view.HasOpenChoice);
    internal ContentEditorFieldView RejectedField =>
        fieldViews.FirstOrDefault(view =>
            view.gameObject.activeInHierarchy && view.HasRejectedDraft
        );
    internal bool HasPendingEdits =>
        RejectedField != null
        || colorPickers.Any(picker => picker.HasDraft)
        || firingArcEditor?.HasDraft == true;

    /// <summary>
    /// Restores the accepted values for the local inputs that still have edits.
    /// </summary>
    internal void DiscardPendingEdits()
    {
        foreach (ContentEditorFieldView row in fieldViews.ToArray())
            if (row.isActiveAndEnabled && row.HasRejectedDraft)
                row.RevertDraft();
        foreach (ContentEditorColorPickerView picker in colorPickers)
            if (picker.HasDraft)
                picker.RevertDraft();
        firingArcEditor?.DiscardRejectedDraft();
    }

    /// <summary>
    /// Connects the authored form controls before displaying any fields.
    /// </summary>
    private void Awake() => BindControls();

    /// <summary>
    /// Verifies templates and binds reusable form-level commands once.
    /// </summary>
    private void BindControls()
    {
        if (bound)
            return;
        if (
            generationTask == null
            || setupCollectionTemplate == null
            || setupUnitsTemplate == null
            || artworkViewSelector == null
            || interfaceScopeSelector == null
            || interfaceOpenButton == null
            || interfaceSharedHeaderButton == null
            || interfaceWorkspace == null
            || interfaceElementSelector == null
            || interfaceWindowSelector == null
            || interfaceStateSelector == null
            || interfacePaneButton == null
            || interfaceGuides == null
            || artworkSectorPreview == null
            || artworkWindowPreview == null
            || artworkDisabledWindowPreview == null
            || previewPane == null
            || previewImage == null
            || addMessageButton == null
            || collectionDropdown == null
            || shipDesignDropdown == null
            || artworkStateSizeButtons == null
            || artworkStateSizeButtons.Length != 3
            || presentationScopeRow == null
            || presentationScopeDropdown == null
            || missionReportsToggle == null
            || removeMessageButton == null
            || curveGraphic == null
            || curveDropdown == null
            || scoreInput == null
            || addScoreButton == null
            || removeRowTemplate == null
            || groupTemplate == null
            || tableRowTemplate == null
            || articleImageTemplate == null
            || fieldScroll == null
            || fieldTemplate == null
            || colorPickerTemplate == null
            || artworkPanelTemplate == null
            || outputBackgroundToggle == null
            || stateBackgroundToggle == null
        )
            throw new MissingReferenceException(name + " has incomplete form references.");
        BindMessageBrowser();
        BindComponentsWorkspace();
        bound = true;
        generationTask.onValueChanged.AddListener(SelectGenerationTask);
        if (modelPreview != null && resetModelViewButton != null)
        {
            modelPreview.ViewChanged += UpdateModelZoom;
            modelPreview.PlacementChanged += UpdateComponentPlacementAction;
            modelPreview.ArcDragged += firingArcEditor.EditFromModel;
            modelPreview.RangeEdited += EditRangeFromModel;
            resetModelViewButton.onClick.AddListener(modelPreview.ResetView);
            previewWeaponButton.onClick.AddListener(PreviewWeapon);
            fitCombatMapButton.onClick.AddListener(ToggleComponentRangeView);
            drawArcButton.onClick.AddListener(ToggleComponentArcEditing);
            firingArcEditor.LayoutChanged += RefreshFiringArcLayout;
            firingArcEditor.NavigationRequested += RequestNavigation;
            changeModelButton.onClick.AddListener(ImportCurrentModel);
        }
        fieldScroll.WidthChanged += HandleWidthChanged;
        fieldScroll.HeightChanged += HandleHeightChanged;
        addMessageButton.onClick.AddListener(RequestAddMessage);
        collectionDropdown.onValueChanged.AddListener(SelectCollectionItem);
        shipDesignDropdown.onValueChanged.AddListener(SelectShipNameDesign);
        for (int i = 0; i < artworkStateSizeButtons.Length; i++)
        {
            int size = i;
            artworkStateSizeButtons[i].onClick.AddListener(() => SelectArtworkStateSize(size));
        }
        presentationScopeDropdown.CanSelectOption = CanSelectMissionScope;
        presentationScopeDropdown.onValueChanged.AddListener(SelectPresentationScope);
        missionReportsToggle.onClick.AddListener(ToggleMissionReports);
        removeMessageButton.onClick.AddListener(RequestRemoveMessage);
        curveDropdown.onValueChanged.AddListener(SelectCurve);
        addScoreButton.onClick.AddListener(AddScore);
        artworkViewSelector.onValueChanged.AddListener(SelectFactionArtworkCategory);
        interfaceScopeSelector.onValueChanged.AddListener(SelectInterfaceScope);
        interfaceOpenButton.onClick.AddListener(OpenInterfaceWorkspace);
        interfaceSharedHeaderButton.onClick.AddListener(OpenSharedInterfaceHeader);
        interfaceElementSelector.onValueChanged.AddListener(SelectInterfaceElement);
        interfaceWindowSelector.onValueChanged.AddListener(SelectInterfacePanel);
        interfaceStateSelector.onValueChanged.AddListener(SelectInterfaceState);
        interfacePaneButton.onClick.AddListener(ToggleInterfacePane);
        interfaceGuides.onValueChanged.AddListener(SetInterfaceGuidesVisible);
        artworkSectorPreview.ArtworkOpened += OpenWindowArtwork;
        artworkSectorPreview.ArtworkMoved += MoveWindowArtwork;
        artworkWindowPreview.ArtworkOpened += OpenWindowArtwork;
        artworkWindowPreview.ArtworkMoved += MoveWindowArtwork;
        artworkDisabledWindowPreview.ArtworkOpened += OpenWindowArtwork;
        artworkDisabledWindowPreview.ArtworkMoved += MoveWindowArtwork;
        outputBackgroundToggle
            .GetComponent<Toggle>()
            .onValueChanged.AddListener(SetOutputArtworkBackgroundVisible);
        stateBackgroundToggle
            .GetComponent<Toggle>()
            .onValueChanged.AddListener(SetStateArtworkBackgroundVisible);
    }

    /// <summary>
    /// Releases authored-control and pooled-field subscriptions.
    /// </summary>
    private void OnDestroy()
    {
        if (!bound)
            return;
        messageSearch.onValueChanged.RemoveListener(SearchMessages);
        messageList.Clear();
        componentList.Clear();
        componentFilterDropdown.onValueChanged.RemoveListener(ChangeComponentFilter);
        addShipComponentButton.onClick.RemoveListener(RequestAddShipComponent);
        removeShipComponentButton.onClick.RemoveListener(RemoveSelectedShipComponent);
        generationTask.onValueChanged.RemoveListener(SelectGenerationTask);
        if (modelPreview != null && resetModelViewButton != null)
        {
            modelPreview.ViewChanged -= UpdateModelZoom;
            modelPreview.PlacementChanged -= UpdateComponentPlacementAction;
            modelPreview.ArcDragged -= firingArcEditor.EditFromModel;
            modelPreview.RangeEdited -= EditRangeFromModel;
            resetModelViewButton.onClick.RemoveListener(modelPreview.ResetView);
            previewWeaponButton.onClick.RemoveListener(PreviewWeapon);
            fitCombatMapButton.onClick.RemoveListener(ToggleComponentRangeView);
            drawArcButton.onClick.RemoveListener(ToggleComponentArcEditing);
            firingArcEditor.LayoutChanged -= RefreshFiringArcLayout;
            firingArcEditor.NavigationRequested -= RequestNavigation;
            changeModelButton.onClick.RemoveListener(ImportCurrentModel);
        }
        fieldScroll.WidthChanged -= HandleWidthChanged;
        fieldScroll.HeightChanged -= HandleHeightChanged;
        addMessageButton.onClick.RemoveListener(RequestAddMessage);
        collectionDropdown.onValueChanged.RemoveListener(SelectCollectionItem);
        shipDesignDropdown.onValueChanged.RemoveListener(SelectShipNameDesign);
        foreach (Button button in artworkStateSizeButtons)
            button.onClick.RemoveAllListeners();
        presentationScopeDropdown.CanSelectOption = null;
        presentationScopeDropdown.onValueChanged.RemoveListener(SelectPresentationScope);
        missionReportsToggle.onClick.RemoveListener(ToggleMissionReports);
        removeMessageButton.onClick.RemoveListener(RequestRemoveMessage);
        curveDropdown.onValueChanged.RemoveListener(SelectCurve);
        addScoreButton.onClick.RemoveListener(AddScore);
        artworkViewSelector.onValueChanged.RemoveListener(SelectFactionArtworkCategory);
        interfaceScopeSelector.onValueChanged.RemoveListener(SelectInterfaceScope);
        interfaceOpenButton.onClick.RemoveListener(OpenInterfaceWorkspace);
        interfaceSharedHeaderButton.onClick.RemoveListener(OpenSharedInterfaceHeader);
        interfaceElementSelector.onValueChanged.RemoveListener(SelectInterfaceElement);
        interfaceWindowSelector.onValueChanged.RemoveListener(SelectInterfacePanel);
        interfaceStateSelector.onValueChanged.RemoveListener(SelectInterfaceState);
        interfacePaneButton.onClick.RemoveListener(ToggleInterfacePane);
        interfaceGuides.onValueChanged.RemoveListener(SetInterfaceGuidesVisible);
        artworkSectorPreview.ArtworkOpened -= OpenWindowArtwork;
        artworkSectorPreview.ArtworkMoved -= MoveWindowArtwork;
        artworkWindowPreview.ArtworkOpened -= OpenWindowArtwork;
        artworkWindowPreview.ArtworkMoved -= MoveWindowArtwork;
        artworkDisabledWindowPreview.ArtworkOpened -= OpenWindowArtwork;
        artworkDisabledWindowPreview.ArtworkMoved -= MoveWindowArtwork;
        outputBackgroundToggle
            .GetComponent<Toggle>()
            .onValueChanged.RemoveListener(SetOutputArtworkBackgroundVisible);
        stateBackgroundToggle
            .GetComponent<Toggle>()
            .onValueChanged.RemoveListener(SetStateArtworkBackgroundVisible);
        if (illustrationBackgroundToggle != null)
            illustrationBackgroundToggle
                .GetComponent<Toggle>()
                .onValueChanged.RemoveListener(SetIllustrationBackgroundVisible);
        foreach (ContentEditorFieldView field in fieldViews)
        {
            field.Submitted -= SubmitField;
            field.ValidationRequested -= ValidateField;
            field.SelectionRequested -= RequestSelection;
            field.MediaReplacementRequested -= RequestMediaReplacement;
            field.AudioClipRemovalRequested -= RequestAudioClipRemoval;
        }
    }

    /// <summary>
    /// Displays one logical page using the same pooled controls for every record.
    /// </summary>
    /// <param name="value">The project owning the fields.</param>
    /// <param name="contentAssets">Its resolved media assets.</param>
    /// <param name="record">The selected definition.</param>
    /// <param name="page">The combined logical page, when applicable.</param>
    /// <param name="sectionName">The selected inspector tab.</param>
    /// <param name="rebind">Whether to replace field bindings or retain uncommitted drafts.</param>
    public void Render(
        ContentPackEditorProject value,
        ContentAssets contentAssets,
        ContentPackEditorRecord record,
        ContentEditorTreeNode page,
        string sectionName,
        bool rebind
    )
    {
        BindControls();
        if (
            value != project
            || record?.Key != selectedRecord?.Key
            || page?.Key != selectedPage?.Key
            || sectionName != section
        )
            ContentEditorArtworkEditTarget.Select(null);
        if (value != project || record?.Key != selectedRecord?.Key)
        {
            selectedModelDetail = 0;
            componentPanel = ComponentPanel.Banks;
        }
        if (record != selectedRecord)
        {
            selectedComponent = null;
            selectedWeaponBank = 0;
            componentViewToRestore = null;
            showOutputArtworkBackground = true;
            showIllustrationBackground = true;
            showStateArtworkBackground = true;
            artworkStateSize = 0;
        }
        if (value != project || page?.Key != selectedPage?.Key)
            messageSearch.SetTextWithoutNotify(string.Empty);
        if (page?.MissionID != null && missionScopePageKey != page.Key)
            SetMissionScope(page, null);
        if (selectedPage != null && page?.Key != selectedPage.Key)
            showMissionReports = false;
        project = value;
        assets = contentAssets;
        selectedRecord = record;
        selectedPage = page;
        availableMissionPresentations =
            page?.GetAvailableMissionPresentations().ToArray()
            ?? Array.Empty<ContentEditorMissionPresentation>();
        catalogs = value.GetCatalogs();
        section = sectionName;
        RenderFields(rebind);
    }

    /// <summary>
    /// Commits visible drafts and reports whether the form can be left safely.
    /// </summary>
    /// <returns>True when every pending field edit has been accepted.</returns>
    public bool Commit() => CommitFieldDrafts() && firingArcEditor?.Commit() != false;

    /// <summary>
    /// Resolves the current draft before changing which entry the form edits.
    /// </summary>
    /// <param name="select">Applies the requested selection.</param>
    private void RequestNavigation(Action select)
    {
        if (NavigationRequested != null)
            NavigationRequested(select);
        else if (Commit())
            select();
    }

    /// <summary>
    /// Commits regular fields before accepting an edit to the selected firing arc.
    /// </summary>
    /// <returns>Whether the regular fields and colors were accepted.</returns>
    private bool CommitFieldDrafts()
    {
        foreach (ContentEditorFieldView field in fieldViews.ToArray())
            if (field.gameObject.activeSelf)
                field.Commit();
        bool colorsAccepted = true;
        foreach (ContentEditorColorPickerView picker in colorPickers)
            if (picker.gameObject.activeSelf && !picker.Commit())
                colorsAccepted = false;
        return colorsAccepted
            && fieldViews.All(field => !field.gameObject.activeSelf || !field.HasRejectedDraft);
    }

    /// <summary>
    /// Collects the authored overrides currently displayed by this inspector section.
    /// </summary>
    /// <returns>The distinct inheritable fields with local values in the active section.</returns>
    public IReadOnlyList<ContentPackEditorField> GetOverriddenFields()
    {
        if (section == ContentEditorContentSections.ModelSection)
            return new[] { GetShipModelField() }
                .Concat(
                    fieldViews.Where(view => view.gameObject.activeSelf).Select(view => view.Field)
                )
                .Where(field => field?.CanResetToDefault == true)
                .ToArray();

        IEnumerable<ContentPackEditorField> fields = fieldViews
            .Where(view => view.gameObject.activeSelf && view.Field != null)
            .Select(view => view.Field);
        if (probabilityGrid != null)
            fields = fields
                .Where(field => !probabilityGrid.ContainsTableField(field))
                .Concat(probabilityGrid.ResetFields);
        return fields
            .Concat(
                colorPickers
                    .Where(picker => picker.gameObject.activeSelf)
                    .SelectMany(picker => new[] { picker.Field, picker.LinkField })
            )
            .Where(field => field?.CanResetToDefault == true)
            .Distinct()
            .ToArray();
    }

    /// <summary>
    /// Checks accepted values before saving without blocking navigation through unfinished content.
    /// </summary>
    /// <returns>Whether every visible authored value is valid.</returns>
    public bool Validate()
    {
        if (!Commit())
            return false;
        if (section == ContentEditorContentSections.ModelSection)
        {
            try
            {
                if (GetShipModelField() is { IsMedia: true } model)
                    ValidateField(model);
            }
            catch (ArgumentException exception)
            {
                ReportValidationError(exception.Message);
                return false;
            }
        }
        foreach (
            ContentEditorFieldView field in fieldViews.Where(field => field.gameObject.activeSelf)
        )
            field.ValidateCurrent();
        return fieldViews.All(field => !field.gameObject.activeSelf || !field.HasError);
    }

    /// <summary>
    /// Releases project bindings before hiding or replacing a project.
    /// </summary>
    /// <param name="preserveMissionSelection">Whether the same project is being refreshed.</param>
    public void Clear(bool preserveMissionSelection = false)
    {
        HideInterfaceWorkspace();
        HideMessageBrowser();
        HideComponentsWorkspace();
        if (!preserveMissionSelection)
        {
            missionScopePageKey = null;
            missionThemeKey = null;
            showMissionReports = false;
            selectedMissionReportKey = null;
        }
        messageSearch.SetTextWithoutNotify(string.Empty);
        videoStills?.Clear();
        videoResolutions = null;
        ClearMainMenuPreview();
        ClearSetupControls();
        ClearArtworkViewControls();
        firingArcPanel?.gameObject.SetActive(false);
        firingArcMount = null;
        foreach (ContentEditorFieldView field in fieldViews)
            field.Clear();
        foreach (TextMeshProUGUI label in groupLabels)
            label.gameObject.SetActive(false);
        imageDropTargets.Clear();
        foreach (RawImage image in articleImages)
        {
            image.texture = null;
            image.gameObject.SetActive(false);
        }
        foreach (RawImage row in tableRows)
            row.gameObject.SetActive(false);
        nextTableSurface = 0;
        foreach (ContentEditorColorPickerView picker in colorPickers)
            picker.Clear();
        foreach (ContentEditorCardView panel in inspectorCards)
            panel.gameObject.SetActive(false);
        outputBackgroundToggle.gameObject.SetActive(false);
        stateBackgroundToggle.gameObject.SetActive(false);
        activeInspectorCard = null;
        HidePreview();
        HideModelControls();
        ReturnModelViewerToForm();
        addMessageButton.gameObject.SetActive(false);
        collectionDropdown.gameObject.SetActive(false);
        shipDesignDropdown.gameObject.SetActive(false);
        foreach (Button button in artworkStateSizeButtons)
            button.gameObject.SetActive(false);
        presentationScopeRow.SetActive(false);
        missionReportsToggle.gameObject.SetActive(false);
        removeMessageButton.gameObject.SetActive(false);
        collectionItems = Array.Empty<XElement>();
        selectedCollection = null;
        curveGraphic.gameObject.SetActive(false);
        curveDropdown.gameObject.SetActive(false);
        scoreInput.gameObject.SetActive(false);
        addScoreButton.gameObject.SetActive(false);
        foreach (Button button in removeRowButtons)
        {
            button.onClick.RemoveAllListeners();
            button.gameObject.SetActive(false);
        }
        project = null;
        assets = null;
        selectedRecord = null;
        selectedPage = null;
        catalogs = Array.Empty<ContentPackEditorCatalog>();
        interfaceThemes = Array.Empty<ContentPackEditorRecord>();
        interfaceThemeKey = null;
        interfaceElements = Array.Empty<ContentPackEditorField[]>();
        interfaceSharedControls = Array.Empty<InterfaceSharedControl>();
        interfaceRegions = Array.Empty<(
            string,
            string,
            Graphic,
            RectTransform,
            ContentPackEditorField[]
        )>();
        foreach (ContentEditorArtworkEditTarget target in interfaceRegionTargets)
        {
            target.Clear();
            target.gameObject.SetActive(false);
        }
        interfaceSelectionOwner = null;
        probabilityGrid = null;
    }

    /// <summary>
    /// Hides the main portrait without retaining its content texture.
    /// </summary>
    public void HidePreview()
    {
        modelPreview?.Clear();
        previewImage.texture = null;
        previewPane.SetActive(false);
    }

    /// <summary>
    /// Reveals and focuses a field after a structural creation operation.
    /// </summary>
    /// <param name="field">The field to edit.</param>
    /// <param name="validationError">The current-value failure to display beside the field.</param>
    /// <returns>Whether the field has a visible control in the current form.</returns>
    public bool FocusField(ContentPackEditorField field, string validationError = null)
    {
        if (selectedRecord?.Kind == nameof(GameGenerationConfig) && field.Container != null)
            ShowGenerationField(field);
        if (interfaceWorkspace.gameObject.activeSelf)
            SelectInterfaceArtwork(field);
        if (section == "General" && ActiveMissionPresentation != null)
        {
            ContentEditorMissionPresentation presentation =
                availableMissionPresentations.FirstOrDefault(scope =>
                    scope.Fields.Any(candidate => SameField(candidate, field))
                );
            if (IsMissionReportSection)
            {
                ContentEditorMissionReport report =
                    ActiveMissionPresentation.Reports.FirstOrDefault(candidate =>
                        candidate.Fields.Any(item => SameField(item, field))
                    );
                if (report != null && report.Key != selectedMissionReportKey)
                {
                    selectedMissionReportKey = report.Key;
                    RenderFields(true);
                }
            }
            if (
                presentation != null
                && (presentation != ActiveMissionPresentation || showMissionReports)
            )
            {
                SetMissionScope(selectedPage, presentation.Theme?.Key);
                RenderFields(true);
            }
        }
        if (
            section == ContentEditorContentSections.ComponentsSection
            && ContentEditorContentSections.GetShipComponent(field) is XElement part
        )
        {
            XElement bankElement = field.XmlElement.AncestorsAndSelf("Bank").FirstOrDefault();
            int bank = bankElement?.ElementsBeforeSelf("Bank").Count() ?? 0;
            ComponentPanel panel =
                bankElement != null ? ComponentPanel.Banks : ComponentPanel.Mount;
            if (selectedComponent != part || selectedWeaponBank != bank || componentPanel != panel)
            {
                selectedComponent = part;
                selectedWeaponBank = bank;
                componentPanel = panel;
                RenderFields(true);
            }
        }
        XElement item = field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(element => element.Name.LocalName is "Message" or "NamePool");
        if (item != null && selectedCollection != item)
        {
            selectedCollection = item;
            if (IsFactionMessages)
                messageSearch.SetTextWithoutNotify(string.Empty);
            RenderFields(true);
        }
        ContentEditorFieldView row = fieldViews.SingleOrDefault(item =>
            item.gameObject.activeSelf
            && (
                SameField(item.Field, field)
                || field.XmlElement.Parent == null
                    && field.Container != null
                    && item.Field?.Container == field.Container
                    && item.Field.MemberName == field.MemberName
            )
        );
        if (row == null)
            return FocusColorPicker(field, validationError);
        if (!string.IsNullOrWhiteSpace(validationError))
        {
            row.ShowValidationError(validationError);
            RenderFields(false);
        }
        RectTransform rect = (RectTransform)row.transform;
        float top = -rect.anchoredPosition.y;
        if (rect.parent.TryGetComponent(out ContentEditorCardView card))
            top -= card.RectTransform.anchoredPosition.y;
        if (artworkFieldTops.TryGetValue(field.XmlElement, out int artworkTop))
            top = artworkTop;
        fieldScroll.ScrollArea.AlignContentTop(top);
        row.Focus();
        return true;
    }

    /// <summary>
    /// Reveals the picker for an authored color.
    /// </summary>
    /// <param name="field">The color field to reveal.</param>
    /// <param name="validationError">The optional error to display.</param>
    /// <returns>Whether an active picker was found.</returns>
    private bool FocusColorPicker(ContentPackEditorField field, string validationError = null)
    {
        ContentEditorColorPickerView picker = colorPickers.SingleOrDefault(item =>
            item.gameObject.activeSelf
            && (SameField(item.Field, field) || SameFactionColor(item.Field, field))
        );
        if (picker == null)
            return false;
        if (!string.IsNullOrWhiteSpace(validationError))
            picker.ShowError(validationError);
        RectTransform rect = (RectTransform)picker.transform;
        float top = -rect.anchoredPosition.y;
        if (rect.parent.TryGetComponent(out ContentEditorCardView card))
            top -= card.RectTransform.anchoredPosition.y;
        fieldScroll.ScrollArea.AlignContentTop(top);
        TMP_InputField input = picker.GetComponentInChildren<TMP_InputField>();
        EventSystem.current?.SetSelectedGameObject(input.gameObject);
        input.ActivateInputField();
        return true;
    }

    /// <summary>
    /// Requests responsive layout after the form's viewport changes.
    /// </summary>
    private void HandleWidthChanged() => LayoutChanged?.Invoke();

    /// <summary>
    /// Refreshes the form when the firing arc details expand or collapse.
    /// </summary>
    private void RefreshFiringArcLayout() => Refresh();

    /// <summary>
    /// Reflows the model viewport when the window height changes.
    /// </summary>
    private void HandleHeightChanged()
    {
        if (
            section
            is ContentEditorContentSections.ModelSection
                or ContentEditorContentSections.ComponentsSection
        )
            LayoutChanged?.Invoke();
    }

    /// <summary>
    /// Requests a starting-message category menu at its authored control.
    /// </summary>
    private void RequestAddMessage()
    {
        if (IsMissionReportSection)
        {
            ContentEditorMissionReport report = ActiveMissionPresentation.Reports.First(report =>
                report.Key == selectedMissionReportKey
            );
            if (report.Shared != null && Commit())
                MissionReportOverrideRequested?.Invoke(
                    ActiveMissionPresentation.Faction,
                    report,
                    report.Custom == null
                );
        }
        else if (section == "Ship names")
            AddNamePoolRequested?.Invoke();
        else
            AddMessageRequested?.Invoke(addMessageButton);
    }

    /// <summary>
    /// Opens a selected nested entry after accepting the current form's edits.
    /// </summary>
    /// <param name="index">The entry selected in the standard dropdown.</param>
    private void SelectCollectionItem(int index)
    {
        if (section == ContentEditorContentSections.ModelSection)
        {
            if (Commit())
            {
                selectedModelDetail = index;
                RenderFields(false);
            }
            else
                collectionDropdown.SetValueWithoutNotify(selectedModelDetail);
            return;
        }
        if (IsMissionReportSection)
        {
            IReadOnlyList<ContentEditorMissionReport> reports = ActiveMissionPresentation.Reports;
            if (!Commit())
            {
                collectionDropdown.SetValueWithoutNotify(
                    Array.FindIndex(
                        reports.ToArray(),
                        report => report.Key == selectedMissionReportKey
                    )
                );
                return;
            }
            selectedMissionReportKey = reports[index].Key;
            RenderFields(true);
            return;
        }
        if (!Commit())
        {
            collectionDropdown.SetValueWithoutNotify(
                Array.IndexOf(collectionItems, selectedCollection)
            );
            return;
        }
        selectedCollection = collectionItems[index];
        RenderFields(true);
    }

    /// <summary>
    /// Requests deletion of the currently displayed starting message.
    /// </summary>
    private void RequestRemoveMessage()
    {
        ContentPackEditorField title = selectedPage.Fields.First(field =>
            field.MemberName == "Title" && field.XmlElement.Parent == selectedCollection
        );
        RemoveMessageRequested?.Invoke(title);
    }

    /// <summary>
    /// Selects a probability column for the plot without discarding current field drafts.
    /// </summary>
    /// <param name="index">The selected curve.</param>
    private void SelectCurve(int index)
    {
        selectedCurve = index;
        RenderFields(false);
    }

    /// <summary>
    /// Adds one pending threshold through the grid's ordinary detached field bindings.
    /// </summary>
    private void AddScore()
    {
        if (
            !int.TryParse(
                scoreInput.text,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int score
            )
        )
        {
            ValidationFailed?.Invoke("Enter a whole-number score.");
            return;
        }
        if (!Commit())
            return;
        if (!probabilityGrid.AddScore(score))
        {
            ValidationFailed?.Invoke("That score already exists.");
            return;
        }
        Refresh(rebind: false);
    }

    /// <summary>
    /// Draws one exact stepwise probability curve beside or above its editable table.
    /// </summary>
    /// <param name="grid">The current authored probability tables.</param>
    /// <param name="x">The chart's left edge.</param>
    /// <param name="y">The chart's top edge.</param>
    /// <param name="width">The chart's available width.</param>
    /// <param name="labelIndex">The next reusable caption.</param>
    /// <returns>The occupied height.</returns>
    private int RenderCurve(
        ContentEditorNumericGrid grid,
        float x,
        float y,
        float width,
        ref int labelIndex
    )
    {
        selectedCurve = Mathf.Clamp(selectedCurve, 0, grid.Columns.Count - 1);
        if (grid.Columns.Count > 1)
        {
            curveDropdown.gameObject.SetActive(true);
            curveDropdown.ClearOptions();
            curveDropdown.AddOptions(grid.Columns.ToList());
            curveDropdown.SetValueWithoutNotify(selectedCurve);
            SetFormRect(
                (RectTransform)curveDropdown.transform,
                Mathf.RoundToInt(x + 44),
                Mathf.RoundToInt(y),
                Mathf.RoundToInt(width - 48),
                32
            );
        }
        else
            PlaceLabel(grid.Columns[0] + " (%)", labelIndex++, x + 44, y, width - 48, false);
        IReadOnlyList<KeyValuePair<int, int>> entries = grid.GetEntries(selectedCurve);
        if (entries.Count == 0)
            return 40
                + PlaceLabel(
                    "Fill a cell to preview this curve.",
                    labelIndex++,
                    x + 44,
                    y + 40,
                    width - 48,
                    false
                );
        int minimum = grid.Scores.First();
        int maximum = grid.Scores.Last();
        float low = Mathf.Min(0, entries.Min(entry => entry.Value));
        float high = Mathf.Max(100, entries.Max(entry => entry.Value));
        List<Vector2> points = new() { new Vector2(0, (entries[0].Value - low) / (high - low)) };
        float previous = points[0].y;
        foreach (var entry in entries)
        {
            float pointX =
                maximum == minimum
                    ? 0
                    : (float)(((double)entry.Key - minimum) / ((double)maximum - minimum));
            float pointY = (entry.Value - low) / (high - low);
            points.Add(new Vector2(pointX, previous));
            points.Add(new Vector2(pointX, pointY));
            previous = pointY;
        }
        points.Add(new Vector2(1, previous));
        SetFormRect(
            (RectTransform)curveGraphic.transform,
            Mathf.RoundToInt(x + 44),
            Mathf.RoundToInt(y + 44),
            Mathf.RoundToInt(width - 52),
            180
        );
        curveGraphic.gameObject.SetActive(true);
        curveGraphic.Render(points);
        PlaceLabel(
            high.ToString("0", CultureInfo.InvariantCulture),
            labelIndex++,
            x,
            y + 38,
            40,
            false
        );
        PlaceLabel(
            low.ToString("0", CultureInfo.InvariantCulture),
            labelIndex++,
            x,
            y + 208,
            40,
            false
        );
        PlaceLabel(
            minimum.ToString(CultureInfo.InvariantCulture),
            labelIndex++,
            x + 44,
            y + 232,
            70,
            false
        );
        PlaceLabel(
            maximum.ToString(CultureInfo.InvariantCulture),
            labelIndex++,
            x + width - 70,
            y + 232,
            70,
            false
        );
        return 272;
    }

    /// <summary>
    /// Publishes a committed field without owning workspace selection.
    /// </summary>
    private void HandleFieldChanged()
    {
        if (IsFactionMessages)
            RenderMessageList();
        if (selectedPage?.InterfaceCategory != null)
            RefreshInterfacePreview();
        else if (selectedPage?.Key == ContentEditorContentSections.MapMarkersPageKey)
            RenderFields(false);
        Changed?.Invoke();
    }

    /// <summary>
    /// Refreshes the component controls and preview after a committed field edit.
    /// </summary>
    /// <param name="field">The authoring field.</param>
    private void HandleFieldChanged(ContentPackEditorField field)
    {
        if (field.ContainerType == typeof(InterfaceLayer))
        {
            if (mainMenuPreview != null)
                ApplyInterfaceLayerOverrides(mainMenuPreview.gameObject);
            else if (!interfaceWorkspace.gameObject.activeSelf)
                ApplyInterfaceLayerOverrides(artworkWindowPreview.gameObject, GetInterfaceTheme());
        }
        if (
            field.XmlElement.Parent?.Name == nameof(ShipComponent.Bounds)
            || section == ContentEditorContentSections.ModelSection
                && field.ContainerType == typeof(ShipModel)
                && field.MemberName == nameof(ShipModel.Scale)
            || section == ContentEditorContentSections.ComponentsSection
                && field.MemberName
                    is nameof(Hardpoint.FacingDegrees)
                        or nameof(ShipComponent.ModelPath)
                        or nameof(WeaponBank.WeaponType)
                        or nameof(CooldownRange.Min)
                        or nameof(CooldownRange.Max)
                        or nameof(WeaponBank.Range)
        )
            refreshShipPreview = true;
        HandleFieldChanged();
    }

    /// <summary>
    /// Updates the selected mount's preview while the range field is being edited.
    /// </summary>
    /// <param name="field">The field that owns the draft.</param>
    /// <param name="text">The current input text.</param>
    private void PreviewFieldDraft(ContentPackEditorField field, string text)
    {
        if (
            section != ContentEditorContentSections.ComponentsSection
            || field.MemberName != nameof(WeaponBank.Range)
            || field.Record.Element != selectedRecord?.Element
        )
            return;
        modelPreview.PreviewWeaponRange(
            decimal.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out decimal range
            )
                ? (double)range
                : null
        );
    }

    /// <summary>
    /// Routes the range control through the selected mount's numeric field.
    /// </summary>
    /// <param name="range">The previewed distance.</param>
    /// <param name="complete">Whether to commit the gesture.</param>
    private void EditRangeFromModel(double range, bool complete)
    {
        if (section != ContentEditorContentSections.ComponentsSection)
            return;
        ContentEditorFieldView field = fieldViews.FirstOrDefault(view =>
            view.isActiveAndEnabled && view.Field?.MemberName == nameof(WeaponBank.Range)
        );
        if (field == null)
            return;
        string text = range.ToString("R", CultureInfo.InvariantCulture);
        if (!field.HasRejectedDraft)
            field.EditFromPreview(text, complete);
        else if (complete)
            RequestNavigation(() => field.EditFromPreview(text, complete: true));
    }

    /// <summary>
    /// Applies the deferred model updates after the input control has released its edit.
    /// </summary>
    private void LateUpdate()
    {
        if (!refreshShipPreview)
            return;
        refreshShipPreview = false;
        if (
            section
            is ContentEditorContentSections.ComponentsSection
                or ContentEditorContentSections.ModelSection
        )
            RenderFields(false);
    }

    /// <summary>
    /// Requests application-owned file selection for a media field.
    /// </summary>
    /// <param name="field">The target field.</param>
    private void RequestImport(ContentPackEditorField field) => ImportRequested?.Invoke(field);

    /// <summary>
    /// Requests explicit replacement of the selected pack-owned shared artwork.
    /// </summary>
    /// <param name="field">The image whose shared file will be replaced.</param>
    private void RequestMediaReplacement(ContentPackEditorField field) =>
        MediaReplacementRequested?.Invoke(field);

    /// <summary>
    /// Forwards removal of one selected audio file to the workspace owner.
    /// </summary>
    /// <param name="field">The audio list being edited.</param>
    /// <param name="index">The selected entry's stored list index.</param>
    private void RequestAudioClipRemoval(ContentPackEditorField field, int index) =>
        AudioClipRemovalRequested?.Invoke(field, index);

    /// <summary>
    /// Requests application-owned asynchronous media loading.
    /// </summary>
    /// <param name="field">The media field.</param>
    /// <param name="address">The selected asset.</param>
    /// <param name="resolution">The fullscreen video resolution, when selected.</param>
    private void RequestPreview(
        ContentPackEditorField field,
        string address,
        Vector2Int? resolution
    ) => PreviewRequested?.Invoke(field, address, resolution);

    /// <summary>
    /// Publishes a field error without owning workspace notifications.
    /// </summary>
    /// <param name="message">The validation message.</param>
    private void ReportValidationError(string message) => ValidationFailed?.Invoke(message);

    /// <summary>
    /// Reuses typed form rows for the current section.
    /// </summary>
    /// <param name="rebind">Whether to bind new values instead of only reflowing existing controls.</param>
    private void RenderFields(bool rebind)
    {
        if (section != ContentEditorContentSections.CutscenesSection)
        {
            videoStills?.Clear();
            videoResolutions = null;
        }
        if (!IsFactionMessages)
            HideMessageBrowser();
        bool strategyScreen = selectedPage?.InterfaceCategory == "Strategy view";
        if (selectedPage?.InterfaceCategory == null || strategyScreen || section == "Advanced")
            HideInterfaceWorkspace();
        messagePreviewSlot.gameObject.SetActive(false);
        bool mainMenu =
            selectedPage?.Key == ContentEditorMainMenuSettings.PageKey && section == "General";
        if (!mainMenu)
            ClearMainMenuPreview();
        artworkTheme = null;
        if (section != ContentEditorContentSections.ComponentsSection)
        {
            firingArcPanel?.gameObject.SetActive(false);
            HideComponentsWorkspace();
            firingArcMount = null;
            componentViewToRestore = null;
            if (section != ContentEditorContentSections.ModelSection)
                ReturnModelViewerToForm();
        }
        if (
            section != ContentEditorContentSections.ModelSection
            && collectionDropdown.transform.parent != fieldScroll.ScrollArea.ContentRoot
        )
            collectionDropdown.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
        if (
            selectedRecord == null
            || section
                is not (
                    ContentEditorContentSections.ModelSection
                    or ContentEditorContentSections.ComponentsSection
                )
        )
        {
            modelPreview?.Clear();
            HideModelControls();
        }
        ClearSetupControls();
        ClearArtworkViewControls();
        addMessageButton.gameObject.SetActive(false);
        collectionDropdown.gameObject.SetActive(false);
        shipDesignDropdown.gameObject.SetActive(false);
        foreach (Button button in artworkStateSizeButtons)
            button.gameObject.SetActive(false);
        presentationScopeRow.SetActive(false);
        missionReportsToggle.gameObject.SetActive(false);
        removeMessageButton.gameObject.SetActive(false);
        curveGraphic.gameObject.SetActive(false);
        curveDropdown.gameObject.SetActive(false);
        scoreInput.gameObject.SetActive(false);
        addScoreButton.gameObject.SetActive(false);
        foreach (Button button in removeRowButtons)
            button.gameObject.SetActive(false);
        foreach (TextMeshProUGUI group in groupLabels)
            group.gameObject.SetActive(false);
        foreach (ContentEditorColorPickerView picker in colorPickers)
            if (
                rebind
                || section != ContentEditorContentSections.ComponentsSection
                    && picker.Field?.IsProjectileColor == true
            )
                picker.Clear();
        imageDropTargets.Clear();
        foreach (RawImage image in articleImages)
            image.gameObject.SetActive(false);
        foreach (RawImage row in tableRows)
            row.gameObject.SetActive(false);
        nextTableSurface = 0;
        if (section != ContentEditorContentSections.ComponentsSection)
            foreach (ContentEditorCardView panel in inspectorCards)
                panel.gameObject.SetActive(false);
        outputBackgroundToggle.gameObject.SetActive(false);
        stateBackgroundToggle.gameObject.SetActive(false);
        activeInspectorCard = null;
        if (selectedRecord?.Kind == "GameEvent")
            return;
        if (rebind)
            fieldScroll.SetContentHeight(0);
        reflowingFields = !rebind;
        if (rebind)
        {
            probabilityGrid = null;
            foreach (ContentEditorFieldView field in fieldViews)
                field.Clear();
        }
        if (selectedRecord == null || section == "Advanced")
            return;
        if (section == ContentEditorContentSections.CutscenesSection)
        {
            RenderCutsceneFields();
            return;
        }
        if (section == ContentEditorContentSections.ModelSection)
        {
            RenderModelFields(rebind);
            return;
        }
        if (mainMenu)
        {
            RenderMainMenu();
            return;
        }
        if (strategyScreen)
        {
            int label = 0;
            RenderStrategyScreen(GetInterfaceTheme(), 4, ref label);
            return;
        }
        if (selectedPage?.Key == ContentEditorContentSections.MapMarkersPageKey)
        {
            RenderMapMarkers();
            return;
        }
        if (selectedPage?.InterfaceCategory != null)
        {
            RenderInterfaceWorkspace();
            return;
        }
        if (selectedRecord.Kind == "PlanetSectors")
        {
            int height = PlaceLabel(
                "Select a sector to edit its properties.",
                0,
                4,
                0,
                fieldScroll.ScrollArea.ViewportWidth - 8,
                false
            );
            fieldScroll.SetContentHeight(height, rebind);
            return;
        }
        if (section == "General" && selectedPage?.MissionPresentations.Count > 0)
        {
            RenderMissionPresentation();
            return;
        }
        if (selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) == true)
        {
            if (section == "Interfaces")
                RenderFactionArtwork();
            else if (section == "Colors")
                RenderFactionColors();
            else if (section == "Default backgrounds")
                RenderFactionDefaultBackgrounds();
            else if (section == "Messages")
                RenderFactionMessages();
            else
                RenderCombinedPage();
            return;
        }
        if (selectedRecord.Kind == "GameGenerationConfig")
        {
            RenderGenerationSettings();
            return;
        }
        if (selectedRecord.Kind == "Trait")
        {
            RenderTraitSettings();
            return;
        }
        if (selectedPage?.MissionID != null && section == "General")
        {
            RenderCombinedPage();
            return;
        }
        if (
            section == "Encyclopedia"
            || selectedRecord.Kind == "EncyclopediaEntry" && section == "General"
        )
        {
            RenderEncyclopediaFields();
            return;
        }
        if (section == ContentEditorContentSections.ComponentsSection)
        {
            previewPane.SetActive(false);
            RenderComponents(rebind);
            return;
        }
        IReadOnlyList<ContentPackEditorField> pageFields =
            selectedPage?.Fields ?? ContentEditorInspectorLayout.GetFields(selectedRecord);
        bool unit = ContentEditorUnitFactory.CanCreate(selectedRecord.Kind);
        ContentPackEditorField[] fields = pageFields.Where(IsInCurrentSection).ToArray();
        if (selectedRecord.Kind == "Officer" && section == "Audio")
        {
            RenderOfficerAudioFields(fields);
            return;
        }
        if (selectedPage?.MissionID != null && section == "Rules")
        {
            RenderMissionRules();
            return;
        }
        if (selectedRecord.Kind == "GameConfig" && section == "General")
        {
            RenderRules(fields);
            return;
        }
        if (
            (selectedPage?.RelatedRecords.Count > 0 || selectedPage?.MissionID != null)
            && section == "General"
        )
        {
            RenderCombinedPage();
            return;
        }
        previewPane.SetActive(false);
        if (unit && section == "General")
        {
            RenderUnitFields(fields);
            return;
        }
        if (unit && section == "Artwork")
        {
            RenderArtworkFields(
                pageFields
                    .Where(field =>
                        field.MediaType == ContentPackEditorMediaType.Image
                        && !field.IsMediaDirectory
                        && ContentEditorUnitArtworkLayout.SupportsMember(
                            selectedRecord,
                            field.MemberName
                        )
                    )
                    .OrderBy(field =>
                        ContentEditorUnitArtworkLayout.GetOrder(
                            selectedRecord.Kind,
                            field.MemberName
                        )
                    )
                    .ToArray()
            );
            return;
        }
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float contentWidth = InspectorContentWidth(panelWidth);
        int y = _inspectorPadding;
        if (
            selectedRecord.Kind != nameof(MessageDefinition)
            && section != "Audio"
            && !selectedRecord.Catalog.IsMap
        )
            y += RenderPreview(
                selectedRecord.ImageAddress,
                Mathf.Min(440, contentWidth),
                top: y,
                left: _inspectorPadding + 4
            );
        int fieldIndex = 0,
            groupIndex = 0,
            imageIndex = 0;
        IReadOnlyList<string> previousSections = Array.Empty<string>();
        foreach (ContentPackEditorField field in fields)
        {
            y = Mathf.CeilToInt(
                PlaceSections(
                    field.SectionPath,
                    previousSections,
                    ref groupIndex,
                    _inspectorPadding + 4,
                    y,
                    contentWidth - 8
                )
            );
            previousSections = field.SectionPath;
            float inset = Mathf.Min(field.SectionPath.Count, 4) * 16;
            float left = _inspectorPadding + inset;
            float width = contentWidth - inset;
            bool narrowMedia = field.IsMedia && width < 600;
            bool stacked =
                narrowMedia
                || width < 340 && !field.IsNumber && !field.IsBoolean && field.Choices.Count == 0;
            if (stacked)
            {
                y += PlaceLabel(
                    field.Caption,
                    groupIndex++,
                    left + 4,
                    y,
                    width - 8,
                    false,
                    field.HelpText
                );
            }
            if (section is "Artwork" or "Default backgrounds")
                y = PlaceArtworkImagePreview(
                    field,
                    left + 4,
                    y,
                    width,
                    440,
                    180,
                    ref imageIndex,
                    ref groupIndex
                );
            y += PlaceField(
                field,
                fieldIndex++,
                left,
                y,
                width,
                stacked ? 0
                    : selectedRecord.Catalog.IsMap ? 128
                    : Mathf.Min(_captionWidth, width * 0.45f)
            );
        }
        y = y > _inspectorPadding ? CompleteInspectorSection(0, panelWidth, y) : 0;
        if (selectedRecord.Catalog.Document.IsModManifest && section == "General")
            y = PlaceModRules(y, groupIndex);
        fieldScroll.SetContentHeight(y, rebind);
    }

    /// <summary>
    /// Places dependency and ordering actions next to the mod's name and version.
    /// </summary>
    /// <param name="y">The top of the dependency section.</param>
    /// <param name="groupIndex">The next reusable section label.</param>
    /// <returns>The bottom of the added controls.</returns>
    private int PlaceModRules(int y, int groupIndex)
    {
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        int width = Mathf.Max(1, Mathf.FloorToInt(InspectorContentWidth(panelWidth)) - 8);
        int start = y;
        y += _inspectorPadding;
        y += PlaceLabel(
            "Dependencies and load order",
            groupIndex,
            _inspectorPadding + 4,
            y,
            width,
            true
        );
        foreach (
            (ContentEditorModRule rule, string label) in new[]
            {
                (ContentEditorModRule.Requires, "Required mods"),
                (ContentEditorModRule.LoadBefore, "Load before"),
                (ContentEditorModRule.LoadAfter, "Load after"),
            }
        )
        {
            int count = ContentEditorModRules.GetIDs(project.Mod, rule).Count;
            PlaceInspectorAction(
                rule.ToString(),
                $"{label} ({count})…",
                _inspectorPadding + 4,
                y,
                Mathf.Min(width, 248),
                () => ModRuleRequested?.Invoke(rule)
            );
            y += 40;
        }
        return CompleteInspectorSection(start, panelWidth, y);
    }

    /// <summary>
    /// Presents an entity or standalone article with its image controls above stats and description.
    /// </summary>
    private void RenderEncyclopediaFields()
    {
        previewPane.SetActive(false);
        IReadOnlyList<ContentPackEditorField> fields =
            ContentEditorContentSections.EncyclopediaFields(selectedRecord, catalogs);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int fieldIndex = 0,
            labelIndex = 0,
            imageIndex = 0;
        int y = PlaceEncyclopediaFields(
            fields,
            _inspectorPadding,
            InspectorContentWidth(width),
            ref fieldIndex,
            ref labelIndex,
            ref imageIndex,
            _inspectorPadding
        );
        fieldScroll.SetContentHeight(CompleteInspectorSection(0, width, y), !reflowingFields);
    }

    /// <summary>
    /// Shows all supported officer responses as compact file selectors, including empty categories.
    /// </summary>
    /// <param name="fields">The officer's authored and optional voice response lists.</param>
    private void RenderOfficerAudioFields(IReadOnlyList<ContentPackEditorField> fields)
    {
        previewPane.SetActive(false);
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float width = InspectorContentWidth(panelWidth);
        int y = _inspectorPadding;
        y += PlaceLabel("Voice lines", 0, _inspectorPadding + 4, y, width - 8, true);
        y +=
            PlaceLabel(
                "Add clips for each response. One assigned clip is chosen when the response plays.",
                1,
                _inspectorPadding + 4,
                y,
                width - 8,
                false
            ) + 4;
        int index = 0;
        foreach (ContentPackEditorField field in fields)
            y += PlaceField(field, index++, _inspectorPadding, y, width, _captionWidth);
        fieldScroll.SetContentHeight(CompleteInspectorSection(0, panelWidth, y), !reflowingFields);
    }

    /// <summary>
    /// Places the common article controls for entity, reference, faction, and mission pages.
    /// </summary>
    /// <param name="fields">The article fields in presentation order.</param>
    /// <param name="y">The first available vertical position.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="fieldIndex">The next reusable field control.</param>
    /// <param name="labelIndex">The next reusable heading.</param>
    /// <param name="imageIndex">The next reusable inline preview.</param>
    /// <param name="left">The starting edge of the article fields within the form.</param>
    /// <returns>The first position below the article.</returns>
    private int PlaceEncyclopediaFields(
        IReadOnlyList<ContentPackEditorField> fields,
        int y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        ref int imageIndex,
        float left = 0
    )
    {
        bool first = true;
        foreach (
            IGrouping<string, ContentPackEditorField> group in fields.GroupBy(
                ContentEditorContentSections.EncyclopediaSection
            )
        )
        {
            if (!first)
                y += _sectionGap;
            first = false;
            string help = group.Key is "Article image" or "Description"
                ? group.First().HelpText
                : null;
            y += PlaceLabel(group.Key, labelIndex++, left + 4, y, width - 8, true, help) + 8;
            if (group.Key == "Stats")
                y = PlaceEncyclopediaStats(group, y, left, width, ref fieldIndex, ref labelIndex);
            else
                foreach (ContentPackEditorField field in group)
                {
                    if (group.Key == "Article image")
                    {
                        if (field.MemberName == "BackgroundImagePath")
                            y += PlaceLabel(
                                "Background image",
                                labelIndex++,
                                left + 4,
                                y,
                                width - 8,
                                false,
                                field.HelpText
                            );
                        bool unit =
                            field.Record == selectedRecord
                            && ContentEditorUnitArtworkLayout.SupportsMember(
                                selectedRecord,
                                field.MemberName
                            )
                            && !string.IsNullOrWhiteSpace(field.Value)
                            && ResolveArtworkTexture(field) != null;
                        if (unit)
                        {
                            y +=
                                RenderUnitArtworkPreview(
                                    field,
                                    Mathf.Min(440, width - 8),
                                    280,
                                    y,
                                    Mathf.RoundToInt(left + 4)
                                )
                                - _previewMargin
                                + 8;
                            imageIndex = articleImages.Count(image => image.gameObject.activeSelf);
                        }
                        else
                            y = PlaceArtworkImagePreview(
                                field,
                                left + 4,
                                y,
                                width,
                                440,
                                280,
                                ref imageIndex,
                                ref labelIndex
                            );
                    }
                    bool stacked = group.Key is "Article image" or "Description";
                    y += PlaceField(
                        field,
                        fieldIndex++,
                        left,
                        y,
                        group.Key == "Article image" ? Mathf.Min(448, width) : width,
                        stacked ? 0 : Mathf.Min(_captionWidth, width * 0.45f),
                        showMediaName: group.Key != "Article image"
                    );
                }
        }
        return y;
    }

    /// <summary>
    /// Edits article stats as aligned label and value rows using their existing field controls.
    /// </summary>
    /// <param name="fields">The authored stat members, retaining their list order and owners.</param>
    /// <param name="y">The first available vertical position.</param>
    /// <param name="left">The left edge of the stat columns.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="fieldIndex">The next reusable field control.</param>
    /// <param name="labelIndex">The next reusable column heading.</param>
    /// <returns>The first position below the stat rows.</returns>
    private int PlaceEncyclopediaStats(
        IEnumerable<ContentPackEditorField> fields,
        int y,
        float left,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        float labelWidth = (width - 12) * 0.6f;
        int headingHeight = PlaceLabel("Stat", labelIndex++, left + 4, y, labelWidth - 8, false);
        headingHeight = Mathf.Max(
            headingHeight,
            PlaceLabel(
                "Value",
                labelIndex++,
                left + labelWidth + 16,
                y,
                width - labelWidth - 24,
                false
            )
        );
        y += headingHeight + 4;
        foreach (var row in fields.GroupBy(field => field.Container))
        {
            int bottom = y;
            foreach (ContentPackEditorField field in row)
            {
                bool value = field.MemberName == "Value";
                int height = PlaceField(
                    field,
                    fieldIndex++,
                    left + (value ? labelWidth + 12 : 0),
                    y,
                    value ? width - labelWidth - 12 : labelWidth,
                    0
                );
                bottom = Mathf.Max(bottom, y + height);
            }
            y = bottom;
        }
        return y;
    }

    /// <summary>
    /// Finds the model field for the selected ship.
    /// </summary>
    /// <returns>The editable model path, when a ship is selected.</returns>
    private ContentPackEditorField GetShipModelField() =>
        selectedRecord?.Kind is "CapitalShip" or "Starfighter"
            ? selectedRecord.GetShipModelPath()
            : null;

    /// <summary>
    /// Sizes the model card and loads the selected file without moving its controls.
    /// </summary>
    /// <param name="resetScroll">Whether to return the inspector to its top.</param>
    private void RenderModelFields(bool resetScroll)
    {
        previewPane.SetActive(false);
        ContentPackEditorField model = GetShipModelField();
        if (model == null)
        {
            modelPreview?.Clear();
            HideModelControls();
            fieldScroll.SetContentHeight(0, resetScroll);
            return;
        }

        modelPreview.ClearHardpoints();
        var lods = project.GetCollection(
            selectedRecord,
            selectedRecord.Element,
            nameof(CapitalShip.Model),
            nameof(ShipModel.LevelOfDetails)
        );
        var entries = lods.Entries;
        if (entries.Count > 0)
            selectedModelDetail = Mathf.Clamp(selectedModelDetail, 0, entries.Count - 1);
        XElement level = entries.Count > 0 ? entries[selectedModelDetail] : null;
        ContentPackEditorField[] settings = ContentEditorInspectorLayout
            .GetShipModelSettings(selectedRecord)
            .ToArray();
        ContentPackEditorField[] billboards = settings
            .Where(field =>
                field.ContainerType == typeof(ShipModel)
                && field.MemberName
                    is nameof(ShipModel.BillboardImagePath)
                        or nameof(ShipModel.ConstructionBillboardImagePath)
            )
            .ToArray();
        bool showModel = billboards.Length == 0 || !string.IsNullOrWhiteSpace(model.Value);
        (RectInt bounds, Vector2 inset) = MeasureShipViewer();
        bool hullBounds = selectedRecord.Kind == nameof(CapitalShip);
        bool hasSettings =
            settings.Length > 0
            || entries.Count > 0
            || hullBounds
            || selectedRecord.Kind == nameof(Starfighter);
        bool beside = showModel && hasSettings && inset.x > 0;
        if (beside)
        {
            if (modelCard.transform.parent != fieldScroll.transform)
                modelCard.transform.SetParent(fieldScroll.transform, false);
            fieldScroll.SetViewportInset(inset);
        }
        else
            ReturnModelViewerToForm();
        int width = Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportWidth);
        if (!hasSettings)
            bounds = new RectInt(
                0,
                6,
                width,
                Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportHeight) - 6
            );
        int bottom = 6;
        if (showModel)
        {
            int cardBottom = RenderModelCard(model, bounds, editingComponents: false);
            if (entries.Count == 0 && modelPreview.NativeDetailCount > 1)
                PlaceModelDetailSelector(modelPreview.NativeDetailCount);
            if (!beside)
                bottom = cardBottom + 8;
        }
        else
        {
            modelPreview.Clear();
            HideModelControls();
        }
        int fieldCount = 0;
        int cardIndex = 0;
        int labelIndex = 0;
        if (billboards.Length > 0)
        {
            int imageIndex = 0;
            int y = BeginInspectorCard(ref cardIndex, "ShipBillboards", bottom, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y += PlaceLabel("Tactical billboards", labelIndex++, left, y, contentWidth, true);
            y = PlaceArtworkOutputGallery(
                billboards,
                null,
                null,
                y,
                width,
                ref fieldCount,
                ref imageIndex,
                ref labelIndex,
                useSourceDimensions: true
            );
            bottom = CompleteInspectorCard(bottom, y);
        }
        if (!showModel)
        {
            int y = BeginInspectorCard(ref cardIndex, "ShipModelImport", bottom, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y += PlaceField(model, fieldCount++, left, y, contentWidth, 120, compact: true);
            bottom = CompleteInspectorCard(bottom, y);
        }
        if (hullBounds)
        {
            int y = BeginInspectorCard(ref cardIndex, "HullBoundsCard", bottom, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            y = RenderBounds(null, y, left, contentWidth, ref fieldCount, ref labelIndex);
            bottom = CompleteInspectorCard(bottom, y);
        }
        else
            modelPreview.ShowBounds(null, component: false, apply: null);

        if (showModel)
        {
            var picker = PlaceCollectionEditor(
                0,
                bottom,
                width,
                "Detail levels",
                entries
                    .Select(
                        (entry, index) =>
                            (string)entry.Element(nameof(LevelOfDetail.Scene))
                                is { Length: > 0 } name
                                ? $"LOD {index} ({name})"
                                : $"LOD {index}"
                    )
                    .ToArray(),
                selectedModelDetail,
                "Add level",
                emptyCaption: "Use the model's native LODs",
                removeCaption: "Remove level"
            );
            picker.Selected += index =>
            {
                if (Commit())
                {
                    selectedModelDetail = index;
                    RenderFields(false);
                }
                else
                    picker.SetSelectionWithoutNotify(selectedModelDetail);
            };
            picker.AddRequested += () =>
            {
                if (!Commit())
                    return;
                selectedModelDetail = entries.Count;
                CollectionAddRequested?.Invoke(lods, new XElement(lods.ItemName));
            };
            picker.RemoveRequested += () =>
            {
                if (Commit())
                    CollectionRemoveRequested?.Invoke(lods, selectedModelDetail);
            };
            bottom += Mathf.CeilToInt(((RectTransform)picker.transform).rect.height) + 8;
        }
        if (level != null)
        {
            int y = BeginInspectorCard(ref cardIndex, "DetailLevelSettings", bottom, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            foreach (
                var field in new[]
                {
                    ContentPackEditorField.CreateOptional(
                        selectedRecord,
                        level,
                        nameof(LevelOfDetail.Scene),
                        typeof(string),
                        "GLB scene"
                    ),
                    ContentPackEditorField.CreateOptional(
                        selectedRecord,
                        level,
                        nameof(LevelOfDetail.MaxScreenHeight),
                        typeof(float),
                        "Maximum screen height",
                        defaultValue: "0"
                    ),
                }
            )
                if (
                    field.MemberName != nameof(LevelOfDetail.MaxScreenHeight)
                    || selectedModelDetail > 0
                )
                    y += PlaceField(field, fieldCount++, left, y, contentWidth, 136);
            if (selectedRecord.Kind == nameof(Starfighter))
                y += PlaceField(
                    selectedRecord.GetShipSpritePaths(level),
                    fieldCount++,
                    left,
                    y,
                    contentWidth,
                    120
                );
            bottom = CompleteInspectorCard(bottom, y);
        }
        foreach (
            var group in settings
                .Except(billboards)
                .GroupBy(field => field.Group == nameof(CapitalShip.Model))
                .OrderByDescending(group => group.Key)
        )
        {
            int y = BeginInspectorCard(ref cardIndex, "ShipModelSettingsCard", bottom, width);
            GetInspectorContentBounds(width, out float left, out float contentWidth);
            if (group.Key)
            {
                y += PlaceLabel("Appearance", labelIndex++, left, y, contentWidth, true);
                y = Mathf.CeilToInt(
                    PlaceInspectorRows(
                        group,
                        left,
                        y,
                        contentWidth,
                        ref fieldCount,
                        ref labelIndex,
                        labelWidth: 136,
                        sectionDepth: 1
                    )
                );
            }
            else
            {
                y += PlaceLabel(
                    "Movement collision",
                    labelIndex++,
                    left,
                    y,
                    contentWidth,
                    true,
                    "Sets the cylinder used to keep moving ships separated."
                );
                y = Mathf.CeilToInt(
                    PlaceInspectorRows(
                        group,
                        left,
                        y,
                        contentWidth,
                        ref fieldCount,
                        ref labelIndex,
                        labelWidth: 112,
                        sectionDepth: 2
                    )
                );
            }
            bottom = CompleteInspectorCard(bottom, y);
        }
        foreach (ContentEditorFieldView field in fieldViews.Skip(fieldCount))
            field.Clear();
        fieldScroll.SetContentHeight(bottom, resetScroll);
    }

    /// <summary>
    /// Selects a level in the native GLB group displayed in the model preview.
    /// </summary>
    /// <param name="count">The number of native levels in the imported model.</param>
    private void PlaceModelDetailSelector(int count)
    {
        collectionDropdown.transform.SetParent(modelCard.transform, false);
        collectionDropdown.gameObject.SetActive(true);
        collectionDropdown.transform.SetAsLastSibling();
        collectionDropdown.ClearOptions();
        collectionDropdown.AddOptions(
            Enumerable.Range(0, count).Select(index => $"LOD {index}").ToList()
        );
        collectionDropdown.SetValueWithoutNotify(selectedModelDetail);
        collectionDropdown.RefreshShownValue();
        int cardWidth = Mathf.FloorToInt(modelCard.RectTransform.rect.width);
        int padding = ContentEditorCardView.ContentInset;
        int selectorWidth = Mathf.Min(128, Mathf.Max(1, (cardWidth - 2 * padding) / 2));
        modelCard.SetChildRect(
            (RectTransform)collectionDropdown.transform,
            new Rect(cardWidth - padding - selectorWidth, padding, selectorWidth, 26)
        );
    }

    /// <summary>
    /// Places the common viewer above the model or hardpoint controls.
    /// </summary>
    /// <param name="model">The editable model address.</param>
    /// <param name="bounds">The model card's position and dimensions.</param>
    /// <param name="editingComponents">Whether placement controls are available.</param>
    /// <param name="hardpointSelected">Whether the selected component is a hardpoint.</param>
    /// <param name="showWeaponRange">Whether the hardpoint has a selected bank.</param>
    /// <returns>The position below the model card.</returns>
    private int RenderModelCard(
        ContentPackEditorField model,
        RectInt bounds,
        bool editingComponents,
        bool hardpointSelected = false,
        bool showWeaponRange = false
    )
    {
        const int left = 4;
        const int bottom = 8;
        const int titleHeight = 26;
        const int gap = 10;
        const int actionHeight = 34;
        const int actionWidth = 140;
        const int actionGap = 8;
        const int inset = ContentEditorCardView.ContentInset;
        const int headerHeight = titleHeight + gap;
        string address = string.IsNullOrWhiteSpace(model?.Value)
            ? null
            : model.GetMediaAddress(model.Value);
        ShipModel artwork = model?.Record.ReadShipModel();
        string billboard =
            editingComponents && (address == null || SuperlaserSelected)
                ? artwork?.BillboardImagePath
                : null;
        if (artwork != null)
            artwork.ModelPath = address;
        bool fighter = model?.Record.Kind == nameof(Starfighter);
        float? modelScale =
            editingComponents || model?.Record.Kind == nameof(CapitalShip)
                ? artwork?.Scale is float scale && float.IsFinite(scale) && scale > 0
                    ? scale
                    : 1
                : null;
        modelPreview.Show(
            assets,
            artwork,
            editingComponents ? 0 : selectedModelDetail,
            fighter,
            () =>
            {
                if (componentViewToRestore is { } view)
                {
                    componentViewToRestore = null;
                    modelPreview.RestoreView(view);
                }
                RenderFields(false);
            },
            ShowModelPreviewError,
            modelScale,
            billboard,
            renderSpriteInScene: editingComponents && fighter
        );

        string spriteAddress = modelPreview.SpriteAddress;
        Texture2D fighterSprite = null;
        if (spriteAddress != null)
        {
            try
            {
                fighterSprite = assets?.GetTexture(spriteAddress);
            }
            catch (ArgumentException)
            {
                // Leave the asset controls available to repair the address.
            }
        }
        float width = Mathf.Max(2 * inset + 1, bounds.width - 2 * left);
        int previewWidth = (int)width - 2 * inset;
        bool ready = modelPreview.Texture != null;
        bool hasModel = ready && modelPreview.HasModel;
        bool showSprite = !ready && fighterSprite != null;
        resetModelViewButton.gameObject.SetActive(ready);
        fitCombatMapButton.gameObject.SetActive(editingComponents && showWeaponRange && hasModel);
        drawArcButton.gameObject.SetActive(editingComponents && hardpointSelected && hasModel);
        Button[] buttons = editingComponents
            ? new[] { changeModelButton, resetModelViewButton, fitCombatMapButton, drawArcButton }
            : new[] { resetModelViewButton, changeModelButton };
        Selectable[] actions = modelPreview
            .ShowNativeControls(hasModel && !editingComponents)
            .Cast<Selectable>()
            .Concat(buttons.Where(button => button.gameObject.activeSelf))
            .ToArray();
        int minimumActionWidth =
            Mathf.CeilToInt(
                editingComponents && ready
                    ? changeModelLabel.GetPreferredValues("Place on hull").x
                    : changeModelLabel.GetPreferredValues("Change model...").x
            ) + 24;
        int columns = Mathf.Clamp(
            (previewWidth + actionGap) / (minimumActionWidth + actionGap),
            1,
            actions.Length
        );
        while (columns > 2 && actions.Length % columns == 1)
            columns--;
        int rows = (actions.Length + columns - 1) / columns;
        int actionsHeight = rows * actionHeight + (rows - 1) * actionGap;
        bool showHint = ready || showSprite;
        int helpHeight =
            !showHint ? 0
            : previewWidth >= 420 ? 26
            : 44;
        modelCard.Begin(bounds.x + left, bounds.y, width);
        int cardChromeHeight = 2 * inset + headerHeight + gap + actionsHeight + helpHeight;
        int previewHeight =
            showSprite ? 180
            : address == null && !ready ? 108
            : Mathf.Max(editingComponents ? 180 : 144, bounds.height - bottom - cardChromeHeight);
        modelCard.Complete(cardChromeHeight + previewHeight);
        modelFileName.gameObject.SetActive(true);
        modelCard.SetChildRect(
            modelFileName.rectTransform,
            new Rect(
                inset,
                inset,
                editingComponents
                    ? previewWidth
                    : Mathf.Max(1, previewWidth - Mathf.Min(138, previewWidth / 2 + 10)),
                titleHeight
            )
        );
        modelFileName.text =
            spriteAddress != null ? "Squadron sprite"
            : billboard != null ? "Completed billboard"
            : address != null ? GetModelFileName(address)
            : "No model assigned";
        int previewTop = inset + headerHeight;
        modelCard.SetChildRect(
            modelViewport,
            new Rect(inset, previewTop, previewWidth, previewHeight)
        );
        modelPreview.SetViewportBackground(modelViewport.GetComponent<Image>().color);
        modelPreview.ResizeViewport(previewWidth, previewHeight);
        Texture texture = modelPreview.Texture;
        modelImage.texture = texture ?? fighterSprite;
        modelImage.enabled = modelImage.texture != null;
        modelImage.raycastTarget = ready;
        RectTransform imageRect = modelImage.rectTransform;
        imageRect.anchorMin = showSprite ? Vector2.one * 0.5f : Vector2.zero;
        imageRect.anchorMax = showSprite ? Vector2.one * 0.5f : Vector2.one;
        imageRect.anchoredPosition = Vector2.zero;
        float spriteScale = showSprite
            ? Mathf.Min(
                (float)previewWidth / fighterSprite.width,
                (float)previewHeight / fighterSprite.height
            ) * 0.85f
            : 0;
        imageRect.sizeDelta = showSprite
            ? new Vector2(fighterSprite.width, fighterSprite.height) * spriteScale
            : Vector2.zero;
        modelStatus.gameObject.SetActive(!modelImage.enabled);
        modelStatus.text =
            address == null && billboard == null
                ? editingComponents
                    ? "Add a 3D model in the Model tab to place components."
                    : "Import a GLB to preview this ship."
                : modelPreview.LoadFailed
                    ? "Could not open this model. Choose another GLB."
                    : "Loading model...";
        resetModelViewButton.interactable = ready;
        resetModelViewLabel.text = editingComponents ? "Fit ship" : "Reset view";
        changeModelButton.interactable = model != null;
        changeModelLabel.text =
            editingComponents ? "Open Model"
            : address == null ? "Import GLB..."
            : "Change model...";
        modelHelp.text = showSprite
            ? editingComponents
                ? "Add a 3D model to place components."
                : Path.GetFileName(spriteAddress.Replace('\\', '/'))
            : hasModel
                ? "Drag to rotate. Scroll to zoom."
                : "Scroll to zoom.";
        modelHelp.textWrappingMode = TextWrappingModes.Normal;
        int actionsTop = previewTop + previewHeight + gap;
        int buttonTop = actionsTop + helpHeight;
        bool showZoom = ready && !editingComponents && previewWidth >= 320;
        modelHelp.gameObject.SetActive(showHint);
        modelZoomLabel.gameObject.SetActive(showZoom);
        if (showHint)
            modelCard.SetChildRect(
                modelHelp.rectTransform,
                new Rect(inset, actionsTop, previewWidth - (showZoom ? 52 : 0), helpHeight)
            );
        if (showZoom)
            modelCard.SetChildRect(
                modelZoomLabel.rectTransform,
                new Rect(inset + previewWidth - 44, actionsTop, 44, helpHeight)
            );
        int buttonWidth = Mathf.Min(
            actionWidth,
            (previewWidth - (columns - 1) * actionGap) / columns
        );
        int toolbarWidth = columns * buttonWidth + (columns - 1) * actionGap;
        modelCard.SetChildRect(
            modelActions,
            new Rect(
                editingComponents ? inset : inset + previewWidth - toolbarWidth,
                buttonTop,
                toolbarWidth,
                actionsHeight
            )
        );
        for (int index = 0; index < actions.Length; index++)
            UILayout.SetSourceRect(
                (RectTransform)actions[index].transform,
                index % columns * (buttonWidth + actionGap),
                index / columns * (actionHeight + actionGap),
                buttonWidth,
                actionHeight
            );
        UpdateModelZoom();
        return bounds.y + cardChromeHeight + previewHeight + bottom;
    }

    /// <summary>
    /// Plays the selected weapon with the current inspector values.
    /// </summary>
    private void PreviewWeapon()
    {
        if (!Commit() || selectedRecord == null)
            return;
        Superlaser superlaser = null;
        if (SuperlaserSelected)
        {
            superlaser = selectedRecord.ReadShipSuperlaser(out string error);
            if (superlaser == null)
            {
                ReportValidationError(
                    $"Weapon preview could not play. {error ?? "Superlaser settings are missing."}"
                );
                return;
            }
        }
        string factionPath = $"Factions/{selectedRecord.Catalog?.Faction}/";
        int factionIndex = Array.FindIndex(
            project?.Definition?.FactionPaths?.ToArray() ?? Array.Empty<string>(),
            path => path.StartsWith(factionPath, StringComparison.Ordinal)
        );
        _ = modelPreview.PreviewWeaponAsync(
            superlaser,
            factionIndex,
            clip => WeaponPreviewSoundRequested?.Invoke(clip),
            ReportValidationError
        );
    }

    /// <summary>
    /// Opens the ordinary media picker for the selected ship model.
    /// </summary>
    private void ImportCurrentModel()
    {
        ContentPackEditorField model = GetShipModelField();
        if (section == ContentEditorContentSections.ComponentsSection)
        {
            if (modelPreview.HasModel)
                ToggleComponentHullPlacement();
            else
                ModelSectionRequested?.Invoke();
            return;
        }
        if (model != null)
            RequestImport(model);
    }

    /// <summary>
    /// Refreshes placement controls and guidance from the current preview mode.
    /// </summary>
    private void UpdateComponentPlacementAction()
    {
        if (section != ContentEditorContentSections.ComponentsSection || !modelPreview.HasModel)
            return;
        changeModelButton.interactable = modelPreview.CanPlaceOnHull;
        bool hasPlacement =
            selectedComponent?.Element(nameof(ShipComponent.Position)) != null
            || !string.IsNullOrWhiteSpace(
                (string)selectedComponent?.Element(nameof(ShipComponent.ModelNodePath))
            );
        changeModelLabel.text =
            modelPreview.PlacingNewHardpoint ? "Cancel add"
            : modelPreview.PlacingOnHull ? "Cancel move"
            : hasPlacement ? "Move on hull"
            : "Place on hull";
        if (placeShipComponentButton.gameObject.activeSelf)
        {
            placeShipComponentButton.interactable = modelPreview.CanPlaceOnHull;
            placeShipComponentButton.GetComponentInChildren<TMP_Text>().text =
                changeModelLabel.text;
        }
        if (fitCombatMapLabel != null)
            fitCombatMapLabel.text = modelPreview.RangeViewSelected ? "Ship view" : "Range view";
        bool drawing = modelPreview.DrawingArc;
        drawArcButton.interactable = modelPreview.CanDrawArc;
        drawArcLabel.text = drawing ? "Done" : "Draw arc";
        modelHelp.text =
            drawing ? "Drag to shape the arc. Use ±90° to extend an edge."
            : modelPreview.PlacingNewHardpoint
                ? "Click the hull to place the new component. Esc cancels."
            : modelPreview.PlacingOnHull
                ? "Click the hull to place the selected component. Esc cancels."
            : selectedComponent == null ? "Add a component to place it on the ship."
            : !hasPlacement ? "Choose Place on hull, then click the ship."
            : modelPreview.FramingCombatMap ? "Drag the green handle to adjust range."
            : modelPreview.CanDrawArc
                ? "Select a marker, drag an arc handle, or drag empty space to orbit."
            : "Select a marker, drag it to move the part, or drag empty space to orbit.";
    }

    /// <summary>
    /// Cancels the current placement, drag, or arc edit.
    /// </summary>
    /// <returns>Whether the preview canceled an active gesture.</returns>
    internal bool TryCancelHardpointTool() => modelPreview && modelPreview.CancelHardpointTool();

    /// <summary>
    /// Updates magnification while scrolling the preview.
    /// </summary>
    private void UpdateModelZoom()
    {
        modelZoomLabel.text = Mathf.RoundToInt(modelPreview.Zoom * 100) + "%";
        UpdateComponentPlacementAction();
    }

    /// <summary>
    /// Displays the selected model's actual filename.
    /// </summary>
    /// <param name="address">The selected content address.</param>
    /// <returns>The basename with its GLB extension.</returns>
    private static string GetModelFileName(string address)
    {
        string file = Path.GetFileName(address.Replace('\\', '/'));
        return file.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) ? file : file + ".glb";
    }

    /// <summary>
    /// Hides the complete model card when another section is selected.
    /// </summary>
    private void HideModelControls() => modelCard?.gameObject.SetActive(false);

    /// <summary>
    /// Shows the load failure through the editor's standard notification.
    /// </summary>
    /// <param name="message">The model loader's error.</param>
    private void ShowModelPreviewError(string message)
    {
        ReportValidationError(message);
        RenderFields(false);
    }

    /// <summary>
    /// Fits a preview into an explicit slot and reserves the same height in the scrolling form.
    /// </summary>
    /// <param name="address">The image used by the current tab.</param>
    /// <param name="width">The available column width.</param>
    /// <param name="maximumHeight">The largest useful image height for this presentation.</param>
    /// <param name="top">The top of the preview in the form.</param>
    /// <param name="left">The left edge of the preview in the form.</param>
    /// <param name="smooth">Whether the preview should use filtered artwork.</param>
    /// <returns>The vertical space occupied by the preview and its trailing margin.</returns>
    private int RenderPreview(
        string address,
        float width,
        float maximumHeight = 280,
        int top = 0,
        int left = 4,
        bool smooth = false
    )
    {
        ContentPackEditorField unitImage = selectedRecord
            ?.GetFields()
            .OrderBy(field => field.MemberName == "EncyclopediaImagePath" ? 0 : 1)
            .FirstOrDefault(field =>
                ContentEditorUnitArtworkLayout.SupportsMember(selectedRecord, field.MemberName)
                && field.MemberName != ContentEditorUnitArtworkLayout.BackgroundMember
                && !string.IsNullOrWhiteSpace(address)
                && field.Value == address
            );
        if (unitImage != null)
            return RenderUnitArtworkPreview(unitImage, width, maximumHeight, top, left);
        Texture2D texture = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(address))
                texture = smooth ? assets.GetSmoothTexture(address) : assets.GetTexture(address);
        }
        catch (ArgumentException)
        {
            ValidationFailed?.Invoke("Image path is invalid. Use Import to choose an image.");
        }
        previewImage.texture = texture;
        previewPane.SetActive(texture != null);
        if (texture == null)
            return 0;
        int height = Mathf.CeilToInt(
            Mathf.Min(maximumHeight, width * texture.height / texture.width)
        );
        SetFormRect(
            (RectTransform)previewPane.transform,
            left,
            top,
            Mathf.FloorToInt(width - 8),
            height
        );
        UILayout.SetSourceRect(
            (RectTransform)previewImage.transform.parent,
            0,
            0,
            Mathf.FloorToInt(width - 8),
            height
        );
        previewImage.enabled = true;
        previewImage.GetComponent<AspectRatioFitter>().aspectRatio =
            (float)texture.width / texture.height;
        return height + _previewMargin;
    }

    /// <summary>
    /// Composes the unit inspector's image using the same backdrop as its artwork gallery.
    /// </summary>
    /// <param name="field">The unit artwork selected for the inspector.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="maximumHeight">The maximum preview height.</param>
    /// <param name="top">The preview's vertical position within the current form.</param>
    /// <param name="left">The preview's horizontal position within the current form.</param>
    /// <returns>The preview height and trailing margin.</returns>
    private int RenderUnitArtworkPreview(
        ContentPackEditorField field,
        float width,
        float maximumHeight,
        int top = 0,
        int left = 4
    )
    {
        Texture2D texture = ResolveArtworkTexture(field);
        if (texture == null)
            return 0;
        artworkTheme = ResolveUnitFactionTheme();
        Vector2Int dimensions = new(texture.width, texture.height);
        int imageWidth = Mathf.Max(1, Mathf.FloorToInt(width - 8));
        int imageHeight = Mathf.Max(
            1,
            Mathf.CeilToInt(imageWidth * dimensions.y / (float)dimensions.x)
        );
        if (imageHeight > maximumHeight)
        {
            imageHeight = Mathf.FloorToInt(maximumHeight);
            imageWidth = Mathf.Max(
                1,
                Mathf.RoundToInt(imageHeight * dimensions.x / (float)dimensions.y)
            );
        }
        var gameplay = GetGameplayArtworkBackground(field);
        Texture2D background =
            gameplay.Texture
            ?? GetArtworkBackground(
                new[] { field },
                ResolveEffectiveUnitBackground(
                    selectedRecord
                        .GetFields()
                        .FirstOrDefault(candidate =>
                            candidate.MemberName == ContentEditorUnitArtworkLayout.BackgroundMember
                        )
                ),
                ResolveUnitCompactBackground()
            );
        int imageIndex = 0;
        PlaceArtworkComposition(
            "Unit-preview",
            left,
            top,
            imageWidth,
            imageHeight,
            dimensions,
            background,
            texture,
            Array.Empty<Texture2D>(),
            ref imageIndex,
            fitEntity: true,
            backgroundUv: gameplay.Texture == null ? new Rect(0, 0, 1, 1) : gameplay.Uv
        );
        return imageHeight + _previewMargin;
    }

    /// <summary>
    /// Selects the current page's form fields without exposing the same property in several tabs.
    /// </summary>
    /// <param name="field">The authored field to classify.</param>
    /// <returns>Whether the field belongs in the active inspector tab.</returns>
    private bool IsInCurrentSection(ContentPackEditorField field)
    {
        if (field.MemberName == nameof(BaseGameEntity.ArtworkLayerOrder))
            return false;
        if (field.Record.Kind == "ContentPack" && field.Group == "Preloads")
            return false;
        if (selectedRecord.Kind == "PlanetSector" && field.Group == "Planets")
            return false;
        if (ContentEditorContentSections.GetShipSection(field) is { } shipSection)
            return section == shipSection;
        if (ContentEditorPlanetArtwork.IsImageField(field))
            return section == ContentEditorPlanetArtwork.GetSection(field);
        if (section == "Encyclopedia")
            return true;
        if (
            ContentEditorContentSections.HasEncyclopedia(selectedRecord)
            && ContentEditorContentSections.IsEncyclopediaField(field)
        )
            return false;
        if (
            selectedRecord.Kind == "GameConfig"
            && selectedPage == null
            && ContentPackEditorFieldMetadata.IsMissionField(field)
        )
            return false;
        return section switch
        {
            "Audio" => field.MediaType == ContentPackEditorMediaType.Audio,
            "Artwork" => field.IsMedia
                && field.MediaType != ContentPackEditorMediaType.Audio
                && (
                    selectedRecord.Kind != "ContentPack"
                    || field.MediaType != ContentPackEditorMediaType.Video
                ),
            _ => !field.IsMedia,
        };
    }

    /// <summary>
    /// Presents a unit's current output images, effective backgrounds, and state-specific overrides.
    /// </summary>
    /// <param name="fields">The unit's editable artwork fields.</param>
    private void RenderArtworkFields(ContentPackEditorField[] fields)
    {
        artworkTheme = ResolveUnitFactionTheme();
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int y = 6;
        int fieldIndex = 0,
            labelIndex = 0,
            imageIndex = 0,
            panelIndex = 0;
        ContentPackEditorField backgroundField = fields.FirstOrDefault(field =>
            field.MemberName == ContentEditorUnitArtworkLayout.BackgroundMember
        );
        Texture2D background = ResolveEffectiveUnitBackground(backgroundField);
        Texture2D compactBackground = ResolveUnitCompactBackground();
        Texture2D travelBackground = selectedRecord.Kind
            is "Officer"
                or "SpecialForce"
                or "Regiment"
                or "Building"
            ? ResolveUnitCompactBackground(inTransit: true)
            : null;
        ContentPackEditorField[] normal = fields
            .Where(field =>
                field != backgroundField
                && !ContentEditorUnitArtworkLayout.IsStateSpecific(field.MemberName)
            )
            .ToArray();
        ContentPackEditorField[] states = fields
            .Where(field => ContentEditorUnitArtworkLayout.IsStateSpecific(field.MemberName))
            .ToArray();
        ContentPackEditorField[] illustrations = normal
            .Where(ContentEditorUnitArtworkLayout.IsIllustration)
            .ToArray();
        ContentPackEditorField[] display = normal
            .Where(field => !ContentEditorUnitArtworkLayout.IsIllustration(field))
            .ToArray();

        if (illustrations.Length > 0)
        {
            int panelStart = y;
            y = BeginArtworkPanel(ref panelIndex, "Illustrations", y, width);
            Texture2D illustrationBackground = GetArtworkBackground(
                illustrations,
                background,
                null
            );
            y = PlaceArtworkSectionHeader(
                "Messages and encyclopedia",
                illustrationBackground != null ? GetIllustrationBackgroundToggle() : null,
                showIllustrationBackground,
                y,
                width,
                ref labelIndex
            );
            if (
                illustrations.Length == 2
                && illustrations[0].Value == illustrations[1].Value
                && ResolveArtworkTexture(illustrations[0]) != null
            )
            {
                GetInspectorContentBounds(width, out float left, out float availableWidth);
                y +=
                    PlaceLabel(
                        "Both slots use the same image.",
                        labelIndex++,
                        left,
                        y,
                        availableWidth,
                        false
                    ) + 4;
            }
            y +=
                PlaceLabel(
                    "Message backgrounds depend on the report.",
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false
                ) + 4;
            y = PlaceArtworkOutputGallery(
                illustrations,
                showIllustrationBackground ? illustrationBackground : null,
                null,
                y,
                width,
                ref fieldIndex,
                ref imageIndex,
                ref labelIndex
            );
            y = CompleteInspectorCard(panelStart, y);
        }

        if (display.Length > 0)
        {
            int panelStart = y;
            y = BeginArtworkPanel(ref panelIndex, "Images", y, width);
            y = PlaceArtworkSectionHeader(
                "Gameplay images",
                GetArtworkBackground(display, background, compactBackground) != null
                || display.Any(field => GetGameplayArtworkBackground(field).Texture != null)
                    ? outputBackgroundToggle
                    : null,
                showOutputArtworkBackground,
                y,
                width,
                ref labelIndex
            );
            y = PlaceArtworkCutsAction(normal, y, width);
            y = PlaceArtworkOutputGallery(
                display,
                showOutputArtworkBackground ? background : null,
                showOutputArtworkBackground ? compactBackground : null,
                y,
                width,
                ref fieldIndex,
                ref imageIndex,
                ref labelIndex
            );
            y = CompleteInspectorCard(panelStart, y);
        }

        if (states.Length > 0)
        {
            int panelStart = y;
            y = BeginArtworkPanel(ref panelIndex, "GameplayStates", y, width);
            y = PlaceArtworkSectionHeader(
                "Gameplay states",
                compactBackground != null
                || travelBackground != null
                || display.Any(field => GetGameplayArtworkBackground(field).Texture != null)
                    ? stateBackgroundToggle
                    : null,
                showStateArtworkBackground,
                y,
                width,
                ref labelIndex
            );
            y = PlaceArtworkStateSize(states, y, width);
            y = PlaceArtworkStateGallery(
                display,
                states,
                showStateArtworkBackground ? background : null,
                showStateArtworkBackground ? compactBackground : null,
                showStateArtworkBackground ? travelBackground : null,
                y,
                width,
                ref fieldIndex,
                ref imageIndex,
                ref labelIndex
            );
            y = CompleteInspectorCard(panelStart, y);
        }

        if (backgroundField != null)
        {
            int panelStart = y;
            y = BeginArtworkPanel(ref panelIndex, "Background", y, width);
            GetInspectorContentBounds(width, out float left, out float availableWidth);
            float backgroundWidth = Mathf.Min(232, availableWidth);
            bool ship = selectedRecord.Kind is "CapitalShip" or "Starfighter";
            y +=
                PlaceLabel(
                    ship ? "Encyclopedia background" : "Background",
                    labelIndex++,
                    left,
                    y,
                    availableWidth,
                    true
                ) + 6;
            if (selectedRecord.Kind == "Officer")
                y +=
                    PlaceLabel(
                        "Visible through transparent encyclopedia artwork. Message backgrounds depend on the report.",
                        labelIndex++,
                        left,
                        y,
                        availableWidth,
                        false
                    ) + 6;
            else if (ship)
                y +=
                    PlaceLabel(
                        "Gameplay previews use the backgrounds from their matching windows.",
                        labelIndex++,
                        left,
                        y,
                        availableWidth,
                        false
                    ) + 6;
            if (background != null)
                y = PlaceEffectiveBackgroundPreview(
                    backgroundField,
                    background,
                    left,
                    y,
                    backgroundWidth,
                    ref imageIndex,
                    ref labelIndex
                );
            y += PlaceField(backgroundField, fieldIndex++, left, y, backgroundWidth, 0, 0, true);
            y = CompleteInspectorCard(panelStart, y);
        }
        fieldScroll.SetContentHeight(y + 24, !reflowingFields);
    }

    /// <summary>
    /// Places a compact artwork section title with its preview-only background control.
    /// </summary>
    /// <param name="caption">The section caption.</param>
    /// <param name="toggle">The preview control owned by the section, if a background can be shown.</param>
    /// <param name="isChecked">Whether this section currently composites its background.</param>
    /// <param name="y">The section's top edge.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <returns>The first position below the title and control.</returns>
    private int PlaceArtworkSectionHeader(
        string caption,
        UICheckboxView toggle,
        bool isChecked,
        int y,
        float width,
        ref int labelIndex
    )
    {
        GetInspectorContentBounds(width, out float contentLeft, out float contentWidth);
        if (toggle == null)
            return y + PlaceLabel(caption, labelIndex++, contentLeft, y, contentWidth, true) + 6;
        const int toggleHeight = 26;
        TMP_Text toggleLabel = toggle.GetComponentInChildren<TMP_Text>(true);
        RectInt labelBounds = UILayout.GetSourceRect(toggleLabel.rectTransform);
        float toggleWidth = Mathf.Min(
            contentWidth,
            labelBounds.x + Mathf.CeilToInt(toggleLabel.GetPreferredValues(toggleLabel.text).x)
        );
        bool sharesHeadingRow = contentWidth >= 400;
        int headingHeight = PlaceLabel(
            caption,
            labelIndex++,
            contentLeft,
            y,
            sharesHeadingRow ? contentWidth - toggleWidth - 12 : contentWidth,
            true
        );
        int toggleTop = sharesHeadingRow ? y : y + headingHeight + 4;
        RectInt toggleBounds = SetFormRect(
            (RectTransform)toggle.transform,
            contentLeft + contentWidth - toggleWidth,
            toggleTop,
            toggleWidth,
            toggleHeight
        );
        UILayout.SetSourceRect(
            toggleLabel.rectTransform,
            labelBounds.x,
            labelBounds.y,
            Mathf.Max(1, toggleBounds.width - labelBounds.x),
            labelBounds.height
        );
        toggle.SetIsCheckedWithoutNotify(isChecked);
        toggle.gameObject.SetActive(true);
        return Mathf.Max(y + headingHeight, toggleTop + toggleHeight) + 6;
    }

    /// <summary>
    /// Offers standard output generation after a usable large unit image has been selected.
    /// </summary>
    /// <param name="fields">The unit's ordinary output image fields.</param>
    /// <param name="y">The first available position in the images card.</param>
    /// <param name="width">The complete form width.</param>
    /// <returns>The first position below the optional generation action.</returns>
    private int PlaceArtworkCutsAction(
        IReadOnlyList<ContentPackEditorField> fields,
        int y,
        float width
    )
    {
        if (!ContentEditorUnitArtworkLayout.SupportsStandardCuts(selectedRecord))
            return y;
        ContentPackEditorField source = null;
        ContentPackEditorField[] targets = null;
        foreach (
            string member in ContentEditorUnitArtworkLayout.GetGenerationSourceMembers(
                selectedRecord.Kind
            )
        )
        {
            ContentPackEditorField candidate = fields.FirstOrDefault(field =>
                field.MemberName == member
            );
            if (candidate == null || !ContentEditorUnitArtworkLayout.IsCutSource(candidate))
                continue;
            Texture2D texture = ResolveArtworkTexture(candidate);
            if (texture == null)
                continue;
            Vector2Int sourceSize = new(texture.width, texture.height);
            targets = fields
                .Where(field =>
                    ContentEditorUnitArtworkLayout.TryGetCutDimensions(
                        candidate,
                        field,
                        sourceSize,
                        out _
                    )
                )
                .OrderBy(GetArtworkOutputOrder)
                .ToArray();
            if (targets.Length == 0)
                continue;
            source = candidate;
            break;
        }
        if (source == null)
            return y;

        artworkCutsButton ??= Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot);
        artworkCutsButton.name = "GenerateArtworkCuts";
        artworkCutsButton.onClick.RemoveAllListeners();
        ContentPackEditorField capturedSource = source;
        IReadOnlyList<ContentPackEditorField> capturedTargets = targets;
        artworkCutsButton.onClick.AddListener(() =>
        {
            if (Commit())
                ArtworkCutsRequested?.Invoke(capturedSource, capturedTargets);
        });
        string sourceName = source.MemberName switch
        {
            "MessageImagePath" => "message",
            "DisplayImagePath" => "display",
            "BattleResultImagePath" => "battle result",
            "SmallDisplayImagePath" => "small display",
            _ => "encyclopedia",
        };
        artworkCutsButton.GetComponentInChildren<TMP_Text>().text =
            "Generate cuts from " + sourceName + " image";
        GetInspectorContentBounds(width, out float contentLeft, out float contentWidth);
        SetFormRect(
            (RectTransform)artworkCutsButton.transform,
            contentLeft,
            y,
            Mathf.Min(380, contentWidth),
            34
        );
        artworkCutsButton.gameObject.SetActive(true);
        return y + 50;
    }

    /// <summary>
    /// Changes only the ordinary output preview composition without editing content data.
    /// </summary>
    /// <param name="visible">Whether output previews should show their effective background.</param>
    private void SetOutputArtworkBackgroundVisible(bool visible)
    {
        showOutputArtworkBackground = visible;
        RenderFields(false);
    }

    /// <summary>
    /// Creates the independent background preview control for the illustrations card.
    /// </summary>
    /// <returns>The shared checkbox style configured for illustrations.</returns>
    private UICheckboxView GetIllustrationBackgroundToggle()
    {
        if (illustrationBackgroundToggle != null)
            return illustrationBackgroundToggle;
        illustrationBackgroundToggle = Instantiate(
            outputBackgroundToggle,
            fieldScroll.ScrollArea.ContentRoot
        );
        illustrationBackgroundToggle.name = "IllustrationBackgroundToggle";
        illustrationBackgroundToggle
            .GetComponent<Toggle>()
            .onValueChanged.AddListener(SetIllustrationBackgroundVisible);
        return illustrationBackgroundToggle;
    }

    /// <summary>
    /// Changes the illustration background preview for the current record.
    /// </summary>
    /// <param name="visible">Whether to show the effective background behind illustrations.</param>
    private void SetIllustrationBackgroundVisible(bool visible)
    {
        showIllustrationBackground = visible;
        RenderFields(false);
    }

    /// <summary>
    /// Changes only the gameplay-state preview composition without editing content data.
    /// </summary>
    /// <param name="visible">Whether state previews should show their effective background.</param>
    private void SetStateArtworkBackgroundVisible(bool visible)
    {
        showStateArtworkBackground = visible;
        RenderFields(false);
    }

    /// <summary>
    /// Opens one content-owning unit-artwork card with a fixed inset and clipping boundary.
    /// </summary>
    /// <param name="panelIndex">The next reusable panel index.</param>
    /// <param name="name">The stable panel name.</param>
    /// <param name="start">The card's form-space top position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fixedParent">The parent for a card that stays outside the form's scroll area.</param>
    /// <returns>The first content position inside the card.</returns>
    private int BeginInspectorCard(
        ref int panelIndex,
        string name,
        int start,
        float width,
        Transform fixedParent = null
    )
    {
        while (inspectorCards.Count <= panelIndex)
        {
            RawImage panel = Instantiate(artworkPanelTemplate, fieldScroll.ScrollArea.ContentRoot);
            ContentEditorCardView card =
                panel.GetComponent<ContentEditorCardView>()
                ?? panel.gameObject.AddComponent<ContentEditorCardView>();
            card.transform.SetAsFirstSibling();
            inspectorCards.Add(card);
        }
        activeInspectorCard = inspectorCards[panelIndex++];
        Transform parent = fixedParent ?? fieldScroll.ScrollArea.ContentRoot;
        if (activeInspectorCard.transform.parent != parent)
            activeInspectorCard.transform.SetParent(parent, false);
        activeInspectorCard.name = name;
        activeInspectorCardTop = start;
        activeInspectorCard.Begin(
            _inspectorCardLeft,
            start,
            Mathf.Max(1, Mathf.FloorToInt(width - _inspectorCardLeft * 2))
        );
        return start + ContentEditorCardView.ContentInset;
    }

    /// <summary>
    /// Uses the authored artwork names consumed by the editor's preview export.
    /// </summary>
    /// <param name="panelIndex">The next reusable artwork panel.</param>
    /// <param name="name">The generated object's name.</param>
    /// <param name="start">The starting position.</param>
    /// <param name="width">The available width.</param>
    /// <returns>The position where the panel's controls start.</returns>
    private int BeginArtworkPanel(ref int panelIndex, string name, int start, float width) =>
        BeginInspectorCard(ref panelIndex, artworkPanelTemplate.name + "-" + name, start, width);

    /// <summary>
    /// Finalizes the active inspector card and releases it as the placement parent.
    /// </summary>
    /// <param name="start">The card's form-space top position.</param>
    /// <param name="contentBottom">The first position below its final child.</param>
    /// <returns>The first position below the card and its inter-card gap.</returns>
    private int CompleteInspectorCard(int start, int contentBottom)
    {
        if (activeInspectorCard == null)
            throw new InvalidOperationException("No inspector card is active.");
        int bottom = contentBottom + ContentEditorCardView.ContentInset;
        activeInspectorCard.Complete(bottom - start);
        activeInspectorCard = null;
        activeInspectorCardTop = 0;
        return bottom + _sectionGap;
    }

    /// <summary>
    /// Converts a form-space rectangle into the active card's padded local coordinates.
    /// </summary>
    /// <param name="child">The child being placed.</param>
    /// <param name="x">The requested form-space left edge.</param>
    /// <param name="y">The requested form-space top edge.</param>
    /// <param name="width">The requested width.</param>
    /// <param name="height">The requested height, which may be zero for auto-sized fields.</param>
    /// <returns>The rectangle to pass to the child's layout implementation.</returns>
    private Rect PrepareFormRect(RectTransform child, float x, float y, float width, float height)
    {
        if (activeInspectorCard == null)
        {
            if (child.parent != fieldScroll.ScrollArea.ContentRoot)
                child.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
            return new Rect(x, y, width, height);
        }

        RectInt constrained = activeInspectorCard.SetChildRect(
            child,
            new Rect(
                x - _inspectorCardLeft,
                y - activeInspectorCardTop,
                width,
                Mathf.Max(1, height)
            )
        );
        return new Rect(constrained.x, constrained.y, constrained.width, height);
    }

    /// <summary>
    /// Places a graphic or label through the active card's clipping and padding contract.
    /// </summary>
    /// <param name="child">The rectangle to place.</param>
    /// <param name="x">The requested form-space left edge.</param>
    /// <param name="y">The requested form-space top edge.</param>
    /// <param name="width">The requested width.</param>
    /// <param name="height">The requested height.</param>
    /// <returns>The assigned rectangle in its current parent coordinates.</returns>
    private RectInt SetFormRect(RectTransform child, float x, float y, float width, float height)
    {
        Rect rect = PrepareFormRect(child, x, y, width, height);
        RectInt result = new(
            Mathf.RoundToInt(rect.x),
            Mathf.RoundToInt(rect.y),
            Mathf.Max(1, Mathf.RoundToInt(rect.width)),
            Mathf.Max(1, Mathf.RoundToInt(rect.height))
        );
        UILayout.SetSourceRect(child, result.x, result.y, result.width, result.height);
        return result;
    }

    /// <summary>
    /// Gets the padded content bounds of the active card or plain form.
    /// </summary>
    /// <param name="formWidth">The complete form width.</param>
    /// <param name="left">The form-space left edge of the available content.</param>
    /// <param name="availableWidth">The available content width.</param>
    private void GetInspectorContentBounds(
        float formWidth,
        out float left,
        out float availableWidth
    )
    {
        if (activeInspectorCard == null)
        {
            left = 4;
            availableWidth = Mathf.Max(1, formWidth - 8);
            return;
        }
        left = _inspectorCardLeft + ContentEditorCardView.ContentInset;
        availableWidth = Mathf.Max(
            1,
            activeInspectorCard.RectTransform.rect.width - ContentEditorCardView.ContentInset * 2
        );
    }

    /// <summary>
    /// Places a linear group of artwork inputs using the standard media and scalar controls.
    /// </summary>
    /// <param name="fields">The fields to place.</param>
    /// <param name="y">The initial vertical position.</param>
    /// <param name="width">The available width.</param>
    /// <param name="fieldIndex">The next reusable field view.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="imageIndex">The next reusable inline artwork preview.</param>
    /// <param name="skipPreview">Whether a separate effective preview already represents the field.</param>
    /// <returns>The next vertical position.</returns>
    private int PlaceArtworkFieldGroup(
        IReadOnlyList<ContentPackEditorField> fields,
        int y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        ref int imageIndex,
        bool skipPreview = false
    )
    {
        foreach (ContentPackEditorField field in fields)
        {
            bool stacked = field.IsMedia || width < 480;
            if (stacked)
                y += PlaceLabel(
                    GetArtworkFieldCaption(field),
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false,
                    field.HelpText
                );
            if (!skipPreview)
                y = PlaceArtworkImagePreview(field, y, width, ref imageIndex, ref labelIndex);
            y += PlaceField(
                field,
                fieldIndex++,
                0,
                y,
                width,
                stacked ? 0 : Mathf.Min(280, width * 0.45f),
                0,
                field.MediaType == ContentPackEditorMediaType.Image
            );
        }
        return y;
    }

    /// <summary>
    /// Removes dimension text already represented by the artwork gallery heading.
    /// </summary>
    /// <param name="field">The artwork field.</param>
    /// <returns>The concise field caption.</returns>
    private static string GetArtworkFieldCaption(ContentPackEditorField field)
    {
        string expected = ContentPackEditorFieldMetadata.GetExpectedImageDimensions(field);
        string suffix = expected == null ? null : " (" + expected + ")";
        return suffix != null && field.Caption.EndsWith(suffix, StringComparison.Ordinal)
            ? field.Caption[..^suffix.Length]
            : field.Caption;
    }

    /// <summary>
    /// Places artwork previews and their media controls in one responsive gallery.
    /// </summary>
    /// <param name="fields">The normal output fields.</param>
    /// <param name="background">The optional effective faction background.</param>
    /// <param name="compactBackground">The gameplay card background for compact personnel artwork.</param>
    /// <param name="y">The initial vertical position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fieldIndex">The next reusable field view.</param>
    /// <param name="imageIndex">The next reusable preview image.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="useSourceDimensions">Whether to show the source artwork at its authored aspect ratio.</param>
    /// <returns>The first position below the complete output gallery.</returns>
    private int PlaceArtworkOutputGallery(
        IReadOnlyList<ContentPackEditorField> fields,
        Texture2D background,
        Texture2D compactBackground,
        int y,
        float width,
        ref int fieldIndex,
        ref int imageIndex,
        ref int labelIndex,
        bool useSourceDimensions = false
    )
    {
        var outputs = fields
            .Select(field =>
            {
                Texture2D texture = ResolveArtworkTexture(field);
                bool found = TryGetArtworkDimensions(field, out Vector2Int dimensions);
                if (useSourceDimensions)
                {
                    dimensions =
                        texture == null
                            ? Vector2Int.one
                            : new Vector2Int(texture.width, texture.height);
                    found = true;
                }
                return new
                {
                    Field = field,
                    Found = found,
                    Dimensions = dimensions,
                    Texture = texture,
                };
            })
            .Where(output => output.Found)
            .OrderBy(output => GetArtworkOutputOrder(output.Field))
            .ToArray();
        if (outputs.Length == 0)
            return y;

        const int gap = 16;
        bool ship = selectedRecord.Kind is "CapitalShip" or "Starfighter";
        int minimumColumnWidth = ship ? 218 : 240;
        GetInspectorContentBounds(width, out float contentLeft, out float contentWidth);
        int columns = Mathf.Clamp(
            Mathf.FloorToInt((contentWidth + gap) / (minimumColumnWidth + gap)),
            1,
            Mathf.Max(1, Mathf.Min(ship ? 5 : 4, outputs.Length))
        );
        int columnWidth = Mathf.Max(
            1,
            Mathf.FloorToInt((contentWidth - gap * (columns - 1)) / columns)
        );
        Vector2Int[] sizes = outputs
            .Select(output => GetArtworkGallerySize(columnWidth, output.Dimensions))
            .ToArray();
        int[] cardWidths = sizes.Select(size => Mathf.Max(120, size.x)).ToArray();
        int outputIndex = 0;
        while (outputIndex < outputs.Length)
        {
            int rowStart = outputIndex;
            float rowProbeX = contentLeft;
            while (
                outputIndex < outputs.Length
                && (
                    outputIndex == rowStart
                    || rowProbeX + cardWidths[outputIndex] <= contentLeft + contentWidth + 0.5f
                )
            )
            {
                rowProbeX += cardWidths[outputIndex] + gap;
                outputIndex++;
            }

            float x = contentLeft;
            int imageBottom = y;
            for (int index = rowStart; index < outputIndex; index++)
            {
                var output = outputs[index];
                Vector2Int size = sizes[index];
                string caption = GetArtworkOutputCaption(output.Field, output.Dimensions);
                int labelHeight = PlaceLabel(caption, labelIndex++, x, y, cardWidths[index], false);
                int imageY = y + labelHeight + 4;
                Texture2D entity = output.Texture;
                var gameplayBackground =
                    !useSourceDimensions && showOutputArtworkBackground
                        ? GetGameplayArtworkBackground(output.Field)
                        : default;
                PlaceArtworkComposition(
                    "Output-" + output.Field.MemberName,
                    Mathf.RoundToInt(x),
                    imageY,
                    size.x,
                    size.y,
                    output.Dimensions,
                    entity == null
                        ? null
                        : gameplayBackground.Texture
                            ?? GetArtworkBackground(
                                new[] { output.Field },
                                background,
                                compactBackground
                            ),
                    entity,
                    Array.Empty<Texture2D>(),
                    ref imageIndex,
                    fitEntity: true,
                    dropField: output.Field,
                    backgroundUv: gameplayBackground.Texture == null
                        ? new Rect(0, 0, 1, 1)
                        : gameplayBackground.Uv
                );
                if (entity == null)
                    PlaceArtworkPlaceholder(
                        string.IsNullOrWhiteSpace(output.Field.Value)
                            ? "Empty image slot"
                            : "Image unavailable",
                        labelIndex++,
                        x,
                        imageY,
                        size.x
                    );
                imageBottom = Mathf.Max(imageBottom, imageY + size.y);
                x += cardWidths[index] + gap;
            }

            int controlsY = imageBottom + 8;
            int rowBottom = controlsY;
            x = contentLeft;
            for (int index = rowStart; index < outputIndex; index++)
            {
                ContentPackEditorField field = outputs[index].Field;
                int cardWidth = cardWidths[index];
                int fieldBottom =
                    controlsY
                    + PlaceField(field, fieldIndex++, x, controlsY, cardWidth, 0, 0, true);
                if (ContentEditorUnitArtworkLayout.IsIllustration(field))
                {
                    var peer = outputs.FirstOrDefault(output => output.Field != field);
                    if (peer?.Texture != null && peer.Field.Value != field.Value)
                    {
                        const int importWidth = 120;
                        const int actionGap = 8;
                        const int actionWidth = 190;
                        bool inline = cardWidth >= importWidth + actionGap + actionWidth;
                        int buttonY = inline ? controlsY + 4 : fieldBottom;
                        PlaceIllustrationReuseAction(
                            field,
                            peer.Field,
                            inline ? x + importWidth + actionGap : x,
                            buttonY,
                            Mathf.Min(cardWidth, actionWidth)
                        );
                        fieldBottom = Mathf.Max(fieldBottom, buttonY + 32);
                    }
                }
                rowBottom = Mathf.Max(rowBottom, fieldBottom);
                x += cardWidth + gap;
            }
            y = rowBottom + (outputIndex < outputs.Length ? gap : 8);
        }
        return y;
    }

    /// <summary>
    /// Offers to assign the peer illustration's existing media address to this slot.
    /// </summary>
    /// <param name="target">The slot under which the action appears.</param>
    /// <param name="source">The other illustration with a resolved image.</param>
    /// <param name="x">The action's left edge in the form.</param>
    /// <param name="y">The action's top edge in the form.</param>
    /// <param name="width">The width available for the action.</param>
    private void PlaceIllustrationReuseAction(
        ContentPackEditorField target,
        ContentPackEditorField source,
        float x,
        int y,
        int width
    ) =>
        PlaceInspectorAction(
            "ReuseIllustration-" + target.MemberName,
            source.MemberName == "EncyclopediaImagePath"
                ? "Use encyclopedia image"
                : "Use message image",
            x,
            y,
            width,
            () => ReuseIllustration(target, source)
        );

    /// <summary>
    /// Places a pooled action in the active inspector.
    /// </summary>
    /// <param name="key">The action's control name.</param>
    /// <param name="caption">The button text.</param>
    /// <param name="x">The button's left edge.</param>
    /// <param name="y">The button's top edge.</param>
    /// <param name="width">The available width.</param>
    /// <param name="action">The action to run on click.</param>
    private void PlaceInspectorAction(
        string key,
        string caption,
        float x,
        int y,
        int width,
        Action action
    )
    {
        if (inspectorActionButtons.Count <= inspectorActionCount)
            inspectorActionButtons.Add(
                Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot)
            );
        Button button = inspectorActionButtons[inspectorActionCount++];
        button.name = key;
        button.GetComponentInChildren<TMP_Text>().text = caption;
        button.onClick.AddListener(() => action());
        SetFormRect((RectTransform)button.transform, x, y, width, 32);
        button.gameObject.SetActive(true);
    }

    /// <summary>
    /// Clears the specified field through the project's undoable field edit path.
    /// </summary>
    /// <param name="field">The local assignment to clear.</param>
    /// <param name="caption">The visible reset action.</param>
    /// <param name="x">The action's left edge.</param>
    /// <param name="y">The action's top edge.</param>
    /// <param name="width">The available width.</param>
    /// <returns>The position below the action.</returns>
    private int PlaceClearFieldAction(
        ContentPackEditorField field,
        string caption,
        float x,
        int y,
        float width
    )
    {
        PlaceInspectorAction(
            "ClearField-" + field.Group + "-" + field.MemberName,
            caption,
            x,
            y,
            Mathf.RoundToInt(Mathf.Min(164, width)),
            () =>
            {
                if (Commit())
                    ClearFieldsRequested?.Invoke(new[] { field });
            }
        );
        return y + 40;
    }

    /// <summary>
    /// Applies a single undoable image reference through the normal field edit path.
    /// </summary>
    /// <param name="target">The illustration field receiving the shared address.</param>
    /// <param name="source">The illustration field supplying the address.</param>
    private void ReuseIllustration(ContentPackEditorField target, ContentPackEditorField source)
    {
        if (!Commit() || ResolveArtworkTexture(source) == null)
            return;
        try
        {
            SubmitField(target, new[] { source.Value });
        }
        catch (ArgumentException exception)
        {
            ReportValidationError(exception.Message);
            return;
        }
        Refresh();
        HandleFieldChanged();
    }

    /// <summary>
    /// Names one artwork card by its actual use instead of reducing it to a size class.
    /// </summary>
    /// <param name="field">The independently editable image.</param>
    /// <param name="dimensions">Its expected pixel dimensions.</param>
    /// <returns>The semantic card title and dimensions.</returns>
    internal static string GetArtworkOutputCaption(
        ContentPackEditorField field,
        Vector2Int dimensions
    )
    {
        if (field.MemberName == nameof(ShipModel.BillboardImagePath))
            return "Completed";
        if (field.MemberName == nameof(ShipModel.ConstructionBillboardImagePath))
            return "Under construction";
        string caption = GetArtworkFieldCaption(field);
        if (caption.EndsWith(" image", StringComparison.OrdinalIgnoreCase))
            caption = caption[..^6];
        return caption + " (" + dimensions.x + " × " + dimensions.y + ")";
    }

    /// <summary>
    /// Places the main ship art and its gameplay cuts before the report images.
    /// </summary>
    /// <param name="field">The image field being placed.</param>
    /// <returns>The semantic card order.</returns>
    private static int GetArtworkOutputOrder(ContentPackEditorField field) =>
        (field.Record.Kind, field.MemberName) switch
        {
            ("CapitalShip" or "Starfighter", "DisplayImagePath") => -3,
            ("CapitalShip" or "Starfighter", "SmallDisplayImagePath") => -2,
            ("CapitalShip" or "Starfighter", "BattleResultImagePath") => -1,
            (_, "MessageImagePath") => 0,
            (_, "EncyclopediaImagePath") => 1,
            (_, "DisplayImagePath") => 2,
            (_, "SmallDisplayImagePath") => 3,
            _ => 10,
        };

    /// <summary>
    /// Switches the gameplay gallery between the supported card sizes.
    /// </summary>
    /// <param name="states">The authored state outputs.</param>
    /// <param name="y">The next vertical position.</param>
    /// <param name="width">The available form width.</param>
    /// <returns>The first position below the optional size selector.</returns>
    private int PlaceArtworkStateSize(
        IReadOnlyList<ContentPackEditorField> states,
        int y,
        float width
    )
    {
        artworkStateChoices.Clear();
        artworkStateChoices.Add(0);
        if (states.Any(field => field.MemberName is "InTransitImagePath" or "DamagedImagePath"))
            artworkStateChoices.Add(1);
        if (
            states.Any(field =>
                field.MemberName
                    is "BattleResultInTransitImagePath"
                        or "BattleResultDamagedImagePath"
            )
        )
            artworkStateChoices.Add(2);
        if (!artworkStateChoices.Contains(artworkStateSize))
            artworkStateSize = 0;
        if (artworkStateChoices.Count == 1)
            return y;

        GetInspectorContentBounds(width, out float left, out float available);
        float tabWidth = Mathf.Min(
            140,
            (available - (artworkStateChoices.Count - 1) * 6) / artworkStateChoices.Count
        );
        for (int i = 0; i < artworkStateChoices.Count; i++)
        {
            int choice = artworkStateChoices[i];
            Button tab = artworkStateSizeButtons[choice];
            SetFormRect((RectTransform)tab.transform, left + i * (tabWidth + 6), y, tabWidth, 34);
            tab.gameObject.SetActive(true);
            ContentEditorArtworkWorkspace.SetSelected(tab, choice == artworkStateSize);
        }
        return y + 46;
    }

    /// <summary>
    /// Shows the exact artwork fields that supply the selected runtime card.
    /// </summary>
    /// <param name="index">The size option selected by the author.</param>
    private void SelectArtworkStateSize(int index)
    {
        if (index == artworkStateSize || !Commit())
            return;
        artworkStateSize = index;
        Refresh();
    }

    /// <summary>
    /// Places the normal and combined status layers for the selected gameplay card.
    /// </summary>
    /// <param name="normalFields">The normal output fields.</param>
    /// <param name="stateFields">The separately authored status fields.</param>
    /// <param name="background">The optional effective faction background.</param>
    /// <param name="compactBackground">The gameplay card background for compact personnel artwork.</param>
    /// <param name="travelBackground">The faction's shared background for personnel in transit.</param>
    /// <param name="y">The initial vertical position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fieldIndex">The next reusable field view.</param>
    /// <param name="imageIndex">The next reusable preview image.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <returns>The first position below the complete state gallery.</returns>
    private int PlaceArtworkStateGallery(
        IReadOnlyList<ContentPackEditorField> normalFields,
        IReadOnlyList<ContentPackEditorField> stateFields,
        Texture2D background,
        Texture2D compactBackground,
        Texture2D travelBackground,
        int y,
        float width,
        ref int fieldIndex,
        ref int imageIndex,
        ref int labelIndex
    )
    {
        var members = artworkStateSize switch
        {
            1 => (
                Normal: "DisplayImagePath",
                Travel: "InTransitImagePath",
                Damage: "DamagedImagePath"
            ),
            2 => (
                Normal: "BattleResultImagePath",
                Travel: "BattleResultInTransitImagePath",
                Damage: "BattleResultDamagedImagePath"
            ),
            _ => (
                Normal: "SmallDisplayImagePath",
                Travel: "InTransitSmallImagePath",
                Damage: "DamagedSmallImagePath"
            ),
        };
        ContentPackEditorField preferredBase = normalFields.FirstOrDefault(field =>
            field.MemberName == members.Normal
        );
        ContentPackEditorField baseField =
            preferredBase != null && ResolveArtworkTexture(preferredBase) != null
                ? preferredBase
                : normalFields.FirstOrDefault(field => field.MemberName == "DisplayImagePath")
                    ?? normalFields.FirstOrDefault();
        ContentPackEditorField artworkFrame = preferredBase ?? baseField;
        if (baseField == null || !TryGetArtworkDimensions(artworkFrame, out Vector2Int dimensions))
            return y;

        ContentPackEditorField transit = stateFields.FirstOrDefault(field =>
            field.MemberName == members.Travel
        );
        ContentPackEditorField transitArtwork = transit;
        if (
            selectedRecord.Kind == "SpecialForce"
            && artworkStateSize == 0
            && string.IsNullOrEmpty(transitArtwork?.Value)
        )
            transitArtwork = stateFields.FirstOrDefault(field =>
                field.MemberName == "InTransitImagePath"
            );
        bool officer = selectedRecord.Kind == "Officer";
        bool largeOfficerCard = officer && artworkStateSize == 1;
        ContentPackEditorField damage = stateFields.FirstOrDefault(field =>
            field.MemberName == members.Damage
        );
        if (!largeOfficerCard)
            damage ??= stateFields.FirstOrDefault(field => field.MemberName == "InjuredImagePath");
        if (
            selectedRecord.Kind is "CapitalShip" or "Starfighter"
            && (transit ?? damage) is { } shipState
            && TryGetArtworkDimensions(shipState, out Vector2Int stateDimensions)
        )
        {
            artworkFrame = shipState;
            dimensions = stateDimensions;
        }
        ContentPackEditorField captured = largeOfficerCard
            ? null
            : stateFields.FirstOrDefault(field => field.MemberName == "CapturedOverlayImagePath");
        Texture2D officerTravelArtwork = null;
        if (officer)
        {
            ContentPackEditorField travelSource = transit;
            if (string.IsNullOrEmpty(travelSource?.Value))
            {
                string fallbackMember = largeOfficerCard
                    ? "InTransitSmallImagePath"
                    : "InTransitImagePath";
                travelSource = stateFields.FirstOrDefault(field =>
                    field.MemberName == fallbackMember
                );
            }
            officerTravelArtwork = ResolveArtworkTexture(travelSource);
        }

        bool regiment = selectedRecord.Kind == "Regiment";
        Texture2D defenseTravel =
            regiment && showStateArtworkBackground
                ? ResolveUnitCompactBackground(inTransit: true, defense: true)
                : null;
        bool splitTransit =
            regiment
            && (defenseTravel != travelBackground || ResolveArtworkTexture(transit) != null);
        List<(
            string Caption,
            ContentPackEditorField[] Layers,
            ContentPackEditorField Action,
            bool InTransit
        )> states = new() { ("Normal", Array.Empty<ContentPackEditorField>(), null, false) };
        if (officer && transit == null)
            states.Add(("In transit", Array.Empty<ContentPackEditorField>(), null, true));
        if (splitTransit)
            states.Add(("In transit (Fleet)", Array.Empty<ContentPackEditorField>(), null, true));
        if (transit != null)
        {
            string caption =
                splitTransit ? "In transit (Defense)"
                : regiment || officer ? "In transit"
                : "Travel";
            states.Add((caption, new[] { transit }, transit, true));
        }
        if (damage != null)
            states.Add(
                (
                    damage.MemberName == "InjuredImagePath" ? "Injured" : "Damaged",
                    new[] { damage },
                    damage,
                    false
                )
            );
        if (captured != null)
            states.Add(("Captured", new[] { captured }, captured, false));
        if (damage != null && (transit != null || officer))
            states.Add(
                (
                    captured != null ? "In transit + injured + captured"
                    : damage.MemberName == "InjuredImagePath" ? "Travel + injured"
                    : "Travel + damaged",
                    new[] { transit, damage, captured }.Where(field => field != null).ToArray(),
                    null,
                    true
                )
            );
        if (damage == null && transit != null)
            states.Add(("Combined", new[] { transit }, null, true));

        Texture2D baseTexture = ResolveArtworkTexture(baseField);
        var gameplayBackground = showStateArtworkBackground
            ? GetGameplayArtworkBackground(artworkFrame)
            : default;
        const int gap = 16;
        GetInspectorContentBounds(width, out float contentLeft, out float contentWidth);
        int columnCount = Mathf.Clamp(
            Mathf.FloorToInt((contentWidth + gap) / (220 + gap)),
            1,
            states.Count
        );
        float columnWidth = (contentWidth - (columnCount - 1) * gap) / columnCount;
        Vector2Int size = GetArtworkGallerySize(columnWidth, dimensions);
        float x = contentLeft;
        int rowHeight = 0;
        bool ship = selectedRecord.Kind is "CapitalShip" or "Starfighter";
        bool stretchEntity = selectedRecord.Kind == "CapitalShip" && artworkStateSize == 1;
        Rect? fullEntityUv = stretchEntity ? new Rect(0, 0, 1, 1) : null;
        Rect? fullOverlayUv = ship ? new Rect(0, 0, 1, 1) : null;
        IReadOnlyList<GameplayArtworkLayer> order = ContentEditorGameplayArtworkEditor.ReadOrder(
            selectedRecord
        );
        foreach (
            (
                string caption,
                ContentPackEditorField[] layers,
                ContentPackEditorField action,
                bool inTransit
            ) in states
        )
        {
            if (x > contentLeft && x + size.x > contentLeft + contentWidth + 0.5f)
            {
                y += rowHeight + gap;
                x = contentLeft;
                rowHeight = 0;
            }

            int labelHeight = PlaceLabel(caption, labelIndex++, x, y, size.x, false);
            int imageY = y + labelHeight + 4;
            bool officerTransit = officer && inTransit;
            Texture2D transitOverlay =
                officerTransit && !largeOfficerCard ? officerTravelArtwork : null;
            Texture2D[] overlays = layers
                .Where(field => !officerTransit || field != transit)
                .Select(field => ResolveArtworkTexture(field == transit ? transitArtwork : field))
                .Where(texture => texture != null)
                .ToArray();
            bool hasStateArtwork = overlays.Length > 0;
            Texture2D stateBackground =
                gameplayBackground.Texture
                ?? GetArtworkBackground(new[] { baseField }, background, compactBackground);
            Texture2D stateEntity = baseTexture;
            if (inTransit && selectedRecord.Kind is "Officer" or "Regiment" or "SpecialForce")
                stateBackground = travelBackground;
            if (officerTransit && largeOfficerCard)
                stateBackground = officerTravelArtwork ?? travelBackground;
            if (action == transit && transit != null)
            {
                if (selectedRecord.Kind == "Building")
                {
                    stateBackground = travelBackground;
                    if (overlays.Length > 0)
                    {
                        stateEntity = overlays[0];
                        overlays = Array.Empty<Texture2D>();
                    }
                }
                else if (regiment)
                    stateBackground = defenseTravel;
            }
            int firstStateImage = imageIndex;
            PlaceArtworkComposition(
                "State-" + caption.Replace(' ', '-'),
                Mathf.RoundToInt(x),
                imageY,
                size.x,
                size.y,
                dimensions,
                stateBackground,
                stateEntity,
                overlays,
                ref imageIndex,
                fitEntity: selectedRecord.Kind == "Officer" || (ship && !stretchEntity),
                dropField: action,
                backgroundUv: stateBackground == gameplayBackground.Texture
                && stateBackground != null
                    ? gameplayBackground.Uv
                    : new Rect(0, 0, 1, 1),
                transitOverlay: transitOverlay,
                entityUv: fullEntityUv,
                overlayUv: fullOverlayUv
            );
            if (
                stateEntity == null
                && stateBackground == null
                && transitOverlay == null
                && overlays.Length == 0
            )
                PlaceArtworkPlaceholder("Empty image slot", labelIndex++, x, imageY, size.x);
            var overlayRoles = layers
                .Where(field =>
                    (!officerTransit || field != transit)
                    && ResolveArtworkTexture(field == transit ? transitArtwork : field) != null
                )
                .Select(field =>
                    field == captured ? GameplayArtworkLayer.Captured
                    : field == damage ? GameplayArtworkLayer.Damage
                    : GameplayArtworkLayer.Travel
                )
                .Where((_, index) => index < overlays.Length)
                .ToArray();
            ArtworkEffectPreviewFrame combined = CreateGameplayArtworkFrame(
                firstStateImage,
                imageIndex,
                size,
                dimensions,
                overlayRoles,
                order
            );
            int cardHeight = labelHeight + 4 + size.y;
            if (action == null && layers.Length > 0)
            {
                gameplayLayersButton ??= Instantiate(
                    setupUnitsTemplate,
                    fieldScroll.ScrollArea.ContentRoot
                );
                gameplayLayersButton.name = "EditCombinedLayers";
                gameplayLayersButton.GetComponentInChildren<TMP_Text>().text = "Edit layers";
                gameplayLayersButton.onClick.RemoveAllListeners();
                ContentPackEditorRecord record = selectedRecord;
                gameplayLayersButton.onClick.AddListener(() =>
                {
                    if (Commit())
                        GameplayArtworkRequested?.Invoke(
                            record,
                            ReadGameplayArtworkFrame(combined)
                        );
                });
                SetFormRect(
                    (RectTransform)gameplayLayersButton.transform,
                    x,
                    imageY + size.y + 8,
                    Mathf.Min(size.x, 150),
                    32
                );
                gameplayLayersButton.gameObject.SetActive(true);
                cardHeight += 44;
            }
            if (action != null)
            {
                bool canEditEffect = ContentEditorArtworkEffectGenerator.TryGetStyle(
                    action.Record,
                    action == transit
                        ? ContentEditorArtworkEffect.Travel
                        : ContentEditorArtworkEffect.Damage,
                    out _
                );
                Action edit = null;
                if (canEditEffect)
                    edit = () =>
                    {
                        if (Commit())
                            ArtworkEffectRequested?.Invoke(
                                action,
                                action == transit
                                    ? ContentEditorArtworkEffect.Travel
                                    : ContentEditorArtworkEffect.Damage,
                                action == transit && !hasStateArtwork
                            );
                    };
                cardHeight +=
                    4
                    + PlaceField(
                        action,
                        fieldIndex++,
                        x,
                        imageY + size.y + 4,
                        size.x,
                        0,
                        0,
                        true,
                        editArtwork: edit,
                        hasEffectArtwork: hasStateArtwork
                    );
                if (ContentEditorUnitArtworkLayout.GetOfficerStatusArtworkName(action) != null)
                {
                    if (!officerStatusApplyButtons.TryGetValue(action.MemberName, out Button apply))
                    {
                        apply = Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot);
                        officerStatusApplyButtons.Add(action.MemberName, apply);
                        apply.name = "ApplyOfficerArtwork-" + action.MemberName;
                        apply.GetComponentInChildren<TMP_Text>().text = "Apply to all";
                    }
                    apply.onClick.RemoveAllListeners();
                    apply.onClick.AddListener(() =>
                    {
                        if (Commit())
                            OfficerStatusArtworkRequested?.Invoke(action);
                    });
                    apply.interactable = ResolveArtworkTexture(action) != null;
                    TMP_Text applyLabel = apply.GetComponentInChildren<TMP_Text>();
                    int applyWidth = Mathf.CeilToInt(applyLabel.preferredWidth) + 16;
                    const int importWidth = 120;
                    const int actionGap = 6;
                    bool inline = size.x >= importWidth + actionGap + applyWidth;
                    SetFormRect(
                        (RectTransform)apply.transform,
                        inline ? x + importWidth + actionGap : x,
                        inline ? imageY + size.y + 8 : y + cardHeight + 4,
                        inline ? applyWidth : size.x,
                        32
                    );
                    apply.gameObject.SetActive(true);
                    if (!inline)
                        cardHeight += 40;
                }
            }
            rowHeight = Mathf.Max(rowHeight, cardHeight);
            x += size.x + gap;
        }
        return y + rowHeight + 8;
    }

    /// <summary>
    /// Borrows readable layer images from the asset store when opening pixel-based selection.
    /// </summary>
    /// <param name="frame">The displayed composition with its existing crop and placement.</param>
    /// <returns>The same composition backed by the asset store's readable texture cache.</returns>
    private ArtworkEffectPreviewFrame ReadGameplayArtworkFrame(ArtworkEffectPreviewFrame frame) =>
        new(
            frame.Caption,
            frame.BaseImage,
            frame
                .Layers.Select(layer => new ArtworkEffectLayerPreview(
                    layer.Index,
                    layer.Name,
                    assets.TryGetTextureAddress(layer.Texture, out string address)
                        ? assets.GetReadableTexture(address)
                        : layer.Texture,
                    layer.Bounds,
                    layer.Offset,
                    layer.Hidden,
                    layer.Linked,
                    layer.ScalePercent,
                    layer.Uv
                ))
                .ToArray(),
            frame.IsMissing,
            frame.Size,
            frame.BaseUv
        );

    /// <summary>
    /// Captures the actual card bounds and source crops for the shared layer workspace.
    /// </summary>
    /// <param name="first">The first image belonging to this card.</param>
    /// <param name="end">The first image after this card.</param>
    /// <param name="size">The displayed card size.</param>
    /// <param name="target">The gameplay output size.</param>
    /// <param name="overlayRoles">The identities of the separately drawn status overlays.</param>
    /// <param name="order">The unit's back-to-front drawing order.</param>
    /// <returns>The linked composition in the unit's drawing order.</returns>
    private ArtworkEffectPreviewFrame CreateGameplayArtworkFrame(
        int first,
        int end,
        Vector2Int size,
        Vector2Int target,
        IReadOnlyList<GameplayArtworkLayer> overlayRoles,
        IReadOnlyList<GameplayArtworkLayer> order
    )
    {
        var parts = new Dictionary<GameplayArtworkLayer, RawImage>();
        RectInt origin = UILayout.GetSourceRect(articleImages[first].rectTransform);
        RawImage background = null;
        for (int index = first; index < end; index++)
        {
            RawImage image = articleImages[index];
            if (image.name.EndsWith("-Background", StringComparison.Ordinal))
                background = image;
            else if (image.name.EndsWith("-Entity", StringComparison.Ordinal))
                parts[GameplayArtworkLayer.Entity] = image;
            else if (image.name.EndsWith("-Transit", StringComparison.Ordinal))
                parts[GameplayArtworkLayer.Travel] = image;
            else
                for (int overlay = 0; overlay < overlayRoles.Count; overlay++)
                    if (image.name.EndsWith("-Overlay-" + overlay, StringComparison.Ordinal))
                        parts[overlayRoles[overlay]] = image;
        }
        var layers = new List<ArtworkEffectLayerPreview>();
        foreach (GameplayArtworkLayer layer in order)
        {
            if (!parts.TryGetValue(layer, out RawImage image))
                continue;
            image.transform.SetAsLastSibling();
            RectInt bounds = UILayout.GetSourceRect(image.rectTransform);
            string label = layer switch
            {
                GameplayArtworkLayer.Entity => selectedRecord.Kind == "Officer"
                    ? "Portrait"
                    : "Unit",
                GameplayArtworkLayer.Travel => "Travel",
                GameplayArtworkLayer.Damage => selectedRecord.Kind == "Officer"
                    ? "Injured"
                    : "Damaged",
                _ => "Captured",
            };
            layers.Add(
                new ArtworkEffectLayerPreview(
                    (int)layer,
                    label,
                    (Texture2D)image.texture,
                    new Rect(
                        (bounds.x - origin.x) / (float)size.x,
                        1 - (bounds.y - origin.y + bounds.height) / (float)size.y,
                        bounds.width / (float)size.x,
                        bounds.height / (float)size.y
                    ),
                    linked: true,
                    uv: image.uvRect
                )
            );
        }
        return new ArtworkEffectPreviewFrame(
            "Combined",
            (Texture2D)background?.texture,
            layers,
            size: target,
            baseUv: background?.uvRect
        );
    }

    /// <summary>
    /// Draws the image status over its frame, regardless of the pooled controls' creation order.
    /// </summary>
    /// <param name="text">The empty or unavailable image status.</param>
    /// <param name="index">The pooled label slot.</param>
    /// <param name="x">The left edge of the preview frame.</param>
    /// <param name="y">The top edge of the preview frame.</param>
    /// <param name="width">The preview frame width.</param>
    private void PlaceArtworkPlaceholder(string text, int index, float x, int y, int width)
    {
        PlaceLabel(text, index, x + 8, y + 8, Mathf.Max(1, width - 16), false);
        groupLabels[index].transform.SetAsLastSibling();
    }

    /// <summary>
    /// Places one layered artwork composition in the gameplay rendering order.
    /// </summary>
    /// <param name="name">The stable preview name.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="width">The displayed width.</param>
    /// <param name="height">The displayed height.</param>
    /// <param name="target">The output dimensions represented by the composition.</param>
    /// <param name="background">The optional background layer.</param>
    /// <param name="entity">The normal entity layer.</param>
    /// <param name="overlays">The travel, damage, injury, or captured layers in render order.</param>
    /// <param name="imageIndex">The next reusable preview image.</param>
    /// <param name="fitEntity">Whether the normal image must fit entirely within the preview.</param>
    /// <param name="dropField">The editable image slot represented by this preview, when available.</param>
    /// <param name="backgroundUv">The gameplay-window region behind this image, when applicable.</param>
    /// <param name="transitOverlay">The optional fitted travel artwork behind the normal entity image.</param>
    /// <param name="entityUv">An explicit unit-artwork crop or stretch.</param>
    /// <param name="overlayUv">An explicit crop or stretch shared by the state overlays.</param>
    private void PlaceArtworkComposition(
        string name,
        int x,
        int y,
        int width,
        int height,
        Vector2Int target,
        Texture2D background,
        Texture2D entity,
        IReadOnlyList<Texture2D> overlays,
        ref int imageIndex,
        bool fitEntity = false,
        ContentPackEditorField dropField = null,
        Rect? backgroundUv = null,
        Texture2D transitOverlay = null,
        Rect? entityUv = null,
        Rect? overlayUv = null
    )
    {
        RawImage backing = GetArtworkPreviewImage(ref imageIndex, name + "-Backing");
        if (dropField != null)
            BindImageDropTarget(backing, dropField);
        backing.texture = null;
        backing.color =
            entity == null && background == null && transitOverlay == null && overlays.Count == 0
                ? ContentEditorAppearance.ColorFor(
                    GetComponentInParent<ContentEditorAppearance>()?.Mode
                        ?? ContentEditorColorMode.Dark,
                    ContentEditorColorRole.ScrollTrack
                )
                : new Color(0.035f, 0.04f, 0.05f, 1f);
        backing.uvRect = new Rect(0, 0, 1, 1);
        SetFormRect(backing.rectTransform, x, y, width, height);
        PlaceArtworkCompositionLayer(
            name + "-Background",
            background,
            target,
            false,
            x,
            y,
            width,
            height,
            ref imageIndex,
            backgroundUv
        );
        PlaceArtworkCompositionLayer(
            name + "-Transit",
            transitOverlay,
            target,
            true,
            x,
            y,
            width,
            height,
            ref imageIndex
        );
        PlaceArtworkCompositionLayer(
            name + "-Entity",
            entity,
            target,
            fitEntity || selectedRecord?.Kind == "Building",
            x,
            y,
            width,
            height,
            ref imageIndex,
            entityUv
        );
        for (int index = 0; index < overlays.Count; index++)
        {
            PlaceArtworkCompositionLayer(
                name + "-Overlay-" + index,
                overlays[index],
                target,
                ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord),
                x,
                y,
                width,
                height,
                ref imageIndex,
                overlayUv
            );
        }
    }

    /// <summary>
    /// Places one optional texture within a composition frame using its established fit policy.
    /// </summary>
    /// <param name="name">The stable layer name.</param>
    /// <param name="texture">The optional layer texture.</param>
    /// <param name="target">The output dimensions represented by the composition.</param>
    /// <param name="fitEntireTexture">Whether the complete source must remain visible.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="y">The top edge.</param>
    /// <param name="width">The displayed width.</param>
    /// <param name="height">The displayed height.</param>
    /// <param name="imageIndex">The next reusable preview image.</param>
    /// <param name="uv">An explicit gameplay-window crop instead of a centered artwork crop.</param>
    private void PlaceArtworkCompositionLayer(
        string name,
        Texture2D texture,
        Vector2Int target,
        bool fitEntireTexture,
        int x,
        int y,
        int width,
        int height,
        ref int imageIndex,
        Rect? uv = null
    )
    {
        if (texture == null)
            return;
        RawImage image = GetArtworkPreviewImage(ref imageIndex, name);
        image.texture = texture;
        image.color = Color.white;
        Vector2Int source = new(texture.width, texture.height);
        if (fitEntireTexture)
        {
            image.uvRect = new Rect(0, 0, 1, 1);
            RectInt fitted = ContentEditorArtworkCrop.GetCenteredFitRect(
                source,
                new RectInt(x, y, width, height)
            );
            SetFormRect(image.rectTransform, fitted.x, fitted.y, fitted.width, fitted.height);
            return;
        }
        image.uvRect = uv ?? ContentEditorArtworkCrop.GetCenteredUvRect(source, target);
        SetFormRect(image.rectTransform, x, y, width, height);
    }

    /// <summary>
    /// Fits one gallery image into compact shared limits while preserving its aspect ratio.
    /// </summary>
    /// <param name="availableWidth">The available gallery width.</param>
    /// <param name="dimensions">The represented output dimensions.</param>
    /// <returns>The displayed image size.</returns>
    private static Vector2Int GetArtworkGallerySize(float availableWidth, Vector2Int dimensions)
    {
        int width = Mathf.Max(1, Mathf.Min(420, Mathf.FloorToInt(availableWidth)));
        int height = Mathf.Max(1, Mathf.RoundToInt((float)width * dimensions.y / dimensions.x));
        if (height > 190)
        {
            height = 190;
            width = Mathf.Max(1, Mathf.RoundToInt((float)height * dimensions.x / dimensions.y));
        }
        return new Vector2Int(width, height);
    }

    /// <summary>
    /// Selects the optional composition background that belongs behind one output group.
    /// </summary>
    /// <param name="fields">The output fields sharing one preview.</param>
    /// <param name="background">The effective authored unit background.</param>
    /// <param name="compactBackground">The gameplay card background for compact personnel artwork.</param>
    /// <returns>The configured background, or null when the context supplies no fixed backdrop.</returns>
    private Texture2D GetArtworkBackground(
        IReadOnlyList<ContentPackEditorField> fields,
        Texture2D background,
        Texture2D compactBackground
    )
    {
        if (fields.Any(field => field.MemberName == "EncyclopediaImagePath"))
            return background;
        return fields.Any(field => field.MemberName == "SmallDisplayImagePath")
            ? compactBackground
            : null;
    }

    /// <summary>
    /// Resolves the background and crop used by one generated output in the artwork gallery.
    /// </summary>
    /// <param name="field">The output whose preview is being prepared.</param>
    /// <param name="dimensions">The exact generated output dimensions.</param>
    /// <returns>The optional background texture and its normalized sample rectangle.</returns>
    internal (Texture2D Texture, Rect Uv) GetArtworkCutBackground(
        ContentPackEditorField field,
        Vector2Int dimensions
    )
    {
        if (!showOutputArtworkBackground)
            return (null, default);
        if (!ContentEditorUnitArtworkLayout.IsIllustration(field))
        {
            var gameplay = GetGameplayArtworkBackground(field, imageSize: dimensions);
            if (gameplay.Texture != null)
                return gameplay;
        }
        ContentPackEditorField overrideField = selectedRecord.Kind
            is "Officer"
                or "CapitalShip"
                or "Starfighter"
            ? selectedRecord.GetField(ContentEditorUnitArtworkLayout.BackgroundMember)
            : null;
        Texture2D texture = GetArtworkBackground(
            new[] { field },
            ResolveEffectiveUnitBackground(overrideField),
            ResolveUnitCompactBackground()
        );
        return texture == null ? (null, default) : (texture, new Rect(0, 0, 1, 1));
    }

    /// <summary>
    /// Shows the theme background used while the unit's optional override remains empty.
    /// </summary>
    /// <param name="field">The empty background-override field.</param>
    /// <param name="texture">The effective faction background.</param>
    /// <param name="x">The left edge shared with the override action.</param>
    /// <param name="y">The next vertical form position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="imageIndex">The next reusable inline artwork preview.</param>
    /// <param name="labelIndex">The next reusable status label.</param>
    /// <returns>The next vertical position.</returns>
    private int PlaceEffectiveBackgroundPreview(
        ContentPackEditorField field,
        Texture2D texture,
        float x,
        int y,
        float width,
        ref int imageIndex,
        ref int labelIndex
    )
    {
        if (!TryGetArtworkDimensions(field, out Vector2Int target))
            target = new Vector2Int(texture.width, texture.height);
        int imageWidth = Mathf.Max(1, Mathf.RoundToInt(width));
        int imageHeight = Mathf.Max(1, Mathf.RoundToInt((float)imageWidth * target.y / target.x));
        if (imageHeight > 220)
        {
            imageHeight = 220;
            imageWidth = Mathf.Max(1, Mathf.RoundToInt((float)imageHeight * target.x / target.y));
        }
        RawImage preview = GetArtworkPreviewImage(
            ref imageIndex,
            "EffectiveBackground-" + field.MemberName
        );
        preview.texture = texture;
        preview.uvRect = ContentEditorArtworkCrop.GetCenteredUvRect(
            new Vector2Int(texture.width, texture.height),
            target
        );
        SetFormRect(preview.rectTransform, x, y, imageWidth, imageHeight);
        y += imageHeight + 8;
        if (string.IsNullOrWhiteSpace(field.Value))
            y += PlaceLabel("Using faction default.", labelIndex++, x, y, imageWidth, false) + 4;
        return y;
    }

    /// <summary>
    /// Activates one pooled artwork image with a stable testable name.
    /// </summary>
    /// <param name="imageIndex">The next reusable inline artwork preview.</param>
    /// <param name="imageName">The semantic preview name.</param>
    /// <returns>The active image.</returns>
    private RawImage GetArtworkPreviewImage(ref int imageIndex, string imageName)
    {
        while (articleImages.Count <= imageIndex)
        {
            RawImage image = Instantiate(articleImageTemplate, fieldScroll.ScrollArea.ContentRoot);
            image.raycastTarget = false;
            articleImages.Add(image);
        }
        RawImage preview = articleImages[imageIndex++];
        preview.GetComponent<ContentEditorArtworkEditTarget>()?.Clear();
        imageDropTargets.Remove(preview.gameObject);
        preview.raycastTarget = false;
        preview.name = articleImageTemplate.name + "-" + imageName;
        if (activeInspectorCard != null)
        {
            if (preview.transform.parent != activeInspectorCard.transform)
                preview.transform.SetParent(activeInspectorCard.transform, false);
            preview.transform.SetAsLastSibling();
        }
        else if (preview.transform.parent != fieldScroll.ScrollArea.ContentRoot)
            preview.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
        preview.color = Color.white;
        preview.enabled = true;
        preview.gameObject.SetActive(true);
        return preview;
    }

    /// <summary>
    /// Maps a preview graphic to the same field used by its image picker.
    /// </summary>
    /// <param name="image">The visible drop surface.</param>
    /// <param name="field">The image slot represented by the surface.</param>
    private void BindImageDropTarget(RawImage image, ContentPackEditorField field)
    {
        imageDropTargets[image.gameObject] = field;
        image.raycastTarget = true;
    }

    /// <summary>
    /// Resolves an image preview, field row, or editable interface image selected by a drop.
    /// </summary>
    /// <param name="target">The topmost visible object at the drop position.</param>
    /// <returns>The exact image field to import into, when available.</returns>
    internal ContentPackEditorField FindImageDropField(GameObject target)
    {
        if (imageDropTargets.TryGetValue(target, out ContentPackEditorField field))
            return field;
        field =
            target.GetComponentInParent<ContentEditorFieldView>()?.Field
            ?? target.GetComponentInParent<ContentEditorArtworkEditTarget>()?.Field;
        return field?.MediaType == ContentPackEditorMediaType.Image && !field.IsMediaDirectory
            ? field
            : null;
    }

    /// <summary>
    /// Reads one fixed output size from the shared field metadata.
    /// </summary>
    /// <param name="field">The image field being previewed.</param>
    /// <param name="dimensions">The parsed output dimensions.</param>
    /// <returns>True when the field has one established fixed size.</returns>
    private static bool TryGetArtworkDimensions(
        ContentPackEditorField field,
        out Vector2Int dimensions
    ) => ContentPackEditorFieldMetadata.TryGetExpectedImageDimensions(field, out dimensions);

    /// <summary>
    /// Resolves one authored artwork field without allowing a malformed path to break the form.
    /// </summary>
    /// <param name="field">The optional image field.</param>
    /// <returns>The resolved texture, or null when the field is empty or invalid.</returns>
    /// <param name="readable">Whether a CPU-readable copy is required for software compositing.</param>
    private Texture2D ResolveArtworkTexture(ContentPackEditorField field, bool readable = false)
    {
        if (field == null || string.IsNullOrWhiteSpace(field.Value))
            return null;
        try
        {
            string address = field.GetMediaAddress(field.Value);
            return readable ? assets.GetReadableTexture(address) : assets.GetTexture(address);
        }
        catch (ArgumentException exception)
        {
            GameLogger.Warning("Invalid artwork path: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Resolves a unit override first and then the matching faction theme background.
    /// </summary>
    /// <param name="overrideField">The unit's optional background field.</param>
    /// <returns>The effective background texture, or null when no background applies.</returns>
    /// <param name="readable">Whether a CPU-readable copy is required for software compositing.</param>
    private Texture2D ResolveEffectiveUnitBackground(
        ContentPackEditorField overrideField,
        bool readable = false
    )
    {
        if (!string.IsNullOrWhiteSpace(overrideField?.Value))
            return ResolveArtworkTexture(overrideField, readable);
        FactionTheme theme = ResolveUnitFactionTheme();
        string address = theme?.ArtworkDefaults?.GetBackgroundImagePath(selectedRecord.Kind);
        if (string.IsNullOrWhiteSpace(address))
            return null;
        try
        {
            return readable ? assets.GetReadableTexture(address) : assets.GetTexture(address);
        }
        catch (ArgumentException exception)
        {
            GameLogger.Warning("Invalid faction artwork path: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Resolves a unit image's gameplay-window backdrop without consulting encyclopedia overrides.
    /// </summary>
    /// <param name="field">The output whose actual gameplay context should be shown.</param>
    /// <param name="readable">Whether software compositing needs readable pixels.</param>
    /// <param name="imageSize">The generated output size, or null for current artwork dimensions.</param>
    /// <returns>The applicable backdrop and exact window crop, or no backdrop for other artwork.</returns>
    private (Texture2D Texture, Rect Uv) GetGameplayArtworkBackground(
        ContentPackEditorField field,
        bool readable = false,
        Vector2Int? imageSize = null
    )
    {
        if (
            ContentEditorUnitArtworkLayout.IsIllustration(field)
            || ContentEditorUnitArtworkLayout.IsHeadquartersIcon(field.Record)
        )
            return default;
        if (!imageSize.HasValue && ResolveArtworkTexture(field) is Texture2D artwork)
            imageSize = new Vector2Int(artwork.width, artwork.height);
        try
        {
            return ContentEditorGameplayArtworkBackground.Resolve(
                artworkWindowPreview.transform,
                assets,
                artworkTheme,
                field,
                readable,
                imageSize
            );
        }
        catch (ArgumentException exception)
        {
            GameLogger.Warning("Invalid gameplay artwork path: " + exception.Message);
            return default;
        }
    }

    /// <summary>
    /// Resolves the visible gameplay backdrop for a generated ship state output.
    /// </summary>
    /// <param name="field">The specific travel or damage output being edited.</param>
    /// <returns>The readable backdrop and crop, or no backdrop when hidden.</returns>
    internal (Texture2D Texture, Rect Uv) GetShipEffectBackground(ContentPackEditorField field)
    {
        if (!showStateArtworkBackground)
            return default;
        if (
            !ContentPackEditorFieldMetadata.TryGetExpectedImageDimensions(
                field,
                out Vector2Int size
            )
        )
            throw new InvalidOperationException(
                "The gameplay image has no configured output size."
            );
        return GetGameplayArtworkBackground(field, readable: true, imageSize: size);
    }

    /// <summary>
    /// Resolves the authored backdrop used behind the ship's encyclopedia artwork.
    /// </summary>
    /// <param name="record">The ship whose encyclopedia art will be generated.</param>
    /// <returns>The readable backdrop to include in the PNG, when configured.</returns>
    internal Texture2D GetShipEncyclopediaCutBackground(ContentPackEditorRecord record) =>
        ResolveEffectiveUnitBackground(
            record.GetField(ContentEditorUnitArtworkLayout.BackgroundMember),
            readable: true
        );

    /// <summary>
    /// Resolves the card background used behind compact personnel and regiment artwork in gameplay.
    /// </summary>
    /// <param name="inTransit">Whether to use the shared travel background for personnel.</param>
    /// <returns>The configured card background, or null when the selected unit is presented without one.</returns>
    /// <param name="readable">Whether a CPU-readable copy is required for software compositing.</param>
    /// <param name="defense">Whether to use the Defense window's troop transit backdrop.</param>
    internal Texture2D ResolveUnitCompactBackground(
        bool inTransit = false,
        bool readable = false,
        bool defense = false
    )
    {
        string address = GetUnitCompactBackgroundAddress(inTransit, defense);
        if (string.IsNullOrWhiteSpace(address))
            return null;
        try
        {
            return readable ? assets.GetReadableTexture(address) : assets.GetTexture(address);
        }
        catch (ArgumentException exception)
        {
            GameLogger.Warning("Invalid compact unit background path: " + exception.Message);
            return null;
        }
    }

    /// <summary>
    /// Identifies the pack artwork used for a unit's matching gameplay backdrop.
    /// </summary>
    /// <param name="inTransit">Whether to select the travel state.</param>
    /// <param name="defense">Whether the override targets the defense card.</param>
    /// <returns>The effective media address, if configured.</returns>
    internal string GetUnitCompactBackgroundAddress(bool inTransit, bool defense)
    {
        FactionTheme theme = ResolveUnitFactionTheme();
        if (theme == null && selectedRecord.Kind == "Building" && inTransit)
            theme = ContentEditorPresentation.GetNeutralTheme(project);
        return selectedRecord.Kind switch
        {
            "Officer" when inTransit => theme
                ?.StrategyWindows
                ?.Fleet
                ?.PersonnelEnrouteBackgroundImagePath,
            "SpecialForce" when inTransit => theme
                ?.StrategyWindows
                ?.Defense
                ?.EnrouteBackgroundImagePath
                ?? theme?.StrategyWindows?.Fleet?.PersonnelEnrouteBackgroundImagePath,
            "Officer" or "SpecialForce" => theme
                ?.StrategyWindows
                ?.Defense
                ?.PersonnelBackgroundImagePath
                ?? theme?.StrategyWindows?.Fleet?.PersonnelBackgroundImagePath,
            "Regiment" when inTransit && defense => theme
                ?.StrategyWindows
                ?.Defense
                ?.EnrouteBackgroundImagePath,
            "Regiment" when inTransit => theme
                ?.StrategyWindows
                ?.Fleet
                ?.PersonnelEnrouteBackgroundImagePath,
            "Regiment" => theme?.StrategyWindows?.Fleet?.PersonnelBackgroundImagePath,
            "Building" when inTransit => theme
                ?.StrategyWindows
                ?.Defense
                ?.EnrouteBackgroundImagePath,
            _ => null,
        };
    }

    /// <summary>
    /// Finds the faction theme assigned to the selected faction-owned or faction-restricted unit.
    /// </summary>
    /// <returns>The matching theme, or null for shared unrestricted units.</returns>
    private FactionTheme ResolveUnitFactionTheme()
    {
        string factionID = null;
        if (!string.Equals(selectedRecord.Catalog.Faction, "Shared", StringComparison.Ordinal))
        {
            factionID = catalogs
                .Where(catalog =>
                    string.Equals(
                        catalog.Faction,
                        selectedRecord.Catalog.Faction,
                        StringComparison.Ordinal
                    )
                )
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Faction")
                .Select(record =>
                    record.Element.Element("ID")?.Value
                    ?? record.Element.Element("InstanceID")?.Value
                )
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        }
        factionID ??= new[] { "RecruitingFactionInstanceIDs", "ManufacturingFactionInstanceIDs" }
            .Select(member => selectedRecord.Element.Element(member))
            .Where(element => element != null)
            .SelectMany(element =>
                element.HasElements
                    ? element.Elements().Select(item => item.Value)
                    : new[] { element.Value }
            )
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return ContentEditorPresentation
            .GetFactionThemes(project)
            .Select(item => item.Theme)
            .FirstOrDefault(theme =>
                string.Equals(theme.FactionInstanceID, factionID, StringComparison.Ordinal)
            );
    }

    /// <summary>
    /// Shows the selected image and its current and expected dimensions directly beside its path.
    /// </summary>
    /// <param name="field">The artwork field being presented.</param>
    /// <param name="y">The next vertical form position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="imageIndex">The next reusable inline artwork preview.</param>
    /// <param name="labelIndex">The next reusable status label.</param>
    /// <returns>The next vertical position after the preview and dimension status.</returns>
    private int PlaceArtworkImagePreview(
        ContentPackEditorField field,
        int y,
        float width,
        ref int imageIndex,
        ref int labelIndex
    ) => PlaceArtworkImagePreview(field, 4, y, width, 440, 180, ref imageIndex, ref labelIndex);

    /// <summary>
    /// Shows an image and dimension status within an explicit artwork-browser column.
    /// </summary>
    /// <param name="field">The artwork field being presented.</param>
    /// <param name="x">The left edge of the preview column.</param>
    /// <param name="y">The next vertical form position.</param>
    /// <param name="width">The available preview-column width.</param>
    /// <param name="maximumWidth">The largest displayed image width.</param>
    /// <param name="maximumHeight">The largest displayed image height.</param>
    /// <param name="imageIndex">The next reusable inline artwork preview.</param>
    /// <param name="labelIndex">The next reusable status label.</param>
    /// <returns>The next vertical position after the preview and dimension status.</returns>
    private int PlaceArtworkImagePreview(
        ContentPackEditorField field,
        float x,
        int y,
        float width,
        int maximumWidth,
        int maximumHeight,
        ref int imageIndex,
        ref int labelIndex
    )
    {
        if (field.MediaType != ContentPackEditorMediaType.Image || field.IsMediaDirectory)
            return y;
        string value = field.Values.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item));
        string address = value == null ? null : field.GetMediaAddress(value);
        Texture2D texture = null;
        bool invalid = false;
        if (!string.IsNullOrWhiteSpace(address))
            try
            {
                texture = assets.GetTexture(address);
            }
            catch (ArgumentException)
            {
                invalid = true;
            }
        Vector2Int current = Vector2Int.zero;
        RectInt contentBounds = default;
        if (texture != null)
        {
            RawImage preview = GetArtworkPreviewImage(
                ref imageIndex,
                "Selected-" + field.MemberName
            );
            BindImageDropTarget(preview, field);
            preview.texture = texture;
            preview.color = Color.white;
            current = new Vector2Int(texture.width, texture.height);
            contentBounds = assets.GetTextureContentBounds(texture);
            preview.uvRect = new Rect(
                (float)contentBounds.x / current.x,
                (float)contentBounds.y / current.y,
                (float)contentBounds.width / current.x,
                (float)contentBounds.height / current.y
            );
            int availableWidth = Mathf.Max(1, Mathf.Min(Mathf.RoundToInt(width - 8), maximumWidth));
            int imageWidth = Mathf.Max(1, Mathf.Min(contentBounds.width, availableWidth));
            int imageHeight = Mathf.Max(
                1,
                Mathf.RoundToInt((float)imageWidth * contentBounds.height / contentBounds.width)
            );
            if (imageHeight > maximumHeight)
            {
                imageHeight = maximumHeight;
                imageWidth = Mathf.Max(
                    1,
                    Mathf.RoundToInt(
                        (float)imageHeight * contentBounds.width / contentBounds.height
                    )
                );
            }
            float imageX = x;
            SetFormRect(preview.rectTransform, imageX, y, imageWidth, imageHeight);
            preview.enabled = true;
            preview.gameObject.SetActive(true);
            y += imageHeight + 8;
        }
        if (texture == null)
        {
            Vector2Int dimensions = TryGetArtworkDimensions(field, out Vector2Int expected)
                ? expected
                : new Vector2Int(2, 1);
            Vector2Int size = GetArtworkGallerySize(
                Mathf.Max(1, Mathf.Min(width - 8, maximumWidth)),
                dimensions
            );
            int height = Mathf.Min(size.y, maximumHeight);
            PlaceArtworkComposition(
                "Empty-" + field.MemberName,
                Mathf.RoundToInt(x),
                y,
                size.x,
                height,
                dimensions,
                null,
                null,
                Array.Empty<Texture2D>(),
                ref imageIndex,
                dropField: field
            );
            PlaceArtworkPlaceholder(
                invalid || address != null ? "Image unavailable" : "Empty image slot",
                labelIndex++,
                x,
                y,
                size.x
            );
            return y + height + 8;
        }
        string status = GetArtworkDimensionWarning(field, current);
        if (!string.IsNullOrEmpty(status))
            y += PlaceLabel(status, labelIndex++, x, y, width - 8, false) + 8;
        return y;
    }

    /// <summary>
    /// Reports only source-size problems that would make an output crop invalid or blurry.
    /// </summary>
    /// <param name="field">The image field with an established output size.</param>
    /// <param name="current">The selected image size.</param>
    /// <returns>A concise warning, or null when the image is suitable.</returns>
    private static string GetArtworkDimensionWarning(
        ContentPackEditorField field,
        Vector2Int current
    )
    {
        if (!TryGetArtworkDimensions(field, out Vector2Int expected))
            return null;
        bool tooSmall = current.x < expected.x || current.y < expected.y;
        float currentRatio = (float)current.x / current.y;
        float expectedRatio = (float)expected.x / expected.y;
        bool wrongRatio = Mathf.Abs(currentRatio / expectedRatio - 1f) > 0.01f;
        if (!tooSmall && !wrongRatio)
            return null;
        string expectedText = expected.x + " × " + expected.y;
        if (tooSmall && wrongRatio)
            return "Warning: Image is smaller than "
                + expectedText
                + " and has the wrong aspect ratio.";
        return tooSmall
            ? "Warning: Image is smaller than " + expectedText + "."
            : "Warning: Image does not match the " + expectedText + " aspect ratio.";
    }

    /// <summary>
    /// Presents faction mask colors as live, editable samples of the actual interface shapes.
    /// </summary>
    private void RenderFactionColors()
    {
        previewPane.SetActive(false);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int y = 4;
        ContentPackEditorRecord themeRecord = selectedPage.RelatedRecords.FirstOrDefault(record =>
            record.Kind == "FactionTheme"
        );
        if (themeRecord == null)
        {
            y += PlaceLabel(
                "This faction does not have a theme record.",
                0,
                4,
                y,
                width - 8,
                false
            );
            fieldScroll.SetContentHeight(y + 20, !reflowingFields);
            return;
        }

        FactionTheme theme = ContentEditorPresentation.GetFactionTheme(themeRecord);
        var scheme = ContentEditorContentSections
            .FactionColorFields(themeRecord)
            .ToDictionary(field => field.MemberName, StringComparer.Ordinal);
        ContentPackEditorField[] fields = scheme
            .Values.Where(field => !field.IsBoolean)
            .OrderBy(FactionColorOrder)
            .ThenBy(field => field.Caption, StringComparer.Ordinal)
            .ToArray();
        int columnCount = width >= 1000 ? 2 : 1;
        const int gap = 16;
        float cardWidth = (width - 8 - gap * (columnCount - 1)) / columnCount;
        int rowHeight = 0;
        for (int index = 0; index < fields.Length; index++)
        {
            int column = index % columnCount;
            ContentEditorColorPickerView picker = GetColorPicker(index);
            ContentPackEditorField field = fields[index];
            string linkName = ContentEditorContentSections.FactionColorLinkMember(field.MemberName);
            ContentPackEditorField link = linkName == null ? null : scheme[linkName];
            picker.Render(
                field,
                ResolveFactionColorSample(field, theme),
                ContentEditorContentSections.FactionColorValue(theme, field.MemberName),
                (
                    link,
                    link != null
                        && ContentEditorContentSections.FactionColorFollowsPrimary(
                            theme,
                            field.MemberName,
                            link.Value
                        ),
                    theme.GetPrimaryColor()
                ),
                (submittedField, value) => SubmitField(submittedField, new[] { value }),
                HandleFieldChanged
            );
            rowHeight = Mathf.Max(
                rowHeight,
                picker.SetLayout(4 + column * (cardWidth + gap), y, cardWidth)
            );
            if (column == columnCount - 1 || index == fields.Length - 1)
            {
                y += rowHeight + gap;
                rowHeight = 0;
            }
        }
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Gets or creates one pooled color card in the scrolling form.
    /// </summary>
    /// <param name="index">The reusable card index.</param>
    /// <returns>The active card.</returns>
    private ContentEditorColorPickerView GetColorPicker(int index)
    {
        while (colorPickers.Count <= index)
            colorPickers.Add(Instantiate(colorPickerTemplate, fieldScroll.ScrollArea.ContentRoot));
        ContentEditorColorPickerView picker = colorPickers[index];
        Transform content = fieldScroll.ScrollArea.ContentRoot;
        if (picker.transform.parent != content)
            picker.transform.SetParent(content, false);
        return picker;
    }

    /// <summary>
    /// Resolves the original artwork and a white alpha mask for the live tint sample.
    /// </summary>
    /// <param name="field">The authored color field.</param>
    /// <param name="theme">The effective faction theme.</param>
    /// <returns>The two textures, or empty values for a plain color sample.</returns>
    private (Texture2D Artwork, Texture2D Mask) ResolveFactionColorSample(
        ContentPackEditorField field,
        FactionTheme theme
    )
    {
        string address = field.MemberName switch
        {
            nameof(FactionColorScheme.SelectionColorHex) => theme
                .StrategyWindows
                ?.Defense
                ?.SelectionImagePath,
            nameof(FactionColorScheme.ActiveWindowTitleColorHex) => theme
                .WindowTitleTheme
                ?.ActiveImagePath,
            nameof(FactionColorScheme.InactiveWindowTitleColorHex) => theme
                .WindowTitleTheme
                ?.InactiveImagePath,
            nameof(FactionColorScheme.ActiveBuildingPaneColorHex) => theme
                .PlanetWindowTheme
                ?.BuildingsPane
                ?.ManufacturingLaneState
                ?.ActiveImagePath,
            nameof(FactionColorScheme.InactiveBuildingPaneColorHex) => theme
                .PlanetWindowTheme
                ?.BuildingsPane
                ?.ManufacturingLaneState
                ?.InactiveImagePath,
            nameof(FactionColorScheme.PlanetMarkerColorHex) => theme
                .GalaxyBackground
                ?.PlanetIcons
                ?.Small,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(address)
            ? default
            : (assets.GetTexture(address), assets.GetAlphaTintedTexture(address, Color.white));
    }

    /// <summary>
    /// Orders faction colors by their visual hierarchy and common editing flow.
    /// </summary>
    /// <param name="field">The color field.</param>
    /// <returns>The stable color-card position.</returns>
    private static int FactionColorOrder(ContentPackEditorField field) =>
        field.MemberName switch
        {
            nameof(FactionColorScheme.PrimaryColorHex) => 0,
            nameof(FactionColorScheme.HighlightTextColorHex) => 1,
            nameof(FactionColorScheme.SelectionColorHex) => 2,
            nameof(FactionColorScheme.ActiveWindowTitleColorHex) => 3,
            nameof(FactionColorScheme.InactiveWindowTitleColorHex) => 4,
            nameof(FactionColorScheme.ActiveBuildingPaneColorHex) => 5,
            nameof(FactionColorScheme.InactiveBuildingPaneColorHex) => 6,
            nameof(FactionColorScheme.PlanetMarkerColorHex) => 7,
            _ => 100,
        };

    /// <summary>
    /// Presents the three faction-owned unit backgrounds as compact preview-and-action cards.
    /// </summary>
    private void RenderFactionDefaultBackgrounds()
    {
        previewPane.SetActive(false);
        ContentPackEditorField[] fields = selectedPage
            .Fields.Where(ContentEditorContentSections.IsFactionBackgroundField)
            .ToArray();
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int fieldIndex = 0,
            imageIndex = 0,
            labelIndex = 0,
            panelIndex = 0;
        int panelStart = 4;
        int y = BeginArtworkPanel(ref panelIndex, "DefaultBackgrounds", panelStart, width);
        y += PlaceLabel("Default backgrounds", labelIndex++, 0, y, width, true) + 8;
        GetInspectorContentBounds(width, out float contentLeft, out float contentWidth);
        const int gap = 14;
        int columns = Mathf.Clamp(
            Mathf.FloorToInt((contentWidth + gap) / (220 + gap)),
            1,
            Mathf.Max(1, fields.Length)
        );
        int columnWidth = Mathf.Max(
            1,
            Mathf.FloorToInt((contentWidth - gap * (columns - 1)) / columns)
        );
        int imageWidth = Mathf.Min(columnWidth, 360);
        int imageHeight = Mathf.Min(170, Mathf.Max(80, Mathf.RoundToInt(imageWidth * 0.5f)));
        for (int rowStart = 0; rowStart < fields.Length; rowStart += columns)
        {
            int rowCount = Mathf.Min(columns, fields.Length - rowStart);
            int headingHeight = 0;
            for (int column = 0; column < rowCount; column++)
            {
                float x = contentLeft + column * (columnWidth + gap);
                headingHeight = Mathf.Max(
                    headingHeight,
                    PlaceLabel(
                        GetDefaultBackgroundCaption(fields[rowStart + column]),
                        labelIndex++,
                        x,
                        y,
                        columnWidth,
                        true
                    )
                );
            }

            int imageY = y + headingHeight + 5;
            int controlY = imageY + imageHeight + 8;
            int rowBottom = controlY;
            for (int column = 0; column < rowCount; column++)
            {
                ContentPackEditorField field = fields[rowStart + column];
                float columnX = contentLeft + column * (columnWidth + gap);
                PlaceArtworkComposition(
                    "DefaultBackground-" + field.MemberName,
                    Mathf.RoundToInt(columnX),
                    imageY,
                    imageWidth,
                    imageHeight,
                    new Vector2Int(1800, 900),
                    null,
                    ResolveArtworkTexture(field),
                    Array.Empty<Texture2D>(),
                    ref imageIndex
                );
                rowBottom = Mathf.Max(
                    rowBottom,
                    controlY
                        + PlaceField(field, fieldIndex++, columnX, controlY, imageWidth, 0, 0, true)
                );
            }
            y = rowBottom + gap;
        }
        y = CompleteInspectorCard(panelStart, y);
        fieldScroll.SetContentHeight(y + 20, !reflowingFields);
    }

    /// <summary>
    /// Names one faction default by the unit family it frames.
    /// </summary>
    /// <param name="field">The faction artwork default.</param>
    /// <returns>The compact card caption.</returns>
    private static string GetDefaultBackgroundCaption(ContentPackEditorField field) =>
        field.MemberName switch
        {
            nameof(FactionArtworkDefaults.OfficerBackgroundImagePath) => "Officers",
            nameof(FactionArtworkDefaults.CapitalShipBackgroundImagePath) => "Capital ships",
            nameof(FactionArtworkDefaults.StarfighterBackgroundImagePath) => "Starfighters",
            _ => field.Caption,
        };

    /// <summary>
    /// Draws the selected mission's faction scope and its available report links.
    /// </summary>
    private void RenderMissionPresentation()
    {
        IReadOnlyList<ContentEditorMissionPresentation> scopes = selectedPage.MissionPresentations;
        ContentEditorMissionPresentation presentation = ActiveMissionPresentation;
        RenderPresentationScope(
            scopes.Select(item => item.Caption).ToList(),
            scopes.ToList().IndexOf(presentation),
            presentation?.Reports.Count > 0
        );
        if (presentation == null)
        {
            int height = PlaceLabel(
                "This mission is disabled for every faction.",
                0,
                4,
                0,
                fieldScroll.ScrollArea.ViewportWidth - 8,
                false
            );
            fieldScroll.SetContentHeight(height, !reflowingFields);
            return;
        }
        if (IsMissionReportSection)
            RenderMissionReportText();
        else
            RenderFactionMissionPresentation();
    }

    /// <summary>
    /// Preselects a faction before opening a mission inspector or revealing an authored field.
    /// </summary>
    /// <param name="page">The mission page that owns the selection.</param>
    /// <param name="themeKey">The faction theme key, or null to select the first faction.</param>
    internal void SetMissionScope(ContentEditorTreeNode page, string themeKey)
    {
        missionScopePageKey = page.Key;
        missionThemeKey = themeKey;
        showMissionReports = false;
    }

    /// <summary>
    /// Gets the faction explicitly selected for the requested mission page.
    /// </summary>
    /// <param name="page">The mission whose presentation is being opened.</param>
    /// <returns>The selected theme key, or null when the page uses its default faction.</returns>
    internal string GetMissionScopeKey(ContentEditorTreeNode page) =>
        missionScopePageKey == page.Key ? missionThemeKey : null;

    /// <summary>
    /// Keeps the active presentation scope visible above the tab's scrolling fields.
    /// </summary>
    /// <param name="options">The displayed faction scopes.</param>
    /// <param name="index">The selected scope, or minus one when every scope is disabled.</param>
    /// <param name="hasReports">Whether the selected faction has mission outcomes to inspect.</param>
    private void RenderPresentationScope(List<string> options, int index, bool hasReports)
    {
        if (!presentationScopeDropdown.options.Select(option => option.text).SequenceEqual(options))
        {
            presentationScopeDropdown.ClearOptions();
            presentationScopeDropdown.AddOptions(options);
        }
        presentationScopeDropdown.SetValueWithoutNotify(index);
        presentationScopeDropdown.RefreshShownValue();
        RectTransform scopeRow = (RectTransform)presentationScopeRow.transform;
        var controls = new List<(RectTransform Rect, float Width)> { (scopeRow, 332) };
        if (hasReports)
        {
            missionReportsToggle.GetComponentInChildren<TMP_Text>().text = showMissionReports
                ? "Show mission details"
                : "Show reports";
            controls.Add(((RectTransform)missionReportsToggle.transform, 170));
        }
        missionReportsToggle.gameObject.SetActive(hasReports);
        float height = UILayout.ArrangeWrappingRow(
            controls,
            ((RectTransform)fieldScroll.transform).rect.width - 8,
            32,
            8
        );
        fieldScroll.SetViewportInset(new Vector2(0, height + 8));
        presentationScopeRow.SetActive(true);
    }

    /// <summary>
    /// Checks availability for a displayed faction before a popup or form can select it.
    /// </summary>
    /// <param name="index">The faction's index in the full presentation list.</param>
    /// <returns>Whether the faction can use the selected mission.</returns>
    private bool CanSelectMissionScope(int index) =>
        availableMissionPresentations.Contains(
            selectedPage?.MissionPresentations.ElementAtOrDefault(index)
        );

    /// <summary>
    /// Changes scope after committing the current form.
    /// </summary>
    /// <param name="index">The selected scope.</param>
    private void SelectPresentationScope(int index)
    {
        IReadOnlyList<ContentEditorMissionPresentation> scopes = selectedPage.MissionPresentations;
        if (!CanSelectMissionScope(index) || !Commit())
        {
            presentationScopeDropdown.SetValueWithoutNotify(
                scopes.ToList().IndexOf(ActiveMissionPresentation)
            );
            return;
        }
        missionThemeKey = scopes[index].Theme?.Key;
        float scroll = fieldScroll.ScrollArea.VerticalNormalizedPosition;
        RenderFields(true);
        fieldScroll.ScrollArea.VerticalNormalizedPosition = scroll;
    }

    /// <summary>
    /// Switches between the selected mission's presentation and report text.
    /// </summary>
    private void ToggleMissionReports()
    {
        if (!Commit())
            return;
        showMissionReports = !showMissionReports;
        RenderFields(true);
    }

    /// <summary>
    /// Shows a faction's two gameplay mission icons and its authored encyclopedia presentation.
    /// </summary>
    private void RenderFactionMissionPresentation()
    {
        previewPane.SetActive(false);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        float left = _inspectorPadding;
        float available = width - 2 * left;
        int y = 0,
            fieldIndex = 0,
            imageIndex = 0,
            labelIndex = 0;
        ContentEditorMissionPresentation presentation = ActiveMissionPresentation;
        ContentPackEditorField[] icons = presentation
            .Fields.Where(ContentEditorContentSections.IsFactionMissionIcon)
            .ToArray();
        if (icons.Length > 0)
        {
            y = _inspectorPadding;
            y += PlaceLabel("Mission icons", labelIndex++, left + 4, y, available - 8, true);
            const int gap = 16;
            bool sideBySide = icons.Length == 2 && available >= 480;
            int columnWidth = Mathf.Min(
                320,
                Mathf.FloorToInt(sideBySide ? (available - gap) / 2 : available)
            );
            int iconBottom = y;
            for (int index = 0; index < icons.Length; index++)
            {
                ContentPackEditorField icon = icons[index];
                float x = left + (sideBySide ? index * (columnWidth + gap) : 0);
                int rowTop = sideBySide ? y : iconBottom;
                rowTop += PlaceLabel(
                    icon.Caption,
                    labelIndex++,
                    x,
                    rowTop,
                    columnWidth,
                    false,
                    icon.HelpText
                );
                if (!string.IsNullOrWhiteSpace(icon.Value))
                    rowTop = PlaceArtworkImagePreview(
                        icon,
                        x,
                        rowTop,
                        columnWidth,
                        columnWidth - 8,
                        115,
                        ref imageIndex,
                        ref labelIndex
                    );
                int bottom =
                    rowTop
                    + PlaceField(
                        icon,
                        fieldIndex++,
                        x,
                        rowTop,
                        columnWidth,
                        0,
                        showMediaName: false,
                        compact: true
                    );
                iconBottom = Mathf.Max(iconBottom, bottom);
            }
            y = CompleteInspectorSection(0, width, iconBottom);
        }
        foreach (
            var article in presentation
                .Fields.Where(IsMissionArticleField)
                .GroupBy(field => field.Record)
        )
        {
            int start = y;
            y += _inspectorPadding;
            y += PlaceLabel("Encyclopedia", labelIndex++, left + 4, y, available - 8, true);
            y = PlaceMissionArticle(
                article.ToArray(),
                y,
                available,
                ref fieldIndex,
                ref labelIndex,
                ref imageIndex
            );
            y = CompleteInspectorSection(start, width, y);
        }
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Identifies an authored or pending mission article field.
    /// </summary>
    /// <param name="field">The field projected by the mission page.</param>
    /// <returns>Whether the field belongs to an encyclopedia entry.</returns>
    private static bool IsMissionArticleField(ContentPackEditorField field) =>
        field.Record.Kind == "EncyclopediaEntry"
        || field.Container?.Name.LocalName == "EncyclopediaEntry";

    /// <summary>
    /// Places the faction's authored article text beside its artwork.
    /// </summary>
    /// <param name="fields">The selected article's editable fields.</param>
    /// <param name="top">The first row beneath the article heading.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="imageIndex">The next pooled image preview.</param>
    /// <returns>The position below the article.</returns>
    private int PlaceMissionArticle(
        IReadOnlyList<ContentPackEditorField> fields,
        int top,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        ref int imageIndex
    )
    {
        const float left = _inspectorPadding;
        const int gap = 16;
        width = Mathf.Min(width, _formWidth);
        bool split = width >= 640;
        float textWidth = split ? (width - gap) * 0.58f : width;
        int y = top;
        foreach (string member in new[] { "DisplayName", "Description" })
        {
            ContentPackEditorField field = fields.FirstOrDefault(item => item.MemberName == member);
            if (field == null)
                continue;
            string caption = member == "DisplayName" ? "Article title" : "Description";
            y += PlaceLabel(caption, labelIndex++, left, y, textWidth, false, field.HelpText);
            y += PlaceField(
                field,
                fieldIndex++,
                left,
                y,
                textWidth,
                0,
                member == "Description" ? 152 : 0,
                compact: true
            );
            y += 8;
        }
        float imageX = split ? left + textWidth + gap : left;
        float imageWidth = split ? width - textWidth - gap : width;
        int imageTop = split ? top : y;
        foreach (
            ContentPackEditorField image in fields.Where(field =>
                field.MemberName is "ImagePath" or "BackgroundImagePath"
            )
        )
        {
            imageTop += PlaceLabel(
                image.MemberName == "ImagePath" ? "Article image" : "Background image",
                labelIndex++,
                imageX,
                imageTop,
                imageWidth,
                false,
                image.HelpText
            );
            if (!string.IsNullOrWhiteSpace(image.Value))
                imageTop = PlaceArtworkImagePreview(
                    image,
                    imageX,
                    imageTop,
                    imageWidth,
                    320,
                    152,
                    ref imageIndex,
                    ref labelIndex
                );
            imageTop += PlaceField(
                image,
                fieldIndex++,
                imageX,
                imageTop,
                imageWidth,
                0,
                showMediaName: false,
                compact: true
            );
            if (!string.IsNullOrWhiteSpace(image.Value))
                imageTop = PlaceClearFieldAction(
                    image,
                    "Remove image",
                    imageX,
                    imageTop,
                    imageWidth
                );
            imageTop += 8;
        }
        y = Mathf.Max(y, imageTop);
        ContentPackEditorField[] extraFields = fields
            .Where(field =>
                field.MemberName
                    is not (
                        "TypeID"
                        or "Category"
                        or "VisibleFactionInstanceID"
                        or "DisplayName"
                        or "Description"
                        or "ImagePath"
                        or "BackgroundImagePath"
                    )
            )
            .ToArray();
        return PlaceEncyclopediaFields(
            extraFields,
            y,
            width,
            ref fieldIndex,
            ref labelIndex,
            ref imageIndex,
            left
        );
    }

    /// <summary>
    /// Displays the shared report and the editor for an optional faction-specific copy.
    /// </summary>
    private void RenderMissionReportText()
    {
        previewPane.SetActive(false);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        ContentEditorMissionReport[] reports = ActiveMissionPresentation.Reports.ToArray();
        int index = Math.Max(
            0,
            Array.FindIndex(reports, report => report.Key == selectedMissionReportKey)
        );
        ContentEditorMissionReport selected = reports[index];
        selectedMissionReportKey = selected.Key;
        int heading = 0,
            fieldIndex = 0;
        int y = _inspectorPadding;
        const float left = _inspectorPadding;
        float contentWidth = width - 2 * left;
        y += PlaceLabel("Outcome", heading++, left + 4, y, contentWidth - 8, true);
        int dropdownWidth = Mathf.FloorToInt(Mathf.Min(350, contentWidth));
        bool actionAlongside = contentWidth >= dropdownWidth + 252;
        collectionDropdown.gameObject.SetActive(true);
        collectionDropdown.ClearOptions();
        collectionDropdown.AddOptions(reports.Select(report => report.Caption).ToList());
        collectionDropdown.SetValueWithoutNotify(index);
        collectionDropdown.RefreshShownValue();
        SetFormRect((RectTransform)collectionDropdown.transform, left, y, dropdownWidth, 34);

        if (selected.Shared != null)
        {
            bool customize = selected.Custom == null;
            addMessageButton.gameObject.SetActive(true);
            addMessageButton.name = customize ? "CustomizeEspionageReport" : "ResetEspionageReport";
            addMessageButton.GetComponentInChildren<TMP_Text>().text = customize
                ? "Customize for this faction"
                : "Use shared report";
            SetFormRect(
                (RectTransform)addMessageButton.transform,
                actionAlongside ? left + dropdownWidth + 12 : left,
                actionAlongside ? y : y + 42,
                Mathf.Min(240, contentWidth),
                34
            );
            if (!actionAlongside)
                y += 42;
        }
        int reportTop = CompleteInspectorSection(0, width, y + 34);
        y = reportTop + _inspectorPadding;
        y += PlaceLabel(
            selected.Custom == null ? "Shared report template" : "Faction report",
            heading++,
            left + 4,
            y,
            contentWidth - 8,
            true
        );
        if (selected.Custom == null)
        {
            string subject = (string)selected.Shared.Element.Element("Subject");
            if (!string.IsNullOrEmpty(subject))
                y += PlaceLabel(subject, heading++, left, y, contentWidth, true);
            string body = (string)selected.Shared.Element.Element("Body");
            if (!string.IsNullOrEmpty(body))
                y += PlaceLabel(body, heading++, left, y, contentWidth, false);
        }
        else
        {
            foreach (ContentPackEditorField field in selected.Fields)
            {
                bool stacked = field.IsMultiline || contentWidth < 480;
                if (stacked)
                    y += PlaceLabel(field.Caption, heading++, left, y, contentWidth, false);
                int height =
                    field.MemberName is "Body" or "UnattributedBody" ? 112
                    : field.IsMultiline ? 80
                    : 46;
                y += PlaceField(
                    field,
                    fieldIndex++,
                    left,
                    y,
                    contentWidth,
                    stacked ? 0 : Mathf.Min(_captionWidth, contentWidth * 0.4f),
                    height
                );
            }
        }
        fieldScroll.SetContentHeight(
            CompleteInspectorSection(reportTop, width, y),
            !reflowingFields
        );
    }

    /// <summary>
    /// Presents one lazy faction-artwork surface at a time beneath a reusable surface selector.
    /// </summary>
    private void RenderFactionArtwork()
    {
        previewPane.SetActive(false);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        ContentPackEditorRecord theme = GetInterfaceTheme();
        bool neutral =
            theme != null
            && FactionThemes.IsNeutral(theme.Element.Element("FactionInstanceID")?.Value);
        bool workspace = selectedPage.InterfaceCategory != null;
        IReadOnlyList<ContentPackEditorField> availableFields = workspace
            ? theme?.GetFields()
            : selectedPage.Fields;
        IEnumerable<string> categoryNames = ContentEditorContentSections.FactionArtworkCategories;
        if (workspace)
            categoryNames = new[] { selectedPage.InterfaceCategory };
        var categories = categoryNames
            .Select(name => new
            {
                Name = name,
                Fields = (availableFields ?? Array.Empty<ContentPackEditorField>())
                    .Where(field =>
                        ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                        && ContentEditorContentSections.FactionArtworkCategory(field) == name
                    )
                    .ToArray(),
            })
            .Where(category => category.Fields.Length > 0)
            .ToArray();
        int labelIndex = 0;
        int y = theme == null ? 4 : PlaceInterfaceScope(theme, width, ref labelIndex);
        if (categories.Length == 0)
        {
            y += PlaceLabel(
                "No faction artwork is configured in this theme.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
            fieldScroll.SetContentHeight(y + 20, !reflowingFields);
            return;
        }

        if (!categories.Any(category => category.Name == selectedFactionArtworkCategory))
            selectedFactionArtworkCategory =
                neutral
                && categories.Any(category => category.Name == _defaultFactionArtworkCategory)
                    ? _defaultFactionArtworkCategory
                    : categories[0].Name;
        if (!workspace)
            y = PlaceFactionArtworkViewSelector(
                categories.Select(category => category.Name).ToArray(),
                y,
                width
            );
        var category = categories.Single(category =>
            category.Name == selectedFactionArtworkCategory
        );
        if (category.Name == "Strategy view")
        {
            RenderStrategyScreen(theme, y, ref labelIndex);
            return;
        }
        bool sector = category.Name == _defaultFactionArtworkCategory;
        bool window = artworkWindowPreview.Supports(category.Name);
        y +=
            PlaceLabel(
                neutral && sector
                    ? "Facility and defense icons for neutral planets, plus bookmark artwork."
                    : ContentEditorContentSections.FactionArtworkCategoryDescription(category.Name),
                labelIndex++,
                4,
                y,
                width - 8,
                false
            ) + 12;
        if (sector || window)
            y +=
                PlaceLabel(
                    neutral && sector
                        ? "Double-click an outlined icon to open its image settings below."
                        : "Double-click outlined artwork to edit it. Drag artwork with placement controls to move it. Press and hold a control to see its pressed artwork.",
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false
                ) + 10;
        IReadOnlyList<ContentPackEditorField> renderedFields;
        if (sector)
        {
            y = PlaceStrategyArtworkPreview(category.Fields, y, width, ref labelIndex, neutral);
            renderedFields = artworkSectorPreview.RenderedFields;
        }
        else if (window)
        {
            y = PlaceArtworkWindowPreview(category.Name, y, width, ref labelIndex);
            renderedFields = artworkWindowPreview
                .RenderedFields.Concat(artworkDisabledWindowPreview.RenderedFields)
                .Distinct()
                .ToArray();
        }
        else
            renderedFields = category.Fields;

        ContentPackEditorField[] visibleFields = category
            .Fields.Where(field => renderedFields.Any(rendered => SameField(rendered, field)))
            .ToArray();
        if (visibleFields.Length == 0 && !neutral)
        {
            y += PlaceLabel(
                "This preview does not contain a faction-owned editable image in its current state.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
        }

        ContentPackEditorField[] fields = visibleFields
            .Concat(category.Fields.Except(visibleFields))
            .ToArray();
        var rows = fields.Select(
            (field, index) =>
            {
                IReadOnlyList<string> sections =
                    ContentEditorContentSections.FactionArtworkSections(field);
                if (
                    neutral
                    && index >= visibleFields.Length
                    && visibleFields.Length > 0
                    && (sector || window)
                )
                    sections = sections.Prepend("More artwork for this view").ToArray();
                return new InterfaceArtworkRow(
                    field.Caption,
                    field,
                    stockTexture: category.Name == "Window title bars"
                        ? ResolveArtworkTexture(field)
                        : null,
                    sections: sections
                );
            }
        );
        y = PlaceInterfaceArtworkRows(rows, y, width, ref labelIndex);
        fieldScroll.SetContentHeight(y + 20, !reflowingFields);
    }

    /// <summary>
    /// Reports whether two projected field objects refer to the same XML value.
    /// </summary>
    /// <param name="left">The first projected field.</param>
    /// <param name="right">The second projected field.</param>
    /// <returns>True when both fields own the same element or attribute.</returns>
    private static bool SameField(ContentPackEditorField left, ContentPackEditorField right) =>
        left != null
        && right != null
        && left.XmlElement == right.XmlElement
        && left.XmlAttributeName == right.XmlAttributeName;

    /// <summary>
    /// Matches a faction color across form renders, including colors whose XML is still optional.
    /// </summary>
    /// <param name="left">The first projected setting.</param>
    /// <param name="right">The second projected setting.</param>
    /// <returns>True when both fields represent the same faction color.</returns>
    private static bool SameFactionColor(
        ContentPackEditorField left,
        ContentPackEditorField right
    ) =>
        left?.Group == nameof(FactionTheme.ColorScheme)
        && right?.Group == nameof(FactionTheme.ColorScheme)
        && left.Record.Key == right.Record.Key
        && left.MemberName == right.MemberName;

    /// <summary>
    /// Places the dropdown for the artwork surfaces available in the selected theme.
    /// </summary>
    /// <param name="categories">The available surface names in display order.</param>
    /// <param name="y">The selector position.</param>
    /// <param name="width">The available browser width.</param>
    /// <returns>The first position below the selector.</returns>
    private int PlaceFactionArtworkViewSelector(
        IReadOnlyList<string> categories,
        int y,
        float width
    )
    {
        const int height = 38;
        int selectorWidth = Mathf.Min(520, Mathf.Max(1, Mathf.FloorToInt(width - 8)));
        int selectorX = Mathf.Max(4, Mathf.RoundToInt((width - selectorWidth) * 0.5f));
        UILayout.SetSourceRect(
            (RectTransform)artworkViewSelector.transform,
            selectorX,
            y,
            selectorWidth,
            height
        );
        ArtworkViewOptions = categories;
        List<string> options = categories.ToList();
        artworkViewSelector.ClearOptions();
        artworkViewSelector.AddOptions(options);
        artworkViewSelector.SetValueWithoutNotify(options.IndexOf(selectedFactionArtworkCategory));
        artworkViewSelector.RefreshShownValue();
        artworkViewSelector.gameObject.SetActive(true);
        return y + height + 8;
    }

    /// <summary>
    /// Renders a representative authored sector through the exact gameplay window presentation.
    /// </summary>
    /// <param name="editableFields">The selected strategy-surface fields shown in the preview.</param>
    /// <param name="y">The next browser position.</param>
    /// <param name="width">The available browser width.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="neutral">Whether the page already explains editing above the sector.</param>
    /// <param name="showWindowControls">Whether the shared window header buttons are being previewed.</param>
    /// <returns>The first position below the composed preview and its instruction.</returns>
    private int PlaceStrategyArtworkPreview(
        IReadOnlyList<ContentPackEditorField> editableFields,
        int y,
        float width,
        ref int labelIndex,
        bool neutral,
        bool showWindowControls = false
    )
    {
        ContentPackEditorRecord sector = GetInterfacePreviewSector(catalogs);
        ContentPackEditorRecord theme = GetInterfaceTheme();
        if (sector == null || theme == null && !showWindowControls)
        {
            return y
                + PlaceLabel(
                    "Add a planet sector to preview these images together.",
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false
                )
                + 12;
        }

        int availableWidth = Mathf.Max(1, Mathf.FloorToInt(width - 8));
        int previewWidth = Mathf.Min(520, availableWidth);
        int previewHeight = Mathf.RoundToInt(previewWidth / artworkSectorPreview.AspectRatio);
        int previewBottom = PlaceInterfacePreviewFrames(
            y,
            width,
            ref labelIndex,
            (artworkSectorPreview, new Vector2Int(previewWidth, previewHeight), null)
        );
        artworkSectorPreview.gameObject.SetActive(true);
        try
        {
            FactionTheme factionTheme =
                theme == null ? null : ContentEditorPresentation.GetFactionTheme(theme);
            PlaceStrategyBackdrop(neutral ? null : factionTheme);
            XElement layout = GetPlanetSectorWindowLayout();
            artworkSectorPreview.ApplyWindowLayout(
                layout == null
                    ? null
                    : ContentDefinitionSerializer.DeserializeText<PlanetSectorWindowLayout>(
                        layout.ToString(SaveOptions.DisableFormatting)
                    ),
                assets
            );
            artworkSectorPreview.SetWindowControlsVisible(showWindowControls);
            artworkSectorPreview.Render(project, sector, assets, factionTheme, editableFields);
        }
        catch (ArgumentException)
        {
            artworkSectorPreview.Clear();
            artworkSectorPreview.gameObject.SetActive(false);
            return y
                + PlaceLabel(
                    "The composed sector preview contains an image path that could not be loaded.",
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false
                )
                + 12;
        }
        y = previewBottom;
        if (neutral)
            return y + 16;
        return y
            + PlaceLabel(
                "Hover an image to outline it, then double-click to open the exact field supplying that planet, overlay, or background.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            )
            + 16;
    }

    /// <summary>
    /// Reads the working pack's shared sector-window overrides.
    /// </summary>
    /// <returns>The current layout element, when authored.</returns>
    private XElement GetPlanetSectorWindowLayout() =>
        catalogs
            .FirstOrDefault(catalog => catalog.CanAddFaction)
            ?.DocumentRecord.Element.Element(
                nameof(ContentPackDefinition.PlanetSectorWindowLayout)
            );

    /// <summary>
    /// Renders the exact gameplay window or related window group for an artwork category.
    /// </summary>
    /// <param name="category">The selected faction-artwork category.</param>
    /// <param name="y">The next browser position.</param>
    /// <param name="width">The available browser width.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <returns>The first position below the enlarged preview and its instruction.</returns>
    private int PlaceArtworkWindowPreview(string category, int y, float width, ref int labelIndex)
    {
        ContentPackEditorRecord theme = GetInterfaceTheme();
        if (theme == null)
            return y;

        ContentPackEditorField[] themeFields = theme
            .GetFields()
            .Concat(selectedPage.Fields.Where(field => field.Record.Key == theme.Key))
            .ToArray();
        bool neutral = FactionThemes.IsNeutral(theme.Element.Element("FactionInstanceID")?.Value);
        ContentPackEditorField[] surfaceFields = themeFields
            .Where(field =>
                ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                && ContentEditorContentSections.FactionArtworkCategory(field) == category
            )
            .ToArray();
        bool hasConfiguredDisabledArtwork = surfaceFields.Any(field =>
            field.MemberName == "DisabledImagePath"
        );
        int availableWidth = Mathf.Max(1, Mathf.FloorToInt(width - 8));
        const int gap = 16;
        int availableHeight = GetInterfacePreviewHeight(y);
        try
        {
            FactionTheme factionTheme = ContentEditorPresentation.GetFactionTheme(theme);
            PlanetWindowHeaderLayout headerLayout = ReadPlanetWindowHeader(
                GetPlanetWindowHeaderElement()
            );
            if (hasConfiguredDisabledArtwork)
            {
                Vector2Int inspectionSize = artworkWindowPreview.GetPreferredSize(
                    category,
                    availableWidth,
                    availableHeight
                );
                if (inspectionSize == Vector2Int.zero)
                    return y;
                PlaceInterfacePreviewFrames(
                    y,
                    width,
                    ref labelIndex,
                    (artworkWindowPreview, inspectionSize, null)
                );
                artworkWindowPreview.Render(
                    category,
                    project,
                    factionTheme,
                    assets,
                    themeFields,
                    surfaceFields,
                    theme,
                    headerLayout: headerLayout
                );
            }

            bool hasDisabledArtwork =
                hasConfiguredDisabledArtwork
                && artworkWindowPreview.CanRenderState(
                    surfaceFields,
                    assets,
                    ContentEditorArtworkPreviewState.Disabled
                );
            int columnWidth = hasDisabledArtwork
                ? Mathf.Max(1, (availableWidth - gap) / 2)
                : availableWidth;
            Vector2Int previewSize = artworkWindowPreview.GetPreferredSize(
                category,
                columnWidth,
                availableHeight
            );
            if (previewSize == Vector2Int.zero)
                return y;
            Vector2Int disabledSize = hasDisabledArtwork
                ? artworkDisabledWindowPreview.GetPreferredSize(
                    category,
                    columnWidth,
                    availableHeight
                )
                : Vector2Int.zero;
            int bottom = hasDisabledArtwork
                ? PlaceInterfacePreviewFrames(
                    y,
                    width,
                    ref labelIndex,
                    (artworkWindowPreview, previewSize, "Default"),
                    (artworkDisabledWindowPreview, disabledSize, "Disabled")
                )
                : PlaceInterfacePreviewFrames(
                    y,
                    width,
                    ref labelIndex,
                    (artworkWindowPreview, previewSize, null)
                );
            artworkWindowPreview.Render(
                category,
                project,
                factionTheme,
                assets,
                themeFields,
                surfaceFields,
                theme,
                headerLayout: headerLayout
            );
            if (hasDisabledArtwork)
            {
                artworkDisabledWindowPreview.Render(
                    category,
                    project,
                    factionTheme,
                    assets,
                    themeFields,
                    surfaceFields,
                    theme,
                    ContentEditorArtworkPreviewState.Disabled,
                    headerLayout
                );
            }
            else
                artworkDisabledWindowPreview.Clear();

            y = bottom;
        }
        catch (Exception exception)
            when (exception is ArgumentException || exception is MissingMemberException)
        {
            artworkWindowPreview.Clear();
            artworkDisabledWindowPreview.Clear();
            return y
                + PlaceLabel(
                    "The gameplay-window preview contains an image path that could not be loaded.",
                    labelIndex++,
                    4,
                    y,
                    width - 8,
                    false
                )
                + 12;
        }

        return y
            + PlaceLabel(
                "Choose an image to copy it into this pack.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            )
            + 16;
    }

    /// <summary>
    /// Places the faction's galaxy artwork behind the translucent sector window without distortion.
    /// </summary>
    /// <param name="theme">The selected faction presentation, when a player backdrop applies.</param>
    private void PlaceStrategyBackdrop(FactionTheme theme)
    {
        RawImage backdrop = artworkSectorPreview.GetComponent<RawImage>();
        string address = theme?.GalaxyBackground?.ImagePath;
        Texture2D texture = string.IsNullOrWhiteSpace(address) ? null : assets.GetTexture(address);
        backdrop.texture = texture;
        backdrop.color = texture == null ? Color.black : Color.white;
        backdrop.uvRect = new Rect(0, 0, 1, 1);
        if (texture == null)
            return;
        Rect bounds = ((RectTransform)artworkSectorPreview.transform).rect;
        float targetAspect = bounds.width / bounds.height;
        float textureAspect = (float)texture.width / texture.height;
        if (textureAspect > targetAspect)
        {
            float visibleWidth = targetAspect / textureAspect;
            backdrop.uvRect = new Rect((1 - visibleWidth) * 0.5f, 0, visibleWidth, 1);
        }
        else if (textureAspect < targetAspect)
        {
            float visibleHeight = textureAspect / targetAspect;
            backdrop.uvRect = new Rect(0, (1 - visibleHeight) * 0.5f, 1, visibleHeight);
        }
    }

    /// <summary>
    /// Switches the lazy artwork surface after accepting edits in the current one.
    /// </summary>
    /// <param name="index">The interface selected in the dropdown.</param>
    private void SelectFactionArtworkCategory(int index)
    {
        if (index < 0 || index >= ArtworkViewOptions.Count)
            return;
        string category = ArtworkViewOptions[index];
        if (!Commit())
        {
            artworkViewSelector.SetValueWithoutNotify(
                artworkViewSelector.options.FindIndex(option =>
                    option.text == selectedFactionArtworkCategory
                )
            );
            return;
        }
        selectedFactionArtworkCategory = category;
        ContentEditorArtworkEditTarget.Select(null);
        RenderFields(true);
    }

    /// <summary>
    /// Forwards one composed-preview placement gesture to the project-owning workspace.
    /// </summary>
    /// <param name="changes">The authored source coordinates produced by the drag.</param>
    private void MoveWindowArtwork(IReadOnlyList<ContentEditorArtworkPlacementChange> changes)
    {
        if (selectedPage?.InterfaceCategory != null)
        {
            int index = Array.FindIndex(
                interfaceElements,
                fields => changes.Any(change => fields.Any(field => SameField(field, change.Field)))
            );
            if (index >= 0)
                interfaceElementIndex = index;
        }
        ArtworkPlacementSubmitted?.Invoke(changes);
    }

    /// <summary>
    /// Displays the full default-scenario main menu and presents the editable settings for its slots.
    /// </summary>
    private void RenderMainMenu()
    {
        ClearInterfaceLayerFields();
        previewPane.SetActive(false);
        var factions = ContentEditorMainMenuSettings.GetLaunchFactions(project);
        string layoutName = nameof(ContentPackDefinition.MainMenuLayout);
        XElement layout = selectedRecord.Element.Element(layoutName) ?? new XElement(layoutName);
        ContentEditorArtworkPlacement[] placements = ContentEditorMainMenuSettings.GetPlacements(
            selectedRecord,
            layout,
            mainMenuPreviewTemplate.LaunchControls
        );
        string[] addresses = factions.Select(faction => faction.Model?.Value).ToArray();
        IReadOnlyList<MainMenuArtwork.Control> controls = mainMenuPreviewTemplate.EditableControls;
        var controlFields = controls
            .Select(control =>
                ContentEditorMainMenuSettings.GetControlFields(selectedRecord, layout, control)
            )
            .ToArray();
        ContentPackEditorField[] media = factions
            .Select(faction => faction.Model)
            .Concat(
                Enumerable.Repeat<ContentPackEditorField>(null, placements.Length - factions.Length)
            )
            .Concat(controlFields.Select(fields => fields.Media))
            .Concat(
                controlFields
                    .Where(fields => fields.Selection != null)
                    .Select(fields => fields.Selection)
            )
            .ToArray();
        string[] mediaAddresses = media
            .Concat(controlFields.Select(fields => fields.Animation))
            .Concat(controlFields.Select(fields => fields.Pressed))
            .Select(asset => asset?.Value)
            .ToArray();
        int width = Mathf.Max(1, Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportWidth - 8));
        int label = 0;
        int top = 4;
        if (factions.Length > 0)
        {
            if (mainMenuPreview?.Matches(assets, mediaAddresses) != true)
            {
                ClearMainMenuPreview();
                mainMenuPreview = Instantiate(
                    mainMenuPreviewTemplate,
                    fieldScroll.ScrollArea.ContentRoot
                );
                mainMenuPreview.PlacementChanged += MoveWindowArtwork;
                mainMenuPreview.ArtworkReady += RefreshInterfaceArtworkThumbnails;
                mainMenuPreview.gameObject.SetActive(true);
                MainMenuLayout overrides = new()
                {
                    Controls = controls
                        .Select(
                            (control, index) =>
                                new MainMenuControlLayout
                                {
                                    ID = control.ID,
                                    ImagePath = control.CanReplaceImage
                                        ? controlFields[index].Media.Value
                                        : null,
                                    AnimationImagePath = controlFields[index].Animation?.Value,
                                    PressedImagePath = controlFields[index].Pressed?.Value,
                                    ModelPath =
                                        control.Model != null
                                            ? controlFields[index].Media.Value
                                            : null,
                                    SelectionImagePath = controlFields[index].Selection?.Value,
                                }
                        )
                        .ToList(),
                };
                mainMenuPreview.Initialize(assets, addresses, overrides, mediaAddresses);
            }
            top = PlaceScreenArtworkPreview(mainMenuPreview, top, width, ref label);
            mainMenuPreview.Render(
                placements
                    .Concat(controlFields.Select(fields => fields.Placement))
                    .Concat(
                        controlFields
                            .Where(fields => fields.SelectionPlacement != null)
                            .Select(fields => fields.SelectionPlacement)
                    )
                    .ToArray(),
                media,
                OpenWindowArtwork
            );
            ApplyInterfaceLayerOverrides(mainMenuPreview.gameObject);
        }

        List<InterfaceArtworkRow> rows = new();
        for (int slot = 0; slot < factions.Length; slot++)
        {
            (string name, ContentPackEditorField model) = factions[slot];
            if (model == null)
                continue;
            rows.Add(
                new(
                    $"{name} medallion",
                    model,
                    mainMenuPreview.GetMedallionImage(slot),
                    $"{name} medallion",
                    layerTarget: mainMenuPreview.LaunchControls[slot]
                )
            );
        }
        for (int index = 0; index < controls.Count; index++)
        {
            ContentPackEditorField art = controlFields[index].Media;
            ContentPackEditorField animation = controlFields[index].Animation;
            ContentPackEditorField pressed = controlFields[index].Pressed;
            ContentPackEditorField selection = controlFields[index].Selection;
            MainMenuArtwork.Control control =
                mainMenuPreview?.EditableControls[index] ?? controls[index];
            string[] sections = { control.Caption };
            if (art != null)
                rows.Add(
                    new(
                        art.Caption,
                        art,
                        control.Graphic,
                        control.ArtworkName,
                        sections: sections,
                        builtInAddress: control.Model?.Address,
                        layerTarget: control.Target
                    )
                );
            else if (art == null && animation == null && pressed == null && selection == null)
                rows.Add(new InterfaceArtworkRow(control.Caption, layerTarget: control.Target));
            if (animation != null && pressed != null)
            {
                var lever = MainMenuExitPresentation.GetArtworkAddresses(
                    new MainMenuControlLayout
                    {
                        ImagePath = art?.Value,
                        AnimationImagePath = animation.Value,
                        PressedImagePath = pressed.Value,
                    }
                );
                rows.Add(
                    new(
                        animation.Caption,
                        animation,
                        builtInName: lever.Animation == null
                            ? "Static lever"
                            : "Default lever animation (30 frames)",
                        stockTexture: lever.Animation == null
                            ? null
                            : assets.GetTexture(lever.Animation),
                        sections: sections,
                        builtInAddress: lever.Animation
                    )
                );
                rows.Add(
                    new(
                        pressed.Caption,
                        pressed,
                        builtInName: lever.Pressed == null
                            ? "No separate pressed artwork"
                            : "Default pressed lever",
                        stockTexture: lever.Pressed == null
                            ? null
                            : assets.GetTexture(lever.Pressed),
                        sections: sections,
                        builtInAddress: lever.Pressed
                    )
                );
            }
            else if (pressed != null)
            {
                string address = MainMenuArtwork.GetDefaultPressedAddress(control.ID);
                rows.Add(
                    new(
                        pressed.Caption,
                        pressed,
                        builtInName: "Default artwork",
                        stockTexture: assets.GetTexture(address),
                        sections: sections,
                        builtInAddress: address
                    )
                );
            }
            if (selection != null)
                rows.Add(
                    new(
                        selection.Caption,
                        selection,
                        control.Selection,
                        control.SelectionName,
                        sections: sections
                    )
                );
        }
        PlaceScreenArtworkRows(rows, top, width, ref label);
    }

    /// <summary>
    /// Registers a thumbnail that tracks the artwork shown in the running menu preview.
    /// </summary>
    /// <param name="asset">The authored asset field.</param>
    /// <param name="source">The menu graphic supplying texture and crop.</param>
    /// <param name="bounds">The thumbnail space in form coordinates.</param>
    /// <param name="imageIndex">The next pooled thumbnail.</param>
    private void PlaceLiveArtworkThumbnail(
        ContentPackEditorField asset,
        Graphic source,
        Rect bounds,
        ref int imageIndex
    )
    {
        RawImage thumbnail = GetArtworkPreviewImage(ref imageIndex, asset.Caption);
        interfaceArtworkThumbnails.Add((thumbnail, source, bounds));
        ContentEditorArtworkEditTarget editTarget =
            thumbnail.GetComponent<ContentEditorArtworkEditTarget>()
            ?? thumbnail.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
        editTarget.Bind(asset, field => ImportRequested?.Invoke(field), default);
        if (asset.MediaType == ContentPackEditorMediaType.Image)
            BindImageDropTarget(thumbnail, asset);
    }

    /// <summary>
    /// Copies loaded artwork and atlas crop coordinates into the existing inline thumbnails.
    /// </summary>
    private void RefreshInterfaceArtworkThumbnails()
    {
        foreach ((RawImage thumbnail, Graphic source, Rect bounds) in interfaceArtworkThumbnails)
        {
            Texture texture = source.mainTexture;
            Rect uv = source is RawImage raw ? raw.uvRect : new Rect(0f, 0f, 1f, 1f);
            if (source is Image image && image.sprite != null)
            {
                Rect pixels = image.sprite.rect;
                uv = new Rect(
                    pixels.x / texture.width,
                    pixels.y / texture.height,
                    pixels.width / texture.width,
                    pixels.height / texture.height
                );
            }
            thumbnail.texture = texture;
            thumbnail.uvRect = uv;
            thumbnail.enabled = texture != null && texture != Texture2D.whiteTexture;
            if (!thumbnail.enabled)
                continue;
            Vector2 size = new(texture.width * uv.width, texture.height * uv.height);
            float scale = Mathf.Min(bounds.width / size.x, bounds.height / size.y);
            size *= scale;
            SetFormRect(
                thumbnail.rectTransform,
                bounds.x,
                (int)bounds.y,
                Mathf.RoundToInt(size.x),
                Mathf.RoundToInt(size.y)
            );
        }
    }

    /// <summary>
    /// Releases the active scene when leaving the main-menu workspace.
    /// </summary>
    private void ClearMainMenuPreview()
    {
        if (mainMenuPreview == null)
            return;
        mainMenuPreview.PlacementChanged -= MoveWindowArtwork;
        mainMenuPreview.ArtworkReady -= RefreshInterfaceArtworkThumbnails;
        GameObject scene = mainMenuPreview.gameObject;
        mainMenuPreview = null;
        scene.SetActive(false);
        if (Application.isPlaying)
            Destroy(scene);
        else
            DestroyImmediate(scene);
    }

    /// <summary>
    /// Hides the artwork selector and releases composed-preview project references.
    /// </summary>
    private void ClearArtworkViewControls()
    {
        foreach (Button button in officerStatusApplyButtons.Values)
        {
            button.onClick.RemoveAllListeners();
            button.gameObject.SetActive(false);
        }
        if (gameplayLayersButton != null)
        {
            gameplayLayersButton.onClick.RemoveAllListeners();
            gameplayLayersButton.gameObject.SetActive(false);
        }
        if (illustrationBackgroundToggle != null)
            illustrationBackgroundToggle.gameObject.SetActive(false);
        inspectorActionCount = 0;
        foreach (Button button in inspectorActionButtons)
        {
            button.onClick.RemoveAllListeners();
            button.gameObject.SetActive(false);
        }
        artworkFieldTops.Clear();
        interfaceArtworkThumbnails.Clear();
        if (screenPlaybackButton != null)
            screenPlaybackButton.gameObject.SetActive(false);
        artworkViewSelector.gameObject.SetActive(false);
        interfaceScopeGroup.gameObject.SetActive(false);
        interfaceScopeSelector.gameObject.SetActive(false);
        interfaceWorkspace.gameObject.SetActive(false);
        interfaceOpenButton.gameObject.SetActive(false);
        interfaceSharedHeaderButton.gameObject.SetActive(false);
        ArtworkViewOptions = Array.Empty<string>();
        artworkSectorPreview.Clear();
        RawImage backdrop = artworkSectorPreview.GetComponent<RawImage>();
        backdrop.texture = null;
        backdrop.uvRect = new Rect(0, 0, 1, 1);
        artworkSectorPreview.gameObject.SetActive(false);
        artworkWindowPreview.Clear();
        artworkDisabledWindowPreview.Clear();
    }

    /// <summary>
    /// Presents related definitions as one page with faction artwork alongside their editable fields.
    /// </summary>
    private void RenderCombinedPage()
    {
        previewPane.SetActive(false);
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float width = InspectorContentWidth(panelWidth);
        const int left = _inspectorPadding;
        int y = 0,
            fieldIndex = 0,
            headingIndex = 0,
            imageIndex = 0;
        bool factionPage = selectedPage.Key.StartsWith("factions/", StringComparison.Ordinal);
        bool factionIdentity = factionPage && section == "General";
        bool collection = factionPage && section == "Ship names";
        if (collection)
        {
            collectionItems = selectedPage
                .Fields.Select(field =>
                    field
                        .XmlElement.AncestorsAndSelf()
                        .FirstOrDefault(element => element.Name.LocalName == "NamePool")
                )
                .Where(item => item != null)
                .Distinct()
                .ToArray();
            if (!collectionItems.Contains(selectedCollection))
                selectedCollection = collectionItems.FirstOrDefault();
            addMessageButton.gameObject.SetActive(true);
            addMessageButton.GetComponentInChildren<TMP_Text>().text = "Add ship name pool";
            addMessageButton.gameObject.name = "AddShipNamePool";
            y = _inspectorPadding;
            y += PlaceLabel("Ship name pools", headingIndex++, left + 4, y, width - 8, true);
            const int addWidth = 180;
            bool inline = collectionItems.Length > 0 && width >= 400;
            int poolWidth = Mathf.Min(
                360,
                Mathf.FloorToInt(width - 8) - (inline ? addWidth + 8 : 0)
            );
            int addX = left + 4 + (inline ? poolWidth + 8 : 0);
            int addY = y + (!inline && collectionItems.Length > 0 ? 42 : 0);
            UILayout.SetSourceRect(
                (RectTransform)addMessageButton.transform,
                addX,
                addY,
                addWidth,
                34
            );
            if (collectionItems.Length > 0)
            {
                collectionDropdown.gameObject.SetActive(true);
                collectionDropdown.ClearOptions();
                collectionDropdown.AddOptions(
                    collectionItems
                        .Select(item => "Pool " + item.Element("NamePoolID")?.Value)
                        .ToList()
                );
                collectionDropdown.SetValueWithoutNotify(
                    Array.IndexOf(collectionItems, selectedCollection)
                );
                collectionDropdown.RefreshShownValue();
                UILayout.SetSourceRect(
                    (RectTransform)collectionDropdown.transform,
                    left + 4,
                    y,
                    poolWidth,
                    34
                );
                y = addY + 46;
            }
            else
            {
                y += 44;
                y += PlaceLabel(
                    "No ship name pools. Add one to get started.",
                    headingIndex++,
                    left + 4,
                    y,
                    width - 8,
                    false
                );
                y = CompleteInspectorSection(0, panelWidth, y);
            }
        }
        foreach (
            IGrouping<ContentPackEditorRecord, ContentPackEditorField> group in selectedPage
                .Fields.Where(field =>
                    (selectedPage.MissionID == null || field.Record.Kind != "GameConfig")
                    && (
                        !collection
                        || field.XmlElement.AncestorsAndSelf().Contains(selectedCollection)
                    )
                    && (
                        !factionPage
                        || ContentEditorContentSections.FactionSection(field) == section
                    )
                )
                .GroupBy(field =>
                    factionIdentity && field.Record.Kind == "Faction"
                        ? selectedPage.Record
                        : field.Record
                )
        )
        {
            ContentPackEditorRecord record = group.Key;
            if (factionIdentity && record.Kind == "Faction")
            {
                y = PlaceInspectorFields(
                    group,
                    panelWidth,
                    y,
                    ref fieldIndex,
                    ref headingIndex,
                    identityArtworkWidth: 144
                );
                continue;
            }
            int start = collection ? 0 : y;
            if (!collection)
                y += _inspectorPadding;
            bool article = record.Kind == "EncyclopediaEntry";
            string title =
                article
                    ? (selectedPage.MissionID == null ? record.Name : record.Catalog.Faction)
                        + " encyclopedia"
                : record.Kind == "GameConfig" ? "Mission rules"
                : record.Kind == "FactionTheme" && selectedPage.MissionID != null
                    ? FactionThemes.IsNeutral(record.Element.Element("FactionInstanceID")?.Value)
                            ? "Default artwork"
                        : record.Catalog.Faction + " artwork"
                : record.Kind == "FactionTheme" ? "Theme settings"
                : record.Element.Element("FactionDataPath") != null ? "Content files"
                : section;
            if (article || record.Kind != "Faction")
                y += PlaceLabel(title, headingIndex++, left + 4, y, width - 8, true) + 8;
            if (article)
            {
                y = PlaceEncyclopediaFields(
                    ContentEditorContentSections
                        .EncyclopediaArticleFields(record)
                        .Where(field =>
                            field.MemberName
                                is not ("TypeID" or "Category" or "VisibleFactionInstanceID")
                        )
                        .ToArray(),
                    y,
                    width,
                    ref fieldIndex,
                    ref headingIndex,
                    ref imageIndex,
                    left
                );
                y = CompleteInspectorSection(start, panelWidth, y);
                continue;
            }
            IReadOnlyDictionary<XElement, string> poolTitles = GetNamePoolTitles(record);
            IReadOnlyList<string> previous = Array.Empty<string>();
            foreach (ContentPackEditorField field in group)
            {
                IReadOnlyList<string> sections = collection
                    ? Array.Empty<string>()
                    : field.SectionPath;
                if (record.Kind == "FactionTheme")
                    sections = Array.Empty<string>();
                if (factionPage && field.Group is "ShipNamePools" or "Messages")
                    sections = sections.Skip(1).ToArray();
                XElement pool = field
                    .XmlElement.AncestorsAndSelf()
                    .FirstOrDefault(element => element.Name.LocalName == "NamePool");
                if (pool != null && poolTitles.TryGetValue(pool, out string poolTitle))
                    sections = sections
                        .Select(part =>
                            part == "Pool " + pool.Element("NamePoolID")?.Value ? poolTitle : part
                        )
                        .ToArray();
                if (
                    record.Kind == "GameConfig"
                    && ContentPackEditorFieldMetadata.MissionFor(field) == null
                )
                    sections = new[] { "Shared mission rules" }.Concat(sections).ToArray();
                y = Mathf.CeilToInt(
                    PlaceSections(sections, previous, ref headingIndex, left + 4, y, width - 8)
                );
                previous = sections;
                bool stacked = field.IsMultiline || field.IsList || field.IsMedia || width < 480;
                if (stacked)
                    y += PlaceLabel(
                        field.Caption,
                        headingIndex++,
                        left + 4,
                        y,
                        width - 8,
                        false,
                        field.HelpText
                    );
                if (
                    section is "Artwork" or "Default backgrounds"
                    || record.Kind == nameof(FactionTheme)
                        && field.MediaType == ContentPackEditorMediaType.Image
                )
                    y = PlaceArtworkImagePreview(
                        field,
                        left + 4,
                        y,
                        width,
                        440,
                        180,
                        ref imageIndex,
                        ref headingIndex
                    );
                y += PlaceField(
                    field,
                    fieldIndex++,
                    left,
                    y,
                    width,
                    stacked ? 0 : Mathf.Min(_captionWidth, width * 0.45f)
                );
            }
            y = CompleteInspectorSection(start, panelWidth, y);
            if (collection)
            {
                int assignments = PlaceShipNameAssignment(
                    record,
                    y + _inspectorPadding,
                    width,
                    ref fieldIndex,
                    ref headingIndex
                );
                if (assignments > y + _inspectorPadding)
                    y = CompleteInspectorSection(y, panelWidth, assignments);
            }
        }
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Selects a ship design and edits its assigned naming pool in the faction inspector.
    /// </summary>
    /// <param name="faction">The faction that owns the visible pools.</param>
    /// <param name="y">The next vertical position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fieldIndex">The next pooled editor field.</param>
    /// <param name="headingIndex">The next pooled label.</param>
    /// <returns>The next vertical position below the assignment controls.</returns>
    private int PlaceShipNameAssignment(
        ContentPackEditorRecord faction,
        int y,
        float width,
        ref int fieldIndex,
        ref int headingIndex
    )
    {
        shipNameDesigns = GetNamePoolDesigns(faction)
            .OrderBy(ship => ship.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (shipNameDesigns.Length == 0)
            return y;

        int index = Array.FindIndex(shipNameDesigns, ship => ship.ID == selectedShipNameDesignID);
        if (index < 0)
        {
            string poolID = (string)selectedCollection.Element("NamePoolID");
            index = Math.Max(
                0,
                Array.FindIndex(
                    shipNameDesigns,
                    ship => (string)ship.Element.Element("ShipNamePoolID") == poolID
                )
            );
        }
        ContentPackEditorRecord design = shipNameDesigns[index];
        selectedShipNameDesignID = design.ID;

        const int left = _inspectorPadding + 4;
        y += PlaceLabel("Ship assignments", headingIndex++, left, y, width - 8, true) + 8;
        const int gap = 16;
        bool split = width >= 620;
        int column = Mathf.FloorToInt(split ? Mathf.Min(440, (width - gap - 8) * 0.5f) : width - 8);
        int caption = PlaceLabel("Ship design", headingIndex++, left, y, column, false);
        UILayout.SetSourceRect(
            (RectTransform)shipDesignDropdown.transform,
            left,
            y + caption + 4,
            column,
            32
        );
        shipDesignDropdown.ClearOptions();
        shipDesignDropdown.AddOptions(shipNameDesigns.Select(ship => ship.Name).ToList());
        shipDesignDropdown.SetValueWithoutNotify(index);
        shipDesignDropdown.RefreshShownValue();
        shipDesignDropdown.gameObject.SetActive(true);

        int poolX = split ? left + column + gap : left;
        int poolY = split ? y : y + caption + 46;
        ContentPackEditorField assignment = design.GetField("ShipNamePoolID");
        poolY += PlaceLabel(
            "Name pool",
            headingIndex++,
            poolX,
            poolY,
            column,
            false,
            assignment.HelpText
        );
        Dictionary<string, string> poolChoices = new(StringComparer.Ordinal)
        {
            [string.Empty] = "None",
        };
        foreach (XElement pool in collectionItems)
            if ((string)pool.Element("NamePoolID") is { Length: > 0 } id)
                poolChoices[id] = "Pool " + id;
        return poolY
            + PlaceField(
                assignment,
                fieldIndex++,
                poolX - 4,
                poolY,
                column + 8,
                0,
                referenceLabels: poolChoices
            );
    }

    /// <summary>
    /// Binds the inline assignment field to the selected ship design.
    /// </summary>
    /// <param name="index">The ship selected in the assignment controls.</param>
    private void SelectShipNameDesign(int index)
    {
        if (!Commit())
        {
            shipDesignDropdown.SetValueWithoutNotify(
                Array.FindIndex(shipNameDesigns, ship => ship.ID == selectedShipNameDesignID)
            );
            return;
        }
        selectedShipNameDesignID = shipNameDesigns[index].ID;
        RenderFields(true);
    }

    /// <summary>
    /// Lists the ship designs eligible to use naming pools from this faction.
    /// </summary>
    /// <param name="faction">The faction that supplies the names.</param>
    /// <returns>The designs available to this faction.</returns>
    private IEnumerable<ContentPackEditorRecord> GetNamePoolDesigns(ContentPackEditorRecord faction)
    {
        string owner = (string)faction.Element.Element("InstanceID");
        return catalogs
            .Where(catalog => catalog.Name == "Capital ships")
            .SelectMany(catalog => catalog.Records)
            .Where(ship =>
            {
                XElement manufacturing = ship.Element.Element("ManufacturingFactionInstanceIDs");
                return manufacturing?.HasElements != true
                    || manufacturing.Elements().Any(id => id.Value == owner);
            });
    }

    /// <summary>
    /// Explains each authored ship-name pool using its current ship designs and fallbacks.
    /// </summary>
    /// <param name="record">The faction whose pools are being edited.</param>
    /// <returns>The usage captions keyed by their exact collection entries.</returns>
    private IReadOnlyDictionary<XElement, string> GetNamePoolTitles(ContentPackEditorRecord record)
    {
        XElement[] pools =
            record.Element.Element("ShipNamePools")?.Elements().ToArray()
            ?? Array.Empty<XElement>();
        ContentPackEditorRecord[] ships =
            pools.Length == 0
                ? Array.Empty<ContentPackEditorRecord>()
                : GetNamePoolDesigns(record).ToArray();
        return pools.ToDictionary(
            pool => pool,
            pool =>
            {
                string id = pool.Element("NamePoolID")?.Value;
                string[] names = ships
                    .Where(ship => ship.Element.Element("ShipNamePoolID")?.Value == id)
                    .Select(ship => ship.Name)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                string[] fallbacks = pools
                    .Where(other => other.Element("FallbackNamePoolID")?.Value == id)
                    .Select(other => other.Element("NamePoolID")?.Value)
                    .Where(value => !string.IsNullOrEmpty(value))
                    .ToArray();
                string usage =
                    names.Length > 0
                        ? $"{names.Length} {(names.Length == 1 ? "ship design" : "ship designs")}"
                    : fallbacks.Length > 0
                        ? "Fallback for "
                            + string.Join(", ", fallbacks.Select(value => "pool " + value))
                    : "No ships assigned";
                return "Pool " + id + ": " + usage;
            }
        );
    }

    /// <summary>
    /// Opens the setup task and collection entries containing a requested field.
    /// </summary>
    /// <param name="field">The nested setting to reveal.</param>
    private void ShowGenerationField(ContentPackEditorField field)
    {
        XElement[] path = field
            .Container.AncestorsAndSelf()
            .TakeWhile(element => element != selectedRecord.Element)
            .Reverse()
            .ToArray();
        var groups = ContentEditorGenerationLayout.Groups(section);
        int task = -1;
        for (int i = 0; i < groups.Count; i++)
        {
            string[] groupPath = groups[i].Path;
            if (
                (task < 0 || groupPath.Length > groups[task].Path.Length)
                && groupPath.SequenceEqual(
                    path.Take(groupPath.Length).Select(element => element.Name.LocalName)
                )
            )
                task = i;
        }
        if (task < 0)
            return;

        string[] selectedPath = groups[task].Path;
        bool changedTask =
            !setupTasks.TryGetValue(section, out int previousTask) || previousTask != task;
        setupTasks[section] = task;
        for (int i = selectedPath.Length - 1; i + 1 < path.Length; i++)
        {
            XElement container = path[i];
            Type item = ContentPackEditorFieldSchema.GetItemType(
                ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, container)
            );
            if (item == null || TypeHelper.IsScalar(item))
                continue;

            ContentPackEditorCollection collection =
                i == selectedPath.Length - 1
                    ? project.GetCollection(selectedRecord, selectedRecord.Element, selectedPath)
                    : project.GetCollection(
                        selectedRecord,
                        container.Parent,
                        container.Name.LocalName
                    );
            int entry = path[i + 1].ElementsBeforeSelf().Count();
            changedTask |=
                !setupEntries.TryGetValue(collection.Key, out int previousEntry)
                || previousEntry != entry;
            setupEntries[collection.Key] = entry;
        }
        if (changedTask)
            RenderFields(true);
    }

    /// <summary>
    /// Groups trait identity and all modifiers using the standard inspector panels.
    /// </summary>
    private void RenderTraitSettings()
    {
        previewPane.SetActive(false);
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int y = 0,
            fieldIndex = 0,
            labelIndex = 0;
        IReadOnlyList<ContentPackEditorField> fields = selectedRecord.GetFields(
            selectedRecord.Element
        );
        y = PlaceInspectorFields(
            fields.Where(field =>
                field.MemberName
                    is nameof(OfficerTraitDefinition.ID)
                        or nameof(OfficerTraitDefinition.DisplayName)
                        or nameof(OfficerTraitDefinition.Description)
                        or nameof(OfficerTraitDefinition.DisplayImagePath)
            ),
            width,
            y,
            ref fieldIndex,
            ref labelIndex,
            identityArtworkWidth: 96
        );
        int modifiersTop = y;
        y += _inspectorPadding;
        y = PlaceTraitModifiers(width, y, ref fieldIndex, ref labelIndex);
        y = CompleteInspectorSection(modifiersTop, width, y);
        for (int index = fieldIndex; index < fieldViews.Count; index++)
            fieldViews[index].Clear();
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Shows every trait modifier in editable rows with the shared field and removal controls.
    /// </summary>
    /// <param name="width">The available inspector width.</param>
    /// <param name="top">The first position within the modifiers panel.</param>
    /// <param name="fieldIndex">The next reusable field.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <returns>The first position below the modifier list.</returns>
    private int PlaceTraitModifiers(float width, int top, ref int fieldIndex, ref int labelIndex)
    {
        ContentPackEditorCollection collection = project.GetCollection(
            selectedRecord,
            selectedRecord.Element,
            "Modifiers"
        );
        float x = _inspectorPadding;
        float innerWidth = Mathf.Min(800, width - _inspectorPadding * 2);
        const int addWidth = 156;
        int y = top;
        int headingHeight = PlaceLabel(
            "Modifiers",
            labelIndex++,
            x + 4,
            y,
            innerWidth - addWidth - 12,
            true
        );
        if (setupUnitButtons.Count == 0)
            setupUnitButtons.Add(
                Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot)
            );
        Button add = setupUnitButtons[0];
        add.GetComponentInChildren<TMP_Text>().text = "Add modifier";
        UILayout.SetSourceRect(
            (RectTransform)add.transform,
            Mathf.RoundToInt(x + 20 + groupLabels[labelIndex - 1].preferredWidth),
            y,
            addWidth,
            32
        );
        add.onClick.AddListener(() =>
        {
            if (Commit())
                CollectionAddRequested?.Invoke(collection, null);
        });
        add.gameObject.SetActive(true);
        y += Mathf.Max(headingHeight, 32) + 12;
        if (collection.Entries.Count == 0)
            return y + PlaceLabel("No modifiers.", labelIndex++, x + 4, y, innerWidth - 8, false);

        const int removeWidth = 36;
        float availableWidth = innerWidth - removeWidth;
        bool hasScopeColumn = collection.Entries.Any(modifier =>
            (string)modifier.Attribute(nameof(OfficerTraitModifier.Stat))
                == nameof(OfficerTraitStat.PersonnelTravelTime)
            || (string)modifier.Attribute(nameof(OfficerTraitModifier.Scope))
                is string authoredScope
                && authoredScope != nameof(OfficerTraitModifierScope.Self)
        );
        float valueWidth = Mathf.Min(112, availableWidth * 0.16f);
        float typeWidth = Mathf.Min(144, availableWidth * 0.22f);
        float scopeWidth = hasScopeColumn ? Mathf.Min(184, availableWidth * 0.3f) : 0;
        float statWidth = availableWidth - valueWidth - typeWidth - scopeWidth;
        float scopeLeft = x + statWidth;
        float typeLeft = scopeLeft + scopeWidth;
        float valueLeft = typeLeft + typeWidth;
        int headerHeight = PlaceLabel(
            "Stat",
            labelIndex++,
            x + 4,
            y,
            statWidth - 8,
            false,
            "Escape chance affects the officer while held prisoner.\n"
                + "Capture evasion chance affects the officer when intercepted.\n"
                + "Officer mission success chance affects the officer's own objective roll.\n"
                + "Mission foil chance affects each defender's check against the main mission team. "
                + "The team's officer modifiers are averaged. Lower is better."
        );
        if (hasScopeColumn)
            headerHeight = Mathf.Max(
                headerHeight,
                PlaceLabel(
                    "Applies to",
                    labelIndex++,
                    scopeLeft + 4,
                    y,
                    scopeWidth - 8,
                    false,
                    "Travel modifiers can affect only this officer or an officer-only travel group."
                )
            );
        headerHeight = Mathf.Max(
            headerHeight,
            PlaceLabel(
                "Change type",
                labelIndex++,
                typeLeft + 4,
                y,
                typeWidth - 8,
                false,
                "Flat changes add percentage points to chances, injury points to healing, "
                    + "points to skills, or ticks to travel. Percentage changes scale the base value."
            )
        );
        headerHeight = Mathf.Max(
            headerHeight,
            PlaceLabel(
                "Value",
                labelIndex++,
                valueLeft + 4,
                y,
                valueWidth - 8,
                false,
                "Use a positive value to increase or a negative value to decrease."
            )
        );
        y += headerHeight + 4;
        for (int index = 0; index < collection.Entries.Count; index++)
        {
            XElement modifier = collection.Entries[index];
            IReadOnlyList<ContentPackEditorField> fields = selectedRecord.GetFields(modifier);
            bool percentage = modifier.Attribute("Percent") != null;
            bool travel =
                (string)modifier.Attribute(nameof(OfficerTraitModifier.Stat))
                == nameof(OfficerTraitStat.PersonnelTravelTime);
            bool showScope =
                travel
                || (string)modifier.Attribute(nameof(OfficerTraitModifier.Scope))
                    is string authoredScope
                    && authoredScope != nameof(OfficerTraitModifierScope.Self);
            int rowHeight = PlaceField(
                fields.Single(field => field.MemberName == "Stat"),
                fieldIndex++,
                x,
                y,
                statWidth,
                0,
                44,
                compact: true
            );
            if (showScope)
            {
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        fields.Single(field => field.MemberName == "Scope"),
                        fieldIndex++,
                        scopeLeft,
                        y,
                        scopeWidth,
                        0,
                        44,
                        compact: true
                    )
                );
            }
            while (traitModifierTypes.Count <= index)
                traitModifierTypes.Add(
                    Instantiate(generationTask, fieldScroll.ScrollArea.ContentRoot)
                );
            TMP_Dropdown type = traitModifierTypes[index];
            type.name = "ModifierType";
            type.onValueChanged.RemoveAllListeners();
            type.ClearOptions();
            type.AddOptions(new List<string> { "Flat", "Percentage" });
            type.SetValueWithoutNotify(percentage ? 1 : 0);
            UILayout.SetSourceRect(
                (RectTransform)type.transform,
                Mathf.RoundToInt(typeLeft + 4),
                y + 4,
                Mathf.RoundToInt(typeWidth - 8),
                32
            );
            type.onValueChanged.AddListener(value =>
            {
                if (Commit())
                    TraitModifierTypeRequested?.Invoke(selectedRecord, modifier, value == 1);
                else
                    type.SetValueWithoutNotify(percentage ? 1 : 0);
            });
            type.gameObject.SetActive(true);
            rowHeight = Mathf.Max(
                rowHeight,
                PlaceField(
                    fields.Single(field => field.MemberName == (percentage ? "Percent" : "Amount")),
                    fieldIndex++,
                    valueLeft,
                    y,
                    valueWidth,
                    0,
                    44,
                    compact: true
                )
            );
            while (removeRowButtons.Count <= index)
                removeRowButtons.Add(
                    Instantiate(removeRowTemplate, fieldScroll.ScrollArea.ContentRoot)
                );
            Button remove = removeRowButtons[index];
            remove
                .GetComponent<HelpTooltipView>()
                .Configure("Remove this modifier. Undo restores it.");
            remove.onClick.RemoveAllListeners();
            int entryIndex = index;
            remove.onClick.AddListener(() =>
            {
                if (Commit())
                    CollectionRemoveRequested?.Invoke(collection, entryIndex);
            });
            SetFormRect(
                (RectTransform)remove.transform,
                Mathf.RoundToInt(x + innerWidth - removeWidth),
                y + 4,
                removeWidth,
                32
            );
            remove.gameObject.SetActive(true);
            y += rowHeight;
        }
        return y;
    }

    /// <summary>
    /// Presents one generation task using the shared compact configuration rows.
    /// </summary>
    private void RenderGenerationSettings()
    {
        previewPane.SetActive(false);
        var groups = ContentEditorGenerationLayout.Groups(section);
        int task = Mathf.Clamp(
            setupTasks.TryGetValue(section, out int selected) ? selected : 0,
            0,
            groups.Count - 1
        );
        setupTasks[section] = task;
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        float width = InspectorContentWidth(panelWidth);
        int y = _inspectorPadding,
            fieldIndex = 0,
            labelIndex = 0,
            collectionIndex = 0,
            unitIndex = 0;
        if (groups.Count > 1)
        {
            generationTask.ClearOptions();
            generationTask.AddOptions(groups.Select(group => group.Caption).ToList());
            generationTask.SetValueWithoutNotify(task);
            generationTask.RefreshShownValue();
            UILayout.SetSourceRect(
                (RectTransform)generationTask.transform,
                _inspectorPadding + 4,
                y,
                Mathf.RoundToInt(width - 8),
                34
            );
            generationTask.gameObject.SetActive(true);
            y += 50;
        }
        string[] path = groups[task].Path;
        XElement owner = selectedRecord.Element;
        foreach (string member in path.Take(path.Length - 1))
            owner = owner?.Element(member);
        string memberName = path.Last();
        Type ownerType =
            owner == selectedRecord.Element ? ContentPackEditorFieldSchema.GetRecordType(owner)
            : owner == null ? null
            : ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, owner);
        Type memberType =
            ownerType == null ? null : SerializationMetadata.GetElementType(ownerType, memberName);
        if (
            memberType != null
            && ContentPackEditorFieldSchema.GetItemType(memberType) is Type item
            && !TypeHelper.IsScalar(item)
        )
            RenderSetupCollection(
                project.GetCollection(selectedRecord, selectedRecord.Element, path),
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
        else if (owner?.Element(memberName) is XElement scope)
            RenderSetupObject(
                scope,
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
        fieldScroll.SetContentHeight(CompleteInspectorSection(0, panelWidth, y), !reflowingFields);
    }

    /// <summary>
    /// Displays one selected object while keeping each child collection independently editable.
    /// </summary>
    /// <param name="owner">The selected setup entry.</param>
    /// <param name="width">Available form width.</param>
    /// <param name="y">Next vertical position.</param>
    /// <param name="fieldIndex">Next field slot.</param>
    /// <param name="labelIndex">Next heading slot.</param>
    /// <param name="collectionIndex">Next collection control slot.</param>
    /// <param name="unitIndex">Next unit-picker slot.</param>
    private void RenderSetupObject(
        XElement owner,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex,
        ref int collectionIndex,
        ref int unitIndex
    )
    {
        var collections = ContentEditorGenerationLayout.Collections(project, selectedRecord, owner);
        var fields = selectedRecord
            .GetFields(owner)
            .Where(field =>
                !collections.Any(collection =>
                    field.XmlElement.AncestorsAndSelf().Contains(collection.Element)
                )
            )
            .ToList();
        HashSet<XElement> ranges = new();
        ContentPackEditorField[] previousTerms = Array.Empty<ContentPackEditorField>();
        foreach (var field in fields)
        {
            XElement parent = field.XmlElement.Parent;
            Type type =
                parent == null
                    ? null
                    : ContentPackEditorFieldSchema.GetValueType(selectedRecord.Element, parent);
            if (
                type == typeof(DiceFormula)
                || type == typeof(SupportFormula)
                || type == typeof(PlanetSizeProfile)
            )
            {
                if (!ranges.Add(parent))
                    continue;
                ContentPackEditorField[] terms = fields
                    .Where(term => term.XmlElement.Parent == parent)
                    .ToArray();
                bool showHeaders = !terms
                    .Select(term => (term.MemberName, term.HelpText))
                    .SequenceEqual(previousTerms.Select(term => (term.MemberName, term.HelpText)));
                previousTerms = terms;
                y += RenderRange(
                    terms,
                    parent.Name.LocalName == "NumStartingOfficers"
                        ? "Starting officer count"
                        : ContentPackEditorField.FormatName(parent.Name.LocalName),
                    _inspectorPadding,
                    y,
                    width,
                    ref fieldIndex,
                    ref labelIndex,
                    showHeaders
                );
            }
            else
            {
                previousTerms = Array.Empty<ContentPackEditorField>();
                y += PlaceField(
                    field,
                    fieldIndex++,
                    _inspectorPadding,
                    y,
                    width,
                    Mathf.Min(_captionWidth, width * 0.45f)
                );
            }
        }
        foreach (var collection in collections)
            RenderSetupCollection(
                collection,
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
    }

    /// <summary>
    /// Shows collection selection and explicit creation, including quantity selection for starting units.
    /// </summary>
    /// <param name="collection">The authored collection.</param>
    /// <param name="width">Available form width.</param>
    /// <param name="y">Next vertical position.</param>
    /// <param name="fieldIndex">Next field slot.</param>
    /// <param name="labelIndex">Next heading slot.</param>
    /// <param name="collectionIndex">Next collection slot.</param>
    /// <param name="unitIndex">Next unit-picker slot.</param>
    private void RenderSetupCollection(
        ContentPackEditorCollection collection,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex,
        ref int collectionIndex,
        ref int unitIndex
    )
    {
        if (collection.ItemType == typeof(UnitEntry))
        {
            string title = collection.Name == "Cargo" ? "Cargo" : "Units";
            y += PlaceLabel(title, labelIndex++, _inspectorPadding + 4, y + 8, width - 8, true) + 8;
            while (setupUnitButtons.Count <= unitIndex)
                setupUnitButtons.Add(
                    Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot)
                );
            Button button = setupUnitButtons[unitIndex++];
            button.GetComponentInChildren<TMP_Text>().text = "Choose units and quantities...";
            UILayout.SetSourceRect(
                (RectTransform)button.transform,
                _inspectorPadding + 4,
                y,
                Mathf.RoundToInt(Mathf.Min(280, width - 8)),
                34
            );
            button.onClick.AddListener(() =>
            {
                if (Commit())
                    UnitSelectionRequested?.Invoke(collection);
            });
            button.gameObject.SetActive(true);
            y += 44;
            var options = project.GetCollectionUnitOptions(collection);
            string summary = string.Join(
                "\n",
                collection.Entries.Select(entry =>
                    (entry.Element("Count")?.Value ?? "0")
                    + " x "
                    + (
                        options.TryGetValue(
                            entry.Element("TypeID")?.Value ?? string.Empty,
                            out string name
                        )
                            ? name
                            : "Missing: " + entry.Element("TypeID")?.Value
                    )
                )
            );
            if (summary.Length > 0)
                y +=
                    PlaceLabel(summary, labelIndex++, _inspectorPadding + 4, y, width - 8, false)
                    + 12;
            return;
        }
        int index = Mathf.Clamp(
            setupEntries.TryGetValue(collection.Key, out int current) ? current : 0,
            0,
            Math.Max(0, collection.Entries.Count - 1)
        );
        setupEntries[collection.Key] = index;
        CollectionEditorView view = PlaceCollectionEditor(
            collectionIndex++,
            y,
            width,
            ContentEditorGenerationLayout.Caption(collection.Name),
            collection
                .Entries.Select(
                    (entry, ordinal) =>
                        ContentEditorGenerationLayout.EntryCaption(project, entry, ordinal)
                )
                .ToArray(),
            index,
            ContentEditorGenerationLayout.AddCaption(collection.Name),
            left: _inspectorPadding,
            canAdd: ContentEditorGenerationFactory.CanCreate(
                collection.ItemType,
                collection.Entries
            )
        );
        view.Selected += value =>
        {
            if (Commit())
            {
                setupEntries[collection.Key] = value;
                Refresh();
            }
            else
                Refresh();
        };
        view.AddRequested += () =>
        {
            if (Commit())
            {
                setupEntries[collection.Key] = collection.Entries.Count;
                CollectionAddRequested?.Invoke(collection, null);
            }
        };
        view.RemoveRequested += () =>
        {
            if (Commit())
                CollectionRemoveRequested?.Invoke(collection, index);
        };
        y += Mathf.CeilToInt(((RectTransform)view.transform).rect.height) + 12;
        if (collection.Entries.Count > 0)
            RenderSetupObject(
                collection.Entries[index],
                width,
                ref y,
                ref fieldIndex,
                ref labelIndex,
                ref collectionIndex,
                ref unitIndex
            );
    }

    /// <summary>
    /// Lays out a reusable collection picker and its optional editing actions.
    /// </summary>
    /// <param name="slot">The reusable picker index.</param>
    /// <param name="top">The control's top position.</param>
    /// <param name="width">The available width.</param>
    /// <param name="title">The picker's visible label.</param>
    /// <param name="options">The selectable captions.</param>
    /// <param name="selected">The active selection index, or minus one.</param>
    /// <param name="addCaption">The action label, or null for a selection-only control.</param>
    /// <param name="left">The left edge.</param>
    /// <param name="compact">Whether to use the compact arrangement.</param>
    /// <param name="emptyCaption">The placeholder for a collection without entries.</param>
    /// <param name="removeCaption">The optional label for the removal action.</param>
    /// <param name="helpText">Optional guidance for the picker.</param>
    /// <param name="canAdd">Whether the creation action is currently available.</param>
    /// <returns>The configured collection picker.</returns>
    private CollectionEditorView PlaceCollectionEditor(
        int slot,
        int top,
        float width,
        string title,
        IReadOnlyList<string> options,
        int selected,
        string addCaption = null,
        float left = 0f,
        bool compact = false,
        string emptyCaption = "No entries",
        string removeCaption = null,
        string helpText = null,
        bool canAdd = true
    )
    {
        while (setupCollections.Count <= slot)
            setupCollections.Add(
                Instantiate(setupCollectionTemplate, fieldScroll.ScrollArea.ContentRoot)
            );
        CollectionEditorView view = setupCollections[slot];
        RectTransform control = (RectTransform)view.transform;
        Rect bounds = PrepareFormRect(control, left, top, width, 1);
        UILayout.SetSourceRect(
            control,
            Mathf.RoundToInt(bounds.x),
            Mathf.RoundToInt(bounds.y),
            Mathf.RoundToInt(bounds.width),
            1
        );
        view.Render(
            title,
            options,
            selected,
            addCaption,
            compact,
            emptyCaption,
            removeCaption,
            helpText,
            canAdd
        );
        return view;
    }

    /// <summary>
    /// Switches the current setup task only after accepting pending form edits.
    /// </summary>
    /// <param name="index">The selected task.</param>
    internal void SelectGenerationTask(int index)
    {
        if (Commit())
            setupTasks[section] = index;
        Refresh();
        PresentationChanged?.Invoke();
    }

    /// <summary>
    /// Refreshes structural edits while retaining the current scroll position.
    /// </summary>
    /// <param name="rebind">Whether to rebuild bindings or keep pending form rows.</param>
    public void Refresh(bool rebind = true)
    {
        ScrollAreaView scroll = fieldScroll.ScrollArea;
        float offset = scroll.ContentRoot.anchoredPosition.y;
        RenderFields(rebind);
        scroll.RevealContentRect(offset, scroll.ViewportHeight);
    }

    /// <summary>
    /// Resets setup navigation when a different project is opened.
    /// </summary>
    public void ResetGenerationSelection()
    {
        setupTasks.Clear();
        setupEntries.Clear();
        componentFilter = ComponentFilter.All;
        componentPanel = ComponentPanel.Banks;
        selectedComponent = null;
        selectedWeaponBank = 0;
    }

    /// <summary>
    /// Releases pooled setup bindings before presenting another page.
    /// </summary>
    private void ClearSetupControls()
    {
        generationTask.gameObject.SetActive(false);
        if (artworkCutsButton != null)
        {
            artworkCutsButton.onClick.RemoveAllListeners();
            artworkCutsButton.gameObject.SetActive(false);
        }
        foreach (TMP_Dropdown type in traitModifierTypes)
        {
            type.onValueChanged.RemoveAllListeners();
            type.gameObject.SetActive(false);
        }
        foreach (var view in setupCollections)
            view.Clear();
        foreach (var button in setupUnitButtons)
        {
            button.onClick.RemoveAllListeners();
            button.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Forwards a named reference selection request to the workspace.
    /// </summary>
    /// <param name="field">The list being edited.</param>
    private void RequestSelection(ContentPackEditorField field)
    {
        if (Commit())
            SelectionRequested?.Invoke(field);
    }

    /// <summary>
    /// Places a generation formula's base and independent random terms together on one readable row.
    /// </summary>
    /// <param name="terms">The formula's authored terms.</param>
    /// <param name="caption">The resource or support value generated by the formula.</param>
    /// <param name="x">The row's left edge.</param>
    /// <param name="y">The row's top edge.</param>
    /// <param name="width">The available width.</param>
    /// <param name="fieldIndex">The next reusable input.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="showHeaders">Whether the column names or their help differ from the previous row.</param>
    /// <returns>The occupied height.</returns>
    private int RenderRange(
        ContentPackEditorField[] terms,
        string caption,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        bool showHeaders
    )
    {
        float captionWidth = Mathf.Min(_captionWidth, width * 0.45f);
        float cellWidth = Mathf.Min(144, (width - captionWidth) / terms.Length);
        int headerHeight = 0;
        for (int i = 0; showHeaders && i < terms.Length; i++)
        {
            ContentPackEditorField term = terms[i];
            float left = x + captionWidth + i * cellWidth;
            string name =
                term.MemberName is "Small" or "Medium" or "Large" ? term.MemberName
                : term.MemberName == "Base" ? "Base"
                : terms.Length == 2 ? "+ random"
                : "+ random " + i;
            headerHeight = Mathf.Max(
                headerHeight,
                PlaceLabel(name, labelIndex++, left + 4, y, cellWidth - 8, false, term.HelpText)
            );
        }
        int captionHeight = PlaceLabel(
            caption,
            labelIndex++,
            x + 4,
            y + headerHeight + 4,
            captionWidth - 12,
            false,
            ContentEditorGenerationLayout.GroupDescription(
                terms.FirstOrDefault()?.XmlElement.Parent?.Name.LocalName ?? string.Empty
            )
        );
        int fieldHeight = 44;
        for (int i = 0; i < terms.Length; i++)
        {
            ContentPackEditorField term = terms[i];
            float left = x + captionWidth + i * cellWidth;
            fieldHeight = Mathf.Max(
                fieldHeight,
                PlaceField(term, fieldIndex++, left, y + headerHeight, cellWidth, 0, 44)
            );
        }
        return Mathf.Max(headerHeight + fieldHeight + 4, captionHeight + headerHeight + 8);
    }

    /// <summary>
    /// Presents only the selected mission's settings and success curve.
    /// </summary>
    private void RenderMissionRules()
    {
        previewPane.SetActive(false);
        ContentPackEditorField[] fields = selectedPage
            .Fields.Where(field => field.Record.Kind == "GameConfig")
            .ToArray();
        RenderRules(fields);
    }

    /// <summary>
    /// Presents a focused rules page with compact properties and numeric lookup tables.
    /// </summary>
    /// <param name="fields">The selected page's rules.</param>
    private void RenderRules(ContentPackEditorField[] fields)
    {
        previewPane.SetActive(false);
        ContentEditorNumericGrid grid = probabilityGrid ??= new(fields, selectedPage?.MissionID);
        float panelWidth = fieldScroll.ScrollArea.ViewportWidth;
        const float left = _inspectorPadding;
        float width = panelWidth - 2 * left;
        int y = 0,
            fieldIndex = 0,
            groupIndex = 0;
        foreach (
            var group in grid.Settings.GroupBy(field =>
                field.XmlElement.Parent?.Parent?.Name == "TickRanges"
                    ? "Timing"
                    : string.Join(
                        " / ",
                        field
                            .SectionPath.Skip(1)
                            .Where(part =>
                                part is not "Value" and not "Game modifier" and not "Mission"
                            )
                    )
            )
        )
        {
            string title = string.IsNullOrEmpty(group.Key) ? "Settings" : group.Key;
            int start = y;
            y += _inspectorPadding;
            RenderSettings(
                title,
                group,
                left,
                Mathf.Min(width, 3 * _fieldColumnWidth),
                ref y,
                ref fieldIndex,
                ref groupIndex
            );
            y = CompleteInspectorSection(start, panelWidth, y);
        }
        if (grid.Columns.Count > 0)
        {
            int start = y;
            float availableWidth = width;
            y += _inspectorPadding;
            string keyCaption = grid.IsProbability ? "Score" : "Threshold";
            // Measure the key with the same weight and size as its rendered heading.
            SetLabelTypography(groupTemplate, true);
            float keyWidth = Mathf.Ceil(groupTemplate.GetPreferredValues(keyCaption).x) + 16;
            float tableWidth = Mathf.Min(availableWidth, keyWidth + 180 * grid.Columns.Count + 42);
            bool sideCurve = grid.IsProbability && availableWidth - tableWidth >= 320;
            width = tableWidth;
            y +=
                PlaceLabel(
                    grid.IsProbability ? "Probability tables" : "Lookup tables",
                    groupIndex++,
                    left + 4,
                    y,
                    width - 8,
                    true
                ) + 8;
            y +=
                PlaceLabel(
                    grid.IsProbability
                        ? "Each score uses the preceding threshold. Blank cells have no entry."
                        : "Values by threshold. Blank cells have no entry.",
                    groupIndex++,
                    left + 4,
                    y,
                    width - 8,
                    false
                ) + 10;
            if (grid.IsProbability && !sideCurve)
                y += RenderCurve(grid, left, y, availableWidth, ref groupIndex) + 12;
            scoreInput.gameObject.SetActive(true);
            addScoreButton.gameObject.SetActive(true);
            SetFormRect((RectTransform)scoreInput.transform, left + 4, y, 110, 32);
            SetFormRect((RectTransform)addScoreButton.transform, left + 124, y, 116, 32);
            y += 44;
            int chartBottom = sideCurve
                ? y
                    + RenderCurve(
                        grid,
                        left + width + 20,
                        y,
                        availableWidth - width - 20,
                        ref groupIndex
                    )
                : 0;
            float scoreWidth = Mathf.Min(keyWidth, width * 0.5f);
            float cellWidth = (width - scoreWidth - 42) / grid.Columns.Count;
            int headerStart = groupIndex;
            int headerHeight = PlaceLabel(
                keyCaption,
                groupIndex++,
                left + 4,
                y,
                scoreWidth - 8,
                true
            );
            for (int column = 0; column < grid.Columns.Count; column++)
                headerHeight = Mathf.Max(
                    headerHeight,
                    PlaceLabel(
                        grid.Columns[column] + (grid.IsProbability ? " (%)" : string.Empty),
                        groupIndex++,
                        left + scoreWidth + column * cellWidth + 4,
                        y,
                        cellWidth - 8,
                        true
                    )
                );
            for (int index = headerStart; index < groupIndex; index++)
            {
                TextMeshProUGUI heading = groupLabels[index];
                heading.alignment = TextAlignmentOptions.Center;
                heading.rectTransform.sizeDelta = new Vector2(
                    heading.rectTransform.sizeDelta.x,
                    headerHeight
                );
            }
            y += headerHeight + 8;
            int rowIndex = 0;
            foreach (int score in grid.Scores)
            {
                ContentEditorColorRole rowRole =
                    rowIndex % 2 == 0
                        ? ContentEditorColorRole.Panel
                        : ContentEditorColorRole.Background;
                PlaceLabel(
                    score.ToString(CultureInfo.InvariantCulture),
                    groupIndex++,
                    left + 4,
                    y + 6,
                    scoreWidth - 8,
                    false
                );
                groupLabels[groupIndex - 1].alignment = TextAlignmentOptions.Center;
                int rowHeight = 44;
                for (int column = 0; column < grid.Columns.Count; column++)
                {
                    ContentPackEditorField field = grid.GetCell(score, column);
                    rowHeight = Mathf.Max(
                        rowHeight,
                        PlaceField(
                            field,
                            fieldIndex++,
                            left + scoreWidth + column * cellWidth,
                            y,
                            cellWidth,
                            0,
                            44
                        )
                    );
                    ContentEditorFieldView cell = fieldViews[fieldIndex - 1];
                    cell.name = "Probability" + column + "Score" + score + "Field";
                    cell.SetBackgroundRole(rowRole);
                    cell.SetCellLayout();
                }
                while (removeRowButtons.Count <= rowIndex)
                    removeRowButtons.Add(
                        Instantiate(removeRowTemplate, fieldScroll.ScrollArea.ContentRoot)
                    );
                Button remove = removeRowButtons[rowIndex];
                remove
                    .GetComponent<HelpTooltipView>()
                    .Configure("Remove this threshold from every column. Undo restores the row.");
                remove.gameObject.SetActive(true);
                remove.onClick.RemoveAllListeners();
                int removedScore = score;
                remove.onClick.AddListener(() =>
                {
                    if (Commit())
                        ClearFieldsRequested?.Invoke(
                            Enumerable
                                .Range(0, grid.Columns.Count)
                                .Select(column => grid.GetCell(removedScore, column))
                                .ToArray()
                        );
                });
                SetFormRect((RectTransform)remove.transform, left + width - 38, y + 6, 34, 32);
                PlaceTableSurface(left, y, width, rowHeight, rowRole);
                y += rowHeight;
                rowIndex++;
            }
            y = Mathf.Max(y, chartBottom);
            y = CompleteInspectorSection(start, panelWidth, y);
        }
        fieldScroll.SetContentHeight(y, !reflowingFields);
    }

    /// <summary>
    /// Arranges scalar rules beside compact inputs and gives text and lists full-width rows.
    /// </summary>
    /// <param name="title">The contextual section heading.</param>
    /// <param name="settings">The existing authored properties.</param>
    /// <param name="left">The left edge of the settings inside the form.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="y">The next available row position.</param>
    /// <param name="fieldIndex">The next reusable input slot.</param>
    /// <param name="labelIndex">The next reusable label slot.</param>
    private void RenderSettings(
        string title,
        IEnumerable<ContentPackEditorField> settings,
        float left,
        float width,
        ref int y,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        ContentPackEditorField[] fields = settings.ToArray();
        if (fields.Length == 0)
            return;
        y += PlaceLabel(title, labelIndex++, left + 4, y, width - 8, true) + 10;
        int columns = Mathf.Clamp(Mathf.FloorToInt(width / 400), 1, 3);
        float columnWidth = Mathf.Min(_fieldColumnWidth, width / columns);
        for (int start = 0; start < fields.Length; )
        {
            if (!fields[start].IsNumber && !fields[start].IsBoolean)
            {
                ContentPackEditorField text = fields[start++];
                y += PlaceLabel(text.Caption, labelIndex++, left + 4, y, width - 8, false);
                y += PlaceField(text, fieldIndex++, left, y, width, 0);
                continue;
            }
            int rowHeight = 44;
            for (int column = 0; column < columns && start < fields.Length; column++)
            {
                ContentPackEditorField field = fields[start];
                if (!field.IsNumber && !field.IsBoolean)
                    break;
                start++;
                string caption = field.Caption;
                if (field.XmlElement.Parent?.Parent?.Name == "TickRanges")
                    caption = field.MemberName == "Base" ? "Base ticks" : "Random additional ticks";
                if (field.Group == "DifficultyModifiers")
                {
                    caption = field.MemberName switch
                    {
                        "MissionSuccessChancePoints" => "Mission success bonus (points)",
                        "MissionFoilChancePoints" => "Mission foil bonus (points)",
                        "MissionExecutionSpeedIncreasePercent" => "Mission speed bonus (%)",
                        _ => field.Caption,
                    };
                }
                float x = left + column * columnWidth;
                const int fieldWidth = 100;
                const int gap = 8;
                float labelLeft = x + 4;
                Vector2Int labelSize = LayoutLabel(
                    caption,
                    labelIndex++,
                    labelLeft,
                    y + 4,
                    columnWidth - 16 - fieldWidth - gap,
                    false,
                    field.HelpText,
                    fitToText: true
                );
                rowHeight = Mathf.Max(rowHeight, labelSize.y + 8);
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        field,
                        fieldIndex++,
                        labelLeft + labelSize.x + gap,
                        y,
                        fieldWidth,
                        0,
                        40
                    )
                );
            }
            y += rowHeight;
        }
    }

    /// <summary>
    /// Presents a unit's identity and its editable sections in reading order.
    /// </summary>
    /// <param name="fields">The typed fields for the unit.</param>
    private void RenderUnitFields(ContentPackEditorField[] fields)
    {
        float width = fieldScroll.ScrollArea.ViewportWidth;
        if (ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord))
            fields = fields.Where(field => field.MemberName is "TypeID" or "DisplayName").ToArray();

        int fieldIndex = 0;
        int labelIndex = 0;
        int height = PlaceInspectorFields(
            fields,
            width,
            0,
            ref fieldIndex,
            ref labelIndex,
            identityArtworkWidth: 200
        );
        fieldScroll.SetContentHeight(height, !reflowingFields);
    }

    /// <summary>
    /// Places inspector headings at the same inset with artwork and fields below them.
    /// </summary>
    /// <param name="fields">The fields on the main inspector page.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="top">The top of the inspector section.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="identityArtworkWidth">The width reserved for identity artwork, when used.</param>
    /// <returns>The position below the complete form.</returns>
    private int PlaceInspectorFields(
        IEnumerable<ContentPackEditorField> fields,
        float width,
        int top,
        ref int fieldIndex,
        ref int labelIndex,
        float identityArtworkWidth = 0
    )
    {
        var sections = fields
            .OrderBy(ContentEditorInspectorLayout.GetOrder)
            .ThenBy(ContentEditorInspectorLayout.GetFieldOrder)
            .GroupBy(ContentPackEditorFieldMetadata.GetInspectorGroup)
            .ToArray();
        // Keep sections in their reading order even as edits change individual row heights.
        const int minimumSectionWidth = 2 * _inspectorPadding + 2 * 368 + _columnGap;
        bool split = sections.Length > 1 && width >= 2 * minimumSectionWidth + _sectionGap;
        float sectionWidth = split ? Mathf.Floor((width - _sectionGap) / 2) : width;
        int rightTop = top;
        for (int index = 0; index < sections.Length; index++)
        {
            var group = sections[index];
            bool right = split && index % 2 != 0;
            float left = right ? sectionWidth + _sectionGap : 0;
            int start = right ? rightTop : top;
            bool identity = group.Key == "Identity";
            float x = left + _inspectorPadding;
            int y = start + _inspectorPadding;
            float innerWidth = InspectorContentWidth(sectionWidth);
            y += PlaceLabel(group.Key, labelIndex++, x + 4, y, innerWidth - 8, true) + 4;
            int contentTop = y;
            float artworkWidth = Mathf.Min(identityArtworkWidth, innerWidth);
            int artworkHeight =
                identity && artworkWidth > 8
                    ? PlaceInspectorIdentityArtwork(
                        artworkWidth,
                        y,
                        group.Any(ContentEditorContentSections.IsIdentityArtworkField)
                    )
                    : 0;
            if (artworkHeight > 0)
            {
                if (innerWidth - artworkWidth >= 340)
                {
                    x += artworkWidth + 16;
                    innerWidth -= artworkWidth + 16;
                }
                else
                    y += artworkHeight + 12;
            }

            float fieldsBottom;
            if (
                group.Key == "Skills"
                && group.Any(field =>
                    field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
                )
            )
                fieldsBottom = PlaceInspectorSkills(
                    group.ToArray(),
                    x,
                    y,
                    innerWidth,
                    ref fieldIndex,
                    ref labelIndex
                );
            else
                fieldsBottom = PlaceInspectorRows(
                    group,
                    x,
                    y,
                    innerWidth,
                    ref fieldIndex,
                    ref labelIndex,
                    identity ? 136 : 248,
                    singleColumn: identity && group.Count() <= 2
                );

            float contentBottom = Mathf.Max(fieldsBottom, contentTop + artworkHeight);
            int bottom = CompleteInspectorSection(
                start,
                sectionWidth,
                Mathf.CeilToInt(contentBottom),
                left
            );
            if (right)
                rightTop = bottom;
            else
                top = bottom;
        }
        return Mathf.Max(top, rightTop);
    }

    /// <summary>
    /// Places the selected record's artwork below its identity heading.
    /// </summary>
    /// <param name="width">The space reserved for the artwork.</param>
    /// <param name="top">The top of the panel body.</param>
    /// <param name="smooth">Whether the identity image uses filtered artwork.</param>
    /// <returns>The occupied artwork height.</returns>
    private int PlaceInspectorIdentityArtwork(float width, int top, bool smooth)
    {
        if (!ContentEditorUnitArtworkLayout.IsHeadquartersIcon(selectedRecord))
            return Mathf.Max(
                0,
                RenderPreview(
                    selectedPage?.ImageAddress ?? selectedRecord.ImageAddress,
                    width,
                    2 * _inspectorRowHeight,
                    top,
                    _inspectorPadding,
                    smooth: smooth
                ) - _previewMargin
            );

        ContentPackEditorField display = selectedRecord.GetField("DisplayImagePath");
        Texture2D icon = ResolveArtworkTexture(display);
        if (icon == null || !TryGetArtworkDimensions(display, out Vector2Int size))
            return 0;
        int imageIndex = 0;
        int iconWidth = Mathf.Min(size.x, Mathf.Max(1, Mathf.FloorToInt(width - 8)));
        int iconHeight = Mathf.CeilToInt((float)iconWidth * size.y / size.x);
        PlaceArtworkComposition(
            "Headquarters",
            _inspectorPadding,
            top,
            iconWidth,
            iconHeight,
            size,
            null,
            icon,
            Array.Empty<Texture2D>(),
            ref imageIndex
        );
        return iconHeight;
    }

    /// <summary>
    /// Fits short controls side by side inside their own section and gives long values a full row.
    /// </summary>
    /// <param name="fields">The related settings.</param>
    /// <param name="x">The left edge of the section content.</param>
    /// <param name="y">The top of the fields.</param>
    /// <param name="width">The width inside the section.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="labelWidth">The preferred width for inline captions.</param>
    /// <param name="sectionDepth">The number of section headings already shown in the panel.</param>
    /// <param name="singleColumn">Whether to keep a short set of fields beside its portrait.</param>
    /// <returns>The position below the fields.</returns>
    private float PlaceInspectorRows(
        IEnumerable<ContentPackEditorField> fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        float labelWidth = 200,
        int sectionDepth = 0,
        bool singleColumn = false
    )
    {
        bool wide = !singleColumn && width >= 680;
        float columnWidth = (width - _columnGap) / 2;
        int column = 0;
        int rowHeight = 0;
        IReadOnlyList<string> previous = Array.Empty<string>();
        foreach (ContentPackEditorField field in fields)
        {
            bool color = field.IsProjectileColor;
            IReadOnlyList<string> sections = field.Group switch
            {
                "Settings"
                or "Ratings"
                or nameof(CapitalShip.MaximumVelocity)
                or nameof(CapitalShip.TurnTimeSeconds) => Array.Empty<string>(),
                _ when sectionDepth == 0 => field.SectionPath,
                _ => field.SectionPath.Skip(sectionDepth).ToArray(),
            };
            bool stacked =
                field.IsMultiline
                || field.IsList
                || field.IsMedia && width - labelWidth < 260
                || (!field.IsBoolean && width < 340);
            bool fullRow = !wide || stacked || color || field.IsMedia;
            if (fullRow || !sections.SequenceEqual(previous))
            {
                y += rowHeight;
                rowHeight = 0;
                column = 0;
            }
            y = PlaceSections(sections, previous, ref labelIndex, x + 4, y, width - 8);
            previous = sections;
            if (color)
            {
                y += PlaceProjectileColor(field, x, y, width);
                continue;
            }
            if (stacked)
                y += PlaceLabel(
                    field.Caption,
                    labelIndex++,
                    x + 4,
                    y,
                    width - 8,
                    false,
                    field.HelpText
                );

            float rowWidth = fullRow ? width : columnWidth;
            int height = PlaceField(
                field,
                fieldIndex++,
                x + column * (columnWidth + _columnGap),
                y,
                rowWidth,
                stacked ? 0 : Mathf.Min(labelWidth, rowWidth * 0.52f),
                stacked ? 0 : _inspectorRowHeight,
                compact: true
            );
            rowHeight = Mathf.Max(rowHeight, height);
            if (fullRow || column == 1)
            {
                y += rowHeight;
                rowHeight = 0;
                column = 0;
            }
            else
                column = 1;
        }
        return y + rowHeight;
    }

    /// <summary>
    /// Keeps ordinary fields in reading distance while allowing the panel to fill the viewport.
    /// </summary>
    /// <param name="width">The complete section width.</param>
    /// <returns>The padded width available for one or two columns of fields.</returns>
    private static float InspectorContentWidth(float width) =>
        Mathf.Clamp(width - 2 * _inspectorPadding, 1, _formWidth);

    /// <summary>
    /// Finishes a section with its bottom padding and the gap before the next section.
    /// </summary>
    /// <param name="top">The section's top edge in the form.</param>
    /// <param name="width">The section width.</param>
    /// <param name="contentBottom">The lower edge of the last field.</param>
    /// <param name="left">The section's left edge within the inspector.</param>
    /// <returns>The top edge of the next section.</returns>
    private int CompleteInspectorSection(int top, float width, int contentBottom, float left = 0)
    {
        int bottom = contentBottom + _inspectorPadding;
        PlaceTableSurface(left, top, width, bottom - top, ContentEditorColorRole.Panel);
        return bottom + _sectionGap;
    }

    /// <summary>
    /// Places a pooled background behind its section's controls or numeric table row.
    /// </summary>
    /// <param name="left">The left edge in form coordinates.</param>
    /// <param name="top">The top edge in form coordinates.</param>
    /// <param name="width">The background width.</param>
    /// <param name="height">The background height.</param>
    /// <param name="role">The theme color used for the background.</param>
    private void PlaceTableSurface(
        float left,
        int top,
        float width,
        int height,
        ContentEditorColorRole role
    )
    {
        if (nextTableSurface == tableRows.Count)
            tableRows.Add(Instantiate(tableRowTemplate, fieldScroll.ScrollArea.ContentRoot));
        RawImage panel = tableRows[nextTableSurface++];
        panel.GetComponent<ContentEditorColorBinding>().SetRole(role);
        UILayout.SetSourceRect(
            panel.rectTransform,
            Mathf.RoundToInt(left),
            top,
            Mathf.FloorToInt(width),
            height
        );
        panel.transform.SetAsFirstSibling();
        panel.gameObject.SetActive(true);
    }

    /// <summary>
    /// Groups mission and research ratings so both tables can be read together.
    /// </summary>
    /// <param name="fields">The skill fields for one unit.</param>
    /// <param name="x">The left edge of the column.</param>
    /// <param name="y">The top of the ratings.</param>
    /// <param name="width">The available column width.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <returns>The position below the ratings.</returns>
    private float PlaceInspectorSkills(
        ContentPackEditorField[] fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex
    )
    {
        if (width < 220)
            return PlaceInspectorRows(fields, x, y, width, ref fieldIndex, ref labelIndex);

        ContentPackEditorField[] research = fields
            .Where(field => field.MemberName.Contains("Research", StringComparison.Ordinal))
            .ToArray();
        if (research.Length == 0 || research.Length == fields.Length)
            return PlaceSkillRows(fields, x, y, width, ref fieldIndex, ref labelIndex);

        ContentPackEditorField[] ratings = fields.Except(research).ToArray();
        bool beside = width >= 680;
        float tableWidth = beside ? (width - _columnGap) / 2 : width;
        float ratingsBottom = PlaceSkillRows(
            ratings,
            x,
            y,
            tableWidth,
            ref fieldIndex,
            ref labelIndex,
            "Mission ratings"
        );
        float researchX = beside ? x + tableWidth + _columnGap : x;
        float researchTop = beside ? y : ratingsBottom + 12;
        return Mathf.Max(
            ratingsBottom,
            PlaceSkillRows(
                research,
                researchX,
                researchTop,
                tableWidth,
                ref fieldIndex,
                ref labelIndex,
                "Research"
            )
        );
    }

    /// <summary>
    /// Keeps each skill's base rating and variance on the same editable row.
    /// </summary>
    /// <param name="fields">The related ratings and their variances.</param>
    /// <param name="x">The left edge of the table.</param>
    /// <param name="y">The top of the ratings.</param>
    /// <param name="width">The available table width.</param>
    /// <param name="fieldIndex">The next pooled field.</param>
    /// <param name="labelIndex">The next pooled label.</param>
    /// <param name="title">The name of the rating group shown beside its column headings.</param>
    /// <returns>The position below the ratings.</returns>
    private float PlaceSkillRows(
        ContentPackEditorField[] fields,
        float x,
        float y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        string title = null
    )
    {
        bool hasVariance = fields.Any(field =>
            field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
        );
        width = Mathf.Min(width, _fieldColumnWidth);
        float inputWidth = Mathf.Clamp((width - 216) / 2, 78, 144);
        float baseX = x + width - (hasVariance ? inputWidth * 2 + 4 : inputWidth);
        float varianceX = x + width - inputWidth;
        int headerHeight = 24;
        if (title != null)
            headerHeight = PlaceLabel(title, labelIndex++, x + 4, y, baseX - x - 12, false);
        PlaceLabel("Base", labelIndex++, baseX + 4, y, inputWidth - 8, false);
        if (hasVariance)
            PlaceLabel("Variance", labelIndex++, varianceX + 4, y, inputWidth - 8, false);
        y += headerHeight;
        foreach (
            ContentPackEditorField field in fields.Where(field =>
                !field.MemberName.EndsWith("Variance", StringComparison.Ordinal)
            )
        )
        {
            int captionHeight = PlaceLabel(
                field.Caption,
                labelIndex++,
                x + 4,
                y + 12,
                Mathf.Max(1, baseX - x - 16),
                false,
                field.HelpText
            );
            int rowHeight = PlaceField(
                field,
                fieldIndex++,
                baseX,
                y,
                inputWidth,
                0,
                40,
                compact: true
            );
            string key =
                field.Group == "Ratings" ? field.Name.Replace(" ", string.Empty) : field.MemberName;
            ContentPackEditorField variance = fields.FirstOrDefault(candidate =>
                candidate.MemberName == key + "Variance"
            );
            if (variance != null)
                rowHeight = Mathf.Max(
                    rowHeight,
                    PlaceField(
                        variance,
                        fieldIndex++,
                        varianceX,
                        y,
                        inputWidth,
                        0,
                        40,
                        compact: true
                    )
                );
            y += Mathf.Max(rowHeight, captionHeight + 12);
        }
        return y;
    }

    /// <summary>
    /// Places a pooled shared field at an explicit content-space position.
    /// </summary>
    /// <param name="field">The authored value.</param>
    /// <param name="index">The reusable field slot.</param>
    /// <param name="x">The horizontal position.</param>
    /// <param name="y">The vertical position.</param>
    /// <param name="width">The available width.</param>
    /// <param name="labelWidth">The space reserved for the caption.</param>
    /// <param name="height">An optional compact height.</param>
    /// <param name="artworkAction">Whether an existing card preview replaces the normal media controls.</param>
    /// <returns>The occupied vertical space.</returns>
    /// <param name="referenceLabels">Optional reference choices scoped to the surrounding editor.</param>
    /// <param name="editArtwork">Opens the gameplay artwork editor when one is available.</param>
    /// <param name="hasEffectArtwork">Whether the associated effect image could be loaded.</param>
    /// <param name="videoPreviewAddress">The effective video address for a cutscene action row.</param>
    /// <param name="showMediaName">Whether the media filename adds context beyond the surrounding preview.</param>
    /// <param name="compact">Whether to use the compact inspector row spacing.</param>
    private int PlaceField(
        ContentPackEditorField field,
        int index,
        float x,
        float y,
        float width,
        float labelWidth,
        int height = 0,
        bool artworkAction = false,
        IReadOnlyDictionary<string, string> referenceLabels = null,
        Action editArtwork = null,
        bool hasEffectArtwork = false,
        string videoPreviewAddress = null,
        bool showMediaName = true,
        bool compact = false
    )
    {
        while (fieldViews.Count <= index)
        {
            ContentEditorFieldView created = Instantiate(
                fieldTemplate,
                fieldScroll.ScrollArea.ContentRoot
            );
            created.Submitted += SubmitField;
            created.TextDraftChanged += PreviewFieldDraft;
            created.ValidationRequested += ValidateField;
            created.SelectionRequested += RequestSelection;
            created.MediaReplacementRequested += RequestMediaReplacement;
            created.AudioClipRemovalRequested += RequestAudioClipRemoval;
            fieldViews.Add(created);
        }
        ContentEditorFieldView view = fieldViews[index];
        if (reflowingFields && !IsBoundTo(view, field))
        {
            int existing = fieldViews.FindIndex(
                index + 1,
                candidate => IsBoundTo(candidate, field)
            );
            if (existing >= 0)
            {
                fieldViews[index] = fieldViews[existing];
                fieldViews[existing] = view;
                view = fieldViews[index];
            }
        }
        view.name = field.Name.Replace(" / ", " ").Replace(" ", string.Empty) + "Field";
        if (
            !reflowingFields
            || !view.gameObject.activeSelf
            || !IsBoundTo(view, field)
            || view.NeedsMediaRefresh
            || (
                view.Field.XmlElement != field.XmlElement
                || view.Field.XmlAttribute != field.XmlAttribute
            )
                && view.Field.Value != field.Value
        )
            view.Render(
                ContentPackEditorProjector.BuildField(project, field, referenceLabels, assets),
                () => HandleFieldChanged(field),
                RequestImport,
                RequestPreview
            );
        else if (view.Field != field)
            view.Rebind(field, () => HandleFieldChanged(field));
        Rect rect = PrepareFormRect((RectTransform)view.transform, x, y, width, height);
        if (videoPreviewAddress != null)
            return view.SetVideoActionLayout(rect, videoPreviewAddress, videoResolutions);
        return artworkAction
            ? view.SetArtworkActionLayout(rect, editArtwork, hasEffectArtwork)
            : view.SetLayout(rect, labelWidth, showMediaName, compact);
    }

    /// <summary>
    /// Retains each draft on its own control when attaching optional members changes field order.
    /// </summary>
    /// <param name="view">The existing pooled control.</param>
    /// <param name="field">The property being laid out.</param>
    /// <returns>Whether the control represents the same authored or pending property.</returns>
    private static bool IsBoundTo(ContentEditorFieldView view, ContentPackEditorField field) =>
        view.gameObject.activeSelf
        && view.Field != null
        && view.Field.MemberName == field.MemberName
        && (
            view.Field.XmlElement == field.XmlElement
            || view.Field.Record.Element == field.Record.Element
                && view.Field.Container == field.Container
                && view.Field.Name == field.Name
        )
        && view.Field.XmlAttributeName == field.XmlAttributeName;

    /// <summary>
    /// Places a pooled heading or skill caption without introducing another boxed panel.
    /// </summary>
    /// <param name="text">The label text.</param>
    /// <param name="index">The reusable label slot.</param>
    /// <param name="x">The horizontal position.</param>
    /// <param name="y">The vertical position.</param>
    /// <param name="width">The label width.</param>
    /// <param name="heading">Whether to use section typography.</param>
    /// <param name="helpText">The optional explanation revealed on hover.</param>
    /// <returns>The complete height required by the wrapped text.</returns>
    private int PlaceLabel(
        string text,
        int index,
        float x,
        float y,
        float width,
        bool heading,
        string helpText = null
    ) => LayoutLabel(text, index, x, y, width, heading, helpText).y;

    /// <summary>
    /// Applies the shared type size and weight before measuring a caption.
    /// </summary>
    /// <param name="label">The caption to measure or display.</param>
    /// <param name="heading">Whether to use section typography.</param>
    private static void SetLabelTypography(TMP_Text label, bool heading)
    {
        label.fontSize = heading ? 17 : 15;
        label.fontStyle = heading ? FontStyles.Bold : FontStyles.Normal;
    }

    /// <summary>
    /// Sizes the caption and its help marker, optionally leaving room for an adjacent control.
    /// </summary>
    /// <param name="text">The caption to display.</param>
    /// <param name="index">The reusable label slot.</param>
    /// <param name="x">The left edge of the label.</param>
    /// <param name="y">The top of the label.</param>
    /// <param name="width">The maximum space for the caption and its help marker.</param>
    /// <param name="heading">Whether to use section typography.</param>
    /// <param name="helpText">The optional explanation revealed on hover.</param>
    /// <param name="fitToText">Whether to shrink the label to the width of its text.</param>
    /// <returns>The space occupied by the caption and its help marker.</returns>
    private Vector2Int LayoutLabel(
        string text,
        int index,
        float x,
        float y,
        float width,
        bool heading,
        string helpText,
        bool fitToText = false
    )
    {
        while (groupLabels.Count <= index)
            groupLabels.Add(Instantiate(groupTemplate, fieldScroll.ScrollArea.ContentRoot));
        TextMeshProUGUI label = groupLabels[index];
        label.text = text;
        HelpTooltipView help = label.GetComponentInChildren<HelpTooltipView>(true);
        help.Configure(helpText, captionFont: label.font);
        bool hasHelp = !string.IsNullOrWhiteSpace(helpText);
        help.gameObject.SetActive(hasHelp);
        RectTransform helpRect = (RectTransform)help.transform;
        int helpSize = Mathf.RoundToInt(helpRect.rect.width);
        int helpWidth = hasHelp ? helpSize + 4 : 0;
        float captionWidth = Mathf.Max(1, width - helpWidth);
        label.raycastTarget = false;
        label.alignment = TextAlignmentOptions.TopLeft;
        SetLabelTypography(label, heading);
        label
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(heading ? ContentEditorColorRole.Accent : ContentEditorColorRole.Text);
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        if (fitToText)
            captionWidth = Mathf.Min(captionWidth, Mathf.Ceil(label.preferredWidth));
        int height = Mathf.Max(
            32,
            Mathf.CeilToInt(label.GetPreferredValues(text, captionWidth, float.PositiveInfinity).y)
                + 2
        );
        SetFormRect(label.rectTransform, x, y, captionWidth, height);
        label.gameObject.SetActive(true);
        if (hasHelp)
            help.PositionBeside(label);
        return new Vector2Int(Mathf.CeilToInt(captionWidth) + helpWidth, height);
    }

    /// <summary>
    /// Shows the changed portion of a field's hierarchy as separate, wrapping section headings.
    /// </summary>
    /// <param name="sections">The current field's containing sections.</param>
    /// <param name="previous">The preceding field's sections.</param>
    /// <param name="labelIndex">The next reusable heading slot.</param>
    /// <param name="x">The left edge of the form.</param>
    /// <param name="y">The next available vertical position.</param>
    /// <param name="width">The available form width.</param>
    /// <returns>The next available position below the new headings.</returns>
    private float PlaceSections(
        IReadOnlyList<string> sections,
        IReadOnlyList<string> previous,
        ref int labelIndex,
        float x,
        float y,
        float width
    )
    {
        int common = 0;
        while (
            common < sections.Count
            && common < previous.Count
            && sections[common] == previous[common]
        )
            common++;
        for (int i = common; i < sections.Count; i++)
        {
            float inset = Mathf.Min(i, 4) * 16;
            y += 12;
            y += PlaceLabel(sections[i], labelIndex++, x + inset, y, width - inset, true) + 8;
        }
        return y;
    }

    /// <summary>
    /// Forwards a field submission without applying it inside the form.
    /// </summary>
    /// <param name="field">The edited member.</param>
    /// <param name="values">The complete proposed values.</param>
    private void SubmitField(ContentPackEditorField field, IReadOnlyList<string> values) =>
        FieldSubmitted?.Invoke(field, values);

    /// <summary>
    /// Forwards explicit validation of an accepted authored value.
    /// </summary>
    /// <param name="field">The member to check.</param>
    private void ValidateField(ContentPackEditorField field) =>
        FieldValidationRequested?.Invoke(field);
}
