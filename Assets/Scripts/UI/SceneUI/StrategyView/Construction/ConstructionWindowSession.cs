using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

/// <summary>
/// Owns the ordered build-template snapshot and mutable interaction state for one construction window.
/// </summary>
internal sealed class ConstructionWindowSession
{
    private const int _minimumBuildCount = 1;
    private const int _defaultMaximumBuildCount = byte.MaxValue;

    private readonly List<IManufacturable> items = new List<IManufacturable>();
    private int maximumBuildCount = _defaultMaximumBuildCount;
    private bool orderInitialized;
    private string selectedItemTypeId;

    public int BuildCount { get; private set; } = _minimumBuildCount;

    public string DestinationItemId { get; private set; }

    public string DestinationPlanetId { get; private set; }

    public bool DropdownOpen { get; private set; }

    public IReadOnlyList<IManufacturable> Items => items;

    public FacilityWindowTab ManufacturingTab { get; private set; }

    public GalaxyMapPlanet Planet { get; private set; }

    public IManufacturable SelectedItem =>
        SelectedItemIndex >= 0 && SelectedItemIndex < items.Count ? items[SelectedItemIndex] : null;

    public int SelectedItemIndex { get; private set; }

    public UIWindow SourceWindow { get; private set; }

    public UIWindow Window { get; }

    /// <summary>
    /// Creates state for one construction window.
    /// </summary>
    /// <param name="window">The owning construction window.</param>
    /// <param name="planet">The producing strategy planet.</param>
    /// <param name="sourceWindow">The originating facility window.</param>
    /// <param name="manufacturingTab">The requested manufacturing facility tab.</param>
    /// <param name="destinationPlanetId">The destination planet identifier.</param>
    /// <param name="destinationItemId">The destination entity identifier.</param>
    public ConstructionWindowSession(
        UIWindow window,
        GalaxyMapPlanet planet,
        UIWindow sourceWindow,
        FacilityWindowTab manufacturingTab,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        Window = window ?? throw new ArgumentNullException(nameof(window));
        Planet = planet;
        SourceWindow = sourceWindow;
        ManufacturingTab = manufacturingTab;
        DestinationPlanetId = destinationPlanetId;
        DestinationItemId = destinationItemId;
    }

    /// <summary>
    /// Applies external session inputs and resets local state only when the panel changes.
    /// </summary>
    /// <param name="planet">The producing strategy planet.</param>
    /// <param name="sourceWindow">The originating facility window.</param>
    /// <param name="manufacturingTab">The requested manufacturing facility tab.</param>
    /// <param name="destinationPlanetId">The destination planet identifier.</param>
    /// <param name="destinationItemId">The destination entity identifier.</param>
    public void Reinitialize(
        GalaxyMapPlanet planet,
        UIWindow sourceWindow,
        FacilityWindowTab manufacturingTab,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        Planet = planet;
        SourceWindow = sourceWindow;
        DestinationPlanetId = destinationPlanetId;
        DestinationItemId = destinationItemId;
        if (ManufacturingTab == manufacturingTab)
            return;

        ManufacturingTab = manufacturingTab;
        ResetDialog();
    }

    /// <summary>
    /// Replaces the stale strategy-planet projection without changing local interaction state.
    /// </summary>
    /// <param name="planet">The refreshed strategy planet.</param>
    /// <param name="findVisibleNode">Resolves the current idle lane target on the visible map.</param>
    public void RebindPlanet(GalaxyMapPlanet planet, Func<string, ISceneNode> findVisibleNode)
    {
        Planet = planet;
        // Advisor requests own their destination. Facility dialogs follow the lane
        // when its last product completes or the producer changes hands.
        if (
            SourceWindow == null
            || planet?.Planet == null
            || FacilityManufacturingLaneCatalog.GetManufacturingType(ManufacturingTab)
                is not ManufacturingType type
        )
            return;

        planet.Planet.ManufacturingQueue.TryGetValue(type, out var queue);
        IManufacturable current = queue?.FirstOrDefault(item =>
            item.GetManufacturingStatus() == ManufacturingStatus.Building
        );
        string savedId = planet.Planet.GetManufacturingDestinationID(type);
        ISceneNode target =
            current != null ? current.GetManufacturingDestination()
            : savedId == null ? planet.Planet
            : findVisibleNode(savedId);
        if (target == null)
        {
            // Keep a missing explicit target unresolved so Start cannot redirect the order.
            DestinationItemId = savedId ?? DestinationItemId;
            return;
        }
        DestinationPlanetId = (target as Planet ?? target.GetParentOfType<Planet>())?.InstanceID;
        DestinationItemId = target is Planet ? null : target.InstanceID;
    }

    /// <summary>
    /// Replaces the ordered build-template snapshot and reconciles selection by template identity.
    /// </summary>
    /// <param name="availableItems">The currently available templates in display order.</param>
    public void SetItems(IReadOnlyList<IManufacturable> availableItems)
    {
        int previousIndex = SelectedItemIndex;
        items.Clear();
        if (availableItems != null)
            items.AddRange(availableItems);

        SelectedItemIndex = FindItemIndex(items, selectedItemTypeId);
        if (SelectedItemIndex < 0 && items.Count > 0)
            SelectedItemIndex = Math.Max(0, Math.Min(previousIndex, items.Count - 1));

        selectedItemTypeId = GetItemTypeID(SelectedItem);
        if (items.Count == 0)
        {
            SelectedItemIndex = 0;
            DropdownOpen = false;
        }
    }

