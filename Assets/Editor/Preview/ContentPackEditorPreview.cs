using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Renders the authored workspace using real catalog data for visual verification.
/// </summary>
public static class ContentPackEditorPreview
{
    /// <summary>
    /// Rebuilds and renders the functional inspector without modifying its source content.
    /// </summary>
    public static void Export()
    {
        UIBuilderMenu.BuildContentPackEditor();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            ContentPackEditorPrefabBuilder.PrefabPath
        );
        string contentRoot = Path.GetFullPath("Assets/Content");
        string folder = Directory
            .EnumerateDirectories(Path.Combine(contentRoot, "Packs"))
            .OrderBy(path => path, StringComparer.Ordinal)
            .First(path => File.Exists(Path.Combine(path, "pack.xml")));
        string sourceID = XDocument.Load(Path.Combine(folder, "pack.xml")).Root.Element("ID").Value;
        string[] arguments = Environment.GetCommandLineArgs();
        int projectPathIndex = Array.IndexOf(arguments, "-previewProjectPath");
        if (projectPathIndex == arguments.Length - 1)
            throw new ArgumentException("A working folder must follow -previewProjectPath.");
        string workingFolder =
            projectPathIndex >= 0
                ? arguments[projectPathIndex + 1]
                : Path.Combine(
                    Path.GetTempPath(),
                    "editor-preview-" + Guid.NewGuid().ToString("N")
                );
        using ContentPackEditorProject project = ContentPackEditorStorage.CreateInFolder(
            contentRoot,
            sourceID,
            workingFolder,
            "editor-preview-" + Guid.NewGuid().ToString("N"),
            arguments.Contains("-previewInterfaces") ? "Interface review" : "Preview pack",
            "1.0.0"
        );
        using ContentAssets assets = ContentPackEditorStorage.CreateAssets(project);
        PreviewRenderUtility preview = new PreviewRenderUtility();
        try
        {
            Camera camera = preview.camera;
            camera.cameraType = CameraType.Game;
            camera.orthographic = true;
            camera.orthographicSize = 450;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 2000;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = ContentEditorControlBuilder.Background;
            camera.transform.position = new Vector3(800, -450, -1000);
            camera.transform.rotation = Quaternion.identity;
            UrpRenderTargetBuilder.ConfigureCamera(camera);
            GameObject root = Object.Instantiate(prefab.transform.Find("Canvas").gameObject);
            preview.AddSingleGO(root);
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 100;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.referenceResolution = new Vector2(1600, 900);
            camera.aspect = 1600f / 900;
            Canvas.ForceUpdateCanvases();
            ContentPackEditorView view = root.GetComponent<ContentPackEditorView>();
            using ContentPackEditorWorkspaceController workspace =
                new ContentPackEditorWorkspaceController(view);
            view.ApplySettings(new ContentEditorSettings { AdvancedEditing = true });
            view.Initialize(new[] { project.Definition }, contentRoot);
            workspace.RenderProject(project, assets);
            if (arguments.Contains("-previewDependencies"))
            {
                ExportDependencyRecovery(preview, root, view);
                return;
            }
            if (arguments.Contains("-previewInterfaces"))
            {
                ExportInterfaceWorkspace(preview, root, view);
                return;
            }
            if (Environment.GetCommandLineArgs().Contains("-previewMessages"))
            {
                ExportFactionMessages(preview, root, view, project);
                return;
            }
            ContentPackEditorRecord officer = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .First(record => record.Kind == "Officer");
            SelectRecord(view, officer);
            foreach (ContentEditorColorMode mode in Enum.GetValues(typeof(ContentEditorColorMode)))
            {
                view.SetColorMode(mode);
                SavePreview(preview, root, "_screenshots/ContentEditor/" + mode + ".png");
            }
            ExportUnitArtwork(preview, root, view, project);
            ExportUnitArtworkKinds(preview, root, view, project);
            ExportOfficerAudio(preview, root, view, project);
            ExportFactionInterfaces(preview, root, view, project);
            ExportMapLayout(preview, root, view, workspace, project, assets);
        }
        finally
        {
            preview.Cleanup();
            if (projectPathIndex < 0 && Directory.Exists(workingFolder))
                Directory.Delete(workingFolder, true);
        }
    }

    /// <summary>
    /// Captures the dependency recovery actions using the workspace's authored dialog and theme.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The workspace canvas.</param>
    /// <param name="view">The rendered editor workspace.</param>
    private static void ExportDependencyRecovery(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view
    )
    {
        view.SetColorMode(ContentEditorColorMode.Dark);
        view.ShowMissingPack(
            "This content needs 25th Anniversary 1.0.7.",
            "Install and continue",
            () => { },
            () => { },
            "Downloading 25th Anniversary 1.0.7. We will verify the required content before installing. Other installed versions will be kept."
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Dependency-install.png");
        view.ShowMissingPack(
            "This content needs fotg 1.0.0.",
            "Find required pack",
            () => { },
            () => { },
            "We searched the community catalog. You can also import the required pack from a ZIP file."
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Dependency-search.png");
        view.ShowPackageAction(
            "This release does not provide game pack 'fotg' version '1.0.0'. Choose another release or import the required pack. No installed content was changed.",
            "Choose another release",
            () => { },
            "Previously installed content was retained."
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Dependency-wrong-release.png");
        view.ModManager.ShowFailure(
            "The download was interrupted. Previously installed content was retained.",
            "Retry operation",
            () => { }
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Dependency-retry.png");
        view.ModManager.ShowFailure(
            "FotG requires 25th Anniversary 1.0.7. Uninstall FotG before removing that release.",
            "View FotG",
            () => { }
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Dependency-blocked.png");
    }

    /// <summary>
    /// Captures the interface workspace and its explicit faction-editing scopes.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The functional editor workspace.</param>
    private static void ExportInterfaceWorkspace(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view
    )
    {
        view.SetColorMode(ContentEditorColorMode.Dark);
        view.GetComponentsInChildren<Button>()
            .Single(button => button.name == "CollapseAll")
            .onClick.Invoke();
        TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
            .Single(input => input.name == "Search");
        SelectPage(view, search, "Map markers", ContentEditorContentSections.MapMarkersPageKey);
        SelectDropdownOption(view, "InterfaceScope", "Alliance");
        search.text = string.Empty;
        search.onValueChanged.Invoke(string.Empty);
        SavePreview(preview, root, "_screenshots/ContentEditor/Map-markers.png");
        foreach (
            string category in new[]
            {
                "Defense window",
                "Encyclopedia",
                ContentEditorContentSections.FacilitiesCategory,
                ContentEditorContentSections.ConstructionCategory,
                "Window title bars",
                "Planet sector",
                "Status window",
                "Missions",
                ContentEditorContentSections.MissionCreateCategory,
                "Messages",
                "Advisor",
                "Fleet window",
                "Combat",
                "Strategy view",
            }
        )
        {
            SelectPage(
                view,
                search,
                ContentEditorContentSections.InterfaceName(category),
                ContentEditorContentSections.GetInterfacePageKey(category)
            );
            SelectDropdownOption(view, "InterfaceScope", "Empire");
            search.text = string.Empty;
            search.onValueChanged.Invoke(string.Empty);
            string region = category switch
            {
                "Status window" => "Text area",
                "Missions" => "Mission list area",
                "Messages" => "Text area",
                "Advisor" => "Report area",
                "Fleet window" => "Fleet list area",
                "Combat" => "Header area",
                "Encyclopedia" => "Search area",
                ContentEditorContentSections.FacilitiesCategory => "Shipyard tab area",
                ContentEditorContentSections.ConstructionCategory => "Count input area",
                _ => null,
            };
            if (region != null)
                SelectDropdownOption(view, "InterfaceElement", region);
            SavePreview(
                preview,
                root,
                "_screenshots/ContentEditor/Interfaces-" + category.Replace(' ', '-') + ".png"
            );
            string extra = category switch
            {
                "Status window" => "Name area",
                "Messages" => "Next button area",
                "Fleet window" => "Capital ships",
                _ => null,
            };
            if (extra != null)
            {
                SelectDropdownOption(view, "InterfaceElement", extra);
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Interfaces-"
                        + category.Replace(' ', '-')
                        + "-control.png"
                );
            }
            if (category == "Encyclopedia")
            {
                SelectDropdownOption(view, "InterfacePanel", "Article");
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Interfaces-Encyclopedia-article.png"
                );
                SelectDropdownOption(view, "InterfaceElement", "Next button (shared)");
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Interfaces-Shared-navigation.png"
                );
            }
        }
    }

    /// <summary>
    /// Captures both factions' starting-message workflows at normal and enlarged zoom.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="project">The temporary derived project.</param>
    private static void ExportFactionMessages(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorProject project
    )
    {
        view.SetColorMode(ContentEditorColorMode.Dark);
        foreach (
            ContentPackEditorRecord faction in project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record =>
                    record.Kind == "Faction" && record.Element.Element("FactionDataPath") != null
                )
        )
        {
            TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
                .Single(input => input.name == "Search");
            search.text = faction.Name;
            search.onValueChanged.Invoke(faction.Name);
            view.GetComponentsInChildren<ContentEditorRecordRowView>()
                .Single(row => row.Node?.Key == "factions/" + faction.Catalog.Faction)
                .OnPointerDown(
                    new PointerEventData(EventSystem.current)
                    {
                        button = PointerEventData.InputButton.Left,
                    }
                );
            SelectSection(view, "Messages");
            SavePreview(
                preview,
                root,
                "_screenshots/ContentEditor/Faction-messages-" + faction.Name + ".png"
            );
            view.ApplySettings(
                new ContentEditorSettings
                {
                    AdvancedEditing = true,
                    ColorMode = ContentEditorColorMode.Dark,
                    Zoom = 1.5f,
                }
            );
            Canvas.ForceUpdateCanvases();
            search.onValueChanged.Invoke(search.text);
            SelectSection(view, "Messages");
            SavePreview(
                preview,
                root,
                "_screenshots/ContentEditor/Faction-messages-" + faction.Name + "-zoom.png"
            );
            view.ApplySettings(
                new ContentEditorSettings
                {
                    AdvancedEditing = true,
                    ColorMode = ContentEditorColorMode.Dark,
                    Zoom = 1,
                }
            );
        }
    }

    /// <summary>
    /// Renders the current starfighter outputs and state artwork.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="project">The temporary derived project.</param>
    private static void ExportUnitArtwork(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorProject project
    )
    {
        ContentPackEditorRecord starfighter = project
            .GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .First(record => record.Kind == "Starfighter");
        view.SetColorMode(ContentEditorColorMode.Dark);
        SelectRecord(view, starfighter);
        view.GetComponentsInChildren<Button>(true)
            .Single(button => button.name == "Tab1")
            .onClick.Invoke();
        Canvas.ForceUpdateCanvases();
        ScrollAreaLayout artworkScroll = root.GetComponentsInChildren<ScrollAreaLayout>()
            .Single(scroll => scroll.GetComponent<ContentEditorFormView>() != null);
        RevealArtworkPanel(artworkScroll, "ArtworkPanelTemplate-Background");
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-artwork-background.png");
        RevealArtworkPanel(artworkScroll, "ArtworkPanelTemplate-Images");
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-artwork-cuts.png");
        ContentEditorCardView results = view.GetComponentsInChildren<ContentEditorCardView>()
            .Single(card => card.name == "ArtworkPanelTemplate-Images");
        RevealContent(
            artworkScroll,
            (RectTransform)
                results.GetComponentsInChildren<ContentEditorFieldView>().Last().transform
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-artwork-output-files.png");
        RevealArtworkPanel(artworkScroll, "ArtworkPanelTemplate-GameplayStates");
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-artwork-states.png");
        ContentEditorCardView states = view.GetComponentsInChildren<ContentEditorCardView>()
            .Single(card => card.name == "ArtworkPanelTemplate-GameplayStates");
        RevealContent(
            artworkScroll,
            (RectTransform)states.GetComponentsInChildren<ContentEditorFieldView>().Last().transform
        );
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-artwork-state-files.png");
    }

    /// <summary>
    /// Renders the Images card for every supported unit kind to expose type-specific layout gaps.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="project">The temporary derived project.</param>
    private static void ExportUnitArtworkKinds(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorProject project
    )
    {
        string[] kinds =
        {
            "Officer",
            "SpecialForce",
            "Regiment",
            "CapitalShip",
            "Starfighter",
            "Building",
        };
        foreach (string kind in kinds)
        {
            ContentPackEditorRecord unit = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == kind)
                .OrderByDescending(record => record.Catalog.Faction == "Alliance")
                .First();
            SelectRecord(view, unit);
            view.GetComponentsInChildren<Button>(true)
                .Single(button => button.name == "Tab1")
                .onClick.Invoke();
            Canvas.ForceUpdateCanvases();
            ScrollAreaLayout scroll = root.GetComponentsInChildren<ScrollAreaLayout>()
                .Single(item => item.GetComponent<ContentEditorFormView>() != null);
            RevealArtworkPanel(scroll, "ArtworkPanelTemplate-Images");
            SavePreview(
                preview,
                root,
                "_screenshots/ContentEditor/Unit-artwork-" + kind + "-results.png"
            );
            if (kind == "Officer")
            {
                Toggle imagesBackgroundToggle = view.GetComponentsInChildren<UICheckboxView>()
                    .Single(toggle => toggle.name == "ImagesBackgroundToggle")
                    .GetComponent<Toggle>();
                imagesBackgroundToggle.isOn = false;
                Canvas.ForceUpdateCanvases();
                RevealArtworkPanel(scroll, "ArtworkPanelTemplate-Images");
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Unit-artwork-Officer-results-no-background.png"
                );
                imagesBackgroundToggle.isOn = true;
                Canvas.ForceUpdateCanvases();
                RevealArtworkPanel(scroll, "ArtworkPanelTemplate-GameplayStates");
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Unit-artwork-Officer-states.png"
                );
                Toggle statesBackgroundToggle = view.GetComponentsInChildren<UICheckboxView>()
                    .Single(toggle => toggle.name == "GameplayStatesBackgroundToggle")
                    .GetComponent<Toggle>();
                statesBackgroundToggle.isOn = false;
                Canvas.ForceUpdateCanvases();
                RevealArtworkPanel(scroll, "ArtworkPanelTemplate-GameplayStates");
                SavePreview(
                    preview,
                    root,
                    "_screenshots/ContentEditor/Unit-artwork-Officer-states-no-background.png"
                );
                statesBackgroundToggle.isOn = true;
                Canvas.ForceUpdateCanvases();
            }
        }
    }

    /// <summary>
    /// Renders the officer voice-file editor to expose audio-row sizing and copy density.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="project">The temporary derived project.</param>
    private static void ExportOfficerAudio(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorProject project
    )
    {
        ContentPackEditorRecord officer = project
            .GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "Officer")
            .OrderByDescending(record => record.Catalog.Faction == "Alliance")
            .First();
        SelectRecord(view, officer);
        SelectSection(view, "Audio");
        SavePreview(preview, root, "_screenshots/ContentEditor/Unit-audio-Officer.png");
    }

    /// <summary>
    /// Renders before and after layouts in a temporary derived project without saving its documents.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="workspace">The bound workspace controller.</param>
    /// <param name="project">The temporary derived project.</param>
    /// <param name="assets">Its borrowed asset store.</param>
    private static void ExportMapLayout(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorWorkspaceController workspace,
        ContentPackEditorProject project,
        ContentAssets assets
    )
    {
        ContentPackEditorRecord sector = project
            .GetCatalogs()
            .First(catalog => catalog.IsMap)
            .Records.First(record => record.Planets.Count >= 2);
        ContentPackEditorRecord first = sector.Planets[0];
        project.Move(sector.Planets[1], first.X, first.Y);
        workspace.RenderProject(project, assets);
        view.SetColorMode(ContentEditorColorMode.Dark);
        SelectRecord(view, sector);
        Canvas.ForceUpdateCanvases();
        SavePreview(preview, root, "_screenshots/ContentEditor/Sector-before.png");
        ContentEditorMapLayout layout = null;
        Action<ContentEditorMapLayout> capture = requested => layout = requested;
        view.MapLayoutRequested += capture;
        try
        {
            view.GetComponentsInChildren<Button>()
                .Single(button => button.name == "ArrangeMap")
                .onClick.Invoke();
        }
        finally
        {
            view.MapLayoutRequested -= capture;
        }
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
        Vector2Int[] positions = RectangleLayout.Arrange(
            layout.Items,
            layout.Bounds,
            layout.Gap,
            layout.CoordinateScale,
            timeout.Token
        );
        using (project.BeginEdit("Auto arrange map"))
            for (int i = 0; i < positions.Length; i++)
                if (positions[i] != layout.Items[i].Position)
                    project.Move(
                        layout.Records[i],
                        checked(positions[i].x + layout.Origin.x),
                        checked(positions[i].y + layout.Origin.y)
                    );
        workspace.RenderProject(project, assets);
        SavePreview(preview, root, "_screenshots/ContentEditor/Sector-after.png");
    }

    /// <summary>
    /// Renders representative faction-owned interface surfaces and the disabled-control state.
    /// </summary>
    /// <param name="preview">The active preview renderer.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="project">The temporary derived project.</param>
    private static void ExportFactionInterfaces(
        PreviewRenderUtility preview,
        GameObject root,
        ContentPackEditorView view,
        ContentPackEditorProject project
    )
    {
        ContentPackEditorRecord faction = project
            .GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .First(record =>
                record.Kind == "Faction"
                && record.Name == "Alliance"
                && record
                    .GetFields()
                    .Any(field =>
                        field.MemberName == "InstanceID" && !string.IsNullOrWhiteSpace(field.Value)
                    )
            );
        SelectRecord(view, faction);
        SelectSection(view, "Interfaces");
        TMP_Dropdown interfaceDropdown = view.GetComponentsInChildren<TMP_Dropdown>(true)
            .Single(candidate => candidate.name == "ArtworkViewDropdown");
        foreach (TMP_Dropdown.OptionData option in interfaceDropdown.options.ToArray())
        {
            SelectDropdownOption(view, "ArtworkViewDropdown", option.text);
            SavePreview(
                preview,
                root,
                "_screenshots/ContentEditor/Interface-"
                    + option.text.ToLowerInvariant().Replace(' ', '-')
                    + ".png"
            );
        }
        SelectDropdownOption(view, "ArtworkViewDropdown", "Fleet window");
        ScrollAreaLayout interfaceScroll = root.GetComponentsInChildren<ScrollAreaLayout>()
            .Single(scroll => scroll.GetComponent<ContentEditorFormView>() != null);
        ContentEditorFieldView[] fleetFields =
            view.GetComponentsInChildren<ContentEditorFieldView>();
        RevealContent(interfaceScroll, (RectTransform)fleetFields.First().transform);
        SavePreview(preview, root, "_screenshots/ContentEditor/Interface-fleet-fields-first.png");
        RevealContent(interfaceScroll, (RectTransform)fleetFields.Last().transform);
        SavePreview(preview, root, "_screenshots/ContentEditor/Interface-fleet-fields-last.png");
        SelectDropdownOption(view, "ArtworkViewDropdown", "Defense window");
        Canvas.ForceUpdateCanvases();
        SavePreview(preview, root, "_screenshots/ContentEditor/Interface-defense-disabled.png");
        ContentEditorArtworkEditTarget hoveredTarget =
            view.GetComponentsInChildren<ContentEditorArtworkEditTarget>(true)
                .Where(target => target.isActiveAndEnabled)
                .Where(target =>
                {
                    Rect rect = ((RectTransform)target.transform).rect;
                    return rect.width >= 12 && rect.height >= 12;
                })
                .OrderBy(target =>
                {
                    Rect rect = ((RectTransform)target.transform).rect;
                    return rect.width * rect.height;
                })
                .First();
        hoveredTarget.OnPointerEnter(null);
        Canvas.ForceUpdateCanvases();
        SavePreview(preview, root, "_screenshots/ContentEditor/Interface-defense-hover.png");
        hoveredTarget.OnPointerExit(null);
        SelectSection(view, "Default backgrounds");
        SavePreview(preview, root, "_screenshots/ContentEditor/Faction-default-backgrounds.png");
        SelectSection(view, "Colors");
        SavePreview(preview, root, "_screenshots/ContentEditor/Faction-colors.png");
        view.ZoomContent(-0.35f);
        SavePreview(preview, root, "_screenshots/ContentEditor/Faction-colors-minimum-zoom.png");
        view.ZoomContent(0.35f);
        ScrollAreaLayout colorScroll = root.GetComponentsInChildren<ScrollAreaLayout>()
            .Single(scroll => scroll.GetComponent<ContentEditorFormView>() != null);
        ContentEditorColorPickerView lastColor =
            view.GetComponentsInChildren<ContentEditorColorPickerView>().Last();
        RevealContent(colorScroll, (RectTransform)lastColor.transform);
        SavePreview(preview, root, "_screenshots/ContentEditor/Faction-colors-lower.png");
    }

    /// <summary>
    /// Reveals one named unit-artwork workflow panel for a dedicated visual inspection capture.
    /// </summary>
    /// <param name="scroll">The artwork form's scroll area.</param>
    /// <param name="panelName">The stable runtime panel name.</param>
    private static void RevealArtworkPanel(ScrollAreaLayout scroll, string panelName)
    {
        ContentEditorCardView panel = scroll
            .ScrollArea.ContentRoot.GetComponentsInChildren<RawImage>(true)
            .Select(image => image.GetComponent<ContentEditorCardView>())
            .Single(card => card != null && card.name == panelName);
        RevealContent(scroll, panel.RectTransform);
    }

    /// <summary>
    /// Scrolls a rendered form element to the top of its viewport when its height permits.
    /// </summary>
    /// <param name="scroll">The owning scroll area.</param>
    /// <param name="target">The content-space element to reveal.</param>
    private static void RevealContent(ScrollAreaLayout scroll, RectTransform target)
    {
        scroll.ScrollArea.VerticalNormalizedPosition = 1f;
        Bounds bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
            scroll.ScrollArea.ContentRoot,
            target
        );
        scroll.ScrollArea.RevealContentRect(
            -bounds.max.y,
            Mathf.Min(bounds.size.y, scroll.ScrollArea.ViewportHeight)
        );
        Canvas.ForceUpdateCanvases();
    }

    /// <summary>
    /// Invokes the visible inspector tab with the requested caption.
    /// </summary>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="caption">The exact tab caption.</param>
    private static void SelectSection(ContentPackEditorView view, string caption)
    {
        Button button = view.GetComponentsInChildren<Button>(true)
            .Single(candidate =>
                candidate
                    .GetComponentsInChildren<TMP_Text>(true)
                    .Any(label => label.text == caption)
            );
        button.onClick.Invoke();
        Canvas.ForceUpdateCanvases();
    }

    /// <summary>
    /// Selects a named option in one visible preview dropdown.
    /// </summary>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="dropdownName">The authored dropdown object name.</param>
    /// <param name="option">The exact visible option caption.</param>
    private static void SelectDropdownOption(
        ContentPackEditorView view,
        string dropdownName,
        string option
    )
    {
        TMP_Dropdown dropdown = view.GetComponentsInChildren<TMP_Dropdown>(true)
            .Single(candidate => candidate.name == dropdownName);
        int index = dropdown.options.FindIndex(candidate => candidate.text == option);
        if (index < 0)
            throw new InvalidOperationException(
                dropdownName + " has no preview option named " + option + "."
            );
        dropdown.SetValueWithoutNotify(index);
        dropdown.onValueChanged.Invoke(index);
        Canvas.ForceUpdateCanvases();
    }

    /// <summary>
    /// Opens one page through its visible navigation row.
    /// </summary>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="search">The navigation search input.</param>
    /// <param name="caption">The page caption used to reveal the row.</param>
    /// <param name="key">The stable page identifier.</param>
    private static void SelectPage(
        ContentPackEditorView view,
        TMP_InputField search,
        string caption,
        string key
    )
    {
        search.text = caption;
        search.onValueChanged.Invoke(caption);
        view.GetComponentsInChildren<ContentEditorRecordRowView>()
            .Single(row => row.Node?.Key == key)
            .OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
    }

    /// <summary>
    /// Opens one definition through the workspace's visible navigation controls.
    /// </summary>
    /// <param name="view">The workspace presentation.</param>
    /// <param name="record">The definition to reveal.</param>
    private static void SelectRecord(ContentPackEditorView view, ContentPackEditorRecord record)
    {
        TMP_InputField search = view.GetComponentsInChildren<TMP_InputField>(true)
            .Single(input => input.name == "Search");
        search.SetTextWithoutNotify(record.ID);
        search.onValueChanged.Invoke(record.ID);
        view.GetComponentsInChildren<ContentEditorRecordRowView>()
            .Single(row => row.Node?.Record?.Key == record.Key)
            .OnPointerDown(
                new PointerEventData(EventSystem.current)
                {
                    button = PointerEventData.InputButton.Left,
                }
            );
    }

    /// <summary>
    /// Captures the current authored controls after rebuilding their text meshes and layout.
    /// </summary>
    /// <param name="preview">The active rendering context.</param>
    /// <param name="root">The live workspace canvas.</param>
    /// <param name="path">The ignored image output path.</param>
    private static void SavePreview(PreviewRenderUtility preview, GameObject root, string path)
    {
        preview.BeginStaticPreview(new Rect(0, 0, 1600, 900));
        foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true))
            label.ForceMeshUpdate(true);
        Canvas.ForceUpdateCanvases();
        preview.Render(true);
        Texture2D image = preview.EndStaticPreview();
        try
        {
            Directory.CreateDirectory("_screenshots/ContentEditor");
            File.WriteAllBytes(path, image.EncodeToPNG());
        }
        finally
        {
            Object.DestroyImmediate(image);
        }
    }
}
