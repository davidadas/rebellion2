using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static MenuControlPrefabBuilder;
using static MenuPrefabBuilder;

/// <summary>
/// Builds the Options menu prefab.
/// </summary>
public static class OptionsMenuPrefabBuilder
{
    private const int _navigationRowHeight = 28;
    private const int _navigationRowSpacing = 4;
    private const int _navigationRowStride = _navigationRowHeight + _navigationRowSpacing;
    private const int _footerNavigationHeight =
        3 * _navigationRowHeight + 2 * _navigationRowSpacing;
    private const int _optionsPageWidth = 382;
    private const int _optionsPageHeight = 365;
    private const int _settingsStatusHeight = 24;
    private const int _settingsStatusPadding = 4;
    private const int _settingsFooterGap = _settingsStatusHeight + 2 * _settingsStatusPadding;
    private const int _settingsActionHeight = 22;
    private const int _settingsBottomInset = 4;
    private const int _settingsFooterHeight = _settingsFooterGap + _settingsActionHeight;
    private const int _settingsContentHeight =
        _optionsPageHeight - _settingsFooterHeight - _settingsBottomInset;
    private const int _optionsPageTopInset = 16;
    private const int _optionsPageBottomInset = 10;
    private const int _optionsContentInset = 20;
    private const int _graphicsFieldWidth = 150;
    private const int _optionsSectionHeaderHeight = 16;
    private const int _optionsSectionHeaderSpacing = 12;
    private const int _optionsSectionSpacing = 10;
    private const int _optionsFieldRowHeight = 18;
    private const int _optionsFieldRowSpacing = 8;
    private const int _optionsSectionHeaderStride =
        _optionsSectionHeaderHeight + _optionsSectionHeaderSpacing;
    private const int _optionsFieldRowStride = _optionsFieldRowHeight + _optionsFieldRowSpacing;
    private const int _tabNavigationStartY = 82;
    private const int _footerNavigationStartY = 318;
    private const string _optionsMenuWindowPrefabPath =
        "Assets/Prefabs/UI/OptionsMenu/OptionsMenu.prefab";
    private const string _optionsToggleOnAddress =
        "Application/OptionsMenu/UI/ui_settingsmenu_toggle_selected_icon";
    private const string _optionsToggleOffAddress =
        "Application/OptionsMenu/UI/ui_settingsmenu_toggle_icon";
    private const string _optionsKnobAddress =
        "Application/OptionsMenu/UI/ui_settingsmenu_slider_knob";