    /// <summary>
    /// Initializes the editable selection from the active manufacturing order once.
    /// </summary>
    /// <param name="itemTypeId">The active product type identifier, or null for an empty lane.</param>
    /// <param name="buildCount">The active unfinished quantity.</param>
    public void InitializeOrder(string itemTypeId, int buildCount)
    {
        if (orderInitialized || items.Count == 0)
            return;

        orderInitialized = true;
        int activeIndex = FindItemIndex(items, itemTypeId);
        if (activeIndex < 0)
            return;

        SelectedItemIndex = activeIndex;
        selectedItemTypeId = itemTypeId;
        maximumBuildCount = Math.Max(_defaultMaximumBuildCount, buildCount);
        SetBuildCount(buildCount);
    }

    /// <summary>
    /// Selects an available build item and closes the dropdown.
    /// </summary>
    /// <param name="index">The requested item index.</param>
    /// <returns>True when the requested index is available.</returns>
    public bool SelectItem(int index)
    {
        if (index < 0 || index >= items.Count)
            return false;

        SelectedItemIndex = index;
        selectedItemTypeId = GetItemTypeID(items[index]);
        DropdownOpen = false;
        return true;
    }

    /// <summary>
    /// Increments the build count without exceeding the session's supported maximum.
    /// </summary>
    public void IncrementBuildCount()
    {
        if (BuildCount < maximumBuildCount)
            BuildCount++;
    }

    /// <summary>
    /// Decrements the build count without allowing an empty order.
    /// </summary>
    public void DecrementBuildCount()
    {
        BuildCount = Math.Max(_minimumBuildCount, BuildCount - 1);
    }

    /// <summary>
    /// Sets the build count within the session's supported non-empty range.
    /// </summary>
    /// <param name="buildCount">The requested build count.</param>
    public void SetBuildCount(int buildCount)
    {
        BuildCount = Math.Max(_minimumBuildCount, Math.Min(maximumBuildCount, buildCount));
    }

    /// <summary>
    /// Toggles the build-item dropdown.
    /// </summary>
    public void ToggleDropdown()
    {
        DropdownOpen = !DropdownOpen;
    }

    /// <summary>
    /// Closes the build-item dropdown when it is open.
    /// </summary>
    /// <returns>True when the open dropdown was closed.</returns>
    public bool DismissDropdown()
    {
        if (!DropdownOpen)
            return false;

        DropdownOpen = false;
        return true;
    }

    /// <summary>
    /// Updates the destination when it belongs to this session's source and manufacturing type.
    /// </summary>
    /// <param name="sourceWindow">The facility window whose destination changed.</param>
    /// <param name="manufacturingType">The changed manufacturing category.</param>
    /// <param name="destinationPlanetId">The destination planet identifier.</param>
    /// <param name="destinationItemId">The destination entity identifier.</param>
    /// <returns>True when this session accepted the destination.</returns>
    public bool TryUpdateDestination(
        UIWindow sourceWindow,
        ManufacturingType manufacturingType,
        string destinationPlanetId,
        string destinationItemId
    )
    {
        if (
            SourceWindow != sourceWindow
            || FacilityManufacturingLaneCatalog.GetManufacturingType(ManufacturingTab)
                != manufacturingType
        )
            return false;

        DestinationPlanetId = destinationPlanetId;
        DestinationItemId = destinationItemId;
        return true;
    }

    /// <summary>
    /// Gets the selected destination planet or falls back to the producing planet.
    /// </summary>
    /// <returns>The destination planet identifier, or null when neither planet is available.</returns>
    public string GetDestinationPlanetID()
    {
        return !string.IsNullOrEmpty(DestinationPlanetId)
            ? DestinationPlanetId
            : Planet?.Planet?.InstanceID;
    }

    /// <summary>
    /// Resets state that belongs to the active construction dialog.
    /// </summary>
    private void ResetDialog()
    {
        items.Clear();
        selectedItemTypeId = null;
        orderInitialized = false;
        SelectedItemIndex = 0;
        BuildCount = _minimumBuildCount;
        maximumBuildCount = _defaultMaximumBuildCount;
        DropdownOpen = false;
    }

    /// <summary>
    /// Finds a build template by stable type identifier.
    /// </summary>
    /// <param name="availableItems">The ordered build templates.</param>
    /// <param name="typeId">The selected template type identifier.</param>
    /// <returns>The current display index, or negative one.</returns>
    private static int FindItemIndex(IReadOnlyList<IManufacturable> availableItems, string typeId)
    {
        if (availableItems == null || string.IsNullOrEmpty(typeId))
            return -1;

        for (int index = 0; index < availableItems.Count; index++)
        {
            if (
                string.Equals(
                    GetItemTypeID(availableItems[index]),
                    typeId,
                    StringComparison.Ordinal
                )
            )
                return index;
        }

        return -1;
    }

    /// <summary>
    /// Gets one build template's stable type identifier.
    /// </summary>
    /// <param name="item">The build template.</param>
    /// <returns>The template type identifier, or null.</returns>
    private static string GetItemTypeID(IManufacturable item)
    {
        return item?.GetTypeID();
    }
}
