using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using UnityEngine;
using Point = global::System.Drawing.Point;

/// <summary>
/// Projects visible galaxy state and faction presentation into immutable map render data.
/// </summary>
public sealed class GalaxyMapProjector
{
    internal static readonly Vector2Int PlanetMarkerCenterOffset = new Vector2Int(8, 8);

    private const int _defaultMarkerIndex = 0;
    private static readonly Color _dimmedBackgroundColor = new Color(0.5f, 0.5f, 0.5f, 1f);

    private readonly Func<UIContext> getUIContext;

    /// <summary>
    /// Creates a galaxy-map projector backed by the current strategy UI context.
    /// </summary>
    /// <param name="getUIContext">Returns the current strategy UI context.</param>
    public GalaxyMapProjector(Func<UIContext> getUIContext)
    {
        this.getUIContext = getUIContext ?? throw new ArgumentNullException(nameof(getUIContext));
    }

    /// <summary>
    /// Projects the current visible sectors into a complete galaxy-map presentation snapshot.
    /// </summary>
    /// <param name="sectors">The visible sectors in render order.</param>
    /// <param name="playerFactionId">The viewing player's faction identifier.</param>
    /// <param name="filterMode">The active galactic-information filter.</param>
    /// <param name="hoveredSectorInstanceId">The planet-sector identifier whose label is revealed.</param>
    /// <param name="briefing">The transient briefing presentation, or null.</param>
    /// <param name="waypointPlan">The active uncommitted waypoint plan, or null.</param>
    /// <param name="selectedFleetInstanceIds">The fleets selected in open strategy windows.</param>
    /// <param name="spotlightPlanetInstanceId">The transiently emphasized planet, or null.</param>
    /// <param name="transits">The current faction-visible journeys.</param>
    /// <returns>The complete immutable map presentation.</returns>
    public GalaxyMapRenderData Project(
        IReadOnlyList<GalaxyMapSector> sectors,
        string playerFactionId,
        GalacticInformationFilterMode filterMode,
        string hoveredSectorInstanceId,
        StrategyBriefingMapPresentation briefing = null,
        StrategyWindowTargetingSource waypointPlan = null,
        IReadOnlyCollection<string> selectedFleetInstanceIds = null,
        string spotlightPlanetInstanceId = null,
        IReadOnlyList<MapTransitRenderData> transits = null
    )
    {
        UIContext context = GetRequiredContext();
        hoveredSectorInstanceId = briefing?.TargetSectorInstanceID ?? hoveredSectorInstanceId;
        FactionTheme playerTheme = context.GetPlayerFactionTheme();
        GalacticInformationFilterTheme filter = GalacticInformationMarkerProjector.ResolveFilter(
            playerTheme,
            filterMode
        );
        List<GalaxyMapClusterRenderData> clusters = ProjectClusters(
            sectors,
            playerFactionId,
            filter,
            hoveredSectorInstanceId,
            context,
            briefing,
            spotlightPlanetInstanceId
        );

        Texture2D backgroundTexture = context.GetTexture(playerTheme?.GalaxyBackground?.ImagePath);
        return new GalaxyMapRenderData(
            backgroundTexture,
            GetBackgroundBounds(backgroundTexture, playerTheme?.GalaxyBackground?.SourcePosition),
            briefing?.DimBackground == true ? _dimmedBackgroundColor : Color.white,
            ProjectActiveFilterLabel(
                playerTheme?.GalacticInformationDisplay,
                filter,
                briefing == null ? null
                    : string.IsNullOrWhiteSpace(briefing.Label) ? "Briefing"
                    : briefing.Label
            ),
            clusters,
            ProjectWaypointRoutes(
                sectors,
                playerFactionId,
                waypointPlan,
                selectedFleetInstanceIds,
                filterMode == GalacticInformationFilterMode.FleetWaypoints
            ),
            briefing == null ? transits : null
        );
    }

