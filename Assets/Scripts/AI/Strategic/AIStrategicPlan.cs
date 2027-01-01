using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Proposals;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Mathematics;

namespace Rebellion.AI
{
    /// <summary>
    /// Turn-scoped allocation decisions shared by strategic planners and proposals.
    /// </summary>
    public sealed class AIStrategicPlan
    {
        private readonly GameRoot _game;
        private readonly AIAssessment _assessment;
        private readonly int _targetBattleFleetCount;
        private readonly int _targetMobileCombatStrength;
        private readonly Dictionary<
            (
                string SystemId,
                IReadOnlyDictionary<Officer, Planet> Commitments,
                int CommitmentCount
            ),
            double
        > _diplomacyConcentrationValues = new();
        private ResourceProductionQueries.OperatingEconomyProjection _resourceEconomyProjection;
        private readonly Dictionary<string, int> _specialForcesReserveTargets = new();
        private IReadOnlyCollection<SpecialForces> _manufacturingInterceptionAgents =
            Array.Empty<SpecialForces>();
        private readonly Dictionary<BuildingType, int> _infrastructureCounts = new();
        private readonly Dictionary<BuildingType, int> _infrastructureTargets = new();
        private readonly Dictionary<BuildingType, int> _infrastructureDeficits = new();
        private readonly Dictionary<string, double> _infrastructureAcquisitionValues = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            string,
            Dictionary<BuildingType, int>
        > _infrastructureTargetsByPlanetId = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AIPlanetDefenseCommitment> _defenseByPlanetId =
            new Dictionary<string, AIPlanetDefenseCommitment>(StringComparer.Ordinal);
        private readonly Dictionary<
            (string PlanetId, BuildingType Type, int Target, int Needed),
            IReadOnlyList<Building>
        > _resourceReclamationCache = new();
        private readonly Dictionary<
            string,
            IReadOnlyList<Building>
        > _resourceReclamationByPlanetId = new(StringComparer.Ordinal);
        private readonly Dictionary<
            string,
            (
                int MaintenanceHeadroom,
                (double RawOutputPerTick, double RefinedOutputPerTick)? Output
            )
        > _resourceEconomyCache = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets discounted maintenance growth from known neutral worlds under active diplomacy.
        /// </summary>
        public int ExpectedDiplomacyMaintenanceGain { get; private set; }

        /// <summary>
        /// Gets discounted refined materials from known worlds under active diplomacy.
        /// </summary>
        public int ExpectedDiplomacyRefinedMaterialGain { get; private set; }

        /// <summary>
        /// Gets the material reserve used for economy planning, including anticipated diplomacy gains.
        /// </summary>
        public int EconomyPlanningRefinedMaterialPercent
        {
            get
            {
                long materials = Math.Max(
                    0,
                    (long)_assessment.RefinedMaterialStockpile
                        - _assessment.NearTermRefinedMaterialCommitment
                        + _assessment.NearTermRefinedMaterialProduction
                        + ExpectedDiplomacyRefinedMaterialGain
                );
                return _assessment.RefinedMaterialSupply <= 0
                    ? materials > 0
                        ? 100
                        : 0
                    : (int)Math.Min(100, materials * 100 / _assessment.RefinedMaterialSupply);
            }
        }

        /// <summary>
        /// Gets economy-planning headroom without authorizing spending against unowned capacity.
        /// </summary>
        public int EconomyPlanningMaintenanceHeadroom =>
            _assessment.ProjectedEconomyMaintenanceHeadroom + ExpectedDiplomacyMaintenanceGain;

        /// <summary>
        /// Returns the number of independently deployable battle fleets allocated for this turn.
        /// Fleet count is a deployment constraint; it does not define total desired combat power.
        /// </summary>
        public int TargetBattleFleetCount => _targetBattleFleetCount;

        /// <summary>
        /// Returns total desired mobile combat power, independently of deployment fleet count.
        /// </summary>
        public int TargetMobileCombatStrength => _targetMobileCombatStrength;

        /// <summary>
        /// Returns the combat allocation for one fleet assembling without a campaign target.
        /// </summary>
        public int AssemblyFleetCombatStrength =>
            _targetBattleFleetCount > 0
                ? IntegerMath.DivideRoundedUp(_targetMobileCombatStrength, _targetBattleFleetCount)
                : 0;

        /// <summary>
        /// Returns the reserve required by a special-forces mission role.
        /// </summary>
        /// <param name="template">The role's unit template.</param>
        /// <returns>The desired role supply, excluding a dedicated headquarters agent.</returns>
        public int GetSpecialForcesReserveTarget(SpecialForces template)
        {
            string role = GetSpecialForcesRole(template);
            if (_specialForcesReserveTargets.TryGetValue(role, out int target))
                return target;
            GameConfig.AIInfrastructureConfig config = _game.Config.AI.Infrastructure;
            bool sabotage = template.CanPerformMission(MissionTypeIDs.Sabotage);
            bool espionage = template.CanPerformMission(MissionTypeIDs.Espionage);
            if (sabotage || espionage)
                target =
                    (
                        sabotage
                            ? _assessment.EnemyPlanets.Sum(planet =>
                                planet
                                    .GetAllBuildings()
                                    .Count(building =>
                                        building.IsDefenseFacility()
                                        && building.ManufacturingStatus
                                            == ManufacturingStatus.Complete
                                    )
                            ) * config.SaboteursPerEnemyDefense
                            : 0
                    )
                    + (espionage ? _assessment.EnemyPlanets.Count * config.SpiesPerEnemyPlanet : 0);
            else
            {
                int missions = _assessment.ActiveMissions.Count(mission =>
                    _assessment.IsEnemyPlanet(mission.GetParentOfType<Planet>())
                    && mission.GetMainParticipants().OfType<Officer>().Any()
                    && template.AllowedMissionTypeIDs.Contains(mission.ConfigKey)
                );
                int coverage = Math.Clamp(config.SpecialForcesMissionCoveragePercent, 0, 100);
                target = (missions * coverage + 99) / 100;
            }
            if (
                template.CanPerformMission(MissionTypeIDs.DeathStarSabotage)
                && _assessment.DeathStarSabotageTargetCount > 0
                && config.SaboteursPerEnemyDefense > 0
            )
            {
                int destroyerReserve =
                    _assessment.DeathStarSabotageTargetCount * config.SaboteursPerEnemyDefense;
                // Officer-led sabotage missions can already contribute to mission coverage.
                target =
                    sabotage || espionage
                        ? target + destroyerReserve
                        : Math.Max(target, destroyerReserve);

                // The planner needs a leader and a decoy outside the local interception detail.
                int guards = _manufacturingInterceptionAgents.Count(unit =>
                    GetSpecialForcesRole(unit) == role
                );
                target = Math.Max(target, guards + 2);
            }
            _specialForcesReserveTargets.Add(role, target);
            return target;
        }

        /// <summary>
        /// Accounts for agents assigned to manufacturing hubs when planning mobile teams.
        /// </summary>
        /// <param name="agents">This turn's local interception assignments.</param>
        internal void SetManufacturingInterceptionAgents(IReadOnlyCollection<SpecialForces> agents)
        {
            _manufacturingInterceptionAgents = agents;
            _specialForcesReserveTargets.Clear();
        }

        /// <summary>
        /// Identifies interchangeable agents by their full set of mission permissions.
        /// </summary>
        /// <param name="unit">The agent or template to group.</param>
        /// <returns>The stable mission role key.</returns>
        private static string GetSpecialForcesRole(SpecialForces unit) =>
            string.Join("|", unit.AllowedMissionTypeIDs.OrderBy(id => id, StringComparer.Ordinal));

        /// <summary>
        /// Refreshes economy expectations from active missions and this turn's selected assignments.
        /// </summary>
        /// <param name="context">The faction turn containing selected mission commitments.</param>
        internal void RefreshDiplomacyEconomy(AITurnContext context)
        {
            (ExpectedDiplomacyMaintenanceGain, ExpectedDiplomacyRefinedMaterialGain) =
                CalculateExpectedDiplomacyEconomy(context);
        }

