using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using UnityEngine;
using Point = global::System.Drawing.Point;

/// <summary>
/// Projects planet-sector game state into immutable presentation data.
/// </summary>
internal sealed class PlanetSectorWindowProjector
{
    private static readonly Color32 _barBackgroundColor = new Color32(160, 160, 160, 255);
    private static readonly Color32 _energyAvailableColor = new Color32(64, 132, 255, 255);
    private static readonly Color32 _energyCapacityColor = new Color32(255, 255, 255, 255);
    private static readonly Color32 _energyEmptyColor = new Color32(0, 0, 255, 255);
    private static readonly Color32 _rawAvailableColor = new Color32(236, 106, 46, 255);
    private static readonly Color32 _rawCapacityColor = new Color32(255, 255, 84, 255);

    private readonly Func<UIContext> getUIContext;

    /// <summary>
    /// Creates a planet-sector presentation projector.
    /// </summary>
    /// <param name="getUIContext">Returns the current strategy presentation context.</param>
    public PlanetSectorWindowProjector(Func<UIContext> getUIContext)
    {
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
    }

    /// <summary>
    /// Creates the complete presentation for one planet-sector window.
    /// </summary>
    /// <param name="mapSector">The represented galaxy-map sector.</param>
    /// <param name="selectedPlanetInstanceId">The selected planet identifier.</param>
    /// <param name="selectedIcon">The selected planet icon.</param>
    /// <param name="hoveredPlanetInstanceId">The hovered planet identifier.</param>
    /// <param name="hoveredIcon">The hovered planet icon.</param>
    /// <param name="waypointPlan">The active uncommitted waypoint plan, or null.</param>
    /// <param name="selectedFleetInstanceIds">The fleets selected in open strategy windows.</param>
    /// <param name="showAllWaypointRoutes">Whether every player waypoint route is visible.</param>
    /// <param name="filterMode">The galactic-information filter applied to visible planets.</param>
    /// <param name="visibleSectors">All faction-filtered strategy sectors.</param>
    /// <param name="missionDropPlanetInstanceId">The planet exposing a transient mission drop target.</param>
    /// <param name="transits">The visible journeys across all sectors.</param>
    /// <returns>The immutable planet-sector presentation.</returns>
    public PlanetSectorWindowRenderData CreateRenderData(
        GalaxyMapSector mapSector,
        string selectedPlanetInstanceId,
        PlanetIcon selectedIcon,
        string hoveredPlanetInstanceId,
        PlanetIcon hoveredIcon,
        StrategyWindowTargetingSource waypointPlan = null,
        IReadOnlyCollection<string> selectedFleetInstanceIds = null,
        bool showAllWaypointRoutes = false,
        GalacticInformationFilterMode filterMode = GalacticInformationFilterMode.DisplayOff,
        IReadOnlyList<GalaxyMapSector> visibleSectors = null,
        string missionDropPlanetInstanceId = null,
        IReadOnlyList<MapTransitRenderData> transits = null
    )
    {
        UIContext uiContext = GetUIContext();
        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        GalacticInformationFilterTheme filter = GalacticInformationMarkerProjector.ResolveFilter(
            uiContext.GetPlayerFactionTheme(),
            filterMode
        );
        PlanetSector sector = mapSector?.PlanetSector;
        IReadOnlyList<GalaxyMapPlanet> planets =
            mapSector?.Planets ?? Array.Empty<GalaxyMapPlanet>();
        List<PlanetSectorPlanetRenderData> presentations = new List<PlanetSectorPlanetRenderData>(
            planets.Count
        );
        for (int planetIndex = 0; planetIndex < planets.Count; planetIndex++)
        {
            presentations.Add(
                CreatePlanetData(
                    uiContext,
                    sector,
                    planets[planetIndex],
                    planetIndex,
                    selectedPlanetInstanceId,
                    selectedIcon,
                    hoveredPlanetInstanceId,
                    hoveredIcon,
                    playerFactionId,
                    filter,
                    missionDropPlanetInstanceId
                )
            );
        }

        ProjectWaypointRoutes(
            mapSector,
            waypointPlan,
            out List<PlanetSectorWaypointSegmentRenderData> waypointSegments,
            out List<PlanetSectorWaypointRenderData> waypoints,
            selectedFleetInstanceIds,
            showAllWaypointRoutes,
            visibleSectors
        );
        Point origin = sector?.GetPosition() ?? Point.Empty;
        return new PlanetSectorWindowRenderData(
            sector?.GetDisplayName(),
            presentations,
            waypointSegments,
            waypoints,
            transits,
            new Vector2Int(origin.X, origin.Y)
        );
    }

