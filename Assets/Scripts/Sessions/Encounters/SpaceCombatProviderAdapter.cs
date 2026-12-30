using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using SideOutcome = Rebellion.Game.Results.SpaceCombatResult.SideOutcome;

namespace Rebellion.Modding
{
    /// <summary>
    /// Translates a single-player deployment to and from the mod contract.
    /// </summary>
    internal static class SpaceCombatProviderAdapter
    {
        /// <summary>
        /// Checks provider availability before loading any built-in tactical artwork.
        /// </summary>
        /// <param name="session">Campaign awaiting the player's battle choice.</param>
        /// <param name="roster">The current deployment.</param>
        /// <returns>A deferred launch for Take Command, or null for ordinary tactical combat.</returns>
        internal static Func<Task<SpaceCombatResult>> Select(
            GameSession session,
            TacticalCombatFactory.EncounterRoster roster
        )
        {
            if (
                !session.Encounters.HasSpaceProvider
                || session.Game.Metadata?.IsMultiplayer == true
            )
                return null;

            var commands = session.GetService<SpaceCombatCommands>();
            if (commands.ActiveTacticalCombat != null)
                return null;
            var encounter = new SpaceCombatEncounter(
                roster.Planet.InstanceID,
                roster.Attacker.OwnerID,
                roster.Defender.OwnerID,
                roster
                    .Units.Where(unit => unit.Side == CombatSide.Attacker)
                    .Select(unit => Capture(unit.Source)),
                roster
                    .Units.Where(unit => unit.Side == CombatSide.Defender)
                    .Select(unit => Capture(unit.Source))
            );
            var launch = session.Encounters.Select<SpaceCombatEncounter, SpaceCombatOutcome>(
                encounter,
                mod => mod.SpaceCombatProvider
            );
            if (launch == null)
                return null;

            return () =>
            {
                if (
                    !session.CanExecuteCommands
                    || !ReferenceEquals(commands, session.GetService<SpaceCombatCommands>())
                    || !commands.TryGetPendingTacticalRoster(out var current)
                    || !ReferenceEquals(roster.Planet, current.Planet)
                    || !roster.Units.SequenceEqual(current.Units)
                )
                    return Task.FromResult<SpaceCombatResult>(null);
                TacticalCombatSession battle = commands.BeginTacticalCombat();
                return session.Encounters.BeginAsync(
                    launch,
                    outcome =>
                    {
                        SpaceCombatResult captured = Translate(encounter, outcome);
                        SpaceCombatResult result =
                            captured == null
                                ? null
                                : session.Tick.CompleteProvidedCombat(battle, captured);
                        if (
                            result == null
                            && ReferenceEquals(commands.ActiveTacticalCombat, battle)
                        )
                            commands.CancelTacticalPreparation(battle);
                        return result;
                    }
                );
            };
        }

        /// <summary>
        /// Copies combat identity and strength without exposing live units.
        /// </summary>
        /// <param name="source">A registered ship or squadron.</param>
        /// <returns>The initial unit snapshot.</returns>
        private static SpaceCombatUnit Capture(BaseSceneNode source) =>
            source is Starfighter fighter
                ? new SpaceCombatUnit(
                    fighter.InstanceID,
                    fighter.TypeID,
                    true,
                    fighter.CurrentSquadronSize,
                    (fighter.GetParent() as CapitalShip)?.InstanceID
                )
                : new SpaceCombatUnit(
                    source.InstanceID,
                    source.TypeID,
                    false,
                    ((CapitalShip)source).CurrentHullStrength,
                    null
                );

        /// <summary>
        /// Requires a complete, non-duplicated account of both sides and derives victory from survivors.
        /// </summary>
        /// <param name="encounter">The offered deployment.</param>
        /// <param name="outcome">The provider report.</param>
        /// <returns>A detached capture for the tactical result binder, or null for invalid data.</returns>
        private static SpaceCombatResult Translate(
            SpaceCombatEncounter encounter,
            SpaceCombatOutcome outcome
        )
        {
            if (
                outcome == null
                || outcome.Units.Count != encounter.Attackers.Count + encounter.Defenders.Count
            )
                return null;
            Dictionary<string, SpaceCombatUnitOutcome> states = new(StringComparer.Ordinal);
            foreach (var state in outcome.Units)
                if (
                    string.IsNullOrEmpty(state?.InstanceID)
                    || !states.TryAdd(state.InstanceID, state)
                )
                    return null;
            SpaceCombatResult result = new();
            foreach (var unit in encounter.Attackers.Concat(encounter.Defenders))
            {
                if (
                    !states.TryGetValue(unit.InstanceID, out var state)
                    || state.RemainingStrength < 0
                    || state.RemainingStrength > unit.Strength
                    || state.RemainingStrength == 0 && (state.Withdrawn || state.CarrierID != null)
                )
                    return null;
                if (state.Withdrawn)
                    result.WithdrawnUnitInstanceIDs.Add(unit.InstanceID);
                if (!unit.IsFighter)
                {
                    if (state.CarrierID != null)
                        return null;
                    result.ShipDamage.Add(
                        new ShipDamageResult
                        {
                            ShipInstanceID = unit.InstanceID,
                            HullAfter = state.RemainingStrength,
                        }
                    );
                    continue;
                }
                if (
                    state.CarrierID != null
                    && (
                        !states.TryGetValue(state.CarrierID, out var host)
                        || host.RemainingStrength == 0
                        || host.Withdrawn != state.Withdrawn
                    )
                )
                    return null;
                result.FighterLosses.Add(
                    new FighterLossResult
                    {
                        FighterInstanceID = unit.InstanceID,
                        SquadsAfter = state.RemainingStrength,
                    }
                );
                result.FighterRecovery.Add(
                    new FighterRecoveryResult
                    {
                        FighterInstanceID = unit.InstanceID,
                        CarrierInstanceID = state.CarrierID,
                        DepartedIndependently = state.Withdrawn && state.CarrierID == null,
                    }
                );
            }
            result.AttackerOutcome = GetOutcome(encounter.Attackers, states);
            result.DefenderOutcome = GetOutcome(encounter.Defenders, states);
            result.Winner = result.RemainingSide switch
            {
                CombatSide.Attacker => SpaceCombatResult.BattleOutcome.Attacker,
                CombatSide.Defender => SpaceCombatResult.BattleOutcome.Defender,
                _ => SpaceCombatResult.BattleOutcome.Draw,
            };
            return result;
        }

        /// <summary>
        /// Classifies a side from its surviving and withdrawn units.
        /// </summary>
        /// <param name="units">The original side.</param>
        /// <param name="states">Validated unit outcomes.</param>
        /// <returns>The side's final presence in orbit.</returns>
        private static SideOutcome GetOutcome(
            IReadOnlyList<SpaceCombatUnit> units,
            Dictionary<string, SpaceCombatUnitOutcome> states
        )
        {
            SideOutcome status = SideOutcome.Destroyed;
            foreach (var unit in units)
            {
                var state = states[unit.InstanceID];
                if (state.RemainingStrength == 0)
                    continue;
                if (!state.Withdrawn)
                    return SideOutcome.Active;
                status = SideOutcome.Withdrawn;
            }
            return status;
        }
    }
}
