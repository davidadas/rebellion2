using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

/// <summary>
/// Owns the local interaction state for one fleet window.
/// </summary>
internal sealed class FleetWindowSession
{
    private enum SelectionList
    {
        None,
        Fleets,
        Details,
    }

    private readonly HashSet<string> expandedFleetInstanceIds = new HashSet<string>(
        StringComparer.Ordinal
    );
    private readonly List<ISceneNode> fleetListItems = new List<ISceneNode>();
    private readonly List<Fleet> fleets = new List<Fleet>();
    private readonly Func<string> getPlayerFactionInstanceId;
    private readonly Func<SelectionModifierState> getSelectionModifiers;
    private readonly HashSet<ISceneNode> selectedDetailNodes = new HashSet<ISceneNode>();
    private readonly HashSet<int> selectedDetailItems = new HashSet<int>();
    private readonly HashSet<ISceneNode> selectedFleetListNodes = new HashSet<ISceneNode>();
    private readonly HashSet<int> selectedFleetListItems = new HashSet<int>();
    private readonly HashSet<ISceneNode> selectedFleetNodes = new HashSet<ISceneNode>();
    private readonly HashSet<int> selectedFleetItems = new HashSet<int>();
    private ISceneNode contextDetailNode;
    private Fleet contextFleet;
    private ISceneNode contextFleetListNode;
    private List<ISceneNode> detailItems = new();
    private bool renameFleetListTarget;
    private ISceneNode renameTarget;
    private Fleet selectedFleet;
    private int selectedFleetIndexHint = -1;
    private SelectionList selectionList;

    public FleetWindowTab ActiveTab { get; private set; } = FleetWindowTab.CapitalShips;

    public int ContextDetailItemIndex { get; private set; } = -1;

    public int ContextFleetIndex { get; private set; } = -1;

    public IReadOnlyList<ISceneNode> DetailItems => detailItems;

    public IReadOnlyList<Fleet> Fleets => fleets;

    public IReadOnlyList<ISceneNode> FleetListItems => fleetListItems;

    public GalaxyMapPlanet Planet { get; private set; }

    public ISceneNode RenameTarget => renameTarget;

    public int RenameDetailItemIndex { get; private set; } = -1;

    public int RenameFleetRowIndex { get; private set; } = -1;

    public IReadOnlyCollection<int> SelectedDetailItems => selectedDetailItems;

    public int SelectedFleetIndex => selectedFleetIndexHint;

    public IReadOnlyCollection<int> SelectedFleetItems => selectedFleetItems;

    public IReadOnlyCollection<int> SelectedFleetListItems => selectedFleetListItems;

    public IReadOnlyList<ISceneNode> SelectedFleetListSources => GetSelectedFleetListSources();

    public Fleet SelectedFleet => selectedFleet;

    public SelectionClick SelectionClick { get; } = new();

    public UIWindow Window { get; }

    internal bool HasExplicitSelection => selectionList != SelectionList.None;

    internal bool AwaitingRender { get; set; }

    /// <summary>
    /// Creates a fleet-window session for one planet and owning window.
    /// </summary>
    /// <param name="planet">The represented strategy planet.</param>
    /// <param name="window">The owning window shell.</param>
    /// <param name="getSelectionModifiers">Returns the configured modifiers currently held.</param>
    /// <param name="getPlayerFactionInstanceId">Returns the current player's faction identifier.</param>
    public FleetWindowSession(
        GalaxyMapPlanet planet,
        UIWindow window,
        Func<SelectionModifierState> getSelectionModifiers = null,
        Func<string> getPlayerFactionInstanceId = null
    )
    {
        Planet = planet ?? throw new ArgumentNullException(nameof(planet));
        Window = window ?? throw new ArgumentNullException(nameof(window));
        this.getSelectionModifiers = getSelectionModifiers ?? (() => default);
        this.getPlayerFactionInstanceId = getPlayerFactionInstanceId ?? (() => null);
        Reconcile();
    }

    /// <summary>
    /// Rebinds the session to a refreshed projection of its planet.
    /// </summary>
    /// <param name="planet">The refreshed strategy planet.</param>
    public void RebindPlanet(GalaxyMapPlanet planet)
    {
        if (planet?.Planet == null)
            throw new ArgumentException(
                "A fleet session requires a projected planet.",
                nameof(planet)
            );

        Planet = planet;
        Reconcile();
    }

    /// <summary>
    /// Reconciles identity-backed interaction state with current domain collections.
    /// </summary>
    public void Reconcile()
    {
        RefreshFleets();
        ReconcileExpandedFleets();
        RefreshFleetListItems();
        ReconcileSelectedFleet();
        ReconcileSelection(selectedFleetListNodes, selectedFleetListItems, fleetListItems);
        EnforceFleetListFactionSelection();
        SelectRequiredFleetListItem();
        SynchronizeFleetSelection();
        NormalizeActiveTabForFleetListSelection();

        RefreshDetailItems();
        ReconcileSelection(selectedDetailNodes, selectedDetailItems, detailItems);
        SelectRequiredItems();

        contextFleet = ResolveNode(fleets, contextFleet);
        contextFleetListNode = ResolveNode(fleetListItems, contextFleetListNode);
        ContextFleetIndex = FindNodeIndex(fleets, contextFleet);
        contextDetailNode = ResolveNode(detailItems, contextDetailNode);
        ContextDetailItemIndex = FindNodeIndex(detailItems, contextDetailNode);
        ReconcileRenameTarget();
    }

