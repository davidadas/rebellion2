using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Messages;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Supplies representative content to exact gameplay windows displayed by the artwork editor.
/// </summary>
internal static class ContentEditorArtworkWindowPreviewRenderer
{
    private static readonly (EncyclopediaWindowTab Tab, string Button)[] _encyclopediaTabs =
    {
        (EncyclopediaWindowTab.AllDatabases, nameof(EncyclopediaWindowTheme.AllDatabasesButton)),
        (EncyclopediaWindowTab.Systems, nameof(EncyclopediaWindowTheme.SystemsButton)),
        (EncyclopediaWindowTab.Facilities, nameof(EncyclopediaWindowTheme.FacilityButton)),
        (EncyclopediaWindowTab.Personnel, nameof(EncyclopediaWindowTheme.PersonnelButton)),
        (EncyclopediaWindowTab.Ships, nameof(EncyclopediaWindowTheme.ShipButton)),
        (EncyclopediaWindowTab.Troops, nameof(EncyclopediaWindowTheme.TroopButton)),
        (EncyclopediaWindowTab.Missions, nameof(EncyclopediaWindowTheme.MissionsButton)),
    };

    /// <summary>
    /// Runs the copied window's normal render path with selected-faction artwork.
    /// </summary>
    /// <param name="window">The copied gameplay-window root.</param>
    /// <param name="content">The representative records and artwork for the selected pack.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="selectedField">The artwork whose control should be displayed.</param>
    /// <param name="previewPanel">The named mode when one prefab represents multiple panels.</param>
    /// <param name="showDisabled">Whether to show the disabled state of the preview controls.</param>
    internal static void Render(
        RectTransform window,
        ContentEditorArtworkPreviewContent content,
        FactionTheme theme,
        ContentAssets assets,
        ContentPackEditorField selectedField = null,
        string previewPanel = null,
        bool showDisabled = false
    )
    {
        if (window.TryGetComponent(out GalaxyMapView map))
        {
            RenderGalaxyMap(map, content, theme, content.GetNeutralGalaxyBackground(), assets);
            return;
        }

        if (window.TryGetComponent(out GalacticInformationDisplayView display))
        {
            RenderGalacticInformationDisplay(display, theme, assets, selectedField);
            return;
        }
        if (window.TryGetComponent(out ConfirmDialogWindowView confirmation))
        {
            var authored = confirmation.GetAuthoredArtwork();
            confirmation.Render(
                new ConfirmDialogWindowRenderData(
                    0,
                    0,
                    GetTexture(assets, theme.ConfirmDialogTheme?.BackgroundImagePath)
                        ?? authored.Background,
                    GetTexture(assets, theme.ConfirmDialogTheme?.MoveTitleImagePath)
                        ?? authored.Title,
                    new[] { "Move this unit?" }
                ),
                takeFocus: false
            );
            return;
        }

        Texture2D title = GetFactionMask(
            assets,
            theme.WindowTitleTheme?.ActiveImagePath,
            theme,
            FactionMaskColor.ActiveWindowTitleColorHex
        );
        StrategyHudView hud = window.GetComponentInChildren<StrategyHudView>(true);
        if (hud != null)
        {
            RenderTacticalInterface(hud, theme, assets);
            RenderGalaxyMap(
                window.GetComponentInChildren<GalaxyMapView>(true),
                content,
                theme,
                theme.GalaxyBackground,
                assets
            );
            RenderStrategyAdvisors(window, theme.StrategyAdvisor, assets);
            RenderStrategyContextMenu(
                window.GetComponentInChildren<ContextMenuView>(true),
                theme,
                assets
            );
            return;
        }
        if (window.TryGetComponent(out DefenseWindowView defense))
        {
            DefenseWindowTheme windowTheme = theme.StrategyWindows?.Defense;
            defense.ApplyLayout(windowTheme?.Layout);
            var personnel = content.GetEntities("Officer", 2).ToList();
            if (personnel.Count < 2)
                personnel.AddRange(content.GetEntities("SpecialForce", 2 - personnel.Count));
            string control = selectedField?.XmlElement.Parent?.Name.LocalName;
            DefenseWindowTab activeTab = control switch
            {
                "TroopTab" or "TroopTabArea" => DefenseWindowTab.Regiments,
                "FighterTab" or "FighterTabArea" => DefenseWindowTab.Starfighters,
                "ShieldTab" or "ShieldTabArea" => DefenseWindowTab.Shields,
                "BatteryTab" or "BatteryTabArea" => DefenseWindowTab.Batteries,
                _ => DefenseWindowTab.Personnel,
            };
            if (activeTab is DefenseWindowTab.Shields or DefenseWindowTab.Batteries)
                personnel.Clear();
            else if (activeTab != DefenseWindowTab.Personnel)
                personnel = content
                    .GetEntities(
                        activeTab == DefenseWindowTab.Regiments ? "Regiment"
                            : activeTab == DefenseWindowTab.Starfighters ? "Starfighter"
                            : "Building",
                        2
                    )
                    .ToList();
            DefenseWindowTabRenderData[] tabs = DefenseWindowRenderData
                .OrderedTabs.Select(tab =>
                {
                    WindowTabImageTheme tabTheme = tab switch
                    {
                        DefenseWindowTab.Personnel => windowTheme?.PersonnelTab,
                        DefenseWindowTab.Regiments => windowTheme?.TroopTab,
                        DefenseWindowTab.Starfighters => windowTheme?.FighterTab,
                        DefenseWindowTab.Shields => windowTheme?.ShieldTab,
                        DefenseWindowTab.Batteries => windowTheme?.BatteryTab,
                        _ => null,
                    };
                    return CreateTab(tab, tabTheme, tab == activeTab, assets);
                })
                .ToArray();
            Texture2D background = GetTexture(assets, windowTheme?.PersonnelBackgroundImagePath);
            defense.Render(
                new DefenseWindowRenderData(
                    0,
                    0,
                    title,
                    "Preview system",
                    activeTab,
                    activeTab.ToString(),
                    string.Empty,
                    tabs,
                    personnel
                        .Select(
                            (entity, index) =>
                                CreateUnitCard(
                                    entity.Name,
                                    index == 0 ? theme.GetHighlightTextColor() : Color.white,
                                    background,
                                    entity.SmallTexture,
                                    index == 0
                                        ? GetFactionMask(
                                            assets,
                                            windowTheme?.SelectionImagePath,
                                            theme,
                                            FactionMaskColor.SelectionColorHex
                                        )
                                        : null
                                )
                        )
                        .ToArray()
                )
            );
            return;
        }

        if (window.TryGetComponent(out FleetWindowView fleet))
        {
            FleetWindowTheme windowTheme = theme.StrategyWindows?.Fleet;
            fleet.ApplyLayout(windowTheme?.Layout);
            UnitTileIcons icons = theme.PlanetOverlayTheme?.UnitTileIcons;
            IReadOnlyList<ContentEditorArtworkPreviewEntity> ships = content.GetEntities(
                "CapitalShip",
                2
            );
            FleetWindowTab activeTab = selectedField?.XmlElement.Parent?.Name.LocalName switch
            {
                "Starfighters" or "StarfightersTabArea" => FleetWindowTab.Starfighters,
                "Regiments" or "RegimentsTabArea" => FleetWindowTab.Regiments,
                "Officers" or "PersonnelTabArea" => FleetWindowTab.Personnel,
                _ => FleetWindowTab.CapitalShips,
            };
            if (activeTab != FleetWindowTab.CapitalShips)
                ships = content.GetEntities(
                    activeTab == FleetWindowTab.Starfighters ? "Starfighter"
                        : activeTab == FleetWindowTab.Regiments ? "Regiment"
                        : "Officer",
                    2
                );
            Texture2D detailBackground = GetTexture(assets, windowTheme?.DetailBackgroundImagePath);
            Texture2D banner = GetTexture(assets, windowTheme?.BannerImagePath);
            Texture2D detailSelection = GetFactionMask(
                assets,
                icons?.FleetDetailSelectionImagePath,
                theme,
                FactionMaskColor.SelectionColorHex
            );
            Texture2D constructionBackground = GetTexture(
                assets,
                icons?.FleetConstructionSmallImagePath
            );
            FleetWindowTabRenderData[] tabs = FleetWindowRenderData
                .OrderedTabs.Select(tab =>
                {
                    WindowTabImageTheme tabTheme = tab switch
                    {
                        FleetWindowTab.CapitalShips => windowTheme?.Tabs?.CapitalShips,
                        FleetWindowTab.Starfighters => windowTheme?.Tabs?.Starfighters,
                        FleetWindowTab.Regiments => windowTheme?.Tabs?.Regiments,
                        FleetWindowTab.Personnel => windowTheme?.Tabs?.Officers,
                        _ => null,
                    };
                    Texture2D normal = GetTexture(
                        assets,
                        tab == activeTab ? tabTheme?.ActiveImagePath : tabTheme?.InactiveImagePath
                    );
                    return new FleetWindowTabRenderData(
                        tab,
                        normal,
                        GetTexture(assets, tabTheme?.ActiveImagePath) ?? normal
                    );
                })
                .ToArray();
            fleet.Render(
                new FleetWindowRenderData(
                    0,
                    0,
                    title,
                    "Preview system",
                    detailBackground,
                    CreateFleetRows(ships, icons, theme, assets),
                    activeTab,
                    0,
                    true,
                    banner,
                    null,
                    null,
                    "First fleet",
                    theme.GetHighlightTextColor(),
                    true,
                    "8",
                    "12",
                    tabs,
                    ships
                        .Select(
                            (ship, index) =>
                                CreateUnitCard(
                                    ship.Name,
                                    index == 0 ? theme.GetHighlightTextColor() : Color.white,
                                    index == 1 ? constructionBackground : null,
                                    ship.SmallTexture,
                                    index == 0 ? detailSelection : null
                                )
                        )
                        .ToArray(),
                    -1,
                    -1,
                    string.Empty
                )
            );
            BindFleetPreviewImages(fleet);
            return;
        }

        if (window.TryGetComponent(out FacilityWindowView facility))
        {
            FacilityWindowTheme windowTheme = theme.StrategyWindows?.Facility;
            facility.ApplyLayout(windowTheme?.Layout);
            ContentEditorArtworkPreviewEntity ship = content.GetFirst("CapitalShip");
            ContentEditorArtworkPreviewEntity regiment = content.GetFirst("Regiment");
            IReadOnlyList<ContentEditorArtworkPreviewEntity> buildings = content.GetEntities(
                "Building",
                3
            );
            ContentEditorArtworkPreviewEntity building =
                buildings.FirstOrDefault() ?? ContentEditorArtworkPreviewEntity.Empty;
            ManufacturingLaneStateTheme laneTheme = theme
                .PlanetWindowTheme
                ?.BuildingsPane
                ?.ManufacturingLaneState;
            Texture2D controlNormal = GetTexture(assets, windowTheme?.ControlTab?.ActiveImagePath);
            Texture2D controlPressed = GetTexture(
                assets,
                windowTheme?.ControlTab?.InactiveImagePath
            );
            Texture2D activeLane = GetFactionMask(
                assets,
                laneTheme?.ActiveImagePath,
                theme,
                FactionMaskColor.ActiveBuildingPaneColorHex
            );
            Texture2D inactiveLane = GetFactionMask(
                assets,
                laneTheme?.InactiveImagePath,
                theme,
                FactionMaskColor.InactiveBuildingPaneColorHex
            );
            FacilityWindowTab facilityTab = selectedField?.XmlElement.Parent?.Name.LocalName switch
            {
                "InventoryArea" or "InventoryTitleArea" or "ShipyardTabArea" =>
                    FacilityWindowTab.Shipyards,
                "TroopTabArea" => FacilityWindowTab.Training,
                "ConstructionTabArea" => FacilityWindowTab.Construction,
                "RefineryTabArea" => FacilityWindowTab.Refineries,
                "MineTabArea" => FacilityWindowTab.Mines,
                _ => FacilityWindowTab.Manufacturing,
            };
            facility.Render(
                new FacilityWindowRenderData(
                    0,
                    0,
                    title,
                    "Preview system",
                    facilityTab,
                    FacilityWindowRenderData
                        .OrderedTabs.Select(tab => new FacilityWindowTabRenderData(
                            tab,
                            tab == facilityTab
                                ? FacilityWindowTabState.Active
                                : FacilityWindowTabState.Inactive
                        ))
                        .ToArray(),
                    controlNormal,
                    controlPressed ?? controlNormal,
                    facilityTab == FacilityWindowTab.Manufacturing
                        ? new[]
                        {
                            CreateManufacturingLane(
                                activeLane,
                                ship.SmallTexture,
                                "Shipyards",
                                ship.Name
                            ),
                            CreateManufacturingLane(
                                inactiveLane,
                                regiment.SmallTexture,
                                "Training facilities",
                                regiment.Name
                            ),
                            CreateManufacturingLane(
                                inactiveLane,
                                building.SmallTexture,
                                "Construction yards",
                                building.Name
                            ),
                        }
                        : System.Array.Empty<ManufacturingLaneCardRenderData>(),
                    "Inventory",
                    buildings
                        .Select(
                            (item, index) =>
                                new FacilityInventoryItemRenderData(item.SmallTexture, index == 0)
                        )
                        .ToArray(),
                    GetFactionMask(
                        assets,
                        windowTheme?.SelectionImagePath,
                        theme,
                        FactionMaskColor.SelectionColorHex
                    )
                )
            );
            return;
        }

        if (window.TryGetComponent(out ConstructionWindowView construction))
        {
            construction.ApplyLayout(theme.StrategyWindows?.Facility?.ConstructionLayout);
            IReadOnlyList<ContentEditorArtworkPreviewEntity> buildings = content.GetEntities(
                "Building",
                3
            );
            ContentEditorArtworkPreviewEntity selected =
                buildings.FirstOrDefault() ?? ContentEditorArtworkPreviewEntity.Empty;
            construction.Render(
                new ConstructionWindowRenderData(
                    0,
                    0,
                    title,
                    selected.DisplayTexture,
                    selected.Name,
                    2,
                    "120",
                    "8",
                    "6 days",
                    "8 days",
                    false,
                    !showDisabled,
                    buildings
                        .Select(item => new StrategyDropdownItemRenderData(
                            item.SmallTexture,
                            item.Name,
                            Color.white
                        ))
                        .ToArray()
                )
            );
            return;
        }

        if (window.TryGetComponent(out MissionsWindowView missions))
        {
            MissionsWindowTheme windowTheme = theme.StrategyWindows?.Missions;
            missions.ApplyLayout(windowTheme?.Layout);
            ContentPackEditorRecord targetPlanet = content.GetFirstPlanet();
            Texture2D targetTexture = GetTexture(
                assets,
                targetPlanet?.Element.Element("PlanetIconPath")?.Value
            );
            MissionParticipantRole activeRole = selectedField?.XmlElement.Parent?.Name.LocalName
                is "DecoysTab"
                    or "DecoysTabArea"
                ? MissionParticipantRole.Decoy
                : MissionParticipantRole.Agent;
            IReadOnlyList<ContentEditorArtworkPreviewEntity> officers = content.GetEntities(
                "Officer",
                2
            );
            Texture2D missionIcon = content.GetMissionIconTexture(
                MissionIconKeys.Diplomacy,
                small: true
            );
            Texture2D reconnaissanceIcon = content.GetMissionIconTexture(
                MissionIconKeys.Reconnaissance,
                small: true
            );
            Texture2D selection = GetFactionMask(
                assets,
                windowTheme?.SelectionImagePath,
                theme,
                FactionMaskColor.SelectionColorHex
            );
            missions.Render(
                new MissionsWindowRenderData(
                    0,
                    0,
                    title,
                    "Preview system",
                    activeRole,
                    0,
                    true,
                    targetPlanet?.Name ?? string.Empty,
                    targetTexture,
                    new[]
                    {
                        new MissionListRowRenderData("Diplomatic mission", missionIcon, selection),
                        new MissionListRowRenderData(
                            "Reconnaissance mission",
                            reconnaissanceIcon,
                            null
                        ),
                    },
                    MissionsWindowRenderData
                        .OrderedRoles.Select(role =>
                        {
                            WindowTabImageTheme tabTheme =
                                role == MissionParticipantRole.Agent
                                    ? windowTheme?.AgentsTab
                                    : windowTheme?.DecoysTab;
                            Texture2D normal = GetTexture(
                                assets,
                                role == activeRole
                                    ? tabTheme?.ActiveImagePath
                                    : tabTheme?.InactiveImagePath
                            );
                            return new MissionsWindowTabRenderData(
                                role,
                                normal,
                                GetTexture(assets, tabTheme?.ActiveImagePath) ?? normal
                            );
                        })
                        .ToArray(),
                    officers
                        .Select(officer => new MissionParticipantRowRenderData(
                            officer.Name,
                            Color.white,
                            null,
                            officer.SmallTexture
                        ))
                        .ToArray(),
                    targetIsPlanet: targetPlanet != null
                )
            );
            return;
        }

        if (window.TryGetComponent(out MissionCreateWindowView missionCreate))
        {
            MissionCreateWindowTheme windowTheme = theme.StrategyWindows?.MissionCreate;
            MissionCreateWindowTab activeTab =
                previewPanel == ContentEditorArtworkWindowPreview.MissionParticipantsPanel
                    ? MissionCreateWindowTab.Personnel
                    : MissionCreateWindowTab.Mission;
            ContentPackEditorRecord targetPlanet = content.GetFirstPlanet();
            IReadOnlyList<ContentEditorArtworkPreviewEntity> officers = content.GetEntities(
                "Officer",
                2
            );
            Texture2D missionIcon = content.GetMissionIconTexture(
                MissionIconKeys.Diplomacy,
                small: false
            );
            missionCreate.ApplyLayout(windowTheme?.Layout);
            missionCreate.Render(
                new MissionCreateWindowRenderData(
                    0,
                    0,
                    activeTab,
                    previewPanel == ContentEditorArtworkWindowPreview.MissionChoicesPanel,
                    !showDisabled,
                    GetTexture(assets, windowTheme?.TitleImagePath) ?? title,
                    "Diplomatic mission",
                    missionIcon,
                    targetPlanet?.Name,
                    GetTexture(assets, targetPlanet?.Element.Element("PlanetIconPath")?.Value),
                    targetPlanet != null,
                    GetTexture(assets, windowTheme?.AgentsHeaderImagePath),
                    GetTexture(assets, windowTheme?.DecoysHeaderImagePath),
                    MissionCreateWindowRenderData
                        .OrderedTabs.Select(tab =>
                        {
                            WindowTabImageTheme tabTheme =
                                tab == MissionCreateWindowTab.Mission
                                    ? windowTheme?.MissionTab
                                    : windowTheme?.PersonnelTab;
                            Texture2D normal = GetTexture(
                                assets,
                                tabTheme?.GetImagePath(enabled: true, active: tab == activeTab)
                            );
                            return new MissionCreateTabRenderData(
                                tab,
                                normal,
                                GetTexture(assets, tabTheme?.ActiveImagePath) ?? normal
                            );
                        })
                        .ToArray(),
                    new[]
                    {
                        new StrategyDropdownItemRenderData(
                            missionIcon,
                            "Diplomatic mission",
                            Color.white,
                            new MissionOddsRenderData(72, 18)
                        ),
                        new StrategyDropdownItemRenderData(
                            missionIcon,
                            "Reconnaissance mission",
                            Color.white,
                            new MissionOddsRenderData(64, 24)
                        ),
                    },
                    officers
                        .Take(1)
                        .Select(officer => new MissionParticipantRowRenderData(
                            officer.Name,
                            Color.white,
                            null,
                            officer.SmallTexture
                        ))
                        .ToArray(),
                    officers
                        .Skip(1)
                        .Take(1)
                        .Select(officer => new MissionParticipantRowRenderData(
                            officer.Name,
                            Color.white,
                            null,
                            officer.SmallTexture
                        ))
                        .ToArray(),
                    new MissionOddsRenderData(72, 18),
                    true,
                    GetTexture(assets, theme.StrategyCheckboxTheme?.FrameImagePath),
                    GetTexture(assets, theme.StrategyCheckboxTheme?.CheckMarkImagePath)
                )
            );
            return;
        }

        if (window.TryGetComponent(out StatusWindowView status))
        {
            StatusWindowTheme windowTheme = theme.StrategyWindows?.Status;
            status.ApplyLayout(
                windowTheme?.Layout,
                windowTheme?.InfoButton?.SourceLayout,
                windowTheme?.CloseButton?.SourceLayout
            );
            ContentEditorArtworkPreviewEntity ship = content.GetFirst("CapitalShip");
            status.Render(
                new StatusWindowRenderData(
                    0,
                    0,
                    GetTexture(assets, windowTheme?.BackgroundImagePath),
                    true,
                    showDisabled,
                    "Fleet status",
                    new[] { ship.DisplayTexture },
                    ship.Name,
                    new[]
                    {
                        new StatusWindowRowRenderData("Location", "Preview system"),
                        new StatusWindowRowRenderData("Producer", "Preview system", true),
                        new StatusWindowRowRenderData("Capital ships", "2"),
                        new StatusWindowRowRenderData("Starfighters", "6"),
                        new StatusWindowRowRenderData("Personnel", "3"),
                    }
                ),
                windowTheme,
                path => GetTexture(assets, path)
            );
            return;
        }

        if (window.TryGetComponent(out BattleAlertWindowView battleAlert))
        {
            BattleAlertWindowTheme windowTheme = theme.StrategyWindows?.BattleAlert;
            var resultPanel = ContentEditorArtworkWindowPreview.BattleResultPanels.FirstOrDefault(
                entry => entry.Name == previewPanel
            );
            if (
                previewPanel == ContentEditorContentSections.CombatResultsCategory
                || resultPanel.Name != null
            )
            {
                RenderBattleResult(
                    battleAlert,
                    content,
                    theme,
                    assets,
                    resultPanel.Name == null ? selectedField : null,
                    resultPanel.Name == null
                        ? null
                        : (resultPanel.Panel, resultPanel.Category, resultPanel.Planetary)
                );
                return;
            }
            battleAlert.ApplyLayout(windowTheme?.Layout);
            IReadOnlyList<ContentEditorArtworkPreviewEntity> ships = content.GetEntities(
                "CapitalShip",
                3
            );
            bool summary =
                selectedField?.MemberName
                    == nameof(BattleAlertWindowTheme.SummaryBackgroundImagePath)
                || selectedField?.Container?.Name.LocalName == "SummaryArea";
            battleAlert.RenderPending(
                Vector2Int.zero,
                GetTexture(
                    assets,
                    summary
                        ? windowTheme?.SummaryBackgroundImagePath
                        : windowTheme?.ListBackgroundImagePath
                ),
                GetTexture(assets, windowTheme?.FrameImagePath),
                theme.GetPrimaryColor(),
                new[]
                {
                    CreateBattleButton(windowTheme?.SummaryButton, assets),
                    CreateBattleButton(windowTheme?.FirstForcesButton, assets),
                    CreateBattleButton(windowTheme?.SecondForcesButton, assets),
                    CreateBattleButton(windowTheme?.SystemAssetsButton, assets),
                },
                new BattleAlertPendingRenderData(
                    summary ? BattleAlertPanel.Summary : BattleAlertPanel.FirstForces,
                    "Battle at Preview system",
                    "Friendly forces",
                    "Choose how these forces should respond.",
                    ships.Select(ship => new BattleAlertRowRenderData(
                        ship.Name,
                        ship.SmallTexture
                    )),
                    new[]
                    {
                        CreateBattleButton(windowTheme?.RetreatButton, assets),
                        CreateBattleButton(windowTheme?.AutoResolveButton, assets),
                        CreateBattleButton(windowTheme?.TakeCommandButton, assets, !showDisabled),
                    },
                    takeCommandUnavailableReason: showDisabled
                        ? "3D combat is unavailable for these forces."
                        : null
                )
            );
            return;
        }

        if (window.TryGetComponent(out MessagesWindowView messages))
        {
            MessagesWindowTheme windowTheme = theme.StrategyWindows?.Messages;
            messages.ApplyLayout(windowTheme?.Layout);
            ContentEditorArtworkPreviewEntity officer = content.GetFirst("Officer");
            string backgroundKey = selectedField?.XmlElement.Parent?.Element("Key")?.Value;
            Texture2D messageImage =
                backgroundKey != null
                    ? GetTexture(assets, windowTheme?.GetDetailImagePath(backgroundKey))
                    : officer.MessageTexture;
            MessagesCommandButtonRenderData close = CreateMessageButton(
                windowTheme?.CloseButton,
                assets
            );
            bool showList =
                previewPanel == ContentEditorArtworkWindowPreview.MessagesIndexPanelName;
            messages.Render(
                new MessagesWindowRenderData(
                    !showList,
                    Vector2Int.zero,
                    GetTexture(assets, windowTheme?.OverlayFrameImagePath),
                    new MessagesCommandBarRenderData(
                        GetTexture(assets, windowTheme?.ButtonStripImagePath),
                        close,
                        CreateMessageButton(windowTheme?.DisplayButton, assets),
                        CreateMessageButton(windowTheme?.IndexButton, assets),
                        CreateMessageButton(windowTheme?.SignalButton, assets),
                        CreateMessageButton(windowTheme?.SignalTargetButton, assets)
                    ),
                    showList
                        ? new MessagesIndexPanelRenderData(
                            MessagesTab.All,
                            "All messages",
                            MessagesWindowProjector.CreateTabRenderData(
                                assets.GetTexture,
                                windowTheme,
                                MessagesTab.All
                            ),
                            new[]
                            {
                                new MessageWindowRowRenderData(
                                    "preview-message-1",
                                    officer.Name,
                                    MessageType.Mission,
                                    false,
                                    true
                                ),
                            }
                        )
                        : null,
                    showList
                        ? null
                        : new MessagesDetailPanelRenderData(
                            "preview-message-1",
                            officer.Name,
                            "A mission team has returned.",
                            messageImage,
                            null,
                            GetTexture(
                                assets,
                                windowTheme?.GetNormalIconImagePath(MessageType.Mission)
                            ),
                            showDisabled,
                            showDisabled,
                            previewPanel
                                == ContentEditorArtworkWindowPreview.MissionResponsePanelName
                                || selectedField?.XmlElement.Parent?.Name.LocalName
                                    is nameof(MessagesWindowLayout.MissionChoiceTextArea)
                                        or nameof(MessagesWindowLayout.ContinueButtonArea)
                                        or nameof(MessagesWindowLayout.AbortButtonArea)
                        )
                )
            );
            return;
        }

        if (window.TryGetComponent(out FinderWindowView finder))
        {
            // Finder briefly disables its buttons, clearing the editor's keyboard selection.
            // Check the slot itself because the parent is hidden during layout measurement.
            GameObject focused = EventSystem.current?.currentSelectedGameObject;
            RenderFinder(finder, content, theme, assets, previewPanel);
            if (
                focused
                && EventSystem.current?.currentSelectedGameObject == null
                && focused.activeSelf
                && focused.transform.IsChildOf(window)
                && focused.TryGetComponent(out ContentEditorArtworkEditTarget target)
                && target.enabled
            )
                ContentEditorArtworkEditTarget.Select(target);
            return;
        }

        if (window.TryGetComponent(out EncyclopediaWindowView encyclopedia))
        {
            EncyclopediaWindowTheme windowTheme = theme.StrategyWindows?.Encyclopedia;
            encyclopedia.ApplyContentLayout(windowTheme?.Layout);
            ContentEditorArtworkPreviewEntity entry = content.GetFirst(
                "CapitalShip",
                "Officer",
                "Building"
            );
            bool showTopic =
                window.name == ContentEditorArtworkWindowPreview.EncyclopediaDetailWindowName;
            EncyclopediaWindowTab activeTab = _encyclopediaTabs
                .FirstOrDefault(item => item.Button == selectedField?.Container?.Name.LocalName)
                .Tab;
            EncyclopediaTabRenderData PreviewTab(EncyclopediaWindowTab tab)
            {
                EncyclopediaTabRenderData State(bool pressed) =>
                    EncyclopediaTabRenderData.FromTheme(
                        windowTheme,
                        tab,
                        pressed,
                        path => GetTexture(assets, path)
                    );

                var displayed = State(tab == activeTab);
                return displayed.Texture != null ? displayed : State(tab != activeTab);
            }

            encyclopedia.Render(
                new EncyclopediaWindowRenderData(
                    showTopic,
                    new EncyclopediaWindowFrameRenderData(
                        0,
                        0,
                        470,
                        331,
                        activeWindow: false,
                        theme.UseUpperButtonLayout,
                        GetTexture(assets, windowTheme?.OverlayFrameImagePath),
                        GetTexture(assets, windowTheme?.ButtonStripImagePath),
                        new[]
                        {
                            CreateEncyclopediaButton(
                                EncyclopediaWindowCommand.Close,
                                windowTheme?.CloseButton,
                                assets
                            ),
                            CreateEncyclopediaButton(
                                EncyclopediaWindowCommand.ShowTopic,
                                windowTheme?.TopicButton,
                                assets,
                                showTopic
                            ),
                            CreateEncyclopediaButton(
                                EncyclopediaWindowCommand.ShowIndex,
                                windowTheme?.IndexButton,
                                assets,
                                !showTopic
                            ),
                        }
                    ),
                    new EncyclopediaWindowIndexRenderData(
                        activeTab,
                        0,
                        string.Empty,
                        EncyclopediaWindowTabCatalog.GetTitle(activeTab),
                        Enumerable
                            .Range(0, EncyclopediaWindowTabCatalog.Count)
                            .Select(index => EncyclopediaWindowTabCatalog.GetTab(index))
                            .Select(PreviewTab)
                            .ToArray(),
                        new[]
                        {
                            new EncyclopediaWindowRowRenderData(
                                "content-editor-preview",
                                entry.Name,
                                true
                            ),
                        }
                    ),
                    new EncyclopediaWindowDetailRenderData(
                        entry.Name,
                        entry.EncyclopediaDescription,
                        entry.EncyclopediaTexture,
                        showDisabled,
                        showDisabled,
                        entry.EncyclopediaBackground
                    )
                )
            );
            const string path = "StrategyWindows.Encyclopedia.";
            BindThemeImage(window, "OverlayFrameImage", path + "OverlayFrameImagePath");
            BindThemeImage(window, "ButtonStripImage", path + "ButtonStripImagePath");
            string layout = theme.UseUpperButtonLayout ? "UpperLayout" : "LowerLayout";
            BindThemeButton(window, layout + "CloseButtonImage", path + "CloseButton", false);
            BindThemeButton(window, layout + "TopicButtonImage", path + "TopicButton", showTopic);
            BindThemeButton(window, layout + "IndexButtonImage", path + "IndexButton", !showTopic);
            if (!showTopic)
                foreach (var (tab, button) in _encyclopediaTabs)
                    BindThemeButton(
                        window,
                        $"{tab}TabButtonImage",
                        path + button,
                        tab == activeTab
                    );
            return;
        }

        if (window.TryGetComponent(out AdvisorReportWindowView advisor))
        {
            AdvisorReportWindowTheme windowTheme = theme.StrategyWindows?.AdvisorReport;
            advisor.ApplyLayout(windowTheme?.Layout);
            Texture2D galaxy = GetTexture(assets, windowTheme?.GalaxyImagePath);
            bool objectives =
                previewPanel == ContentEditorArtworkWindowPreview.AdvisorObjectivesPanel;
            var rows = objectives
                ? (
                    windowTheme?.Objectives?.AsEnumerable()
                    ?? Enumerable.Empty<AdvisorObjectiveTheme>()
                )
                    .Where(objective => objective != null)
                    .Select(objective => new AdvisorReportRowRenderData(
                        GetTexture(assets, objective.ImagePath),
                        string.IsNullOrEmpty(objective.TrueText)
                            ? objective.FalseText
                            : objective.TrueText,
                        string.Empty
                    ))
                    .DefaultIfEmpty(new AdvisorReportRowRenderData(null, "Objective", string.Empty))
                : new[]
                {
                    content.GetFirst("CapitalShip"),
                    content.GetFirst("Starfighter"),
                    content.GetFirst("Regiment"),
                }
                    .Where(unit => unit.SmallTexture != null)
                    .Select(unit => new AdvisorReportRowRenderData(
                        unit.SmallTexture,
                        "001",
                        unit.MaintenanceCost.ToString("D4")
                    ))
                    .DefaultIfEmpty(new AdvisorReportRowRenderData(null, "001", "0000"));
            advisor.Render(
                new AdvisorReportWindowRenderData(
                    0,
                    0,
                    objectives ? AdvisorReportMode.Objectives : AdvisorReportMode.GalaxyOverview,
                    GetTexture(assets, windowTheme?.BackgroundImagePath),
                    galaxy,
                    objectives ? "Objectives" : "Galaxy overview",
                    rows.ToArray()
                )
            );
            return;
        }
    }

