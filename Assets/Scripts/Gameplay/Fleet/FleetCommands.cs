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
    /// Owns fleet formation and empty-fleet removal for the active game graph.
    /// </summary>
    public sealed class FleetCommands
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates fleet commands for one game.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        public FleetCommands(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Creates an empty fleet for a faction at a registered planet.
        /// </summary>
        /// <param name="destination">The destination planet or its snapshot.</param>
        /// <param name="ownerInstanceId">The owning faction identifier.</param>
        /// <returns>The attached fleet, or null when the request is invalid.</returns>
        internal Fleet CreateAtPlanet(Planet destination, string ownerInstanceId)
        {
            Planet liveDestination = ResolveLivePlanet(destination);
            if (liveDestination == null || string.IsNullOrEmpty(ownerInstanceId))
                return null;

            Faction faction = _game
                .GetFactions()
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.InstanceID, ownerInstanceId, StringComparison.Ordinal)
                );
            if (faction == null)
                return null;

            Fleet fleet = faction.CreateFleet();
            _game.AttachNode(fleet, liveDestination);
            return fleet;
        }

        /// <summary>
        /// Forms a fleet from a validated selection of registered capital ships.
        /// </summary>
        /// <param name="capitalShips">The capital ships or their snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to form the fleet.</param>
        /// <returns>The attached fleet, or null when the selection is invalid.</returns>
        internal Fleet CreateFleet(
            IReadOnlyList<CapitalShip> capitalShips,
            string ownerInstanceId
        ) => CreateFleet(capitalShips, ownerInstanceId, null);

        /// <summary>
        /// Forms a fleet and records the result after the selected ships have been reassigned.
        /// </summary>
        /// <param name="capitalShips">The capital ships or their snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to form the fleet.</param>
        /// <param name="results">The gameplay operation's result collection, when supplied.</param>
        /// <param name="transferFrom">For a change of allegiance, the original fleet whose trip the ships must finish.</param>
        /// <returns>The attached fleet, or null when the selection is invalid.</returns>
        internal Fleet CreateFleet(
            IReadOnlyList<CapitalShip> capitalShips,
            string ownerInstanceId,
            ICollection<GameResult> results,
            Fleet transferFrom = null
        )
        {
            if (
                capitalShips == null
                || capitalShips.Count == 0
                || string.IsNullOrEmpty(ownerInstanceId)
            )
                return null;

            List<CapitalShip> ships = ResolveLiveCapitalShips(
                capitalShips,
                includeDisabled: transferFrom != null
            );
            if (ships.Count != capitalShips.Count || ships.Distinct().Count() != ships.Count)
                return null;

            Planet planet = ships[0].GetParentOfType<Planet>();
            if (planet == null)
                return null;

            List<Fleet> sourceFleets = new List<Fleet>(ships.Count);
            foreach (CapitalShip ship in ships)
            {
                if (
                    !string.Equals(
                        ship.GetOwnerInstanceID(),
                        ownerInstanceId,
                        StringComparison.Ordinal
                    )
                    || ship.GetParent() is not Fleet sourceFleet
                    || !ReferenceEquals(sourceFleet.GetParentOfType<Planet>(), planet)
                    || (
                        transferFrom != null
                            ? sourceFleet != transferFrom
                                || sourceFleet.OwnerInstanceID == ownerInstanceId
                            : ship.ManufacturingStatus != ManufacturingStatus.Building
                                && ((IMovable)ship).GetTransitMovement() != null
                    )
                )
                    return null;

                sourceFleets.Add(sourceFleet);
            }

            Faction faction = _game
                .GetFactions()
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.InstanceID, ownerInstanceId, StringComparison.Ordinal)
                );
            if (faction == null)
                return null;

            Fleet fleet = faction.CreateFleet();
            fleet.Movement = transferFrom?.Movement?.CreateCopy();
            _game.AttachNode(fleet, planet);

            foreach (CapitalShip ship in ships)
            {
                if (transferFrom != null)
                    foreach (
                        Officer officer in ship.GetEmbarkedUnits<Officer>(includeDisabled: true)
                    )
                        PersonnelCommands.RelieveCommand(
                            officer,
                            _game.CurrentTick,
                            results,
                            transferFrom
                        );
                _game.MoveNode(ship, fleet);
            }

            foreach (Fleet sourceFleet in sourceFleets.Distinct())
                RemoveEmptyFleet(sourceFleet);

            results?.Add(new FleetFormedResult { Fleet = fleet, Tick = _game.CurrentTick });
            return fleet;
        }

        /// <summary>
        /// Keeps pending ships bound for the same system when their assigned fleets are removed.
        /// </summary>
        /// <param name="fleets">The fleets being removed.</param>
        /// <param name="explicitTargets">Units directly targeted for destruction.</param>
        internal void RerouteIncomingShips(
            IEnumerable<Fleet> fleets,
            ISet<ISceneNode> explicitTargets = null
        )
        {
            var arrivals = fleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>(includeDisabled: true))
                .Where(ship =>
                    !ship.IsAtAssignedContainer() && explicitTargets?.Contains(ship) != true
                )
                .GroupBy(ship => (Planet: ship.GetParentOfType<Planet>(), ship.OwnerInstanceID));

            foreach (var group in arrivals)
            {
                Fleet destination = CreateAtPlanet(group.Key.Planet, group.Key.OwnerInstanceID);
                foreach (CapitalShip ship in group)
                {
                    _game.MoveNode(ship, destination);
                    if (ship.ManufacturingStatus == ManufacturingStatus.Building)
                        ((IManufacturable)ship).RecordManufacturingDestination(destination);
                }
            }
        }

        /// <summary>
        /// Removes an attached fleet when it contains no capital ships.
        /// </summary>
        /// <param name="fleet">The fleet or fleet snapshot to remove.</param>
        /// <returns>True when an empty attached fleet was removed.</returns>
        internal bool RemoveEmptyFleet(Fleet fleet)
        {
            Fleet liveFleet = string.IsNullOrEmpty(fleet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID);
            if (
                liveFleet?.GetParent() == null
                || liveFleet.GetChildren<CapitalShip>(includeDisabled: true).Any()
            )
                return false;

            ManufacturingObserver.ResetIdleTargets(_game, liveFleet);
            _game.DetachNode(liveFleet);
            return true;
        }

        /// <summary>
        /// Resolves capital-ship snapshots to their registered game nodes.
        /// </summary>
        /// <param name="capitalShips">The capital ships to resolve.</param>
        /// <param name="includeDisabled">Whether an ownership transfer may select inactive ships.</param>
        /// <returns>The resolved ships, or an empty list when any ship is invalid.</returns>
        private List<CapitalShip> ResolveLiveCapitalShips(
            IReadOnlyList<CapitalShip> capitalShips,
            bool includeDisabled
        )
        {
            List<CapitalShip> ships = new List<CapitalShip>(capitalShips.Count);
            foreach (CapitalShip capitalShip in capitalShips)
            {
                CapitalShip liveShip = string.IsNullOrEmpty(capitalShip?.InstanceID)
                    ? null
                    : _game.GetSceneNodeByInstanceID<CapitalShip>(
                        capitalShip.InstanceID,
                        includeDisabled
                    );
                if (liveShip == null)
                    return new List<CapitalShip>();

                ships.Add(liveShip);
            }

            return ships;
        }

        /// <summary>
        /// Resolves a planet snapshot to its registered game node.
        /// </summary>
        /// <param name="planet">The planet to resolve.</param>
        /// <returns>The registered planet, or null.</returns>
        private Planet ResolveLivePlanet(Planet planet)
        {
            return string.IsNullOrEmpty(planet?.InstanceID)
                ? null
                : _game.GetSceneNodeByInstanceID<Planet>(planet.InstanceID);
        }
    }

    /// <summary>
    /// Selected ships were regrouped into a new fleet at their current planet.
    /// </summary>
    internal sealed class FleetFormedResult : GameResult
    {
        public Fleet Fleet { get; set; }
    }
}