    /// <summary>
    /// Projects one shared set of journeys from the faction view, never the live galaxy.
    /// </summary>
    /// <param name="planets">The faction snapshot indexed by planet identifier.</param>
    /// <param name="playerFactionId">The viewing faction.</param>
    /// <param name="currentTick">The snapshot's simulation tick.</param>
    /// <returns>The visible moving units, including passengers and cargo.</returns>
    internal IReadOnlyList<MapTransitRenderData> ProjectTransits(
        IReadOnlyDictionary<string, GalaxyMapPlanet> planets,
        string playerFactionId,
        int currentTick
    )
    {
        UIContext context = GetRequiredContext();
        List<MapTransitRenderData> transits = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (GalaxyMapPlanet source in planets.Values)
        {
            foreach (IMovable unit in source.Planet.GetChildren<IMovable>(recursive: true))
            {
                MovementState movement = unit.GetTransitMovement();
                if (movement == null)
                    continue;
                if (
                    movement.IsComplete()
                    || string.IsNullOrEmpty(unit.OwnerInstanceID)
                    || (!movement.IsObservation && unit.OwnerInstanceID != playerFactionId)
                )
                    continue;

                string destinationId =
                    movement.NextLeg?.DestinationPlanetInstanceID
                    ?? movement.DestinationPlanetInstanceID;
                if (
                    string.IsNullOrEmpty(destinationId)
                    || !planets.TryGetValue(destinationId, out GalaxyMapPlanet destination)
                    || (movement.IsObservation && destination.Planet.IsUnexploredView)
                )
                    continue;

                Point end = destination.Planet.GetPosition();
                if (movement.IsObservation && movement.ObservedAtTick.HasValue)
                {
                    long age = (long)currentTick - movement.ObservedAtTick.Value;
                    if (age < 0 || age >= movement.TicksRemaining())
                        continue;
                    if (age > 0)
                    {
                        movement = movement.CreateCopy();
                        movement.Advance((int)age, end);
                    }
                }

                if (!seen.Add(unit.InstanceID))
                    continue;
                FactionTheme theme = context.GetTheme(unit.OwnerInstanceID);
                string path = GetTransitIconPath(theme, unit);
                Texture2D icon = context.GetAlphaTintedTexture(path, Color.white);
                transits.Add(
                    new MapTransitRenderData(
                        new Vector2Int(movement.CurrentPositionX, movement.CurrentPositionY),
                        new Vector2Int(end.X, end.Y),
                        theme.GetPrimaryColor(),
                        icon,
                        context.GetTextureContentBounds(icon),
                        movement.NextLeg is MovementLeg leg
                            ? new Vector2Int(leg.OriginPositionX, leg.OriginPositionY)
                            : null,
                        GetTransitType(unit),
                        unit.OwnerInstanceID
                    )
                );
            }
        }
        return transits.AsReadOnly();
    }

    /// <summary>
    /// Identifies the independent filter for a movable unit.
    /// </summary>
    /// <param name="unit">The moving unit being projected.</param>
    /// <returns>The transit filter category governing the unit.</returns>
    private static MapTransitType GetTransitType(IMovable unit) =>
        unit switch
        {
            Fleet => MapTransitType.Fleet,
            CapitalShip => MapTransitType.Fleet,
            Starfighter fighter
                when fighter.Movement == null
                    && fighter.GetParent() is IMovable carrier
                    && carrier is Fleet or CapitalShip
                    && carrier.OwnerInstanceID == fighter.OwnerInstanceID => MapTransitType.Fleet,
            Starfighter => MapTransitType.Starfighter,
            Officer => MapTransitType.Officer,
            SpecialForces => MapTransitType.SpecialForces,
            Regiment => MapTransitType.Regiment,
            Building => MapTransitType.Building,
            _ => MapTransitType.None,
        };

