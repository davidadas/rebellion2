using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

/// <summary>
/// Projects game entities into status-window domain information.
/// </summary>
internal sealed class StrategyStatusInfoBuilder
{
    private readonly GameConfig.JediConfig jediConfig;
    private readonly IReadOnlyList<GalaxyMapSector> sectors;
    private readonly string playerFactionId;
    private readonly Func<string, ISceneNode> findVisibleNode;
    private readonly Func<string, string> findTypeDisplayName;
    private readonly int currentTick;

    /// <summary>
    /// Creates a status projector from the current visible strategy state.
    /// </summary>
    /// <param name="sectors">The visible sectors in presentation order.</param>
    /// <param name="findVisibleNode">Resolves a node from the visible galaxy snapshot.</param>
    /// <param name="playerFactionId">The player faction identifier.</param>
    /// <param name="currentTick">The current game tick.</param>
    /// <param name="jediConfig">The configured Force-rank presentation.</param>
    /// <param name="findTypeDisplayName">Resolves a class display name from a type identifier.</param>
    public StrategyStatusInfoBuilder(
        IReadOnlyList<GalaxyMapSector> sectors,
        Func<string, ISceneNode> findVisibleNode,
        string playerFactionId,
        int currentTick,
        GameConfig.JediConfig jediConfig,
        Func<string, string> findTypeDisplayName = null
    )
    {
        this.sectors = sectors ?? throw new ArgumentNullException(nameof(sectors));
        this.findVisibleNode =
            findVisibleNode ?? throw new ArgumentNullException(nameof(findVisibleNode));
        this.playerFactionId = playerFactionId ?? string.Empty;
        this.currentTick = currentTick;
        this.jediConfig = jediConfig;
        this.findTypeDisplayName = findTypeDisplayName;
    }

    /// <summary>
    /// Projects one status target into display-ready domain information.
    /// </summary>
    /// <param name="target">The status target to project.</param>
    /// <returns>The projected status information, or null for an unsupported target.</returns>
    public StrategyStatusInfo Build(StrategyStatusTarget target)
    {
        if (target == null)
            return null;

        if (target.ManufacturingType.HasValue)
            return BuildManufacturingManagerStatusInfo(target);

        if (target.Item is Planet planet)
            return BuildPlanetStatusInfo(target.Planet ?? FindGalaxyMapPlanet(planet), planet);

        if (target.Item is Building building)
            return BuildBuildingStatusInfo(target, building);

        if (target.Item is Starfighter starfighter)
            return BuildStarfighterStatusInfo(target, starfighter);

        if (target.Item is Regiment regiment)
            return BuildRegimentStatusInfo(target, regiment);

        if (target.Item is SpecialForces specialForces)
            return BuildSpecialForcesStatusInfo(target, specialForces);

        if (target.Item is Officer officer)
            return BuildOfficerStatusInfo(target, officer);

        if (target.Item is Fleet fleet)
            return BuildFleetStatusInfo(target, fleet);

        if (target.Item is CapitalShip capitalShip)
            return BuildCapitalShipStatusInfo(target, capitalShip);

        if (target.Item is Mission mission)
            return BuildMissionStatusInfo(target, mission);

        if (target.Planet != null)
            return BuildPlanetStatusInfo(target.Planet, target.Planet.Planet);

        return null;
    }

    /// <summary>
    /// Builds status information for one planet manufacturing category.
    /// </summary>
    /// <param name="target">The manufacturing status target.</param>
    /// <returns>The projected manufacturing status information.</returns>
    private StrategyStatusInfo BuildManufacturingManagerStatusInfo(StrategyStatusTarget target)
    {
        ManufacturingType type = target.ManufacturingType.Value;
        IReadOnlyList<IManufacturable> queue = GetQueue(target.Planet.Planet, type);
        int facilityCount = GetFacilityCountForManufacturingType(target.Planet.Planet, type);
        string status =
            facilityCount == 0 ? GameText.Label("No Facilities")
            : queue.Count > 0
                ? type == ManufacturingType.Troop ? GameText.Label("Training")
                    : GameText.Label("Building")
            : GameText.Label("Idle");

        StrategyStatusInfo info = new StrategyStatusInfo
        {
            OwnerFactionId = target.Planet.OwnerFactionId,
            Header = type switch
            {
                ManufacturingType.Ship => GameText.Label("Ship Construction"),
                ManufacturingType.Troop => GameText.Label("Troops in Training"),
                _ => GameText.Label("Facilities Under Construction"),
            },
            Label = type switch
            {
                ManufacturingType.Ship => GameText.Label("Shipyards"),
                ManufacturingType.Troop => GameText.Label("Training Facilities"),
                _ => GameText.Label("Construction Yards"),
            },
            CenterImage = true,
        };
        info.Images.Add(
            type switch
            {
                ManufacturingType.Ship => StatusWindowImage.Shipyard,
                ManufacturingType.Troop => StatusWindowImage.Training,
                _ => StatusWindowImage.Construction,
            }
        );
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Location:"), target.Planet.Planet.LocalizedName())
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Status:"), status));
        if (queue.Count > 0)
        {
            info.Rows.Add(
                new StrategyStatusRow(GameText.Label("Items to Build:"), queue.Count.ToString())
            );
            int? completionTicks = ManufacturingQueries.EstimateQueueCompletionTicks(
                target.Planet.Planet,
                type
            );
            if (completionTicks.HasValue)
            {
                info.Rows.Add(
                    new StrategyStatusRow(
                        GameText.Label("Estimated Day of Completion:"),
                        ((long)currentTick + completionTicks.Value).ToString()
                    )
                );
            }
        }

        return info;
    }

