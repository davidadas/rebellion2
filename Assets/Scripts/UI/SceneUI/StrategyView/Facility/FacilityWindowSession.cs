using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

/// <summary>
/// Owns the ordered facility inventory snapshot and mutable interaction state for one window.
/// </summary>
internal sealed class FacilityWindowSession
{
    private readonly Dictionary<ManufacturingType, (string PlanetId, string ItemId)> destinations =
        new Dictionary<ManufacturingType, (string PlanetId, string ItemId)>();
    private readonly Dictionary<FacilityWindowTab, int> displayCounts =
        new Dictionary<FacilityWindowTab, int>();
    private readonly Dictionary<FacilityWindowTab, List<Building>> itemsByTab =
        new Dictionary<FacilityWindowTab, List<Building>>();
    private readonly Func<SelectionModifierState> getSelectionModifiers;
    private readonly HashSet<string> selectedBuildingIds = new HashSet<string>(
        StringComparer.Ordinal
    );
    private readonly HashSet<int> selectedCards = new HashSet<int>();
    private string contextBuildingId;

    public FacilityWindowTab ActiveTab { get; private set; } = FacilityWindowTab.Manufacturing;

    public FacilityWindowTab? ContextManufacturingTab { get; private set; }

    public SelectionClick<FacilityWindowTab?> ManufacturingClick { get; } = new();

    public GalaxyMapPlanet Planet { get; private set; }

    public IReadOnlyCollection<string> SelectedBuildingIds => selectedBuildingIds;

    public IReadOnlyCollection<int> SelectedCards => selectedCards;

    public SelectionClick<string> SelectionClick { get; } = new();

    public UIWindow Window { get; }

    /// <summary>
    /// Creates a facility-window session for one represented strategy planet.
    /// </summary>
    /// <param name="window">The owning facility window.</param>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="getSelectionModifiers">Returns the configured modifiers currently held.</param>
    public FacilityWindowSession(
        UIWindow window,
        GalaxyMapPlanet planet,
        Func<SelectionModifierState> getSelectionModifiers = null
    )
    {
        Window = window ?? throw new ArgumentNullException(nameof(window));
        this.getSelectionModifiers = getSelectionModifiers ?? (() => default);
        RebindPlanet(planet);
    }

    /// <summary>
    /// Rebinds the session to the refreshed projection of its represented planet.
    /// </summary>
    /// <param name="planet">The refreshed strategy planet projection.</param>
    public void RebindPlanet(GalaxyMapPlanet planet)
    {
        if (planet?.Planet == null)
            throw new ArgumentException(
                "A facility session requires a projected planet.",
                nameof(planet)
            );

        destinations.Clear();
        Planet = planet;
        Reconcile();
    }

    /// <summary>
    /// Refreshes queue membership while retaining the current planet projection and selections.
    /// </summary>
    /// <param name="producer">The matching producer already authorized by the facility controller.</param>
    public void RefreshManufacturingQueue(Planet producer)
    {
        Planet projected = Planet?.Planet;
        if (
            producer == null
            || projected == null
            || projected.InstanceID != producer.InstanceID
            || projected.OwnerInstanceID != producer.OwnerInstanceID
            || ReferenceEquals(projected, producer)
        )
            return;

        projected.ManufacturingQueue = producer.ManufacturingQueue.ToDictionary(
            entry => entry.Key,
            entry => new List<IManufacturable>(entry.Value)
        );
    }

    /// <summary>
    /// Rebuilds the ordered tab snapshot and reconciles interaction state by building identity.
    /// </summary>
    public void Reconcile()
    {
        foreach (FacilityWindowTab tab in FacilityWindowRenderData.OrderedTabs)
        {
            List<Building> items = FacilityWindowInventory.GetItems(Planet?.Planet, tab);
            itemsByTab[tab] = items;
            displayCounts[tab] = GetDisplayCount(Planet?.Planet, tab, items.Count);
        }

        if (ActiveTab == FacilityWindowTab.Manufacturing)
        {
            selectedBuildingIds.Clear();
            contextBuildingId = null;
            selectedCards.RemoveWhere(index =>
                !FacilityManufacturingLaneCatalog.GetTab(index).HasValue
            );
            return;
        }

        selectedCards.Clear();
        ContextManufacturingTab = null;
        IReadOnlyList<Building> inventoryItems = GetItems(ActiveTab);
        HashSet<string> availableIds = new HashSet<string>(
            inventoryItems.Select(GetBuildingID).Where(id => !string.IsNullOrEmpty(id)),
            StringComparer.Ordinal
        );
        selectedBuildingIds.RemoveWhere(id => !availableIds.Contains(id));
        if (!availableIds.Contains(contextBuildingId))
            contextBuildingId = null;
    }