        /// <summary>
        /// Estimates economic growth from active and selected diplomacy against visible neutral worlds.
        /// </summary>
        /// <param name="context">The faction turn containing selected missions, or null before selection.</param>
        /// <returns>Discounted maintenance and near-term refined-material gains for economy planning.</returns>
        private (int MaintenanceGain, int RefinedMaterialGain) CalculateExpectedDiplomacyEconomy(
            AITurnContext context = null
        )
        {
            double confidence =
                Math.Clamp(_game.Config.AI.Selection.DiplomacyEconomyConfidencePercent, 0, 100)
                / 100d;
            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            if (confidence <= 0 || threshold <= 0)
                return (0, 0);

            int horizon = Math.Max(
                0,
                _game.Config.AI.Selection.RefinedMaterialCommitmentHorizonTicks
            );
            double rawMaterials = 0;
            double refinedMaterials = 0;
            int rawStockpile = 0;
            double nodes = _assessment.ProjectedResourceNodeCapacity;
            double mines = _assessment.ProjectedMinedResourceCapacity;
            double refineries = _assessment.ProjectedRefinementCapacity;
            double maintenance = 0;
            HashSet<string> aborted =
                context
                    ?.SelectedProposals.OfType<AIAbortMissionProposal>()
                    .Select(proposal => proposal.Mission.InstanceID)
                    .ToHashSet(StringComparer.Ordinal)
                ?? new HashSet<string>(StringComparer.Ordinal);
            List<(
                Planet Planet,
                string OwnerId,
                double Success,
                double Transit,
                double Execution
            )> missions = new();
            foreach (Mission mission in _assessment.ActiveMissions)
            {
                if (
                    mission.ConfigKey != MissionTypeIDs.Diplomacy
                    || aborted.Contains(mission.InstanceID)
                )
                    continue;
                Planet planet = _assessment.GetKnownPlanet(mission.LocationInstanceID);
                if (planet == null)
                    continue;

                IReadOnlyList<IMissionParticipant> participants = mission.GetMainParticipants();
                missions.Add(
                    (
                        planet,
                        mission.GetOwnerInstanceID(),
                        mission.GetObjectiveSuccessProbability(participants, _game, planet),
                        participants.Count == 0
                            ? 0
                            : participants.Max(participant =>
                                participant.Movement?.TicksRemaining() ?? 0
                            ),
                        Math.Max(0, mission.MaxProgress - mission.CurrentProgress)
                    )
                );
            }
            if (context != null)
                foreach (
                    AIMissionProposal proposal in context
                        .SelectedProposals.OfType<AIMissionProposal>()
                        .Where(proposal => proposal.MissionTypeID == MissionTypeIDs.Diplomacy)
                )
                {
                    MissionOdds odds = _assessment.GetOperationalMissionOdds(
                        context.MissionQueries,
                        proposal.CreateContext()
                    );
                    if (odds == null)
                        continue;
                    missions.Add(
                        (
                            proposal.TargetPlanet,
                            context.Faction.InstanceID,
                            odds.ObjectiveSuccessProbability,
                            proposal.EstimateOutboundTravelTicks(context),
                            context.MissionQueries.EstimateExecutionTicks(
                                proposal.MissionTypeID,
                                context.Faction.InstanceID
                            )
                        )
                    );
                }
            foreach (
                var group in missions
                    .Where(mission => mission.Planet != null)
                    .GroupBy(mission => mission.Planet.InstanceID, StringComparer.Ordinal)
            )
            {
                Planet planet = group.First().Planet;
                if (
                    planet == null
                    || !_assessment.IsNeutralPlanet(planet)
                    || !planet.IsColonized
                    || planet.IsDestroyed
                    || planet.IsInUprising
                    || _assessment.HasKnownHostileFleet(planet)
                )
                    continue;
                double readiness = Math.Clamp(
                    (double)_assessment.GetFactionPopularSupport(planet) / threshold,
                    0,
                    1
                );
                if (readiness <= 0)
                    continue;
                var faction = _game.GetFactionByOwnerInstanceID(group.First().OwnerId);
                double productionTicks = 0;
                double likelihood = 0;
                foreach (var mission in group)
                {
                    double completionTicks = mission.Transit + mission.Execution;
                    double successWeight =
                        mission.Success / 100d * GetDiplomacyTravelWeight(completionTicks);
                    likelihood = Math.Max(likelihood, successWeight);
                    productionTicks = Math.Max(
                        productionTicks,
                        Math.Max(0, horizon - completionTicks) * successWeight
                    );
                }
                likelihood *= readiness * confidence;
                productionTicks *= readiness * confidence;
                List<Building> buildings = _assessment
                    .GetPlanetBuildings(planet)
                    .Where(building => building.IsAtAssignedContainer())
                    .ToList();
                int resourceNodes = Math.Max(0, planet.GetRawResourceNodes());
                nodes += resourceNodes * likelihood;
                mines +=
                    Math.Min(
                        resourceNodes,
                        buildings.Count(building => building.BuildingType == BuildingType.Mine)
                    ) * likelihood;
                refineries +=
                    buildings.Count(building => building.BuildingType == BuildingType.Refinery)
                    * likelihood;
                maintenance +=
                    buildings.Sum(building => Math.Max(0, building.MaintenanceCost)) * likelihood;
                if (faction == null || productionTicks <= 0)
                    continue;

                rawStockpile = faction.RawMaterialStockpile;
                rawMaterials += buildings
                    .Where(building => building.BuildingType == BuildingType.Mine)
                    .Take(resourceNodes)
                    .Sum(building =>
                        productionTicks
                        / (double)
                            ResourceProductionQueries.CalculateSteadyCycleDuration(
                                _game,
                                faction,
                                building
                            )
                    );
                refinedMaterials += buildings
                    .Where(building => building.BuildingType == BuildingType.Refinery)
                    .Sum(building =>
                        productionTicks
                        / (double)
                            ResourceProductionQueries.CalculateSteadyCycleDuration(
                                _game,
                                faction,
                                building
                            )
                    );
            }
            double addedCapacity = Math.Max(
                0,
                Math.Min(nodes, Math.Min(mines, refineries)) - _assessment.ProjectedMaterialCapacity
            );
            int maintenanceGain = (int)
                Math.Min(
                    int.MaxValue,
                    Math.Max(
                        0,
                        addedCapacity * _assessment.MaintenanceCapacityPerResourcePair - maintenance
                    )
                );
            int materialGain = (int)
                Math.Min(
                    int.MaxValue,
                    Math.Max(0, Math.Min(rawStockpile + rawMaterials, refinedMaterials))
                );
            return (maintenanceGain, materialGain);
        }

        /// <summary>
        /// Returns the opportunity for nearby diplomats to work separate neutral worlds in a sector.
        /// </summary>
        /// <param name="planet">The proposed diplomacy target.</param>
        /// <param name="movementQueries">The travel-duration queries.</param>
        /// <param name="participant">The proposed diplomat, or null when ordering sector opportunities.</param>
        /// <param name="commitments">Diplomats and destinations already selected during this turn.</param>
        /// <returns>A normalized value based on known targets and their existing popular support.</returns>
        public double GetDiplomacyConcentrationValue(
            Planet planet,
            MovementQueries movementQueries,
            IMissionParticipant participant = null,
            IReadOnlyDictionary<Officer, Planet> commitments = null
        )
        {
            Planet knownPlanet =
                planet == null ? null : _assessment.GetKnownPlanet(planet.InstanceID);
            if (
                knownPlanet == null
                || movementQueries == null
                || !_assessment.IsNeutralPlanet(knownPlanet)
                || !knownPlanet.IsColonized
                || knownPlanet.IsDestroyed
                || knownPlanet.IsInUprising
                || _assessment.HasKnownHostileFleet(knownPlanet)
                || _assessment.GetFactionPopularSupport(knownPlanet) <= 0
            )
                return 0;

            string systemId = _assessment.GetPlanetSystemId(knownPlanet);
            if (string.IsNullOrEmpty(systemId))
                return 0;

            var key = (systemId, commitments, commitments?.Count ?? 0);
            if (!_diplomacyConcentrationValues.TryGetValue(key, out double value))
            {
                value = CalculateDiplomacyConcentrationValue(
                    knownPlanet,
                    movementQueries,
                    commitments
                );
                _diplomacyConcentrationValues.Add(key, value);
            }
            if (participant == null)
                return value;
            if (participant.GetParentOfType<Planet>() is not Planet origin)
                return 0;

            int transitTicks =
                origin.InstanceID == knownPlanet.InstanceID
                    ? 0
                    : movementQueries.CalculateTransitTicks(participant, origin, knownPlanet);
            return value * GetDiplomacyTravelWeight(transitTicks);
        }

