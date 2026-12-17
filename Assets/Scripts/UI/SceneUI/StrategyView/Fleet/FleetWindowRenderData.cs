using System;
using System.Collections.Generic;
using Rebellion.SceneGraph;
using UnityEngine;

/// <summary>
/// Identifies one tab in the authored fleet-window order.
/// </summary>
public enum FleetWindowTab
{
    CapitalShips = 0,
    Starfighters = 1,
    Regiments = 2,
    Personnel = 3,
}

/// <summary>
/// Contains immutable presentation data for one fleet-list row.
/// </summary>
public sealed class FleetListRowRenderData
{
    public int FleetIndex { get; }

    public bool IsCapitalShip { get; }

    public bool ShowTreeBranch { get; }

    public bool TreeHasHorizontalBranch { get; }

    public bool TreeContinuesAbove { get; }

    public bool TreeContinuesBelow { get; }

    public string Name { get; }

    public Texture IconTexture { get; }

    public IReadOnlyList<GameplayArtworkLayer> ArtworkLayerOrder { get; }

    public Texture EnrouteOverlayTexture { get; }

    public Texture DamagedOverlayTexture { get; }

    public Texture DisabledHyperdriveBadgeTexture { get; }

    public Texture StarfighterBadgeTexture { get; }

    public Texture TroopBadgeTexture { get; }

    public Texture PersonnelBadgeTexture { get; }

    public Texture SelectionTexture { get; }

    /// <summary>
    /// Creates one complete fleet-list row snapshot.
    /// </summary>
    /// <param name="name">The displayed fleet name.</param>
    /// <param name="iconTexture">The fleet icon.</param>
    /// <param name="enrouteOverlayTexture">The optional in-transit overlay.</param>
    /// <param name="damagedOverlayTexture">The optional damaged overlay.</param>
    /// <param name="starfighterBadgeTexture">The optional starfighter badge.</param>
    /// <param name="troopBadgeTexture">The optional troop badge.</param>
    /// <param name="personnelBadgeTexture">The optional personnel badge.</param>
    /// <param name="selectionTexture">The optional selection frame.</param>
    /// <param name="fleetIndex">The represented fleet's collection index.</param>
    /// <param name="isCapitalShip">Whether this is an expanded capital-ship row.</param>
    /// <param name="showTreeBranch">Whether the row draws a branch into its icon.</param>
    /// <param name="treeContinuesAbove">Whether the branch stem reaches the row's top edge.</param>
    /// <param name="treeContinuesBelow">Whether the branch stem reaches the row's bottom edge.</param>
    /// <param name="treeHasHorizontalBranch">Whether the branch reaches horizontally into the row.</param>
    /// <param name="artworkLayerOrder">The optional ship artwork drawing order.</param>
    /// <param name="disabledHyperdriveBadgeTexture">The optional disabled hyperdrive badge.</param>
    public FleetListRowRenderData(
        string name,
        Texture iconTexture,
        Texture enrouteOverlayTexture,
        Texture damagedOverlayTexture,
        Texture starfighterBadgeTexture,
        Texture troopBadgeTexture,
        Texture personnelBadgeTexture,
        Texture selectionTexture,
        int fleetIndex = -1,
        bool isCapitalShip = false,
        bool showTreeBranch = false,
        bool treeContinuesAbove = false,
        bool treeContinuesBelow = false,
        bool treeHasHorizontalBranch = false,
        IReadOnlyList<GameplayArtworkLayer> artworkLayerOrder = null,
        Texture disabledHyperdriveBadgeTexture = null
    )
    {
        FleetIndex = fleetIndex;
        IsCapitalShip = isCapitalShip;
        ShowTreeBranch = showTreeBranch;
        TreeHasHorizontalBranch = treeHasHorizontalBranch;
        TreeContinuesAbove = treeContinuesAbove;
        TreeContinuesBelow = treeContinuesBelow;
        Name = name ?? string.Empty;
        IconTexture = iconTexture;
        ArtworkLayerOrder = artworkLayerOrder;
        EnrouteOverlayTexture = enrouteOverlayTexture;
        DamagedOverlayTexture = damagedOverlayTexture;
        DisabledHyperdriveBadgeTexture = disabledHyperdriveBadgeTexture;
        StarfighterBadgeTexture = starfighterBadgeTexture;
        TroopBadgeTexture = troopBadgeTexture;
        PersonnelBadgeTexture = personnelBadgeTexture;
        SelectionTexture = selectionTexture;
    }
}

