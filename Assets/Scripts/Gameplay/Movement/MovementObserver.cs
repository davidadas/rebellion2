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
    /// Applies movement reactions to changes in unit availability and destination safety.
    /// </summary>
    public sealed class MovementObserver : IResultObserver, IDisposable
    {
        private readonly MovementCommands _commands;
        private readonly GameRoot _game;
        private readonly MovementQueries _queries;
        private IDisposable[] _subscriptions;

        /// <summary>
        /// Creates the movement result observer.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="commands">The general movement operations.</param>
        /// <param name="queries">The movement routing and destination rules.</param>
        public MovementObserver(GameRoot game, MovementCommands commands, MovementQueries queries)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        }

        /// <summary>
        /// Registers movement reactions with the result bus.
        /// </summary>
        /// <param name="results">The bus delivering gameplay changes.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscriptions != null)
                throw new InvalidOperationException("Movement observer is already connected.");
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _subscriptions = new IDisposable[]
            {
                results.Subscribe<BlockadeChangedResult>(HandleResults),
                results.Subscribe<PlanetOwnershipChangedResult>(HandleLostDestinations),
                results.Subscribe<BombardmentResult>(HandleLostDestinations),
                results.Subscribe<GameObjectDestroyedResult>(HandleResults),
                results.Subscribe<GameObjectScrappedResult>(HandleResults),
                results.Subscribe<SceneNodeActivationChangedResult>(HandleResults),
            };
        }

        /// <summary>
        /// Stops receiving gameplay changes.
        /// </summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions ?? Array.Empty<IDisposable>())
                subscription.Dispose();
        }

        /// <summary>
        /// Returns reactivated officers stranded on nonfriendly planets to safe friendly planets.
        /// </summary>
        /// <param name="results">The activation changes to inspect.</param>
        /// <returns>Movement results for officers who found a safe destination.</returns>
        private List<GameResult> HandleResults(
            IReadOnlyList<SceneNodeActivationChangedResult> results
        )
        {
            List<GameResult> reactions = new();
            foreach (SceneNodeActivationChangedResult result in results)
            {
                if (
                    !result.IsActive
                    || result.Node is not Officer { IsCaptured: false, IsKilled: false } officer
                    || !officer.IsActive()
                    || ((IMovable)officer).GetTransitMovement() != null
                    || officer.GetParent() is not Planet origin
                    || origin.GetOwnerInstanceID() == officer.GetOwnerInstanceID()
                )
                    continue;

                List<ContainerNode> destinations = _queries
                    .FindSafeRelocationDestinations(officer, origin)
                    .Where(destination => destination is Planet)
                    .ToList();
                _commands.TryRequestMove(
                    new[] { officer },
                    destinations,
                    result.SourceEventInstanceID,
                    reactions
                );
            }
            return reactions;
        }

        /// <summary>
        /// Applies movement reactions to newly started blockades.
        /// </summary>
        /// <param name="results">The blockade changes to inspect.</param>
        /// <returns>The movement and destruction results caused by blockade starts.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<BlockadeChangedResult> results)
        {
            List<GameResult> reactions = new List<GameResult>();
            if (results == null)
                return reactions;

            HashSet<string> handledPlanets = new HashSet<string>(StringComparer.Ordinal);
            foreach (BlockadeChangedResult result in results)
            {
                if (
                    result?.Blockaded != true
                    || result.Planet == null
                    || result.BlockadingFleet == null
                    || !BlockadeQueries.IsBlockaded(_game, result.Planet)
                    || !handledPlanets.Add(result.Planet.InstanceID)
                )
                    continue;

                HandleBlockadeStarted(result, reactions);
            }

            return reactions;
        }

        /// <summary>
        /// Redirects or destroys inbound units after a blockade begins.
        /// </summary>
        /// <param name="result">The completed blockade change.</param>
        /// <param name="reactions">The collection receiving movement and destruction facts.</param>
        private void HandleBlockadeStarted(
            BlockadeChangedResult result,
            ICollection<GameResult> reactions
        )
        {
            string blockadingOwner = result.BlockadingFleet.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(blockadingOwner))
                return;

            List<IMovable> inboundUnits = result
                .Planet.GetChildren<IMovable>(recursive: true, includeDisabled: true)
                .Where(unit => unit.Movement != null)
                .Where(unit => unit.IsActive() || unit is Building hq && IsInboundHeadquarters(hq))
                .Where(unit => unit.GetOwnerInstanceID() != blockadingOwner)
                .ToList();
            foreach (IMovable unit in inboundUnits)
            {
                if (unit is Building || ShouldAutorouteFromBlockade(unit))
                    RedirectOrDestroyInboundUnit(
                        unit,
                        result.Planet,
                        result.BlockadingFleet,
                        result.SourceEventInstanceID,
                        reactions
                    );
            }
        }

        /// <summary>
        /// Diverts inbound headquarters if their destination changes hands or is destroyed.
        /// </summary>
        /// <param name="results">The control changes or bombardments.</param>
        /// <returns>Movement and destruction results for displaced headquarters.</returns>
        private List<GameResult> HandleLostDestinations(IReadOnlyList<GameResult> results)
        {
            List<GameResult> reactions = new();
            foreach (GameResult result in results)
            {
                (Planet planet, Faction cause) = result switch
                {
                    PlanetOwnershipChangedResult change
                        when change.PreviousOwner != change.NewOwner => (
                        change.Planet,
                        change.NewOwner
                    ),
                    BombardmentResult { PlanetDestroyed: true } strike => (
                        strike.Planet,
                        strike.AttackingFaction
                    ),
                    _ => (null, null),
                };
                if (planet == null)
                    continue;

                var affected =
                    (result as PlanetOwnershipChangedResult)?.HeadquartersAtChange
                    ?? HeadquartersQueries.GetHeadquartersAtChange(planet);
                foreach (var (headquarters, journey) in affected)
                {
                    // A later order in the same publication may already have moved this building.
                    if (
                        journey == null
                        || headquarters.Movement != journey
                        || headquarters.GetParent() != planet
                        || !IsInboundHeadquarters(headquarters)
                    )
                        continue;

                    // At the end of the journey, arrival resolves whether the building can change sides.
                    if (
                        !planet.IsDestroyed
                        && (
                            headquarters.Movement.IsComplete()
                            || headquarters.OwnerInstanceID == cause?.InstanceID
                        )
                    )
                        continue;

                    RedirectOrDestroyInboundUnit(
                        headquarters,
                        planet,
                        cause,
                        result.SourceEventInstanceID,
                        reactions
                    );
                }
            }
            return reactions;
        }

        /// <summary>
        /// Distinguishes a moving headquarters from a facility being delivered by a builder.
        /// </summary>
        /// <param name="unit">The inbound unit.</param>
        /// <returns>True for a completed headquarters with a pending arrival.</returns>
        private static bool IsInboundHeadquarters(Building unit) =>
            unit.BuildingType == BuildingType.Headquarters
            && unit.ManufacturingStatus == ManufacturingStatus.Complete
            && unit.Movement != null;

        /// <summary>
        /// Returns whether an inbound unit must seek another destination.
        /// </summary>
        /// <param name="unit">The inbound unit.</param>
        /// <returns>True when the blockade forces autorouting.</returns>
        private static bool ShouldAutorouteFromBlockade(IMovable unit)
        {
            return unit switch
            {
                Starfighter => true,
                Regiment => true,
                SpecialForces specialForces => !specialForces.IsOnMission(),
                _ => false,
            };
        }

        /// <summary>
        /// Keeps the unfinished journey when a safe diversion exists. A stranded unit is lost.
        /// </summary>
        /// <param name="unit">The unit in transit.</param>
        /// <param name="planet">The destination that became unsafe.</param>
        /// <param name="cause">The blockading fleet, attacker, or new controller, if any.</param>
        /// <param name="sourceEventInstanceID">The event that interrupted the journey, if any.</param>
        /// <param name="reactions">The resulting movement or destruction.</param>
        private void RedirectOrDestroyInboundUnit(
            IMovable unit,
            Planet planet,
            IGameEntity cause,
            string sourceEventInstanceID,
            ICollection<GameResult> reactions
        )
        {
            ContainerNode destination = unit switch
            {
                Building headquarters
                    when IsInboundHeadquarters(headquarters)
                        && !headquarters.Movement.IsComplete() =>
                    _queries.FindHeadquartersDiversion(headquarters, planet),
                Building => null,
                _ => _queries.FindBlockadeAutorouteDestination(unit, planet),
            };
            if (
                destination != null
                && (destination is Planet || destination.GetParentOfType<Planet>() != null)
            )
            {
                _commands.RedirectMovement(unit, destination, reactions);
                return;
            }

            GameObjectDestroyedResult destroyed = new()
            {
                DestroyedObject = unit,
                DestroyedBy = cause,
                Context = planet,
                SourceEventInstanceID =
                    unit.Movement?.SourceEventInstanceID ?? sourceEventInstanceID,
                Tick = _game.CurrentTick,
            };
            _game.DeleteNode(unit);
            reactions.Add(destroyed);
        }

        /// <summary>
        /// Relocates eligible occupants after a destruction result removes their capital ship.
        /// </summary>
        /// <param name="results">The destruction results to inspect.</param>
        /// <returns>Movement and follow-up destruction results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<GameObjectDestroyedResult> results)
        {
            List<GameResult> reactions = new List<GameResult>();
            if (results == null)
                return reactions;

            HashSet<string> destroyedInstanceIds = results
                .Select(result => result?.DestroyedObject?.InstanceID)
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .ToHashSet(StringComparer.Ordinal);
            List<GameObjectDestroyedResult> destroyedCarriers = results
                .Where(result => result?.DestroyedObject is CapitalShip)
                .ToList();
            Dictionary<Planet, string> officerRecoveryGroupIDs = new();
            Dictionary<Planet, List<IMovable>> immediateOfficerRecoveryGroups = new();
            foreach (GameObjectDestroyedResult result in destroyedCarriers)
            {
                RelocateRemovedCapitalShipOccupants(
                    (CapitalShip)result.DestroyedObject,
                    result.Context,
                    result.Location,
                    destroyedInstanceIds,
                    recoverStarfighters: result.Reason == UnitDestructionReason.Combat,
                    resolveOfficerRecoveryEncounters: true,
                    officerRecoveryGroupIDs: officerRecoveryGroupIDs,
                    immediateOfficerRecoveryGroups: immediateOfficerRecoveryGroups,
                    results: reactions
                );
            }

            foreach (
                KeyValuePair<Planet, List<IMovable>> recoveryGroup in immediateOfficerRecoveryGroups
            )
                _commands.ResolvePersonnelEncounters(
                    recoveryGroup.Value,
                    recoveryGroup.Key,
                    reactions
                );

            return reactions;
        }

        /// <summary>
        /// Relocates eligible occupants after intentional scrapping removes their capital ship.
        /// </summary>
        /// <param name="results">The scrapping results to inspect.</param>
        /// <returns>Movement and follow-up destruction results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<GameObjectScrappedResult> results)
        {
            List<GameResult> reactions = new List<GameResult>();
            if (results == null)
                return reactions;

            HashSet<string> scrappedInstanceIds = results
                .Select(result => result?.ScrappedObject?.InstanceID)
                .Where(instanceId => !string.IsNullOrEmpty(instanceId))
                .ToHashSet(StringComparer.Ordinal);
            foreach (
                GameObjectScrappedResult result in results.Where(result =>
                    result?.ScrappedObject is CapitalShip
                )
            )
            {
                RelocateRemovedCapitalShipOccupants(
                    (CapitalShip)result.ScrappedObject,
                    result.Context,
                    location: null,
                    scrappedInstanceIds,
                    recoverStarfighters: false,
                    resolveOfficerRecoveryEncounters: false,
                    officerRecoveryGroupIDs: null,
                    immediateOfficerRecoveryGroups: null,
                    results: reactions
                );
            }

            return reactions;
        }

        /// <summary>
        /// Recovers surviving occupants retained by a removed capital ship.
        /// </summary>
        /// <param name="removedShip">The removed ship retaining its former children.</param>
        /// <param name="context">The reporting context for the removal.</param>
        /// <param name="location">The ship's recorded location before removal, if available.</param>
        /// <param name="removedInstanceIds">Units removed by the same result batch.</param>
        /// <param name="recoverStarfighters">Whether completed starfighters survived.</param>
        /// <param name="resolveOfficerRecoveryEncounters">Whether free officers face a recovery encounter.</param>
        /// <param name="officerRecoveryGroupIDs">Movement groups for recovering officers, keyed by origin.</param>
        /// <param name="immediateOfficerRecoveryGroups">The officers recovering locally, grouped by planet.</param>
        /// <param name="results">The collection receiving recovery facts.</param>
        private void RelocateRemovedCapitalShipOccupants(
            CapitalShip removedShip,
            IGameEntity context,
            Planet location,
            ISet<string> removedInstanceIds,
            bool recoverStarfighters,
            bool resolveOfficerRecoveryEncounters,
            IDictionary<Planet, string> officerRecoveryGroupIDs,
            IDictionary<Planet, List<IMovable>> immediateOfficerRecoveryGroups,
            ICollection<GameResult> results
        )
        {
            Fleet previousFleet =
                removedShip.GetParent() as Fleet ?? removedShip.GetLastParent() as Fleet;
            Fleet liveFleet = string.IsNullOrEmpty(previousFleet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Fleet>(
                    previousFleet.InstanceID,
                    includeDisabled: true
                );
            Planet origin =
                location
                ?? context as Planet
                ?? liveFleet?.GetParentOfType<Planet>()
                ?? previousFleet?.GetLastParent() as Planet;
            IEnumerable<IMovable> occupants = removedShip
                .GetChildren<Officer>(includeDisabled: true)
                .Where(officer => !officer.IsKilled)
                .Cast<IMovable>();
            if (recoverStarfighters)
            {
                occupants = occupants.Concat(
                    removedShip
                        .GetChildren<Starfighter>(includeDisabled: true)
                        .Where(fighter =>
                            fighter.ManufacturingStatus == ManufacturingStatus.Complete
                        )
                );
            }

            foreach (
                IMovable occupant in occupants
                    .Where(occupant =>
                        occupant != null
                        && !(removedInstanceIds?.Contains(occupant.InstanceID) ?? false)
                    )
                    .OrderBy(occupant =>
                        occupant is Starfighter fighter && fighter.GetOperationalHyperdrive() <= 0
                            ? 0
                            : 1
                    )
                    .ToList()
            )
            {
                // Inbound officers are already parented to the ship before they board.
                bool resolveEncounter =
                    resolveOfficerRecoveryEncounters
                    && occupant is Officer { IsCaptured: false, IsRetired: false, Movement: null };
                RemovedOccupantRelocationKind relocation = RelocateRemovedCapitalShipOccupant(
                    occupant,
                    liveFleet,
                    origin,
                    results,
                    officerRecoveryGroupIDs,
                    resolveEncounter
                );
                if (resolveEncounter && relocation == RemovedOccupantRelocationKind.Immediate)
                {
                    if (
                        !immediateOfficerRecoveryGroups.TryGetValue(
                            origin,
                            out List<IMovable> group
                        )
                    )
                    {
                        group = new List<IMovable>();
                        immediateOfficerRecoveryGroups.Add(origin, group);
                    }
                    group.Add(occupant);
                }
            }
        }

        /// <summary>
        /// Moves one removed-ship occupant to the nearest safe container.
        /// </summary>
        /// <param name="occupant">The surviving occupant.</param>
        /// <param name="fleet">The former fleet when it remains active.</param>
        /// <param name="origin">The planet where removal occurred.</param>
        /// <param name="results">The collection receiving recovery facts.</param>
        /// <param name="officerRecoveryGroupIDs">Movement groups for recovering officers, keyed by origin.</param>
        /// <param name="resolveEncounterOnArrival">Whether personnel resolve an encounter after travel.</param>
        /// <returns>The resulting relocation kind.</returns>
        private RemovedOccupantRelocationKind RelocateRemovedCapitalShipOccupant(
            IMovable occupant,
            Fleet fleet,
            Planet origin,
            ICollection<GameResult> results,
            IDictionary<Planet, string> officerRecoveryGroupIDs,
            bool resolveEncounterOnArrival = false
        )
        {
            if (origin == null)
                return RemovedOccupantRelocationKind.None;

            ContainerNode destination = FindFleetRecoveryCarrier(occupant, fleet);
            if (destination == null && occupant is Starfighter { Hyperdrive: <= 0 })
            {
                FreeFleetRecoveryCapacity(fleet, origin, results);
                destination = FindFleetRecoveryCarrier(occupant, fleet);
            }

            destination ??= _queries
                .FindSafeRelocationDestinations(occupant, origin, allowOriginPlanet: true)
                .FirstOrDefault();
            if (destination == null)
            {
                ResolveStrandedOccupant(occupant, origin, results);
                return RemovedOccupantRelocationKind.None;
            }

            RestoreOccupant((ISceneNode)occupant, destination);
            Planet destinationPlanet = MovementQueries.RequireDestinationPlanet(destination);
            bool remainsWithFleet =
                destination is CapitalShip && destination.GetParentOfType<Fleet>() == fleet;
            if (!remainsWithFleet && destinationPlanet != origin)
            {
                string movementGroupID = resolveEncounterOnArrival
                    ? GetOrCreateRecoveryGroupID(origin, officerRecoveryGroupIDs)
                    : null;
                _commands.StartTransit(
                    occupant,
                    origin,
                    destination,
                    results,
                    movementGroupID,
                    resolveEncounterOnArrival
                );
                return RemovedOccupantRelocationKind.Transit;
            }

            return RemovedOccupantRelocationKind.Immediate;
        }

        /// <summary>
        /// Returns the shared recovery movement group for one destruction origin.
        /// </summary>
        /// <param name="origin">The planet where the officers became stranded.</param>
        /// <param name="officerRecoveryGroupIDs">The movement groups created for this result batch.</param>
        /// <returns>The existing or newly created movement group identifier.</returns>
        private string GetOrCreateRecoveryGroupID(
            Planet origin,
            IDictionary<Planet, string> officerRecoveryGroupIDs
        )
        {
            if (!officerRecoveryGroupIDs.TryGetValue(origin, out string groupID))
            {
                groupID = _game.GenerateRuntimeIdentifier();
                officerRecoveryGroupIDs.Add(origin, groupID);
            }
            return groupID;
        }

        private enum RemovedOccupantRelocationKind
        {
            None,
            Immediate,
            Transit,
        }

        /// <summary>
        /// Settles a stranded officer locally when no relocation destination exists.
        /// </summary>
        /// <param name="occupant">The stranded occupant.</param>
        /// <param name="origin">The removal planet.</param>
        /// <param name="results">The collection receiving custody changes.</param>
        private void ResolveStrandedOccupant(
            IMovable occupant,
            Planet origin,
            ICollection<GameResult> results
        )
        {
            if (occupant is not Officer officer)
                return;

            officer.Movement = null;
            string captorInstanceId = origin.GetOwnerInstanceID();
            if (captorInstanceId == officer.GetOwnerInstanceID())
            {
                if (officer.IsCaptured)
                    results.Add(
                        CaptiveStateTransition.Release(
                            officer,
                            origin,
                            _game.CurrentTick,
                            officer.CaptorInstanceID
                        )
                    );
            }
            else if (
                !officer.IsRetired
                && officer.TryCapture(
                    captorInstanceId,
                    _game.Config?.Captive?.EscapeAttemptInterval,
                    _game.CurrentTick,
                    _game.Random
                )
            )
            {
                results.Add(
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = officer,
                        IsCaptured = true,
                        ParentAtCapture = officer.GetParent(),
                        Context = origin,
                        Tick = _game.CurrentTick,
                    }
                );
                GameLogger.Log(
                    $"{officer.GetDisplayName()} was captured when its carrier was removed at {origin.GetDisplayName()}."
                );
            }

            RestoreOccupant(officer, origin);
        }

        /// <summary>
        /// Finds a compatible surviving carrier in the removed ship's fleet.
        /// </summary>
        /// <param name="occupant">The occupant requiring recovery.</param>
        /// <param name="fleet">The surviving fleet.</param>
        /// <returns>The first compatible carrier, or null.</returns>
        private static CapitalShip FindFleetRecoveryCarrier(IMovable occupant, Fleet fleet)
        {
            return fleet
                ?.GetChildren<CapitalShip>()
                .Where(ship =>
                    ship.ManufacturingStatus == ManufacturingStatus.Complete
                    && ship.Movement == null
                )
                .OrderBy(ship => ship.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault(ship => ship.CanAcceptChild(occupant));
        }

        /// <summary>
        /// Moves a mobile fighter out of a carrier to free recovery capacity.
        /// </summary>
        /// <param name="fleet">The surviving fleet.</param>
        /// <param name="origin">The carrier-removal planet.</param>
        /// <param name="results">The collection receiving movement facts.</param>
        private void FreeFleetRecoveryCapacity(
            Fleet fleet,
            Planet origin,
            ICollection<GameResult> results
        )
        {
            if (fleet == null || origin == null)
                return;

            Starfighter mobileFighter = fleet
                .GetChildren<CapitalShip>()
                .Where(ship =>
                    ship.ManufacturingStatus == ManufacturingStatus.Complete
                    && ship.Movement == null
                )
                .OrderBy(ship => ship.InstanceID, StringComparer.Ordinal)
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .FirstOrDefault(fighter =>
                    fighter.ManufacturingStatus == ManufacturingStatus.Complete
                    && fighter.Movement == null
                    && fighter.GetOperationalHyperdrive() > 0
                    && CanVacateRecoveryCarrier(fighter, origin)
                );
            if (mobileFighter == null)
                return;

            Planet fleetDestination = mobileFighter.GetParentOfType<Planet>();
            if (
                fleetDestination != origin
                && _queries.CanUseSafeRelocationDestination(mobileFighter, fleetDestination, origin)
            )
            {
                _game.MoveNode(mobileFighter, fleetDestination);
                _commands.StartTransit(mobileFighter, origin, fleetDestination, results);
                return;
            }

            _commands.TryEvacuateToNearestFriendlyPlanet(mobileFighter, results);
        }

        /// <summary>
        /// Returns whether a mobile fighter can safely vacate its carrier.
        /// </summary>
        /// <param name="fighter">The fighter occupying recovery capacity.</param>
        /// <param name="origin">The carrier-removal planet.</param>
        /// <returns>True when the fighter has a safe destination.</returns>
        private bool CanVacateRecoveryCarrier(Starfighter fighter, Planet origin)
        {
            Planet fleetDestination = fighter.GetParentOfType<Planet>();
            return fleetDestination != origin
                    && _queries.CanUseSafeRelocationDestination(fighter, fleetDestination, origin)
                || _queries.CanEvacuateToNearestFriendlyPlanet(fighter);
        }

        /// <summary>
        /// Registers a retained child beneath a live destination.
        /// </summary>
        /// <param name="occupant">The retained scene node.</param>
        /// <param name="destination">The receiving container.</param>
        private void RestoreOccupant(ISceneNode occupant, ContainerNode destination)
        {
            _game.DetachNode(occupant);
            _game.AttachNode(occupant, destination);
        }
    }
}
