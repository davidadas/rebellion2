using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Scripting;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Resolves planet targets shared by explicit planet actions.
    /// </summary>
    internal static class PlanetActionTargets
    {
        /// <summary>
        /// Resolves and validates every directly named, bound, or selected planet.
        /// </summary>
        /// <param name="planetInstanceID">The directly authored planet instance ID.</param>
        /// <param name="planetBinding">The authored planet binding reference.</param>
        /// <param name="selectors">The authored planet selectors.</param>
        /// <param name="context">The current action execution context.</param>
        /// <param name="actionName">The XML action name used in validation errors.</param>
        /// <returns>The distinct resolved planets.</returns>
        internal static List<Planet> Resolve(
            string planetInstanceID,
            string planetBinding,
            IEnumerable<GameSelector> selectors,
            GameActionContext context,
            string actionName
        )
        {
            GameRoot game = context.Game;
            IEnumerable<ISceneNode> selected = (
                selectors ?? Enumerable.Empty<GameSelector>()
            ).SelectMany(selector =>
                GameSelectorResolver.Select(selector, game, context.Random, context.Evaluation)
            );
            Planet explicitPlanet = !string.IsNullOrWhiteSpace(planetBinding)
                ? context.Evaluation?.GetBindingReference<Planet>(planetBinding)
                : game.GetSceneNodeByInstanceID<Planet>(planetInstanceID, includeDisabled: true);
            if (explicitPlanet != null)
                selected = new ISceneNode[] { explicitPlanet }.Concat(selected);
            List<ISceneNode> nodes = selected.Distinct().ToList();
            if (nodes.Count == 0)
                throw new InvalidOperationException(
                    $"{actionName} requires a planet, planet binding, or matching selector."
                );
            if (nodes.Any(node => node is not Planet))
                throw new InvalidOperationException(
                    $"{actionName} selectors may return only planets."
                );
            return nodes.Cast<Planet>().ToList();
        }
    }
}