    /// <summary>
    /// Maps unit types to compact faction artwork independently of route geometry.
    /// </summary>
    /// <param name="theme">The travelling unit's faction theme.</param>
    /// <param name="unit">The projected unit.</param>
    /// <returns>The normal planet overlay address for this unit type.</returns>
    private static string GetTransitIconPath(FactionTheme theme, IMovable unit)
    {
        PlanetIcon icon = unit switch
        {
            Fleet or CapitalShip or Starfighter => PlanetIcon.Fleet,
            Officer or SpecialForces => PlanetIcon.Mission,
            Regiment => PlanetIcon.Defense,
            Building building when building.IsDefenseFacility() => PlanetIcon.Defense,
            Building => PlanetIcon.Facility,
            _ => PlanetIcon.None,
        };
        return PlanetSectorWindowProjector.GetOverlayImagePath(theme, icon, false);
    }

    /// <summary>
    /// Projects the waypoint routes visible for the current player selection and display mode.
    /// </summary>
    /// <param name="sectors">The faction-filtered strategy sectors.</param>
    /// <param name="playerFactionId">The viewing player's faction identifier.</param>
    /// <param name="waypointPlan">The active uncommitted waypoint plan, or null.</param>
    /// <param name="selectedFleetInstanceIds">The fleets selected in open strategy windows.</param>
    /// <param name="showAllRoutes">Whether every player waypoint route is visible.</param>
    /// <returns>The visible waypoint routes in their display order.</returns>
    internal List<GalaxyMapWaypointRouteRenderData> ProjectWaypointRoutes(
        IReadOnlyList<GalaxyMapSector> sectors,
        string playerFactionId,
        StrategyWindowTargetingSource waypointPlan = null,
        IReadOnlyCollection<string> selectedFleetInstanceIds = null,
        bool showAllRoutes = false
    )
    {
        List<FleetWaypointRoute> resolvedRoutes = FleetWaypointRouteResolver.Resolve(
            sectors,
            playerFactionId,
            waypointPlan,
            selectedFleetInstanceIds,
            showAllRoutes
        );
        List<GalaxyMapWaypointRouteRenderData> routes =
            new List<GalaxyMapWaypointRouteRenderData>();
        foreach (FleetWaypointRoute resolvedRoute in resolvedRoutes)
            AddProjectedWaypointRoute(routes, resolvedRoute);

        return routes;
    }

    /// <summary>
    /// Projects one fleet route from its origin through its resolved stops.
    /// </summary>
    /// <param name="routes">The collection receiving the projected route.</param>
    /// <param name="route">The resolved fleet route.</param>
    private static void AddProjectedWaypointRoute(
        ICollection<GalaxyMapWaypointRouteRenderData> routes,
        FleetWaypointRoute route
    )
    {
        if (routes == null || route == null)
            return;

        Vector2Int origin =
            new Vector2Int(route.OriginPosition.X, route.OriginPosition.Y)
            + PlanetMarkerCenterOffset;
        List<GalaxyMapWaypointRenderData> waypoints = new List<GalaxyMapWaypointRenderData>();
        foreach (FleetWaypointRouteStop stop in route.Stops)
        {
            Point position = stop.Planet.GetPosition();
            waypoints.Add(
                new GalaxyMapWaypointRenderData(
                    stop.Order,
                    new Vector2Int(position.X, position.Y) + PlanetMarkerCenterOffset
                )
            );
        }

        if (waypoints.Count > 0)
        {
            routes.Add(
                new GalaxyMapWaypointRouteRenderData(route.Fleet.InstanceID, origin, waypoints)
            );
        }
    }

    /// <summary>
    /// Requests every small galaxy marker that can become visible as player knowledge changes.
    /// </summary>
    internal void RequestMarkerTextures()
    {
        UIContext context = GetRequiredContext();
        List<FactionTheme> themes = context.GetAllThemes();
        themes.Add(context.GetTheme(null));
        foreach (FactionTheme theme in themes)
        {
            GalaxyBackground background = theme?.GalaxyBackground;
            context.GetTexture(background?.UnexploredPlanetIconPath);
            context.GetTexture(background?.DestroyedPlanetIconPath);

            PlanetIcons icons = background?.PlanetIcons;

            context.GetFactionMask(icons?.Small, theme, FactionMaskColor.PlanetMarkerColorHex);
            context.GetFactionMask(icons?.Medium, theme, FactionMaskColor.PlanetMarkerColorHex);
            context.GetFactionMask(icons?.Large, theme, FactionMaskColor.PlanetMarkerColorHex);
            context.GetFactionMask(icons?.XL, theme, FactionMaskColor.PlanetMarkerColorHex);
            context.GetTexture(icons?.Mixed);
            context.GetTexture(theme?.PlanetOverlayTheme?.GalaxyHeadquartersImagePath);
        }
    }

