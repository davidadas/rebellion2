using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

/// <summary>
/// Owns advisor construction targeting and routes valid destinations to construction windows.
/// </summary>
public sealed class AdvisorCommandController : ITargetingReceiver
{
    private readonly Func<Faction> getFaction;
    private readonly TargetingController targetingController;
    private readonly Func<IReadOnlyList<GalaxyMapSector>> getSectors;
    private readonly Action<
        GalaxyMapPlanet,
        GalaxyMapPlanet,
        FacilityWindowTab,
        ISceneNode
    > openConstructionWindow;

    /// <summary>
    /// Creates the advisor command controller.
    /// </summary>
    /// <param name="getFaction">Returns the current player faction.</param>
    /// <param name="targetingController">Owns the active strategy targeting request.</param>
    /// <param name="getSectors">Returns the current visible galaxy sectors.</param>
    /// <param name="openConstructionWindow">Opens construction for a producer and destination.</param>
    public AdvisorCommandController(
        Func<Faction> getFaction,
        TargetingController targetingController,
        Func<IReadOnlyList<GalaxyMapSector>> getSectors,
        Action<
            GalaxyMapPlanet,
            GalaxyMapPlanet,
            FacilityWindowTab,
            ISceneNode
        > openConstructionWindow
    )
    {
        this.getFaction = getFaction ?? throw new ArgumentNullException(nameof(getFaction));
        this.targetingController =
            targetingController ?? throw new ArgumentNullException(nameof(targetingController));
        this.getSectors = getSectors ?? throw new ArgumentNullException(nameof(getSectors));
        this.openConstructionWindow =
            openConstructionWindow
            ?? throw new ArgumentNullException(nameof(openConstructionWindow));
    }

    /// <summary>
    /// Begins construction-destination targeting for one manufacturing category.
    /// </summary>
    /// <param name="manufacturingType">The requested manufacturing category.</param>
    /// <param name="sourceX">The source-space horizontal hotspot coordinate.</param>
    /// <param name="sourceY">The source-space vertical hotspot coordinate.</param>
    public void BeginConstruction(ManufacturingType manufacturingType, int sourceX, int sourceY)
    {
        targetingController.Begin(
            new TargetingRequest(
                GameText.Label("Select construction destination"),
                new AdvisorConstructionTargetingSource(manufacturingType),
                this
            ),
            sourceX,
            sourceY
        );
    }

    /// <summary>
    /// Resolves a selected destination and opens construction from its nearest idle producer.
    /// </summary>
    /// <param name="request">The completed targeting request.</param>
    /// <param name="target">The selected target.</param>
    public void OnTargetSelected(TargetingRequest request, object target)
    {
        if (
            request?.Source is not AdvisorConstructionTargetingSource source
            || target is not StrategyMissionTarget missionTarget
            || missionTarget.Planet?.Planet == null
        )
            return;

        ManufacturingType manufacturingType = source.ManufacturingType;
        Faction faction = getFaction();
        Planet producer = FindProducerPlanet(
            faction,
            manufacturingType,
            missionTarget.Planet.Planet
        );
        GalaxyMapPlanet producerView = FindGalaxyMapPlanet(producer?.InstanceID);
        if (producerView == null)
            return;

        FacilityWindowTab? manufacturingTab = FacilityManufacturingLaneCatalog.GetTab(
            manufacturingType
        );
        if (!manufacturingTab.HasValue)
            return;

        openConstructionWindow(
            producerView,
            missionTarget.Planet,
            manufacturingTab.Value,
            missionTarget.Item
        );
    }

    /// <summary>
    /// Handles targeting cancellation without retaining advisor command state.
    /// </summary>
    /// <param name="request">The cancelled targeting request.</param>
    public void OnTargetingCancelled(TargetingRequest request) { }

    /// <summary>
    /// Finds the nearest owned planet with idle capacity for one manufacturing category.
    /// </summary>
    /// <param name="faction">The player faction.</param>
    /// <param name="manufacturingType">The required manufacturing category.</param>
    /// <param name="destination">The requested destination planet.</param>
    /// <returns>The nearest eligible producer, or null when none exists.</returns>
    internal static Planet FindProducerPlanet(
        Faction faction,
        ManufacturingType manufacturingType,
        Planet destination
    )
    {
        if (faction == null || destination == null)
            return null;

        return faction
            .GetOwnedUnitsByType<Planet>()
            .Where(planet =>
                planet?.IsDestroyed == false
                && string.Equals(
                    planet.GetOwnerInstanceID(),
                    faction.InstanceID,
                    StringComparison.Ordinal
                )
                && planet.GetIdleManufacturingFacilities(manufacturingType) > 0
            )
            .OrderBy(planet => planet.GetRawDistanceTo(destination))
            .FirstOrDefault();
    }

    /// <summary>
    /// Finds one current galaxy-map projection by persistent planet identifier.
    /// </summary>
    /// <param name="planetInstanceId">The persistent planet identifier.</param>
    /// <returns>The current galaxy-map planet, or null when it is not visible.</returns>
    private GalaxyMapPlanet FindGalaxyMapPlanet(string planetInstanceId)
    {
        if (string.IsNullOrEmpty(planetInstanceId))
            return null;

        return getSectors()
            .SelectMany(sector => sector.Planets)
            .FirstOrDefault(planet => planet.Planet?.InstanceID == planetInstanceId);
    }

    /// <summary>
    /// Identifies an advisor construction request as manufacturing-destination targeting.
    /// </summary>
    private sealed class AdvisorConstructionTargetingSource : IStrategyTargetingSource
    {
        StrategyMenuAction IStrategyTargetingSource.Action => StrategyMenuAction.Destination;

        public ManufacturingType ManufacturingType { get; }

        /// <summary>
        /// Creates an advisor construction targeting source for one manufacturing category.
        /// </summary>
        /// <param name="manufacturingType">The requested manufacturing category.</param>
        public AdvisorConstructionTargetingSource(ManufacturingType manufacturingType)
        {
            ManufacturingType = manufacturingType;
        }
    }
}
