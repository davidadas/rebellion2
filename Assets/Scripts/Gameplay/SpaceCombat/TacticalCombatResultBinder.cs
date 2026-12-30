using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using InvalidDataException = global::System.IO.InvalidDataException;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Validates tactical reports and binds the captured units to their campaign counterparts.
    /// </summary>
    internal sealed class TacticalCombatResultBinder
    {
        private readonly GameRoot _game;

        /// <summary>
        /// Creates the tactical combat result binder for a campaign.
        /// </summary>
        /// <param name="game">The campaign containing the combatants.</param>
        internal TacticalCombatResultBinder(GameRoot game)
        {
            _game = game;
        }

        /// <summary>
        /// Projects final tactical state into the campaign's combat result.
        /// </summary>
        /// <param name="decision">The encounter receiving the tactical result.</param>
        /// <param name="session">The session whose roster must match the captured result.</param>
        /// <param name="captured">The authoritative set of final unit states.</param>
        /// <param name="validateNetwork">Whether peer data requires network admission checks.</param>
        /// <returns>The result whose units are resolved against the campaign.</returns>
        internal SpaceCombatResult Bind(
            SpaceCombatDecision decision,
            TacticalCombatSession session,
            SpaceCombatResult captured,
            bool validateNetwork = false
        )
        {
            if (
                captured?.ShipDamage == null
                || captured.FighterLosses == null
                || captured.FighterRecovery == null
                || captured.WithdrawnUnitInstanceIDs == null
                || validateNetwork
                    && (
                        !Enum.IsDefined(typeof(SpaceCombatResult.BattleOutcome), captured.Winner)
                        || !Enum.IsDefined(
                            typeof(SpaceCombatResult.SideOutcome),
                            captured.AttackerOutcome
                        )
                        || !Enum.IsDefined(
                            typeof(SpaceCombatResult.SideOutcome),
                            captured.DefenderOutcome
                        )
                    )
            )
                throw new InvalidDataException("The tactical outcome is incomplete.");

            var ships = captured.ShipDamage.ToDictionary(
                row => row?.ShipInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var fighters = captured.FighterLosses.ToDictionary(
                row => row?.FighterInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var recovery = captured.FighterRecovery.ToDictionary(
                row => row?.FighterInstanceID ?? string.Empty,
                StringComparer.Ordinal
            );
            var withdrawn = new HashSet<string>(
                captured.WithdrawnUnitInstanceIDs,
                StringComparer.Ordinal
            );

            if (
                ships.ContainsKey(string.Empty)
                || fighters.ContainsKey(string.Empty)
                || !fighters.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(recovery.Keys)
                || ships.Count + fighters.Count != session.Units.Count
                || withdrawn.Count != captured.WithdrawnUnitInstanceIDs.Count
                || withdrawn.Any(id => string.IsNullOrEmpty(id) || session.GetUnit(id) == null)
            )
                throw new InvalidDataException(
                    "The tactical result does not cover the captured roster."
                );

            SpaceCombatResult result = new()
            {
                AttackerOwnerInstanceID = decision.AttackerOwnerInstanceID,
                DefenderOwnerInstanceID = decision.DefenderOwnerInstanceID,
                Winner = captured.Winner,
                AttackerOutcome = captured.AttackerOutcome,
                DefenderOutcome = captured.DefenderOutcome,
                IterationsCompleted = captured.IterationsCompleted,
            };
            foreach (CombatUnit unit in session.Units)
            {
                ISceneNode source = ResolveTacticalSource(unit);
                if (
                    source is CapitalShip ship
                    && ships.TryGetValue(unit.InstanceID, out var shipState)
                )
                {
                    if (
                        validateNetwork
                        && (
                            shipState.HullAfter < 0
                            || shipState.HullAfter > Math.Max(1, (int)unit.MaximumHull)
                        )
                    )
                        throw new InvalidDataException("A tactical ship outcome is invalid.");

                    ValidateComponentHealth(ship, shipState.ComponentDamage);
                    result.ShipDamage.Add(
                        new ShipDamageResult
                        {
                            Ship = ship,
                            ShipInstanceID = unit.InstanceID,
                            HullBefore = (int)unit.InitialHull,
                            HullAfter = shipState.HullAfter,
                            ComponentDamage = shipState.ComponentDamage,
                        }
                    );
                    if (withdrawn.Contains(unit.InstanceID))
                        result.WithdrawnUnits.Add(ship);
                    continue;
                }
                if (
                    source is not Starfighter fighter
                    || !fighters.TryGetValue(unit.InstanceID, out var fighterState)
                )
                    throw new InvalidDataException(
                        "A tactical outcome has no matching participant."
                    );
                if (
                    validateNetwork
                    && (
                        fighterState.SquadsAfter < 0
                        || fighterState.SquadsAfter > Math.Max(1, fighter.MaxSquadronSize)
                    )
                )
                    throw new InvalidDataException("A tactical fighter outcome is invalid.");

                CapitalShip carrier = null;
                FighterRecoveryResult fighterRecovery = recovery[unit.InstanceID];
                string carrierID = fighterRecovery.CarrierInstanceID;
                if (
                    validateNetwork
                    && fighterRecovery.DepartedIndependently
                    && (
                        !withdrawn.Contains(unit.InstanceID)
                        || fighter.GetOperationalHyperdrive() <= 0
                    )
                )
                    throw new InvalidDataException("An independent fighter departure is invalid.");
                if (carrierID != null)
                {
                    CombatUnit host = session.GetUnit(carrierID);
                    if (
                        ResolveTacticalSource(host) is not CapitalShip shipHost
                        || validateNetwork && host.Side != unit.Side
                    )
                        throw new InvalidDataException("A tactical recovery host is invalid.");
                    carrier = shipHost;
                }
                result.FighterLosses.Add(
                    new FighterLossResult
                    {
                        Fighter = fighter,
                        FighterInstanceID = unit.InstanceID,
                        SquadsBefore = unit.InitialSquadronSize,
                        SquadsAfter = fighterState.SquadsAfter,
                    }
                );
                result.FighterRecovery.Add(
                    new FighterRecoveryResult
                    {
                        Fighter = fighter,
                        Carrier = carrier,
                        FighterInstanceID = unit.InstanceID,
                        CarrierInstanceID = carrierID,
                        DepartedIndependently = fighterRecovery.DepartedIndependently,
                    }
                );
                if (withdrawn.Contains(unit.InstanceID))
                    result.WithdrawnUnits.Add(fighter);
            }
            result.WithdrawnUnitInstanceIDs.AddRange(captured.WithdrawnUnitInstanceIDs);
            return result;
        }

        /// <summary>
        /// Finds the live campaign unit represented by a detached combatant.
        /// </summary>
        /// <param name="unit">The battle participant being evaluated or updated.</param>
        /// <returns>The campaign participant.</returns>
        private ISceneNode ResolveTacticalSource(CombatUnit unit)
        {
            string sourceID = unit?.InstanceID;
            ISceneNode source = _game.GetSceneNodeByInstanceID<ISceneNode>(
                sourceID,
                includeDisabled: true
            );
            return source
                ?? throw new InvalidDataException(
                    $"Tactical source '{sourceID}' is no longer present in the campaign."
                );
        }

        /// <summary>
        /// Validates component identities and health against the installed campaign equipment.
        /// </summary>
        /// <param name="ship">The campaign ship receiving the battle result.</param>
        /// <param name="states">The component health reported at battle completion.</param>
        private static void ValidateComponentHealth(
            CapitalShip ship,
            ComponentDamageResult[] states
        )
        {
            if (states == null)
                return;

            var components = ship.GetInstalledComponents()
                .Where(component => !string.IsNullOrEmpty(component.ComponentID))
                .ToDictionary(component => component.ComponentID, StringComparer.Ordinal);
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (ComponentDamageResult state in states)
                if (
                    string.IsNullOrEmpty(state?.ComponentID)
                    || !seen.Add(state.ComponentID)
                    || !components.TryGetValue(state.ComponentID, out var component)
                    || !double.IsFinite(state.CurrentHealth)
                    || state.CurrentHealth < 0
                    || state.CurrentHealth > component.Health
                )
                    throw new InvalidDataException(
                        "A tactical component health result is invalid."
                    );
        }
    }
}