    /// <summary>
    /// Projects the centered label for the active galactic-information filter.
    /// </summary>
    /// <param name="theme">The active faction's galactic-information theme.</param>
    /// <param name="filter">The active filter, or null when display is off.</param>
    /// <param name="labelOverride">The transient briefing label, or null.</param>
    /// <returns>The active filter label presentation.</returns>
    private static GalaxyMapActiveFilterLabelRenderData ProjectActiveFilterLabel(
        GalacticInformationDisplayTheme theme,
        GalacticInformationFilterTheme filter,
        string labelOverride
    )
    {
        SourceRectLayout layout = theme?.ActiveFilterLabelSourceLayout;
        string label = labelOverride ?? filter?.Label;
        if (string.IsNullOrEmpty(label) || layout == null)
            return default;

        return new GalaxyMapActiveFilterLabelRenderData(
            label,
            theme.GetActiveFilterLabelColor(),
            new RectInt(layout.X, layout.Y, layout.Width, layout.Height),
            theme.ActiveFilterLabelFontSize
        );
    }

    /// <summary>
    /// Resolves a planet sector's absolute source-space map position.
    /// </summary>
    /// <param name="sector">The represented planet sector.</param>
    /// <returns>The source-space map position, or zero for a missing sector.</returns>
    public Vector2Int GetSectorSourcePosition(PlanetSector sector)
    {
        if (sector == null)
            return Vector2Int.zero;

        UIContext context = GetRequiredContext();
        SourcePointLayout backgroundPosition = context
            .GetPlayerFactionTheme()
            ?.GalaxyBackground?.SourcePosition;
        Point localPosition = sector.GetPosition();
        return new Vector2Int(
            (backgroundPosition?.X ?? 0) + localPosition.X,
            (backgroundPosition?.Y ?? 0) + localPosition.Y
        );
    }

    /// <summary>
    /// Selects the configured marker artwork path for a marker intensity.
    /// </summary>
    /// <param name="icons">The configured marker artwork.</param>
    /// <param name="markerIndex">The zero-based marker intensity.</param>
    /// <returns>The best configured marker path for the requested intensity.</returns>
    internal static string GetPlanetIconPath(PlanetIcons icons, int markerIndex)
    {
        return GalacticInformationMarkerProjector.GetPlanetIconPath(icons, markerIndex);
    }

    /// <summary>
    /// Projects every visible sector into a reusable cluster snapshot.
    /// </summary>
    /// <param name="sectors">The visible sectors in render order.</param>
    /// <param name="playerFactionId">The viewing player's faction identifier.</param>
    /// <param name="filter">The active filter configuration, or null when display is off.</param>
    /// <param name="hoveredSectorInstanceId">The planet-sector identifier whose label is revealed.</param>
    /// <param name="context">The current strategy UI context.</param>
    /// <param name="briefing">The transient briefing presentation, or null.</param>
    /// <param name="spotlightPlanetInstanceId">The transiently emphasized planet, or null.</param>
    /// <returns>The projected cluster presentations.</returns>
    private static List<GalaxyMapClusterRenderData> ProjectClusters(
        IReadOnlyList<GalaxyMapSector> sectors,
        string playerFactionId,
        GalacticInformationFilterTheme filter,
        string hoveredSectorInstanceId,
        UIContext context,
        StrategyBriefingMapPresentation briefing,
        string spotlightPlanetInstanceId
    )
    {
        List<GalaxyMapClusterRenderData> clusters = new List<GalaxyMapClusterRenderData>();
        if (sectors == null)
            return clusters;

        foreach (GalaxyMapSector sector in sectors)
        {
            if (sector?.PlanetSector == null)
                continue;

            Point sectorPosition = sector.PlanetSector.GetPosition();
            clusters.Add(
                new GalaxyMapClusterRenderData(
                    sector.PlanetSector.InstanceID,
                    sectorPosition.X,
                    sectorPosition.Y,
                    sector.PlanetSector.DisplayName,
                    string.Equals(
                        sector.PlanetSector.InstanceID,
                        hoveredSectorInstanceId,
                        StringComparison.Ordinal
                    ),
                    ProjectStars(
                        sector,
                        playerFactionId,
                        filter,
                        context,
                        sectorPosition,
                        briefing,
                        spotlightPlanetInstanceId
                    )
                )
            );
        }

        return clusters;
    }