    /// <summary>
    /// Builds status information for one planet.
    /// </summary>
    /// <param name="strategyPlanet">The strategy-map projection for the planet.</param>
    /// <param name="planet">The planet domain object.</param>
    /// <returns>The projected planet status information.</returns>
    private StrategyStatusInfo BuildPlanetStatusInfo(GalaxyMapPlanet strategyPlanet, Planet planet)
    {
        StrategyStatusInfo info = new StrategyStatusInfo
        {
            OwnerFactionId = strategyPlanet?.OwnerFactionId ?? planet.OwnerInstanceID,
            Header = GameText.Label("Planet Status"),
            Label = planet.LocalizedName(),
            CenterImage = true,
        };
        info.ImageItems.Add(planet);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Location:"),
                planet.GetParentOfType<PlanetSector>()?.LocalizedName() ?? planet.LocalizedName()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Status:"),
                planet.IsDestroyed ? GameText.Label("Destroyed")
                    : string.IsNullOrEmpty(info.OwnerFactionId) ? GameText.Label("Neutral")
                    : GameText.Label("Active")
            )
        );
        if (planet.IsDestroyed)
            return info;

        AddHeadquartersEtaRow(info, planet);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("General:"),
                FindPlanetOfficerByRank(planet, OfficerRank.General)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Commander:"),
                FindPlanetOfficerByRank(planet, OfficerRank.Commander)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Popular Support:"),
                GetPlayerSupport(planet).ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Energy:"),
                StrategyPlanetEnergy.GetAvailable(planet).ToString()
            )
        );
        return info;
    }

    /// <summary>
    /// Appends the arrival day of the player's mobile headquarters when this planet is its active
    /// movement destination.
    /// </summary>
    /// <param name="info">The planet status information receiving the ETA row.</param>
    /// <param name="planet">The represented destination planet.</param>
    private void AddHeadquartersEtaRow(StrategyStatusInfo info, Planet planet)
    {
        MovementState movement = planet
            ?.GetChildren<Building>()
            .FirstOrDefault(building =>
                building.BuildingType == BuildingType.Headquarters
                && building.Movement != null
                && string.Equals(
                    building.OwnerInstanceID,
                    playerFactionId,
                    StringComparison.Ordinal
                )
            )
            ?.Movement;
        if (movement == null)
            return;

        long arrivalDay = (long)currentTick + Math.Max(movement.TicksRemaining(), 0);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Headquarters ETA:"),
                GameText.Format("Status.Day", $"Day {arrivalDay}")
            )
        );
    }

    /// <summary>
    /// Gets the player's popular support value for one planet.
    /// </summary>
    /// <param name="planet">The planet to inspect.</param>
    /// <returns>The player's popular support value.</returns>
    private int GetPlayerSupport(Planet planet)
    {
        return !string.IsNullOrEmpty(playerFactionId)
            ? planet.GetPopularSupport(playerFactionId)
            : 50;
    }

    /// <summary>
    /// Builds status information for one building.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="building">The selected building.</param>
    /// <returns>The projected building status information.</returns>
    private StrategyStatusInfo BuildBuildingStatusInfo(
        StrategyStatusTarget target,
        Building building
    )
    {
        bool defense = building.GetBuildingType() is BuildingType.Defense or BuildingType.Weapon;
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            building,
            defense
                ? GameText.Label("Defense Facility Status")
                : GameText.Label("Manufacturing Status"),
            building.LocalizedName()
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Location:"),
                GetStatusLocationName(target, building)
            )
        );
        AddEtaDestinationRow(info, building);
        AddManufacturingStatusRows(info, building);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maintenance Cost:"),
                building.MaintenanceCost.ToString()
            )
        );
        if (!defense)
        {
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Standard Processing Rate:"),
                    building.ProcessRate.ToString()
                )
            );
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Bombardment Resistance:"),
                    building.Bombardment.ToString()
                )
            );
        }
        else
        {
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Weapon Power:"),
                    building.WeaponPower.ToString()
                )
            );
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Shield Strength:"),
                    building.ShieldStrength.ToString()
                )
            );
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Bombardment Defense:"),
                    building.Bombardment.ToString()
                )
            );
        }
        return info;
    }

    /// <summary>
    /// Builds status information for one starfighter squadron.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="starfighter">The selected starfighter squadron.</param>
    /// <returns>The projected starfighter status information.</returns>
    private StrategyStatusInfo BuildStarfighterStatusInfo(
        StrategyStatusTarget target,
        Starfighter starfighter
    )
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            starfighter,
            GameText.Label("Fighter Squadron Status"),
            starfighter.LocalizedName()
        );
        int laserRating = starfighter.LaserCannon * Math.Max(starfighter.CurrentSquadronSize, 0);
        int maxLaserRating = starfighter.LaserCannon * Math.Max(starfighter.MaxSquadronSize, 0);
        int ionRating = starfighter.IonCannon * Math.Max(starfighter.CurrentSquadronSize, 0);
        int maxIonRating = starfighter.IonCannon * Math.Max(starfighter.MaxSquadronSize, 0);
        int torpedoRating = starfighter.Torpedoes * Math.Max(starfighter.CurrentSquadronSize, 0);
        int maxTorpedoRating = starfighter.Torpedoes * Math.Max(starfighter.MaxSquadronSize, 0);

        AddAttachedRow(info, target, starfighter);
        if (starfighter.ManufacturingStatus == ManufacturingStatus.Building)
            AddManufacturingStatusRows(info, starfighter);
        AddEtaDestinationRow(info, starfighter);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maintenance Cost:"),
                starfighter.MaintenanceCost.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Squadron Size:"),
                FormatStatusRatio(starfighter.CurrentSquadronSize, starfighter.MaxSquadronSize)
            )
        );
        AddEstimatedRepairCompletionRow(info, starfighter);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Hyperdrive Rating:"),
                starfighter.Hyperdrive.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Max Shield Strength:"),
                starfighter.ShieldStrength.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Sublight Engine Rate:"),
                starfighter.SublightSpeed.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maneuverability:"),
                starfighter.Agility.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Detection Rating:"),
                starfighter.DetectionRating.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Bombardment Value:"),
                starfighter.Bombardment.ToString()
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Weapons Rating:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Laser Rating:"),
                FormatStatusRatio(laserRating, maxLaserRating)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Ion Cannon:"),
                FormatStatusRatio(ionRating, maxIonRating)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Torpedoes:"),
                FormatStatusRatio(torpedoRating, maxTorpedoRating)
            )
        );
        return info;
    }

    /// <summary>
    /// Builds status information for one regiment.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="regiment">The selected regiment.</param>
    /// <returns>The projected regiment status information.</returns>
    private StrategyStatusInfo BuildRegimentStatusInfo(
        StrategyStatusTarget target,
        Regiment regiment
    )
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            regiment,
            GameText.Label("Trooper Regiment Status"),
            regiment.LocalizedName()
        );
        AddAttachedRow(info, target, regiment);
        AddManufacturingStatusRows(info, regiment);
        AddEtaDestinationRow(info, regiment);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maintenance Cost:"),
                regiment.MaintenanceCost.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Attack Strength:"),
                regiment.AttackRating.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Defense Strength:"),
                regiment.DefenseRating.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Bombardment Value:"),
                regiment.BombardmentDefense.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Detection Value:"),
                regiment.DetectionRating.ToString()
            )
        );
        return info;
    }

    /// <summary>
    /// Builds status information for one special-forces unit.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="specialForces">The selected special-forces unit.</param>
    /// <returns>The projected special-forces status information.</returns>
    private StrategyStatusInfo BuildSpecialForcesStatusInfo(
        StrategyStatusTarget target,
        SpecialForces specialForces
    )
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            specialForces,
            GameText.Label("Trooper Regiment Status"),
            specialForces.LocalizedName()
        );
        AddAttachedRow(info, target, specialForces);
        AddManufacturingStatusRows(info, specialForces);
        AddEtaDestinationRow(info, specialForces);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maintenance Cost:"),
                specialForces.MaintenanceCost.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Diplomacy Rating:"),
                GetRatingText(specialForces, SkillRating.Diplomacy)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Espionage Rating:"),
                GetRatingText(specialForces, SkillRating.Espionage)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Combat Rating:"),
                GetRatingText(specialForces, SkillRating.Combat)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Leadership Rating:"),
                GetRatingText(specialForces, SkillRating.Leadership)
            )
        );
        return info;
    }

    /// <summary>
    /// Builds status information for one officer.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="officer">The selected officer.</param>
    /// <returns>The projected officer status information.</returns>
    private StrategyStatusInfo BuildOfficerStatusInfo(StrategyStatusTarget target, Officer officer)
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            officer,
            GameText.Label("Character Status"),
            officer.LocalizedName()
        );
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Commanding:"), GetOfficerCommandingText(officer))
        );
        AddAttachedRow(info, target, officer);
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Status:"), GetOfficerStatusText(officer))
        );
        AddEtaDestinationRow(info, officer);
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Force Ranking:"), GetForceRankText(officer))
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Diplomacy Rating:"),
                GetRatingText(officer, SkillRating.Diplomacy)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Espionage Rating:"),
                GetRatingText(officer, SkillRating.Espionage)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Combat Rating:"),
                GetRatingText(officer, SkillRating.Combat)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Leadership Rating:"),
                GetRatingText(officer, SkillRating.Leadership)
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Research Capabilities:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Ship Design:"),
                officer.GetEffectiveRating(SkillRating.ShipResearch) > 0
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Troop Training:"),
                officer.GetEffectiveRating(SkillRating.TroopResearch) > 0
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Facility Design:"),
                officer.GetEffectiveRating(SkillRating.FacilityResearch) > 0
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Possible Ranks:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Admiral:"),
                officer.AllowedRanks?.Contains(OfficerRank.Admiral) == true
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("General:"),
                officer.AllowedRanks?.Contains(OfficerRank.General) == true
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Commander:"),
                officer.AllowedRanks?.Contains(OfficerRank.Commander) == true
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        return info;
    }

    /// <summary>
    /// Builds status information for one fleet.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="fleet">The selected fleet.</param>
    /// <returns>The projected fleet status information.</returns>
    private StrategyStatusInfo BuildFleetStatusInfo(StrategyStatusTarget target, Fleet fleet)
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            fleet,
            GameText.Label("Fleet Status"),
            fleet.LocalizedName()
        );
        IReadOnlyList<CapitalShip> ships = fleet.GetChildren<CapitalShip>();
        int damagedShips = ships.Count(ship => ship.NeedsRepair);
        info.Images.Clear();
        if (fleet.Movement != null)
            info.Images.Add(StatusWindowImage.FleetBannerEnroute);
        if (damagedShips > 0)
            info.Images.Add(StatusWindowImage.FleetBannerDamaged);
        info.Images.Add(StatusWindowImage.FleetBanner);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Status:"),
                fleet.Movement != null
                    ? GameText.Label("Enroute")
                    : GameText.Label("Awaiting Orders")
            )
        );
        AddEtaDestinationRow(info, fleet);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Admiral:"),
                FindFleetOfficerByRank(fleet, OfficerRank.Admiral)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("General:"),
                FindFleetOfficerByRank(fleet, OfficerRank.General)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Commander:"),
                FindFleetOfficerByRank(fleet, OfficerRank.Commander)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Number of Ships:"), ships.Count.ToString())
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Capacity:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Fighter Squadrons:"),
                fleet.GetStarfighterCapacity().ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Trooper Regiments:"),
                fleet.GetRegimentCapacity().ToString()
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Embarked:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Fighter Squadrons:"),
                fleet.GetAssignedStarfighterCount().ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Trooper Regiments:"),
                fleet.GetAssignedRegimentCount().ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Personnel:"),
                (
                    fleet.GetAssignedOfficers().Count() + fleet.GetAssignedSpecialForces().Count()
                ).ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Damaged Ships:"), damagedShips.ToString())
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Hyperdrive Rating:"),
                MovementQueries.CanTravelBetweenPlanets(fleet)
                    ? GameText.Label("Yes")
                    : GameText.Label("No")
            )
        );
        return info;
    }

    /// <summary>
    /// Builds status information for one capital ship.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="capitalShip">The selected capital ship.</param>
    /// <returns>The projected capital-ship status information.</returns>
    private StrategyStatusInfo BuildCapitalShipStatusInfo(
        StrategyStatusTarget target,
        CapitalShip capitalShip
    )
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            capitalShip,
            GameText.Label("Capital Ship Status"),
            capitalShip.LocalizedName()
        );
        Fleet fleet = capitalShip.GetParentOfType<Fleet>();
        string className = findTypeDisplayName?.Invoke(capitalShip.TypeID);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Class:"),
                string.IsNullOrWhiteSpace(className)
                    ? capitalShip.LocalizedName()
                    : LocalizedNames.ContentName(capitalShip.TypeID, className)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Fleet:"),
                fleet?.LocalizedName() ?? GameText.Label("None")
            )
        );
        AddManufacturingStatusRows(info, capitalShip);
        AddEtaDestinationRow(info, capitalShip);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maintenance Cost:"),
                capitalShip.MaintenanceCost.ToString()
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Capacity:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Fighter Squadrons:"),
                capitalShip.StarfighterCapacity.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Trooper Regiments:"),
                capitalShip.RegimentCapacity.ToString()
            )
        );
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Embarked:"), " "));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Fighter Squadrons:"),
                capitalShip.GetChildren<Starfighter>().Count.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Trooper Regiments:"),
                capitalShip.GetChildren<Regiment>().Count.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Personnel:"),
                capitalShip.GetChildren<IMissionParticipant>().Count.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Ship Damaged:"),
                capitalShip.NeedsRepair ? GameText.Label("Yes") : GameText.Label("No")
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Hyperdrive Rating:"),
                FormatStatusRatio(capitalShip.GetOperationalHyperdrive(), capitalShip.Hyperdrive)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Hull Value:"),
                FormatStatusRatio(capitalShip.CurrentHullStrength, capitalShip.MaxHullStrength)
            )
        );
        AddEstimatedRepairCompletionRow(info, capitalShip);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Damage Control Rating:"),
                capitalShip.DamageControl.ToString()
            )
        );
        (int recharge, int nominalRecharge, int capacity) =
            SpaceCombatComponentDamage.GetShieldRatings(capitalShip.Components);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Shield Recharge Rate:"),
                FormatStatusRatio(recharge, nominalRecharge)
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Maximum Shield Strength:"), capacity.ToString())
        );
        int nominalTractorPower = capitalShip
            .Components.Items.OfType<TractorBeam>()
            .Sum(beam => beam.Power);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Tractor Beam Power:"),
                FormatStatusRatio(
                    SpaceCombatComponentDamage.GetEffectiveSystemRating(
                        capitalShip.Components,
                        TacticalShipSystem.TractorBeam,
                        nominalTractorPower,
                        capitalShip.CurrentHullStrength,
                        capitalShip.MaxHullStrength,
                        scaleByHull: true
                    ),
                    nominalTractorPower
                )
            )
        );
        int nominalSublightSpeed = (int)Math.Max(0, capitalShip.MaximumVelocity?.Z ?? 0);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Sub-Light Engine Rating:"),
                FormatStatusRatio(
                    SpaceCombatComponentDamage.GetEffectiveSystemRating(
                        capitalShip.Components,
                        TacticalShipSystem.Engines,
                        nominalSublightSpeed,
                        capitalShip.CurrentHullStrength,
                        capitalShip.MaxHullStrength,
                        scaleByHull: true
                    ),
                    nominalSublightSpeed
                )
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Maneuverability:"),
                capitalShip.Maneuverability.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Detection Rating:"),
                capitalShip.DetectionRating.ToString()
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Weapon Recharge Rate:"),
                FormatStatusRatio(
                    SpaceCombatComponentDamage.GetEffectiveSystemRating(
                        capitalShip.Components,
                        TacticalShipSystem.Weapons,
                        capitalShip.WeaponRecharge,
                        capitalShip.CurrentHullStrength,
                        capitalShip.MaxHullStrength,
                        scaleByHull: false
                    ),
                    capitalShip.WeaponRecharge
                )
            )
        );
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Bombardment Modifier:"),
                ScaleByHull(
                        capitalShip.Bombardment,
                        capitalShip.CurrentHullStrength,
                        capitalShip.MaxHullStrength
                    )
                    .ToString()
            )
        );
        return info;
    }

    /// <summary>
    /// Scales a nonnegative rating by the ship's remaining hull strength.
    /// </summary>
    /// <param name="rating">The undamaged rating.</param>
    /// <param name="currentHull">The remaining hull strength.</param>
    /// <param name="maximumHull">The undamaged hull strength.</param>
    /// <returns>The rating available at the current hull condition.</returns>
    private static int ScaleByHull(int rating, int currentHull, int maximumHull)
    {
        if (maximumHull <= 0)
            return Math.Max(0, rating);
        return (int)(
            (long)Math.Max(0, rating)
            * Math.Min(maximumHull, Math.Max(0, currentHull))
            / maximumHull
        );
    }

    /// <summary>
    /// Builds status information for one active mission.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="mission">The selected mission.</param>
    /// <returns>The projected mission status information.</returns>
    private StrategyStatusInfo BuildMissionStatusInfo(StrategyStatusTarget target, Mission mission)
    {
        StrategyStatusInfo info = CreateItemStatusInfo(
            target,
            mission,
            GameText.Label("Mission Status"),
            mission.LocalizedName()
        );
        ISceneNode missionTarget = ResolveMissionTarget(mission);
        int teamSize =
            (mission.GetMainParticipants()?.Count ?? 0)
            + (mission.GetDecoyParticipants()?.Count ?? 0);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Target:"),
                missionTarget?.LocalizedName() ?? GameText.Label("Unknown")
            )
        );
        AddMissionEtaDestinationRow(info, mission);
        info.Rows.Add(new StrategyStatusRow(GameText.Label("Team Size:"), teamSize.ToString()));
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("Decoys:"),
                (mission.GetDecoyParticipants()?.Count ?? 0).ToString()
            )
        );
        return info;
    }

    /// <summary>
    /// Creates the shared status information and image stack for one scene node.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="item">The selected scene node.</param>
    /// <param name="header">The status header text.</param>
    /// <param name="label">The item label text.</param>
    /// <returns>The initialized item status information.</returns>
    private StrategyStatusInfo CreateItemStatusInfo(
        StrategyStatusTarget target,
        ISceneNode item,
        string header,
        string label
    )
    {
        string ownerFactionId = item.OwnerInstanceID;
        if (string.IsNullOrEmpty(ownerFactionId))
            ownerFactionId = (target.Planet?.Planet ?? GetStatusPlanet(item))?.OwnerInstanceID;

        StrategyStatusInfo info = new StrategyStatusInfo
        {
            OwnerFactionId = ownerFactionId,
            Header = header,
            Label = label,
            CenterImage = true,
        };

        info.ImageItems.Add(item);
        return info;
    }

    /// <summary>
    /// Counts completed facilities that serve one manufacturing category.
    /// </summary>
    /// <param name="planet">The planet whose facilities are inspected.</param>
    /// <param name="type">The manufacturing category.</param>
    /// <returns>The number of matching completed facilities.</returns>
    private static int GetFacilityCountForManufacturingType(Planet planet, ManufacturingType type)
    {
        return planet
            .GetChildren<Building>()
            .Count(building =>
                building.GetManufacturingStatus() == ManufacturingStatus.Complete
                && building.GetProductionType() == type
            );
    }

    /// <summary>
    /// Finds or creates the strategy-map projection for one planet.
    /// </summary>
    /// <param name="planet">The planet to resolve.</param>
    /// <returns>The matching strategy-map planet projection.</returns>
    private GalaxyMapPlanet FindGalaxyMapPlanet(Planet planet)
    {
        foreach (GalaxyMapSector sector in sectors)
        {
            GalaxyMapPlanet match = sector.Planets.FirstOrDefault(p => p.Planet == planet);
            if (match != null)
                return match;
        }

        PlanetSector parentSector = planet.GetParentOfType<PlanetSector>();
        return new GalaxyMapPlanet(parentSector, planet, planet.GetPlanetIconPath());
    }

    /// <summary>
    /// Resolves the planet that directly contains one status item.
    /// </summary>
    /// <param name="item">The status item.</param>
    /// <returns>The containing planet, or <see langword="null"/>.</returns>
    private static Planet GetStatusPlanet(ISceneNode item)
    {
        if (item is Planet planet)
            return planet;

        return item?.GetParentOfType<Planet>();
    }

    /// <summary>
    /// Resolves the displayed location name for one status item.
    /// </summary>
    /// <param name="target">The selected status target.</param>
    /// <param name="item">The selected scene node.</param>
    /// <returns>The displayed location name.</returns>
    private static string GetStatusLocationName(StrategyStatusTarget target, ISceneNode item)
    {
        Planet planet = target.Planet?.Planet ?? GetStatusPlanet(item);
        if (planet != null)
            return planet.LocalizedName();

        ISceneNode parent = item?.GetParent();
        return parent?.LocalizedName() ?? GameText.Label("Unknown");
    }

    /// <summary>
    /// Adds the attachment row only when the selected node has an active parent.
    /// </summary>
    /// <param name="info">The info.</param>
    /// <param name="target">The target.</param>
    /// <param name="item">The item.</param>
    private static void AddAttachedRow(
        StrategyStatusInfo info,
        StrategyStatusTarget target,
        ISceneNode item
    )
    {
        if (item?.GetParent() == null || !item.IsActive())
            return;
        string location = GetStatusLocationName(target, item);
        if (!string.IsNullOrWhiteSpace(location))
            info.Rows.Add(new StrategyStatusRow(GameText.Label("Attached:"), location));
    }

    /// <summary>
    /// Adds the estimated recovery completion day for a damaged player-owned combat unit.
    /// </summary>
    /// <param name="info">The status information receiving the row.</param>
    /// <param name="item">The capital ship or starfighter whose schedule is inspected.</param>
    private void AddEstimatedRepairCompletionRow(StrategyStatusInfo info, ISceneNode item)
    {
        if (
            item == null
            || string.IsNullOrWhiteSpace(playerFactionId)
            || !string.Equals(item.OwnerInstanceID, playerFactionId, StringComparison.Ordinal)
        )
            return;

        long? completionTick = item switch
        {
            CapitalShip capitalShip => ShipRecoveryRules.EstimateCompletionTick(
                capitalShip,
                currentTick
            ),
            Starfighter starfighter => FighterRecoveryRules.EstimateCompletionTick(
                starfighter,
                currentTick
            ),
            _ => null,
        };
        if (completionTick.HasValue)
        {
            info.Rows.Add(
                new StrategyStatusRow(
                    GameText.Label("Estimated Repair Completion:"),
                    GameText.Format("Status.Day", $"Day {completionTick.Value}")
                )
            );
        }
    }

    /// <summary>
    /// Resolves the displayed operational status for a manufacturable item.
    /// </summary>
    /// <param name="item">The manufacturable item.</param>
    /// <returns>The displayed status text.</returns>
    private static string GetManufacturingStatusText(IManufacturable item)
    {
        if (item.GetManufacturingStatus() == ManufacturingStatus.Building)
            return item is Regiment or SpecialForces
                ? GameText.Label("Training")
                : GameText.Label("Under Construction");

        if (item is IMovable movable && movable.GetTransitMovement() != null)
            return GameText.Label("Enroute");

        return item.GetManufacturingStatus() == ManufacturingStatus.Complete
            ? item is Regiment or SpecialForces
                ? GameText.Label("Awaiting Orders")
                : GameText.Label("Active")
            : GameText.Label("Idle");
    }

    /// <summary>
    /// Adds operational status and a separately linked production location when available.
    /// </summary>
    /// <param name="info">The status information receiving the rows.</param>
    /// <param name="item">The manufacturable item to describe.</param>
    private void AddManufacturingStatusRows(StrategyStatusInfo info, IManufacturable item)
    {
        info.Rows.Add(
            new StrategyStatusRow(GameText.Label("Status:"), GetManufacturingStatusText(item))
        );
        if (
            item?.GetManufacturingStatus() == ManufacturingStatus.Building
            && !string.IsNullOrWhiteSpace(playerFactionId)
            && !string.IsNullOrWhiteSpace(item.ProducerPlanetID)
            && findVisibleNode(item.ProducerPlanetID) is Planet producer
            && producer.OwnerInstanceID == playerFactionId
        )
        {
            info.Rows.Add(
                new StrategyStatusRow(GameText.Label("Producer:"), producer.LocalizedName(), true)
            );
        }
    }

    /// <summary>
    /// Formats one effective mission-participant rating.
    /// </summary>
    /// <param name="participant">The mission participant.</param>
    /// <param name="rating">The requested rating category.</param>
    /// <returns>The displayed effective rating.</returns>
    private static string GetRatingText(IMissionParticipant participant, SkillRating rating)
    {
        return participant.GetEffectiveRating(rating).ToString();
    }

    /// <summary>
    /// Resolves the displayed operational status for one officer.
    /// </summary>
    /// <param name="officer">The officer to inspect.</param>
    /// <returns>The displayed officer status.</returns>
    private static string GetOfficerStatusText(Officer officer)
    {
        if (officer.IsKilled)
            return GameText.Label("Killed");
        if (officer.IsRetired)
            return GameText.Label("Retired");
        if (officer.IsCaptured)
            return GameText.Label("Captured");
        if (officer.InjuryPoints > 0)
            return GameText.Label("Injured");
        if (((IMovable)officer).GetTransitMovement() != null)
            return GameText.Label("Enroute");
        if (officer.IsOnMission())
            return GameText.Label("On Mission");
        if (!string.IsNullOrWhiteSpace(officer.DisplayStatus))
            return GameText.Label(officer.DisplayStatus);
        return GameText.Label("Awaiting Orders");
    }

    /// <summary>
    /// Appends the arrival day for a moving status entity.
    /// </summary>
    /// <param name="info">The status information receiving the ETA row.</param>
    /// <param name="item">The status entity whose effective movement should be displayed.</param>
    private void AddEtaDestinationRow(StrategyStatusInfo info, ISceneNode item)
    {
        MovementState movement = GetTransitMovement(item);
        if (movement != null)
        {
            AddEtaDestinationRow(info, movement);
            return;
        }

        if (
            item is not IManufacturable manufacturable
            || manufacturable.GetManufacturingStatus() != ManufacturingStatus.Building
            || string.IsNullOrWhiteSpace(manufacturable.ProducerPlanetID)
        )
            return;

        Planet producer = findVisibleNode(manufacturable.ProducerPlanetID) as Planet;
        int? completionTicks = ManufacturingQueries.EstimateCompletionTicks(
            producer,
            manufacturable
        );
        if (completionTicks.HasValue)
            AddEtaDestinationRow(info, completionTicks.Value);
    }

    /// <summary>
    /// Appends the arrival day represented by the first moving mission participant.
    /// </summary>
    /// <param name="info">The status information receiving the ETA row.</param>
    /// <param name="mission">The mission whose participants should be inspected.</param>
    private void AddMissionEtaDestinationRow(StrategyStatusInfo info, Mission mission)
    {
        IMissionParticipant participant = mission
            ?.GetAllParticipants()
            .FirstOrDefault(candidate => candidate?.Movement != null);
        AddEtaDestinationRow(info, participant?.Movement);
    }

    /// <summary>
    /// Appends an arrival-day row for an active movement state.
    /// </summary>
    /// <param name="info">The status information receiving the ETA row.</param>
    /// <param name="movement">The active movement state.</param>
    private void AddEtaDestinationRow(StrategyStatusInfo info, MovementState movement)
    {
        if (movement == null)
            return;

        if (movement.IsObservation && !movement.ObservedAtTick.HasValue)
            return;

        AddEtaDestinationRow(info, Math.Max(movement.TicksRemaining(), 0), movement.ObservedAtTick);
    }

    /// <summary>
    /// Appends an arrival or completion day from a remaining tick count.
    /// </summary>
    /// <param name="info">The status information receiving the ETA row.</param>
    /// <param name="remainingTicks">The non-negative number of ticks remaining.</param>
    /// <param name="observedAtTick">The frozen observation tick, or null for current information.</param>
    private void AddEtaDestinationRow(
        StrategyStatusInfo info,
        int remainingTicks,
        int? observedAtTick = null
    )
    {
        long arrivalDay = (long)(observedAtTick ?? currentTick) + Math.Max(remainingTicks, 0);
        info.Rows.Add(
            new StrategyStatusRow(
                GameText.Label("ETA Destination:"),
                GameText.Format("Status.Day", $"Day {arrivalDay}")
            )
        );
    }

    /// <summary>
    /// Resolves the movement state that physically carries one status entity.
    /// </summary>
    /// <param name="item">The status entity to inspect.</param>
    /// <returns>The active movement state, or null when the entity is stationary.</returns>
    private static MovementState GetTransitMovement(ISceneNode item)
    {
        return item is IMovable movable ? movable.GetTransitMovement() : null;
    }

    /// <summary>
    /// Resolves the command assignment displayed for one officer.
    /// </summary>
    /// <param name="officer">The officer to inspect.</param>
    /// <returns>The displayed command assignment.</returns>
    private string GetOfficerCommandingText(Officer officer)
    {
        if (officer.CurrentRank == OfficerRank.None)
            return GameText.Label("Not Assigned");

        if (officer.Movement != null || officer.IsOnMission())
            return GameText.Label("Not Assigned");

        ISceneNode commandTarget =
            officer.GetParentOfType<Fleet>() ?? (ISceneNode)officer.GetParentOfType<Planet>();
        return commandTarget?.LocalizedName() ?? GameText.Label("Not Assigned");
    }

    /// <summary>
    /// Resolves the configured Force-rank label for one officer.
    /// </summary>
    /// <param name="officer">The officer to inspect.</param>
    /// <returns>The displayed Force-rank label.</returns>
    private string GetForceRankText(Officer officer)
    {
        if (jediConfig == null || !officer.IsForceSensitive)
            return GameText.Label("None");

        return jediConfig.GetRankLabel(officer.ForceRank) switch
        {
            ForceRankLabel.ForceMaster => GameText.Label("Jedi Master"),
            ForceRankLabel.ForceKnight => GameText.Label("Jedi Knight"),
            ForceRankLabel.ForceStudent => GameText.Label("Jedi Student"),
            ForceRankLabel.Trainee => GameText.Label("Trainee"),
            ForceRankLabel.Novice => GameText.Label("Novice"),
            _ => GameText.Label("None"),
        };
    }

    /// <summary>
    /// Finds the displayed name of a fleet officer holding one command rank.
    /// </summary>
    /// <param name="fleet">The fleet to inspect.</param>
    /// <param name="rank">The command rank to find.</param>
    /// <returns>The assigned officer name, or a not-assigned label.</returns>
    private static string FindFleetOfficerByRank(Fleet fleet, OfficerRank rank)
    {
        Officer officer = fleet.GetAssignedOfficers().FirstOrDefault(o => o.CurrentRank == rank);
        return officer?.LocalizedName() ?? GameText.Label("Not Assigned");
    }

    /// <summary>
    /// Finds the displayed name of a planetary officer holding one command rank.
    /// Officers attached to orbiting fleets belong to that fleet's command instead.
    /// </summary>
    /// <param name="planet">The planet to inspect.</param>
    /// <param name="rank">The command rank to find.</param>
    /// <returns>The assigned officer name, or a not-assigned label.</returns>
    private static string FindPlanetOfficerByRank(Planet planet, OfficerRank rank)
    {
        Officer officer = planet
            .GetChildren<Officer>(recursive: true)
            .FirstOrDefault(candidate =>
                candidate.GetParentOfType<Fleet>() == null && candidate.CurrentRank == rank
            );
        return officer?.LocalizedName() ?? GameText.Label("Not Assigned");
    }

    /// <summary>
    /// Resolves the visible target or location for one mission.
    /// </summary>
    /// <param name="mission">The mission to inspect.</param>
    /// <returns>The visible mission target, location, or parent node.</returns>
    private ISceneNode ResolveMissionTarget(Mission mission)
    {
        string targetInstanceId = GetMissionTargetInstanceID(mission);
        if (!string.IsNullOrEmpty(targetInstanceId))
            return findVisibleNode(targetInstanceId);

        if (!string.IsNullOrEmpty(mission.LocationInstanceID))
            return findVisibleNode(mission.LocationInstanceID);

        return mission.GetParent();
    }

    /// <summary>
    /// Resolves the explicit target identifier carried by one mission type.
    /// </summary>
    /// <param name="mission">The mission to inspect.</param>
    /// <returns>The explicit target identifier, or <see langword="null"/>.</returns>
    private static string GetMissionTargetInstanceID(Mission mission)
    {
        return mission switch
        {
            SabotageMission sabotage => sabotage.SabotageTargetInstanceID,
            AbductionMission abduction => abduction.TargetOfficerInstanceID,
            AssassinationMission assassination => assassination.TargetOfficerInstanceID,
            RescueMission rescue => rescue.TargetOfficerInstanceID,
            _ => null,
        };
    }

    /// <summary>
    /// Formats a nonnegative current-to-maximum status value.
    /// </summary>
    /// <param name="current">The current value.</param>
    /// <param name="maximum">The maximum value.</param>
    /// <returns>The displayed ratio.</returns>
    private static string FormatStatusRatio(int current, int maximum)
    {
        return Math.Max(current, 0) + ":" + Math.Max(maximum, 0);
    }

    /// <summary>
    /// Gets one planet manufacturing queue.
    /// </summary>
    /// <param name="planet">The planet whose queue is requested.</param>
    /// <param name="type">The manufacturing category.</param>
    /// <returns>The matching queue or an empty collection.</returns>
    private static IReadOnlyList<IManufacturable> GetQueue(Planet planet, ManufacturingType type)
    {
        return planet.ManufacturingQueue.TryGetValue(type, out List<IManufacturable> queue)
            ? queue
            : Array.Empty<IManufacturable>();
    }
}
