using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed partial class ContentEditorFormView
{
    [SerializeField]
    private TMP_Dropdown interfaceScopeSelector;

    [SerializeField]
    private Button interfaceOpenButton;

    [SerializeField]
    private Button interfaceSharedHeaderButton;

    [SerializeField]
    private RectTransform interfaceWorkspace;

    [SerializeField]
    private RectTransform interfaceToolbar;

    [SerializeField]
    private RectTransform interfaceScopeGroup;

    [SerializeField]
    private RectTransform interfaceElementGroup;

    [SerializeField]
    private RectTransform interfaceCanvas;

    [SerializeField]
    private RawImage interfaceAssetPreview;

    [SerializeField]
    private TMP_Dropdown interfaceWindowSelector;

    [SerializeField]
    private TMP_Dropdown interfaceStateSelector;

    [SerializeField]
    private MenuDropdown interfaceElementSelector;

    [SerializeField]
    private TMP_Text interfaceHint;

    [SerializeField]
    private Button interfacePaneButton;

    [SerializeField]
    private Toggle interfaceGuides;

    private bool interfacePropertiesOnly;

    private ContentPackEditorField[][] interfaceElements = Array.Empty<ContentPackEditorField[]>();
    private string interfaceSelectionOwner;
    private int interfaceElementIndex;
    private string interfaceWindowName;
    private int interfacePreviewState;
    private (
        string Window,
        string Member,
        Graphic Artwork,
        RectTransform Control,
        ContentPackEditorField[] Fields
    )[] interfaceRegions = Array.Empty<(
        string,
        string,
        Graphic,
        RectTransform,
        ContentPackEditorField[]
    )>();
    private readonly List<ContentEditorArtworkEditTarget> interfaceRegionTargets = new();
    private InterfaceSharedControl[] interfaceSharedControls =
        Array.Empty<InterfaceSharedControl>();

    private string EmptyInterfaceHint =>
        interfaceElements.Length == 0
            ? "No artwork settings for this faction."
            : "Select an element to edit its artwork.";

    /// <summary>
    /// Identifies a shared element and its editable fields in the current preview.
    /// </summary>
    private sealed class InterfaceSharedControl
    {
        public string Caption { get; }
        public Graphic Image { get; }
        public ContentPackEditorField[] Fields { get; }
        public ContentEditorArtworkPlacement Placement { get; }

        /// <summary>
        /// Creates the shared element shown in the preview and picker.
        /// </summary>
        /// <param name="caption">The semantic element name.</param>
        /// <param name="image">The gameplay graphic, when present.</param>
        /// <param name="fields">The media and placement values to edit.</param>
        /// <param name="placement">The position when the element can move.</param>
        public InterfaceSharedControl(
            string caption,
            Graphic image,
            ContentPackEditorField[] fields,
            ContentEditorArtworkPlacement placement = null
        )
        {
            Caption = caption;
            Image = image;
            Fields = fields;
            Placement = placement;
        }
    }

    private bool IsPackInterface =>
        selectedPage?.InterfaceCategory
            is ContentEditorArtworkWindowPreview.PlanetHeaderCategory
                or ContentEditorArtworkWindowPreview.ConfirmationCategory
                or ContentEditorContentSections.PlanetSectorCategory;

    private string interfaceThemeKey;
    private bool preferFactionElement;
    private ContentPackEditorRecord[] interfaceThemes = Array.Empty<ContentPackEditorRecord>();

    private Button useSolidSectorColor;
    private int interfaceZoomTop;

    private bool HasRoomForInterfaceColumns =>
        ((RectTransform)fieldScroll.transform).rect.width >= 760;

    public event Action<string, string> InterfaceRequested;

    internal string LastInterfaceCategory =>
        interfaceSelectionOwner == null ? null : selectedFactionArtworkCategory;

    internal string LastInterfacePageKey => interfaceSelectionOwner;

    internal string InterfaceScopeKey => interfaceThemeKey;

    /// <summary>
    /// Restores ordinary form ownership when leaving the fixed interface workspace.
    /// </summary>
    private void HideInterfaceWorkspace()
    {
        if (interfaceWorkspace.gameObject.activeSelf)
        {
            if (!interfaceGuides.isOn)
                SetInterfaceGuidesVisible(true);
            interfaceWorkspace.gameObject.SetActive(false);
            interfaceElementSelector.SetOptions(new List<TMP_Dropdown.OptionData>());
        }
        artworkWindowPreview.AllowZoom = false;
        artworkWindowPreview.SelectOnSingleClick = false;
        if (artworkWindowPreview.transform.parent == interfaceCanvas)
            artworkWindowPreview.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
        if (artworkSectorPreview.transform.parent == interfaceCanvas)
            artworkSectorPreview.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
        artworkSectorPreview.SelectOnSingleClick = false;
        useSolidSectorColor?.gameObject.SetActive(false);
        interfaceSharedHeaderButton.transform.SetParent(fieldScroll.ScrollArea.ContentRoot, false);
        interfaceAssetPreview.texture = null;
        fieldScroll.ScrollArea.ScrollRoot.gameObject.SetActive(true);
        fieldScroll.SetViewportInset(Vector2.zero);
    }

    /// <summary>
    /// Updates the outlines and grips on the interface preview.
    /// </summary>
    /// <param name="visible">Whether to draw guides on the preview.</param>
    private void SetInterfaceGuidesVisible(bool visible)
    {
        foreach (
            var target in interfaceCanvas.GetComponentsInChildren<ContentEditorArtworkEditTarget>(
                true
            )
        )
            target.SetGuidesVisible(visible);
    }

    /// <summary>
    /// Shows the selected theme's marker images beside the complete galaxy map.
    /// </summary>
    private void RenderMapMarkers()
    {
        previewPane.SetActive(false);
        ContentPackEditorRecord theme = GetInterfaceTheme();
        if (theme == null)
            return;
        BindInterfaceScope(theme, fieldScroll.ScrollArea.ContentRoot);
        UILayout.SetSourceRect(interfaceScopeGroup, 4, 4, 244, 36);

        const int mapTop = 52;
        const int gap = 16;
        const int markerWidth = 120;
        const int markerHeight = 76;
        const int galleryWidth = 2 * markerWidth + gap;
        int width = Mathf.Max(1, Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportWidth) - 8);
        bool besideMap = width >= 760;
        int mapWidth = besideMap ? width - galleryWidth - gap : width;
        const string category = ContentEditorArtworkWindowPreview.GalaxyMapCategory;
        int mapHeight = artworkWindowPreview.GetPreferredSize(category, mapWidth, 520).y;
        UILayout.SetSourceRect(
            (RectTransform)artworkWindowPreview.transform,
            4,
            mapTop,
            mapWidth,
            mapHeight
        );
        ContentPackEditorField[] fields = selectedPage
            .Fields.Where(field => field.Record.Key == theme.Key)
            .ToArray();
        artworkWindowPreview.Render(
            category,
            project,
            ContentEditorPresentation.GetFactionTheme(theme),
            assets,
            fields,
            fields,
            theme
        );

        int cardsWidth = besideMap ? galleryWidth : width;
        int cardWidth = Mathf.Min(cardsWidth, markerWidth);
        int columns = Mathf.Max(1, (cardsWidth + gap) / (cardWidth + gap));
        int cardsLeft = besideMap ? 4 + mapWidth + gap : 4;
        int labelIndex = 0;
        int fieldIndex = 0;
        int imageIndex = 0;
        int rowTop = besideMap ? mapTop + 12 : mapTop + mapHeight + gap;
        int rowBottom = rowTop;
        foreach (ContentPackEditorField field in fields)
        {
            int x = cardsLeft + fieldIndex % columns * (cardWidth + gap);
            artworkFieldTops[field.XmlElement] = rowTop;
            int previewTop =
                rowTop + PlaceLabel(field.Caption, labelIndex++, x, rowTop, cardWidth, false) + 4;
            PlaceArtworkComposition(
                "MapMarker-" + field.MemberName,
                x,
                previewTop,
                cardWidth,
                markerHeight,
                new Vector2Int(cardWidth, markerHeight),
                null,
                ResolveArtworkTexture(field),
                Array.Empty<Texture2D>(),
                ref imageIndex,
                fitEntity: true,
                dropField: field
            );
            int actionsTop = previewTop + markerHeight + 4;
            int actionsHeight = PlaceField(
                field,
                fieldIndex++,
                x,
                actionsTop,
                cardWidth,
                0,
                artworkAction: true
            );
            rowBottom = Mathf.Max(rowBottom, actionsTop + actionsHeight);
            if (fieldIndex % columns == 0)
                rowTop = rowBottom + gap;
        }
        fieldScroll.SetContentHeight(
            Mathf.Max(mapTop + mapHeight, rowBottom) + gap,
            !reflowingFields
        );
    }

    /// <summary>
    /// Supplies the same gameplay interface used by the editor for the sidebar capture.
    /// </summary>
    /// <param name="page">The sidebar page being rendered.</param>
    /// <param name="parent">The offscreen canvas.</param>
    /// <param name="workingProject">The current content pack.</param>
    /// <param name="media">The pack's asset store.</param>
    /// <returns>The rendered thumbnail window, when available.</returns>
    internal RectTransform CreateInterfaceThumbnail(
        ContentEditorTreeNode page,
        Transform parent,
        ContentPackEditorProject workingProject,
        ContentAssets media
    )
    {
        if (page.Key == ContentEditorMainMenuSettings.PageKey)
        {
            RectTransform menu = mainMenuPreviewTemplate.CreateStill(
                parent,
                media,
                workingProject.Definition.MainMenuLayout
            );
            InterfaceLayerBinding.Apply(
                menu.gameObject,
                workingProject.Definition.InterfaceLayers,
                restoreDefaults: true
            );
            return menu;
        }

        ContentPackEditorRecord themeRecord =
            page.RelatedRecords.FirstOrDefault(record =>
                !FactionThemes.IsNeutral(
                    record.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                )
            ) ?? page.RelatedRecords.FirstOrDefault();
        FactionTheme theme =
            themeRecord == null
                ? new FactionTheme()
                : ContentEditorPresentation.GetFactionTheme(themeRecord);

        if (
            page.InterfaceCategory
                == ContentEditorContentSections.GalacticInformationDisplayCategory
            && theme.GalacticInformationDisplay?.SelectorSourceLayout == null
        )
            theme =
                page.RelatedRecords.Select(ContentEditorPresentation.GetFactionTheme)
                    .FirstOrDefault(candidate =>
                        candidate.GalacticInformationDisplay?.SelectorSourceLayout != null
                    )
                ?? theme;

        if (page.Key == ContentEditorContentSections.PlanetSectorWindowPageKey)
        {
            ContentPackEditorRecord sector = GetInterfacePreviewSector(
                workingProject.GetCatalogs()
            );
            if (sector == null)
                return null;

            ContentEditorSectorPreview preview = Instantiate(artworkSectorPreview, parent, false);
            RectTransform surface = (RectTransform)preview.transform;
            surface.sizeDelta = new Vector2(420, 420 / preview.AspectRatio);
            ContentBindings.Apply(surface.gameObject, media);
            preview.ApplyWindowLayout(workingProject.Definition.PlanetSectorWindowLayout, media);
            preview.gameObject.SetActive(true);
            preview.Render(workingProject, sector, media, theme);
            InterfaceLayerBinding.Apply(
                surface.gameObject,
                workingProject.Definition.InterfaceLayers,
                theme.InterfaceLayers,
                restoreDefaults: true
            );
            return surface;
        }
        string category = page.Key switch
        {
            ContentEditorContentSections.ConfirmationWindowPageKey =>
                ContentEditorArtworkWindowPreview.ConfirmationCategory,
            ContentEditorContentSections.PlanetWindowHeaderPageKey =>
                ContentEditorArtworkWindowPreview.PlanetHeaderCategory,
            _ => page.InterfaceCategory,
        };
        return artworkWindowPreview.CreateThumbnailSurface(
            parent,
            category,
            page.InterfacePanel,
            workingProject,
            theme,
            media
        );
    }

    /// <summary>
    /// Shows one large window beside the properties of its selected element.
    /// </summary>
    /// <param name="requestedPanel">The panel explicitly chosen in the picker, if any.</param>
    private void RenderInterfaceWorkspace(string requestedPanel)
    {
        previewPane.SetActive(false);
        ContentPackEditorRecord theme = GetInterfaceTheme();
        if (theme == null && !IsPackInterface)
            return;
        string category = selectedPage.InterfaceCategory;
        selectedFactionArtworkCategory = category;
        ContentPackEditorField[] previous = interfaceElements.ElementAtOrDefault(
            interfaceElementIndex
        );
        string selectedElement = previous == null ? null : GetInterfaceElementKey(previous);
        ClearInterfaceLayerFields();
        if (interfaceSelectionOwner != selectedPage.Key)
        {
            interfaceSelectionOwner = selectedPage.Key;
            selectedElement = null;
            interfacePreviewContext = null;
            interfaceElementIndex = 0;
            interfaceWindowName = null;
            interfacePropertiesOnly = false;
        }
        IReadOnlyList<string> panels = GetInterfacePanels();
        interfaceWindowName = requestedPanel ?? interfaceWindowName;
        if (!panels.Contains(interfaceWindowName))
            interfaceWindowName = panels.FirstOrDefault();
        bool neutral = FactionThemes.IsNeutral(theme?.Element.Element("FactionInstanceID")?.Value);
        string finderBackground = ContentEditorArtworkWindowPreview
            .FinderPanels.FirstOrDefault(panel => panel.Name == selectedPage.InterfacePanel)
            .BackgroundMember;
        interfaceElements = (theme?.GetFields() ?? Array.Empty<ContentPackEditorField>())
            .Where(field =>
                ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                && !ContentEditorContentSections.IsWindowRegionField(field)
                && ContentEditorContentSections.FactionArtworkCategory(field) == category
                && (finderBackground == null || !IsFinderBackground(field))
                && (
                    category != "Status window"
                    || field.MemberName == nameof(StatusWindowTheme.BackgroundImagePath)
                )
            )
            .GroupBy(GetInterfaceControlOwner)
            .Select(group => group.ToArray())
            .ToArray();
        if (finderBackground != null)
        {
            XElement windows =
                theme.Element.Element(nameof(FactionTheme.StrategyWindows))
                ?? new XElement(nameof(FactionTheme.StrategyWindows));
            XElement finder =
                windows.Element(nameof(StrategyWindowsTheme.Finder))
                ?? new XElement(nameof(StrategyWindowsTheme.Finder));
            IReadOnlyDictionary<string, string> factions = project.GetFactionOptions();
            interfaceElements = interfaceElements
                .Concat(
                    GetInterfaceThemes()
                        .Where(other =>
                            other.Key != theme.Key
                            && factions.ContainsKey(
                                other.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                                    ?? string.Empty
                            )
                        )
                        .Select(other => other.GetFields().Where(IsFinderFactionTab).ToArray())
                        .Where(fields => fields.Length > 0)
                )
                .Prepend(
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            theme,
                            finder,
                            finderBackground,
                            typeof(string),
                            "Background",
                            attachOwner: () =>
                            {
                                if (windows.Parent == null)
                                    theme.Element.Add(windows);
                                if (finder.Parent == null)
                                    windows.Add(finder);
                            },
                            containerTypeOverride: typeof(FinderWindowTheme)
                        ),
                    }
                )
                .ToArray();
        }
        if (
            category == ContentEditorContentSections.GalacticInformationDisplayCategory
            && theme.Element.Element(nameof(FactionTheme.GalacticInformationDisplay))
                is XElement display
        )
        {
            string image = nameof(GalacticInformationDisplayTheme.BackgroundImagePath);
            string color = nameof(GalacticInformationDisplayTheme.BackgroundColorHex);
            interfaceElements = interfaceElements
                .Where(fields => fields[0].MemberName != image && fields[0].MemberName != color)
                .Prepend(
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            theme,
                            display,
                            color,
                            typeof(string),
                            "Background color"
                        ),
                    }
                )
                .Prepend(
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            theme,
                            display,
                            image,
                            typeof(string),
                            "Background image"
                        ),
                    }
                )
                .ToArray();
        }
        ContentTextureBinding[] backgrounds = artworkWindowPreview
            .GetWindowNames(category)
            .SelectMany(name =>
                artworkWindowPreview
                    .transform.Find(ContentEditorArtworkWindowPreview.GetPreviewWindowName(name))
                    ?.GetComponentsInChildren<ContentTextureBinding>(true)
                ?? Array.Empty<ContentTextureBinding>()
            )
            .Where(binding => !string.IsNullOrEmpty(binding.WindowBackgroundID))
            .GroupBy(binding => binding.WindowBackgroundID)
            .Select(group => group.First())
            .ToArray();
        InterfaceSharedControl[] backgroundControls = ReadInterfaceBackgrounds(backgrounds);
        IEnumerable<ContentPackEditorField[]> backgroundElements = backgroundControls.Select(
            control => control.Fields
        );
        interfaceElements = backgrounds.Any(binding => panels.Contains(binding.WindowBackgroundID))
            ? interfaceElements.Concat(backgroundElements).ToArray()
            : backgroundElements.Concat(interfaceElements).ToArray();
        PrepareSharedInterfaceControls(category);
        PrepareInterfaceRegions(category, theme);
        IEnumerable<ContentPackEditorField[]> sharedElements = interfaceSharedControls
            .Select(control => control.Fields)
            .GroupBy(GetInterfaceElementKey)
            .Select(group => group.First());
        interfaceElements = IsPackInterface
            ? sharedElements.Concat(interfaceElements).ToArray()
            : interfaceElements.Concat(sharedElements).ToArray();
        interfaceSharedControls = interfaceSharedControls.Concat(backgroundControls).ToArray();
        foreach (var region in interfaceRegions)
        {
            string control = region.Member switch
            {
                "CapitalShipsTabArea" => "CapitalShips",
                "StarfightersTabArea" => "Starfighters",
                "RegimentsTabArea" => "Regiments",
                "PersonnelTabArea" when category == "Fleet window" => "Officers",
                _ => region.Member.EndsWith("Area", StringComparison.Ordinal)
                    ? region.Member[..^4]
                    : region.Member,
            };
            int artwork = Array.FindIndex(
                interfaceElements,
                fields =>
                {
                    string member = GetInterfaceControlOwner(fields[0]).Name.LocalName;
                    return member == control
                        || member == control + "Path"
                        || member == control + "ImagePath";
                }
            );
            if (artwork >= 0)
                interfaceElements[artwork] = (
                    category == "Status window"
                        ? region.Fields.Concat(interfaceElements[artwork])
                        : interfaceElements[artwork].Concat(region.Fields)
                ).ToArray();
            else
                interfaceElements = interfaceElements.Append(region.Fields).ToArray();
        }
        PrepareBuiltInButtonArtwork(category);
        authoredInterfaceElements = interfaceElements;
        if (selectedElement != null)
        {
            if (previous[0].Record.Key == theme?.Key && previous[0].Record.Element != theme.Element)
                selectedElement = FindRestoredInterfaceKey(
                    previous[0],
                    theme.Catalog.Document,
                    selectedElement
                );
            // A layout control may only become available when the preview is bound.
            interfaceElementIndex =
                selectedElement == null
                    ? -1
                    : Array.FindIndex(
                        interfaceElements,
                        fields => GetInterfaceElementKey(fields) == selectedElement
                    );
        }
        if (preferFactionElement)
        {
            int themed = Array.FindIndex(
                interfaceElements,
                fields => fields[0].Record.Kind == nameof(FactionTheme)
            );
            if (themed >= 0)
            {
                interfaceElementIndex = themed;
                selectedElement = null;
            }
            preferFactionElement = false;
        }
        interfaceElementIndex = Math.Min(
            interfaceElementIndex,
            Math.Max(0, interfaceElements.Length - 1)
        );
        interfaceWorkspace.gameObject.SetActive(true);
        if (theme != null)
            BindInterfaceScope(theme, interfaceToolbar);
        else
            interfaceScopeGroup.gameObject.SetActive(false);
        interfaceWindowSelector.ClearOptions();
        interfaceWindowSelector.AddOptions(panels.Select(GetInterfacePanelName).ToList());
        interfaceWindowSelector.SetValueWithoutNotify(
            Mathf.Max(0, panels.ToList().IndexOf(interfaceWindowName))
        );
        interfaceWindowSelector.RefreshShownValue();
        interfaceWindowSelector.gameObject.SetActive(panels.Count > 1);
        ContentPackEditorField[] artworkFields = interfaceElements
            .SelectMany(element => element)
            .ToArray();
        bool hasDisabledState =
            category is "Status window" or "Combat"
            || buttonArtworkControls.Any(control => control.Button.Disabled != null)
            || artworkFields.Any(field =>
                field.MemberName == "DisabledImagePath" && ResolveArtworkTexture(field) != null
            );
        if (!hasDisabledState)
            interfacePreviewState = 0;
        interfaceStateSelector.ClearOptions();
        interfaceStateSelector.AddOptions(
            hasDisabledState
                ? new List<string> { "Normal", "Disabled" }
                : new List<string> { "Normal" }
        );
        interfaceStateSelector.SetValueWithoutNotify(interfacePreviewState);
        interfaceStateSelector.RefreshShownValue();
        interfaceStateSelector.gameObject.SetActive(
            interfaceWindowName != "Artwork" && hasDisabledState
        );
        interfaceSharedHeaderButton.transform.SetParent(interfaceToolbar, false);
        interfaceSharedHeaderButton.gameObject.SetActive(
            category
                is "Defense window"
                    or "Fleet window"
                    or ContentEditorContentSections.FacilitiesCategory
                    or "Missions"
        );
        List<(RectTransform Rect, float Width)> toolbar = new();
        if (interfaceScopeGroup.gameObject.activeSelf)
            toolbar.Add((interfaceScopeGroup, 244));
        if (interfaceWindowSelector.gameObject.activeSelf)
            toolbar.Add(((RectTransform)interfaceWindowSelector.transform, 170));
        if (interfaceStateSelector.gameObject.activeSelf)
            toolbar.Add(((RectTransform)interfaceStateSelector.transform, 140));
        if (interfaceSharedHeaderButton.gameObject.activeSelf)
            toolbar.Add(((RectTransform)interfaceSharedHeaderButton.transform, 280));
        Rect area = ((RectTransform)fieldScroll.transform).rect;
        int width = Mathf.FloorToInt(area.width);
        int height = Mathf.FloorToInt(area.height);
        bool columns = HasRoomForInterfaceColumns;
        if (!columns && reflowingFields)
        {
            GameObject focused = EventSystem.current?.currentSelectedGameObject;
            if (
                RejectedField != null
                || focused && focused.transform.IsChildOf(fieldScroll.ScrollArea.ContentRoot)
            )
                interfacePropertiesOnly = true;
        }
        interfacePaneButton.gameObject.SetActive(!columns);
        if (!columns)
            toolbar.Add(((RectTransform)interfacePaneButton.transform, 150));
        bool showPreview = columns || !interfacePropertiesOnly;
        interfaceGuides.gameObject.SetActive(
            showPreview && interfaceElements.Length > 0 && interfaceWindowName != "Artwork"
        );
        if (interfaceGuides.gameObject.activeSelf)
            toolbar.Add(((RectTransform)interfaceGuides.transform, 136));
        UILayout.SetSourceRect(interfaceToolbar, 4, 0, width - 8, 84);
        int toolbarHeight = Mathf.CeilToInt(UILayout.ArrangeWrappingRow(toolbar, width - 8, 38, 8));
        int inspectorWidth = columns
            ? Mathf.Clamp(Mathf.RoundToInt(width * 0.34f), 300, 370)
            : width - 24;
        int canvasWidth = columns ? width - inspectorWidth - 28 : width;
        int canvasTop = toolbarHeight + 48;
        interfaceZoomTop = canvasTop - 40;
        int canvasHeight = Mathf.Max(120, height - canvasTop - 34);
        int inspectorX = columns ? canvasWidth + 12 : 0;
        int inspectorTop = toolbarHeight + 6;
        UILayout.SetSourceRect(
            interfaceElementGroup,
            inspectorX + 4,
            inspectorTop,
            inspectorWidth - 8,
            36
        );
        fieldScroll.SetViewportInset(new Vector2(inspectorX, inspectorTop + 44));
        if (showPreview)
            UILayout.SetSourceRect(interfaceCanvas, 4, canvasTop, canvasWidth - 8, canvasHeight);
        interfaceCanvas.gameObject.SetActive(true);
        RefreshInterfacePreview(selectedElement, requestedPanel != null);
        if (!columns)
        {
            // Wait for preview-only controls before deciding whether the picker needs to be visible.
            interfacePaneButton.interactable = interfaceElementIndex >= 0;
            if (interfaceElementIndex < 0)
            {
                interfacePropertiesOnly = true;
                interfaceGuides.gameObject.SetActive(false);
            }
            showPreview = !interfacePropertiesOnly;
            interfacePaneButton.GetComponentInChildren<TMP_Text>().text = interfacePropertiesOnly
                ? "Show preview"
                : "Show properties";
        }
        interfaceElementGroup.gameObject.SetActive(columns || interfacePropertiesOnly);
        interfaceHint.gameObject.SetActive(showPreview);
        fieldScroll.ScrollArea.ScrollRoot.gameObject.SetActive(columns || interfacePropertiesOnly);
        UILayout.SetSourceRect(
            interfaceHint.rectTransform,
            8,
            canvasTop + canvasHeight + 4,
            canvasWidth - 16,
            30
        );
        RenderInterfaceProperties(selectedElement);
        interfaceCanvas.gameObject.SetActive(showPreview);
        interfaceElementSelector.LoadSelectedImage();
        if (!columns && !interfacePropertiesOnly)
            fieldScroll.SetContentHeight(0);
    }

    /// <summary>
    /// Refreshes the element picker with the current preview controls and selection.
    /// </summary>
    private void UpdateInterfaceElementOptions()
    {
        var thumbnails = interfaceElements
            .Select(fields =>
                (
                    Address: GetInterfaceElementThumbnailAddress(fields)
                        ?? GetInterfaceSharedControl(fields)
                            ?.Image?.GetComponent<ContentTextureBinding>()
                            ?.Address,
                    Artwork: GetInterfaceElementArtwork(fields),
                    Color: IsSectorBackgroundColor(fields[0])
                        ? GetSectorBackgroundColor()
                        : (Color?)null
                )
            )
            .ToArray();
        ContentAssets thumbnailAssets = assets;
        interfaceElementSelector.SetOptions(
            interfaceElements
                .Select(
                    (fields, index) =>
                        new TMP_Dropdown.OptionData(
                            GetInterfaceElementName(fields),
                            thumbnails[index].Color.HasValue
                                ? assets.GetSprite(Texture2D.whiteTexture)
                                : null,
                            thumbnails[index].Color ?? Color.white
                        )
                )
                .ToList(),
            thumbnails.Any(thumbnail => thumbnail.Address != null || thumbnail.Artwork != null)
                ? index =>
                    LoadInterfaceElementThumbnailAsync(
                        thumbnailAssets,
                        thumbnails[index].Address,
                        thumbnails[index].Artwork
                    )
                : null
        );
        interfaceElementSelector.SetValueWithoutNotify(interfaceElementIndex);
        interfaceElementSelector.RefreshShownValue();
        interfaceElementSelector.interactable = interfaceElements.Length > 0;
    }

    /// <summary>
    /// Gives the preview and properties a full pane when there is no room for both.
    /// </summary>
    private void ToggleInterfacePane()
    {
        if (!Commit())
            return;
        interfacePropertiesOnly = !interfacePropertiesOnly;
        RenderFields(true);
    }

    /// <summary>
    /// Requests a fresh fixed-pane layout when the editor window changes height.
    /// </summary>
    private void OnRectTransformDimensionsChange()
    {
        if (project != null && selectedPage?.InterfaceCategory != null)
            LayoutChanged?.Invoke();
    }

    /// <summary>
    /// Exposes an image field for each shared backdrop on the composed gameplay window.
    /// </summary>
    /// <param name="bindings">The window's replaceable background bindings.</param>
    /// <returns>The background image elements available in the inspector.</returns>
    private InterfaceSharedControl[] ReadInterfaceBackgrounds(ContentTextureBinding[] bindings)
    {
        if (bindings.Length == 0)
            return Array.Empty<InterfaceSharedControl>();

        string listName = nameof(ContentPackDefinition.WindowBackgrounds);
        string itemName = nameof(WindowBackgroundArtwork);
        XElement manifest = selectedRecord.Element;
        XElement list = manifest.Element(listName) ?? new XElement(listName);
        return bindings
            .Select(binding =>
            {
                string id = binding.WindowBackgroundID;
                RawImage image = binding.GetComponent<RawImage>();
                XElement item =
                    list.Elements(itemName)
                        .FirstOrDefault(element =>
                            element.Element(nameof(WindowBackgroundArtwork.ID))?.Value == id
                        )
                    ?? new XElement(itemName, new XElement(nameof(WindowBackgroundArtwork.ID), id));
                string caption = id switch
                {
                    "EncyclopediaWindow" => "Index background",
                    ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName =>
                        "Article background",
                    ContentEditorArtworkWindowPreview.MessagesIndexPanelName =>
                        "Message list background",
                    MissionCreateWindowView.PersonnelBackgroundID => "Personnel tab background",
                    "CreateMission" => "Mission tab background",
                    _ => "Background",
                };
                Action attach = () =>
                {
                    if (list.Parent == null)
                        manifest.Add(list);
                    if (item.Parent == null)
                        list.Add(item);
                };
                ContentEditorArtworkPlacement placement = ContentEditorArtworkPlacement.CreatePoint(
                    selectedRecord,
                    item,
                    nameof(WindowBackgroundArtwork.PositionOffset),
                    attachOwner: attach,
                    size: Vector2Int.RoundToInt(image.rectTransform.rect.size)
                );
                return new InterfaceSharedControl(
                    caption,
                    image,
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            item,
                            nameof(WindowBackgroundArtwork.ImagePath),
                            typeof(string),
                            caption,
                            attachOwner: attach,
                            containerTypeOverride: typeof(WindowBackgroundArtwork)
                        ),
                        placement.XField,
                        placement.YField,
                    },
                    placement
                );
            })
            .ToArray();
    }

    /// <summary>
    /// Gets a shared background's stable slot identifier.
    /// </summary>
    /// <param name="field">The interface setting.</param>
    /// <returns>The background identifier, or null for other settings.</returns>
    private static string GetInterfaceBackgroundID(ContentPackEditorField field) =>
        field.Container?.Name == nameof(WindowBackgroundArtwork)
            ? field.Container.Element(nameof(WindowBackgroundArtwork.ID))?.Value
            : null;

    /// <summary>
    /// Uses the page's fixed mode or offers the panels supported by a multi-view interface.
    /// </summary>
    /// <returns>The preview choices for this interface.</returns>
    private IReadOnlyList<string> GetInterfacePanels()
    {
        if (selectedPage.InterfacePanel is string panel)
            return new[] { panel };

        IReadOnlyList<string> windows = selectedPage.InterfaceCategory switch
        {
            "Planet sector" => new[] { "SectorPreview" },
            "Advisor" => new[]
            {
                "AdvisorReportWindow",
                ContentEditorArtworkWindowPreview.AdvisorObjectivesPanel,
            },
            ContentEditorContentSections.CombatResultsCategory => artworkWindowPreview
                .GetWindowNames(selectedPage.InterfaceCategory)
                .Concat(
                    ContentEditorArtworkWindowPreview.BattleResultPanels.Select(entry => entry.Name)
                )
                .ToArray(),
            ContentEditorContentSections.MissionCreateCategory => new[]
            {
                ContentEditorArtworkWindowPreview.MissionCreateWindowName,
                ContentEditorArtworkWindowPreview.MissionChoicesPanel,
                ContentEditorArtworkWindowPreview.MissionParticipantsPanel,
            },
            ContentEditorContentSections.GalacticInformationDisplayCategory
                when GetInterfaceTheme()
                    ?.Element.Element(nameof(FactionTheme.GalacticInformationDisplay))
                    ?.Element(nameof(GalacticInformationDisplayTheme.SelectorSourceLayout))
                    == null => Array.Empty<string>(),
            "Messages" => new[]
            {
                ContentEditorArtworkWindowPreview.MessagesWindowName,
                ContentEditorArtworkWindowPreview.MissionResponsePanelName,
                ContentEditorArtworkWindowPreview.MessagesIndexPanelName,
            },
            _ => artworkWindowPreview.GetWindowNames(selectedPage.InterfaceCategory),
        };
        return windows.Append("Artwork").ToArray();
    }

    /// <summary>
    /// Gives panel choices the names visible to the author.
    /// </summary>
    /// <param name="name">The authored window object name.</param>
    /// <returns>The short panel name.</returns>
    private static string GetInterfacePanelName(string name) =>
        name switch
        {
            "EncyclopediaWindow" => "Index",
            ContentEditorArtworkWindowPreview.MessagesIndexPanelName => "Message list",
            "EncyclopediaDetailWindow" => "Article",
            "FacilityWindow" => "Facilities",
            "ConstructionWindow" => "Construction",
            "ConfirmationDialog" => "Shared dialog",
            "ConfirmDialogWindow" => "Strategy command",
            "WindowTitlePreview" => "Window title bars",
            "SectorPreview" => "Sector preview",
            "Artwork" => "Artwork only",
            "DefenseWindow"
            or "FleetWindow"
            or "MessagesWindow"
            or "MissionsWindow"
            or "MissionCreateWindow"
            or "FinderWindow"
            or "StatusWindow" => "Window preview",
            "BattleAlertWindow" => "Combat preview",
            "AdvisorReportWindow" => "Report preview",
            "GalacticInformationDisplay" => "Selector preview",
            _ => ContentPackEditorField.FormatName(name.Replace("Window", string.Empty)),
        };

    /// <summary>
    /// Names one control without exposing its serialized image-state members.
    /// </summary>
    /// <param name="fields">The artwork states belonging to the control.</param>
    /// <returns>The control's readable name.</returns>
    private string GetInterfaceElementName(ContentPackEditorField[] fields)
    {
        if (
            fields[0].Container != null
            && layerCaptions.TryGetValue(fields[0].Container, out var layer)
        )
            return layer.Caption;
        InterfaceSharedControl shared = GetInterfaceSharedControl(fields);
        if (shared != null)
            return shared.Caption + " (shared)";
        if (GetButtonArtworkAddress(fields[0]) != null)
            return buttonArtworkControls
                    .Find(control => control.Element[0] == fields[0])
                    ?.Button.Caption
                ?? fields[0].Caption;
        XElement element = fields[0].Container;
        if (IsFinderBackground(fields[0]))
            return "Background";
        if (IsFinderFactionTab(fields[0]))
            return GetInterfaceScopeName(fields[0].Record) + " tab";
        if (
            fields[0].ContainerType == typeof(WindowButtonImageTheme)
            && element?.Parent?.Name.LocalName
                is nameof(StrategyWindowsTheme.Finder)
                    or nameof(StrategyWindowsTheme.Encyclopedia)
        )
            return ContentPackEditorField.FormatName(element.Name.LocalName);
        if (
            element?.Name == nameof(MessageWindowIconTheme)
            && element.Element(nameof(MessageWindowIconTheme.MessageType))?.Value is string type
        )
            return ContentPackEditorField.FormatName(type) + " icon";
        if (element?.Name == nameof(AdvisorObjectiveTheme))
            return "Objective " + (element.ElementsBeforeSelf(element.Name).Count() + 1);
        if (ContentEditorContentSections.IsPlanetaryResultPositionField(fields[0]))
            return ContentPackEditorField.FormatName(element.Name.LocalName);
        if (
            fields[0].Group == nameof(FactionTheme.GalacticInformationDisplay)
            && fields[0].MemberName == nameof(GalacticInformationFilterTheme.IconImagePath)
            && element?.Element(nameof(GalacticInformationFilterTheme.Label))?.Value is string label
            && !string.IsNullOrWhiteSpace(label)
        )
            return ContentPackEditorField.FormatName(label) + " icon";
        if (
            fields[0].Group == nameof(FactionTheme.GalaxyBackground)
            && fields[0].MemberName == nameof(GalaxyBackground.ImagePath)
        )
            return "Galaxy background";
        if (GetInterfaceBackgroundID(fields[0]) != null)
            return fields[0].Caption + " (shared)";
        if (fields[0].Record.Kind == "ContentPack")
            return (
                    fields[0].Container?.Name
                    == nameof(ContentPackDefinition.ConfirmationMessageArea)
                        ? "Message text area"
                        : fields[0].Caption
                ) + " (shared)";
        if (fields[0].Container?.Name == nameof(FactionTheme.SaveIndicatorAnimation))
            return "Autosave indicator";
        if (GetInterfaceControlOwner(fields[0]) == fields[0].XmlElement && fields[0].IsMedia)
            return fields[0].Caption;
        string key = element?.Element("Key")?.Value ?? element?.Element("TypeID")?.Value;
        return key != null ? ContentPackEditorField.FormatName(key.Replace('_', ' '))
            : fields.Length == 1 ? fields[0].Caption
            : ContentPackEditorField.FormatName(
                element?.Name.LocalName.Replace("Theme", string.Empty) ?? "Artwork"
            );
    }

    /// <summary>
    /// Identifies one of the mode-specific Finder backgrounds.
    /// </summary>
    /// <param name="field">The authored artwork field.</param>
    /// <returns>Whether the field supplies the background for a Finder mode.</returns>
    private static bool IsFinderBackground(ContentPackEditorField field) =>
        field.Container?.Name.LocalName == nameof(StrategyWindowsTheme.Finder)
        && ContentEditorArtworkWindowPreview.FinderPanels.Any(panel =>
            panel.BackgroundMember == field.MemberName
        );

    /// <summary>
    /// Identifies artwork belonging to a faction's Finder tab.
    /// </summary>
    /// <param name="field">The authored artwork field.</param>
    /// <returns>Whether the field supplies one of the tab's images.</returns>
    private static bool IsFinderFactionTab(ContentPackEditorField field) =>
        field.IsMedia
        && field.Container?.Name == nameof(FinderWindowTheme.SystemsButton)
        && field.Container.Parent?.Name == nameof(StrategyWindowsTheme.Finder);

    /// <summary>
    /// Finds one authored image for an element, preferring the control's resting artwork.
    /// </summary>
    /// <param name="fields">The element's artwork states and layout settings.</param>
    /// <returns>The resolved content address, or null for elements without artwork.</returns>
    private static string GetInterfaceElementThumbnailAddress(ContentPackEditorField[] fields)
    {
        ContentPackEditorField stockState = fields.FirstOrDefault(field =>
            GetButtonArtworkAddress(field) != null
        );
        if (stockState != null)
            return string.IsNullOrWhiteSpace(stockState.Value)
                ? GetButtonArtworkAddress(stockState)
                : stockState.GetMediaAddress(stockState.Value);
        ContentPackEditorField[] images = fields
            .Where(field =>
                field.MediaType == ContentPackEditorMediaType.Image
                && !field.IsMediaDirectory
                && !string.IsNullOrWhiteSpace(field.Value)
            )
            .ToArray();
        ContentPackEditorField thumbnail =
            images.FirstOrDefault(field =>
                field.MemberName is "UpImagePath" or "NormalImagePath" or "InactiveImagePath"
            ) ?? images.FirstOrDefault();
        return thumbnail?.GetMediaAddress(thumbnail.Value);
    }

    /// <summary>
    /// Gets the actual window art displayed by a layout or shared navigation control.
    /// </summary>
    /// <param name="fields">The element's artwork states and layout settings.</param>
    /// <returns>The rendered artwork graphic, when the element has one.</returns>
    private Graphic GetInterfaceElementArtwork(ContentPackEditorField[] fields) =>
        interfaceRegions
            .FirstOrDefault(region =>
                region.Fields.Any(field => fields.Any(candidate => SameField(field, candidate)))
            )
            .Artwork
        ?? GetInterfaceSharedControl(fields)?.Image
        ?? buttonArtworkControls
            .Find(control => control.Element[0] == fields[0])
            ?.Images.FirstOrDefault();

    /// <summary>
    /// Loads an element's thumbnail through the editor asset cache.
    /// </summary>
    /// <param name="assets">The content store that owns the option's artwork.</param>
    /// <param name="address">The optional image address for the element.</param>
    /// <param name="artwork">The rendered control when the editor only exposes its placement.</param>
    /// <returns>The shared sprite, or null if the artwork is unavailable.</returns>
    private static async Task<Sprite> LoadInterfaceElementThumbnailAsync(
        ContentAssets assets,
        string address,
        Graphic artwork
    )
    {
        try
        {
            if (
                address != null
                && (!Application.isPlaying || await assets.LoadTextureAsync(address) != null)
                && assets.GetSprite(address) is { } sprite
            )
                return sprite;

            if (artwork == null)
                return null;

            return artwork switch
            {
                RawImage { texture: Texture2D texture } => assets.GetSprite(texture),
                Image image => image.sprite,
                _ => null,
            };
        }
        catch (Exception exception)
            when (exception
                    is ArgumentException
                        or IOException
                        or InvalidDataException
                        or ObjectDisposedException
            )
        {
            return null;
        }
    }

    /// <summary>
    /// Rebinds a control after its theme was reloaded. An ordinal identifies an item within
    /// one menu, but can point to different artwork after the list is edited on disk.
    /// </summary>
    /// <param name="selected">The control selected before reload.</param>
    /// <param name="document">The current theme document. Undo and redo retain the same document.</param>
    /// <param name="key">The original setting path for controls with stable keys.</param>
    /// <returns>The new control key, or null for a missing or ambiguous entry.</returns>
    private string FindRestoredInterfaceKey(
        ContentPackEditorField selected,
        ContentPackEditorDocument document,
        string key
    )
    {
        string[] members = selected.Container?.Name.LocalName switch
        {
            nameof(AdvisorObjectiveTheme) => new[]
            {
                nameof(AdvisorObjectiveTheme.Condition),
                nameof(AdvisorObjectiveTheme.TargetInstanceID),
                nameof(AdvisorObjectiveTheme.TargetFactionInstanceID),
                nameof(AdvisorObjectiveTheme.ConquestOnly),
            },
            nameof(GalacticInformationCategoryTheme) => new[]
            {
                nameof(GalacticInformationCategoryTheme.Label),
            },
            _ => GetInterfaceKeyMember(selected.Container) is string member
                ? new[] { member }
                : null,
        };
        if (members == null)
            return key;

        XElement entry = selected.Container;
        XElement saved =
            selected.Document == document ? entry : selected.Document.FindSavedElement(entry);
        ContentPackEditorField[][] controls = interfaceElements
            .Where(fields =>
                fields[0].MemberName == selected.MemberName
                && fields[0].Container?.Name == entry.Name
            )
            .ToArray();
        IEnumerable<XElement> entries = controls.Select(fields => fields[0].Container);
        XElement match = FindReloadedEntry(entry, saved, entries, members);
        // Repeated conditions can have distinct report text. The image itself may be a local edit.
        if (match == null && entry.Name == nameof(AdvisorObjectiveTheme))
            match = FindReloadedEntry(
                entry,
                saved,
                entries,
                members
                    .Append(nameof(AdvisorObjectiveTheme.TrueText))
                    .Append(nameof(AdvisorObjectiveTheme.FalseText))
                    .ToArray()
            );
        return match == null
            ? null
            : GetInterfaceElementKey(controls.Single(fields => fields[0].Container == match));
    }

    /// <summary>
    /// Identifies a control by its setting path across faction themes and reordered keyed entries.
    /// </summary>
    /// <param name="fields">The settings belonging to the control.</param>
    /// <returns>The control's path relative to its owning record.</returns>
    private string GetInterfaceElementKey(ContentPackEditorField[] fields)
    {
        if (
            fields[0].Container != null
            && layerCaptions.TryGetValue(fields[0].Container, out var layer)
        )
            return layer.ID;
        if (IsFinderFactionTab(fields[0]))
            return nameof(FinderWindowTheme.SystemsButton) + "/" + fields[0].Record.Key;
        if (GetInterfaceBackgroundID(fields[0]) is string background)
            return nameof(ContentPackDefinition.WindowBackgrounds) + "/" + background;
        if (GetButtonArtworkAddress(fields[0]) is string button)
            return nameof(ContentPackDefinition.ButtonArtwork) + "/" + button;
        if (
            fields[0].Container?.Name == nameof(FactionTheme.GalacticInformationDisplay)
            && fields[0].MemberName
                is nameof(GalacticInformationDisplayTheme.BackgroundImagePath)
                    or nameof(GalacticInformationDisplayTheme.BackgroundColorHex)
        )
            return nameof(FactionTheme.GalacticInformationDisplay) + "/" + fields[0].MemberName;
        ContentPackEditorField rectangle = fields.FirstOrDefault(field =>
            field.ContainerType == typeof(SourceRectLayout)
            && field.MemberName == nameof(SourceRectLayout.X)
        );
        if (rectangle != null && !layerCaptions.ContainsKey(rectangle.Container))
            return "Layout/" + rectangle.Container.Name.LocalName;
        if (
            fields[0].Record.Kind == "ContentPack"
            && fields[0].MemberName == nameof(SourcePointLayout.X)
        )
            return "Position/" + fields[0].Container.Name.LocalName;
        return string.Join(
            "/",
            GetInterfaceControlOwner(fields[0])
                .AncestorsAndSelf()
                .TakeWhile(element => element != fields[0].Record.Element)
                .Reverse()
                .Select(GetInterfacePathSegment)
        );
    }

    /// <summary>
    /// Identifies the authored key shared by the element picker and selection restoration.
    /// </summary>
    /// <param name="element">The owning theme element.</param>
    /// <returns>The key member, or null for an unkeyed element.</returns>
    private static string GetInterfaceKeyMember(XElement element) =>
        element?.Name.LocalName switch
        {
            nameof(MessageWindowIconTheme) => nameof(MessageWindowIconTheme.MessageType),
            nameof(GalacticInformationFilterTheme) => nameof(GalacticInformationFilterTheme.Mode),
            _ when element?.Element("Key") != null => "Key",
            _ when element?.Element("TypeID") != null => "TypeID",
            _ => null,
        };

    /// <summary>
    /// Keeps explicit choices distinct within one menu, including entries with duplicate keys.
    /// Only the authored identity can carry a selection across a document reload.
    /// </summary>
    /// <param name="element">An element on the path to the control.</param>
    /// <returns>The element's segment of the current menu path.</returns>
    private static string GetInterfacePathSegment(XElement element)
    {
        string name = element.Name.LocalName;
        if (name is nameof(AdvisorObjectiveTheme) or nameof(GalacticInformationCategoryTheme))
            return $"{name}[{element.ElementsBeforeSelf(element.Name).Count()}]";
        string member = GetInterfaceKeyMember(element);
        if (member == null || element.Element(member)?.Value is not string key)
            return name;
        int preceding = element
            .ElementsBeforeSelf(element.Name)
            .Count(sibling => (string)sibling.Element(member) == key);
        return preceding == 0 ? $"{name}[{key}]" : $"{name}[{key}][{preceding}]";
    }

    /// <summary>
    /// Groups image states together while keeping unrelated artwork independently selectable.
    /// </summary>
    /// <param name="field">The artwork setting.</param>
    /// <returns>The element identifying its control or standalone image.</returns>
    private static XElement GetInterfaceControlOwner(ContentPackEditorField field) =>
        field.MemberName
            is "ActiveImagePath"
                or "InactiveImagePath"
                or "DisabledImagePath"
                or "EmptyImagePath"
                or "UpImagePath"
                or "DownImagePath"
                or "NormalImagePath"
                or "HoverImagePath"
                or "PressedImagePath"
                or "ImagePath"
                or "SmallImagePath"
                or "LargeImagePath"
        || ContentEditorContentSections.IsPlanetaryResultPositionField(field)
            ? field.Container
            : field.XmlElement;

    /// <summary>
    /// Refreshes the canvas while keeping the selected property's controls and drafts intact.
    /// </summary>
    /// <param name="retainedKey">The control to keep selected while rebuilding the element list.</param>
    /// <param name="switchingPanel">Whether the author explicitly chose a different preview panel.</param>
    private void RefreshInterfacePreview(string retainedKey = null, bool switchingPanel = false)
    {
        ContentPackEditorRecord theme = GetInterfaceTheme();
        if ((theme == null && !IsPackInterface) || !interfaceWorkspace.gameObject.activeSelf)
            return;
        if (!interfaceCanvas.gameObject.activeSelf)
        {
            artworkWindowPreview.Clear();
            return;
        }
        ContentPackEditorField[] fields = interfaceElements
            .SelectMany(element => element)
            .ToArray();
        ContentPackEditorField selected = interfaceElements
            .ElementAtOrDefault(interfaceElementIndex)
            ?.FirstOrDefault();
        if (selected != null)
        {
            retainedKey ??= GetInterfaceElementKey(interfaceElements[interfaceElementIndex]);
            if (
                selected.Container != null && layerCaptions.ContainsKey(selected.Container)
                || retainedKey != GetInterfaceElementKey(interfaceElements[interfaceElementIndex])
                    && interfacePreviewContext != null
            )
                selected = interfacePreviewContext;
            else
                interfacePreviewContext = selected;
        }
        else if (retainedKey != null)
            selected = interfacePreviewContext;
        string category = selectedPage.InterfaceCategory;
        bool sector = interfaceWindowName == "SectorPreview";
        bool window = interfaceWindowName != "Artwork" && artworkWindowPreview.Supports(category);
        interfaceAssetPreview.gameObject.SetActive(!window && !sector);
        artworkSectorPreview.gameObject.SetActive(sector);
        if (sector)
        {
            artworkWindowPreview.Clear();
            artworkSectorPreview.transform.SetParent(interfaceCanvas, false);
            Rect area = interfaceCanvas.rect;
            float fitWidth = Mathf.Min(
                area.width - 8,
                (area.height - 8) * artworkSectorPreview.AspectRatio
            );
            int previewWidth = Mathf.Max(1, Mathf.RoundToInt(fitWidth));
            int previewHeight = Mathf.Max(
                1,
                Mathf.RoundToInt(fitWidth / artworkSectorPreview.AspectRatio)
            );
            UILayout.SetSourceRect(
                (RectTransform)artworkSectorPreview.transform,
                Mathf.RoundToInt((area.width - previewWidth) / 2),
                Mathf.RoundToInt((area.height - previewHeight) / 2),
                previewWidth,
                previewHeight
            );
            artworkSectorPreview.SelectOnSingleClick = true;
            artworkSectorPreview.SetWindowControlsVisible(true);
            artworkSectorPreview.ApplyWindowLayout(
                ReadManifestSetting<PlanetSectorWindowLayout>(
                    nameof(ContentPackDefinition.PlanetSectorWindowLayout)
                ),
                assets
            );
            ContentPackEditorRecord sample = GetInterfacePreviewSector(catalogs);
            if (sample != null)
                artworkSectorPreview.Render(
                    project,
                    sample,
                    assets,
                    theme == null
                        ? new FactionTheme()
                        : ContentEditorPresentation.GetFactionTheme(theme),
                    fields
                );
            BindSharedInterfaceControls();
            BindBuiltInButtonArtwork();
        }
        else if (window)
        {
            if (category == "Encyclopedia")
                artworkWindowPreview
                    .GetComponentsInChildren<EncyclopediaWindowView>(true)
                    .Single(view =>
                        view.name == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName
                    )
                    .ApplyLayout(ReadEncyclopediaLayout());
            artworkWindowPreview.transform.SetParent(interfaceCanvas, false);
            Rect area = interfaceCanvas.rect;
            UILayout.SetSourceRect(
                (RectTransform)artworkWindowPreview.transform,
                0,
                0,
                Mathf.FloorToInt(area.width),
                Mathf.FloorToInt(area.height)
            );
            artworkWindowPreview.AllowZoom = true;
            artworkWindowPreview.SelectOnSingleClick = true;
            if (
                category == ContentEditorArtworkWindowPreview.ConfirmationCategory
                && interfaceWindowName == "ConfirmationDialog"
            )
                RenderConfirmationPreview();
            else
                artworkWindowPreview.Render(
                    category,
                    project,
                    theme == null
                        ? new FactionTheme()
                        : ContentEditorPresentation.GetFactionTheme(theme),
                    assets,
                    theme?.GetFields() ?? Array.Empty<ContentPackEditorField>(),
                    fields,
                    theme,
                    (ContentEditorArtworkPreviewState)interfacePreviewState,
                    ReadPlanetWindowHeader(GetPlanetWindowHeaderElement()),
                    interfaceWindowName,
                    selected
                );
            BindInterfaceRegions();
            BindSharedInterfaceControls();
            BindBuiltInButtonArtwork();
            artworkWindowPreview.PlaceZoomControls(
                interfaceZoomTop,
                Mathf.FloorToInt(area.width),
                interfaceWorkspace
            );
        }
        if (sector || window)
        {
            ApplyInterfaceLayerOverrides(interfaceCanvas.gameObject, theme);
            Transform surface = sector
                ? artworkSectorPreview.transform
                : artworkWindowPreview.transform.Find(
                    ContentEditorArtworkWindowPreview.GetPreviewWindowName(interfaceWindowName)
                );
            BindRemainingInterfaceControls(
                surface,
                IsPackInterface ? GetInterfaceLayerManifest() : theme,
                retainedKey
            );
            int retained = Array.FindIndex(
                interfaceElements,
                element => GetInterfaceElementKey(element) == retainedKey
            );
            if (retained < 0 && retainedKey != null)
                retained = Array.FindIndex(
                    interfaceElements,
                    element =>
                        element.Any(field =>
                            field.Container != null
                            && layerCaptions.TryGetValue(field.Container, out var layer)
                            && layer.ID == retainedKey
                        )
                );
            if (retainedKey != null)
                interfaceElementIndex = retained;
        }
        // Distinct panels can have different controls. Only an explicit panel switch with
        // an active selection can choose a new default. A missing upload target stays empty.
        if (
            switchingPanel
            && retainedKey != null
            && interfaceElementIndex < 0
            && interfaceElements.Length > 0
        )
            interfaceElementIndex = 0;
        UpdateInterfaceElementOptions();
        ContentPackEditorField[] edited = interfaceElements.ElementAtOrDefault(
            interfaceElementIndex
        );
        interfaceGuides.interactable = edited != null;
        if (edited == null)
        {
            // Keep every available choice, but leave no image or drop target selected.
            artworkWindowPreview.Clear();
            artworkSectorPreview.Clear();
            interfaceAssetPreview.gameObject.SetActive(false);
            interfaceHint.text = EmptyInterfaceHint;
            return;
        }
        if (sector || window)
        {
            bool layoutSelected =
                window
                && interfaceRegions.Any(region =>
                    region.Fields.Any(field => edited.Any(candidate => SameField(field, candidate)))
                );
            foreach (
                var target in interfaceCanvas.GetComponentsInChildren<ContentEditorArtworkEditTarget>()
            )
            {
                target.SetGuidesVisible(interfaceGuides.isOn);
                target.SetEditorSelection(
                    (!layoutSelected || target.IsContentRegion)
                        && RepresentsInterfaceElement(target, edited)
                );
            }
        }
        else
        {
            artworkWindowPreview.Clear();
            Texture2D texture = edited[0].IsMedia ? ResolveArtworkTexture(edited[0]) : null;
            if (texture == null && edited.Any(field => GetButtonArtworkAddress(field) != null))
                texture = assets.GetTexture(GetInterfaceElementThumbnailAddress(edited));
            texture ??=
                (GetInterfaceSharedControl(edited)?.Image as RawImage)?.texture as Texture2D;
            interfaceAssetPreview.texture = texture;
            interfaceAssetPreview.enabled = texture != null;
            if (texture != null)
            {
                interfaceAssetPreview.GetComponent<AspectRatioFitter>().aspectRatio =
                    (float)texture.width / texture.height;
                float scale = Mathf.Min(
                    3,
                    (interfaceCanvas.rect.width - 32) / texture.width,
                    (interfaceCanvas.rect.height - 32) / texture.height
                );
                int imageWidth = Mathf.Max(1, Mathf.RoundToInt(texture.width * scale));
                int imageHeight = Mathf.Max(1, Mathf.RoundToInt(texture.height * scale));
                UILayout.SetSourceRect(
                    (RectTransform)interfaceAssetPreview.transform.parent,
                    Mathf.RoundToInt((interfaceCanvas.rect.width - imageWidth) / 2),
                    Mathf.RoundToInt((interfaceCanvas.rect.height - imageHeight) / 2),
                    imageWidth,
                    imageHeight
                );
            }
        }
        interfaceHint.text =
            sector || window ? "Drag a control to move it. Drag an edge or corner to resize."
            : theme == null ? "Select an element to edit shared artwork."
            : GetInterfaceScopeName(theme) + " artwork · choose an element to inspect.";
    }

    /// <summary>
    /// Shows the selected control's image states beside its preview.
    /// </summary>
    /// <param name="retainedKey">The element displayed before a workspace layout change.</param>
    private void RenderInterfaceProperties(string retainedKey = null)
    {
        ContentPackEditorField[] fields = interfaceElements.ElementAtOrDefault(
            interfaceElementIndex
        );
        bool keepRows =
            reflowingFields
            && fields != null
            && retainedKey != null
            && GetInterfaceElementKey(fields) == retainedKey;
        if (!keepRows)
            foreach (ContentEditorFieldView field in fieldViews)
                field.Clear();
        useSolidSectorColor?.gameObject.SetActive(false);
        foreach (ContentEditorColorPickerView picker in colorPickers)
            picker.gameObject.SetActive(false);
        foreach (TextMeshProUGUI label in groupLabels)
            label.gameObject.SetActive(false);
        foreach (RawImage image in articleImages)
            image.gameObject.SetActive(false);
        artworkFieldTops.Clear();
        float width = fieldScroll.ScrollArea.ViewportWidth;
        int y = 4,
            labelIndex = 0,
            fieldIndex = 0,
            imageIndex = 0;
        void Finish(int height)
        {
            if (keepRows)
                for (int index = fieldIndex; index < fieldViews.Count; index++)
                    fieldViews[index].Clear();
            fieldScroll.SetContentHeight(height, !reflowingFields);
            PresentationChanged?.Invoke();
        }

        if (fields == null)
        {
            y += PlaceLabel(EmptyInterfaceHint, labelIndex, 4, y, width - 8, false);
            Finish(y);
            return;
        }
        ContentPackEditorField element = fields[0];
        if (
            element.Container?.Name == nameof(FactionTheme.GalacticInformationDisplay)
            && element.MemberName == nameof(GalacticInformationDisplayTheme.BackgroundColorHex)
        )
        {
            ContentEditorColorPickerView picker = GetColorPicker(0);
            picker.Render(
                element,
                default,
                Color.black,
                default,
                (field, value) => SubmitField(field, new[] { value }),
                HandleFieldChanged
            );
            Finish(y + picker.SetLayout(4, y, width - 8) + 12);
            return;
        }
        bool planetaryPosition = ContentEditorContentSections.IsPlanetaryResultPositionField(
            element
        );
        bool shared = fields[0].Record.Kind == "ContentPack";
        InterfaceSharedControl sharedControl = GetInterfaceSharedControl(fields);
        bool background = GetInterfaceBackgroundID(fields[0]) != null;
        bool sharedPosition = sharedControl?.Placement != null;
        var selectedRegion = interfaceRegions.FirstOrDefault(region =>
            region.Fields.Any(field => fields.Any(candidate => SameField(field, candidate)))
        );
        ContentPackEditorField[] regionFields = selectedRegion.Fields;
        if (
            regionFields == null
            && fields.Any(field =>
                field.Container != null && layerCaptions.ContainsKey(field.Container)
            )
        )
            regionFields = fields
                .Where(field =>
                    field.Container != null && layerCaptions.ContainsKey(field.Container)
                )
                .ToArray();
        bool region = regionFields != null;
        bool statusWindow = selectedPage.InterfaceCategory == "Status window";
        ContentEditorArtworkEditTarget selectedTarget = artworkWindowPreview
            .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
            .Concat(artworkSectorPreview.GetComponentsInChildren<ContentEditorArtworkEditTarget>())
            .FirstOrDefault(target => RepresentsInterfaceElement(target, fields));
        var selectedTab = artworkWindowPreview.GetFinderTab(selectedTarget);
        if (statusWindow)
        {
            if (region)
                y += PlaceLabel("Position", labelIndex++, 4, y, width - 8, true);
        }
        else
        {
            y += PlaceLabel(
                region || planetaryPosition ? "Layout"
                    : shared ? "Shared by all factions"
                    : "Artwork",
                labelIndex++,
                4,
                y,
                width - 8,
                true
            );
            y += PlaceLabel(
                shared ? "Changes apply to all factions."
                    : selectedTarget is { IsLayerPlacement: true }
                    && selectedTarget.TryGetComponent(out InterfaceLayerBinding slot)
                    && IsReusedFinderSlot(slot)
                        ? "This layout applies to every control using this slot for "
                            + GetInterfaceScopeName(GetInterfaceTheme())
                            + "."
                    : fields.Any(field => GetButtonArtworkAddress(field) != null)
                        ? "Position applies to "
                            + GetInterfaceScopeName(GetInterfaceTheme())
                            + ". Artwork applies to all factions."
                    : selectedTab is { Shared: true }
                        ? "Changes apply to the "
                            + GetInterfaceScopeName(fields[0].Record)
                            + " tab and any tabs using its settings."
                    : IsFinderFactionTab(fields[0])
                    || selectedTab is { Button: nameof(FinderWindowTheme.SystemsButton) }
                        ? "Edits the "
                            + GetInterfaceScopeName(fields[0].Record)
                            + " tab wherever it appears."
                    : "Changes apply only to " + GetInterfaceScopeName(GetInterfaceTheme()) + ".",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
        }
        InterfaceLayerBinding layerTarget =
            (
                statusWindow && selectedRegion.Member == nameof(StatusWindowLayout.ImageArea)
                    ? selectedRegion.Control?.parent
                    : selectedRegion.Control
            )?.GetComponent<InterfaceLayerBinding>()
            ?? selectedTarget?.GetComponent<InterfaceLayerBinding>()
            ?? sharedControl?.Image?.GetComponent<InterfaceLayerBinding>();
        ContentPackEditorField drawOrder =
            layerTarget == null
                ? null
                : GetInterfaceLayerField(
                    shared ? element.Record : GetInterfaceTheme() ?? GetInterfaceLayerManifest(),
                    layerTarget
                );
        if (!statusWindow && drawOrder != null)
            y += PlaceField(drawOrder, fieldIndex++, 4, y, width - 8, 132) + 8;
        // Keep position and size on the same grid, including the help markers.
        void PlaceCoordinatePair(ContentPackEditorField first, ContentPackEditorField second)
        {
            const int labelWidth = 88;
            bool sideBySide = width >= 2 * (labelWidth + 72);
            float cellWidth = sideBySide ? width / 2 : width;
            int firstHeight = PlaceField(
                first,
                fieldIndex++,
                0,
                y,
                cellWidth,
                labelWidth,
                _inspectorRowHeight,
                compact: true
            );
            if (!sideBySide)
                y += firstHeight;
            int secondHeight = PlaceField(
                second,
                fieldIndex++,
                sideBySide ? cellWidth : 0,
                y,
                cellWidth,
                labelWidth,
                _inspectorRowHeight,
                compact: true
            );
            y += sideBySide ? Mathf.Max(firstHeight, secondHeight) : secondHeight;
        }

        if (region)
        {
            for (int i = 0; i + 1 < regionFields.Length; i += 2)
                PlaceCoordinatePair(regionFields[i], regionFields[i + 1]);
        }
        else if (sharedPosition || planetaryPosition || selectedTarget?.Placements.Count == 1)
        {
            ContentEditorArtworkPlacement placement =
                sharedPosition ? sharedControl.Placement
                : planetaryPosition
                    ? ContentEditorArtworkPlacement.CreateRectangle(
                        element.Record,
                        element.Container.Parent,
                        element.Container.Name.LocalName,
                        default
                    )
                : selectedTarget.Placements[0];
            y += PlaceLabel("Position", labelIndex++, 4, y, width - 8, true);
            foreach (var pair in new[] { placement, placement.Size })
            {
                if (pair == null)
                    continue;
                PlaceCoordinatePair(pair.XField, pair.YField);
            }
        }
        else if (!statusWindow && !background && selectedTarget?.CanMove == false)
            y += PlaceLabel(
                interfaceRegions.Length > 0
                    ? "Choose a layout region to move or resize content."
                    : "Position is fixed for this control.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
        if (statusWindow && drawOrder != null)
            y += PlaceField(drawOrder, fieldIndex++, 4, y, width - 8, 132) + 8;
        if (region)
            y += PlaceLabel(
                regionFields.Length == 4
                    ? "Drag the outline to resize. Hold Shift to keep proportions."
                    : "Drag the image to move it.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
        bool sectorColor = IsSectorBackgroundColor(element);
        if (
            (shared || region || planetaryPosition)
            && !sectorColor
            && !fields.Any(field => field.IsMedia)
        )
        {
            Finish(y + 8);
            return;
        }
        if (region && !statusWindow)
            y += PlaceLabel("Artwork", labelIndex++, 4, y, width - 8, true);
        if (sectorColor)
        {
            ContentEditorColorPickerView picker = GetColorPicker(0);
            picker.Render(
                element,
                default,
                artworkSectorPreview.DefaultBackgroundColor,
                default,
                (field, value) => SubmitField(field, new[] { value }),
                HandleFieldChanged
            );
            y += picker.SetLayout(4, y, width - 8) + 12;
            PlaceSectorBackgroundColorAction(element, y, width);
            Finish(y + 48);
            return;
        }
        IReadOnlyList<ContentPackEditorField> rendered = artworkSectorPreview
            .gameObject
            .activeInHierarchy
            ? artworkSectorPreview.RenderedFields
            : artworkWindowPreview.RenderedFields;
        if (
            (
                artworkWindowPreview.gameObject.activeSelf
                || artworkSectorPreview.gameObject.activeInHierarchy
            )
            && sharedControl == null
            && !(statusWindow && region)
            && !buttonArtworkControls.Any(control =>
                control.Element[0] == fields[0]
                && control.Images.Any(image => image.gameObject.activeInHierarchy)
            )
            && !fields.Any(field => rendered.Any(candidate => SameField(field, candidate)))
        )
            y += PlaceLabel(
                "Not visible in this window state. Its artwork is still editable below.",
                labelIndex++,
                4,
                y,
                width - 8,
                false
            );
        foreach (ContentPackEditorField field in fields.Where(field => field.IsMedia))
        {
            artworkFieldTops[field.XmlElement] = y;
            y += PlaceLabel(field.Caption, labelIndex++, 4, y, width - 8, false);
            string stockAddress = GetButtonArtworkAddress(field);
            Texture2D texture =
                ResolveArtworkTexture(field)
                ?? (stockAddress == null ? null : assets.GetTexture(stockAddress));
            if (
                texture == null
                && (sharedControl?.Image ?? (statusWindow ? selectedRegion.Artwork : null))
                    is RawImage sharedImage
            )
            {
                texture = field.MemberName switch
                {
                    _ when statusWindow => ResolveDefaultStatusButtonArtwork(
                        sharedImage.GetComponentInParent<StatusWindowView>(),
                        selectedRegion.Member == nameof(StatusWindowLayout.InfoButtonArea),
                        field.MemberName
                    ),
                    var member
                        when member == nameof(WindowButtonImageTheme.DownImagePath)
                            || member.EndsWith("PressedImagePath", StringComparison.Ordinal) =>
                        sharedImage.GetComponent<RawImagePressVisual>()?.PressedTexture
                            as Texture2D,
                    _ => sharedImage.texture as Texture2D,
                };
            }
            if (texture != null)
            {
                float scale = Mathf.Min(80f / texture.width, 64f / texture.height);
                PlaceArtworkCompositionLayer(
                    field.Caption,
                    texture,
                    default,
                    true,
                    4,
                    y,
                    Mathf.Max(1, Mathf.RoundToInt(texture.width * scale)),
                    Mathf.Max(1, Mathf.RoundToInt(texture.height * scale)),
                    ref imageIndex
                );
            }
            else
                PlaceLabel(background ? "Default" : "No image", labelIndex++, 4, y + 12, 80, false);
            int index = fieldIndex++;
            int fieldHeight = PlaceField(field, index, 92, y, Mathf.Max(1, width - 96), 0);
            if (
                (shared || statusWindow && region || stockAddress != null)
                && texture != null
                && string.IsNullOrWhiteSpace(field.Value)
            )
            {
                if (stockAddress == null)
                    assets.TryGetTextureAddress(texture, out stockAddress);
                fieldViews[index].ShowBuiltInArtwork("Default artwork", stockAddress);
            }
            y += Mathf.Max(72, fieldHeight) + 12;
        }
        Finish(y + 8);
    }

    /// <summary>
    /// Resolves a Status button's default thumbnail independently of the current preview state.
    /// </summary>
    /// <param name="status">The rendered Status window.</param>
    /// <param name="info">Whether the field belongs to its Info button.</param>
    /// <param name="member">The button artwork field.</param>
    /// <returns>The texture assigned to that state by default.</returns>
    private static Texture2D ResolveDefaultStatusButtonArtwork(
        StatusWindowView status,
        bool info,
        string member
    )
    {
        var artwork = status.GetDefaultButtonArtwork(info);
        return member switch
        {
            nameof(WindowButtonImageTheme.DownImagePath) => artwork.Pressed,
            nameof(WindowButtonImageTheme.DisabledImagePath) => artwork.Disabled,
            _ => artwork.Normal,
        };
    }

    /// <summary>
    /// Supplies the standard image fields for a Status button, attaching its settings on edit.
    /// </summary>
    /// <param name="theme">The faction theme that owns the button.</param>
    /// <param name="status">The Status window's settings.</param>
    /// <param name="attachStatus">Attaches the Status settings on the first edit.</param>
    /// <param name="info">Whether to edit the Info button and its disabled image.</param>
    /// <returns>The editable normal, pressed and applicable disabled artwork.</returns>
    private static IEnumerable<ContentPackEditorField> GetStatusButtonArtwork(
        ContentPackEditorRecord theme,
        XElement status,
        Action attachStatus,
        bool info
    )
    {
        string member = info
            ? nameof(StatusWindowTheme.InfoButton)
            : nameof(StatusWindowTheme.CloseButton);
        XElement button = status.Element(member) ?? new XElement(member);
        Action attach = () =>
        {
            attachStatus();
            if (button.Parent == null)
                status.Add(button);
        };
        yield return ContentPackEditorField.CreateOptional(
            theme,
            button,
            nameof(WindowButtonImageTheme.UpImagePath),
            typeof(string),
            "Normal image",
            attach,
            typeof(WindowButtonImageTheme)
        );
        yield return ContentPackEditorField.CreateOptional(
            theme,
            button,
            nameof(WindowButtonImageTheme.DownImagePath),
            typeof(string),
            "Pressed image",
            attach,
            typeof(WindowButtonImageTheme)
        );
        if (info)
            yield return ContentPackEditorField.CreateOptional(
                theme,
                button,
                nameof(WindowButtonImageTheme.DisabledImagePath),
                typeof(string),
                "Disabled image",
                attach,
                typeof(WindowButtonImageTheme)
            );
    }

    /// <summary>
    /// Matches a rendered control to the element supplying its artwork or placement.
    /// </summary>
    /// <param name="target">The rendered control.</param>
    /// <param name="fields">The fields listed for the selected element.</param>
    /// <returns>Whether the rendered control uses any of the selected fields.</returns>
    private static bool RepresentsInterfaceElement(
        ContentEditorArtworkEditTarget target,
        IReadOnlyList<ContentPackEditorField> fields
    ) =>
        target.Fields.Any(field => fields.Any(candidate => SameField(candidate, field)))
        || target.Placements.Any(placement =>
            fields.Any(field =>
                SameField(field, placement.XField) || SameField(field, placement.YField)
            )
        );

    /// <summary>
    /// Selects a control without moving the preview out of view.
    /// </summary>
    /// <param name="field">The image clicked in the canvas.</param>
    /// <returns>Whether the current interface owns this control.</returns>
    private bool SelectInterfaceArtwork(ContentPackEditorField field)
    {
        int index = Array.FindIndex(
            interfaceElements,
            fields => fields.Any(candidate => SameField(candidate, field))
        );
        if (index < 0)
            return false;
        SelectInterfaceElement(index);
        return true;
    }

    /// <summary>
    /// Accepts current values before selecting another control.
    /// </summary>
    /// <param name="index">The control in the element picker.</param>
    private void SelectInterfaceElement(int index)
    {
        if (index < 0 || index >= interfaceElements.Length || !Commit())
        {
            interfaceElementSelector.SetValueWithoutNotify(interfaceElementIndex);
            return;
        }
        interfaceElementIndex = index;
        var region = interfaceRegions.FirstOrDefault(region =>
            region.Fields.Any(field =>
                interfaceElements[index].Any(candidate => SameField(field, candidate))
            )
        );
        string nextPanel = region.Member switch
        {
            nameof(MessagesWindowLayout.MissionChoiceTextArea)
            or nameof(MessagesWindowLayout.ContinueButtonArea)
            or nameof(MessagesWindowLayout.AbortButtonArea)
                when region.Window == ContentEditorArtworkWindowPreview.MessagesWindowName =>
                ContentEditorArtworkWindowPreview.MissionResponsePanelName,
            _ when region.Window == ContentEditorArtworkWindowPreview.MessagesWindowName
                    && (
                        region.Member == nameof(MessagesWindowLayout.TextArea)
                        || interfaceWindowName
                            == ContentEditorArtworkWindowPreview.MessagesIndexPanelName
                    ) => region.Window,
            _ when region.Window != null
                    && ContentEditorArtworkWindowPreview.GetPreviewWindowName(interfaceWindowName)
                        != region.Window => GetInterfacePanels()
                .First(panel =>
                    ContentEditorArtworkWindowPreview.GetPreviewWindowName(panel) == region.Window
                ),
            _ => interfaceWindowName,
        };
        if (
            buttonArtworkControls.Find(control =>
                control.Element[0] == interfaceElements[index][0]
            ) is
            { } button
        )
            nextPanel = GetBuiltInButtonPanel(button.Button, nextPanel);
        if (selectedPage.InterfaceCategory == ContentEditorContentSections.MissionCreateCategory)
            nextPanel = GetMissionCreatePanel(
                interfaceElements[index],
                region.Control,
                region.Member,
                nextPanel
            );
        if (
            selectedPage.InterfaceCategory == ContentEditorContentSections.CombatResultsCategory
            && interfaceElements[index][0].IsMedia
            && !artworkWindowPreview
                .GetComponentsInChildren<ContentEditorArtworkEditTarget>()
                .Any(target => RepresentsInterfaceElement(target, interfaceElements[index]))
        )
            nextPanel = ContentEditorContentSections.CombatResultsCategory;
        if (
            selectedPage.InterfaceCategory == "Advisor"
            && interfaceElements[index][0].ContainerType == typeof(AdvisorObjectiveTheme)
        )
            nextPanel = ContentEditorArtworkWindowPreview.AdvisorObjectivesPanel;
        if (nextPanel != interfaceWindowName)
        {
            interfaceWindowName = nextPanel;
            interfaceWindowSelector.SetValueWithoutNotify(
                GetInterfacePanels().ToList().IndexOf(interfaceWindowName)
            );
            interfaceWindowSelector.RefreshShownValue();
        }
        if (interfaceElements[index][0].Record.Kind == "ContentPack")
        {
            string background = GetInterfaceBackgroundID(interfaceElements[index][0]);
            if (background != null && GetInterfacePanels().Contains(background))
                interfaceWindowName = background;
            else if (
                background == null
                && !layerCaptions.ContainsKey(interfaceElements[index][0].Container)
                && selectedPage.InterfaceCategory == "Encyclopedia"
            )
                interfaceWindowName =
                    ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName;
            interfaceWindowSelector.SetValueWithoutNotify(
                GetInterfacePanels().ToList().IndexOf(interfaceWindowName)
            );
            interfaceWindowSelector.RefreshShownValue();
        }
        if (!HasRoomForInterfaceColumns)
        {
            interfacePropertiesOnly = true;
            RenderFields(true);
            return;
        }
        interfaceElementSelector.SetValueWithoutNotify(index);
        interfaceElementSelector.RefreshShownValue();
        RefreshInterfacePreview();
        RenderInterfaceProperties();
        interfaceElementSelector.LoadSelectedImage();
    }

    /// <summary>
    /// Opens the mission pane containing the selected control, including pooled row templates.
    /// </summary>
    /// <param name="fields">The selected element's settings.</param>
    /// <param name="control">The control for a named layout region, when present.</param>
    /// <param name="member">The named layout member.</param>
    /// <param name="panel">The current preview panel.</param>
    /// <returns>The panel displaying the selection.</returns>
    private string GetMissionCreatePanel(
        ContentPackEditorField[] fields,
        RectTransform control,
        string member,
        string panel
    )
    {
        if (member == nameof(MissionCreateWindowLayout.PersonnelTabArea))
            return ContentEditorArtworkWindowPreview.MissionParticipantsPanel;
        if (
            member == nameof(MissionCreateWindowLayout.MissionTabArea)
            || fields.Any(field => field.ContainerType == typeof(StrategyCheckboxTheme))
        )
            return ContentEditorArtworkWindowPreview.MissionCreateWindowName;
        var window = artworkWindowPreview.GetComponentInChildren<MissionCreateWindowView>(true);
        if (
            fields[0].Container != null
            && layerCaptions.TryGetValue(fields[0].Container, out var layer)
        )
            control = (RectTransform)
                window
                    .GetComponentsInChildren<InterfaceLayerBinding>(true)
                    .FirstOrDefault(binding => binding.ID == layer.ID)
                    ?.transform;
        control ??= GetInterfaceSharedControl(fields)?.Image?.rectTransform;
        if (control == null)
            return panel;
        return window.GetControlPane(control) switch
        {
            (_, true) => ContentEditorArtworkWindowPreview.MissionChoicesPanel,
            (MissionCreateWindowTab.Mission, _) =>
                ContentEditorArtworkWindowPreview.MissionCreateWindowName,
            (MissionCreateWindowTab.Personnel, _) =>
                ContentEditorArtworkWindowPreview.MissionParticipantsPanel,
            _ => panel,
        };
    }

    /// <summary>
    /// Switches the displayed panel while retaining the fixed workspace.
    /// </summary>
    /// <param name="index">The selected window panel.</param>
    private void SelectInterfacePanel(int index)
    {
        IReadOnlyList<string> panels = GetInterfacePanels();
        if (index >= 0 && index < panels.Count && Commit())
        {
            interfacePropertiesOnly = false;
            RenderFields(true, panels[index]);
        }
    }

    /// <summary>
    /// Changes the visible control state without duplicating the window preview.
    /// </summary>
    /// <param name="index">Normal or disabled.</param>
    private void SelectInterfaceState(int index)
    {
        if (!Commit())
        {
            interfaceStateSelector.SetValueWithoutNotify(interfacePreviewState);
            return;
        }
        interfacePreviewState = index;
        if (!HasRoomForInterfaceColumns)
        {
            interfacePropertiesOnly = false;
            RenderFields(true);
            return;
        }
        RefreshInterfacePreview();
        RenderInterfaceProperties();
    }

    /// <summary>
    /// Remembers the theme requested by a faction shortcut before opening its interface page.
    /// </summary>
    /// <param name="themeKey">The theme record owning the faction's settings.</param>
    /// <param name="selectFactionArtwork">Whether the page was opened from the faction's artwork shortcut.</param>
    public void SetInterfaceScope(string themeKey, bool selectFactionArtwork = false)
    {
        interfaceThemeKey = themeKey;
        preferFactionElement = selectFactionArtwork;
    }

    /// <summary>
    /// Finds the shared control owning the selected element's settings.
    /// </summary>
    /// <param name="fields">The element's authored fields.</param>
    /// <returns>The matching control or null.</returns>
    private InterfaceSharedControl GetInterfaceSharedControl(ContentPackEditorField[] fields) =>
        interfaceSharedControls.FirstOrDefault(control =>
            fields.Any(field => SameField(field, control.Fields[0]))
        );

    /// <summary>
    /// Projects the shared controls of the selected window into the normal element picker.
    /// </summary>
    /// <param name="category">The window being edited.</param>
    private void PrepareSharedInterfaceControls(string category)
    {
        List<InterfaceSharedControl> controls = new();
        XElement manifest = selectedRecord.Element;
        if (category == ContentEditorContentSections.PlanetSectorCategory)
        {
            const string member = nameof(ContentPackDefinition.PlanetSectorWindowLayout);
            XElement layout = manifest.Element(member) ?? new XElement(member);
            controls.Add(
                new(
                    "Background image",
                    artworkSectorPreview.BackgroundArtwork,
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            layout,
                            nameof(PlanetSectorWindowLayout.BackgroundImagePath),
                            typeof(string),
                            "Background image"
                        ),
                    }
                )
            );
            controls.Add(
                new(
                    "Background color",
                    null,
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            layout,
                            nameof(PlanetSectorWindowLayout.BackgroundColorHex),
                            typeof(string),
                            "Background color"
                        ),
                    }
                )
            );
            foreach (RawImagePressVisual button in artworkSectorPreview.GetWindowControls())
            {
                bool swap = button.name == "SwapButtonImage";
                controls.Add(
                    CreateSharedControl(
                        layout,
                        button.GetComponent<RawImage>(),
                        swap ? "Swap" : "Close",
                        swap
                            ? nameof(PlanetSectorWindowLayout.SwapButton)
                            : nameof(PlanetSectorWindowLayout.CloseButton),
                        normal: swap ? nameof(PlanetSectorWindowLayout.SwapButtonImagePath) : null,
                        pressed: swap
                            ? nameof(PlanetSectorWindowLayout.SwapButtonPressedImagePath)
                            : null
                    )
                );
            }
        }
        else if (
            category == ContentEditorArtworkWindowPreview.ConfirmationCategory
            && interfaceWindowName != "ConfirmDialogWindow"
        )
        {
            const string member = nameof(ContentPackDefinition.ConfirmationWindowArtwork);
            XElement layout = manifest.Element(member) ?? new XElement(member);
            RectTransform window = (RectTransform)
                artworkWindowPreview.transform.Find("ConfirmationDialog");
            ConfirmationDialogView dialog = window.GetComponent<ConfirmationDialogView>();
            RenderConfirmationPreview();
            controls.Add(
                new(
                    "Background image",
                    dialog.BackgroundArtwork,
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            layout,
                            nameof(ConfirmationWindowArtwork.BackgroundImagePath),
                            typeof(string),
                            "Background image"
                        ),
                    }
                )
            );
            RawImage yes = dialog.YesArtwork.GetComponent<RawImage>();
            RawImage no = dialog.NoArtwork.GetComponent<RawImage>();
            controls.Add(
                CreateSharedControl(
                    layout,
                    yes,
                    "Yes",
                    nameof(ConfirmationWindowArtwork.YesPosition),
                    UILayout.GetSourceRect(yes.rectTransform).position,
                    nameof(ConfirmationWindowArtwork.YesImagePath),
                    nameof(ConfirmationWindowArtwork.YesPressedImagePath)
                )
            );
            controls.Add(
                CreateSharedControl(
                    layout,
                    no,
                    "No",
                    nameof(ConfirmationWindowArtwork.NoPosition),
                    UILayout.GetSourceRect(no.rectTransform).position,
                    nameof(ConfirmationWindowArtwork.NoImagePath),
                    nameof(ConfirmationWindowArtwork.NoPressedImagePath)
                )
            );
        }
        else if (category == "Encyclopedia")
        {
            const string member = nameof(ContentPackDefinition.EncyclopediaWindowLayout);
            XElement layout = manifest.Element(member) ?? new XElement(member);
            EncyclopediaWindowView window = artworkWindowPreview
                .GetComponentsInChildren<EncyclopediaWindowView>(true)
                .Single(view =>
                    view.name == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName
                );
            window.ApplyLayout(ReadEncyclopediaLayout());
            EncyclopediaDetailPanelView detail =
                window.GetComponentInChildren<EncyclopediaDetailPanelView>(true);
            controls.Add(
                CreateSharedControl(
                    layout,
                    detail.PreviousButtonImage,
                    "Previous button",
                    nameof(EncyclopediaWindowLayout.PreviousButton),
                    UILayout.GetSourceRect(detail.PreviousButtonImage.rectTransform).position
                )
            );
            controls.Add(
                CreateSharedControl(
                    layout,
                    detail.NextButtonImage,
                    "Next button",
                    nameof(EncyclopediaWindowLayout.NextButton),
                    UILayout.GetSourceRect(detail.NextButtonImage.rectTransform).position
                )
            );
        }
        else if (
            category
            is ContentEditorArtworkWindowPreview.PlanetHeaderCategory
                or "Fleet window"
                or "Defense window"
                or "Missions"
                or ContentEditorContentSections.FacilitiesCategory
        )
        {
            XElement layout =
                GetPlanetWindowHeaderElement()
                ?? new XElement(nameof(ContentPackDefinition.PlanetWindowHeaderLayout));
            foreach (string windowName in artworkWindowPreview.GetWindowNames(category))
            {
                PlanetWindowHeader header = artworkWindowPreview
                    .transform.Find(windowName)
                    ?.GetComponent<PlanetWindowHeader>();
                if (header == null)
                    continue;
                header.Apply(ReadPlanetWindowHeader(layout), assets);
                controls.Add(
                    CreateSharedControl(
                        layout,
                        header.Title,
                        "Title bar",
                        nameof(PlanetWindowHeaderLayout.TitleOffset)
                    )
                );
                controls.Add(
                    CreateSharedControl(
                        layout,
                        header.Caption,
                        "Window caption",
                        nameof(PlanetWindowHeaderLayout.CaptionOffset)
                    )
                );
                controls.Add(
                    CreateSharedControl(
                        layout,
                        header.OpenSector.GetComponent<RawImage>(),
                        "Open sector",
                        nameof(PlanetWindowHeaderLayout.OpenSectorOffset),
                        normal: nameof(PlanetWindowHeaderLayout.OpenSectorImagePath),
                        pressed: nameof(PlanetWindowHeaderLayout.OpenSectorPressedImagePath)
                    )
                );
                controls.Add(
                    CreateSharedControl(
                        layout,
                        header.Minimize.GetComponent<RawImage>(),
                        "Minimize",
                        nameof(PlanetWindowHeaderLayout.MinimizeOffset),
                        normal: nameof(PlanetWindowHeaderLayout.MinimizeImagePath),
                        pressed: nameof(PlanetWindowHeaderLayout.MinimizePressedImagePath)
                    )
                );
                controls.Add(
                    CreateSharedControl(
                        layout,
                        header.Close.GetComponent<RawImage>(),
                        "Close",
                        nameof(PlanetWindowHeaderLayout.CloseOffset),
                        normal: nameof(PlanetWindowHeaderLayout.CloseImagePath),
                        pressed: nameof(PlanetWindowHeaderLayout.ClosePressedImagePath)
                    )
                );
            }
        }
        interfaceSharedControls = controls.ToArray();
    }

    /// <summary>
    /// Builds a shared element from its authored placement and optional button states.
    /// </summary>
    /// <param name="layout">The manifest element owning the settings.</param>
    /// <param name="image">The rendered gameplay graphic.</param>
    /// <param name="caption">The element's display name.</param>
    /// <param name="member">The shared placement member.</param>
    /// <param name="origin">The default source coordinates for absolute placements.</param>
    /// <param name="normal">The normal image member, when editable.</param>
    /// <param name="pressed">The pressed image member, when editable.</param>
    /// <returns>The control used by the picker and the canvas.</returns>
    private InterfaceSharedControl CreateSharedControl(
        XElement layout,
        Graphic image,
        string caption,
        string member,
        Vector2Int origin = default,
        string normal = null,
        string pressed = null
    )
    {
        ContentEditorArtworkPlacement placement = CreateWindowControlPlacement(
            layout,
            member,
            origin,
            Vector2Int.RoundToInt(image.rectTransform.rect.size)
        );
        ContentPackEditorField[] fields = { placement.XField, placement.YField };
        if (normal != null)
        {
            fields = fields
                .Concat(
                    new[]
                    {
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            layout,
                            normal,
                            typeof(string),
                            caption + " artwork"
                        ),
                        ContentPackEditorField.CreateOptional(
                            selectedRecord,
                            layout,
                            pressed,
                            typeof(string),
                            caption + " pressed artwork"
                        ),
                    }
                )
                .ToArray();
        }
        return new(caption, image, fields, placement);
    }

    /// <summary>
    /// Connects the visible shared graphics to their inspector fields after gameplay rendering.
    /// </summary>
    private void BindSharedInterfaceControls()
    {
        var backgroundImages = artworkWindowPreview
            .GetComponentsInChildren<ContentTextureBinding>()
            .Where(binding => !string.IsNullOrEmpty(binding.WindowBackgroundID))
            .ToLookup(
                binding => binding.WindowBackgroundID,
                binding => binding.GetComponent<RawImage>()
            );
        foreach (InterfaceSharedControl control in interfaceSharedControls)
        {
            string backgroundID = GetInterfaceBackgroundID(control.Fields[0]);
            if (backgroundID != null)
            {
                foreach (RawImage image in backgroundImages[backgroundID])
                    BindSharedInterfaceControl(control, image);
            }
            else
                BindSharedInterfaceControl(control, control.Image);
        }
    }

    /// <summary>
    /// Attaches a shared setting to its currently rendered graphic.
    /// </summary>
    /// <param name="control">The artwork and position settings shared by the graphic.</param>
    /// <param name="graphic">The current gameplay graphic using those settings.</param>
    private void BindSharedInterfaceControl(InterfaceSharedControl control, Graphic graphic)
    {
        if (graphic?.gameObject.activeInHierarchy != true)
            return;
        ContentPackEditorField normal =
            control.Fields.FirstOrDefault(field => field.IsMedia) ?? control.Fields[0];
        ContentPackEditorField pressed = control.Fields.LastOrDefault(field => field.IsMedia);
        var placements = control.Placement is { } placement ? new[] { placement } : null;
        if (graphic is RawImage image)
            artworkWindowPreview.BindArtwork(
                image,
                normal,
                pressed,
                assets,
                image.GetComponent<RawImagePressVisual>()?.PressedTexture,
                placements
            );
        else
        {
            ContentEditorArtworkEditTarget target =
                graphic.GetComponent<ContentEditorArtworkEditTarget>()
                ?? graphic.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
            target.Bind(normal, normal, OpenWindowArtwork, default, default, null, placements);
        }
    }

    /// <summary>
    /// Reads a pack-wide interface property from the current working manifest.
    /// </summary>
    /// <typeparam name="T">The property's serialized type.</typeparam>
    /// <param name="member">The manifest property name.</param>
    /// <returns>The current authored value, or null for a built-in layout.</returns>
    private T ReadManifestSetting<T>(string member)
        where T : class
    {
        XElement element = selectedRecord.Element.Element(member);
        return element == null
            ? null
            : ContentDefinitionSerializer.DeserializeText<T>(
                new XElement(typeof(T).Name, element.Attributes(), element.Nodes()).ToString(
                    SaveOptions.DisableFormatting
                )
            );
    }

    /// <summary>
    /// Renders the real confirmation dialog from the current working values.
    /// </summary>
    private void RenderConfirmationPreview() =>
        artworkWindowPreview.RenderConfirmation(
            assets,
            ReadManifestSetting<ConfirmationWindowArtwork>(
                nameof(ContentPackDefinition.ConfirmationWindowArtwork)
            ),
            ReadManifestSetting<SourceRectLayout>(
                nameof(ContentPackDefinition.ConfirmationMessageArea)
            )
        );

    /// <summary>
    /// Identifies the shared solid background color for the planet sector.
    /// </summary>
    /// <param name="field">The layout field being displayed.</param>
    /// <returns>Whether the element needs a swatch instead of an artwork thumbnail.</returns>
    private static bool IsSectorBackgroundColor(ContentPackEditorField field) =>
        field.Container?.Name == nameof(ContentPackDefinition.PlanetSectorWindowLayout)
        && field.MemberName == nameof(PlanetSectorWindowLayout.BackgroundColorHex);

    /// <summary>
    /// Resolves the sector's configured solid background for the option swatch.
    /// </summary>
    /// <returns>The effective background color as an opaque swatch.</returns>
    private Color GetSectorBackgroundColor()
    {
        string value = (string)
            GetPlanetSectorWindowLayout()
                ?.Element(nameof(PlanetSectorWindowLayout.BackgroundColorHex));
        Color color = ColorUtility.TryParseHtmlString(
            "#" + value?.Trim().TrimStart('#'),
            out Color configured
        )
            ? configured
            : artworkSectorPreview.DefaultBackgroundColor;
        color.a = 1f;
        return color;
    }

    /// <summary>
    /// Offers the existing solid-color switch when a sector background image takes precedence.
    /// </summary>
    /// <param name="color">The selected background color field.</param>
    /// <param name="top">The space beneath the color picker.</param>
    /// <param name="width">The available inspector width.</param>
    private void PlaceSectorBackgroundColorAction(
        ContentPackEditorField color,
        int top,
        float width
    )
    {
        var image = interfaceSharedControls
            .SelectMany(control => control.Fields)
            .First(field =>
                field.Container == color.Container
                && field.MemberName == nameof(PlanetSectorWindowLayout.BackgroundImagePath)
            );
        if (string.IsNullOrWhiteSpace(image.Value))
            return;
        useSolidSectorColor ??= Instantiate(setupUnitsTemplate, fieldScroll.ScrollArea.ContentRoot);
        useSolidSectorColor.onClick.RemoveAllListeners();
        useSolidSectorColor.onClick.AddListener(() =>
        {
            if (Commit())
                ClearFieldsRequested?.Invoke(new[] { image });
        });
        useSolidSectorColor.GetComponentInChildren<TMP_Text>().text = "Use solid color";
        UILayout.SetSourceRect(
            (RectTransform)useSolidSectorColor.transform,
            4,
            top,
            Mathf.Min(152, Mathf.FloorToInt(width - 8)),
            32
        );
        useSolidSectorColor.gameObject.SetActive(true);
    }

    /// <summary>
    /// Reads the working pack's shared Encyclopedia positions for the gameplay preview.
    /// </summary>
    /// <returns>The optional shared navigation layout.</returns>
    private EncyclopediaWindowLayout ReadEncyclopediaLayout()
    {
        XElement layout = selectedRecord.Element.Element(
            nameof(ContentPackDefinition.EncyclopediaWindowLayout)
        );
        return layout == null
            ? null
            : ContentDefinitionSerializer.DeserializeText<EncyclopediaWindowLayout>(
                layout.ToString(SaveOptions.DisableFormatting)
            );
    }

    /// <summary>
    /// Chooses a populated authored sector for composed interface examples.
    /// </summary>
    /// <param name="catalogs">The working pack's catalogs.</param>
    /// <returns>A representative sector, or null when none can be displayed.</returns>
    private static ContentPackEditorRecord GetInterfacePreviewSector(
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    ) =>
        catalogs
            .Where(catalog => catalog.IsMap)
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "PlanetSector" && record.Planets.Count > 0)
            .Where(record =>
                record.Planets.All(planet =>
                    planet
                        .Element.Element("PlanetIconPath")
                        ?.Value.Contains("asteroid", StringComparison.OrdinalIgnoreCase) != true
                )
            )
            .OrderBy(record => record.Planets.Count < 3)
            .ThenBy(record => record.Planets.Count)
            .ThenBy(record => record.Name, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// Finds the theme currently being edited without using its image addresses to infer ownership.
    /// </summary>
    /// <returns>The selected theme or the page's first available theme.</returns>
    private ContentPackEditorRecord GetInterfaceTheme() =>
        selectedPage?.InterfaceCategory != null
        || selectedPage?.IsAudio == true
        || selectedPage?.Key == ContentEditorContentSections.MapMarkersPageKey
            ? GetInterfaceThemes().FirstOrDefault(record => record.Key == interfaceThemeKey)
                ?? GetInterfaceThemes().FirstOrDefault()
            : selectedPage?.RelatedRecords.FirstOrDefault(record =>
                record.Kind == nameof(FactionTheme)
            );

    /// <summary>
    /// Limits faction choices to themes that the selected window consumes.
    /// </summary>
    /// <returns>The available themes in their authored order.</returns>
    private IEnumerable<ContentPackEditorRecord> GetInterfaceThemes() =>
        selectedPage.RelatedRecords.Where(record =>
            selectedPage.IsAudio
                ? selectedPage.Fields.Any(field =>
                    field.Record == record && ContentEditorAudioCatalog.Section(field) == section
                )
                : selectedPage.InterfaceCategory
                    is not (
                        "Missions"
                        or ContentEditorContentSections.MissionCreateCategory
                        or "Messages"
                        or "Advisor"
                        or "Encyclopedia"
                        or ContentEditorContentSections.FinderCategory
                        or ContentEditorContentSections.GalacticInformationDisplayCategory
                        or "Strategy view"
                    )
                    || !FactionThemes.IsNeutral(record.Element.Element("FactionInstanceID")?.Value)
        );

    /// <summary>
    /// Binds named gameplay regions to optional layout fields on the selected faction theme.
    /// </summary>
    /// <param name="category">The selected interface category.</param>
    /// <param name="theme">The theme owning the window settings.</param>
    private void PrepareInterfaceRegions(string category, ContentPackEditorRecord theme)
    {
        interfaceRegions = Array.Empty<(
            string,
            string,
            Graphic,
            RectTransform,
            ContentPackEditorField[]
        )>();
        if (
            category == ContentEditorArtworkWindowPreview.ConfirmationCategory
            && interfaceWindowName != "ConfirmDialogWindow"
        )
        {
            ConfirmationDialogView dialog =
                artworkWindowPreview.GetComponentInChildren<ConfirmationDialogView>(true);
            string member = nameof(ContentPackDefinition.ConfirmationMessageArea);
            interfaceRegions = new[]
            {
                (
                    dialog.name,
                    member,
                    (Graphic)dialog.MessageAreaTransform.GetComponent<TMP_Text>(),
                    dialog.MessageAreaTransform,
                    ContentEditorArtworkPlacement.CreateRectangleFields(
                        selectedRecord,
                        selectedRecord.Element,
                        member,
                        dialog.AuthoredMessageArea
                    )
                ),
            };
            return;
        }
        (string Window, string Member, string Layout)[] surfaces = category switch
        {
            "Status window" => new[] { ("StatusWindow", "Status", "Layout") },
            "Missions" => new[] { ("MissionsWindow", "Missions", "Layout") },
            ContentEditorContentSections.MissionCreateCategory => new[]
            {
                (
                    "MissionCreateWindow",
                    nameof(StrategyWindowsTheme.MissionCreate),
                    nameof(MissionCreateWindowTheme.Layout)
                ),
            },
            "Messages" => new[]
            {
                (ContentEditorArtworkWindowPreview.MessagesWindowName, "Messages", "Layout"),
            },
            "Fleet window" => new[] { ("FleetWindow", "Fleet", "Layout") },
            ContentEditorContentSections.FinderCategory => new[]
            {
                (ContentEditorArtworkWindowPreview.FinderWindowName, "Finder", "Layout"),
            },
            "Defense window" => new[] { ("DefenseWindow", "Defense", "Layout") },
            ContentEditorContentSections.FacilitiesCategory => new[]
            {
                (
                    "FacilityWindow",
                    nameof(StrategyWindowsTheme.Facility),
                    nameof(FacilityWindowTheme.Layout)
                ),
            },
            ContentEditorContentSections.ConstructionCategory => new[]
            {
                (
                    ContentEditorArtworkWindowPreview.ConstructionWindowName,
                    nameof(StrategyWindowsTheme.Facility),
                    nameof(FacilityWindowTheme.ConstructionLayout)
                ),
            },
            "Advisor" => new[] { ("AdvisorReportWindow", "AdvisorReport", "Layout") },
            "Combat" => new[] { ("BattleAlertWindow", "BattleAlert", "Layout") },
            "Encyclopedia" => new[]
            {
                ("EncyclopediaWindow", "Encyclopedia", "Layout"),
                (
                    ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName,
                    "Encyclopedia",
                    "Layout"
                ),
            },
            _ => Array.Empty<(string, string, string)>(),
        };
        if (surfaces.Length == 0 || theme == null)
            return;
        FactionTheme data = ContentEditorPresentation.GetFactionTheme(theme);
        ContentEditorArtworkPreviewContent content = new(project, data, assets);
        foreach (var surface in surfaces)
        {
            RectTransform window = (RectTransform)
                artworkWindowPreview.transform.Find(surface.Window);
            ContentEditorArtworkWindowPreviewRenderer.Render(
                window,
                content,
                data,
                assets,
                previewPanel: interfaceWindowName
            );
            XElement strategy =
                theme.Element.Element(nameof(FactionTheme.StrategyWindows))
                ?? new XElement(nameof(FactionTheme.StrategyWindows));
            XElement settings = strategy.Element(surface.Member) ?? new XElement(surface.Member);
            XElement layout = settings.Element(surface.Layout) ?? new XElement(surface.Layout);
            Action attachSettings = () =>
            {
                if (strategy.Parent == null)
                    theme.Element.Add(strategy);
                if (settings.Parent == null)
                    strategy.Add(settings);
            };
            Action attach = () =>
            {
                attachSettings();
                if (layout.Parent == null)
                    settings.Add(layout);
            };
            if (category == "Status window")
                interfaceElements = interfaceElements
                    .Append(
                        GetStatusButtonArtwork(theme, settings, attachSettings, info: true)
                            .ToArray()
                    )
                    .Append(
                        GetStatusButtonArtwork(theme, settings, attachSettings, info: false)
                            .ToArray()
                    )
                    .ToArray();
            interfaceRegions = interfaceRegions
                .Concat(
                    ReadInterfaceRegions(window)
                        .Select(region =>
                        {
                            ContentPackEditorField[] fields =
                                ContentEditorArtworkPlacement.CreateRectangleFields(
                                    theme,
                                    layout,
                                    region.Key,
                                    region.Value.Bounds,
                                    attach
                                );
                            return (
                                surface.Window,
                                region.Key,
                                region.Value.Artwork,
                                region.Value.Control,
                                fields
                            );
                        })
                )
                .ToArray();
        }
    }

    /// <summary>
    /// Reads effective source rectangles from the gameplay view that owns them.
    /// </summary>
    /// <param name="window">The represented gameplay window.</param>
    /// <returns>The named rectangles of that window.</returns>
    private static IReadOnlyDictionary<string, WindowLayoutRegion> ReadInterfaceRegions(
        RectTransform window
    )
    {
        if (window.TryGetComponent(out ConfirmationDialogView confirmation))
            return new Dictionary<string, WindowLayoutRegion>
            {
                [nameof(ContentPackDefinition.ConfirmationMessageArea)] = UILayout.GetLayoutRegion(
                    confirmation.MessageAreaTransform,
                    window
                ),
            };
        if (window.TryGetComponent(out StatusWindowView status))
            return status.LayoutRegions;
        if (window.TryGetComponent(out MissionsWindowView missions))
            return missions.LayoutRegions;
        if (window.TryGetComponent(out MissionCreateWindowView missionCreate))
            return missionCreate.LayoutRegions;
        if (window.TryGetComponent(out MessagesWindowView messages))
            return messages.LayoutRegions;
        if (window.TryGetComponent(out DefenseWindowView defense))
            return defense.LayoutRegions;
        if (window.TryGetComponent(out FleetWindowView fleet))
            return fleet.LayoutRegions;
        if (window.TryGetComponent(out FinderWindowView finder))
            return finder.LayoutRegions;
        if (window.TryGetComponent(out FacilityWindowView facility))
            return facility.LayoutRegions;
        if (window.TryGetComponent(out ConstructionWindowView construction))
            return construction.LayoutRegions;
        if (window.TryGetComponent(out AdvisorReportWindowView advisor))
            return advisor.LayoutRegions;
        if (window.TryGetComponent(out BattleAlertWindowView battle))
            return battle.LayoutRegions;
        bool article =
            window.name == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName;
        return window
            .GetComponent<EncyclopediaWindowView>()
            .LayoutRegions.Where(region =>
                region.Key.StartsWith("Article", StringComparison.Ordinal) == article
            )
            .ToDictionary(region => region.Key, region => region.Value);
    }

    /// <summary>
    /// Adds reusable region outlines and resize grips over the current gameplay preview.
    /// </summary>
    private void BindInterfaceRegions()
    {
        artworkWindowPreview.SetPopupArea(null, null);
        foreach (ContentEditorArtworkEditTarget target in interfaceRegionTargets)
        {
            target.Clear();
            target.gameObject.SetActive(false);
        }
        int index = 0;
        string windowName = ContentEditorArtworkWindowPreview.GetPreviewWindowName(
            interfaceWindowName
        );
        if (
            string.IsNullOrEmpty(windowName)
            || artworkWindowPreview.transform.Find(windowName) is not RectTransform window
            || !window.gameObject.activeInHierarchy
        )
            return;
        window.TryGetComponent(out FacilityWindowView facilityWindow);
        window.TryGetComponent(out MissionCreateWindowView missionCreate);
        bool statusControls = window.TryGetComponent<StatusWindowView>(out _);
        IReadOnlyDictionary<string, WindowLayoutRegion> visibleRegions = null;
        foreach (var region in interfaceRegions.Where(region => region.Window == windowName))
        {
            if (missionCreate?.IsRegionVisible(region.Control) == false)
                continue;
            if (buttonArtworkControls.Any(button => button.Region == region.Fields))
                continue;
            ContentEditorArtworkPlacement position = new(region.Fields[0], region.Fields[1]);
            if (
                region.Artwork
                && region.Artwork.gameObject.activeInHierarchy
                && (
                    missionCreate != null
                    || statusControls && region.Artwork.GetComponent<RawImagePressVisual>() != null
                )
            )
            {
                ContentEditorArtworkEditTarget control =
                    region.Artwork.GetComponent<ContentEditorArtworkEditTarget>()
                    ?? region.Artwork.gameObject.AddComponent<ContentEditorArtworkEditTarget>();
                control.BindControlPlacement(
                    position,
                    OpenWindowArtwork,
                    new ContentEditorArtworkPlacement(region.Fields[2], region.Fields[3])
                );
                continue;
            }
            if (
                facilityWindow?.IsRegionVisible(region.Member) == false
                || window.TryGetComponent(out MessagesWindowView messages)
                    && !messages.IsRegionVisible(region.Member)
                || window.TryGetComponent(out BattleAlertWindowView battle)
                    && !battle.IsRegionVisible(region.Member)
            )
                continue;
            if (interfaceRegionTargets.Count <= index)
            {
                GameObject root = new(
                    "InterfaceRegion",
                    typeof(RectTransform),
                    typeof(RawImage),
                    typeof(ContentEditorArtworkEditTarget)
                );
                root.GetComponent<RawImage>().color = Color.clear;
                interfaceRegionTargets.Add(root.GetComponent<ContentEditorArtworkEditTarget>());
            }
            ContentEditorArtworkEditTarget target = interfaceRegionTargets[index++];
            target.name = "InterfaceRegion-" + region.Member;
            target.transform.SetParent(window, false);
            RectInt bounds =
                facilityWindow != null
                    ? facilityWindow.GetRegionSelectionBounds(region.Member)
                    : (visibleRegions ??= ReadInterfaceRegions(window))[region.Member].Bounds;
            UILayout.SetSourceRect(
                (RectTransform)target.transform,
                bounds.x,
                bounds.y,
                bounds.width,
                bounds.height
            );
            target.gameObject.SetActive(true);
            if (region.Fields.Length == 4)
                target.BindResizableArea(
                    position,
                    new ContentEditorArtworkPlacement(region.Fields[2], region.Fields[3]),
                    null,
                    region.Fields[0],
                    OpenWindowArtwork
                );
            else
                target.Bind(
                    region.Fields[0],
                    region.Fields[0],
                    OpenWindowArtwork,
                    default,
                    default,
                    null,
                    new[] { position }
                );
            target.IsContentRegion = true;
            if (
                missionCreate != null
                && region.Member == nameof(MissionCreateWindowLayout.MissionDropdownArea)
            )
                artworkWindowPreview.SetPopupArea(target, region.Control);
        }
    }

    /// <summary>
    /// Names the faction whose theme contains the edited settings.
    /// </summary>
    /// <param name="theme">The theme record being edited.</param>
    /// <returns>The faction's authored name or Neutral.</returns>
    private string GetInterfaceScopeName(ContentPackEditorRecord theme)
    {
        if (FactionThemes.IsNeutral(theme.Element.Element("FactionInstanceID")?.Value))
            return selectedPage?.IsAudio == true ? "Default" : "Neutral";
        return catalogs
                .SelectMany(catalog => catalog.Records)
                .FirstOrDefault(record =>
                    record.Kind == "Faction"
                    && ContentEditorPresentation.GetFactionThemeRecord(catalogs, record)?.Key
                        == theme.Key
                )
                ?.Name
            ?? theme.Catalog.Faction;
    }

    /// <summary>
    /// Places the faction picker in the active workspace and restores its selected theme.
    /// </summary>
    /// <param name="theme">The owner of the fields currently being edited.</param>
    /// <param name="parent">The workspace hosting the picker.</param>
    private void BindInterfaceScope(ContentPackEditorRecord theme, RectTransform parent)
    {
        interfaceScopeGroup.SetParent(parent, false);
        interfaceThemes = GetInterfaceThemes().ToArray();
        interfaceThemeKey = theme.Key;
        interfaceScopeSelector.ClearOptions();
        interfaceScopeSelector.AddOptions(interfaceThemes.Select(GetInterfaceScopeName).ToList());
        interfaceScopeSelector.SetValueWithoutNotify(
            Array.FindIndex(interfaceThemes, record => record.Key == theme.Key)
        );
        interfaceScopeSelector.RefreshShownValue();
        interfaceScopeGroup.gameObject.SetActive(true);
        interfaceScopeSelector.gameObject.SetActive(true);
    }

    /// <summary>
    /// Presents the editing scope and the explicit route to pack-wide header controls.
    /// </summary>
    /// <param name="theme">The theme that owns the visible artwork fields.</param>
    /// <param name="width">The available inspector width.</param>
    /// <param name="label">The next pooled label index.</param>
    /// <returns>The first position beneath the scope controls.</returns>
    private int PlaceInterfaceScope(ContentPackEditorRecord theme, float width, ref int label)
    {
        string scope = GetInterfaceScopeName(theme);
        int height = PlaceLabel(
            "Editing " + scope + " appearance",
            label++,
            4,
            4,
            width - 220,
            true
        );
        UILayout.SetSourceRect(
            (RectTransform)interfaceOpenButton.transform,
            Mathf.RoundToInt(width - 208),
            4,
            200,
            32
        );
        interfaceOpenButton.gameObject.SetActive(true);
        return 16 + height;
    }

    /// <summary>
    /// Commits pending edits before switching the faction being edited.
    /// </summary>
    /// <param name="index">The requested theme in the scope selector.</param>
    private void SelectInterfaceScope(int index)
    {
        if (index < 0 || index >= interfaceThemes.Length)
            return;
        if (!Commit())
        {
            interfaceScopeSelector.SetValueWithoutNotify(
                Array.FindIndex(interfaceThemes, theme => theme.Key == interfaceThemeKey)
            );
            return;
        }
        interfaceThemeKey = interfaceThemes[index].Key;
        if (selectedPage?.IsAudio != true)
            ContentEditorArtworkEditTarget.Select(null);
        RenderFields(true);
        if (selectedPage?.IsAudio == true)
            PresentationChanged?.Invoke();
    }

    /// <summary>
    /// Opens the same interface editor with this faction selected.
    /// </summary>
    private void OpenInterfaceWorkspace() =>
        InterfaceRequested?.Invoke(
            ContentEditorContentSections.GetInterfacePageKey(selectedFactionArtworkCategory),
            GetInterfaceTheme()?.Key
        );

    /// <summary>
    /// Opens the header controls that are shared by all factions.
    /// </summary>
    private void OpenSharedInterfaceHeader() =>
        InterfaceRequested?.Invoke(
            ContentEditorContentSections.PlanetWindowHeaderPageKey,
            GetInterfaceTheme()?.Key
        );

    /// <summary>
    /// Reads the current shared header overrides from the working pack manifest.
    /// </summary>
    /// <returns>The optional authored layout element.</returns>
    private XElement GetPlanetWindowHeaderElement() =>
        catalogs
            .FirstOrDefault(catalog => catalog.CanAddFaction)
            ?.DocumentRecord.Element.Element(
                nameof(ContentPackDefinition.PlanetWindowHeaderLayout)
            );

    /// <summary>
    /// Deserializes the working shared header layout used by the gameplay previews.
    /// </summary>
    /// <param name="element">The optional manifest element.</param>
    /// <returns>The current overrides or null to use the authored defaults.</returns>
    private static PlanetWindowHeaderLayout ReadPlanetWindowHeader(XElement element) =>
        element == null
            ? null
            : ContentDefinitionSerializer.DeserializeText<PlanetWindowHeaderLayout>(
                element.ToString(SaveOptions.DisableFormatting)
            );

    /// <summary>
    /// Binds one control's position, attaching its optional layout only when edited.
    /// </summary>
    /// <param name="layout">The pack layout storing the control's position.</param>
    /// <param name="member">The control's position property.</param>
    /// <param name="origin">The source coordinates to use before any edit.</param>
    /// <param name="size">The authored control size before any edit.</param>
    /// <returns>The fields used by both drag and keyboard moves.</returns>
    private ContentEditorArtworkPlacement CreateWindowControlPlacement(
        XElement layout,
        string member,
        Vector2Int origin,
        Vector2Int size
    )
    {
        ContentPackEditorRecord record = selectedRecord;
        return ContentEditorArtworkPlacement.CreatePoint(
            record,
            layout,
            member,
            origin,
            () =>
            {
                if (layout.Parent == null)
                    record.Element.Add(layout);
            },
            size
        );
    }

    /// <summary>
    /// Presents the selected faction's strategy screen in the same form as the main menu.
    /// </summary>
    /// <param name="theme">The faction theme being edited.</param>
    /// <param name="top">The first vertical position in the form.</param>
    /// <param name="label">The next reusable label.</param>
    private void RenderStrategyScreen(ContentPackEditorRecord theme, int top, ref int label)
    {
        previewPane.SetActive(false);
        if (theme == null)
            return;

        const string category = "Strategy view";
        RectTransform scope = null;
        if (selectedPage.InterfaceCategory == category)
        {
            interfaceSelectionOwner = selectedPage.Key;
            selectedFactionArtworkCategory = category;
            BindInterfaceScope(theme, fieldScroll.ScrollArea.ContentRoot);
            scope = interfaceScopeGroup;
        }

        IReadOnlyList<ContentPackEditorField> themeFields = theme.GetFields();
        List<ContentPackEditorField> media = themeFields
            .Where(field =>
                field.IsMedia
                && ContentEditorContentSections.IsFactionInterfaceField(field)
                && ContentEditorContentSections.FactionArtworkCategory(field) == category
            )
            .ToList();
        const string animationMember = nameof(FactionTheme.SaveIndicatorAnimation);
        if (!media.Any(field => field.Container?.Name == animationMember))
        {
            XElement animation =
                theme.Element.Element(animationMember) ?? new XElement(animationMember);
            media.Add(
                ContentPackEditorField.CreateOptional(
                    theme,
                    animation,
                    nameof(SpriteSheetAnimationTheme.ImagePath),
                    typeof(string),
                    "Autosave indicator animation",
                    attachOwner: () =>
                    {
                        if (animation.Parent == null)
                            theme.Element.Add(animation);
                    },
                    containerTypeOverride: typeof(SpriteSheetAnimationTheme)
                )
            );
        }

        int width = Mathf.Max(1, Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportWidth - 8));
        top = PlaceScreenArtworkPreview(artworkWindowPreview, top, width, ref label, scope);
        artworkWindowPreview.Render(
            category,
            project,
            ContentEditorPresentation.GetFactionTheme(theme),
            assets,
            themeFields,
            media,
            theme
        );
        artworkWindowPreview.SetPlayback(strategyPreviewPlaying);
        ApplyInterfaceLayerOverrides(artworkWindowPreview.gameObject, theme);

        ClearInterfaceLayerFields();
        var extraControls = BindLayerControls(
                artworkWindowPreview.transform.Find("StrategyView"),
                theme,
                new()
            )
            .ToArray();
        var targets =
            artworkWindowPreview.GetComponentsInChildren<ContentEditorArtworkEditTarget>();
        var artwork = targets
            .Where(target => target.Field != null)
            .ToLookup(target => target.Field.XmlElement);
        var rows = media.Select(field =>
        {
            var matching = artwork[field.XmlElement];
            return new InterfaceArtworkRow(
                field.Caption,
                field,
                matching
                    .Select(target => target.GetComponent<RawImage>())
                    .FirstOrDefault(image => image?.texture != null),
                sections: ContentEditorContentSections.FactionArtworkSections(field),
                layerTarget: matching.FirstOrDefault()?.transform as RectTransform
            );
        });
        var counters = targets
            .Where(target =>
                target.Field == null
                && target.Placements.Count == 1
                && target.GetComponent<TMP_Text>() != null
                && target.GetComponent<InterfaceLayerBinding>() != null
            )
            .Select(target => new InterfaceArtworkRow(
                ContentPackEditorField.FormatName(
                    target.Placements[0].XField.Container.Name.LocalName.Replace("SourceLayout", "")
                ),
                null,
                layerTarget: (RectTransform)target.transform
            ));
        var additional = extraControls.Select(control => new InterfaceArtworkRow(
            layerCaptions[control.Bounds[0].Container].Caption,
            layerTarget: (RectTransform)control.Layer.transform,
            bounds: control.Bounds
        ));
        PlaceScreenArtworkRows(rows.Concat(counters).Concat(additional), top, width, ref label);
    }

    /// <summary>
    /// Places a full screen and its playback toolbar above its editable artwork.
    /// </summary>
    /// <param name="preview">The live screen view.</param>
    /// <param name="top">The first vertical position in the form.</param>
    /// <param name="width">The available width of the form.</param>
    /// <param name="label">The next reusable label.</param>
    /// <param name="scope">The optional faction selection control.</param>
    /// <returns>The first position below the complete fitted preview.</returns>
    private int PlaceScreenArtworkPreview(
        Component preview,
        int top,
        int width,
        ref int label,
        RectTransform scope = null
    )
    {
        if (screenPlaybackButton == null)
        {
            screenPlaybackButton = Instantiate(
                setupUnitsTemplate,
                fieldScroll.ScrollArea.ContentRoot
            );
            screenPlaybackButton.name = "ScreenPreviewPlayback";
            screenPlaybackButton.onClick.AddListener(ToggleScreenPreviewPlayback);
        }
        screenPlaybackButton.gameObject.SetActive(true);
        SetScreenPlaybackCaption();

        int playbackWidth = Mathf.Min(width, 100);
        const int scopeWidth = 244;
        bool wrap = scope != null && !HasRoomForInterfaceColumns;
        int controlsWidth = playbackWidth + (scope == null || wrap ? 0 : scopeWidth + 8);
        int instructionHeight = PlaceLabel(
            "Click to select. Drag or use the arrow keys or WASD to move. Double-click artwork to edit it.",
            label++,
            4,
            top,
            Mathf.Max(1, width - controlsWidth - 8),
            false
        );
        UILayout.SetSourceRect(
            (RectTransform)screenPlaybackButton.transform,
            4 + width - playbackWidth,
            top,
            playbackWidth,
            34
        );
        if (scope != null)
        {
            if (wrap)
            {
                top += Mathf.Max(instructionHeight, 36) + 8;
                UILayout.SetSourceRect(scope, 4, top, scopeWidth, 36);
                instructionHeight = 36;
            }
            else
            {
                UILayout.SetSourceRect(scope, 4 + width - controlsWidth, top, scopeWidth, 36);
                instructionHeight = Mathf.Max(instructionHeight, 36);
            }
        }
        top += Mathf.Max(instructionHeight, 36) + 8;

        float aspect = (float)MainMenuLayout.ReferenceWidth / MainMenuLayout.ReferenceHeight;
        int height = Mathf.Min(
            Mathf.Max(1, Mathf.RoundToInt(width / aspect)),
            GetFullScreenPreviewHeight(top)
        );
        int previewWidth = Mathf.Min(width, Mathf.Max(1, Mathf.RoundToInt(height * aspect)));
        return PlaceInterfacePreviewFrames(
            top,
            fieldScroll.ScrollArea.ViewportWidth,
            ref label,
            (preview, new Vector2Int(previewWidth, height), null)
        );
    }

    /// <summary>
    /// Presents screen artwork beneath the preview and sizes the common form.
    /// </summary>
    /// <param name="rows">The editable artwork slots for the screen.</param>
    /// <param name="top">The position below the screen preview.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="label">The next reusable label.</param>
    private void PlaceScreenArtworkRows(
        IEnumerable<InterfaceArtworkRow> rows,
        int top,
        int width,
        ref int label
    )
    {
        int bottom = PlaceInterfaceArtworkRows(rows, top, width, ref label);
        RefreshInterfaceArtworkThumbnails();
        fieldScroll.SetContentHeight(bottom + 20, !reflowingFields);
    }

    /// <summary>
    /// Toggles animation on the screen currently displayed in the form.
    /// </summary>
    private void ToggleScreenPreviewPlayback()
    {
        if (mainMenuPreview != null)
            mainMenuPreview.SetPlayback(!mainMenuPreview.IsPlaying);
        else
        {
            strategyPreviewPlaying = !strategyPreviewPlaying;
            artworkWindowPreview.SetPlayback(strategyPreviewPlaying);
        }
        SetScreenPlaybackCaption();
    }

    /// <summary>
    /// Reflects the current preview's playback state in its toolbar button.
    /// </summary>
    private void SetScreenPlaybackCaption() =>
        screenPlaybackButton.GetComponentInChildren<TMP_Text>(true).text =
            (mainMenuPreview?.IsPlaying ?? strategyPreviewPlaying) ? "Pause" : "Play";

    /// <summary>
    /// Leaves room below a window preview for its artwork inspector.
    /// </summary>
    /// <param name="top">The top of the preview in the inspector.</param>
    /// <returns>The space available to fit the rendered window.</returns>
    private int GetInterfacePreviewHeight(int top) =>
        Mathf.Max(240, Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportHeight - top - 96));

    /// <summary>
    /// Measures the space remaining for a whole-screen preview above its properties.
    /// </summary>
    /// <param name="top">The preview's top edge in the visible form.</param>
    /// <returns>The greatest height that fits inside the viewport.</returns>
    private int GetFullScreenPreviewHeight(int top) =>
        Mathf.Max(1, Mathf.FloorToInt(fieldScroll.ScrollArea.ViewportHeight) - top - 8);

    /// <summary>
    /// Centers one interface preview or a row of alternative states above the artwork inspector.
    /// </summary>
    /// <param name="top">The top of the preview row.</param>
    /// <param name="width">The available browser width.</param>
    /// <param name="label">The next shared label.</param>
    /// <param name="frames">The rendered surfaces, their fitted dimensions, and optional titles.</param>
    /// <returns>The next position below the preview frames.</returns>
    private int PlaceInterfacePreviewFrames(
        int top,
        float width,
        ref int label,
        params (Component View, Vector2Int Size, string Title)[] frames
    )
    {
        const int gap = 16;
        int rowWidth = frames.Sum(frame => frame.Size.x) + gap * (frames.Length - 1);
        int start = Mathf.Max(4, Mathf.RoundToInt((width - rowWidth) * 0.5f));
        int labelHeight = 0;
        int x = start;
        foreach (var frame in frames)
        {
            if (frame.Title != null)
                labelHeight = Mathf.Max(
                    labelHeight,
                    PlaceLabel(frame.Title, label++, x, top, frame.Size.x, true) + 4
                );
            x += frame.Size.x + gap;
        }
        x = start;
        foreach (var frame in frames)
        {
            UILayout.SetSourceRect(
                (RectTransform)frame.View.transform,
                x,
                top + labelHeight,
                frame.Size.x,
                frame.Size.y
            );
            x += frame.Size.x + gap;
        }
        return top + labelHeight + frames.Max(frame => frame.Size.y) + 8;
    }

    /// <summary>
    /// Reveals the image field represented by an exact gameplay-window preview element.
    /// </summary>
    /// <param name="field">The exact field supplying the clicked rendered image.</param>
    private void OpenWindowArtwork(ContentPackEditorField field)
    {
        if (field == null)
            return;
        if (interfaceWorkspace.gameObject.activeSelf && SelectInterfaceArtwork(field))
            return;
        if (artworkFieldTops.ContainsKey(field.XmlElement) && FocusField(field))
            return;
        IReadOnlyList<ContentPackEditorField> fields =
            selectedPage?.InterfaceCategory != null
                ? GetInterfaceTheme()?.GetFields()
                : selectedPage?.Fields;
        ContentPackEditorField current = fields?.FirstOrDefault(candidate =>
            SameField(candidate, field) || SameFactionColor(candidate, field)
        );
        if (current == null)
        {
            AssetEditRequested?.Invoke(field);
            return;
        }
        if (current.Group == nameof(FactionTheme.ColorScheme))
        {
            if (selectedPage.InterfaceCategory != null)
            {
                InterfaceRequested?.Invoke(
                    FactionThemes.IsNeutral(
                        current.Record.Element.Element("FactionInstanceID")?.Value
                    )
                        ? ContentEditorContentSections.NeutralThemePageKey
                        : "factions/" + current.Record.Catalog.Faction,
                    current.Record.Key
                );
                return;
            }
            SectionRequested?.Invoke("Colors");
            FocusColorPicker(current);
            return;
        }
        string category = ContentEditorContentSections.FactionArtworkCategory(current);
        if (selectedPage.InterfaceCategory != null)
        {
            if (category != selectedPage.InterfaceCategory)
                InterfaceRequested?.Invoke(
                    ContentEditorContentSections.GetInterfacePageKey(category),
                    current.Record.Key
                );
            else
                FocusField(current);
            return;
        }
        if (category != selectedFactionArtworkCategory)
        {
            selectedFactionArtworkCategory = category;
            RenderFields(true);
        }
        FocusField(current);
    }

    /// <summary>
    /// Displays the supplied groups and artwork rows using the common interface inspector layout.
    /// </summary>
    /// <param name="rows">The artwork represented by the current page.</param>
    /// <param name="y">The next vertical form position.</param>
    /// <param name="width">The available browser width.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <returns>The next vertical position.</returns>
    private int PlaceInterfaceArtworkRows(
        IEnumerable<InterfaceArtworkRow> rows,
        int y,
        float width,
        ref int labelIndex
    )
    {
        int field = 0;
        int image = 0;
        IReadOnlyList<string> previousSections = Array.Empty<string>();
        foreach (InterfaceArtworkRow row in rows)
        {
            y = Mathf.CeilToInt(
                PlaceSections(row.Sections, previousSections, ref labelIndex, 4, y, width - 8)
            );
            previousSections = row.Sections;
            y = PlaceInterfaceArtworkRow(row, y, width, ref field, ref labelIndex, ref image);
        }
        return y;
    }

    /// <summary>
    /// The caption, asset field and optional in-context artwork for an interface row.
    /// </summary>
    private readonly struct InterfaceArtworkRow
    {
        public string Caption { get; }
        public ContentPackEditorField Field { get; }
        public Graphic LiveGraphic { get; }
        public string BuiltInName { get; }
        public Texture2D StockTexture { get; }
        public IReadOnlyList<string> Sections { get; }
        public string BuiltInAddress { get; }
        public RectTransform LayerTarget { get; }
        public ContentEditorMenuCommand[] Choices { get; }
        public ContentPackEditorField[] Bounds { get; }

        /// <summary>
        /// Defines one authored asset slot or read-only preview.
        /// </summary>
        /// <param name="caption">The label displayed above the artwork.</param>
        /// <param name="field">The authored media slot, when editable.</param>
        /// <param name="liveGraphic">The graphic supplying the rendered thumbnail.</param>
        /// <param name="builtInName">The artwork name displayed when the slot uses the default.</param>
        /// <param name="stockTexture">A resolved texture to display in the thumbnail.</param>
        /// <param name="sections">The group headings above the slot.</param>
        /// <param name="builtInAddress">The default file available for preview.</param>
        /// <param name="layerTarget">The visible control organized by the draw-order setting.</param>
        /// <param name="choices">Optional replacement choices for the artwork button.</param>
        /// <param name="bounds">The position and size of a control without a dedicated layout setting.</param>
        public InterfaceArtworkRow(
            string caption,
            ContentPackEditorField field = null,
            Graphic liveGraphic = null,
            string builtInName = null,
            Texture2D stockTexture = null,
            IReadOnlyList<string> sections = null,
            string builtInAddress = null,
            RectTransform layerTarget = null,
            ContentEditorMenuCommand[] choices = null,
            ContentPackEditorField[] bounds = null
        )
        {
            Choices = choices;
            Caption = caption;
            BuiltInAddress = builtInAddress;
            Field = field;
            LiveGraphic = liveGraphic;
            BuiltInName = builtInName;
            StockTexture = stockTexture;
            Sections = sections ?? Array.Empty<string>();
            LayerTarget = layerTarget ?? liveGraphic?.rectTransform;
            Bounds = bounds;
        }
    }

    /// <summary>
    /// Renders a caption and thumbnail with the standard media field when the artwork is editable.
    /// </summary>
    /// <param name="row">The artwork and optional editing information.</param>
    /// <param name="y">The next vertical form position.</param>
    /// <param name="width">The available form width.</param>
    /// <param name="fieldIndex">The next reusable field view.</param>
    /// <param name="labelIndex">The next reusable label.</param>
    /// <param name="imageIndex">The next reusable thumbnail.</param>
    /// <returns>The next vertical position.</returns>
    private int PlaceInterfaceArtworkRow(
        InterfaceArtworkRow row,
        int y,
        float width,
        ref int fieldIndex,
        ref int labelIndex,
        ref int imageIndex
    )
    {
        ContentPackEditorField field = row.Field;
        if (field != null)
            artworkFieldTops[field.XmlElement] = y;
        y += PlaceLabel(row.Caption, labelIndex++, 4, y, width - 8, false, field?.HelpText);

        ContentPackEditorRecord layerOwner =
            mainMenuPreview == null ? GetInterfaceTheme() : GetInterfaceLayerManifest();
        ContentPackEditorField drawOrder =
            layerOwner != null
            && row.LayerTarget != null
            && row.LayerTarget.TryGetComponent(out InterfaceLayerBinding binding)
                ? GetInterfaceLayerField(layerOwner, binding)
                : null;
        if (row.Bounds != null)
        {
            artworkFieldTops[row.Bounds[0].XmlElement] = y;
            foreach (ContentPackEditorField coordinate in row.Bounds)
                y += PlaceField(coordinate, fieldIndex++, 4, y, width - 8, 132) + 4;
        }
        if (field == null && drawOrder != null)
            return y + PlaceField(drawOrder, fieldIndex++, 4, y, width - 8, 132) + 12;

        bool beside = width >= 900 && field?.IsMediaDirectory == false;
        float previewWidth = beside ? Mathf.Min(300, Mathf.Max(220, width - 640)) : width;
        int maxWidth = beside ? 300 : 360;
        int maxHeight = beside ? 140 : 160;
        int previewBottom = y;
        ContentEditorArtworkEditTarget thumbnail = null;
        if (row.LiveGraphic != null)
        {
            int availableWidth = Mathf.Max(1, Mathf.FloorToInt(previewWidth - 8));
            int height = Mathf.Min(maxHeight, 72);
            thumbnail = PlaceLiveArtworkThumbnail(
                field,
                row.LiveGraphic,
                new Rect(4, y, Mathf.Min(availableWidth, 112), height),
                ref imageIndex
            );
            previewBottom += height + 8;
        }
        else if (row.StockTexture != null)
        {
            Texture2D texture = row.StockTexture;
            int availableWidth = Mathf.Max(1, Mathf.FloorToInt(previewWidth - 8));
            float scale = Mathf.Min(
                1f,
                (float)Mathf.Min(availableWidth, maxWidth) / texture.width,
                (float)maxHeight / texture.height
            );
            int imageWidth = Mathf.Max(1, Mathf.RoundToInt(texture.width * scale));
            int imageHeight = Mathf.Max(1, Mathf.RoundToInt(texture.height * scale));
            PlaceArtworkCompositionLayer(
                row.Caption,
                texture,
                default,
                true,
                4,
                y,
                imageWidth,
                imageHeight,
                ref imageIndex
            );
            previewBottom += imageHeight + 8;
        }
        else if (field != null)
        {
            previewBottom = PlaceArtworkImagePreview(
                field,
                4,
                y,
                previewWidth,
                maxWidth,
                maxHeight,
                ref imageIndex,
                ref labelIndex
            );
        }
        else
        {
            previewBottom +=
                PlaceLabel("Image unavailable", labelIndex++, 4, y, width - 8, false) + 8;
        }

        if (field == null)
            return previewBottom + 12;

        float fieldX = beside ? previewWidth + 16 : 0;
        int fieldTop = beside ? y : previewBottom;
        int index = fieldIndex++;
        int fieldHeight = PlaceField(field, index, fieldX, fieldTop, width - fieldX, 0);
        ContentEditorFieldView fieldView = fieldViews[index];
        if (row.Choices != null)
            fieldView.SetImportMenu(anchor => ArtworkMenuRequested?.Invoke(anchor, row.Choices));
        thumbnail?.Bind(field, _ => fieldView.InvokePrimaryMediaAction(), default);
        if (row.BuiltInName != null && string.IsNullOrWhiteSpace(field.Value))
            fieldView.ShowBuiltInArtwork(row.BuiltInName, row.BuiltInAddress);
        int bottom = Mathf.Max(previewBottom, fieldTop + fieldHeight);
        if (drawOrder != null)
            bottom += PlaceField(drawOrder, fieldIndex++, 4, bottom + 6, width - 8, 132) + 6;
        return bottom + 12;
    }
}
