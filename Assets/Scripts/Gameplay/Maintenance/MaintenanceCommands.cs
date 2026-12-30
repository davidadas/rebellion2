using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Applies maintenance capacity limits and explicit scrap operations.
    /// When a faction's committed maintenance cost exceeds its resource-facility capacity,
    /// each timer pulse selects a unit for scrapping once it is present at its destination.
    /// </summary>
    public class MaintenanceCommands
    {
        private readonly GameRoot _game;
        private readonly IRandomNumberProvider _provider;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;
        private readonly FleetCommands _fleetSystem;

        /// <summary>
        /// Raised after an immediate scrap command produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates maintenance and scrapping operations for the active game.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="provider">Random number provider for scrap target selection.</param>
        /// <param name="blockadeTransitionResolver">Resolves blockade changes after fleet scrapping.</param>
        /// <param name="fleetSystem">Owns fleet cleanup after ship scrapping.</param>
        public MaintenanceCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            BlockadeTransitionResolver blockadeTransitionResolver = null,
            FleetCommands fleetSystem = null
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _provider = provider;
            _blockadeTransitionResolver =
                blockadeTransitionResolver ?? new BlockadeTransitionResolver(game);
            _fleetSystem = fleetSystem ?? new FleetCommands(game);
        }

        /// <summary>
        /// Scraps owned manufacturable units or complete fleets selected by the player.
        /// </summary>
        /// <param name="items">The units or fleets selected for scrapping.</param>
        /// <param name="ownerInstanceId">The faction authorized to scrap the selection.</param>
        /// <returns>True when every selected item was scrapped.</returns>
        public bool TryScrap(IReadOnlyList<ISceneNode> items, string ownerInstanceId)
        {
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(ownerInstanceId))
                return false;

            List<IManufacturable> liveItems = new List<IManufacturable>(items.Count);
            List<Fleet> liveFleets = new List<Fleet>();
            HashSet<string> selectedItemIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (ISceneNode item in items)
            {
                ISceneNode liveNode = _game.GetSceneNodeByInstanceID<ISceneNode>(item?.InstanceID);
                if (
                    liveNode == null
                    || liveNode.GetParent() == null
                    || !string.Equals(
                        liveNode.GetOwnerInstanceID(),
                        ownerInstanceId,
                        StringComparison.Ordinal
                    )
                )
                    return false;

                if (liveNode is Fleet fleet)
                {
                    List<CapitalShip> fleetShips = fleet.GetScrappableShips().ToList();
                    if (
                        fleetShips.Count == 0
                        || fleetShips.Any(ship => ship.OwnerInstanceID != ownerInstanceId)
                    )
                        return false;

                    liveFleets.Add(fleet);
                    foreach (CapitalShip ship in fleetShips)
                    {
                        if (selectedItemIds.Add(ship.InstanceID))
                            liveItems.Add(ship);
                    }
                    continue;
                }

                if (
                    liveNode is not IManufacturable liveItem
                    || !CanScrap(liveItem, ownerInstanceId)
                )
                    return false;

                if (selectedItemIds.Add(liveItem.InstanceID))
                    liveItems.Add(liveItem);
            }

            _fleetSystem.RerouteIncomingShips(liveFleets);
            List<GameResult> results = new List<GameResult>();
            foreach (IManufacturable item in liveItems)
            {
                results.Add(
                    new GameObjectScrappedResult
                    {
                        ScrappedObject = item,
                        Context = item.GetParentOfType<Planet>(),
                        Tick = _game.CurrentTick,
                    }
                );
                Scrap(item, results);
            }

            foreach (Fleet fleet in liveFleets)
                _fleetSystem.RemoveEmptyFleet(fleet);

            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Processes maintenance shortfall state and auto-scrapping for one faction.
        /// </summary>
        /// <param name="faction">The faction to process.</param>
        /// <param name="results">Result list to append to.</param>
        internal void ProcessFactionMaintenance(Faction faction, List<GameResult> results)
        {
            int capacity = ResourceProductionQueries.CalculateMaintenanceCapacity(_game, faction);
            int required = faction.GetTotalProjectedMaintenanceCost();

            if (!IsInMaintenanceShortfall(required, capacity))
            {
                ClearMaintenanceShortfall(faction);
                return;
            }

            RecordMaintenanceShortfall(faction, required, capacity, results);

            if (!TryConsumeAutoScrapPulse(faction))
                return;

            ScrapRandomEligibleUnit(faction, results);
        }

        /// <summary>
        /// Returns whether a live manufacturable is complete, stationary, and owned by the
        /// faction issuing the scrap command.
        /// </summary>
        /// <param name="item">The manufacturable to validate.</param>
        /// <param name="ownerInstanceId">The faction authorized to scrap the item.</param>
        /// <returns>True when the item can be scrapped.</returns>
        private static bool CanScrap(IManufacturable item, string ownerInstanceId)
        {
            ISceneNode node = item;
            return node.GetParent() != null
                && string.Equals(
                    node.GetOwnerInstanceID(),
                    ownerInstanceId,
                    StringComparison.Ordinal
                )
                && item.IsPresentAtDestination();
        }

        /// <summary>
        /// Returns true when maintenance demand is above capacity.
        /// </summary>
        /// <param name="required">The required maintenance.</param>
        /// <param name="capacity">The available maintenance capacity.</param>
        /// <returns>True if the faction is in shortfall.</returns>
        private static bool IsInMaintenanceShortfall(int required, int capacity)
        {
            return required > capacity;
        }

        /// <summary>
        /// Clears shortfall timer state for a faction.
        /// </summary>
        /// <param name="faction">The faction no longer in shortfall.</param>
        private void ClearMaintenanceShortfall(Faction faction)
        {
            faction.NextMaintenanceAutoscrapTick = null;
        }

        /// <summary>
        /// Adds the first shortfall result for a faction entering shortfall.
        /// </summary>
        /// <param name="faction">The faction in shortfall.</param>
        /// <param name="required">The required maintenance.</param>
        /// <param name="capacity">The available maintenance capacity.</param>
        /// <param name="results">Result list to append to.</param>
        private void RecordMaintenanceShortfall(
            Faction faction,
            int required,
            int capacity,
            List<GameResult> results
        )
        {
            if (faction.NextMaintenanceAutoscrapTick.HasValue)
                return;

            results.Add(
                new MaintenanceRequiredResult
                {
                    Faction = faction,
                    Amount = required - capacity,
                    Tick = _game.CurrentTick,
                }
            );
        }

        /// <summary>
        /// Returns true when the faction's auto-scrap timer has reached its next pulse.
        /// </summary>
        /// <param name="faction">The faction in shortfall.</param>
        /// <returns>True if a unit may be scrapped this tick.</returns>
        private bool TryConsumeAutoScrapPulse(Faction faction)
        {
            int interval = _game.Config.Production.MaintenanceShortfallAutoscrapInterval;
            if (faction.NextMaintenanceAutoscrapTick is not int nextTick)
            {
                faction.NextMaintenanceAutoscrapTick = _game.CurrentTick + interval;
                return false;
            }

            if (_game.CurrentTick < nextTick)
                return false;

            faction.NextMaintenanceAutoscrapTick = _game.CurrentTick + interval;
            return true;
        }

        /// <summary>
        /// Selects a finished unit for scrapping, deferring removal during transit or delivery.
        /// Ordinal unit IDs keep the draw independent of index history.
        /// </summary>
        /// <param name="faction">The faction whose unit is scrapped.</param>
        /// <param name="results">The result collection receiving the scrap effects.</param>
        private void ScrapRandomEligibleUnit(Faction faction, List<GameResult> results)
        {
            List<IManufacturable> candidates = faction
                .GetAllOwnedManufacturables()
                .Where(m =>
                    IsAutoScrapEligibleType(m)
                    && m.GetManufacturingStatus()
                        is ManufacturingStatus.Complete
                            or ManufacturingStatus.Delivering
                    && m.GetMaintenanceCost() > 0
                )
                .OrderBy(m => m.InstanceID, StringComparer.Ordinal)
                .ToList();

            if (candidates.Count == 0)
                return;

            IManufacturable victim = candidates[_provider.NextInt(0, candidates.Count)];
            if (victim.GetTransitMovement() != null)
            {
                victim.IsAutoscrapRequested = true;
                return;
            }

            Autoscrap(victim, results);
        }

        /// <summary>
        /// Scraps selected units on the arriving transport. Independent journeys finish separately.
        /// </summary>
        /// <param name="unit">The arriving unit or transport.</param>
        /// <param name="results">Receives destruction and location changes.</param>
        /// <param name="sourceEventInstanceID">The scripted order responsible for this arrival.</param>
        internal void CompletePendingAutoscraps(
            IMovable unit,
            ICollection<GameResult> results,
            string sourceEventInstanceID
        )
        {
            if (unit is IManufacturable { IsAutoscrapRequested: true } item)
            {
                Autoscrap(item, results, sourceEventInstanceID);
                return;
            }

            if (unit is not (Fleet or CapitalShip))
                return;

            foreach (
                IManufacturable child in unit.GetChildren<IManufacturable>(includeDisabled: true)
            )
                if (child.Movement == null)
                    CompletePendingAutoscraps(child, results, sourceEventInstanceID);
        }

        /// <summary>
        /// Scraps the selected unit at its current planet and reports the maintenance loss.
        /// </summary>
        /// <param name="victim">The selected unit after transit has ended.</param>
        /// <param name="results">Receives destruction and location changes.</param>
        /// <param name="sourceEventInstanceID">The scripted order, if any, that ended transit.</param>
        private void Autoscrap(
            IManufacturable victim,
            ICollection<GameResult> results,
            string sourceEventInstanceID = null
        )
        {
            victim.IsAutoscrapRequested = false;
            Planet location = victim.GetParentOfType<Planet>();

            results.Add(
                new GameObjectAutoscrappedResult
                {
                    DestroyedObject = victim,
                    Context = location,
                    SourceEventInstanceID = sourceEventInstanceID,
                    Tick = _game.CurrentTick,
                }
            );
            Scrap(victim, results);

            GameLogger.Log(
                $"Maintenance shortfall: scrapped {victim.GetDisplayName()} at {location?.GetDisplayName()}"
            );
        }

        /// <summary>
        /// Returns true when a manufacturable type can be auto-scrapped.
        /// </summary>
        /// <param name="manufacturable">The manufacturable to inspect.</param>
        /// <returns>True if the type can be auto-scrapped.</returns>
        private static bool IsAutoScrapEligibleType(IManufacturable manufacturable)
        {
            return manufacturable
                is Regiment
                    or CapitalShip
                    or Starfighter
                    or SpecialForces
                    or Building;
        }

        /// <summary>
        /// Removes a scrapped manufacturable and any fleet left empty by its removal.
        /// </summary>
        /// <param name="item">The manufacturable to remove.</param>
        /// <param name="results">The result collection receiving a garrison change.</param>
        private void Scrap(IManufacturable item, ICollection<GameResult> results)
        {
            ISceneNode node = item;
            Planet location = node?.GetParentOfType<Planet>();
            bool? wasBlockaded = item is CapitalShip or Starfighter
                ? (location == null ? (bool?)null : BlockadeQueries.IsBlockaded(_game, location))
                : null;
            Planet garrisonPlanet =
                item is Regiment regiment
                && regiment.IsAtAssignedContainer()
                && regiment.GetParent() is Planet planet
                    ? planet
                    : null;
            Fleet parentFleet = item is CapitalShip ? node?.GetParent() as Fleet : null;
            RefundScrapMaterials(item);
            _game.DeleteNode(node);
            _fleetSystem.RemoveEmptyFleet(parentFleet);
            if (wasBlockaded.HasValue)
            {
                BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                    location,
                    wasBlockaded.Value
                );
                if (blockade != null)
                    results.Add(blockade);
            }

            if (
                garrisonPlanet != null
                && !results
                    .OfType<PlanetGarrisonChangedResult>()
                    .Any(result => result.Planet == garrisonPlanet)
            )
            {
                results.Add(
                    new PlanetGarrisonChangedResult
                    {
                        Planet = garrisonPlanet,
                        Tick = _game.CurrentTick,
                    }
                );
            }
        }

        /// <summary>
        /// Returns the configured share of a completed item's construction material to its owner.
        /// </summary>
        /// <param name="item">The completed item being scrapped.</param>
        private void RefundScrapMaterials(IManufacturable item)
        {
            int refund = item.GetConstructionCost() / _game.Config.Production.ScrapRefundDivisor;
            if (refund <= 0)
                return;

            Faction faction = _game.GetFactionByOwnerInstanceID(item.GetOwnerInstanceID());
            faction.RefinedMaterialStockpile += refund;
        }
    }
}
