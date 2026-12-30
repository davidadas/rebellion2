using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Controls advisor settings and processes delegated garrison and resource orders.
    /// </summary>
    public sealed class AdvisorCommands
    {
        private const int _automatedOrderQuantity = 1;

        private readonly GameRoot _game;
        private readonly IReadOnlyList<Building> _buildings;
        private readonly IReadOnlyList<Regiment> _regiments;
        private readonly ManufacturingCommands _manufacturing;
        private readonly ShipNamingAutomation _naming;

        /// <summary>
        /// Creates the advisor commands for one campaign.
        /// </summary>
        /// <param name="game">The active game.</param>
        /// <param name="buildings">Building templates available to the selected content pack.</param>
        /// <param name="regiments">Regiment templates available to the selected content pack.</param>
        /// <param name="manufacturing">The manufacturing commands used to place orders.</param>
        public AdvisorCommands(
            GameRoot game,
            IReadOnlyList<Building> buildings,
            IReadOnlyList<Regiment> regiments,
            ManufacturingCommands manufacturing
        )
            : this(game, buildings, regiments, manufacturing, new ShipNamingAutomation(game)) { }

        /// <summary>
        /// Creates the advisor commands for one campaign.
        /// </summary>
        /// <param name="game">The active game.</param>
        /// <param name="buildings">Building templates available to the selected content pack.</param>
        /// <param name="regiments">Regiment templates available to the selected content pack.</param>
        /// <param name="manufacturing">The manufacturing commands used to place orders.</param>
        /// <param name="naming">The campaign's ship naming service.</param>
        internal AdvisorCommands(
            GameRoot game,
            IReadOnlyList<Building> buildings,
            IReadOnlyList<Regiment> regiments,
            ManufacturingCommands manufacturing,
            ShipNamingAutomation naming
        )
        {
            _naming = naming ?? throw new ArgumentNullException(nameof(naming));
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
            _regiments = regiments ?? throw new ArgumentNullException(nameof(regiments));
            _manufacturing =
                manufacturing ?? throw new ArgumentNullException(nameof(manufacturing));
        }

        /// <summary>
        /// Enables or disables automatic regiment orders for garrisons.
        /// </summary>
        /// <param name="faction">The faction in this campaign whose setting should change.</param>
        /// <param name="enabled">The desired setting.</param>
        public void SetManageGarrisons(Faction faction, bool enabled)
        {
            EnsureCampaignFaction(faction);
            if (faction.ManageGarrisons == enabled)
                return;

            faction.ManageGarrisons = enabled;
            if (enabled)
                ProcessEnabledManagement(faction);
        }

        /// <summary>
        /// Enables or disables automatic mine and refinery orders.
        /// </summary>
        /// <param name="faction">The faction in this campaign whose setting should change.</param>
        /// <param name="enabled">The desired setting.</param>
        public void SetManageProduction(Faction faction, bool enabled)
        {
            EnsureCampaignFaction(faction);
            if (faction.ManageProduction == enabled)
                return;

            faction.ManageProduction = enabled;
            if (enabled)
                ProcessEnabledManagement(faction);
        }

        /// <summary>
        /// Enables or disables automatic naming of completed capital ships.
        /// </summary>
        /// <param name="faction">The faction in this campaign whose setting should change.</param>
        /// <param name="enabled">The desired setting.</param>
        public void SetManageNaming(Faction faction, bool enabled)
        {
            EnsureCampaignFaction(faction);
            if (faction.ManageNaming == enabled)
                return;

            faction.ManageNaming = enabled;
            if (enabled)
                ProcessEnabledManagement(faction);
        }

        /// <summary>
        /// Enables or disables counterpart announcements.
        /// </summary>
        /// <param name="faction">The faction in this campaign whose setting should change.</param>
        /// <param name="enabled">The desired setting.</param>
        public void SetTranslateCounterpart(Faction faction, bool enabled)
        {
            EnsureCampaignFaction(faction);
            faction.TranslateCounterpart = enabled;
        }

        /// <summary>
        /// Enables or disables the agent advice preference.
        /// </summary>
        /// <param name="faction">The faction in this campaign whose setting should change.</param>
        /// <param name="enabled">The desired setting.</param>
        public void SetAgentAdvice(Faction faction, bool enabled)
        {
            EnsureCampaignFaction(faction);
            faction.AgentAdvice = enabled;
        }

        /// <summary>
        /// Immediately fills idle capacity for one faction's delegated work.
        /// </summary>
        /// <param name="faction">The faction whose current automation choices should run.</param>
        public void ProcessAutomatedOrders(Faction faction)
        {
            if (faction == null)
                throw new ArgumentNullException(nameof(faction));

            if (!faction.ManageGarrisons && !faction.ManageProduction)
                return;

            List<Planet> controlledPlanets = GetControlledPlanets(faction);
            if (faction.ManageGarrisons)
                FillGarrisonManufacturingCapacity(faction, controlledPlanets);

            if (faction.ManageProduction)
                FillProductionManufacturingCapacity(faction, controlledPlanets);
        }

        /// <summary>
        /// Runs all enabled management options immediately after one is switched on.
        /// </summary>
        /// <param name="faction">The faction that just enabled management.</param>
        private void ProcessEnabledManagement(Faction faction)
        {
            ProcessAutomatedOrders(faction);
            _naming.AssignShipNames(faction);
        }

        /// <summary>
        /// Prevents settings from being applied to a snapshot or a different campaign.
        /// </summary>
        /// <param name="faction">The faction supplied by the caller.</param>
        private void EnsureCampaignFaction(Faction faction)
        {
            if (faction == null)
                throw new ArgumentNullException(nameof(faction));
            if (!_game.GetFactions().Contains(faction))
                throw new ArgumentException(
                    "The faction does not belong to this campaign.",
                    nameof(faction)
                );
        }

        /// <summary>
        /// Fills every eligible idle troop-manufacturing lane with advisor-managed work.
        /// </summary>
        /// <param name="faction">The faction delegating garrison management.</param>
        /// <param name="controlledPlanets">The faction's controlled planets.</param>
        private void FillGarrisonManufacturingCapacity(
            Faction faction,
            IReadOnlyList<Planet> controlledPlanets
        )
        {
            while (TryQueueRegiment(faction, controlledPlanets)) { }
        }

        /// <summary>
        /// Selects and queues the next advisor-managed regiment order for a faction.
        /// </summary>
        /// <param name="faction">The faction delegating garrison management.</param>
        /// <param name="controlledPlanets">The faction's controlled planets.</param>
        /// <returns>True when an order was queued.</returns>
        private bool TryQueueRegiment(Faction faction, IReadOnlyList<Planet> controlledPlanets)
        {
            Planet destination = FindGarrisonDestination(controlledPlanets, faction);
            Regiment template =
                destination == null
                    ? null
                    : FindRegimentTemplate(faction, destination.IsInUprising);
            Planet producer =
                destination == null ? null : FindGarrisonProducer(controlledPlanets, destination);
            if (
                destination == null
                || template == null
                || producer == null
                || template.MaintenanceCost
                    > ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, faction)
            )
                return false;

            return _manufacturing.TryQueueOrReplaceProduction(
                producer,
                template,
                destination,
                _automatedOrderQuantity,
                faction.InstanceID
            );
        }

        /// <summary>
        /// Returns every planet controlled by the faction in scene order.
        /// </summary>
        /// <param name="faction">The faction whose planets are requested.</param>
        /// <returns>The controlled planets.</returns>
        private List<Planet> GetControlledPlanets(Faction faction)
        {
            return _game
                .GetSceneNodesByType<Planet>()
                .Where(planet =>
                    string.Equals(
                        planet.GetOwnerInstanceID(),
                        faction.InstanceID,
                        StringComparison.Ordinal
                    )
                )
                .ToList();
        }

        /// <summary>
        /// Selects the highest-priority planet with a garrison shortage.
        /// </summary>
        /// <param name="controlledPlanets">The faction's controlled planets.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The selected destination, or null.</returns>
        private Planet FindGarrisonDestination(
            IReadOnlyList<Planet> controlledPlanets,
            Faction faction
        )
        {
            List<Planet> shortages = new List<Planet>();
            Dictionary<Planet, int> deficits = new Dictionary<Planet, int>();
            foreach (Planet planet in controlledPlanets)
            {
                if (
                    !planet.IsPopulated()
                    || BlockadeQueries.IsBlockaded(_game, planet)
                    || planet.GetParentOfType<PlanetSector>() == null
                )
                    continue;

                int deficit =
                    CalculateTargetRegimentCount(planet, faction)
                    - CountAssignedRegiments(planet, faction);
                if (deficit <= 0)
                    continue;

                shortages.Add(planet);
                deficits.Add(planet, deficit);
            }

            List<Planet> uprisingShortages = shortages
                .Where(planet => planet.IsInUprising)
                .ToList();
            if (uprisingShortages.Count > 0)
            {
                PlanetSector uprisingSector = SelectRanked(
                    uprisingShortages
                        .Select(planet => planet.GetParentOfType<PlanetSector>())
                        .Distinct(),
                    sector =>
                        uprisingShortages
                            .Where(planet => planet.GetParentOfType<PlanetSector>() == sector)
                            .Sum(planet => deficits[planet]),
                    preferGreater: true
                );
                return SelectRanked(
                    uprisingShortages.Where(planet =>
                        planet.GetParentOfType<PlanetSector>() == uprisingSector
                    ),
                    planet => deficits[planet],
                    preferGreater: false
                );
            }

            PlanetSector normalSector = SelectRanked(
                shortages.Select(planet => planet.GetParentOfType<PlanetSector>()).Distinct(),
                sector =>
                    controlledPlanets.Count(planet =>
                        planet.GetParentOfType<PlanetSector>() == sector
                    ),
                preferGreater: false
            );
            return SelectRanked(
                shortages.Where(planet => planet.GetParentOfType<PlanetSector>() == normalSector),
                planet => deficits[planet],
                preferGreater: true
            );
        }

        /// <summary>
        /// Calculates the desired regiment count for one controlled planet.
        /// </summary>
        /// <param name="planet">The planet to protect.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The desired regiment count.</returns>
        private int CalculateTargetRegimentCount(Planet planet, Faction faction)
        {
            GameConfig.GarrisonConfig config = _game.Config.AI.Garrison;
            int support = planet.GetPopularSupport(faction.InstanceID);
            int supportTarget = config.MinimumGarrisonTarget;
            if (support < config.SupportThreshold)
            {
                supportTarget =
                    (int)
                        Math.Ceiling(
                            (config.SupportThreshold - support) / (double)config.GarrisonDivisor
                        ) + config.MinimumGarrisonTarget;
            }

            if (planet.IsInUprising)
                supportTarget *= config.UprisingMultiplier;

            int resourceFacilities =
                planet.GetTotalBuildingTypeCount(BuildingType.Mine)
                + planet.GetTotalBuildingTypeCount(BuildingType.Refinery);
            int facilityTarget =
                resourceFacilities / config.ResourceFacilitiesPerGarrison
                + planet.GetTotalBuildingTypeCount(BuildingType.Shipyard)
                + planet.GetTotalBuildingTypeCount(BuildingType.TrainingFacility)
                + planet.GetTotalBuildingTypeCount(BuildingType.ConstructionFacility);
            return Math.Max(supportTarget, facilityTarget);
        }

        /// <summary>
        /// Counts friendly regiments assigned directly to the planet, including construction and transit.
        /// </summary>
        /// <param name="planet">The receiving planet, which is the direct parent during transit.</param>
        /// <param name="faction">The controlling faction.</param>
        /// <returns>The regiment count.</returns>
        private static int CountAssignedRegiments(Planet planet, Faction faction)
        {
            return planet
                .GetAllRegiments()
                .Count(regiment =>
                    string.Equals(
                        regiment.GetOwnerInstanceID(),
                        faction.InstanceID,
                        StringComparison.Ordinal
                    )
                );
        }

        /// <summary>
        /// Selects the eligible troop producer closest to the destination's sector.
        /// </summary>
        /// <param name="controlledPlanets">The faction's controlled planets.</param>
        /// <param name="destination">The destination requiring a regiment.</param>
        /// <returns>The selected producer, or null.</returns>
        private Planet FindGarrisonProducer(
            IEnumerable<Planet> controlledPlanets,
            Planet destination
        )
        {
            PlanetSector destinationSector = destination.GetParentOfType<PlanetSector>();
            if (destinationSector == null)
                return null;

            List<Planet> eligibleProducers = controlledPlanets
                .Where(planet =>
                    !BlockadeQueries.IsBlockaded(_game, planet)
                    && !planet.IsInUprising
                    && !planet.IsManufacturingReserved(ManufacturingType.Troop)
                    && planet.GetIdleManufacturingFacilities(ManufacturingType.Troop) > 0
                    && planet.GetParentOfType<PlanetSector>() != null
                )
                .ToList();
            PlanetSector producerSector = SelectRanked(
                eligibleProducers
                    .Select(planet => planet.GetParentOfType<PlanetSector>())
                    .Distinct(),
                sector => GetSectorDistanceSquared(destinationSector, sector),
                preferGreater: false
            );
            return SelectRanked(
                eligibleProducers.Where(planet =>
                    planet.GetParentOfType<PlanetSector>() == producerSector
                ),
                planet => planet.GetPopularSupport(planet.GetOwnerInstanceID()),
                preferGreater: false
            );
        }

        /// <summary>
        /// Calculates squared distance between two sector coordinates.
        /// </summary>
        /// <param name="origin">The origin sector.</param>
        /// <param name="destination">The destination sector.</param>
        /// <returns>The squared coordinate distance.</returns>
        private static long GetSectorDistanceSquared(PlanetSector origin, PlanetSector destination)
        {
            long deltaX = origin.PositionX - destination.PositionX;
            long deltaY = origin.PositionY - destination.PositionY;
            return deltaX * deltaX + deltaY * deltaY;
        }

        /// <summary>
        /// Selects the strongest-ranked value and resolves equal ranks through game randomness.
        /// </summary>
        /// <typeparam name="T">The candidate type.</typeparam>
        /// <typeparam name="TRank">The comparable rank type.</typeparam>
        /// <param name="candidates">The candidates in scene order.</param>
        /// <param name="getRank">Returns a candidate's rank.</param>
        /// <param name="preferGreater">Whether larger ranks are preferred.</param>
        /// <returns>The selected candidate, or the default value.</returns>
        private T SelectRanked<T, TRank>(
            IEnumerable<T> candidates,
            Func<T, TRank> getRank,
            bool preferGreater
        )
            where T : class
            where TRank : IComparable<TRank>
        {
            T selected = null;
            TRank selectedRank = default;
            foreach (T candidate in candidates)
            {
                TRank rank = getRank(candidate);
                if (selected == null)
                {
                    selected = candidate;
                    selectedRank = rank;
                    continue;
                }

                int comparison = rank.CompareTo(selectedRank);
                bool isBetter = preferGreater ? comparison > 0 : comparison < 0;
                GameConfig.GarrisonConfig config = _game.Config.AI.Garrison;
                if (
                    isBetter
                    || (
                        comparison == 0
                        && _game.Random.NextInt(
                            config.TieBreakRollMinimum,
                            config.TieBreakRollMaximum
                        ) >= config.TieBreakReplacementThreshold
                    )
                )
                {
                    selected = candidate;
                    selectedRank = rank;
                }
            }

            return selected;
        }

        /// <summary>
        /// Selects an unlocked defensive regiment for the destination state.
        /// </summary>
        /// <param name="faction">The faction placing the order.</param>
        /// <param name="isUprising">Whether the destination is in uprising.</param>
        /// <returns>The selected regiment template, or null.</returns>
        private Regiment FindRegimentTemplate(Faction faction, bool isUprising)
        {
            int unlockedOrder = faction.GetHighestUnlockedOrder(ManufacturingType.Troop);
            IEnumerable<Regiment> candidates = _regiments.Where(template =>
                IManufacturable.CanBeManufacturedBy(template, faction.InstanceID)
                && template.ResearchOrder <= unlockedOrder
                && template.DefenseRating >= template.AttackRating
            );
            return isUprising
                ? SelectRanked(
                    candidates,
                    template => template.MaintenanceCost,
                    preferGreater: false
                )
                : SelectRanked(candidates, template => template.DefenseRating, preferGreater: true);
        }

        /// <summary>
        /// Fills the faction's currently available building-manufacturing capacity.
        /// </summary>
        /// <param name="faction">The faction delegating production management.</param>
        /// <param name="controlledPlanets">The faction's controlled planets.</param>
        private void FillProductionManufacturingCapacity(
            Faction faction,
            IEnumerable<Planet> controlledPlanets
        )
        {
            List<Planet> ownedPlanets = controlledPlanets
                .OrderBy(planet => planet.InstanceID, StringComparer.Ordinal)
                .ToList();
            int idleLaneCount = ownedPlanets
                .Where(planet => !planet.IsManufacturingReserved(ManufacturingType.Building))
                .Count(planet =>
                    planet.GetIdleManufacturingFacilities(ManufacturingType.Building) > 0
                );

            for (int orderIndex = 0; orderIndex < idleLaneCount; orderIndex++)
            {
                if (!TryQueueProductionFacility(faction, ownedPlanets))
                    break;
            }
        }

        /// <summary>
        /// Queues the next mine or refinery needed to expand paired production.
        /// </summary>
        /// <param name="faction">The faction delegating production management.</param>
        /// <param name="ownedPlanets">The faction's owned planets.</param>
        /// <returns>True when an order was queued.</returns>
        private bool TryQueueProductionFacility(Faction faction, List<Planet> ownedPlanets)
        {
            int mineCount = CountBuildings(ownedPlanets, BuildingType.Mine);
            int refineryCount = CountBuildings(ownedPlanets, BuildingType.Refinery);
            BuildingType nextType =
                mineCount <= refineryCount ? BuildingType.Mine : BuildingType.Refinery;
            if (
                !TryFindResourceFacilityOrder(
                    ownedPlanets,
                    nextType,
                    out Planet producer,
                    out Planet destination
                )
            )
            {
                return false;
            }

            Building template = GetAvailableBuilding(faction, nextType);
            return template != null
                && _manufacturing.TryQueueOrReplaceProduction(
                    producer,
                    template,
                    destination,
                    _automatedOrderQuantity,
                    faction.InstanceID
                );
        }

        /// <summary>
        /// Selects the closest valid resource slot to any idle construction yard.
        /// </summary>
        /// <param name="planets">Candidate planets.</param>
        /// <param name="buildingType">The resource facility being placed.</param>
        /// <param name="producer">The selected construction-yard planet.</param>
        /// <param name="destination">The selected resource-facility destination.</param>
        /// <returns>True when a valid order was found.</returns>
        private static bool TryFindResourceFacilityOrder(
            IEnumerable<Planet> planets,
            BuildingType buildingType,
            out Planet producer,
            out Planet destination
        )
        {
            List<Planet> producers = planets
                .Where(planet =>
                    !planet.IsManufacturingReserved(ManufacturingType.Building)
                    && planet.GetIdleManufacturingFacilities(ManufacturingType.Building) > 0
                )
                .ToList();
            IEnumerable<Planet> destinations = planets.Where(planet =>
                planet.GetAvailableEnergy() > 0
            );
            if (buildingType == BuildingType.Mine)
                destinations = destinations.Where(planet =>
                    planet.GetUnminedResourceNodeCount() > 0
                );

            var order = producers
                .SelectMany(source =>
                    destinations.Select(target => new
                    {
                        Producer = source,
                        Destination = target,
                        Distance = source.GetRawDistanceTo(target),
                    })
                )
                .OrderBy(candidate => candidate.Distance)
                .ThenBy(candidate => candidate.Producer.InstanceID, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.Destination.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
            producer = order?.Producer;
            destination = order?.Destination;
            return producer != null && destination != null;
        }

        /// <summary>
        /// Selects the most advanced unlocked resource-facility template.
        /// </summary>
        /// <param name="faction">The faction placing the order.</param>
        /// <param name="buildingType">The required resource-facility type.</param>
        /// <returns>The selected building template, or null.</returns>
        private Building GetAvailableBuilding(Faction faction, BuildingType buildingType)
        {
            int unlockedOrder = faction.GetHighestUnlockedOrder(ManufacturingType.Building);
            return _buildings
                .Where(template =>
                    template.BuildingType == buildingType
                    && IManufacturable.CanBeManufacturedBy(template, faction.InstanceID)
                    && template.ResearchOrder <= unlockedOrder
                )
                .OrderByDescending(template => template.ResearchOrder)
                .ThenBy(template => template.TypeID, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        /// <summary>
        /// Counts existing and queued resource facilities across the supplied planets.
        /// </summary>
        /// <param name="planets">Planets to inspect.</param>
        /// <param name="buildingType">The facility type to count.</param>
        /// <returns>The total facility count.</returns>
        private static int CountBuildings(IEnumerable<Planet> planets, BuildingType buildingType)
        {
            return planets.Sum(planet => planet.GetTotalBuildingTypeCount(buildingType));
        }
    }
}