    /// <summary>
    /// Selects the fleet and detail tab containing one scene node.
    /// </summary>
    /// <param name="target">The fleet or contained scene node.</param>
    /// <param name="tab">The detail tab containing the target.</param>
    /// <returns>True when the target belongs to the represented planet.</returns>
    public bool SelectTarget(ISceneNode target, FleetWindowTab tab)
    {
        if (target == null)
            return false;

        RefreshFleets();
        Fleet targetFleet = target as Fleet ?? target.GetParentOfType<Fleet>();
        int fleetIndex = FindNodeIndex(fleets, targetFleet);
        if (fleetIndex < 0)
            return false;

        ActiveTab = tab;
        SetSelectedFleet(fleets[fleetIndex], fleetIndex);
        SelectOnlyFleetListItem(fleets[fleetIndex]);
        selectedFleetNodes.Clear();
        selectedFleetItems.Clear();
        selectedDetailNodes.Clear();
        selectedDetailItems.Clear();

        RefreshDetailItems();
        ISceneNode selectedTarget = ResolveNode(detailItems, target);
        if (selectedTarget != null)
        {
            selectedDetailNodes.Add(selectedTarget);
            selectedDetailItems.Add(FindNodeIndex(detailItems, selectedTarget));
        }

        ClearContext();
        selectionList = target is Fleet ? SelectionList.Fleets : SelectionList.Details;
        Reconcile();
        return true;
    }

    /// <summary>
    /// Clears item and context selections while preserving the displayed fleet.
    /// </summary>
    public void ClearItemSelection()
    {
        selectedFleetNodes.Clear();
        selectedFleetItems.Clear();
        selectedFleetListNodes.Clear();
        selectedFleetListItems.Clear();
        selectedDetailNodes.Clear();
        selectedDetailItems.Clear();
        SelectRequiredFleetListItem();
        SynchronizeFleetSelection();
        RefreshDetailItems();
        SelectRequiredItems();
        ClearContext();
    }

    /// <summary>
    /// Gets one fleet from the current ordered collection.
    /// </summary>
    /// <param name="fleetIndex">The current fleet-row index.</param>
    /// <param name="fleet">Receives the represented fleet.</param>
    /// <returns>True when the row exists.</returns>
    public bool TryGetFleet(int fleetIndex, out Fleet fleet)
    {
        if (IsValidIndex(fleetIndex, fleets.Count))
        {
            fleet = fleets[fleetIndex];
            return true;
        }

        fleet = null;
        return false;
    }

    /// <summary>
    /// Gets one fleet-list item from the current flattened collection.
    /// </summary>
    /// <param name="itemIndex">The current visual row index.</param>
    /// <param name="item">Receives the represented fleet or capital ship.</param>
    /// <returns>True when the row exists.</returns>
    public bool TryGetFleetListItem(int itemIndex, out ISceneNode item)
    {
        if (IsValidIndex(itemIndex, fleetListItems.Count))
        {
            item = fleetListItems[itemIndex];
            return true;
        }

        item = null;
        return false;
    }

    /// <summary>
    /// Reports whether one fleet currently exposes its capital ships in the fleet list.
    /// </summary>
    /// <param name="fleet">The fleet to inspect.</param>
    /// <returns>True when the fleet is expanded.</returns>
    public bool IsFleetExpanded(Fleet fleet)
    {
        return fleet != null && expandedFleetInstanceIds.Contains(fleet.InstanceID);
    }

    /// <summary>
    /// Reports whether one fleet belongs to the current row selection.
    /// </summary>
    /// <param name="fleet">The fleet to inspect.</param>
    /// <returns>True when the fleet is selected.</returns>
    public bool IsFleetSelected(Fleet fleet)
    {
        int itemIndex = FindNodeIndex(fleetListItems, fleet);
        return itemIndex >= 0 && selectedFleetListItems.Contains(itemIndex);
    }

    /// <summary>
    /// Reports whether one flattened fleet-list item belongs to the current row selection.
    /// </summary>
    /// <param name="item">The fleet or expanded capital ship to inspect.</param>
    /// <returns>True when the represented row is selected.</returns>
    public bool IsFleetListItemSelected(ISceneNode item)
    {
        int itemIndex = FindNodeIndex(fleetListItems, item);
        return itemIndex >= 0 && selectedFleetListItems.Contains(itemIndex);
    }

    /// <summary>
    /// Toggles the capital-ship rows beneath one fleet-list row.
    /// </summary>
    /// <param name="itemIndex">The current visual row index.</param>
    /// <returns>True when expansion state changed.</returns>
    public bool ToggleFleetExpanded(int itemIndex)
    {
        if (!TryGetFleetListItem(itemIndex, out ISceneNode item) || item is not Fleet clickedFleet)
            return false;

        IReadOnlyList<Fleet> targetFleets = IsFleetSelected(clickedFleet)
            ? selectedFleetListItems
                .OrderBy(index => index)
                .Select(index => fleetListItems[index])
                .OfType<Fleet>()
                .ToList()
            : new List<Fleet> { clickedFleet };
        bool changed = false;
        foreach (Fleet fleet in targetFleets)
        {
            if (fleet.GetChildren<CapitalShip>().Count == 0)
                continue;

            if (!expandedFleetInstanceIds.Add(fleet.InstanceID))
                expandedFleetInstanceIds.Remove(fleet.InstanceID);
            changed = true;
        }

        if (changed)
        {
            RefreshFleetListItems();
            ReconcileSelection(selectedFleetListNodes, selectedFleetListItems, fleetListItems);
            SelectRequiredFleetListItem();
            SynchronizeFleetSelection();
            RefreshDetailItems();
            selectedDetailNodes.Clear();
            selectedDetailItems.Clear();
            SelectRequiredItems();
        }
        return changed;
    }