    /// <summary>
    /// Renders the filter selector and opens the category that owns the selected artwork.
    /// </summary>
    /// <param name="view">The selector prefab used for the preview.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The pack's resolved artwork.</param>
    /// <param name="selectedField">The artwork being inspected.</param>
    private static void RenderGalacticInformationDisplay(
        GalacticInformationDisplayView view,
        FactionTheme theme,
        ContentAssets assets,
        ContentPackEditorField selectedField
    )
    {
        GalacticInformationDisplayTheme display = theme.GalacticInformationDisplay;
        if (display?.SelectorSourceLayout == null)
            return;

        XElement category = selectedField
            ?.XmlElement.Ancestors(nameof(GalacticInformationCategoryTheme))
            .FirstOrDefault();
        int activeCategory =
            category == null
                ? display.Categories.FindIndex(item => item.SubmenuSourceLayout != null)
                : category.ElementsBeforeSelf(category.Name).Count();
        GalacticInformationCategoryTheme active = display.Categories.ElementAtOrDefault(
            activeCategory
        );
        XElement filter = selectedField
            ?.XmlElement.Ancestors(nameof(GalacticInformationFilterTheme))
            .FirstOrDefault();
        int activeFilter = filter?.ElementsBeforeSelf(filter.Name).Count() ?? 0;
        GalacticInformationFilterMode mode =
            active?.Filters.ElementAtOrDefault(activeFilter)?.Mode
            ?? GalacticInformationFilterMode.DisplayOff;
        var state = new GalacticInformationDisplayState(true, activeCategory, -1, false, mode);
        GalacticInformationDisplayRenderData data = GalacticInformationDisplayProjector.Project(
            theme,
            assets.GetTexture,
            state
        );

        RectInt selector = data.SelectorBounds;
        Vector2Int min = selector.min;
        Vector2Int max = selector.max;
        foreach (GalacticInformationCategoryRenderData item in data.Categories)
        {
            if (item.Submenu == null)
                continue;
            min = Vector2Int.Min(min, selector.position + item.Submenu.Bounds.min);
            max = Vector2Int.Max(max, selector.position + item.Submenu.Bounds.max);
        }
        Vector2Int size = max - min;
        UILayout.SetSourceRect((RectTransform)view.transform, 0, 0, size.x, size.y);
        view.Render(data, -min);
    }

