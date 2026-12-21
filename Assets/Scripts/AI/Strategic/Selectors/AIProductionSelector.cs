using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Demands;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.AI.Selectors
{
    /// <summary>
    /// Resolves ranked production requests against currently available capacity.
    /// </summary>
    internal sealed class AIProductionSelector
    {
        private const int _buildingEnergyCost = 1;
        private const string _mixedProductType = "*";
        private static readonly AIProductionProposalScorer _scorer = new();
        private readonly AISelectionState _selectionState;
        private readonly Dictionary<string, int> _reservedProducerCapacity = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, string> _selectedProducerProducts = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, string> _currentProducerProducts = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            string,
            Dictionary<BuildingType, int>
        > _reservedDestinationBuildings = new(StringComparer.Ordinal);
        private readonly Dictionary<
            string,
            (BuildingType NextType, double Completion)
        > _sectorDevelopment = new(StringComparer.Ordinal);
        private AIProductionProposalScorer.InfrastructureAssessment _developmentAssessment;
        private readonly Dictionary<string, BuildingType> _reservedFacilityRoles = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            (string PlanetId, BuildingType Type),
            int
        > _selectedFacilityCounts = new();
        private readonly HashSet<string> _drainingProducerStreams = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _continuedBuildingCounts = new(
            StringComparer.Ordinal
        );
        private readonly HashSet<Building> _selectedResourceRetirements = new();
        private int _selectedResourceMaintenanceCost;
        private long _selectedMaterialCost;
        private int _selectedMaintenanceCost;
        private int _selectedPlanetaryStarfighterCount;

        /// <summary>
        /// Creates a production selector backed by the current turn's allocation ledger.
        /// </summary>
        /// <param name="selectionState">Shared typed reservation state.</param>
        internal AIProductionSelector(AISelectionState selectionState)
        {
            _selectionState = selectionState;
        }

        /// <summary>
        /// Resolves a deficit-limited retirement set against current defense commitments.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The assessed retirement alternatives.</param>
        /// <param name="selectedProposal">The ordered executable recovery action.</param>
        /// <returns>True when at least one safe retirement can be selected.</returns>
        internal bool TryResolve(
            AITurnContext context,
            AIMaintenanceRecoveryProposal proposal,
            out AIMaintenanceRecoveryProposal selectedProposal
        )
        {
            selectedProposal = proposal;
            if (!proposal.CanSelect(context))
                return false;
            var remaining = proposal
                .Candidates.SelectMany(candidate => candidate.Contributions)
                .Select(contribution => contribution.Key)
                .Distinct()
                .ToDictionary(
                    need => need,
                    need =>
                        need.Available - _selectionState.GetOrbitalDepartureLoss(need.OrbitalPlanet)
                );
            var choices = proposal
                .Candidates.Where(candidate =>
                    AIMaintenanceRecoveryProposal.CanRetire(context, candidate.Unit)
                    && _selectionState.CanReserve(GetRetirementReservations(candidate.Unit))
                    && CanRetireAfterRelief(candidate.Unit)
                )
                .ToList();
            long needed =
                (long)
                    Math.Max(0, context.Game.Config.AI.Selection.MaintenanceRecovery.TargetHeadroom)
                - ResourceProductionQueries.CalculateMaintenanceHeadroom(
                    context.Game,
                    context.Faction
                );
            var plan = PlanRetirements(context, choices, remaining, needed);
            if (plan.Units.Count == 0)
                return false;
            foreach (var candidate in plan.Units)
            {
                _selectionState.Reserve(GetRetirementReservations(candidate.Unit));
                _selectionState.RecordOrbitalRetirement(candidate);
                ReserveAffectedDefense(context, candidate.Unit);
                if (
                    candidate.Unit is Building building
                    && building.GetParentOfType<Planet>() is Planet planet
                )
                {
                    string key =
                        building.ProductionType == ManufacturingType.Building
                            ? $"production:building:{planet.InstanceID}"
                            : $"production:{building.ProductionType}:{planet.InstanceID}";
                    _reservedProducerCapacity[key] = int.MaxValue;
                }
            }
            selectedProposal = proposal.WithSelection(plan.Units);
            selectedProposal.SetScore(proposal.Score);
            return true;
        }

        /// <summary>
        /// Compares complete and partial retirement sets against the outstanding deficit.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="choices">The legal retirement candidates.</param>
        /// <param name="remaining">The uncommitted supply by requirement.</param>
        /// <param name="needed">The upkeep deficit to close.</param>
        /// <returns>The preferred safe set of retirements.</returns>
        private static (
            List<AIMaintenanceRecoveryProposal.Candidate> Units,
            long Saved,
            double Loss
        ) PlanRetirements(
            AITurnContext context,
            List<AIMaintenanceRecoveryProposal.Candidate> choices,
            Dictionary<AIMaintenanceRecoveryProposal.Requirement, double> remaining,
            long needed
        )
        {
            var initial = new Dictionary<AIMaintenanceRecoveryProposal.Requirement, double>(
                remaining
            );
            (List<AIMaintenanceRecoveryProposal.Candidate> Units, long Saved, double Loss) best =
                GreedyRetirement(context, choices, remaining, needed, null);
            AIMaintenanceRecoveryProposal.Candidate largest = null;
            double largestLoss = double.PositiveInfinity;
            foreach (var candidate in choices)
            {
                int upkeep = candidate.Unit.GetMaintenanceCost();
                double loss = AIProductionProposalScorer.GetRetirementDamage(
                    context,
                    candidate,
                    initial
                );
                if (!double.IsFinite(loss))
                    continue;
                if (
                    upkeep >= needed
                    && PreferRetirementPlan(upkeep, loss, best.Saved, best.Loss, needed)
                )
                    best = (
                        new List<AIMaintenanceRecoveryProposal.Candidate> { candidate },
                        upkeep,
                        loss
                    );
                if (
                    largest == null
                    || upkeep > largest.Unit.GetMaintenanceCost()
                    || upkeep == largest.Unit.GetMaintenanceCost() && loss < largestLoss
                )
                {
                    largest = candidate;
                    largestLoss = loss;
                }
            }
            if (best.Saved < needed && largest != null)
            {
                var retry = GreedyRetirement(context, choices, initial, needed, largest);
                if (PreferRetirementPlan(retry.Saved, retry.Loss, best.Saved, best.Loss, needed))
                    best = retry;
            }
            return best;
        }

        /// <summary>
        /// Adds safe cuts in order of marginal damage per useful point of upkeep recovered.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="choices">The initial retirement candidates.</param>
        /// <param name="remaining">The supply to debit for this run.</param>
        /// <param name="needed">The upkeep deficit to close.</param>
        /// <param name="first">An optional safe first cut.</param>
        /// <returns>The resulting cut set and its total savings and loss.</returns>
        private static (
            List<AIMaintenanceRecoveryProposal.Candidate> Units,
            long Saved,
            double Loss
        ) GreedyRetirement(
            AITurnContext context,
            List<AIMaintenanceRecoveryProposal.Candidate> choices,
            Dictionary<AIMaintenanceRecoveryProposal.Requirement, double> remaining,
            long needed,
            AIMaintenanceRecoveryProposal.Candidate first
        )
        {
            var unselected = new List<AIMaintenanceRecoveryProposal.Candidate>(choices);
            var selected = new List<AIMaintenanceRecoveryProposal.Candidate>();
            long saved = 0;
            double totalLoss = 0;
            while (saved < needed && unselected.Count > 0)
            {
                AIMaintenanceRecoveryProposal.Candidate next = first;
                double nextLoss =
                    first == null
                        ? double.PositiveInfinity
                        : AIProductionProposalScorer.GetRetirementDamage(context, first, remaining);
                double nextRatio = double.PositiveInfinity;
                if (first == null)
                {
                    foreach (var candidate in unselected)
                    {
                        int upkeep = candidate.Unit.GetMaintenanceCost();
                        double loss = AIProductionProposalScorer.GetRetirementDamage(
                            context,
                            candidate,
                            remaining
                        );
                        double ratio = loss / Math.Min(needed - saved, upkeep);
                        if (
                            ratio < nextRatio
                            || ratio == nextRatio
                                && next != null
                                && (
                                    loss < nextLoss
                                    || loss == nextLoss && upkeep < next.Unit.GetMaintenanceCost()
                                )
                        )
                        {
                            next = candidate;
                            nextLoss = loss;
                            nextRatio = ratio;
                        }
                    }
                }
                first = null;
                if (next == null)
                    break;
                selected.Add(next);
                unselected.Remove(next);
                saved += next.Unit.GetMaintenanceCost();
                totalLoss += nextLoss;
                foreach (var contribution in next.Contributions)
                    remaining[contribution.Key] -= contribution.Value;
            }
            return (selected, saved, totalLoss);
        }

        /// <summary>
        /// Prefers greater useful savings, then less strategic loss and less excess upkeep.
        /// </summary>
        /// <param name="saved">Upkeep recovered by the candidate plan.</param>
        /// <param name="loss">Strategic loss from the candidate plan.</param>
        /// <param name="bestSaved">Upkeep recovered by the incumbent.</param>
        /// <param name="bestLoss">Strategic loss from the incumbent.</param>
        /// <param name="needed">The maintenance deficit.</param>
        /// <returns>True when the candidate improves on the incumbent.</returns>
        private static bool PreferRetirementPlan(
            long saved,
            double loss,
            long bestSaved,
            double bestLoss,
            long needed
        )
        {
            long useful = Math.Min(saved, needed);
            long bestUseful = Math.Min(bestSaved, needed);
            return useful > bestUseful
                || useful == bestUseful
                    && (loss < bestLoss || loss == bestLoss && saved < bestSaved);
        }

        /// <summary>
        /// Checks that an accepted relief order does not rely on ground defenses being retired.
        /// </summary>
        /// <param name="unit">The proposed retirement.</param>
        /// <returns>True when the retirement preserves the relief fleet's ground defense assumptions.</returns>
        private bool CanRetireAfterRelief(IManufacturable unit)
        {
            if (!_selectionState.HasOrbitalDepartures)
                return true;
            Planet planet = unit.GetParentOfType<Planet>();
            return _selectionState.GetOrbitalDepartureLoss(planet) == 0
                || !AffectsGroundDefense(unit, planet);
        }

        /// <summary>
        /// Returns whether retirement affects shields or the local garrison.
        /// </summary>
        /// <param name="unit">The retiring unit.</param>
        /// <param name="planet">The containing planet.</param>
        /// <returns>True when a stability or shielding predicate can change.</returns>
        private static bool AffectsGroundDefense(IManufacturable unit, Planet planet) =>
            planet != null
            && (
                unit is Regiment && unit.GetParent() == planet
                || unit is Building building && building.IsPlanetaryShieldGenerator()
            );

        /// <summary>
        /// Prevents departures based on stability or headquarters defense predicates changed by retirement.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="unit">The retiring unit.</param>
        private void ReserveAffectedDefense(AITurnContext context, IManufacturable unit)
        {
            Planet planet = unit.GetParentOfType<Planet>();
            if (
                !(planet?.IsHeadquarters == true && unit is CapitalShip or Starfighter)
                && !AffectsGroundDefense(unit, planet)
            )
                return;
            List<AISelectionReservation> reservations = new();
            foreach (
                Fleet fleet in context
                    .Assessment.GetFriendlyFleets(planet)
                    .Where(fleet => fleet.Movement == null)
            )
            {
                Add(reservations, AISelectionReservationKind.FleetOrder, fleet.InstanceID);
                Add(reservations, AISelectionReservationKind.FleetMovement, fleet.InstanceID);
                Add(
                    reservations,
                    AISelectionReservationKind.ContainerTransferSource,
                    fleet.InstanceID
                );
            }
            _selectionState.Reserve(reservations);
        }

        /// <summary>
        /// Reserves actors and affected containers so later proposals cannot use stale capabilities.
        /// </summary>
        /// <param name="unit">The retiring unit.</param>
        /// <returns>The resources affected by retirement.</returns>
        private static List<AISelectionReservation> GetRetirementReservations(IManufacturable unit)
        {
            List<AISelectionReservation> reservations = new();
            Add(reservations, AISelectionReservationKind.MissionActor, unit.InstanceID);
            Add(reservations, AISelectionReservationKind.UnitTransfer, unit.InstanceID);
            Add(
                reservations,
                AISelectionReservationKind.ContainerTransferSource,
                unit.GetParent()?.InstanceID
            );
            if (unit.GetParentOfType<Fleet>() is Fleet fleet)
            {
                Add(reservations, AISelectionReservationKind.FleetOrder, fleet.InstanceID);
                Add(reservations, AISelectionReservationKind.FleetMovement, fleet.InstanceID);
                Add(reservations, AISelectionReservationKind.FleetAttack, fleet.InstanceID);
                Add(
                    reservations,
                    AISelectionReservationKind.FleetCapitalReinforcement,
                    fleet.InstanceID
                );
            }
            if (unit is Building building)
            {
                Add(
                    reservations,
                    AISelectionReservationKind.ProductionBuildingReplacement,
                    unit.InstanceID
                );
                Add(
                    reservations,
                    AISelectionReservationKind.FacilityAllocation,
                    unit.GetParentOfType<Planet>()?.InstanceID,
                    building.BuildingType.ToString()
                );
            }
            return reservations;
        }

        /// <summary>
        /// Attempts to select a facility-removal proposal.
        /// </summary>
        /// <param name="context">Current AI turn context.</param>
        /// <param name="proposal">Facility-removal proposal.</param>
        /// <returns>True when the proposal is valid and nonconflicting.</returns>
        internal bool TrySelect(AITurnContext context, AIFacilityRemovalProposal proposal)
        {
            List<AISelectionReservation> reservations = GetReservations(proposal);
            IReadOnlyList<Building> resources =
                proposal != null && proposal.ResourceHubType != BuildingType.None
                    ? proposal.GetResourceFacilities(context)
                    : Array.Empty<Building>();
            foreach (Building building in resources)
                Add(
                    reservations,
                    AISelectionReservationKind.ProductionBuildingReplacement,
                    building.InstanceID
                );
            if (!_selectionState.CanReserve(reservations) || proposal?.CanSelect(context) != true)
                return false;

            if (resources.Count > 0)
            {
                ResourceProductionQueries economy = new(context.Game);
                int lostHeadroom = Math.Max(
                    0,
                    economy.GetSummary(context.Faction).MaintenanceHeadroom
                        - economy.GetSummary(context.Faction, resources).MaintenanceHeadroom
                );
                if (
                    context.Assessment.ProjectedMaintenanceHeadroom
                        - _selectedMaintenanceCost
                        - lostHeadroom
                    < context.Game.Config.AI.Selection.MaintenanceHeadroomTarget
                )
                    return false;
                ReserveMaintenanceCost(lostHeadroom);
            }
            _selectionState.Reserve(reservations);
            return true;
        }

        /// <summary>
        /// Attempts to select a headquarters relocation and reserves its destination capacity.
        /// </summary>
        /// <param name="context">Current AI turn context.</param>
        /// <param name="proposal">Headquarters-relocation proposal.</param>
        /// <returns>True when the proposal is valid and nonconflicting.</returns>
        internal bool TrySelect(AITurnContext context, AIHeadquartersRelocationProposal proposal)
        {
            List<AISelectionReservation> reservations = GetReservations(proposal);
            if (!_selectionState.CanReserve(reservations) || proposal?.CanSelect(context) != true)
                return false;

            _selectionState.Reserve(reservations);
            ReserveDestinationEnergy(
                proposal.Destination,
                BuildingType.Headquarters,
                _buildingEnergyCost
            );
            ReserveMaintenanceCost(proposal.MaintenanceHeadroomCost);
            return true;
        }

        /// <summary>
        /// Resolves the first viable producer and quantity without changing global ordering.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The globally ranked production decision.</param>
        /// <param name="selectedProposal">The exact executable manufacturing action.</param>
        /// <returns>True when the production decision has a selectable exact action.</returns>
        internal bool TryResolve(
            AITurnContext context,
            AIManufactureProposal proposal,
            out AIManufactureProposal selectedProposal
        )
        {
            if (proposal.CapitalShipChoices.Count > 0)
            {
                AIProductionDemand remaining = _selectionState.GetRemainingFleetDemand(
                    context,
                    proposal.Demand
                );
                var requirement = remaining
                    .GetCapitalShipRequirements(context.Assessment)
                    .FirstOrDefault(item => item.Deficit > 0);
                if (requirement.Contribution == null)
                {
                    selectedProposal = proposal;
                    return false;
                }
                if (requirement.Contribution((CapitalShip)proposal.Product.GetReference()) <= 0)
                    return TryCreateNextProductionProposal(context, proposal, out selectedProposal);
            }
            int equivalentProducerCount = proposal.ManufacturingCount;
            if (TryResolveProducer(context, proposal, out selectedProposal))
                return true;

            if (proposal.CarriesReducedCountAcrossAlternatives)
                equivalentProducerCount = selectedProposal.ManufacturingCount;

            foreach (AIManufactureProposal alternative in proposal.ProducerAlternatives)
            {
                AIManufactureProposal candidate = alternative;
                if (
                    proposal.CarriesReducedCountAcrossAlternatives
                    && equivalentProducerCount < candidate.ManufacturingCount
                )
                    candidate = alternative.WithManufacturingCount(equivalentProducerCount);
                if (TryResolveProducer(context, candidate, out selectedProposal))
                    return true;

                if (proposal.CarriesReducedCountAcrossAlternatives)
                    equivalentProducerCount = selectedProposal.ManufacturingCount;
            }

            if (
                proposal.CapitalShipChoices.Count > 0
                && TryCreateNextProductionProposal(context, proposal, out selectedProposal)
            )
                return true;
            selectedProposal = proposal;
            return false;
        }

        /// <summary>
        /// Selects another available producer for an uncovered construction or fleet requirement.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="request">The original product and producer alternatives.</param>
        /// <param name="next">The next independently selected and scored production request.</param>
        /// <returns>True when an available producer can fill the remaining requirement.</returns>
        internal bool TryCreateNextProductionProposal(
            AITurnContext context,
            AIManufactureProposal request,
            out AIManufactureProposal next
        )
        {
            next = null;
            if (request.Demand.Kind == AIProductionDemandKind.ConstructionFacility)
            {
                AIManufactureProposal[] producers = new[] { request }
                    .Concat(request.ProducerAlternatives)
                    .Where(candidate => CanSelect(context, candidate))
                    .ToArray();
                foreach (AIManufactureProposal candidate in producers)
                    candidate.SetScore(_scorer.Score(context, candidate));
                producers = producers.OrderByDescending(candidate => candidate.Score).ToArray();
                if (producers.Length == 0)
                    return false;
                next = new AIManufactureProposal(producers);
                next.SetScore(producers[0].Score);
                return true;
            }

            if (request.CapitalShipChoices.Count == 0)
                return false;
            AIProductionDemand remaining = _selectionState.GetRemainingFleetDemand(
                context,
                request.Demand
            );
            foreach (var requirement in remaining.GetCapitalShipRequirements(context.Assessment))
            {
                if (requirement.Deficit <= 0)
                    continue;
                List<AIManufactureProposal> eligible = new();
                foreach (AIManufactureProposal choice in request.CapitalShipChoices)
                {
                    if (requirement.Contribution((CapitalShip)choice.Product.GetReference()) <= 0)
                        continue;
                    AIManufactureProposal[] producers = new[] { choice }
                        .Concat(choice.ProducerAlternatives)
                        .Where(candidate => CanSelect(context, candidate))
                        .ToArray();
                    if (producers.Length > 0)
                        eligible.Add(
                            new AIManufactureProposal(
                                producers,
                                capitalShipChoices: request.CapitalShipChoices
                            )
                        );
                }
                if (eligible.Count == 0)
                    continue;
                int preferredInterdiction = context
                    .Game
                    .Config
                    .AI
                    .Selection
                    .PreferredInterdictionCountPerFleet;
                int committedInterdiction = _selectionState
                    .GetCommittedFleetHulls(request.Demand.DestinationFleet)
                    .Count(hull => hull.HasGravityWell);
                if (
                    preferredInterdiction > 0
                    && context.Assessment.GetProjectedFleetInterdictionCount(
                        request.Demand.DestinationFleet
                    ) + committedInterdiction
                        >= preferredInterdiction
                    && eligible.Any(choice =>
                        !((CapitalShip)choice.Product.GetReference()).HasGravityWell
                    )
                )
                    eligible.RemoveAll(choice =>
                        ((CapitalShip)choice.Product.GetReference()).HasGravityWell
                    );
                next = eligible[context.Random.NextInt(0, eligible.Count)];
                AIManufactureProposal scored = new(
                    remaining,
                    next.ProducerPlanet,
                    next.Product,
                    true
                );
                next.SetScore(_scorer.Score(context, scored));
                return true;
            }
            return false;
        }

        /// <summary>
        /// Scores a resolved fallback after shared resources have been reserved.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The globally ranked production decision.</param>
        /// <param name="selectedProposal">The selected exact action.</param>
        internal void ScoreResolved(
            AITurnContext context,
            AIProposal proposal,
            AIProposal selectedProposal
        )
        {
            if (
                selectedProposal is AIManufactureProposal selectedManufactureProposal
                && !ReferenceEquals(selectedProposal, proposal)
            )
                selectedManufactureProposal.SetScore(
                    _scorer.Score(context, selectedManufactureProposal)
                );
        }

        /// <summary>
        /// Reserves production resources consumed by an accepted manufacturing action.
        /// </summary>
        /// <param name="proposal">The accepted manufacturing action.</param>
        internal void Reserve(AIManufactureProposal proposal)
        {
            _selectionState.Reserve(GetReservations(proposal));
            ReserveProducerCapacity(proposal);
            ReserveDestinationEnergy(proposal);
            ReserveFacilityRole(proposal);
            _selectedMaintenanceCost +=
                proposal.GetMaintenanceCost() - proposal.ReplacedMaintenanceCost;
            if (proposal.Demand?.Kind == AIProductionDemandKind.PlanetaryStarfighterReserve)
                _selectedPlanetaryStarfighterCount += proposal.GetManufacturingCount();
            if (
                proposal.Demand?.Kind == AIProductionDemandKind.FleetCapitalShip
                && proposal.Demand.DestinationFleet is Fleet fleet
                && proposal.Product.GetReference() is CapitalShip hull
            )
            {
                _selectionState.ReserveFleetHull(fleet, hull);
            }
        }

        /// <summary>
        /// Reserves production claims and the exact joint resource-retirement budget.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The accepted manufacturing action.</param>
        internal void Reserve(AITurnContext context, AIManufactureProposal proposal)
        {
            List<Building> resources = GetResourceRetirementUnion(proposal);
            int resourceCost = context.StrategicPlan.GetResourceReclamationMaintenanceCost(
                resources
            );
            long maintenance =
                (long)_selectedMaintenanceCost
                + GetProductMaintenanceCost(proposal)
                + resourceCost
                - _selectedResourceMaintenanceCost;
            long materials = GetNewMaterialCommitment(proposal);
            Reserve(proposal);
            _selectedMaintenanceCost = (int)Math.Clamp(maintenance, int.MinValue, int.MaxValue);
            _selectedResourceRetirements.UnionWith(resources);
            _selectedResourceMaintenanceCost = resourceCost;
            _selectedMaterialCost += materials;
        }

        /// <summary>
        /// Returns whether an exact manufacturing action fits its maintenance reserve.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The exact manufacturing action.</param>
        /// <returns>True when the action can reserve its maintenance cost.</returns>
        internal bool CanReserve(AITurnContext context, AIManufactureProposal proposal)
        {
            return _selectionState.CanReserve(GetReservations(proposal, shareConstruction: true))
                && (proposal.IsContinuation || !WouldExceedMaintenanceHeadroom(context, proposal))
                && CanFundResourceRetirements(context, proposal)
                && CanReserveIdleShipyardCapacity(context, proposal)
                && CanReserveFacilityRole(context, proposal);
        }

        /// <summary>
        /// Orders competing fleet production by campaign priority, then by each request's score.
        /// </summary>
        /// <param name="context">The faction turn containing ranked fleet needs.</param>
        /// <param name="proposals">Globally ranked proposals to order without moving other domains.</param>
        internal static void OrderFleetProduction(
            AITurnContext context,
            IList<AIProposal> proposals
        )
        {
            if (context?.FleetProductionPriorities.Count is null or 0)
                return;

            Dictionary<string, int> ranks = context
                .FleetProductionPriorities.Select((fleet, index) => (fleet, index))
                .ToDictionary(item => item.fleet.InstanceID, item => item.index);
            foreach (
                IGrouping<AIProposalPriority, int> group in Enumerable
                    .Range(0, proposals.Count)
                    .Where(index => IsFleetProductionRequest(proposals[index]))
                    .GroupBy(index => proposals[index].Priority)
            )
            {
                int[] slots = group.ToArray();
                AIProposal[] ordered = slots
                    .Select(index => proposals[index])
                    .OrderBy(proposal =>
                        ((AIManufactureProposal)proposal).Demand.DestinationFleet is Fleet fleet
                        && ranks.TryGetValue(fleet.InstanceID, out int rank)
                            ? rank
                            : int.MaxValue
                    )
                    .ThenByDescending(proposal => proposal.Score)
                    .ThenBy(proposal =>
                        ((AIManufactureProposal)proposal).Demand.Kind
                        == AIProductionDemandKind.FleetCapitalShip
                            ? 0
                            : 1
                    )
                    .ToArray();
                for (int index = 0; index < slots.Length; index++)
                    proposals[slots[index]] = ordered[index];
            }
        }

        /// <summary>
        /// Orders industrial choices by scored value, using hub progress to break ties.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposals">Ranked proposals whose unrelated domain positions are preserved.</param>
        /// <returns>The proposals with industrial slots ordered by utility and then hub progress.</returns>
        internal List<AIProposal> OrderInfrastructureProduction(
            AITurnContext context,
            IEnumerable<AIProposal> proposals
        )
        {
            List<AIProposal> ordered = proposals.ToList();
            Dictionary<AIProposal, (bool NextStep, double Investment)> priorities = new();
            var infrastructure = context.InfrastructureScoring;
            if (!ReferenceEquals(_developmentAssessment, infrastructure))
            {
                _developmentAssessment = infrastructure;
                _sectorDevelopment.Clear();
            }
            foreach (AIManufactureProposal proposal in ordered.OfType<AIManufactureProposal>())
            {
                if (
                    proposal.Demand?.Kind
                        is not (
                            AIProductionDemandKind.ConstructionFacility
                            or AIProductionDemandKind.Shipyard
                        )
                    || proposal.Demand.DestinationPlanet is not Planet destination
                )
                    continue;

                string sectorId = context.Assessment.GetPlanetSystemId(destination);
                if (!_sectorDevelopment.TryGetValue(sectorId, out var step))
                {
                    step = context.StrategicPlan.GetInfrastructureDevelopmentStep(
                        destination,
                        _reservedDestinationBuildings,
                        infrastructure.GetColonizedSectorPlanets(sectorId)
                    );
                    _sectorDevelopment.Add(sectorId, step);
                }
                bool nextStep =
                    proposal.Demand.InfrastructureHubIndex == 0
                    && proposal.Demand.BuildingType == step.NextType;
                double progress = nextStep ? step.Completion : 0;
                double localGrowth = nextStep
                    ? Math.Clamp(
                        AIUtility.Evaluate(
                            AIProductionProposalScorer.GetLocalConstructionGrowth(
                                context,
                                proposal
                            ),
                            context
                                .Game
                                .Config
                                .AI
                                .Selection
                                .ProductionUtility
                                .LocalConstructionGrowth
                        ),
                        0,
                        1
                    )
                    : 0;
                double availabilityCost = AIUtility.Evaluate(
                    infrastructure.GetFacilityAvailability(proposal),
                    context.Game.Config.AI.Selection.ProductionUtility.FacilityAvailability
                );
                priorities.Add(
                    proposal,
                    (nextStep, progress + (1 - progress) * localGrowth - availabilityCost)
                );
            }

            foreach (
                IGrouping<AIProposalPriority, int> group in Enumerable
                    .Range(0, ordered.Count)
                    .Where(index => priorities.ContainsKey(ordered[index]))
                    .GroupBy(index => ordered[index].Priority)
            )
            {
                int[] slots = group.ToArray();
                AIProposal[] ranked = slots
                    .Select(index => ordered[index])
                    .OrderByDescending(proposal => proposal.Score)
                    .ThenByDescending(proposal => priorities[proposal].NextStep)
                    .ThenByDescending(proposal => priorities[proposal].Investment)
                    .ToArray();
                for (int index = 0; index < slots.Length; index++)
                    ordered[slots[index]] = ranked[index];
            }
            return ordered;
        }

        /// <summary>
        /// Identifies manufacturing actions competing to assemble an attack fleet.
        /// </summary>
        /// <param name="proposal">The globally ranked action.</param>
        /// <returns>True for battle fleet reinforcement and new fleet seeds.</returns>
        private static bool IsFleetProductionRequest(AIProposal proposal)
        {
            if (proposal is not AIManufactureProposal manufacture)
                return false;
            AIProductionDemand demand = manufacture.Demand;
            return demand?.Kind
                    is AIProductionDemandKind.FleetSeedCapitalShip
                        or AIProductionDemandKind.ColonizationFleetSeedCapitalShip
                || demand?.Kind
                    is AIProductionDemandKind.FleetCapitalShip
                        or AIProductionDemandKind.FleetStarfighter
                        or AIProductionDemandKind.FleetRegiment
                    && demand.DestinationFleet?.RoleType == FleetRoleType.Battle
                    && demand.DestinationFleet.Order?.OrderType != FleetOrderType.Defend;
        }

        /// <summary>
        /// Returns whether opportunistic fighter work fits the faction-wide concurrency limit.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when the proposal is not opportunistic or a filler slot remains.</returns>
        private bool CanReserveIdleShipyardCapacity(
            AITurnContext context,
            AIManufactureProposal proposal
        )
        {
            if (proposal?.Demand?.UsesIdleShipyardCapacity != true)
                return true;

            int limit = context.Game.Config.AI.Infrastructure.IdleShipyardFighterReserveCount;
            return context.Assessment.UnfinishedPlanetStarfighterCount
                    + _selectedPlanetaryStarfighterCount
                    + proposal.GetManufacturingCount()
                <= limit;
        }

        /// <summary>
        /// Resolves whether one exact producer can accept the requested item.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The exact-producer manufacturing option.</param>
        /// <param name="selectedProposal">The exact manufacturing action.</param>
        /// <returns>True when at least one item is selectable.</returns>
        private bool TryResolveProducer(
            AITurnContext context,
            AIManufactureProposal proposal,
            out AIManufactureProposal selectedProposal
        )
        {
            selectedProposal = proposal;
            return proposal.GetManufacturingCount() > 0
                && CanSelect(context, proposal)
                && (
                    proposal.Demand.Kind != AIProductionDemandKind.ColonizationFleetSeedCapitalShip
                    || CanReserve(context, proposal)
                );
        }

        /// <summary>
        /// Returns whether a manufacturing action is currently feasible.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when its claims and production resources are available.</returns>
        private bool CanSelect(AITurnContext context, AIManufactureProposal proposal)
        {
            return proposal?.CanSelect(context) == true
                && CanReplaceCurrentOrder(context, proposal)
                && FillsUncommittedFleetNeed(context, proposal)
                && _selectionState.CanReserve(GetReservations(proposal, shareConstruction: true))
                && HasProducerCapacity(proposal)
                && GetAvailableDestinationEnergy(context, proposal)
                    >= proposal.GetManufacturingCount()
                && CanReserveFacilityRole(context, proposal)
                && ContinuesProductionStream(proposal);
        }

        /// <summary>
        /// Compares an incoming request with useful work already occupying its producer.
        /// </summary>
        /// <param name="context">The turn containing the current production needs.</param>
        /// <param name="proposal">The exact incoming manufacturing action.</param>
        /// <returns>True when the incoming work outranks the current order.</returns>
        private bool CanReplaceCurrentOrder(AITurnContext context, AIManufactureProposal proposal)
        {
            IManufacturable current = proposal.CurrentOrder;
            if (current == null || proposal.IsContinuation)
                return true;
            double score = _scorer.Score(context, proposal);
            if (
                proposal.Priority < AIProposalPriority.Mandatory
                && score <= context.Game.Config.AI.Selection.MinimumSelectableScore
            )
                return false;
            AIProductionDemand demand = context.GetCurrentProductionDemand(current);
            if (demand == null)
                return true;
            AIManufactureProposal continuation = new AIManufactureProposal(
                demand,
                proposal.ProducerPlanet,
                new Technology(current),
                false
            );
            return proposal.Priority > continuation.Priority
                || proposal.Priority == continuation.Priority
                    && score > _scorer.Score(context, continuation);
        }

        /// <summary>
        /// Rejects hulls whose useful contribution is already covered by this turn's accepted orders.
        /// </summary>
        /// <param name="context">The faction turn supplying consistent combat valuations.</param>
        /// <param name="proposal">The exact hull and producer under consideration.</param>
        /// <returns>True when the hull satisfies at least one outstanding capability.</returns>
        private bool FillsUncommittedFleetNeed(
            AITurnContext context,
            AIManufactureProposal proposal
        )
        {
            AIProductionDemand demand = proposal.Demand;
            if (
                demand?.Kind != AIProductionDemandKind.FleetCapitalShip
                || demand.DestinationFleet == null
                || proposal.Product.GetReference() is not CapitalShip hull
            )
                return true;

            return _selectionState.FillsFleetNeed(context, demand, hull);
        }

        /// <summary>
        /// Checks the destination's facility role and remaining declared construction-hub target.
        /// </summary>
        /// <param name="context">The turn containing allocated industrial hub targets.</param>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when the facility fits its declared target and preserves the destination role.</returns>
        private bool CanReserveFacilityRole(AITurnContext context, AIManufactureProposal proposal)
        {
            if (
                proposal?.IsProductionFacilityExpansion != true
                || proposal.Destination is not Planet destination
            )
                return true;

            int target = context.StrategicPlan.GetAllocatedInfrastructureTarget(
                destination,
                proposal.Demand.BuildingType
            );
            if (
                proposal.Demand.Kind == AIProductionDemandKind.ConstructionFacility
                && target > 0
                && !proposal.ContinuesExistingOrder
            )
            {
                _selectedFacilityCounts.TryGetValue(
                    (destination.InstanceID, proposal.Demand.BuildingType),
                    out int selected
                );
                if (
                    destination.GetTotalBuildingTypeCount(proposal.Demand.BuildingType)
                        + selected
                        + proposal.GetManufacturingCount()
                    > target
                )
                    return false;
            }

            return !_reservedFacilityRoles.TryGetValue(
                    destination.InstanceID,
                    out BuildingType role
                )
                || role == proposal.Demand.BuildingType;
        }

        /// <summary>
        /// Reserves a destination planet for the selected production-facility category.
        /// </summary>
        /// <param name="proposal">The selected manufacturing action.</param>
        private void ReserveFacilityRole(AIManufactureProposal proposal)
        {
            if (
                proposal?.IsProductionFacilityExpansion == true
                && proposal.Destination is Planet destination
            )
            {
                _reservedFacilityRoles[destination.InstanceID] = proposal.Demand.BuildingType;
                if (!proposal.ContinuesExistingOrder)
                {
                    var key = (destination.InstanceID, proposal.Demand.BuildingType);
                    _selectedFacilityCounts.TryGetValue(key, out int count);
                    _selectedFacilityCounts[key] = count + proposal.GetManufacturingCount();
                }
            }
        }

        /// <summary>
        /// Returns whether the selected producer has capacity remaining this turn.
        /// </summary>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when the producer has unreserved capacity.</returns>
        private bool HasProducerCapacity(AIManufactureProposal proposal)
        {
            return proposal.IsContinuation
                || !_reservedProducerCapacity.ContainsKey(proposal.GetProducerCapacityKey());
        }

        /// <summary>
        /// Returns whether a proposal preserves the producer's current product stream.
        /// </summary>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when the stream is idle or already produces the proposed item.</returns>
        private bool ContinuesProductionStream(AIManufactureProposal proposal)
        {
            string capacityKey = proposal.GetProducerCapacityKey();
            string proposedTypeId = proposal.Product?.GetReference()?.GetTypeID();
            if (string.IsNullOrEmpty(proposedTypeId))
                return false;

            if (_selectedProducerProducts.TryGetValue(capacityKey, out string selectedTypeId))
                return selectedTypeId == proposedTypeId;
            if (proposal.CurrentOrder != null)
                return true;
            if (_drainingProducerStreams.Contains(capacityKey))
                return false;

            string currentTypeId = GetCurrentProductTypeId(proposal, capacityKey);
            if (string.IsNullOrEmpty(currentTypeId) || currentTypeId == proposedTypeId)
                return true;

            _drainingProducerStreams.Add(capacityKey);
            return false;
        }

        /// <summary>
        /// Returns the product type currently queued by a producer stream.
        /// </summary>
        /// <param name="proposal">A proposal targeting the producer stream.</param>
        /// <param name="capacityKey">The producer stream key.</param>
        /// <returns>The queued type, an empty value, or the mixed-type marker.</returns>
        private string GetCurrentProductTypeId(AIManufactureProposal proposal, string capacityKey)
        {
            if (_currentProducerProducts.TryGetValue(capacityKey, out string currentTypeId))
                return currentTypeId;

            currentTypeId = string.Empty;
            if (
                proposal
                    .ProducerPlanet.GetManufacturingQueue()
                    .TryGetValue(proposal.Demand.ManufacturingType, out List<IManufacturable> queue)
                && queue != null
            )
            {
                foreach (IManufacturable item in queue)
                {
                    string itemTypeId = item?.GetTypeID();
                    if (string.IsNullOrEmpty(currentTypeId))
                    {
                        currentTypeId = itemTypeId ?? string.Empty;
                        continue;
                    }

                    if (currentTypeId != itemTypeId)
                    {
                        currentTypeId = _mixedProductType;
                        break;
                    }
                }
            }

            _currentProducerProducts.Add(capacityKey, currentTypeId);
            return currentTypeId;
        }

        /// <summary>
        /// Reserves the producer capacity consumed by an accepted action.
        /// </summary>
        /// <param name="proposal">The accepted manufacturing action.</param>
        private void ReserveProducerCapacity(AIManufactureProposal proposal)
        {
            string capacityKey = proposal.GetProducerCapacityKey();
            _selectedProducerProducts[capacityKey] = proposal.Product.GetReference().GetTypeID();
            if (proposal.IsContinuation)
                return;
            _reservedProducerCapacity[capacityKey] = int.MaxValue;
        }

        /// <summary>
        /// Returns destination energy remaining after accepted building actions.
        /// </summary>
        /// <param name="context">The current turn's finished layout allocations.</param>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>Remaining energy, or an unbounded value for non-building work.</returns>
        private int GetAvailableDestinationEnergy(
            AITurnContext context,
            AIManufactureProposal proposal
        )
        {
            if (proposal.IsContinuation)
                return int.MaxValue;
            if (
                proposal?.Product?.GetReference() is not Building building
                || proposal.Demand?.Kind == AIProductionDemandKind.BuildingUpgrade
                || proposal.Destination is not Planet destination
            )
                return int.MaxValue;

            _reservedDestinationBuildings.TryGetValue(
                destination.InstanceID,
                out var selectedBuildings
            );
            int reserved =
                (selectedBuildings?.Values.Sum() ?? 0)
                - (
                    _continuedBuildingCounts.TryGetValue(destination.InstanceID, out int continued)
                        ? continued
                        : 0
                );
            int actualAvailable =
                destination.GetAvailableEnergy(proposal.ReleasedDestinationSpace) - reserved;
            int plannedAvailable = context.StrategicPlan.GetAvailableConstructionSpace(
                destination,
                building.BuildingType,
                proposal.Demand.IsEmergencyDefense,
                selectedBuildings
            );
            return Math.Max(0, Math.Min(actualAvailable, plannedAvailable));
        }

        /// <summary>
        /// Reserves destination energy consumed by an accepted building action.
        /// </summary>
        /// <param name="proposal">The accepted manufacturing action.</param>
        private void ReserveDestinationEnergy(AIManufactureProposal proposal)
        {
            if (
                proposal.Product?.GetReference() is not Building building
                || proposal.Demand?.Kind == AIProductionDemandKind.BuildingUpgrade
                || proposal.Destination is not Planet destination
            )
                return;

            ReserveDestinationEnergy(
                destination,
                building.BuildingType,
                proposal.GetManufacturingCount()
            );
            if (proposal.IsContinuation)
            {
                _continuedBuildingCounts.TryGetValue(destination.InstanceID, out int count);
                _continuedBuildingCounts[destination.InstanceID] =
                    count + proposal.GetManufacturingCount();
            }
        }

        /// <summary>
        /// Reserves building slots of one type at a destination planet.
        /// </summary>
        /// <param name="destination">Planet whose building capacity is reserved.</param>
        /// <param name="buildingType">The building type occupying the slots.</param>
        /// <param name="count">Number of building slots to reserve.</param>
        private void ReserveDestinationEnergy(
            Planet destination,
            BuildingType buildingType,
            int count
        )
        {
            if (
                !_reservedDestinationBuildings.TryGetValue(
                    destination.InstanceID,
                    out var buildings
                )
            )
            {
                buildings = new Dictionary<BuildingType, int>();
                _reservedDestinationBuildings.Add(destination.InstanceID, buildings);
            }
            buildings.TryGetValue(buildingType, out int reserved);
            buildings[buildingType] = reserved + count;
            if (buildingType is BuildingType.ConstructionFacility or BuildingType.Shipyard)
                _sectorDevelopment.Remove(
                    destination.GetParentOfType<PlanetSector>()?.InstanceID ?? string.Empty
                );
        }

        /// <summary>
        /// Reserves maintenance headroom consumed by an accepted action.
        /// </summary>
        /// <param name="maintenanceCost">The non-negative maintenance cost to reserve.</param>
        private void ReserveMaintenanceCost(int maintenanceCost)
        {
            long reserved = (long)_selectedMaintenanceCost + Math.Max(0, maintenanceCost);
            _selectedMaintenanceCost = (int)Math.Min(int.MaxValue, reserved);
        }

        /// <summary>
        /// Returns whether an action would exceed its maintenance reserve.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <param name="proposal">The manufacturing action to inspect.</param>
        /// <returns>True when the action exceeds its required reserve.</returns>
        private bool WouldExceedMaintenanceHeadroom(
            AITurnContext context,
            AIManufactureProposal proposal
        )
        {
            if (proposal.Demand?.RestoresMaintenanceCapacity == true)
                return false;

            List<Building> resources = GetResourceRetirementUnion(proposal);
            long maintenanceCost =
                GetProductMaintenanceCost(proposal)
                + context.StrategicPlan.GetResourceReclamationMaintenanceCost(resources)
                - _selectedResourceMaintenanceCost;
            if (proposal.GetMaintenanceCost() <= 0 && maintenanceCost <= 0)
                return false;

            long projectedHeadroom =
                (long)context.Assessment.ProjectedMaintenanceHeadroom
                - _selectedMaintenanceCost
                - maintenanceCost;
            return projectedHeadroom < proposal.GetMinimumMaintenanceHeadroom(context);
        }

        /// <summary>
        /// Checks products and resource retirements as one accepted transaction.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The next manufacturing action.</param>
        /// <returns>True when no retirement is involved or the joint economy stays funded.</returns>
        private bool CanFundResourceRetirements(
            AITurnContext context,
            AIManufactureProposal proposal
        )
        {
            List<Building> resources = GetResourceRetirementUnion(proposal);
            return resources.Count == 0
                || context.StrategicPlan.CanFundResourceReclamation(
                    resources,
                    (long)_selectedMaintenanceCost
                        - _selectedResourceMaintenanceCost
                        + GetProductMaintenanceCost(proposal),
                    _selectedMaterialCost + GetNewMaterialCommitment(proposal)
                );
        }

        /// <summary>
        /// Combines accepted retirements with those actually executed by a new order.
        /// </summary>
        /// <param name="proposal">The next manufacturing action.</param>
        /// <returns>The distinct resource facilities removed by the combined transaction.</returns>
        private List<Building> GetResourceRetirementUnion(AIManufactureProposal proposal)
        {
            return proposal.ContinuesExistingOrder
                ? _selectedResourceRetirements.ToList()
                : _selectedResourceRetirements
                    .Concat(proposal.ResourcesToReclaim)
                    .Distinct()
                    .ToList();
        }

        /// <summary>
        /// Returns the product's net upkeep without independently priced resource losses.
        /// </summary>
        /// <param name="proposal">The manufacturing action being funded.</param>
        /// <returns>New product upkeep after completed-facility and pending-order credits.</returns>
        private static long GetProductMaintenanceCost(AIManufactureProposal proposal)
        {
            return proposal.ContinuesExistingOrder
                ? 0
                : (long)proposal.GetMaintenanceCost()
                    - proposal.ResourceMaintenanceCost
                    - proposal.ReplacedMaintenanceCost;
        }

        /// <summary>
        /// Counts full material costs newly committed by a manufacturing action.
        /// </summary>
        /// <param name="proposal">The manufacturing action being funded.</param>
        /// <returns>The new material commitment, or zero for an existing order.</returns>
        private static long GetNewMaterialCommitment(AIManufactureProposal proposal)
        {
            return proposal.ContinuesExistingOrder
                ? 0
                : (long)(proposal.Product?.GetReference()?.ConstructionCost ?? 0)
                    * proposal.GetManufacturingCount();
        }

        /// <summary>
        /// Returns typed reservations for a production proposal.
        /// </summary>
        /// <param name="proposal">Production proposal to inspect.</param>
        /// <param name="shareConstruction">Whether another producer may expand a construction hub already claimed this turn.</param>
        /// <returns>Reservations required by the proposal.</returns>
        private List<AISelectionReservation> GetReservations(
            AIProposal proposal,
            bool shareConstruction = false
        )
        {
            List<AISelectionReservation> reservations = new();
            if (proposal is AIFacilityRemovalProposal removal)
            {
                Add(
                    reservations,
                    AISelectionReservationKind.FacilityAllocation,
                    removal.Planet?.InstanceID,
                    removal.BuildingType.ToString()
                );
                return reservations;
            }

            if (proposal is AIHeadquartersRelocationProposal relocation)
            {
                Add(
                    reservations,
                    AISelectionReservationKind.FacilityAllocation,
                    relocation.Destination?.InstanceID,
                    relocation.BuildingToRemove?.GetBuildingType().ToString()
                );
                Add(
                    reservations,
                    AISelectionReservationKind.ProductionBuildingReplacement,
                    relocation.BuildingToRemove?.InstanceID
                );
                foreach (Fleet fleet in relocation.DefensiveFleets)
                {
                    Add(reservations, AISelectionReservationKind.FleetOrder, fleet.InstanceID);
                    Add(reservations, AISelectionReservationKind.FleetMovement, fleet.InstanceID);
                }
                Add(
                    reservations,
                    AISelectionReservationKind.MissionActor,
                    relocation.EspionageAgent?.InstanceID
                );
                Add(
                    reservations,
                    AISelectionReservationKind.Mission,
                    relocation.EspionageMission?.InstanceID
                );
                return reservations;
            }

            if (proposal is not AIManufactureProposal manufacture)
                return reservations;

            foreach (Building resource in manufacture.ResourcesToReclaim)
                Add(
                    reservations,
                    AISelectionReservationKind.ProductionBuildingReplacement,
                    resource.InstanceID
                );

            if (manufacture.Demand != null && !manufacture.DistributesDemand)
                Add(
                    reservations,
                    AISelectionReservationKind.ProductionDemand,
                    manufacture.Demand.Id
                );
            if (manufacture.ProducerPlanet != null)
                Add(
                    reservations,
                    AISelectionReservationKind.ManufacturingLane,
                    manufacture.GetProducerCapacityKey()
                );
            if (
                manufacture.Product?.GetReference() is Building building
                && manufacture.Destination is Planet destinationPlanet
                && building.GetBuildingType()
                    is BuildingType.Shipyard
                        or BuildingType.ConstructionFacility
                && !(
                    shareConstruction
                    && manufacture.Demand.Kind == AIProductionDemandKind.ConstructionFacility
                    && _reservedFacilityRoles.TryGetValue(
                        destinationPlanet.InstanceID,
                        out var role
                    )
                    && role == BuildingType.ConstructionFacility
                )
            )
                Add(
                    reservations,
                    AISelectionReservationKind.FacilityAllocation,
                    destinationPlanet.InstanceID,
                    building.GetBuildingType().ToString()
                );
            Add(
                reservations,
                AISelectionReservationKind.ProductionBuildingReplacement,
                manufacture.Demand?.BuildingToReplace?.InstanceID
            );
            if (manufacture.Destination is Fleet destinationFleet && !manufacture.DistributesDemand)
            {
                Add(
                    reservations,
                    AISelectionReservationKind.FleetReinforcement,
                    destinationFleet.InstanceID,
                    manufacture.Demand?.Kind.ToString()
                );
                if (manufacture.Demand?.Kind == AIProductionDemandKind.FleetCapitalShip)
                    Add(
                        reservations,
                        AISelectionReservationKind.FleetCapitalReinforcement,
                        destinationFleet.InstanceID
                    );
            }
            if (
                manufacture.Demand?.Kind
                is AIProductionDemandKind.FleetSeedCapitalShip
                    or AIProductionDemandKind.ColonizationFleetSeedCapitalShip
            )
                Add(
                    reservations,
                    AISelectionReservationKind.FleetCreation,
                    manufacture.Destination?.GetOwnerInstanceID()
                );
            return reservations;
        }

        /// <summary>
        /// Adds a reservation only when its primary identity exists.
        /// </summary>
        /// <param name="reservations">Reservation list to update.</param>
        /// <param name="kind">Reservation category.</param>
        /// <param name="primaryId">Primary resource identity.</param>
        /// <param name="secondaryId">Optional secondary identity.</param>
        private static void Add(
            List<AISelectionReservation> reservations,
            AISelectionReservationKind kind,
            string primaryId,
            string secondaryId = null
        )
        {
            if (!string.IsNullOrEmpty(primaryId))
                reservations.Add(new AISelectionReservation(kind, primaryId, secondaryId));
        }
    }
}