    /// <summary>
    /// Projects only the waypoint layer for one visible planet sector.
    /// </summary>
    /// <param name="mapSector">The represented galaxy-map sector.</param>
    /// <param name="waypointPlan">The active uncommitted waypoint plan, or null.</param>
    /// <param name="segments">Receives route segments with two visible endpoints.</param>
    /// <param name="waypoints">Receives numbered route stops visible in the sector.</param>
    /// <param name="selectedFleetInstanceIds">The fleet routes visible through selection.</param>
    /// <param name="showAllRoutes">Whether every player waypoint route is visible.</param>
    /// <param name="visibleSectors">All faction-filtered strategy sectors.</param>
    internal void ProjectWaypointRoutes(
        GalaxyMapSector mapSector,
        StrategyWindowTargetingSource waypointPlan,
        out List<PlanetSectorWaypointSegmentRenderData> segments,
        out List<PlanetSectorWaypointRenderData> waypoints,
        IReadOnlyCollection<string> selectedFleetInstanceIds = null,
        bool showAllRoutes = false,
        IReadOnlyList<GalaxyMapSector> visibleSectors = null
    )
    {
        UIContext uiContext = GetUIContext();
        List<FleetWaypointRoute> resolvedRoutes = FleetWaypointRouteResolver.Resolve(
            visibleSectors
                ?? (mapSector == null ? Array.Empty<GalaxyMapSector>() : new[] { mapSector }),
            uiContext.GetPlayerFactionInstanceID(),
            waypointPlan,
            selectedFleetInstanceIds,
            showAllRoutes
        );
        segments = new List<PlanetSectorWaypointSegmentRenderData>();
        waypoints = new List<PlanetSectorWaypointRenderData>();
        IReadOnlyList<GalaxyMapPlanet> planets =
            mapSector?.Planets ?? Array.Empty<GalaxyMapPlanet>();
        if (planets.Count == 0)
            return;

        Dictionary<string, int> visiblePlanetIndices = new Dictionary<string, int>(
            StringComparer.Ordinal
        );
        for (int index = 0; index < planets.Count; index++)
        {
            string planetId = planets[index]?.Planet?.InstanceID;
            if (!string.IsNullOrEmpty(planetId))
                visiblePlanetIndices[planetId] = index;
        }

        foreach (FleetWaypointRoute route in resolvedRoutes)
        {
            AddProjectedWaypointRoute(segments, waypoints, route, visiblePlanetIndices);
        }
    }

    /// <summary>
    /// Projects one fleet route onto visible planet indices in a sector window.
    /// </summary>
    /// <param name="segments">The collection receiving visible route segments.</param>
    /// <param name="waypoints">The collection receiving visible waypoint markers.</param>
    /// <param name="route">The resolved fleet route.</param>
    /// <param name="visiblePlanetIndices">The visible planet indices keyed by identifier.</param>
    private static void AddProjectedWaypointRoute(
        ICollection<PlanetSectorWaypointSegmentRenderData> segments,
        ICollection<PlanetSectorWaypointRenderData> waypoints,
        FleetWaypointRoute route,
        IReadOnlyDictionary<string, int> visiblePlanetIndices
    )
    {
        int? previousPlanetIndex =
            route?.OriginPlanet != null
            && visiblePlanetIndices.TryGetValue(
                route.OriginPlanet.InstanceID,
                out int visibleOriginIndex
            )
                ? visibleOriginIndex
                : null;
        foreach (
            FleetWaypointRouteStop stop in route?.Stops ?? Array.Empty<FleetWaypointRouteStop>()
        )
        {
            int? waypointPlanetIndex = visiblePlanetIndices.TryGetValue(
                stop.Planet.InstanceID,
                out int visiblePlanetIndex
            )
                ? visiblePlanetIndex
                : null;
            if (previousPlanetIndex.HasValue && waypointPlanetIndex.HasValue)
            {
                segments.Add(
                    new PlanetSectorWaypointSegmentRenderData(
                        previousPlanetIndex.Value,
                        waypointPlanetIndex.Value
                    )
                );
            }
            if (waypointPlanetIndex.HasValue)
            {
                waypoints.Add(
                    new PlanetSectorWaypointRenderData(stop.Order, waypointPlanetIndex.Value)
                );
            }

            previousPlanetIndex = waypointPlanetIndex;
        }
    }