/// <summary>
/// Contains immutable presentation data for one fleet-window tab.
/// </summary>
public sealed class FleetWindowTabRenderData
{
    public FleetWindowTab Tab { get; }

    public Texture Texture { get; }

    public Texture PressedTexture { get; }

    /// <summary>
    /// Creates one tab presentation snapshot.
    /// </summary>
    /// <param name="tab">The represented fleet tab.</param>
    /// <param name="texture">The tab's current texture.</param>
    /// <param name="pressedTexture">The tab's pressed texture.</param>
    public FleetWindowTabRenderData(FleetWindowTab tab, Texture texture, Texture pressedTexture)
    {
        Tab = tab;
        Texture = texture;
        PressedTexture = pressedTexture;
    }
}

/// <summary>
/// Contains immutable presentation data for one fleet window.
/// </summary>
public sealed class FleetWindowRenderData
{
    private static readonly FleetWindowTab[] _orderedTabs =
    {
        FleetWindowTab.CapitalShips,
        FleetWindowTab.Starfighters,
        FleetWindowTab.Regiments,
        FleetWindowTab.Personnel,
    };
    private static readonly IReadOnlyList<FleetWindowTab> _readOnlyOrderedTabs = Array.AsReadOnly(
        _orderedTabs
    );

    public static int TabCount => _orderedTabs.Length;

    public static IReadOnlyList<FleetWindowTab> OrderedTabs => _readOnlyOrderedTabs;

    public int X { get; }

    public int Y { get; }

    public Texture TitleTexture { get; }

    public string Caption { get; }

    public Texture DetailBackgroundTexture { get; }

    public IReadOnlyList<FleetListRowRenderData> FleetRows { get; }

    public FleetWindowTab ActiveTab { get; }

    public int SelectedFleetIndex { get; }

    public bool HasSelectedFleet { get; }

    public Texture BannerTexture { get; }

    public IReadOnlyList<GameplayArtworkLayer> BannerArtworkLayerOrder { get; }

    public Texture BannerEnrouteOverlayTexture { get; }

    public Texture BannerDamagedOverlayTexture { get; }

    public string FleetName { get; }

    public Color32 FleetNameColor { get; }

    public bool ShowCapacity { get; }

    public string CapacityLeft { get; }

    public string CapacityRight { get; }

    public IReadOnlyList<FleetWindowTabRenderData> Tabs { get; }

    public IReadOnlyList<StrategyUnitCardRenderData> DetailItems { get; }

    public int RenameFleetRowIndex { get; }

    public int RenameDetailItemIndex { get; }

    public string RenameText { get; }

