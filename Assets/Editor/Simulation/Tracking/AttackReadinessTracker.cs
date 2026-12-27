using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI;
using Rebellion.AI.Demands;
using Rebellion.AI.Phases;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Random;

public static partial class HeadlessSimulationRunner
{
    private sealed class AttackReadinessTracker
    {
        private const int _readinessSampleIntervalInAITurns = 25;
        private readonly Dictionary<string, AttackReadinessFactionCounters> _counters = new(
            StringComparer.Ordinal
        );

        /// <summary>
        /// Records failed readiness gates for attack fleets waiting to launch.
        /// </summary>
        /// <param name="game">The game state to inspect.</param>
        /// <param name="movement">The session service used to project passenger transfers.</param>
        /// <remarks>
        /// Readiness blockers persist across construction and travel, so sampling every 25th AI
        /// turn captures their duration without scanning every planet and fleet on every turn.
        /// </remarks>
        public void RecordTick(GameRoot game, MovementCommands movement)
        {
            if (
                game?.Config?.AI == null
                || game.Config.AI.TickInterval <= 0
                || game.CurrentTick
                    % (game.Config.AI.TickInterval * _readinessSampleIntervalInAITurns)
                    != 0
            )
                return;

            foreach (Faction faction in game.GetFactions())
            {
                List<Fleet> buildingAttackFleets = game.GetSceneNodesByOwnerInstanceID<Fleet>(
                        faction.InstanceID
                    )
                    .Where(fleet =>
                        fleet.Movement == null
                        && fleet.Order?.OrderType == FleetOrderType.Attack
                        && fleet.Order.Status == FleetOrderStatus.Building
                    )
                    .ToList();
                if (buildingAttackFleets.Count == 0)
                    continue;

                GalaxyMap factionView = new FogOfWarQueries(game).BuildFactionView(faction);
                AIAssessment assessment = new AIAssessment(game, faction, factionView);
                AIStrategicPlan strategicPlan = new AIStrategicPlan(game, assessment);
                AITurnContext context = new AITurnContext(
                    game,
                    faction,
                    null,
                    movement,
                    null,
                    null,
                    null,
                    new SystemRandomProvider(0),
                    assessment,
                    strategicPlan,
                    factionView
                );
                new AIDemandGenerationPhase().Execute(context);
                AttackReadinessFactionCounters counters = GetCounters(faction.InstanceID);

                foreach (Fleet fleet in buildingAttackFleets)
                {
                    counters.Record(GetBlockers(context, fleet));
                }
            }
        }

        /// <summary>
        /// Builds the readiness summary for one faction.
        /// </summary>
        /// <param name="factionId">The faction instance identifier.</param>
        /// <returns>The faction's attack-readiness summary.</returns>
        public AttackReadinessSimulationSummary BuildSummary(string factionId)
        {
            return GetCounters(factionId).BuildSummary();
        }

        /// <summary>
        /// Gets or creates attack-readiness counters for one faction.
        /// </summary>
        /// <param name="factionId">The faction instance identifier.</param>
        /// <returns>The faction readiness counters.</returns>
        private AttackReadinessFactionCounters GetCounters(string factionId)
        {
            string key = factionId ?? string.Empty;
            if (!_counters.TryGetValue(key, out AttackReadinessFactionCounters counters))
            {
                counters = new AttackReadinessFactionCounters();
                _counters[key] = counters;
            }

            return counters;
        }

        /// <summary>
        /// Gets the readiness gates currently blocking an attack fleet.
        /// </summary>
        /// <param name="context">The faction turn with its attack demands.</param>
        /// <param name="fleet">The fleet waiting for launch.</param>
        /// <returns>The failed departure checks for the attack.</returns>
        private static List<string> GetBlockers(AITurnContext context, Fleet fleet)
        {
            List<string> blockers = new();
            string targetId = fleet.Order?.TargetPlanetId;
            Planet target = string.IsNullOrWhiteSpace(targetId)
                ? null
                : context.Assessment.GetKnownPlanet(targetId);
            AIAttackDemand demand = context.GetAttackDemand(target, fleet);
            if (demand == null)
            {
                blockers.Add("MissingTarget");
                return blockers;
            }

            (
                bool Operational,
                bool Combat,
                bool Regiments,
                bool Capacity,
                bool Strength,
                bool Bombardment
            ) ready = context.GetAttackCapabilities(fleet, target);
            if (!context.StrategicPlan.CanLeaveLocalDefense(fleet, context))
                blockers.Add(
                    context.Assessment.IsFactionHeadquarters(
                        context.Assessment.GetFleetPlanet(fleet)
                    )
                        ? "HeadquartersReserve"
                        : "LocalDefense"
                );
            if (!ready.Operational)
                blockers.Add("OperationalCapitalShips");
            else if (!context.Assessment.CanPlanFleetDeparture(fleet))
                blockers.Add("FleetTravel");
            if (!ready.Combat)
                blockers.Add(
                    demand.CombatStrength
                    > context.Game.Config.AI.FleetDeployment.MinimumAttackStrength
                        ? "CombatStrengthOppositionEscalated"
                        : "CombatStrengthBaseline"
                );
            if (!ready.Regiments)
                blockers.Add("RegimentCount");
            if (!ready.Capacity)
                blockers.Add("RegimentCapacity");
            if (!ready.Strength)
                blockers.Add("RegimentStrength");
            if (!ready.Bombardment)
                blockers.Add("BombardmentStrength");
            return blockers;
        }

        private sealed class AttackReadinessFactionCounters
        {
            private readonly Dictionary<string, int> _samples = new(StringComparer.Ordinal);
            private readonly Dictionary<string, int> _soleBlockerSamples = new(
                StringComparer.Ordinal
            );

            public int BuildingFleetSamples { get; private set; }

            /// <summary>
            /// Records one attack fleet's active readiness blockers.
            /// </summary>
            /// <param name="blockers">The blocker names observed for the fleet.</param>
            public void Record(IReadOnlyList<string> blockers)
            {
                BuildingFleetSamples++;
                foreach (string blocker in blockers)
                    Increment(_samples, blocker);

                if (blockers.Count == 1)
                    Increment(_soleBlockerSamples, blockers[0]);
            }

            /// <summary>
            /// Builds the aggregate attack-readiness blocker summary.
            /// </summary>
            /// <returns>The attack-readiness summary.</returns>
            public AttackReadinessSimulationSummary BuildSummary()
            {
                return new AttackReadinessSimulationSummary
                {
                    BuildingFleetSamples = BuildingFleetSamples,
                    Blockers = _samples
                        .OrderByDescending(pair => pair.Value)
                        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => new AttackReadinessBlockerSummary
                        {
                            Blocker = pair.Key,
                            Samples = pair.Value,
                            SoleBlockerSamples = _soleBlockerSamples.TryGetValue(
                                pair.Key,
                                out int soleSamples
                            )
                                ? soleSamples
                                : 0,
                        })
                        .ToArray(),
                };
            }

            /// <summary>
            /// Increments a named readiness counter.
            /// </summary>
            /// <param name="counters">The counters to update.</param>
            /// <param name="key">The counter name.</param>
            private static void Increment(Dictionary<string, int> counters, string key)
            {
                counters[key] = counters.TryGetValue(key, out int count) ? count + 1 : 1;
            }
        }
    }
}