    /// <summary>
    /// Creates one planet presentation.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="sector">The represented planet sector.</param>
    /// <param name="strategyPlanet">The represented strategy planet.</param>
    /// <param name="planetIndex">The planet's stable position in the rendered sector.</param>
    /// <param name="selectedPlanetInstanceId">The selected planet identifier.</param>
    /// <param name="selectedIcon">The selected planet icon.</param>
    /// <param name="hoveredPlanetInstanceId">The hovered planet identifier.</param>
    /// <param name="hoveredIcon">The hovered planet icon.</param>
    /// <param name="playerFactionId">The viewing player's faction identifier.</param>
    /// <param name="filter">The active galactic-information filter, or null.</param>
    /// <param name="missionDropPlanetInstanceId">The planet exposing a transient mission drop target.</param>
    /// <returns>The immutable planet presentation.</returns>
    private static PlanetSectorPlanetRenderData CreatePlanetData(
        UIContext uiContext,
        PlanetSector sector,
        GalaxyMapPlanet strategyPlanet,
        int planetIndex,
        string selectedPlanetInstanceId,
        PlanetIcon selectedIcon,
        string hoveredPlanetInstanceId,
        PlanetIcon hoveredIcon,
        string playerFactionId,
        GalacticInformationFilterTheme filter,
        string missionDropPlanetInstanceId
    )
    {
        Planet planet = strategyPlanet?.Planet;
        string planetInstanceId = planet?.InstanceID;
        string ownerFactionId = planet?.IsDestroyed == true ? null : planet?.OwnerInstanceID;
        string headquartersFactionId = ResolveHeadquartersFactionId(uiContext, planet);
        bool unexplored = planet?.IsUnexploredView == true;
        bool showPlanetDetails = !unexplored && planet?.IsDestroyed != true;
        string fleetFactionId = GetOverlayFactionID(planet, PlanetIcon.Fleet, playerFactionId);
        string missionFactionId = GetOverlayFactionID(planet, PlanetIcon.Mission, playerFactionId);
        if (
            planet?.IsDestroyed != true
            && string.IsNullOrEmpty(missionFactionId)
            && !string.IsNullOrEmpty(missionDropPlanetInstanceId)
            && string.Equals(
                missionDropPlanetInstanceId,
                planetInstanceId,
                StringComparison.Ordinal
            )
        )
        {
            missionFactionId = playerFactionId;
        }
        bool showUprising = showPlanetDetails && planet?.IsInUprising == true;
        int popularSupport = GetPlayerSupport(uiContext, planet);
        Texture2D fleetTexture = string.IsNullOrEmpty(fleetFactionId)
            ? null
            : GetOverlayTexture(uiContext, fleetFactionId, PlanetIcon.Fleet, false);
        Texture2D fleetPressedTexture = string.IsNullOrEmpty(fleetFactionId)
            ? null
            : GetOverlayTexture(uiContext, fleetFactionId, PlanetIcon.Fleet, true);
        Texture2D missionTexture = string.IsNullOrEmpty(missionFactionId)
            ? null
            : GetOverlayTexture(uiContext, missionFactionId, PlanetIcon.Mission, false);
        Texture2D missionPressedTexture = string.IsNullOrEmpty(missionFactionId)
            ? null
            : GetOverlayTexture(uiContext, missionFactionId, PlanetIcon.Mission, true);
        Texture2D galacticInformationTexture =
            filter == null || planet == null
                ? null
                : GalacticInformationMarkerProjector.ResolveTexture(
                    uiContext,
                    planet,
                    GalacticInformationFilterEvaluator.Evaluate(
                        uiContext.GetFactionPresentations(),
                        planet,
                        playerFactionId,
                        filter
                    )
                );

        return new PlanetSectorPlanetRenderData(
            planetIndex,
            CreatePlanetOffset(sector, planet),
            uiContext.GetPlanetTexture(planet, strategyPlanet?.PlanetIconPath),
            showUprising && !string.IsNullOrEmpty(ownerFactionId)
                ? uiContext.GetTexture(
                    uiContext
                        .GetTheme(ownerFactionId)
                        ?.PlanetOverlayTheme?.PlanetSectorUprisingImagePath
                )
                : null,
            !showPlanetDetails || !HasFacilities(planet)
                ? null
                : GetOverlayTexture(uiContext, ownerFactionId, PlanetIcon.Facility, false),
            !showPlanetDetails || !HasFacilities(planet)
                ? null
                : GetOverlayTexture(uiContext, ownerFactionId, PlanetIcon.Facility, true),
            !showPlanetDetails || !HasDefenses(planet)
                ? null
                : GetOverlayTexture(uiContext, ownerFactionId, PlanetIcon.Defense, false),
            !showPlanetDetails || !HasDefenses(planet)
                ? null
                : GetOverlayTexture(uiContext, ownerFactionId, PlanetIcon.Defense, true),
            fleetTexture,
            fleetPressedTexture,
            missionTexture,
            missionPressedTexture,
            showPlanetDetails && !string.IsNullOrEmpty(headquartersFactionId)
                ? uiContext.GetTexture(
                    uiContext
                        .GetTheme(headquartersFactionId)
                        ?.PlanetOverlayTheme?.PlanetSectorHeadquartersImagePath
                )
                : null,
            planet?.GetDisplayName(),
            uiContext.GetTheme(ownerFactionId)?.GetPrimaryColor() ?? Color.white,
            string.Equals(selectedPlanetInstanceId, planetInstanceId, StringComparison.Ordinal)
                ? selectedIcon
                : PlanetIcon.None,
            string.Equals(hoveredPlanetInstanceId, planetInstanceId, StringComparison.Ordinal)
                ? hoveredIcon
                : PlanetIcon.None,
            showPlanetDetails ? CreateEnergyBar(planet) : CreateHiddenBar(),
            showPlanetDetails ? CreateRawResourceBar(planet) : CreateHiddenBar(),
            showPlanetDetails
                ? CreateSupportBar(uiContext, planet, popularSupport)
                : CreateHiddenBar(),
            galacticInformationTexture
        );
    }