    /// <summary>
    /// Rebuilds the generated Options menu prefab.
    /// </summary>
    public static void Rebuild()
    {
        BuildOptionsMenuPrefab();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    /// <summary>
    /// Builds the Options menu prefab.
    /// </summary>
    /// <returns>The Options menu view.</returns>
    private static OptionsMenuView BuildOptionsMenuPrefab()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_optionsMenuWindowPrefabPath));

        Color accent = new Color(0.373f, 0.659f, 0.925f);
        Color textColor = new Color(0.875f, 0.910f, 0.941f);
        Color textDim = new Color(0.573f, 0.635f, 0.706f);

        GameObject window = new GameObject(
            "OptionsMenu",
            typeof(RectTransform),
            typeof(UIWindow),
            typeof(OptionsMenuView)
        );
        OptionsMenuView view = EnableRuntimeComponent(window.GetComponent<OptionsMenuView>());
        ConfigureWindowRoot(window.GetComponent<UIWindow>());
        SetSourceRect(window.GetComponent<RectTransform>(), 0, 0, 454, 341);

        RectTransform contentRoot = CreateMenuWindowContent(
            window.transform,
            "OPTIONS",
            out TextMeshProUGUI header,
            out TextMeshProUGUI pageTitle
        );
        pageTitle.text = "GAMEPLAY";
        RawImage background = FindRequiredChild<RawImage>(contentRoot, "BackgroundImage");

        BuildTabNavigation(view, contentRoot, textColor);

        RectTransform settingsPane = CreateChildLayer("SettingsPane", contentRoot);
        SetSourceRect(settingsPane, 228, 69, _optionsPageWidth, _optionsPageHeight);
        RectTransform settingsContent = CreateChildLayer("SettingsContent", settingsPane);
        SetSourceRect(settingsContent, 0, 0, _optionsPageWidth, _settingsContentHeight);
        RectTransform gameplayPage = CreateOptionsPage("GameplayPage", settingsContent);
        RectTransform userInterfacePage = CreateOptionsPage("UserInterfacePage", settingsContent);
        RectTransform graphicsPage = CreateOptionsPage("GraphicsPage", settingsContent);
        RectTransform audioPage = CreateOptionsPage("AudioPage", settingsContent);
        RectTransform saveLoadPage = CreateOptionsPage("SaveLoadPage", settingsPane);
        RectTransform controlsPage = CreateOptionsPage("ControlsPage", settingsContent);
        RectTransform modsPage = CreateOptionsPage("ModsPage", settingsContent);

        // Hidden Pages.
        userInterfacePage.gameObject.SetActive(false);
        graphicsPage.gameObject.SetActive(false);
        audioPage.gameObject.SetActive(false);
        saveLoadPage.gameObject.SetActive(false);
        controlsPage.gameObject.SetActive(false);
        modsPage.gameObject.SetActive(false);

        BuildGameplayPage(view, gameplayPage, accent);

        BuildUserInterfacePage(view, userInterfacePage, accent);

        BuildGraphicsPage(view, graphicsPage, accent);

        BuildAudioPage(view, audioPage, accent, textColor);

        BuildSaveLoadPage(view, saveLoadPage);

        OptionsControlsView controls = BuildControlsPage(controlsPage, accent, textColor, textDim);
        BuildModsPage(view, modsPage, accent, textDim);
        BuildFooter(view, contentRoot, settingsPane, textColor, textDim);
        AssignReference(view, "_legalDocumentsView", CreateLegalDocumentsView(window.transform));

        AssignReference(view, "_backgroundImage", background);
        AssignReference(view, "_headerTextField", header);
        AssignReference(view, "_pageTitleTextField", pageTitle);
        AssignReference(view, "_rowIdleSprite", LoadSprite(_menuRowAddress, _panelBorder));
        AssignReference(view, "_rowActiveSprite", LoadSprite(_menuRowActiveAddress, _panelBorder));
        AssignString(view, "_rowIdleSpriteAddress", _menuRowAddress);
        AssignString(view, "_rowActiveSpriteAddress", _menuRowActiveAddress);
        AssignReference(view, "_gameplayPage", gameplayPage.gameObject);
        AssignReference(view, "_userInterfacePage", userInterfacePage.gameObject);
        AssignReference(view, "_graphicsPage", graphicsPage.gameObject);
        AssignReference(view, "_audioPage", audioPage.gameObject);
        AssignReference(view, "_saveLoadPage", saveLoadPage.gameObject);
        AssignReference(view, "_controlsPage", controls);
        AssignInt(view, "_settingsScrollStep", _optionsFieldRowStride);
        AssignReference(view, "_modsPage", modsPage.gameObject);

        GameObject saved = SaveGeneratedPrefabAsset(window, _optionsMenuWindowPrefabPath);
        UnityEngine.Object.DestroyImmediate(window);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return saved.GetComponent<OptionsMenuView>();
    }

    /// <summary>
    /// Creates a page within the shared settings stack.
    /// </summary>
    /// <param name="name">The authored page name.</param>
    /// <param name="parent">The common settings pane.</param>
    /// <returns>The page container.</returns>
    private static RectTransform CreateOptionsPage(string name, Transform parent)
    {
        RectTransform page = CreateChildLayer(name, parent);
        FillParent(page);
        return page;
    }

    /// <summary>
    /// Builds and wires the Options page-selection buttons.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="contentRoot">The Options content root.</param>
    /// <param name="textColor">The primary Options text color.</param>
    private static void BuildTabNavigation(
        OptionsMenuView view,
        RectTransform contentRoot,
        Color textColor
    )
    {
        string[] tabNames =
        {
            "GAMEPLAY",
            "GRAPHICS",
            "UI",
            "AUDIO",
            "CONTROLS",
            "MODS",
            "SAVE / LOAD",
        };
        string[] tabObjectNames =
        {
            "GameplayTab",
            "GraphicsTab",
            "UserInterfaceTab",
            "AudioTab",
            "ControlsTab",
            "ModsTab",
            "SaveLoadTab",
        };
        Button[] tabButtons = new Button[tabNames.Length];
        TextMeshProUGUI[] tabLabels = new TextMeshProUGUI[tabNames.Length];
        Image[] tabSurfaces = new Image[tabNames.Length];
        for (int i = 0; i < tabNames.Length; i++)
        {
            Button tabButton = CreateMenuNavigationRow(
                tabObjectNames[i],
                contentRoot,
                tabNames[i],
                38,
                _tabNavigationStartY + i * _navigationRowStride,
                textColor,
                out TextMeshProUGUI tabLabel,
                out Image tabSurface
            );
            tabButtons[i] = tabButton;
            tabLabels[i] = tabLabel;
            tabSurfaces[i] = tabSurface;
        }

        AssignReferenceArray(view, "_tabButtons", tabButtons);
        AssignReferenceArray(view, "_tabLabelFields", tabLabels);
        AssignReferenceArray(view, "_tabSurfaceImages", tabSurfaces);
    }

    /// <summary>
    /// Builds the mod enablement controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="modsPage">The authored Mods page root.</param>
    /// <param name="accent">The Options accent color.</param>
    /// <param name="textDim">The secondary Options text color.</param>
    private static void BuildModsPage(
        OptionsMenuView view,
        RectTransform modsPage,
        Color accent,
        Color textDim
    )
    {
        const int bodyWidth = _optionsPageWidth - 2 * _optionsContentInset;
        const int listTop = 96;
        const int panelPadding = 6;
        const int scrollbarGap = 4;
        const int scrollBarWidth = 10;
        const int viewportHeight = _settingsContentHeight - listTop - panelPadding;
        int viewportWidth = bodyWidth - 2 * panelPadding - scrollbarGap - scrollBarWidth;
        int scrollBarX = viewportWidth + scrollbarGap;
        CreateOptionsSectionHeader(modsPage, "ContentPackHeader", "GAME PACK", 16, accent);
        TextMeshProUGUI packValue = CreateOptionsFieldRow(
            modsPage,
            "ContentPack",
            string.Empty,
            41,
            out Button packPrev,
            out Button packNext,
            fieldX: _optionsContentInset,
            fieldWidth: bodyWidth,
            textInset: 28
        );
        packValue.overflowMode = TextOverflowModes.Ellipsis;
        CreateOptionsSectionHeader(modsPage, "LoadedModsHeader", "MODS", 74, accent);
        const int forgetWidth = 174;
        Button forget = CreateMenuActionButton(
            modsPage,
            "ForgetCodeApprovalsButton",
            "FORGET CODE APPROVALS",
            20,
            accent,
            forgetWidth
        );
        SetSourceRect(
            (RectTransform)forget.transform,
            _optionsPageWidth - _optionsContentInset - forgetWidth,
            73,
            forgetWidth,
            18
        );
        AssignReference(view, "_forgetCodeApprovalsButton", forget);
        forget.gameObject.SetActive(false);

        RectTransform listPanel = CreateChildLayer("ModsListPanel", modsPage);
        SetSourceRect(
            listPanel,
            _optionsContentInset,
            listTop,
            bodyWidth,
            viewportHeight + panelPadding
        );
        ScrollAreaView modsScrollArea = CreateScrollAreaView(
            listPanel,
            "ModsScrollArea",
            panelPadding,
            panelPadding,
            scrollBarX + scrollBarWidth,
            viewportHeight,
            0,
            0,
            viewportWidth,
            viewportHeight,
            scrollBarX,
            0,
            scrollBarWidth,
            viewportHeight,
            out RectTransform modsContent
        );
        Scrollbar scrollbar = modsScrollArea.GetComponentInChildren<Scrollbar>(true);
        scrollbar.targetGraphic.color = Color.Lerp(_buttonSurfaceColor, textDim, 0.5f);

        TextMeshProUGUI status = CreateTextLabel("ModsStatusTextField", modsContent);
        status.text = string.Empty;
        status.color = textDim;
        status.fontSize = 11;
        status.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(status.rectTransform, 4, 0, viewportWidth - 8, 18);
        status.gameObject.SetActive(false);

        SortableRowView rowTemplate = SortableRowPrefabBuilder.Create(modsContent);
        rowTemplate.name = "ModRowTemplate";
        rowTemplate.Grip.color = textDim;
        rowTemplate.Version.color = textDim;
        rowTemplate.Details.color = textDim;
        Outline rowOutline = rowTemplate.image.gameObject.AddComponent<Outline>();
        rowOutline.effectColor = new Color(textDim.r, textDim.g, textDim.b, 0.32f);
        rowOutline.effectDistance = new Vector2(0.75f, -0.75f);
        rowOutline.useGraphicAlpha = false;
        rowTemplate.Place(
            1,
            0,
            viewportWidth - 2,
            OptionsMenuView.ModEnableWidth + OptionsMenuView.ModInfoWidth
        );
        OptionsToggleRowView toggle = CreateOptionsToggleRow(
            rowTemplate.Trailing,
            "ModEnable",
            0,
            string.Empty,
            OptionsMenuView.ModInfoWidth,
            0,
            rowTemplate.Title
        );
        const int infoSize = 16;
        Image detailsIcon = CreateChildLayer("ModDetailsIcon", rowTemplate.Trailing)
            .gameObject.AddComponent<Image>();
        detailsIcon.sprite = MenuPrefabBuilder.LoadInformationIcon();
        detailsIcon.preserveAspect = true;
        SetSourceRect(
            detailsIcon.rectTransform,
            (OptionsMenuView.ModInfoWidth - infoSize) / 2,
            (SortableRowView.RowHeight - infoSize) / 2,
            infoSize,
            infoSize
        );
        detailsIcon.gameObject.AddComponent<HelpTooltipView>();
        detailsIcon.gameObject.SetActive(false);
        AssignReference(toggle, "_detailsIcon", detailsIcon);
        rowTemplate.gameObject.SetActive(false);

        AssignReference(view, "_modsStatusTextField", status);
        AssignReference(view, "_contentPackValueField", packValue);
        AssignReference(view, "_contentPackPrevButton", packPrev);
        AssignReference(view, "_contentPackNextButton", packNext);
        AssignReference(view, "_modsScrollArea", modsScrollArea);
        AssignReference(view, "_modRowTemplate", rowTemplate);
    }

    /// <summary>
    /// Builds and wires the Gameplay page controls.
    /// </summary>
    /// <param name="view">The view.</param>
    /// <param name="gameplayPage">The gameplay page.</param>
    /// <param name="accent">The accent.</param>
    private static void BuildGameplayPage(
        OptionsMenuView view,
        RectTransform gameplayPage,
        Color accent
    )
    {
        ScrollAreaView gameplayScrollArea = CreateScrollAreaView(
            gameplayPage,
            "GameplayScrollArea",
            0,
            0,
            374,
            _settingsContentHeight,
            0,
            0,
            356,
            _settingsContentHeight,
            362,
            _optionsPageTopInset,
            12,
            _settingsContentHeight - _optionsPageTopInset,
            out RectTransform gameplayContent
        );
        AssignReference(view, "_gameplayScrollArea", gameplayScrollArea);
        const int globalSectionHeight = 54;
        CreateOptionsSectionHeader(
            gameplayContent,
            "GlobalHeader",
            "GLOBAL",
            _optionsPageTopInset,
            accent
        );
        OptionsToggleRowView runInBackgroundRow = CreateOptionsToggleRow(
            gameplayContent,
            "GameplayRunInBackground",
            (int)UserGameplayOption.RunInBackground,
            "Run in Background",
            20,
            44
        );
        CreateOptionsSectionHeader(
            gameplayContent,
            "SavingHeader",
            "SAVING",
            _optionsPageTopInset + globalSectionHeight,
            accent
        );
        OptionsToggleRowView autosaveRow = CreateOptionsToggleRow(
            gameplayContent,
            "GameplayAutosaveEnabled",
            (int)UserGameplayOption.AutosaveEnabled,
            "Enable Autosave",
            20,
            44 + globalSectionHeight
        );
        TMP_InputField autosaveIntervalInput = CreateOptionsNumericFieldRow(
            gameplayContent,
            "AutosaveInterval",
            "Autosave Interval (Ticks)",
            70 + globalSectionHeight,
            out Image autosaveIntervalBadge
        );
        TMP_InputField autosavesToKeepInput = CreateOptionsNumericFieldRow(
            gameplayContent,
            "AutosavesToKeep",
            "Autosaves to Keep",
            97 + globalSectionHeight,
            out Image autosavesToKeepBadge
        );

        CreateOptionsSectionHeader(
            gameplayContent,
            "GalaxyViewHeader",
            "GALAXY VIEW",
            134 + globalSectionHeight,
            accent
        );
        TMP_Dropdown gameLaunchSpeedDropdown = CreateOptionsDropdownRow(
            gameplayContent,
            "GameLaunchSpeed",
            "Galaxy speed override",
            new[] { "None", "Paused", "Very slow", "Slow", "Medium", "Fast" },
            162 + globalSectionHeight
        );
        OptionsToggleRowView disableBriefingsRow = CreateOptionsToggleRow(
            gameplayContent,
            "GameplayDisableBriefings",
            (int)UserGameplayOption.DisableBriefings,
            "Disable Briefings",
            20,
            188 + globalSectionHeight
        );
        UserGameplayOption[] options =
        {
            UserGameplayOption.PauseAfterEnemyBombardment,
            UserGameplayOption.PauseWhenSpaceBattleBegins,
        };
        string[] labels = { "Pause After Enemy Bombardment", "Pause on Space Battles" };
        const int firstToggleY = 214 + globalSectionHeight;
        const int toggleSpacing = 26;
        OptionsToggleRowView[] rows = new OptionsToggleRowView[options.Length + 3];
        rows[0] = disableBriefingsRow;
        rows[1] = autosaveRow;
        rows[options.Length + 2] = runInBackgroundRow;
        for (int i = 0; i < options.Length; i++)
        {
            rows[i + 2] = CreateOptionsToggleRow(
                gameplayContent,
                $"Gameplay{options[i]}",
                (int)options[i],
                labels[i],
                20,
                firstToggleY + i * toggleSpacing
            );
        }

        int analyticsHeaderY = firstToggleY + options.Length * toggleSpacing + 6;
        CreateOptionsSectionHeader(
            gameplayContent,
            "AnalyticsHeader",
            "ANALYTICS",
            analyticsHeaderY,
            accent
        );
        OptionsToggleRowView analyticsRow = CreateOptionsToggleRow(
            gameplayContent,
            "AnalyticsCollection",
            0,
            "Share Analytics",
            20,
            analyticsHeaderY + toggleSpacing
        );

        AssignReferenceArray(view, "_gameplayRows", rows);
        Button legalDocuments = CreateMenuActionButton(
            gameplayContent,
            "LegalDocumentsButton",
            "LEGAL DOCUMENTS",
            20,
            new Color(0.875f, 0.910f, 0.941f),
            120
        );
        SetSourceRect((RectTransform)legalDocuments.transform, 229, analyticsHeaderY - 1, 120, 18);
        AssignReference(view, "_legalDocumentsButton", legalDocuments);
        AssignReference(view, "_analyticsRow", analyticsRow);
        AssignReference(view, "_gameLaunchSpeedDropdown", gameLaunchSpeedDropdown);
        AssignReference(view, "_autosaveIntervalInputField", autosaveIntervalInput);
        AssignReference(view, "_autosaveIntervalBadgeImage", autosaveIntervalBadge);
        AssignReference(view, "_autosavesToKeepInputField", autosavesToKeepInput);
        AssignReference(view, "_autosavesToKeepBadgeImage", autosavesToKeepBadge);

        int contentHeight = 0;
        foreach (RectTransform child in gameplayContent)
            if (child.gameObject.activeSelf)
                contentHeight = Mathf.Max(contentHeight, UILayout.GetSourceRect(child).yMax);
        AssignInt(view, "_gameplayContentHeight", contentHeight);
    }

    /// <summary>
    /// Builds and wires the Graphics page controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="graphicsPage">The authored Graphics page root.</param>
    /// <param name="accent">The Options accent color.</param>
    private static void BuildGraphicsPage(
        OptionsMenuView view,
        RectTransform graphicsPage,
        Color accent
    )
    {
        ScrollAreaView graphicsScrollArea = CreateScrollAreaView(
            graphicsPage,
            "GraphicsScrollArea",
            0,
            0,
            362,
            _settingsContentHeight,
            0,
            0,
            344,
            _settingsContentHeight,
            350,
            _optionsPageTopInset,
            12,
            _settingsContentHeight - _optionsPageTopInset,
            out RectTransform graphicsContent
        );
        int nextRowY = _optionsPageTopInset;
        AppendOptionsSectionHeader(
            graphicsContent,
            "DisplayHeader",
            "DISPLAY",
            accent,
            ref nextRowY
        );
        TextMeshProUGUI resolutionValue = AppendOptionsFieldRow(
            graphicsContent,
            "Resolution",
            "Resolution",
            ref nextRowY,
            out Button resolutionPrev,
            out Button resolutionNext,
            _graphicsFieldWidth
        );
        TextMeshProUGUI fullScreenValue = AppendOptionsFieldRow(
            graphicsContent,
            "Display",
            "Display Mode",
            ref nextRowY,
            out Button fullScreenPrev,
            out Button fullScreenNext,
            _graphicsFieldWidth
        );

        int graphicsSettingCount = Enum.GetValues(typeof(UserGraphicsSetting)).Length;
        TextMeshProUGUI[] valueFields = new TextMeshProUGUI[graphicsSettingCount];
        Button[] previousButtons = new Button[graphicsSettingCount];
        Button[] nextButtons = new Button[graphicsSettingCount];

        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.VerticalSync,
            "VSync",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.FrameRateLimit,
            "Frame rate limit",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.HdrOutput,
            "HDR output",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );

        AppendOptionsSectionHeader(
            graphicsContent,
            "RenderingHeader",
            "Rendering",
            accent,
            ref nextRowY
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.QualityPreset,
            "Quality preset",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.AntiAliasing,
            "Anti-aliasing",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendOptionsSectionHeader(
            graphicsContent,
            "EffectsHeader",
            "Effects",
            accent,
            ref nextRowY
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.AmbientOcclusion,
            "Ambient occlusion",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.Bloom,
            "Bloom",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );
        AppendGraphicsFieldRow(
            graphicsContent,
            UserGraphicsSetting.MotionBlur,
            "Motion blur",
            ref nextRowY,
            valueFields,
            previousButtons,
            nextButtons
        );

        AssignReferenceArray(view, "_tacticalRows", Array.Empty<OptionsToggleRowView>());
        AssignReference(view, "_graphicsScrollArea", graphicsScrollArea);

        AssignInt(
            view,
            "_graphicsContentHeight",
            nextRowY - _optionsFieldRowSpacing + _optionsPageBottomInset
        );
        AssignReference(view, "_resolutionValueField", resolutionValue);
        AssignReference(view, "_resolutionPrevButton", resolutionPrev);
        AssignReference(view, "_resolutionNextButton", resolutionNext);
        AssignReference(view, "_fullScreenValueField", fullScreenValue);
        AssignReference(view, "_fullScreenPrevButton", fullScreenPrev);
        AssignReference(view, "_fullScreenNextButton", fullScreenNext);
        AssignReferenceArray(view, "_graphicsValueFields", valueFields);
        AssignReferenceArray(view, "_graphicsPrevButtons", previousButtons);
        AssignReferenceArray(view, "_graphicsNextButtons", nextButtons);
    }

    /// <summary>
    /// Builds and wires the User Interface page's Galaxy View controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="userInterfacePage">The authored User Interface page root.</param>
    /// <param name="accent">The Options accent color.</param>
    private static void BuildUserInterfacePage(
        OptionsMenuView view,
        RectTransform userInterfacePage,
        Color accent
    )
    {
        CreateOptionsSectionHeader(
            userInterfacePage,
            "GalaxyViewHeader",
            "GALAXY VIEW",
            _optionsPageTopInset,
            accent
        );
        TMP_Dropdown idleBarLocationDropdown = CreateOptionsDropdownRow(
            userInterfacePage,
            "IdleBarLocation",
            "Idle Bar Location",
            new[] { "Top Right", "Top Left", "Bottom Right", "Bottom Left" },
            44
        );
        UserInterfaceOption[] options =
        {
            UserInterfaceOption.QuickOpenMapItems,
            UserInterfaceOption.ShowIdleBar,
            UserInterfaceOption.KeepIdleBarOpen,
            UserInterfaceOption.KeepIdleBarAboveWindows,
            UserInterfaceOption.ShowUnitCardStats,
            UserInterfaceOption.ShowFrameRate,
        };
        string[] labels =
        {
            "Single Click to Open",
            "Show Idle Bar",
            "Keep Idle Bar Open",
            "Keep Idle Bar Above Windows",
            "Show Unit Card Stats",
            "Show FPS Counter",
        };
        int[] yPositions = { 70, 96, 122, 148, 174, 232 };
        CreateOptionsSectionHeader(userInterfacePage, "OverlayHeader", "OVERLAY", 210, accent);
        OptionsToggleRowView[] rows = new OptionsToggleRowView[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            rows[i] = CreateOptionsToggleRow(
                userInterfacePage,
                $"UserInterface{options[i]}",
                (int)options[i],
                labels[i],
                20,
                yPositions[i]
            );
        }

        AssignReference(view, "_idleBarLocationDropdown", idleBarLocationDropdown);
        AssignReferenceArray(view, "_userInterfaceRows", rows);
    }

    /// <summary>
    /// Creates a themed Options dropdown row with a complete popup template.
    /// </summary>
    /// <param name="parent">The page receiving the row.</param>
    /// <param name="name">The generated control name.</param>
    /// <param name="label">The row label.</param>
    /// <param name="options">The dropdown options in presentation order.</param>
    /// <param name="y">The source-space row coordinate.</param>
    /// <returns>The generated dropdown.</returns>
    private static TMP_Dropdown CreateOptionsDropdownRow(
        Transform parent,
        string name,
        string label,
        IReadOnlyList<string> options,
        int y
    )
    {
        const int controlHeight = 18;
        TextMeshProUGUI labelField = CreateTextLabel($"{name}Label", parent);
        labelField.text = label;
        labelField.color = new Color(0.875f, 0.910f, 0.941f);
        labelField.fontSize = 11;
        labelField.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(labelField.rectTransform, 20, y, 165, controlHeight);

        return MenuControlPrefabBuilder.CreateDropdown(
            parent,
            name + "Dropdown",
            options,
            new RectInt(229, y, 120, controlHeight)
        );
    }

    /// <summary>
    /// Builds and wires the Audio page controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="audioPage">The authored Audio page root.</param>
    /// <param name="accent">The Options accent color.</param>
    /// <param name="textColor">The primary Options text color.</param>
    private static void BuildAudioPage(
        OptionsMenuView view,
        RectTransform audioPage,
        Color accent,
        Color textColor
    )
    {
        CreateOptionsSectionHeader(
            audioPage,
            "VolumeHeader",
            "VOLUME",
            _optionsPageTopInset,
            accent
        );
        string[] volumeLabels = { "Master", "Music", "Sound Effects", "Ambience", "Video" };
        NormalizedSliderView[] volumeSliders = new NormalizedSliderView[volumeLabels.Length];
        TextMeshProUGUI[] volumeValues = new TextMeshProUGUI[volumeLabels.Length];
        for (int i = 0; i < volumeLabels.Length; i++)
        {
            int rowY = 44 + i * 34;
            TextMeshProUGUI volumeLabel = CreateTextLabel($"VolumeLabel{i}", audioPage);
            volumeLabel.text = volumeLabels[i];
            volumeLabel.color = textColor;
            volumeLabel.fontSize = 11;
            volumeLabel.alignment = TextAlignmentOptions.MidlineLeft;
            SetSourceRect(volumeLabel.rectTransform, 20, rowY - 1, 100, 14);
            volumeSliders[i] = CreateOptionsSlider(
                audioPage,
                $"VolumeSlider{i}",
                181,
                rowY + 2,
                146
            );
            TextMeshProUGUI volumeValue = CreateTextLabel($"VolumeValue{i}", audioPage);
            volumeValue.text = "100";
            volumeValue.color = textColor;
            volumeValue.fontSize = 10;
            volumeValue.alignment = TextAlignmentOptions.MidlineLeft;
            SetSourceRect(volumeValue.rectTransform, 336, rowY - 1, 30, 14);
            volumeValues[i] = volumeValue;
        }

        AssignReference(
            view,
            "_chatSoundsRow",
            CreateOptionsToggleRow(audioPage, "ChatSoundsRow", 0, "Chat sounds", 20, 230)
        );
        AssignReferenceArray(view, "_volumeSliders", volumeSliders);
        AssignReferenceArray(view, "_volumeValueFields", volumeValues);
    }

    /// <summary>
    /// Builds and wires the Save/Load page controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="saveLoadPage">The authored Save/Load page root.</param>
    private static void BuildSaveLoadPage(OptionsMenuView view, RectTransform saveLoadPage)
    {
        OptionsSaveListView list = MenuControlPrefabBuilder.CreateSaveList(saveLoadPage);
        list.name = "SaveLoadPage";
        AssignReference(view, "_saveListView", list);
    }

    /// <summary>
    /// Builds the Controls navigation and shared scroll area.
    /// </summary>
    /// <param name="page">The Controls page root.</param>
    /// <param name="accent">The heading color.</param>
    /// <param name="textColor">The primary text color.</param>
    /// <param name="textDim">The secondary text color.</param>
    /// <returns>The authored Controls view.</returns>
    private static OptionsControlsView BuildControlsPage(
        RectTransform page,
        Color accent,
        Color textColor,
        Color textDim
    )
    {
        const int width = 342;
        const int viewportTop = _optionsPageTopInset + 76;
        const int viewportHeight = _settingsContentHeight - viewportTop;
        OptionsControlsView view = EnableRuntimeComponent(
            page.gameObject.AddComponent<OptionsControlsView>()
        );
        BuildShortcutToolbar(view, page, accent, textColor, textDim);

        ScrollAreaView scrollArea = CreateScrollAreaView(
            page,
            "ControlsScrollArea",
            _optionsContentInset,
            viewportTop,
            356,
            viewportHeight,
            0,
            0,
            width,
            viewportHeight,
            344,
            0,
            12,
            viewportHeight,
            out RectTransform content
        );
        RectTransform cameraSection = CreateChildLayer("CameraSettings", content);
        SetSourceRect(cameraSection, 0, 0, width, viewportHeight);
        BuildBattleCameraSettings(view, cameraSection, accent, textColor, textDim);
        AssignReference(view, "_cameraSection", cameraSection);
        AssignReference(view, "_scrollArea", scrollArea);

        RectTransform header = CreateChildLayer("KeyBindingsHeader", content);
        SetSourceRect(header, 0, 0, width, 19);
        TextMeshProUGUI heading = CreateControlsText(
            content,
            "SectionHeading",
            string.Empty,
            accent,
            9,
            0,
            324,
            19,
            10
        );
        heading.gameObject.SetActive(false);
        AssignReference(view, "_sectionTemplate", heading);
        TextMeshProUGUI empty = CreateControlsText(
            content,
            "NoShortcuts",
            "No matching shortcuts",
            textDim,
            0,
            12,
            width,
            30,
            12,
            TextAlignmentOptions.Midline
        );
        AssignReference(view, "_empty", empty);
        AssignReference(view, "_bindingsHeader", header);

        CreateControlsText(header, "ActionColumn", "ACTION", textDim, 9, 3, 140, 14, 10);
        CreateControlsText(
            header,
            "PrimaryColumn",
            "PRIMARY",
            textDim,
            151,
            3,
            81,
            14,
            10,
            TextAlignmentOptions.Midline
        );
        CreateControlsText(
            header,
            "AlternateColumn",
            "ALTERNATE",
            textDim,
            236,
            3,
            81,
            14,
            10,
            TextAlignmentOptions.Midline
        );
        Image row = CreateSlicedImage(
            "BindingRowTemplate",
            content,
            _menuRowAddress,
            _panelBorder,
            0,
            0,
            width,
            21,
            Color.white
        );
        TextMeshProUGUI action = CreateControlsText(
            row.transform,
            "Action",
            string.Empty,
            textColor,
            9,
            2,
            138,
            17,
            10
        );
        action.enableAutoSizing = true;
        action.fontSizeMin = 9;
        action.fontSizeMax = 10;
        action.textWrappingMode = TextWrappingModes.NoWrap;
        action.overflowMode = TextOverflowModes.Ellipsis;
        BuildBindingKey(row.transform, "Primary", 151, textColor);
        BuildBindingKey(row.transform, "Alternate", 236, textColor);
        Button restore = CreateMenuRestoreButton("Restore", row.transform, 321, 2);
        SetSourceRect((RectTransform)restore.transform, 321, 2, 19, 17);
        SetSourceRect((RectTransform)restore.transform.Find("Icon"), 4, 3, 11, 11);
        row.gameObject.SetActive(false);
        AssignReference(view, "_bindingRowTemplate", row.rectTransform);
        return view;
    }

    /// <summary>
    /// Keeps the cross-tab search and preset separate from the three shortcut categories.
    /// </summary>
    /// <param name="view">The Controls page.</param>
    /// <param name="page">The fixed header parent.</param>
    /// <param name="accent">The active tab and clear link color.</param>
    /// <param name="textColor">The main label color.</param>
    /// <param name="textDim">The secondary label color.</param>
    private static void BuildShortcutToolbar(
        OptionsControlsView view,
        RectTransform page,
        Color accent,
        Color textColor,
        Color textDim
    )
    {
        const int left = _optionsContentInset;
        const int top = _optionsPageTopInset - 4;
        const int fieldY = top + 16;
        const int searchWidth = 202;
        const int presetX = left + searchWidth + 10;
        CreateControlsText(page, "SearchLabel", "SEARCH", textDim, left, top, searchWidth, 14, 10);
        CreateControlsText(page, "PresetLabel", "KEY PRESET", textDim, presetX, top, 130, 14, 10);
        TMP_Dropdown preset = MenuControlPrefabBuilder.CreateDropdown(
            page,
            "KeyPreset",
            new[] { "Rebellion 2", "Original Rebellion" },
            new RectInt(presetX, fieldY, 130, 20)
        );
        AssignReference(view, "_preset", preset);

        CreateSlicedImage(
            "SearchBackground",
            page,
            _menuBadgeAddress,
            _badgeBorder,
            left,
            fieldY,
            searchWidth,
            20,
            Color.white
        );
        TMP_InputField search = CreateTextInputField(
            "ShortcutSearch",
            page,
            "Action or key across all tabs",
            left,
            fieldY,
            searchWidth,
            20
        );
        search.characterLimit = 48;
        search.textViewport.offsetMin = new Vector2(7, 0);
        search.textViewport.offsetMax = new Vector2(-38, 0);
        search.textComponent.fontSize = 10;
        TextMeshProUGUI placeholder = (TextMeshProUGUI)search.placeholder;
        placeholder.fontSize = 10;
        placeholder.color = textDim;
        Button clear = CreateMenuActionButton(
            page,
            "ClearSearch",
            "Clear",
            0,
            accent,
            34,
            MenuControlStyle.Flat
        );
        SetSourceRect((RectTransform)clear.transform, left + searchWidth - 36, fieldY + 1, 34, 18);
        clear.targetGraphic.color = Color.clear;
        clear.targetGraphic.raycastTarget = true;
        clear.targetGraphic = clear.GetComponentInChildren<TextMeshProUGUI>();
        ((TextMeshProUGUI)clear.targetGraphic).fontSize = 10;
        AssignReference(view, "_search", search);
        AssignReference(view, "_clearSearch", clear);

        string[] names = { "General", "Strategy", "SpaceCombat" };
        string[] labels = { "General", "Strategy", "Space Combat" };
        Button[] buttons = new Button[labels.Length];
        Image[] indicators = new Image[labels.Length];
        for (int index = 0; index < labels.Length; index++)
        {
            Button tab = CreateMenuActionButton(
                page,
                names[index] + "ControlsTab",
                labels[index],
                0,
                textColor,
                114,
                MenuControlStyle.Flat
            );
            SetSourceRect((RectTransform)tab.transform, left + index * 114, fieldY + 26, 114, 24);
            tab.targetGraphic.color = Color.white;
            tab.targetGraphic.raycastTarget = true;
            ApplyMenuFillButtonFeedback(tab);
            indicators[index] = CreateStyledImage(
                "Underline",
                tab.transform,
                null,
                Vector4.zero,
                0,
                22,
                114,
                2,
                accent,
                MenuControlStyle.Flat
            );
            indicators[index].raycastTarget = false;
            buttons[index] = tab;
        }
        AssignReferenceArray(view, "_scopeButtons", buttons);
        AssignReferenceArray(view, "_indicators", indicators);
    }

    /// <summary>
    /// Builds a key button inside the shortcut row template.
    /// </summary>
    /// <param name="row">The shortcut row.</param>
    /// <param name="name">The binding slot name.</param>
    /// <param name="x">The button's left position.</param>
    /// <param name="textColor">The caption color.</param>
    private static void BuildBindingKey(Transform row, string name, int x, Color textColor)
    {
        Image background = CreateSlicedImage(
            name,
            row,
            _menuBadgeAddress,
            _badgeBorder,
            x,
            2,
            81,
            17,
            Color.white
        );
        background.raycastTarget = true;
        Button button = background.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        ApplyMenuFillButtonFeedback(button);
        TextMeshProUGUI caption = CreateControlsText(
            background.transform,
            "Key",
            string.Empty,
            textColor,
            2,
            0,
            77,
            17,
            10,
            TextAlignmentOptions.Midline
        );
        caption.enableAutoSizing = true;
        caption.fontSizeMin = 8;
        caption.fontSizeMax = 10;
        caption.textWrappingMode = TextWrappingModes.NoWrap;
        caption.overflowMode = TextOverflowModes.Truncate;
    }

    /// <summary>
    /// Builds the camera sensitivity and inversion controls.
    /// </summary>
    /// <param name="view">The Controls view.</param>
    /// <param name="section">The camera settings section.</param>
    /// <param name="accent">The heading color.</param>
    /// <param name="textColor">The primary text color.</param>
    /// <param name="textDim">The secondary text color.</param>
    private static void BuildBattleCameraSettings(
        OptionsControlsView view,
        RectTransform section,
        Color accent,
        Color textColor,
        Color textDim
    )
    {
        CreateControlsText(section, "CameraHeading", "CAMERA SETTINGS", accent, 9, 0, 324, 19, 10);
        string[] speedLabels = { "Pan speed", "Orbit speed", "Pan & orbit boost", "Zoom speed" };
        NormalizedSliderView[] sliders = new NormalizedSliderView[speedLabels.Length];
        TextMeshProUGUI[] values = new TextMeshProUGUI[speedLabels.Length];
        int[] columns = { 0, 1, 1, 0 };
        for (int index = 0; index < speedLabels.Length; index++)
        {
            int x = 9 + columns[index] * 172;
            int y = 24 + index / 2 * 39;
            CreateControlsText(
                section,
                $"SpeedLabel{index}",
                speedLabels[index],
                textColor,
                x,
                y,
                112,
                16,
                11
            );
            values[index] = CreateControlsText(
                section,
                $"SpeedValue{index}",
                string.Empty,
                textDim,
                x + 114,
                y,
                34,
                16,
                10,
                TextAlignmentOptions.MidlineRight
            );
            sliders[index] = CreateOptionsSlider(
                section,
                $"SpeedSlider{index}",
                x,
                y + 16,
                148,
                height: 19
            );
        }
        AssignReferenceArray(view, "_speedSliders", sliders);
        AssignReferenceArray(view, "_speedValues", values);

        CreateControlsText(section, "MouseHeading", "MOUSE DIRECTION", accent, 9, 103, 320, 16, 10);
        string[] inversionLabels =
        {
            "Invert horizontal orbit",
            "Invert vertical orbit",
            "Invert scroll zoom",
        };
        OptionsToggleRowView[] rows = new OptionsToggleRowView[inversionLabels.Length];
        for (int index = 0; index < rows.Length; index++)
            rows[index] = CreateOptionsToggleRow(
                section,
                $"CameraInversion{index}",
                index,
                inversionLabels[index],
                9,
                120 + index * 22
            );
        AssignReferenceArray(view, "_inversionRows", rows);
        CreateControlsText(
            section,
            "MouseGestures",
            "Middle-drag pans  ·  Right-drag orbits  ·  Scroll zooms",
            textDim,
            9,
            UILayout.GetSourceRect(section).height - 24,
            324,
            16,
            10
        );
    }

    /// <summary>
    /// Authors a label and its source-space bounds.
    /// </summary>
    /// <param name="parent">The label container.</param>
    /// <param name="name">The authored object name.</param>
    /// <param name="caption">The displayed text.</param>
    /// <param name="color">The text color.</param>
    /// <param name="x">The left position.</param>
    /// <param name="y">The top position.</param>
    /// <param name="width">The label width.</param>
    /// <param name="height">The label height.</param>
    /// <param name="fontSize">The label font size.</param>
    /// <param name="alignment">The text alignment.</param>
    /// <returns>The authored label.</returns>
    private static TextMeshProUGUI CreateControlsText(
        Transform parent,
        string name,
        string caption,
        Color color,
        int x,
        int y,
        int width,
        int height,
        float fontSize,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft
    )
    {
        TextMeshProUGUI label = CreateTextLabel(name, parent);
        label.text = caption;
        label.color = color;
        label.fontSize = fontSize;
        label.alignment = alignment;
        SetSourceRect(label.rectTransform, x, y, width, height);
        return label;
    }

    /// <summary>
    /// Builds and wires the persistent Options navigation and confirmation controls.
    /// </summary>
    /// <param name="view">The Options view receiving the authored references.</param>
    /// <param name="contentRoot">The Options content root.</param>
    /// <param name="settingsPane">The settings pages and their shared action row.</param>
    /// <param name="textColor">The primary Options text color.</param>
    /// <param name="textDim">The secondary Options text color.</param>
    private static void BuildFooter(
        OptionsMenuView view,
        RectTransform contentRoot,
        RectTransform settingsPane,
        Color textColor,
        Color textDim
    )
    {
        RectTransform footerNavigation = CreateChildLayer("FooterNavigation", contentRoot);
        SetSourceRect(footerNavigation, 38, _footerNavigationStartY, 163, _footerNavigationHeight);
        Button backToGameButton = CreateMenuNavigationRow(
            "BackToGame",
            footerNavigation,
            "RESUME GAME",
            0,
            0,
            textDim,
            out _,
            out _
        );
        Button mainMenuButton = CreateMenuNavigationRow(
            "MainMenu",
            footerNavigation,
            "MAIN MENU",
            0,
            _navigationRowStride,
            textDim,
            out _,
            out _
        );
        Button quitButton = CreateMenuNavigationRow(
            "Quit",
            footerNavigation,
            "QUIT",
            0,
            2 * _navigationRowStride,
            textDim,
            out _,
            out _
        );
        RectTransform settingsActions = CreateChildLayer("SettingsActions", settingsPane);
        SetSourceRect(
            settingsActions,
            0,
            _settingsContentHeight,
            _optionsPageWidth,
            _settingsFooterHeight
        );
        TextMeshProUGUI settingsStatus = CreateTextLabel(
            "SettingsStatusTextField",
            settingsActions
        );
        SetSourceRect(
            settingsStatus.rectTransform,
            _optionsContentInset,
            _settingsStatusPadding,
            _optionsPageWidth - 2 * _optionsContentInset,
            _settingsStatusHeight
        );
        settingsStatus.fontSize = 10;
        settingsStatus.alignment = TextAlignmentOptions.Midline;
        settingsStatus.textWrappingMode = TextWrappingModes.Normal;
        settingsStatus.overflowMode = TextOverflowModes.Ellipsis;
        settingsStatus.gameObject.SetActive(false);

        Button defaultsButton = CreateMenuActionButton(
            settingsActions,
            "DefaultsButton",
            "APPLY DEFAULTS",
            72,
            textColor,
            114
        );
        Button applyButton = CreateMenuActionButton(
            settingsActions,
            "ApplyButton",
            "APPLY",
            196,
            textColor
        );
        UILayout.SetSourcePosition((RectTransform)defaultsButton.transform, 72, _settingsFooterGap);
        UILayout.SetSourcePosition((RectTransform)applyButton.transform, 196, _settingsFooterGap);
        ConfirmationDialogView confirmDialog = CommonUIPrefabBuilder.InstantiateConfirmationDialog(
            contentRoot
        );
        confirmDialog.gameObject.name = "ConfirmDialog";
        confirmDialog.transform.SetAsLastSibling();
        confirmDialog.gameObject.SetActive(false);
        ConfigureOptionsNavigationLayout(
            footerNavigation,
            backToGameButton,
            mainMenuButton,
            quitButton
        );

        AssignReference(view, "_backToGameButton", backToGameButton);
        AssignReference(view, "_mainMenuButton", mainMenuButton);
        AssignReference(view, "_quitButton", quitButton);
        AssignReference(view, "_settingsActions", settingsActions.gameObject);
        AssignReference(view, "_settingsStatusTextField", settingsStatus);
        AssignReference(view, "_applyButton", applyButton);
        AssignReference(view, "_defaultsButton", defaultsButton);
        AssignReference(view, "_confirmDialog", confirmDialog);
    }

    /// <summary>
    /// Appends a section header using the shared Options-page vertical rhythm.
    /// </summary>
    /// <param name="parent">The page container.</param>
    /// <param name="name">The header object name.</param>
    /// <param name="caption">The header caption.</param>
    /// <param name="accent">The accent color.</param>
    /// <param name="nextRowY">The shared page-layout cursor.</param>
    /// <returns>The header text field.</returns>
    private static TextMeshProUGUI AppendOptionsSectionHeader(
        RectTransform parent,
        string name,
        string caption,
        Color accent,
        ref int nextRowY
    )
    {
        if (nextRowY != _optionsPageTopInset)
            nextRowY += _optionsSectionSpacing;

        TextMeshProUGUI header = CreateOptionsSectionHeader(
            parent,
            name,
            caption,
            nextRowY,
            accent
        );
        nextRowY += _optionsSectionHeaderStride;
        return header;
    }

    /// <summary>
    /// Creates the navigation layout.
    /// </summary>
    /// <param name="navigationRoot">The navigation root.</param>
    /// <param name="backToGameButton">The back to game button.</param>
    /// <param name="mainMenuButton">The main menu button.</param>
    /// <param name="quitButton">The quit button.</param>
    private static void ConfigureOptionsNavigationLayout(
        RectTransform navigationRoot,
        Button backToGameButton,
        Button mainMenuButton,
        Button quitButton
    )
    {
        VerticalLayoutGroup layout = navigationRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.spacing = _navigationRowSpacing;
        layout.childAlignment = TextAnchor.LowerLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        for (int index = 0; index < navigationRoot.childCount; index++)
        {
            Transform child = navigationRoot.GetChild(index);
            bool navigationChild =
                child == backToGameButton.transform
                || child == mainMenuButton.transform
                || child == quitButton.transform;
            LayoutElement element = child.gameObject.AddComponent<LayoutElement>();
            element.ignoreLayout = !navigationChild;
            if (navigationChild)
            {
                element.preferredWidth = 163f;
                element.preferredHeight = _navigationRowHeight;
            }
        }
    }

    /// <summary>
    /// Creates a display setting row.
    /// </summary>
    /// <param name="parent">The Options-page container.</param>
    /// <param name="name">The row object-name prefix.</param>
    /// <param name="caption">The row caption.</param>
    /// <param name="y">The source-space row top.</param>
    /// <param name="prevButton">Receives the previous-step button.</param>
    /// <param name="nextButton">Receives the next-step button.</param>
    /// <param name="fieldX">The selector's source-space left edge.</param>
    /// <param name="fieldWidth">The selector's source-space width, including arrow buttons.</param>
    /// <param name="textInset">The text's inset from each selector edge.</param>
    /// <returns>The value text field.</returns>
    private static TextMeshProUGUI CreateOptionsFieldRow(
        RectTransform parent,
        string name,
        string caption,
        int y,
        out Button prevButton,
        out Button nextButton,
        int fieldX = 194,
        int fieldWidth = 155,
        int textInset = 24
    )
    {
        TextMeshProUGUI labelField = CreateTextLabel($"{name}Label", parent);
        labelField.text = caption;
        labelField.color = new Color(0.875f, 0.910f, 0.941f);
        labelField.fontSize = 11;
        labelField.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(labelField.rectTransform, _optionsContentInset, y + 2, 150, 14);

        CreateSlicedImage(
            $"{name}Badge",
            parent,
            _menuBadgeAddress,
            _badgeBorder,
            fieldX,
            y,
            fieldWidth,
            _optionsFieldRowHeight,
            Color.white
        );
        int previousWidth = (fieldWidth + 1) / 2;
        int nextWidth = fieldWidth - previousWidth;
        prevButton = CreateOptionsStepperButton(
            parent,
            $"{name}Prev",
            "<",
            fieldX,
            y,
            previousWidth,
            false
        );
        TextMeshProUGUI valueField = CreateTextLabel($"{name}Value", parent);
        valueField.text = "-";
        valueField.color = new Color(0.875f, 0.910f, 0.941f);
        valueField.fontSize = 10;
        valueField.alignment = TextAlignmentOptions.Midline;
        valueField.overflowMode = TextOverflowModes.Ellipsis;
        valueField.raycastTarget = false;
        SetSourceRect(
            valueField.rectTransform,
            fieldX + textInset,
            y,
            fieldWidth - textInset * 2,
            _optionsFieldRowHeight
        );
        nextButton = CreateOptionsStepperButton(
            parent,
            $"{name}Next",
            ">",
            fieldX + previousWidth,
            y,
            nextWidth,
            true
        );
        OverflowTextTooltip tooltip = valueField.gameObject.AddComponent<OverflowTextTooltip>();
        tooltip.Configure(valueField);
        prevButton
            .gameObject.AddComponent<OverflowTextTooltipTrigger>()
            .Configure(tooltip, valueField.rectTransform);
        nextButton
            .gameObject.AddComponent<OverflowTextTooltipTrigger>()
            .Configure(tooltip, valueField.rectTransform);
        return valueField;
    }

    /// <summary>
    /// Appends a stepped field using the shared Options-page vertical rhythm.
    /// </summary>
    /// <param name="parent">The page container.</param>
    /// <param name="name">The row object-name prefix.</param>
    /// <param name="caption">The row caption.</param>
    /// <param name="nextRowY">The shared page-layout cursor.</param>
    /// <param name="prevButton">Receives the previous-step button.</param>
    /// <param name="nextButton">Receives the next-step button.</param>
    /// <param name="fieldWidth">The selector width within the content viewport.</param>
    /// <returns>The value text field.</returns>
    private static TextMeshProUGUI AppendOptionsFieldRow(
        RectTransform parent,
        string name,
        string caption,
        ref int nextRowY,
        out Button prevButton,
        out Button nextButton,
        int fieldWidth = 155
    )
    {
        TextMeshProUGUI value = CreateOptionsFieldRow(
            parent,
            name,
            caption,
            nextRowY,
            out prevButton,
            out nextButton,
            fieldWidth: fieldWidth
        );
        nextRowY += _optionsFieldRowStride;
        return value;
    }

    /// <summary>
    /// Appends and indexes one Graphics setting using the shared stepped-field component.
    /// </summary>
    /// <param name="parent">The Graphics-page content container.</param>
    /// <param name="setting">The setting represented by the row.</param>
    /// <param name="caption">The displayed row caption.</param>
    /// <param name="nextRowY">The shared page-layout cursor.</param>
    /// <param name="valueFields">The setting-indexed value fields.</param>
    /// <param name="previousButtons">The setting-indexed previous-step buttons.</param>
    /// <param name="nextButtons">The setting-indexed next-step buttons.</param>
    private static void AppendGraphicsFieldRow(
        RectTransform parent,
        UserGraphicsSetting setting,
        string caption,
        ref int nextRowY,
        TextMeshProUGUI[] valueFields,
        Button[] previousButtons,
        Button[] nextButtons
    )
    {
        int index = (int)setting;
        valueFields[index] = AppendOptionsFieldRow(
            parent,
            setting.ToString(),
            caption,
            ref nextRowY,
            out previousButtons[index],
            out nextButtons[index],
            _graphicsFieldWidth
        );
    }

    /// <summary>
    /// Creates a directly editable integer setting row.
    /// </summary>
    /// <param name="parent">The Options-page container.</param>
    /// <param name="name">The row object-name prefix.</param>
    /// <param name="caption">The row caption.</param>
    /// <param name="y">The source-space row top.</param>
    /// <param name="badgeImage">Receives the numeric-field background.</param>
    /// <returns>The configured integer input field.</returns>
    private static TMP_InputField CreateOptionsNumericFieldRow(
        RectTransform parent,
        string name,
        string caption,
        int y,
        out Image badgeImage
    )
    {
        const int fieldX = 293;
        const int fieldWidth = 56;
        const int inputInset = 4;
        TextMeshProUGUI labelField = CreateTextLabel($"{name}Label", parent);
        labelField.text = caption;
        labelField.color = new Color(0.875f, 0.910f, 0.941f);
        labelField.fontSize = 11;
        labelField.alignment = TextAlignmentOptions.MidlineLeft;
        SetSourceRect(labelField.rectTransform, 20, y + 2, 150, 14);

        badgeImage = CreateSlicedImage(
            $"{name}Badge",
            parent,
            _menuBadgeAddress,
            _badgeBorder,
            fieldX,
            y,
            fieldWidth,
            18,
            Color.white
        );
        TMP_InputField input = CreateTextInputField(
            $"{name}Input",
            parent,
            string.Empty,
            fieldX + inputInset,
            y,
            fieldWidth - inputInset * 2,
            18
        );
        input.contentType = TMP_InputField.ContentType.IntegerNumber;
        input.characterValidation = TMP_InputField.CharacterValidation.Integer;
        input.characterLimit = 10;
        UILayout.ConfigureCenteredNumericInput(input, new Color(0.875f, 0.910f, 0.941f), 10f, 0, 1);
        return input;
    }

    /// <summary>
    /// Creates a display setting step button.
    /// </summary>
    /// <param name="parent">The row container.</param>
    /// <param name="name">The button object name.</param>
    /// <param name="glyph">The chevron glyph.</param>
    /// <param name="x">The source-space hotspot left.</param>
    /// <param name="y">The source-space hotspot top.</param>
    /// <param name="hitWidth">The full clickable width.</param>
    /// <param name="alignRight">Whether the glyph follows the hotspot's right edge.</param>
    /// <returns>The configured button.</returns>
    private static Button CreateOptionsStepperButton(
        Transform parent,
        string name,
        string glyph,
        int x,
        int y,
        int hitWidth,
        bool alignRight
    )
    {
        GameObject hotspot = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        hotspot.transform.SetParent(parent, false);
        Image hitArea = hotspot.GetComponent<Image>();
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;
        SetSourceRect(
            hotspot.GetComponent<RectTransform>(),
            x,
            y,
            hitWidth,
            _optionsFieldRowHeight
        );
        Button button = hotspot.AddComponent<Button>();
        button.targetGraphic = hitArea;
        button.transition = Selectable.Transition.None;
        TextMeshProUGUI glyphText = CreateTextLabel("Glyph", hotspot.transform);
        glyphText.text = glyph;
        glyphText.color = new Color(0.373f, 0.659f, 0.925f);
        glyphText.fontSize = 10;
        glyphText.alignment = TextAlignmentOptions.Midline;
        SetSourceRect(glyphText.rectTransform, 0, 0, 26, _optionsFieldRowHeight);
        glyphText.rectTransform.anchorMin =
            glyphText.rectTransform.anchorMax =
            glyphText.rectTransform.pivot =
                new Vector2(alignRight ? 1 : 0, 1);
        ApplyOptionsButtonFeedback(button, glyphText);
        return button;
    }

    /// <summary>
    /// Creates an Options slider with an authored thumb.
    /// </summary>
    /// <param name="parent">The Options page container.</param>
    /// <param name="name">The slider object name.</param>
    /// <param name="x">The source-space slider left.</param>
    /// <param name="y">The source-space slider top.</param>
    /// <param name="width">The source-space track width.</param>
    /// <param name="height">The minimum pointer target height.</param>
    /// <returns>The configured slider view.</returns>
    private static NormalizedSliderView CreateOptionsSlider(
        Transform parent,
        string name,
        int x,
        int y,
        int width,
        int height = 0
    )
    {
        Texture2D knobTexture = LoadTexture(_optionsKnobAddress);
        Vector2Int knobSize =
            knobTexture != null
                ? UILayout.GetTextureSourceSize(knobTexture)
                : new Vector2Int(10, 10);

        GameObject root = new GameObject(
            name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),
            typeof(Slider),
            typeof(NormalizedSliderView)
        );
        root.transform.SetParent(parent, false);
        height = Mathf.Max(height, knobSize.y);
        SetSourceRect(root.GetComponent<RectTransform>(), x, y, width, height);

        Image hitArea = root.GetComponent<Image>();
        hitArea.color = Color.clear;
        hitArea.raycastTarget = true;

        RectTransform trackBand = CreateChildLayer("TrackBand", root.transform);
        SetSourceRect(trackBand, 0, Mathf.Max(0, (height - 4) / 2), width, 4);
        GameObject trackBackground = new GameObject(
            "TrackBackground",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        trackBackground.transform.SetParent(trackBand, false);
        Image trackImage = trackBackground.GetComponent<Image>();
        trackImage.color = new Color(0.180f, 0.220f, 0.275f);
        trackImage.raycastTarget = false;
        FillParent(trackBackground.GetComponent<RectTransform>());
        RectTransform fillArea = CreateChildLayer("FillArea", trackBand);
        FillParent(fillArea);
        Image fillImage = fillArea.gameObject.AddComponent<Image>();
        fillImage.color = new Color(0.373f, 0.659f, 0.925f);
        fillImage.raycastTarget = false;

        GameObject thumb = new GameObject(
            "ThumbImage",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(RawImage)
        );
        thumb.transform.SetParent(root.transform, false);
        RawImage thumbImage = thumb.GetComponent<RawImage>();
        thumbImage.texture = knobTexture;
        thumbImage.raycastTarget = true;
        AttachTextureBinding(thumbImage, _optionsKnobAddress);
        SetSourceRect(thumbImage.rectTransform, 0, 0, knobSize.x, knobSize.y);

        Slider slider = root.GetComponent<Slider>();
        slider.enabled = true;
        slider.minValue = 0f;
        slider.maxValue = 1f;
        slider.wholeNumbers = false;
        slider.direction = Slider.Direction.LeftToRight;
        slider.fillRect = fillArea;
        slider.handleRect = null;
        slider.targetGraphic = null;
        slider.transition = Selectable.Transition.None;

        NormalizedSliderView view = EnableRuntimeComponent(
            root.GetComponent<NormalizedSliderView>()
        );
        AssignReference(view, "slider", slider);
        AssignReference(view, "thumbImage", thumbImage);
        return view;
    }

    /// <summary>
    /// Creates a Boolean option row.
    /// </summary>
    /// <param name="parent">The page container.</param>
    /// <param name="name">The row object name.</param>
    /// <param name="optionIndex">The page-owned option index the row toggles.</param>
    /// <param name="label">The row caption.</param>
    /// <param name="x">The source-space row left.</param>
    /// <param name="y">The source-space row top.</param>
    /// <param name="sharedLabel">The sortable bar's label when creating only its enable control.</param>
    /// <returns>The configured toggle-row view.</returns>
    private static OptionsToggleRowView CreateOptionsToggleRow(
        Transform parent,
        string name,
        int optionIndex,
        string label,
        int x,
        int y,
        TextMeshProUGUI sharedLabel = null
    )
    {
        RectTransform root = CreateChildLayer(name, parent);
        int width = sharedLabel == null ? 330 : OptionsMenuView.ModEnableWidth;
        int height = sharedLabel == null ? 14 : SortableRowView.RowHeight;
        SetSourceRect(root, x, y, width, height);
        OptionsToggleRowView view = EnableRuntimeComponent(
            root.gameObject.AddComponent<OptionsToggleRowView>()
        );

        TextMeshProUGUI labelField = sharedLabel;
        if (labelField == null)
        {
            labelField = CreateTextLabel("LabelTextField", root);
            labelField.text = label;
            labelField.color = new Color(0.875f, 0.910f, 0.941f);
            labelField.fontSize = 11;
            labelField.alignment = TextAlignmentOptions.MidlineLeft;
            SetSourceRect(labelField.rectTransform, 0, 0, 220, 14);
        }

        GameObject toggle = new GameObject(
            "ToggleImage",
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image)
        );
        toggle.transform.SetParent(root, false);
        Image toggleImage = toggle.GetComponent<Image>();
        toggleImage.sprite = LoadSprite(_optionsToggleOffAddress, Vector4.zero);
        toggleImage.type = Image.Type.Simple;
        toggleImage.raycastTarget = true;
        ContentSpriteBinding toggleBinding = toggle.AddComponent<ContentSpriteBinding>();
        toggleBinding.SetAddress(_optionsToggleOffAddress);
        SetSourceRect(toggle.GetComponent<RectTransform>(), width - 31, (height - 14) / 2, 30, 14);
        Button button = toggle.AddComponent<Button>();
        button.targetGraphic = toggleImage;
        button.transition = Selectable.Transition.None;

        TextMeshProUGUI stateField = CreateTextLabel("StateTextField", root);
        stateField.text = "ON";
        stateField.color = new Color(0.875f, 0.910f, 0.941f);
        stateField.fontSize = 9;
        stateField.alignment = TextAlignmentOptions.MidlineRight;
        int stateWidth = Mathf.Min(50, width - 41);
        SetSourceRect(stateField.rectTransform, width - 41 - stateWidth, 0, stateWidth, height);

        AssignInt(view, "_optionIndex", optionIndex);
        AssignReference(view, "_toggleImage", toggleImage);
        AssignReference(view, "_offSprite", LoadSprite(_optionsToggleOffAddress, Vector4.zero));
        AssignReference(view, "_onSprite", LoadSprite(_optionsToggleOnAddress, Vector4.zero));
        AssignString(view, "_offSpriteAddress", _optionsToggleOffAddress);
        AssignString(view, "_onSpriteAddress", _optionsToggleOnAddress);
        AssignReference(view, "_button", button);
        AssignReference(view, "_labelTextField", labelField);
        AssignReference(view, "_stateTextField", stateField);
        return view;
    }

    /// <summary>
    /// Creates a rectangular child layer stretched across its parent.
    /// </summary>
    /// <param name="name">The generated object name.</param>
    /// <param name="parent">The layer's parent.</param>
    /// <returns>The generated rectangle.</returns>
    private static RectTransform CreateChildLayer(string name, Transform parent)
    {
        RectTransform rect = CreateLayer(name, parent).GetComponent<RectTransform>();
        FillParent(rect);
        return rect;
    }

    /// <summary>
    /// Assigns object references to a serialized array field.
    /// </summary>
    /// <typeparam name="T">The referenced Unity object type.</typeparam>
    /// <param name="target">The component containing the serialized field.</param>
    /// <param name="propertyName">The serialized array field name.</param>
    /// <param name="values">The references to assign.</param>
    private static void AssignReferenceArray<T>(
        UnityEngine.Object target,
        string propertyName,
        IReadOnlyList<T> values
    )
        where T : UnityEngine.Object
    {
        SerializedObject serializedObject = new SerializedObject(target);
        SerializedProperty property = FindRequiredProperty(target, serializedObject, propertyName);
        property.arraySize = values.Count;
        for (int index = 0; index < values.Count; index++)
            property.GetArrayElementAtIndex(index).objectReferenceValue = values[index];

        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>
    /// Assigns an integer to a serialized component field.
    /// </summary>
    /// <param name="target">The component containing the serialized field.</param>
    /// <param name="propertyName">The serialized field name.</param>
    /// <param name="value">The integer to assign.</param>
    private static void AssignInt(UnityEngine.Object target, string propertyName, int value)
    {
        SerializedObject serializedObject = new SerializedObject(target);
        FindRequiredProperty(target, serializedObject, propertyName).intValue = value;
        serializedObject.ApplyModifiedPropertiesWithoutUndo();
    }
}
