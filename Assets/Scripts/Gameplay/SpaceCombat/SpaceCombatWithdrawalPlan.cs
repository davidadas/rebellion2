using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Stores the destinations and carrier assignments reserved for one combat side's withdrawal.
    /// </summary>
    internal sealed class SpaceCombatWithdrawalPlan
    {
        private readonly Dictionary<Fleet, Planet> _fleetDestinations =
            new Dictionary<Fleet, Planet>();
        private readonly Dictionary<Starfighter, ContainerNode> _fighterDestinations =
            new Dictionary<Starfighter, ContainerNode>();
        private readonly Dictionary<Starfighter, CapitalShip> _fighterRecoveryAssignments =
            new Dictionary<Starfighter, CapitalShip>();
        private readonly HashSet<ISceneNode> _withdrawnUnits = new HashSet<ISceneNode>();

        /// <summary>
        /// Gets the reserved destination for each withdrawing fleet.
        /// </summary>
        internal IReadOnlyDictionary<Fleet, Planet> FleetDestinations => _fleetDestinations;

        /// <summary>
        /// Gets the reserved independent destination for each withdrawing fighter.
        /// </summary>
        internal IReadOnlyDictionary<Starfighter, ContainerNode> FighterDestinations =>
            _fighterDestinations;

        /// <summary>
        /// Gets the withdrawing carrier reserved for each recovered fighter.
        /// </summary>
        internal IReadOnlyDictionary<Starfighter, CapitalShip> FighterRecoveryAssignments =>
            _fighterRecoveryAssignments;

        /// <summary>
        /// Gets every unit that has a reserved way out of combat.
        /// </summary>
        internal IReadOnlyCollection<ISceneNode> WithdrawnUnits => _withdrawnUnits;

        /// <summary>
        /// Gets whether at least one participating unit can withdraw.
        /// </summary>
        internal bool CanWithdraw => _withdrawnUnits.Count > 0;

        /// <summary>
        /// Adds a fleet and the ships departing with it to the plan.
        /// </summary>
        /// <param name="fleet">The fleet receiving the destination.</param>
        /// <param name="destination">The planet receiving the fleet.</param>
        /// <param name="ships">The ships leaving with the fleet.</param>
        internal void AddFleet(Fleet fleet, Planet destination, IEnumerable<CapitalShip> ships)
        {
            if (fleet == null || destination == null)
                return;

            List<CapitalShip> withdrawingShips = (ships ?? Enumerable.Empty<CapitalShip>())
                .Where(ship => ship != null)
                .Distinct()
                .ToList();
            if (withdrawingShips.Count == 0)
                return;

            _fleetDestinations[fleet] = destination;
            _withdrawnUnits.UnionWith(withdrawingShips);
        }

        /// <summary>
        /// Adds an independent fighter and its reserved destination.
        /// </summary>
        /// <param name="fighter">The independently withdrawing fighter.</param>
        /// <param name="destination">The container reserved for the fighter.</param>
        internal void AddFighterDestination(Starfighter fighter, ContainerNode destination)
        {
            if (fighter == null || destination == null)
                return;

            _fighterDestinations[fighter] = destination;
            _withdrawnUnits.Add(fighter);
        }

        /// <summary>
        /// Releases the departure of a fighter whose move was rejected.
        /// </summary>
        /// <param name="fighter">The fighter that could not leave.</param>
        internal void RemoveFighterDestination(Starfighter fighter)
        {
            _fighterDestinations.Remove(fighter);
            _withdrawnUnits.Remove(fighter);
        }

        /// <summary>
        /// Adds a recovered fighter and the withdrawing carrier reserved for it.
        /// </summary>
        /// <param name="fighter">The fighter travelling aboard a carrier.</param>
        /// <param name="carrier">The carrier receiving the fighter.</param>
        internal void AddFighterRecovery(Starfighter fighter, CapitalShip carrier)
        {
            if (fighter == null || carrier == null)
                return;

            _fighterRecoveryAssignments[fighter] = carrier;
            _withdrawnUnits.Add(fighter);
        }

        /// <summary>
        /// Returns whether the unit has a reserved withdrawal path.
        /// </summary>
        /// <param name="unit">The participating unit to inspect.</param>
        /// <returns>True when the unit belongs to this plan.</returns>
        internal bool Contains(ISceneNode unit)
        {
            return unit != null && _withdrawnUnits.Contains(unit);
        }

        /// <summary>
        /// Returns the first planet receiving this combat side.
        /// </summary>
        /// <returns>The destination planet identifier, or null when the plan is empty.</returns>
        internal string GetRetreatPlanetInstanceID()
        {
            Planet destination = _fleetDestinations
                .Values.Concat(
                    _fighterDestinations.Values.Select(MovementQueries.RequireDestinationPlanet)
                )
                .FirstOrDefault();
            return destination?.InstanceID;
        }
    }

    /// <summary>
    /// Builds capacity-aware withdrawal plans without mutating game state.
    /// </summary>
    internal sealed class SpaceCombatWithdrawalPlanner
    {
        private readonly MovementQueries _movement;

        /// <summary>
        /// Creates a withdrawal planner from the shared movement rules.
        /// </summary>
        /// <param name="movement">The movement rules used to resolve safe destinations.</param>
        internal SpaceCombatWithdrawalPlanner(MovementQueries movement)
        {
            _movement = movement ?? throw new ArgumentNullException(nameof(movement));
        }

        /// <summary>
        /// Builds one coordinated withdrawal plan for a combat side.
        /// </summary>
        /// <param name="fleets">The side's participating fleets.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The withdrawing faction identifier.</param>
        /// <param name="eligibleUnits">
        /// The units that completed tactical withdrawal, or null when every active participant is
        /// eligible to attempt withdrawal.
        /// </param>
        /// <param name="participatingFighters">The captured combat squadrons when their campaign hosts no longer describe the roster.</param>
        /// <param name="carrierDependentWithdrawals">The squadrons whose resolved state required carrier recovery.</param>
        /// <returns>The reserved withdrawal plan.</returns>
        internal SpaceCombatWithdrawalPlan CreatePlan(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            ISet<ISceneNode> eligibleUnits = null,
            IReadOnlyList<Starfighter> participatingFighters = null,
            ISet<Starfighter> carrierDependentWithdrawals = null
        )
        {
            SpaceCombatWithdrawalPlan plan = new SpaceCombatWithdrawalPlan();
            List<CapitalShip> participatingShips = GetParticipatingShips(fleets);
            participatingFighters ??= GetParticipatingFighters(
                participatingShips,
                planet,
                ownerInstanceId
            );
            List<CapitalShip> eligibleShips = FilterEligible(participatingShips, eligibleUnits);
            List<Starfighter> eligibleFighters = FilterEligible(
                participatingFighters,
                eligibleUnits
            );

            AddFleetDestinations(plan, fleets, planet, eligibleShips);
            AddFighterDestinations(
                plan,
                planet,
                eligibleShips,
                participatingFighters,
                eligibleFighters,
                carrierDependentWithdrawals
            );
            return plan;
        }

        /// <summary>
        /// Reserves strategic destinations while preserving the carriers selected during interactive combat.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <param name="planet">The encounter's planet.</param>
        /// <param name="ownerInstanceId">The departing faction.</param>
        /// <param name="departures">The units that actually escaped.</param>
        /// <param name="recoveries">The final fighter-to-carrier assignments.</param>
        /// <returns>The reserved departure plan.</returns>
        internal SpaceCombatWithdrawalPlan CreateTacticalPlan(
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            string ownerInstanceId,
            ISet<ISceneNode> departures,
            IReadOnlyList<FighterRecoveryResult> recoveries
        )
        {
            SpaceCombatWithdrawalPlan plan = new();
            AddFleetDestinations(
                plan,
                fleets,
                planet,
                GetParticipatingShips(fleets).Where(departures.Contains).ToList()
            );
            List<Starfighter> independent = new();
            foreach (FighterRecoveryResult recovery in recoveries)
            {
                if (
                    !departures.Contains(recovery.Fighter)
                    || recovery.Fighter.GetOwnerInstanceID() != ownerInstanceId
                )
                    continue;
                if (recovery.Carrier == null)
                    independent.Add(recovery.Fighter);
                else if (plan.Contains(recovery.Carrier))
                    plan.AddFighterRecovery(recovery.Fighter, recovery.Carrier);
            }
            AddFighterDestinations(
                plan,
                planet,
                Array.Empty<CapitalShip>(),
                independent,
                independent
            );
            return plan;
        }

        /// <summary>
        /// Reserves a shared safe planet for every fleet with a departing ship.
        /// </summary>
        /// <param name="plan">The plan receiving fleet destinations.</param>
        /// <param name="fleets">The participating fleets in stable encounter order.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="eligibleShips">The ships eligible to attempt withdrawal.</param>
        private void AddFleetDestinations(
            SpaceCombatWithdrawalPlan plan,
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            IReadOnlyList<CapitalShip> eligibleShips
        )
        {
            List<CapitalShip> withdrawingShips = eligibleShips
                .Where(MovementQueries.CanTravelBetweenPlanets)
                .ToList();
            List<Fleet> withdrawingFleets = (fleets ?? Array.Empty<Fleet>())
                .Where(fleet =>
                    fleet != null
                    && withdrawingShips.Any(ship =>
                        ReferenceEquals(ship.GetParentOfType<Fleet>(), fleet)
                    )
                )
                .ToList();
            Fleet representativeFleet = withdrawingFleets.FirstOrDefault();
            if (representativeFleet == null)
                return;

            // The fleet can still contain ships that will be left behind when the group splits.
            Planet destination = _movement
                .FindSafeRelocationDestinations(
                    representativeFleet,
                    planet,
                    forceInterplanetaryTravel: true
                )
                .OfType<Planet>()
                .FirstOrDefault();
            if (destination == null)
                return;

            foreach (Fleet fleet in withdrawingFleets)
            {
                plan.AddFleet(
                    fleet,
                    destination,
                    withdrawingShips.Where(ship =>
                        ReferenceEquals(ship.GetParentOfType<Fleet>(), fleet)
                    )
                );
            }
        }

        /// <summary>
        /// Recovers fighters into withdrawing carrier bays before reserving independent travel.
        /// </summary>
        /// <param name="plan">The plan receiving fighter assignments.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="eligibleShips">The eligible carriers in stable participation order.</param>
        /// <param name="participatingFighters">Every active fighter participating in combat.</param>
        /// <param name="eligibleFighters">The fighters eligible to complete withdrawal.</param>
        /// <param name="carrierDependentWithdrawals">The squadrons whose resolved state required carrier recovery.</param>
        private void AddFighterDestinations(
            SpaceCombatWithdrawalPlan plan,
            Planet planet,
            IReadOnlyList<CapitalShip> eligibleShips,
            IReadOnlyList<Starfighter> participatingFighters,
            IReadOnlyList<Starfighter> eligibleFighters,
            ISet<Starfighter> carrierDependentWithdrawals = null
        )
        {
            List<Starfighter> recoveryOrder = (participatingFighters ?? Array.Empty<Starfighter>())
                .OrderBy(fighter =>
                    CanTravelIndependently(fighter, carrierDependentWithdrawals) ? 1 : 0
                )
                .ToList();
            Dictionary<Starfighter, CapitalShip> recoveryAssignments = GetRecoveryAssignments(
                eligibleShips.Where(plan.Contains),
                recoveryOrder,
                (eligibleFighters ?? Array.Empty<Starfighter>()).ToHashSet(),
                carrierDependentWithdrawals
            );
            foreach (KeyValuePair<Starfighter, CapitalShip> assignment in recoveryAssignments)
                plan.AddFighterRecovery(assignment.Key, assignment.Value);

            List<Starfighter> mobileFighters = (eligibleFighters ?? Array.Empty<Starfighter>())
                .Where(fighter =>
                    CanTravelIndependently(fighter, carrierDependentWithdrawals)
                    && !plan.Contains(fighter)
                )
                .ToList();
            IReadOnlyList<ContainerNode> destinations =
                mobileFighters.Count == 0
                    ? Array.Empty<ContainerNode>()
                    : _movement.FindSafeRelocationDestinations(
                        mobileFighters[0],
                        planet,
                        leaveOriginPlanet: true
                    );
            Dictionary<ContainerNode, List<ISceneNode>> reservations =
                new Dictionary<ContainerNode, List<ISceneNode>>();

            foreach (Starfighter fighter in mobileFighters)
            {
                ContainerNode destination = destinations.FirstOrDefault(candidate =>
                    CanReserve(candidate, fighter, reservations)
                );
                if (destination == null)
                    continue;

                Reserve(destination, fighter, reservations);
                plan.AddFighterDestination(fighter, destination);
            }
        }

        /// <summary>
        /// Returns active capital ships in stable participating-fleet order.
        /// </summary>
        /// <param name="fleets">The participating fleets.</param>
        /// <returns>The active capital ships.</returns>
        internal static List<CapitalShip> GetParticipatingShips(IReadOnlyList<Fleet> fleets)
        {
            return (fleets ?? Array.Empty<Fleet>())
                .Where(fleet => fleet != null)
                .SelectMany(SpaceCombatQueries.GetActiveCapitalShips)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Returns active carried and planetary fighters in stable combat order.
        /// </summary>
        /// <param name="ships">The participating capital ships.</param>
        /// <param name="planet">The combat planet.</param>
        /// <param name="ownerInstanceId">The participating faction identifier.</param>
        /// <returns>The active fighter squadrons.</returns>
        internal static List<Starfighter> GetParticipatingFighters(
            IReadOnlyList<CapitalShip> ships,
            Planet planet,
            string ownerInstanceId
        )
        {
            return (ships ?? Array.Empty<CapitalShip>())
                .SelectMany(ship => ship.GetChildren<Starfighter>())
                .Concat(SpaceCombatQueries.GetActivePlanetStarfighters(planet, ownerInstanceId))
                .Where(SpaceCombatQueries.IsActiveStarfighter)
                .Distinct()
                .ToList();
        }

        /// <summary>
        /// Reserves existing dependent squadrons, then assigns remaining fighters to available bays.
        /// </summary>
        /// <param name="carriers">The surviving carriers eligible to receive fighters.</param>
        /// <param name="participatingFighters">The fighters whose carrier assignments are being resolved.</param>
        /// <param name="recoverableFighters">Fighters eligible for carrier recovery.</param>
        /// <param name="carrierDependentWithdrawals">The squadrons whose resolved state required carrier recovery.</param>
        /// <returns>Carrier assignments for every fighter that fits in the reserved bays.</returns>
        internal static Dictionary<Starfighter, CapitalShip> GetRecoveryAssignments(
            IEnumerable<CapitalShip> carriers,
            IReadOnlyList<Starfighter> participatingFighters,
            ISet<Starfighter> recoverableFighters,
            ISet<Starfighter> carrierDependentWithdrawals = null
        )
        {
            List<CapitalShip> availableCarriers = (carriers ?? Enumerable.Empty<CapitalShip>())
                .Where(carrier => carrier?.StarfighterCapacity > 0)
                .Distinct()
                .ToList();
            Dictionary<CapitalShip, int> remainingCapacity = availableCarriers.ToDictionary(
                carrier => carrier,
                carrier =>
                    GetAvailableRecoveryCapacity(
                        carrier,
                        participatingFighters,
                        recoverableFighters,
                        carrierDependentWithdrawals
                    )
            );
            Dictionary<Starfighter, CapitalShip> assignments =
                new Dictionary<Starfighter, CapitalShip>();

            foreach (CapitalShip carrier in availableCarriers)
            {
                foreach (
                    Starfighter fighter in carrier
                        .GetChildren<Starfighter>()
                        .Where(fighter =>
                            !CanTravelIndependently(fighter, carrierDependentWithdrawals)
                            && recoverableFighters?.Contains(fighter) == true
                        )
                )
                    assignments[fighter] = carrier;
            }

            foreach (
                Starfighter fighter in (participatingFighters ?? Array.Empty<Starfighter>()).Where(
                    fighter =>
                        fighter != null
                        && recoverableFighters?.Contains(fighter) == true
                        && !assignments.ContainsKey(fighter)
                )
            )
            {
                CapitalShip carrier = availableCarriers.FirstOrDefault(candidate =>
                    remainingCapacity[candidate] > 0
                );
                if (carrier == null)
                    continue;

                remainingCapacity[carrier]--;
                assignments[fighter] = carrier;
            }

            return assignments;
        }

        /// <summary>
        /// Filters participating units to the supplied tactical candidates.
        /// </summary>
        /// <typeparam name="TUnit">The scene-node type being filtered.</typeparam>
        /// <param name="units">The participating units.</param>
        /// <param name="eligibleUnits">The allowed units, or null to allow every participant.</param>
        /// <returns>The eligible units in stable participation order.</returns>
        private static List<TUnit> FilterEligible<TUnit>(
            IEnumerable<TUnit> units,
            ISet<ISceneNode> eligibleUnits
        )
            where TUnit : class, ISceneNode
        {
            return (units ?? Enumerable.Empty<TUnit>())
                .Where(unit => eligibleUnits?.Contains(unit) != false)
                .ToList();
        }

        /// <summary>
        /// Returns whether a destination has room after existing reservations.
        /// </summary>
        /// <param name="destination">The candidate destination.</param>
        /// <param name="fighter">The fighter requesting a reservation.</param>
        /// <param name="reservations">The reservations already made by this plan.</param>
        /// <returns>True when the fighter can reserve the destination.</returns>
        private static bool CanReserve(
            ContainerNode destination,
            Starfighter fighter,
            IReadOnlyDictionary<ContainerNode, List<ISceneNode>> reservations
        )
        {
            IReadOnlyCollection<ISceneNode> plannedChildren =
                destination != null
                && reservations.TryGetValue(
                    destination,
                    out List<ISceneNode> destinationReservations
                )
                    ? destinationReservations
                    : Array.Empty<ISceneNode>();
            return destination?.CanAcceptChild(fighter, plannedChildren) == true;
        }

        /// <summary>
        /// Adds a fighter reservation to a destination.
        /// </summary>
        /// <param name="destination">The reserved destination.</param>
        /// <param name="fighter">The fighter consuming destination capacity.</param>
        /// <param name="reservations">The reservations being built.</param>
        private static void Reserve(
            ContainerNode destination,
            Starfighter fighter,
            IDictionary<ContainerNode, List<ISceneNode>> reservations
        )
        {
            if (!reservations.TryGetValue(destination, out List<ISceneNode> plannedChildren))
            {
                plannedChildren = new List<ISceneNode>();
                reservations[destination] = plannedChildren;
            }

            plannedChildren.Add(fighter);
        }

        /// <summary>
        /// Calculates free bays after mobile and lost participants release their previous slots.
        /// </summary>
        /// <param name="carrier">The carrier receiving displaced fighters.</param>
        /// <param name="participatingFighters">The fighters whose previous carrier bays may be released.</param>
        /// <param name="recoverableFighters">Fighters eligible for carrier recovery.</param>
        /// <param name="carrierDependentWithdrawals">The squadrons whose resolved state required carrier recovery.</param>
        /// <returns>The number of bays available for displaced fighters.</returns>
        private static int GetAvailableRecoveryCapacity(
            CapitalShip carrier,
            IReadOnlyList<Starfighter> participatingFighters,
            ISet<Starfighter> recoverableFighters,
            ISet<Starfighter> carrierDependentWithdrawals
        )
        {
            int releasedCapacity = (participatingFighters ?? Array.Empty<Starfighter>()).Count(
                fighter =>
                    ReferenceEquals(fighter?.GetParentOfType<CapitalShip>(), carrier)
                    && (
                        CanTravelIndependently(fighter, carrierDependentWithdrawals)
                        || !(recoverableFighters?.Contains(fighter) ?? false)
                    )
            );
            return Math.Max(carrier.GetExcessStarfighterCapacity() + releasedCapacity, 0);
        }

        /// <summary>
        /// Checks whether the squadron can escape under its own power.
        /// </summary>
        /// <param name="fighter">The withdrawing squadron.</param>
        /// <param name="carrierDependentWithdrawals">The squadrons that could only escape in a carrier.</param>
        /// <returns>True when the squadron can leave without reserving a berth.</returns>
        private static bool CanTravelIndependently(
            Starfighter fighter,
            ISet<Starfighter> carrierDependentWithdrawals
        ) =>
            carrierDependentWithdrawals?.Contains(fighter) != true
            && fighter.GetOperationalHyperdrive() > 0;
    }
}