        /// <summary>
        /// Measures a known neutral-sector opportunity without projecting hidden defenses or ownership.
        /// </summary>
        /// <param name="planet">The sector's candidate target.</param>
        /// <param name="movementQueries">The travel-duration queries.</param>
        /// <param name="commitments">Diplomats and destinations already selected during this turn.</param>
        /// <returns>A bounded opportunity weighted by diplomatic strength, travel, and remaining work.</returns>
        private double CalculateDiplomacyConcentrationValue(
            Planet planet,
            MovementQueries movementQueries,
            IReadOnlyDictionary<Officer, Planet> commitments
        )
        {
            GameConfig.AIDiplomacyUtilityConfig utility = _game
                .Config
                .AI
                .MissionPlanning
                .Utility
                .Diplomacy;
            IReadOnlyList<Planet> known = _assessment.GetKnownSystemPlanets(
                _assessment.GetPlanetSystemId(planet)
            );
            if (known.Count == 0)
                return 0;

            List<Mission> diplomacyMissions = _assessment
                .ActiveMissions.Where(mission => mission.ConfigKey == MissionTypeIDs.Diplomacy)
                .ToList();
            HashSet<string> assignedTargets = diplomacyMissions
                .Select(mission => mission.LocationInstanceID)
                .ToHashSet(StringComparer.Ordinal);
            if (commitments != null)
                assignedTargets.UnionWith(commitments.Values.Select(target => target.InstanceID));
            List<Planet> targets = known
                .Where(candidate =>
                    candidate.IsColonized
                    && !candidate.IsInUprising
                    && !candidate.IsDestroyed
                    && _assessment.IsNeutralPlanet(candidate)
                    && _assessment.GetFactionPopularSupport(candidate) > 0
                    && _assessment.GetFactionPopularSupport(candidate) < 100
                    && !_assessment.HasKnownHostileFleet(candidate)
                )
                .ToList();
            int openTargetCount = targets.Count(target =>
                !assignedTargets.Contains(target.InstanceID)
            );
            if (openTargetCount == 0)
                return 0;

            IEnumerable<double> availableStrength = _assessment
                .AvailableMissionParticipants.OfType<Officer>()
                .Where(officer =>
                    commitments?.ContainsKey(officer) != true
                    && officer.CanPerformMission(MissionTypeIDs.Diplomacy)
                    && officer.GetEffectiveRating(SkillRating.Diplomacy)
                        >= _game.Config.AI.DiplomacyMinimumSkill
                    && officer.GetParentOfType<Planet>() != null
                )
                .Select(officer =>
                    Math.Max(0, officer.GetEffectiveRating(SkillRating.Diplomacy))
                    * GetDiplomacyTravelWeight(
                        targets.Min(target =>
                            officer.GetParentOfType<Planet>().InstanceID == target.InstanceID
                                ? 0
                                : movementQueries.CalculateTransitTicks(
                                    officer,
                                    officer.GetParentOfType<Planet>(),
                                    target
                                )
                        )
                    )
                )
                .OrderByDescending(strength => strength)
                .Take(openTargetCount);
            double committedStrength = diplomacyMissions
                .Where(mission =>
                    _assessment
                        .GetKnownPlanet(mission.LocationInstanceID)
                        ?.GetParentOfType<PlanetSector>()
                        ?.InstanceID == _assessment.GetPlanetSystemId(planet)
                )
                .SelectMany(mission => mission.GetMainParticipants())
                .OfType<Officer>()
                .GroupBy(officer => officer.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .Sum(officer =>
                    Math.Max(0, officer.GetEffectiveRating(SkillRating.Diplomacy))
                    * GetDiplomacyTravelWeight(
                        officer.Movement == null
                            ? 0
                            : Math.Max(
                                0,
                                officer.Movement.TransitTicks - officer.Movement.TicksElapsed
                            )
                    )
                );
            if (commitments != null)
                committedStrength += commitments
                    .Where(pair =>
                        _assessment.GetPlanetSystemId(pair.Value)
                        == _assessment.GetPlanetSystemId(planet)
                    )
                    .Sum(pair =>
                        Math.Max(0, pair.Key.GetEffectiveRating(SkillRating.Diplomacy))
                        * GetDiplomacyTravelWeight(
                            pair.Key.GetParentOfType<Planet>()?.InstanceID == pair.Value.InstanceID
                                ? 0
                                : movementQueries.CalculateTransitTicks(
                                    pair.Key,
                                    pair.Key.GetParentOfType<Planet>(),
                                    pair.Value
                                )
                        )
                    );
            double strength = availableStrength.Sum() + committedStrength;
            double concentration =
                strength / (strength + Math.Max(1, utility.Concentration.SaturationValue));

            int planetCount =
                planet.GetParentOfType<PlanetSector>()?.GetChildren<Planet>().Count ?? 0;
            int ownershipThreshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            if (planetCount == 0 || ownershipThreshold <= 0)
                return 0;

            double supportReadiness = targets.Average(target =>
                Math.Min(
                    1,
                    (double)_assessment.GetFactionPopularSupport(target) / ownershipThreshold
                ) * _assessment.GetPlanetEconomicDevelopment(target)
            );
            double uncontestedShare =
                1 - (double)known.Count(_assessment.IsEnemyPlanet) / planetCount;
            return (double)targets.Count
                / planetCount
                * supportReadiness
                * concentration
                * uncontestedShare;
        }

        /// <summary>
        /// Reduces diplomatic influence gradually as its travel time increases.
        /// </summary>
        /// <param name="transitTicks">The remaining or proposed travel duration.</param>
        /// <returns>A travel weight from zero through one, without a maximum journey cutoff.</returns>
        private double GetDiplomacyTravelWeight(double transitTicks)
        {
            double scale = Math.Max(
                1,
                _game.Config.AI.MissionPlanning.Utility.Diplomacy.TravelTime.SaturationValue
            );
            return scale / (scale + Math.Max(0, transitTicks));
        }

        /// <summary>
        /// Finds resource retirements that fit the full industrial layout while funding one facility order.
        /// </summary>
        /// <param name="planet">The prospective industrial destination.</param>
        /// <param name="buildingType">The requested production category.</param>
        /// <param name="targetCount">The full hub target.</param>
        /// <param name="refresh">Whether live state must be reevaluated before execution.</param>
        /// <returns>The exact facilities to reclaim, or none if the layout and next facility cannot fit safely.</returns>
        internal IReadOnlyList<Building> GetResourceFacilitiesToReclaim(
            Planet planet,
            BuildingType buildingType,
            int targetCount,
            bool refresh = false
        )
        {
            if (
                !IsInfrastructureType(buildingType)
                || planet == null
                || !_assessment.IsOwnedPlanet(planet)
                || !planet.IsColonized
                || planet.IsDestroyed
                || planet.IsInUprising
                || BlockadeQueries.IsBlockadedFor(_game, planet, planet.GetOwnerInstanceID())
            )
                return Array.Empty<Building>();
            int needed = Math.Max(
                0,
                targetCount
                    - planet.GetTotalBuildingTypeCount(buildingType)
                    - GetConstructionSpace(
                        planet,
                        buildingType,
                        false,
                        plannedInfrastructureCount: targetCount
                    )
            );
            if (needed == 0)
                return Array.Empty<Building>();
            var key = (planet.InstanceID, buildingType, targetCount, needed);
            if (!refresh && _resourceReclamationCache.TryGetValue(key, out var cached))
                return cached;
            if (refresh)
            {
                _resourceEconomyCache.Clear();
                _resourceEconomyProjection = null;
            }
            if (
                _assessment.ProjectedMaintenanceHeadroom
                < _game.Config.AI.Selection.MaintenanceHeadroomReserve
            )
            {
                _resourceReclamationCache[key] = Array.Empty<Building>();
                return Array.Empty<Building>();
            }
            List<Building> candidates = planet
                .GetChildren<Building>()
                .Where(building =>
                    building.BuildingType is BuildingType.Mine or BuildingType.Refinery
                    && building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                    && building.IsEnabled
                    && building.IsAtAssignedContainer()
                )
                .OrderByDescending(building =>
                    building.BuildingType == BuildingType.Mine
                        ? _assessment.AvailableMinedResourceCapacity
                            - _assessment.AvailableMaterialCapacity
                        : _assessment.AvailableRefinementCapacity
                            - _assessment.AvailableMaterialCapacity
                )
                .ThenByDescending(building => building.ProcessRate)
                .ThenBy(building => building.InstanceID, StringComparer.Ordinal)
                .ToList();
            if (candidates.Count < needed)
            {
                _resourceReclamationCache[key] = Array.Empty<Building>();
                return Array.Empty<Building>();
            }
            List<Building> selected = new();
            var faction = _game.GetFactionByOwnerInstanceID(planet.GetOwnerInstanceID());
            int upcomingFacilities = Math.Min(
                1,
                Math.Max(0, targetCount - planet.GetTotalBuildingTypeCount(buildingType))
            );
            List<Building> templates = faction
                .GetUnlockedTechnologies(ManufacturingType.Building)
                .Select(technology => technology.GetReference())
                .OfType<Building>()
                .Where(building => building.BuildingType == buildingType)
                .ToList();
            if (templates.Count == 0)
            {
                _resourceReclamationCache[key] = Array.Empty<Building>();
                return Array.Empty<Building>();
            }
            int facilityMaintenance =
                upcomingFacilities * templates.Max(building => building.MaintenanceCost);
            int facilityMaterials =
                upcomingFacilities * templates.Max(building => building.ConstructionCost);
            foreach (Building candidate in candidates)
            {
                var excluded = selected.Append(candidate).ToList();
                if (!CanFundResourceReclamation(excluded, facilityMaintenance, facilityMaterials))
                    continue;
                selected.Add(candidate);
                if (selected.Count == needed)
                    break;
            }
            IReadOnlyList<Building> result =
                selected.Count == needed ? selected : Array.Empty<Building>();
            _resourceReclamationCache[key] = result;
            return result;
        }

        /// <summary>
        /// Checks the operating economy after an exact resource-retirement transaction.
        /// </summary>
        /// <param name="resources">The resource facilities removed by the accepted actions.</param>
        /// <param name="additionalMaintenance">Net upkeep added by the manufactured products.</param>
        /// <param name="additionalMaterials">Full material costs added by the manufactured products.</param>
        /// <returns>True when the transaction retains its upkeep reserve and material output.</returns>
        internal bool CanFundResourceReclamation(
            IReadOnlyList<Building> resources,
            long additionalMaintenance,
            long additionalMaterials
        )
        {
            if (resources == null || resources.Count == 0)
                return true;
            string owner = resources[0].GetOwnerInstanceID();
            if (resources.Any(resource => resource.GetOwnerInstanceID() != owner))
                return false;
            var faction = _game.GetFactionByOwnerInstanceID(owner);
            if (faction == null)
                return false;
            var after = GetOperatingEconomyAfterReclamation(owner, resources, includeOutput: false);
            if (
                (long)after.MaintenanceHeadroom - additionalMaintenance
                < _game.Config.AI.Selection.MaintenanceHeadroomReserve
            )
                return false;
            var output = GetOperatingEconomyAfterReclamation(
                owner,
                resources,
                includeOutput: true
            ).Output.Value;
            int horizon = Math.Max(
                0,
                _game.Config.AI.Selection.RefinedMaterialCommitmentHorizonTicks
            );
            double production = Math.Min(output.RawOutputPerTick, output.RefinedOutputPerTick);
            double materials =
                faction.RefinedMaterialStockpile
                + production * horizon
                - _assessment.NearTermRefinedMaterialCommitment
                - additionalMaterials;
            double materialReserve =
                _assessment.RefinedMaterialSupply
                * _game.Config.AI.Selection.RefinedMaterialEconomyWarningPercent
                / 100d;
            return output.RawOutputPerTick > 0
                && output.RefinedOutputPerTick > 0
                && materials >= materialReserve;
        }

        /// <summary>
        /// Measures maintenance capacity lost by a proposed resource retirement.
        /// </summary>
        /// <param name="resources">The resource facilities removed by one construction action.</param>
        /// <returns>The nonnegative maintenance-headroom cost.</returns>
        internal int GetResourceReclamationMaintenanceCost(IReadOnlyList<Building> resources)
        {
            if (resources == null || resources.Count == 0)
                return 0;
            string owner = resources[0].GetOwnerInstanceID();
            return Math.Max(
                0,
                GetOperatingEconomyAfterReclamation(
                    owner,
                    Array.Empty<Building>(),
                    includeOutput: false
                ).MaintenanceHeadroom
                    - GetOperatingEconomyAfterReclamation(
                        owner,
                        resources,
                        includeOutput: false
                    ).MaintenanceHeadroom
            );
        }

        /// <summary>
        /// Reuses one operating-economy snapshot for exact retirement alternatives this turn.
        /// </summary>
        /// <param name="owner">The faction whose resource facilities are being considered.</param>
        /// <param name="excluded">The facilities excluded from the measured economy.</param>
        /// <param name="includeOutput">Whether material output must be evaluated for this quote.</param>
        /// <returns>The exact maintenance headroom and output when requested or already evaluated.</returns>
        private (
            int MaintenanceHeadroom,
            (double RawOutputPerTick, double RefinedOutputPerTick)? Output
        ) GetOperatingEconomyAfterReclamation(
            string owner,
            IReadOnlyList<Building> excluded,
            bool includeOutput
        )
        {
            string key = string.Join(
                "|",
                excluded
                    .Select(building => building.InstanceID)
                    .Distinct()
                    .OrderBy(id => id, StringComparer.Ordinal)
            );
            if (
                !_resourceEconomyCache.TryGetValue(key, out var economy)
                || includeOutput && !economy.Output.HasValue
            )
            {
                _resourceEconomyProjection ??= new ResourceProductionQueries(
                    _game
                ).CaptureOperatingEconomy(_game.GetFactionByOwnerInstanceID(owner));
                if (includeOutput)
                {
                    var complete = _resourceEconomyProjection.GetOperatingEconomy(excluded);
                    economy = (
                        complete.MaintenanceHeadroom,
                        (complete.RawOutputPerTick, complete.RefinedOutputPerTick)
                    );
                }
                else
                    economy = (_resourceEconomyProjection.GetMaintenanceHeadroom(excluded), null);
                _resourceEconomyCache[key] = economy;
            }
            return economy;
        }

        /// <summary>
        /// Returns capacity for the largest affordable hub within the requested size.
        /// </summary>
        /// <param name="planet">The proposed hub destination.</param>
        /// <param name="buildingType">The production category being assigned.</param>
        /// <param name="targetCount">The maximum completed hub size.</param>
        /// <returns>Actual free capacity plus the exact eligible resource reclamation.</returns>
        internal int GetReclaimableInfrastructureSpace(
            Planet planet,
            BuildingType buildingType,
            int targetCount
        )
        {
            int currentCount = planet?.GetTotalBuildingTypeCount(buildingType) ?? 0;
            int maximumTarget = Math.Min(targetCount, planet?.EnergyCapacity ?? 0);
            for (int candidate = maximumTarget; candidate > currentCount; candidate--)
            {
                int space = GetConstructionSpace(
                    planet,
                    buildingType,
                    false,
                    plannedInfrastructureCount: candidate
                );
                if (space < candidate - currentCount)
                    space += GetResourceFacilitiesToReclaim(planet, buildingType, candidate).Count;
                if (space >= candidate - currentCount)
                    return Math.Max(0, space);
            }
            return Math.Max(
                0,
                GetConstructionSpace(
                    planet,
                    buildingType,
                    false,
                    plannedInfrastructureCount: targetCount
                )
            );
        }

        /// <summary>
        /// Returns the projected owned count for one production-infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The completed and committed facility count.</returns>
        public int GetInfrastructureCount(BuildingType buildingType)
        {
            return _infrastructureCounts.TryGetValue(buildingType, out int count) ? count : 0;
        }

        /// <summary>
        /// Returns the strategic target for one production-infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The faction-wide target count.</returns>
        public int GetInfrastructureTarget(BuildingType buildingType)
        {
            return _infrastructureTargets.TryGetValue(buildingType, out int target) ? target : 0;
        }

        /// <summary>
        /// Returns the remaining strategic deficit for one production-infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The nonnegative target shortfall.</returns>
        public int GetInfrastructureDeficit(BuildingType buildingType)
        {
            return _infrastructureDeficits.TryGetValue(buildingType, out int deficit) ? deficit : 0;
        }

        /// <summary>
        /// Returns the ordered per-planet hub targets for one production-infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The primary target followed by any secondary target.</returns>
        public IReadOnlyList<int> GetInfrastructureHubTargets(BuildingType buildingType)
        {
            GameConfig.AIInfrastructureConfig config = _game.Config.AI.Infrastructure;
            return buildingType switch
            {
                BuildingType.ConstructionFacility => new[]
                {
                    config.ConstructionFacilityPrimaryHubTargetCount,
                    config.ConstructionFacilitySecondaryHubTargetCount,
                },
                BuildingType.Shipyard => new[]
                {
                    config.ShipyardPrimaryHubTargetCount,
                    config.ShipyardSecondaryHubTargetCount,
                },
                BuildingType.TrainingFacility => new[] { config.TrainingFacilityHubTargetCount },
                _ => Array.Empty<int>(),
            };
        }

        /// <summary>
        /// Returns the remaining hub deficit for one sector and infrastructure category.
        /// </summary>
        /// <param name="planets">Eligible owned planets in the sector.</param>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The facilities still required on the sector's strongest hub planets.</returns>
        public int GetInfrastructureDeficit(IEnumerable<Planet> planets, BuildingType buildingType)
        {
            List<int> facilityCounts =
                planets
                    ?.Where(planet => planet != null)
                    .Select(planet => planet.GetTotalBuildingTypeCount(buildingType))
                    .OrderByDescending(count => count)
                    .ToList()
                ?? new List<int>();
            IReadOnlyList<int> hubTargets = GetInfrastructureHubTargets(buildingType);
            int hubCount = Math.Min(facilityCounts.Count, hubTargets.Count);
            int deficit = 0;
            for (int index = 0; index < hubCount; index++)
                deficit += Math.Max(0, hubTargets[index] - facilityCounts[index]);

            return deficit;
        }

        /// <summary>
        /// Returns owned planets that can host one infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The eligible owned planets.</returns>
        public IEnumerable<Planet> GetInfrastructurePlanets(BuildingType buildingType)
        {
            return _assessment.OwnedPlanets.Where(planet =>
                planet?.IsDestroyed == false
                && (
                    planet.IsColonized
                    || (
                        buildingType == BuildingType.ConstructionFacility
                        && planet.GetParentOfType<PlanetSector>()?.SectorType
                            == PlanetSectorType.OuterRim
                    )
                )
            );
        }

        /// <summary>
        /// Returns the normalized strategic deficit for one production-infrastructure category.
        /// </summary>
        /// <param name="buildingType">Infrastructure category to inspect.</param>
        /// <returns>The target shortfall from zero through one.</returns>
        public double GetInfrastructureDeficitRatio(BuildingType buildingType)
        {
            int target = GetInfrastructureTarget(buildingType);
            return target > 0 ? GetInfrastructureDeficit(buildingType) / (double)target : 0;
        }

        /// <summary>
        /// Values known neutral industrial capacity and missing hub sites in established or neutral sectors.
        /// </summary>
        /// <param name="planet">The neutral planet being considered for acquisition.</param>
        /// <returns>The greatest industrial benefit from zero through one.</returns>
        public double GetInfrastructureAcquisitionValue(Planet planet)
        {
            planet = _assessment.GetKnownPlanet(planet?.InstanceID);
            if (
                planet?.IsDestroyed != false
                || !planet.IsColonized
                || !_assessment.IsNeutralPlanet(planet)
                || _assessment.GetHostileFleets(planet).Any()
            )
                return 0;
            if (_infrastructureAcquisitionValues.TryGetValue(planet.InstanceID, out double value))
                return value;

            string systemId = _assessment.GetPlanetSystemId(planet);
            bool isNeutralSector = _assessment
                .GetKnownSystemPlanets(systemId)
                .All(_assessment.IsNeutralPlanet);
            foreach (BuildingType type in _infrastructureTargets.Keys)
            {
                List<Planet> owned = GetInfrastructurePlanets(type)
                    .Where(candidate => _assessment.GetPlanetSystemId(candidate) == systemId)
                    .ToList();
                int target = GetInfrastructureHubTargets(type).FirstOrDefault(count => count > 0);
                int deficit =
                    owned.Count == 0 && isNeutralSector
                        ? target
                        : GetInfrastructureDeficit(owned, type);
                if (target <= 0 || deficit <= 0)
                    continue;

                ManufacturingType productionType = type switch
                {
                    BuildingType.Shipyard => ManufacturingType.Ship,
                    BuildingType.TrainingFacility => ManufacturingType.Troop,
                    _ => ManufacturingType.Building,
                };
                double benefit = Math.Min(
                    1,
                    Math.Min(planet.GetProductionFacilityCount(productionType), deficit)
                        / (double)target
                );
                if (
                    !owned.Any(candidate => CanAllocateInfrastructureHub(candidate, type, target))
                    && GetConstructionSpace(
                        planet,
                        type,
                        false,
                        acquiring: true,
                        plannedInfrastructureCount: target
                    ) >= Math.Max(0, target - planet.GetTotalBuildingTypeCount(type))
                )
                    benefit = 1;
                value = Math.Max(value, benefit * Math.Min(1, deficit / (double)target));
            }
            _infrastructureAcquisitionValues[planet.InstanceID] = value;
            return value;
        }

        /// <summary>
        /// Returns the industrial target assigned to one planet for this turn.
        /// </summary>
        /// <param name="planet">The planned industrial destination.</param>
        /// <param name="buildingType">The production category.</param>
        /// <returns>The assigned target, or zero when this category has no allocation.</returns>
        public int GetAllocatedInfrastructureTarget(Planet planet, BuildingType buildingType)
        {
            return
                planet != null
                && _infrastructureTargetsByPlanetId.TryGetValue(planet.InstanceID, out var targets)
                && targets.TryGetValue(buildingType, out int target)
                ? target
                : 0;
        }

        /// <summary>
        /// Identifies planets with multiple committed or planned construction yards.
        /// </summary>
        /// <param name="planet">The current or planned construction site.</param>
        /// <returns>True when the site is intended to contain more than one construction yard.</returns>
        public bool IsConstructionHub(Planet planet)
        {
            return planet?.IsDestroyed == false
                && Math.Max(
                    planet.GetTotalBuildingTypeCount(BuildingType.ConstructionFacility),
                    GetAllocatedInfrastructureTarget(planet, BuildingType.ConstructionFacility)
                ) > 1;
        }

        /// <summary>
        /// Identifies the next sector investment from built, queued, and selected primary hub capacity.
        /// </summary>
        /// <param name="destination">A planet identifying the sector to develop.</param>
        /// <param name="selectedBuildings">Additional facilities reserved during this selection pass.</param>
        /// <param name="sectorCandidates">Eligible colonized planets in the destination's sector, if already indexed.</param>
        /// <returns>The next facility category and the fraction of the paired hubs already covered.</returns>
        internal (BuildingType NextType, double Completion) GetInfrastructureDevelopmentStep(
            Planet destination,
            IReadOnlyDictionary<string, Dictionary<BuildingType, int>> selectedBuildings,
            IReadOnlyList<Planet> sectorCandidates = null
        )
        {
            if (destination == null)
                return default;

            if (sectorCandidates == null)
            {
                string sectorId = _assessment.GetPlanetSystemId(destination);
                sectorCandidates = _assessment
                    .OwnedPlanets.Where(planet =>
                        _assessment.GetPlanetSystemId(planet) == sectorId
                        && !planet.IsDestroyed
                        && planet.IsColonized
                    )
                    .ToList();
            }
            var construction = GetPrimaryInfrastructureProgress(
                sectorCandidates,
                BuildingType.ConstructionFacility,
                selectedBuildings
            );
            var shipyards = GetPrimaryInfrastructureProgress(
                sectorCandidates,
                BuildingType.Shipyard,
                selectedBuildings
            );
            int hubCount = 0;
            double completion = 0;
            if (construction.Target > 0)
            {
                completion += Math.Min(1, construction.Committed / (double)construction.Target);
                hubCount++;
            }
            if (shipyards.Target > 0)
            {
                completion += Math.Min(1, shipyards.Committed / (double)shipyards.Target);
                hubCount++;
            }
            if (hubCount == 0)
                return default;

            BuildingType next =
                construction.Committed < construction.Target ? BuildingType.ConstructionFacility
                : shipyards.Committed < shipyards.Target ? BuildingType.Shipyard
                : BuildingType.None;
            return (next, completion / hubCount);
        }

        /// <summary>
        /// Measures the strongest feasible primary hub, including queued and selected facilities.
        /// </summary>
        /// <param name="candidates">Owned, colonized planets in one sector.</param>
        /// <param name="buildingType">The industrial category to measure.</param>
        /// <param name="selectedBuildings">Additional facilities reserved during this selection pass.</param>
        /// <returns>The committed count and achievable primary target.</returns>
        private (int Committed, int Target) GetPrimaryInfrastructureProgress(
            IReadOnlyList<Planet> candidates,
            BuildingType buildingType,
            IReadOnlyDictionary<string, Dictionary<BuildingType, int>> selectedBuildings
        )
        {
            int preferred = GetInfrastructureHubTargets(buildingType).FirstOrDefault();
            bool hasAllocation = candidates.Any(planet =>
                GetAllocatedInfrastructureTarget(planet, buildingType) > 0
            );
            (int Committed, int Target) best = default;
            foreach (Planet planet in candidates)
            {
                int target = GetAllocatedInfrastructureTarget(planet, buildingType);
                int committed = planet.GetTotalBuildingTypeCount(buildingType);
                if (
                    selectedBuildings != null
                    && selectedBuildings.TryGetValue(planet.InstanceID, out var selected)
                    && selected.TryGetValue(buildingType, out int count)
                )
                    committed += count;
                if (preferred > 0 && committed >= preferred)
                    return (committed, preferred);
                if (hasAllocation && target <= 0)
                    continue;
                if (target <= 0)
                    target = GetAchievableInfrastructureHubTarget(planet, buildingType, preferred);
                if (target > best.Target || target == best.Target && committed > best.Committed)
                    best = (committed, target);
            }
            return best;
        }

        /// <summary>
        /// Returns the preferred facility count capped by the space available for its layout.
        /// </summary>
        /// <param name="planet">The proposed hub destination.</param>
        /// <param name="buildingType">The production category being assigned.</param>
        /// <param name="preferredCount">The preferred completed facility count.</param>
        /// <returns>The achievable count, including facilities already committed to the planet.</returns>
        public int GetAchievableInfrastructureHubTarget(
            Planet planet,
            BuildingType buildingType,
            int preferredCount
        )
        {
            int committed = planet?.GetTotalBuildingTypeCount(buildingType) ?? 0;
            int target = Math.Min(
                Math.Max(0, preferredCount),
                committed
                    + Math.Max(
                        0,
                        GetConstructionSpace(
                            planet,
                            buildingType,
                            false,
                            plannedInfrastructureCount: preferredCount
                        )
                    )
            );
            if (
                buildingType == BuildingType.ConstructionFacility
                && target <= 1
                && preferredCount > 0
            )
                target = Math.Min(
                    preferredCount,
                    committed
                        + Math.Max(
                            0,
                            GetConstructionSpace(
                                planet,
                                buildingType,
                                false,
                                plannedInfrastructureCount: 1
                            )
                        )
                );
            return target;
        }

        /// <summary>
        /// Checks whether an industrial hub and its required defenses fit together.
        /// </summary>
        /// <param name="planet">The proposed hub destination.</param>
        /// <param name="buildingType">The production category being assigned.</param>
        /// <param name="targetCount">The finished industrial target.</param>
        /// <returns>True when the whole allocation fits without removing completed buildings.</returns>
        public bool CanAllocateInfrastructureHub(
            Planet planet,
            BuildingType buildingType,
            int targetCount
        )
        {
            return IsInfrastructureType(buildingType)
                && targetCount > 0
                && planet?.IsDestroyed == false
                && _assessment.IsOwnedPlanet(planet)
                && GetConstructionSpace(
                    planet,
                    buildingType,
                    false,
                    plannedInfrastructureCount: targetCount
                ) >= Math.Max(0, targetCount - planet.GetTotalBuildingTypeCount(buildingType));
        }

        /// <summary>
        /// Allocates the finished industrial target while retaining its defense space.
        /// </summary>
        /// <param name="planet">The chosen hub destination.</param>
        /// <param name="buildingType">The production category being assigned.</param>
        /// <param name="targetCount">The finished industrial target.</param>
        /// <param name="reclaimResources">Whether surplus resources may be reserved for retirement.</param>
        /// <returns>True when the allocation fits and has been recorded.</returns>
        public bool TryAllocateInfrastructureHub(
            Planet planet,
            BuildingType buildingType,
            int targetCount,
            bool reclaimResources = false
        )
        {
            IReadOnlyList<Building> resources = Array.Empty<Building>();
            if (
                !CanAllocateInfrastructureHub(planet, buildingType, targetCount) && reclaimResources
            )
                resources = GetResourceFacilitiesToReclaim(planet, buildingType, targetCount);
            if (
                !CanAllocateInfrastructureHub(planet, buildingType, targetCount)
                && resources.Count == 0
            )
                return false;
            if (!_infrastructureTargetsByPlanetId.TryGetValue(planet.InstanceID, out var targets))
            {
                targets = new Dictionary<BuildingType, int>();
                _infrastructureTargetsByPlanetId.Add(planet.InstanceID, targets);
            }
            targets[buildingType] = targetCount;
            if (resources.Count > 0)
            {
                _resourceReclamationByPlanetId[planet.InstanceID] = resources;
                _resourceReclamationCache.Clear();
            }
            return true;
        }

        /// <summary>
        /// Returns space usable by a building without consuming the rest of the planned layout.
        /// </summary>
        /// <param name="planet">The construction destination.</param>
        /// <param name="buildingType">The building category being placed.</param>
        /// <param name="isEmergencyDefense">Whether an immediate defense may precede unfinished industry.</param>
        /// <param name="selectedBuildings">Building counts already accepted for this destination during selection.</param>
        /// <returns>The uncommitted space available to this building category.</returns>
        public int GetAvailableConstructionSpace(
            Planet planet,
            BuildingType buildingType,
            bool isEmergencyDefense = false,
            IReadOnlyDictionary<BuildingType, int> selectedBuildings = null
        )
        {
            int reclaimed =
                IsInfrastructureType(buildingType)
                && GetAllocatedInfrastructureTarget(planet, buildingType) > 0
                && _resourceReclamationByPlanetId.TryGetValue(planet.InstanceID, out var resources)
                    ? planet.GetChildren<Building>().Count(resources.Contains)
                    : 0;
            return Math.Max(
                0,
                GetConstructionSpace(planet, buildingType, isEmergencyDefense, selectedBuildings)
                    + reclaimed
            );
        }

        /// <summary>
        /// Returns the preferred ground reserve against garrison losses.
        /// </summary>
        /// <param name="planet">The owned planet.</param>
        /// <returns>The stability requirement with a reserve against garrison losses.</returns>
        public int GetPlanetaryGarrisonReserve(Planet planet)
        {
            if (!_assessment.IsOwnedPlanet(planet))
                return 0;

            int stabilityTarget = UprisingQueries.CalculateGarrisonRequirement(
                planet,
                _game.GetFactionByOwnerInstanceID(planet.GetOwnerInstanceID()),
                _game.Config.AI.Garrison
            );
            int reserve = stabilityTarget > 0 ? stabilityTarget + 1 : 0;
            if (_assessment.HasEnemyControlSupport(planet))
                reserve = Math.Max(reserve, 2);
            return planet.IsColonized ? reserve : Math.Max(1, reserve);
        }

        /// <summary>
        /// Returns the preferred garrison size for planetary troop production.
        /// </summary>
        /// <param name="planet">The owned planet.</param>
        /// <returns>The production target, including the ground reserve and capture allocation.</returns>
        public int GetPlanetaryGarrisonTarget(Planet planet)
        {
            if (!_assessment.IsOwnedPlanet(planet))
                return 0;

            int captureFloor = _game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount;
            if (!planet.IsHeadquarters && !_assessment.IsPlanetThreatened(planet))
                captureFloor = IntegerMath.ScaleByPercent(
                    captureFloor,
                    _game.Config.AI.Garrison.InteriorCaptureFloorPercent
                );
            return Math.Max(GetPlanetaryGarrisonReserve(planet), captureFloor);
        }

        /// <summary>
        /// Returns the planetary fighter reserve for current industry and known threats.
        /// </summary>
        /// <param name="planet">The owned planet being protected.</param>
        /// <returns>The desired squadron count.</returns>
        public int GetPlanetaryStarfighterTarget(Planet planet)
        {
            GameConfig.AINonCapitalSummaryConfig config = _game.Config.AI.NonCapitalSummary;
            bool hasShipProduction =
                _assessment.GetPlanetProductionFacilityCount(planet, ManufacturingType.Ship) > 0;
            int baseline =
                planet.IsHeadquarters ? config.StarfighterRequirementHeadquarters
                : hasShipProduction ? config.StarfighterRequirementInfrastructure
                : config.StarfighterRequirementDefault;
            if (
                !planet.IsHeadquarters
                && hasShipProduction
                && !_assessment.IsPlanetThreatened(planet)
            )
                baseline = IntegerMath.ScaleByPercent(
                    baseline,
                    config.UnthreatenedInfrastructureStarfighterBaselinePercent
                );
            int shieldLimit = _game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit;
            if (
                shieldLimit > 0
                && _assessment
                    .GetPlanetBuildings(planet)
                    .Count(building =>
                        building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                        && building.IsPlanetaryShieldGenerator()
                        && building.IsAtAssignedContainer()
                    ) >= shieldLimit
            )
                return 0;
            if (
                !planet.IsHeadquarters
                && !_assessment.IsPlanetThreatened(planet)
                && !hasShipProduction
            )
                baseline = IntegerMath.ScaleByPercent(
                    baseline,
                    config.InteriorStarfighterBaselinePercent
                );
            var faction = _game.GetFactionByOwnerInstanceID(planet.GetOwnerInstanceID());
            int strength = faction
                .GetUnlockedTechnologies(ManufacturingType.Ship)
                .Select(technology => technology.GetReference())
                .OfType<Starfighter>()
                .Where(fighter => IManufacturable.CanBeManufacturedBy(fighter, faction.InstanceID))
                .Select(fighter => fighter.GetWeaponStrength())
                .DefaultIfEmpty()
                .Max();
            return baseline
                + (
                    strength > 0
                        ? IntegerMath.DivideRoundedUp(GetPlanetDefenseStrength(planet), strength)
                        : 0
                );
        }

        /// <summary>
        /// Returns the shield target for a planet's current or planned strategic role.
        /// </summary>
        /// <param name="planet">The owned planet.</param>
        /// <param name="plannedInfrastructure">Whether the proposed layout adds production infrastructure.</param>
        /// <returns>The required shield-generator count.</returns>
        public int GetPlanetaryShieldTarget(Planet planet, bool plannedInfrastructure = false)
        {
            if (
                _game?.Config == null
                || planet?.IsDestroyed != false
                || !_assessment.IsOwnedPlanet(planet)
            )
                return 0;
            int limit = _game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit;
            if (
                _assessment.IsPriorityDefensePlanet(planet)
                || _assessment.IsPlanetThreatened(planet)
                || _assessment.GetHostileFleets(planet).Any()
                || GetDefenseCommitment(planet).HoldAllLocalFleets
                    && _assessment
                        .GetFriendlyFleets(planet)
                        .Any(fleet =>
                            fleet.RoleType == FleetRoleType.Battle
                            && fleet.Movement == null
                            && !fleet.IsInCombat
                            && fleet.HasOperationalCapitalShips()
                        )
            )
                return limit;
            bool hasInfrastructure =
                plannedInfrastructure
                || IsConstructionHub(planet)
                || GetAllocatedInfrastructureTarget(planet, BuildingType.Shipyard) > 0
                || GetAllocatedInfrastructureTarget(planet, BuildingType.TrainingFacility) > 0
                || planet
                    .GetAllBuildings()
                    .Any(building =>
                        building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                        && building.BuildingType
                            is BuildingType.Shipyard
                                or BuildingType.TrainingFacility
                    );
            int industrialTarget = hasInfrastructure
                ? Math.Clamp(_game.Config.AI.Infrastructure.IndustrialShieldTargetCount, 0, limit)
                : 0;
            if (
                _assessment.GetFactionPopularSupport(planet)
                    < _game.Config.AI.Garrison.SupportThreshold
                || _assessment.GetDefensiveSupportRisk(planet) > 0
            )
                return Math.Max(industrialTarget, Math.Min(1, limit));
            return industrialTarget;
        }

        /// <summary>
        /// Returns the battery target for a planet's strategic exposure.
        /// </summary>
        /// <param name="planet">The owned planet.</param>
        /// <returns>The configured battery target when the planet requires protection, otherwise zero.</returns>
        public int GetPlanetaryWeaponTarget(Planet planet)
        {
            return
                _game?.Config != null
                && planet?.IsDestroyed == false
                && _assessment.IsOwnedPlanet(planet)
                && (
                    _assessment.IsPriorityDefensePlanet(planet)
                    || _assessment.IsPlanetThreatened(planet)
                    || _assessment.GetHostileFleets(planet).Any()
                )
                ? _game.Config.AI.Infrastructure.PlanetaryWeaponTargetCount
                : 0;
        }

        /// <summary>
        /// Calculates remaining space after the other industrial and defensive commitments.
        /// </summary>
        /// <param name="planet">The construction destination.</param>
        /// <param name="buildingType">The building category being placed.</param>
        /// <param name="isEmergencyDefense">Whether an immediate defense takes priority over unfinished industry.</param>
        /// <param name="selectedBuildings">Building counts already accepted for this destination.</param>
        /// <param name="acquiring">Whether to evaluate a neutral planet's industrial layout after acquisition.</param>
        /// <param name="plannedInfrastructureCount">The prospective completed facility target, or zero when adding one facility.</param>
        /// <returns>The signed remaining space before clamping an overcommitted layout.</returns>
        private int GetConstructionSpace(
            Planet planet,
            BuildingType buildingType,
            bool isEmergencyDefense,
            IReadOnlyDictionary<BuildingType, int> selectedBuildings = null,
            bool acquiring = false,
            int plannedInfrastructureCount = 0
        )
        {
            if (
                _game?.Config == null
                || planet?.IsDestroyed != false
                || !(
                    _assessment.IsOwnedPlanet(planet)
                    || acquiring && _assessment.IsNeutralPlanet(planet)
                )
            )
                return 0;
            int available = _assessment.GetAvailableBuildingSpace(planet);
            available -= selectedBuildings?.Values.Sum() ?? 0;
            if (
                !isEmergencyDefense
                && _infrastructureTargetsByPlanetId.TryGetValue(planet.InstanceID, out var targets)
            )
                foreach (var target in targets)
                    if (target.Key != buildingType)
                        available -= Math.Max(
                            0,
                            target.Value
                                - planet.GetTotalBuildingTypeCount(target.Key)
                                - GetSelectedBuildingCount(selectedBuildings, target.Key)
                        );

            bool protectsLayout =
                IsInfrastructureType(buildingType)
                || _infrastructureTargetsByPlanetId.ContainsKey(planet.InstanceID)
                || planet
                    .GetAllBuildings()
                    .Any(building =>
                        building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                        && IsInfrastructureType(building.BuildingType)
                    )
                || _assessment.IsPriorityDefensePlanet(planet)
                || _assessment.IsPlanetThreatened(planet)
                || _assessment.GetHostileFleets(planet).Any();
            bool protectsPlannedInfrastructure =
                buildingType is BuildingType.Shipyard or BuildingType.TrainingFacility
                || buildingType == BuildingType.ConstructionFacility
                    && (
                        plannedInfrastructureCount > 0
                            ? plannedInfrastructureCount
                            : planet.GetTotalBuildingTypeCount(buildingType) + 1
                    ) > 1;
            int shieldDeficit = protectsLayout
                ? Math.Max(
                    0,
                    (
                        acquiring
                            ? protectsPlannedInfrastructure || IsConstructionHub(planet)
                                ? Math.Clamp(
                                    _game.Config.AI.Infrastructure.IndustrialShieldTargetCount,
                                    0,
                                    _game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit
                                )
                                : 0
                            : GetPlanetaryShieldTarget(planet, protectsPlannedInfrastructure)
                    )
                        - CountCommittedDefense(planet, true)
                        - GetSelectedBuildingCount(selectedBuildings, BuildingType.Defense)
                )
                : 0;
            int weaponDeficit = protectsLayout
                ? Math.Max(
                    0,
                    GetPlanetaryWeaponTarget(planet)
                        - CountCommittedDefense(planet, false)
                        - GetSelectedBuildingCount(selectedBuildings, BuildingType.Weapon)
                )
                : 0;
            if (buildingType != BuildingType.Defense)
                available -= shieldDeficit;
            if (
                buildingType is not BuildingType.Defense and not BuildingType.Weapon
                && !IsInfrastructureType(buildingType)
            )
                available -= weaponDeficit;
            return available;
        }

        /// <summary>
        /// Counts defenses whose occupied space cannot be reclaimed by another order.
        /// </summary>
        /// <param name="planet">The defense destination.</param>
        /// <param name="shield">Whether to count shield generators instead of batteries.</param>
        /// <returns>The completed and protected queued defense count.</returns>
        private int CountCommittedDefense(Planet planet, bool shield)
        {
            return planet
                .GetAllBuildings()
                .Count(building =>
                {
                    if (
                        building.GetOwnerInstanceID() != planet.GetOwnerInstanceID()
                        || (
                            shield
                                ? !building.IsPlanetaryShieldGenerator()
                                : building.BuildingType != BuildingType.Weapon
                        )
                    )
                        return false;
                    if (
                        !building.IsDefenseFacility()
                        || string.IsNullOrEmpty(building.ProducerPlanetID)
                    )
                        return true;
                    Planet producer = _assessment.GetOwnedPlanet(building.ProducerPlanetID);
                    return !ReferenceEquals(
                        building,
                        _assessment.GetReplaceableManufacturingOrder(
                            producer,
                            ManufacturingType.Building
                        )
                    );
                });
        }

        /// <summary>
        /// Returns the accepted count for one building category.
        /// </summary>
        /// <param name="selectedBuildings">Accepted destination building counts.</param>
        /// <param name="buildingType">The building category.</param>
        /// <returns>The accepted count, or zero when none have been selected.</returns>
        private static int GetSelectedBuildingCount(
            IReadOnlyDictionary<BuildingType, int> selectedBuildings,
            BuildingType buildingType
        )
        {
            return
                selectedBuildings != null
                && selectedBuildings.TryGetValue(buildingType, out int count)
                ? count
                : 0;
        }

        /// <summary>
        /// Identifies the industrial categories that require planned defense space.
        /// </summary>
        /// <param name="buildingType">The building category.</param>
        /// <returns>True for construction, shipbuilding, and troop-training infrastructure.</returns>
        private static bool IsInfrastructureType(BuildingType buildingType)
        {
            return buildingType
                is BuildingType.ConstructionFacility
                    or BuildingType.Shipyard
                    or BuildingType.TrainingFacility;
        }

        /// <summary>
        /// Returns the fleet strength allocated to defend a planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The required defense strength.</returns>
        public int GetDefenseStrength(Planet planet)
        {
            return _assessment.IsPriorityDefensePlanet(planet)
                ? GetHeadquartersDefenseStrength(planet)
                : GetPlanetDefenseStrength(planet);
        }

        /// <summary>
        /// Returns the fleet strength allocated to defend a headquarters planet.
        /// </summary>
        /// <param name="planet">Headquarters planet to inspect.</param>
        /// <returns>The required defense strength.</returns>
        public int GetHeadquartersDefenseStrength(Planet planet)
        {
            if (!_assessment.IsPriorityDefensePlanet(planet) || _game?.Config == null)
                return 0;

            var config = _game.Config.AI.FleetDeployment;
            int hostileFleetRequirement = IntegerMath.ScaleByPercent(
                _assessment.GetStrongestKnownHostileFleetStrength(),
                config.HeadquartersDefensePercentOfStrongestHostileFleet > 0
                    ? config.HeadquartersDefensePercentOfStrongestHostileFleet
                    : config.AttackStrengthPercentOfStrongestHostileFleet
            );
            int affordableDefense = IntegerMath.ScaleByPercent(
                _assessment.GetTotalFleetCombatStrength(),
                config.HeadquartersDefenseCombatPercent
            );
            int defenseTarget = Math.Min(
                hostileFleetRequirement,
                Math.Max(config.MinimumDefenseStrength, affordableDefense)
            );
            return Math.Max(config.MinimumDefenseStrength, defenseTarget);
        }

        /// <summary>
        /// Returns the fleet strength allocated to defend an ordinary planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The required defense strength.</returns>
        public int GetPlanetDefenseStrength(Planet planet)
        {
            if (!_assessment.IsOwnedPlanet(planet) || _game?.Config == null)
                return 0;

            int hostileStrength = _assessment.GetPlanetDefenseThreatStrength(planet);
            return hostileStrength > 0
                ? IntegerMath.ScaleByPercent(
                    hostileStrength,
                    _game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet
                )
                : 0;
        }

        /// <summary>
        /// Returns whether a fleet satisfies a planet's defense allocation.
        /// </summary>
        /// <param name="fleet">Candidate defense fleet.</param>
        /// <param name="planet">Planet to defend.</param>
        /// <param name="departingStrength">The ready combat value when ships must stay behind.</param>
        /// <returns>True when the fleet is sufficient.</returns>
        public bool CanDefend(Fleet fleet, Planet planet, int? departingStrength = null)
        {
            int required = GetDefenseStrength(planet);
            return required > 0
                && (departingStrength.HasValue || fleet?.HasOperationalCapitalShips() == true)
                && (departingStrength ?? _assessment.GetReadyFleetCombatValue(fleet)) >= required;
        }

        /// <summary>
        /// Returns whether an assigned attack can occupy its now-neutral destination.
        /// </summary>
        /// <param name="fleet">The stationary fleet carrying occupation troops.</param>
        /// <param name="planet">The existing attack destination.</param>
        /// <returns>True only for an existing local attack with ready troops at a neutral colony.</returns>
        public bool CanCompleteOccupation(Fleet fleet, Planet planet)
        {
            return planet?.IsDestroyed == false
                && planet.IsColonized
                && string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                && fleet?.RoleType == FleetRoleType.Battle
                && _assessment.OwnedFleets.Contains(fleet)
                && fleet.Order?.OrderType == FleetOrderType.Attack
                && fleet.Order.TargetPlanetId == planet.InstanceID
                && fleet.Order.Status != FleetOrderStatus.Returning
                && fleet.GetParentOfType<Planet>()?.InstanceID == planet.InstanceID
                && fleet.Movement == null
                && !fleet.IsInCombat
                && PlanetaryAssaultResolver.HasReadyAttackers(new[] { fleet });
        }

        /// <summary>
        /// Returns whether a stationary fleet can receive additional units at its current
        /// location without feeding an opposing fleet at an owned planet.
        /// </summary>
        /// <param name="fleet">Fleet that would receive the reinforcements.</param>
        /// <returns>
        /// True when the fleet is stationary and its owned planet has no opposing stationary
        /// fleet.
        /// </returns>
        public bool CanReinforce(Fleet fleet)
        {
            if (fleet == null || fleet.Movement != null || fleet.IsInCombat)
                return false;

            Planet currentPlanet = _assessment.GetFleetPlanet(fleet);
            if (currentPlanet == null)
                return false;

            return !_assessment.IsOwnedPlanet(currentPlanet)
                || _assessment.GetStrongestHostileFleetStrength(currentPlanet) <= 0;
        }

        /// <summary>
        /// Returns whether a completed hull can transfer from an idle or locally defending
        /// fleet for a transfer that preserves its defense and the receiving fleet's onward route.
        /// </summary>
        /// <param name="fleet">The potential donor fleet.</param>
        /// <param name="capitalShip">The hull to release, including its carried units.</param>
        /// <param name="committedTransfers">Other hulls already selected to leave the planet this turn.</param>
        /// <param name="destinationFleet">The receiving fleet, when evaluating a transfer.</param>
        /// <returns>True when the remaining ready force can retain its assignment.</returns>
        public bool CanReleaseCapitalShip(
            Fleet fleet,
            CapitalShip capitalShip,
            IReadOnlyCollection<CapitalShip> committedTransfers = null,
            Fleet destinationFleet = null
        )
        {
            if (
                fleet == null
                || capitalShip == null
                || fleet.RoleType == FleetRoleType.Colonization
                || fleet.Movement != null
                || fleet.IsInCombat
                || capitalShip.GetParent() != fleet
                || capitalShip.GetOwnerInstanceID() != fleet.GetOwnerInstanceID()
                || !capitalShip.IsAtAssignedContainer()
                || committedTransfers?.Contains(capitalShip) == true
            )
                return false;

            Planet planet = fleet.GetParentOfType<Planet>();
            Planet receivingPlanet = destinationFleet?.GetParentOfType<Planet>();
            string targetPlanetId = destinationFleet?.Order?.TargetPlanetId;
            if (
                destinationFleet != null
                && (
                    receivingPlanet?.InstanceID != planet?.InstanceID
                    || !string.IsNullOrEmpty(targetPlanetId)
                        && targetPlanetId != receivingPlanet?.InstanceID
                )
                && !MovementQueries.CanTravelBetweenPlanets(capitalShip)
            )
                return false;
            if (
                !_assessment.IsOwnedPlanet(planet)
                || fleet.GetOwnerInstanceID() != planet.GetOwnerInstanceID()
                || fleet.Order != null
                    && (
                        fleet.Order.OrderType != FleetOrderType.Defend
                        || fleet.Order.TargetPlanetId != planet.InstanceID
                    )
            )
                return false;

            if (
                destinationFleet != null
                && destinationFleet != fleet
                && destinationFleet.RoleType == FleetRoleType.Battle
                && destinationFleet.GetOwnerInstanceID() == fleet.GetOwnerInstanceID()
                && receivingPlanet == planet
                && destinationFleet.Movement == null
                && !destinationFleet.IsInCombat
                && destinationFleet.Order?.OrderType == FleetOrderType.Defend
                && destinationFleet.Order.TargetPlanetId == planet.InstanceID
            )
                return true;

            if (GetDefenseCommitment(planet).HoldAllLocalFleets)
                return false;

            if (capitalShip.HasRole(CapitalShipRole.Transport))
                return true;

            int requiredDefense = GetDefenseStrength(planet);
            if (fleet.Order == null && requiredDefense <= 0)
                return true;

            List<CapitalShip> remaining = fleet
                .GetOperationalCapitalShips()
                .Where(ship =>
                    ship != capitalShip
                    && ship.IsAtAssignedContainer()
                    && committedTransfers?.Contains(ship) != true
                )
                .ToList();
            if (
                remaining.Count == 0
                || !remaining.Any(_assessment.IsArmedEscort)
                || capitalShip.HasGravityWell && !remaining.Any(ship => ship.HasGravityWell)
            )
                return false;

            int remainingCombat = remaining.Sum(_assessment.GetReadyCapitalShipCombatValue);
            if (fleet.Order?.OrderType == FleetOrderType.Defend)
                return remainingCombat >= requiredDefense;

            int otherLocalDefense = _assessment
                .GetFriendlyFleets(planet)
                .Where(candidate =>
                    candidate != fleet
                    && candidate.Movement == null
                    && !candidate.IsInCombat
                    && candidate.RoleType != FleetRoleType.Colonization
                    && candidate.Order?.OrderType == FleetOrderType.Defend
                    && candidate.Order.TargetPlanetId == planet.InstanceID
                )
                .Select(candidate =>
                    candidate
                        .GetOperationalCapitalShips()
                        .Where(ship => committedTransfers?.Contains(ship) != true)
                        .Sum(_assessment.GetReadyCapitalShipCombatValue)
                )
                .DefaultIfEmpty()
                .Max();
            return Math.Max(remainingCombat, otherLocalDefense) >= requiredDefense;
        }

        /// <summary>
        /// Builds the allocations shared by one faction AI turn.
        /// </summary>
        /// <param name="game">The game whose strategy is being planned.</param>
        /// <param name="assessment">The cached faction assessment.</param>
        public AIStrategicPlan(GameRoot game, AIAssessment assessment)
        {
            _game = game;
            _assessment = assessment;
            if (_game?.Config == null)
                return;

            (ExpectedDiplomacyMaintenanceGain, ExpectedDiplomacyRefinedMaterialGain) =
                CalculateExpectedDiplomacyEconomy();
            var config = _game.Config.AI.FleetDeployment;
            int operationalPlanetCount = _assessment.OwnedPlanets.Count(planet =>
                planet.IsColonized && !planet.IsDestroyed
            );
            _targetBattleFleetCount = Math.Max(
                config.MinimumBattleFleetCount,
                IntegerMath.DivideRoundedUp(operationalPlanetCount, config.PlanetsPerBattleFleet)
            );
            int minimumMobileCombatStrength =
                config.MinimumMobileCombatStrength > 0
                    ? config.MinimumMobileCombatStrength
                    : config.MinimumBattleFleetCount * config.MinimumAttackStrength;
            int mobileCombatStrengthPerPlanet =
                config.MobileCombatStrengthPerPlanet > 0
                    ? config.MobileCombatStrengthPerPlanet
                    : IntegerMath.DivideRoundedUp(
                        config.MinimumAttackStrength,
                        config.PlanetsPerBattleFleet
                    );
            _targetMobileCombatStrength = Math.Max(
                _targetBattleFleetCount * config.MinimumAttackStrength,
                Math.Max(
                    minimumMobileCombatStrength,
                    operationalPlanetCount * mobileCombatStrengthPerPlanet
                )
            );
            BuildInfrastructurePlan();
        }

        /// <summary>
        /// Builds cached production-infrastructure counts and targets for this turn.
        /// </summary>
        private void BuildInfrastructurePlan()
        {
            BuildingType[] types =
            {
                BuildingType.ConstructionFacility,
                BuildingType.Shipyard,
                BuildingType.TrainingFacility,
            };
            foreach (BuildingType type in types)
            {
                _infrastructureCounts[type] = 0;
                _infrastructureTargets[type] = 0;
                _infrastructureDeficits[type] = 0;
            }

            foreach (Planet planet in _assessment.OwnedPlanets)
            {
                foreach (Building building in _assessment.GetPlanetBuildings(planet))
                {
                    BuildingType type = building.GetBuildingType();
                    if (
                        building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                        && _infrastructureCounts.ContainsKey(type)
                    )
                        _infrastructureCounts[type]++;
                }
            }

            foreach (BuildingType type in types)
            {
                foreach (
                    IGrouping<string, Planet> sector in GetInfrastructurePlanets(type)
                        .GroupBy(planet =>
                            planet.GetParentOfType<PlanetSector>()?.InstanceID ?? string.Empty
                        )
                )
                {
                    IReadOnlyList<int> hubTargets = GetInfrastructureHubTargets(type);
                    int hubCount = Math.Min(sector.Count(), hubTargets.Count);
                    _infrastructureTargets[type] += hubTargets.Take(hubCount).Sum();
                    _infrastructureDeficits[type] += GetInfrastructureDeficit(sector, type);
                }
            }
        }

        /// <summary>
        /// Returns whether the fleet can travel without violating this turn's defense allocation.
        /// Fleets in hostile territory are never trapped by friendly-defense commitments.
        /// </summary>
        /// <param name="fleet">The fleet.</param>
        /// <returns>True when the fleet depart condition is met; otherwise false.</returns>
        public bool CanFleetDepart(Fleet fleet) =>
            (
                fleet == null
                || MovementQueries.CanFleetTravel(fleet, requireWorkingHyperdrive: false)
            ) && CanLeaveLocalDefense(fleet);

        /// <summary>
        /// Checks departure eligibility for orders that can detach damaged ships before moving.
        /// </summary>
        /// <param name="fleet">The owned fleet being assigned or advanced.</param>
        /// <param name="context">The current turn's cached departure projections.</param>
        /// <returns>True when the assessed mobile force may leave under this turn's defense allocation.</returns>
        internal bool CanPrepareFleetDeparture(Fleet fleet, AITurnContext context) =>
            _assessment.CanPlanFleetDeparture(fleet) && CanLeaveLocalDefense(fleet, context);

        /// <summary>
        /// Revalidates defenses changed by maintenance recovery before a remote fleet move.
        /// </summary>
        /// <param name="context">The current faction turn.</param>
        /// <param name="fleet">The departing fleet.</param>
        /// <param name="destination">Its destination planet.</param>
        /// <returns>True when the departure preserves the local defense requirement.</returns>
        internal bool CanLeaveRetirementDefense(
            AITurnContext context,
            Fleet fleet,
            Planet destination
        )
        {
            if (context.SelectionState?.HasOrbitalRetirements != true)
                return true;

            Planet origin = fleet.GetParentOfType<Planet>();
            if (
                origin?.InstanceID == destination?.InstanceID
                || !context.SelectionState.HasOrbitalRetirement(origin)
            )
                return true;

            int remaining = _assessment.GetLiveOrbitalDefenseStrength(origin, fleet);
            int required = GetDefenseStrength(origin);
            return remaining >= required
                || (context.GetSplitDeparture(fleet, refresh: true)?.GetRemainingCombatValue() ?? 0)
                    >= required - remaining;
        }

        /// <summary>
        /// Checks whether committing the fleet would violate the origin's defense allocation.
        /// </summary>
        /// <param name="fleet">The fleet being considered for departure.</param>
        /// <param name="context">The turn context when this order can split the fleet.</param>
        /// <returns>True when the remaining defense meets the commitment.</returns>
        public bool CanLeaveLocalDefense(Fleet fleet, AITurnContext context = null)
        {
            Planet planet = _assessment?.GetFleetPlanet(fleet);
            if (!_assessment.IsOwnedPlanet(planet))
                return true;

            AIPlanetDefenseCommitment commitment = GetDefenseCommitment(planet);
            if (commitment.HoldAllLocalFleets)
                return false;

            if (commitment.RequiredStrength <= 0)
                return true;

            int remainingStrength = _assessment
                .GetFriendlyFleets(planet)
                .Where(candidate => candidate != fleet && candidate.Movement == null)
                .Sum(_assessment.GetFleetCombatValue);
            if (remainingStrength >= commitment.RequiredStrength)
                return true;

            AIFleetDeparture departure = context?.GetSplitDeparture(fleet);
            return departure != null
                && departure.GetRemainingCombatValue()
                    >= commitment.RequiredStrength - remainingStrength;
        }

        /// <summary>
        /// Returns the cached defense allocation for an owned planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The planet's defense commitment.</returns>
        private AIPlanetDefenseCommitment GetDefenseCommitment(Planet planet)
        {
            if (planet == null)
                return AIPlanetDefenseCommitment.None;

            if (_defenseByPlanetId.TryGetValue(planet.InstanceID, out var commitment))
                return commitment;

            bool holdAllLocalFleets =
                _game?.Config != null
                && _assessment.GetFactionPopularSupport(planet)
                    < _game.Config.AI.Garrison.SupportThreshold
                && !_assessment.HasFullShields(planet)
                && _assessment.GetDefensiveSupportRisk(planet) > 1
                && (
                    planet.IsInUprising
                    || _assessment.GetActiveGarrisonCount(planet, planet.GetOwnerInstanceID())
                        < UprisingQueries.CalculateGarrisonRequirement(
                            planet,
                            _game.GetFactionByOwnerInstanceID(planet.GetOwnerInstanceID()),
                            _game.Config.AI.Garrison
                        )
                );
            int requiredStrength = GetHeadquartersDefenseStrength(planet);
            commitment = new AIPlanetDefenseCommitment(holdAllLocalFleets, requiredStrength);
            _defenseByPlanetId[planet.InstanceID] = commitment;
            return commitment;
        }

        private readonly struct AIPlanetDefenseCommitment
        {
            internal static readonly AIPlanetDefenseCommitment None = new AIPlanetDefenseCommitment(
                false,
                0
            );

            internal bool HoldAllLocalFleets { get; }
            internal int RequiredStrength { get; }

            /// <summary>
            /// Initializes a new instance of the AIPlanetDefenseCommitment class.
            /// </summary>
            /// <param name="holdAllLocalFleets">Whether hold all local fleets.</param>
            /// <param name="requiredStrength">The required strength.</param>
            internal AIPlanetDefenseCommitment(bool holdAllLocalFleets, int requiredStrength)
            {
                HoldAllLocalFleets = holdAllLocalFleets;
                RequiredStrength = requiredStrength;
            }
        }
    }
}
