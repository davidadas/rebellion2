using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Demands;
using Rebellion.AI.Proposals;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.AI.Selectors
{
    /// <summary>
    /// Tracks typed cross-domain reservations during one selection pass.
    /// </summary>
    internal sealed class AISelectionState
    {
        private readonly HashSet<AISelectionReservation> _reservations = new();
        private readonly Dictionary<string, List<CapitalShip>> _fleetReinforcements = new();

        // Alternate yards evaluate the same immutable request until another hull is committed.
        private AIProductionDemand _lastFleetRequest;
        private AIProductionDemand _remainingFleetRequest;
        private readonly HashSet<CapitalShip> _departingCapitalShips = new();
        private readonly HashSet<string> _capitalShipTransferTargets = new();
        private Dictionary<string, int> _orbitalDepartureLosses;
        private Dictionary<string, int> _initialOrbitalStrength;
        private Dictionary<string, int> _orbitalRetirementLosses;

        internal bool HasOrbitalRetirements => _orbitalRetirementLosses != null;
        internal bool HasOrbitalDepartures => _orbitalDepartureLosses != null;

        /// <summary>
        /// Reads local combat strength already committed to remote defense.
        /// </summary>
        /// <param name="planet">The origin of the selected departure.</param>
        /// <returns>The total departing strength.</returns>
        internal int GetOrbitalDepartureLoss(Planet planet) =>
            planet != null
            && _orbitalDepartureLosses?.TryGetValue(planet.InstanceID, out int loss) == true
                ? loss
                : 0;

        /// <summary>
        /// Checks whether urgent relief can leave without exposing its origin.
        /// </summary>
        /// <param name="context">The faction turn and visible threats.</param>
        /// <param name="defense">The planned defense assignment.</param>
        /// <param name="origin">The departure planet when valid.</param>
        /// <param name="loss">Local strength consumed by the departure.</param>
        /// <returns>True when the fleet can provide relief before the hostile arrival.</returns>
        internal bool TryAssessUrgentRelief(
            AITurnContext context,
            AIFleetDefenseProposal defense,
            out Planet origin,
            out int loss
        )
        {
            origin = context.Assessment.GetFleetPlanet(defense.Fleet);
            loss = 0;
            if (
                !context.Assessment.IsOwnedPlanet(origin)
                || origin.InstanceID == defense.TargetPlanet?.InstanceID
                || defense.Fleet.Movement != null
                || defense.Fleet.IsInCombat
                || !context.StrategicPlan.CanPrepareFleetDeparture(defense.Fleet, context)
            )
                return false;

            int arrival = context.GetAttackArrivalTicks(defense.Fleet, defense.TargetPlanet);
            if (
                context.Assessment.GetFirstHostileArrivalTicks(defense.TargetPlanet) is not int eta
                || arrival >= eta
            )
                return false;

            int fleetStrength = context.Assessment.GetFleetCombatValue(defense.Fleet);
            int remaining =
                context.GetSplitDeparture(defense.Fleet)?.GetRemainingCombatValue() ?? 0;
            loss = Math.Max(0, fleetStrength - remaining);
            return GetInitialOrbitalStrength(context, origin)
                    - GetOrbitalDepartureLoss(origin)
                    - loss
                >= context.StrategicPlan.GetDefenseStrength(origin);
        }

        /// <summary>
        /// Reads the starting orbital force once per affected planet.
        /// </summary>
        /// <param name="context">The assessment for the current turn.</param>
        /// <param name="planet">The planet whose defense is being allocated.</param>
        /// <returns>The strength available before selected actions.</returns>
        private int GetInitialOrbitalStrength(AITurnContext context, Planet planet)
        {
            _initialOrbitalStrength ??= new(StringComparer.Ordinal);
            if (!_initialOrbitalStrength.TryGetValue(planet.InstanceID, out int total))
            {
                total = context
                    .Assessment.GetFriendlyFleets(planet)
                    .Where(fleet => fleet.Movement == null)
                    .Sum(context.Assessment.GetFleetCombatValue);
                _initialOrbitalStrength[planet.InstanceID] = total;
            }
            return total;
        }

        /// <summary>
        /// Commits strength to a selected remote defense.
        /// </summary>
        /// <param name="origin">The planet the fleet leaves.</param>
        /// <param name="loss">The strength departing that planet.</param>
        internal void ReserveOrbitalDeparture(Planet origin, int loss)
        {
            _orbitalDepartureLosses ??= new(StringComparer.Ordinal);
            _orbitalDepartureLosses[origin.InstanceID] = GetOrbitalDepartureLoss(origin) + loss;
        }

        /// <summary>
        /// Records that a retirement changes orbital strength.
        /// </summary>
        /// <param name="candidate">The selected unit and its defense contributions.</param>
        internal void RecordOrbitalRetirement(AIMaintenanceRecoveryProposal.Candidate candidate)
        {
            foreach (var contribution in candidate.Contributions)
            {
                if (contribution.Key.OrbitalPlanet is not Planet planet)
                    continue;
                _orbitalRetirementLosses ??= new(StringComparer.Ordinal);
                _orbitalRetirementLosses[planet.InstanceID] =
                    _orbitalRetirementLosses.GetValueOrDefault(planet.InstanceID)
                    + (int)contribution.Value;
            }
        }

        /// <summary>
        /// Checks whether execution must reread a planet's formerly cached fleet strength.
        /// </summary>
        /// <param name="planet">The departure planet.</param>
        /// <returns>True when the turn has an orbital retirement there.</returns>
        internal bool HasOrbitalRetirement(Planet planet) =>
            planet != null && _orbitalRetirementLosses?.ContainsKey(planet.InstanceID) == true;

        /// <summary>
        /// Checks a transfer against the same orbital allocation used for retirement.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The transfer being considered.</param>
        /// <param name="live">Whether accepted retirements and departures have already been applied.</param>
        /// <returns>True when the transfer preserves the remaining defense.</returns>
        internal bool CanTransferAfterOrbitalRetirement(
            AITurnContext context,
            AITransferUnitProposal proposal,
            bool live
        )
        {
            var (origin, loss) = GetTransferOrbitalLoss(context, proposal);
            if (origin == null || loss == 0)
                return true;

            int available = live
                ? context.Assessment.GetLiveOrbitalDefenseStrength(origin)
                : GetInitialOrbitalStrength(context, origin)
                    - GetOrbitalDepartureLoss(origin)
                    - _orbitalRetirementLosses[origin.InstanceID];
            return available - loss >= context.StrategicPlan.GetDefenseStrength(origin);
        }

        /// <summary>
        /// Gets the orbital strength removed by a transfer away from a retirement's planet.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The offered transfer.</param>
        /// <returns>The affected planet and the combat value leaving it.</returns>
        private (Planet Origin, int Loss) GetTransferOrbitalLoss(
            AITurnContext context,
            AITransferUnitProposal proposal
        )
        {
            if (!HasOrbitalRetirements || proposal.Unit is not (CapitalShip or Starfighter))
                return default;
            if (
                proposal.SourceContainer.GetParentOfType<Planet>() is not Planet origin
                || !HasOrbitalRetirement(origin)
                || (
                    proposal.Destination as Planet ?? proposal.Destination.GetParentOfType<Planet>()
                )?.InstanceID == origin.InstanceID
                || proposal.Unit.GetParentOfType<Fleet>() == null
            )
                return default;
            return (
                origin,
                proposal.Unit is CapitalShip ship
                    ? context.Assessment.GetReadyCapitalShipCombatValue(ship)
                    : ((Starfighter)proposal.Unit).GetCombatValue()
            );
        }

        /// <summary>
        /// Returns whether all requested resources remain available.
        /// </summary>
        /// <param name="reservations">Resources requested by one proposal.</param>
        /// <returns>True when none has already been reserved.</returns>
        internal bool CanReserve(IEnumerable<AISelectionReservation> reservations)
        {
            if (reservations == null)
                return true;
            foreach (AISelectionReservation reservation in reservations)
                if (!CanReserve(reservation))
                    return false;
            return true;
        }

        /// <summary>
        /// Checks one resource without allocating a temporary reservation collection.
        /// </summary>
        /// <param name="reservation">The resource requested by a proposal.</param>
        /// <returns>True when the resource has no conflicting reservation.</returns>
        internal bool CanReserve(AISelectionReservation reservation)
        {
            if (reservation.Kind == AISelectionReservationKind.FleetOrderContinuation)
                return !_reservations.Contains(
                    new AISelectionReservation(
                        AISelectionReservationKind.FleetOrder,
                        reservation.PrimaryId
                    )
                );
            return !_reservations.Contains(reservation)
                && (
                    reservation.Kind != AISelectionReservationKind.FleetOrder
                    || !_reservations.Contains(
                        new AISelectionReservation(
                            AISelectionReservationKind.FleetOrderContinuation,
                            reservation.PrimaryId
                        )
                    )
                );
        }

        /// <summary>
        /// Checks transfer resources while allowing useful hulls to share a receiving fleet.
        /// </summary>
        /// <param name="proposal">The proposed transfer.</param>
        /// <param name="reservations">Resources requested by the transfer.</param>
        /// <returns>True when exclusive resources remain available.</returns>
        internal bool CanReserveTransferResources(
            AITransferUnitProposal proposal,
            IEnumerable<AISelectionReservation> reservations
        )
        {
            if (
                proposal.Unit is not CapitalShip
                || proposal.Destination is not Fleet fleet
                || !_capitalShipTransferTargets.Contains(fleet.InstanceID)
            )
                return CanReserve(reservations);

            return CanReserve(
                reservations.Where(reservation =>
                    reservation.PrimaryId != fleet.InstanceID
                    || reservation.Kind
                        is not (
                            AISelectionReservationKind.ContainerTransferTarget
                            or AISelectionReservationKind.FleetTransferTarget
                            or AISelectionReservationKind.FleetCapitalReinforcement
                        )
                )
            );
        }

        /// <summary>
        /// Reserves resources for an accepted proposal.
        /// </summary>
        /// <param name="reservations">Resources to reserve.</param>
        internal void Reserve(IEnumerable<AISelectionReservation> reservations)
        {
            if (reservations == null)
                return;

            foreach (AISelectionReservation reservation in reservations)
                _reservations.Add(reservation);
        }

        /// <summary>
        /// Checks donor safety and remaining receiving-fleet demand against accepted actions.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The proposed transfer.</param>
        /// <returns>True when the transfer preserves its donor and fills an uncommitted need.</returns>
        internal bool CanReserveTransfer(AITurnContext context, AITransferUnitProposal proposal)
        {
            if (!CanTransferAfterOrbitalRetirement(context, proposal, live: false))
                return false;
            if (
                proposal.Unit is not CapitalShip ship
                || proposal.SourceContainer is not Fleet donor
            )
                return true;
            if (
                !context.StrategicPlan.CanReleaseCapitalShip(
                    donor,
                    ship,
                    _departingCapitalShips,
                    proposal.TargetFleet
                )
            )
                return false;
            AIProductionDemand demand = context.ProductionDemands.FirstOrDefault(candidate =>
                candidate.Kind == AIProductionDemandKind.FleetCapitalShip
                && candidate.DestinationFleet == proposal.TargetFleet
            );
            if (demand != null && FillsFleetNeed(context, demand, ship))
                return true;

            AIAttackDemand attack = context.GetAttackDemand(
                proposal.TargetPlanet,
                proposal.TargetFleet
            );
            if (proposal.TargetFleet.Order?.OrderType == FleetOrderType.Attack && attack != null)
            {
                _fleetReinforcements.TryGetValue(
                    proposal.TargetFleet.InstanceID,
                    out List<CapitalShip> selected
                );
                int selectedBombardment =
                    selected?.Sum(hull =>
                        context.Assessment.GetProjectedCapitalShipBombardmentStrength(
                            proposal.TargetFleet,
                            hull
                        )
                    )
                    ?? 0;
                int additionalBombardment =
                    context.Assessment.GetProjectedCapitalShipBombardmentStrength(
                        proposal.TargetFleet,
                        ship
                    );
                if (
                    (
                        attack.RegimentCount > attack.OccupationRegimentCount
                        || attack.RegimentStrength > 0
                    )
                    && !context.Assessment.CanBombardDefenders(
                        proposal.TargetFleet,
                        proposal.TargetPlanet,
                        true,
                        selectedBombardment,
                        attack.ShieldStrength
                    )
                    && context.Assessment.CanBombardDefenders(
                        proposal.TargetFleet,
                        proposal.TargetPlanet,
                        true,
                        selectedBombardment + additionalBombardment,
                        attack.ShieldStrength
                    )
                )
                    return true;
                int committedRegiments =
                    selected?.Sum(context.Assessment.GetReadyCapitalShipRegimentCount) ?? 0;
                int committedStrength =
                    selected?.Sum(hull =>
                        context.Assessment.GetProjectedCapitalShipRegimentAttackStrength(
                            proposal.TargetFleet,
                            hull
                        )
                    )
                    ?? 0;
                var required = context.GetAttackRegimentRequirements(
                    proposal.TargetPlanet,
                    proposal.TargetFleet,
                    projected: true,
                    additionalBombardmentStrength: selectedBombardment
                );
                if (
                    context.Assessment.GetReadyCapitalShipRegimentCount(ship) > 0
                        && context.Assessment.GetFleetLoadedRegimentCount(proposal.TargetFleet)
                            + committedRegiments
                            < required.Count
                    || context.Assessment.GetProjectedCapitalShipRegimentAttackStrength(
                        proposal.TargetFleet,
                        ship
                    ) > 0
                        && context.Assessment.GetProjectedFleetRegimentAttackStrength(
                            proposal.TargetFleet
                        ) + committedStrength
                            < required.Strength
                )
                    return true;
            }

            return demand == null && !context.HasGeneratedProductionDemands;
        }

        /// <summary>
        /// Records the receiving and departing hull contributions of an accepted transfer.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="proposal">The accepted transfer.</param>
        internal void ReserveTransfer(AITurnContext context, AITransferUnitProposal proposal)
        {
            var (origin, loss) = GetTransferOrbitalLoss(context, proposal);
            if (origin != null && loss > 0)
                ReserveOrbitalDeparture(origin, loss);
            if (proposal.Unit is CapitalShip ship)
            {
                _capitalShipTransferTargets.Add(proposal.TargetFleet.InstanceID);
                ReserveFleetHull(proposal.TargetFleet, ship);
                if (
                    proposal.SourceContainer.GetParentOfType<Planet>()
                    != proposal.Destination.GetParentOfType<Planet>()
                )
                    _departingCapitalShips.Add(ship);
            }
        }

        /// <summary>
        /// Records a hull committed by production or movement to a receiving fleet.
        /// </summary>
        /// <param name="fleet">The receiving fleet.</param>
        /// <param name="hull">The committed hull or manufacturing template.</param>
        internal void ReserveFleetHull(Fleet fleet, CapitalShip hull)
        {
            if (!_fleetReinforcements.TryGetValue(fleet.InstanceID, out List<CapitalShip> selected))
                _fleetReinforcements[fleet.InstanceID] = selected = new();
            selected.Add(hull);
            _lastFleetRequest = null;
            _remainingFleetRequest = null;
        }

        /// <summary>
        /// Returns whether a hull contributes to a capability not covered by accepted actions.
        /// </summary>
        /// <param name="context">The faction combat assessment.</param>
        /// <param name="demand">The receiving fleet's capability shortages.</param>
        /// <param name="hull">The candidate hull.</param>
        /// <returns>True when the hull fills an uncommitted capability.</returns>
        internal bool FillsFleetNeed(
            AITurnContext context,
            AIProductionDemand demand,
            CapitalShip hull
        )
        {
            AIProductionDemand remaining = GetRemainingFleetDemand(context, demand);
            bool hasRequirements = demand
                .GetCapitalShipRequirements(context.Assessment)
                .Any(item => item.Deficit > 0);
            return remaining
                    .GetCapitalShipRequirements(context.Assessment)
                    .Any(item => item.Deficit > 0 && item.Contribution(hull) > 0)
                || !hasRequirements && GetCommittedFleetHulls(demand.DestinationFleet).Count == 0;
        }

        /// <summary>
        /// Returns hulls accepted for a fleet during the current selection pass.
        /// </summary>
        /// <param name="fleet">The receiving fleet.</param>
        /// <returns>Accepted manufacturing and transfer contributions.</returns>
        internal IReadOnlyList<CapitalShip> GetCommittedFleetHulls(Fleet fleet)
        {
            return _fleetReinforcements.TryGetValue(fleet.InstanceID, out var hulls)
                ? hulls
                : Array.Empty<CapitalShip>();
        }

        /// <summary>
        /// Removes accepted hull contributions from a fleet's measured requirements.
        /// </summary>
        /// <param name="context">The current combat measurements.</param>
        /// <param name="demand">The original measured fleet request.</param>
        /// <returns>The requirements still uncovered by this turn's assignments.</returns>
        internal AIProductionDemand GetRemainingFleetDemand(
            AITurnContext context,
            AIProductionDemand demand
        )
        {
            if (!ReferenceEquals(demand, _lastFleetRequest))
            {
                _remainingFleetRequest = demand.WithoutCommittedShips(
                    context.Assessment,
                    GetCommittedFleetHulls(demand.DestinationFleet)
                );
                _lastFleetRequest = demand;
            }

            return _remainingFleetRequest;
        }
    }
}
