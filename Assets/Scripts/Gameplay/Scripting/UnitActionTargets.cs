using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Resolves canonical movable units and valid destination containers.
    /// </summary>
    internal static class UnitActionTargets
    {
        /// <summary>
        /// Resolves explicit and selected movable units for an action.
        /// </summary>
        /// <param name="unitInstanceID">The unit instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="allowSpawn">Whether allow spawn.</param>
        /// <param name="includeDisabled">Whether include disabled.</param>
        /// <param name="unitFactory">The content templates used when spawning is permitted.</param>
        /// <returns>The resolved units.</returns>
        internal static List<IMovable> ResolveUnits(
            string unitInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName,
            bool allowSpawn = false,
            bool includeDisabled = false,
            UnitFactory unitFactory = null
        )
        {
            GameRoot game = context.Game;
            List<GameSelector> sources = (selectors ?? Enumerable.Empty<GameSelector>()).ToList();
            List<ISceneNode> spawned = sources
                .OfType<SpawnUnits>()
                .SelectMany(source =>
                    allowSpawn
                        ? Spawn(source, context, unitFactory)
                        : throw new InvalidOperationException(
                            $"{actionName} cannot use SpawnUnits as a unit source."
                        )
                )
                .ToList();
            IEnumerable<ISceneNode> selected = sources
                .Where(source => source is not SpawnUnits)
                .SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                );
            if (!string.IsNullOrWhiteSpace(unitInstanceID))
            {
                ISceneNode direct = includeDisabled
                    ? game.GetSceneNodeByInstanceID<ISceneNode>(
                        unitInstanceID,
                        includeDisabled: true
                    )
                    : game.GetSceneNodeByInstanceID<ISceneNode>(unitInstanceID);
                if (direct == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve unit '{unitInstanceID}'."
                    );
                selected = new[] { direct }.Concat(selected);
            }

            List<ISceneNode> resolved = selected
                .Where(node => node != null)
                .Select(node =>
                    includeDisabled
                        ? game.GetSceneNodeByInstanceID<ISceneNode>(
                            node.InstanceID,
                            includeDisabled: true
                        )
                        : game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID)
                )
                .Where(node => node != null)
                .GroupBy(node => node.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .Concat(spawned)
                .ToList();
            if (resolved.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires at least one resolvable unit."
                );
            if (resolved.Any(unit => unit is not IMovable))
                throw new InvalidOperationException(
                    $"{actionName} unit selectors may return only movable units."
                );
            return resolved.Cast<IMovable>().ToList();
        }

        /// <summary>
        /// Resolves explicit and selected destination containers for an action.
        /// </summary>
        /// <param name="destinationInstanceID">The destination instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <param name="includeOffMap">Whether off-map destinations can be selected.</param>
        /// <param name="allowUnavailable">Whether an empty runtime selection is allowed.</param>
        /// <returns>The resolved destinations.</returns>
        internal static List<ContainerNode> ResolveDestinations(
            string destinationInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName,
            bool includeOffMap = false,
            bool allowUnavailable = false
        )
        {
            GameRoot game = context.Game;
            List<GameSelector> destinationSelectors = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).ToList();
            bool selectFirstAccepted =
                destinationSelectors.Count == 1 && destinationSelectors[0] is SelectFirst;
            IEnumerable<ISceneNode> selected = selectFirstAccepted
                ? GameSelectorResolver.SelectCandidates(
                    ((SelectFirst)destinationSelectors[0]),
                    game,
                    context.Random,
                    context.Evaluation
                )
                : destinationSelectors.SelectMany(selector =>
                    GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
                );
            if (!string.IsNullOrWhiteSpace(destinationInstanceID))
            {
                ISceneNode direct = game.GetSceneNodeByInstanceID<ISceneNode>(
                    destinationInstanceID
                );
                if (direct == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve destination '{destinationInstanceID}'."
                    );
                selected = new[] { direct }.Concat(selected);
            }

            List<ContainerNode> destinations = selected
                .Where(node => node != null)
                .Select(node => game.GetSceneNodeByInstanceID<ISceneNode>(node.InstanceID))
                .OfType<ContainerNode>()
                .Where(node => node.GetParent() != null || includeOffMap && node is OffMapLocation)
                .GroupBy(node => node.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();
            if (
                destinations.Count == 0 && !allowUnavailable
                || !selectFirstAccepted && destinations.Count > 1
            )
                throw new InvalidOperationException(
                    $"{actionName} requires exactly one destination or an explicit SelectFirst; resolved {destinations.Count}."
                );
            return destinations;
        }

        /// <summary>
        /// Creates detached runtime units for immediate placement.
        /// </summary>
        /// <param name="action">The authored unit source.</param>
        /// <param name="context">The context.</param>
        /// <param name="unitFactory">The content templates supplying new units.</param>
        /// <returns>The result of spawn.</returns>
        private static IEnumerable<ISceneNode> Spawn(
            SpawnUnits action,
            GameActionContext context,
            UnitFactory unitFactory
        )
        {
            if (unitFactory == null)
                throw new InvalidOperationException(
                    "SpawnUnits requires the active content unit factory."
                );
            if (string.IsNullOrWhiteSpace(action.TypeID) || action.Count < 1)
                throw new InvalidOperationException(
                    "SpawnUnits requires a TypeID and a positive Count."
                );
            context.Game.GetFactionByOwnerInstanceID(action.OwnerFactionInstanceID);

            for (int index = 0; index < action.Count; index++)
            {
                ISceneNode unit = unitFactory.Create(action.TypeID, action.OwnerFactionInstanceID);
                unit.InstanceID = context.Game.GenerateRuntimeIdentifier();
                yield return unit;
            }
        }
    }
}
