using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.AI.Proposals
{
    /// <summary>
    /// Proposal to transfer a unit between containers.
    /// </summary>
    public sealed class AITransferUnitProposal : AIProposal
    {
        public ContainerNode SourceContainer { get; }

        public ContainerNode Destination { get; }

        public IManufacturable Unit { get; }

        public Fleet TargetFleet { get; }

        public Planet TargetPlanet { get; }

        /// <summary>
        /// Creates a unit transfer proposal.
        /// </summary>
        /// <param name="sourceContainer">Container currently holding the unit.</param>
        /// <param name="destination">Container that should receive the unit.</param>
        /// <param name="unit">Unit to transfer.</param>
        /// <param name="targetFleet">Fleet being reinforced.</param>
        /// <param name="targetPlanet">Strategic target associated with the receiving fleet.</param>
        public AITransferUnitProposal(
            ContainerNode sourceContainer,
            ContainerNode destination,
            IManufacturable unit,
            Fleet targetFleet,
            Planet targetPlanet
        )
        {
            SourceContainer = sourceContainer;
            Destination = destination;
            Unit = unit;
            TargetFleet = targetFleet;
            TargetPlanet = targetPlanet;
        }

        /// <summary>
        /// Returns a stable sort key for transfer proposals.
        /// </summary>
        /// <returns>A stable sort key.</returns>
        public override string GetSortKey()
        {
            return string.Join(
                ":",
                "transfer-unit",
                SourceContainer?.InstanceID,
                Destination?.InstanceID,
                Unit?.InstanceID,
                TargetPlanet?.InstanceID
            );
        }

        /// <summary>
        /// Returns whether this proposal may be selected.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if this proposal may be selected.</returns>
        public override bool CanSelect(AITurnContext context)
        {
            return IsStillValid(context);
        }

        /// <summary>
        /// Returns whether this proposal may execute against the current game state.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if this proposal may execute.</returns>
        public override bool CanExecute(AITurnContext context)
        {
            return IsStillValid(context)
                && context.Movement != null
                && context.SelectionState?.CanTransferAfterOrbitalRetirement(
                    context,
                    this,
                    live: true
                ) != false;
        }

        /// <summary>
        /// Checks whether a selected planet regiment can board its stationary fleet immediately.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True when normal movement validation permits boarding at the same planet with no transit.</returns>
        internal bool CanBoardImmediately(AITurnContext context)
        {
            if (
                Unit is not Regiment regiment
                || SourceContainer is not Planet sourcePlanet
                || Destination != TargetFleet
                || sourcePlanet.InstanceID != TargetFleet?.GetParentOfType<Planet>()?.InstanceID
                || !CanExecute(context)
                || context.MovementQueries == null
            )
                return false;

            return context.MovementQueries.TryGetSelectionTransitTicks(
                    new[] { regiment },
                    Destination,
                    context.Faction.InstanceID,
                    out int transitTicks
                )
                && transitTicks == 0;
        }

        /// <summary>
        /// Requests the unit transfer.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        public override void Execute(AITurnContext context)
        {
            if (CanExecute(context))
                ExecuteValidated(context);
        }

        /// <summary>
        /// Submits the validated transfer to the movement command.
        /// </summary>
        /// <param name="context">The unchanged context in which transfer eligibility was checked.</param>
        internal override void ExecuteValidated(AITurnContext context)
        {
            if (Unit is not ISceneNode sceneNode)
                return;

            context.Movement.TryRequestMove(
                new ISceneNode[] { sceneNode },
                Destination,
                context.Faction.InstanceID
            );
        }

        /// <summary>
        /// Returns whether the transfer proposal still has valid inputs.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if the transfer is still valid.</returns>
        private bool IsStillValid(AITurnContext context)
        {
            if (
                context?.Faction == null
                || SourceContainer == null
                || Destination == null
                || Unit == null
                || TargetFleet == null
                || TargetPlanet == null
            )
                return false;

            if (SourceContainer == Destination)
                return false;

            if (!IsOwnedBy(context, SourceContainer))
                return false;

            if (Destination.GetOwnerInstanceID() != context.Faction.InstanceID)
                return false;

            if (Unit.GetOwnerInstanceID() != context.Faction.InstanceID)
                return false;

            if (Unit.GetParent() != SourceContainer)
                return false;

            if (Unit.Movement != null || Unit.ManufacturingStatus != ManufacturingStatus.Complete)
                return false;

            if (SourceContainer is Fleet sourceFleet)
            {
                if (
                    Unit is CapitalShip capitalShip
                        ? !context.StrategicPlan.CanReleaseCapitalShip(
                            sourceFleet,
                            capitalShip,
                            destinationFleet: TargetFleet
                        )
                        : !CanMoveFromSourceFleet(sourceFleet)
                )
                    return false;
            }

            if (!CanMoveToTargetFleet(context))
                return false;

            return true;
        }

        /// <summary>
        /// Returns whether a source fleet may donate units.
        /// </summary>
        /// <param name="sourceFleet">Fleet currently holding the unit.</param>
        /// <returns>True if the source fleet may donate units.</returns>
        private bool CanMoveFromSourceFleet(Fleet sourceFleet)
        {
            if (sourceFleet.Movement != null || sourceFleet.IsInCombat)
                return false;

            return sourceFleet.Order == null;
        }

        /// <summary>
        /// Returns whether the target fleet can receive this transfer.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>True if the target fleet can receive the unit.</returns>
        private bool CanMoveToTargetFleet(AITurnContext context)
        {
            if (!context.StrategicPlan.CanReinforce(TargetFleet))
                return false;

            if (Unit is Regiment && TargetFleet.FindShipForRegiment() == null)
                return false;

            FleetOrder order = TargetFleet.Order;
            if (order == null || order.TargetPlanetId != TargetPlanet.InstanceID)
                return false;

            if (order.OrderType == FleetOrderType.Defend)
                return context.Assessment.IsOwnedPlanet(TargetPlanet)
                    && context.StrategicPlan.GetDefenseStrength(TargetPlanet) > 0
                    && (
                        Unit is not CapitalShip capitalShip
                        || !capitalShip.HasRole(CapitalShipRole.Transport)
                    );

            string targetOwnerId = TargetPlanet.GetOwnerInstanceID();
            return order.OrderType == FleetOrderType.Attack
                && !string.IsNullOrEmpty(targetOwnerId)
                && targetOwnerId != context.Faction.InstanceID;
        }
    }
}
