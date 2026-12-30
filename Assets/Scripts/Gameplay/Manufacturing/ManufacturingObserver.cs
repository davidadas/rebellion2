using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Routes completed game changes to the corresponding manufacturing operations.
    /// </summary>
    public sealed class ManufacturingObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private readonly ManufacturingCommands _commands;
        private IDisposable[] _subscriptions;

        /// <summary>
        /// Creates the manufacturing result listener.
        /// </summary>
        /// <param name="game">The active game graph containing manufacturing queues.</param>
        /// <param name="commands">The queue operations for this game.</param>
        public ManufacturingObserver(GameRoot game, ManufacturingCommands commands)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        }

        /// <summary>
        /// Registers manufacturing-loss callbacks with the result bus.
        /// </summary>
        /// <param name="results">The bus that delivers manufacturing-loss results.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscriptions != null)
                throw new InvalidOperationException("Manufacturing observer is already connected.");
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _subscriptions = new IDisposable[]
            {
                results.Subscribe<UnitDestroyedResult>(HandleResults),
                results.Subscribe<GameObjectScrappedResult>(HandleResults),
                results.Subscribe<BlockadeChangedResult>(HandleResults),
                results.Subscribe<BombardmentCompletedResult>(HandleResults),
                results.Subscribe<PlanetaryAssaultCompletedResult>(HandleResults),
                results.Subscribe<PlanetOwnershipChangedResult>(HandleResults),
            };
        }

        /// <summary>
        /// Stops receiving manufacturing-loss results.
        /// </summary>
        public void Dispose()
        {
            foreach (IDisposable subscription in _subscriptions ?? Array.Empty<IDisposable>())
                subscription.Dispose();
        }

        /// <summary>
        /// Resets idle managers referencing a target lost through a world event or fleet removal.
        /// </summary>
        /// <param name="game">The authoritative game graph.</param>
        /// <param name="target">The affected destination.</param>
        internal static void ResetIdleTargets(GameRoot game, IGameEntity target)
        {
            if (
                target is not (Planet or Fleet or CapitalShip)
                || string.IsNullOrEmpty(target.InstanceID)
            )
                return;
            foreach (Planet producer in game.GetSceneNodesByType<Planet>())
                producer.ResetIdleManufacturingDestinations(target.InstanceID);
        }

        /// <summary>
        /// Rebuilds all manufacturing queues from persisted scene-graph items.
        /// </summary>
        internal void RebuildQueues()
        {
            List<Planet> planets = _game.GetSceneNodesByType<Planet>().ToList();
            Dictionary<Planet, Dictionary<ManufacturingType, List<IManufacturable>>> candidates =
                planets.ToDictionary(
                    planet => planet,
                    _ => new Dictionary<ManufacturingType, List<IManufacturable>>()
                );

            _game
                .GetGalaxyMap()
                .Traverse(node =>
                {
                    if (
                        node
                            is not IManufacturable
                            {
                                ManufacturingStatus: ManufacturingStatus.Building
                            } manufacturable
                        || string.IsNullOrEmpty(manufacturable.ProducerPlanetID)
                    )
                    {
                        return;
                    }

                    Planet producer = _game.GetSceneNodeByInstanceID<Planet>(
                        manufacturable.ProducerPlanetID
                    );
                    if (producer == null)
                        return;

                    ManufacturingType type = manufacturable.GetManufacturingType();
                    if (!candidates[producer].TryGetValue(type, out List<IManufacturable> lane))
                    {
                        lane = new List<IManufacturable>();
                        candidates[producer][type] = lane;
                    }

                    lane.Add(manufacturable);
                });

            foreach (Planet planet in planets)
            {
                Dictionary<ManufacturingType, List<IManufacturable>> queue =
                    planet.GetManufacturingQueue();
                queue.Clear();
                foreach (
                    KeyValuePair<ManufacturingType, List<IManufacturable>> entry in candidates[
                        planet
                    ]
                )
                {
                    queue[entry.Key] = RestoreQueueOrder(entry.Value);
                }

                if (planet.IsDestroyed)
                    ClearPlanetQueues(planet);
            }
        }

        /// <summary>
        /// Restores persisted queue order without changing the saved sequence values.
        /// </summary>
        /// <param name="candidates">The queued items discovered in the scene graph.</param>
        /// <returns>The items in manufacturing order.</returns>
        private static List<IManufacturable> RestoreQueueOrder(
            IReadOnlyList<IManufacturable> candidates
        )
        {
            return candidates.OrderBy(item => item.ManufacturingQueueSequence).ToList();
        }

        /// <summary>
        /// Restores local delivery only for idle lanes targeting a newly blockaded system.
        /// </summary>
        /// <param name="results">The blockade transitions.</param>
        /// <returns>No additional results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<BlockadeChangedResult> results)
        {
            foreach (
                BlockadeChangedResult result in results ?? Array.Empty<BlockadeChangedResult>()
            )
                if (result?.Blockaded == true)
                    ResetIdleTargets(_game, result.Planet);
            return new List<GameResult>();
        }

        /// <summary>
        /// Removes destroyed orders and cancels production that lost its facilities.
        /// </summary>
        /// <param name="results">The destruction results to inspect.</param>
        /// <returns>Idle notifications for producers that lost their last order.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<UnitDestroyedResult> results)
        {
            List<GameResult> reactions = new();
            if (results == null)
                return reactions;

            foreach (UnitDestroyedResult result in results)
            {
                ResetIdleTargets(_game, result?.DestroyedObject);
                if (
                    result?.DestroyedObject is IManufacturable
                    {
                        ManufacturingStatus: ManufacturingStatus.Building
                    } order
                )
                    _commands.RemoveDestroyedOrder(order, reactions);
            }

            foreach (
                IGrouping<Planet, UnitDestroyedResult> planetResults in results
                    .Where(result =>
                        result?.DestroyedObject is Building && result.Context is Planet
                    )
                    .GroupBy(result => (Planet)result.Context)
            )
            {
                ClearUnsupportedProduction(
                    planetResults.Key,
                    planetResults.Select(result => (Building)result.DestroyedObject)
                );
            }

            return reactions;
        }

        /// <summary>
        /// Cancels affected production lanes after production buildings are intentionally scrapped.
        /// </summary>
        /// <param name="results">The scrapping results to inspect.</param>
        /// <returns>No additional results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<GameObjectScrappedResult> results)
        {
            if (results == null)
                return new List<GameResult>();

            foreach (GameObjectScrappedResult result in results)
                ResetIdleTargets(_game, result?.ScrappedObject);

            foreach (
                IGrouping<Planet, GameObjectScrappedResult> planetResults in results
                    .Where(result => result?.ScrappedObject is Building && result.Context is Planet)
                    .GroupBy(result => (Planet)result.Context)
            )
            {
                ClearUnsupportedProduction(
                    planetResults.Key,
                    planetResults.Select(result => (Building)result.ScrappedObject)
                );
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Cancels affected production lanes after orbital bombardment destroys buildings.
        /// </summary>
        /// <param name="results">The bombardment results to inspect.</param>
        /// <returns>No additional results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<BombardmentCompletedResult> results)
        {
            if (results != null)
            {
                foreach (BombardmentCompletedResult result in results)
                {
                    if (result?.PlanetDestroyed == true)
                    {
                        ResetIdleTargets(_game, result.Planet);
                        ClearPlanetQueues(result.Planet);
                    }
                    else
                        ClearUnsupportedProduction(result?.Planet, result?.DestroyedBuildings);
                }
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Cancels affected production lanes after a planetary assault destroys buildings.
        /// </summary>
        /// <param name="results">The assault results to inspect.</param>
        /// <returns>No additional results.</returns>
        public List<GameResult> HandleResults(
            IReadOnlyList<PlanetaryAssaultCompletedResult> results
        )
        {
            if (results != null)
            {
                foreach (PlanetaryAssaultCompletedResult result in results)
                    ClearUnsupportedProduction(
                        result?.Planet,
                        result?.CollateralDestroyedBuildings
                    );
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Cancels manufacturing work that is no longer valid after planetary ownership changes.
        /// </summary>
        /// <param name="results">The completed ownership changes to inspect.</param>
        /// <returns>No additional results.</returns>
        public List<GameResult> HandleResults(IReadOnlyList<PlanetOwnershipChangedResult> results)
        {
            foreach (
                PlanetOwnershipChangedResult result in results
                    ?? Array.Empty<PlanetOwnershipChangedResult>()
            )
            {
                ResetIdleTargets(_game, result?.Planet);
                CancelOrdersAssignedToPlanet(result?.Planet, result?.NewOwner?.InstanceID);
                ClearPlanetQueues(result?.Planet);
            }

            return new List<GameResult>();
        }

        /// <summary>
        /// Cancels orders from incompatible producers that are assigned directly to a planet.
        /// </summary>
        /// <param name="destination">The planet receiving the manufactured units.</param>
        /// <param name="newOwnerInstanceId">The planet's current owner.</param>
        private void CancelOrdersAssignedToPlanet(Planet destination, string newOwnerInstanceId)
        {
            if (destination == null)
                return;

            foreach (Planet producer in _game.GetSceneNodesByType<Planet>())
            {
                string producerOwnerInstanceId = producer.GetOwnerInstanceID();
                if (
                    string.Equals(
                        producerOwnerInstanceId,
                        newOwnerInstanceId,
                        StringComparison.Ordinal
                    )
                )
                {
                    continue;
                }

                List<IManufacturable> invalidOrders = producer
                    .GetManufacturingQueue()
                    .Values.Where(items => items != null)
                    .SelectMany(items => items)
                    .Where(item =>
                        item is ISceneNode sceneNode
                        && item is not CapitalShip
                        && item is not Starfighter
                        && ReferenceEquals(sceneNode.GetParent(), destination)
                    )
                    .ToList();
                _commands.CancelManufacturing(invalidOrders, producerOwnerInstanceId);
            }
        }

        /// <summary>
        /// Clears production and saved delivery targets, including idle lanes.
        /// </summary>
        /// <param name="planet">The planet whose manufacturing lanes are cleared.</param>
        private void ClearPlanetQueues(Planet planet)
        {
            if (planet == null)
                return;

            planet.ClearManufacturingDestinations();
            foreach (ManufacturingType type in planet.GetManufacturingQueue().Keys.ToList())
                _commands.ClearQueue(planet, type);
        }

        /// <summary>
        /// Clears lanes whose final operational production facility was destroyed or scrapped.
        /// </summary>
        /// <param name="planet">The planet where production facilities were lost.</param>
        /// <param name="removedBuildings">The production facilities removed from the planet.</param>
        private void ClearUnsupportedProduction(
            Planet planet,
            IEnumerable<Building> removedBuildings
        )
        {
            if (planet == null || removedBuildings == null)
                return;

            foreach (
                ManufacturingType type in removedBuildings
                    .Where(building => building.IsAtAssignedContainer() && building.ProcessRate > 0)
                    .Select(building => building.ProductionType)
                    .Where(type => type != ManufacturingType.None)
                    .Distinct()
            )
            {
                bool hasProducer = planet
                    .GetChildren<Building>()
                    .Any(facility =>
                        facility.ProductionType == type
                        && facility.IsAtAssignedContainer()
                        && facility.ProcessRate > 0
                    );
                if (!hasProducer)
                    _commands.ClearQueue(planet, type);
            }
        }
    }
}
