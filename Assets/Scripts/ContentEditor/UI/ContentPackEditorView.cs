using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Rebellion.Game;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Identifies the toolkit workspace selected by navigation or a launcher shortcut.
/// </summary>
internal enum ContentEditorPage
{
    Library,
    Browse,
    Projects,
}

/// <summary>
/// Presents category editors, named records, artwork previews, and map authoring.
/// </summary>
public sealed class ContentPackEditorView : MonoBehaviour, ICancelable
{
    [SerializeField]
    private CanvasGroup workbench;

    [SerializeField]
    private ContentEditorWorkbenchLayout workbenchLayout;

    [SerializeField]
    private Button fileButton;

    [SerializeField]
    private Button projectsButton;

    [SerializeField]
    private Button publishButton;

    [SerializeField]
    private TMP_Dropdown editingMode;

    [SerializeField]
    private Button libraryButton;

    [SerializeField]
    private RectTransform navigationIndicator;

    [SerializeField]
    private RectTransform projectHub;

    [SerializeField]
    private ScrollAreaLayout projectsPage;

    [SerializeField]
    private ContentEditorProjectsView projects;

    [SerializeField]
    private TextMeshProUGUI packageStatus;

    [SerializeField]
    private ActionNoticeView packageNotice;

    [SerializeField]
    private GameObject packageProgressTrack;

    [SerializeField]
    private Image packageProgress;

    [SerializeField]
    private Button cancelPackageButton;

    [SerializeField]
    private CanvasGroup projectInteraction;
    private bool editingProject;
    private bool advancedEditing;
    private bool codeNoticeAcknowledged;
    private bool packageOperationActive;

    [SerializeField]
    private TextMeshProUGUI projectLabel;

    [SerializeField]
    private TextMeshProUGUI thunderstoreStatus;

    [SerializeField]
    private Button thunderstoreConnectionButton;

    [SerializeField]
    private ContentEditorThunderstoreConnectionView connection;

    [SerializeField]
    private Button editButton;

    [SerializeField]
    private GameObject projectWorkspace;

    [SerializeField]
    private GameObject welcomePane;

    [SerializeField]
    private Button newPackButton;

    [SerializeField]
    private Button openPackButton;

    [SerializeField]
    private Button viewButton;

    [SerializeField]
    private Button codeButton;

    [SerializeField]
    private Button testButton;

    [SerializeField]
    private MenuBarHeadingView[] menuHeadings;

    [SerializeField]
    private ContentEditorAppearance appearance;

    [SerializeField]
    private TMP_InputField searchInput;

    [SerializeField]
    private Button clearSearchButton;
    private float inspectorTop = 136;

    [SerializeField]
    private ScrollAreaLayout recordScroll;

    [SerializeField]
    private ContentEditorRecordRowView recordTemplate;

    [SerializeField]
    private Button duplicateButton;

    [SerializeField]
    private Button resetSectionButton;

    [SerializeField]
    private Button addUnitButton;

    [SerializeField]
    private Button expandAllButton;

    [SerializeField]
    private Button collapseAllButton;

    [SerializeField]
    private Button deleteButton;

    [SerializeField]
    private TextMeshProUGUI recordTitle;

    [SerializeField]
    private TextMeshProUGUI recordSubtitle;

    [SerializeField]
    private Button propertiesTab;

    [SerializeField]
    private Button artworkTab;

    [SerializeField]
    private Button modelTab;

    [SerializeField]
    private Button componentsTab;

    [SerializeField]
    private RawImage interfaceLinkIcon;

    [SerializeField]
    private Button defaultBackgroundsTab;

    [SerializeField]
    private Button colorsTab;

    [SerializeField]
    private Button audioTab;

    [SerializeField]
    private Button cutscenesTab;

    [SerializeField]
    private Button advancedTab;

    [SerializeField]
    private Button encyclopediaTab;

    [SerializeField]
    private Button rulesTab;

    [SerializeField]
    private Button shipNamesTab;

    [SerializeField]
    private Button factionMessagesTab;

    [SerializeField]
    private Button referenceTab;

    [SerializeField]
    private Button missionsTab;

    [SerializeField]
    private Button[] generationTabs;

    [SerializeField]
    private Button[] _audioTabs;

    [SerializeField]
    private Texture2D checkmark;

    [SerializeField]
    private RectTransform tabRoot;

    [SerializeField]
    private ContentEditorMapView map;

    [SerializeField]
    private ContentEditorFormView form;

    [SerializeField]
    private ContentEditorXmlView xml;

    [SerializeField]
    private ContentEventEditorView eventEditor;

    [SerializeField]
    private ContextMenuView menu;

    [SerializeField]
    private ContentEditorPackDialogView packDialog;

    [SerializeField]
    private ContentEditorPublishingView publishing;

    [SerializeField]
    private ContentEditorModManagerView modManager;

    [SerializeField]
    private Button browseButton;

    [SerializeField]
    private GameObject notice;

    [SerializeField]
    private TextMeshProUGUI noticeText;

    [SerializeField]
    private Button dismissNoticeButton;

    [SerializeField]
    private Button noticeLinkButton;

    [SerializeField]
    private Button validationToggleButton;

    [SerializeField]
    private TextMeshProUGUI validationToggleText;

    [SerializeField]
    private ContentEditorValidationIssueListView validationList;

    [SerializeField]
    private ActionDialogView confirmation;

    [SerializeField]
    private SelectionDialogView selectionDialog;

    internal event Action<ContentPackEditorCollection, XElement> CollectionAddRequested;
    internal event Action<ContentPackEditorCollection, int> CollectionRemoveRequested;
    internal event Action<ContentPackEditorRecord, XElement, bool> TraitModifierTypeRequested;
    internal event Func<
        ContentPackEditorRecord,
        string,
        System.Numerics.Vector3?,
        float,
        XElement
    > ShipComponentAddRequested;
    internal event Action<ContentPackEditorRecord, XElement> ShipComponentRemoveRequested;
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
    internal event Action<
        ContentPackEditorCollection,
        IReadOnlyDictionary<string, int>
    > CollectionQuantitiesSubmitted;

    [SerializeField]
    private ImagePreviewView imagePreview;

    [SerializeField]
    private ContentEditorArtworkWorkspace artworkWorkspace;

    [SerializeField]
    private AudioSource previewAudio;

    private readonly ContentEditorNavigation navigation = new ContentEditorNavigation();
    private readonly ContentEditorInterfaceThumbnails interfaceThumbnails = new();
    private int interfaceThumbnailRevision;
    private bool interfaceThumbnailsPending;
    private SelectableListView<ContentEditorRecordRowView, ContentEditorTreeNode> recordList;
    private IReadOnlyList<ContentPackEditorCatalog> catalogs =
        Array.Empty<ContentPackEditorCatalog>();
    private ContentPackEditorProject project;
    private ContentAssets assets;
    private ContentPackEditorRecord selectedRecord;
    private ContentEditorTreeNode selectedPage;
    private ContentPackEditorRecord mapSector;
    private string section = "General";
    private bool initialized;
    private bool fieldLayoutDirty;
    private bool mapDragging;
    private Button menuAnchor;
    private TextInputHistory textRedoTarget;
    private Action noticeLinkAction;
    private bool noticeIsXmlDraftError;
    private bool navigatingValidationIssue;
    private GameSize previewSize = GameSize.Large;
    private GameDifficulty previewDifficulty = GameDifficulty.Medium;
    private string previewScenario;

    public event Action<
        ContentPackDefinition,
        string,
        string,
        string,
        string,
        bool
    > CreateRequested;
    public event Action OpenRequested;
    public event Action<string> BrowseFolderRequested;
    public event Action<ContentPackEditorField> ImportRequested;
    internal event Action<ContentPackEditorField> MediaReplacementRequested;
    internal event Action<ContentPackEditorField, int> AudioClipRemovalRequested;
    internal event Action<ContentEditorAudioClip, ContentEditorAudioAction> AudioActionRequested;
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
    public event Action SaveRequested;
    public event Action ValidateRequested;
    internal event Action<ContentEditorModRule> ModRuleRequested;
    internal event Action<ContentPackDefinition, bool, bool> ModCompatibilityRequested;

    internal bool CreatesVisualMod => packDialog.VisualsOnly;
    internal bool CreatesUniversalMod => packDialog.AllPacks;
    public event Action<ContentEditorMapLayout> MapLayoutRequested;
    public event Action UndoRequested;
    public event Action RedoRequested;
    public event Action ExportRequested;
    public event Action ConvertToModRequested;
    internal event Action PublishingRequested;
    internal event Action ProjectsRequested;
    internal ContentEditorProjectsView Projects => projects;
    internal bool CanUseProjects => !packageOperationActive;
    internal event Action ThunderstoreConnectionRequested;
    internal ContentEditorThunderstoreConnectionView Connection => connection;
    internal event Action<ContentEditorPage> ModManagerRequested;
    internal event Action CancelPackageOperationRequested;
    internal ContentEditorModManagerView ModManager => modManager;
    internal ContentEditorPublishingView Publishing => publishing;
    public event Action CloseRequested;
    public event Action ExitRequested;
    public event Action<ContentEditorColorMode> ColorModeChanged;
    internal event Action<bool> EditingModeChanged;
    public event Action<float, float> LayoutChanged;
    public event Action<ContentEditorPlayOptions> PlayRequested;

    internal event Action BuildRequested;
    internal event Action CodeNoticeAcknowledged;
    internal event Action CreateCodeRequested;
    internal event Action CleanCodeRequested;
    internal event Action<string, bool> OpenCodeRequested;

    public event Action<ContentPackEditorMediaType, string, Vector2Int?> PreviewRequested;
    public event Action PreviewCancelled;
    internal event Action<ContentPackEditorRecord> DuplicateRequested;
    internal event Action<ContentPackEditorCatalog, string> AddUnitRequested;
    internal event Action<ContentPackEditorCatalog> AddTraitRequested;
    internal event Action<ContentPackEditorCatalog> AddEventRequested;
    internal event Action AddFactionRequested;
    internal event Action<ContentPackEditorCatalog, Vector2Int> AddSectorRequested;
    internal event Action<ContentPackEditorRecord, Vector2Int> AddPlanetRequested;
    internal event Action<ContentPackEditorRecord, MessageType> AddMessageRequested;
    internal event Action<ContentPackEditorRecord> AddNamePoolRequested;
    internal event Action<ContentPackEditorField> RemoveMessageRequested;
    internal event Action<
        ContentPackEditorRecord,
        ContentEditorMissionReport,
        bool
    > MissionReportOverrideRequested;
    internal event Action<IReadOnlyList<ContentPackEditorField>> ClearFieldsRequested;
    internal event Action<ContentPackEditorRecord> DeleteRequested;
    internal event Action<ContentEditorXmlScope, string, int> XmlSubmitted;
    internal event Action<ContentPackEditorField, IReadOnlyList<string>> FieldSubmitted;
    internal event Action<
        IReadOnlyList<ContentEditorArtworkPlacementChange>
    > ArtworkPlacementSubmitted;
    internal event Action<ContentPackEditorField> FieldValidationRequested;
    internal event Action<IReadOnlyList<ContentPackEditorField>> SectionInheritanceResetRequested;
    internal event Action<ContentPackEditorRecord> MapEditStarted;
    internal event Action<ContentPackEditorRecord, Vector2Int> MapMoved;
    internal event Action MapEditEnded;
    internal event Action<
        ContentPackEditorRecord,
        ContentEditorTreeNode,
        ContentPackEditorRecord,
        string
    > SelectionRequested;
    internal event Action<string> SectionRequested;
    internal event Action<ContentEditorValidationIssue> ValidationIssueRequested;

    public ContentEditorColorMode ColorMode => appearance.Mode;
    public bool IsPreviewAudioPlaying => previewAudio && previewAudio.isPlaying;
    public static IReadOnlyList<string> AudioSections { get; } =
        new[]
        {
            ContentEditorAudioCatalog.Music,
            ContentEditorAudioCatalog.Effects,
            ContentEditorAudioCatalog.Voices,
        };
    public static IReadOnlyList<string> GenerationSections =>
        ContentEditorContentSections.GenerationSections;

    private bool IsEditingComponents =>
        selectedRecord?.Kind is nameof(CapitalShip) or nameof(Starfighter)
        && selectedPage?.Fields == null
        && section == ContentEditorContentSections.ComponentsSection;

    public bool HasTextFocus => FocusedTextInput() != null;
    public bool CanUndoText =>
        TextHistory()?.CanUndo == true || xml.HasDraft || form.RejectedField != null;
    public bool CanRedoText => RedoHistory()?.CanRedo == true;
    private string XmlDiscardMessage =>
        selectedRecord?.Kind == nameof(GameEvent)
            ? "Discard event changes?"
            : "Discard XML changes?";
    private static string ShortcutModifier =>
        Application.platform is RuntimePlatform.OSXPlayer or RuntimePlatform.OSXEditor
            ? "Cmd"
            : "Ctrl";

    /// <summary>
    /// Finds the input that currently owns text editing.
    /// </summary>
    /// <returns>The focused input, or null outside text editing.</returns>
    private static TMP_InputField FocusedTextInput()
    {
        GameObject focused = EventSystem.current?.currentSelectedGameObject;
        TMP_InputField input = focused == null ? null : focused.GetComponent<TMP_InputField>();
        return input?.isFocused == true ? input : null;
    }

    /// <summary>
    /// Finds pending text that must be corrected before document history can be used.
    /// </summary>
    /// <returns>The input history responsible for the current draft.</returns>
    private TextInputHistory TextHistory()
    {
        TMP_InputField focused = FocusedTextInput();
        if (focused != null)
            return focused.GetComponent<TextInputHistory>();
        if (selectedRecord != null && xml.PendingTextHistory != null)
            return xml.PendingTextHistory;
        return form
            .RejectedField?.GetComponentInChildren<TMP_InputField>()
            ?.GetComponent<TextInputHistory>();
    }

    /// <summary>
    /// Retains the last undone draft when a menu command is invoked outside text editing.
    /// </summary>
    /// <returns>The active or retained text history.</returns>
    private TextInputHistory RedoHistory()
    {
        TextInputHistory history = TextHistory();
        return history?.CanRedo == true || HasTextFocus ? history : textRedoTarget;
    }

    /// <summary>
    /// Undoes text still being edited before consuming project history.
    /// </summary>
    /// <returns>Whether a pending text edit was undone.</returns>
    public bool UndoText()
    {
        TextInputHistory history = TextHistory();
        if (history?.Undo() != true)
            history = xml.UndoDraft() ?? form.RejectedField?.UndoRejectedDraft();
        if (history == null)
            return false;
        textRedoTarget = history;
        if (!history.GetComponent<TMP_InputField>().isFocused)
            history.GetComponentInParent<ContentEditorFieldView>()?.Commit();
        return true;
    }

    /// <summary>
    /// Reapplies a pending text edit before consuming project history.
    /// </summary>
    /// <returns>Whether a pending text edit was reapplied.</returns>
    public bool RedoText()
    {
        TextInputHistory history = RedoHistory();
        if (history?.Redo() != true)
            return false;
        if (!history.GetComponent<TMP_InputField>().isFocused)
            history.GetComponentInParent<ContentEditorFieldView>()?.Commit();
        return true;
    }

    /// <summary>
    /// Applies an explicit expand-all or collapse-all command independently of selection.
    /// </summary>
    /// <param name="expanded">Whether all content branches should be open.</param>
    private void SetTreeExpansion(bool expanded)
    {
        searchInput.SetTextWithoutNotify(string.Empty);
        navigation.SetExpanded(expanded);
        RenderRecords(revealSelection: false);
    }

    /// <summary>
    /// Connects authored controls to semantic workspace operations.
    /// </summary>
    private void Awake()
    {
        InitializeControls();
    }

    /// <summary>
    /// Binds authored controls once for runtime use and native preview rendering.
    /// </summary>
    private void InitializeControls()
    {
        if (initialized)
            return;
        if (
            workbench == null
            || workbenchLayout == null
            || fileButton == null
            || projectsButton == null
            || publishButton == null
            || editingMode == null
            || libraryButton == null
            || navigationIndicator == null
            || projectHub == null
            || projectsPage == null
            || projects == null
            || packageStatus == null
            || packageNotice == null
            || packageProgressTrack == null
            || packageProgress == null
            || cancelPackageButton == null
            || projectInteraction == null
            || projectLabel == null
            || thunderstoreStatus == null
            || thunderstoreConnectionButton == null
            || connection == null
            || editButton == null
            || projectWorkspace == null
            || welcomePane == null
            || newPackButton == null
            || openPackButton == null
            || viewButton == null
            || codeButton == null
            || testButton == null
            || menuHeadings == null
            || menuHeadings.Length != 5
            || menuHeadings.Any(heading => heading == null)
            || appearance == null
            || searchInput == null
            || clearSearchButton == null
            || recordScroll == null
            || recordTemplate == null
            || duplicateButton == null
            || addUnitButton == null
            || expandAllButton == null
            || collapseAllButton == null
            || deleteButton == null
            || recordTitle == null
            || recordSubtitle == null
            || propertiesTab == null
            || artworkTab == null
            || interfaceLinkIcon == null
            || cutscenesTab == null
            || modelTab == null
            || componentsTab == null
            || defaultBackgroundsTab == null
            || colorsTab == null
            || audioTab == null
            || advancedTab == null
            || encyclopediaTab == null
            || rulesTab == null
            || shipNamesTab == null
            || factionMessagesTab == null
            || referenceTab == null
            || missionsTab == null
            || xml == null
            || checkmark == null
            || tabRoot == null
            || map == null
            || form == null
            || menu == null
            || packDialog == null
            || publishing == null
            || modManager == null
            || browseButton == null
            || notice == null
            || noticeText == null
            || dismissNoticeButton == null
            || noticeLinkButton == null
            || validationToggleButton == null
            || validationToggleText == null
            || validationList == null
            || selectionDialog == null
            || confirmation == null
            || imagePreview == null
            || artworkWorkspace == null
            || previewAudio == null
            || resetSectionButton == null
            || generationTabs == null
            || generationTabs.Length != ContentEditorContentSections.GenerationSections.Length
            || generationTabs.Any(button => button == null)
            || _audioTabs == null
            || _audioTabs.Length != AudioSections.Count
            || _audioTabs.Any(button => button == null)
        )
            throw new MissingReferenceException(name + " has incomplete workspace references.");
        initialized = true;
        form.LayoutChanged += HandleFieldAreaResize;
        workbenchLayout.Changed += HandleWorkbenchChanged;
        fileButton.onClick.AddListener(ShowFileMenu);
        browseButton.onClick.AddListener(RequestBrowse);
        libraryButton.onClick.AddListener(RequestLibrary);
        projectsButton.onClick.AddListener(ShowProjects);
        modManager.CloseRequested += RestoreProjectPage;
        cancelPackageButton.onClick.AddListener(CancelPackageOperation);
        publishButton.onClick.AddListener(RequestPublishing);
        editingMode.onValueChanged.AddListener(RequestEditingMode);
        thunderstoreConnectionButton.onClick.AddListener(RequestThunderstoreConnection);
        editButton.onClick.AddListener(ShowEditMenu);
        viewButton.onClick.AddListener(ShowViewMenu);
        codeButton.onClick.AddListener(() => UseCode(ShowCodeMenu));
        testButton.onClick.AddListener(ShowTestMenu);
        RefreshCodeMenu();
        foreach (MenuBarHeadingView heading in menuHeadings)
            heading.Hovered += HoverMenu;
        newPackButton.onClick.AddListener(ShowNewProjectDialog);
        openPackButton.onClick.AddListener(RequestOpenPack);
        searchInput.onValueChanged.AddListener(HandleSearchChanged);
        clearSearchButton.onClick.AddListener(ClearSearch);
        propertiesTab.onClick.AddListener(() => ShowSection("General"));
        colorsTab.onClick.AddListener(() => ShowSection("Colors"));
        artworkTab.onClick.AddListener(OpenArtworkSection);
        defaultBackgroundsTab.onClick.AddListener(() => ShowSection("Default backgrounds"));
        audioTab.onClick.AddListener(() => ShowSection("Audio"));
        cutscenesTab.onClick.AddListener(() =>
            ShowSection(ContentEditorContentSections.CutscenesSection)
        );
        modelTab.onClick.AddListener(ShowModelSection);
        componentsTab.onClick.AddListener(() =>
            ShowSection(ContentEditorContentSections.ComponentsSection)
        );
        advancedTab.onClick.AddListener(() => ShowSection("Advanced"));
        encyclopediaTab.onClick.AddListener(() => ShowSection("Encyclopedia"));
        rulesTab.onClick.AddListener(() => ShowSection("Rules"));
        shipNamesTab.onClick.AddListener(() => ShowSection("Ship names"));
        factionMessagesTab.onClick.AddListener(() => ShowSection("Messages"));
        missionsTab.onClick.AddListener(OpenFactionMissions);
        referenceTab.onClick.AddListener(() => ShowSection("Encyclopedia"));
        for (int index = 0; index < generationTabs.Length; index++)
        {
            string caption = ContentEditorContentSections.GenerationSections[index];
            generationTabs[index].onClick.AddListener(() => ShowSection(caption));
        }
        for (int index = 0; index < _audioTabs.Length; index++)
        {
            string caption = AudioSections[index];
            _audioTabs[index].onClick.AddListener(() => ShowSection(caption));
        }
        form.AddMessageRequested += ShowAddMessageMenu;
        form.AddShipComponentMenuRequested += ShowAddShipComponentMenu;
        form.ArtworkMenuRequested += ShowMenu;
        form.WeaponPreviewSoundRequested += PlayWeaponPreviewAudio;
        form.ModelSectionRequested += ShowModelSection;
        form.MissionReportOverrideRequested += ForwardMissionReportOverride;
        form.AddNamePoolRequested += RequestNamePool;
        form.RemoveMessageRequested += ConfirmRemoveMessage;
        form.ClearFieldsRequested += ForwardClearFields;
        form.Changed += HandleFieldChanged;
        form.PresentationChanged += UpdateResetSectionPresentation;
        form.FieldSubmitted += SubmitField;
        form.ArtworkPlacementSubmitted += SubmitArtworkPlacement;
        form.SelectionRequested += ShowFieldSelection;
        form.UnitSelectionRequested += ShowUnitSelection;
        form.CollectionAddRequested += ForwardCollectionAdd;
        form.ShipComponentAddRequested += ForwardShipComponentAdd;
        form.ShipComponentRemoveRequested += ConfirmShipComponentRemoval;
        form.ShipComponentMoved += ForwardShipComponentMove;
        form.ShipBoundsSubmitted += ForwardShipBounds;
        form.HardpointArcSubmitted += SubmitHardpointArc;
        form.CollectionRemoveRequested += ConfirmCollectionRemove;
        form.TraitModifierTypeRequested += ForwardTraitModifierType;
        form.FieldValidationRequested += ValidateField;
        form.ImportRequested += ImportMedia;
        form.MediaReplacementRequested += RequestMediaReplacement;
        form.AudioClipRemovalRequested += RequestAudioClipRemoval;
        form.AudioLibrary.Requested += RequestAudioAction;
        form.OfficerStatusArtworkRequested += RequestOfficerStatusArtwork;
        form.ArtworkCutsRequested += RequestArtworkCuts;
        form.ArtworkEffectRequested += RequestArtworkEffect;
        form.GameplayArtworkRequested += RequestGameplayArtwork;
        form.PreviewRequested += PreviewMedia;
        form.AssetEditRequested += OpenAssetEditor;
        form.SectionRequested += ShowSection;
        form.NavigationRequested += RequestInspectorNavigation;
        form.InterfaceRequested += OpenInterfaceWorkspace;
        form.ModRuleRequested += RequestModRule;
        form.ModCompatibilityRequested += ShowModCompatibility;
        form.ValidationFailed += ReportFieldError;
        expandAllButton.onClick.AddListener(() => SetTreeExpansion(true));
        collapseAllButton.onClick.AddListener(() => SetTreeExpansion(false));
        xml.ApplyRequested += ApplyXmlDraft;
        xml.DiscardRequested += RequestDiscardXml;
        xml.ScopeRequested += RequestXmlScope;
        xml.DraftChanged += DismissXmlDraftError;
        duplicateButton.onClick.AddListener(DuplicateRecord);
        resetSectionButton.onClick.AddListener(RequestSectionReset);
        addUnitButton.onClick.AddListener(AddUnit);
        deleteButton.onClick.AddListener(ConfirmDeleteRecord);
        packDialog.CreateRequested += ForwardCreateRequest;
        packDialog.BrowseRequested += ForwardBrowseRequest;
        dismissNoticeButton.onClick.AddListener(HideNotice);
        noticeLinkButton.onClick.AddListener(RequestValidationIssue);
        modManager.FailureRequested += ShowPackageFailure;
        noticeLinkButton.gameObject.SetActive(false);
        validationToggleButton.onClick.AddListener(ToggleValidationIssues);
        validationToggleButton.gameObject.SetActive(false);
        map.BackRequested += ReturnToGalaxy;
        map.ArrangeRequested += ArrangeMap;
        map.Selected += SelectMapRecord;
        map.Opened += OpenMapRecord;
        map.DragStarted += BeginMapDrag;
        map.Moved += MoveMapRecord;
        map.DragEnded += FinishMapDrag;
        menu.CommandSelected += HandleMenuSelection;
        menu.DismissRequested += _ => menu.Reset();
        recordList = new SelectableListView<ContentEditorRecordRowView, ContentEditorTreeNode>(
            recordScroll.ScrollArea,
            recordTemplate,
            "Record",
            (row, pointer) =>
            {
                if (pointer != null || row.Node.CreationCatalog == null)
                    SelectNode(row.Node);
            },
            (row, pointer) =>
            {
                if (pointer == null)
                    SelectNode(row.Node);
            },
            navigationScope: recordScroll.transform,
            viewportOnly: true
        );
        duplicateButton.interactable = false;
        HideSectionReset();
        deleteButton.interactable = false;
        form.HidePreview();
        tabRoot.gameObject.SetActive(false);
        form.gameObject.SetActive(false);
    }

