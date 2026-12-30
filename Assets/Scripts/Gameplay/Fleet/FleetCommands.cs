using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Xml;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Issues orders for a fleet using the campaign's movement and maintenance rules.
    /// </summary>
    public sealed class FleetCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly FleetComposition _composition;
        private readonly MovementCommands _movement;
        private readonly MaintenanceCommands _maintenance;

        /// <summary>
        /// Reports newly formed fleets. Movement and scrapping publish through their own services.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates fleet orders for one campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="movement">The campaign's movement and waypoint service.</param>
        /// <param name="maintenance">The campaign's unit scrapping service.</param>
        public FleetCommands(
            GameRoot game,
            MovementCommands movement,
            MaintenanceCommands maintenance
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _composition = new FleetComposition(game);
            _movement = movement ?? throw new ArgumentNullException(nameof(movement));
            _maintenance = maintenance ?? throw new ArgumentNullException(nameof(maintenance));
        }

        /// <summary>
        /// Forms a fleet from a validated selection of registered capital ships.
        /// </summary>
        /// <param name="capitalShips">The capital ships or their snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to form the fleet.</param>
        /// <param name="fleet">The attached fleet on success, otherwise null.</param>
        /// <returns>True when all selected ships formed a fleet.</returns>
        public bool TryCreateFleet(
            IReadOnlyList<CapitalShip> capitalShips,
            string ownerInstanceId,
            out Fleet fleet
        )
        {
            Action<IReadOnlyList<GameResult>> publish = ResultsProduced;
            List<GameResult> results = publish == null ? null : new List<GameResult>();
            fleet = _composition.CreateFleet(capitalShips, ownerInstanceId, results);
            if (fleet == null)
                return false;

            publish?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Renames a fleet owned by the issuing faction.
        /// </summary>
        /// <param name="fleet">The fleet or its snapshot.</param>
        /// <param name="name">The exact name to display and save.</param>
        /// <param name="ownerInstanceId">The issuing faction.</param>
        /// <returns>True if the live fleet accepted the name.</returns>
        public bool TryRenameFleet(Fleet fleet, string name, string ownerInstanceId)
        {
            Fleet live = _game.GetSceneNodeByInstanceID<Fleet>(fleet?.InstanceID);
            if (
                live == null
                || string.IsNullOrEmpty(ownerInstanceId)
                || live.GetOwnerInstanceID() != ownerInstanceId
                || string.IsNullOrEmpty(name)
                || !IsValidXmlText(name)
            )
                return false;

            live.DisplayName = name;
            return true;
        }

        /// <summary>
        /// Assigns a manual capital ship name that automatic naming will preserve.
        /// </summary>
        /// <param name="ship">The ship or its snapshot.</param>
        /// <param name="name">The exact name to display and save.</param>
        /// <param name="ownerInstanceId">The issuing faction.</param>
        /// <returns>True if the live ship accepted the name.</returns>
        public bool TryRenameCapitalShip(CapitalShip ship, string name, string ownerInstanceId)
        {
            CapitalShip live = _game.GetSceneNodeByInstanceID<CapitalShip>(ship?.InstanceID);
            if (
                live == null
                || string.IsNullOrEmpty(ownerInstanceId)
                || live.GetOwnerInstanceID() != ownerInstanceId
                || string.IsNullOrWhiteSpace(name)
                || !IsValidXmlText(name)
            )
                return false;

            live.AssignName(name);
            return true;
        }

        /// <summary>
        /// Orders a fleet to travel to a planet, replacing its queued route.
        /// </summary>
        /// <param name="fleet">The fleet to move.</param>
        /// <param name="destination">The destination planet.</param>
        /// <param name="ownerInstanceId">The faction issuing the order.</param>
        /// <returns>True if the fleet accepted the order.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryMoveFleet(Fleet fleet, Planet destination, string ownerInstanceId) =>
            _movement.TryMoveUnits(new[] { fleet }, destination, ownerInstanceId);

        /// <summary>
        /// Transfers the source fleet's ships to the destination fleet as a single order.
        /// </summary>
        /// <param name="source">The fleet contributing ships.</param>
        /// <param name="destination">The fleet receiving ships.</param>
        /// <param name="ownerInstanceId">The faction issuing the order.</param>
        /// <returns>True if the entire transfer was accepted.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryMergeFleets(Fleet source, Fleet destination, string ownerInstanceId) =>
            _movement.TryMoveUnits(new[] { source }, destination, ownerInstanceId);

        /// <summary>
        /// Scraps the fleet's present ships and reroutes incoming reinforcements.
        /// </summary>
        /// <param name="fleet">The fleet to scrap.</param>
        /// <param name="ownerInstanceId">The faction issuing the order.</param>
        /// <returns>True if the fleet had eligible ships and the order was accepted.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryScrapFleet(Fleet fleet, string ownerInstanceId) =>
            _maintenance.TryScrapUnits(new[] { fleet }, ownerInstanceId);

        /// <summary>
        /// Assigns an ordered route to a fleet and starts its first leg when stationary.
        /// </summary>
        /// <param name="fleet">The fleet receiving the route.</param>
        /// <param name="waypointPlanetIds">The planet IDs in travel order.</param>
        /// <param name="ownerInstanceId">The faction issuing the order.</param>
        /// <returns>True if the entire route was accepted.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TrySetWaypoints(
            Fleet fleet,
            IReadOnlyList<string> waypointPlanetIds,
            string ownerInstanceId
        ) => _movement.TrySetFleetWaypoints(new[] { fleet }, waypointPlanetIds, ownerInstanceId);

        /// <summary>
        /// Clears the fleet's remaining waypoints while preserving travel already in progress.
        /// </summary>
        /// <param name="fleet">The fleet whose route should be cleared.</param>
        /// <param name="ownerInstanceId">The faction issuing the order.</param>
        /// <returns>True if queued waypoints were cleared.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool TryClearWaypoints(Fleet fleet, string ownerInstanceId) =>
            _movement.TryClearFleetWaypoints(new[] { fleet }, ownerInstanceId);

        /// <summary>
        /// Checks submitted text before it can enter the XML-persisted game model.
        /// </summary>
        /// <param name="text">The non-null text to validate without changing it.</param>
        /// <returns>Whether XML character data can represent the complete text.</returns>
        internal static bool IsValidXmlText(string text)
        {
            try
            {
                XmlConvert.VerifyXmlChars(text);
                return true;
            }
            catch (XmlException)
            {
                return false;
            }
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
