using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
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

        public AIFleetStationSeparationProposal(Fleet fleet) => Fleet = fleet;

        public override string GetSortKey() => $"fleet-station-separation:{Fleet?.InstanceID}";

        public override bool CanSelect(AITurnContext context) => CanSeparate(context);

        public override bool CanExecute(AITurnContext context) => CanSeparate(context);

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

        private bool IsStationary(CapitalShip ship) =>
            ship.OwnerInstanceID == Fleet.OwnerInstanceID
            && ship.ManufacturingStatus == ManufacturingStatus.Complete
            && ship.Movement == null
            && ship.GetOperationalHyperdrive() <= 0
            && !MovementQueries.HasDisabledHyperdrives(ship);
    }
}