    /// <summary>
    /// Gets the ordered facility snapshot for one tab.
    /// </summary>
    /// <param name="tab">The requested facility tab.</param>
    /// <returns>The session-owned ordered buildings.</returns>
    public IReadOnlyList<Building> GetItems(FacilityWindowTab tab)
    {
        return itemsByTab.TryGetValue(tab, out List<Building> items)
            ? items
            : Array.Empty<Building>();
    }

    /// <summary>
    /// Gets the number of authored item slots displayed by one tab.
    /// </summary>
    /// <param name="tab">The requested facility tab.</param>
    /// <returns>The displayed item-slot count.</returns>
    public int GetDisplayCount(FacilityWindowTab tab)
    {
        return displayCounts.TryGetValue(tab, out int count) ? count : 0;
    }

    /// <summary>
    /// Changes the active tab and clears incompatible interaction state.
    /// </summary>
    /// <param name="tab">The selected facility tab.</param>
    public void SetActiveTab(FacilityWindowTab tab)
    {
        if (ActiveTab == tab)
            return;

        ActiveTab = tab;
        ClearSelection();
    }

    /// <summary>
    /// Gets the singular selected manufacturing lane.
    /// </summary>
    /// <returns>The selected manufacturing tab, or null.</returns>
    public FacilityWindowTab? GetSelectedManufacturingTab()
    {
        if (ActiveTab != FacilityWindowTab.Manufacturing || selectedCards.Count != 1)
            return null;

        return FacilityManufacturingLaneCatalog.GetTab(selectedCards.First());
    }

    /// <summary>
    /// Gets the context-targeted or singular selected manufacturing lane.
    /// </summary>
    /// <returns>The context manufacturing tab, or null.</returns>
    public FacilityWindowTab? GetContextManufacturingTab()
    {
        return ActiveTab == FacilityWindowTab.Manufacturing
            ? ContextManufacturingTab ?? GetSelectedManufacturingTab()
            : null;
    }

    /// <summary>
    /// Captures one manufacturing lane as the active context target.
    /// </summary>
    /// <param name="tab">The manufacturing facility tab.</param>
    public void CaptureManufacturingContext(FacilityWindowTab tab)
    {
        ContextManufacturingTab = tab;
        contextBuildingId = null;
    }

    /// <summary>
    /// Applies normal selection rules to one manufacturing lane.
    /// </summary>
    /// <param name="cardIndex">The manufacturing lane index.</param>
    /// <param name="modifiers">The captured click modifiers, or null for the current bindings.</param>
    public void SelectManufacturingCard(int cardIndex, SelectionModifierState? modifiers = null)
    {
        SelectableListSelection.SelectIndexedItem(
            selectedCards,
            cardIndex,
            FacilityManufacturingLaneCatalog.Count,
            modifiers ?? getSelectionModifiers()
        );
    }

    /// <summary>
    /// Preserves a selected group when a drag starts on one of its lanes.
    /// </summary>
    /// <param name="cardIndex">The pressed lane.</param>
    /// <param name="modifiers">The selection modifiers at press time.</param>
    public void SelectManufacturingCardForDrag(int cardIndex, SelectionModifierState modifiers)
    {
        if (modifiers.MultiSelect && selectedCards.Contains(cardIndex))
            return;

        SelectableListSelection.SelectIndexedItemForDrag(
            selectedCards,
            cardIndex,
            FacilityManufacturingLaneCatalog.Count,
            modifiers
        );
    }

    /// <summary>
    /// Selects one manufacturing lane for a context command.
    /// </summary>
    /// <param name="tab">The manufacturing facility tab.</param>
    public void SelectManufacturingCardForContext(FacilityWindowTab tab)
    {
        int? cardIndex = FacilityManufacturingLaneCatalog.GetCardIndex(tab);
        if (!cardIndex.HasValue)
            return;

        CaptureManufacturingContext(tab);
        SelectContextItem(selectedCards, cardIndex.Value);
    }

    /// <summary>
    /// Captures one inventory building as the active context target.
    /// </summary>
    /// <param name="itemIndex">The targeted inventory display index.</param>
    public void CaptureBuildingContext(int itemIndex)
    {
        ContextManufacturingTab = null;
        contextBuildingId = GetBuildingID(GetInventoryBuilding(itemIndex));
    }

    /// <summary>
    /// Selects one inventory building for a context command.
    /// </summary>
    /// <param name="itemIndex">The targeted inventory display index.</param>
    public void SelectBuildingForContext(int itemIndex)
    {
        CaptureBuildingContext(itemIndex);
        if (
            string.IsNullOrEmpty(contextBuildingId)
            || selectedBuildingIds.Contains(contextBuildingId)
        )
            return;

        selectedBuildingIds.Clear();
        selectedBuildingIds.Add(contextBuildingId);
    }

