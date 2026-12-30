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

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Manages planetary ownership and popular support.
    /// </summary>
    public class PlanetaryControlCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly PlanetaryControlQueries _queries;
        private readonly FogOfWarQueries _fogOfWarQueries;
        private readonly HashSet<string> _controlChangesInProgress = new HashSet<string>();

        /// <summary>
        /// Raised once for each completed immediate operation that produced results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Raised before a planet's registered owner is changed.
        /// </summary>
        internal event Action<PlanetOwnershipChangedResult> OwnershipChanging;

        /// <summary>
        /// Raised immediately after a planet's registered owner is changed.
        /// </summary>
        internal event Action<PlanetOwnershipChangedResult> OwnershipChanged;

        /// <summary>
        /// Creates a new PlanetaryControlCommands.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="fogOfWarQueries">The visibility rules for ownership-change observers.</param>
        /// <param name="queries">The read-only planetary control rules.</param>
        public PlanetaryControlCommands(
            GameRoot game,
            PlanetaryControlQueries queries,
            FogOfWarQueries fogOfWarQueries
        )
        {
            _game = game;
            _queries = queries;
            _fogOfWarQueries = fogOfWarQueries;
        }

        /// <summary>
        /// Transfers an intact planet to a registered faction and announces the ownership change.
        /// </summary>
        /// <param name="planet">The planet to transfer.</param>
        /// <param name="newOwner">The faction taking control.</param>
        /// <returns>True when ownership changed.</returns>
        public bool TryTransferPlanet(Planet planet, Faction newOwner)
        {
            Planet live = ResolvePlanet(planet);
            Faction owner = ResolveOwner(newOwner);
            return live != null && owner != null && PublishChange(ApplyPlanetTransfer(live, owner));
        }

        /// <summary>
        /// Removes the planet's controller, clearing support on uncolonized worlds.
        /// </summary>
        /// <param name="planet">The planet to release from faction control.</param>
        /// <returns>True when ownership changed.</returns>
        public bool TryClearPlanetOwnership(Planet planet)
        {
            Planet live = ResolvePlanet(planet);
            return live != null && PublishChange(ApplyPlanetRelease(live));
        }

        /// <summary>
        /// Transfers an individual registered unit to another faction.
        /// </summary>
        /// <param name="unit">The officer, ship, fighter, regiment, special forces unit or building.</param>
        /// <param name="newOwner">The faction receiving the unit.</param>
        /// <returns>True when ownership changed.</returns>
        public bool TryTransferUnit(ISceneNode unit, Faction newOwner)
        {
            if (!IsTransferableUnit(unit) || string.IsNullOrEmpty(unit.InstanceID))
                return false;

            ISceneNode live = _game.GetSceneNodeByInstanceID<ISceneNode>(unit.InstanceID);
            Faction owner = ResolveOwner(newOwner);
            if (owner == null || !IsTransferableUnit(live) || live.GetType() != unit.GetType())
                return false;
            if (
                string.IsNullOrEmpty(live.OwnerInstanceID)
                || !_game.GetFactions().Any(faction => faction.InstanceID == live.OwnerInstanceID)
            )
                return false;
            if (live.OwnerInstanceID == owner.InstanceID)
                return false;

            List<GameResult> results = TransferUnits(owner, new[] { live });
            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Applies a configured support shift to a registered planet and reports any change.
        /// </summary>
        /// <param name="planet">The planet whose support changes.</param>
        /// <param name="faction">The faction whose support is being adjusted.</param>
        /// <param name="shift">The signed change in popular support.</param>
        /// <returns>True when the distribution of support changed.</returns>
        public bool TryChangePopularSupport(Planet planet, Faction faction, int shift)
        {
            Planet live = ResolvePlanet(planet);
            Faction owner = ResolveOwner(faction);
            return live != null
                && owner != null
                && shift != 0
                && PublishChange(ApplyPopularSupportChange(live, owner, shift));
        }

        /// <summary>
        /// Resolves a supplied planet or snapshot to an intact campaign planet.
        /// </summary>
        /// <param name="planet">The requested planet.</param>
        /// <returns>The current planet, or null if unavailable.</returns>
        private Planet ResolvePlanet(Planet planet)
        {
            if (string.IsNullOrEmpty(planet?.InstanceID))
                return null;
            Planet live = _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
            return live?.IsDestroyed == false ? live : null;
        }

        /// <summary>
        /// Resolves a faction against this campaign before mutating ownership or support.
        /// </summary>
        /// <param name="faction">The requested faction.</param>
        /// <returns>The registered faction, or null for a missing or unknown ID.</returns>
        private Faction ResolveOwner(Faction faction) =>
            string.IsNullOrEmpty(faction?.InstanceID)
                ? null
                : _game
                    .GetFactions()
                    .FirstOrDefault(owner => owner.InstanceID == faction.InstanceID);

        /// <summary>
        /// Publishes a completed ownership or support change to the current session.
        /// </summary>
        /// <param name="change">The recorded change, if any.</param>
        /// <returns>True when a change occurred.</returns>
        private bool PublishChange(GameResult change)
        {
            if (change == null)
                return false;
            ResultsProduced?.Invoke(new[] { change });
            return true;
        }

        /// <summary>
        /// Updates timed popular-support changes caused by blockades.
        /// </summary>
        /// <param name="results">The completed support changes.</param>
        internal void UpdateBlockadeSupport(List<GameResult> results)
        {
            GameConfig.SupportShiftConfig config = _game.Config.SupportShift;
            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
            {
                UpdateBlockadeSupport(planet, config, results);
            }
        }

        /// <summary>
        /// Moves support toward the side already favored while a fleet blockades the planet.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="config">The config.</param>
        /// <param name="results">The completed support changes.</param>
        private void UpdateBlockadeSupport(
            Planet planet,
            GameConfig.SupportShiftConfig config,
            List<GameResult> results
        )
        {
            if (!BlockadeQueries.IsBlockaded(_game, planet))
            {
                ResetBlockadeSupportTimer(planet);
                return;
            }

            Faction blockadingFaction = GetBlockadingFaction(planet);
            if (blockadingFaction == null)
                return;

            bool blockadeSupportsFavoredFaction =
                TryGetFavoredFaction(planet, out Faction supportLeader)
                && blockadingFaction == supportLeader;
            int interval = GetBlockadeSupportInterval(config, blockadeSupportsFavoredFaction);
            if (interval <= 0)
                return;

            if (
                planet.NextBlockadeSupportShiftTick <= 0
                || planet.BlockadeSupportShiftIntervalTicks != interval
            )
            {
                ScheduleBlockadeSupport(planet, interval);
                return;
            }

            if (_game.CurrentTick < planet.NextBlockadeSupportShiftTick)
                return;

            int shift = blockadeSupportsFavoredFaction
                ? config.BlockadeMatchShift
                : config.BlockadeOpposeShift;
            PlanetSupportChangedResult change = ApplyPopularSupportChange(
                planet,
                blockadingFaction,
                shift
            );
            if (change != null)
                results.Add(change);
            ScheduleBlockadeSupport(planet, interval);
        }

        /// <summary>
        /// Returns the faction operating the fleet that currently blockades a planet.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <returns>The requested blockading faction.</returns>
        private Faction GetBlockadingFaction(Planet planet)
        {
            Fleet blockadingFleet = planet
                .GetChildren<Fleet>()
                .FirstOrDefault(fleet =>
                    fleet.Movement == null
                    && fleet.HasOperationalCapitalShips()
                    && fleet.OwnerInstanceID != planet.OwnerInstanceID
                );
            return _game.GetFactionByOwnerInstanceID(blockadingFleet?.OwnerInstanceID);
        }

        /// <summary>
        /// Finds the faction with strictly more popular support than every other faction.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="supportLeader">Receives the support leader.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TryGetFavoredFaction(Planet planet, out Faction supportLeader)
        {
            List<Faction> factions = _game.GetFactions();
            Faction candidate = factions
                .OrderByDescending(faction => planet.GetPopularSupport(faction.InstanceID))
                .FirstOrDefault();
            if (candidate == null)
            {
                supportLeader = null;
                return false;
            }

            int leadingSupport = planet.GetPopularSupport(candidate.InstanceID);
            bool supportIsTied = factions.Any(faction =>
                faction != candidate
                && planet.GetPopularSupport(faction.InstanceID) == leadingSupport
            );
            supportLeader = supportIsTied ? null : candidate;
            return supportLeader != null;
        }

        /// <summary>
        /// Returns the blockade shift interval for the planet's current support alignment.
        /// </summary>
        /// <param name="config">The config.</param>
        /// <param name="blockadeSupportsFavoredFaction">Whether blockade supports favored faction.</param>
        /// <returns>The requested blockade support interval.</returns>
        private static int GetBlockadeSupportInterval(
            GameConfig.SupportShiftConfig config,
            bool blockadeSupportsFavoredFaction
        )
        {
            return blockadeSupportsFavoredFaction
                ? config.BlockadeMatchShiftIntervalTicks
                : config.BlockadeOpposeShiftIntervalTicks;
        }

        /// <summary>
        /// Clears a planet's blockade support-shift schedule.
        /// </summary>
        /// <param name="planet">The planet.</param>
        private static void ResetBlockadeSupportTimer(Planet planet)
        {
            planet.NextBlockadeSupportShiftTick = 0;
            planet.BlockadeSupportShiftIntervalTicks = 0;
        }

        /// <summary>
        /// Schedules the planet's next blockade support shift.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <param name="interval">The interval.</param>
        private void ScheduleBlockadeSupport(Planet planet, int interval)
        {
            planet.NextBlockadeSupportShiftTick = _game.CurrentTick + interval;
            planet.BlockadeSupportShiftIntervalTicks = interval;
        }

        /// <summary>
        /// Transfers planets through the planetary control rules for a deferred action.
        /// </summary>
        /// <param name="newOwner">The faction receiving control.</param>
        /// <param name="planets">The planets selected for transfer.</param>
        /// <returns>The ownership changes to publish when the action completes.</returns>
        internal List<GameResult> TransferPlanets(Faction newOwner, IReadOnlyList<Planet> planets)
        {
            List<GameResult> results = new List<GameResult>();
            foreach (Planet planet in planets)
            {
                PlanetOwnershipChangedResult result = ApplyPlanetTransfer(planet, newOwner);
                if (result != null)
                    results.Add(result);
            }

            return results;
        }

        /// <summary>
        /// Checks the whole selection before changing the ownership of individual units.
        /// </summary>
        /// <param name="newOwner">The faction receiving the units.</param>
        /// <param name="units">The units to transfer.</param>
        /// <returns>The ownership changes to publish when the action completes.</returns>
        internal List<GameResult> TransferUnits(Faction newOwner, IReadOnlyList<ISceneNode> units)
        {
            if (
                units.Any(unit =>
                    unit is Fleet fleet
                        ? fleet
                            .GetChildren<CapitalShip>(includeDisabled: true)
                            .Any(ship => !units.Contains(ship))
                        : !IsTransferableUnit(unit)
                )
            )
                throw new ArgumentException(
                    "Ownership transfers require a selection of units.",
                    nameof(units)
                );

            List<GameResult> results = new List<GameResult>();
            foreach (ISceneNode unit in units)
            {
                UnitOwnershipChangedResult result = ChangeUnitOwnership(unit, newOwner);
                if (result != null)
                    results.Add(result);
            }

            // A patrol can change sides without the rest of its fleet.
            foreach (
                var transfer in units
                    .OfType<CapitalShip>()
                    .Where(ship => ship.GetParent() is Fleet fleet && !fleet.CanAcceptChild(ship))
                    .GroupBy(ship => (Fleet)ship.GetParent())
            )
            {
                List<CapitalShip> ships = transfer.Distinct().ToList();
                new FleetComposition(_game).CreateFleet(
                    ships,
                    newOwner.InstanceID,
                    results,
                    transferFrom: transfer.Key
                );
                foreach (CapitalShip ship in ships)
                    TransferEmbarkedTroops(ship, newOwner, results);
            }

            return results;
        }

        /// <summary>
        /// Returns whether ownership can be transferred for the selected unit type.
        /// </summary>
        /// <param name="node">The selected campaign object.</param>
        /// <returns>True for units and buildings that can change owner individually.</returns>
        internal static bool IsTransferableUnit(ISceneNode node) =>
            node is Officer
            || node is CapitalShip
            || node is Starfighter
            || node is Regiment
            || node is SpecialForces
            || node is Building;

        /// <summary>
        /// Transfers embarked troops the new owner can field. Orders still en route are separate.
        /// </summary>
        /// <param name="ship">The ship that changed allegiance.</param>
        /// <param name="newOwner">The receiving faction.</param>
        /// <param name="results">Ownership changes and losses aboard the ship.</param>
        private void TransferEmbarkedTroops(
            CapitalShip ship,
            Faction newOwner,
            ICollection<GameResult> results
        )
        {
            foreach (
                IManufacturable unit in ship.GetEmbarkedUnits<IManufacturable>(
                        includeDisabled: true
                    )
                    .Where(unit =>
                        unit is Regiment or SpecialForces
                        && unit.OwnerInstanceID != newOwner.InstanceID
                    )
                    .ToList()
            )
            {
                if (IManufacturable.CanBeManufacturedBy(unit, newOwner.InstanceID))
                    results.Add(ChangeUnitOwnership(unit, newOwner));
                else
                {
                    _game.DeleteNode(unit);
                    results.Add(
                        new GameObjectDestroyedResult
                        {
                            DestroyedObject = unit,
                            Context = ship.GetParentOfType<Planet>(),
                            Tick = _game.CurrentTick,
                        }
                    );
                }
            }
        }

        /// <summary>
        /// Changes one unit's owner and records the ownership transition.
        /// </summary>
        /// <param name="unit">The unit whose ownership changes.</param>
        /// <param name="newOwner">The receiving faction, or null for neutral ownership.</param>
        /// <returns>The ownership-change result, or null when the owner is unchanged.</returns>
        internal UnitOwnershipChangedResult ChangeUnitOwnership(ISceneNode unit, Faction newOwner)
        {
            if (unit is not Fleet && !IsTransferableUnit(unit))
                throw new ArgumentException("Expected a unit or fleet.", nameof(unit));

            Faction previousOwner = _game.GetFactionByOwnerInstanceID(unit.OwnerInstanceID);
            if (previousOwner == newOwner)
                return null;

            _game.ChangeOwnership(unit, newOwner?.InstanceID);
            return new UnitOwnershipChangedResult
            {
                Unit = unit,
                Location = unit.GetParentOfType<Planet>(),
                PreviousOwner = previousOwner,
                NewOwner = newOwner,
                Tick = _game.CurrentTick,
            };
        }

        /// <summary>
        /// Re-evaluates one planet's control state.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>Any ownership-change results produced.</returns>
        internal List<GameResult> ReconcilePlanet(Planet planet)
        {
            List<GameResult> results = new List<GameResult>();
            if (planet?.IsDestroyed != false || !_controlChangesInProgress.Add(planet.InstanceID))
                return results;

            try
            {
                if (!planet.IsColonized)
                {
                    UpdateUncolonizedPlanet(planet, results);
                    return results;
                }

                List<string> regimentOwners = _queries.GetActiveRegimentOwners(planet);
                Faction controller = _queries.GetPlanetController(planet, regimentOwners);
                PlanetOwnershipChangedResult result = ChangePlanetOwner(planet, controller);
                if (result != null)
                {
                    if (regimentOwners.Count == 0)
                    {
                        result.Reason = PlanetOwnershipChangeReason.PopularSupport;
                    }

                    results.Add(result);
                }
            }
            finally
            {
                _controlChangesInProgress.Remove(planet.InstanceID);
            }

            return results;
        }

        /// <summary>
        /// Reconciles every planet against its current regiment presence.
        /// </summary>
        /// <param name="results">Collection to append any ownership-change results to.</param>
        internal void UpdateUncolonizedPlanets(List<GameResult> results)
        {
            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
                UpdateUncolonizedPlanet(planet, results);
        }

        /// <summary>
        /// Releases abandoned uncolonized owned planets back to neutral control.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <param name="results">Collection to append any ownership-change results to.</param>
        private void UpdateUncolonizedPlanet(Planet planet, List<GameResult> results)
        {
            if (planet?.IsDestroyed != false)
                return;

            string currentOwner = planet.GetOwnerInstanceID();
            bool hasStationedRegiment = _queries
                .GetActiveRegimentOwners(planet)
                .Contains(currentOwner);

            if (!planet.IsColonized && !string.IsNullOrEmpty(currentOwner) && !hasStationedRegiment)
            {
                results.Add(ApplyPlanetRelease(planet));
            }
        }

        /// <summary>
        /// Transfers a planet to a new owner.
        /// </summary>
        /// <param name="planet">The planet to transfer.</param>
        /// <param name="newOwner">The faction receiving ownership.</param>
        /// <param name="reason">The cause of the ownership change.</param>
        /// <returns>The ownership-change result, or null when the owner is unchanged or the planet is destroyed.</returns>
        internal PlanetOwnershipChangedResult ApplyPlanetTransfer(
            Planet planet,
            Faction newOwner,
            PlanetOwnershipChangeReason reason = PlanetOwnershipChangeReason.None
        )
        {
            return ApplyPlanetOwnershipChange(planet, newOwner, reason);
        }

        /// <summary>
        /// Clears the planet's owner, returning it to neutral control. Populated planets retain
        /// their support, while uncolonized planets clear support that was assigned by a claim.
        /// </summary>
        /// <param name="planet">The planet whose ownership is being cleared.</param>
        /// <returns>The ownership-change result, or null when the planet is already neutral or destroyed.</returns>
        internal PlanetOwnershipChangedResult ApplyPlanetRelease(Planet planet)
        {
            PlanetOwnershipChangedResult result = ApplyPlanetOwnershipChange(
                planet,
                newOwner: null
            );

            if (result != null && !planet.IsColonized)
                planet.PopularSupport.Clear();

            return result;
        }

        /// <summary>
        /// Adjusts one faction's popular support on a populated planet.
        /// </summary>
        /// <param name="planet">The planet whose support changes.</param>
        /// <param name="faction">The faction whose support is adjusted.</param>
        /// <param name="shift">The signed support adjustment.</param>
        /// <returns>The completed support change, or null when support stayed the same.</returns>
        internal PlanetSupportChangedResult ApplyPopularSupportChange(
            Planet planet,
            Faction faction,
            int shift
        )
        {
            if (
                planet?.ApplyPopularSupportShift(
                    planet.PopularSupport,
                    faction,
                    shift,
                    _game.GetFactions(),
                    _game.Config?.SupportShift
                ) != true
            )
                return null;
            return new PlanetSupportChangedResult { Planet = planet, Tick = _game.CurrentTick };
        }

        /// <summary>
        /// Transfers or clears planet ownership when the resolved controller changes.
        /// </summary>
        /// <param name="planet">The planet whose control is changing.</param>
        /// <param name="newOwner">The resolved owner, or null for neutral control.</param>
        /// <returns>The ownership-change result, or null when ownership is unchanged.</returns>
        internal PlanetOwnershipChangedResult ChangePlanetOwner(Planet planet, Faction newOwner)
        {
            if (planet.GetOwnerInstanceID() == newOwner?.InstanceID)
                return null;

            return ApplyPlanetOwnershipChange(planet, newOwner);
        }

        /// <summary>
        /// Applies the shared state transition for transferring or clearing planet ownership.
        /// </summary>
        /// <param name="planet">The planet whose ownership is changing.</param>
        /// <param name="newOwner">The receiving faction, or null for neutral control.</param>
        /// <param name="reason">The cause of the ownership change.</param>
        /// <returns>The completed ownership-change result, or null when ownership cannot change.</returns>
        private PlanetOwnershipChangedResult ApplyPlanetOwnershipChange(
            Planet planet,
            Faction newOwner,
            PlanetOwnershipChangeReason reason = PlanetOwnershipChangeReason.None
        )
        {
            if (planet.IsDestroyed)
                return null;

            string previousOwnerId = planet.GetOwnerInstanceID();
            string newOwnerId = newOwner?.InstanceID;
            if ((previousOwnerId ?? string.Empty) == (newOwnerId ?? string.Empty))
                return null;

            bool ownsControlChange = _controlChangesInProgress.Add(planet.InstanceID);
            try
            {
                Faction previousOwner = string.IsNullOrEmpty(previousOwnerId)
                    ? null
                    : _game.GetFactionByOwnerInstanceID(previousOwnerId);
                List<Faction> observers = GetOwnershipChangeObservers(
                    planet,
                    previousOwner,
                    newOwner
                );
                List<string> blockadedFactionInstanceIDs = _game
                    .GetFactions()
                    .Where(faction =>
                        BlockadeQueries.IsBlockadedFor(_game, planet, faction.InstanceID)
                    )
                    .Select(faction => faction.InstanceID)
                    .ToList();

                AlignBuildingOwnership(planet, newOwner);

                PlanetOwnershipChangedResult result = CreateOwnershipChangedResult(
                    planet,
                    previousOwner,
                    newOwner,
                    observers,
                    blockadedFactionInstanceIDs
                );
                result.Reason = reason;
                OwnershipChanging?.Invoke(result);

                planet.EndUprising();
                if (newOwner == null)
                {
                    _game.ChangeOwnership(planet, null);
                }
                else
                {
                    _game.ChangeOwnership(planet, newOwnerId);
                }

                OwnershipChanged?.Invoke(result);
                return result;
            }
            finally
            {
                if (ownsControlChange)
                    _controlChangesInProgress.Remove(planet.InstanceID);
            }
        }

        /// <summary>
        /// Checks all planets for support above the ownership threshold and transfers if needed.
        /// </summary>
        /// <param name="results">Collection to append any ownership change results to.</param>
        internal void CheckOwnershipTransfers(List<GameResult> results)
        {
            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;

            foreach (Planet planet in _game.GetSceneNodesByType<Planet>())
            {
                if (!CanTransferByPopularSupport(planet))
                    continue;

                foreach (Faction faction in _game.GetFactions())
                {
                    int support = planet.GetPopularSupport(faction.InstanceID);
                    if (support < threshold)
                        continue;

                    PlanetOwnershipChangedResult result = ApplyPlanetTransfer(planet, faction);
                    result.Reason = PlanetOwnershipChangeReason.PopularSupport;
                    results.Add(result);

                    GameLogger.Log(
                        $"Planet {planet.GetDisplayName()} transferred to {faction.DisplayName} (support {support} > {threshold})"
                    );

                    break;
                }
            }
        }

        /// <summary>
        /// Returns true when popular support may transfer this planet to a faction.
        /// </summary>
        /// <param name="planet">The planet to evaluate.</param>
        /// <returns>True when the planet can transfer by popular support.</returns>
        private static bool CanTransferByPopularSupport(Planet planet)
        {
            return !planet.IsDestroyed
                && planet.IsColonized
                && string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                && planet.GetAllRegiments().Count == 0;
        }

        /// <summary>
        /// Creates the result describing a completed planet ownership change.
        /// </summary>
        /// <param name="planet">The planet whose ownership changed.</param>
        /// <param name="previousOwner">The faction that previously controlled the planet.</param>
        /// <param name="newOwner">The faction that now controls the planet.</param>
        /// <param name="observers">The factions that observed the ownership change.</param>
        /// <param name="blockadedFactionInstanceIDs">
        /// Factions opposed by the active blockade before ownership changed.
        /// </param>
        /// <returns>The populated ownership-change result.</returns>
        private PlanetOwnershipChangedResult CreateOwnershipChangedResult(
            Planet planet,
            Faction previousOwner,
            Faction newOwner,
            IEnumerable<Faction> observers,
            List<string> blockadedFactionInstanceIDs
        )
        {
            return new PlanetOwnershipChangedResult
            {
                Planet = planet,
                PreviousOwner = previousOwner,
                NewOwner = newOwner,
                Tick = _game.CurrentTick,
                ObserverFactionInstanceIDs = observers
                    .Select(faction => faction.InstanceID)
                    .Distinct()
                    .ToList(),
                BlockadedFactionInstanceIDs = blockadedFactionInstanceIDs,
                HeadquartersAtChange = HeadquartersQueries.GetHeadquartersAtChange(planet),
            };
        }

        /// <summary>
        /// Finds factions that can observe an ownership change at a planet.
        /// </summary>
        /// <param name="planet">The planet changing ownership.</param>
        /// <param name="previousOwner">The previous owner, when present.</param>
        /// <param name="newOwner">The new owner, when present.</param>
        /// <returns>The observing factions, including both affected owners.</returns>
        private List<Faction> GetOwnershipChangeObservers(
            Planet planet,
            Faction previousOwner,
            Faction newOwner
        )
        {
            List<Faction> observers = _game
                .GetFactions()
                .Where(faction => _fogOfWarQueries.IsPlanetControlVisible(planet, faction))
                .ToList();

            if (previousOwner != null && !observers.Contains(previousOwner))
                observers.Add(previousOwner);
            if (newOwner != null && !observers.Contains(newOwner))
                observers.Add(newOwner);

            return observers;
        }

        /// <summary>
        /// Aligns completed, stationary buildings with the planet's resolved owner.
        /// </summary>
        /// <param name="planet">The planet whose buildings are transferred.</param>
        /// <param name="newOwner">The faction receiving the buildings, or null for neutral control.</param>
        private void AlignBuildingOwnership(Planet planet, Faction newOwner)
        {
            foreach (Building building in planet.GetChildren<Building>(includeDisabled: true))
            {
                if (!building.IsAtAssignedContainer())
                    continue;

                _game.ChangeOwnership(building, newOwner?.InstanceID);
            }
        }

        /// <summary>
        /// Determines whether an arriving mobile headquarters retains faction ownership on a neutral planet.
        /// </summary>
        /// <param name="building">The building completing arrival.</param>
        /// <returns>True when the building is its faction's retained mobile headquarters.</returns>
        internal bool ShouldRetainOwnershipOnNeutralPlanet(Building building)
        {
            if (
                building?.BuildingType != BuildingType.Headquarters
                || string.IsNullOrEmpty(building.OwnerInstanceID)
            )
                return false;

            Faction owner = _game.GetFactionByOwnerInstanceID(building.OwnerInstanceID);
            return owner.Settings?.Headquarters?.IsMobile == true
                && owner.HeadquartersUnitInstanceID == building.InstanceID
                && !owner.HasLostHeadquarters;
        }
    }

    /// <summary>
    /// Popular support changed as part of a completed gameplay operation.
    /// </summary>
    internal sealed class PlanetSupportChangedResult : GameResult
    {
        public Planet Planet { get; set; }
    }
}
