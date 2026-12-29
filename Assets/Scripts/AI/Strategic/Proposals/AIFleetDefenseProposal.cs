using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Mathematics;

namespace Rebellion.AI.Proposals
{
    /// <summary>
    /// Proposal to assign a fleet to defend a planet.
    /// </summary>
    public sealed class AIFleetDefenseProposal : AIProposal
    {
        public Fleet Fleet { get; }

        public Planet TargetPlanet { get; }

        /// <summary>
        /// Creates a defense proposal for the supplied fleet and planet.
        /// </summary>
        /// <param name="fleet">The fleet assigned to defend.</param>
        /// <param name="targetPlanet">The planet to defend.</param>
        public AIFleetDefenseProposal(Fleet fleet, Planet targetPlanet)
        {
            Fleet = fleet;
            TargetPlanet = targetPlanet;
        }

        /// <summary>
        /// Returns a stable sort key for the fleet-defense proposal.
        /// </summary>
        /// <returns>A stable sort key.</returns>
        public override string GetSortKey()
        {
            return $"fleet-defense:{TargetPlanet?.InstanceID}:{Fleet?.InstanceID}";
        }

        /// <summary>
        /// Returns whether this proposal may be selected.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True when the defense order remains valid.</returns>
        public override bool CanSelect(AITurnContext context)
        {
            return IsStillValid(context);
        }

        /// <summary>
        /// Returns whether this proposal may execute against the current game state.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True when the defense order can still execute.</returns>
        public override bool CanExecute(AITurnContext context)
        {
            return IsStillValid(context);
        }

        /// <summary>
        /// Assigns the fleet to defend the target planet.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        public override void Execute(AITurnContext context)
        {
            if (Fleet != null && TargetPlanet != null)
                context?.GetFleetDeparture(Fleet, TargetPlanet, refresh: true);
            if (!CanExecute(context))
            {
                ClearOrder();
                return;
            }

            EnsureOrder();

            if (Fleet.IsInCombat || Fleet.Movement != null)
                return;

            if (context.Assessment.GetFleetPlanet(Fleet)?.InstanceID == TargetPlanet.InstanceID)
            {
                Fleet.Order.Status = FleetOrderStatus.Ready;
                return;
            }

            if (context.Movement == null)
                return;

            if (!context.StrategicPlan.CanPrepareFleetDeparture(Fleet, context))
            {
                Fleet.Order.Status = FleetOrderStatus.Staging;
                return;
            }

            if (
                context.Assessment.IsFactionHeadquarters(TargetPlanet)
                && BlockadeQueries.IsBlockadedFor(
                    context.Game,
                    TargetPlanet,
                    context.Faction.InstanceID
                )
            )
                return;

            if (
                !AIFleetMovement.PrepareDeparture(
                    context,
                    Fleet,
                    TargetPlanet,
                    departAfterSplit: true
                )
            )
                return;

            Fleet.Order.Status = FleetOrderStatus.Readying;
            context.Movement.RequestMove(Fleet, TargetPlanet);
        }

        /// <summary>
        /// Creates or updates the fleet's defense order.
        /// </summary>
        private void EnsureOrder()
        {
            FleetOrder order = Fleet.Order;
            if (
                order?.OrderType == FleetOrderType.Defend
                && order.TargetPlanetId == TargetPlanet.InstanceID
            )
                return;

            Fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = TargetPlanet.InstanceID,
            };
        }

        /// <summary>
        /// Returns whether the defense proposal still matches live game state.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True when defense remains valid.</returns>
        private bool IsStillValid(AITurnContext context)
        {
            if (!IsOwnedBy(context, Fleet) || !IsOwnedBy(context, TargetPlanet))
                return false;

            if (Fleet.RoleType != FleetRoleType.Battle || !Fleet.HasOperationalCapitalShips())
                return false;

            if (
                !context.Assessment.IsPriorityDefensePlanet(TargetPlanet)
                && context.StrategicPlan.GetPlanetDefenseStrength(TargetPlanet) <= 0
            )
                return false;

            if (
                Fleet.Order?.Status == FleetOrderStatus.Staging
                && context.Assessment.GetFleetPlanet(Fleet)?.InstanceID != TargetPlanet.InstanceID
                && !context.StrategicPlan.CanPrepareFleetDeparture(Fleet, context)
            )
                return false;

            if (!CanDefendAtArrival(context))
                return false;

            FleetOrder order = Fleet.Order;
            return order == null
                || order.OrderType == FleetOrderType.Defend
                    && order.TargetPlanetId == TargetPlanet.InstanceID
                || order.Status == FleetOrderStatus.Staging
                    && Fleet.Movement == null
                    && !Fleet.IsInCombat;
        }

        /// <summary>
        /// Checks whether a departing relief fleet can face the known orbital force at arrival.
        /// </summary>
        /// <param name="context">The current faction turn and travel queries.</param>
        /// <returns>True when protection is already committed or the fleet meets the arrival requirement.</returns>
        internal bool CanDefendAtArrival(AITurnContext context)
        {
            if (
                context.Assessment.IsPriorityDefensePlanet(TargetPlanet)
                || Fleet.Movement != null
                || Fleet.IsInCombat
                || context.Assessment.GetFleetPlanet(Fleet)?.InstanceID == TargetPlanet.InstanceID
            )
                return true;

            AIFleetDeparture departure = context.GetFleetDeparture(Fleet, TargetPlanet);
            if (!context.StrategicPlan.CanDefend(Fleet, TargetPlanet, departure?.GetCombatValue()))
                return false;

            int arrivalTicks = context.GetAttackArrivalTicks(Fleet, TargetPlanet);
            if (arrivalTicks == int.MaxValue)
                return false;

            int hostileStrength = context
                .Assessment.GetHostileOrbitalCapabilitiesAtArrival(TargetPlanet, arrivalTicks)
                .Combat;
            int requiredStrength = IntegerMath.ScaleByPercent(
                hostileStrength,
                context.Game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet
            );
            return (
                    departure?.CombatStrength
                    ?? context.Assessment.GetReadyFleetCombatValueAgainstCapitalShips(Fleet)
                ) >= requiredStrength;
        }

        /// <summary>
        /// Clears the proposal's order when it remains attached to the fleet.
        /// </summary>
        private void ClearOrder()
        {
            if (
                Fleet?.Order?.OrderType == FleetOrderType.Defend
                && Fleet.Order.TargetPlanetId == TargetPlanet?.InstanceID
            )
                Fleet.Order = null;
        }
    }
}
