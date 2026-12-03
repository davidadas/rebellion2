using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.PlayerRequests;
using Rebellion.SceneGraph;
using Rebellion.Util.DependencyInjection;

/// <summary>
/// Evaluates and starts construction orders against the current game state.
/// </summary>
public sealed class ConstructionOrderController
{
    private readonly IServiceLocator services;
    private readonly IPlayerRequestDispatcher playerRequests;

    /// <summary>
    /// Creates a construction order controller.
    /// </summary>
    /// <param name="services">Resolves the active game's commands and queries.</param>
    /// <param name="playerRequests">Completes production requests through the session action boundary.</param>
    public ConstructionOrderController(
        IServiceLocator services,
        IPlayerRequestDispatcher playerRequests
    )
    {
        this.services = services ?? throw new ArgumentNullException(nameof(services));
        this.playerRequests =
            playerRequests ?? throw new ArgumentNullException(nameof(playerRequests));
    }

    /// <summary>
    /// Gets the build templates currently available for a manufacturing panel.
    /// </summary>
    /// <param name="manufacturingTab">The manufacturing facility tab.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns>The available build templates in display order.</returns>
    public IReadOnlyList<IManufacturable> GetBuildSelection(
        FacilityWindowTab manufacturingTab,
        string playerFactionId
    )
    {
        ManufacturingType? manufacturingType =
            FacilityManufacturingLaneCatalog.GetManufacturingType(manufacturingTab);
        if (!manufacturingType.HasValue)
            return Array.Empty<IManufacturable>();

        return services
            .GetService<ManufacturingQueries>()
            .GetUnlockedManufacturables(manufacturingType.Value, playerFactionId)
            .Where(item => BelongsToManufacturingTab(item, manufacturingTab))
            .Where(item => IManufacturable.CanBeManufacturedBy(item, playerFactionId))
            .OrderBy(item => item.GetDisplayName(), StringComparer.CurrentCultureIgnoreCase)
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// Gets the selectable item indexes that can currently be assigned to the production lane.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="destination">The node that will receive manufactured units.</param>
    /// <param name="items">The available build templates.</param>
    /// <param name="buildCount">The requested quantity.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <returns>The indexes whose templates can be assigned to the production lane.</returns>
    public HashSet<int> GetCanStartSelections(
        Planet producer,
        ISceneNode destination,
        IReadOnlyList<IManufacturable> items,
        int buildCount,
        string playerFactionId
    )
    {
        HashSet<int> selections = new HashSet<int>();
        if (items == null)
            return selections;

        for (int index = 0; index < items.Count; index++)
        {
            if (
                services
                    .GetService<ManufacturingQueries>()
                    .CanSetManufacturingOrder(
                        producer,
                        items[index],
                        destination,
                        buildCount,
                        playerFactionId
                    )
            )
                selections.Add(index);
        }

        return selections;
    }

    /// <summary>
    /// Calculates completion and deployment estimates for selectable build templates.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="destination">The node that will receive manufactured units.</param>
    /// <param name="items">The available build templates.</param>
    /// <param name="buildCount">The requested quantity.</param>
    /// <param name="canStartSelections">The indexes currently eligible to start.</param>
    /// <returns>One estimate per build template, with null entries for unavailable items.</returns>
    public IReadOnlyList<ConstructionBuildEstimate> GetBuildEstimates(
        Planet producer,
        ISceneNode destination,
        IReadOnlyList<IManufacturable> items,
        int buildCount,
        IReadOnlyCollection<int> canStartSelections
    )
    {
        if (items == null)
            return Array.Empty<ConstructionBuildEstimate>();

        List<ConstructionBuildEstimate> estimates = new List<ConstructionBuildEstimate>(
            items.Count
        );
        for (int index = 0; index < items.Count; index++)
        {
            estimates.Add(
                canStartSelections?.Contains(index) == true
                    ? CreateBuildEstimate(producer, destination, items[index], buildCount)
                    : null
            );
        }

        return estimates.AsReadOnly();
    }

    /// <summary>
    /// Sets an eligible construction order.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="destination">The node that will receive manufactured units.</param>
    /// <param name="selected">The selected build template.</param>
    /// <param name="buildCount">The requested quantity.</param>
    /// <returns>True when the production lane accepted the order.</returns>
    public async Task<bool> TrySetConstructionOrderAsync(
        Planet producer,
        ISceneNode destination,
        IManufacturable selected,
        int buildCount
    )
    {
        if (selected == null)
            return false;
        PlayerRequestOutcome result = await playerRequests.ExecuteAsync(
            new SetManufacturingOrderRequest
            {
                ProducerPlanetID = producer?.InstanceID,
                DestinationID = destination?.InstanceID,
                TemplateTypeID = selected.GetTypeID(),
                ManufacturingType = selected.GetManufacturingType(),
                Quantity = buildCount,
            }
        );
        return result.Accepted;
    }

    /// <summary>
    /// Creates a build estimate when either completion or deployment can be calculated.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="destination">The node that will receive manufactured units.</param>
    /// <param name="selected">The selected build template.</param>
    /// <param name="buildCount">The requested quantity.</param>
    /// <returns>The available estimates, or null when neither value can be calculated.</returns>
    private ConstructionBuildEstimate CreateBuildEstimate(
        Planet producer,
        ISceneNode destination,
        IManufacturable selected,
        int buildCount
    )
    {
        int? completionTicks = CalculateCompletionTicks(producer, selected, buildCount);
        int? deploymentTicks = CalculateDeploymentTicks(producer, destination, selected);
        return completionTicks.HasValue || deploymentTicks.HasValue
            ? new ConstructionBuildEstimate(completionTicks, deploymentTicks)
            : null;
    }

    /// <summary>
    /// Calculates the manufacturing duration for a requested quantity.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="selected">The selected build template.</param>
    /// <param name="buildCount">The requested quantity.</param>
    /// <returns>The completion duration, or null when no facility can manufacture the item.</returns>
    private static int? CalculateCompletionTicks(
        Planet producer,
        IManufacturable selected,
        int buildCount
    )
    {
        return ManufacturingQueries.EstimateManufacturingOrderTicks(producer, selected, buildCount);
    }

    /// <summary>
    /// Calculates the transit duration from the producer to the selected destination.
    /// </summary>
    /// <param name="producer">The planet performing the manufacturing.</param>
    /// <param name="destination">The node that will receive manufactured units.</param>
    /// <param name="selected">The selected build template.</param>
    /// <returns>The deployment duration, or null when delivery cannot be evaluated.</returns>
    private int? CalculateDeploymentTicks(
        Planet producer,
        ISceneNode destination,
        IManufacturable selected
    )
    {
        if (selected is not IMovable movable)
            return null;

        if (destination is not ContainerNode destinationContainer)
            return null;

        return services
            .GetService<MovementQueries>()
            .TryEstimateManufacturedTransitTicks(
                movable,
                producer,
                destinationContainer,
                out int transitTicks,
                ownerInstanceId: producer?.GetOwnerInstanceID()
            )
            ? transitTicks
            : null;
    }

    /// <summary>
    /// Determines whether a build template belongs to an authored manufacturing panel.
    /// </summary>
    /// <param name="item">The build template.</param>
    /// <param name="manufacturingTab">The manufacturing facility tab.</param>
    /// <returns>True when the item belongs to the panel.</returns>
    private static bool BelongsToManufacturingTab(
        IManufacturable item,
        FacilityWindowTab manufacturingTab
    )
    {
        return manufacturingTab switch
        {
            FacilityWindowTab.Shipyards => item is CapitalShip or Starfighter,
            FacilityWindowTab.Training => item is Regiment or SpecialForces,
            FacilityWindowTab.Construction => item is Building,
            _ => false,
        };
    }
}

/// <summary>
/// Contains immutable completion and deployment estimates for one build template.
/// </summary>
public sealed class ConstructionBuildEstimate
{
    public int? CompletionTicks { get; }

    public int? DeploymentTicks { get; }

    /// <summary>
    /// Creates a construction estimate.
    /// </summary>
    /// <param name="completionTicks">The manufacturing duration, or null when unavailable.</param>
    /// <param name="deploymentTicks">The deployment duration, or null when unavailable.</param>
    public ConstructionBuildEstimate(int? completionTicks, int? deploymentTicks)
    {
        CompletionTicks = completionTicks;
        DeploymentTicks = deploymentTicks;
    }
}
