using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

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
                results.Subscribe<UnitOwnershipChangedResult>(HandleCrewTransfers),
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
        /// Disembarks officers and fighters separated from a patrol by a change of allegiance.
        /// </summary>
        /// <param name="results">Ownership changes after all selected units have transferred.</param>
        /// <returns>Prisoner releases and departures from the transferred units.</returns>
        private List<GameResult> HandleCrewTransfers(
            IReadOnlyList<UnitOwnershipChangedResult> results
        )
        {
            List<GameResult> reactions = new();
            HashSet<CapitalShip> handled = new();
            foreach (UnitOwnershipChangedResult change in results)
            {
                CapitalShip ship =
                    change.Unit as CapitalShip
                    ?? (change.Unit as Officer)?.GetParent() as CapitalShip;
                if (
                    ship == null
                    || !handled.Add(ship)
                    || ship.GetParentOfType<Planet>() is not Planet origin
                )
                    continue;

                foreach (Officer captive in ship.GetEmbarkedUnits<Officer>(includeDisabled: true))
                    if (
                        captive.IsCaptured
                        && !captive.IsKilled
                        && captive.OwnerInstanceID == ship.OwnerInstanceID
                    )
                        reactions.Add(
                            CaptiveStateTransition.Release(
                                captive,
                                origin,
                                change.Tick,
                                captive.CaptorInstanceID
                            )
                        );

                var displaced = ship.GetChildren<IMovable>(includeDisabled: true)
                    .Where(unit =>
                        MovementRules.GetMovementControlOwner(unit) != ship.OwnerInstanceID
                    )
                    .ToList();
                // A passenger cannot leave a moving carrier before it completes its leg.
                if (((IMovable)ship).GetTransitMovement() is MovementState journey)
                    foreach (IMovable unit in displaced)
                        if (unit.IsAtAssignedContainer() && unit is Officer or Starfighter)
                            unit.Movement = journey.CreateCopy();
                _commands.Recovery.DivertInboundOfficers(origin, reactions, displaced);
                foreach (IMovable unit in displaced)
                {
                    if (unit.GetParent() != ship || unit is Officer { IsKilled: true })
                        continue;
                    if (unit.Movement != null && unit is not Officer)
                    {
                        RedirectOrDestroyInboundUnit(
                            unit,
                            origin,
                            change.NewOwner,
                            change.SourceEventInstanceID,
                            reactions
                        );
                        continue;
                    }
                    // Inactive officers skipped the group diversion but still need a valid parent.
                    if (
                        unit is not Officer
                        && (unit is not Starfighter || !unit.IsAtAssignedContainer())
                    )
                        continue;
                    // The new fleet cannot provide a berth for the old faction's squadrons.
                    Fleet previousFleet = unit is Officer ? ship.GetParentOfType<Fleet>() : null;
                    RelocateDisplacedOccupant(
                        unit,
                        previousFleet,
                        origin,
                        change.SourceEventInstanceID,
                        reactions
                    );
                    if (unit is Starfighter && unit.GetParent() == ship)
                    {
                        reactions.Add(
                            CreateInboundLoss(
                                unit,
                                origin,
                                sourceEventInstanceID: change.SourceEventInstanceID
                            )
                        );
                        _game.DeleteNode(unit);
                    }
                }
            }
            return reactions;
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
        /// Diverts inbound headquarters after loss of control and personnel after surface destruction.
        /// </summary>
        /// <param name="results">The control changes or bombardments.</param>
        /// <returns>Movement, custody and destruction results for displaced units.</returns>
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

                if (planet.IsDestroyed)
                    _commands.Recovery.DivertInboundOfficers(planet, reactions);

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
                Starfighter or Regiment => _queries.Destinations.FindInboundDiversion(unit, planet),
                _ => _queries.FindSafeRelocationDestinations(unit, planet).FirstOrDefault(),
            };
            if (
                destination != null
                && (destination is Planet || destination.GetParentOfType<Planet>() != null)
            )
            {
                _commands.RedirectMovement(unit, destination, reactions);
                return;
            }

            GameObjectDestroyedResult destroyed = CreateInboundLoss(
                unit,
                planet,
                cause,
                sourceEventInstanceID
            );
            _game.DeleteNode(unit);
            reactions.Add(destroyed);
        }

        /// <summary>
        /// Records a failed diversion separately from losses sustained in battle.
        /// </summary>
        /// <param name="unit">The unit with no safe destination.</param>
        /// <param name="planet">The planet where the destination was lost.</param>
        /// <param name="cause">The entity that interrupted the journey, if known.</param>
        /// <param name="sourceEventInstanceID">The interrupting event when the journey has none.</param>
        /// <returns>The unit's loss for the result bus.</returns>
        private GameObjectDestroyedResult CreateInboundLoss(
            IMovable unit,
            Planet planet,
            IGameEntity cause = null,
            string sourceEventInstanceID = null
        )
        {
            string journeyEvent = unit.Movement?.SourceEventInstanceID;
            return new GameObjectDestroyedResult
            {
                DestroyedObject = unit,
                DestroyedBy = cause,
                Context = planet,
                SourceEventInstanceID = string.IsNullOrWhiteSpace(journeyEvent)
                    ? sourceEventInstanceID
                    : journeyEvent,
                Tick = _game.CurrentTick,
                Reason = UnitDestructionReason.Direct,
            };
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
            Dictionary<Officer, Planet> recoveries = new();
            Dictionary<Fleet, Planet> withdrawals = new();
            foreach (GameObjectDestroyedResult result in results)
            {
                if (result?.DestroyedObject is not CapitalShip ship)
                    continue;

                RelocateRemovedCapitalShipOccupants(
                    ship,
                    result.Location ?? result.Context,
                    destroyedInstanceIds,
                    result,
                    reactions,
                    recoveries,
                    withdrawals
                );
            }

            if (recoveries.Count > 0)
                RecoverShipSurvivors(recoveries, reactions);

            // Recover the whole group before calculating its shared arrival time.
            foreach ((Fleet fleet, Planet origin) in withdrawals)
                _commands.Transit.RetargetInTransitJoiners(
                    fleet,
                    origin,
                    fleet.GetParentOfType<Planet>()
                );

            return reactions;
        }

        /// <summary>
        /// Routes survivors by faction and wreck, sharing the wider search when local pickup fails.
        /// </summary>
        /// <param name="recoveries">Officers still awaiting recovery and their wreck locations.</param>
        /// <param name="results">The collection receiving recovery and custody changes.</param>
        private void RecoverShipSurvivors(
            Dictionary<Officer, Planet> recoveries,
            ICollection<GameResult> results
        )
        {
            var planets = new Lazy<List<Planet>>(_game.GetSceneNodesByType<Planet>);
            foreach (
                var wreck in recoveries.GroupBy(
                    entry => (Origin: entry.Value, entry.Key.OwnerInstanceID),
                    entry => entry.Key
                )
            )
            {
                Planet origin = wreck.Key.Origin;
                ContainerNode destination =
                    MovementDestinations.FindRecoveryShip(origin, wreck.Key.OwnerInstanceID)
                    ?? _queries.Destinations.FindRemoteOfficerRecovery(
                        wreck.Key.OwnerInstanceID,
                        origin,
                        planets.Value
                    );
                if (destination == null)
                {
                    _commands.Recovery.SettleStrandedOfficers(
                        wreck.ToList(),
                        origin,
                        results,
                        applyInjury: true,
                        planets: planets.Value
                    );
                    continue;
                }

                _commands.Recovery.RecoverOfficers(
                    wreck.ToList(),
                    origin,
                    destination,
                    MovementRules.RequireDestinationPlanet(destination) != origin,
                    results
                );
            }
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
                    scrappedInstanceIds,
                    result,
                    reactions
                );
            }

            return reactions;
        }

        /// <summary>
        /// Recovers surviving occupants retained by a removed capital ship.
        /// </summary>
        /// <param name="removedShip">The removed ship retaining its former children.</param>
        /// <param name="context">The recorded location or reporting context for the removal.</param>
        /// <param name="removedInstanceIds">Units removed by the same result batch.</param>
        /// <param name="removal">The destruction or scrapping result.</param>
        /// <param name="results">The collection receiving recovery facts.</param>
        /// <param name="recoveries">The parties forming at wrecks, or null when scrapping.</param>
        /// <param name="withdrawals">Withdrawing fleets that received inbound units and their departure planets.</param>
        private void RelocateRemovedCapitalShipOccupants(
            CapitalShip removedShip,
            IGameEntity context,
            ISet<string> removedInstanceIds,
            GameResult removal,
            ICollection<GameResult> results,
            IDictionary<Officer, Planet> recoveries = null,
            IDictionary<Fleet, Planet> withdrawals = null
        )
        {
            var destruction = removal as GameObjectDestroyedResult;
            Fleet previousFleet =
                removedShip.GetParent() as Fleet ?? removedShip.GetLastParent() as Fleet;
            Fleet liveFleet = string.IsNullOrEmpty(previousFleet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Fleet>(
                    previousFleet.InstanceID,
                    includeDisabled: true
                );
            Planet origin =
                context as Planet
                ?? liveFleet?.GetParentOfType<Planet>()
                ?? previousFleet?.GetLastParent() as Planet;
            List<IMovable> survivors = removedShip
                .GetChildren<IMovable>(includeDisabled: true)
                .Where(occupant => !removedInstanceIds.Contains(occupant.InstanceID))
                .Where(occupant =>
                    occupant switch
                    {
                        Officer officer => !officer.IsKilled,
                        Starfighter when destruction?.Reason == UnitDestructionReason.Combat =>
                            true,
                        IManufacturable unit => !unit.IsAtAssignedContainer(),
                        _ => false,
                    }
                )
                .OrderBy(occupant =>
                    occupant is Starfighter fighter && fighter.GetOperationalHyperdrive() <= 0
                        ? 0
                        : 1
                )
                .ToList();

            if (origin != null && survivors.Any(unit => unit is Officer { Movement: not null }))
                _commands.Recovery.DivertInboundOfficers(origin, results, survivors, liveFleet);

            foreach (IMovable occupant in survivors)
            {
                if (occupant.GetParent() != removedShip)
                    continue;

                if (
                    origin != null
                    && destruction != null
                    && occupant is Officer { Movement: null, IsRetired: false } officer
                    && officer.IsActive()
                )
                {
                    if (recoveries.ContainsKey(officer))
                        continue;
                    _commands.Recovery.ResolveOfficerShipLoss(
                        officer,
                        origin,
                        destruction.Reason,
                        results
                    );
                    // Survivors leave their fleet at the wreck, even if it later picks them up.
                    _commands.Transit.ResignRelocatedOfficer(officer, previousFleet, results);
                    if (officer.IsKilled || origin.OwnerInstanceID == officer.OwnerInstanceID)
                        _commands.Recovery.RestoreOccupant(officer, origin);
                    else
                        recoveries.Add(officer, origin);
                    continue;
                }

                if (occupant is SpecialForces team && !team.CanDivertFromCarrier())
                {
                    GameObjectDestroyedResult loss = CreateInboundLoss(
                        team,
                        origin,
                        destruction?.DestroyedBy,
                        removal.SourceEventInstanceID
                    );
                    loss.Reason = destruction?.Reason ?? UnitDestructionReason.Direct;
                    results.Add(loss);
                    continue;
                }

                RelocateDisplacedOccupant(
                    occupant,
                    liveFleet,
                    origin,
                    removal.SourceEventInstanceID,
                    results
                );
            }

            if (
                withdrawals != null
                && liveFleet?.Movement != null
                && liveFleet.GetParentOfType<Planet>() != origin
                && survivors.Any(unit =>
                    unit.Movement != null && unit.GetParentOfType<Fleet>() == liveFleet
                )
            )
                withdrawals[liveFleet] = origin;
        }

        /// <summary>
        /// Redirects inbound passengers, fighters and other occupants outside the recovery party.
        /// </summary>
        /// <param name="occupant">The surviving occupant.</param>
        /// <param name="fleet">The former fleet when it remains active.</param>
        /// <param name="origin">The planet where the occupant lost its carrier.</param>
        /// <param name="sourceEventInstanceID">The event that displaced the occupant, if any.</param>
        /// <param name="results">The collection receiving recovery facts.</param>
        private void RelocateDisplacedOccupant(
            IMovable occupant,
            Fleet fleet,
            Planet origin,
            string sourceEventInstanceID,
            ICollection<GameResult> results
        )
        {
            if (origin == null)
                return;

            ContainerNode destination;
            if (occupant is Starfighter or Regiment && !occupant.IsAtAssignedContainer())
            {
                destination = _queries.Destinations.FindInboundDiversion(occupant, origin, fleet);
            }
            else
            {
                destination = MovementDestinations.FindFleetRecoveryCarrier(occupant, fleet);
                if (destination == null && occupant is Starfighter { Hyperdrive: <= 0 })
                {
                    FreeFleetRecoveryCapacity(fleet, origin, results);
                    destination = MovementDestinations.FindFleetRecoveryCarrier(occupant, fleet);
                }

                destination ??= _queries
                    .FindSafeRelocationDestinations(occupant, origin, allowOriginPlanet: true)
                    .FirstOrDefault();
            }
            bool remainsWithFleet =
                destination is CapitalShip && destination.GetParentOfType<Fleet>() == fleet;
            if (!remainsWithFleet && occupant is Officer passenger)
                _commands.Transit.ResignRelocatedOfficer(passenger, fleet, results);

            if (destination == null)
            {
                if (occupant is Officer officer)
                    _commands.Recovery.SettleStrandedOfficers(
                        new[] { officer },
                        origin,
                        results,
                        applyInjury: false
                    );
                else if (occupant is IManufacturable unit && !unit.IsAtAssignedContainer())
                    results.Add(
                        CreateInboundLoss(
                            occupant,
                            origin,
                            sourceEventInstanceID: sourceEventInstanceID
                        )
                    );
                return;
            }

            _commands.Recovery.RestoreOccupant((ISceneNode)occupant, destination);
            if (
                occupant is IManufacturable
                {
                    ManufacturingStatus: ManufacturingStatus.Building
                } order
            )
            {
                order.RecordManufacturingDestination(destination);
                return;
            }

            if (!remainsWithFleet && MovementRules.RequireDestinationPlanet(destination) != origin)
                _commands.Transit.StartTransit(occupant, origin, destination, results);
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
                .GetOperationalCapitalShips()
                .OrderBy(ship => ship.InstanceID, StringComparer.Ordinal)
                .SelectMany(ship => ship.GetEmbarkedUnits<Starfighter>())
                .FirstOrDefault(fighter =>
                    fighter.GetOperationalHyperdrive() > 0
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
                _commands.Transit.StartTransit(mobileFighter, origin, fleetDestination, results);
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
    }
}