    /// <summary>
    /// Releases reusable list subscriptions and popup commands.
    /// </summary>
    private void OnDestroy()
    {
        StopAudioPreview();
        FinishMapEdit();
        recordList?.Clear();
        interfaceThumbnails.Clear();
        if (initialized)
        {
            foreach (MenuBarHeadingView heading in menuHeadings)
                heading.Hovered -= HoverMenu;
            xml.ApplyRequested -= ApplyXmlDraft;
            xml.DiscardRequested -= RequestDiscardXml;
            xml.ScopeRequested -= RequestXmlScope;
            xml.DraftChanged -= DismissXmlDraftError;
            form.LayoutChanged -= HandleFieldAreaResize;
            form.AddMessageRequested -= ShowAddMessageMenu;
            form.AddShipComponentMenuRequested -= ShowAddShipComponentMenu;
            form.ArtworkMenuRequested -= ShowMenu;
            form.WeaponPreviewSoundRequested -= PlayWeaponPreviewAudio;
            form.ModelSectionRequested -= ShowModelSection;
            form.MissionReportOverrideRequested -= ForwardMissionReportOverride;
            form.AddNamePoolRequested -= RequestNamePool;
            form.RemoveMessageRequested -= ConfirmRemoveMessage;
            form.ClearFieldsRequested -= ForwardClearFields;
            form.Changed -= HandleFieldChanged;
            form.PresentationChanged -= UpdateResetSectionPresentation;
            form.FieldSubmitted -= SubmitField;
            form.ArtworkPlacementSubmitted -= SubmitArtworkPlacement;
            form.SelectionRequested -= ShowFieldSelection;
            form.UnitSelectionRequested -= ShowUnitSelection;
            form.CollectionAddRequested -= ForwardCollectionAdd;
            form.ShipComponentAddRequested -= ForwardShipComponentAdd;
            form.ShipComponentRemoveRequested -= ConfirmShipComponentRemoval;
            form.ShipComponentMoved -= ForwardShipComponentMove;
            form.ShipBoundsSubmitted -= ForwardShipBounds;
            form.HardpointArcSubmitted -= SubmitHardpointArc;
            form.CollectionRemoveRequested -= ConfirmCollectionRemove;
            form.TraitModifierTypeRequested -= ForwardTraitModifierType;
            form.FieldValidationRequested -= ValidateField;
            form.ImportRequested -= ImportMedia;
            form.MediaReplacementRequested -= RequestMediaReplacement;
            form.AudioClipRemovalRequested -= RequestAudioClipRemoval;
            form.AudioLibrary.Requested -= RequestAudioAction;
            form.OfficerStatusArtworkRequested -= RequestOfficerStatusArtwork;
            form.ArtworkCutsRequested -= RequestArtworkCuts;
            form.ArtworkEffectRequested -= RequestArtworkEffect;
            form.GameplayArtworkRequested -= RequestGameplayArtwork;
            form.PreviewRequested -= PreviewMedia;
            form.AssetEditRequested -= OpenAssetEditor;
            form.SectionRequested -= ShowSection;
            form.NavigationRequested -= RequestInspectorNavigation;
            form.ModRuleRequested -= RequestModRule;
            form.ModCompatibilityRequested -= ShowModCompatibility;
            form.InterfaceRequested -= OpenInterfaceWorkspace;
            form.ValidationFailed -= ReportFieldError;
            workbenchLayout.Changed -= HandleWorkbenchChanged;
            menu.CommandSelected -= HandleMenuSelection;
            browseButton.onClick.RemoveListener(RequestBrowse);
            libraryButton.onClick.RemoveListener(RequestLibrary);
            projectsButton.onClick.RemoveListener(ShowProjects);
            modManager.CloseRequested -= RestoreProjectPage;
            cancelPackageButton.onClick.RemoveListener(CancelPackageOperation);
            publishButton.onClick.RemoveListener(RequestPublishing);
            editingMode.onValueChanged.RemoveListener(RequestEditingMode);
            thunderstoreConnectionButton.onClick.RemoveListener(RequestThunderstoreConnection);
            map.BackRequested -= ReturnToGalaxy;
            map.ArrangeRequested -= ArrangeMap;
            map.Selected -= SelectMapRecord;
            map.Opened -= OpenMapRecord;
            map.DragStarted -= BeginMapDrag;
            map.Moved -= MoveMapRecord;
            map.DragEnded -= FinishMapDrag;
            packDialog.CreateRequested -= ForwardCreateRequest;
            packDialog.BrowseRequested -= ForwardBrowseRequest;
            resetSectionButton.onClick.RemoveListener(RequestSectionReset);
            dismissNoticeButton.onClick.RemoveListener(HideNotice);
            noticeLinkButton.onClick.RemoveListener(RequestValidationIssue);
            modManager.FailureRequested -= ShowPackageFailure;
            validationToggleButton.onClick.RemoveListener(ToggleValidationIssues);
        }
    }

    /// <summary>
    /// Defers responsive form layout until Unity has resolved the resized canvas.
    /// </summary>
    private void HandleFieldAreaResize()
    {
        fieldLayoutDirty = true;
    }

    /// <summary>
    /// Reflows forms once after a window resize without rebuilding them during a canvas pass.
    /// </summary>
    private void LateUpdate()
    {
        if (previewAudio && previewAudio.clip != null && !previewAudio.isPlaying)
            StopAudioPreview();
        RenderNextInterfaceThumbnail();
        if (!fieldLayoutDirty || selectedRecord == null)
            return;
        fieldLayoutDirty = false;
        if (selectedRecord.Kind == nameof(GameEvent) || section == "Advanced")
            return;
        RenderFields(false);
    }

    /// <summary>
    /// Switches headings while the File or Edit menu is already open.
    /// </summary>
    /// <param name="button">The entered heading.</param>
    public void HoverMenu(Button button)
    {
        if (
            !menu.Open
            || menuAnchor == button
            || !button.interactable
            || menuAnchor != fileButton
                && menuAnchor != editButton
                && menuAnchor != viewButton
                && menuAnchor != codeButton
                && menuAnchor != testButton
        )
            return;
        if (button == fileButton)
            ShowFileMenu();
        else if (button == editButton)
            ShowEditMenu();
        else if (button == viewButton)
            ShowViewMenu();
        else if (button == codeButton)
            ShowCodeMenu();
        else if (button == testButton)
            ShowTestMenu();
    }

    /// <summary>
    /// Dismisses the foremost transient UI through the native key-event path.
    /// </summary>
    /// <returns>Whether an editor popup consumed the cancellation.</returns>
    public bool TryCancel()
    {
        if (
            modManager.PackRecovery.TryCancel()
            || connection.TryCancel()
            || selectionDialog.TryCancel()
        )
            return true;
        if (
            packDialog.HasOpenChoice
            || form.HasOpenChoice
            || xml.HasOpenChoice
            || map.HasOpenChoice
            || eventEditor?.HasOpenChoice == true
        )
            return false;
        if (
            menu.TryCancel()
            || imagePreview.TryCancel()
            || confirmation.TryCancel()
            || publishing.TryCancel()
            || artworkWorkspace.TryCancel()
            || packDialog.TryCancel()
            || modManager.TryCancel()
            || form.TryCancelHardpointTool()
            || eventEditor?.TryCancel() == true
        )
            return true;
        TMP_InputField focused = FocusedTextInput();
        ContentEditorFieldView draft = focused?.GetComponentInParent<ContentEditorFieldView>();
        if (draft?.HasError == true)
        {
            draft.RevertDraft();
            return true;
        }
        if (!string.IsNullOrEmpty(searchInput.text) && (focused == null || focused == searchInput))
        {
            ClearSearch();
            return true;
        }
        if (!notice.activeSelf)
            return false;
        HideNotice();
        return true;
    }

    /// <summary>
    /// Moves the selected preview element when an unmodified direction key is pressed.
    /// </summary>
    /// <param name="key">The incoming desktop key event.</param>
    /// <returns>True when the focused artwork or planet handled the key.</returns>
    private bool TryNudgePreview(Event key)
    {
        if (key?.type != EventType.KeyDown || key.control || key.command || key.alt)
            return false;
        GameObject focused = EventSystem.current?.currentSelectedGameObject;
        ContentEditorArtworkEditTarget target =
            focused == null ? null : focused.GetComponent<ContentEditorArtworkEditTarget>();
        if (target?.isActiveAndEnabled != true)
            return false;
        Vector2Int delta = key.keyCode switch
        {
            KeyCode.LeftArrow or KeyCode.A => Vector2Int.left,
            KeyCode.RightArrow or KeyCode.D => Vector2Int.right,
            KeyCode.UpArrow or KeyCode.W => Vector2Int.down,
            KeyCode.DownArrow or KeyCode.S => Vector2Int.up,
            _ => Vector2Int.zero,
        };
        if (delta == Vector2Int.zero)
            return false;
        bool moved = target.transform.IsChildOf(form.transform)
            ? target.Nudge(delta)
            : target.transform.IsChildOf(map.transform)
                && target
                    .GetComponentInParent<ContentEditorPlanetDrag>()
                    ?.Nudge(selectedRecord, delta) == true;
        if (!moved)
            return false;
        key.Use();
        return true;
    }

    /// <summary>
    /// Initializes pack choices without clearing the open project.
    /// </summary>
    /// <param name="definitions">The installed packs.</param>
    /// <param name="contentRootPath">The installed Content directory.</param>
    public void Initialize(IReadOnlyList<ContentPackDefinition> definitions, string contentRootPath)
    {
        InitializeControls();
        packDialog.Initialize(definitions, contentRootPath);
        if (project == null)
            ClearProject();
    }

    /// <summary>
    /// Displays an opened project and its primary authoring categories.
    /// </summary>
    /// <param name="value">The opened project.</param>
    /// <param name="contentAssets">The owned asset store.</param>
    public void RenderProject(ContentPackEditorProject value, ContentAssets contentAssets)
    {
        InitializeControls();
        if (value.IsInstalled)
            throw new InvalidOperationException(
                "Create a project to edit a copy of installed content."
            );
        modManager.Hide();
        editingProject = true;
        SetWorkspaceNavigation(ContentEditorPage.Projects);
        projectWorkspace.SetActive(true);
        welcomePane.SetActive(false);
        editButton.interactable = true;
        publishButton.interactable = !value.IsInstalled;
        selectionDialog.Hide();
        HideValidationIssues();
        confirmation.TryCancel();
        imagePreview.TryCancel();
        artworkWorkspace.Dismiss();
        menu.Reset();
        FinishMapEdit();
        string selectedKey = project == value ? selectedRecord?.Key : null;
        string pageKey = project == value ? selectedPage?.Key : null;
        string restoredScope =
            project == value
            && (
                selectedPage?.InterfaceCategory != null
                || selectedPage?.IsAudio == true
                || pageKey == ContentEditorContentSections.MapMarkersPageKey
            )
                ? form.InterfaceScopeKey
                : null;
        string sectorKey = project == value ? mapSector?.Key : null;
        string restoredSection = project == value ? section : "General";
        var componentSelection = form.ComponentSelection;
        ContentEditorFormView.ScrollPosition scrollPosition = new(form);
        interfaceThumbnails.Clear();
        if (project != value)
        {
            previewScenario = value.Definition.DefaultScenarioID;
            searchInput.SetTextWithoutNotify(string.Empty);
            navigation.Reset();
            form.ResetGenerationSelection();
        }
        StopAudioPreview();
        xml.Clear();
        form.Clear(preserveSelection: project == value);
        selectedRecord = null;
        selectedPage = null;
        textRedoTarget = null;
        project = value;
        RefreshCodeMenu();
        editingMode.gameObject.SetActive(value.Mod?.ClientOnly != true);
        interfaceThumbnailRevision = value.EditRevision;
        assets = contentAssets;
        ContentBindings.Apply(gameObject, contentAssets);
        catalogs = value.GetCatalogs();
        map.Bind(value, contentAssets);
        section = "General";
        mapSector = null;
        packDialog.Hide();
        navigation.Render(catalogs, value.Mod?.ClientOnly == true);
        UpdateCreationActions();
        RefreshProjectState();
        ContentEditorTreeNode restoredPage = navigation.Find(pageKey);
        if (restoredPage?.Fields != null)
        {
            if (restoredScope != null)
                form.SetInterfaceScope(restoredScope);
            string restoredTab =
                restoredPage.MissionID != null
                || restoredPage.IsAudio
                    && restoredPage.Fields.Any(field =>
                        ContentEditorAudioCatalog.Section(field) == restoredSection
                    )
                    ? restoredSection
                    : null;
            SelectRecord(restoredPage.Record, restoredPage, tab: restoredTab);
            RestoreInspector(selectSection: restoredTab == null && !restoredPage.IsAudio);
            return;
        }
        if (restoredPage?.Catalog?.IsMap == true && restoredPage.Record == null)
        {
            SelectRecord(restoredPage.Catalog.DocumentRecord, restoredPage);
            RestoreInspector(selectSection: false);
            return;
        }
        ContentPackEditorRecord selected =
            selectedKey == null
                ? null
                : catalogs
                    .SelectMany(catalog =>
                        catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                    )
                    .FirstOrDefault(record => record.Key == selectedKey)
                    ?? navigation.Find(selectedKey)?.Record;
        selected ??= catalogs
            .FirstOrDefault(catalog =>
                catalog.Name == (value.Mod?.ClientOnly == true ? "Mod settings" : "Officers")
            )
            ?.Records.FirstOrDefault();
        if (
            !advancedEditing
            && (selected == null || !ContentEditorNavigation.IsNormalSelection(selected, null))
        )
        {
            ContentEditorTreeNode firstPage = navigation.FirstNormalPage();
            selected = firstPage?.Record;
            if (selected != null)
            {
                SelectRecord(selected, firstPage);
                return;
            }
        }
        else if (advancedEditing)
            selected ??= catalogs.SelectMany(catalog => catalog.Records).FirstOrDefault();
        if (selected != null)
        {
            ContentPackEditorRecord sector =
                sectorKey == null
                    ? null
                    : catalogs
                        .SelectMany(catalog => catalog.Records)
                        .FirstOrDefault(record => record.Key == sectorKey);
            ShowRecord(selected, null, sector);
            if (selected.Key == selectedKey)
                RestoreInspector(selectSection: true);
        }
        else
        {
            workbenchLayout.SetReadableComponentScale(false);
            form.HidePreview();
            map.gameObject.SetActive(false);
            form.gameObject.SetActive(false);
            tabRoot.gameObject.SetActive(false);
            HideSectionReset();
            xml.Hide();
            duplicateButton.interactable = false;
            deleteButton.interactable = false;
            recordTitle.text = value.DisplayName;
            recordSubtitle.text = "Choose an entry from the content tree to edit.";
            RenderRecords();
        }

        void RestoreInspector(bool selectSection)
        {
            if (selectSection && restoredSection != "General")
            {
                if (restoredSection == ContentEditorContentSections.ComponentsSection)
                    form.RestoreComponentSelection(componentSelection);
                ShowSection(restoredSection);
            }
            if (
                selectedKey != null
                && selectedRecord?.Key == selectedKey
                && selectedPage?.Key == pageKey
                && mapSector?.Key == sectorKey
                && section == restoredSection
                && (restoredScope == null || form.InterfaceScopeKey == restoredScope)
            )
                scrollPosition.Restore(form);
        }
    }

    /// <summary>
    /// Updates the pack's unsaved marker and current record caption.
    /// </summary>
    public void RefreshProjectState()
    {
        RefreshCodeMenu();
        if (project != null)
            projectLabel.text =
                project.DisplayName
                + (
                    project.Mod == null ? "  /  Game pack"
                    : project.Mod.ClientOnly ? "  /  Visuals and audio mod"
                    : "  /  Mod"
                )
                + (project.IsDirty ? "  /  Unsaved changes" : "");
        if (selectedRecord == null)
            return;
        if (selectedPage?.IsAudio == true)
        {
            recordTitle.text = selectedPage.Caption;
            recordSubtitle.text = string.Empty;
            return;
        }
        recordTitle.text =
            selectedRecord.Kind == "GameGenerationConfig"
                ? "Starting setup"
                : selectedPage?.Caption ?? selectedRecord.Name;
        ContentEditorXmlScope missionXml =
            selectedPage?.MissionID != null && section == "Advanced" ? xml.Scope : null;
        string kind =
            selectedPage?.InterfaceCategory != null ? "Interface appearance"
            : selectedPage?.Key == ContentEditorContentSections.NeutralThemePageKey
                ? "Neutral interface appearance and colors"
            : selectedPage?.MissionID != null ? missionXml?.Caption ?? "Mission"
            : selectedRecord.Kind is "PlanetSector" or "PlanetSectors" ? "Galaxy"
            : selectedRecord.Kind == "GameConfig" ? "Game rules"
            : selectedRecord.Kind == "GameGenerationConfig" ? "New-game settings"
            : selectedRecord.Kind == "Faction" ? "Faction"
            : ContentPackEditorField.FormatName(selectedRecord.Kind);
        string faction = navigation.GetUnitGroup(selectedRecord);
        bool dirty = (missionXml?.Record ?? selectedRecord).Catalog.Document.IsDirty;
        recordSubtitle.text =
            kind
            + (
                kind == "Faction"
                || selectedPage?.MissionID != null
                || faction == "Shared" && !ContentEditorUnitFactory.CanCreate(selectedRecord.Kind)
                    ? string.Empty
                    : " · " + faction
            )
            + (dirty ? " · Unsaved changes" : string.Empty);
    }

    /// <summary>
    /// Commits pending edits and rejects operations while an invalid draft remains.
    /// </summary>
    /// <param name="formError">Feedback to show when invalid form input blocks the operation.</param>
    /// <returns>True when the current form contains no rejected drafts.</returns>
    public bool CommitFields(string formError = null)
    {
        eventEditor?.CommitFocused();
        if (selectedRecord != null && xml.HasDraft)
        {
            if (!ApplyXml())
                return false;
        }
        if (form.Commit())
            return true;
        if (formError != null)
            RenderStatus(formError, true);
        return false;
    }

    /// <summary>
    /// Commits drafts and validates visible accepted fields for an explicit save operation.
    /// </summary>
    /// <returns>Whether the current form can be saved.</returns>
    public bool ValidateFields() => CommitFields() && form.Validate();

    /// <summary>
    /// Finds an unconnected event card and creates a link to its canvas.
    /// </summary>
    /// <param name="selectedEventOnly">Whether this is an apply attempt for the current event.</param>
    /// <returns>The first connection issue, or null when the relevant events are connected.</returns>
    internal ContentEditorValidationIssue FindUnconnectedEvent(bool selectedEventOnly = false)
    {
        if (project == null || eventEditor == null)
            return null;
        ContentPackEditorRecord record =
            selectedRecord?.Kind == nameof(GameEvent)
            && eventEditor.HasUnconnectedCards(project, selectedRecord)
                ? selectedRecord
                : null;
        if (record == null && !selectedEventOnly)
            record = project
                .GetCatalogs()
                .Where(catalog => catalog.CanAddEvent)
                .SelectMany(catalog => catalog.Records)
                .FirstOrDefault(candidate =>
                    candidate.Key != selectedRecord?.Key
                    && eventEditor.HasUnconnectedCards(project, candidate)
                );
        return record == null
            ? null
            : new ContentEditorValidationIssue(
                new InvalidOperationException(
                    $"Connect or remove the unconnected blocks in {record.Name}."
                ),
                record.Catalog.Document.Address,
                blocksSave: true,
                eventRecordKey: record.Key
            );
    }

    /// <summary>
    /// Surfaces the first loose event card before a project snapshot operation.
    /// </summary>
    /// <returns>Whether all event cards are connected.</returns>
    internal bool CheckEventConnections()
    {
        if (FindUnconnectedEvent() is not { } issue)
            return true;
        RenderValidationIssue(issue);
        return false;
    }

    /// <summary>
    /// Stores the selected event's canvas state alongside the revision being applied.
    /// </summary>
    /// <param name="record">The selected event before the edit.</param>
    /// <param name="accepted">The validated XML the project will accept.</param>
    internal void StoreAppliedEventLayout(ContentPackEditorRecord record, XElement accepted) =>
        eventEditor?.StoreAppliedLayout(record, accepted);

    /// <summary>
    /// Opens the event and focuses the card reported by a save error.
    /// </summary>
    /// <param name="record">The event with an unconnected card.</param>
    internal void ShowUnconnectedEvent(ContentPackEditorRecord record)
    {
        if (!IsShowingEvent(record.Key))
        {
            if (!TryLeaveInspector(() => ShowUnconnectedEvent(record)))
                return;
            searchInput.SetTextWithoutNotify(string.Empty);
            SelectRecord(record, navigation.FindDocumentPage(record));
        }
        if (selectedRecord?.Key != record.Key)
            return;
        ShowSection("General");
        eventEditor?.RevealUnconnectedCard();
    }

    /// <summary>
    /// Checks whether an event correction can be shown within the current draft.
    /// </summary>
    /// <param name="recordKey">The event to reveal.</param>
    /// <returns>Whether that event is already open in the inspector.</returns>
    private bool IsShowingEvent(string recordKey) =>
        recordKey != null
        && selectedRecord?.Key == recordKey
        && eventEditor?.isActiveAndEnabled == true;

    /// <summary>
    /// Enables or disables authoring input while keeping operation status visible.
    /// </summary>
    /// <param name="busy">Whether a cancellable operation owns the workspace.</param>
    public void SetBusy(bool busy)
    {
        workbench.interactable = !busy;
        workbench.blocksRaycasts = !busy;
    }

    /// <summary>
    /// Presents an operation result near its controls or inside the active pack dialog.
    /// </summary>
    /// <param name="message">The operation result.</param>
    /// <param name="isError">Whether the operation failed.</param>
    public void RenderStatus(string message, bool isError) =>
        RenderStatus(message, isError, null, null);