    /// <summary>
    /// Resolves the headquarters faction represented by a planet, including the player's mobile
    /// headquarters immediately after it is reparented to its destination for transit.
    /// </summary>
    /// <param name="uiContext">The active UI context.</param>
    /// <param name="planet">The projected planet.</param>
    /// <returns>The represented headquarters faction identifier, or null when none exists.</returns>
    private static string ResolveHeadquartersFactionId(UIContext uiContext, Planet planet)
    {
        if (uiContext == null || planet?.IsUnexploredView != false)
            return null;
        if (planet.IsHeadquarters && !string.IsNullOrEmpty(planet.OwnerInstanceID))
            return planet.OwnerInstanceID;

        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        bool receivesMovingHeadquarters =
            planet
                .GetChildren<Building>()
                .Any(building =>
                    building.BuildingType == BuildingType.Headquarters
                    && building.Movement != null
                    && string.Equals(
                        building.OwnerInstanceID,
                        playerFactionId,
                        StringComparison.Ordinal
                    )
                ) == true;
        return receivesMovingHeadquarters ? playerFactionId : null;
    }

    /// <summary>
    /// Gets a planet's projected galaxy offset from its parent sector.
    /// </summary>
    /// <param name="sector">The represented planet sector.</param>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The projected galaxy offset.</returns>
    private static Vector2Int CreatePlanetOffset(PlanetSector sector, Planet planet)
    {
        Point sectorPosition = sector?.GetPosition() ?? Point.Empty;
        Point planetPosition = planet?.GetPosition() ?? Point.Empty;
        return new Vector2Int(
            planetPosition.X - sectorPosition.X,
            planetPosition.Y - sectorPosition.Y
        );
    }

    /// <summary>
    /// Resolves one faction's normal or pressed planet overlay image.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="factionId">The represented faction identifier.</param>
    /// <param name="icon">The represented overlay icon.</param>
    /// <param name="pressed">Whether to resolve the pressed image.</param>
    /// <returns>The resolved image, or null.</returns>
    private static Texture2D GetOverlayTexture(
        UIContext uiContext,
        string factionId,
        PlanetIcon icon,
        bool pressed
    ) =>
        uiContext.GetSmoothTexture(
            GetOverlayImagePath(uiContext.GetTheme(factionId), icon, pressed)
        );

