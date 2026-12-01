using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Proposals;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.AI.Planners
{
    /// <summary>
    /// Builds proposals for surplus shipyard retirement.
    /// </summary>
    public sealed class AIFacilityRemovalPlanner : IAIProposalPlanner
    {
        /// <summary>
        /// Returns retirement proposals for facility allocations that exceed their caps.
        /// </summary>
        /// <param name="context">The current AI turn context.</param>
        /// <returns>Facility-retirement proposals.</returns>
        public List<AIProposal> Plan(AITurnContext context)
        {
            List<AIProposal> proposals = new List<AIProposal>();
            if (
                context?.Assessment == null
                || context.Maintenance == null
                || context.Manufacturing == null
            )
                return proposals;

            if (
                context.Game.Config.AI.Selection.MaintenanceRecovery.Enabled
                || context.Assessment.ProjectedMaintenanceHeadroom >= 0
            )
                return proposals;

            int minimumShipyardCount = context.StrategicPlan.GetInfrastructureTarget(
                BuildingType.Shipyard
            );
            List<(Planet Planet, int Removable, int Rate)> sites = context
                .Assessment.OwnedPlanets.Select(planet =>
                {
                    List<Building> facilities = AIFacilityRemovalProposal
                        .GetFacilities(context, planet)
                        .Where(building =>
                            building.GetOwnerInstanceID() == context.Faction.InstanceID
                            && building.GetBuildingType() == BuildingType.Shipyard
                            && building.IsEnabled
                            && building.GetProductionRate(ManufacturingType.Ship) > 0
                        )
                        .ToList();
                    return (
                        Planet: planet,
                        Removable: facilities.Count(building =>
                            !building.HasAdditionalProductionOutputs()
                        ),
                        Rate: facilities.Sum(building => building.GetProcessRate())
                    );
                })
                .Where(site => site.Removable > 0)
                .OrderBy(site => site.Rate)
                .ThenBy(site => context.Assessment.GetPlanetValue(site.Planet))
                .ThenBy(site => site.Planet.InstanceID, StringComparer.Ordinal)
                .ToList();
            int surplusCount = Math.Max(
                0,
                context.StrategicPlan.GetInfrastructureCount(BuildingType.Shipyard)
                    - minimumShipyardCount
            );
            foreach (var site in sites)
            {
                if (surplusCount <= 0)
                    break;

                int removalCount = Math.Min(site.Removable, surplusCount);
                if (removalCount == 0)
                    continue;
                proposals.Add(
                    new AIFacilityRemovalProposal(
                        site.Planet,
                        BuildingType.Shipyard,
                        removalCount,
                        minimumShipyardCount
                    )
                );
                surplusCount -= removalCount;
            }

            return proposals;
        }
    }
}