    /// <summary>
    /// Creates one complete fleet-window presentation snapshot.
    /// </summary>
    /// <param name="x">The source-space horizontal position.</param>
    /// <param name="y">The source-space vertical position.</param>
    /// <param name="titleTexture">The active or inactive title texture.</param>
    /// <param name="caption">The displayed planet name.</param>
    /// <param name="detailBackgroundTexture">The selected faction's detail background.</param>
    /// <param name="fleetRows">The ordered fleet-list rows.</param>
    /// <param name="activeTab">The selected detail tab.</param>
    /// <param name="selectedFleetIndex">The selected fleet-row index.</param>
    /// <param name="hasSelectedFleet">Whether the detail panel has a selected fleet.</param>
    /// <param name="bannerTexture">The selected fleet banner.</param>
    /// <param name="bannerEnrouteOverlayTexture">The selected fleet in-transit overlay.</param>
    /// <param name="bannerDamagedOverlayTexture">The selected fleet damaged overlay.</param>
    /// <param name="fleetName">The selected fleet name.</param>
    /// <param name="fleetNameColor">The selected fleet name color.</param>
    /// <param name="showCapacity">Whether capacity values are visible.</param>
    /// <param name="capacityLeft">The current capacity value.</param>
    /// <param name="capacityRight">The maximum capacity value.</param>
    /// <param name="tabs">The ordered tab presentations.</param>
    /// <param name="detailItems">The ordered selected-fleet detail cards.</param>
    /// <param name="renameFleetRowIndex">The fleet-row rename target, or -1.</param>
    /// <param name="renameDetailItemIndex">The detail-card rename target, or -1.</param>
    /// <param name="renameText">The current rename value.</param>
    /// <param name="bannerArtworkLayerOrder">The selected ship's optional drawing order.</param>
    public FleetWindowRenderData(
        int x,
        int y,
        Texture titleTexture,
        string caption,
        Texture detailBackgroundTexture,
        IReadOnlyList<FleetListRowRenderData> fleetRows,
        FleetWindowTab activeTab,
        int selectedFleetIndex,
        bool hasSelectedFleet,
        Texture bannerTexture,
        Texture bannerEnrouteOverlayTexture,
        Texture bannerDamagedOverlayTexture,
        string fleetName,
        Color32 fleetNameColor,
        bool showCapacity,
        string capacityLeft,
        string capacityRight,
        IReadOnlyList<FleetWindowTabRenderData> tabs,
        IReadOnlyList<StrategyUnitCardRenderData> detailItems,
        int renameFleetRowIndex,
        int renameDetailItemIndex,
        string renameText,
        IReadOnlyList<GameplayArtworkLayer> bannerArtworkLayerOrder = null
    )
    {
        X = x;
        Y = y;
        TitleTexture = titleTexture;
        Caption = caption ?? string.Empty;
        DetailBackgroundTexture = detailBackgroundTexture;
        FleetRows = Copy(fleetRows, nameof(fleetRows));
        ActiveTab = activeTab;
        SelectedFleetIndex = selectedFleetIndex;
        HasSelectedFleet = hasSelectedFleet;
        BannerTexture = bannerTexture;
        BannerArtworkLayerOrder = bannerArtworkLayerOrder;
        BannerEnrouteOverlayTexture = bannerEnrouteOverlayTexture;
        BannerDamagedOverlayTexture = bannerDamagedOverlayTexture;
        FleetName = fleetName ?? string.Empty;
        FleetNameColor = fleetNameColor;
        ShowCapacity = showCapacity;
        CapacityLeft = capacityLeft ?? string.Empty;
        CapacityRight = capacityRight ?? string.Empty;
        Tabs = Copy(tabs, nameof(tabs));
        DetailItems = Copy(detailItems, nameof(detailItems));
        RenameFleetRowIndex = renameFleetRowIndex;
        RenameDetailItemIndex = renameDetailItemIndex;
        RenameText = renameText ?? string.Empty;
    }

    /// <summary>
    /// Resolves the image-frame offset for a detail tab's unit cards.
    /// </summary>
    /// <param name="tab">The represented detail tab.</param>
    /// <returns>The vertical offset in source units.</returns>
    public static int GetDetailEntityFrameYOffset(FleetWindowTab tab) =>
        tab == FleetWindowTab.CapitalShips ? -1 : 0;

    /// <summary>
    /// Copies a required presentation collection into a read-only snapshot.
    /// </summary>
    /// <typeparam name="T">The collection element type.</typeparam>
    /// <param name="items">The source collection.</param>
    /// <param name="parameterName">The source parameter name.</param>
    /// <returns>The isolated read-only collection.</returns>
    private static IReadOnlyList<T> Copy<T>(IReadOnlyList<T> items, string parameterName)
    {
        return new List<T>(items ?? throw new ArgumentNullException(parameterName)).AsReadOnly();
    }
}