    /// <summary>
    /// Runs the exact strategy HUD render path with representative counters and the selected
    /// faction's tactical-interface artwork.
    /// </summary>
    /// <param name="hud">The nested gameplay HUD.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    private static void RenderTacticalInterface(
        StrategyHudView hud,
        FactionTheme theme,
        ContentAssets assets
    )
    {
        TacticalHUDLayout layout = theme.TacticalHUDLayout;
        SpriteSheetAnimationTheme save = theme.SaveIndicatorAnimation;
        Texture2D saveTexture = GetTexture(assets, save?.ImagePath);
        Color color = theme.GetPrimaryColor();
        hud.Render(
            new StrategyHudViewData(
                GetTexture(assets, layout?.ImagePath),
                CreateHudCounter("1204", color, layout?.TickCounterSourceLayout),
                CreateHudCounter("480", color, layout?.RawMaterialsSourceLayout),
                CreateHudCounter("315", color, layout?.RefinedMaterialsSourceLayout),
                CreateHudCounter("+92", color, layout?.MaintenanceSourceLayout),
                null,
                GetTexture(assets, layout?.SpeedIndicators?.MediumImagePath),
                GetSourceRect(layout?.SpeedIndicatorSourceLayout),
                GetSourceRect(layout?.SpeedContextSourceLayout),
                CreateHudButtons(layout?.Buttons, assets),
                CreateHudNotifications(layout?.MessageNotifications, assets),
                saveIndicatorText: "Autosaving...",
                saveIndicatorAnimation: saveTexture == null
                    ? null
                    : new SpriteSheetAnimationViewData(
                        saveTexture,
                        save.FrameCount,
                        save.Columns,
                        save.FramesPerSecond
                    ),
                saveIndicatorBounds: GetSourceRect(layout?.SaveIndicatorSourceLayout)
            )
        );
    }

    /// <summary>
    /// Opens a representative gameplay context menu so its faction-owned state icons are visible
    /// and editable on the strategy-view surface that actually consumes them.
    /// </summary>
    /// <param name="menu">The retained gameplay context-menu view.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    private static void RenderStrategyContextMenu(
        ContextMenuView menu,
        FactionTheme theme,
        ContentAssets assets
    )
    {
        if (menu == null)
            return;
        StrategyContextMenuTheme contextTheme = theme.StrategyContextMenuTheme;
        Texture2D arrowOff = GetTexture(assets, contextTheme?.ArrowOffImagePath);
        Texture2D arrowOn = GetTexture(assets, contextTheme?.ArrowOnImagePath);
        Texture2D checkMark = GetTexture(assets, contextTheme?.CheckMarkImagePath);
        StrategyMenuCommand move = new(StrategyMenuAction.Move, "Move", true);
        StrategyMenuCommand status = new(StrategyMenuAction.Status, "Status", true);
        StrategyMenuCommand submenu = new("Orders", true, new[] { move, status });
        menu.OpenAt(
            menu,
            510,
            180,
            120,
            new[]
            {
                new ContextMenuCommandItem(
                    submenu,
                    arrowOff,
                    arrowOn,
                    usesIconColumn: true,
                    centerNativeIcon: true,
                    submenuCommands: new[]
                    {
                        new ContextMenuCommandItem(move),
                        new ContextMenuCommandItem(status),
                    }
                ),
                new ContextMenuCommandItem(
                    new StrategyMenuCommand(StrategyMenuAction.Status, "Selected", true),
                    checkMark,
                    checkMark,
                    usesIconColumn: true,
                    centerNativeIcon: true,
                    selected: true,
                    selectionColors: new[] { (Color32)theme.GetPrimaryColor() }
                ),
                new ContextMenuCommandItem(
                    new StrategyMenuCommand(StrategyMenuAction.Encyclopedia, "Unavailable", false)
                ),
            },
            new ContextMenuView.ContextMenuVisuals(
                Color.white,
                theme.GetHighlightTextColor(),
                new Color32(128, 128, 128, 255)
            )
        );
        menu.RenderCurrent();
    }

    /// <summary>
    /// Runs the exact galaxy-map render path with representative normal, knowledge-state, and
    /// headquarters markers across the complete authored galaxy.
    /// </summary>
    /// <param name="map">The nested gameplay galaxy map.</param>
    /// <param name="content">The working pack's representative content.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="mapBackground">The artwork and placement of the galaxy backdrop.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    private static void RenderGalaxyMap(
        GalaxyMapView map,
        ContentEditorArtworkPreviewContent content,
        FactionTheme theme,
        GalaxyBackground mapBackground,
        ContentAssets assets
    )
    {
        if (map == null)
            return;
        GalaxyBackground factionBackground = theme.GalaxyBackground;
        PlanetIcons icons = factionBackground?.PlanetIcons;
        Texture2D backgroundTexture = GetTexture(assets, mapBackground?.ImagePath);
        RectInt? backgroundBounds = GalaxyMapProjector.GetBackgroundBounds(
            backgroundTexture,
            mapBackground?.SourcePosition
        );
        Texture2D headquarters = GetTexture(
            assets,
            theme.PlanetOverlayTheme?.GalaxyHeadquartersImagePath
        );
        Texture2D[] markerStates =
        {
            GetFactionMask(assets, icons?.Small, theme, FactionMaskColor.PlanetMarkerColorHex),
            GetFactionMask(assets, icons?.Medium, theme, FactionMaskColor.PlanetMarkerColorHex),
            GetFactionMask(assets, icons?.Large, theme, FactionMaskColor.PlanetMarkerColorHex),
            GetFactionMask(assets, icons?.XL, theme, FactionMaskColor.PlanetMarkerColorHex),
            GetTexture(assets, factionBackground?.UnexploredPlanetIconPath),
        };
        int planetIndex = 0;
        GalaxyMapClusterRenderData[] clusters = content
            .GetPlanetSectors()
            .Select(sector =>
            {
                GalaxyMapStarRenderData[] stars = sector
                    .Planets.Select(planet =>
                    {
                        Texture2D marker =
                            markerStates[planetIndex % markerStates.Length] ?? markerStates[0];
                        Texture2D headquartersMarker = planetIndex == 0 ? headquarters : null;
                        planetIndex++;
                        return new GalaxyMapStarRenderData(
                            planet.Element.Element("InstanceID")?.Value ?? planet.ID,
                            planet.X - sector.X,
                            planet.Y - sector.Y,
                            marker,
                            headquartersMarker
                        );
                    })
                    .ToArray();
                return new GalaxyMapClusterRenderData(
                    sector.Element.Element("InstanceID")?.Value ?? sector.ID,
                    sector.X,
                    sector.Y,
                    sector.Name,
                    false,
                    stars
                );
            })
            .ToArray();
        map.Render(
            new GalaxyMapRenderData(
                backgroundTexture,
                backgroundBounds,
                Color.white,
                default,
                clusters
            )
        );
    }

    /// <summary>
    /// Runs the exact advisor render path so the complete strategy frame contains the selected
    /// faction's idle artwork instead of opaque placeholder images.
    /// </summary>
    /// <param name="window">The complete strategy-view preview root.</param>
    /// <param name="theme">The selected faction's advisor theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    private static void RenderStrategyAdvisors(
        RectTransform window,
        StrategyAdvisorTheme theme,
        ContentAssets assets
    )
    {
        StrategyAdvisorView advisors = window.GetComponentInChildren<StrategyAdvisorView>(true);
        if (advisors == null)
            return;
        Texture2D protocol =
            theme != null
            && !string.IsNullOrWhiteSpace(theme.AnimationImageRoot)
            && !string.IsNullOrWhiteSpace(theme.ProtocolIdleAnimation)
                ? GetTexture(
                    assets,
                    theme.GetFramePath(theme.ProtocolIdleAnimation, 0, droid: false)
                )
                : null;
        Texture2D droid =
            theme != null
            && !string.IsNullOrWhiteSpace(theme.AnimationImageRoot)
            && !string.IsNullOrWhiteSpace(theme.DroidIdleAnimation)
                ? GetTexture(assets, theme.GetFramePath(theme.DroidIdleAnimation, 0, droid: true))
                : null;
        advisors.Render(
            new StrategyAdvisorViewData(
                theme != null,
                protocol,
                droid,
                GetSourceRect(theme?.ProtocolSourceLayout),
                GetSourceRect(theme?.DroidSourceLayout),
                theme?.FrameIntervalSeconds ?? 0f
            )
        );
    }

    /// <summary>
    /// Creates one representative strategy HUD counter at its authored source-space bounds.
    /// </summary>
    /// <param name="text">The representative counter value.</param>
    /// <param name="color">The selected faction color.</param>
    /// <param name="layout">The optional authored counter bounds.</param>
    /// <returns>The immutable counter presentation.</returns>
    private static StrategyHudCounterViewData CreateHudCounter(
        string text,
        Color color,
        SourceRectLayout layout
    ) => new(text, color, GetSourceRect(layout));

    /// <summary>
    /// Projects the selected faction's tactical command buttons in authored slot order.
    /// </summary>
    /// <param name="themes">The authored button themes.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The exact HUD button render data.</returns>
    private static IReadOnlyList<StrategyHudButtonViewData> CreateHudButtons(
        IReadOnlyList<StrategyHudButtonTheme> themes,
        ContentAssets assets
    )
    {
        if (themes == null)
            return System.Array.Empty<StrategyHudButtonViewData>();
        return themes
            .Where(button => button?.HitArea != null)
            .Select(button => new StrategyHudButtonViewData(
                button.Action,
                GetRequiredSourceRect(button.HitArea),
                GetTexture(assets, button.UpImagePath),
                GetTexture(assets, button.PressedImagePath),
                GetRequiredSourceRect(button.PressedImageLayout ?? button.HitArea)
            ))
            .ToArray();
    }

    /// <summary>
    /// Projects the selected faction's default message notifications in authored slot order.
    /// </summary>
    /// <param name="themes">The authored notification themes.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The exact HUD notification render data.</returns>
    private static IReadOnlyList<StrategyHudMessageNotificationViewData> CreateHudNotifications(
        IReadOnlyList<StrategyHudMessageNotificationTheme> themes,
        ContentAssets assets
    )
    {
        if (themes == null)
            return System.Array.Empty<StrategyHudMessageNotificationViewData>();
        return themes
            .Where(notification => notification?.SourceLayout != null)
            .Select(notification => new StrategyHudMessageNotificationViewData(
                notification.Tab,
                GetTexture(assets, notification.DefaultImagePath),
                GetRequiredSourceRect(notification.SourceLayout)
            ))
            .ToArray();
    }

    /// <summary>
    /// Creates representative fleet rows with authored ships directly beneath their parent fleet.
    /// </summary>
    /// <param name="ships">The faction's representative capital ships.</param>
    /// <param name="icons">The selected faction's fleet-list state artwork.</param>
    /// <param name="theme">The faction that supplies the selection-frame color.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The populated fleet-list presentation.</returns>
    private static FleetListRowRenderData[] CreateFleetRows(
        IReadOnlyList<ContentEditorArtworkPreviewEntity> ships,
        UnitTileIcons icons,
        FactionTheme theme,
        ContentAssets assets
    )
    {
        Texture2D fleetIcon = GetTexture(assets, icons?.FleetListIconImagePath);
        List<FleetListRowRenderData> rows = new()
        {
            new FleetListRowRenderData(
                "First fleet",
                fleetIcon,
                null,
                null,
                GetTexture(assets, icons?.FleetStarfightersBadgeImagePath),
                GetTexture(assets, icons?.FleetTroopsBadgeImagePath),
                GetTexture(assets, icons?.FleetPersonnelBadgeImagePath),
                GetFactionMask(
                    assets,
                    icons?.FleetListSelectionImagePath,
                    theme,
                    FactionMaskColor.SelectionColorHex
                ),
                0,
                showTreeBranch: ships.Count > 0,
                treeContinuesBelow: ships.Count > 0,
                treeHasHorizontalBranch: ships.Count > 0
            ),
        };
        for (int index = 0; index < ships.Count; index++)
        {
            ContentEditorArtworkPreviewEntity ship = ships[index];
            rows.Add(
                new FleetListRowRenderData(
                    ship.Name,
                    ship.SmallTexture,
                    null,
                    null,
                    null,
                    null,
                    null,
                    null,
                    0,
                    isCapitalShip: true,
                    showTreeBranch: true,
                    treeContinuesAbove: true,
                    treeContinuesBelow: index < ships.Count - 1,
                    treeHasHorizontalBranch: true
                )
            );
        }

        rows.Add(
            new FleetListRowRenderData(
                "Fleet in transit",
                fleetIcon,
                GetTexture(assets, icons?.FleetListEnrouteIconImagePath),
                null,
                null,
                null,
                null,
                null,
                1
            )
        );
        rows.Add(
            new FleetListRowRenderData(
                "Damaged fleet",
                fleetIcon,
                null,
                GetTexture(assets, icons?.FleetListDamagedIconImagePath),
                null,
                null,
                null,
                null,
                2
            )
        );

        return rows.ToArray();
    }

    /// <summary>
    /// Gives dynamically pooled fleet rows and detail cards stable semantic bindings so shared
    /// textures still open the exact theme field represented by each layer.
    /// </summary>
    /// <param name="fleet">The rendered gameplay fleet window.</param>
    private static void BindFleetPreviewImages(FleetWindowView fleet)
    {
        FleetListRowView[] rows = fleet.GetComponentsInChildren<FleetListRowView>(true);
        foreach (
            FleetListRowView row in rows.Where(row =>
                row.gameObject.activeInHierarchy && !row.IsCapitalShip
            )
        )
        {
            BindThemeImage(
                row.transform,
                "IconImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetListIconImagePath"
            );
            BindThemeImage(
                row.transform,
                "EnrouteOverlayImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetListEnrouteIconImagePath"
            );
            BindThemeImage(
                row.transform,
                "DamagedOverlayImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetListDamagedIconImagePath"
            );
            BindThemeImage(
                row.transform,
                "StarfighterBadgeImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetStarfightersBadgeImagePath"
            );
            BindThemeImage(
                row.transform,
                "TroopBadgeImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetTroopsBadgeImagePath"
            );
            BindThemeImage(
                row.transform,
                "PersonnelBadgeImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetPersonnelBadgeImagePath"
            );
            BindThemeImage(
                row.transform,
                "SelectionImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetListSelectionImagePath"
            );
        }

        StrategyUnitCardView[] details = fleet
            .GetComponentsInChildren<StrategyUnitCardView>(true)
            .Where(detail => detail.gameObject.activeInHierarchy && detail.name != "ItemTemplate")
            .ToArray();
        if (details.Length > 0)
        {
            BindThemeImage(
                details[0].transform,
                "SelectionImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetDetailSelectionImagePath"
            );
        }
        if (details.Length > 1)
        {
            BindThemeImage(
                details[1].transform,
                "BackgroundImage",
                "PlanetOverlayTheme.UnitTileIcons.FleetConstructionSmallImagePath"
            );
        }
    }

    /// <summary>
    /// Associates a displayed button with its exact image state, even when controls share artwork.
    /// </summary>
    /// <param name="root">The rendered window.</param>
    /// <param name="imageName">The button image slot in the prefab.</param>
    /// <param name="buttonPath">The path to the assigned button in the faction theme.</param>
    /// <param name="active">Whether the current panel uses the pressed state.</param>
    private static void BindThemeButton(
        Transform root,
        string imageName,
        string buttonPath,
        bool active
    ) => BindThemeImage(root, imageName, buttonPath + (active ? ".DownImagePath" : ".UpImagePath"));

    /// <summary>
    /// Adds one semantic theme binding to a named image below a dynamic gameplay view.
    /// </summary>
    /// <param name="root">The dynamic view root.</param>
    /// <param name="imageName">The exact image object name.</param>
    /// <param name="memberPath">The dotted path from <see cref="FactionTheme"/>.</param>
    private static void BindThemeImage(Transform root, string imageName, string memberPath)
    {
        RawImage image = root.GetComponentsInChildren<RawImage>(true)
            .FirstOrDefault(candidate => candidate.name == imageName);
        if (image == null)
            return;
        ContentEditorThemeTextureBinding binding =
            image.GetComponent<ContentEditorThemeTextureBinding>()
            ?? image.gameObject.AddComponent<ContentEditorThemeTextureBinding>();
        binding.SetMemberPath(memberPath);
    }

    /// <summary>
    /// Creates a Defense tab using its normal and pressed selected-faction images.
    /// </summary>
    /// <param name="tab">The represented Defense tab.</param>
    /// <param name="theme">The tab artwork.</param>
    /// <param name="active">Whether the tab is selected.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The complete tab presentation.</returns>
    private static DefenseWindowTabRenderData CreateTab(
        DefenseWindowTab tab,
        WindowTabImageTheme theme,
        bool active,
        ContentAssets assets
    )
    {
        Texture2D normal = GetTexture(
            assets,
            active ? theme?.ActiveImagePath : theme?.InactiveImagePath
        );
        return new DefenseWindowTabRenderData(
            tab,
            normal,
            GetTexture(assets, theme?.ActiveImagePath) ?? normal
        );
    }

    /// <summary>
    /// Creates a representative strategy unit card without adding gameplay state.
    /// </summary>
    /// <param name="name">The displayed card name.</param>
    /// <param name="nameColor">The color of the representative card name.</param>
    /// <param name="background">The themed card background.</param>
    /// <param name="entity">The representative foreground artwork.</param>
    /// <param name="selection">The optional selected-card frame.</param>
    /// <returns>The complete card presentation.</returns>
    private static StrategyUnitCardRenderData CreateUnitCard(
        string name,
        Color nameColor,
        Texture background,
        Texture entity,
        Texture selection
    )
    {
        return new StrategyUnitCardRenderData(
            name,
            nameColor,
            true,
            false,
            background,
            null,
            null,
            entity,
            null,
            selection,
            0,
            null,
            null,
            null,
            false
        );
    }

    /// <summary>
    /// Creates one populated manufacturing lane for the facilities preview.
    /// </summary>
    /// <param name="state">The lane-state artwork.</param>
    /// <param name="entity">The manufactured item artwork.</param>
    /// <param name="title">The lane title.</param>
    /// <param name="currentName">The current item label.</param>
    /// <returns>The populated manufacturing-lane presentation.</returns>
    private static ManufacturingLaneCardRenderData CreateManufacturingLane(
        Texture2D state,
        Texture entity,
        string title,
        string currentName
    )
    {
        return new ManufacturingLaneCardRenderData(
            state,
            entity,
            45,
            100,
            title,
            "No production",
            currentName,
            "2",
            "Destination: Preview system",
            "2 / 3",
            canOpenCurrentItem: true
        );
    }

    /// <summary>
    /// Creates one selected-faction Messages command button.
    /// </summary>
    /// <param name="theme">The command artwork.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <returns>The command presentation.</returns>
    private static MessagesCommandButtonRenderData CreateMessageButton(
        WindowButtonImageTheme theme,
        ContentAssets assets
    )
    {
        return new MessagesCommandButtonRenderData(
            GetTexture(assets, theme?.UpImagePath),
            GetTexture(assets, theme?.DownImagePath),
            GetSourceRect(theme?.SourceLayout),
            true,
            true
        );
    }

    /// <summary>
    /// Creates one battle-alert control from the selected faction's authored button images.
    /// </summary>
    /// <param name="theme">The battle control artwork.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="interactable">Whether the action is available.</param>
    /// <returns>The complete battle-alert control presentation.</returns>
    private static BattleAlertButtonRenderData CreateBattleButton(
        WindowButtonImageTheme theme,
        ContentAssets assets,
        bool interactable = true
    )
    {
        return new BattleAlertButtonRenderData(
            interactable,
            GetTexture(assets, interactable ? theme?.UpImagePath : theme?.DisabledImagePath),
            interactable ? GetTexture(assets, theme?.DownImagePath) : null,
            GetSourceRect(theme?.SourceLayout)
        );
    }

    /// <summary>
    /// Renders the completed battle panel that displays the selected artwork.
    /// </summary>
    /// <param name="view">The gameplay battle-alert view.</param>
    /// <param name="content">Representative units from the working pack.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="field">The artwork being edited.</param>
    /// <param name="preview">The result view explicitly chosen in the panel picker.</param>
    private static void RenderBattleResult(
        BattleAlertWindowView view,
        ContentEditorArtworkPreviewContent content,
        FactionTheme theme,
        ContentAssets assets,
        ContentPackEditorField field,
        (BattleAlertPanel Panel, BattleResultCategory Category, bool Planetary)? preview
    )
    {
        BattleAlertWindowTheme artwork = theme.StrategyWindows?.BattleAlert;
        string member = field?.MemberName;
        string control = field?.Container?.Name.LocalName;
        BattleResultCategory? planetaryCategory =
            ContentEditorContentSections.GetPlanetaryResultCategory(field);
        BattleResultCategory? selectedCategory =
            planetaryCategory
            ?? (
                control switch
                {
                    nameof(BattleAlertWindowTheme.ResultCapitalShipsButton) =>
                        BattleResultCategory.CapitalShips,
                    nameof(BattleAlertWindowTheme.ResultStarfightersButton) =>
                        BattleResultCategory.Starfighters,
                    nameof(BattleAlertWindowTheme.ResultManufacturingButton) =>
                        BattleResultCategory.Manufacturing,
                    nameof(BattleAlertWindowTheme.ResultDefenseButton) =>
                        BattleResultCategory.Defense,
                    nameof(BattleAlertWindowTheme.ResultTroopsButton) =>
                        BattleResultCategory.Troops,
                    nameof(BattleAlertWindowTheme.ResultPersonnelButton) =>
                        BattleResultCategory.Personnel,
                    _ => (BattleResultCategory?)null,
                }
            );
        BattleResultCategory category =
            selectedCategory
            ?? (
                member == nameof(BattleAlertWindowTheme.ResultPersonnelListBackgroundImagePath)
                    ? BattleResultCategory.Personnel
                    : BattleResultCategory.CapitalShips
            );
        bool planetary =
            planetaryCategory.HasValue
            || category is BattleResultCategory.Manufacturing or BattleResultCategory.Defense
            || member
                is nameof(BattleAlertWindowTheme.PlanetaryAssaultImagePath)
                    or nameof(BattleAlertWindowTheme.BombardmentNoLossesImagePath)
                    or nameof(BattleAlertWindowTheme.BombardmentAttackerLossesImagePath)
                    or nameof(BattleAlertWindowTheme.BombardmentTargetLossesImagePath);
        BattleAlertPanel panel = control switch
        {
            nameof(BattleAlertWindowTheme.ResultDirectButton)
            or nameof(BattleAlertWindowTheme.ResultDirectSectorButton)
            or nameof(BattleAlertWindowTheme.ResultDirectFleetButton) =>
                BattleAlertPanel.SystemAssets,
            nameof(BattleAlertWindowTheme.SecondForcesResultDefeatedButton)
            or nameof(BattleAlertWindowTheme.SecondForcesResultVictoriousButton) =>
                BattleAlertPanel.SecondForces,
            nameof(BattleAlertWindowTheme.FirstForcesResultDefeatedButton)
            or nameof(BattleAlertWindowTheme.FirstForcesResultVictoriousButton) =>
                BattleAlertPanel.FirstForces,
            _ when member == nameof(BattleAlertWindowTheme.ResultDirectBackgroundImagePath) =>
                BattleAlertPanel.SystemAssets,
            _ when selectedCategory != null
                    || member
                        is nameof(BattleAlertWindowTheme.ResultListBackgroundImagePath)
                            or nameof(
                                BattleAlertWindowTheme.ResultPersonnelListBackgroundImagePath
                            ) => BattleAlertPanel.FirstForces,
            _ => BattleAlertPanel.Summary,
        };
        if (preview.HasValue)
            (panel, category, planetary) = preview.Value;
        bool detail = panel is BattleAlertPanel.FirstForces or BattleAlertPanel.SecondForces;
        bool firstVictorious =
            control
            is nameof(BattleAlertWindowTheme.FirstForcesResultVictoriousButton)
                or nameof(BattleAlertWindowTheme.SecondForcesResultDefeatedButton);
        string backgroundMember = panel switch
        {
            BattleAlertPanel.FirstForces or BattleAlertPanel.SecondForces => category
            == BattleResultCategory.Personnel
                ? nameof(BattleAlertWindowTheme.ResultPersonnelListBackgroundImagePath)
                : nameof(BattleAlertWindowTheme.ResultListBackgroundImagePath),
            BattleAlertPanel.SystemAssets => nameof(
                BattleAlertWindowTheme.ResultDirectBackgroundImagePath
            ),
            _ when planetary || field?.Group == nameof(FactionTheme.BattleParticipant) => member,
            _ => nameof(BattleAlertWindowTheme.ResultSummaryImagePath),
        };
        bool participantImage = field?.Group == nameof(FactionTheme.BattleParticipant);
        string background = panel switch
        {
            BattleAlertPanel.FirstForces or BattleAlertPanel.SecondForces =>
                artwork?.GetResultListBackgroundImagePath(
                    category == BattleResultCategory.Personnel
                ),
            BattleAlertPanel.SystemAssets => artwork?.ResultDirectBackgroundImagePath
                ?? artwork?.ResultSummaryImagePath,
            _ when planetary || participantImage => field.GetMediaAddress(field.Value),
            _ => artwork?.ResultSummaryImagePath,
        };
        string unitKind = category switch
        {
            BattleResultCategory.Starfighters => "Starfighter",
            BattleResultCategory.Manufacturing or BattleResultCategory.Defense => "Building",
            BattleResultCategory.Troops => "Regiment",
            BattleResultCategory.Personnel => "Officer",
            _ => "CapitalShip",
        };
        view.RenderResultPreview(
            theme,
            panel,
            category,
            planetary,
            firstVictorious,
            GetTexture(assets, background),
            path => GetTexture(assets, path),
            detail
                ? content
                    .GetEntities(unitKind, 2)
                    .Select(entity => (entity.Name, entity.SmallTexture))
                : Array.Empty<(string, Texture2D)>()
        );
        const string themePath = "StrategyWindows.BattleAlert.";
        BindThemeImage(
            view.transform,
            "FrameImage",
            themePath + nameof(BattleAlertWindowTheme.ResultFrameImagePath)
        );
        BindThemeImage(
            view.transform,
            "PanelBackgroundImage",
            (participantImage ? nameof(FactionTheme.BattleParticipant) + "." : themePath)
                + backgroundMember
        );
        BindThemeImage(
            view.transform,
            "SummaryButtonImage",
            themePath + "ResultSummaryButton.UpImagePath"
        );
        BindThemeImage(
            view.transform,
            "FirstForcesButtonImage",
            themePath
                + (
                    firstVictorious
                        ? "FirstForcesResultVictoriousButton.UpImagePath"
                        : "FirstForcesResultDefeatedButton.UpImagePath"
                )
        );
        BindThemeImage(
            view.transform,
            "SecondForcesButtonImage",
            themePath
                + (
                    firstVictorious
                        ? "SecondForcesResultDefeatedButton.UpImagePath"
                        : "SecondForcesResultVictoriousButton.UpImagePath"
                )
        );
        BindThemeImage(
            view.transform,
            "SystemAssetsButtonImage",
            themePath + "ResultDirectButton.UpImagePath"
        );
    }

    /// <summary>
    /// Shows the selected Finder category using the same layout and commands as gameplay.
    /// </summary>
    /// <param name="finder">The shared Finder view.</param>
    /// <param name="content">The representative records for the selected pack.</param>
    /// <param name="theme">The faction supplying the artwork and layout.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="previewPanel">The named preview choice, or null for the system finder.</param>
    private static void RenderFinder(
        FinderWindowView finder,
        ContentEditorArtworkPreviewContent content,
        FactionTheme theme,
        ContentAssets assets,
        string previewPanel
    )
    {
        var (_, _, mode, alternate, _) =
            ContentEditorArtworkWindowPreview.FinderPanels.FirstOrDefault(entry =>
                entry.Name == previewPanel
            );
        FinderWindowTheme finderTheme = theme.StrategyWindows?.Finder;
        IReadOnlyList<FinderWindowTab> tabs = content.GetFinderTabs(mode);
        FinderWindowTabRenderData PreviewTab(FinderWindowTab tab, int index)
        {
            FinderWindowTabRenderData State(bool pressed) =>
                FinderWindowProjector.CreateTab(
                    finderTheme,
                    tab,
                    pressed,
                    id => content.GetFactionTheme(id)?.StrategyWindows?.Finder,
                    path => GetTexture(assets, path)
                );

            var displayed = State(index == 0);
            return displayed.Texture != null ? displayed : State(index != 0);
        }

        IReadOnlyList<FinderWindowDialogButtonRenderData> Buttons(bool panel) =>
            FinderWindowProjector.CreateDialogButtons(
                path => GetTexture(assets, path),
                finderTheme,
                mode,
                panel
            );

        // A mod can supply just one state. Keep that image editable even in the standalone
        // editor, where the prefab has no development textures to fill in missing states.
        var commands = Buttons(alternate);
        if (commands.Any(button => button.Texture == null))
        {
            var other = Buttons(!alternate);
            commands = commands
                .Select(
                    (button, index) =>
                        button.Texture != null
                            ? button
                            : new FinderWindowDialogButtonRenderData(
                                button.Command,
                                button.PressedTexture ?? other[index].Texture,
                                button.PressedTexture,
                                button.SourceRect
                            )
                )
                .ToArray();
        }
        string strip =
            theme.UseUpperButtonLayout ? null
            : commands.Count == 4 ? finderTheme?.FourButtonStripImagePath
            : finderTheme?.TwoButtonStripImagePath;
        string rowName = (mode, alternate) switch
        {
            (FinderMode.Fleets, false) => "First fleet",
            (FinderMode.Fleets, true) => content.GetFirst("CapitalShip").Name,
            (FinderMode.Personnel, false) => content.GetFirst("Officer").Name,
            _ => "Preview system",
        };
        string tabTitle = (mode, alternate) switch
        {
            (FinderMode.Systems, _) => "All systems",
            (FinderMode.Fleets, false) => "All fleets",
            (FinderMode.Fleets, true) => "All ships",
            _ => FinderWindowProjector.GetWindowTitle(mode, alternate),
        };
        finder.ApplyLayout(finderTheme?.Layout);
        finder.Render(
            new FinderWindowRenderData(
                mode,
                alternate,
                0,
                0,
                string.Empty,
                FinderWindowProjector.GetWindowTitle(mode, alternate),
                FinderWindowProjector.GetWindowLabel(mode, alternate),
                tabTitle,
                new FinderWindowFrameRenderData(
                    0,
                    0,
                    470,
                    331,
                    activeWindow: false,
                    theme.UseUpperButtonLayout,
                    GetTexture(
                        assets,
                        FinderWindowProjector.GetBackgroundPath(
                            finderTheme,
                            finderTheme,
                            mode,
                            alternate
                        )
                    ),
                    GetTexture(assets, finderTheme?.OverlayFrameImagePath),
                    GetTexture(assets, strip),
                    commands
                ),
                tabs.Select(PreviewTab).ToArray(),
                new[]
                {
                    new FinderWindowRowRenderData(
                        "preview-finder-row",
                        rowName,
                        true,
                        new[] { "2", "6", "3" }
                    ),
                }
            )
        );
        const string path = "StrategyWindows.Finder.";
        bool four = commands.Count == 4;
        string layout =
            theme.UseUpperButtonLayout ? "UpperLayout"
            : four ? "FourButtonLayout"
            : "TwoButtonLayout";
        BindThemeImage(finder.transform, "OverlayFrameImage", path + "OverlayFrameImagePath");
        BindThemeImage(
            finder.transform,
            "ButtonStripImage",
            path + (four ? "FourButtonStripImagePath" : "TwoButtonStripImagePath")
        );
        BindThemeButton(finder.transform, layout + "CloseButtonImage", path + "CloseButton", false);
        BindThemeButton(
            finder.transform,
            layout + "TargetButtonImage",
            path + "TargetButton",
            false
        );
        if (four)
        {
            // The last two slots are shared by the fleet and personnel panels in opposite order.
            bool personnel = mode == FinderMode.Personnel;
            BindThemeButton(
                finder.transform,
                layout + "ShipButtonImage",
                path + (personnel ? "PersonnelButton" : "ShipButton"),
                personnel ? !alternate : alternate
            );
            BindThemeButton(
                finder.transform,
                layout + "FleetButtonImage",
                path + (personnel ? "SpecialForcesButton" : "FleetButton"),
                personnel ? alternate : !alternate
            );
        }
    }

    /// <summary>
    /// Creates one Encyclopedia command button from its selected-faction theme.
    /// </summary>
    /// <param name="command">The represented Encyclopedia command.</param>
    /// <param name="theme">The command artwork.</param>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="active">Whether the button represents the panel currently being shown.</param>
    /// <returns>The complete Encyclopedia command presentation.</returns>
    private static EncyclopediaDialogButtonRenderData CreateEncyclopediaButton(
        EncyclopediaWindowCommand command,
        WindowButtonImageTheme theme,
        ContentAssets assets,
        bool active = false
    )
    {
        Texture texture =
            GetTexture(assets, theme?.GetImagePath(active))
            ?? GetTexture(assets, theme?.GetImagePath(!active));
        return new EncyclopediaDialogButtonRenderData(
            command,
            texture,
            GetTexture(assets, theme?.GetImagePath(true)) ?? texture,
            GetSourceRect(theme?.SourceLayout)
        );
    }

    /// <summary>
    /// Converts optional authored source-layout data into a Unity rectangle.
    /// </summary>
    /// <param name="layout">The optional source-space layout.</param>
    /// <returns>The source rectangle, or null when no layout is configured.</returns>
    private static RectInt? GetSourceRect(SourceRectLayout layout)
    {
        return layout == null ? null : new RectInt(layout.X, layout.Y, layout.Width, layout.Height);
    }

    /// <summary>
    /// Converts required authored source-layout data into a Unity rectangle.
    /// </summary>
    /// <param name="layout">The required source-space layout.</param>
    /// <returns>The equivalent source rectangle.</returns>
    private static RectInt GetRequiredSourceRect(SourceRectLayout layout) =>
        new(layout.X, layout.Y, layout.Width, layout.Height);

    /// <summary>
    /// Resolves one optional content address without retaining an invalid asset request.
    /// </summary>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="address">The optional content address.</param>
    /// <returns>The resolved texture, or null for an absent address.</returns>
    private static Texture2D GetTexture(ContentAssets assets, string address)
    {
        return string.IsNullOrWhiteSpace(address) ? null : assets.GetTexture(address);
    }

    /// <summary>
    /// Resolves faction masks with the same color scheme as gameplay and keeps the setting identity.
    /// </summary>
    /// <param name="assets">The working pack's resolved artwork.</param>
    /// <param name="address">The optional artwork address.</param>
    /// <param name="theme">The faction theme supplying the artwork and optional scheme.</param>
    /// <param name="role">The setting that controls the tint.</param>
    /// <returns>The texture shown by the preview.</returns>
    private static Texture2D GetFactionMask(
        ContentAssets assets,
        string address,
        FactionTheme theme,
        FactionMaskColor role
    ) =>
        theme.GetMaskTint(role) is Color tint
            ? assets.GetAlphaTintedTexture(address, (Color32)tint, role)
            : GetTexture(assets, address);
}