    /// <summary>
    /// Presents a targeted correction in whichever workflow currently owns the status.
    /// </summary>
    /// <param name="message">The operation result.</param>
    /// <param name="isError">Whether the operation failed.</param>
    /// <param name="correction">The action that corrects this error, when available.</param>
    /// <param name="actionLabel">The accessible correction label, or null to hide the link.</param>
    /// <param name="xmlDraftError">Whether the notice belongs to the current XML draft.</param>
    internal void RenderStatus(
        string message,
        bool isError,
        Action correction,
        string actionLabel,
        bool xmlDraftError = false
    )
    {
        if (connection.IsOpen)
        {
            connection.ShowStatus(message, isError, correction, actionLabel);
            return;
        }
        if (publishing.IsOpen)
        {
            publishing.ShowStatus(message, isError, correction, actionLabel);
            return;
        }
        HideValidationIssues();
        if (isError && packDialog.IsOpen)
        {
            packDialog.ShowError(message, correction, actionLabel);
            return;
        }
        noticeIsXmlDraftError = xmlDraftError;
        noticeText.richText = false;
        noticeText.overflowMode = TextOverflowModes.Truncate;
        noticeText.text = message;
        float height = noticeText
            .GetPreferredValues(message, noticeText.rectTransform.rect.width, 0)
            .y;
        float textHeight = Mathf.Clamp(height, 30, 160);
        noticeText.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, textHeight);
        ((RectTransform)notice.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Vertical,
            textHeight + 20
        );
        noticeText
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(isError ? ContentEditorColorRole.Error : ContentEditorColorRole.Success);
        notice.SetActive(true);
        if (correction != null)
        {
            noticeLinkAction = correction;
            noticeLinkButton.GetComponent<HelpTooltipView>()?.Configure(actionLabel);
            noticeLinkButton.gameObject.SetActive(true);
        }
    }

    /// <summary>
    /// Revalidates the current project after a previously reported target has changed.
    /// </summary>
    internal void RequestPackValidation() => ValidateRequested?.Invoke();

    /// <summary>
    /// Requests an explicit check or setup of the shared Thunderstore connection.
    /// </summary>
    private void RequestThunderstoreConnection() => ThunderstoreConnectionRequested?.Invoke();

    /// <summary>
    /// Displays the verified connection state in the shared application header.
    /// </summary>
    /// <param name="message">The connection state, without credentials or project details.</param>
    /// <param name="connected">Whether the current credential has been accepted.</param>
    /// <param name="isError">Whether verification or a connection operation failed.</param>
    internal void RenderThunderstoreConnection(
        string message,
        bool connected = false,
        bool isError = false
    )
    {
        thunderstoreStatus.text = "Thunderstore (" + message + ")";
        thunderstoreStatus
            .GetComponent<ContentEditorColorBinding>()
            .SetRole(
                isError ? ContentEditorColorRole.Error
                : connected ? ContentEditorColorRole.Success
                : ContentEditorColorRole.Accent
            );
    }

    /// <summary>
    /// Reuses the application selection dialog for published package dependencies.
    /// </summary>
    /// <param name="choices">The available package names.</param>
    /// <param name="current">The selected package identities.</param>
    /// <param name="accepted">The confirmed dependency selection.</param>
    internal void ShowDependencyChoices(
        IReadOnlyDictionary<string, string> choices,
        IReadOnlyDictionary<string, int> current,
        Action<IReadOnlyDictionary<string, int>> accepted
    ) => selectionDialog.Show("Choose dependencies", choices, current, accepted);

    /// <summary>
    /// Presents a pack-wide validation failure with a link to its authoring location.
    /// </summary>
    /// <param name="issue">The failure and its correction link.</param>
    /// <param name="projectSaved">Whether the project was saved with this error.</param>
    /// <param name="keepOpen">Whether to keep the notice visible during navigation.</param>
    internal void RenderValidationIssue(
        ContentEditorValidationIssue issue,
        bool projectSaved = false,
        bool keepOpen = false
    )
    {
        bool inDialog = packDialog.IsOpen || publishing.IsOpen || connection.IsOpen;
        string label =
            issue.DocumentAddress == null ? null
            : issue.EventRecordKey != null ? "Show the unconnected block."
            : issue.Field != null ? "Go to the field that needs attention."
            : issue.Section == null ? "Open the authored XML."
            : "Open starting setup.";
        RenderStatus(
            projectSaved ? $"Project saved.\n{issue.Message}" : issue.Message,
            true,
            label == null ? null : OpenIssue,
            label,
            xmlDraftError: issue.EventRecordKey != null
                && issue.EventRecordKey == selectedRecord?.Key
        );

        void OpenIssue()
        {
            if (inDialog)
            {
                BeginPackageRecovery(() => ValidationIssueRequested?.Invoke(issue));
                return;
            }
            if (!keepOpen && !IsShowingEvent(issue.EventRecordKey))
                RequestInspectorNavigation(ShowIssue);
            else
                ShowIssue();
        }

        void ShowIssue()
        {
            if (!keepOpen)
                HideNotice();
            ValidationIssueRequested?.Invoke(issue);
        }
    }

    /// <summary>
    /// Forwards the issue currently attached to the validation link.
    /// </summary>
    private void RequestValidationIssue() => noticeLinkAction?.Invoke();

    /// <summary>
    /// Dismisses the operation notice and any validation rows it currently owns.
    /// </summary>
    private void HideNotice()
    {
        noticeIsXmlDraftError = false;
        HideValidationIssues();
        notice.SetActive(false);
    }

    /// <summary>
    /// Clears validation for a draft once the rejected input is changed or discarded.
    /// </summary>
    private void DismissXmlDraftError()
    {
        if (noticeIsXmlDraftError)
            HideNotice();
    }

    /// <summary>
    /// Clears validation-report controls without changing the surrounding operation notice.
    /// </summary>
    private void HideValidationIssues()
    {
        noticeLinkAction = null;
        noticeLinkButton.gameObject.SetActive(false);
        validationList.Hide();
        form.AudioLibrary.ClearValidationError();
        validationToggleButton.gameObject.SetActive(false);
    }

    /// <summary>
    /// Offers project operations with no direct installed-content editing.
    /// </summary>
    private void ShowFileMenu()
    {
        var commands = new List<ContentEditorMenuCommand>
        {
            new ContentEditorMenuCommand(
                "New project...",
                ShowNewProjectDialog,
                shortcut: ShortcutModifier + "+N",
                isApplicationCommand: true
            ),
            new ContentEditorMenuCommand(
                "Open project...",
                RequestOpenPack,
                shortcut: ShortcutModifier + "+O"
            ),
            new ContentEditorMenuCommand(
                "Save",
                () => SaveRequested?.Invoke(),
                project != null,
                shortcut: ShortcutModifier + "+S"
            ),
            new ContentEditorMenuCommand(
                "Validate",
                () => ValidateRequested?.Invoke(),
                project != null,
                shortcut: ShortcutModifier + "+Shift+V"
            ),
            new ContentEditorMenuCommand(
                "Export...",
                () => ExportRequested?.Invoke(),
                project != null
            ),
            new ContentEditorMenuCommand(
                "Publish...",
                RequestPublishing,
                project?.IsInstalled == false
            ),
            new ContentEditorMenuCommand(
                "Close project",
                () => CloseRequested?.Invoke(),
                project != null,
                shortcut: ShortcutModifier + "+W"
            ),
            new ContentEditorMenuCommand(
                "Exit",
                () => ExitRequested?.Invoke(),
                isApplicationCommand: true
            ),
        };
        if (
            project is { IsInstalled: false, Mod: null }
            && !string.IsNullOrWhiteSpace(project.Definition.BasePackID)
        )
            commands.Insert(
                5,
                new ContentEditorMenuCommand(
                    "Convert to Mod...",
                    () => ConvertToModRequested?.Invoke()
                )
            );
        ShowMenu(fileButton, commands.ToArray());
    }

    /// <summary>
    /// Requests the package picker for one of the mod manifest's dependency rules.
    /// </summary>
    /// <param name="rule">The rule to edit.</param>
    private void RequestModRule(ContentEditorModRule rule) => ModRuleRequested?.Invoke(rule);

    /// <summary>
    /// Reuses the creation dialog for the current mod's scope and working pack.
    /// </summary>
    private void ShowModCompatibility() =>
        packDialog.ShowCompatibility(
            project,
            (preview, visuals, all) => ModCompatibilityRequested?.Invoke(preview, visuals, all)
        );

    /// <summary>
    /// Opens a searchable selection for the mod's author rules.
    /// </summary>
    /// <param name="title">The rule described by the picker.</param>
    /// <param name="choices">The installed, compatible mods.</param>
    /// <param name="selected">The existing rule targets.</param>
    /// <param name="apply">The confirmed targets.</param>
    internal void ShowModRuleChoices(
        string title,
        IReadOnlyDictionary<string, string> choices,
        IEnumerable<string> selected,
        Action<IEnumerable<string>> apply
    ) =>
        selectionDialog.Show(
            title,
            choices,
            selected
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(id => id, _ => 1, StringComparer.Ordinal),
            selection => apply(selection.Keys),
            compact: true
        );

    /// <summary>
    /// Starts project creation from Projects, File or the keyboard shortcut.
    /// </summary>
    private void ShowNewProjectDialog()
    {
        if (!CanUseProjects)
            return;
        if (!CommitFields())
        {
            EditCurrentProject();
            return;
        }
        menu.TryCancel();
        packDialog.Show();
    }

    /// <summary>
    /// Opens the operating system's file dialog to choose a pack manifest.
    /// </summary>
    private void RequestOpenPack()
    {
        if (TryUseProjects())
            OpenRequested?.Invoke();
    }

    /// <summary>
    /// Asks how to handle pending edits before replacing a project or closing the app.
    /// </summary>
    /// <param name="save">The save-and-continue operation.</param>
    /// <param name="discard">The discard-and-continue operation.</param>
    public void ConfirmUnsaved(Action save, Action discard)
    {
        confirmation.Show(
            "Save changes to " + project.DisplayName + "?",
            "Save",
            save,
            "Discard",
            discard
        );
    }

    /// <summary>
    /// Offers to save applied project changes when validation found errors or input was rejected.
    /// </summary>
    /// <param name="hasUnappliedInput">Whether a draft will remain open after saving.</param>
    /// <param name="save">The approved save operation.</param>
    internal void ConfirmSaveWithErrors(bool hasUnappliedInput, Action save) =>
        confirmation.Show(
            hasUnappliedInput
                ? "Save the applied changes? The highlighted input will stay open."
                : "Save changes with validation errors?",
            "Save anyway",
            save,
            focusCancel: true
        );

    /// <summary>
    /// Allows a rejected draft to be discarded without requiring it to become valid first.
    /// </summary>
    /// <param name="discard">The operation that explicitly discards pending edits.</param>
    public void ConfirmDiscard(Action discard)
    {
        confirmation.Show("Discard unsaved changes?", "Discard", discard);
    }

    /// <summary>
    /// Warns the author before permanently deleting a local project folder.
    /// </summary>
    /// <param name="projectName">The selected project's display name.</param>
    /// <param name="folder">The local folder that will be deleted.</param>
    /// <param name="delete">The operation to run after explicit approval.</param>
    /// <param name="dependent">The open project that uses this folder, if any.</param>
    internal void ConfirmDeleteProject(
        string projectName,
        string folder,
        Action delete,
        string dependent = null
    ) =>
        confirmation.Show(
            (
                dependent == null
                    ? string.Empty
                    : $"{dependent} uses {projectName}. Deleting it will close {dependent} and may prevent it from reopening.\n\n"
            ) + $"This permanently deletes {projectName} and all files in this folder.\n\n{folder}",
            dependent == null ? "Delete project" : "Close and delete",
            delete,
            title: "Delete project?",
            focusCancel: true,
            plainText: true
        );

    /// <summary>
    /// Shows the conflicting file and the available choices.
    /// </summary>
    /// <param name="file">The changed file's path.</param>
    /// <param name="reload">The action that accepts the version on disk.</param>
    /// <param name="overwrite">The action that writes the editor version, if allowed.</param>
    /// <param name="discarding">Whether the user has already chosen to discard editor edits.</param>
    /// <param name="hasUnappliedInput">Whether loading disk would discard a pending editor input.</param>
    internal void ConfirmFileConflict(
        string file,
        Action reload,
        Action overwrite = null,
        bool discarding = false,
        bool hasUnappliedInput = false
    )
    {
        string message = $"The editor and disk have different versions of this file.\n\n{file}";
        if (discarding)
            message += "\n\nDiscard editor changes and keep the disk files?";
        confirmation.Show(
            message,
            discarding ? "Keep disk files" : "Load disk version",
            reload,
            overwrite == null ? null : "Overwrite with edits",
            overwrite,
            title: "File changed on disk",
            noteText: hasUnappliedInput
                ? "Loading the disk version discards the highlighted input."
                : null,
            focusCancel: true
        );
    }

    /// <summary>
    /// Confirms the one-way conversion before creating the separate mod project.
    /// </summary>
    /// <param name="convert">The operation to start after confirmation.</param>
    internal void ConfirmConvertToMod(Action convert) =>
        confirmation.Show(
            "This creates a separate mod and keeps your original game pack. The converted mod cannot be converted back to a game pack.",
            "Convert to Mod",
            convert,
            title: "Convert to Mod"
        );

    /// <summary>
    /// Asks the author to identify a project whose manifest has no recognized type.
    /// </summary>
    /// <param name="choose">The action that records the selected type and opens the project.</param>
    internal void ChoosePackageType(Action<ContentPackageType> choose) =>
        confirmation.Show(
            "The project’s type is missing or unrecognized. Choose its type to open it.",
            "Game pack",
            () => choose(ContentPackageType.GamePack),
            ContentEditorPackDialogView.ModProjectLabel,
            () => choose(ContentPackageType.Mod)
        );

    /// <summary>
    /// Asks whether a selected media file should replace the current pack file or be imported separately.
    /// </summary>
    /// <param name="fileName">The current pack-owned file name.</param>
    /// <param name="replace">The action that overwrites the current file.</param>
    /// <param name="importNew">The action that imports a separate file and updates the field.</param>
    public void ConfirmMediaReplacement(string fileName, Action replace, Action importNew)
    {
        confirmation.Show(
            replace == null
                ? $"The selected file uses a different format from {fileName}. Import it for this field?"
                : $"Replace {fileName} everywhere this pack uses it, or import the selected file for this field only?",
            replace == null ? "Import as new" : "Replace file",
            replace ?? importNew,
            replace == null ? null : "Import as new",
            replace == null ? null : importNew,
            title: "Existing media"
        );
    }

    /// <summary>
    /// Offers to generate the remaining standard artwork from the first imported image.
    /// </summary>
    /// <param name="count">The number of empty slots the cuts will fill.</param>
    /// <param name="generate">The action that opens the generated previews.</param>
    internal void ConfirmFirstArtworkCuts(int count, Action generate) =>
        confirmation.Show(
            $"Fill the remaining artwork slots ({count}) from this image? You can adjust the crops before saving.",
            "Preview cuts",
            generate,
            title: "Generate artwork cuts",
            cancelText: "Skip"
        );

    /// <summary>
    /// Clears project-owned forms before the controller releases their assets.
    /// </summary>
    public void ClearProject()
    {
        selectionDialog.Hide();
        HideValidationIssues();
        form.ResetGenerationSelection();
        xml.Clear();
        FinishMapEdit();
        map.Clear();
        StopAudioPreview();
        imagePreview.TryCancel();
        artworkWorkspace.Dismiss();
        selectedRecord = null;
        selectedPage = null;
        textRedoTarget = null;
        project = null;
        projectWorkspace.SetActive(false);
        workbenchLayout.SetReadableComponentScale(false);
        welcomePane.SetActive(!modManager.IsOpen);
        editingProject = false;
        projectLabel.gameObject.SetActive(false);
        publishButton.gameObject.SetActive(false);
        testButton.interactable = false;
        RefreshCodeMenu();
        projects.SetCurrentProject(null);
        editButton.interactable = false;
        publishButton.interactable = false;
        catalogs = Array.Empty<ContentPackEditorCatalog>();
        recordList.Clear();
        interfaceThumbnails.Clear();
        interfaceThumbnailsPending = false;
        navigation.Reset();
        form.Clear();
        form.HidePreview();
        map.gameObject.SetActive(false);
        form.gameObject.SetActive(false);
        tabRoot.gameObject.SetActive(false);
        HideSectionReset();
        xml.Hide();
        duplicateButton.interactable = deleteButton.interactable = false;
        recordTitle.text = "Create or open a project";
        recordSubtitle.text = string.Empty;
        projectLabel.text = "No project open";
        addUnitButton.gameObject.SetActive(false);
    }

    /// <summary>
    /// Opens an entry or expands one branch of the content tree.
    /// </summary>
    /// <param name="node">The selected hierarchy row.</param>
    private void SelectNode(ContentEditorTreeNode node)
    {
        if (node.CreationCatalog != null)
        {
            if (node.CreationParent != null)
                AddPlanet(node.CreationParent);
            else
                AddRecord(node.CreationCatalog, node.CreationFactionInstanceID);
            return;
        }
        if (node.Record != null)
        {
            SelectRecord(node.Record, node, prepare: ToggleBranch);
        }
        else if (node.Catalog?.IsMap == true)
        {
            SelectRecord(node.Catalog.DocumentRecord, node, prepare: ToggleBranch);
        }
        else
        {
            ToggleBranch();
            RenderRecords(revealSelection: false);
        }

        void ToggleBranch() => navigation.Toggle(node);
    }

    /// <summary>
    /// Opens a window's interface workspace with its owning faction selected.
    /// </summary>
    /// <param name="pageKey">The interface page or shared-header page to open.</param>
    /// <param name="themeKey">The faction theme selected by the shortcut.</param>
    private void OpenInterfaceWorkspace(string pageKey, string themeKey)
    {
        ContentEditorTreeNode page = navigation.Find(pageKey);
        if (page?.Record == null)
            return;
        SelectRecord(
            page.Record,
            page,
            tab: page.Key.StartsWith("factions/", StringComparison.Ordinal) ? "Colors" : null,
            prepare: () =>
                form.SetInterfaceScope(
                    themeKey,
                    selectFactionArtwork: selectedPage?.Key.StartsWith(
                        "factions/",
                        StringComparison.Ordinal
                    ) == true
                        && page.InterfaceCategory
                            == ContentEditorContentSections.PlanetSectorCategory
                )
        );
    }

    /// <summary>
    /// Opens faction interfaces centrally while retaining ordinary unit artwork in place.
    /// </summary>
    private void OpenArtworkSection()
    {
        if (selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) != true)
        {
            ShowSection("Artwork");
            return;
        }
        ContentPackEditorRecord theme = selectedPage.RelatedRecords.FirstOrDefault(record =>
            record.Kind == nameof(FactionTheme)
        );
        string category = form.LastInterfaceCategory ?? "Defense window";
        bool neutral = FactionThemes.IsNeutral(theme?.Element.Element("FactionInstanceID")?.Value);
        string[] categories =
            theme
                ?.GetFields()
                .Where(field =>
                    ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                )
                .Select(ContentEditorContentSections.FactionArtworkCategory)
                .Distinct()
                .ToArray()
            ?? Array.Empty<string>();
        if (!categories.Contains(category))
            category = categories.Contains("Planet sector")
                ? "Planet sector"
                : categories.FirstOrDefault() ?? category;
        ContentEditorTreeNode page =
            (
                category == form.LastInterfaceCategory
                    ? navigation.Find(form.LastInterfacePageKey)
                    : null
            )
            ?? navigation.Find(ContentEditorContentSections.GetInterfacePageKey(category))
            ?? navigation
                .Find("interfaces")
                ?.Children.FirstOrDefault(node => node.InterfaceCategory != null);
        if (page != null)
            OpenInterfaceWorkspace(page.Key, theme?.Key);
    }

    /// <summary>
    /// Opens the shared Missions workspace with the current faction selected.
    /// </summary>
    private void OpenFactionMissions()
    {
        ContentPackEditorRecord theme = selectedPage?.RelatedRecords.FirstOrDefault(record =>
            record.Kind == nameof(FactionTheme)
        );
        ContentEditorTreeNode page =
            theme == null
                ? null
                : navigation
                    .Find("missions")
                    ?.Children.FirstOrDefault(mission =>
                        mission
                            .GetAvailableMissionPresentations()
                            .Any(scope => scope.Theme == theme)
                    );
        if (page == null)
            return;
        SelectRecord(
            page.Record,
            page,
            tab: "General",
            prepare: () =>
            {
                searchInput.SetTextWithoutNotify(string.Empty);
                form.SetMissionScope(page, theme.Key);
            }
        );
    }

    /// <summary>
    /// Filters the current navigation tree as the author types.
    /// </summary>
    /// <param name="text">The entered filter.</param>
    private void HandleSearchChanged(string text)
    {
        if (project != null)
            RenderRecordRows(navigation.GetRows(text, advancedEditing), revealSelection: false);
    }

    /// <summary>
    /// Removes the navigation filter and reveals the selected entry in its hierarchy.
    /// </summary>
    private void ClearSearch()
    {
        searchInput.SetTextWithoutNotify(string.Empty);
        RenderRecords();
    }

    /// <summary>
    /// Expands a disclosure control without changing the selected entry.
    /// </summary>
    /// <param name="node">The branch to expand or collapse.</param>
    private void ToggleBranch(ContentEditorTreeNode node)
    {
        navigation.Toggle(node);
        RenderRecords(revealSelection: false);
    }

    /// <summary>
    /// Renders the sidebar from the current hierarchy and filter.
    /// </summary>
    /// <param name="revealSelection">Whether to scroll to the selected record instead of retaining the viewport.</param>
    private void RenderRecords(bool revealSelection = true)
    {
        if (project == null)
            return;
        RenderRecordRows(navigation.GetRows(searchInput.text, advancedEditing), revealSelection);
    }

    /// <summary>
    /// Applies the visible navigation rows through the shared selectable-list control.
    /// </summary>
    /// <param name="rows">The current expanded or filtered rows.</param>
    /// <param name="revealSelection">Whether to scroll to the selected record instead of retaining the viewport.</param>
    private void RenderRecordRows(IReadOnlyList<ContentEditorTreeNode> rows, bool revealSelection)
    {
        string filter = searchInput.text;
        bool hasText = !string.IsNullOrEmpty(filter);
        bool allowDisclosure = string.IsNullOrWhiteSpace(filter);
        if (clearSearchButton.gameObject.activeSelf != hasText)
            clearSearchButton.gameObject.SetActive(hasText);
        RectTransform viewport = searchInput.textViewport;
        Vector2 offset = viewport.offsetMax;
        float rightInset = hasText ? -62 : -8;
        if (offset.x != rightInset)
            viewport.offsetMax = new Vector2(rightInset, offset.y);
        recordList.Render(
            rows,
            rows.Count * 36,
            36,
            false,
            36,
            (row, node, index) =>
            {
                row.Render(
                    node,
                    index,
                    IsSelected(node),
                    hasText || navigation.IsExpanded(node),
                    assets,
                    allowDisclosure ? ToggleBranch : null
                );
                if (ContentEditorInterfaceThumbnails.Supports(node))
                {
                    bool ready = interfaceThumbnails.TryGet(node, out Texture2D image);
                    row.SetInterfaceThumbnail(image);
                    interfaceThumbnailsPending |=
                        !ready && ContentEditorInterfaceThumbnails.CanCapture;
                }
            },
            revealSelection ? (node, _) => IsSelected(node) : null
        );
    }

    /// <summary>
    /// Captures at most one missing visible interface thumbnail each frame.
    /// </summary>
    private void RenderNextInterfaceThumbnail()
    {
        if (project == null || !projectWorkspace.activeInHierarchy)
            return;
        if (interfaceThumbnailRevision != project.EditRevision)
            InvalidateInterfaceThumbnails(pageKey: null);
        if (!interfaceThumbnailsPending)
            return;

        foreach (ContentEditorRecordRowView row in recordList.Rows)
        {
            ContentEditorTreeNode page = row.Node;
            if (
                !row.isActiveAndEnabled
                || !ContentEditorInterfaceThumbnails.Supports(page)
                || interfaceThumbnails.TryGet(page, out _)
            )
                continue;

            Texture2D image = interfaceThumbnails.Capture(
                page,
                parent => form.CreateInterfaceThumbnail(page, parent, project, assets)
            );
            if (row.isActiveAndEnabled && row.Node?.Key == page.Key)
                row.SetInterfaceThumbnail(image);
            return;
        }
        interfaceThumbnailsPending = false;
    }

    /// <summary>
    /// Distinguishes logical rules pages that share the same authored XML record.
    /// </summary>
    /// <param name="node">The row being rendered.</param>
    /// <returns>Whether this row represents the selected page.</returns>
    private bool IsSelected(ContentEditorTreeNode node)
    {
        if (selectedPage?.Key == node.Key)
            return true;
        return node.Record != null
            && node.Record.Element == selectedRecord?.Element
            && (selectedPage == null || selectedPage.Key == node.Key);
    }

    /// <summary>
    /// Presents history and record operations.
    /// </summary>
    private void ShowEditMenu()
    {
        ShowMenu(
            editButton,
            new ContentEditorMenuCommand(
                "Undo",
                () => UndoRequested?.Invoke(),
                project?.CanUndo == true || CanUndoText,
                shortcut: ShortcutModifier + "+Z"
            ),
            new ContentEditorMenuCommand(
                "Redo",
                () => RedoRequested?.Invoke(),
                project?.CanRedo == true || CanRedoText,
                shortcut: ShortcutModifier == "Cmd" ? "Cmd+Shift+Z" : "Ctrl+Y"
            ),
            new ContentEditorMenuCommand(
                "Duplicate",
                DuplicateRecord,
                duplicateButton.interactable
            ),
            new ContentEditorMenuCommand("Delete", ConfirmDeleteRecord, deleteButton.interactable)
        );
    }

    /// <summary>
    /// Applies an editor presentation without committing or rebuilding any current input draft.
    /// </summary>
    /// <param name="mode">The light or dark palette.</param>
    public void SetColorMode(ContentEditorColorMode mode) => appearance.SetMode(mode);

    /// <summary>
    /// Changes the content size without scaling application menu text.
    /// </summary>
    /// <param name="amount">The signed scale adjustment.</param>
    public void ZoomContent(float amount) => workbenchLayout.SetZoom(workbenchLayout.Zoom + amount);

    /// <summary>
    /// Restores application presentation independently of the currently open content pack.
    /// </summary>
    /// <param name="settings">The saved application preferences.</param>
    public void ApplySettings(ContentEditorSettings settings)
    {
        codeNoticeAcknowledged = settings.CodeNoticeAcknowledged;
        SetColorMode(settings.ColorMode);
        SetEditingMode(settings.AdvancedEditing);
        workbenchLayout.SetZoom(settings.Zoom);
        workbenchLayout.SetSplit(settings.Split);
        ApplyContentZoom();
    }

    /// <summary>
    /// Switches tools after resolving any input left in the current editing context.
    /// </summary>
    /// <param name="option">The selected editing mode.</param>
    private void RequestEditingMode(int option)
    {
        bool advanced = option == 1;
        editingMode.SetValueWithoutNotify(advancedEditing ? 1 : 0);
        if (advancedEditing == advanced || !TryLeaveInspector(() => RequestEditingMode(option)))
            return;

        SetEditingMode(advanced);
        if (!advanced && !ContentEditorNavigation.IsNormalSelection(selectedRecord, selectedPage))
        {
            searchInput.SetTextWithoutNotify(string.Empty);
            ContentEditorTreeNode firstPage = navigation.FirstNormalPage();
            SelectRecord(firstPage?.Record, firstPage);
        }
        else if (selectedRecord != null)
            RenderFields(rebind: false);
        if (navigation.GetRows(searchInput.text, advancedEditing).Count == 0)
            searchInput.SetTextWithoutNotify(string.Empty);
        RenderRecords(revealSelection: false);
        EditingModeChanged?.Invoke(advanced);
    }

    /// <summary>
    /// Updates the active authoring controls without writing the user's saved preference.
    /// </summary>
    /// <param name="advanced">Whether advanced tools should be visible.</param>
    private void SetEditingMode(bool advanced)
    {
        advancedEditing = advanced;
        editingMode.SetValueWithoutNotify(advanced ? 1 : 0);
        if (project != null)
            UpdateCreationActions();
    }

    /// <summary>
    /// Places the sidebar controls using only the space required by the current project.
    /// </summary>
    private void UpdateCreationActions()
    {
        bool canCreate = navigation.GetCreationCatalogs(advancedEditing).Count > 0;
        addUnitButton.gameObject.SetActive(canCreate);
        int top = project.Mod?.ClientOnly == true ? 0 : 42;
        UILayout.SetTopStretchRect(
            (RectTransform)searchInput.transform,
            0,
            top,
            canCreate ? 90 : 18,
            34
        );
        ((RectTransform)expandAllButton.transform).anchoredPosition = new Vector2(0, -top - 42);
        ((RectTransform)collapseAllButton.transform).anchoredPosition = new Vector2(4, -top - 42);
        ((RectTransform)recordScroll.transform).offsetMax = new Vector2(0, -top - 76);
    }

    /// <summary>
    /// Applies the current workbench zoom to content outside the editing panes.
    /// </summary>
    private void ApplyContentZoom()
    {
        modManager.SetContentZoom(workbenchLayout.Zoom);
        packDialog.SetContentZoom(workbenchLayout.Zoom);
        publishing.SetContentZoom(workbenchLayout.Zoom);
        OnRectTransformDimensionsChange();
    }

    /// <summary>
    /// Publishes explicit layout edits without treating a window resize as a preference change.
    /// </summary>
    private void HandleWorkbenchChanged()
    {
        ApplyContentZoom();
        LayoutChanged?.Invoke(workbenchLayout.Zoom, workbenchLayout.Split);
    }

    /// <summary>
    /// Opens the installed library through the application controller.
    /// </summary>
    private void RequestLibrary() => ModManagerRequested?.Invoke(ContentEditorPage.Library);

    /// <summary>
    /// Opens community browsing through the application controller.
    /// </summary>
    private void RequestBrowse() => ModManagerRequested?.Invoke(ContentEditorPage.Browse);

    /// <summary>
    /// Selects the active shared navigation item without changing any project data.
    /// </summary>
    /// <param name="page">The selected toolkit workspace.</param>
    internal void SetWorkspaceNavigation(ContentEditorPage page)
    {
        menu.TryCancel();
        bool authoring = page == ContentEditorPage.Projects && editingProject;
        if (!authoring && projectWorkspace.activeSelf)
            StopAudioPreview();
        projectLabel.gameObject.SetActive(authoring);
        publishButton.gameObject.SetActive(authoring);
        editingMode.gameObject.SetActive(authoring && project?.Mod?.ClientOnly != true);
        editButton.interactable = authoring;
        testButton.interactable = authoring;
        RefreshCodeMenu();
        foreach (
            (Button button, bool selected) in new[]
            {
                (libraryButton, page == ContentEditorPage.Library),
                (browseButton, page == ContentEditorPage.Browse),
                (projectsButton, page == ContentEditorPage.Projects),
            }
        )
        {
            TMP_Text label = button.GetComponentInChildren<TMP_Text>();
            label
                .GetComponent<ContentEditorColorBinding>()
                .SetRole(
                    selected ? ContentEditorColorRole.Accent : ContentEditorColorRole.TextButton
                );
            label.fontStyle = selected ? FontStyles.Bold : FontStyles.Normal;
            if (selected)
                navigationIndicator.SetParent(button.transform, false);
        }
        if (page != ContentEditorPage.Projects)
        {
            projectWorkspace.SetActive(false);
            welcomePane.SetActive(false);
        }
    }

    /// <summary>
    /// Restores the project page that was visible before opening Library or Browse.
    /// </summary>
    private void RestoreProjectPage()
    {
        if (editingProject)
            EditCurrentProject();
        else
            ShowProjects();
    }

    /// <summary>
    /// Shows the open project alongside the existing New and Open actions.
    /// </summary>
    internal void ShowProjects()
    {
        menu.TryCancel();
        modManager.Hide();
        editingProject = false;
        SetWorkspaceNavigation(ContentEditorPage.Projects);
        projectWorkspace.SetActive(false);
        welcomePane.SetActive(true);
        projects.SetCurrentProject(project);
        ProjectsRequested?.Invoke();
        OnRectTransformDimensionsChange();
        projectsPage.SetContentHeight(projectHub.sizeDelta.y, true);
    }

    /// <summary>
    /// Returns to the current project's existing editor without recreating its controls.
    /// </summary>
    internal void EditCurrentProject()
    {
        if (project == null)
        {
            ShowProjects();
            return;
        }
        menu.TryCancel();
        modManager.Hide();
        editingProject = true;
        SetWorkspaceNavigation(ContentEditorPage.Projects);
        welcomePane.SetActive(false);
        projectWorkspace.SetActive(true);
    }

    /// <summary>
    /// Admits authoring commands once installed content is no longer being changed.
    /// </summary>
    /// <returns>Whether the project command may continue.</returns>
    private bool TryUseProjects()
    {
        if (packageOperationActive)
            return false;
        EditCurrentProject();
        return true;
    }

    /// <summary>
    /// Reflows the projects overview within the available space at the shared content zoom.
    /// </summary>
    private void OnRectTransformDimensionsChange()
    {
        if (
            projectHub == null
            || welcomePane == null
            || workbenchLayout == null
            || projects == null
        )
            return;
        Rect available = ((RectTransform)welcomePane.transform).rect;
        float zoom = workbenchLayout.Zoom;
        if (projectsPage == null)
            return;
        Vector2 size = ContentEditorWorkbenchLayout.PageSize(available, zoom);
        RectTransform page = (RectTransform)projectsPage.transform;
        page.localScale = Vector3.one * zoom;
        page.sizeDelta = new Vector2(size.x + 16, size.y);
        projectHub.sizeDelta = new Vector2(size.x, Mathf.Max(480, size.y));
        projectsPage.SetContentHeight(projectHub.sizeDelta.y);
        projects.SetViewport(projectHub.sizeDelta);
    }

    /// <summary>
    /// Opens publishing for the current project through its existing controller.
    /// </summary>
    private void RequestPublishing()
    {
        menu.TryCancel();
        if (TryUseProjects())
            PublishingRequested?.Invoke();
    }

    /// <summary>
    /// Shows package operations across every page while protecting project file references.
    /// </summary>
    /// <param name="message">The current operation or completion message.</param>
    /// <param name="progress">The completed fraction.</param>
    /// <param name="active">Whether package files are being changed.</param>
    internal void RenderPackageOperation(string message, float progress, bool active)
    {
        packageOperationActive = active;
        projects.SetEditingEnabled(!active);
        packageNotice.Show(message);
        packageProgress.fillAmount = Mathf.Clamp01(progress);
        packageProgressTrack.SetActive(active);
        cancelPackageButton.gameObject.SetActive(active);
        projectInteraction.interactable = !active;
        projectInteraction.blocksRaycasts = !active;
        newPackButton.interactable = !active;
        openPackButton.interactable = !active;
        publishButton.interactable = !active && project != null;
    }

    /// <summary>
    /// Requests cancellation through the application-owned package operation.
    /// </summary>
    private void CancelPackageOperation() => CancelPackageOperationRequested?.Invoke();

    /// <summary>
    /// Presents a package operation or corrective action using the toolkit's existing dialog.
    /// </summary>
    /// <param name="message">The package operation and available action.</param>
    /// <param name="label">The action named on the confirmation button.</param>
    /// <param name="action">The selected operation.</param>
    /// <param name="note">Optional emphasis below the explanation.</param>
    internal void ShowPackageAction(string message, string label, Action action, string note) =>
        confirmation.Show(message, label, action, noteText: note, plainText: true);

    /// <summary>
    /// Presents the package failure and any available correction.
    /// </summary>
    /// <param name="message">The failure explanation.</param>
    /// <param name="label">The corrective action's visible label.</param>
    /// <param name="action">The correction to perform.</param>
    /// <param name="note">Additional decision context.</param>
    private void ShowPackageFailure(string message, string label, Action action, string note)
    {
        packageNotice.Show(message, label, action);
        confirmation.Show(
            message,
            label,
            action,
            cancelText: action == null ? "Close" : "Cancel",
            noteText: note,
            focusCancel: action == null,
            plainText: true
        );
    }

    /// <summary>
    /// Offers the installed-content recovery route while preserving the open project and publishing draft.
    /// </summary>
    /// <param name="message">The concise missing-pack explanation.</param>
    /// <param name="label">The available recovery action.</param>
    /// <param name="recover">Installs a known source or opens focused search results.</param>
    /// <param name="import">Optionally imports the required release from a local archive.</param>
    /// <param name="note">Additional source or download information.</param>
    internal void ShowMissingPack(
        string message,
        string label = "Open mod manager",
        Action recover = null,
        Action import = null,
        string note = null
    )
    {
        HideNotice();
        confirmation.Show(
            message,
            label,
            () => BeginPackageRecovery(recover ?? RequestBrowse),
            import == null ? null : "Import from file",
            import == null ? null : () => BeginPackageRecovery(import),
            cancelText: "Cancel",
            noteText: note,
            plainText: true
        );
    }

    /// <summary>
    /// Preserves a publishing draft before starting dependency recovery without replacing the open project.
    /// </summary>
    /// <param name="recover">The selected recovery action.</param>
    private void BeginPackageRecovery(Action recover)
    {
        if (publishing.IsOpen)
        {
            publishing.TryCancel();
            if (publishing.IsOpen)
                return;
        }
        packDialog.Hide();
        if (connection.IsOpen)
            connection.Hide();
        recover();
    }

    /// <summary>
    /// Presents the one-time alpha compatibility notice with an explicit acknowledgement.
    /// </summary>
    /// <param name="confirmed">Persists the user's acknowledgement.</param>
    public void ShowAlphaNotice(Action confirmed) =>
        ShowCompatibilityNotice(
            "This editor is in alpha.\n\nProjects may require updates between releases.",
            confirmed
        );

    /// <summary>
    /// Closes the release form only after Thunderstore confirms the submitted version.
    /// </summary>
    /// <param name="message">The confirmed release and any local persistence issue.</param>
    /// <param name="openPage">Opens the confirmed release page.</param>
    /// <param name="warnings">The validation warnings available for review.</param>
    internal void ShowPublishedRelease(
        string message,
        Action openPage,
        IReadOnlyList<string> warnings
    )
    {
        publishing.Hide();
        RenderStatus(message, false);
        confirmation.Show(
            message,
            "View release",
            openPage,
            warnings.Count == 1 ? "1 warning" : $"{warnings.Count} warnings",
            warnings.Count > 0 ? () => ShowValidationWarning(warnings, 0) : null,
            title: "Release published",
            cancelText: "Close",
            focusCancel: true,
            plainText: true
        );
    }

    /// <summary>
    /// Requires explicit confirmation before continuing past a compatibility warning.
    /// </summary>
    /// <param name="message">The warning to display.</param>
    /// <param name="confirmed">The operation to resume on confirmation.</param>
    private void ShowCompatibilityNotice(string message, Action confirmed) =>
        confirmation.Show(message, "Confirm", confirmed, allowCancel: false, title: "WARNING");

    /// <summary>
    /// Displays successful validation or export with reviewable, non-blocking warnings.
    /// </summary>
    /// <param name="message">The successful operation's result.</param>
    /// <param name="warnings">Warnings from the effective staged content.</param>
    public void RenderValidationResult(string message, IReadOnlyList<string> warnings)
    {
        string count = warnings.Count == 1 ? "1 warning." : $"{warnings.Count} warnings.";
        RenderStatus(warnings.Count == 0 ? message : $"{message} {count}", false);
        if (warnings.Count > 0)
            ShowValidationWarning(warnings, 0);
    }

    /// <summary>
    /// Displays the validation issues and how to reach each affected setting.
    /// </summary>
    /// <param name="issues">The rejected fields and their contextual messages.</param>
    /// <param name="projectSaved">Whether the project was saved with these errors.</param>
    internal void RenderValidationErrors(
        IReadOnlyList<ContentEditorValidationIssue> issues,
        bool projectSaved = false
    )
    {
        if (issues.Count == 1)
        {
            RenderValidationIssue(issues[0], projectSaved, keepOpen: true);
            return;
        }
        string count = $"{issues.Count} validation errors.";
        RenderStatus(projectSaved ? "Project saved with " + count : count, true);
        validationList.Show(issues, issue => ValidationIssueRequested?.Invoke(issue));
        validationToggleButton.gameObject.SetActive(true);
        SetValidationIssuesExpanded(true);
    }

    /// <summary>
    /// Shows non-blocking deprecated fields in the navigable validation list.
    /// </summary>
    /// <param name="issues">The deprecated fields found in authored XML.</param>
    /// <param name="message">The preceding operation result to keep visible.</param>
    /// <param name="otherWarnings">Warnings without a corresponding editable field.</param>
    internal void RenderDeprecatedFieldWarnings(
        IReadOnlyList<ContentEditorValidationIssue> issues,
        string message = null,
        IReadOnlyList<string> otherWarnings = null
    )
    {
        if (issues.Count == 0)
            return;
        int count = issues.Count + (otherWarnings?.Count ?? 0);
        RenderStatus(
            (message + (count == 1 ? " 1 warning." : $" {count} warnings.")).TrimStart(),
            false
        );
        var entries = otherWarnings is { Count: > 0 }
            ? issues
                .Concat(
                    otherWarnings.Select(warning => new ContentEditorValidationIssue(
                        new InvalidOperationException(warning)
                    ))
                )
                .ToArray()
            : issues;
        validationList.Show(entries, issue => ValidationIssueRequested?.Invoke(issue));
        validationToggleButton.gameObject.SetActive(true);
        SetValidationIssuesExpanded(true);
    }

    /// <summary>
    /// Switches between the compact validation summary and its complete issue list.
    /// </summary>
    private void ToggleValidationIssues()
    {
        SetValidationIssuesExpanded(!validationList.IsExpanded);
    }

    /// <summary>
    /// Resizes the operation notice for either its compact summary or expanded validation list.
    /// </summary>
    /// <param name="expanded">Whether the validation issue rows should be visible.</param>
    private void SetValidationIssuesExpanded(bool expanded)
    {
        validationList.SetExpanded(expanded);
        validationToggleText.text = expanded ? "Hide" : "Show";
        ((RectTransform)notice.transform).SetSizeWithCurrentAnchors(
            RectTransform.Axis.Vertical,
            58 + (expanded ? validationList.VisibleHeight : 0)
        );
    }

    /// <summary>
    /// Presents one warning at a time so large packs cannot overflow a fixed dialog.
    /// </summary>
    /// <param name="warnings">The operation's completed warning list.</param>
    /// <param name="index">The warning to display.</param>
    private void ShowValidationWarning(IReadOnlyList<string> warnings, int index)
    {
        bool hasNext = index + 1 < warnings.Count;
        confirmation.Show(
            warnings[index],
            hasNext ? "Next" : "Close",
            () =>
            {
                if (hasNext)
                    ShowValidationWarning(warnings, index + 1);
            },
            title: $"Project warning {index + 1} of {warnings.Count}"
        );
    }

    /// <summary>
    /// Routes desktop key events through the same intents as menu actions, including rapid repeats.
    /// </summary>
    /// <param name="key">The incoming native key event.</param>
    /// <returns>Whether the editor consumed the shortcut.</returns>
    public bool HandleKeyboardShortcut(Event key)
    {
        if (
            publishing.IsOpen
            && workbench.interactable
            && publishing.ImageCrop.HandleKeyboardShortcut(key)
        )
            return true;
        if (
            key?.type == EventType.KeyDown
            && key.keyCode == KeyCode.Escape
            && workbench.interactable
        )
        {
            bool handled = TryCancel();
            if (handled)
                key.Use();
            return handled;
        }
        if (modManager.PackRecovery.IsOpen)
            return workbench.interactable
                && key?.type == EventType.KeyDown
                && (key.control || key.command)
                && !key.alt
                && TryZoom(key);
        if (
            !packDialog.IsOpen
            && modManager.IsOpen
            && workbench.interactable
            && modManager.HandleKeyboardShortcut(key)
        )
            return true;
        if (artworkWorkspace.gameObject.activeSelf && workbench.interactable)
            return !confirmation.gameObject.activeSelf
                && artworkWorkspace.HandleKeyboardShortcut(key);
        if (
            !workbench.interactable
            || (publishing.IsOpen && publishing.ImageCrop.IsOpen)
            || connection.IsOpen
            || selectionDialog.IsOpen
            || confirmation.gameObject.activeSelf
            || imagePreview.gameObject.activeSelf
        )
            return false;
        bool shortcut = key?.type == EventType.KeyDown && (key.control || key.command) && !key.alt;
        if (shortcut && TryZoom(key))
            return true;
        if (packDialog.IsOpen || publishing.IsOpen)
            return false;
        if (
            key?.type == EventType.KeyDown
            && key.keyCode is KeyCode.Delete or KeyCode.Backspace
            && !key.control
            && !key.command
            && !key.alt
            && !menu.Open
            && !modManager.IsOpen
            && !HasTextFocus
            && eventEditor?.TryDeleteSelectedCards() == true
        )
        {
            key.Use();
            return true;
        }
        if (TryNudgePreview(key))
            return true;
        if (!shortcut)
            return false;
        // Only the visible authoring workspace owns project history.
        if (key.keyCode is KeyCode.Z or KeyCode.Y && !projectWorkspace.activeSelf)
        {
            var history = FocusedTextInput()?.GetComponent<TextInputHistory>();
            if (key.keyCode == KeyCode.Y || key.shift)
                history?.Redo();
            else
                history?.Undo();
            key.Use();
            return true;
        }
        Action action = key.keyCode switch
        {
            KeyCode.Z when key.shift => () => RedoRequested?.Invoke(),
            KeyCode.Z => () => UndoRequested?.Invoke(),
            KeyCode.Y => () => RedoRequested?.Invoke(),
            KeyCode.B
                when codeButton.gameObject.activeSelf
                    && new ContentEditorCodeProject(project).Exists => () =>
                UseCode(() => BuildRequested?.Invoke()),
            KeyCode.S => () => SaveRequested?.Invoke(),
            KeyCode.V when key.shift && project != null => () => ValidateRequested?.Invoke(),
            KeyCode.O => RequestOpenPack,
            KeyCode.N => ShowNewProjectDialog,
            KeyCode.W => () => CloseRequested?.Invoke(),
            _ => null,
        };
        if (action == null)
            return false;
        if (key.keyCode == KeyCode.N || TryUseProjects())
            action();
        key.Use();
        return true;
    }

    /// <summary>
    /// Handles shared zoom shortcuts without dispatching project commands behind a dialog.
    /// </summary>
    /// <param name="key">A modified key press routed to the editor.</param>
    /// <returns>Whether a zoom command consumed the event.</returns>
    private bool TryZoom(Event key)
    {
        float? change = key.keyCode switch
        {
            KeyCode.Equals or KeyCode.Plus or KeyCode.KeypadPlus => 0.1f,
            KeyCode.Minus or KeyCode.KeypadMinus => -0.1f,
            KeyCode.Alpha0 or KeyCode.Keypad0 => 1 - workbenchLayout.Zoom,
            _ => null,
        };
        if (!change.HasValue)
            return false;
        ZoomContent(change.Value);
        key.Use();
        return true;
    }

    /// <summary>
    /// Presents content sizing and appearance commands with their keyboard shortcuts.
    /// </summary>
    private void ShowViewMenu()
    {
        ShowMenu(
            viewButton,
            new ContentEditorMenuCommand(
                "Zoom",
                children: new[]
                {
                    new ContentEditorMenuCommand(
                        "Zoom in",
                        () => ZoomContent(0.1f),
                        shortcut: ShortcutModifier + "+Plus",
                        isApplicationCommand: true
                    ),
                    new ContentEditorMenuCommand(
                        "Zoom out",
                        () => ZoomContent(-0.1f),
                        shortcut: ShortcutModifier + "+Minus",
                        isApplicationCommand: true
                    ),
                    new ContentEditorMenuCommand(
                        "Actual size (100%)",
                        () => ZoomContent(1 - workbenchLayout.Zoom),
                        shortcut: ShortcutModifier + "+0",
                        isApplicationCommand: true
                    ),
                }
            ),
            new ContentEditorMenuCommand(
                "Theme",
                children: Enum.GetValues(typeof(ContentEditorColorMode))
                    .Cast<ContentEditorColorMode>()
                    .Select(mode => new ContentEditorMenuCommand(
                        mode switch
                        {
                            ContentEditorColorMode.Dark => "Dark side",
                            ContentEditorColorMode.Light => "Light side",
                            _ => mode.ToString(),
                        },
                        () =>
                        {
                            SetColorMode(mode);
                            ColorModeChanged?.Invoke(mode);
                        },
                        isChecked: mode == ColorMode,
                        isApplicationCommand: true
                    ))
                    .ToArray()
            )
        );
    }

    /// <summary>
    /// Shows the code menu only for an editable gameplay mod.
    /// </summary>
    private void RefreshCodeMenu()
    {
        bool visible =
            editingProject
            && testButton.interactable
            && ContentEditorCodeProject.Available(project);
        var rect = (RectTransform)testButton.transform;
        var anchor = (RectTransform)codeButton.transform;
        rect.anchoredPosition =
            anchor.anchoredPosition
            + (
                visible
                    ? anchor.anchoredPosition
                        - ((RectTransform)viewButton.transform).anchoredPosition
                    : Vector2.zero
            );
        codeButton.gameObject.SetActive(visible);
    }

    /// <summary>
    /// Warns on the first intentional use of C# tools, leaving menu hover navigation uninterrupted.
    /// </summary>
    /// <param name="action">The menu or command the author requested.</param>
    private void UseCode(Action action)
    {
        if (codeNoticeAcknowledged)
        {
            action();
            return;
        }

        menu.Reset();
        ShowCompatibilityNotice(
            "C# modding is experimental. The modding API and underlying game code are likely to change between releases."
                + "\n\nKeep a copy of your source code. Future updates may require you to modify and rebuild your mod.",
            () =>
            {
                codeNoticeAcknowledged = true;
                CodeNoticeAcknowledged?.Invoke();
                action();
            }
        );
    }

    /// <summary>
    /// Offers creation first, then editing and compilation in the shared menu strip.
    /// </summary>
    private void ShowCodeMenu()
    {
        if (!ContentEditorCodeProject.Available(project))
            return;
        var code = new ContentEditorCodeProject(project);
        if (!code.Exists)
        {
            ShowMenu(
                codeButton,
                new ContentEditorMenuCommand(
                    "Create C# project\u2026",
                    () =>
                        confirmation.Show(
                            "Create a C# project in this mod's Source folder? Test and export will build it automatically using the .NET SDK.",
                            "Create and open",
                            () => CreateCodeRequested?.Invoke(),
                            title: "Create C# project"
                        )
                )
            );
            return;
        }
        var apps = ContentEditorIde.Installed();
        string selected = ContentEditorIde.Preferred(apps);
        ShowMenu(
            codeButton,
            new ContentEditorMenuCommand(
                "Open in " + selected,
                () => OpenCodeRequested?.Invoke(null, false)
            ),
            new ContentEditorMenuCommand(
                "Open with",
                children: apps.Keys.Select(name => new ContentEditorMenuCommand(
                        name,
                        () => OpenCodeRequested?.Invoke(name, false),
                        isChecked: name == selected
                    ))
                    .ToArray()
            ),
            new ContentEditorMenuCommand(
                "Open source folder",
                () => OpenCodeRequested?.Invoke(null, true)
            ),
            new ContentEditorMenuCommand(
                "Build",
                () => BuildRequested?.Invoke(),
                shortcut: ShortcutModifier + "+B"
            ),
            new ContentEditorMenuCommand(
                "Clean",
                () => CleanCodeRequested?.Invoke(),
                enabled: System.IO.File.Exists(code.Output)
            )
        );
    }

    /// <summary>
    /// Offers the SDK download only when a code build needs it.
    /// </summary>
    internal void ShowMissingSdk() =>
        confirmation.Show(
            "Install the .NET SDK to build C# mods. Restart the editor after installation.",
            "Download SDK",
            () => Application.OpenURL("https://dotnet.microsoft.com/download"),
            title: ".NET SDK required"
        );

    /// <summary>
    /// Displays compiler messages in the same navigable list used for content errors.
    /// </summary>
    /// <param name="issues">The distinct build errors.</param>
    /// <param name="open">Opens a diagnostic in the selected code editor.</param>
    internal void RenderBuildErrors(
        IReadOnlyList<ContentEditorValidationIssue> issues,
        Action<ContentEditorValidationIssue> open
    )
    {
        RenderStatus(issues.Count == 1 ? "1 build error." : $"{issues.Count} build errors.", true);
        validationList.Show(issues, open);
        validationToggleButton.gameObject.SetActive(true);
        SetValidationIssuesExpanded(true);
    }

    /// <summary>
    /// Presents playable factions and test settings from the current authored scenario.
    /// </summary>
    private void ShowTestMenu()
    {
        if (project == null)
        {
            ShowMenu(
                testButton,
                new ContentEditorMenuCommand("Open a project first", enabled: false)
            );
            return;
        }
        ContentPackEditorRecord[] scenarios = catalogs
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "Scenario")
            .ToArray();
        ContentPackEditorRecord selected =
            scenarios.FirstOrDefault(record => record.ID == previewScenario)
            ?? scenarios.FirstOrDefault();
        previewScenario = selected?.ID;
        IReadOnlyDictionary<string, string> factions = project.GetFactionOptions();
        string[] playable =
            selected
                ?.Element.Element("PlayableFactionIDs")
                ?.Elements()
                .Select(element => element.Value)
                .ToArray()
            ?? Array.Empty<string>();
        List<ContentEditorMenuCommand> commands = playable
            .Select(id => new ContentEditorMenuCommand(
                "Play as " + (factions.TryGetValue(id, out string caption) ? caption : id),
                () =>
                    PlayRequested?.Invoke(
                        new ContentEditorPlayOptions(
                            previewScenario,
                            id,
                            previewSize,
                            previewDifficulty
                        )
                    )
            ))
            .ToList();
        if (commands.Count == 0)
            commands.Add(new ContentEditorMenuCommand("No playable factions", enabled: false));
        commands.Add(
            new ContentEditorMenuCommand(
                "Galaxy size: " + previewSize,
                children: Enum.GetValues(typeof(GameSize))
                    .Cast<GameSize>()
                    .Select(size => new ContentEditorMenuCommand(
                        size.ToString(),
                        () => previewSize = size,
                        isChecked: size == previewSize
                    ))
                    .ToArray()
            )
        );
        commands.Add(
            new ContentEditorMenuCommand(
                "Difficulty: " + previewDifficulty,
                children: Enum.GetValues(typeof(GameDifficulty))
                    .Cast<GameDifficulty>()
                    .Select(difficulty => new ContentEditorMenuCommand(
                        difficulty.ToString(),
                        () => previewDifficulty = difficulty,
                        isChecked: difficulty == previewDifficulty
                    ))
                    .ToArray()
            )
        );
        ShowMenu(testButton, commands.ToArray());
    }

    /// <summary>
    /// Selects a record and configures its property, artwork, or map inspector.
    /// </summary>
    /// <param name="record">The selected record.</param>
    /// <param name="page">The optional logical inspector page.</param>
    /// <param name="tab">The requested tab, or null to use the ordinary selection rules.</param>
    /// <param name="prepare">Updates navigation state once the current input is resolved.</param>
    private void SelectRecord(
        ContentPackEditorRecord record,
        ContentEditorTreeNode page = null,
        string tab = null,
        Action prepare = null
    )
    {
        ContentPackEditorRecord sector = record?.Kind switch
        {
            "PlanetSector" => record,
            "Planet" => ContentPackEditorProjector.GetParentSector(record),
            _ => null,
        };
        ShowRecord(record, page, sector, tab, prepare);
    }

    /// <summary>
    /// Presents a selected definition in the requested galaxy or sector context.
    /// </summary>
    /// <param name="record">The selected definition.</param>
    /// <param name="page">The optional logical inspector page.</param>
    /// <param name="sector">The sector to open, or null to retain the galaxy overview.</param>
    /// <param name="tab">The requested tab, or null to use the ordinary selection rules.</param>
    /// <param name="prepare">Updates navigation state once the current input is resolved.</param>
    private void ShowRecord(
        ContentPackEditorRecord record,
        ContentEditorTreeNode page,
        ContentPackEditorRecord sector,
        string tab = null,
        Action prepare = null
    )
    {
        if (!TryLeaveInspector(() => ShowRecord(record, page, sector, tab, prepare)))
            return;
        FinishMapEdit();
        StopAudioPreview();
        prepare?.Invoke();
        page ??= navigation.FindDocumentPage(record);
        if (
            !advancedEditing
            && project?.Mod?.ClientOnly != true
            && (!ContentEditorNavigation.IsNormalSelection(record, page) || !IsNormalSection(tab))
        )
            SetEditingMode(advanced: true);
        SelectionRequested?.Invoke(record, page, sector, tab);
    }

    /// <summary>
    /// Renders the controller-owned selection without deciding which object or tab is selected.
    /// </summary>
    /// <param name="data">The selected record and derived inspector context.</param>
    internal void RenderSelection(ContentPackEditorSelection data)
    {
        navigation.Render(catalogs, project.Mod?.ClientOnly == true);
        ContentPackEditorRecord record = data.Record;
        ContentEditorTreeNode page =
            data.Page == null ? null : navigation.Find(data.Page.Key) ?? data.Page;
        ContentPackEditorRecord sector = data.Sector;
        eventEditor?.Hide();
        selectedRecord = record;
        selectedPage = page;
        section = data.Section;
        workbenchLayout.SetReadableComponentScale(IsEditingComponents);
        if (
            !navigatingValidationIssue
            && section == "Interfaces"
            && selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) == true
        )
        {
            OpenArtworkSection();
            return;
        }
        BindInspectorXml();
        textRedoTarget = null;
        navigation.Reveal(record, page?.Key);
        bool isMap = record?.Catalog.IsMap == true;
        bool advanced = record != null && section == "Advanced";
        if (advanced && record.Kind != nameof(GameEvent))
            xml.Show();
        else
            xml.Hide();
        mapSector = sector;
        form.HidePreview();
        map.gameObject.SetActive(isMap && !advanced);
        tabRoot.gameObject.SetActive(record != null);
        form.gameObject.SetActive(record != null && !advanced);
        HideSectionReset();
        UpdateRecordActions();
        if (record == null)
        {
            recordTitle.text = "No matching entries";
            recordSubtitle.text = "Choose another category or faction, or clear the search.";
            return;
        }
        RefreshProjectState();
        if (record.Kind == nameof(GameEvent))
        {
            ShowEventConfiguration();
            RenderRecords();
            return;
        }
        RectTransform fieldRect = (RectTransform)form.transform;
        if (isMap && !advanced)
        {
            fieldRect.anchorMin = new Vector2(1, 0);
            fieldRect.anchorMax = Vector2.one;
            fieldRect.offsetMin = new Vector2(-360, 0);
            fieldRect.offsetMax = new Vector2(0, -136);
            RenderMap();
        }
        else
        {
            fieldRect.anchorMin = Vector2.zero;
            fieldRect.anchorMax = Vector2.one;
            fieldRect.offsetMin = Vector2.zero;
            fieldRect.offsetMax = new Vector2(0, -136);
        }
        RenderFields();
        RenderRecords();
    }

    /// <summary>
    /// Switches between the selected record's inspector tabs.
    /// </summary>
    /// <param name="name">The inspector section.</param>
    private void ShowSection(string name)
    {
        if (selectedRecord?.Kind == nameof(GameEvent))
        {
            if (
                section != name
                && (name == "Advanced" || name == "General" && eventEditor?.CanShowCanvas == true)
            )
                SectionRequested?.Invoke(name);
            return;
        }
        if (
            name == "Interfaces"
            && selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) == true
        )
        {
            OpenArtworkSection();
            return;
        }
        if (section == name || !TryLeaveInspector(() => ShowSection(name)))
            return;
        if (!advancedEditing && project.Mod?.ClientOnly != true && !IsNormalSection(name))
        {
            SetEditingMode(advanced: true);
            RenderRecords(revealSelection: false);
        }
        StopAudioPreview();
        SectionRequested?.Invoke(name);
    }

    /// <summary>
    /// Opens the ship's Model tab from the tab or the component preview.
    /// </summary>
    private void ShowModelSection() => ShowSection(ContentEditorContentSections.ModelSection);

    /// <summary>
    /// Displays the inspector tab selected by the workspace session.
    /// </summary>
    /// <param name="name">The inspector tab to present.</param>
    internal void RenderSection(string name)
    {
        section = name;
        workbenchLayout.SetReadableComponentScale(IsEditingComponents);
        RenderTabSelection();
        bool advanced = section == "Advanced";
        if (selectedRecord?.Kind == nameof(GameEvent))
        {
            eventEditor?.ShowSection(advanced, inspectorTop);
            return;
        }
        if (advanced)
        {
            if (
                selectedRecord?.Catalog.Document.IsModPackOverlay == true
                || selectedPage?.MissionID != null
                || selectedPage?.Key
                    is ContentEditorMainMenuSettings.PageKey
                        or ContentEditorContentSections.PlanetSectorWindowPageKey
                        or ContentEditorContentSections.PlanetWindowHeaderPageKey
                        or ContentEditorContentSections.ConfirmationWindowPageKey
            )
                BindInspectorXml();
            xml.Show();
        }
        else
            xml.Hide();
        form.gameObject.SetActive(!advanced);
        map.gameObject.SetActive(
            !advanced && name != "Encyclopedia" && selectedRecord?.Catalog.IsMap == true
        );
        if (selectedPage?.MissionID != null)
            RefreshProjectState();
        RenderFields();
    }

    /// <summary>
    /// Binds the XML for the current page, including optional authored main-menu layout.
    /// </summary>
    private void BindInspectorXml()
    {
        if (selectedPage?.Key == ContentEditorMainMenuSettings.PageKey)
            xml.BindScopes(ContentEditorMainMenuSettings.GetXmlScopes(project, selectedRecord));
        else if (selectedPage?.Key == ContentEditorContentSections.ConfirmationWindowPageKey)
        {
            XElement manifest = selectedRecord.Element;
            var scopes = new[]
            {
                (
                    manifest.Element(nameof(ContentPackDefinition.ConfirmationWindowArtwork)),
                    "Artwork"
                ),
                (
                    manifest.Element(nameof(ContentPackDefinition.ConfirmationMessageArea)),
                    "Message area"
                ),
            }
                .Where(scope => scope.Item1 != null)
                .Select(scope => new ContentEditorXmlScope(
                    selectedRecord,
                    scope.Item1,
                    scope.Item2
                ))
                .ToArray();
            xml.BindScopes(
                scopes.Length == 0
                    ? new[] { new ContentEditorXmlScope(selectedRecord, manifest, "Pack manifest") }
                    : scopes
            );
        }
        else if (
            selectedPage?.Key
            is ContentEditorContentSections.PlanetSectorWindowPageKey
                or ContentEditorContentSections.PlanetWindowHeaderPageKey
        )
        {
            string layoutName =
                selectedPage.Key == ContentEditorContentSections.PlanetSectorWindowPageKey
                    ? nameof(ContentPackDefinition.PlanetSectorWindowLayout)
                    : nameof(ContentPackDefinition.PlanetWindowHeaderLayout);
            XElement layout = selectedRecord.Element.Element(layoutName);
            xml.BindScopes(
                new[]
                {
                    new ContentEditorXmlScope(
                        selectedRecord,
                        layout ?? selectedRecord.Element,
                        layout == null ? "Pack manifest" : selectedPage.Caption
                    ),
                }
            );
        }
        else if (selectedPage?.MissionID != null)
            BindMissionXml();
        else if (selectedRecord?.Catalog.Document is { IsModPackOverlay: true } overlay)
            xml.BindScopes(
                new[]
                {
                    new ContentEditorXmlScope(
                        selectedRecord,
                        XElement.Parse(overlay.AuthoredText),
                        "Campaign changes",
                        isAuthoredDocument: true
                    ),
                }
            );
        else
            xml.Bind(selectedRecord, selectedPage?.Fields);
    }

    /// <summary>
    /// Opens the complete shared mission rules or the current reference article as one XML block.
    /// </summary>
    private void BindMissionXml()
    {
        ContentPackEditorRecord rules = selectedPage
            .Fields.FirstOrDefault(field => field.Record.Kind == nameof(GameConfig))
            ?.Record;
        if (
            rules == null
            && ContentPackEditorFieldSchema.MissionIDs.Contains(
                ContentEditorContentSections.GetMissionTypeID(selectedPage.MissionID)
            )
        )
            rules = catalogs.FirstOrDefault(catalog => catalog.Name == "Rules")?.DocumentRecord;
        XElement mission = rules
            ?.Element.Element(nameof(GameConfig.ProbabilityTables))
            ?.Element(nameof(GameConfig.ProbabilityTablesConfig.Mission));
        if (mission != null)
        {
            xml.BindScopes(
                new[] { new ContentEditorXmlScope(rules, mission, "Shared mission rules") }
            );
            return;
        }

        string themeKey = form.GetMissionScopeKey(selectedPage);
        ContentEditorMissionPresentation[] available = selectedPage
            .GetAvailableMissionPresentations()
            .ToArray();
        ContentEditorMissionPresentation presentation =
            available.FirstOrDefault(scope => scope.Theme?.Key == themeKey)
            ?? available.FirstOrDefault();
        ContentPackEditorRecord article = (
            presentation?.Fields ?? Array.Empty<ContentPackEditorField>()
        )
            .Concat(selectedPage.Fields)
            .Select(field => field.Record)
            .FirstOrDefault(record => record.Kind == "EncyclopediaEntry");
        if (article != null)
            xml.BindScopes(
                new[]
                {
                    new ContentEditorXmlScope(
                        article,
                        article.Element,
                        article.Catalog.Faction + " · Encyclopedia article"
                    ),
                }
            );
        else
            xml.BindScopes(
                ContentEditorXmlScope
                    .Create(selectedRecord, presentation?.Fields ?? selectedPage.Fields)
                    .Take(1)
                    .ToArray()
            );
    }

    /// <summary>
    /// Displays a single mission XML block while retaining the current navigation page.
    /// </summary>
    /// <param name="scope">The authored block to show.</param>
    private void ShowMissionXml(ContentEditorXmlScope scope)
    {
        xml.BindScopes(new[] { scope });
        xml.Show();
        RefreshProjectState();
    }

    /// <summary>
    /// Marks the active inspector tab and omits media tabs with no relevant fields.
    /// </summary>
    private void RenderTabSelection()
    {
        if (selectedRecord == null)
            return;
        if (selectedPage?.IsAudio == true)
        {
            foreach (Transform tab in tabRoot)
                tab.gameObject.SetActive(false);
            HashSet<string> available = selectedPage
                .Fields.Select(ContentEditorAudioCatalog.Section)
                .ToHashSet();
            for (int i = 0; i < _audioTabs.Length; i++)
                _audioTabs[i].gameObject.SetActive(available.Contains(AudioSections[i]));
            ArrangeInspectorTabs(_audioTabs, AudioSections.ToArray());
            return;
        }
        foreach (Button tab in _audioTabs)
            tab.gameObject.SetActive(false);
        if (selectedRecord.Kind == nameof(GameEvent))
        {
            foreach (Transform tab in tabRoot)
                tab.gameObject.SetActive(
                    tab == propertiesTab.transform
                        || tab == advancedTab.transform && advancedEditing
                );
            propertiesTab.GetComponentInChildren<TMP_Text>().text = "General";
            ArrangeInspectorTabs(
                new[] { propertiesTab, advancedTab },
                new[] { "General", "Advanced" }
            );
            return;
        }

        propertiesTab.interactable = true;
        advancedTab.gameObject.SetActive(
            project.Mod?.ClientOnly != true
                && !selectedRecord.Catalog.Document.IsModManifest
                && selectedRecord.Kind != "PlanetSectors"
                && (
                    selectedPage?.InterfaceCategory == null
                    || selectedPage.Key
                        is ContentEditorContentSections.PlanetSectorWindowPageKey
                            or ContentEditorContentSections.PlanetWindowHeaderPageKey
                            or ContentEditorContentSections.ConfirmationWindowPageKey
                )
        );
        IReadOnlyList<ContentPackEditorField> fields = ContentEditorInspectorLayout.GetFields(
            selectedRecord
        );
        encyclopediaTab.gameObject.SetActive(
            ContentEditorContentSections.HasEncyclopedia(selectedRecord)
        );
        artworkTab.gameObject.SetActive(
            selectedRecord.Kind != "PlanetSectors"
                && selectedRecord.Kind != "EncyclopediaEntry"
                && fields.Any(field =>
                    field.IsMedia
                    && field.MediaType != ContentPackEditorMediaType.Audio
                    && (
                        selectedRecord.Kind != "ContentPack"
                        || field.MediaType != ContentPackEditorMediaType.Video
                    )
                    && !ContentEditorContentSections.IsEncyclopediaField(field)
                    && !ContentEditorContentSections.IsIdentityArtworkField(field)
                    && !ContentEditorPlanetArtwork.IsImageField(field)
                )
        );
        audioTab.gameObject.SetActive(
            selectedRecord.Kind is not ("PlanetSectors" or "ContentPack" or nameof(FactionTheme))
                && fields.Any(field => field.MediaType == ContentPackEditorMediaType.Audio)
        );
        modelTab.gameObject.SetActive(
            selectedPage?.Fields == null
                && selectedRecord.Kind is nameof(CapitalShip) or nameof(Starfighter)
        );
        componentsTab.gameObject.SetActive(modelTab.gameObject.activeSelf);
        if (selectedPage?.Fields != null)
        {
            encyclopediaTab.gameObject.SetActive(false);
            artworkTab.gameObject.SetActive(false);
            audioTab.gameObject.SetActive(false);
        }
        bool faction = selectedPage?.Key.StartsWith("factions/", StringComparison.Ordinal) == true;
        bool neutral = selectedPage?.Key == ContentEditorContentSections.NeutralThemePageKey;
        bool generation = selectedRecord.Kind == "GameGenerationConfig";
        bool mission = selectedPage?.MissionID != null;
        bool hasMissionRules = selectedPage?.HasMissionRules == true;
        cutscenesTab.gameObject.SetActive(
            faction && !neutral
                ? selectedPage.Fields.Any(field =>
                    ContentEditorContentSections.FactionSection(field)
                    == ContentEditorContentSections.CutscenesSection
                )
                : selectedPage?.Fields == null && selectedRecord.Kind == "ContentPack"
        );
        bool missionRulesOnly = hasMissionRules && selectedPage.MissionPresentations.Count == 0;
        artworkTab.GetComponentInChildren<TMP_Text>().text = faction ? "Interfaces" : "Artwork";
        interfaceLinkIcon.gameObject.SetActive(faction);
        RectTransform artworkLabel = artworkTab.GetComponentInChildren<TMP_Text>().rectTransform;
        artworkLabel.offsetMax = new Vector2(faction ? -26 : -8, artworkLabel.offsetMax.y);
        propertiesTab.GetComponentInChildren<TMP_Text>().text =
            selectedPage?.Key == ContentEditorContentSections.MapMarkersPageKey ? "Artwork"
            : selectedPage?.InterfaceCategory != null ? "Appearance"
            : faction ? "Faction"
            : mission ? "Artwork & text"
            : "General";
        defaultBackgroundsTab.GetComponentInChildren<TMP_Text>().text = "Default backgrounds";
        propertiesTab.gameObject.SetActive(
            !neutral
                && !generation
                && !missionRulesOnly
                && !(faction && project.Mod?.ClientOnly == true)
        );
        if (faction)
            artworkTab.gameObject.SetActive(
                selectedPage.Fields.Any(field =>
                    ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                )
            );
        defaultBackgroundsTab.gameObject.SetActive(
            faction
                && selectedPage.Fields.Any(ContentEditorContentSections.IsFactionBackgroundField)
        );
        colorsTab.gameObject.SetActive(
            faction
                && selectedPage.Fields.Any(field => field.Group == nameof(FactionTheme.ColorScheme))
        );
        if (generation)
        {
            encyclopediaTab.gameObject.SetActive(false);
            artworkTab.gameObject.SetActive(false);
            audioTab.gameObject.SetActive(false);
        }
        rulesTab.gameObject.SetActive(hasMissionRules);
        shipNamesTab.gameObject.SetActive(
            faction
                && selectedPage.RelatedRecords.Any(record =>
                    record.Kind == "Faction" && record.Element.Element("InstanceID") != null
                )
        );
        factionMessagesTab.gameObject.SetActive(
            faction
                && selectedPage.RelatedRecords.Any(record =>
                    record.Kind == "Faction" && record.Element.Element("InstanceID") != null
                )
        );
        missionsTab.gameObject.SetActive(
            faction
                && !neutral
                && advancedEditing
                && navigation.Find("missions")?.Children.Count > 0
                && selectedPage.RelatedRecords.Any(record => record.Kind == nameof(FactionTheme))
        );
        referenceTab.gameObject.SetActive(
            faction && selectedPage.RelatedRecords.Any(record => record.Kind == "EncyclopediaEntry")
        );
        foreach (Button tab in generationTabs)
            tab.gameObject.SetActive(generation);
        var tabs = new List<(Button Tab, string Section)>
        {
            (rulesTab, "Rules"),
            (propertiesTab, "General"),
            (modelTab, ContentEditorContentSections.ModelSection),
            (componentsTab, ContentEditorContentSections.ComponentsSection),
            (colorsTab, "Colors"),
            (defaultBackgroundsTab, "Default backgrounds"),
            (shipNamesTab, "Ship names"),
            (factionMessagesTab, "Messages"),
            (audioTab, "Audio"),
            (cutscenesTab, ContentEditorContentSections.CutscenesSection),
            (faction ? referenceTab : encyclopediaTab, "Encyclopedia"),
        };
        tabs.AddRange(generationTabs.Zip(GenerationSections, (tab, caption) => (tab, caption)));
        if (faction)
        {
            tabs.Add((artworkTab, "Interfaces"));
            tabs.Add((missionsTab, "Missions"));
        }
        else
            tabs.Insert(2, (artworkTab, "Artwork"));
        tabs.Add((advancedTab, "Advanced"));
        foreach (var tab in tabs)
            if (
                !advancedEditing
                && project.Mod?.ClientOnly != true
                && !IsNormalSection(tab.Section)
            )
                tab.Tab.gameObject.SetActive(false);
        var visible = tabs.Where(tab => tab.Tab.gameObject.activeSelf).ToArray();
        if (visible.Length > 0 && !visible.Any(tab => tab.Section == section))
            SectionRequested?.Invoke(visible[0].Section);
        ArrangeInspectorTabs(
            visible.Select(tab => tab.Tab).ToArray(),
            visible.Select(tab => tab.Section).ToArray(),
            faction
        );
    }

    /// <summary>
    /// Lays out the visible tabs, highlights the current tab, and offsets the inspector body.
    /// </summary>
    /// <param name="tabs">The tabs in display order.</param>
    /// <param name="names">The associated inspector section names.</param>
    /// <param name="faction">Whether Artwork opens the faction interface workspace.</param>
    private void ArrangeInspectorTabs(Button[] tabs, string[] names, bool faction = false)
    {
        List<(RectTransform Rect, float Width)> layout = new();
        for (int i = 0; i < tabs.Length; i++)
        {
            if (!tabs[i].gameObject.activeSelf)
                continue;
            TMP_Text caption = tabs[i].GetComponentInChildren<TMP_Text>();
            layout.Add(
                (
                    (RectTransform)tabs[i].transform,
                    Mathf.Max(
                        64,
                        caption.GetPreferredValues(caption.text).x
                            + (
                                (tabs[i] == artworkTab && faction || tabs[i] == missionsTab)
                                    ? 46
                                    : 28
                            )
                    )
                )
            );
            tabs[i].transform.Find("Selection").gameObject.SetActive(section == names[i]);
        }
        int top = selectedPage?.IsAudio == true ? 48 : 88;
        int height = Mathf.CeilToInt(
            UILayout.ArrangeWrappingRow(layout, tabRoot.rect.width, 34, 6)
        );
        UILayout.SetTopStretchRect(tabRoot, 0, top, 0, height);
        inspectorTop = top + height + 14;
        xml.SetHeaderOffset(inspectorTop);
    }

    /// <summary>
    /// Checks whether an inspector tab is part of ordinary record editing.
    /// </summary>
    /// <param name="name">The requested inspector section, or null for the default.</param>
    /// <returns>Whether the section is available in Simplified mode.</returns>
    private static bool IsNormalSection(string name) =>
        name
            is null
                or "General"
                or ContentEditorContentSections.ModelSection
                or ContentEditorContentSections.ComponentsSection
                or "Encyclopedia"
                or "Artwork"
                or "Audio"
                or ContentEditorAudioCatalog.Music
                or ContentEditorAudioCatalog.Effects
                or ContentEditorAudioCatalog.Voices
                or "Colors"
                or "Ship names"
                or "Messages";

    /// <summary>
    /// Refreshes inspector layout while keeping preview and form ownership separate.
    /// </summary>
    /// <param name="rebind">Whether to replace field bindings instead of preserving drafts.</param>
    private void RenderFields(bool rebind = true)
    {
        if (selectedRecord?.Kind == nameof(GameEvent))
            return;
        if (selectedPage != null)
            selectedPage = navigation.Find(selectedPage.Key) ?? selectedPage;
        RenderTabSelection();
        UpdateRecordActions();
        if (selectedRecord?.Catalog.IsMap == true)
        {
            RectTransform rect = (RectTransform)form.transform;
            bool showMap = section != "Encyclopedia";
            float propertiesWidth = Mathf.Min(360, ((RectTransform)rect.parent).rect.width * 0.42f);
            rect.anchorMin = showMap ? Vector2.right : Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = showMap ? new Vector2(-propertiesWidth, 0) : Vector2.zero;
            rect.offsetMax = new Vector2(0, -inspectorTop);
            ((RectTransform)map.transform).offsetMax = new Vector2(
                -propertiesWidth - 30,
                -inspectorTop
            );
            form.gameObject.SetActive(section != "Advanced");
        }
        if (rebind)
            textRedoTarget = null;
        ((RectTransform)form.transform).offsetMax = new Vector2(0, -inspectorTop);
        form.Render(project, assets, selectedRecord, selectedPage, section, rebind);
        UpdateResetSectionPresentation();
    }

    /// <summary>
    /// Offers whole-record actions only on pages that edit the record itself.
    /// </summary>
    private void UpdateRecordActions()
    {
        bool recordPage =
            selectedPage?.IsAudio != true
            && selectedPage?.MissionID == null
            && selectedRecord?.IsEventOfficer != true;
        duplicateButton.gameObject.SetActive(recordPage);
        deleteButton.gameObject.SetActive(recordPage);
        duplicateButton.interactable =
            recordPage
            && selectedRecord?.Element.Parent != null
            && selectedRecord.Catalog.CanDuplicate;
        deleteButton.interactable =
            recordPage && (selectedRecord?.Kind == "Faction" || duplicateButton.interactable);
    }

    /// <summary>
    /// Refreshes workspace summaries after a form commits a field.
    /// </summary>
    private void HandleFieldChanged()
    {
        RefreshProjectState();
        UpdateResetSectionPresentation();
        fieldLayoutDirty = true;
        if (selectedRecord?.Catalog.IsMap == true)
            RenderMap();
    }

    /// <summary>
    /// Updates sorting and membership after an edit changes a sidebar label or relationship.
    /// </summary>
    private void RefreshNavigationAfterEdit()
    {
        bool selectionWasVisible = navigation
            .GetRows(searchInput.text, advancedEditing)
            .Any(IsSelected);
        navigation.Render(catalogs, project.Mod?.ClientOnly == true);
        if (selectedPage != null)
            selectedPage = navigation.Find(selectedPage.Key) ?? navigation.Find(selectedRecord.Key);
        IReadOnlyList<ContentEditorTreeNode> rows = navigation.GetRows(
            searchInput.text,
            advancedEditing
        );
        bool revealSelection = selectionWasVisible && !rows.Any(IsSelected);
        if (revealSelection)
        {
            navigation.Reveal(selectedRecord, selectedPage?.Key);
            rows = navigation.GetRows(searchInput.text, advancedEditing);
        }
        RenderRecordRows(rows, revealSelection);
    }

    /// <summary>
    /// Displays one field validation failure through the workspace status.
    /// </summary>
    /// <param name="message">The concise validation message.</param>
    private void ReportFieldError(string message)
    {
        if (!navigatingValidationIssue || !validationToggleButton.gameObject.activeSelf)
            RenderStatus(message, true);
    }

    /// <summary>
    /// Applies valid XML as one reversible operation and rebuilds the editor.
    /// </summary>
    /// <returns>Whether the XML was accepted.</returns>
    private bool ApplyXml()
    {
        if (selectedRecord == null)
            return false;
        eventEditor?.CommitFocused();
        if (FindUnconnectedEvent(selectedEventOnly: true) is { } issue)
        {
            RenderValidationIssue(issue);
            return false;
        }
        try
        {
            XmlSubmitted?.Invoke(xml.Scope, xml.Text, xml.ScopeIndex);
            return true;
        }
        catch (Exception exception)
        {
            ShowXmlDraftError(exception);
            return false;
        }
    }

    /// <summary>
    /// Points to a rejected draft's field or source position when validation supplied one.
    /// </summary>
    /// <param name="exception">The error raised when applying the draft.</param>
    private void ShowXmlDraftError(Exception exception)
    {
        // SetEventXml validates the draft after one wrapper line for the GameEvents root.
        XmlSchemaException schema =
            selectedRecord.Kind == nameof(GameEvent)
                ? exception.InnerException as XmlSchemaException ?? exception as XmlSchemaException
                : null;
        XmlException syntax = exception as XmlException;
        int line = schema != null ? schema.LineNumber - 1 : syntax?.LineNumber ?? 0;
        int position = schema?.LinePosition ?? syntax?.LinePosition ?? 0;
        string message = exception.Message;
        if (
            schema != null
            && eventEditor?.RevealValidationField(line, position, message) is { } fieldMessage
        )
        {
            RenderStatus(fieldMessage, true, null, null, xmlDraftError: true);
            return;
        }

        if (line > 0)
            message = $"Line {line}: {message}";
        if (section == "Advanced" || line <= 0)
        {
            RenderStatus(message, true, null, null, xmlDraftError: true);
            if (line > 0)
                xml.FocusLocation(line, position);
            return;
        }

        ContentEditorXmlScope scope = xml.Scope;
        string draftText = xml.Text;
        RenderStatus(
            message,
            true,
            OpenSource,
            "Go to the XML for this error.",
            xmlDraftError: true
        );

        void OpenSource()
        {
            if (xml.Scope != scope || xml.Text != draftText)
                return;
            ShowSection("Advanced");
            xml.FocusLocation(line, position);
        }
    }

    /// <summary>
    /// Runs a navigation request once pending input has been committed or discarded.
    /// </summary>
    /// <param name="next">The accepted navigation action.</param>
    private void RequestInspectorNavigation(Action next)
    {
        if (TryLeaveInspector(next))
            next();
    }

    /// <summary>
    /// Resolves local input before replacing the current inspector.
    /// </summary>
    /// <param name="next">The navigation to resume after an explicit discard.</param>
    /// <returns>Whether navigation can proceed immediately.</returns>
    private bool TryLeaveInspector(Action next)
    {
        eventEditor?.CommitFocused();
        string message;
        Action discard;
        if (xml.HasDraft)
        {
            message = XmlDiscardMessage;
            discard = xml.DiscardChanges;
        }
        else
        {
            if (!form.isActiveAndEnabled)
                return true;
            if (form.Commit() || !form.HasPendingEdits)
                return true;
            message = "Discard the field edits that couldn't be applied?";
            discard = form.DiscardPendingEdits;
        }

        confirmation.Show(
            message,
            "Discard",
            () =>
            {
                discard();
                next();
            },
            cancelText: "Keep editing",
            focusCancel: true
        );
        return false;
    }

    /// <summary>
    /// Restores any pending local canvas transfers before a project is discarded.
    /// </summary>
    internal void DiscardPendingEventDraft()
    {
        if (selectedRecord?.Kind == nameof(GameEvent) && xml.HasDraft)
            xml.DiscardChanges();
    }

    /// <summary>
    /// Requests applying the displayed XML draft.
    /// </summary>
    private void ApplyXmlDraft() => ApplyXml();

    /// <summary>
    /// Requests explicit confirmation before resetting an XML draft.
    /// </summary>
    private void RequestDiscardXml()
    {
        eventEditor?.CommitFocused();
        if (xml.HasDraft)
            confirmation.Show(XmlDiscardMessage, "Discard", xml.DiscardChanges, focusCancel: true);
    }

    /// <summary>
    /// Switches XML blocks only after their current draft has been handled.
    /// </summary>
    /// <param name="index">The proposed block index.</param>
    private void RequestXmlScope(int index)
    {
        if (index != xml.ScopeIndex && TryLeaveInspector(() => RequestXmlScope(index)))
            xml.SelectScope(index);
    }

    /// <summary>
    /// Opens the selected event in the shared inspector and selects source if the schema is missing.
    /// </summary>
    private void ShowEventConfiguration()
    {
        form.Clear();

        form.HidePreview();
        map.gameObject.SetActive(false);
        form.gameObject.SetActive(false);
        HideSectionReset();
        RenderTabSelection();
        eventEditor?.Show(
            project,
            selectedRecord,
            assets,
            confirmation,
            section == "Advanced",
            inspectorTop,
            address => PreviewRequested?.Invoke(ContentPackEditorMediaType.Audio, address, null)
        );
        propertiesTab.interactable = eventEditor?.CanShowCanvas == true;
        if (!propertiesTab.interactable && section != "Advanced")
            SectionRequested?.Invoke("Advanced");
    }

    /// <summary>
    /// Previews a media reference without changing the authored path.
    /// </summary>
    /// <param name="field">The media field.</param>
    /// <param name="address">The selected media item.</param>
    /// <param name="resolution">The fullscreen resolution selected for a video.</param>
    private void PreviewMedia(ContentPackEditorField field, string address, Vector2Int? resolution)
    {
        if (!string.IsNullOrWhiteSpace(address))
            PreviewRequested?.Invoke(
                field.MediaType,
                field.IsMediaDirectory ? address : field.GetMediaAddress(address),
                resolution
            );
    }

    /// <summary>
    /// Displays a texture resolved by the application controller.
    /// </summary>
    /// <param name="texture">The resolved artwork.</param>
    /// <param name="address">The content address shown in the preview caption.</param>
    /// <param name="openLocation">Opens the source file's containing folder.</param>
    public void ShowImagePreview(Texture2D texture, string address, Action openLocation = null) =>
        imagePreview.Show(texture, address, openLocation);

    /// <summary>
    /// Opens the shared preview overlay and loads an interactive model into it.
    /// </summary>
    /// <param name="source">The working project's content assets.</param>
    /// <param name="address">The model's content address.</param>
    /// <param name="openLocation">Opens the source model's containing folder.</param>
    /// <returns>The model preview loading operation.</returns>
    internal System.Threading.Tasks.Task ShowModelPreviewAsync(
        ContentAssets source,
        string address,
        Action openLocation
    ) =>
        imagePreview
            .GetComponentInChildren<ContentEditorModelPreview>(true)
            .ShowAsync(imagePreview, source, address, openLocation);

    /// <summary>
    /// Plays a cutscene in the shared media viewer at a selected game resolution.
    /// </summary>
    /// <param name="url">The resolved video URL.</param>
    /// <param name="resolution">The player's selected fullscreen render size.</param>
    internal void ShowVideoPreview(string url, Vector2Int resolution)
    {
        StopAudioPreview();
        imagePreview.ShowVideo(
            url,
            resolution,
            (message, failed) =>
                RenderStatus(failed ? "Video playback failed. " + message : message, failed)
        );
    }

    /// <summary>
    /// Presents an editable gameplay artwork draft in the dedicated workspace.
    /// </summary>
    /// <param name="name">The effect edited in the workspace.</param>
    /// <param name="unit">The selected unit and draft source.</param>
    /// <param name="previews">The previews for each destination.</param>
    /// <param name="initialFrame">The gameplay size chosen on the artwork page.</param>
    /// <param name="selected">The currently selected layer.</param>
    /// <param name="changed">Whether the draft has unsaved edits.</param>
    /// <param name="commands">The controller's current edit operations.</param>
    internal void ShowGeneratedArtwork(
        string name,
        string unit,
        IReadOnlyList<ArtworkEffectPreviewFrame> previews,
        int initialFrame,
        int selected,
        bool changed,
        ArtworkEffectActions commands
    ) =>
        artworkWorkspace.Show(
            name,
            unit,
            previews,
            initialFrame,
            selected,
            changed,
            commands,
            (save, discard) =>
                confirmation.Show(
                    "Save changes to this artwork?",
                    "Save artwork",
                    save,
                    "Discard",
                    discard
                )
        );

    /// <summary>
    /// Retains the active artwork card and viewport across a media-store refresh.
    /// </summary>
    /// <returns>The action that restores the refreshed artwork workspace, when available.</returns>
    internal Action CaptureArtworkReopen() => artworkWorkspace.CaptureReopen();

    /// <summary>
    /// Guards native window closure while a draft has unsaved edits.
    /// </summary>
    /// <param name="next">Resumes closing after the artwork decision.</param>
    /// <returns>Whether the draft is waiting on a decision.</returns>
    internal bool ConfirmPendingArtwork(Action next) => artworkWorkspace.ConfirmPending(next);

    /// <summary>
    /// Gets the theme backdrop shared by personnel and troop transit cards.
    /// </summary>
    /// <returns>The readable theme image, or null when unavailable.</returns>
    internal Texture2D GetPersonnelTransitBackground() =>
        form.ResolveUnitCompactBackground(inTransit: true, readable: true);

    /// <summary>
    /// Resolves the shared transit backdrop used when previewing troop travel artwork.
    /// </summary>
    /// <returns>A readable backdrop, or null if the faction has no configured backdrop.</returns>
    internal Texture2D GetTroopTransitBackground() =>
        form.ResolveUnitCompactBackground(inTransit: true, readable: true, defense: true);

    /// <summary>
    /// Returns the shared gameplay travel artwork address for the selected unit.
    /// </summary>
    /// <returns>The theme's travel image, when configured.</returns>
    internal string GetUnitTravelBackgroundAddress() =>
        form.GetUnitCompactBackgroundAddress(inTransit: true, defense: true);

    /// <summary>
    /// Resolves the backdrop behind generated ship states using the artwork page's current setting.
    /// </summary>
    /// <param name="field">The specific gameplay image output.</param>
    /// <returns>The gameplay backdrop and crop, when visible.</returns>
    internal (Texture2D Texture, Rect Uv) GetShipEffectBackground(ContentPackEditorField field) =>
        form.GetShipEffectBackground(field);

    /// <summary>
    /// Resolves the starfield to include in a generated encyclopedia image.
    /// </summary>
    /// <param name="field">The ship's encyclopedia image field.</param>
    /// <returns>The unit's readable override or faction default, when configured.</returns>
    internal Texture2D GetShipEncyclopediaCutBackground(ContentPackEditorField field) =>
        form.GetShipEncyclopediaCutBackground(field.Record);

    /// <summary>
    /// Shows the composed output cuts with a stationary background behind each movable image.
    /// </summary>
    /// <param name="cuts">The destination fields and owned preview textures.</param>
    /// <param name="selected">The choices retained while the generated images are repositioned.</param>
    /// <param name="apply">The action that saves the selected cut indices.</param>
    /// <param name="move">Moves one preview by a normalized displacement.</param>
    /// <param name="encyclopediaBackground">The readable background to include in the ship's saved encyclopedia cut.</param>
    internal void ShowArtworkCuts(
        IReadOnlyList<(ContentPackEditorField Field, Texture2D Texture)> cuts,
        IList<bool> selected,
        Action<IReadOnlyList<int>> apply,
        Action<int, Vector2> move = null,
        Texture2D encyclopediaBackground = null
    )
    {
        var previews = cuts.Select(cut =>
            {
                Vector2Int dimensions = new(cut.Texture.width, cut.Texture.height);
                bool isShipEncyclopedia = ContentEditorUnitArtworkLayout.IsShipEncyclopediaCut(
                    cut.Field
                );
                var background = isShipEncyclopedia
                    ? (
                        Texture: encyclopediaBackground,
                        Uv: encyclopediaBackground == null
                            ? default
                            : ContentEditorArtworkCrop.GetCenteredUvRect(
                                new Vector2Int(
                                    encyclopediaBackground.width,
                                    encyclopediaBackground.height
                                ),
                                dimensions
                            )
                    )
                    : form.GetArtworkCutBackground(cut.Field, dimensions);
                return (
                    ContentEditorFormView.GetArtworkOutputCaption(cut.Field, dimensions),
                    cut.Texture,
                    background.Texture,
                    background.Uv,
                    isShipEncyclopedia && encyclopediaBackground != null
                );
            })
            .ToArray();
        imagePreview.ShowCuts(previews, selected, apply, move);
    }

    /// <summary>
    /// Forwards an explicit request to share one status image across all officers.
    /// </summary>
    /// <param name="field">The selected officer status image.</param>
    private void RequestOfficerStatusArtwork(ContentPackEditorField field) =>
        OfficerStatusArtworkRequested?.Invoke(field);

    /// <summary>
    /// Presents the image role and full scope before replacing individual officer assignments.
    /// </summary>
    /// <param name="source">The status slot supplying the image and its role.</param>
    /// <param name="count">The number of officers across the pack's factions.</param>
    /// <param name="apply">Applies the shared image as one undoable edit.</param>
    internal void ConfirmOfficerStatusArtwork(
        ContentPackEditorField source,
        int count,
        Action apply
    )
    {
        string artwork =
            ContentEditorUnitArtworkLayout.GetOfficerStatusArtworkName(source)
            ?? throw new ArgumentException("Choose an officer status image.", nameof(source));
        confirmation.Show(
            $"Apply this {artwork} image to all {count} officers across every faction? Their existing {artwork} images will be replaced.",
            "Apply to all",
            apply
        );
    }

    /// <summary>
    /// Confirms applying the current effect to every card size for the selected ship type.
    /// </summary>
    /// <param name="source">The ship whose card artwork is being edited.</param>
    /// <param name="effect">The damage or hyperspace effect being copied.</param>
    /// <param name="apply">Applies the card variants after confirmation.</param>
    internal void ConfirmShipArtworkCards(
        ContentPackEditorRecord source,
        string effect,
        Action apply
    ) =>
        confirmation.Show(
            $"Apply these {effect} layers to every card for {source.Name}? "
                + $"This replaces its small, large and battle-report {effect} artwork.",
            "Apply to all cards",
            apply
        );

    /// <summary>
    /// Opens the combined linked artwork in the shared layer workspace.
    /// </summary>
    /// <param name="record">The unit whose drawing order is edited.</param>
    /// <param name="frame">The combined preview's textures and bounds.</param>
    private void RequestGameplayArtwork(
        ContentPackEditorRecord record,
        ArtworkEffectPreviewFrame frame
    ) => GameplayArtworkRequested?.Invoke(record, frame);

    /// <summary>
    /// Requests an effect preview for the selected unit artwork.
    /// </summary>
    /// <param name="field">The state image and preview size selected by the author.</param>
    /// <param name="effect">The requested gameplay effect.</param>
    /// <param name="generate">Whether the selected slot should be generated directly.</param>
    private void RequestArtworkEffect(
        ContentPackEditorField field,
        ContentEditorArtworkEffect effect,
        bool generate
    ) => ArtworkEffectRequested?.Invoke(field, effect, generate);

    /// <summary>
    /// Plays a clip whose loading and lifetime are owned by the application controller.
    /// </summary>
    /// <param name="clip">The resolved audio clip.</param>
    public void PlayPreviewAudio(AudioClip clip)
    {
        previewAudio.clip = clip;
        previewAudio.Play();
    }

    /// <summary>
    /// Replaces the current audio preview with the weapon's sound.
    /// </summary>
    /// <param name="clip">The weapon's loaded firing sound.</param>
    private void PlayWeaponPreviewAudio(AudioClip clip)
    {
        StopAudioPreview();
        PlayPreviewAudio(clip);
    }

    /// <summary>
    /// Cancels pending playback before changing the selected record or project.
    /// </summary>
    public void StopAudioPreview()
    {
        if (form && form.AudioLibrary)
            form.AudioLibrary.SetPreview(null);
        if (previewAudio != null)
        {
            previewAudio.Stop();
            previewAudio.clip = null;
        }
        PreviewCancelled?.Invoke();
    }

    /// <summary>
    /// Highlights the recording while it loads and plays.
    /// </summary>
    /// <param name="clip">The row that initiated playback.</param>
    internal void ShowAudioPreview(ContentEditorAudioClip clip) =>
        form.AudioLibrary.SetPreview(clip);

    /// <summary>
    /// Brings the edited recording into view after reloading the project.
    /// </summary>
    /// <param name="clip">The cue selected before opening the file picker.</param>
    /// <param name="appended">Whether a new slot was added to the end of the list.</param>
    internal void ShowEditedAudioClip(ContentEditorAudioClip clip, bool appended) =>
        form.AudioLibrary.Reveal(
            clip.Field,
            null,
            appended ? clip.Field.Values.Count - 1 : clip.Index,
            clip.Field.IsMediaDirectory ? clip.Address : null
        );

    /// <summary>
    /// Sends list removal through the workspace and file operations through the media controller.
    /// </summary>
    /// <param name="clip">The recording in the selected row.</param>
    /// <param name="action">The requested transport or editing operation.</param>
    private void RequestAudioAction(ContentEditorAudioClip clip, ContentEditorAudioAction action)
    {
        if (action == ContentEditorAudioAction.Stop)
            StopAudioPreview();
        else if (action == ContentEditorAudioAction.Restore && clip.RestoresSharedFile)
        {
            if (!CommitFields())
                return;
            confirmation.Show(
                $"Restore this file for all {clip.SharedUses} assignments?",
                "Restore file",
                () => AudioActionRequested?.Invoke(clip, ContentEditorAudioAction.Restore),
                noteText: "This removes the local file. Each assignment will use its next available recording. You can undo this change.",
                focusCancel: true,
                plainText: true
            );
        }
        else if (
            action is ContentEditorAudioAction.ResetList or ContentEditorAudioAction.RestoreOptions
        )
        {
            if (!CommitFields())
                return;
            bool offerFile = action == ContentEditorAudioAction.RestoreOptions;
            string fileScope = clip.RestoresSharedFile
                ? $"all {clip.SharedUses} assignments"
                : "this recording";
            confirmation.Show(
                offerFile
                    ? $"What would you like to restore for “{clip.Cue}”?"
                    : $"Reset the entire list for “{clip.ListName}”?",
                "Reset list",
                () => SectionInheritanceResetRequested?.Invoke(new[] { clip.Field }),
                secondaryText: offerFile ? "Restore file" : null,
                secondary: offerFile
                    ? () => AudioActionRequested?.Invoke(clip, ContentEditorAudioAction.Restore)
                    : null,
                noteText: offerFile
                    ? $"Reset list restores the entire list, including hidden entries. Restore file affects {fileScope}. You can undo either change."
                    : "This restores the whole list, including any hidden entries. You can undo this change.",
                focusCancel: true,
                plainText: true
            );
        }
        else if (action == ContentEditorAudioAction.Remove)
        {
            if (!CommitFields())
                return;
            ContentEditorFormView.ScrollPosition scrollPosition = new(form);
            RequestAudioClipRemoval(clip.Field, clip.Index);
            // Audio pages also hold the default variants offered on each unedited faction.
            RefreshNavigationAfterEdit();
            RenderFields();
            scrollPosition.Restore(form);
            RefreshProjectState();
        }
        else
            AudioActionRequested?.Invoke(clip, action);
    }

    /// <summary>
    /// Selects and imports replacement media into the current pack.
    /// </summary>
    /// <param name="field">The media member being edited.</param>
    private void ImportMedia(ContentPackEditorField field)
    {
        if (CommitFields())
            ImportRequested?.Invoke(field);
    }

    /// <summary>
    /// Commits the form before requesting replacement of a shared image file.
    /// </summary>
    /// <param name="field">The shared image being replaced.</param>
    private void RequestMediaReplacement(ContentPackEditorField field)
    {
        if (CommitFields())
            MediaReplacementRequested?.Invoke(field);
    }

    /// <summary>
    /// Forwards an explicit audio-list removal to the project-owning workspace.
    /// </summary>
    /// <param name="field">The owning audio list.</param>
    /// <param name="index">The selected stored entry index.</param>
    private void RequestAudioClipRemoval(ContentPackEditorField field, int index) =>
        AudioClipRemovalRequested?.Invoke(field, index);

    /// <summary>
    /// Routes a dropped image to the visible artwork draft or image slot at the drop position.
    /// </summary>
    /// <param name="position">The drop point in Unity screen pixels.</param>
    /// <param name="paths">The files delivered by the operating system.</param>
    /// <param name="import">The normal import action for an image field.</param>
    /// <returns>Whether the editor routed the drop.</returns>
    internal bool TryImportDroppedImage(
        Vector2 position,
        IReadOnlyList<string> paths,
        Action<ContentPackEditorField, string> import
    )
    {
        EventSystem events = EventSystem.current;
        if (
            events == null
            || !workbench.interactable
            || packDialog.IsOpen
            || modManager.PackRecovery.IsOpen
            || selectionDialog.IsOpen
            || confirmation.gameObject.activeSelf
            || imagePreview.gameObject.activeSelf
        )
            return false;
        List<RaycastResult> hits = new();
        events.RaycastAll(new PointerEventData(events) { position = position }, hits);
        GameObject target = hits.Count == 0 ? null : hits[0].gameObject;
        if (target == null)
            return false;
        if (paths.Count != 1)
        {
            RenderStatus("Drop one image at a time.", true);
            return false;
        }
        if (artworkWorkspace.gameObject.activeInHierarchy)
        {
            if (artworkWorkspace.TryImportDroppedImage(target.transform, paths[0]))
                return true;
        }
        else
        {
            ContentPackEditorField field = form.FindImageDropField(target);
            if (field != null)
            {
                if (CommitFields())
                    import(field, paths[0]);
                return true;
            }
        }
        RenderStatus("Drop an image onto an image slot or the artwork draft canvas.", true);
        return false;
    }

    /// <summary>
    /// Requests a preview of the exact standard artwork cuts before any output is replaced.
    /// </summary>
    /// <param name="source">The large image supplying the generated pixels.</param>
    /// <param name="targets">The standard output fields to generate.</param>
    private void RequestArtworkCuts(
        ContentPackEditorField source,
        IReadOnlyList<ContentPackEditorField> targets
    )
    {
        if (CommitFields())
            ArtworkCutsRequested?.Invoke(source, targets);
    }

    /// <summary>
    /// Forwards a completed creation form to the application controller.
    /// </summary>
    /// <param name="basePack">The selected inheritance source, or null for an independent game pack.</param>
    /// <param name="packID">The authored pack identifier.</param>
    /// <param name="displayName">The entered display name.</param>
    /// <param name="version">The entered version.</param>
    /// <param name="folder">The complete working-pack directory.</param>
    /// <param name="asMod">Whether to create a stackable mod.</param>
    private void ForwardCreateRequest(
        ContentPackDefinition basePack,
        string packID,
        string displayName,
        string version,
        string folder,
        bool asMod
    ) => CreateRequested?.Invoke(basePack, packID, displayName, version, folder, asMod);

    /// <summary>
    /// Requests application-owned native folder selection for the creation form.
    /// </summary>
    /// <param name="folder">The creation form's current parent folder.</param>
    private void ForwardBrowseRequest(string folder) => BrowseFolderRequested?.Invoke(folder);

    /// <summary>
    /// Displays a parent directory returned by the application's native picker.
    /// </summary>
    /// <param name="folder">The selected parent directory.</param>
    public void SetPackLocation(string folder) => packDialog.SetLocation(folder);

    /// <summary>
    /// Creates an independently identified copy of the selected record.
    /// </summary>
    private void DuplicateRecord()
    {
        if (
            duplicateButton.interactable
            && selectedRecord != null
            && TryLeaveInspector(DuplicateRecord)
        )
            DuplicateRequested?.Invoke(selectedRecord);
    }

    /// <summary>
    /// Offers unit categories without choosing a faction or depending on the selected record.
    /// </summary>
    private void AddUnit()
    {
        if (project == null)
            return;
        ContentPackEditorRecord targetSector =
            selectedRecord?.Catalog.IsMap == true ? mapSector : null;
        List<ContentEditorMenuCommand> commands = new();
        foreach (
            ContentPackEditorCatalog catalog in navigation.GetCreationCatalogs(advancedEditing)
        )
        {
            commands.Add(
                new ContentEditorMenuCommand(
                    catalog.CanAddFaction ? "Faction" : catalog.ItemName,
                    () => AddRecord(catalog)
                )
            );
            if (catalog.IsMap && targetSector != null)
                commands.Add(new ContentEditorMenuCommand("Planet", () => AddPlanet(targetSector)));
        }
        ShowMenu(addUnitButton, commands.ToArray());
    }

    /// <summary>
    /// Creates a blank record from the action at the end of its own catalog list.
    /// </summary>
    /// <param name="catalog">The catalog receiving the new entry.</param>
    /// <param name="factionInstanceID">The optional faction selected by the sidebar action.</param>
    private void AddRecord(ContentPackEditorCatalog catalog, string factionInstanceID = null)
    {
        if (!TryLeaveInspector(() => AddRecord(catalog, factionInstanceID)))
            return;
        if (catalog.CanAddUnit)
            AddUnit(catalog, factionInstanceID);
        else if (catalog.CanAddFaction)
            AddFaction();
        else if (catalog.CanAddEvent)
            AddEvent(catalog);
        else if (catalog.IsMap)
            AddSector(catalog);
        else if (catalog.CanAddTrait)
        {
            AddTraitRequested?.Invoke(catalog);
        }
    }

    /// <summary>
    /// Creates and opens a new event without needing an existing event as a template.
    /// </summary>
    /// <param name="catalog">The destination events catalog.</param>
    private void AddEvent(ContentPackEditorCatalog catalog)
    {
        AddEventRequested?.Invoke(catalog);
    }

    /// <summary>
    /// Creates a faction through the same project history and navigation as other definitions.
    /// </summary>
    private void AddFaction()
    {
        if (TryLeaveInspector(AddFaction))
            AddFactionRequested?.Invoke();
    }

    /// <summary>
    /// Presents the warning requested by the workspace owner before adding an extra faction.
    /// </summary>
    /// <param name="confirmed">The operation to invoke after acknowledgement.</param>
    internal void ConfirmAdditionalFaction(Action confirmed) =>
        confirmation.Show(
            "Projects with three or more factions have not been tested and are not guaranteed to work.",
            "Add faction",
            confirmed,
            title: "Warning"
        );

    /// <summary>
    /// Requests an atomic clear through the workspace's project owner.
    /// </summary>
    /// <param name="fields">The fields belonging to the selected table row.</param>
    private void ForwardClearFields(IReadOnlyList<ContentPackEditorField> fields) =>
        ClearFieldsRequested?.Invoke(fields);

    /// <summary>
    /// Requests an empty name pool for the faction represented by the current combined page.
    /// </summary>
    private void RequestNamePool()
    {
        if (CommitFields())
            AddNamePoolRequested?.Invoke(
                selectedPage.RelatedRecords.First(record =>
                    record.Kind == "Faction" && record.Element.Element("InstanceID") != null
                )
            );
    }

    /// <summary>
    /// Confirms deletion of one starting message independently of the faction definition.
    /// </summary>
    /// <param name="title">The selected message's title field.</param>
    private void ConfirmRemoveMessage(ContentPackEditorField title)
    {
        if (CommitFields())
            confirmation.Show(
                "Delete starting message \"" + title.Value + "\"?",
                "Delete message",
                () => RemoveMessageRequested?.Invoke(title)
            );
    }

    /// <summary>
    /// Offers the game's message categories for a new starting faction message.
    /// </summary>
    /// <param name="anchor">The form command that owns the popup.</param>
    private void ShowAddMessageMenu(Button anchor)
    {
        ShowMenu(
            anchor,
            Enum.GetValues(typeof(MessageType))
                .Cast<MessageType>()
                .Select(type => new ContentEditorMenuCommand(
                    ContentPackEditorField.FormatName(type.ToString()),
                    () => AddFactionMessage(type)
                ))
                .ToArray()
        );
    }

    /// <summary>
    /// Offers the components that can be authored for the selected ship.
    /// </summary>
    /// <param name="anchor">The Components tab's add button.</param>
    private void ShowAddShipComponentMenu(Button anchor)
    {
        if (!TryLeaveInspector(() => ShowAddShipComponentMenu(anchor)))
            return;
        ContentPackEditorRecord ship = selectedRecord;
        ShowMenu(
            anchor,
            ContentEditorUnitFactory
                .GetShipComponentTypes(ship.Kind)
                .Select(kind => new ContentEditorMenuCommand(
                    ContentPackEditorField.FormatName(kind),
                    () => form.BeginAddShipComponent(ship, kind)
                ))
                .ToArray()
        );
    }

    /// <summary>
    /// Forwards the faction report edit to the workspace that owns the pack.
    /// </summary>
    /// <param name="faction">The recipient faction.</param>
    /// <param name="report">The selected Espionage report variant.</param>
    /// <param name="customize">Whether the faction should use its own report.</param>
    private void ForwardMissionReportOverride(
        ContentPackEditorRecord faction,
        ContentEditorMissionReport report,
        bool customize
    ) => MissionReportOverrideRequested?.Invoke(faction, report, customize);

    /// <summary>
    /// Adds a starting message and reveals its editable title without copying another message.
    /// </summary>
    /// <param name="type">The selected message category.</param>
    private void AddFactionMessage(MessageType type)
    {
        if (!TryLeaveInspector(() => AddFactionMessage(type)))
            return;
        ContentPackEditorRecord faction = selectedPage.RelatedRecords.First(record =>
            record.Kind == "Faction" && record.Element.Element("InstanceID") != null
        );
        AddMessageRequested?.Invoke(faction, type);
    }

    /// <summary>
    /// Creates and selects a blank sector through the normal project history.
    /// </summary>
    /// <param name="catalog">The destination galaxy catalog.</param>
    private void AddSector(ContentPackEditorCatalog catalog)
    {
        if (TryLeaveInspector(() => AddSector(catalog)))
            AddSectorRequested?.Invoke(catalog, map.GetGalaxyPlacementPosition());
    }

    /// <summary>
    /// Creates and selects a blank planet in the explicitly chosen sector.
    /// </summary>
    /// <param name="sector">The destination sector.</param>
    private void AddPlanet(ContentPackEditorRecord sector)
    {
        if (!TryLeaveInspector(() => AddPlanet(sector)))
            return;
        Vector2Int offset = map.GetPlacementOffset();
        AddPlanetRequested?.Invoke(
            sector,
            new Vector2Int(sector.X + offset.x, sector.Y + offset.y)
        );
    }

    /// <summary>
    /// Creates a unit with the selected faction scope and reveals its general form.
    /// </summary>
    /// <param name="catalog">The destination document for the selected unit category.</param>
    /// <param name="factionInstanceID">The optional recruiting or manufacturing faction.</param>
    private void AddUnit(ContentPackEditorCatalog catalog, string factionInstanceID = null)
    {
        if (TryLeaveInspector(() => AddUnit(catalog, factionInstanceID)))
            AddUnitRequested?.Invoke(catalog, factionInstanceID);
    }

    /// <summary>
    /// Requests confirmation before removing the selected record.
    /// </summary>
    private void ConfirmDeleteRecord()
    {
        ContentPackEditorRecord record = selectedRecord;
        if (!deleteButton.interactable || record == null)
            return;
        confirmation.Show(
            "Delete "
                + record.Name
                + (
                    record.Kind == "Faction" ? " and its faction-specific data"
                    : record.Planets.Count > 0 ? " and its " + record.Planets.Count + " planets"
                    : string.Empty
                )
                + "?",
            "Delete",
            () =>
            {
                try
                {
                    DeleteRequested?.Invoke(record);
                }
                catch (InvalidOperationException exception)
                {
                    RenderStatus(exception.Message, true);
                }
            },
            title: "Delete record?",
            focusCancel: true,
            plainText: true
        );
    }

    /// <summary>
    /// Renders the selected map without owning its projection or preview controls.
    /// </summary>
    private void RenderMap()
    {
        if (selectedRecord?.Catalog.IsMap == true)
            map.Render(selectedRecord, mapSector);
    }

    /// <summary>
    /// Refreshes moved coordinates without resetting map zoom, selection, or faction presentation.
    /// </summary>
    internal void ShowArrangedMap()
    {
        InvalidateInterfaceThumbnails(ContentEditorContentSections.PlanetSectorWindowPageKey);
        RefreshProjectState();
        RenderMap();
        RenderFields();
    }

    /// <summary>
    /// Returns from a sector preview to the galaxy.
    /// </summary>
    private void ReturnToGalaxy()
    {
        mapSector = null;
        ContentEditorTreeNode galaxy = navigation.Find("galaxy");
        SelectRecord(galaxy.Catalog.DocumentRecord, galaxy);
    }

    /// <summary>
    /// Commits the visible form before capturing a cancellable map-layout request.
    /// </summary>
    private void ArrangeMap()
    {
        FinishMapEdit();
        if (!TryLeaveInspector(ArrangeMap))
            return;
        RenderMap();
        MapLayoutRequested?.Invoke(map.CreateLayout());
    }

    /// <summary>
    /// Selects a sector without opening its interior.
    /// </summary>
    /// <param name="record">The selected map definition.</param>
    private void SelectMapRecord(ContentPackEditorRecord record) => ShowRecord(record, null, null);

    /// <summary>
    /// Opens a sector or selects a planet within its sector.
    /// </summary>
    /// <param name="record">The opened definition.</param>
    private void OpenMapRecord(ContentPackEditorRecord record) => SelectRecord(record);

    /// <summary>
    /// Groups a map gesture into one project edit.
    /// </summary>
    /// <param name="record">The dragged definition.</param>
    private void BeginMapDrag(ContentPackEditorRecord record)
    {
        FinishMapEdit();
        MapEditStarted?.Invoke(record);
        mapDragging = true;
    }

    /// <summary>
    /// Applies a map position through the project ownership boundary.
    /// </summary>
    /// <param name="record">The dragged definition.</param>
    /// <param name="position">Its absolute source coordinates.</param>
    private void MoveMapRecord(ContentPackEditorRecord record, Vector2Int position)
    {
        MapMoved?.Invoke(record, position);
    }

    /// <summary>
    /// Completes a map edit and refreshes the form after the gesture.
    /// </summary>
    private void FinishMapDrag()
    {
        if (!mapDragging)
            return;
        FinishMapEdit();
        if (isActiveAndEnabled && project != null && selectedRecord != null)
            RenderFields();
    }

    /// <summary>
    /// Closes an active map edit before replacing or releasing its project.
    /// </summary>
    private void FinishMapEdit()
    {
        if (!mapDragging)
            return;
        mapDragging = false;
        int? revision = project?.EditRevision;
        MapEditEnded?.Invoke();
        if (revision != project?.EditRevision)
            InvalidateInterfaceThumbnails(ContentEditorContentSections.PlanetSectorWindowPageKey);
    }

    /// <summary>
    /// Displays the selected project's secondary actions.
    /// </summary>
    /// <param name="anchor">The selected row's menu button.</param>
    /// <param name="commands">Actions available on the selected row.</param>
    internal void ShowProjectMenu(Button anchor, ContentEditorMenuCommand[] commands) =>
        ShowMenu(anchor, commands);

    /// <summary>
    /// Opens an anchored popup through the shared context-menu view.
    /// </summary>
    /// <param name="anchor">The control owning the popup.</param>
    /// <param name="commands">The available operations.</param>
    private void ShowMenu(Button anchor, params ContentEditorMenuCommand[] commands)
    {
        menuAnchor = anchor;
        menu.transform.SetAsLastSibling();
        Vector3[] corners = new Vector3[4];
        ((RectTransform)anchor.transform).GetWorldCorners(corners);
        Vector3 point = menu.transform.InverseTransformPoint(corners[0]);
        RectTransform surface = (RectTransform)menu.transform;
        menu.OpenAt(
            this,
            Mathf.RoundToInt(point.x - surface.rect.xMin),
            Mathf.RoundToInt(surface.rect.yMax - point.y),
            0,
            commands.Select(ToMenuItem).ToArray(),
            new ContextMenuView.ContextMenuVisuals(
                appearance.ColorFor(ContentEditorColorRole.Text),
                appearance.ColorFor(ContentEditorColorRole.Accent),
                appearance.ColorFor(ContentEditorColorRole.Muted)
            )
        );
        menu.RenderCurrent();
    }

    /// <summary>
    /// Projects a semantic command tree into the shared menu presentation.
    /// </summary>
    /// <param name="command">The semantic command.</param>
    /// <returns>The menu item.</returns>
    private ContextMenuCommandItem ToMenuItem(ContentEditorMenuCommand command)
    {
        return new ContextMenuCommandItem(
            command,
            iconTexture: command.IsChecked ? checkmark : null,
            submenuCommands: command.Children.Select(ToMenuItem).ToArray(),
            shortcut: command.Shortcut
        );
    }

    /// <summary>
    /// Closes the popup before invoking its selected operation.
    /// </summary>
    /// <param name="command">The selected command.</param>
    private void HandleMenuSelection(IContextMenuCommand command)
    {
        menu.Reset();
        if (
            command is ContentEditorMenuCommand action
            && (action.IsApplicationCommand || TryUseProjects())
        )
        {
            if (menuAnchor == codeButton)
                UseCode(action.Execute);
            else
                action.Execute();
        }
    }

    /// <summary>
    /// Displays a newly created definition without applying its creation in the view.
    /// </summary>
    /// <param name="record">The definition created by the workspace controller.</param>
    internal void ShowCreatedRecord(ContentPackEditorRecord record)
    {
        searchInput.SetTextWithoutNotify(string.Empty);
        if (record.Kind == "Faction")
        {
            RenderProject(project, assets);
            navigation.Reveal(record);
            ContentEditorTreeNode page = navigation
                .GetRows(string.Empty)
                .First(node => node.Record?.Element == record.Element);
            SelectRecord(record, page);
            return;
        }
        if (record.Kind == "PlanetSector")
            mapSector = null;
        SelectRecord(record);
        if (record.Kind == "PlanetSector")
        {
            ContentEditorTreeNode branch = navigation.Find(record.Key);
            if (!navigation.IsExpanded(branch))
                navigation.Toggle(branch);
            RenderRecords();
        }
    }

    /// <summary>
    /// Removes stale presentation bindings after the controller deletes a definition.
    /// </summary>
    /// <param name="record">The removed definition.</param>
    /// <param name="parent">The remaining parent sector, if any.</param>
    internal void ShowRemovedRecord(ContentPackEditorRecord record, ContentPackEditorRecord parent)
    {
        form.Clear();
        xml.Clear();
        if (record.Kind == "Faction")
        {
            selectedRecord = null;
            selectedPage = null;
            searchInput.SetTextWithoutNotify(string.Empty);
            RenderProject(project, assets);
            return;
        }
        mapSector = parent;
        SelectRecord(
            parent?.Planets.FirstOrDefault() ?? parent ?? record.Catalog.Records.FirstOrDefault()
        );
    }

    /// <summary>
    /// Restores the inspector after the controller applies a scoped XML draft.
    /// </summary>
    /// <param name="record">The updated definition.</param>
    /// <param name="index">The previously visible XML scope.</param>
    /// <param name="isAuthoredDocument">Whether the edit was made to the source file.</param>
    internal void ShowAppliedXml(ContentPackEditorRecord record, int index, bool isAuthoredDocument)
    {
        ContentEditorXmlScope missionXml = selectedPage?.MissionID == null ? null : xml.Scope;
        selectedRecord = record;
        RenderProject(project, assets);
        if (isAuthoredDocument)
            ShowValidationDocument(record.Catalog, null);
        else if (selectedRecord.Kind != nameof(GameEvent))
        {
            ShowSection("Advanced");
            if (missionXml != null)
            {
                XElement element = ContentEditorXmlScope.FindInCopy(
                    missionXml.Element,
                    record.Element.Document
                );
                if (element != xml.Scope?.Element)
                    ShowMissionXml(new ContentEditorXmlScope(record, element, missionXml.Caption));
            }
            else
                xml.SelectScope(Mathf.Min(index, xml.ScopeCount - 1));
        }
    }

    /// <summary>
    /// Opens a correction link to a setup tab or to the raw XML behind the effective content.
    /// </summary>
    /// <param name="catalog">The current document to open.</param>
    /// <param name="tab">The setup tab, or null to open the source file.</param>
    /// <param name="location">The precise member position in formatted authored XML, if available.</param>
    internal void ShowValidationDocument(
        ContentPackEditorCatalog catalog,
        string tab,
        (int Line, int Column)? location = null
    )
    {
        if (!TryLeaveInspector(() => ShowValidationDocument(catalog, tab, location)))
            return;
        searchInput.SetTextWithoutNotify(string.Empty);
        ContentPackEditorRecord record = catalog.DocumentRecord;
        if (catalog.Document.IsModPackOverlay && tab == null && advancedEditing && location == null)
        {
            SelectRecord(record, navigation.FindDocumentPage(record), tab: "Advanced");
            return;
        }
        SelectRecord(record, tab: tab ?? "Advanced");
        if (tab == "Galaxy")
            form.SelectGenerationTask(0);
        if (tab != null)
            return;
        recordTitle.text = catalog.Name;
        recordSubtitle.text = catalog.Document.DisplayName;
        tabRoot.gameObject.SetActive(false);
        xml.BindScopes(
            new[]
            {
                new ContentEditorXmlScope(
                    record,
                    XElement.Parse(catalog.Document.AuthoredText),
                    catalog.Document.DisplayName,
                    isAuthoredDocument: true
                ),
            }
        );
        xml.Show();
        if (location is { } member)
            xml.FocusLocation(member.Line, member.Column);
    }

    /// <summary>
    /// Reveals the field requested by a completed workspace operation.
    /// </summary>
    /// <param name="field">The field to focus.</param>
    internal void FocusField(ContentPackEditorField field) => form.FocusField(field);

    /// <summary>
    /// Reveals a stored rank from a validation link while keeping it off the officer form.
    /// </summary>
    /// <param name="field">The stored rank that caused validation to fail.</param>
    private void ShowHiddenRankXml(ContentPackEditorField field)
    {
        SelectRecord(field.Record, tab: "Advanced");
        var scope = new ContentEditorXmlScope(
            field.Record,
            field.Record.Element,
            field.Record.Name
        );
        xml.BindScopes(new[] { scope });
        xml.Show();
        if (
            XElement.Parse(scope.Text, LoadOptions.SetLineInfo).Element(field.MemberName)
            is IXmlLineInfo location
        )
            xml.FocusLocation(location.LineNumber, location.LinePosition);
    }

    /// <summary>
    /// Selects the page and inspector tab that present a validated field, then focuses it.
    /// </summary>
    /// <param name="field">The current project field to reveal.</param>
    /// <param name="validationError">The current-value failure to display beside the field.</param>
    /// <param name="mediaAddress">The particular recording reported by the validator.</param>
    internal void ShowField(
        ContentPackEditorField field,
        string validationError,
        string mediaAddress = null
    )
    {
        if (!TryLeaveInspector(() => ShowField(field, validationError, mediaAddress)))
            return;
        bool wasNavigatingValidationIssue = navigatingValidationIssue;
        navigatingValidationIssue = true;
        try
        {
            NavigateToField(field, validationError, mediaAddress);
        }
        finally
        {
            navigatingValidationIssue = wasNavigatingValidationIssue;
        }
    }

    /// <summary>
    /// Selects and focuses a validated field after pending XML has been resolved.
    /// </summary>
    /// <param name="field">The current project field to reveal.</param>
    /// <param name="validationError">The current-value failure to display beside the field.</param>
    /// <param name="mediaAddress">The particular recording reported by the validator.</param>
    private void NavigateToField(
        ContentPackEditorField field,
        string validationError,
        string mediaAddress
    )
    {
        searchInput.SetTextWithoutNotify(string.Empty);
        if (field.Record.Kind == nameof(Officer) && field.MemberName == nameof(Officer.CurrentRank))
        {
            ShowHiddenRankXml(field);
            return;
        }
        navigation.Render(catalogs, project.Mod?.ClientOnly == true);
        ContentEditorTreeNode page = navigation.FindFieldPage(field);
        if (
            page?.Key == ContentEditorContentSections.MapMarkersPageKey
            || page?.IsAudio == true && field.Record.Kind == nameof(FactionTheme)
        )
            form.SetInterfaceScope(field.Record.Key);
        else if (
            field.Record.Kind == nameof(FactionTheme)
            && ContentEditorContentSections.IsFactionInterfaceField(
                field,
                FactionThemes.IsNeutral(field.Record.Element.Element("FactionInstanceID")?.Value)
            )
        )
        {
            string category = ContentEditorContentSections.FactionArtworkCategory(field);
            page =
                navigation.Find(ContentEditorContentSections.GetInterfacePageKey(category)) ?? page;
            form.SetInterfaceScope(field.Record.Key);
        }
        ContentPackEditorRecord record = page?.Record ?? field.Record;
        if (page == null && field.Record.Kind == "EncyclopediaEntry")
        {
            ContentPackEditorRecord entity = catalogs
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(item => item.Planets))
                )
                .FirstOrDefault(candidate =>
                    ContentEditorContentSections.HasEncyclopedia(candidate)
                    && candidate.ID == field.Record.ID
                );
            if (entity != null)
                record = entity;
        }
        SelectRecord(record, page);
        if (record.Kind == nameof(GameEvent))
            return;
        string targetSection = FieldSection(field, page, record);
        ShowSection(targetSection);
        if (targetSection != "Advanced" && !form.FocusField(field, validationError, mediaAddress))
            ShowSection("Advanced");
        if (section != "Advanced")
            return;
        if (page?.MissionID != null && !xml.SelectFieldScope(field))
        {
            ContentEditorXmlScope scope = ContentEditorXmlScope
                .Create(field.Record, new[] { field })
                .FirstOrDefault();
            if (scope != null)
                ShowMissionXml(scope);
        }
        else if (page?.Key == ContentEditorContentSections.NeutralThemePageKey)
            xml.SelectFieldScope(field);
    }

    /// <summary>
    /// Resolves the inspector tab that owns an authored field.
    /// </summary>
    /// <param name="field">The field to display.</param>
    /// <param name="page">The combined page containing the field, when present.</param>
    /// <param name="record">The record selected in the navigation tree.</param>
    /// <returns>The owning inspector tab.</returns>
    private static string FieldSection(
        ContentPackEditorField field,
        ContentEditorTreeNode page,
        ContentPackEditorRecord record
    )
    {
        if (page?.IsAudio == true)
            return ContentEditorAudioCatalog.Section(field);
        if (page?.Key.StartsWith("factions/", StringComparison.Ordinal) == true)
            return ContentEditorContentSections.FactionSection(
                field,
                page.Key == ContentEditorContentSections.NeutralThemePageKey
            );
        if (record.Kind == "GameGenerationConfig")
            return ContentEditorContentSections.GenerationSection(field);
        if (record.Kind == "ContentPack" && field.MediaType == ContentPackEditorMediaType.Video)
            return ContentEditorContentSections.CutscenesSection;
        if (page?.MissionID != null)
            return field.Record.Kind == "GameConfig" ? "Rules" : "General";
        if (page?.Key == ContentEditorContentSections.MapMarkersPageKey)
            return "General";
        if (page?.Key == ContentEditorContentSections.PlanetSectorWindowPageKey)
            return "General";
        if (ContentEditorContentSections.IsIdentityArtworkField(field))
            return "General";
        if (ContentEditorPlanetArtwork.IsImageField(field))
            return ContentEditorPlanetArtwork.GetSection(field);
        if (ContentEditorContentSections.GetShipSection(field) is { } shipSection)
            return shipSection;
        if (
            record.Element != field.Record.Element
            || ContentEditorContentSections.HasEncyclopedia(record)
                && ContentEditorContentSections.IsEncyclopediaField(field)
        )
            return "Encyclopedia";
        return field.MediaType == ContentPackEditorMediaType.Audio ? "Audio"
            : field.IsMedia ? "Artwork"
            : "General";
    }

    /// <summary>
    /// Opens the owning record's artwork inspector and focuses a rendered asset's exact field.
    /// </summary>
    /// <param name="field">The field supplying the clicked preview image.</param>
    private void OpenAssetEditor(ContentPackEditorField field)
    {
        if (field == null)
            return;
        SelectRecord(field.Record);
        if (selectedRecord?.Element != field.Record.Element)
            return;
        ShowSection("Artwork");
        if (section == "Artwork")
            form.FocusField(field);
    }

    /// <summary>
    /// Opens named multi-selection, retaining repeated building quantities and destination weights.
    /// </summary>
    /// <param name="field">The authored reference list.</param>
    private void ShowFieldSelection(ContentPackEditorField field)
    {
        string quantity =
            field.MemberName == "TargetPlanets" ? "Weight"
            : field.MemberName == "FacilityTypeIDs" ? "Quantity"
            : null;
        selectionDialog.Show(
            field.Caption,
            project.GetReferenceOptions(field),
            ItemSelection.Count(field.Values),
            counts =>
            {
                SubmitField(field, new ItemSelection(counts).ApplyTo(field.Values));
                RefreshInspector();
            },
            quantity
        );
    }

    /// <summary>
    /// Opens named unit selection with explicit quantities for a placement or ship cargo.
    /// </summary>
    /// <param name="collection">The starting-unit collection.</param>
    private void ShowUnitSelection(ContentPackEditorCollection collection)
    {
        var counts = collection
            .Entries.GroupBy(entry => entry.Element("TypeID")?.Value ?? string.Empty)
            .ToDictionary(
                group => group.Key,
                group =>
                    checked((int)group.Sum(entry => (long)((int?)entry.Element("Count") ?? 0))),
                StringComparer.Ordinal
            );
        selectionDialog.Show(
            collection.Name == "Cargo" ? "Ship cargo" : "Starting units",
            project.GetCollectionUnitOptions(collection),
            counts,
            values =>
            {
                CollectionQuantitiesSubmitted?.Invoke(collection, values);
            },
            "Quantity"
        );
    }

    /// <summary>
    /// Forwards explicit entry creation to the workspace owner.
    /// </summary>
    /// <param name="collection">The destination collection.</param>
    /// <param name="entry">The new collection entry.</param>
    private void ForwardCollectionAdd(ContentPackEditorCollection collection, XElement entry) =>
        CollectionAddRequested?.Invoke(collection, entry);

    /// <summary>
    /// Requests a new component and returns it for selection.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="kind">The component to add.</param>
    /// <param name="position">The selected position on the hull, when available.</param>
    /// <param name="facing">The bearing of a new hardpoint.</param>
    /// <returns>The installed component.</returns>
    private XElement ForwardShipComponentAdd(
        ContentPackEditorRecord record,
        string kind,
        System.Numerics.Vector3? position,
        float facing
    ) => ShipComponentAddRequested?.Invoke(record, kind, position, facing);

    /// <summary>
    /// Confirms removal of the selected component before changing the document.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="component">The component to remove.</param>
    /// <param name="removed">Refreshes the selection after the document changes.</param>
    private void ConfirmShipComponentRemoval(
        ContentPackEditorRecord record,
        XElement component,
        Action removed
    ) =>
        confirmation.Show(
            "Remove this component?",
            "Remove component",
            () =>
            {
                if (record != selectedRecord || !record.GetShipComponents().Contains(component))
                    return;
                ShipComponentRemoveRequested?.Invoke(record, component);
                removed();
            }
        );

    /// <summary>
    /// Forwards the selected component's placement to the workspace.
    /// </summary>
    /// <param name="record">The record being edited.</param>
    /// <param name="component">The component being edited.</param>
    /// <param name="position">The placement in authored ship coordinates.</param>
    /// <param name="attachment">The model node selected by the author, if changing the attachment.</param>
    private void ForwardShipComponentMove(
        ContentPackEditorRecord record,
        XElement component,
        System.Numerics.Vector3? position,
        string attachment
    ) => ShipComponentMoved?.Invoke(record, component, position, attachment);

    /// <summary>
    /// Passes the completed bounds edit to the workspace that owns the pack.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="component">The installed part, or null for hull bounds.</param>
    /// <param name="bounds">The authored box, or null to clear it.</param>
    private void ForwardShipBounds(
        ContentPackEditorRecord record,
        XElement component,
        ComponentBounds bounds
    ) => ShipBoundsSubmitted?.Invoke(record, component, bounds);

    /// <summary>
    /// Publishes the selection's completed arc edit.
    /// </summary>
    /// <param name="record">The edited ship.</param>
    /// <param name="mount">The edited hardpoint.</param>
    /// <param name="coverage">The new coverage, or null to restore the default.</param>
    private void SubmitHardpointArc(
        ContentPackEditorRecord record,
        XElement mount,
        IReadOnlyList<FiringArcSector> coverage
    ) => HardpointArcSubmitted?.Invoke(record, mount, coverage);

    /// <summary>
    /// Forwards a modifier operation change to the project mutation owner.
    /// </summary>
    /// <param name="record">The owning trait.</param>
    /// <param name="modifier">The selected modifier row.</param>
    /// <param name="percentage">Whether to apply a percentage instead of a flat amount.</param>
    private void ForwardTraitModifierType(
        ContentPackEditorRecord record,
        XElement modifier,
        bool percentage
    ) => TraitModifierTypeRequested?.Invoke(record, modifier, percentage);

    /// <summary>
    /// Confirms removal of exactly one entry using its collection purpose.
    /// </summary>
    /// <param name="collection">The owning collection.</param>
    /// <param name="index">The selected entry.</param>
    private void ConfirmCollectionRemove(ContentPackEditorCollection collection, int index) =>
        confirmation.Show(
            collection.ItemType == typeof(LevelOfDetail) ? $"Remove LOD {index}?"
                : collection.ItemType == typeof(WeaponBank) ? "Remove this weapon bank?"
                : collection.Name == "Modifiers" ? "Delete this modifier?"
                : collection.ItemType == typeof(Hardpoint) ? "Delete this hardpoint?"
                : "Delete this starting setup entry?",
            collection.ItemType == typeof(LevelOfDetail) ? "Remove level"
                : collection.ItemType == typeof(WeaponBank) ? "Remove bank"
                : collection.Name == "Modifiers" ? "Delete modifier"
                : collection.ItemType == typeof(Hardpoint) ? "Delete hardpoint"
                : "Delete entry",
            () => CollectionRemoveRequested?.Invoke(collection, index)
        );

    /// <summary>
    /// Refreshes authored fields after a structural edit without replacing the workspace.
    /// </summary>
    internal void RefreshInspector()
    {
        form.Refresh();
        RefreshProjectState();
    }

    /// <summary>
    /// Submits a field edit and updates only the sidebar data affected by the change.
    /// </summary>
    /// <param name="field">The edited member.</param>
    /// <param name="values">The complete proposed values.</param>
    private void SubmitField(ContentPackEditorField field, IReadOnlyList<string> values)
    {
        ContentPackEditorRecord record = field.Record;
        string name = record.Name;
        string key = record.Key;
        int? revision = project?.EditRevision;
        FieldSubmitted?.Invoke(field, values);
        if (revision == project?.EditRevision)
            return;
        if (
            record.Name != name
            || record.Key != key
            || ContentEditorNavigation.ChangesHierarchy(field)
        )
            RefreshNavigationAfterEdit();
        else
            RefreshRecordThumbnails(field);
        InvalidateInterfaceThumbnails(field);
    }

    /// <summary>
    /// Refreshes visible artwork only when the edited value can change the image source.
    /// </summary>
    /// <param name="field">The committed field.</param>
    private void RefreshRecordThumbnails(ContentPackEditorField field)
    {
        bool sharedMessageImage =
            field.Record.Kind == nameof(FactionTheme)
            && ContentEditorContentSections.FactionArtworkCategory(field) == "Messages"
            && field.MediaType == ContentPackEditorMediaType.Image;
        if (sharedMessageImage)
            navigation.RefreshMessageThumbnailThemes(catalogs);
        if (
            !sharedMessageImage
            && field.MediaType != ContentPackEditorMediaType.Image
            && field.Record.Kind != nameof(MessageDefinition)
        )
            return;
        foreach (ContentEditorRecordRowView row in recordList.Rows)
            if (
                row.isActiveAndEnabled
                && row.Node != null
                && (
                    row.Node.Record?.Element == field.Record.Element
                    || row.Node.RelatedRecords.Any(record => record.Element == field.Record.Element)
                    || sharedMessageImage
                        && row.Node.Record?.Kind is nameof(MessageDefinition) or nameof(GameEvent)
                )
                && !ContentEditorInterfaceThumbnails.Supports(row.Node)
            )
                row.RefreshThumbnail(assets);
    }

    /// <summary>
    /// Invalidates previews of windows whose layout or theme the author changed.
    /// </summary>
    /// <param name="field">The committed edit.</param>
    private void InvalidateInterfaceThumbnails(ContentPackEditorField field)
    {
        string category =
            field.Record.Kind == nameof(FactionTheme)
                ? ContentEditorContentSections.FactionArtworkCategory(field)
                : null;
        bool all = field.IsFactionColor || category == "Default backgrounds";
        string pageKey = category switch
        {
            "Galaxy map icons" => ContentEditorContentSections.PlanetSectorWindowPageKey,
            null => field.Record.Catalog.IsMap
                ? ContentEditorContentSections.PlanetSectorWindowPageKey
            : field.Record.Kind == "ContentPack"
            && ContentEditorInterfaceThumbnails.Supports(selectedPage)
                ? selectedPage.Key
            : null,
            _ => ContentEditorContentSections.GetInterfacePageKey(category),
        };
        if (all || pageKey != null)
            InvalidateInterfaceThumbnails(all ? null : pageKey);
    }

    /// <summary>
    /// Retains previews of unchanged windows and queues updated captures for the visible rows.
    /// </summary>
    /// <param name="pageKey">The affected window, or null for changes shared by all windows.</param>
    private void InvalidateInterfaceThumbnails(string pageKey)
    {
        int revision = project?.EditRevision ?? 0;
        if (pageKey == null || revision - interfaceThumbnailRevision > 1)
            interfaceThumbnails.Clear();
        else
            interfaceThumbnails.Invalidate(pageKey);
        interfaceThumbnailRevision = revision;
        interfaceThumbnailsPending = ContentEditorInterfaceThumbnails.CanCapture;
        foreach (ContentEditorRecordRowView row in recordList.Rows)
            if (
                row.isActiveAndEnabled
                && ContentEditorInterfaceThumbnails.Supports(row.Node)
                && !interfaceThumbnails.TryGet(row.Node, out _)
            )
                row.SetInterfaceThumbnail(null);
    }

    /// <summary>
    /// Forwards one composed-preview placement to the project-owning controller.
    /// </summary>
    /// <param name="changes">The authored source-coordinate replacements.</param>
    private void SubmitArtworkPlacement(IReadOnlyList<ContentEditorArtworkPlacementChange> changes)
    {
        int? revision = project?.EditRevision;
        ArtworkPlacementSubmitted?.Invoke(changes);
        if (revision != project?.EditRevision && changes.Count > 0)
            InvalidateInterfaceThumbnails(changes[0].Field);
    }

    /// <summary>
    /// Forwards unchanged-field validation without mutating project data in the view.
    /// </summary>
    /// <param name="field">The member to validate.</param>
    private void ValidateField(ContentPackEditorField field) =>
        FieldValidationRequested?.Invoke(field);

    /// <summary>
    /// Returns the full header width to the title when no reset action is shown.
    /// </summary>
    private void HideSectionReset()
    {
        resetSectionButton.gameObject.SetActive(false);
        recordTitle.margin = Vector4.zero;
    }

    /// <summary>
    /// Shows the section reset only while the active inspector tab owns local overrides.
    /// </summary>
    private void UpdateResetSectionPresentation()
    {
        bool canReset =
            selectedRecord != null
            && section != "Advanced"
            && form.gameObject.activeSelf
            && form.GetOverriddenFields().Count > 0;
        if (!canReset)
        {
            HideSectionReset();
            return;
        }
        resetSectionButton.gameObject.SetActive(true);
        string scope = section switch
        {
            "General" => "settings",
            "Interfaces" => "interface",
            "Default backgrounds" => "backgrounds",
            _ => section.ToLowerInvariant(),
        };
        TMP_Text label = resetSectionButton.GetComponentInChildren<TMP_Text>();
        label.text = form.AudioLibrary.gameObject.activeSelf
            ? $"Reset all {scope}"
            : $"Reset {scope}";
        bool audio = selectedPage?.IsAudio == true;
        int width = Mathf.Max(124, Mathf.CeilToInt(label.GetPreferredValues(label.text).x) + 16);
        recordTitle.margin = new Vector4(0, 0, audio ? width + 8 : 0, 0);
        UILayout.SetTopRightRect(
            (RectTransform)resetSectionButton.transform,
            audio ? 0 : 220,
            audio ? 2 : 36,
            width,
            32
        );
    }

    /// <summary>
    /// Commits pending drafts before requesting one batch reset for the active inspector section.
    /// </summary>
    private void RequestSectionReset()
    {
        if (!CommitFields())
            return;
        IReadOnlyList<ContentPackEditorField> fields = form.GetOverriddenFields();
        if (fields.Count == 0)
            return;
        int hidden = form.AudioLibrary.CountHiddenChanges(fields);
        if (hidden == 0)
        {
            SectionInheritanceResetRequested?.Invoke(fields);
            return;
        }
        string message =
            hidden == 1
                ? "1 edited setting is partly or completely hidden by your filters."
                : $"{hidden} edited settings are partly or completely hidden by your filters.";
        confirmation.Show(
            $"Reset all {section.ToLowerInvariant()} settings to their inherited values?",
            "Reset all",
            () => SectionInheritanceResetRequested?.Invoke(fields),
            noteText: message + " You can undo this change.",
            focusCancel: true,
            plainText: true
        );
    }
}