    /// <summary>
    /// Gets the configured planet marker image for an overlay category.
    /// </summary>
    /// <param name="theme">The faction whose marker artwork is requested.</param>
    /// <param name="icon">The represented overlay icon.</param>
    /// <param name="pressed">Whether to resolve the pressed image.</param>
    /// <returns>The image address, when configured.</returns>
    internal static string GetOverlayImagePath(FactionTheme theme, PlanetIcon icon, bool pressed)
    {
        PlanetOverlayIcons icons = theme?.PlanetOverlayTheme?.PlanetOverlayIcons;
        OverlayIconTheme overlay = icon switch
        {
            PlanetIcon.Facility => icons?.Buildings,
            PlanetIcon.Defense => icons?.Defenses,
            PlanetIcon.Fleet => icons?.Fleets,
            PlanetIcon.Mission => icons?.Missions,
            _ => null,
        };
        return pressed ? overlay?.HoverImagePath : overlay?.NormalImagePath;
    }

    /// <summary>
    /// Creates the energy-capacity bar presentation.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The energy bar presentation.</returns>
    private static PlanetSectorBarRenderData CreateEnergyBar(Planet planet)
    {
        if (planet == null)
        {
            return new PlanetSectorBarRenderData(
                true,
                0,
                0,
                1f,
                _energyEmptyColor,
                Color.clear,
                Color.clear
            );
        }

        int energyUsed = StrategyPlanetEnergy.GetUsed(planet);
        string tooltipText = $"Energy Consumption {energyUsed}/{planet.EnergyCapacity}";
        if (planet.EnergyCapacity <= 0)
        {
            return new PlanetSectorBarRenderData(
                true,
                0,
                energyUsed,
                1f,
                _energyEmptyColor,
                Color.clear,
                Color.clear,
                tooltipText
            );
        }

        return new PlanetSectorBarRenderData(
            true,
            planet.EnergyCapacity,
            energyUsed,
            0f,
            _energyCapacityColor,
            _energyAvailableColor,
            _barBackgroundColor,
            tooltipText
        );
    }

    /// <summary>
    /// Creates the raw-resource bar presentation.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The raw-resource bar presentation.</returns>
    private static PlanetSectorBarRenderData CreateRawResourceBar(Planet planet)
    {
        if (planet == null)
        {
            return new PlanetSectorBarRenderData(
                true,
                0,
                0,
                1f,
                _rawAvailableColor,
                Color.clear,
                Color.clear
            );
        }

        int minedResources = planet.GetRawMinedResources();
        string tooltipText = $"Raw Materials {minedResources}/{planet.NumRawResourceNodes}";
        if (planet.NumRawResourceNodes <= 0)
        {
            return new PlanetSectorBarRenderData(
                true,
                0,
                0,
                1f,
                _rawAvailableColor,
                Color.clear,
                Color.clear,
                tooltipText
            );
        }

        return new PlanetSectorBarRenderData(
            true,
            planet.NumRawResourceNodes,
            Mathf.Min(minedResources, planet.NumRawResourceNodes),
            0f,
            _rawCapacityColor,
            _rawAvailableColor,
            _barBackgroundColor,
            tooltipText
        );
    }

    /// <summary>
    /// Creates the popular-support bar presentation.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="planet">The represented planet.</param>
    /// <param name="support">The player's popular support percentage.</param>
    /// <returns>The popular-support bar presentation.</returns>
    private static PlanetSectorBarRenderData CreateSupportBar(
        UIContext uiContext,
        Planet planet,
        int support
    )
    {
        if (planet?.IsPopulated() != true)
            return CreateHiddenBar();

        return new PlanetSectorBarRenderData(
            true,
            0,
            0,
            support / 100f,
            uiContext.GetPlayerFactionTheme().GetPrimaryColor(),
            Color.clear,
            GetOpposingSupportColor(uiContext, planet),
            $"Popular Support {support}/100"
        );
    }

    /// <summary>
    /// Creates a hidden bar presentation.
    /// </summary>
    /// <returns>The hidden bar presentation.</returns>
    private static PlanetSectorBarRenderData CreateHiddenBar()
    {
        return new PlanetSectorBarRenderData(
            false,
            0,
            0,
            0f,
            Color.clear,
            Color.clear,
            Color.clear
        );
    }

    /// <summary>
    /// Gets the player's popular support for one planet.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The displayed popular support percentage.</returns>
    private static int GetPlayerSupport(UIContext uiContext, Planet planet)
    {
        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        return !string.IsNullOrEmpty(playerFactionId) && planet != null
            ? planet.GetPopularSupport(playerFactionId)
            : 50;
    }