    /// <summary>
    /// Gets one detail item from the current ordered collection.
    /// </summary>
    /// <param name="itemIndex">The current detail-card index.</param>
    /// <param name="item">Receives the represented detail item.</param>
    /// <returns>True when the card exists.</returns>
    public bool TryGetDetailItem(int itemIndex, out ISceneNode item)
    {
        if (IsValidIndex(itemIndex, detailItems.Count))
        {
            item = detailItems[itemIndex];
            return true;
        }

        item = null;
        return false;
    }

    /// <summary>
    /// Captures one fleet or detail item as the current context target.
    /// </summary>
    /// <param name="target">The current fleet or detail item.</param>
    /// <returns>True when the target belongs to a current selectable collection.</returns>
    public bool CaptureContext(ISceneNode target)
    {
        if (target is Fleet)
        {
            int fleetIndex = FindNodeIndex(fleets, target);
            if (!TrySetFleetInteractionTarget(fleetIndex))
                return false;

            int fleetListIndex = FindNodeIndex(fleetListItems, target);
            SelectContextItem(selectedFleetListItems, fleetListIndex);
            CaptureSelection(selectedFleetListItems, fleetListItems, selectedFleetListNodes);
            EnforceFleetListFactionSelection();
            SynchronizeFleetSelection();
            RefreshDetailItems();
            selectedDetailNodes.Clear();
            selectedDetailItems.Clear();
            SelectRequiredItems();
            return true;
        }

        int itemIndex = FindNodeIndex(detailItems, target);
        if (!TrySetDetailInteractionTarget(itemIndex))
            return false;

        SelectContextItem(selectedDetailItems, itemIndex);
        CaptureSelection(selectedDetailItems, detailItems, selectedDetailNodes);
        return true;
    }

    /// <summary>
    /// Captures one fleet-list row as the current context target.
    /// </summary>
    /// <param name="target">The current fleet or expanded capital ship.</param>
    /// <returns>True when the target belongs to the current fleet list.</returns>
    public bool CaptureFleetListContext(ISceneNode target)
    {
        if (target is Fleet)
            return CaptureContext(target);
        if (
            target is not CapitalShip
            || ResolveNode(fleetListItems, target) is not ISceneNode rowItem
        )
            return false;

        contextFleet = null;
        ContextFleetIndex = -1;
        contextFleetListNode = rowItem;
        selectionList = SelectionList.Fleets;
        contextDetailNode = null;
        ContextDetailItemIndex = -1;
        int itemIndex = FindNodeIndex(fleetListItems, rowItem);
        SelectContextItem(selectedFleetListItems, itemIndex);
        CaptureSelection(selectedFleetListItems, fleetListItems, selectedFleetListNodes);
        EnforceFleetListFactionSelection();
        SetSelectedFleetFromListItem(rowItem);
        SynchronizeFleetSelection();
        NormalizeActiveTabForFleetListSelection();
        RefreshDetailItems();
        selectedDetailNodes.Clear();
        selectedDetailItems.Clear();
        SelectRequiredItems();
        return true;
    }

    /// <summary>
    /// Applies selection rules for the start of a fleet or detail drag gesture.
    /// </summary>
    /// <param name="target">The pressed fleet or detail item.</param>
    /// <param name="modifiers">The captured click modifiers, or null to read the current bindings.</param>
    /// <returns>True when the target belongs to a current selectable collection.</returns>
    public bool PrepareDragSelection(ISceneNode target, SelectionModifierState? modifiers = null)
    {
        if (target is Fleet)
        {
            int fleetIndex = FindNodeIndex(fleets, target);
            if (!TrySetFleetInteractionTarget(fleetIndex))
                return false;

            int fleetListIndex = FindNodeIndex(fleetListItems, target);
            PrepareDragSelection(
                selectedFleetListItems,
                fleetListIndex,
                fleetListItems,
                selectedFleetListNodes,
                modifiers ?? getSelectionModifiers()
            );
            EnforceFleetListFactionSelection();
            SynchronizeFleetSelection();
            RefreshDetailItems();
            selectedDetailNodes.Clear();
            selectedDetailItems.Clear();
            SelectRequiredItems();
            return true;
        }

        int itemIndex = FindNodeIndex(detailItems, target);
        if (!TrySetDetailInteractionTarget(itemIndex))
            return false;

        PrepareDragSelection(
            selectedDetailItems,
            itemIndex,
            detailItems,
            selectedDetailNodes,
            modifiers ?? getSelectionModifiers()
        );
        SelectRequiredItems();
        return true;
    }

    /// <summary>
    /// Applies final selection rules after a fleet or detail click release.
    /// </summary>
    /// <param name="target">The released fleet or detail item.</param>
    /// <param name="modifiers">The captured click modifiers, or null to read the current bindings.</param>
    /// <returns>True when the target belongs to a current selectable collection.</returns>
    public bool SelectItem(ISceneNode target, SelectionModifierState? modifiers = null)
    {
        if (target is Fleet)
            return SelectFleetListItem(target, modifiers);

        int itemIndex = FindNodeIndex(detailItems, target);
        if (!TrySetDetailInteractionTarget(itemIndex))
            return false;

        SelectableListSelection.SelectIndexedItem(
            selectedDetailItems,
            itemIndex,
            detailItems.Count,
            modifiers ?? getSelectionModifiers()
        );
        CaptureSelection(selectedDetailItems, detailItems, selectedDetailNodes);
        SelectRequiredItems();
        return true;
    }