    /// <summary>
    /// Projects every visible planet in one sector into marker presentation data.
    /// </summary>
    /// <param name="sector">The visible sector.</param>
    /// <param name="playerFactionId">The viewing player's faction identifier.</param>
    /// <param name="filter">The active filter configuration, or null when display is off.</param>
    /// <param name="context">The current strategy UI context.</param>
    /// <param name="sectorPosition">The sector's source-space map position.</param>
    /// <param name="briefing">The transient briefing presentation, or null.</param>
    /// <param name="spotlightPlanetInstanceId">The transiently emphasized planet, or null.</param>
    /// <returns>The projected marker presentations.</returns>
    private static List<GalaxyMapStarRenderData> ProjectStars(
        GalaxyMapSector sector,
        string playerFactionId,
        GalacticInformationFilterTheme filter,
        UIContext context,
        Point sectorPosition,
        StrategyBriefingMapPresentation briefing,
        string spotlightPlanetInstanceId
    )
    {
        List<GalaxyMapStarRenderData> stars = new List<GalaxyMapStarRenderData>();
        foreach (GalaxyMapPlanet planet in sector.Planets)
        {
            if (planet?.Planet == null)
                continue;

            GalacticInformationMarker marker =
                briefing != null && briefing.Mode != StrategyBriefingMapMode.Default
                    ? EvaluateBriefingMarker(planet.Planet, briefing, context)
                : filter == null
                    ? new GalacticInformationMarker(
                        _defaultMarkerIndex,
                        planet.Planet.OwnerInstanceID,
                        false
                    )
                : GalacticInformationFilterEvaluator.Evaluate(
                    context.GetFactionPresentations(),
                    planet.Planet,
                    playerFactionId,
                    filter
                );
            if (
                briefing == null
                && string.Equals(
                    planet.Planet.InstanceID,
                    spotlightPlanetInstanceId,
                    StringComparison.Ordinal
                )
            )
            {
                marker = new GalacticInformationMarker(3, marker.FactionInstanceId, marker.Mixed);
            }
            Point planetPosition = planet.Planet.GetPosition();
            stars.Add(
                new GalaxyMapStarRenderData(
                    planet.Planet.InstanceID,
                    planetPosition.X - sectorPosition.X,
                    planetPosition.Y - sectorPosition.Y,
                    ResolveStarTexture(
                        context,
                        planet.Planet,
                        marker,
                        briefing?.Mode == StrategyBriefingMapMode.UnexploredSystems
                    ),
                    ResolveHeadquartersTexture(context, planet.Planet)
                )
            );
        }

        return stars;
    }

