using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Resolves campaign identities and the fleet requirements shared by bombardment and assault.
    /// </summary>
    internal static class FleetAttackRules
    {
        /// <summary>
        /// Resolves visible fleet and planet snapshots to the authoritative game graph.
        /// </summary>
        /// <param name="game">The campaign containing the requested units.</param>
        /// <param name="fleets">The requested attacking fleets.</param>
        /// <param name="targetPlanet">The requested target planet.</param>
        /// <param name="liveFleets">Receives the registered attacking fleets.</param>
        /// <param name="liveTarget">Receives the registered target planet.</param>
        /// <returns>True when every fleet resolves to a distinct registered fleet.</returns>
        internal static bool TryResolve(
            GameRoot game,
            IReadOnlyList<Fleet> fleets,
            Planet targetPlanet,
            out List<Fleet> liveFleets,
            out Planet liveTarget
        )
        {
            liveFleets = new List<Fleet>();
            liveTarget = string.IsNullOrEmpty(targetPlanet?.InstanceID)
                ? null
                : game.GetSceneNodeByInstanceID<Planet>(targetPlanet.InstanceID);
            if (liveTarget == null || fleets == null || fleets.Count < 1)
                return false;

            HashSet<string> fleetIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Fleet fleet in fleets)
            {
                if (string.IsNullOrEmpty(fleet?.InstanceID) || !fleetIds.Add(fleet.InstanceID))
                    return false;

                Fleet liveFleet = game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID);
                if (liveFleet == null)
                    return false;

                liveFleets.Add(liveFleet);
            }

            return true;
        }

        /// <summary>
        /// Checks the common requirements for fleets attacking a planet.
        /// </summary>
        /// <param name="fleets">The live attacking fleets.</param>
        /// <param name="planet">The live target.</param>
        /// <returns>True when the fleets share an owner and can attack from this orbit.</returns>
        internal static bool CanAttack(IReadOnlyList<Fleet> fleets, Planet planet)
        {
            if (
                planet?.IsDestroyed != false
                || fleets?.Any() != true
                || fleets.Any(fleet => fleet == null)
            )
                return false;

            string ownerId = fleets[0].GetOwnerInstanceID();
            return !string.IsNullOrEmpty(ownerId)
                && planet.GetOwnerInstanceID() != ownerId
                && fleets.All(fleet =>
                    fleet.GetOwnerInstanceID() == ownerId
                    && fleet.Movement == null
                    && !fleet.IsInCombat
                    && fleet.GetParent() == planet
                );
        }
    }
}