    /// <summary>
    /// Applies normal selection rules to one inventory building.
    /// </summary>
    /// <param name="itemIndex">The selected display index.</param>
    /// <param name="modifiers">The captured click modifiers, or null to read the current bindings.</param>
    public void SelectBuilding(int itemIndex, SelectionModifierState? modifiers = null)
    {
        IReadOnlyList<Building> items = GetItems(ActiveTab);
        if (
            itemIndex < 0
            || itemIndex >= items.Count
            || string.IsNullOrEmpty(GetBuildingID(items[itemIndex]))
        )
            return;

        HashSet<int> selectedIndexes = GetSelectedIndexes(items);
        SelectableListSelection.SelectIndexedItem(
            selectedIndexes,
            itemIndex,
            items.Count,
            modifiers ?? getSelectionModifiers()
        );
        StoreSelectedBuildings(items, selectedIndexes);
    }

    /// <summary>
    /// Applies drag-selection rules to one inventory building.
    /// </summary>
    /// <param name="itemIndex">The pressed display index.</param>
    /// <param name="itemsPerRow">The number of inventory items in each visual row.</param>
    /// <param name="modifiers">The captured click modifiers, or null to read the current bindings.</param>
    public void SelectBuildingForDrag(
        int itemIndex,
        int itemsPerRow = 1,
        SelectionModifierState? modifiers = null
    )
    {
        IReadOnlyList<Building> items = GetItems(ActiveTab);
        if (
            itemIndex < 0
            || itemIndex >= items.Count
            || string.IsNullOrEmpty(GetBuildingID(items[itemIndex]))
        )
            return;

        HashSet<int> selectedIndexes = GetSelectedIndexes(items);
        SelectableListSelection.SelectIndexedItemForDrag(
            selectedIndexes,
            itemIndex,
            items.Count,
            modifiers ?? getSelectionModifiers(),
            itemsPerRow
        );
        StoreSelectedBuildings(items, selectedIndexes);
    }

    /// <summary>
    /// Gets selected inventory indexes in current display order.
    /// </summary>
    /// <returns>The selected inventory indexes.</returns>
    public IReadOnlyCollection<int> GetSelectedBuildingIndexes()
    {
        return GetSelectedIndexes(GetItems(ActiveTab));
    }

    /// <summary>
    /// Reports whether one current inventory index remains selected.
    /// </summary>
    /// <param name="itemIndex">The current inventory display index.</param>
    /// <returns>True when the represented building is selected.</returns>
    public bool IsBuildingSelected(int itemIndex)
    {
        IReadOnlyList<Building> items = GetItems(ActiveTab);
        return itemIndex >= 0
            && itemIndex < items.Count
            && selectedBuildingIds.Contains(GetBuildingID(items[itemIndex]));
    }

    /// <summary>
    /// Reports whether every selected inventory building can change its delivery destination.
    /// </summary>
    /// <returns>True when the selection is non-empty and every building is under construction.</returns>
    public bool CanDragSelectedBuildings()
    {
        List<Building> selected = GetSelectedBuildings();
        return selected.Count > 0
            && selected.All(StrategyContextMenuAvailability.CanRetargetBuilding);
    }

    /// <summary>
    /// Selects a represented building while navigating to its inventory tab.
    /// </summary>
    /// <param name="tab">The building's inventory tab.</param>
    /// <param name="building">The represented building.</param>
    /// <returns>True when the building belongs to the represented inventory tab.</returns>
    public bool SelectBuilding(FacilityWindowTab tab, Building building)
    {
        string buildingId = GetBuildingID(building);
        if (
            string.IsNullOrEmpty(buildingId)
            || !GetItems(tab).Any(item => GetBuildingID(item) == buildingId)
        )
            return false;

        SetActiveTab(tab);
        ClearSelection();
        selectedBuildingIds.Add(buildingId);
        return true;
    }

    /// <summary>
    /// Gets selected inventory buildings in current display order.
    /// </summary>
    /// <returns>The selected buildings.</returns>
    public List<Building> GetSelectedBuildings()
    {
        return GetItems(ActiveTab)
            .Where(item => selectedBuildingIds.Contains(GetBuildingID(item)))
            .ToList();
    }

    /// <summary>
    /// Gets the context-targeted inventory building.
    /// </summary>
    /// <returns>The context building, or null.</returns>
    public Building GetContextBuilding()
    {
        return string.IsNullOrEmpty(contextBuildingId)
            ? null
            : GetItems(ActiveTab).FirstOrDefault(item => GetBuildingID(item) == contextBuildingId);
    }