    /// <summary>
    /// Applies final selection rules to a fleet or expanded capital-ship row.
    /// </summary>
    /// <param name="target">The released fleet-list item.</param>
    /// <param name="modifiers">The captured click modifiers, or null to read the current bindings.</param>
    /// <returns>True when the item belongs to the current flattened fleet list.</returns>
    public bool SelectFleetListItem(ISceneNode target, SelectionModifierState? modifiers = null)
    {
        if ((target is Fleet or CapitalShip) && FindNodeIndex(fleetListItems, target) >= 0)
        {
            int fleetListIndex = FindNodeIndex(fleetListItems, target);
            if (!TrySetFleetListInteractionTarget(fleetListIndex))
                return false;

            SelectableListSelection.SelectIndexedItem(
                selectedFleetListItems,
                fleetListIndex,
                fleetListItems.Count,
                modifiers ?? getSelectionModifiers()
            );
            CaptureSelection(selectedFleetListItems, fleetListItems, selectedFleetListNodes);
            EnforceFleetListFactionSelection();
            SynchronizeFleetSelection();
            NormalizeActiveTabForFleetListSelection();
            selectedDetailNodes.Clear();
            selectedDetailItems.Clear();
            RefreshDetailItems();
            SelectRequiredItems();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Changes the detail tab and clears state owned by the previous tab.
    /// </summary>
    /// <param name="tab">The requested detail tab.</param>
    /// <returns>True when the active tab changed.</returns>
    public bool SelectTab(FleetWindowTab tab)
    {
        if (!FleetWindowRenderData.OrderedTabs.Contains(tab) || tab == ActiveTab)
            return false;

        ActiveTab = tab;
        selectedDetailNodes.Clear();
        selectedDetailItems.Clear();
        contextDetailNode = null;
        ContextDetailItemIndex = -1;
        renameTarget = null;
        RenameFleetRowIndex = -1;
        RenameDetailItemIndex = -1;
        RefreshDetailItems();
        SelectRequiredItems();
        return true;
    }

    /// <summary>
    /// Begins rename state for one current fleet or capital ship.
    /// </summary>
    /// <param name="target">The requested rename target.</param>
    /// <returns>True when the target can be represented in the current window state.</returns>
    public bool BeginRename(ISceneNode target)
    {
        if (target is not Fleet and not CapitalShip)
            return false;

        renameTarget = target;
        renameFleetListTarget = ShouldRenameFleetListTarget(target);
        Reconcile();
        return renameTarget != null;
    }

    /// <summary>
    /// Clears the current rename target.
    /// </summary>
    public void EndRename()
    {
        renameTarget = null;
        renameFleetListTarget = false;
        RenameFleetRowIndex = -1;
        RenameDetailItemIndex = -1;
    }

    /// <summary>
    /// Clears current context targets without changing item selection.
    /// </summary>
    public void ClearContext()
    {
        contextFleet = null;
        contextFleetListNode = null;
        ContextFleetIndex = -1;
        contextDetailNode = null;
        ContextDetailItemIndex = -1;
    }

    /// <summary>
    /// Both lists highlight a default row. Only the list the player interacted with owns orders.
    /// </summary>
    /// <returns>The current selection in visual order, excluding implicit highlights.</returns>
    internal List<ISceneNode> GetSelectedItems()
    {
        return selectionList switch
        {
            SelectionList.Fleets => ResolveCurrentItems(GetSelectedFleetListSources(), true),
            SelectionList.Details => ResolveCurrentItems(GetSelectedDetailItems(), false),
            _ => new List<ISceneNode>(),
        };
    }

    /// <summary>
    /// Resolves displayed rows or cards against the current fleet graph without changing the display order.
    /// </summary>
    /// <param name="displayed">The units represented by the last render.</param>
    /// <param name="fleetRows">Whether the units came from the fleet list or its detail panel.</param>
    /// <returns>Only units still present in the same list.</returns>
    internal List<ISceneNode> ResolveCurrentItems(IEnumerable<ISceneNode> displayed, bool fleetRows)
    {
        List<ISceneNode> rows = GetFleetRows(Planet.Planet.GetChildren<Fleet>()).ToList();
        List<ISceneNode> current = fleetRows
            ? rows
            : GetSelectedFleetListSources()
                .Select(source => ResolveNode(rows, source))
                .Where(source => source != null)
                .SelectMany(source => GetDetailItems(source, ActiveTab))
                .ToList();

        return displayed
            .Select(item => ResolveNode(current, item))
            .Where(item => item != null)
            .ToList();
    }

    /// <summary>
    /// Resolves a context command without rebuilding the lists beneath the displayed cards.
    /// </summary>
    /// <returns>The current context items.</returns>
    public List<ISceneNode> GetContextItems()
    {
        ISceneNode target = contextFleetListNode ?? contextDetailNode;
        if (target == null)
            return new List<ISceneNode>();

        IEnumerable<ISceneNode> displayed = new[] { target };
        if (target is Fleet && selectedFleetItems.Contains(ContextFleetIndex))
            displayed = selectedFleetItems.OrderBy(index => index).Select(index => fleets[index]);
        else if (contextDetailNode != null && selectedDetailItems.Contains(ContextDetailItemIndex))
            displayed = GetSelectedDetailItems();

        List<ISceneNode> current = ResolveCurrentItems(displayed, contextFleetListNode != null);
        return ResolveNode(current, target) != null ? current : new List<ISceneNode>();
    }

    /// <summary>
    /// Resolves selected detail cards in visual order after reconciliation.
    /// </summary>
    /// <returns>The selected detail nodes.</returns>
    private List<ISceneNode> GetSelectedDetailItems() =>
        selectedDetailItems.OrderBy(index => index).Select(index => detailItems[index]).ToList();

    /// <summary>
    /// Reports whether the selected fleet has items for one detail tab.
    /// </summary>
    /// <param name="tab">The detail tab to inspect.</param>
    /// <returns>True when the selected fleet has matching items.</returns>
    public bool HasDetailItems(FleetWindowTab tab)
    {
        return GetSelectedFleetListSources().Any(source => HasDetailItems(source, tab));
    }

    /// <summary>
    /// Gets the selected carriers' current and maximum capacity for one carried-unit tab.
    /// </summary>
    /// <param name="tab">The carried-unit tab to summarize.</param>
    /// <param name="current">Receives the current carried-unit count.</param>
    /// <param name="capacity">Receives the total carrier capacity.</param>
    public void GetSelectedCapacity(FleetWindowTab tab, out int current, out int capacity)
    {
        current = 0;
        capacity = 0;
        List<ISceneNode> sources = GetSelectedFleetListSources();
        HashSet<Fleet> selectedFleets = sources.OfType<Fleet>().ToHashSet();
        foreach (ISceneNode source in sources)
        {
            if (
                source is CapitalShip selectedShip
                && selectedFleets.Contains(selectedShip.GetParentOfType<Fleet>())
            )
                continue;

            switch (source)
            {
                case Fleet fleet when tab == FleetWindowTab.Starfighters:
                    current += fleet.GetStarfighters().Count();
                    capacity += fleet.GetStarfighterCapacity();
                    break;
                case Fleet fleet when tab == FleetWindowTab.Regiments:
                    current += fleet.GetRegiments().Count();
                    capacity += fleet.GetRegimentCapacity();
                    break;
                case CapitalShip ship when tab == FleetWindowTab.Starfighters:
                    current += ship.GetChildren<Starfighter>().Count;
                    capacity += ship.GetStarfighterCapacity();
                    break;
                case CapitalShip ship when tab == FleetWindowTab.Regiments:
                    current += ship.GetChildren<Regiment>().Count;
                    capacity += ship.GetRegimentCapacity();
                    break;
            }
        }
    }

    /// <summary>
    /// Reconciles the displayed fleet by stable scene-node identity.
    /// </summary>
    private void ReconcileSelectedFleet()
    {
        Fleet currentFleet = ResolveNode(fleets, selectedFleet);
        if (currentFleet == null && fleets.Count > 0)
        {
            int fallbackIndex =
                selectedFleetIndexHint < 0 ? 0 : Math.Min(selectedFleetIndexHint, fleets.Count - 1);
            currentFleet = fleets[fallbackIndex];
        }

        selectedFleet = currentFleet;
        selectedFleetIndexHint = FindNodeIndex(fleets, currentFleet);
    }

    /// <summary>
    /// Sets the displayed fleet and its current visual index.
    /// </summary>
    /// <param name="fleet">The displayed fleet.</param>
    /// <param name="fleetIndex">The fleet's current visual index.</param>
    private void SetSelectedFleet(Fleet fleet, int fleetIndex)
    {
        selectedFleet = fleet;
        selectedFleetIndexHint = fleetIndex;
    }

    /// <summary>
    /// Sets a fleet and context target from the current fleet collection.
    /// </summary>
    /// <param name="fleetIndex">The requested fleet-row index.</param>
    /// <returns>True when the row exists.</returns>
    private bool TrySetFleetInteractionTarget(int fleetIndex)
    {
        if (!IsValidIndex(fleetIndex, fleets.Count))
            return false;

        SetSelectedFleet(fleets[fleetIndex], fleetIndex);
        RefreshDetailItems();
        contextFleet = fleets[fleetIndex];
        contextFleetListNode = fleets[fleetIndex];
        selectionList = SelectionList.Fleets;
        ContextFleetIndex = fleetIndex;
        contextDetailNode = null;
        ContextDetailItemIndex = -1;
        return true;
    }

    /// <summary>
    /// Sets the displayed fleet and context target from one flattened fleet-list row.
    /// </summary>
    /// <param name="itemIndex">The current flattened row index.</param>
    /// <returns>True when the row represents a fleet or expanded capital ship.</returns>
    private bool TrySetFleetListInteractionTarget(int itemIndex)
    {
        if (!IsValidIndex(itemIndex, fleetListItems.Count))
            return false;

        ISceneNode item = fleetListItems[itemIndex];
        if (item is not Fleet and not CapitalShip)
            return false;

        SetSelectedFleetFromListItem(item);
        contextFleet = item as Fleet;
        ContextFleetIndex = FindNodeIndex(fleets, contextFleet);
        contextFleetListNode = item;
        selectionList = SelectionList.Fleets;
        contextDetailNode = null;
        ContextDetailItemIndex = -1;
        return selectedFleet != null;
    }

    /// <summary>
    /// Sets a context target from the current detail collection.
    /// </summary>
    /// <param name="itemIndex">The requested detail-card index.</param>
    /// <returns>True when the card exists.</returns>
    private bool TrySetDetailInteractionTarget(int itemIndex)
    {
        if (!IsValidIndex(itemIndex, detailItems.Count))
            return false;

        contextFleet = null;
        contextFleetListNode = null;
        ContextFleetIndex = -1;
        contextDetailNode = detailItems[itemIndex];
        selectionList = SelectionList.Details;
        ContextDetailItemIndex = itemIndex;
        return true;
    }

    /// <summary>
    /// Reconciles the current rename target and its visual index.
    /// </summary>
    private void ReconcileRenameTarget()
    {
        renameTarget = (renameTarget, renameFleetListTarget) switch
        {
            (Fleet fleet, true) => ResolveNode(fleetListItems, fleet),
            (CapitalShip ship, true) => ResolveNode(fleetListItems, ship),
            (CapitalShip ship, false) when ActiveTab == FleetWindowTab.CapitalShips => ResolveNode(
                detailItems,
                ship
            ),
            _ => null,
        };
        RenameFleetRowIndex =
            renameTarget != null && renameFleetListTarget
                ? FindNodeIndex(fleetListItems, renameTarget)
                : -1;
        RenameDetailItemIndex =
            renameTarget != null && !renameFleetListTarget
                ? FindNodeIndex(detailItems, renameTarget)
                : -1;
        if (renameTarget == null)
            renameFleetListTarget = false;
    }

    /// <summary>
    /// Determines whether a rename should be presented in the fleet list or detail grid.
    /// </summary>
    /// <param name="target">The requested rename target.</param>
    /// <returns>True when the target should use its visible fleet-list row.</returns>
    private bool ShouldRenameFleetListTarget(ISceneNode target)
    {
        if (target is Fleet)
            return true;
        if (HasSameIdentity(contextFleetListNode, target))
            return true;
        if (HasSameIdentity(contextDetailNode, target))
            return false;

        return ResolveNode(detailItems, target) == null
            && ResolveNode(fleetListItems, target) != null;
    }

    /// <summary>
    /// Refreshes the current ordered detail collection for the displayed fleet and tab.
    /// </summary>
    private void RefreshDetailItems()
    {
        List<ISceneNode> refreshed = new(detailItems.Count);
        foreach (ISceneNode source in GetSelectedFleetListSources())
        {
            IEnumerable<ISceneNode> sourceItems = GetDetailItems(source, ActiveTab);
            foreach (ISceneNode item in sourceItems)
            {
                if (!refreshed.Any(existing => HasSameIdentity(existing, item)))
                    refreshed.Add(item);
            }
        }

        AwaitingRender |= !detailItems.SequenceEqual(refreshed);
        detailItems = refreshed;
    }

    /// <summary>
    /// Refreshes the current ordered fleet collection from the represented planet.
    /// </summary>
    private void RefreshFleets()
    {
        fleets.Clear();
        if (Planet?.Planet?.GetChildren<Fleet>() != null)
            fleets.AddRange(Planet.Planet.GetChildren<Fleet>());
    }

    /// <summary>
    /// Removes expansion state for fleets that no longer exist or contain capital ships.
    /// </summary>
    private void ReconcileExpandedFleets()
    {
        HashSet<string> expandableFleetIds = fleets
            .Where(fleet => fleet.GetChildren<CapitalShip>().Count > 0)
            .Select(fleet => fleet.InstanceID)
            .ToHashSet(StringComparer.Ordinal);
        expandedFleetInstanceIds.RemoveWhere(id => !expandableFleetIds.Contains(id));
    }

    /// <summary>
    /// Rebuilds the fleet list with capital ships nested beneath expanded fleets.
    /// </summary>
    private void RefreshFleetListItems()
    {
        List<ISceneNode> rows = GetFleetRows(fleets).ToList();
        if (fleetListItems.SequenceEqual(rows))
            return;

        AwaitingRender = true;
        fleetListItems.Clear();
        fleetListItems.AddRange(rows);
    }

    /// <summary>
    /// Enumerates the rows represented by the current expansion state.
    /// </summary>
    /// <param name="source">The fleets at this planet.</param>
    /// <returns>Each fleet followed by its visible ships.</returns>
    private IEnumerable<ISceneNode> GetFleetRows(IEnumerable<Fleet> source)
    {
        foreach (Fleet fleet in source)
        {
            yield return fleet;
            if (IsFleetExpanded(fleet))
                foreach (CapitalShip ship in GetOrderedCapitalShips(fleet))
                    yield return ship;
        }
    }

    /// <summary>
    /// Orders ships for display without changing their order in the fleet.
    /// </summary>
    /// <param name="fleet">The fleet whose ships are displayed.</param>
    /// <returns>Ships ordered by role and undamaged combat value.</returns>
    internal static IEnumerable<CapitalShip> GetOrderedCapitalShips(Fleet fleet) =>
        fleet
            .GetChildren<CapitalShip>()
            .OrderBy(ship => ship.GetRoles()?.Select(GetRoleOrder).DefaultIfEmpty(7).Min() ?? 7)
            .ThenByDescending(ship => ship.GetUndamagedCombatValue());

    /// <summary>
    /// Maps a ship role to its fleet-display priority.
    /// </summary>
    /// <param name="role">The authored role.</param>
    /// <returns>The role priority, or the fallback priority for an unknown role.</returns>
    private static int GetRoleOrder(CapitalShipRole role) =>
        role switch
        {
            CapitalShipRole.Flagship => 0,
            CapitalShipRole.PrimaryLine => 1,
            CapitalShipRole.SecondaryLine => 2,
            CapitalShipRole.Escort => 3,
            CapitalShipRole.Interdictor => 4,
            CapitalShipRole.Carrier => 5,
            CapitalShipRole.Transport => 6,
            _ => 7,
        };

    /// <summary>
    /// Resolves the current fleet-list selection in visual order.
    /// </summary>
    /// <returns>The selected fleets and expanded capital ships.</returns>
    private List<ISceneNode> GetSelectedFleetListSources()
    {
        List<ISceneNode> sources = selectedFleetListItems
            .Where(index => IsValidIndex(index, fleetListItems.Count))
            .OrderBy(index => index)
            .Select(index => fleetListItems[index])
            .ToList();
        if (sources.Count == 0 && selectedFleet != null)
            sources.Add(selectedFleet);
        return sources;
    }

    /// <summary>
    /// Prevents one visual selection from combining player and opposing-faction rows.
    /// </summary>
    private void EnforceFleetListFactionSelection()
    {
        string playerFactionInstanceId = getPlayerFactionInstanceId();
        if (
            string.IsNullOrEmpty(playerFactionInstanceId)
            || !selectedFleetListItems.Any(index =>
                IsValidIndex(index, fleetListItems.Count)
                && string.Equals(
                    fleetListItems[index].GetOwnerInstanceID(),
                    playerFactionInstanceId,
                    StringComparison.Ordinal
                )
            )
        )
            return;

        selectedFleetListItems.RemoveWhere(index =>
            !IsValidIndex(index, fleetListItems.Count)
            || !string.Equals(
                fleetListItems[index].GetOwnerInstanceID(),
                playerFactionInstanceId,
                StringComparison.Ordinal
            )
        );
        CaptureSelection(selectedFleetListItems, fleetListItems, selectedFleetListNodes);
        if (
            selectedFleet == null
            || !string.Equals(
                selectedFleet.OwnerInstanceID,
                playerFactionInstanceId,
                StringComparison.Ordinal
            )
        )
        {
            int firstSelectedIndex = selectedFleetListItems.Min();
            SetSelectedFleetFromListItem(fleetListItems[firstSelectedIndex]);
        }
    }

    /// <summary>
    /// Gets the detail items contributed by one selected fleet-list source.
    /// </summary>
    /// <param name="source">The selected fleet or capital ship.</param>
    /// <param name="tab">The active detail tab.</param>
    /// <returns>The matching ordered detail items.</returns>
    private static IEnumerable<ISceneNode> GetDetailItems(ISceneNode source, FleetWindowTab tab)
    {
        return (source, tab) switch
        {
            (Fleet fleet, FleetWindowTab.CapitalShips) => GetOrderedCapitalShips(fleet),
            (Fleet fleet, FleetWindowTab.Starfighters) => fleet.GetStarfighters(),
            (Fleet fleet, FleetWindowTab.Regiments) => fleet.GetRegiments(),
            (Fleet fleet, FleetWindowTab.Personnel) => fleet
                .GetOfficers()
                .Cast<ISceneNode>()
                .Concat(fleet.GetSpecialForces()),
            (CapitalShip, FleetWindowTab.CapitalShips) => Enumerable.Empty<ISceneNode>(),
            (CapitalShip ship, FleetWindowTab.Starfighters) => ship.GetChildren<Starfighter>(),
            (CapitalShip ship, FleetWindowTab.Regiments) => ship.GetChildren<Regiment>(),
            (CapitalShip ship, FleetWindowTab.Personnel) => ship.GetChildren<Officer>()
                .Cast<ISceneNode>()
                .Concat(ship.GetChildren<SpecialForces>()),
            _ => Enumerable.Empty<ISceneNode>(),
        };
    }

    /// <summary>
    /// Reports whether one selected fleet-list source contributes items to a detail tab.
    /// </summary>
    /// <param name="source">The selected fleet or capital ship.</param>
    /// <param name="tab">The detail tab to inspect.</param>
    /// <returns>True when the source contributes at least one detail item.</returns>
    private static bool HasDetailItems(ISceneNode source, FleetWindowTab tab)
    {
        return GetDetailItems(source, tab).Any();
    }

    /// <summary>
    /// Selects the displayed fleet's parent row when no flattened row remains selected.
    /// </summary>
    private void SelectRequiredFleetListItem()
    {
        if (selectedFleetListItems.Count != 0)
            return;

        if (selectionList == SelectionList.Fleets)
            selectionList = SelectionList.None;
        if (selectedFleet == null)
            return;

        int itemIndex = FindNodeIndex(fleetListItems, selectedFleet);
        if (itemIndex < 0)
            return;

        selectedFleetListItems.Add(itemIndex);
        selectedFleetListNodes.Add(fleetListItems[itemIndex]);
    }

    /// <summary>
    /// Rebuilds the fleet-only selection used by fleet dragging from selected parent rows.
    /// </summary>
    private void SynchronizeFleetSelection()
    {
        if (selectionList == SelectionList.Fleets && selectedFleetListItems.Count == 0)
            selectionList = SelectionList.None;
        selectedFleetNodes.Clear();
        selectedFleetItems.Clear();
        foreach (int itemIndex in selectedFleetListItems.OrderBy(index => index))
        {
            if (
                !IsValidIndex(itemIndex, fleetListItems.Count)
                || fleetListItems[itemIndex] is not Fleet fleet
            )
                continue;

            int fleetIndex = FindNodeIndex(fleets, fleet);
            if (fleetIndex < 0)
                continue;

            selectedFleetItems.Add(fleetIndex);
            selectedFleetNodes.Add(fleet);
        }
    }

    /// <summary>
    /// Opens the fighter tab when a capital ship is selected from the fleet list.
    /// </summary>
    private void NormalizeActiveTabForFleetListSelection()
    {
        if (
            ActiveTab == FleetWindowTab.CapitalShips
            && GetSelectedFleetListSources().Any(source => source is CapitalShip)
        )
            ActiveTab = FleetWindowTab.Starfighters;
    }

    /// <summary>
    /// Replaces the flattened row selection with one current fleet-list item.
    /// </summary>
    /// <param name="item">The fleet or expanded capital ship to select.</param>
    private void SelectOnlyFleetListItem(ISceneNode item)
    {
        selectedFleetListNodes.Clear();
        selectedFleetListItems.Clear();
        int itemIndex = FindNodeIndex(fleetListItems, item);
        if (itemIndex < 0)
            return;

        selectedFleetListNodes.Add(fleetListItems[itemIndex]);
        selectedFleetListItems.Add(itemIndex);
    }

    /// <summary>
    /// Sets the displayed fleet from a selected fleet or capital-ship row.
    /// </summary>
    /// <param name="item">The current fleet-list item.</param>
    private void SetSelectedFleetFromListItem(ISceneNode item)
    {
        Fleet fleet = item as Fleet ?? item?.GetParentOfType<Fleet>();
        int fleetIndex = FindNodeIndex(fleets, fleet);
        if (fleetIndex >= 0)
            SetSelectedFleet(fleets[fleetIndex], fleetIndex);
    }

    /// <summary>
    /// Restores the required fleet and detail selections after an interaction or refresh.
    /// </summary>
    private void SelectRequiredItems()
    {
        if (selectedDetailItems.Count != 0)
            return;

        if (selectionList == SelectionList.Details)
            selectionList = SelectionList.None;
        if (detailItems.Count == 0)
            return;

        selectedDetailItems.Add(0);
        selectedDetailNodes.Add(detailItems[0]);
    }

    /// <summary>
    /// Replaces one visual selection with the matching nodes from a current collection.
    /// </summary>
    /// <typeparam name="T">The scene-node type.</typeparam>
    /// <param name="selectedNodes">The identity-backed selection.</param>
    /// <param name="selectedIndexes">The current visual indices.</param>
    /// <param name="items">The current ordered items.</param>
    private static void ReconcileSelection<T>(
        HashSet<ISceneNode> selectedNodes,
        HashSet<int> selectedIndexes,
        IReadOnlyList<T> items
    )
        where T : class, ISceneNode
    {
        List<ISceneNode> currentNodes = new List<ISceneNode>();
        selectedIndexes.Clear();
        for (int i = 0; i < items.Count; i++)
        {
            if (!selectedNodes.Any(selected => HasSameIdentity(selected, items[i])))
                continue;

            currentNodes.Add(items[i]);
            selectedIndexes.Add(i);
        }

        selectedNodes.Clear();
        selectedNodes.UnionWith(currentNodes);
    }

    /// <summary>
    /// Captures an index selection as current scene-node identities.
    /// </summary>
    /// <typeparam name="T">The scene-node type.</typeparam>
    /// <param name="selectedIndexes">The selected visual indices.</param>
    /// <param name="items">The current ordered items.</param>
    /// <param name="selectedNodes">The identity-backed destination selection.</param>
    private static void CaptureSelection<T>(
        IReadOnlyCollection<int> selectedIndexes,
        IReadOnlyList<T> items,
        HashSet<ISceneNode> selectedNodes
    )
        where T : class, ISceneNode
    {
        selectedNodes.Clear();
        foreach (int index in selectedIndexes)
        {
            if (IsValidIndex(index, items.Count))
                selectedNodes.Add(items[index]);
        }
    }

    /// <summary>
    /// Applies drag-selection rules to one indexed scene-node collection.
    /// </summary>
    /// <typeparam name="T">The scene-node type.</typeparam>
    /// <param name="selectedIndexes">The selected visual indices.</param>
    /// <param name="pressedIndex">The pressed visual index.</param>
    /// <param name="items">The current ordered items.</param>
    /// <param name="selectedNodes">The identity-backed selection.</param>
    /// <param name="modifiers">The modifiers captured for the press.</param>
    private void PrepareDragSelection<T>(
        HashSet<int> selectedIndexes,
        int pressedIndex,
        IReadOnlyList<T> items,
        HashSet<ISceneNode> selectedNodes,
        SelectionModifierState modifiers
    )
        where T : class, ISceneNode
    {
        SelectableListSelection.SelectIndexedItemForDrag(
            selectedIndexes,
            pressedIndex,
            items.Count,
            modifiers
        );
        CaptureSelection(selectedIndexes, items, selectedNodes);
    }

    /// <summary>
    /// Selects a context index unless it already belongs to the current selection.
    /// </summary>
    /// <param name="selection">The selected visual indices.</param>
    /// <param name="index">The context index.</param>
    private static void SelectContextItem(HashSet<int> selection, int index)
    {
        if (selection.Contains(index))
            return;

        selection.Clear();
        selection.Add(index);
    }

    /// <summary>
    /// Resolves a previously held node against a current ordered collection.
    /// </summary>
    /// <typeparam name="T">The scene-node type.</typeparam>
    /// <param name="items">The current ordered items.</param>
    /// <param name="target">The previously held target.</param>
    /// <returns>The matching current node, or null.</returns>
    private static T ResolveNode<T>(IReadOnlyList<T> items, ISceneNode target)
        where T : class, ISceneNode
    {
        int index = FindNodeIndex(items, target);
        return index >= 0 ? items[index] : null;
    }

    /// <summary>
    /// Finds one node's current visual index by stable identity.
    /// </summary>
    /// <typeparam name="T">The scene-node type.</typeparam>
    /// <param name="items">The current ordered items.</param>
    /// <param name="target">The target node.</param>
    /// <returns>The current visual index, or -1.</returns>
    private static int FindNodeIndex<T>(IReadOnlyList<T> items, ISceneNode target)
        where T : class, ISceneNode
    {
        if (target == null)
            return -1;

        for (int i = 0; i < items.Count; i++)
        {
            if (HasSameIdentity(items[i], target))
                return i;
        }

        return -1;
    }

    /// <summary>
    /// Reports whether two scene nodes represent the same stable entity.
    /// </summary>
    /// <param name="left">The first node.</param>
    /// <param name="right">The second node.</param>
    /// <returns>True when the references or non-empty instance identifiers match.</returns>
    private static bool HasSameIdentity(ISceneNode left, ISceneNode right)
    {
        return ReferenceEquals(left, right)
            || left != null
                && right != null
                && !string.IsNullOrEmpty(left.InstanceID)
                && left.InstanceID == right.InstanceID;
    }

    /// <summary>
    /// Reports whether one index belongs to a current collection.
    /// </summary>
    /// <param name="index">The candidate index.</param>
    /// <param name="count">The current item count.</param>
    /// <returns>True when the index is in range.</returns>
    private static bool IsValidIndex(int index, int count)
    {
        return index >= 0 && index < count;
    }
}
