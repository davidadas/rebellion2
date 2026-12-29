using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Projects controller-owned fleet sessions into immutable themed presentation snapshots.
/// </summary>
internal sealed class FleetWindowProjector
{
    private readonly Func<UIContext> getUIContext;
    private readonly Func<bool> getStatsOverlayEnabled;

    /// <summary>
    /// Creates a fleet-window projector with access to the current presentation context.
    /// </summary>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    /// <param name="getStatsOverlayEnabled">Returns whether unit-card stat overlays are enabled.</param>
    public FleetWindowProjector(
        Func<UIContext> getUIContext,
        Func<bool> getStatsOverlayEnabled = null
    )
    {
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
        this.getStatsOverlayEnabled = getStatsOverlayEnabled ?? (() => false);
    }

    /// <summary>
    /// Builds one complete fleet-window presentation snapshot.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="window">The owning window shell.</param>
    /// <param name="active">Whether the window currently has focus.</param>
    /// <returns>The complete fleet-window presentation snapshot.</returns>
    public FleetWindowRenderData Build(FleetWindowSession session, UIWindow window, bool active)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));
        if (window == null)
            throw new ArgumentNullException(nameof(window));

        UIContext uiContext = GetUIContext();
        IReadOnlyList<Fleet> fleets = session.Fleets;
        Fleet selectedFleet = session.SelectedFleet;
        IReadOnlyList<ISceneNode> selectedSources = session.SelectedFleetListSources;
        ISceneNode singleSelectedSource = selectedSources.Count == 1 ? selectedSources[0] : null;
        ISceneNode bannerStatusSource = selectedSources.LastOrDefault();
        Fleet bannerStatusFleet =
            bannerStatusSource as Fleet
            ?? bannerStatusSource?.GetParentOfType<Fleet>()
            ?? selectedFleet;
        bool usesSummaryBanner = selectedSources.Count > 1;
        string ownerFactionId = session.Planet.OwnerFactionId;
        string selectedOwnerFactionId =
            selectedSources.FirstOrDefault()?.GetOwnerInstanceID()
            ?? selectedFleet?.OwnerInstanceID
            ?? ownerFactionId;
        bool hasSelection = selectedSources.Count > 0;

        List<FleetListRowRenderData> rows = BuildFleetRows(uiContext, session, fleets);
        List<FleetWindowTabRenderData> tabs = new List<FleetWindowTabRenderData>();
        List<StrategyUnitCardRenderData> detailItems = new List<StrategyUnitCardRenderData>();
        bool showCapacity = false;
        string capacityLeft = string.Empty;
        string capacityRight = string.Empty;
        if (hasSelection && selectedFleet != null)
        {
            tabs = BuildTabs(uiContext, selectedOwnerFactionId, session);
            detailItems = BuildDetailItems(
                uiContext,
                session,
                selectedFleet,
                getStatsOverlayEnabled()
            );
            if (session.ActiveTab == FleetWindowTab.Starfighters)
            {
                showCapacity = true;
                session.GetSelectedCapacity(
                    FleetWindowTab.Starfighters,
                    out int current,
                    out int capacity
                );
                capacityLeft = current.ToString();
                capacityRight = capacity.ToString();
            }
            else if (session.ActiveTab == FleetWindowTab.Regiments)
            {
                showCapacity = true;
                session.GetSelectedCapacity(
                    FleetWindowTab.Regiments,
                    out int current,
                    out int capacity
                );
                capacityLeft = current.ToString();
                capacityRight = capacity.ToString();
            }
        }

        return new FleetWindowRenderData(
            window.X,
            window.Y,
            GetTitleTexture(uiContext, ownerFactionId, active),
            session.Planet.Planet.GetDisplayName(),
            GetDetailBackgroundTexture(uiContext, selectedOwnerFactionId),
            rows,
            session.ActiveTab,
            session.SelectedFleetIndex,
            hasSelection,
            hasSelection
                ? GetSelectionBannerTexture(uiContext, selectedOwnerFactionId, singleSelectedSource)
                : null,
            GetSelectionBannerEnrouteOverlayTexture(
                uiContext,
                bannerStatusFleet,
                bannerStatusSource,
                usesSummaryBanner,
                selectedOwnerFactionId
            ),
            GetSelectionBannerDamagedOverlayTexture(
                uiContext,
                bannerStatusSource,
                usesSummaryBanner,
                selectedOwnerFactionId
            ),
            singleSelectedSource?.GetDisplayName(),
            GetHighlightTextColor(uiContext, selectedOwnerFactionId),
            showCapacity,
            capacityLeft,
            capacityRight,
            tabs,
            detailItems,
            session.RenameFleetRowIndex,
            session.RenameDetailItemIndex,
            session.RenameTarget?.GetDisplayName(),
            bannerArtworkLayerOrder: !usesSummaryBanner
                ? (singleSelectedSource as CapitalShip)?.ArtworkLayerOrder
                : null
        );
    }

    /// <summary>
    /// Resolves the selected fleet's detail-card selection frame.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <returns>The selected-card frame, or null when no fleet is selected.</returns>
    public Texture GetDetailSelectionTexture(FleetWindowSession session)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));

        Fleet fleet = session.SelectedFleet;
        if (fleet == null)
            return null;

        UIContext uiContext = GetUIContext();
        FactionTheme theme = uiContext.GetTheme(fleet.OwnerInstanceID);
        string path = theme?.PlanetOverlayTheme?.UnitTileIcons?.FleetDetailSelectionImagePath;
        return uiContext.GetFactionMask(path, theme, FactionMaskColor.SelectionColorHex);
    }

    /// <summary>
    /// Resolves a fleet detail-card name color for one selection state.
    /// </summary>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="selected">Whether the detail card is selected.</param>
    /// <returns>The fleet faction color when selected; otherwise white.</returns>
    public Color32 GetDetailNameColor(FleetWindowSession session, bool selected)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));

        Fleet fleet = session.SelectedFleet;
        return selected && fleet != null
            ? GetHighlightTextColor(GetUIContext(), fleet.OwnerInstanceID)
            : (Color32)Color.white;
    }

    /// <summary>
    /// Projects the fleet-list rows and all resolved themed textures.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="fleets">The ordered fleets.</param>
    /// <returns>The ordered immutable row snapshots.</returns>
    private static List<FleetListRowRenderData> BuildFleetRows(
        UIContext uiContext,
        FleetWindowSession session,
        IReadOnlyList<Fleet> fleets
    )
    {
        List<FleetListRowRenderData> rows = new List<FleetListRowRenderData>();
        for (int i = 0; i < fleets.Count; i++)
        {
            Fleet fleet = fleets[i];
            bool selected = session.IsFleetListItemSelected(fleet);
            List<CapitalShip> capitalShips = fleet.GetChildren<CapitalShip>().ToList();
            bool expanded = session.IsFleetExpanded(fleet) && capitalShips.Count > 0;
            FactionTheme theme = uiContext.GetTheme(fleet.OwnerInstanceID);
            UnitTileIcons icons = theme?.PlanetOverlayTheme?.UnitTileIcons;
            rows.Add(
                new FleetListRowRenderData(
                    fleet.GetDisplayName(),
                    uiContext.GetTexture(icons?.FleetListIconImagePath),
                    IsFleetInTransit(fleet)
                        ? uiContext.GetTexture(icons?.FleetListEnrouteIconImagePath)
                        : null,
                    fleet.GetChildren<CapitalShip>().Any(ship => ship.NeedsRepair)
                        ? uiContext.GetTexture(icons?.FleetListDamagedIconImagePath)
                        : null,
                    GetBadgeTexture(
                        uiContext,
                        icons,
                        fleet.GetStarfighters().Any(),
                        badgeIcons => badgeIcons.FleetStarfightersBadgeImagePath
                    ),
                    GetBadgeTexture(
                        uiContext,
                        icons,
                        fleet.GetRegiments().Any(),
                        badgeIcons => badgeIcons.FleetTroopsBadgeImagePath
                    ),
                    GetBadgeTexture(
                        uiContext,
                        icons,
                        fleet.GetOfficers().Any() || fleet.GetSpecialForces().Any(),
                        badgeIcons => badgeIcons.FleetPersonnelBadgeImagePath
                    ),
                    selected
                        ? uiContext.GetFactionMask(
                            icons?.FleetListSelectionImagePath,
                            theme,
                            FactionMaskColor.SelectionColorHex
                        )
                        : null,
                    i,
                    showTreeBranch: expanded,
                    treeHasHorizontalBranch: expanded,
                    treeContinuesBelow: expanded,
                    disabledHyperdriveBadgeTexture: GetDisabledHyperdriveBadge(
                        uiContext,
                        icons,
                        fleet
                    )
                )
            );

            if (!expanded)
                continue;

            for (int shipIndex = 0; shipIndex < capitalShips.Count; shipIndex++)
            {
                CapitalShip capitalShip = capitalShips[shipIndex];
                FactionTheme shipTheme = uiContext.GetTheme(capitalShip.GetOwnerInstanceID());
                UnitTileIcons shipIcons = shipTheme?.PlanetOverlayTheme?.UnitTileIcons;
                rows.Add(
                    new FleetListRowRenderData(
                        capitalShip.GetDisplayName(),
                        uiContext.GetEntityTexture(capitalShip, true),
                        GetDetailEnrouteOverlayTexture(uiContext, fleet, capitalShip),
                        GetDetailDamagedOverlayTexture(uiContext, capitalShip),
                        GetBadgeTexture(
                            uiContext,
                            shipIcons,
                            capitalShip.GetChildren<Starfighter>().Any(),
                            badgeIcons => badgeIcons.FleetStarfightersBadgeImagePath
                        ),
                        GetBadgeTexture(
                            uiContext,
                            shipIcons,
                            capitalShip.GetChildren<Regiment>().Any(),
                            badgeIcons => badgeIcons.FleetTroopsBadgeImagePath
                        ),
                        GetBadgeTexture(
                            uiContext,
                            shipIcons,
                            capitalShip.GetChildren<Officer>().Any()
                                || capitalShip.GetChildren<SpecialForces>().Any(),
                            badgeIcons => badgeIcons.FleetPersonnelBadgeImagePath
                        ),
                        session.IsFleetListItemSelected(capitalShip)
                            ? uiContext.GetFactionMask(
                                shipIcons?.FleetListSelectionImagePath,
                                shipTheme,
                                FactionMaskColor.SelectionColorHex
                            )
                            : null,
                        i,
                        isCapitalShip: true,
                        showTreeBranch: true,
                        treeHasHorizontalBranch: true,
                        treeContinuesAbove: true,
                        treeContinuesBelow: shipIndex < capitalShips.Count - 1,
                        artworkLayerOrder: capitalShip.ArtworkLayerOrder,
                        disabledHyperdriveBadgeTexture: GetDisabledHyperdriveBadge(
                            uiContext,
                            shipIcons,
                            capitalShip
                        )
                    )
                );
            }
        }

        return rows;
    }

    /// <summary>
    /// Projects the four ordered tab textures for one selected fleet.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The selected fleet owner.</param>
    /// <param name="session">The current fleet-window session.</param>
    /// <returns>The ordered immutable tab snapshots.</returns>
    private static List<FleetWindowTabRenderData> BuildTabs(
        UIContext uiContext,
        string ownerFactionId,
        FleetWindowSession session
    )
    {
        List<FleetWindowTabRenderData> tabs = new List<FleetWindowTabRenderData>();
        FleetWindowTabsTheme theme = uiContext
            .GetTheme(ownerFactionId)
            ?.StrategyWindows?.Fleet?.Tabs;
        foreach (FleetWindowTab tab in FleetWindowRenderData.OrderedTabs)
        {
            WindowTabImageTheme tabTheme = GetTabTheme(theme, tab);
            bool empty = !session.HasDetailItems(tab);
            bool active = tab == session.ActiveTab;
            tabs.Add(
                new FleetWindowTabRenderData(
                    tab,
                    uiContext.GetTexture(tabTheme?.GetImagePathForContent(!empty, active)),
                    uiContext.GetTexture(
                        tabTheme?.GetImagePathForContent(hasItems: true, active: true)
                    )
                )
            );
        }

        return tabs;
    }

    /// <summary>
    /// Projects the selected fleet's current detail-tab cards.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="session">The controller-owned fleet session.</param>
    /// <param name="fleet">The selected fleet.</param>
    /// <param name="showStatsOverlay">Whether to project unit-card stat overlays.</param>
    /// <returns>The ordered detail-card snapshots.</returns>
    private static List<StrategyUnitCardRenderData> BuildDetailItems(
        UIContext uiContext,
        FleetWindowSession session,
        Fleet fleet,
        bool showStatsOverlay
    )
    {
        IReadOnlyList<ISceneNode> items = session.DetailItems;
        List<StrategyUnitCardRenderData> data = new List<StrategyUnitCardRenderData>();
        for (int i = 0; i < items.Count; i++)
        {
            ISceneNode item = items[i];
            Fleet itemFleet = item.GetParentOfType<Fleet>() ?? fleet;
            CapitalShip capitalShip = item as CapitalShip;
            bool selected = session.SelectedDetailItems.Contains(i);
            UnitTileIcons icons = uiContext
                .GetTheme(item.GetOwnerInstanceID())
                ?.PlanetOverlayTheme?.UnitTileIcons;
            FleetWindowTheme theme = uiContext
                .GetTheme(itemFleet.OwnerInstanceID)
                ?.StrategyWindows?.Fleet;
            data.Add(
                new StrategyUnitCardRenderData(
                    name: item.GetDisplayName(),
                    nameColor: selected
                        ? GetHighlightTextColor(uiContext, fleet.OwnerInstanceID)
                        : Color.white,
                    showName: true,
                    useAlternateNameLayout: session.ActiveTab == FleetWindowTab.Personnel,
                    backgroundTexture: GetDetailItemBackgroundTexture(
                        uiContext,
                        theme,
                        itemFleet,
                        item,
                        session.ActiveTab
                    ),
                    enrouteOverlayTexture: GetDetailEnrouteOverlayTexture(
                        uiContext,
                        itemFleet,
                        item
                    ),
                    damagedOverlayTexture: GetDetailDamagedOverlayTexture(uiContext, item),
                    entityTexture: uiContext.GetEntityTexture(item, true),
                    artworkLayerOrder: GameplayArtworkLayout.GetUnitOrder(item),
                    capturedOverlayTexture: uiContext.GetEntityCapturedOverlayTexture(item),
                    selectionTexture: selected
                        ? GetDetailSelectionTexture(uiContext, fleet.OwnerInstanceID)
                        : null,
                    entityFrameYOffset: FleetWindowRenderData.GetDetailEntityFrameYOffset(
                        session.ActiveTab
                    ),
                    disabledHyperdriveBadgeTexture: GetDisabledHyperdriveBadge(
                        uiContext,
                        icons,
                        capitalShip
                    ),
                    starfighterBadgeTexture: GetBadgeTexture(
                        uiContext,
                        icons,
                        capitalShip?.GetChildren<Starfighter>().Any() == true,
                        badgeIcons => badgeIcons.FleetStarfightersBadgeImagePath
                    ),
                    troopBadgeTexture: GetBadgeTexture(
                        uiContext,
                        icons,
                        capitalShip?.GetChildren<Regiment>().Any() == true,
                        badgeIcons => badgeIcons.FleetTroopsBadgeImagePath
                    ),
                    personnelBadgeTexture: GetBadgeTexture(
                        uiContext,
                        icons,
                        capitalShip?.GetChildren<Officer>().Any() == true,
                        badgeIcons => badgeIcons.FleetPersonnelBadgeImagePath
                    ),
                    canDrag: true,
                    statsOverlay: showStatsOverlay
                        ? StrategyUnitCardStatsOverlayBuilder.Build(item)
                        : null
                )
            );
        }

        return data;
    }

    /// <summary>
    /// Gets the theme for one fleet tab.
    /// </summary>
    /// <param name="tabs">The fleet tab theme.</param>
    /// <param name="tab">The fleet tab.</param>
    /// <returns>The matching tab theme, or null.</returns>
    private static WindowTabImageTheme GetTabTheme(FleetWindowTabsTheme tabs, FleetWindowTab tab)
    {
        return tab switch
        {
            FleetWindowTab.CapitalShips => tabs?.CapitalShips,
            FleetWindowTab.Starfighters => tabs?.Starfighters,
            FleetWindowTab.Regiments => tabs?.Regiments,
            FleetWindowTab.Personnel => tabs?.Officers,
            _ => null,
        };
    }

    /// <summary>
    /// Resolves the hyperdrive indicator shared by the fleet tree and capital ship cards.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="icons">The unit owner's badge artwork.</param>
    /// <param name="unit">The ship or fleet represented.</param>
    /// <returns>The badge when disabled drives prevent departure.</returns>
    private static Texture2D GetDisabledHyperdriveBadge(
        UIContext uiContext,
        UnitTileIcons icons,
        IMovable unit
    ) =>
        MovementQueries.HasDisabledHyperdrives(unit)
            ? uiContext.GetTexture(icons?.FleetDisabledIconImagePath)
            : null;

    /// <summary>
    /// Resolves an optional fleet badge texture.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="icons">The applicable unit-tile icon theme.</param>
    /// <param name="visible">Whether the badge should be visible.</param>
    /// <param name="getPath">Selects the badge path.</param>
    /// <returns>The resolved badge texture, or null.</returns>
    private static Texture2D GetBadgeTexture(
        UIContext uiContext,
        UnitTileIcons icons,
        bool visible,
        Func<UnitTileIcons, string> getPath
    )
    {
        return visible && icons != null ? uiContext.GetTexture(getPath(icons)) : null;
    }

    /// <summary>
    /// Resolves one detail card's themed personnel background state.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="theme">The selected fleet owner's window theme.</param>
    /// <param name="fleet">The selected fleet.</param>
    /// <param name="item">The represented detail item.</param>
    /// <param name="activeTab">The active detail tab.</param>
    /// <returns>The selected detail-card background, or null.</returns>
    private static Texture GetDetailItemBackgroundTexture(
        UIContext uiContext,
        FleetWindowTheme theme,
        Fleet fleet,
        ISceneNode item,
        FleetWindowTab activeTab
    )
    {
        if (item is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building })
        {
            UnitTileIcons icons = uiContext
                .GetTheme(item.GetOwnerInstanceID())
                ?.PlanetOverlayTheme?.UnitTileIcons;
            return uiContext.GetTexture(icons?.FleetConstructionSmallImagePath);
        }

        bool enroute = IsItemInTransit(fleet, item);
        Texture2D personnelBackground = uiContext.GetTexture(theme?.PersonnelBackgroundImagePath);
        Texture2D personnelEnrouteBackground = uiContext.GetTexture(
            theme?.PersonnelEnrouteBackgroundImagePath
        );
        if (activeTab == FleetWindowTab.Regiments && item is Regiment)
            return enroute ? personnelEnrouteBackground : personnelBackground;
        if (activeTab != FleetWindowTab.Personnel || item is not Officer and not SpecialForces)
            return null;
        if (!enroute)
            return personnelBackground;
        return personnelEnrouteBackground;
    }

    /// <summary>
    /// Resolves movement artwork for an in-transit detail item.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="fleet">The selected fleet.</param>
    /// <param name="item">The represented detail item.</param>
    /// <returns>The in-transit overlay, or null.</returns>
    private static Texture2D GetDetailEnrouteOverlayTexture(
        UIContext uiContext,
        Fleet fleet,
        ISceneNode item
    )
    {
        if (
            !IsItemInTransit(fleet, item)
            || item is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building }
        )
            return null;

        if (item is Officer officer)
        {
            OfficerImageSet images = officer.GetImageSet();
            return uiContext.GetOfficerArtworkTexture(
                officer,
                string.IsNullOrEmpty(images.InTransitSmallImagePath)
                    ? OfficerArtworkSlot.InTransit
                    : OfficerArtworkSlot.InTransitSmall
            );
        }

        string path = SelectStatusPath(item.InTransitSmallImagePath, item.InTransitImagePath);
        return uiContext.GetTexture(path);
    }

    /// <summary>
    /// Resolves injured, damaged, or losses artwork for one detail item.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="item">The represented detail item.</param>
    /// <returns>The applicable status overlay, or null.</returns>
    private static Texture2D GetDetailDamagedOverlayTexture(UIContext uiContext, ISceneNode item)
    {
        if (
            item == null
            || item is IManufacturable { ManufacturingStatus: ManufacturingStatus.Building }
        )
            return null;
        if (
            item is Officer { InjuryPoints: > 0 } officer
            && !string.IsNullOrEmpty(officer.GetImagePath(OfficerArtworkSlot.Injured))
        )
            return uiContext.GetOfficerArtworkTexture(officer, OfficerArtworkSlot.Injured);

        bool damaged =
            item is CapitalShip capitalShip && capitalShip.NeedsRepair
            || item is Starfighter starfighter && starfighter.HasLosses();
        return damaged
            ? uiContext.GetTexture(
                SelectStatusPath(item.DamagedSmallImagePath, item.DamagedImagePath)
            )
            : null;
    }

    /// <summary>
    /// Resolves the fleet-window title texture for current focus state.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The represented planet owner.</param>
    /// <param name="active">Whether the window currently has focus.</param>
    /// <returns>The resolved title texture.</returns>
    private static Texture2D GetTitleTexture(
        UIContext uiContext,
        string ownerFactionId,
        bool active
    )
    {
        FactionTheme factionTheme = uiContext.GetTheme(ownerFactionId);
        WindowTitleTheme theme = factionTheme?.WindowTitleTheme;
        return uiContext.GetFactionMask(
            active ? theme?.ActiveImagePath : theme?.InactiveImagePath,
            factionTheme,
            active
                ? FactionMaskColor.ActiveWindowTitleColorHex
                : FactionMaskColor.InactiveWindowTitleColorHex
        );
    }

    /// <summary>
    /// Resolves a fleet detail selection mask using the owning faction's configured color.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The fleet owner's faction identifier.</param>
    /// <returns>The tinted selection frame, or null when no path is configured.</returns>
    private static Texture2D GetDetailSelectionTexture(UIContext uiContext, string ownerFactionId)
    {
        FactionTheme theme = uiContext.GetTheme(ownerFactionId);
        string path = theme?.PlanetOverlayTheme?.UnitTileIcons?.FleetDetailSelectionImagePath;
        return uiContext.GetFactionMask(path, theme, FactionMaskColor.SelectionColorHex);
    }

    /// <summary>
    /// Resolves the selected fleet owner's detail background.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The selected fleet owner.</param>
    /// <returns>The resolved detail background.</returns>
    private static Texture2D GetDetailBackgroundTexture(UIContext uiContext, string ownerFactionId)
    {
        return uiContext.GetTexture(
            uiContext.GetTheme(ownerFactionId)?.StrategyWindows?.Fleet?.DetailBackgroundImagePath
        );
    }

    /// <summary>
    /// Resolves the current selection banner.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The selected rows' owner.</param>
    /// <param name="singleSelectedSource">The single selected row, or null for a summary.</param>
    /// <returns>The resolved banner, or null.</returns>
    private static Texture2D GetSelectionBannerTexture(
        UIContext uiContext,
        string ownerFactionId,
        ISceneNode singleSelectedSource
    )
    {
        if (singleSelectedSource is CapitalShip capitalShip)
            return uiContext.GetEntityTexture(capitalShip, false);

        return uiContext.GetTexture(
            uiContext.GetTheme(ownerFactionId)?.StrategyWindows?.Fleet?.BannerImagePath
        );
    }

    /// <summary>
    /// Resolves the current selection's in-transit banner overlay.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="fleet">The selected source's containing fleet.</param>
    /// <param name="bannerStatusSource">The row supplying the summary status.</param>
    /// <param name="usesSummaryBanner">Whether multiple rows contribute to the summary.</param>
    /// <param name="ownerFactionId">The selected rows' owner.</param>
    /// <returns>The resolved in-transit overlay, or null.</returns>
    private static Texture2D GetSelectionBannerEnrouteOverlayTexture(
        UIContext uiContext,
        Fleet fleet,
        ISceneNode bannerStatusSource,
        bool usesSummaryBanner,
        string ownerFactionId
    )
    {
        if (bannerStatusSource is CapitalShip capitalShip)
        {
            if (!IsItemInTransit(fleet, capitalShip))
                return null;

            return usesSummaryBanner
                ? GetFleetBannerStatusTexture(uiContext, ownerFactionId, damaged: false)
                : uiContext.GetTexture(capitalShip.InTransitImagePath);
        }

        return bannerStatusSource is Fleet && IsFleetInTransit(fleet)
            ? GetFleetBannerStatusTexture(uiContext, ownerFactionId, damaged: false)
            : null;
    }

    /// <summary>
    /// Resolves the current selection's damaged banner overlay.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="bannerStatusSource">The row supplying the summary status.</param>
    /// <param name="usesSummaryBanner">Whether multiple rows contribute to the summary.</param>
    /// <param name="ownerFactionId">The selected rows' owner.</param>
    /// <returns>The resolved damaged overlay, or null.</returns>
    private static Texture2D GetSelectionBannerDamagedOverlayTexture(
        UIContext uiContext,
        ISceneNode bannerStatusSource,
        bool usesSummaryBanner,
        string ownerFactionId
    )
    {
        if (bannerStatusSource is CapitalShip capitalShip)
        {
            if (!capitalShip.NeedsRepair)
                return null;

            return usesSummaryBanner
                ? GetFleetBannerStatusTexture(uiContext, ownerFactionId, damaged: true)
                : uiContext.GetTexture(capitalShip.DamagedImagePath);
        }

        if (
            bannerStatusSource is not Fleet fleet
            || fleet.GetChildren<CapitalShip>().Any(ship => ship.NeedsRepair) != true
        )
            return null;

        return GetFleetBannerStatusTexture(uiContext, ownerFactionId, damaged: true);
    }

    /// <summary>
    /// Resolves a fleet-summary status overlay for one faction.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The selected rows' owner.</param>
    /// <param name="damaged">Whether to return damage instead of transit artwork.</param>
    /// <returns>The resolved status overlay, or null.</returns>
    private static Texture2D GetFleetBannerStatusTexture(
        UIContext uiContext,
        string ownerFactionId,
        bool damaged
    )
    {
        StatusWindowTheme status = uiContext.GetTheme(ownerFactionId)?.StrategyWindows?.Status;
        return uiContext.GetTexture(
            damaged ? status?.FleetBannerDamagedImagePath : status?.FleetBannerEnrouteImagePath
        );
    }

    /// <summary>
    /// Resolves the configured faction color for a selected fleet owner.
    /// </summary>
    /// <param name="uiContext">The current presentation context.</param>
    /// <param name="ownerFactionId">The selected fleet owner.</param>
    /// <returns>The configured highlight text color.</returns>
    private static Color32 GetHighlightTextColor(UIContext uiContext, string ownerFactionId)
    {
        return uiContext.GetTheme(ownerFactionId)?.GetHighlightTextColor() ?? Color.white;
    }

    /// <summary>
    /// Reports whether one fleet is currently in transit.
    /// </summary>
    /// <param name="fleet">The fleet to inspect.</param>
    /// <returns>True when the fleet has movement state.</returns>
    private static bool IsFleetInTransit(Fleet fleet)
    {
        return fleet?.Movement != null;
    }

    /// <summary>
    /// Reports whether one detail item inherits or owns in-transit state.
    /// </summary>
    /// <param name="fleet">The selected fleet.</param>
    /// <param name="item">The detail item.</param>
    /// <returns>True when the fleet, item, or owning capital ship is moving.</returns>
    private static bool IsItemInTransit(Fleet fleet, ISceneNode item)
    {
        return fleet?.Movement != null
            || item is IMovable movable && movable.GetTransitMovement() != null;
    }

    /// <summary>
    /// Selects a preferred non-empty status-art path with a fallback.
    /// </summary>
    /// <param name="preferredPath">The preferred compact path.</param>
    /// <param name="fallbackPath">The fallback regular path.</param>
    /// <returns>The selected path.</returns>
    private static string SelectStatusPath(string preferredPath, string fallbackPath)
    {
        return !string.IsNullOrEmpty(preferredPath) ? preferredPath : fallbackPath;
    }

    /// <summary>
    /// Gets the current presentation context and rejects incomplete composition.
    /// </summary>
    /// <returns>The current strategy presentation context.</returns>
    private UIContext GetUIContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException("The strategy UI context is unavailable.");
    }
}