    /// <summary>
    /// Evaluates the original briefing-only map modes without exposing them in the player menu.
    /// </summary>
    /// <param name="planet">The visible planet snapshot.</param>
    /// <param name="briefing">The active briefing map cue.</param>
    /// <param name="context">The current strategy UI context.</param>
    /// <returns>The briefing-specific marker presentation.</returns>
    private static GalacticInformationMarker EvaluateBriefingMarker(
        Planet planet,
        StrategyBriefingMapPresentation briefing,
        UIContext context
    )
    {
        if (briefing.Mode == StrategyBriefingMapMode.Spotlight)
            return EvaluateSpotlightMarker(planet, briefing.TargetPlanetInstanceID);

        if (briefing.Mode == StrategyBriefingMapMode.PopularSupport)
        {
            GalacticInformationFilterTheme filter = context
                .GetPlayerFactionTheme()
                ?.GalacticInformationDisplay?.GetFilter(
                    GalacticInformationFilterMode.PopularSupport
                );
            return GalacticInformationFilterEvaluator.Evaluate(
                context.GetFactionPresentations(),
                planet,
                briefing.PlayerFactionInstanceID,
                filter
            );
        }

        if (briefing.Mode == StrategyBriefingMapMode.IdleFleets)
        {
            GalacticInformationFilterTheme filter = context
                .GetPlayerFactionTheme()
                ?.GalacticInformationDisplay?.GetFilter(GalacticInformationFilterMode.IdleFleets);
            return GalacticInformationFilterEvaluator.Evaluate(
                context.GetFactionPresentations(),
                planet,
                briefing.PlayerFactionInstanceID,
                filter
            );
        }

        string highlightedFaction = briefing.Mode switch
        {
            StrategyBriefingMapMode.PlayerLoyalty => briefing.PlayerFactionInstanceID,
            StrategyBriefingMapMode.OpponentLoyalty => briefing.OpponentFactionInstanceID,
            _ => null,
        };
        if (highlightedFaction != null)
        {
            bool highlighted =
                !planet.IsDestroyed
                && string.Equals(
                    planet.OwnerInstanceID,
                    highlightedFaction,
                    StringComparison.Ordinal
                )
                && planet.GetPopularSupport(highlightedFaction)
                    >= context.GetOwnershipTransferThreshold();
            return new GalacticInformationMarker(
                highlighted ? 3 : 0,
                highlighted ? highlightedFaction : planet.OwnerInstanceID,
                false
            );
        }

        if (briefing.Mode == StrategyBriefingMapMode.UnexploredSystems)
        {
            return new GalacticInformationMarker(
                planet.IsUnexploredView ? 3 : 0,
                planet.IsUnexploredView ? null : planet.OwnerInstanceID,
                false
            );
        }

        if (
            briefing.Mode == StrategyBriefingMapMode.PlayerMilitaryControl
            || briefing.Mode == StrategyBriefingMapMode.OpponentMilitaryControl
        )
        {
            string controllingFaction =
                briefing.Mode == StrategyBriefingMapMode.PlayerMilitaryControl
                    ? briefing.PlayerFactionInstanceID
                    : briefing.OpponentFactionInstanceID;
            bool controlled =
                !planet.IsDestroyed
                && string.Equals(
                    planet.OwnerInstanceID,
                    controllingFaction,
                    StringComparison.Ordinal
                )
                && planet.GetPopularSupport(controllingFaction)
                    < context.GetOwnershipTransferThreshold();
            return new GalacticInformationMarker(
                controlled ? 3 : 0,
                controlled ? controllingFaction : planet.OwnerInstanceID,
                false
            );
        }

        if (briefing.Mode == StrategyBriefingMapMode.AllDefenses)
        {
            int defenseCount =
                planet.GetChildren<Regiment>().Count(IsActive)
                + planet.GetChildren<Starfighter>().Count(IsActive)
                + planet
                    .GetChildren<Building>()
                    .Count(building =>
                        building.ManufacturingStatus == ManufacturingStatus.Complete
                        && building.IsDefenseFacility()
                    );
            return new GalacticInformationMarker(
                Math.Min(3, defenseCount),
                planet.OwnerInstanceID,
                false
            );
        }

        throw new ArgumentOutOfRangeException(
            nameof(briefing),
            briefing.Mode,
            "Unsupported briefing map mode."
        );
    }

    /// <summary>
    /// Uses the brightest marker for one planet and the smallest neutral marker elsewhere.
    /// </summary>
    /// <param name="planet">The visible planet being projected.</param>
    /// <param name="targetPlanetInstanceId">The emphasized planet identifier.</param>
    /// <returns>The spotlight marker presentation.</returns>
    private static GalacticInformationMarker EvaluateSpotlightMarker(
        Planet planet,
        string targetPlanetInstanceId
    )
    {
        bool highlighted = string.Equals(
            planet.InstanceID,
            targetPlanetInstanceId,
            StringComparison.Ordinal
        );
        return new GalacticInformationMarker(
            highlighted ? 3 : 0,
            highlighted ? planet.OwnerInstanceID : null,
            false
        );
    }

