using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Scripting;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Resolves canonical game entities targeted by presentation actions.
    /// </summary>
    internal static class DisplayActionTargets
    {
        /// <summary>
        /// Resolves the union of an explicit instance and selector results into unique registered
        /// game entities, failing when the action would mutate no valid target.
        /// </summary>
        /// <param name="targetInstanceID">The target instance id.</param>
        /// <param name="selectors">The selectors.</param>
        /// <param name="context">The context.</param>
        /// <param name="actionName">The action name.</param>
        /// <returns>The resolved targets.</returns>
        internal static List<BaseGameEntity> ResolveTargets(
            string targetInstanceID,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName
        )
        {
            IEnumerable<ISceneNode> selected = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).SelectMany(selector =>
                GameSelectorResolver.Select(
                    selector,
                    context.Game,
                    context.Random,
                    context.Evaluation
                )
            );
            if (!string.IsNullOrWhiteSpace(targetInstanceID))
            {
                ISceneNode target = context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                    targetInstanceID,
                    includeDisabled: true
                );
                if (target == null)
                    throw new InvalidOperationException(
                        $"{actionName} could not resolve target '{targetInstanceID}'."
                    );
                selected = new[] { target }.Concat(selected);
            }

            List<ISceneNode> resolved = selected
                .Where(node => node != null)
                .Select(node =>
                    context.Game.GetSceneNodeByInstanceID<ISceneNode>(
                        node.InstanceID,
                        includeDisabled: true
                    )
                )
                .Where(node => node != null)
                .Distinct()
                .ToList();
            if (resolved.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires a resolvable target or selector."
                );
            if (resolved.Any(node => node is not BaseGameEntity))
                throw new InvalidOperationException(
                    $"{actionName} selectors may return only game entities."
                );
            return resolved.Cast<BaseGameEntity>().ToList();
        }
    }
}