    /// <summary>
    /// Gets the singular selected building or the current context building.
    /// </summary>
    /// <returns>The status building, or null.</returns>
    public Building GetStatusBuilding()
    {
        List<Building> selected = GetSelectedBuildings();
        return selected.Count == 1 ? selected[0] : GetContextBuilding();
    }

    /// <summary>
    /// Gets the current inventory building at one display index.
    /// </summary>
    /// <param name="itemIndex">The active inventory display index.</param>
    /// <returns>The represented building, or null.</returns>
    public Building GetInventoryBuilding(int itemIndex)
    {
        IReadOnlyList<Building> items = GetItems(ActiveTab);
        return itemIndex >= 0 && itemIndex < items.Count ? items[itemIndex] : null;
    }

    /// <summary>
    /// Stores one manufacturing destination as an inseparable planet and item pair.
    /// </summary>
    /// <param name="type">The manufacturing category.</param>
    /// <param name="planetId">The destination planet identifier.</param>
    /// <param name="itemId">The optional destination entity identifier.</param>
    public void SetDestination(ManufacturingType type, string planetId, string itemId)
    {
        if (string.IsNullOrEmpty(planetId))
            throw new ArgumentException("A destination planet is required.", nameof(planetId));

        destinations[type] = (planetId, itemId);
    }

    /// <summary>
    /// Gets one manufacturing destination pair with the represented planet fallback.
    /// </summary>
    /// <param name="type">The manufacturing category.</param>
    /// <param name="planetId">Receives the destination planet identifier.</param>
    /// <param name="itemId">Receives the optional destination entity identifier.</param>
    public void GetDestination(ManufacturingType type, out string planetId, out string itemId)
    {
        if (destinations.TryGetValue(type, out (string PlanetId, string ItemId) destination))
        {
            planetId = destination.PlanetId;
            itemId = destination.ItemId;
            return;
        }

        planetId = Planet?.Planet?.InstanceID;
        itemId = null;
    }

    /// <summary>
    /// Clears context state without changing the active selection.
    /// </summary>
    public void ClearContext()
    {
        ContextManufacturingTab = null;
        contextBuildingId = null;
    }

    /// <summary>
    /// Clears selection and context state.
    /// </summary>
    public void ClearSelection()
    {
        ManufacturingClick.Cancel();
        SelectionClick.Cancel();
        selectedCards.Clear();
        selectedBuildingIds.Clear();
        ClearContext();
    }

    /// <summary>
    /// Resolves durable building selection to current display indexes.
    /// </summary>
    /// <param name="items">The active inventory buildings in display order.</param>
    /// <returns>The selected display indexes.</returns>
    private HashSet<int> GetSelectedIndexes(IReadOnlyList<Building> items)
    {
        HashSet<int> indexes = new HashSet<int>();
        for (int index = 0; index < items.Count; index++)
        {
            if (selectedBuildingIds.Contains(GetBuildingID(items[index])))
                indexes.Add(index);
        }

        return indexes;
    }

    /// <summary>
    /// Replaces durable building selection from current display indexes.
    /// </summary>
    /// <param name="items">The active inventory buildings in display order.</param>
    /// <param name="indexes">The selected display indexes.</param>
    private void StoreSelectedBuildings(
        IReadOnlyList<Building> items,
        IReadOnlyCollection<int> indexes
    )
    {
        selectedBuildingIds.Clear();
        foreach (int index in indexes)
        {
            string buildingId =
                index >= 0 && index < items.Count ? GetBuildingID(items[index]) : null;
            if (!string.IsNullOrEmpty(buildingId))
                selectedBuildingIds.Add(buildingId);
        }
    }

    /// <summary>
    /// Gets the stable identifier for one inventory building.
    /// </summary>
    /// <param name="building">The inventory building.</param>
    /// <returns>The building identifier, or null.</returns>
    private static string GetBuildingID(Building building)
    {
        return building?.InstanceID;
    }

    /// <summary>
    /// Gets the authored display count for a refreshed facility-tab snapshot.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <param name="tab">The facility tab.</param>
    /// <param name="buildingCount">The number of matching buildings.</param>
    /// <returns>The number of displayed item slots.</returns>
    private static int GetDisplayCount(Planet planet, FacilityWindowTab tab, int buildingCount)
    {
        return tab switch
        {
            FacilityWindowTab.Manufacturing => 1,
            FacilityWindowTab.Mines => planet?.NumRawResourceNodes ?? 0,
            _ => buildingCount,
        };
    }

    /// <summary>
    /// Selects one context index unless it already belongs to the selection.
    /// </summary>
    /// <param name="selection">The semantic manufacturing selection.</param>
    /// <param name="index">The context lane index.</param>
    private static void SelectContextItem(HashSet<int> selection, int index)
    {
        if (selection.Contains(index))
            return;

        selection.Clear();
        selection.Add(index);
    }
}