/// <summary>
/// Describes an editor action for the shared menu control.
/// </summary>
internal sealed class ContentEditorMenuCommand : IContextMenuCommand
{
    private readonly Action action;
    public string Text { get; }
    public bool Enabled { get; }
    public IReadOnlyList<ContentEditorMenuCommand> Children { get; }
    public string Shortcut { get; }
    public bool IsChecked { get; }
    public bool IsApplicationCommand { get; }

    /// <summary>
    /// Creates a leaf action or submenu.
    /// </summary>
    /// <param name="text">The caption.</param>
    /// <param name="action">The selected action.</param>
    /// <param name="enabled">Whether selection is allowed.</param>
    /// <param name="children">The submenu entries.</param>
    /// <param name="shortcut">The optional keyboard hint.</param>
    /// <param name="isChecked">Whether this choice is selected.</param>
    /// <param name="isApplicationCommand">Whether the command is independent of the project workspace.</param>
    internal ContentEditorMenuCommand(
        string text,
        Action action = null,
        bool enabled = true,
        IReadOnlyList<ContentEditorMenuCommand> children = null,
        string shortcut = null,
        bool isChecked = false,
        bool isApplicationCommand = false
    )
    {
        Text = text;
        this.action = action;
        Enabled = enabled;
        Children = children ?? Array.Empty<ContentEditorMenuCommand>();
        Shortcut = shortcut;
        IsChecked = isChecked;
        IsApplicationCommand = isApplicationCommand;
    }

    /// <summary>
    /// Executes this menu action after selection.
    /// </summary>
    internal void Execute()
    {
        action?.Invoke();
    }
}