    /// <summary>
    /// Gets the opposing faction's support color.
    /// </summary>
    /// <param name="uiContext">The current strategy presentation context.</param>
    /// <param name="planet">The planet whose popular support is displayed.</param>
    /// <returns>The opposing faction color.</returns>
    private static Color32 GetOpposingSupportColor(UIContext uiContext, Planet planet)
    {
        string playerFactionId = uiContext.GetPlayerFactionInstanceID();
        string opposingFactionId = planet
            .PopularSupport.Where(entry =>
                entry.Value > 0
                && !string.Equals(entry.Key, playerFactionId, StringComparison.Ordinal)
            )
            .OrderByDescending(entry => entry.Value)
            .Select(entry => entry.Key)
            .FirstOrDefault();
        if (string.IsNullOrEmpty(opposingFactionId))
        {
            opposingFactionId = uiContext
                .GetFactionPresentations()
                .First(faction =>
                    !string.Equals(faction.InstanceID, playerFactionId, StringComparison.Ordinal)
                )
                .InstanceID;
        }

        return uiContext.GetTheme(opposingFactionId).GetPrimaryColor();
    }

    /// <summary>
    /// Determines whether a planet has a facility overlay.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>True when a facility overlay should be displayed.</returns>
    private static bool HasFacilities(Planet planet)
    {
        return planet
                ?.GetChildren<Building>()
                ?.Any(building =>
                    building.GetBuildingType()
                        is BuildingType.Mine
                            or BuildingType.Refinery
                            or BuildingType.Shipyard
                            or BuildingType.TrainingFacility
                            or BuildingType.ConstructionFacility
                ) == true;
    }

    /// <summary>
    /// Determines whether a planet has a defense overlay.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>True when a defense overlay should be displayed.</returns>
    private static bool HasDefenses(Planet planet)
    {
        return DefenseWindowSession.HasPlanetItems(planet);
    }

    /// <summary>
    /// Gets the distinct factions with fleets at one planet.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The present fleet-owner identifiers.</returns>
    private static List<string> GetFleetOwnerFactionIDs(Planet planet)
    {
        return planet
                ?.GetChildren<Fleet>()
                ?.Select(fleet => fleet.OwnerInstanceID)
                .Where(factionId => !string.IsNullOrEmpty(factionId))
                .Distinct(StringComparer.Ordinal)
                .ToList()
            ?? new List<string>();
    }

    /// <summary>
    /// Gets the distinct factions with active, assigned personnel in the visible missions.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <returns>The faction identifiers of the represented personnel.</returns>
    private static List<string> GetMissionParticipantFactionIDs(Planet planet)
    {
        return planet
                ?.GetChildren<Mission>()
                ?.SelectMany(mission => mission.GetChildren<IMissionParticipant>())
                .Select(participant => participant.OwnerInstanceID)
                .Where(factionId => !string.IsNullOrEmpty(factionId))
                .Distinct(StringComparer.Ordinal)
                .ToList()
            ?? new List<string>();
    }

    /// <summary>
    /// Resolves a fleet marker in favor of the viewer and a mission marker in favor of opposing personnel.
    /// </summary>
    /// <param name="planet">The represented planet.</param>
    /// <param name="icon">The fleet or mission category.</param>
    /// <param name="playerFactionId">The viewing faction's identifier.</param>
    /// <returns>The marker's faction, or null when the category has no faction present.</returns>
    internal static string GetOverlayFactionID(
        Planet planet,
        PlanetIcon icon,
        string playerFactionId
    )
    {
        IReadOnlyList<string> factions = icon switch
        {
            PlanetIcon.Fleet => GetFleetOwnerFactionIDs(planet),
            PlanetIcon.Mission => GetMissionParticipantFactionIDs(planet),
            _ => null,
        };
        if (factions == null)
            return null;

        string ownerFactionId = planet?.IsDestroyed == true ? null : planet?.OwnerInstanceID;
        string playerPresent = null;
        string otherPresent = null;
        foreach (string factionId in factions)
        {
            if (string.Equals(factionId, playerFactionId, StringComparison.Ordinal))
            {
                if (icon == PlanetIcon.Fleet)
                    return factionId;
                playerPresent = factionId;
            }
            else if (
                otherPresent == null
                || string.Equals(otherPresent, ownerFactionId, StringComparison.Ordinal)
            )
                otherPresent = factionId;
        }

        return otherPresent ?? playerPresent;
    }

    /// <summary>
    /// Gets the current strategy presentation context.
    /// </summary>
    /// <returns>The current presentation context.</returns>
    private UIContext GetUIContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException("The strategy UI context is unavailable.");
    }
}
