using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Executes scripted transfers, removals and ownership changes.
    /// </summary>
    internal sealed class ScriptedUnitActions
    {
        private readonly UnitFactory _unitFactory;
        private readonly MovementCommands _movementCommands;
        private readonly PlanetaryControlCommands _planetaryControlCommands;
        private readonly MissionParticipants _missionParticipants;
        private readonly BlockadeTransitionResolver _blockadeTransitionResolver;

        /// <summary>
        /// Binds the campaign services used by these actions.
        /// </summary>
        /// <param name="unitFactory">Creates units for placement.</param>
        /// <param name="movementCommands">Executes movement requests.</param>
        /// <param name="planetaryControlCommands">Applies changes of control.</param>
        /// <param name="missionParticipants">Reconciles mission participants after state changes.</param>
        /// <param name="blockadeTransitionResolver">Reports blockade changes after unit removal.</param>
        internal ScriptedUnitActions(
            UnitFactory unitFactory,
            MovementCommands movementCommands,
            PlanetaryControlCommands planetaryControlCommands,
            MissionParticipants missionParticipants,
            BlockadeTransitionResolver blockadeTransitionResolver
        )
        {
            _unitFactory = unitFactory;
            _movementCommands = movementCommands;
            _planetaryControlCommands = planetaryControlCommands;
            _missionParticipants = missionParticipants;
            _blockadeTransitionResolver = blockadeTransitionResolver;
        }

        /// <summary>
        /// Sends a settled off-map escort and the people in custody to the selected destination.
        /// </summary>
        /// <param name="action">The authored escort and destination.</param>
        /// <param name="context">The active event context.</param>
        internal void Execute(EscortCaptivesAction action, GameActionContext context)
        {
            (List<IMovable> units, List<ContainerNode> destinations) = Resolve(
                action,
                context,
                "EscortCaptives"
            );
            MovementCommands movement =
                _movementCommands
                ?? throw new InvalidOperationException("Movement commands are not configured.");
            List<GameResult> results = new();
            if (
                units.Count != 1
                || units[0] is not Officer officer
                || !movement.TryEscortOffMapCaptives(
                    officer,
                    destinations,
                    action.Release,
                    context.Evaluation?.SourceEventInstanceID,
                    results
                )
            )
            {
                context.StopAfterRejectedTransfer();
                return;
            }

            context.CommitEffects();
            context.Record(results);
        }

        /// <summary>
        /// Deletes every unit selected by the authored unit selectors.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(DestroyUnitsAction action, GameActionContext context)
        {
            GameRoot game = context.Game;
            if (action.Selectors.Count == 0)
                throw new InvalidOperationException("DestroyUnits requires at least one selector.");
            HashSet<ISceneNode> selected = action
                .Selectors.SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                )
                .ToHashSet();
            new FleetComposition(game).RerouteIncomingShips(
                selected.OfType<Fleet>().Where(fleet => !HasSelectedAncestor(fleet, selected)),
                selected
            );
            List<ISceneNode> destroyedRoots = selected
                .Where(unit => !HasSelectedAncestor(unit, selected))
                .ToList();
            Dictionary<Planet, bool> blockadeStates = destroyedRoots
                .Select(root => root as Planet ?? root.GetParentOfType<Planet>())
                .Where(planet => planet != null)
                .Distinct()
                .ToDictionary(
                    planet => planet,
                    planet => BlockadeQueries.IsBlockaded(game, planet)
                );
            List<(ISceneNode Unit, Planet Location)> destroyed = new();

            foreach (ISceneNode root in destroyedRoots)
            {
                ((BaseSceneNode)root).TraverseIncludingDisabled(unit =>
                {
                    if (
                        !selected.Contains(unit)
                        && (
                            unit is Officer
                            || unit is IManufacturable item
                                && item.GetParent() is CapitalShip
                                && item.CanDivertFromCarrier()
                        )
                    )
                        return;

                    destroyed.Add((unit, unit as Planet ?? unit.GetParentOfType<Planet>()));
                });
                game.DeleteNode(root);
            }

            Planet planet = !string.IsNullOrWhiteSpace(action.PlanetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(action.PlanetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(
                    action.PlanetInstanceID,
                    includeDisabled: true
                );

            List<GameResult> results = destroyed.ConvertAll<GameResult>(
                loss => new GameObjectDestroyedResult
                {
                    DestroyedObject = loss.Unit,
                    Context = planet,
                    Location = loss.Location,
                    Tick = game.CurrentTick,
                }
            );
            foreach (KeyValuePair<Planet, bool> blockadeState in blockadeStates)
            {
                Planet affectedPlanet = blockadeState.Key;
                if (
                    game.GetSceneNodeByInstanceID<Planet>(
                        affectedPlanet.InstanceID,
                        includeDisabled: true
                    ) == affectedPlanet
                )
                {
                    BlockadeChangedResult blockade = _blockadeTransitionResolver.Resolve(
                        affectedPlanet,
                        blockadeState.Value
                    );
                    if (blockade != null)
                        results.Add(blockade);
                }
            }

            context.Record(results);
        }

        /// <summary>
        /// Returns whether another selected node already contains the candidate node.
        /// </summary>
        /// <param name="unit">The unit.</param>
        /// <param name="selected">The selected.</param>
        /// <returns>True when the selected ancestor condition is met; otherwise false.</returns>
        private static bool HasSelectedAncestor(ISceneNode unit, HashSet<ISceneNode> selected)
        {
            for (ISceneNode parent = unit.GetParent(); parent != null; parent = parent.GetParent())
            {
                if (selected.Contains(parent))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves exactly one ownership domain and delegates the change to gameplay.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(ChangeOwnerAction action, GameActionContext context)
        {
            bool hasPlanets = action.Planets.Count > 0;
            bool hasUnits = action.Units.Count > 0;
            if (hasPlanets == hasUnits)
                throw new InvalidOperationException(
                    "ChangeOwner requires exactly one of Planets or Units."
                );

            Faction faction = context.Game.GetFactionByOwnerInstanceID(action.FactionInstanceID);
            List<ISceneNode> selected = (hasPlanets ? action.Planets : action.Units)
                .SelectMany(selector =>
                    GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                )
                .Distinct()
                .ToList();
            if (selected.Count == 0)
                throw new InvalidOperationException("ChangeOwner selected no objects.");
            if (hasPlanets && selected.Any(node => node is not Planet))
                throw new InvalidOperationException(
                    "ChangeOwner Planets selectors may only return planets."
                );
            if (
                hasUnits && selected.Any(node => !PlanetaryControlCommands.IsTransferableUnit(node))
            )
                throw new InvalidOperationException(
                    "ChangeOwner Units selectors may only return officers, ships, regiments, special forces, or buildings."
                );

            context.Defer(
                nameof(ChangeOwnerAction),
                _ =>
                {
                    PlanetaryControlCommands commands =
                        _planetaryControlCommands
                        ?? throw new InvalidOperationException(
                            "Ownership commands are not configured."
                        );
                    return hasPlanets
                        ? commands.TransferPlanets(faction, selected.Cast<Planet>().ToList())
                        : commands.TransferUnits(faction, selected);
                }
            );
        }

        /// <summary>
        /// Resolves the units and destinations shared by transit-based transfer actions.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="allowUnavailable">Whether a missing dynamic target can be retried.</param>
        /// <returns>The resolved value.</returns>
        private static (List<IMovable> Units, List<ContainerNode> Destinations) Resolve(
            UnitTransferAction action,
            GameActionContext context,
            string actionName,
            bool allowUnavailable = false
        )
        {
            List<IMovable> units = UnitActionTargets.ResolveUnits(
                action.UnitInstanceID,
                action.Units,
                context,
                actionName,
                includeDisabled: true
            );
            List<ContainerNode> destinations = UnitActionTargets.ResolveDestinations(
                action.DestinationInstanceID,
                action.Destination,
                context,
                actionName,
                includeOffMap: true,
                allowUnavailable: allowUnavailable
                    || units.Any(unit => unit.GetParent() is OffMapLocation)
            );
            return (units, destinations);
        }

        /// <summary>
        /// Requests immediate placement of the resolved units at the resolved destination.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(PlaceUnitsAction action, GameActionContext context)
        {
            List<ContainerNode> destinations = UnitActionTargets.ResolveDestinations(
                action.DestinationInstanceID,
                action.Destination,
                context,
                "PlaceUnits"
            );
            List<IMovable> units = UnitActionTargets.ResolveUnits(
                action.UnitInstanceID,
                action.Units,
                context,
                "PlaceUnits",
                allowSpawn: true,
                includeDisabled: true,
                unitFactory: _unitFactory
            );
            if (
                units.Any(unit =>
                    unit is ISceneNode node && node.GetParent() != null && !node.IsActive()
                )
            )
                throw new InvalidOperationException(
                    "PlaceUnits requires existing units to be active."
                );
            context.Defer(
                nameof(PlaceUnitsAction),
                _ =>
                {
                    List<GameResult> results = new();
                    (
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        )
                    ).TryPlaceUnits(units, destinations, results);
                    return results;
                }
            );
        }

        /// <summary>
        /// Requests normal transit for the resolved units to the resolved destination.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(SendUnitsAction action, GameActionContext context)
        {
            bool tracksParent = action.Destination.Any(selector => selector is SelectParent);
            bool optionalEscape =
                action.Destination.Count == 1
                && action.Destination[0] is SelectFirst escape
                && escape.Selectors.Count == 1
                && escape.Selectors[0] is SelectEscapeDestinations;
            (List<IMovable> units, List<ContainerNode> destinations) = Resolve(
                action,
                context,
                "SendUnits",
                allowUnavailable: tracksParent || optionalEscape
            );
            if (optionalEscape)
            {
                RemoveOfficerCasualties(units, context);
                if (units.Count == 0 || destinations.Count == 0)
                    return;
            }
            if (
                units.Any(unit =>
                    unit is not ISceneNode node || node.GetParent() == null || !node.IsActive()
                )
            )
                throw new InvalidOperationException(
                    "SendUnits requires active units at a valid scene location."
                );
            if (
                destinations.Any(destination => destination is OffMapLocation)
                || units.Any(unit => unit.GetParent() is OffMapLocation)
            )
            {
                SendViaOffMapLocation(units, destinations, context);
                return;
            }
            Planet scriptedDeparture = null;
            if (!string.IsNullOrWhiteSpace(action.DepartureUnitInstanceID))
            {
                scriptedDeparture = units
                    .OfType<Officer>()
                    .FirstOrDefault(officer => officer.InstanceID == action.DepartureUnitInstanceID)
                    ?.GetParentOfType<Planet>();
                if (scriptedDeparture == null || units.Any(unit => unit is not Officer))
                    throw new InvalidOperationException(
                        "SendUnits DepartureUnitInstanceID requires a selected officer at a planet and an officer-only group."
                    );
            }
            if (tracksParent || optionalEscape)
            {
                MovementCommands movement =
                    _movementCommands
                    ?? throw new InvalidOperationException("Movement commands are not configured.");
                ContainerNode destination = movement.FindAcceptedGroupDestination(
                    units,
                    destinations,
                    scriptedDeparture
                );
                if (destination == null)
                {
                    if (tracksParent)
                        context.StopAfterRejectedTransfer();
                    return;
                }
                List<GameResult> results = new();
                bool accepted = movement.TryRequestMove(
                    units,
                    new[] { destination },
                    context.Evaluation?.SourceEventInstanceID,
                    results,
                    scriptedDeparture
                );
                if (accepted)
                    context.CommitEffects();
                else if (tracksParent)
                    context.StopAfterRejectedTransfer();
                context.Record(results);
                return;
            }
            context.Defer(
                nameof(SendUnitsAction),
                sourceEventInstanceID =>
                {
                    List<GameResult> results = new List<GameResult>();
                    (
                        _movementCommands
                        ?? throw new InvalidOperationException(
                            "Movement commands are not configured."
                        )
                    ).TryRequestMove(
                        units,
                        destinations,
                        sourceEventInstanceID,
                        results,
                        scriptedDeparture
                    );
                    return results;
                }
            );
        }

        /// <summary>
        /// Excludes officers killed by prior actions before their results are dispatched.
        /// </summary>
        /// <param name="units">The proposed movement group.</param>
        /// <param name="context">The activation holding the pending casualty results.</param>
        private static void RemoveOfficerCasualties(List<IMovable> units, GameActionContext context)
        {
            HashSet<Officer> killed = context
                .Results.OfType<OfficerKilledResult>()
                .Select(result => result.TargetOfficer)
                .ToHashSet();
            units.RemoveAll(unit => unit is Officer officer && killed.Contains(officer));
        }

        /// <summary>
        /// Starts off-map travel and settles any missions departed along the way.
        /// </summary>
        /// <param name="units">The units requesting movement.</param>
        /// <param name="destinations">The authored destinations in preference order.</param>
        /// <param name="context">The active event context.</param>
        private void SendViaOffMapLocation(
            List<IMovable> units,
            List<ContainerNode> destinations,
            GameActionContext context
        )
        {
            var departedMissions = units
                .OfType<IMissionParticipant>()
                .Where(participant => participant.GetParent() is Mission)
                .GroupBy(participant => (Mission)participant.GetParent())
                .ToList();
            if (departedMissions.Count != 0 && _missionParticipants == null)
                throw new InvalidOperationException(
                    "Mission lifecycle commands are not configured."
                );

            MovementCommands movement =
                _movementCommands
                ?? throw new InvalidOperationException("Movement commands are not configured.");
            List<GameResult> results = new();
            if (
                !movement.TryRequestOffMapMove(
                    units,
                    destinations,
                    context.Evaluation?.SourceEventInstanceID,
                    results
                )
            )
            {
                context.StopAfterRejectedTransfer();
                return;
            }

            context.CommitEffects();
            foreach (var mission in departedMissions)
                _missionParticipants.ReconcileMissionDeparture(
                    mission.Key,
                    mission.ToList(),
                    results
                );
            context.Record(results);
        }

        /// <summary>
        /// Applies the authored local active state to every selected scene node.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(SetNodeStateAction action, GameActionContext context)
        {
            IEnumerable<ISceneNode> selected = action.Selectors.SelectMany(selector =>
                GameSelectorResolver.Select(
                    selector,
                    context.Game,
                    context.Random,
                    context.Evaluation
                )
            );
            ISceneNode explicitNode = string.IsNullOrWhiteSpace(action.InstanceID)
                ? null
                : context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                    action.InstanceID,
                    includeDisabled: true
                );
            if (explicitNode != null)
                selected = new[] { explicitNode }.Concat(selected);
            List<ISceneNode> nodes = selected.Distinct().ToList();
            if (nodes.Count == 0)
                throw new InvalidOperationException(
                    "SetNodeState requires a resolvable node or selector."
                );

            bool enabled = action.State == SceneNodeState.Active;
            nodes.RemoveAll(node => node.IsEnabled == enabled);
            if (!enabled && _missionParticipants != null)
            {
                List<IMissionParticipant> assigned = nodes
                    .OfType<IMissionParticipant>()
                    .Where(participant =>
                        participant.GetParent() is Mission mission && mission.GetParent() != null
                    )
                    .ToList();
                if (assigned.Count != 0)
                    context.Record(_missionParticipants.DeactivateAssignedParticipants(assigned));
            }

            foreach (ISceneNode node in nodes)
            {
                if (
                    !enabled
                    && node is IMissionParticipant
                    && node.GetParent() is Mission mission
                    && mission.GetParent() != null
                )
                    throw new InvalidOperationException(
                        $"SetNodeState cannot deactivate mission participant "
                            + $"'{node.InstanceID}' on active mission '{mission.InstanceID}'."
                    );

                context.Game.SetNodeEnabled(node, enabled);
                context.Record(
                    new SceneNodeActivationChangedResult
                    {
                        Node = node,
                        IsActive = enabled,
                        Tick = context.Game.CurrentTick,
                    }
                );
            }
            return;
        }
    }
}
