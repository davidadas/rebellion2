using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Coordinates planetary-assault commands and applies their resolved outcomes.
    /// </summary>
    public class PlanetaryAssaultCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly PlanetaryControlCommands _ownership;
        private readonly PlanetaryAssaultResolver _resolver;
        private readonly PlanetaryAssaultQueries _queries;

        /// <summary>
        /// Raised after an immediate planetary-assault command produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates the planetary-assault execution commands.
        /// </summary>
        /// <param name="game">The active game state.</param>
        /// <param name="provider">The random-number provider used by assault resolution.</param>
        /// <param name="ownership">The planetary control commands used to capture planets.</param>
        /// <param name="queries">The assault eligibility rules.</param>
        public PlanetaryAssaultCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            PlanetaryControlCommands ownership,
            PlanetaryAssaultQueries queries
        )
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _ownership = ownership ?? throw new ArgumentNullException(nameof(ownership));
            _resolver = new PlanetaryAssaultResolver(game.Config.Combat.PlanetaryAssault, provider);
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        }

        /// <summary>
        /// Executes a validated planetary-assault command and publishes its results.
        /// </summary>
        /// <param name="attackingFleets">The attacking fleets.</param>
        /// <param name="targetPlanet">The assault target planet.</param>
        /// <param name="result">The completed combat result, or null when the order was rejected.</param>
        /// <returns>True when combat was resolved, regardless of the attacker's success.</returns>
        public bool TryAssaultPlanet(
            IReadOnlyList<Fleet> attackingFleets,
            Planet targetPlanet,
            out PlanetaryAssaultResult result
        ) => TryLand(attackingFleets, targetPlanet, null, out result);

        /// <summary>
        /// Executes a validated planetary-assault command and publishes its results.
        /// </summary>
        /// <param name="attackingFleets">The attacking fleets.</param>
        /// <param name="targetPlanet">The assault target planet.</param>
        /// <param name="losses">External regiment casualties, or null to simulate combat.</param>
        /// <param name="result">The completed combat result, or null when the order was rejected.</param>
        /// <returns>True when combat was resolved, regardless of the attacker's success.</returns>
        private bool TryLand(
            IReadOnlyList<Fleet> attackingFleets,
            Planet targetPlanet,
            (IReadOnlyList<string> Attackers, IReadOnlyList<string> Defenders)? losses,
            out PlanetaryAssaultResult result
        )
        {
            result = null;
            List<Fleet> requestedFleets =
                attackingFleets?.Where(fleet => fleet != null).ToList() ?? new List<Fleet>();
            if (
                !_queries.TryResolveCommand(
                    requestedFleets,
                    targetPlanet,
                    out List<Fleet> fleets,
                    out Planet liveTarget
                )
            )
                return false;

            PlanetaryAssaultResult resolved = null;
            if (losses.HasValue)
            {
                resolved = _resolver.ResolveCasualties(
                    fleets,
                    liveTarget,
                    losses.Value.Attackers,
                    losses.Value.Defenders
                );
                if (resolved == null)
                    return false;
            }
            result = ExecuteLanding(
                fleets,
                liveTarget,
                CaptureForces(fleets, liveTarget),
                resolved
            );
            List<GameResult> results = new List<GameResult> { result };
            results.AddRange(result.Events);
            if (result.OwnershipChange != null)
                results.Add(result.OwnershipChange);

            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Executes an assault and returns a detached report limited to supplied visible state.
        /// </summary>
        /// <param name="attackingFleets">The attacking fleet snapshots.</param>
        /// <param name="targetPlanet">The visible target planet snapshot.</param>
        /// <param name="perspectiveOwnerInstanceId">The faction receiving the report.</param>
        /// <param name="losses">External regiment casualties, or null to simulate combat.</param>
        /// <returns>The faction-visible report, or null when the assault cannot execute.</returns>
        internal CombatReport AssaultPlanetWithReport(
            IReadOnlyList<Fleet> attackingFleets,
            Planet targetPlanet,
            string perspectiveOwnerInstanceId,
            (IReadOnlyList<string> Attackers, IReadOnlyList<string> Defenders)? losses = null
        )
        {
            HashSet<string> visibleUnitIds = CombatReport.CaptureVisibleUnitInstanceIDs(
                (attackingFleets ?? Array.Empty<Fleet>()).Cast<ISceneNode>().Append(targetPlanet)
            );
            if (!TryLand(attackingFleets, targetPlanet, losses, out PlanetaryAssaultResult result))
                return null;
            return result?.AttackerOwnerInstanceID == perspectiveOwnerInstanceId
                ? CombatReport.CaptureVisible(result, perspectiveOwnerInstanceId, visibleUnitIds)
                : null;
        }

        /// <summary>
        /// Runs the planetary-assault pipeline against a defending planet.
        /// </summary>
        /// <param name="attackingFleets">The fleets performing the assault.</param>
        /// <param name="defendingPlanet">The planet being assaulted.</param>
        /// <returns>The assault outcome and applied game-state changes.</returns>
        internal PlanetaryAssaultResult Execute(List<Fleet> attackingFleets, Planet defendingPlanet)
        {
            if (!_queries.CanAssault(attackingFleets, defendingPlanet))
                return new PlanetaryAssaultResult
                {
                    Planet = defendingPlanet,
                    Tick = _game.CurrentTick,
                };

            PlanetaryAssaultResult result = CaptureForces(attackingFleets, defendingPlanet);
            if (!_queries.CanLand(attackingFleets, defendingPlanet, out bool blockedByShields))
            {
                result.BlockedByShields = blockedByShields;
                return result;
            }

            return ExecuteLanding(attackingFleets, defendingPlanet, result);
        }

        /// <summary>
        /// Captures the initial forces for an assault report before combat changes them.
        /// </summary>
        /// <param name="attackingFleets">The live fleets in orbit.</param>
        /// <param name="defendingPlanet">The planet under attack.</param>
        /// <returns>The pre-combat record.</returns>
        private PlanetaryAssaultResult CaptureForces(
            List<Fleet> attackingFleets,
            Planet defendingPlanet
        )
        {
            PlanetaryAssaultResult result = new PlanetaryAssaultResult
            {
                Planet = defendingPlanet,
                Tick = _game.CurrentTick,
            };
            string attackerId = attackingFleets[0].GetOwnerInstanceID();
            string defenderId = defendingPlanet.GetOwnerInstanceID();
            result.AttackingFaction = _game.GetFactionByOwnerInstanceID(attackerId);
            result.AttackingFleets.AddRange(attackingFleets);
            result.AttackerOwnerInstanceID = attackerId;
            result.DefenderOwnerInstanceID = defenderId;
            result.AttackingUnits.AddRange(CombatUnitSnapshot.CaptureFleetUnits(attackingFleets));
            result.DefendingUnits.AddRange(
                CombatUnitSnapshot.CapturePlanetUnits(defendingPlanet, defenderId)
            );

            return result;
        }

        /// <summary>
        /// Resolves an admitted landing and applies its results once for either command source.
        /// </summary>
        /// <param name="attackingFleets">The live fleets in orbit.</param>
        /// <param name="defendingPlanet">The planet under attack.</param>
        /// <param name="result">The pre-combat record.</param>
        /// <param name="supplied">Validated landing outcome, or null for normal combat.</param>
        /// <returns>The completed assault.</returns>
        private PlanetaryAssaultResult ExecuteLanding(
            List<Fleet> attackingFleets,
            Planet defendingPlanet,
            PlanetaryAssaultResult result,
            PlanetaryAssaultResult supplied = null
        )
        {
            SetAssaultCombatState(attackingFleets, defendingPlanet, true);
            try
            {
                PlanetaryAssaultResult resolvedResult =
                    supplied ?? _resolver.Resolve(attackingFleets, defendingPlanet);
                resolvedResult.Planet = result.Planet;
                resolvedResult.Tick = result.Tick;
                resolvedResult.AttackingFaction = result.AttackingFaction;
                resolvedResult.AttackingFleets = result.AttackingFleets;
                resolvedResult.AttackerOwnerInstanceID = result.AttackerOwnerInstanceID;
                resolvedResult.DefenderOwnerInstanceID = result.DefenderOwnerInstanceID;
                resolvedResult.AttackingUnits = result.AttackingUnits;
                resolvedResult.DefendingUnits = result.DefendingUnits;
                result = resolvedResult;

                ApplyResult(result, defendingPlanet, result.AttackingFaction);

                if (result.DestroyedDefenderRegiments.Count > 0 || result.LandedRegiments.Count > 0)
                {
                    result.Events.Add(
                        new PlanetGarrisonChangedResult
                        {
                            Planet = defendingPlanet,
                            Tick = _game.CurrentTick,
                        }
                    );
                }

                return result;
            }
            finally
            {
                RecordUnitOutcomes(result);
                SetAssaultCombatState(attackingFleets, defendingPlanet, false);
            }
        }

        /// <summary>
        /// Applies a resolved assault result to the scene graph.
        /// </summary>
        /// <param name="result">The resolved assault result.</param>
        /// <param name="planet">The assaulted planet.</param>
        /// <param name="attacker">The faction performing the assault.</param>
        private void ApplyResult(PlanetaryAssaultResult result, Planet planet, Faction attacker)
        {
            foreach (Regiment regiment in result.DestroyedAttackerRegiments)
                _game.DeleteNode(regiment);
            foreach (Regiment regiment in result.DestroyedDefenderRegiments)
                _game.DeleteNode(regiment);
            foreach (Building building in result.CollateralDestroyedBuildings)
                _game.DeleteNode(building);

            planet.EnergyCapacity -= result.EnergyCapacityDamage;
            planet.AllocatedEnergy -= result.AllocatedEnergyDamage;

            if (!result.Success)
                return;

            result.OwnershipChange = _ownership.ApplyPlanetTransfer(
                planet,
                attacker,
                PlanetOwnershipChangeReason.Assault
            );
            foreach (Regiment regiment in result.LandedRegiments)
                _game.MoveNode(regiment, planet);
        }

        /// <summary>
        /// Records which captured units were destroyed during the assault.
        /// </summary>
        /// <param name="result">The completed planetary-assault result.</param>
        private static void RecordUnitOutcomes(PlanetaryAssaultResult result)
        {
            CombatUnitSnapshot.RecordOutcomes(
                result.AttackingUnits,
                null,
                result.DestroyedAttackerRegiments
            );
            CombatUnitSnapshot.RecordOutcomes(
                result.DefendingUnits,
                null,
                result
                    .DestroyedDefenderRegiments.Cast<ISceneNode>()
                    .Concat(result.CollateralDestroyedBuildings)
            );
        }

        /// <summary>
        /// Sets the combat state for the attacking fleets and fleets stationed at the planet.
        /// </summary>
        /// <param name="attackers">The fleets performing the assault.</param>
        /// <param name="planet">The planet where the assault is occurring.</param>
        /// <param name="isInCombat">Whether the affected fleets are in combat.</param>
        private static void SetAssaultCombatState(
            IEnumerable<Fleet> attackers,
            Planet planet,
            bool isInCombat
        )
        {
            foreach (Fleet fleet in attackers)
                fleet.SetCombatState(isInCombat);

            foreach (Fleet fleet in planet.GetChildren<Fleet>())
                fleet.SetCombatState(isInCombat);
        }
    }
}
