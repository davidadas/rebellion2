using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Selects the interaction state displayed by a composed faction-interface preview.
/// </summary>
public enum ContentEditorArtworkPreviewState
{
    Default,
    Disabled,
}

/// <summary>
/// Displays exact gameplay-window prefabs for one faction-artwork surface.
/// </summary>
[ExecuteAlways]
public sealed class ContentEditorArtworkWindowPreview
    : UIBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerMoveHandler,
        IPointerClickHandler,
        IContentEditorArtworkDragPreview,
        IScrollHandler
{
    private const float _maximumScale = 3f;
    private const int _surfacePadding = 12;
    private const int _windowGap = 12;
    private const float _maximumStrategyZoom = 4f;
    private const float _zoomStep = 0.05f;
    internal const string ConfirmationCategory = "Confirmation Window";
    internal const string PlanetHeaderCategory = "Planet Window Header";
    internal const string GalaxyMapCategory = "Galaxy map";
    internal const string GalaxyMapWindowName = "GalaxyMap";
    internal const string ConstructionWindowName = "ConstructionWindow";
    internal const string FinderWindowName = "FinderWindow";
    internal const string MessagesWindowName = "MessagesWindow";
    public const string MessagesIndexPanelName = "MessagesIndexPanel";
    internal const string MissionChoicesPanel = "Mission choices";
    internal const string MissionParticipantsPanel = "Agents and decoys";
    internal const string MissionCreateWindowName = "MissionCreateWindow";
    internal const string MissionResponsePanelName = "Mission response";
    public const string PlanetHeaderWindowName = "PlanetWindowShell";

    internal const string AdvisorObjectivesPanel = "Objectives";

    internal static readonly (
        string Name,
        BattleAlertPanel Panel,
        BattleResultCategory Category,
        bool Planetary
    )[] BattleResultPanels =
    {
        ("Fleet losses", BattleAlertPanel.FirstForces, BattleResultCategory.CapitalShips, false),
        ("Fleet personnel", BattleAlertPanel.FirstForces, BattleResultCategory.Personnel, false),
        ("Planetary losses", BattleAlertPanel.FirstForces, BattleResultCategory.Troops, true),
        ("Planetary personnel", BattleAlertPanel.FirstForces, BattleResultCategory.Personnel, true),
        ("Direct forces", BattleAlertPanel.SystemAssets, BattleResultCategory.CapitalShips, false),
    };

    internal static readonly (
        string Name,
        string Subject,
        FinderMode Mode,
        bool Alternate,
        string BackgroundMember
    )[] FinderPanels =
    {
        (
            "System finder",
            "systems",
            FinderMode.Systems,
            false,
            nameof(FinderWindowTheme.SystemFinderBackgroundImagePath)
        ),
        (
            "Fleet finder",
            "fleets",
            FinderMode.Fleets,
            false,
            nameof(FinderWindowTheme.FleetFinderBackgroundImagePath)
        ),
        (
            "Ship finder",
            "ships",
            FinderMode.Fleets,
            true,
            nameof(FinderWindowTheme.ShipFinderBackgroundImagePath)
        ),
        (
            "Troop finder",
            "troops",
            FinderMode.Troops,
            false,
            nameof(FinderWindowTheme.TroopFinderBackgroundImagePath)
        ),
        (
            "Officer finder",
            "officers",
            FinderMode.Personnel,
            false,
            nameof(FinderWindowTheme.PersonnelFinderBackgroundImagePath)
        ),
        (
            "Special forces finder",
            "special forces",
            FinderMode.Personnel,
            true,
            nameof(FinderWindowTheme.SpecialForcesFinderBackgroundImagePath)
        ),
    };

    private static readonly IReadOnlyDictionary<string, string[]> _windowNames = new Dictionary<
        string,
        string[]
    >(StringComparer.Ordinal)
    {
        [ContentEditorContentSections.GalacticInformationDisplayCategory] = new[]
        {
            "GalacticInformationDisplay",
        },
        ["Defense window"] = new[] { "DefenseWindow" },
        ["Fleet window"] = new[] { "FleetWindow" },
        ["Missions"] = new[] { "MissionsWindow" },
        [ContentEditorContentSections.MissionCreateCategory] = new[] { "MissionCreateWindow" },
        [ContentEditorContentSections.FacilitiesCategory] = new[] { "FacilityWindow" },
        [ContentEditorContentSections.ConstructionCategory] = new[] { ConstructionWindowName },
        ["Status window"] = new[] { "StatusWindow" },
        ["Messages"] = new[] { MessagesWindowName },
        ["Combat"] = new[] { "BattleAlertWindow" },
        [ContentEditorContentSections.CombatResultsCategory] = new[]
        {
            ContentEditorContentSections.CombatResultsCategory,
        },
        ["Window title bars"] = new[] { "WindowTitlePreview" },
        [ConfirmationCategory] = new[] { "ConfirmationDialog", "ConfirmDialogWindow" },
        [PlanetHeaderCategory] = new[] { PlanetHeaderWindowName },
        [GalaxyMapCategory] = new[] { GalaxyMapWindowName },
        ["Encyclopedia"] = new[] { "EncyclopediaWindow", EncyclopediaDetailWindowName },
        [ContentEditorContentSections.FinderCategory] = new[] { FinderWindowName },
        ["Advisor"] = new[] { "AdvisorReportWindow" },
        ["Strategy view"] = new[] { "StrategyView" },
    };

    public const string EncyclopediaDetailWindowName = "EncyclopediaDetailWindow";

    [SerializeField]
    private RectTransform zoomToolbar;

    [SerializeField]
    private Button zoomIn;

    [SerializeField]
    private Button zoomOut;

    [SerializeField]
    private Button fitZoom;

    [SerializeField]
    private TMP_Text zoomLabel;

    [SerializeField]
    private RectTransform finderThumbnailPrefab;

    [SerializeField]
    private RectTransform encyclopediaThumbnailPrefab;

    private Texture2D grabCursor;
    private Texture2D grabbingCursor;
    private Texture2D appliedCursor;
    private ContentEditorMacMagnification macMagnification;
    private float strategyZoom = 1f;
    private Vector2 strategyPan;
    private Vector2 panPointer;
    private bool panning;
    private bool pointerInPreview;
    private Vector2 pointerPosition;
    private Camera pointerCamera;
    internal bool CanZoom => AllowZoom && zoomToolbar != null;

    internal bool AllowZoom { get; set; }
    internal bool SelectOnSingleClick { get; set; }
    private string activeWindowName;

    private string activeCategory;
    private Vector2Int artworkDragDelta;
    private Vector2 artworkDragOrigin;
    private ContentEditorArtworkEditTarget draggedTarget;
    private RectTransform dragSpace;
    private ContentEditorArtworkEditTarget hoveredTarget;
    private ContentEditorArtworkEditTarget popupArea;
    private RectTransform popupRoot;
    private RectTransform popupViewport;

    private readonly List<ContentPackEditorField> renderedFields = new();
    private readonly Dictionary<RawImage, (string Button, string Faction)> finderTabSources = new();
    private readonly List<CanvasGroup> listsWithSuspendedInput = new();

    /// <summary>
    /// Raised when editable artwork is intentionally opened from the composed window.
    /// </summary>
    public event Action<ContentPackEditorField> ArtworkOpened;

    /// <summary>
    /// Raised after a click-drag gesture produces authored source-coordinate replacements.
    /// </summary>
    public event Action<IReadOnlyList<ContentEditorArtworkPlacementChange>> ArtworkMoved;

    /// <summary>
    /// Gets the faction-theme fields currently represented by literal editable images.
    /// </summary>
    internal IReadOnlyList<ContentPackEditorField> RenderedFields => renderedFields;

    /// <summary>
    /// Finds the theme setting that supplies a visible tab, even when it uses prefab artwork.
    /// </summary>
    /// <param name="control">A layer or edit target on the rendered tab.</param>
    /// <returns>The setting and whether another tab falls back to it, or null for other controls.</returns>
    internal (string Button, string Faction, bool Shared)? GetFinderTab(Component control)
    {
        if (
            finderTabSources.Count == 0
            || control == null
            || !control.TryGetComponent(out RawImage image)
            || !finderTabSources.TryGetValue(image, out var source)
        )
            return null;
        return (
            source.Button,
            source.Faction,
            finderTabSources.Any(tab => tab.Key != image && tab.Value == source)
        );
    }

    /// <summary>
    /// Reports whether an exact gameplay-window preview is authored for a category.
    /// </summary>
    /// <param name="category">The faction-artwork category.</param>
    /// <returns>True when at least one matching window exists.</returns>
    public bool Supports(string category) => GetWindows(category).Count > 0;

    /// <summary>
    /// Lists the panels available for a window's editing preview.
    /// </summary>
    /// <param name="category">The interface category.</param>
    /// <returns>The authored panel names.</returns>
    internal IReadOnlyList<string> GetWindowNames(string category) =>
        _windowNames.TryGetValue(category, out string[] names) ? names : Array.Empty<string>();

    /// <summary>
    /// Resolves a preview panel to the gameplay prefab it uses.
    /// </summary>
    /// <param name="panel">The selected preview panel.</param>
    /// <returns>The prefab name that owns the panel's controls.</returns>
    internal static string GetPreviewWindowName(string panel) =>
        panel is MissionChoicesPanel or MissionParticipantsPanel ? MissionCreateWindowName
        : panel is MissionResponsePanelName or MessagesIndexPanelName ? MessagesWindowName
        : panel == AdvisorObjectivesPanel ? "AdvisorReportWindow"
        : panel == ContentEditorContentSections.CombatResultsCategory
        || BattleResultPanels.Any(entry => entry.Name == panel)
            ? "BattleAlertWindow"
        : FinderPanels.Any(entry => entry.Name == panel) ? FinderWindowName
        : panel;

    /// <summary>
    /// Selects artwork immediately when the preview is used as an interface editor.
    /// </summary>
    /// <param name="field">The image represented by the selected control.</param>
    /// <returns>Whether the editor handled this selection.</returns>
    internal bool TrySelectArtwork(ContentPackEditorField field)
    {
        if (
            !SelectOnSingleClick
            || field?.Record.Kind is not (nameof(FactionTheme) or "ContentPack")
        )
            return false;
        ArtworkOpened?.Invoke(field);
        return true;
    }

    /// <summary>
    /// Binds the Strategy view's own zoom controls.
    /// </summary>
    protected override void Awake()
    {
        base.Awake();
        if (zoomToolbar == null)
            return;
        zoomIn.onClick.AddListener(() => ChangeZoom(strategyZoom + _zoomStep, Vector2.zero));
        zoomOut.onClick.AddListener(() => ChangeZoom(strategyZoom - _zoomStep, Vector2.zero));
        fitZoom.onClick.AddListener(FitStrategyView);
        grabCursor = ContentEditorHandCursor.Create(closed: false);
        grabbingCursor = ContentEditorHandCursor.Create(closed: true);
        if (Application.platform == RuntimePlatform.OSXPlayer)
            macMagnification = new ContentEditorMacMagnification();
    }

    /// <summary>
    /// Shows the zoom controls above the Strategy view.
    /// </summary>
    /// <param name="top">The toolbar's top offset in the inspector.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="parent">The optional fixed toolbar parent.</param>
    /// <param name="alignRight">Whether the selector occupies the left side of the toolbar.</param>
    internal void PlaceZoomControls(
        int top,
        int width,
        Transform parent = null,
        bool alignRight = false
    )
    {
        if (!CanZoom)
            return;
        zoomToolbar.SetParent(parent ?? transform.parent, false);
        const int toolbarWidth = 254;
        UILayout.SetSourceRect(
            zoomToolbar,
            Mathf.Max(4, alignRight ? width - toolbarWidth : (width - toolbarWidth) / 2),
            top,
            toolbarWidth,
            34
        );
        zoomToolbar.gameObject.SetActive(true);
        RefreshZoomControls();
    }

    /// <summary>
    /// Restores the full unpanned Strategy view.
    /// </summary>
    private void FitStrategyView()
    {
        strategyZoom = 1f;
        strategyPan = Vector2.zero;
        Layout(GetWindows(activeCategory));
    }

    /// <summary>
    /// Changes the Strategy zoom while keeping an inspection point under the pointer.
    /// </summary>
    /// <param name="scale">The requested zoom relative to fit.</param>
    /// <param name="anchor">The viewport point measured from the center.</param>
    private void ChangeZoom(float scale, Vector2 anchor)
    {
        if (!CanZoom || draggedTarget != null || panning)
            return;
        float next = Mathf.Clamp(scale, 1f, _maximumStrategyZoom);
        strategyPan = anchor + (strategyPan - anchor) * (next / strategyZoom);
        strategyZoom = next;
        ResetHover();
        Layout(GetWindows(activeCategory));
    }

    /// <summary>
    /// Updates the visible zoom percentage and enables only applicable controls.
    /// </summary>
    private void RefreshZoomControls()
    {
        if (zoomToolbar == null)
            return;
        zoomLabel.text = Mathf.RoundToInt(strategyZoom * 100f) + "%";
        zoomOut.interactable = strategyZoom > 1f;
        fitZoom.interactable = strategyZoom > 1f;
        zoomIn.interactable = strategyZoom < _maximumStrategyZoom;
    }

    /// <summary>
    /// Reports whether a primary-button drag will move the targeted artwork.
    /// </summary>
    /// <param name="target">The artwork hit by the pointer.</param>
    /// <returns>True for movable artwork or a backdrop selected for repositioning.</returns>
    private static bool CanDragArtwork(ContentEditorArtworkEditTarget target) =>
        target?.CanMove == true
        && (
            !target.IsBackdrop
            || target.IsSelectedForPlacement
            || Input.GetKey(KeyCode.LeftAlt)
            || Input.GetKey(KeyCode.RightAlt)
        );

    /// <summary>
    /// Shows resize arrows at editable edges and the hand over panning areas.
    /// </summary>
    private void RefreshCursor()
    {
        if (!Application.isPlaying)
            return;
        Vector2Int edges =
            draggedTarget != null ? draggedTarget.ActiveResizeEdges
            : pointerInPreview && hoveredTarget != null
                ? hoveredTarget.GetResizeEdges(pointerPosition, pointerCamera)
            : Vector2Int.zero;
        Texture2D cursor =
            panning ? grabbingCursor
            : edges != Vector2Int.zero ? ContentEditorHandCursor.GetResizeCursor(edges)
            : CanZoom && pointerInPreview && draggedTarget == null && !CanDragArtwork(hoveredTarget)
                ? grabCursor
            : null;
        if (cursor == appliedCursor)
            return;
        appliedCursor = cursor;
        Cursor.SetCursor(
            cursor,
            cursor == null ? Vector2.zero : new Vector2(16, 16),
            CursorMode.Auto
        );
    }

    /// <summary>
    /// Refreshes the cursor during modifier changes and applies macOS trackpad zoom.
    /// </summary>
    private void LateUpdate()
    {
        if (!pointerInPreview || !CanZoom)
            return;
        RefreshCursor();
        if (macMagnification == null)
            return;
        if (!Application.isFocused)
        {
            macMagnification.Detach();
            return;
        }
        if (
            macMagnification.TryRead(out float factor)
            && TryGetPreviewPoint(pointerPosition, pointerCamera, out Vector2 point)
        )
            ChangeZoom(strategyZoom * factor, point);
    }

    /// <summary>
    /// Releases cursor textures created for this preview.
    /// </summary>
    protected override void OnDestroy()
    {
        ContentEditorHandCursor.Release(grabCursor);
        ContentEditorHandCursor.Release(grabbingCursor);
        base.OnDestroy();
    }

    /// <summary>
    /// Reports whether the currently rendered controls can visibly represent another artwork state.
    /// </summary>
    /// <param name="surfaceFields">The theme fields owned by the selected interface surface.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="state">The candidate state.</param>
    /// <returns>True when at least one visible target has a distinct, loadable field for the state.</returns>
    internal bool CanRenderState(
        IReadOnlyList<ContentPackEditorField> surfaceFields,
        ContentAssets assets,
        ContentEditorArtworkPreviewState state
    )
    {
        if (surfaceFields == null)
            throw new ArgumentNullException(nameof(surfaceFields));
        if (assets == null)
            throw new ArgumentNullException(nameof(assets));
        if (state == ContentEditorArtworkPreviewState.Default)
            return true;

        return GetComponentsInChildren<ContentEditorArtworkEditTarget>()
            .SelectMany(target => target.Fields)
            .Any(field =>
            {
                ContentPackEditorField stateField = ResolvePreviewStateField(
                    field,
                    surfaceFields,
                    state
                );
                Texture2D stateTexture = ResolveFieldTexture(stateField, assets);
                Texture2D defaultTexture = ResolveFieldTexture(field, assets);
                return stateField != field
                    && stateTexture != null
                    && stateTexture != defaultTexture;
            });
    }

    /// <summary>
    /// Fits the full gameplay window gallery within the available browser space.
    /// </summary>
    /// <param name="category">The faction-artwork category.</param>
    /// <param name="availableWidth">The available browser width.</param>
    /// <param name="availableHeight">The available height for the gallery.</param>
    /// <returns>The preferred displayed surface size.</returns>
    public Vector2Int GetPreferredSize(
        string category,
        int availableWidth,
        int availableHeight = int.MaxValue
    )
    {
        IReadOnlyList<RectTransform> windows = GetWindows(category);
        if (windows.Count == 0)
            return Vector2Int.zero;

        GetSourceBounds(windows, out int sourceWidth, out int sourceHeight);
        float widthScale = (availableWidth - _surfacePadding * 2f) / sourceWidth;
        float heightScale = (availableHeight - _surfacePadding * 2f) / sourceHeight;
        float scale = Mathf.Min(
            _maximumScale,
            Mathf.Max(0.1f, widthScale),
            Mathf.Max(0.1f, heightScale)
        );
        return new Vector2Int(
            Mathf.CeilToInt(sourceWidth * scale) + _surfacePadding * 2,
            Mathf.CeilToInt(sourceHeight * scale) + _surfacePadding * 2
        );
    }

    /// <summary>
    /// Displays and re-themes the exact gameplay windows assigned to one artwork category.
    /// </summary>
    /// <param name="category">The faction-artwork category.</param>
    /// <param name="project">The working pack whose records supply representative content.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="themeFields">Every editable interface field on the selected faction theme.</param>
    /// <param name="surfaceFields">The theme fields represented by the selected surface.</param>
    /// <param name="themeRecord">The working theme document that owns the layouts.</param>
    /// <param name="state">The interaction state to project across compatible controls.</param>
    /// <param name="headerLayout">The working pack's shared planet window header overrides.</param>
    /// <param name="windowName">The individual panel to display, or null for every panel.</param>
    /// <param name="selectedField">The control whose preview content should be displayed.</param>
    public void Render(
        string category,
        ContentPackEditorProject project,
        FactionTheme theme,
        ContentAssets assets,
        IReadOnlyList<ContentPackEditorField> themeFields,
        IReadOnlyList<ContentPackEditorField> surfaceFields,
        ContentPackEditorRecord themeRecord,
        ContentEditorArtworkPreviewState state = ContentEditorArtworkPreviewState.Default,
        PlanetWindowHeaderLayout headerLayout = null,
        string windowName = null,
        ContentPackEditorField selectedField = null
    )
    {
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        if (theme == null)
            throw new ArgumentNullException(nameof(theme));
        if (assets == null)
            throw new ArgumentNullException(nameof(assets));
        if (themeFields == null)
            throw new ArgumentNullException(nameof(themeFields));
        if (surfaceFields == null)
            throw new ArgumentNullException(nameof(surfaceFields));

        Clear();
        activeCategory = category;
        activeWindowName = GetPreviewWindowName(windowName);
        ContentEditorArtworkPreviewContent content = new(project, theme, assets);
        IReadOnlyList<RectTransform> windows = GetWindows(category);
        IReadOnlyList<string> panels = GetWindowNames(category);
        gameObject.SetActive(windows.Count > 0);
        foreach (RectTransform window in windows)
            window.gameObject.SetActive(true);
        foreach (RectTransform window in windows)
        {
            string panel =
                windowName ?? panels.First(name => GetPreviewWindowName(name) == window.name);
            foreach (
                ContentEditorArtworkEditTarget target in window.GetComponentsInChildren<ContentEditorArtworkEditTarget>(
                    true
                )
            )
                target.Clear();
            RenderWindow(
                window,
                content,
                theme,
                assets,
                project.Definition,
                headerLayout,
                panel,
                selectedField,
                state
            );
            AttachEditCommands(window, themeFields, surfaceFields, assets, state, panel, content);
            if (category == "Strategy view")
                AttachHudPlacement(window, themeRecord, surfaceFields);
        }
        activeCategory = category;
        Layout(windows);
        RefreshCursor();
    }

    /// <summary>
    /// Changes animation playback while keeping the current preview frame visible.
    /// </summary>
    /// <param name="playing">Whether sprite-sheet animations should advance.</param>
    internal void SetPlayback(bool playing)
    {
        foreach (
            SpriteSheetAnimationView animation in GetComponentsInChildren<SpriteSheetAnimationView>()
        )
            animation.PlaybackPaused = !playing;
    }

    /// <summary>
    /// Shows the standard non-faction confirmation dialog in the shared preview surface.
    /// </summary>
    /// <param name="assets">The installed content supplying the dialog artwork.</param>
    /// <param name="artwork">The working pack's confirmation artwork overrides.</param>
    /// <param name="messageArea">The working pack's message text rectangle.</param>
    internal void RenderConfirmation(
        ContentAssets assets,
        ConfirmationWindowArtwork artwork,
        SourceRectLayout messageArea
    )
    {
        Clear();
        activeCategory = ConfirmationCategory;
        activeWindowName = "ConfirmationDialog";
        IReadOnlyList<RectTransform> windows = GetWindows(ConfirmationCategory);
        gameObject.SetActive(windows.Count > 0);
        foreach (RectTransform window in windows)
        {
            RenderConfirmationWindow(window, assets, artwork);
            window.GetComponent<ConfirmationDialogView>().SetConfirmationMessageArea(messageArea);
        }
        Layout(windows);
    }

    /// <summary>
    /// Copies the corresponding gameplay window into an offscreen thumbnail surface.
    /// </summary>
    /// <param name="parent">The offscreen canvas receiving the copy.</param>
    /// <param name="category">The editor interface category.</param>
    /// <param name="panel">The optional gameplay mode represented by the sidebar page.</param>
    /// <param name="project">The current working pack.</param>
    /// <param name="theme">The faction presentation for the thumbnail.</param>
    /// <param name="assets">The pack's resolved artwork.</param>
    /// <returns>The live thumbnail surface, or null if the window is unavailable.</returns>
    internal RectTransform CreateThumbnailSurface(
        Transform parent,
        string category,
        string panel,
        ContentPackEditorProject project,
        FactionTheme theme,
        ContentAssets assets
    )
    {
        if (!_windowNames.TryGetValue(category, out string[] names))
            return null;
        string previewPanel = panel ?? names[0];
        string name = GetPreviewWindowName(previewPanel);
        // These windows reuse button slots. Cloning the live preview would make the last
        // panel's textures and positions the defaults for a different page or project.
        RectTransform template = category switch
        {
            ContentEditorContentSections.FinderCategory => finderThumbnailPrefab,
            "Encyclopedia" => encyclopediaThumbnailPrefab,
            _ => transform.Find(name) as RectTransform,
        };
        if (template == null)
            return null;

        RectTransform window = Instantiate(template, parent, false);
        window.name = name;
        ContentBindings.Apply(window.gameObject, assets);
        foreach (
            var editTarget in window.GetComponentsInChildren<ContentEditorArtworkEditTarget>(true)
        )
        {
            editTarget.Clear();
            editTarget.enabled = false;
        }
        window.gameObject.SetActive(true);
        RenderWindow(
            window,
            new ContentEditorArtworkPreviewContent(project, theme, assets),
            theme,
            assets,
            project.Definition,
            project.Definition.PlanetWindowHeaderLayout,
            previewPanel,
            null
        );
        InterfaceLayerBinding.Apply(
            window.gameObject,
            project.Definition.InterfaceLayers,
            theme?.InterfaceLayers,
            restoreDefaults: true
        );
        return window;
    }

    /// <summary>
    /// Applies shared artwork and renders one representative gameplay window.
    /// </summary>
    /// <param name="window">The gameplay window copy.</param>
    /// <param name="content">The sample content for the working pack.</param>
    /// <param name="theme">The selected faction appearance.</param>
    /// <param name="assets">The current asset store.</param>
    /// <param name="pack">The working pack definition.</param>
    /// <param name="headerLayout">The pack's shared header settings.</param>
    /// <param name="panel">The optional gameplay mode of this preview.</param>
    /// <param name="selectedField">The control that determines which content is visible.</param>
    /// <param name="state">The selected preview state.</param>
    private static void RenderWindow(
        RectTransform window,
        ContentEditorArtworkPreviewContent content,
        FactionTheme theme,
        ContentAssets assets,
        ContentPackDefinition pack,
        PlanetWindowHeaderLayout headerLayout,
        string panel,
        ContentPackEditorField selectedField,
        ContentEditorArtworkPreviewState state = ContentEditorArtworkPreviewState.Default
    )
    {
        if (window.TryGetComponent(out ConfirmationDialogView dialog))
        {
            RenderConfirmationWindow(window, assets, pack.ConfirmationWindowArtwork);
            dialog.SetConfirmationMessageArea(pack.ConfirmationMessageArea);
            return;
        }

        foreach (
            var binding in window.GetComponentsInChildren<ContentEditorThemeTextureBinding>(true)
        )
            binding.Apply(theme, assets);
        foreach (var binding in window.GetComponentsInChildren<ContentTextureBinding>(true))
        {
            if (!string.IsNullOrEmpty(binding.WindowBackgroundID))
                binding.Bind(assets, pack);
        }
        ContentEditorArtworkWindowPreviewRenderer.Render(
            window,
            content,
            theme,
            assets,
            selectedField,
            panel,
            state == ContentEditorArtworkPreviewState.Disabled
        );
        if (window.TryGetComponent(out PlanetWindowHeader header))
            header.Apply(headerLayout, assets);
        DisableGameplayInput(window);
    }

    /// <summary>
    /// Initializes the confirmation dialog as a representative static window.
    /// </summary>
    /// <param name="window">The copied confirmation dialog.</param>
    /// <param name="assets">The resolved pack artwork.</param>
    /// <param name="artwork">The pack's optional dialog artwork.</param>
    private static void RenderConfirmationWindow(
        RectTransform window,
        ContentAssets assets,
        ConfirmationWindowArtwork artwork
    )
    {
        ConfirmationDialogView dialog = window.GetComponent<ConfirmationDialogView>();
        dialog.InitializeContent(assets, artwork);
        dialog.Show("Are you sure you want to quit?", takeFocus: false);
        DisableGameplayInput(window);
    }

    /// <summary>
    /// Prevents copied gameplay controls from consuming authoring clicks inside the preview.
    /// </summary>
    /// <param name="window">The copied gameplay window used only for artwork authoring.</param>
    private static void DisableGameplayInput(RectTransform window)
    {
        foreach (Selectable selectable in window.GetComponentsInChildren<Selectable>(true))
            selectable.enabled = false;
        foreach (UIRaycastArea hitArea in window.GetComponentsInChildren<UIRaycastArea>(true))
            hitArea.enabled = false;
    }

    /// <summary>
    /// Binds the HUD counters and autosave indicator to their gameplay placement settings.
    /// </summary>
    /// <param name="window">The rendered strategy view.</param>
    /// <param name="themeRecord">The faction theme document that owns the counter layouts.</param>
    /// <param name="surfaceFields">The HUD's configured artwork fields.</param>
    private void AttachHudPlacement(
        RectTransform window,
        ContentPackEditorRecord themeRecord,
        IReadOnlyList<ContentPackEditorField> surfaceFields
    )
    {
        StrategyHudView hud = window.GetComponentInChildren<StrategyHudView>(true);
        if (hud == null || themeRecord == null)
            return;

        string hudMember = nameof(FactionTheme.TacticalHUDLayout);
        XElement hudLayout = themeRecord.Element.Element(hudMember) ?? new XElement(hudMember);
        Action attach = () =>
        {
            if (hudLayout.Parent == null)
                themeRecord.Element.Add(hudLayout);
        };
        foreach (TextMeshProUGUI counter in hud.GetComponentsInChildren<TextMeshProUGUI>())
        {
            string layoutName = counter.name switch
            {
                "TickTextField" => nameof(TacticalHUDLayout.TickCounterSourceLayout),
                "RawMaterialsTextField" => nameof(TacticalHUDLayout.RawMaterialsSourceLayout),
                "RefinedMaterialsTextField" => nameof(
                    TacticalHUDLayout.RefinedMaterialsSourceLayout
                ),
                "MaintenanceTextField" => nameof(TacticalHUDLayout.MaintenanceSourceLayout),
                _ => null,
            };
            if (layoutName == null)
                continue;

            ContentPackEditorField[] fields = ContentEditorArtworkPlacement.CreateRectangleFields(
                themeRecord,
                hudLayout,
                layoutName,
                UILayout.GetSourceRect(counter.rectTransform),
                attach
            );
            ContentEditorArtworkEditTarget target =
                counter.GetComponent<ContentEditorArtworkEditTarget>()
                ?? counter.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
            target.BindPlacement(
                new ContentEditorArtworkPlacement(fields[0], fields[1], new(fields[2], fields[3]))
            );
        }

        RectTransform indicator = hud.SaveIndicatorTransform;
        foreach (
            var imageTarget in indicator.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
        )
            imageTarget.Clear();
        if (!indicator.TryGetComponent<RawImage>(out var hitArea))
        {
            hitArea = indicator.gameObject.AddComponent<RawImage>();
            hitArea.color = Color.clear;
        }
        ContentPackEditorField[] bounds = ContentEditorArtworkPlacement.CreateRectangleFields(
            themeRecord,
            hudLayout,
            nameof(TacticalHUDLayout.SaveIndicatorSourceLayout),
            UILayout.GetSourceRect(indicator),
            attach
        );
        ContentPackEditorField artwork = surfaceFields.FirstOrDefault(field =>
            field.Container?.Name == nameof(FactionTheme.SaveIndicatorAnimation)
            && field.MemberName == nameof(SpriteSheetAnimationTheme.ImagePath)
        );
        ContentEditorArtworkEditTarget saveTarget =
            indicator.GetComponent<ContentEditorArtworkEditTarget>()
            ?? indicator.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
        saveTarget.Bind(
            artwork ?? bounds[0],
            artwork ?? bounds[0],
            OpenArtwork,
            default,
            default,
            null,
            new[]
            {
                new ContentEditorArtworkPlacement(bounds[0], bounds[1], new(bounds[2], bounds[3])),
            }
        );
    }

    /// <summary>
    /// Publishes navigation from one rendered editable image.
    /// </summary>
    /// <param name="field">The exact authored field supplying the image.</param>
    private void OpenArtwork(ContentPackEditorField field) => ArtworkOpened?.Invoke(field);

    /// <summary>
    /// Lets the layout preview receive clicks and drags over the items in a list.
    /// </summary>
    /// <param name="list">The list whose rectangle is being edited.</param>
    private void SuspendListInput(GameObject list)
    {
        if (!list.TryGetComponent(out CanvasGroup group))
            group = list.AddComponent<CanvasGroup>();
        if (!group.blocksRaycasts)
            return;
        group.blocksRaycasts = false;
        listsWithSuspendedInput.Add(group);
    }

    /// <summary>
    /// Hides every window preview and forgets the active category.
    /// </summary>
    public void Clear()
    {
        SetPopupArea(null, null);
        CancelArtworkMove();
        panning = false;
        pointerInPreview = false;
        macMagnification?.Detach();
        if (zoomToolbar != null)
            zoomToolbar.gameObject.SetActive(false);
        foreach (CanvasGroup group in listsWithSuspendedInput)
            if (group != null)
                group.blocksRaycasts = true;
        listsWithSuspendedInput.Clear();
        renderedFields.Clear();
        finderTabSources.Clear();
        activeCategory = null;
        activeWindowName = null;
        RefreshCursor();
        foreach (Transform child in transform)
            child.gameObject.SetActive(false);
        gameObject.SetActive(false);
    }

    /// <summary>
    /// Clears transient pointer state before the preview surface becomes inactive.
    /// </summary>
    protected override void OnDisable()
    {
        CancelArtworkMove();
        panning = false;
        pointerInPreview = false;
        macMagnification?.Detach();
        RefreshCursor();
        ResetHover();
        base.OnDisable();
    }

    /// <summary>
    /// Refits the active window gallery after the artwork browser changes size.
    /// </summary>
    protected override void OnRectTransformDimensionsChange()
    {
        base.OnRectTransformDimensionsChange();
        if (!string.IsNullOrEmpty(activeCategory))
            Layout(GetWindows(activeCategory));
    }

    /// <summary>
    /// Finds the authored gameplay windows assigned to one category.
    /// </summary>
    /// <param name="category">The faction-artwork category.</param>
    /// <returns>The matching window transforms in display order.</returns>
    private List<RectTransform> GetWindows(string category)
    {
        List<RectTransform> windows = new();
        if (category == null || !_windowNames.TryGetValue(category, out string[] names))
            return windows;

        foreach (string panel in names)
        {
            string windowName = GetPreviewWindowName(panel);
            if (
                category == activeCategory
                && activeWindowName != null
                && windowName != activeWindowName
            )
                continue;
            if (transform.Find(windowName) is RectTransform window)
                windows.Add(window);
        }
        return windows;
    }

    /// <summary>
    /// Arranges the active windows at an enlarged uniform scale within the preview surface.
    /// </summary>
    /// <param name="windows">The windows to arrange.</param>
    private void Layout(IReadOnlyList<RectTransform> windows)
    {
        if (windows.Count == 0)
            return;

        GetSourceBounds(windows, out int sourceWidth, out int sourceHeight);
        Rect bounds = ((RectTransform)transform).rect;
        bool fullScreen = activeCategory == "Strategy view";
        int padding = fullScreen ? 0 : _surfacePadding;
        float scale = Mathf.Min(
            (bounds.width - padding * 2f) / sourceWidth,
            (bounds.height - padding * 2f) / sourceHeight
        );
        if (!fullScreen)
            scale = Mathf.Min(_maximumScale, scale);
        scale = Mathf.Max(0.1f, scale);
        Vector2 offset = Vector2.zero;
        if (CanZoom)
        {
            scale *= strategyZoom;
            Vector2 overflow = Vector2.Max(
                Vector2.zero,
                (new Vector2(sourceWidth, sourceHeight) * scale - bounds.size) * 0.5f
            );
            strategyPan = new Vector2(
                Mathf.Clamp(strategyPan.x, -overflow.x, overflow.x),
                Mathf.Clamp(strategyPan.y, -overflow.y, overflow.y)
            );
            offset = strategyPan;
            RefreshZoomControls();
        }
        float displayedWidth = sourceWidth * scale;
        float x = (bounds.width - displayedWidth) * 0.5f + offset.x;
        foreach (RectTransform window in windows)
        {
            RectInt source = GetSourceRect(window);
            float centered = (bounds.height - source.height * scale) * 0.5f;
            float y = CanZoom ? centered - offset.y : Mathf.Max(padding, centered);
            window.anchorMin = window.anchorMax = window.pivot = Vector2.up;
            window.anchoredPosition = new Vector2(x, -y);
            window.localScale = Vector3.one * scale;
            x += (source.width + _windowGap) * scale;
        }
    }

    /// <summary>
    /// Restores normal artwork for all gameplay controls.
    /// </summary>
    private void ResetHover()
    {
        hoveredTarget = null;
        foreach (
            ContentEditorArtworkEditTarget target in GetComponentsInChildren<ContentEditorArtworkEditTarget>(
                true
            )
        )
            target.SetHovered(false);
    }

    /// <summary>
    /// Identifies controls laid out by a list and the detached templates used to populate it.
    /// </summary>
    /// <param name="control">The control being inspected.</param>
    /// <param name="surface">The root of the gameplay preview.</param>
    /// <returns>True when the enclosing list owns this control's placement.</returns>
    internal static bool IsListDetail(Transform control, Transform surface)
    {
        for (
            var parent = control.parent;
            parent != null && parent != surface;
            parent = parent.parent
        )
            if (
                parent.TryGetComponent<ScrollAreaView>(out _)
                || parent.TryGetComponent<FacilityInventoryItemView>(out _)
                || parent.TryGetComponent<ScrollRect>(out _)
                    && parent.GetComponentInParent<TMP_Dropdown>(true) != null
                || parent.name is "LayoutTemplates" or "ResultLayoutTemplates"
            )
                return true;
        return false;
    }

    /// <summary>
    /// Adds hover-outline and double-click editing to every active image backed by a pack field.
    /// </summary>
    /// <param name="window">The rendered gameplay surface.</param>
    /// <param name="themeFields">Every editable interface field on the selected faction theme.</param>
    /// <param name="surfaceFields">The selected interface surface's theme fields.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="state">The interaction state displayed by compatible controls.</param>
    /// <param name="panel">The gameplay panel currently shown.</param>
    /// <param name="content">The project records used to render this preview.</param>
    private void AttachEditCommands(
        RectTransform window,
        IReadOnlyList<ContentPackEditorField> themeFields,
        IReadOnlyList<ContentPackEditorField> surfaceFields,
        ContentAssets assets,
        ContentEditorArtworkPreviewState state,
        string panel,
        ContentEditorArtworkPreviewContent content
    )
    {
        // In layout mode a drag anywhere on a list belongs to the preview, even over a row
        // button or scrollbar. Other previews keep their normal list interaction.
        if (SelectOnSingleClick)
        {
            foreach (var scroll in window.GetComponentsInChildren<ScrollRect>(true))
            {
                // The Finder tab strip inherits the editor's scroll area outside the preview.
                var area = scroll.GetComponentInParent<ScrollAreaView>(true);
                if (area && area.transform.IsChildOf(window))
                    SuspendListInput(area.gameObject);
                else if (scroll.GetComponentInParent<TMP_Dropdown>(true) != null)
                    SuspendListInput(scroll.gameObject);
            }
            if (window.TryGetComponent(out FacilityWindowView facility))
                SuspendListInput(
                    facility
                        .LayoutRegions[nameof(FacilityWindowLayout.InventoryArea)]
                        .Control
                        .gameObject
                );
        }
        bool filterSelector = window.TryGetComponent(out GalacticInformationDisplayView display);
        Dictionary<RawImage, ContentPackEditorField> displayIcons = filterSelector
            ? GetDisplayIconFields(display, surfaceFields)
            : null;
        var finderPanel = FinderPanels.FirstOrDefault(item => item.Name == panel);
        string finderBackground = finderPanel.BackgroundMember;
        IReadOnlyList<FinderWindowTab> finderTabs = window.TryGetComponent(
            out FinderWindowView finder
        )
            ? content.GetFinderTabs(finderPanel.Mode)
            : Array.Empty<FinderWindowTab>();
        bool planetaryResult =
            window.TryGetComponent(out BattleAlertWindowView battle)
            && battle.UsesPlanetaryResultLayout;
        bool encyclopedia = window.TryGetComponent<EncyclopediaWindowView>(out _);
        // These two windows bind by control. Texture addresses can be shared even across states.
        bool matchByTexture = finder == null && !encyclopedia;
        Dictionary<string, ContentPackEditorField> fieldsByAddress = new(StringComparer.Ordinal);
        if (matchByTexture)
            foreach (ContentPackEditorField field in surfaceFields)
                RegisterFieldAddress(field, assets, fieldsByAddress);
        bool fleet = window.TryGetComponent<FleetWindowView>(out _);
        bool status = window.TryGetComponent<StatusWindowView>(out _);
        foreach (RawImage image in window.GetComponentsInChildren<RawImage>(true))
        {
            if (
                !image.gameObject.activeInHierarchy
                || !image.enabled
                || SelectOnSingleClick && IsListDetail(image.transform, window)
            )
                continue;
            if (status && image.TryGetComponent<RawImagePressVisual>(out _))
                continue;
            ContentPackEditorField background =
                image.TryGetComponent(out ContentTextureBinding binding)
                && !string.IsNullOrEmpty(binding.WindowBackgroundID)
                    ? surfaceFields.FirstOrDefault(field =>
                        field.Container?.Element(nameof(WindowBackgroundArtwork.ID))?.Value
                            == binding.WindowBackgroundID
                        && field.Container.Name == nameof(WindowBackgroundArtwork)
                    )
                : filterSelector && image.name == "BackgroundImage"
                    ? surfaceFields.FirstOrDefault(field =>
                        field.MemberName
                        == nameof(GalacticInformationDisplayTheme.BackgroundImagePath)
                    )
                : null;
            if (background != null)
            {
                if (!renderedFields.Contains(background))
                    renderedFields.Add(background);
                continue;
            }
            if (image.texture == null)
                continue;
            ContentPackEditorField colorField = ResolveTintColorField(
                image.texture,
                themeFields,
                assets
            );
            if (colorField != null)
            {
                ContentEditorArtworkEditTarget colorTarget =
                    image.GetComponent<ContentEditorArtworkEditTarget>()
                    ?? image.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
                RectInt bounds = assets.GetTextureContentBounds(image.texture as Texture2D);
                colorTarget.Bind(
                    colorField,
                    colorField,
                    OpenArtwork,
                    bounds,
                    bounds,
                    null,
                    Array.Empty<ContentEditorArtworkPlacement>(),
                    null
                );
                if (!renderedFields.Contains(colorField))
                    renderedFields.Add(colorField);
                continue;
            }
            Texture releasedTexture = image.texture;
            int tabIndex = finder != null ? finder.GetTabIndex(image) : -1;
            bool finderTab = tabIndex >= 0 && tabIndex < finderTabs.Count;
            bool encyclopediaTab = encyclopedia && image.transform.parent.name == "Tabs";
            ContentPackEditorField releasedField;
            if (finderBackground != null && image.name == "BackgroundImage")
                releasedField = surfaceFields.FirstOrDefault(field =>
                    field.MemberName == finderBackground
                );
            else if (displayIcons != null && displayIcons.TryGetValue(image, out var iconField))
                releasedField = iconField;
            else if (finderTab)
            {
                var source = content.GetFinderTabSource(finderTabs[tabIndex]);
                finderTabSources[image] = source;
                releasedField = ContentEditorArtworkPreviewContent.GetButtonField(
                    surfaceFields,
                    nameof(StrategyWindowsTheme.Finder),
                    source.Button,
                    tabIndex == 0
                        ? nameof(WindowButtonImageTheme.DownImagePath)
                        : nameof(WindowButtonImageTheme.UpImagePath),
                    source.Faction
                );
            }
            else
            {
                releasedField = ResolveBoundField(image, surfaceFields);
                if (matchByTexture)
                    releasedField ??= ResolveTextureField(releasedTexture, fieldsByAddress, assets);
            }
            ContentEditorArtworkPlacement advisorPlacement = ResolveAdvisorPlacement(
                image,
                themeFields
            );
            RawImagePressVisual visual = image.GetComponent<RawImagePressVisual>();
            Texture authoredHoverTexture = visual?.PressedTexture;
            ContentPackEditorField hoverField = ResolveCompanionStateField(
                releasedField,
                finderTab ? surfaceFields : themeFields
            );
            if (matchByTexture)
                hoverField ??= ResolveTextureField(authoredHoverTexture, fieldsByAddress, assets);
            hoverField ??= releasedField;
            if (releasedField == null && hoverField == null && advisorPlacement == null)
                continue;
            if (state != ContentEditorArtworkPreviewState.Default)
            {
                ContentPackEditorField stateField = ResolvePreviewStateField(
                    releasedField ?? hoverField,
                    surfaceFields,
                    state
                );
                Texture2D stateTexture = ResolveFieldTexture(stateField, assets);
                if (stateField != null && stateTexture != null)
                {
                    releasedField = stateField;
                    hoverField = stateField;
                    releasedTexture = stateTexture;
                    authoredHoverTexture = stateTexture;
                    image.texture = stateTexture;
                }
            }
            Texture hoverTexture = ResolveFieldTexture(hoverField, assets) ?? authoredHoverTexture;
            if (visual != null && hoverTexture != null)
                visual.SetTextures(releasedTexture, hoverTexture);
            IReadOnlyList<ContentEditorArtworkPlacement> placements =
                advisorPlacement == null
                    ? ResolvePlacementFields(releasedField, hoverField, themeFields)
                    : new[] { advisorPlacement };
            if (
                fleet
                && GetFleetArtworkPlacement(releasedField, image.rectTransform)
                    is { } fleetPlacement
            )
                placements = new[] { fleetPlacement };
            XElement owner = releasedField?.Container;
            if (
                planetaryResult
                && owner?.Parent?.Name.LocalName == nameof(StrategyWindowsTheme.BattleAlert)
                && owner.Name.LocalName.StartsWith("Result", StringComparison.Ordinal)
                && owner.Name.LocalName.EndsWith("Button", StringComparison.Ordinal)
                && System.Enum.TryParse(owner.Name.LocalName[6..^6], out BattleResultCategory _)
            )
                placements = new[]
                {
                    ContentEditorArtworkPlacement.CreateRectangle(
                        releasedField.Record,
                        owner.Parent,
                        "Planetary" + owner.Name.LocalName[..^6] + "Layout",
                        UILayout.GetSourceRect(image.rectTransform)
                    ),
                };
            if (
                releasedField?.Group == nameof(FactionTheme.GalaxyBackground)
                && releasedField.MemberName == nameof(GalaxyBackground.ImagePath)
            )
            {
                RectInt rect = UILayout.GetSourceRect(image.rectTransform);
                placements = new[]
                {
                    ContentEditorArtworkPlacement.CreatePoint(
                        releasedField.Record,
                        owner,
                        nameof(GalaxyBackground.SourcePosition),
                        rect.position,
                        size: rect.size
                    ),
                };
            }
            if (placements.Count == 0 && owner != null)
            {
                RectInt rect = UILayout.GetSourceRect(image.rectTransform);
                if (displayIcons?.ContainsKey(image) == true)
                {
                    XElement row = owner.Element(
                        nameof(GalacticInformationFilterTheme.RowSourceLayout)
                    );
                    rect.position -= new Vector2Int(
                        (int?)row?.Element(nameof(SourceRectLayout.X)) ?? 0,
                        (int?)row?.Element(nameof(SourceRectLayout.Y)) ?? 0
                    );
                    placements = new[]
                    {
                        ContentEditorArtworkPlacement.CreateRectangle(
                            releasedField.Record,
                            owner,
                            nameof(GalacticInformationFilterTheme.IconSourceLayout),
                            rect
                        ),
                    };
                }
                else if (
                    releasedField.ContainerType == typeof(WindowButtonImageTheme)
                    && (
                        finderTab
                        || encyclopediaTab
                        || owner.Parent?.Name.LocalName == nameof(StrategyWindowsTheme.Finder)
                        || (
                            encyclopedia
                            && owner.Name.LocalName
                                is "CloseButton"
                                    or "TopicButton"
                                    or "IndexButton"
                        )
                    )
                )
                {
                    if (finderTab || encyclopediaTab)
                        rect.position = Vector2Int.zero;
                    placements = new[]
                    {
                        ContentEditorArtworkPlacement.CreateRectangle(
                            releasedField.Record,
                            owner,
                            nameof(WindowButtonImageTheme.SourceLayout),
                            rect
                        ),
                    };
                }
            }
            BindArtwork(
                image,
                releasedField,
                hoverField,
                assets,
                hoverTexture,
                placements,
                ResolveInteractionArea(image, window)
            );
        }
    }

    /// <summary>
    /// Associates each selector icon with the theme row rendered in its slot.
    /// </summary>
    /// <param name="view">The rendered galactic information selector.</param>
    /// <param name="fields">The editable selector artwork.</param>
    /// <returns>The artwork fields by their rendered image.</returns>
    private static Dictionary<RawImage, ContentPackEditorField> GetDisplayIconFields(
        GalacticInformationDisplayView view,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        Dictionary<RawImage, ContentPackEditorField> icons = new();
        foreach (ContentPackEditorField field in fields)
        {
            if (field.MemberName != nameof(GalacticInformationFilterTheme.IconImagePath))
                continue;
            XElement row = field.Container;
            XElement category = row
                ?.AncestorsAndSelf(nameof(GalacticInformationCategoryTheme))
                .FirstOrDefault();
            if (category == null)
                continue;
            int categoryIndex = category.ElementsBeforeSelf(category.Name).Count();
            int? filterIndex = row == category ? null : row.ElementsBeforeSelf(row.Name).Count();
            RawImage icon = view.GetIconImage(categoryIndex, filterIndex);
            if (icon != null)
                icons[icon] = field;
        }
        return icons;
    }

    /// <summary>
    /// Binds repeated fleet artwork to the window layout used by every rendered row or card.
    /// </summary>
    /// <param name="field">The theme field supplying the image.</param>
    /// <param name="image">The rendered slot supplying the default size.</param>
    /// <returns>The image's displacement settings when it belongs to a shared row or card.</returns>
    private static ContentEditorArtworkPlacement GetFleetArtworkPlacement(
        ContentPackEditorField field,
        RectTransform image
    )
    {
        string member = field?.MemberName switch
        {
            nameof(UnitTileIcons.FleetListIconImagePath) => nameof(
                FleetWindowLayout.ListIconOffset
            ),
            nameof(UnitTileIcons.FleetListEnrouteIconImagePath) => nameof(
                FleetWindowLayout.ListEnrouteOverlayOffset
            ),
            nameof(UnitTileIcons.FleetListDamagedIconImagePath) => nameof(
                FleetWindowLayout.ListDamagedOverlayOffset
            ),
            nameof(UnitTileIcons.FleetListSelectionImagePath) => nameof(
                FleetWindowLayout.ListSelectionOffset
            ),
            nameof(UnitTileIcons.FleetStarfightersBadgeImagePath) => nameof(
                FleetWindowLayout.ListStarfighterBadgeOffset
            ),
            nameof(UnitTileIcons.FleetTroopsBadgeImagePath) => nameof(
                FleetWindowLayout.ListTroopBadgeOffset
            ),
            nameof(UnitTileIcons.FleetPersonnelBadgeImagePath) => nameof(
                FleetWindowLayout.ListPersonnelBadgeOffset
            ),
            nameof(UnitTileIcons.FleetDetailSelectionImagePath) => nameof(
                FleetWindowLayout.DetailCardSelectionOffset
            ),
            nameof(UnitTileIcons.FleetConstructionSmallImagePath) => nameof(
                FleetWindowLayout.DetailCardBackgroundOffset
            ),
            _ => null,
        };
        if (member == null)
            return null;
        XElement strategy =
            field.Record.Element.Element(nameof(FactionTheme.StrategyWindows))
            ?? new XElement(nameof(FactionTheme.StrategyWindows));
        XElement fleet =
            strategy.Element(nameof(StrategyWindowsTheme.Fleet))
            ?? new XElement(nameof(StrategyWindowsTheme.Fleet));
        XElement layout =
            fleet.Element(nameof(FleetWindowTheme.Layout))
            ?? new XElement(nameof(FleetWindowTheme.Layout));
        return ContentEditorArtworkPlacement.CreatePoint(
            field.Record,
            layout,
            member,
            attachOwner: () =>
            {
                if (strategy.Parent == null)
                    field.Record.Element.Add(strategy);
                if (fleet.Parent == null)
                    strategy.Add(fleet);
                if (layout.Parent == null)
                    fleet.Add(layout);
            },
            size: Vector2Int.RoundToInt(image.rect.size)
        );
    }

    /// <summary>
    /// Connects artwork on a rendered interface to the inspector and its optional placement.
    /// </summary>
    /// <param name="image">The displayed graphic.</param>
    /// <param name="released">The field supplying the normal artwork.</param>
    /// <param name="alternate">The field supplying the alternate artwork, when present.</param>
    /// <param name="assets">The content source supplying image bounds.</param>
    /// <param name="authoredHoverTexture">The current alternate texture, when present.</param>
    /// <param name="placements">The fields moved by dragging the graphic.</param>
    /// <param name="hitArea">The optional gameplay pointer area.</param>
    /// <param name="bounds">The optional placement limits within the authored window.</param>
    internal void BindArtwork(
        RawImage image,
        ContentPackEditorField released,
        ContentPackEditorField alternate,
        ContentAssets assets,
        Texture authoredHoverTexture = null,
        IReadOnlyList<ContentEditorArtworkPlacement> placements = null,
        RectTransform hitArea = null,
        RectInt? bounds = null
    )
    {
        Texture normalTexture = image.texture;
        Texture alternateTexture = authoredHoverTexture ?? normalTexture;
        bool requiresPress = image.GetComponent<RawImagePressVisual>() != null;
        ContentEditorArtworkEditTarget target =
            image.GetComponent<ContentEditorArtworkEditTarget>()
            ?? image.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
        target.Bind(
            released,
            alternate,
            OpenArtwork,
            assets.GetTextureContentBounds(normalTexture as Texture2D),
            assets.GetTextureContentBounds(alternateTexture as Texture2D),
            !requiresPress && alternateTexture != normalTexture ? alternateTexture : null,
            placements,
            hitArea,
            requiresPress,
            bounds
        );
        foreach (ContentPackEditorField field in target.Fields)
            if (!renderedFields.Contains(field))
                renderedFields.Add(field);
    }

    /// <summary>
    /// Resolves the faction color that produced one rendered shared-mask texture.
    /// </summary>
    /// <param name="texture">The tinted texture rendered by the gameplay surface.</param>
    /// <param name="themeFields">Every editable field on the selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The color field responsible for the tint, or null for ordinary artwork.</returns>
    private static ContentPackEditorField ResolveTintColorField(
        Texture texture,
        IReadOnlyList<ContentPackEditorField> themeFields,
        ContentAssets assets
    )
    {
        if (
            texture is not Texture2D mask
            || !assets.TryGetTintRole(mask, out FactionMaskColor role)
        )
            return null;
        string member = role.ToString();
        return themeFields.FirstOrDefault(field =>
            field.Group == nameof(FactionTheme.ColorScheme) && field.MemberName == member
        );
    }

    /// <summary>
    /// Associates artwork with the larger authored gameplay hit area that represents the same control.
    /// </summary>
    /// <param name="image">The rendered artwork image.</param>
    /// <param name="window">The composed gameplay surface containing the control.</param>
    /// <returns>The matching interaction rectangle, or null when the image itself is the interaction area.</returns>
    private static RectTransform ResolveInteractionArea(RawImage image, RectTransform window)
    {
        if (image == null || window == null || image.name != "SpeedIndicatorImage")
            return null;
        return window
            .GetComponentsInChildren<RectTransform>(true)
            .FirstOrDefault(rect => rect.name == "GameSpeedButton");
    }

    /// <summary>
    /// Binds the animated strategy portraits to the coordinates used to place them in gameplay.
    /// </summary>
    /// <param name="image">The rendered preview image.</param>
    /// <param name="fields">The selected faction theme's fields.</param>
    /// <returns>The portrait's coordinates, or null for other images.</returns>
    private static ContentEditorArtworkPlacement ResolveAdvisorPlacement(
        RawImage image,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        string layout = image.name switch
        {
            "ProtocolImage" => nameof(StrategyAdvisorTheme.ProtocolSourceLayout),
            "DroidImage" => nameof(StrategyAdvisorTheme.DroidSourceLayout),
            _ => null,
        };
        if (layout == null)
            return null;
        var coordinates = fields.Where(field =>
            ContentEditorContentSections.IsAdvisorPlacementField(field)
            && field.XmlElement.Parent.Name.LocalName == layout
        );
        return GetLayoutPlacement(coordinates.ToArray());
    }

    /// <summary>
    /// Resolves the persisted source-coordinate layouts moved with a rendered image.
    /// </summary>
    /// <param name="releasedField">The field supplying the image's released artwork.</param>
    /// <param name="hoverField">The field supplying its hover or pressed artwork.</param>
    /// <param name="fields">Every editable field on the selected faction theme.</param>
    /// <returns>The distinct coordinate pairs that place the rendered image and its hit area.</returns>
    private static IReadOnlyList<ContentEditorArtworkPlacement> ResolvePlacementFields(
        ContentPackEditorField releasedField,
        ContentPackEditorField hoverField,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        HashSet<XElement> layouts = new();
        foreach (
            ContentPackEditorField imageField in new[] { releasedField, hoverField }.Where(field =>
                field != null
            )
        )
        {
            XElement owner = imageField.XmlElement.Parent;
            if (owner == null)
                continue;
            AddPlacementLayout(layouts, owner.Element(nameof(GalaxyBackground.SourcePosition)));
            AddPlacementLayout(layouts, owner.Element("SourceLayout"));
            AddPlacementLayout(
                layouts,
                owner.Element(nameof(GalacticInformationFilterTheme.IconSourceLayout))
            );
            if (owner.Name.LocalName == nameof(StrategyHudButtonTheme))
            {
                AddPlacementLayout(
                    layouts,
                    owner.Element(nameof(StrategyHudButtonTheme.PressedImageLayout))
                );
                AddPlacementLayout(layouts, owner.Element(nameof(StrategyHudButtonTheme.HitArea)));
            }
            if (owner.Name.LocalName == nameof(TacticalHUDLayout.SpeedIndicators))
            {
                AddPlacementLayout(
                    layouts,
                    owner.Parent?.Element(nameof(TacticalHUDLayout.SpeedIndicatorSourceLayout))
                );
                AddPlacementLayout(
                    layouts,
                    owner.Parent?.Element(nameof(TacticalHUDLayout.SpeedContextSourceLayout))
                );
            }
        }

        List<ContentEditorArtworkPlacement> placements = new();
        foreach (XElement layout in layouts)
        {
            var placement = GetLayoutPlacement(
                fields
                    .Where(field =>
                        field.XmlElement.Parent == layout && field.XmlAttributeName == null
                    )
                    .ToArray()
            );
            if (placement != null)
                placements.Add(placement);
        }
        return placements;
    }

    /// <summary>
    /// Binds all authored dimensions of one layout to its editable image.
    /// </summary>
    /// <param name="fields">The fields belonging to this layout.</param>
    /// <returns>The position and supported size, or null for a layout without coordinates.</returns>
    private static ContentEditorArtworkPlacement GetLayoutPlacement(
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        ContentPackEditorField Find(string member) =>
            fields.FirstOrDefault(field => field.MemberName == member);
        var x = Find(nameof(SourceRectLayout.X));
        var y = Find(nameof(SourceRectLayout.Y));
        var width = Find(nameof(SourceRectLayout.Width));
        var height = Find(nameof(SourceRectLayout.Height));
        return x == null || y == null
            ? null
            : new ContentEditorArtworkPlacement(
                x,
                y,
                width != null && height != null ? new(width, height) : null
            );
    }

    /// <summary>
    /// Adds one complete X/Y layout to a placement set.
    /// </summary>
    /// <param name="layouts">The distinct layout elements collected for an image.</param>
    /// <param name="layout">The candidate source layout.</param>
    private static void AddPlacementLayout(ISet<XElement> layouts, XElement layout)
    {
        if (
            layout?.Element(nameof(SourceRectLayout.X)) != null
            && layout.Element(nameof(SourceRectLayout.Y)) != null
        )
            layouts.Add(layout);
    }

    /// <summary>
    /// Indexes one authored image field by the normalized address used by loaded textures.
    /// </summary>
    /// <param name="field">The exact authored image field.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="fieldsByAddress">The address-to-field index to populate.</param>
    private static void RegisterFieldAddress(
        ContentPackEditorField field,
        ContentAssets assets,
        IDictionary<string, ContentPackEditorField> fieldsByAddress
    )
    {
        if (
            field.MediaType != ContentPackEditorMediaType.Image
            || string.IsNullOrWhiteSpace(field.Value)
        )
            return;
        string address = field.GetMediaAddress(field.Value);
        try
        {
            address = assets.GetNormalizedTextureAddress(address);
        }
        catch (ArgumentException)
        {
            return;
        }
        if (!string.IsNullOrEmpty(address) && !fieldsByAddress.ContainsKey(address))
            fieldsByAddress.Add(address, field);
    }

    /// <summary>
    /// Resolves an already loaded texture to its exact field on the selected theme surface.
    /// </summary>
    /// <param name="texture">The rendered texture.</param>
    /// <param name="fieldsByAddress">The indexed faction-interface fields.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The supplying field, or null when the texture is not owned by this theme surface.</returns>
    private static ContentPackEditorField ResolveTextureField(
        Texture texture,
        IReadOnlyDictionary<string, ContentPackEditorField> fieldsByAddress,
        ContentAssets assets
    )
    {
        if (
            texture is Texture2D texture2D
            && assets.TryGetTextureAddress(texture2D, out string address)
            && fieldsByAddress.TryGetValue(address, out ContentPackEditorField field)
        )
            return field;
        return null;
    }

    /// <summary>
    /// Selects the authored disabled sibling represented by one preview control.
    /// </summary>
    /// <param name="field">The control's default image field.</param>
    /// <param name="fields">The fields owned by the current interface surface.</param>
    /// <param name="state">The requested preview state.</param>
    /// <returns>The matching state field, or the default field when no sibling is configured.</returns>
    private static ContentPackEditorField ResolvePreviewStateField(
        ContentPackEditorField field,
        IReadOnlyList<ContentPackEditorField> fields,
        ContentEditorArtworkPreviewState state
    )
    {
        if (field == null || state == ContentEditorArtworkPreviewState.Default)
            return field;

        string[] members = new[] { "DisabledImagePath" };
        foreach (string member in members)
        {
            ContentPackEditorField candidate = fields.FirstOrDefault(item =>
                item.MemberName == member && item.XmlElement.Parent == field.XmlElement.Parent
            );
            if (candidate != null)
                return candidate;
        }
        return field;
    }

    /// <summary>
    /// Finds the sibling field supplying the literal hover or pressed state of a rendered control.
    /// </summary>
    /// <param name="releasedField">The field supplying the released state.</param>
    /// <param name="fields">Every editable interface field on the selected faction theme.</param>
    /// <returns>The exact companion-state field, or the released field when the artwork is static.</returns>
    private static ContentPackEditorField ResolveCompanionStateField(
        ContentPackEditorField releasedField,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        if (releasedField == null)
            return null;
        string[] members = releasedField.MemberName switch
        {
            "InactiveImagePath" => new[] { "ActiveImagePath" },
            "UpImagePath" => new[] { "PressedImagePath", "DownImagePath" },
            "DefaultImagePath" => new[] { "HighlightedImagePath" },
            "NormalImagePath" => new[] { "HoverImagePath", "SelectedImagePath" },
            _ => Array.Empty<string>(),
        };
        foreach (string member in members)
        {
            ContentPackEditorField companion = fields.FirstOrDefault(candidate =>
                candidate.MemberName == member
                && candidate.XmlElement.Parent == releasedField.XmlElement.Parent
            );
            if (companion != null)
                return companion;
        }
        return releasedField;
    }

    /// <summary>
    /// Loads the texture for one already selected authored field.
    /// </summary>
    /// <param name="field">The selected image field.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The texture, or null when the field is empty or invalid.</returns>
    private static Texture2D ResolveFieldTexture(ContentPackEditorField field, ContentAssets assets)
    {
        if (
            field?.MediaType != ContentPackEditorMediaType.Image
            || string.IsNullOrWhiteSpace(field.Value)
        )
            return null;
        try
        {
            return assets.GetTexture(field.GetMediaAddress(field.Value));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Routes entry through transparent gameplay hit areas to the literal rendered artwork below.
    /// </summary>
    /// <param name="eventData">The pointer-enter event.</param>
    public void OnPointerEnter(PointerEventData eventData)
    {
        OnPointerMove(eventData);
        RefreshCursor();
    }

    /// <summary>
    /// Keeps the outlined edit target synchronized while the pointer crosses composed controls.
    /// </summary>
    /// <param name="eventData">The pointer-move event.</param>
    public void OnPointerMove(PointerEventData eventData)
    {
        if (eventData == null)
            return;
        pointerInPreview = true;
        pointerPosition = eventData.position;
        pointerCamera = eventData.enterEventCamera;
        UpdatePointerTarget(eventData);
        RefreshCursor();
    }

    /// <summary>
    /// Clears preview-routed hover state after the pointer leaves the composed surface.
    /// </summary>
    /// <param name="eventData">The pointer-exit event.</param>
    public void OnPointerExit(PointerEventData eventData)
    {
        hoveredTarget?.SetHovered(false);
        hoveredTarget = null;
        pointerInPreview = false;
        macMagnification?.Detach();
        RefreshCursor();
    }

    /// <summary>
    /// Selects the visible control or opens artwork from a completed primary-button gesture.
    /// </summary>
    /// <param name="eventData">The completed pointer gesture.</param>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (
            eventData?.used != false
            || eventData.button != PointerEventData.InputButton.Left
            || ContentEditorArtworkEditTarget.IsPreviewDragging
        )
            return;
        UpdatePointerTarget(eventData);
        ContentEditorArtworkEditTarget.Select(hoveredTarget);
        ContentPackEditorField clickedField = hoveredTarget
            is { IsContentRegion: true, Placements.Count: 1 }
            ? hoveredTarget.Placements[0].XField
            : hoveredTarget?.Field;
        if (TrySelectArtwork(clickedField))
            eventData.Use();
        else
            hoveredTarget?.TryOpen(eventData);
    }

    /// <summary>
    /// Nudges the selected artwork using the same coordinate bindings as dragging.
    /// </summary>
    /// <param name="target">The selected artwork.</param>
    /// <param name="delta">The source-pixel displacement.</param>
    /// <returns>True when the artwork supports movement.</returns>
    bool IContentEditorArtworkDragPreview.NudgeArtwork(
        ContentEditorArtworkEditTarget target,
        Vector2Int delta
    )
    {
        if (draggedTarget != null || !target.BeginMove())
            return false;
        IReadOnlyList<ContentEditorArtworkPlacementChange> changes = target.CompleteMove(delta);
        if (changes.Count > 0)
            ArtworkMoved?.Invoke(changes);
        return true;
    }

    /// <summary>
    /// Pans from the preview's backdrop or moves the artwork beneath a primary-button grab.
    /// </summary>
    /// <param name="eventData">The initial drag event.</param>
    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData == null)
            return;
        bool primary = eventData.button == PointerEventData.InputButton.Left;
        if (primary)
            UpdatePointerTarget(eventData, fromPress: true);
        ContentEditorArtworkEditTarget target = hoveredTarget;
        if (CanZoom && (!primary || !CanDragArtwork(target)))
        {
            if (
                strategyZoom > 1f
                && TryGetPreviewPointer(eventData, out panPointer, fromPress: true)
            )
            {
                panning = true;
                ContentEditorArtworkEditTarget.SetPreviewDragging(this, true);
                ResetHover();
                RefreshCursor();
            }
            eventData.Use();
            return;
        }
        if (!primary)
            return;
        RectTransform window = GetWindows(activeCategory)
            .FirstOrDefault(candidate => target?.transform.IsChildOf(candidate) == true);
        RectTransform coordinates = target?.transform.parent as RectTransform;
        if (
            !CanDragArtwork(target)
            || window == null
            || coordinates == null
            || !target.BeginMove(eventData)
            || !TryGetSourcePoint(coordinates, eventData, out artworkDragOrigin, fromPress: true)
        )
        {
            target?.CancelMove();
            return;
        }

        draggedTarget = target;
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, true);
        ResetHover();
        ContentEditorArtworkEditTarget.Select(target);
        dragSpace = coordinates;
        artworkDragDelta = Vector2Int.zero;
        RefreshCursor();
        eventData.Use();
    }

    /// <summary>
    /// Moves grabbed artwork in the coordinate space of its layout parent.
    /// </summary>
    /// <param name="eventData">The current drag event.</param>
    public void OnDrag(PointerEventData eventData)
    {
        if (panning && TryGetPreviewPointer(eventData, out Vector2 local))
        {
            strategyPan += local - panPointer;
            panPointer = local;
            Layout(GetWindows(activeCategory));
            eventData.Use();
            return;
        }
        if (
            draggedTarget == null
            || dragSpace == null
            || eventData?.button != PointerEventData.InputButton.Left
            || !TryGetSourcePoint(dragSpace, eventData, out Vector2 point)
        )
            return;
        artworkDragDelta = new Vector2Int(
            Mathf.RoundToInt(point.x - artworkDragOrigin.x),
            Mathf.RoundToInt(point.y - artworkDragOrigin.y)
        );
        draggedTarget.PreviewMove(artworkDragDelta);
        eventData.Use();
    }

    /// <summary>
    /// Completes a placement gesture and publishes the underlying theme-field changes.
    /// </summary>
    /// <param name="eventData">The final drag event.</param>
    public void OnEndDrag(PointerEventData eventData)
    {
        if (panning)
        {
            panning = false;
            ContentEditorArtworkEditTarget.SetPreviewDragging(this, false);
            if (pointerInPreview)
                UpdatePointerTarget(eventData);
            RefreshCursor();
            eventData?.Use();
            return;
        }
        if (draggedTarget == null)
            return;
        if (eventData?.button == PointerEventData.InputButton.Left)
            OnDrag(eventData);
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, false);
        IReadOnlyList<ContentEditorArtworkPlacementChange> changes = draggedTarget.CompleteMove(
            artworkDragDelta
        );
        draggedTarget = null;
        dragSpace = null;
        artworkDragDelta = Vector2Int.zero;
        if (changes.Count > 0)
            ArtworkMoved?.Invoke(changes);
        if (pointerInPreview)
            UpdatePointerTarget(eventData);
        RefreshCursor();
        eventData?.Use();
    }

    /// <summary>
    /// Zooms the Strategy preview under the pointer or forwards scrolling to the inspector.
    /// </summary>
    /// <param name="eventData">The pointer wheel gesture.</param>
    public void OnScroll(PointerEventData eventData)
    {
        if (CanZoom && TryGetPreviewPointer(eventData, out Vector2 point))
        {
            if (eventData.scrollDelta.y != 0f)
            {
                ChangeZoom(strategyZoom + _zoomStep * eventData.scrollDelta.y, point);
                OnPointerMove(eventData);
            }
            eventData.Use();
            return;
        }
        ExecuteEvents.ExecuteHierarchy(
            transform.parent.gameObject,
            eventData,
            ExecuteEvents.scrollHandler
        );
    }

    /// <summary>
    /// Locates a pointer relative to the preview center in viewport coordinates.
    /// </summary>
    /// <param name="eventData">The pointer gesture.</param>
    /// <param name="point">Receives the editable viewport point.</param>
    /// <param name="fromPress">Whether to use the initial button-down position.</param>
    /// <returns>Whether the pointer position could be projected.</returns>
    private bool TryGetPreviewPointer(
        PointerEventData eventData,
        out Vector2 point,
        bool fromPress = false
    ) =>
        TryGetPreviewPoint(
            fromPress ? eventData.pressPosition : eventData.position,
            eventData.pressEventCamera ?? eventData.enterEventCamera,
            out point
        );

    /// <summary>
    /// Converts a screen point to an offset from the center of the preview viewport.
    /// </summary>
    /// <param name="position">The point in screen coordinates.</param>
    /// <param name="camera">The camera used to project the pointer.</param>
    /// <param name="point">The resulting viewport offset.</param>
    /// <returns>Whether the screen point could be projected.</returns>
    private bool TryGetPreviewPoint(Vector2 position, Camera camera, out Vector2 point)
    {
        RectTransform viewport = (RectTransform)transform;
        bool relative = RectTransformUtility.ScreenPointToLocalPointInRectangle(
            viewport,
            position,
            camera,
            out point
        );
        point -= viewport.rect.center;
        return relative;
    }

    /// <summary>
    /// Converts a pointer event into top-left coordinates within one unscaled gameplay window.
    /// </summary>
    /// <param name="window">The source-sized gameplay window.</param>
    /// <param name="eventData">The pointer event to convert.</param>
    /// <param name="point">Receives the source-space point.</param>
    /// <param name="fromPress">Whether to use the initial button-down position.</param>
    /// <returns>True when the pointer can be converted.</returns>
    private static bool TryGetSourcePoint(
        RectTransform window,
        PointerEventData eventData,
        out Vector2 point,
        bool fromPress = false
    )
    {
        point = default;
        if (
            window == null
            || eventData == null
            || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                window,
                fromPress ? eventData.pressPosition : eventData.position,
                eventData.pressEventCamera ?? eventData.enterEventCamera,
                out Vector2 local
            )
        )
            return false;
        Rect rect = window.rect;
        point = new Vector2(local.x - rect.xMin, rect.yMax - local.y);
        return true;
    }

    /// <summary>
    /// Restores an interrupted placement gesture without committing coordinates.
    /// </summary>
    private void CancelArtworkMove()
    {
        ContentEditorArtworkEditTarget.SetPreviewDragging(this, false);
        draggedTarget?.CancelMove();
        draggedTarget = null;
        dragSpace = null;
        artworkDragDelta = Vector2Int.zero;
    }

    /// <summary>
    /// Selects the highest visible authored image beneath the pointer.
    /// </summary>
    /// <param name="eventData">The current pointer event.</param>
    /// <param name="fromPress">Whether to locate the image beneath the original press.</param>
    private void UpdatePointerTarget(PointerEventData eventData, bool fromPress = false)
    {
        if (eventData == null || ContentEditorArtworkEditTarget.IsPreviewDragging)
            return;
        Camera camera = eventData.pressEventCamera ?? eventData.enterEventCamera;
        Vector2 position = fromPress ? eventData.pressPosition : eventData.position;
        bool inPopup =
            popupArea
            && popupArea.isActiveAndEnabled
            && popupArea.ContainsScreenPoint(position, camera);
        bool overRows =
            inPopup
            && popupViewport != null
            && RectTransformUtility.RectangleContainsScreenPoint(popupViewport, position, camera);
        ContentEditorArtworkEditTarget next =
            GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Where(target =>
                    !inPopup || target == popupArea || target.transform.IsChildOf(popupRoot)
                )
                .Where(target => target.Field != null || target.CanMove)
                .Select(target =>
                {
                    bool hit = target.TryHitScreenPoint(position, camera, out bool onArtwork);
                    return (Target: target, Hit: hit, OnArtwork: onArtwork);
                })
                .Where(candidate => candidate.Hit)
                .OrderByDescending(candidate =>
                    inPopup
                    && candidate.Target != popupArea
                    && candidate.Target.IsSelectedForPlacement
                )
                .ThenByDescending(candidate => overRows && candidate.Target == popupArea)
                .ThenByDescending(candidate =>
                    candidate.Target.IsSelectedForPlacement
                    && CanDragArtwork(candidate.Target)
                    && (
                        candidate.Target.GetResizeEdges(position, camera) != Vector2Int.zero
                        || fromPress
                            && candidate.Target.IsContentRegion
                            && !candidate.Target.IsLayerPlacement
                    )
                )
                .ThenBy(candidate => candidate.Target.IsBackdrop)
                .ThenByDescending(candidate =>
                    candidate.OnArtwork && candidate.Target.IsTextPlacement
                )
                .ThenByDescending(candidate =>
                    candidate.Target.HasSeparateHitArea && !candidate.OnArtwork
                )
                .ThenByDescending(candidate =>
                    candidate.OnArtwork && (!fromPress || CanDragArtwork(candidate.Target))
                )
                .ThenBy(candidate =>
                {
                    if (fromPress && !candidate.Target.IsContentRegion)
                        return 0f;
                    Rect rect = ((RectTransform)candidate.Target.transform).rect;
                    return rect.width * rect.height;
                })
                .ThenByDescending(candidate =>
                    candidate.Target.GetComponent<Graphic>()?.depth ?? -1
                )
                .ThenBy(candidate =>
                {
                    Rect rect = ((RectTransform)candidate.Target.transform).rect;
                    return rect.width * rect.height;
                })
                .Select(candidate => candidate.Target)
                .FirstOrDefault();
        if (next == hoveredTarget)
            return;
        hoveredTarget?.SetHovered(false);
        hoveredTarget = next;
        hoveredTarget?.SetHovered(true);
    }

    /// <summary>
    /// Resolves a semantic prefab binding to the exact field on the selected faction page.
    /// </summary>
    /// <param name="image">The rendered image.</param>
    /// <param name="fields">The selected surface's fields.</param>
    /// <returns>The exact bound field, or null when the image has no semantic binding.</returns>
    private static ContentPackEditorField ResolveBoundField(
        RawImage image,
        IReadOnlyList<ContentPackEditorField> fields
    )
    {
        string memberPath = image.GetComponent<ContentEditorThemeTextureBinding>()?.MemberPath;
        if (string.IsNullOrWhiteSpace(memberPath))
            return null;
        string[] members = memberPath.Split('.');
        if (
            members.Length == 4
            && members[0] == nameof(FactionTheme.StrategyWindows)
            && members[1]
                is nameof(StrategyWindowsTheme.Finder)
                    or nameof(StrategyWindowsTheme.Encyclopedia)
        )
            return ContentEditorArtworkPreviewContent.GetButtonField(
                fields,
                members[1],
                members[2],
                members[3]
            );
        return fields.FirstOrDefault(candidate =>
        {
            if (candidate.MemberName != members[^1])
                return false;
            string[] candidatePath = candidate
                .XmlElement.AncestorsAndSelf()
                .TakeWhile(element => element != candidate.Record.Element)
                .Reverse()
                .Select(element => element.Name.LocalName)
                .ToArray();
            return candidatePath.Length <= members.Length
                && candidatePath.SequenceEqual(members.Skip(members.Length - candidatePath.Length));
        });
    }

    /// <summary>
    /// Measures the combined source-space window bounds before scaling.
    /// </summary>
    /// <param name="windows">The windows to measure.</param>
    /// <param name="width">Receives the combined width.</param>
    /// <param name="height">Receives the greatest height.</param>
    private static void GetSourceBounds(
        IReadOnlyList<RectTransform> windows,
        out int width,
        out int height
    )
    {
        width = 0;
        height = 0;
        for (int index = 0; index < windows.Count; index++)
        {
            RectInt source = GetSourceRect(windows[index]);
            width += source.width;
            height = Mathf.Max(height, source.height);
        }
        width += Mathf.Max(0, windows.Count - 1) * _windowGap;
    }

    /// <summary>
    /// Reads a stable positive source rectangle from an authored window root.
    /// </summary>
    /// <param name="window">The authored window.</param>
    /// <returns>The window's source rectangle.</returns>
    private static RectInt GetSourceRect(RectTransform window)
    {
        RectInt source = UILayout.GetSourceRect(window);
        return new RectInt(
            source.x,
            source.y,
            Mathf.Max(1, source.width),
            Mathf.Max(1, source.height)
        );
    }

    /// <summary>
    /// Routes gestures inside the open popup to its list or its exposed frame controls.
    /// </summary>
    /// <param name="area">The placement for the whole popup, or null when closed.</param>
    /// <param name="root">The popup in the rendered window.</param>
    internal void SetPopupArea(ContentEditorArtworkEditTarget area, RectTransform root)
    {
        popupArea = area;
        popupRoot = root;
        popupViewport = root?.GetComponentInChildren<ScrollAreaView>(true)?.ViewportRoot;
    }
}