    /// <summary>
    /// Determines whether a manufacturable unit is complete and stationary.
    /// </summary>
    /// <param name="entity">The unit or facility to inspect.</param>
    /// <returns>True when the entity contributes to an active-defense count.</returns>
    private static bool IsActive(IManufacturable entity)
    {
        return entity != null
            && entity.GetManufacturingStatus() == ManufacturingStatus.Complete
            && entity.GetTransitMovement() == null;
    }

    /// <summary>
    /// Resolves the marker texture for one visible planet and evaluated filter result.
    /// </summary>
    /// <param name="context">The current strategy UI context.</param>
    /// <param name="planet">The visible planet.</param>
    /// <param name="marker">The evaluated marker result.</param>
    /// <param name="highlightUnexplored">Whether unexplored planets use the briefing highlight.</param>
    /// <returns>The resolved marker texture.</returns>
    private static Texture2D ResolveStarTexture(
        UIContext context,
        Planet planet,
        GalacticInformationMarker marker,
        bool highlightUnexplored
    )
    {
        return GalacticInformationMarkerProjector.ResolveTexture(
            context,
            planet,
            marker,
            highlightUnexplored
        );
    }

    /// <summary>
    /// Resolves the headquarters overlay shown above one visible planet marker.
    /// </summary>
    /// <param name="context">The current strategy UI context.</param>
    /// <param name="planet">The visible planet.</param>
    /// <returns>The resolved overlay texture, or null when no overlay is visible.</returns>
    private static Texture2D ResolveHeadquartersTexture(UIContext context, Planet planet)
    {
        string factionInstanceId = ResolveHeadquartersFactionId(context, planet);
        if (string.IsNullOrEmpty(factionInstanceId))
            return null;

        return context.GetTexture(
            context.GetTheme(factionInstanceId)?.PlanetOverlayTheme?.GalaxyHeadquartersImagePath
        );
    }

    /// <summary>
    /// Resolves the headquarters faction represented by a planet, including the player's mobile
    /// headquarters immediately after it is reparented to its destination for transit.
    /// </summary>
    /// <param name="context">The active UI context.</param>
    /// <param name="planet">The projected planet.</param>
    /// <returns>The represented headquarters faction identifier, or null when none exists.</returns>
    private static string ResolveHeadquartersFactionId(UIContext context, Planet planet)
    {
        if (context == null || planet?.IsUnexploredView != false)
            return null;
        if (planet.IsHeadquarters && !string.IsNullOrEmpty(planet.OwnerInstanceID))
            return planet.OwnerInstanceID;

        string playerFactionId = context.GetPlayerFactionInstanceID();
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
    /// Computes source-space background bounds from configured placement and resolved art.
    /// </summary>
    /// <param name="texture">The resolved background texture.</param>
    /// <param name="position">The configured source-space position.</param>
    /// <returns>The source-space bounds, or null when no texture is available.</returns>
    public static RectInt? GetBackgroundBounds(Texture2D texture, SourcePointLayout position)
    {
        if (texture == null)
            return null;

        return new RectInt(
            position?.X ?? 0,
            position?.Y ?? 0,
            Mathf.Max(1, position?.Width ?? UILayout.ToSourceUnits(texture.width)),
            Mathf.Max(1, position?.Height ?? UILayout.ToSourceUnits(texture.height))
        );
    }

    /// <summary>
    /// Gets the current strategy UI context and rejects incomplete screen composition.
    /// </summary>
    /// <returns>The current strategy UI context.</returns>
    private UIContext GetRequiredContext()
    {
        return getUIContext()
            ?? throw new InvalidOperationException("Galaxy-map projection requires a UI context.");
    }
}
