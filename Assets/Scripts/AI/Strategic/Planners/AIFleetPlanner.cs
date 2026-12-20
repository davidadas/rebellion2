using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Demands;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.AI.Planners
{
    /// <summary>
    /// Builds fleet orders and reinforcement choices for each active turn.
    /// </summary>
    public sealed class AIFleetPlanner : IAIProposalPlanner
    {
        private readonly AIFleetProposalScorer _scorer = new AIFleetProposalScorer();

        /// <summary>
        /// Returns fleet proposals for the current AI turn.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>Fleet proposals generated for this faction.</returns>
        public List<AIProposal> Plan(AITurnContext context)
        {
            List<AIProposal> proposals = new List<AIProposal>();

            if (context?.Game == null || context.Faction == null)
                return proposals;

            if (context.IsDecisionTick)
                proposals.AddRange(PlanDefense(context));

            HashSet<string> activeAttackTargetIds = GetActiveAttackTargetIds(context);
            HashSet<string> activeColonizationSystemIds = context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet.Order?.OrderType == FleetOrderType.Colonize
                    && !string.IsNullOrEmpty(fleet.Order.TargetSystemId)
                )
                .Select(fleet => fleet.Order.TargetSystemId)
                .ToHashSet(StringComparer.Ordinal);
            IReadOnlyDictionary<string, IReadOnlyList<Planet>> unexploredOuterRimSystems =
                GetUnexploredOuterRimSystems(context);
            int colonizationSlots = Math.Max(
                0,
                context.Game.Config.AI.FleetDeployment.ColonizationFleetTargetCount
                    - context.Assessment.OwnedFleets.Count(fleet =>
                        fleet.RoleType == FleetRoleType.Colonization
                    )
            );
            if (context.Game.CurrentTick > context.Game.Config.AI.TickInterval)
                colonizationSlots = 0;

            foreach (Fleet fleet in context.Assessment.OwnedFleets)
            {
                AIFleetStationSeparationProposal separation = new(fleet);
                if (separation.CanSelect(context))
                {
                    proposals.Add(separation);
                    continue;
                }

                if (!context.IsDecisionTick && fleet.Order == null)
                    continue;

                if (fleet.RoleType == FleetRoleType.None)
                {
                    if (!context.IsDecisionTick)
                        continue;

                    List<CapitalShip> transports = GetColonizationTransports(fleet)
                        .Take(colonizationSlots)
                        .ToList();
                    proposals.Add(
                        transports.Count > 0
                            ? new AIFleetRoleProposal(fleet, transports)
                            : new AIFleetRoleProposal(fleet, FleetRoleType.Battle)
                    );
                    colonizationSlots -= transports.Count;
                    continue;
                }

                AddFleetProposal(
                    context,
                    fleet,
                    unexploredOuterRimSystems,
                    activeColonizationSystemIds,
                    proposals
                );
            }

            if (context.IsDecisionTick)
            {
                AddAttackOrderProposals(context, activeAttackTargetIds, proposals);
                AddCapitalShipTransferProposals(context, proposals);
                AddPlanetRegimentTransferProposals(context, proposals);
                AddOfficerCommandProposals(context, proposals);
            }

            return proposals;
        }

        /// <summary>
        /// Offers available officers for attack-fleet command without reserving them during planning.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposals">The proposals receiving legal command alternatives.</param>
        private static void AddOfficerCommandProposals(
            AITurnContext context,
            List<AIProposal> proposals
        )
        {
            if (context.OfficerCommands == null)
                return;
            foreach (Fleet fleet in context.Assessment.AttackOrderedFleets)
            {
                Planet target = context.Assessment.GetKnownPlanet(fleet.Order.TargetPlanetId);
                if (context.GetAttackDemand(target, fleet) == null)
                    continue;
                foreach (
                    Officer officer in context.Assessment.AvailableMissionParticipants.OfType<Officer>()
                )
                foreach (
                    OfficerRank rank in officer.AllowedRanks ?? Enumerable.Empty<OfficerRank>()
                )
                {
                    AIOfficerCommandProposal proposal = new(officer, fleet, target, rank);
                    if (proposal.CanSelect(context))
                        proposals.Add(proposal);
                }
            }
        }

        /// <summary>
        /// Returns fleet-defense proposals for the current AI turn.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>Fleet-defense proposals generated for the faction.</returns>
        private List<AIProposal> PlanDefense(AITurnContext context)
        {
            List<AIProposal> proposals = new List<AIProposal>();
            if (context?.Game == null || context.Faction == null)
                return proposals;

            Fleet headquartersDefense = AddHeadquartersDefenseProposal(context, proposals);
            AddPlanetDefenseProposals(context, proposals, headquartersDefense);
            return proposals;
        }

        /// <summary>
        /// Adds a headquarters defense proposal when current commitments are insufficient.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposals">The proposal collection to update.</param>
        /// <returns>The assigned fleet, or null when no assignment is needed or available.</returns>
        private static Fleet AddHeadquartersDefenseProposal(
            AITurnContext context,
            ICollection<AIProposal> proposals
        )
        {
            Planet headquarters = context.Assessment.OwnedPlanets.FirstOrDefault(
                context.Assessment.IsFactionHeadquarters
            );
            if (headquarters == null)
                return null;
            bool blockaded = BlockadeQueries.IsBlockadedFor(
                context.Game,
                headquarters,
                context.Faction.InstanceID
            );

            int? deadline = context.Assessment.GetFirstHostileArrivalTicks(headquarters);
            List<Fleet> assignedFleets = context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet.Order?.OrderType == FleetOrderType.Defend
                    && fleet.Order.TargetPlanetId == headquarters.InstanceID
                    && context.CanPlanFleetTravel(fleet, headquarters)
                    && (
                        !blockaded
                        || fleet.Movement != null
                        || context.Assessment.GetFleetPlanet(fleet)?.InstanceID
                            == headquarters.InstanceID
                    )
                )
                .OrderBy(fleet => MissesDefenseDeadline(context, fleet, headquarters, deadline))
                .ThenByDescending(fleet => context.GetDefenseCombatValue(fleet, headquarters))
                .ThenBy(fleet => fleet.InstanceID)
                .ToList();
            if (
                assignedFleets.Count > 0
                && !MissesDefenseDeadline(context, assignedFleets[0], headquarters, deadline)
            )
            {
                Fleet primaryFleet = assignedFleets[0];
                proposals.Add(new AIFleetDefenseProposal(primaryFleet, headquarters));
                foreach (Fleet redundantFleet in assignedFleets.Skip(1))
                {
                    if (
                        redundantFleet.Movement != null
                        && MissesDefenseDeadline(context, redundantFleet, headquarters, deadline)
                    )
                        continue;
                    proposals.Add(
                        new AIClearFleetOrderProposal(redundantFleet, redundantFleet.Order)
                    );
                }

                return primaryFleet;
            }

            int requiredDefense = context.StrategicPlan.GetHeadquartersDefenseStrength(
                headquarters
            );
            Fleet inboundFleet = context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet.Movement != null
                    && context.Assessment.GetFleetPlanet(fleet)?.InstanceID
                        == headquarters.InstanceID
                )
                .OrderBy(fleet => MissesDefenseDeadline(context, fleet, headquarters, deadline))
                .ThenByDescending(context.Assessment.GetFleetCombatValue)
                .ThenBy(fleet => fleet.InstanceID)
                .FirstOrDefault();
            if (
                inboundFleet != null
                && !MissesDefenseDeadline(context, inboundFleet, headquarters, deadline)
            )
                return inboundFleet;

            Fleet fleet = FindHeadquartersDefenseFleet(
                context,
                headquarters,
                requiredDefense,
                blockaded
            );
            // Keep existing travel intact. Only dispatch backup when it can beat the incoming attack.
            Fleet delayed = assignedFleets.FirstOrDefault() ?? inboundFleet;
            if (
                delayed != null
                && (fleet == null || MissesDefenseDeadline(context, fleet, headquarters, deadline))
            )
            {
                if (delayed.Order?.OrderType == FleetOrderType.Defend)
                    proposals.Add(new AIFleetDefenseProposal(delayed, headquarters));
                return delayed;
            }
            if (fleet != null)
                proposals.Add(new AIFleetDefenseProposal(fleet, headquarters));

            return fleet;
        }

        /// <summary>
        /// Adds defense proposals for threatened non-headquarters planets.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposals">The proposal collection to update.</param>
        /// <param name="headquartersDefense">The fleet already reserved for headquarters defense.</param>
        private void AddPlanetDefenseProposals(
            AITurnContext context,
            ICollection<AIProposal> proposals,
            Fleet headquartersDefense
        )
        {
            var candidates = new Dictionary<Planet, List<Fleet>>();
            var assignments = new Dictionary<Fleet, Planet>();
            var late = new List<(Planet Planet, List<Fleet> Fleets)>();

            var defendersByPlanet = context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet.Order?.OrderType == FleetOrderType.Defend
                )
                .ToLookup(fleet => fleet.Order.TargetPlanetId, StringComparer.Ordinal);
            foreach (
                var target in context
                    .Assessment.OwnedPlanets.Where(planet =>
                        !context.Assessment.IsFactionHeadquarters(planet)
                    )
                    .Select(planet =>
                        (
                            Planet: planet,
                            Required: context.StrategicPlan.GetPlanetDefenseStrength(planet)
                        )
                    )
                    .Where(target => target.Required > 0)
                    .Select(target =>
                        (
                            target.Planet,
                            target.Required,
                            Deadline: context.Assessment.GetFirstHostileArrivalTicks(target.Planet)
                        )
                    )
                    .Where(target =>
                        NeedsDefenseFleet(
                            context,
                            target.Planet,
                            defendersByPlanet[target.Planet.InstanceID],
                            target.Required,
                            target.Deadline
                        )
                    )
                    .OrderByDescending(target =>
                        AIFleetProposalScorer.ScoreDefenseTarget(context, target.Planet)
                    )
                    .ThenBy(target => target.Planet.InstanceID)
            )
            {
                List<Fleet> timely = new();
                List<Fleet> delayed = null;
                foreach (
                    Fleet fleet in GetDefenseCandidates(context, target.Planet, headquartersDefense)
                )
                {
                    if (MissesDefenseDeadline(context, fleet, target.Planet, target.Deadline))
                        (delayed ??= new()).Add(fleet);
                    else
                        timely.Add(fleet);
                }
                candidates.Add(target.Planet, timely);
                if (
                    !TryCover(target.Planet, new HashSet<Planet>())
                    && delayed != null
                    && NeedsDefenseFleet(
                        context,
                        target.Planet,
                        defendersByPlanet[target.Planet.InstanceID],
                        target.Required,
                        deadline: null
                    )
                )
                    late.Add((target.Planet, delayed));
            }

            foreach (var target in late)
            foreach (Fleet fleet in target.Fleets)
                if (assignments.TryAdd(fleet, target.Planet))
                    break;
            foreach (var assignment in assignments)
                proposals.Add(new AIFleetDefenseProposal(assignment.Key, assignment.Value));

            // Keep prior assignments unless a timely replacement frees a needed fleet.
            bool TryCover(Planet planet, HashSet<Planet> visited)
            {
                if (!visited.Add(planet))
                    return false;
                foreach (Fleet fleet in candidates[planet])
                    if (assignments.TryAdd(fleet, planet))
                        return true;
                foreach (Fleet fleet in candidates[planet])
                    if (TryCover(assignments[fleet], visited))
                    {
                        assignments[fleet] = planet;
                        return true;
                    }
                return false;
            }
        }

        /// <summary>
        /// Ranks eligible defenders once per threatened planet before allocating the available fleets.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="targetPlanet">The planet requesting defense.</param>
        /// <param name="headquartersDefense">The fleet reserved for headquarters.</param>
        /// <returns>The candidates in order of defense utility.</returns>
        private IEnumerable<Fleet> GetDefenseCandidates(
            AITurnContext context,
            Planet targetPlanet,
            Fleet headquartersDefense
        )
        {
            return context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet != headquartersDefense
                    && CanAssignPlanetDefense(context, fleet, targetPlanet)
                    && context.StrategicPlan.CanDefend(
                        fleet,
                        targetPlanet,
                        context.GetFleetDeparture(fleet, targetPlanet)?.GetCombatValue()
                    )
                )
                .Select(fleet => new AIFleetDefenseProposal(fleet, targetPlanet))
                .Where(proposal => proposal.CanSelect(context))
                .Select(proposal =>
                    (Fleet: proposal.Fleet, Score: _scorer.Score(context, proposal))
                )
                .Where(candidate =>
                    candidate.Score > context.Game.Config.AI.Selection.MinimumSelectableScore
                )
                .OrderByDescending(candidate => candidate.Score)
                .ThenByDescending(candidate =>
                    AIFleetProposalScorer.ScoreDefenseAssignment(
                        context,
                        candidate.Fleet,
                        targetPlanet
                    )
                )
                .ThenBy(candidate => candidate.Fleet.InstanceID)
                .Select(candidate => candidate.Fleet);
        }

        /// <summary>
        /// Returns whether a fleet can be reassigned to defend an ordinary planet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="target">The planet the fleet would defend.</param>
        /// <returns>True when the fleet is available for defense.</returns>
        private static bool CanAssignPlanetDefense(
            AITurnContext context,
            Fleet fleet,
            Planet target
        )
        {
            if (
                fleet?.RoleType != FleetRoleType.Battle
                || fleet.Movement != null
                || fleet.IsInCombat
                || !fleet.HasOperationalCapitalShips()
                || !fleet
                    .GetChildren<CapitalShip>()
                    .Any(ship =>
                        !ship.HasRole(CapitalShipRole.Transport)
                        && context.Assessment.GetReadyCapitalShipCombatValue(ship) > 0
                    )
                || context.Assessment.GetFleetPlanet(fleet)?.InstanceID != target.InstanceID
                    && !context.StrategicPlan.CanPrepareFleetDeparture(fleet, context)
            )
                return false;

            return fleet.Order == null
                || fleet.Order.OrderType != FleetOrderType.Defend
                    && fleet.Order.Status == FleetOrderStatus.Staging;
        }

        /// <summary>
        /// Finds the best available fleet for headquarters defense.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="headquarters">The headquarters planet.</param>
        /// <param name="requiredDefense">The required defense strength.</param>
        /// <param name="blockaded">Whether only fleets already defending headquarters are eligible.</param>
        /// <returns>The selected fleet, or null when none is available.</returns>
        private static Fleet FindHeadquartersDefenseFleet(
            AITurnContext context,
            Planet headquarters,
            int requiredDefense,
            bool blockaded
        )
        {
            List<Fleet> candidates = context
                .Assessment.OwnedFleets.Where(fleet =>
                    (
                        !blockaded
                        || context.Assessment.GetFleetPlanet(fleet)?.InstanceID
                            == headquarters.InstanceID
                    ) && CanAssignHeadquartersDefense(context, fleet, headquarters)
                )
                .ToList();
            int? deadline = context.Assessment.GetFirstHostileArrivalTicks(headquarters);
            Fleet sufficientFleet = candidates
                .Where(fleet =>
                    context.GetDefenseCombatValue(fleet, headquarters) >= requiredDefense
                )
                .OrderBy(fleet => MissesDefenseDeadline(context, fleet, headquarters, deadline))
                .ThenByDescending(fleet =>
                    AIFleetProposalScorer.ScoreDefenseAssignment(context, fleet, headquarters)
                )
                .ThenBy(fleet => fleet.InstanceID)
                .FirstOrDefault();
            if (sufficientFleet != null)
                return sufficientFleet;

            return candidates
                .OrderByDescending(fleet => context.GetDefenseCombatValue(fleet, headquarters))
                .ThenByDescending(fleet =>
                    AIFleetProposalScorer.ScoreDefenseTravelEfficiency(context, fleet, headquarters)
                )
                .ThenBy(fleet => fleet.InstanceID)
                .FirstOrDefault();
        }

        /// <summary>
        /// Returns whether a fleet can be assigned to headquarters defense.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="headquarters">The headquarters planet.</param>
        /// <returns>True when the fleet is idle and combat-capable.</returns>
        private static bool CanAssignHeadquartersDefense(
            AITurnContext context,
            Fleet fleet,
            Planet headquarters
        )
        {
            return fleet?.RoleType == FleetRoleType.Battle
                && fleet.Order == null
                && fleet.Movement == null
                && !fleet.IsInCombat
                && fleet.HasOperationalCapitalShips()
                && fleet
                    .GetChildren<CapitalShip>()
                    .Any(ship =>
                        !ship.HasRole(CapitalShipRole.Transport)
                        && context.Assessment.GetReadyCapitalShipCombatValue(ship) > 0
                    )
                && (
                    context.Assessment.GetFleetPlanet(fleet)?.InstanceID == headquarters.InstanceID
                    || context.StrategicPlan.CanPrepareFleetDeparture(fleet, context)
                );
        }

        /// <summary>
        /// Checks whether the fleets committed to a planet cover its current defense requirement.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="targetPlanet">The planet to inspect.</param>
        /// <param name="defenders">The fleets ordered to defend this planet.</param>
        /// <param name="requiredStrength">The defense strength needed now.</param>
        /// <param name="deadline">The time until the first known attacker arrives.</param>
        /// <returns>True when the planet needs another defense fleet.</returns>
        private static bool NeedsDefenseFleet(
            AITurnContext context,
            Planet targetPlanet,
            IEnumerable<Fleet> defenders,
            int requiredStrength,
            int? deadline
        )
        {
            int remaining = requiredStrength;
            foreach (Fleet fleet in defenders)
            {
                if (
                    !context.CanPlanFleetTravel(fleet, targetPlanet)
                    || MissesDefenseDeadline(context, fleet, targetPlanet, deadline)
                )
                    continue;

                remaining -= context.GetDefenseCombatValue(fleet, targetPlanet);
                if (remaining <= 0)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Checks whether the fleet would arrive after a threat that can still be intercepted.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The prospective defender.</param>
        /// <param name="targetPlanet">The threatened planet.</param>
        /// <param name="deadline">The time until the first known attacker arrives.</param>
        /// <returns>True when a hostile fleet is inbound and the defender cannot arrive first.</returns>
        private static bool MissesDefenseDeadline(
            AITurnContext context,
            Fleet fleet,
            Planet targetPlanet,
            int? deadline
        ) =>
            deadline is > 0 && context.GetAttackArrivalTicks(fleet, targetPlanet) >= deadline.Value;

        /// <summary>
        /// Returns transport ships that can seed dedicated colonization fleets.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>Transport ships ordered by stable instance identifier.</returns>
        private static IEnumerable<CapitalShip> GetColonizationTransports(Fleet fleet)
        {
            if (fleet.Order != null || fleet.Movement != null || fleet.IsInCombat)
                return Enumerable.Empty<CapitalShip>();

            return fleet
                .GetChildren<CapitalShip>()
                .Where(ship => ship.HasRole(CapitalShipRole.Transport))
                .OrderBy(ship => ship.InstanceID, StringComparer.Ordinal);
        }

        /// <summary>
        /// Adds proposals for one fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to evaluate.</param>
        /// <param name="unexploredOuterRimSystems">Unexplored outer-rim planets grouped by system.</param>
        /// <param name="activeColonizationSystemIds">Systems assigned to another colonization fleet.</param>
        /// <param name="proposals">The proposal list to update.</param>
        private void AddFleetProposal(
            AITurnContext context,
            Fleet fleet,
            IReadOnlyDictionary<string, IReadOnlyList<Planet>> unexploredOuterRimSystems,
            HashSet<string> activeColonizationSystemIds,
            List<AIProposal> proposals
        )
        {
            FleetOrder order = fleet.Order;
            Planet currentPlanet = context.Assessment.GetFleetPlanet(fleet);

            Planet evacuationDestination = GetEvacuationDestination(context, fleet, currentPlanet);
            if (evacuationDestination != null)
            {
                AIFleetAttackProposal alternative = null;
                if (
                    context.IsDecisionTick
                    && order?.OrderType == FleetOrderType.Attack
                    && order.TargetPlanetId == currentPlanet.InstanceID
                    && CanStartAttackOrder(context, fleet)
                    && context.Assessment.GetHostileFleets(currentPlanet).Count == 0
                    && context.GetAttackDemand(currentPlanet, fleet)?.OrbitalStrength == 0
                )
                {
                    alternative = SelectAttack(
                        context,
                        new[] { fleet },
                        context.Assessment.EnemyPlanets.Where(target =>
                            target.InstanceID != currentPlanet.InstanceID
                            && !context.Assessment.HasAttackFleetForTarget(target, fleet)
                            && context.GetAttackArrivalTicks(fleet, target)
                                <= Math.Max(
                                    0,
                                    context
                                        .Game
                                        .Config
                                        .AI
                                        .FleetDeployment
                                        .LocalAttackMaximumTravelTicks
                                )
                        ),
                        requireReady: true
                    );
                }
                if (alternative != null)
                    proposals.Add(alternative);
                else
                    proposals.Add(
                        new AIFleetEvacuationProposal(fleet, currentPlanet, evacuationDestination)
                    );
                return;
            }

            Planet redirectionDestination = GetReinforcementRedirectionDestination(
                context,
                fleet,
                currentPlanet
            );
            if (redirectionDestination != null)
            {
                proposals.Add(
                    new AIFleetReinforcementRedirectionProposal(
                        fleet,
                        currentPlanet,
                        redirectionDestination
                    )
                );
                return;
            }

            if (order == null)
            {
                if (
                    AddColonizationCampaignProposals(
                        context,
                        fleet,
                        unexploredOuterRimSystems,
                        activeColonizationSystemIds,
                        proposals
                    )
                )
                    return;

                AddColonizationOrderProposals(context, fleet, currentPlanet, proposals);
                return;
            }

            if (
                order.OrderType == FleetOrderType.Colonize
                && string.IsNullOrEmpty(order.TargetPlanetId)
            )
            {
                AddExistingColonizationCampaignProposal(context, fleet, order, proposals);
                return;
            }

            if (order.OrderType == FleetOrderType.Colonize)
            {
                AddExistingColonizationOrderProposal(context, fleet, order, proposals);
                return;
            }

            if (order.OrderType == FleetOrderType.Defend)
            {
                AddExistingDefenseProposal(context, fleet, order, proposals);
                return;
            }

            if (order.OrderType != FleetOrderType.Attack)
                return;

            if (
                currentPlanet != null
                && context.Assessment.IsFactionHeadquarters(currentPlanet)
                && !context.StrategicPlan.CanPrepareFleetDeparture(fleet, context)
            )
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            Planet targetPlanet = context.Assessment.GetKnownPlanet(order.TargetPlanetId);
            string targetOwnerId = targetPlanet?.GetOwnerInstanceID();
            if (targetOwnerId == context.Faction.InstanceID)
            {
                AIFleetAttackProposal followOn = null;
                if (
                    context.IsDecisionTick
                    && currentPlanet?.InstanceID == targetPlanet.InstanceID
                    && !context.Assessment.IsPriorityDefensePlanet(targetPlanet)
                    && context.StrategicPlan.GetPlanetDefenseStrength(targetPlanet) <= 0
                    && CanStartAttackOrder(context, fleet)
                )
                {
                    Planet[] followOnTargets = context
                        .Assessment.EnemyPlanets.Where(target =>
                            !context.Assessment.HasAttackFleetForTarget(target, fleet)
                        )
                        .ToArray();
                    followOn = SelectAttack(
                        context,
                        new[] { fleet },
                        followOnTargets,
                        requireReady: true
                    );
                }

                if (followOn != null)
                    proposals.Add(followOn);
                else if (
                    !proposals
                        .OfType<AIFleetDefenseProposal>()
                        .Any(proposal => proposal.Fleet == fleet)
                )
                    proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            if (
                targetPlanet == null
                || string.IsNullOrEmpty(targetOwnerId)
                    && !context.StrategicPlan.CanCompleteOccupation(fleet, targetPlanet)
            )
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            AIFleetAttackProposal continuation = new AIFleetAttackProposal(
                fleet,
                order.OrderType,
                order.Status,
                targetPlanet
            );
            if (order.Status == FleetOrderStatus.Returning)
            {
                proposals.Add(continuation);
                return;
            }

            if (
                fleet.Movement == null
                && !fleet.IsInCombat
                && !context.HasCurrentHeadquartersAttackIntel(fleet, targetPlanet)
            )
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            bool strandedAtHostileNonTarget =
                currentPlanet != null
                && currentPlanet.InstanceID != targetPlanet.InstanceID
                && !string.IsNullOrEmpty(currentPlanet.GetOwnerInstanceID())
                && currentPlanet.GetOwnerInstanceID() != context.Faction.InstanceID
                && !CanAdvance(context, fleet, currentPlanet);
            if (strandedAtHostileNonTarget)
            {
                proposals.Add(
                    new AIFleetAttackProposal(
                        fleet,
                        order.OrderType,
                        FleetOrderStatus.Returning,
                        currentPlanet
                    )
                );
                return;
            }

            bool targetCannotBeAttacked =
                currentPlanet?.InstanceID == targetPlanet.InstanceID
                && !CanAdvance(context, fleet, targetPlanet);
            if (targetCannotBeAttacked)
            {
                proposals.Add(
                    new AIFleetAttackProposal(
                        fleet,
                        order.OrderType,
                        FleetOrderStatus.Returning,
                        targetPlanet
                    )
                );
                return;
            }

            if (!context.IsDecisionTick || !CanRetargetAttackOrder(context, fleet))
            {
                proposals.Add(continuation);
                return;
            }

            bool mayLeaveCampaign = IsBlockedByShields(context, fleet, targetPlanet);
            proposals.Add(continuation);

            AddRetargetAttackOrderProposals(
                context,
                fleet,
                currentPlanet,
                mayLeaveCampaign,
                proposals
            );
        }

        /// <summary>
        /// Returns the friendly destination for a stationary fleet that must leave its current
        /// planet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <param name="currentPlanet">Planet currently containing the fleet.</param>
        /// <returns>The evacuation destination, or null when the fleet should remain.</returns>
        private static Planet GetEvacuationDestination(
            AITurnContext context,
            Fleet fleet,
            Planet currentPlanet
        )
        {
            return AIFleetEvacuationProposal.IsRequired(context, fleet, currentPlanet)
                ? AIFleetMovement.FindNearestSafeOwnedPlanet(context, fleet, currentPlanet)
                : null;
        }

        /// <summary>
        /// Returns a safe destination for unfinished ships assigned to an unsafe fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet designated to receive the ships.</param>
        /// <param name="currentPlanet">Planet containing the fleet.</param>
        /// <returns>The redirection destination, or null when no redirection is required.</returns>
        private static Planet GetReinforcementRedirectionDestination(
            AITurnContext context,
            Fleet fleet,
            Planet currentPlanet
        )
        {
            return AIFleetReinforcementRedirectionProposal.IsRequired(context, fleet, currentPlanet)
                ? AIFleetReinforcementRedirectionProposal.FindDestination(context, currentPlanet)
                : null;
        }

        /// <summary>
        /// Groups unexplored Outer Rim planets once for reuse by every fleet this turn.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>Unexplored planets keyed by sector identifier.</returns>
        private static IReadOnlyDictionary<
            string,
            IReadOnlyList<Planet>
        > GetUnexploredOuterRimSystems(AITurnContext context)
        {
            return context
                .Assessment.UnexploredPlanets.Where(planet =>
                    planet.GetParentOfType<PlanetSector>()?.SectorType == PlanetSectorType.OuterRim
                )
                .GroupBy(context.Assessment.GetPlanetSystemId)
                .Where(group => !string.IsNullOrEmpty(group.Key))
                .ToDictionary(
                    group => group.Key,
                    group =>
                        (IReadOnlyList<Planet>)
                            group
                                .OrderBy(planet => planet.InstanceID, StringComparer.Ordinal)
                                .ToList(),
                    StringComparer.Ordinal
                );
        }

        /// <summary>
        /// Adds candidate sector campaign assignments before a colonization fleet selects a planet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet being assigned.</param>
        /// <param name="systems">Unexplored Outer Rim planets keyed by sector.</param>
        /// <param name="activeSystemIds">Sectors already assigned to another campaign fleet.</param>
        /// <param name="proposals">Proposal list to update.</param>
        /// <returns>True when at least one campaign proposal was added.</returns>
        private bool AddColonizationCampaignProposals(
            AITurnContext context,
            Fleet fleet,
            IReadOnlyDictionary<string, IReadOnlyList<Planet>> systems,
            HashSet<string> activeSystemIds,
            List<AIProposal> proposals
        )
        {
            if (!CanStartColonizationOrder(context, fleet))
                return false;

            bool added = false;
            foreach (
                KeyValuePair<string, IReadOnlyList<Planet>> system in systems.Where(system =>
                    !activeSystemIds.Contains(system.Key)
                )
            )
            {
                var campaign = new AIColonizationCampaignProposal(fleet, system.Key, system.Value);
                if (!campaign.CanSelect(context))
                    continue;
                proposals.Add(campaign);
                added = true;
            }

            return added;
        }

        /// <summary>
        /// Continues an interrupted campaign or selects its highest-capacity revealed colony.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet assigned to the campaign.</param>
        /// <param name="order">The current campaign order.</param>
        /// <param name="proposals">Proposal list to update.</param>
        private void AddExistingColonizationCampaignProposal(
            AITurnContext context,
            Fleet fleet,
            FleetOrder order,
            List<AIProposal> proposals
        )
        {
            if (fleet.Movement != null || fleet.HasWaypoints() || fleet.IsInCombat)
                return;

            string systemId = order.TargetSystemId;
            if (string.IsNullOrEmpty(systemId))
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            IReadOnlyList<Planet> unexplored = context
                .Assessment.UnexploredPlanets.Where(planet =>
                    context.Assessment.GetPlanetSystemId(planet) == systemId
                )
                .OrderBy(planet => planet.InstanceID, StringComparer.Ordinal)
                .ToList();
            if (unexplored.Count > 0)
            {
                var campaign = new AIColonizationCampaignProposal(fleet, systemId, unexplored);
                if (campaign.CanSelect(context))
                    proposals.Add(campaign);
                else
                    proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            Planet target = context
                .Assessment.KnownUncolonizedPlanets.Where(planet =>
                    context.Assessment.GetPlanetSystemId(planet) == systemId
                    && IsColonyAvailable(context, planet, fleet)
                )
                .OrderByDescending(planet => ScoreColonizationTarget(context, planet))
                .ThenBy(planet => planet.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
            proposals.Add(
                new AIColonizationCampaignProposal(fleet, systemId, Array.Empty<Planet>(), target)
            );
        }

        /// <summary>
        /// Adds campaign alternatives and ready attacks for an assembling fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet being retargeted.</param>
        /// <param name="currentPlanet">Fleet's current planet.</param>
        /// <param name="mayLeaveCampaign">Whether unready targets outside the current system are eligible.</param>
        /// <param name="proposals">Proposal list to update.</param>
        /// <returns>True when at least one alternative target was added.</returns>
        private bool AddRetargetAttackOrderProposals(
            AITurnContext context,
            Fleet fleet,
            Planet currentPlanet,
            bool mayLeaveCampaign,
            List<AIProposal> proposals
        )
        {
            Planet currentTarget = context.Assessment.GetKnownPlanet(fleet.Order.TargetPlanetId);
            string campaignSystemId = context.Assessment.GetPlanetSystemId(currentTarget);
            bool addedProposal = false;
            foreach (
                Planet targetPlanet in context.Assessment.EnemyPlanets.Where(targetPlanet =>
                    targetPlanet.InstanceID != fleet.Order.TargetPlanetId
                    && context.HasCurrentHeadquartersAttackIntel(fleet, targetPlanet)
                    && !context.Assessment.HasAttackFleetForTarget(targetPlanet, fleet)
                )
            )
            {
                AIFleetAttackProposal alternative = new AIFleetAttackProposal(
                    fleet,
                    FleetOrderType.Attack,
                    GetInitialAttackStatus(currentPlanet, targetPlanet),
                    targetPlanet
                );
                if (
                    !mayLeaveCampaign
                    && context.Assessment.GetPlanetSystemId(targetPlanet) != campaignSystemId
                    && !alternative.CanLaunch(context)
                )
                    continue;
                proposals.Add(alternative);
                addedProposal = true;
            }

            return addedProposal;
        }

        /// <summary>
        /// Returns whether an assembling attack fleet can change targets.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>True when the fleet can be retargeted.</returns>
        private bool CanRetargetAttackOrder(AITurnContext context, Fleet fleet)
        {
            return fleet?.Order?.OrderType == FleetOrderType.Attack
                && fleet.Order.Status is FleetOrderStatus.Building or FleetOrderStatus.Staging
                && fleet.Movement == null
                && !fleet.IsInCombat
                && fleet.HasOperationalCapitalShips()
                && context.Assessment.GetReadyFleetCombatValue(fleet) > 0
                && context.StrategicPlan.CanPrepareFleetDeparture(fleet, context);
        }

        /// <summary>
        /// Adds continuation or cleanup for an existing colonization order.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Ordered fleet.</param>
        /// <param name="order">Existing order.</param>
        /// <param name="proposals">Proposal list to update.</param>
        private void AddExistingColonizationOrderProposal(
            AITurnContext context,
            Fleet fleet,
            FleetOrder order,
            List<AIProposal> proposals
        )
        {
            Planet targetPlanet = context.Assessment.GetKnownPlanet(order.TargetPlanetId);
            if (IsKnownColonizationTarget(targetPlanet))
            {
                if (
                    context.CanPlanFleetTravel(fleet, targetPlanet)
                    && (
                        !context.RequiresSplitDeparture(fleet, targetPlanet)
                        || context.CanCarryColonists(fleet, targetPlanet)
                    )
                )
                    proposals.Add(new AIColonizationProposal(fleet, order.Status, targetPlanet));
                else
                    proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            Planet nextTarget = FindNextColonizationTarget(context, fleet, order.TargetSystemId);
            if (nextTarget != null)
            {
                proposals.Add(
                    new AIColonizationProposal(fleet, FleetOrderStatus.Staging, nextTarget)
                );
                return;
            }

            proposals.Add(new AIClearFleetOrderProposal(fleet, order));
        }

        /// <summary>
        /// Returns the strongest unclaimed planet remaining in a colonization campaign.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet conducting the campaign.</param>
        /// <param name="systemId">The campaign system identifier.</param>
        /// <returns>The next colonization target, or null when the campaign is complete.</returns>
        private Planet FindNextColonizationTarget(
            AITurnContext context,
            Fleet fleet,
            string systemId
        )
        {
            if (string.IsNullOrEmpty(systemId))
                return null;

            return context
                .Assessment.KnownUncolonizedPlanets.Where(planet =>
                    context.Assessment.GetPlanetSystemId(planet) == systemId
                    && IsColonyAvailable(context, planet, fleet)
                )
                .OrderByDescending(planet => ScoreColonizationTarget(context, planet))
                .ThenBy(planet => planet.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Returns a colony target's configured economic utility.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="planet">The candidate colony.</param>
        /// <returns>The colony target utility score.</returns>
        private static double ScoreColonizationTarget(AITurnContext context, Planet planet)
        {
            if (context?.Game?.Config == null || planet == null)
                return 0;

            GameConfig.AIColonizationTargetUtilityConfig utility = context
                .Game
                .Config
                .AI
                .FleetDeployment
                .ColonizationTargetUtility;
            AIUtilityScore score = new AIUtilityScore();
            score.Add(
                AIUtility.Fulfillment(planet.GetEnergyCapacity(), utility.Energy),
                utility.Energy
            );
            score.Add(
                AIUtility.Fulfillment(planet.GetRawResourceNodes(), utility.Resources),
                utility.Resources
            );
            return score.Value;
        }

        /// <summary>
        /// Adds continuation or cleanup for an existing defense order.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Ordered fleet.</param>
        /// <param name="order">Existing order.</param>
        /// <param name="proposals">Proposal list to update.</param>
        private void AddExistingDefenseProposal(
            AITurnContext context,
            Fleet fleet,
            FleetOrder order,
            List<AIProposal> proposals
        )
        {
            Planet targetPlanet = context.Assessment.GetKnownPlanet(order.TargetPlanetId);
            if (targetPlanet != null && !context.CanPlanFleetTravel(fleet, targetPlanet))
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }
            if (context.IsDecisionTick && context.Assessment.IsFactionHeadquarters(targetPlanet))
                return;

            if (
                !context.Assessment.IsOwnedPlanet(targetPlanet)
                || !context.Assessment.IsPriorityDefensePlanet(targetPlanet)
                    && context.StrategicPlan.GetPlanetDefenseStrength(targetPlanet) <= 0
            )
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            AIFleetDefenseProposal proposal = new AIFleetDefenseProposal(fleet, targetPlanet);
            if (
                fleet.RoleType == FleetRoleType.Battle
                && fleet.HasOperationalCapitalShips()
                && (
                    order.Status != FleetOrderStatus.Staging
                    || context.StrategicPlan.CanPrepareFleetDeparture(fleet, context)
                )
                && !proposal.CanDefendAtArrival(context)
            )
            {
                proposals.Add(new AIClearFleetOrderProposal(fleet, order));
                return;
            }

            proposals.Add(proposal);
        }

        /// <summary>
        /// Adds the strongest new attack option for each eligible idle fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="activeAttackTargetIds">Planets already assigned to attack fleets.</param>
        /// <param name="proposals">The proposal list to update.</param>
        private void AddAttackOrderProposals(
            AITurnContext context,
            HashSet<string> activeAttackTargetIds,
            List<AIProposal> proposals
        )
        {
            Planet[] targets = context
                .Assessment.EnemyPlanets.Where(target =>
                    !activeAttackTargetIds.Contains(target.InstanceID)
                )
                .ToArray();
            Dictionary<Planet, AIFleetAttackProposal> staging = new();
            HashSet<Planet> claimed = new();
            foreach (
                Fleet fleet in context.Assessment.OwnedFleets.Where(fleet =>
                    fleet.Order == null && CanStartAttackOrder(context, fleet)
                )
            )
            {
                AIFleetAttackProposal proposal = SelectAttack(
                    context,
                    new[] { fleet },
                    targets,
                    allowAssembly: true
                );
                if (proposal == null)
                    continue;

                Planet target = proposal.TargetPlanet;
                if (context.CanClaimAttackTarget(fleet, target))
                {
                    claimed.Add(target);
                    proposals.Add(proposal);
                }
                else if (
                    !context.Assessment.HasAttackFleetForTarget(target, fleet)
                    && (
                        !staging.TryGetValue(target, out var previous)
                        || IsPreferred(proposal, previous)
                    )
                )
                    staging[target] = proposal;
            }

            // Allow one fleet to assemble reinforcements without displacing a ready attack.
            foreach (var pair in staging)
                if (!claimed.Contains(pair.Key))
                    proposals.Add(pair.Value);
        }

        /// <summary>
        /// Returns the strongest attack proposal from the eligible fleets and targets.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleets">The fleets available for a new attack order.</param>
        /// <param name="targets">Eligible attack targets.</param>
        /// <param name="requireReady">Whether the fleet must be able to launch immediately.</param>
        /// <param name="allowAssembly">Whether to consider a split fleet that still needs reinforcement.</param>
        /// <returns>The highest-scoring proposal, or null when no target has value.</returns>
        private AIFleetAttackProposal SelectAttack(
            AITurnContext context,
            IEnumerable<Fleet> fleets,
            IEnumerable<Planet> targets,
            bool requireReady = false,
            bool allowAssembly = false
        )
        {
            AIFleetAttackProposal selected = null;
            AIFleetAttackProposal assembly = null;
            IReadOnlyList<Fleet> availableFleets = fleets.ToList();
            IEnumerable<(Planet Target, double UpperBound)> orderedTargets = targets
                .Where(target => context.Assessment.HasCurrentHeadquartersAttackIntel(target))
                .Select(target =>
                    (
                        Target: target,
                        UpperBound: _scorer.GetNewAttackScoreUpperBound(context, target)
                    )
                )
                .OrderByDescending(candidate => candidate.UpperBound)
                .ThenBy(candidate => candidate.Target.InstanceID, StringComparer.Ordinal);
            foreach ((Planet Target, double UpperBound) candidate in orderedTargets)
            {
                if (selected != null && candidate.UpperBound < selected.Score)
                    break;

                foreach (Fleet fleet in availableFleets)
                {
                    Planet currentPlanet = context.Assessment.GetFleetPlanet(fleet);
                    AIFleetAttackProposal proposal = new AIFleetAttackProposal(
                        fleet,
                        FleetOrderType.Attack,
                        currentPlanet == candidate.Target
                            ? FleetOrderStatus.Ready
                            : FleetOrderStatus.Staging,
                        candidate.Target
                    );
                    if (requireReady && !proposal.CanLaunch(context))
                        continue;

                    if (!context.CanClaimAttackTarget(fleet, candidate.Target))
                    {
                        if (
                            allowAssembly
                            && selected == null
                            && context.RequiresSplitDeparture(fleet, candidate.Target)
                        )
                        {
                            proposal.SetScore(_scorer.Score(context, proposal));
                            if (proposal.Score > 0 && IsPreferred(proposal, assembly))
                                assembly = proposal;
                        }
                        continue;
                    }
                    proposal.SetScore(_scorer.Score(context, proposal));
                    if (proposal.Score <= 0 || !IsPreferred(proposal, selected))
                        continue;

                    selected = proposal;
                }
            }

            return selected ?? assembly;
        }

        /// <summary>
        /// Returns whether a candidate outranks the currently selected proposal.
        /// </summary>
        /// <param name="candidate">The candidate proposal.</param>
        /// <param name="selected">The currently selected proposal.</param>
        /// <returns>True when the candidate should replace the selection.</returns>
        private static bool IsPreferred(
            AIFleetAttackProposal candidate,
            AIFleetAttackProposal selected
        )
        {
            if (selected == null || candidate.Score != selected.Score)
                return selected == null || candidate.Score > selected.Score;

            return string.Compare(
                    candidate.GetSortKey(),
                    selected.GetSortKey(),
                    StringComparison.Ordinal
                ) < 0;
        }

        /// <summary>
        /// Returns planets already assigned to an attack fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>Planet identifiers with active attack orders.</returns>
        private HashSet<string> GetActiveAttackTargetIds(AITurnContext context)
        {
            return context
                .Assessment.AttackOrderedFleets.Where(fleet =>
                    !string.IsNullOrEmpty(fleet.Order?.TargetPlanetId)
                    && context.CanClaimAttackTarget(
                        fleet,
                        context.Assessment.GetKnownPlanet(fleet.Order.TargetPlanetId)
                    )
                )
                .Select(fleet => fleet.Order.TargetPlanetId)
                .ToHashSet(StringComparer.Ordinal);
        }

        /// <summary>
        /// Returns whether a fleet can start an attack order.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>True when the fleet is available to attack.</returns>
        private bool CanStartAttackOrder(AITurnContext context, Fleet fleet)
        {
            if (fleet.RoleType != FleetRoleType.Battle)
                return false;

            return fleet.Movement == null
                && !fleet.IsInCombat
                && fleet.HasOperationalCapitalShips()
                && context.Assessment.GetReadyFleetCombatValue(fleet) > 0
                && context.StrategicPlan.CanPrepareFleetDeparture(fleet, context);
        }

        /// <summary>
        /// Adds colonization proposals for an available colonization fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet being assigned.</param>
        /// <param name="currentPlanet">Fleet's current planet.</param>
        /// <param name="proposals">Proposal list to update.</param>
        private void AddColonizationOrderProposals(
            AITurnContext context,
            Fleet fleet,
            Planet currentPlanet,
            List<AIProposal> proposals
        )
        {
            if (!CanStartColonizationOrder(context, fleet))
                return;

            foreach (
                Planet targetPlanet in context.Assessment.KnownUncolonizedPlanets.Where(
                    targetPlanet => IsColonyAvailable(context, targetPlanet, fleet)
                )
            )
            {
                proposals.Add(
                    new AIColonizationProposal(
                        fleet,
                        currentPlanet?.InstanceID == targetPlanet.InstanceID
                            ? FleetOrderStatus.Ready
                            : FleetOrderStatus.Staging,
                        targetPlanet
                    )
                );
            }
        }

        /// <summary>
        /// Returns whether a fleet can start a colonization order.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>True when the fleet is available to colonize.</returns>
        private bool CanStartColonizationOrder(AITurnContext context, Fleet fleet)
        {
            return fleet.RoleType == FleetRoleType.Colonization
                && fleet.Movement == null
                && !fleet.IsInCombat
                && fleet.HasOperationalCapitalShips()
                && AIColonizationProposal.FindCarrier(fleet) != null
                && context.Assessment.GetReadyFleetRegimentCount(fleet)
                    >= Math.Max(
                        1,
                        context.Game.Config.AI.FleetDeployment.ColonizationFleetMinimumRegimentCount
                    );
        }

        /// <summary>
        /// Checks whether the fleet can reach a colony without competing with another fleet that can reach it.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="targetPlanet">Target planet.</param>
        /// <param name="candidate">Fleet seeking the colony.</param>
        /// <returns>True when the target is available to this fleet.</returns>
        private static bool IsColonyAvailable(
            AITurnContext context,
            Planet targetPlanet,
            Fleet candidate
        )
        {
            return context.CanPlanFleetTravel(candidate, targetPlanet)
                && (
                    !context.RequiresSplitDeparture(candidate, targetPlanet)
                    || context.CanCarryColonists(candidate, targetPlanet)
                )
                && !context.Assessment.ColonizationOrderedFleets.Any(fleet =>
                    fleet != candidate
                    && fleet.Order?.TargetPlanetId == targetPlanet.InstanceID
                    && fleet.Order.OrderType == FleetOrderType.Colonize
                    && context.CanPlanFleetTravel(fleet, targetPlanet)
                    && context.CanCarryColonists(fleet, targetPlanet)
                );
        }

        /// <summary>
        /// Returns whether a known planet remains eligible for colonization.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True when the planet can be colonized.</returns>
        private static bool IsKnownColonizationTarget(Planet planet)
        {
            return planet?.IsColonized == false
                && !planet.IsDestroyed
                && string.IsNullOrEmpty(planet.GetOwnerInstanceID());
        }

        /// <summary>
        /// Returns the initial status for a new attack order.
        /// </summary>
        /// <param name="currentPlanet">The fleet's current planet.</param>
        /// <param name="targetPlanet">The attack target planet.</param>
        /// <returns>The initial order status.</returns>
        private FleetOrderStatus GetInitialAttackStatus(Planet currentPlanet, Planet targetPlanet)
        {
            return currentPlanet == targetPlanet
                ? FleetOrderStatus.Ready
                : FleetOrderStatus.Staging;
        }

        /// <summary>
        /// Adds transfer proposals that can reinforce an assembling attack fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposals">The proposal list to update.</param>
        private void AddCapitalShipTransferProposals(
            AITurnContext context,
            List<AIProposal> proposals
        )
        {
            Fleet targetFleet = GetCapitalShipTransferTargetFleet(context);
            Planet targetPlanet = GetReinforcementTargetPlanet(context, targetFleet);
            if (!CanReceiveCapitalShipTransfer(context, targetFleet, targetPlanet))
                return;

            foreach (Fleet sourceFleet in context.Assessment.OwnedFleets)
            {
                AddCapitalShipTransferProposals(
                    context,
                    proposals,
                    sourceFleet,
                    targetFleet,
                    targetPlanet
                );
            }
        }

        /// <summary>
        /// Offers the best safe regiment transfer, prioritizing fleets waiting on their ground force.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposals">The proposal list to update.</param>
        private void AddPlanetRegimentTransferProposals(
            AITurnContext context,
            List<AIProposal> proposals
        )
        {
            List<Regiment> spareRegiments = context
                .Assessment.OwnedPlanets.SelectMany(planet =>
                    GetAvailablePlanetRegiments(context, planet)
                )
                .ToList();
            if (spareRegiments.Count == 0)
                return;

            foreach (
                Fleet targetFleet in context
                    .Assessment.AttackOrderedFleets.Where(fleet =>
                        CanReceivePlanetRegimentTransfer(context, fleet)
                    )
                    .OrderByDescending(fleet =>
                        context
                            .GetAttackReadiness(fleet, GetReinforcementTargetPlanet(context, fleet))
                            .FleetReady
                    )
                    .ThenByDescending(fleet =>
                        context.CountCurrentAttackCapabilities(
                            fleet,
                            GetReinforcementTargetPlanet(context, fleet)
                        )
                    )
                    .ThenBy(fleet => fleet.InstanceID)
            )
            {
                Planet targetPlanet = GetReinforcementTargetPlanet(context, targetFleet);
                AITransferUnitProposal best = null;
                double bestScore = 0;
                int bestTransitTicks = int.MaxValue;
                (
                    bool WaitingForRegiments,
                    int RequiredCount,
                    int RequiredStrength
                )? targetRequirements = null;
                foreach (Regiment regiment in spareRegiments)
                {
                    Planet sourcePlanet = regiment.GetParentOfType<Planet>();
                    AITransferUnitProposal proposal = new(
                        sourcePlanet,
                        targetFleet,
                        regiment,
                        targetFleet,
                        targetPlanet
                    );
                    if (
                        !proposal.CanSelect(context)
                        || !context.MovementQueries.TryGetSelectionTransitTicks(
                            new[] { regiment },
                            targetFleet,
                            context.Faction.InstanceID,
                            out int transitTicks
                        )
                    )
                        continue;

                    double score = _scorer.Score(
                        context,
                        proposal,
                        transitTicks,
                        ref targetRequirements
                    );
                    if (
                        score > bestScore
                        || score == bestScore
                            && score > 0
                            && (
                                transitTicks < bestTransitTicks
                                || transitTicks == bestTransitTicks
                                    && string.CompareOrdinal(
                                        proposal.GetSortKey(),
                                        best?.GetSortKey()
                                    ) < 0
                            )
                    )
                    {
                        best = proposal;
                        bestScore = score;
                        bestTransitTicks = transitTicks;
                    }
                }
                if (best != null)
                {
                    proposals.Add(best);
                    return;
                }
            }
        }

        /// <summary>
        /// Returns whether an assembling attack fleet needs ground reinforcements.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>True when a planet regiment can fill an unmet ground requirement.</returns>
        private bool CanReceivePlanetRegimentTransfer(AITurnContext context, Fleet fleet)
        {
            Planet targetPlanet = GetReinforcementTargetPlanet(context, fleet);
            if (
                fleet == null
                || targetPlanet == null
                || fleet.RoleType != FleetRoleType.Battle
                || !context.StrategicPlan.CanReinforce(fleet)
            )
                return false;

            var required = context.GetAttackRegimentRequirements(targetPlanet, fleet, true);
            int currentCount = context.Assessment.GetFleetLoadedRegimentCount(fleet);
            bool needsRegiments =
                currentCount < required.Count
                || context.Assessment.GetProjectedFleetRegimentAttackStrength(fleet)
                    < required.Strength;
            var readiness = context.GetAttackReadiness(fleet, targetPlanet);
            return (needsRegiments || readiness.FleetReady && !readiness.RegimentsReady)
                && fleet.FindShipForRegiment() != null;
        }

        /// <summary>
        /// Returns completed regiments a safe planet can release while retaining ownership and stability.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="planet">The potential source planet.</param>
        /// <returns>The regiments available for transfer.</returns>
        private int GetAvailablePlanetRegimentCount(AITurnContext context, Planet planet)
        {
            if (planet == null || context.Assessment.GetPlanetDefenseThreatStrength(planet) > 0)
                return 0;

            int readyRegimentCount = context
                .Assessment.GetPlanetRegiments(planet)
                .Count(regiment =>
                    regiment.GetOwnerInstanceID() == context.Faction.InstanceID
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                );
            int requiredGarrison = UprisingQueries.CalculateGarrisonRequirement(
                planet,
                context.Faction,
                context.Game.Config.AI.Garrison
            );
            if (
                !planet.IsColonized
                || planet.GetPopularSupport(context.Faction.InstanceID)
                    < context.Game.Config.SupportShift.OwnershipTransferThreshold
            )
                requiredGarrison = Math.Max(1, requiredGarrison);
            return Math.Max(0, readyRegimentCount - requiredGarrison);
        }

        /// <summary>
        /// Returns the strongest completed regiments a selected source planet can spare.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="planet">The selected source planet.</param>
        /// <returns>The regiments available for transfer.</returns>
        private List<Regiment> GetAvailablePlanetRegiments(AITurnContext context, Planet planet)
        {
            int availableCount = GetAvailablePlanetRegimentCount(context, planet);
            return context
                .Assessment.GetPlanetRegiments(planet)
                .Where(regiment =>
                    regiment.GetOwnerInstanceID() == context.Faction.InstanceID
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                )
                .OrderByDescending(regiment => regiment.AttackRating)
                .ThenBy(regiment => regiment.InstanceID)
                .Take(availableCount)
                .ToList();
        }

        /// <summary>
        /// Adds transfer proposals from one source fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposals">The proposal list to update.</param>
        /// <param name="sourceFleet">The fleet that may donate a capital ship.</param>
        /// <param name="targetFleet">The fleet that may receive a capital ship.</param>
        /// <param name="targetPlanet">The target assigned to the receiving fleet.</param>
        private void AddCapitalShipTransferProposals(
            AITurnContext context,
            List<AIProposal> proposals,
            Fleet sourceFleet,
            Fleet targetFleet,
            Planet targetPlanet
        )
        {
            if (!CanDonateCapitalShip(context, sourceFleet, targetFleet))
                return;

            foreach (
                CapitalShip capitalShip in sourceFleet
                    .GetChildren<CapitalShip>()
                    .Where(capitalShip =>
                        CanTransferCapitalShip(
                            context,
                            sourceFleet,
                            targetFleet,
                            targetPlanet,
                            capitalShip
                        )
                    )
                    .OrderByDescending(capitalShip =>
                        GetCapitalShipTransferValue(context, targetFleet, targetPlanet, capitalShip)
                    )
                    .ThenBy(capitalShip => capitalShip.InstanceID)
            )
            {
                proposals.Add(
                    new AITransferUnitProposal(
                        sourceFleet,
                        targetFleet,
                        capitalShip,
                        targetFleet,
                        targetPlanet
                    )
                );
            }
        }

        /// <summary>
        /// Returns the strategic target for a fleet being reinforced.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The fleet target planet, or null.</returns>
        private Planet GetReinforcementTargetPlanet(AITurnContext context, Fleet fleet)
        {
            string targetPlanetId = fleet?.Order?.TargetPlanetId;
            if (string.IsNullOrEmpty(targetPlanetId))
                return null;

            Planet targetPlanet = context.Assessment.GetKnownPlanet(targetPlanetId);
            if (fleet.Order.OrderType == FleetOrderType.Defend)
            {
                return
                    context.Assessment.IsOwnedPlanet(targetPlanet)
                    && context.StrategicPlan.GetDefenseStrength(targetPlanet) > 0
                    ? targetPlanet
                    : null;
            }

            if (fleet.Order.OrderType != FleetOrderType.Attack)
                return null;

            string targetOwnerId = targetPlanet?.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(targetOwnerId) || targetOwnerId == context.Faction.InstanceID)
                return null;

            return targetPlanet;
        }

        /// <summary>
        /// Returns whether a fleet can receive a capital ship transfer.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="targetFleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The fleet attack target.</param>
        /// <returns>True if the fleet can receive a transfer.</returns>
        private bool CanReceiveCapitalShipTransfer(
            AITurnContext context,
            Fleet targetFleet,
            Planet targetPlanet
        )
        {
            if (
                targetFleet == null
                || targetPlanet == null
                || targetFleet.RoleType != FleetRoleType.Battle
                || !context.StrategicPlan.CanReinforce(targetFleet)
            )
                return false;

            if (targetFleet.Order?.OrderType == FleetOrderType.Defend)
            {
                return context.Assessment.IsOwnedPlanet(targetPlanet)
                    && context.Assessment.GetProjectedFleetCombatValue(targetFleet)
                        < context.StrategicPlan.GetDefenseStrength(targetPlanet);
            }

            return targetFleet.Order?.OrderType == FleetOrderType.Attack
                && !WillMeetAttackDemand(context, targetFleet, targetPlanet);
        }

        /// <summary>
        /// Returns the attack fleet most suitable for a capital ship transfer.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>The target fleet, or null.</returns>
        private Fleet GetCapitalShipTransferTargetFleet(AITurnContext context)
        {
            Fleet defenseFleet = context
                .Assessment.OwnedFleets.Where(fleet =>
                    fleet.Order?.OrderType == FleetOrderType.Defend
                )
                .Select(fleet => new
                {
                    Fleet = fleet,
                    TargetPlanet = GetReinforcementTargetPlanet(context, fleet),
                })
                .Where(candidate =>
                    CanReceiveCapitalShipTransfer(context, candidate.Fleet, candidate.TargetPlanet)
                )
                .OrderByDescending(candidate =>
                    AIFleetProductionAllocationScorer.ScoreDefenseNeed(
                        context,
                        candidate.TargetPlanet,
                        context.Assessment.GetReadyFleetCombatValue(candidate.Fleet)
                    )
                )
                .ThenBy(candidate => candidate.Fleet.InstanceID)
                .Select(candidate => candidate.Fleet)
                .FirstOrDefault();
            if (defenseFleet != null)
                return defenseFleet;

            return context
                .Assessment.AttackOrderedFleets.Select(fleet => new
                {
                    Fleet = fleet,
                    TargetPlanet = GetReinforcementTargetPlanet(context, fleet),
                })
                .Where(candidate =>
                    CanReceiveCapitalShipTransfer(context, candidate.Fleet, candidate.TargetPlanet)
                )
                .OrderByDescending(candidate =>
                    context.CountCurrentAttackCapabilities(candidate.Fleet, candidate.TargetPlanet)
                )
                .ThenByDescending(candidate =>
                    context.Assessment.GetPlanetValue(candidate.TargetPlanet)
                )
                .ThenBy(candidate => candidate.Fleet.InstanceID)
                .Select(candidate => candidate.Fleet)
                .FirstOrDefault();
        }

        /// <summary>
        /// Returns whether a source fleet may donate a capital ship.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="sourceFleet">The potential source fleet.</param>
        /// <param name="targetFleet">The potential target fleet.</param>
        /// <returns>True if the source fleet can donate.</returns>
        private bool CanDonateCapitalShip(
            AITurnContext context,
            Fleet sourceFleet,
            Fleet targetFleet
        )
        {
            if (
                sourceFleet == null
                || targetFleet == null
                || sourceFleet == targetFleet
                || sourceFleet.GetOwnerInstanceID() != targetFleet.GetOwnerInstanceID()
                || sourceFleet.Movement != null
                || sourceFleet.IsInCombat
                || sourceFleet.Order != null && sourceFleet.Order.OrderType != FleetOrderType.Defend
            )
                return false;

            if (
                sourceFleet.Order == null
                && CanStartAttackOrder(context, sourceFleet)
                && SelectAttack(
                    context,
                    new[] { sourceFleet },
                    context.Assessment.EnemyPlanets.Where(target =>
                        !context.Assessment.HasAttackFleetForTarget(target, sourceFleet)
                    ),
                    requireReady: true
                ) != null
            )
                return false;

            Planet sourcePlanet = context.Assessment.GetFleetPlanet(sourceFleet);
            return sourcePlanet != null
                && sourcePlanet.GetOwnerInstanceID() == context.Faction.InstanceID;
        }

        /// <summary>
        /// Returns whether a capital ship can reinforce the target fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="sourceFleet">The source fleet.</param>
        /// <param name="targetFleet">The target fleet.</param>
        /// <param name="targetPlanet">The fleet attack target.</param>
        /// <param name="capitalShip">The ship to inspect.</param>
        /// <returns>True if the capital ship can transfer.</returns>
        private bool CanTransferCapitalShip(
            AITurnContext context,
            Fleet sourceFleet,
            Fleet targetFleet,
            Planet targetPlanet,
            CapitalShip capitalShip
        )
        {
            if (
                capitalShip == null
                || capitalShip.Movement != null
                || capitalShip.ManufacturingStatus != ManufacturingStatus.Complete
            )
                return false;

            if (
                !context.StrategicPlan.CanReleaseCapitalShip(
                    sourceFleet,
                    capitalShip,
                    destinationFleet: targetFleet
                )
            )
                return false;

            if (targetFleet.Order?.OrderType == FleetOrderType.Defend)
            {
                return !capitalShip.HasRole(CapitalShipRole.Transport)
                    && context.Assessment.GetProjectedFleetCombatValue(targetFleet)
                        < context.StrategicPlan.GetDefenseStrength(targetPlanet)
                    && context.Assessment.GetProjectedCapitalShipCombatValue(capitalShip) > 0;
            }

            return GetCapitalShipTransferValue(context, targetFleet, targetPlanet, capitalShip) > 0;
        }

        /// <summary>
        /// Returns the benefit of transferring a capital ship to an attack fleet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="targetFleet">The target fleet.</param>
        /// <param name="targetPlanet">The fleet attack target.</param>
        /// <param name="capitalShip">The ship to inspect.</param>
        /// <returns>The transfer value.</returns>
        private double GetCapitalShipTransferValue(
            AITurnContext context,
            Fleet targetFleet,
            Planet targetPlanet,
            CapitalShip capitalShip
        )
        {
            return _scorer.ScoreTransferReadinessGain(
                context,
                targetFleet,
                targetPlanet,
                capitalShip
            );
        }

        /// <summary>
        /// Returns whether a fleet can immediately bombard or assault a hostile planet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The hostile planet.</param>
        /// <returns>True when the fleet can make immediate progress.</returns>
        private static bool CanAdvance(AITurnContext context, Fleet fleet, Planet targetPlanet)
        {
            if (context.CanUseMilitaryBombardment(fleet, targetPlanet))
                return true;
            AIAttackDemand demand = context.GetAttackDemand(targetPlanet, fleet);
            if (demand?.IsAssaultBlockedByShields != false)
                return false;

            int readyCount = context.Assessment.GetReadyFleetRegimentCount(fleet);
            var required = context.GetAttackRegimentRequirements(targetPlanet, fleet);
            return readyCount >= required.Count
                && context.Assessment.GetReadyFleetRegimentAttackStrength(fleet)
                    >= required.Strength
                && context.Assessment.GetPlanetaryAssaultSuccessPercent(fleet, targetPlanet)
                    >= context.Game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultSuccessPercent;
        }

        /// <summary>
        /// Returns whether target shields exceed the fleet's current bombardment strength.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The target planet.</param>
        /// <returns>True when shields block the fleet's assault.</returns>
        private static bool IsBlockedByShields(
            AITurnContext context,
            Fleet fleet,
            Planet targetPlanet
        )
        {
            AIAttackDemand demand = context.GetAttackDemand(targetPlanet, fleet);
            return demand?.IsAssaultBlockedByShields == true
                && context.Assessment.GetFleetBombardmentStrength(fleet)
                    < demand.BombardmentStrength;
        }

        /// <summary>
        /// Returns whether projected fleet capability satisfies the complete target demand.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The target planet.</param>
        /// <returns>True when projected fleet capability satisfies every demand.</returns>
        private static bool WillMeetAttackDemand(
            AITurnContext context,
            Fleet fleet,
            Planet targetPlanet
        )
        {
            AIAttackDemand demand = context.GetAttackDemand(targetPlanet, fleet);
            var required = context.GetAttackRegimentRequirements(targetPlanet, fleet, true);

            if (demand == null || fleet?.GetChildren<CapitalShip>().Any() != true)
                return false;
            var force = context.GetProjectedAttackForce(fleet, targetPlanet);
            return force.Combat > 0
                && force.Combat >= demand.CombatStrength
                && force.Count >= required.Count
                && force.Capacity >= required.Count
                && force.Strength >= required.Strength
                && force.Bombardment >= demand.BombardmentStrength;
        }
    }
}
