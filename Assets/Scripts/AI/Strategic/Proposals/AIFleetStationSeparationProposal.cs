using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Logging;

namespace Rebellion.AI.Proposals
{
    /// <summary>
    /// Separates stationary capital ships from mobile AI fleets at their current planet.
    /// </summary>
    public sealed class AIFleetStationSeparationProposal : AIProposal
    {
        public Fleet Fleet { get; }

        internal override AIProposalPriority Priority => AIProposalPriority.Mandatory;

        /// <summary>
        /// Targets a fleet that may contain both mobile and stationary ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        public AIFleetStationSeparationProposal(Fleet fleet) => Fleet = fleet;

        /// <summary>
        /// Orders separation proposals by fleet identity.
        /// </summary>
        /// <returns>The stable sort key for this fleet.</returns>
        public override string GetSortKey() => $"fleet-station-separation:{Fleet?.InstanceID}";

        /// <summary>
        /// Checks whether the planner can select this fleet for separation.
        /// </summary>
        /// <param name="context">The planning faction's turn.</param>
        /// <returns>True when the fleet is eligible for separation.</returns>
        public override bool CanSelect(AITurnContext context) => CanSeparate(context);

        /// <summary>
        /// Rechecks fleet eligibility after other orders may have changed its composition.
        /// </summary>
        /// <param name="context">The executing faction's turn.</param>
        /// <returns>True when separation is still possible.</returns>
        public override bool CanExecute(AITurnContext context) => CanSeparate(context);

        /// <summary>
        /// Forms a separate battle fleet for the stationary ships at their current planet.
        /// </summary>
        /// <param name="context">The faction and game issuing the order.</param>
        public override void Execute(AITurnContext context)
        {
            if (!CanSeparate(context))
                return;

            CapitalShip[] stations = Fleet.GetChildren<CapitalShip>().Where(IsStationary).ToArray();
            Fleet separated = new FleetCommands(context.Game).CreateFleet(
                stations,
                context.Faction.InstanceID
            );
            if (separated != null)
                separated.RoleType = FleetRoleType.Battle;
            else
                GameLogger.Warning(
                    $"Unable to separate stationary ships from {Fleet.GetDisplayName()}."
                );
        }

        /// <summary>
        /// Checks for an owned fleet at a planet, outside combat and transit, with both ship types.
        /// </summary>
        /// <param name="context">The turn requesting the split.</param>
        /// <returns>True when stationary ships can split off and leave a mobile force.</returns>
        private bool CanSeparate(AITurnContext context) =>
            context?.Game != null
            && context.Faction != null
            && Fleet?.GetOwnerInstanceID() == context.Faction.InstanceID
            && Fleet.Movement == null
            && !Fleet.IsInCombat
            && Fleet.GetParentOfType<Planet>() != null
            && Fleet.GetChildren<CapitalShip>().Any(IsStationary)
            && Fleet
                .GetChildren<CapitalShip>()
                .Any(ship =>
                    ship.OwnerInstanceID == Fleet.OwnerInstanceID
                    && ship.ManufacturingStatus == ManufacturingStatus.Complete
                    && ship.Movement == null
                    && ship.GetOperationalHyperdrive() > 0
                );

        /// <summary>
        /// Distinguishes stationary ships from ships stranded by hyperdrive damage.
        /// </summary>
        /// <param name="ship">The fleet member to inspect.</param>
        /// <returns>True for an owned, completed ship outside transit with no working or disabled drive.</returns>
        private bool IsStationary(CapitalShip ship) =>
            ship.OwnerInstanceID == Fleet.OwnerInstanceID
            && ship.ManufacturingStatus == ManufacturingStatus.Complete
            && ship.Movement == null
            && ship.GetOperationalHyperdrive() <= 0
            && !MovementQueries.HasDisabledHyperdrives(ship);
    }
}
