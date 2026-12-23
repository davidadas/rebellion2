using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.Scripting;
using Rebellion.SceneGraph;
using Rebellion.Util.Mathematics;

namespace Rebellion.AI
{
    /// <summary>
    /// Derived faction view used during one AI turn.
    /// </summary>
    public sealed class AIAssessment
    {
        /// <summary>
        /// Identifies fleet measurements shared while planning leaves unit state unchanged.
        /// </summary>
        private enum FleetCapability
        {
            TravelRating,
            ReadyCapitalStrength,
            ProjectedCapitalStrength,
            ReadyRegiments,
            ReadyRegimentCapacity,
            ReadyRegimentStrength,
            ProjectedRegimentStrength,
        }

        private Dictionary<(Fleet Fleet, FleetCapability Capability), int> _fleetCapabilities;

        private const PlanetIntelligenceCategory _missionDefenseIntelligence =
            PlanetIntelligenceCategory.CapitalShips
            | PlanetIntelligenceCategory.Starfighters
            | PlanetIntelligenceCategory.GroundForces
            | PlanetIntelligenceCategory.Officers;

        private readonly Dictionary<
            (string Planet, int Ticks),
            (int Combat, int CapitalFirepower, int FighterFirepower, int Fighters)
        > _arrivalOrbitalCapabilities = new();

        private readonly Dictionary<
            string,
            IReadOnlyList<(int? Ticks, int Strength)>
        > _shieldArrivals = new(StringComparer.Ordinal);

        private readonly Dictionary<(string Planet, int Ticks), int> _reachableHostileStrengths =
            new();
        private IReadOnlyList<(Fleet Fleet, Planet Planet, int Age)> _knownHostileFleetLocations;

        private readonly Dictionary<
            Officer,
            (bool Available, int Arrival, int Remaining, int Age)
        > _observedOfficerMissionWindows = new();

        private readonly HashSet<string> _heldOfficerIDs;
        private readonly GameRoot _game;
        private readonly Faction _faction;
        private readonly GalaxyMap _factionView;
        private readonly Dictionary<string, int> _specialForcesSupply = new();

        // Cached Assessments.
        private readonly Dictionary<string, double> _enemyDiplomacyStrengthsBySystemId = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, double> _planetValues = new Dictionary<string, double>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, double> _planetEconomicOutputs = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, Planet> _ownedPlanetsById = new(StringComparer.Ordinal);
        private double? _highestDiplomacyEconomicOutput;
        private readonly Dictionary<string, double> _farthestEnemyPlanetDistances = new Dictionary<
            string,
            double
        >(StringComparer.Ordinal);
        private double? _highestEnemyPlanetValue;
        private double? _highestOwnedPlanetValue;
        private int? _strongestKnownHostileFleetStrength;
        private int? _totalFleetCombatStrength;
        private IReadOnlyList<Planet> _manufacturingEspionagePlanets;
        private readonly Dictionary<string, int> _planetBuildingCounts = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<
            (Planet Planet, BuildingType Type),
            int
        > _planetBuildingTypeCounts = new();
        private readonly Dictionary<string, IReadOnlyList<Building>> _planetBuildings =
            new Dictionary<string, IReadOnlyList<Building>>(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<Regiment>> _planetRegiments =
            new Dictionary<string, IReadOnlyList<Regiment>>(StringComparer.Ordinal);
        private readonly Dictionary<
            (string PlanetId, string FactionId),
            int
        > _activeGarrisonCounts = new Dictionary<(string PlanetId, string FactionId), int>();
        private readonly Dictionary<string, IReadOnlyList<Starfighter>> _planetStarfighters =
            new Dictionary<string, IReadOnlyList<Starfighter>>(StringComparer.Ordinal);
        private readonly HashSet<string> _attackPreparationTargetIds = new HashSet<string>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, List<ISceneNode>> _planetMissionDetectors =
            new Dictionary<string, List<ISceneNode>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ISceneNode>> _planetMissionFleetDetectors =
            new Dictionary<string, List<ISceneNode>>(StringComparer.Ordinal);
        private readonly Dictionary<
            (string FactionId, bool Orbital),
            (IReadOnlyList<ISceneNode> Detectors, long Strength)
        > _missionDefenseBaselines = new();
        private readonly Dictionary<
            (Planet Target, string Owner),
            Func<Mission, Planet, MissionEncounterPhase, ISceneNode, IReadOnlyList<ISceneNode>>
        > _missionDefenseSources = new();
        private readonly Dictionary<
            (ISceneNode Container, string Owner, Type DetectorType),
            Officer
        > _missionCommanders = new();
        private readonly HashSet<string> _missionHostileFleetPlanetIds = new HashSet<string>(
            StringComparer.Ordinal
        );
        private readonly HashSet<string> _missionDetectionBlockerPlanetIds = new HashSet<string>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            (
                (
                    string MissionType,
                    string Owner,
                    ISceneNode Location,
                    ISceneNode Target,
                    ResearchDiscipline? Discipline,
                    bool IsRepeating
                ) Mission,
                (bool Shared, string MainParticipants, string DecoyParticipants) Participants,
                bool OperationalOnly,
                Planet Departure,
                bool RequireArrival,
                double Minimum
            ),
            MissionOdds
        > _missionOdds = new();
        private readonly Dictionary<
            (SpecialForces Unit, string MissionType, bool Projected),
            string
        > _missionAgentKeys = new();
        private readonly HashSet<string> _missionRosterIds = new(StringComparer.Ordinal);
        private readonly StringBuilder _missionRosterKey = new();
        private readonly Dictionary<
            (
                (
                    string Owner,
                    ISceneNode Location,
                    string TargetOwner,
                    bool PlanetaryObjective
                ) Encounter,
                (bool Shared, string MainParticipants, string DecoyParticipants) Participants,
                bool OperationalOnly,
                Planet Departure,
                bool RequireArrival
            ),
            (double Foil, double PersonnelLoss)
        > _sabotageEncounterRisks = new();
        private readonly Dictionary<
            (string PlanetId, ManufacturingType ManufacturingType),
            int
        > _planetProductionFacilityCounts =
            new Dictionary<(string PlanetId, ManufacturingType ManufacturingType), int>();
        private readonly Dictionary<
            (string PlanetId, ManufacturingType ManufacturingType),
            double
        > _planetProductionRates =
            new Dictionary<(string PlanetId, ManufacturingType ManufacturingType), double>();
        private readonly Dictionary<string, int> _planetDefenseStrengths = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _strongestHostileFleetStrengths = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _hostilePlanetaryStarfighterStrengths =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, bool> _activeHostileMilitaryTargets = new Dictionary<
            string,
            bool
        >(StringComparer.Ordinal);
        private readonly Dictionary<
            (string FleetId, string PlanetId),
            int
        > _bombardmentStrengthAfterDefenseFire =
            new Dictionary<(string FleetId, string PlanetId), int>();
        private Dictionary<string, (long Shield, long Hull)> _departureDefenseFire;
        private Dictionary<
            string,
            PlanetaryAssaultResolver.AssaultDefense
        > _departureAssaultDefenses;
        private readonly Dictionary<string, int> _planetDefenseThreatStrengths = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Fleet>> _friendlyFleetsByPlanetId = new Dictionary<
            string,
            List<Fleet>
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, List<Fleet>> _hostileFleetsByPlanetId = new Dictionary<
            string,
            List<Fleet>
        >(StringComparer.Ordinal);
        private readonly HashSet<string> _knownHostileFleetPlanetIds = new HashSet<string>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _knownIncomingHostileFleetStrengths =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<
            (string PlanetId, string OwnerId),
            int
        > _knownIncomingHostileFleetStrengthsByOwner =
            new Dictionary<(string PlanetId, string OwnerId), int>();
        private readonly Dictionary<string, Planet> _fleetPlanets = new Dictionary<string, Planet>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, int> _fleetCombatValues = new Dictionary<string, int>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            string,
            (int MobileRating, bool Damaged, bool Stationary)
        > _fleetDriveAvailability = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _readyCapitalFirepowerByFleetId = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _readyStarfighterFirepowerByFleetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _projectedCapitalFirepowerByFleetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _projectedStarfighterFirepowerByFleetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _readyStarfighterCountByFleetId = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _projectedArmedEscortCountByFleetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _projectedInterdictionCountByFleetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _hostilePlanetaryStarfighterFirepowerByPlanetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _hostilePlanetaryStarfighterCountByPlanetId =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _fleetBombardmentStrengths = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _projectedFleetBombardmentStrengths =
            new Dictionary<string, int>(StringComparer.Ordinal);
        private HashSet<string> _hostileSectorIds;
        private readonly Dictionary<ManufacturingType, int> _availableProductionLaneCounts =
            new Dictionary<ManufacturingType, int>();
        private readonly Dictionary<ManufacturingType, double> _productionThroughputs =
            new Dictionary<ManufacturingType, double>();
        private readonly Dictionary<ManufacturingType, int> _queuedProductionWork =
            new Dictionary<ManufacturingType, int>();
        private HashSet<string> _queuedManufacturableIds;
        private readonly Dictionary<
            (string PlanetId, ManufacturingType ManufacturingType),
            int
        > _planetQueuedProductionWork =
            new Dictionary<(string PlanetId, ManufacturingType ManufacturingType), int>();
        private readonly Dictionary<
            (string PlanetId, ManufacturingType ManufacturingType),
            double
        > _planetQueuedProductionClearTicks =
            new Dictionary<(string PlanetId, ManufacturingType ManufacturingType), double>();
        private readonly Dictionary<string, Planet> _knownPlanets = new Dictionary<string, Planet>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, double> _colonizationAnchorProximities = new(
            StringComparer.Ordinal
        );
        private bool _colonizationAnchorProximitiesBuilt;
        private readonly Dictionary<string, IReadOnlyList<Planet>> _knownPlanetsBySystemId =
            new Dictionary<string, IReadOnlyList<Planet>>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _offensiveSupportLeverage = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _defensiveSupportRisks = new Dictionary<
            string,
            int
        >(StringComparer.Ordinal);
        private readonly Dictionary<
            string,
            IReadOnlyList<Planet>
        > _attackCampaignPlanetsBySystemId = new Dictionary<string, IReadOnlyList<Planet>>(
            StringComparer.Ordinal
        );
        private readonly HashSet<string> _knownGarrisonedPlanetIds = new HashSet<string>(
            StringComparer.Ordinal
        );
        private readonly IReadOnlyList<string> _opposingFactionIds;

        // Planet Intelligence.
        public IReadOnlyList<Planet> KnownColonizedPlanets { get; }

        public IReadOnlyList<Planet> KnownUncolonizedPlanets { get; }

        public IReadOnlyList<Planet> FactionViewPlanets { get; }

        public IReadOnlyList<Planet> UnexploredPlanets { get; }

        public IReadOnlyList<Planet> OwnedPlanets { get; }

        internal IReadOnlyList<IManufacturable> OwnedManufacturables { get; }

        public Planet FactionHeadquarters { get; }

        public IReadOnlyList<Planet> EnemyPlanets { get; }

        public IReadOnlyList<Planet> NeutralPlanets { get; }

        // Economy.
        public int MaintenanceCapacityPerResourcePair { get; }

        public int MaintenanceCapacity { get; }

        public int ProjectedMaintenanceHeadroom { get; }

        public int AvailableResourceNodeCapacity { get; }

        public int AvailableMinedResourceCapacity { get; }

        public int AvailableRefinementCapacity { get; }

        public int AvailableMaterialCapacity { get; }

        public int ProjectedResourceNodeCapacity { get; }

        public int ProjectedMinedResourceCapacity { get; }

        public int ProjectedRefinementCapacity { get; }

        public int ProjectedMaterialCapacity { get; }

        public int ProjectedEconomyMaintenanceHeadroom { get; }

        public int RefinedMaterialSupply { get; }

        public int RefinedMaterialStockpile { get; }

        public int NearTermRefinedMaterialCommitment { get; }

        /// <summary>
        /// Gets refined materials current facilities can supply during the commitment horizon.
        /// </summary>
        public int NearTermRefinedMaterialProduction { get; }

        public int ProjectedRefinedMaterialPercent { get; }

        public int PendingRawMaterialRequestCount { get; }

        public int PendingRefinedMaterialRequestCount { get; }

        // Missions.
        public IReadOnlyList<IMissionParticipant> AvailableMissionParticipants { get; }

        /// <summary>
        /// Captures owned mission personnel's departure planets for this unchanged faction turn.
        /// </summary>
        internal IReadOnlyDictionary<IMissionParticipant, Planet> MissionParticipantOrigins { get; }

        public IReadOnlyList<SpecialForces> OwnedSpecialForces { get; }

        internal IReadOnlyList<Mission> ActiveMissions { get; }

        public IReadOnlyList<(
            Planet Planet,
            Officer TargetOfficer
        )> TargetableEnemyOfficerMissionTargets { get; }

        // Fleets.
        public IReadOnlyList<Fleet> OwnedFleets { get; }

        public IReadOnlyList<Fleet> AttackOrderedFleets { get; }

        public IReadOnlyList<Fleet> EngagementOrderedFleets { get; }

        public IReadOnlyList<Fleet> ColonizationOrderedFleets { get; }

        public int UnfinishedPlanetStarfighterCount { get; }

        /// <summary>
        /// Returns a capital ship's fighter-target firepower under the current combat rules.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <returns>The fighter-target firepower.</returns>
        internal int GetCapitalShipFirepowerAgainstStarfighters(CapitalShip ship) =>
            SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstStarfighters(
                ship,
                _game.Config.Combat.SpaceCombat
            );

        /// <summary>
        /// Returns whether a capital ship satisfies the armed-escort capability under current rules.
        /// </summary>
        /// <param name="ship">The capital ship to inspect.</param>
        /// <returns>True when the ship satisfies the armed-escort capability.</returns>
        internal bool IsArmedEscort(CapitalShip ship) =>
            SpaceCombatStrengthCalculator.IsArmedEscort(ship, _game.Config.Combat.SpaceCombat);

        /// <summary>
        /// Measures the strongest hostile owner's combined orbital defenders expected at arrival.
        /// Each fleet is counted once using its latest indexed observation.
        /// </summary>
        /// <param name="planet">The faction-visible destination.</param>
        /// <param name="arrivalTicks">The attacking fleet's remaining travel time.</param>
        /// <returns>Required orbital capability inputs, without score or safety multipliers.</returns>
        public (
            int Combat,
            int CapitalFirepower,
            int FighterFirepower,
            int Fighters
        ) GetHostileOrbitalCapabilitiesAtArrival(Planet planet, int arrivalTicks)
        {
            if (planet == null)
                return default;
            int age = GetPlanetOrbitalIntelAge(planet);
            int horizon = (int)
                Math.Min(
                    int.MaxValue,
                    (long)Math.Max(0, arrivalTicks) + (age == int.MaxValue ? 0 : age)
                );
            var key = (planet.InstanceID, horizon);
            if (_arrivalOrbitalCapabilities.TryGetValue(key, out var cached))
                return cached;
            var observedFleets = GetHostileFleets(planet);
            if (observedFleets.Count == 0 && planet.DirectOrbitalStarfighters.Count == 0)
            {
                _arrivalOrbitalCapabilities.Add(key, default);
                return default;
            }

            List<Fleet> hostileFleets = observedFleets
                .GroupBy(fleet => fleet.InstanceID, StringComparer.Ordinal)
                .Select(group => group.Last())
                .Where(fleet =>
                    !string.IsNullOrEmpty(fleet.GetOwnerInstanceID())
                    && fleet.GetOwnerInstanceID() != _faction.InstanceID
                    && (fleet.Movement == null || fleet.Movement.TicksRemaining() <= horizon)
                )
                .ToList();
            List<Starfighter> planetaryFighters = planet
                .DirectOrbitalStarfighters.Where(fighter =>
                    !string.IsNullOrEmpty(fighter.GetOwnerInstanceID())
                    && fighter.GetOwnerInstanceID() != _faction.InstanceID
                    && fighter.ManufacturingStatus != ManufacturingStatus.Building
                    && fighter.CurrentSquadronSize > 0
                    && (fighter.Movement == null || fighter.Movement.TicksRemaining() <= horizon)
                )
                .ToList();
            int combat = 0,
                capitalFirepower = 0,
                fighterFirepower = 0,
                fighters = 0;
            foreach (
                string ownerId in hostileFleets
                    .Select(fleet => fleet.GetOwnerInstanceID())
                    .Concat(planetaryFighters.Select(fighter => fighter.GetOwnerInstanceID()))
                    .Distinct(StringComparer.Ordinal)
            )
            {
                long ownerCombat = 0,
                    ownerCapitalFirepower = 0,
                    ownerFighterFirepower = 0,
                    ownerFighters = 0;
                foreach (
                    Fleet fleet in hostileFleets.Where(fleet =>
                        fleet.GetOwnerInstanceID() == ownerId
                    )
                )
                {
                    List<CapitalShip> ships = fleet
                        .GetChildren<CapitalShip>()
                        .Where(ship =>
                            ship.ManufacturingStatus != ManufacturingStatus.Building
                            && (ship.Movement == null || ship.Movement.TicksRemaining() <= horizon)
                            && (ship.MaxHullStrength <= 0 || ship.CurrentHullStrength > 0)
                        )
                        .ToList();
                    List<Starfighter> carried = ships
                        .SelectMany(ship => ship.GetChildren<Starfighter>())
                        .Where(fighter =>
                            fighter.ManufacturingStatus != ManufacturingStatus.Building
                            && fighter.CurrentSquadronSize > 0
                            && (
                                fighter.Movement == null
                                || fighter.Movement.TicksRemaining() <= horizon
                            )
                        )
                        .ToList();
                    ownerCombat +=
                        SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShipsAtArrival(
                            fleet,
                            _game.Config.Combat.SpaceCombat,
                            horizon
                        );
                    ownerCapitalFirepower +=
                        ships.Sum(ship =>
                            (long)
                                SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstCapitalShips(
                                    ship
                                )
                        )
                        + carried.Sum(fighter =>
                            (long)
                                SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstCapitalShips(
                                    fighter,
                                    horizon
                                )
                        );
                    ownerFighterFirepower +=
                        ships.Sum(ship => (long)GetCapitalShipFirepowerAgainstStarfighters(ship))
                        + carried.Sum(fighter =>
                            (long)
                                SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstStarfighters(
                                    fighter,
                                    horizon
                                )
                        );
                    ownerFighters += carried.Count;
                }
                foreach (
                    Starfighter fighter in planetaryFighters.Where(fighter =>
                        fighter.GetOwnerInstanceID() == ownerId
                    )
                )
                {
                    ownerCombat += fighter.CalculateCombatValue(fighter.CurrentSquadronSize);
                    ownerFighterFirepower +=
                        SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstStarfighters(
                            fighter,
                            horizon
                        );
                    ownerFighters++;
                }
                combat = Math.Max(combat, (int)Math.Min(int.MaxValue, ownerCombat));
                capitalFirepower = Math.Max(
                    capitalFirepower,
                    (int)Math.Min(int.MaxValue, ownerCapitalFirepower)
                );
                fighterFirepower = Math.Max(
                    fighterFirepower,
                    (int)Math.Min(int.MaxValue, ownerFighterFirepower)
                );
                fighters = Math.Max(fighters, (int)Math.Min(int.MaxValue, ownerFighters));
            }
            var result = (combat, capitalFirepower, fighterFirepower, fighters);
            _arrivalOrbitalCapabilities.Add(key, result);
            return result;
        }

        /// <summary>
        /// Measures the strongest observed mobile fleet that could respond before an attack arrives.
        /// </summary>
        /// <param name="planet">The prospective attack destination.</param>
        /// <param name="arrivalTicks">The attacking fleet's remaining travel time.</param>
        /// <param name="movement">The movement queries used to estimate response time.</param>
        /// <returns>The strongest reachable observed force against capital ships.</returns>
        internal int GetReachableHostileFleetStrength(
            Planet planet,
            int arrivalTicks,
            MovementQueries movement
        )
        {
            if (planet == null || movement == null || arrivalTicks == int.MaxValue)
                return 0;
            var key = (Planet: planet.InstanceID, Ticks: Math.Max(0, arrivalTicks));
            if (_reachableHostileStrengths.TryGetValue(key, out int cached))
                return cached;

            _knownHostileFleetLocations ??= FactionViewPlanets
                .SelectMany(location =>
                    location
                        .GetChildren<Fleet>()
                        .Where(fleet =>
                            !string.IsNullOrEmpty(fleet.GetOwnerInstanceID())
                            && fleet.GetOwnerInstanceID() != _faction.InstanceID
                        )
                        .Select(fleet =>
                            (
                                Fleet: fleet,
                                Planet: location,
                                Age: fleet.Movement
                                    is { IsObservation: true, ObservedAtTick: int observedAtTick }
                                    ? Math.Max(0, _game.CurrentTick - observedAtTick)
                                    : GetPlanetOrbitalIntelAge(location)
                            )
                        )
                )
                .Where(observation => observation.Age < int.MaxValue)
                .OrderBy(observation => observation.Age)
                .ThenBy(observation => observation.Planet.InstanceID, StringComparer.Ordinal)
                .GroupBy(observation => observation.Fleet.InstanceID, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();

            int strongest = 0;
            foreach (var observation in _knownHostileFleetLocations)
            {
                Fleet fleet = observation.Fleet;
                if (!MovementRules.CanTravelBetweenPlanets(fleet))
                    continue;
                long responseTicks = Math.Max(
                    0L,
                    (long)(fleet.Movement?.TicksRemaining() ?? 0) - observation.Age
                );
                if (observation.Planet.InstanceID != planet.InstanceID)
                    responseTicks += movement.CalculateTransitTicks(
                        fleet,
                        observation.Planet,
                        planet
                    );
                if (responseTicks > key.Ticks)
                    continue;

                strongest = Math.Max(
                    strongest,
                    SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShips(
                        fleet,
                        _game.Config.Combat.SpaceCombat
                    )
                );
            }
            _reachableHostileStrengths.Add(key, strongest);
            return strongest;
        }

        /// <summary>
        /// Estimates the known planetary shields operational when an attacking fleet arrives.
        /// Known shields without a completion estimate are included conservatively.
        /// </summary>
        /// <param name="planet">The faction-visible destination.</param>
        /// <param name="arrivalTicks">The attacking fleet's remaining travel time.</param>
        /// <param name="movement">The movement queries used to estimate delivery time.</param>
        /// <returns>The expected operational shield count and combined strength.</returns>
        public (int Count, int Strength) GetPlanetaryShieldsAtArrival(
            Planet planet,
            int arrivalTicks,
            MovementQueries movement
        )
        {
            if (planet == null)
                return default;

            if (!_shieldArrivals.TryGetValue(planet.InstanceID, out var arrivals))
            {
                List<(int? Ticks, int Strength)> estimates = new();
                foreach (Building building in GetPlanetBuildings(planet))
                {
                    if (
                        !building.IsPlanetaryShieldGenerator()
                        || building.GetOwnerInstanceID() != planet.GetOwnerInstanceID()
                    )
                        continue;

                    int? ticks = EstimateShieldArrivalTicks(planet, building, movement);
                    estimates.Add((ticks, building.ShieldStrength));
                }
                arrivals = estimates;
                _shieldArrivals.Add(planet.InstanceID, arrivals);
            }

            int count = 0;
            long strength = 0;
            foreach (var arrival in arrivals)
            {
                if (arrival.Ticks.HasValue && arrival.Ticks.Value > Math.Max(0, arrivalTicks))
                    continue;
                count++;
                strength += arrival.Strength;
            }
            return (count, (int)Math.Min(int.MaxValue, strength));
        }

        /// <summary>
        /// Estimates one observed shield's remaining construction and delivery time.
        /// </summary>
        /// <param name="destination">The shield's known destination.</param>
        /// <param name="building">The observed shield.</param>
        /// <param name="movement">The delivery-time queries.</param>
        /// <returns>Remaining ticks, or null when the observed production state is insufficient.</returns>
        private int? EstimateShieldArrivalTicks(
            Planet destination,
            Building building,
            MovementQueries movement
        )
        {
            if (building.ManufacturingStatus != ManufacturingStatus.Building)
            {
                if (building.Movement == null)
                    return 0;
                int age = building.Movement.IsObservation
                    ? building.Movement.ObservedAtTick.HasValue
                        ? Math.Max(0, _game.CurrentTick - building.Movement.ObservedAtTick.Value)
                        : GetPlanetIntelAge(destination)
                    : 0;
                return Math.Max(
                    0,
                    building.Movement.TicksRemaining() - (age == int.MaxValue ? 0 : age)
                );
            }

            Planet producer = GetKnownPlanet(building.ProducerPlanetID);
            if (
                producer == null
                || movement == null
                || producer.GetOwnerInstanceID() != building.GetOwnerInstanceID()
            )
                return null;
            int? production = ManufacturingQueries.EstimateCompletionTicks(producer, building);
            int intelAge = GetPlanetIntelAge(producer);
            if (!production.HasValue)
            {
                production = ManufacturingQueries.EstimateManufacturingTicks(
                    producer,
                    building.GetManufacturingType(),
                    Math.Max(0, building.ConstructionCost - building.ManufacturingProgress)
                );
                intelAge = GetPlanetIntelAge(destination);
            }
            double rate = ManufacturingQueries.GetProductionCycleIncrement(_game, producer);
            if (!production.HasValue || production == int.MaxValue || rate <= 0)
                return null;
            int travel =
                producer.InstanceID == destination.InstanceID
                    ? 0
                    : movement.CalculateTransitTicks(building, producer, destination);
            double remaining =
                Math.Ceiling(production.Value / rate)
                + travel
                - (intelAge == int.MaxValue ? 0 : intelAge);
            return (int)Math.Clamp(remaining, 0, int.MaxValue);
        }

        /// <summary>
        /// Counts owned, non-retired units supplying the template's mission role.
        /// </summary>
        /// <param name="template">The role to count.</param>
        /// <returns>The current supply, including unfinished orders.</returns>
        public int GetSpecialForcesSupply(SpecialForces template)
        {
            string role = string.Join(
                "|",
                template.AllowedMissionTypeIDs.OrderBy(id => id, StringComparer.Ordinal)
            );
            if (_specialForcesSupply.Count == 0)
                foreach (SpecialForces unit in OwnedSpecialForces.Where(unit => !unit.IsRetired))
                {
                    string key = string.Join(
                        "|",
                        unit.AllowedMissionTypeIDs.OrderBy(id => id, StringComparer.Ordinal)
                    );
                    _specialForcesSupply.TryGetValue(key, out int count);
                    _specialForcesSupply[key] = count + 1;
                }
            if (!_specialForcesSupply.TryGetValue(role, out int supply))
                _specialForcesSupply.Add(role, 0);
            return supply;
        }

        /// <summary>
        /// Gets a single unfinished defense or training order eligible for a scored replacement.
        /// </summary>
        /// <param name="producer">The production planet.</param>
        /// <param name="type">The production lane.</param>
        /// <returns>The replaceable order, or null when the lane has no eligible single unfinished order.</returns>
        public IManufacturable GetReplaceableManufacturingOrder(
            Planet producer,
            ManufacturingType type
        )
        {
            if (
                producer?.GetManufacturingQueue().TryGetValue(type, out List<IManufacturable> queue)
                    != true
                || queue == null
                || queue.Count != 1
            )
                return null;
            IManufacturable unit = queue[0];
            return
                unit is ISceneNode node
                && (
                    unit is Building building && building.IsDefenseFacility()
                    || unit is SpecialForces
                )
                && unit.ManufacturingStatus == ManufacturingStatus.Building
                && !unit.IsManufacturingComplete()
                && node.GetOwnerInstanceID() == producer.GetOwnerInstanceID()
                && unit.ProducerPlanetID == producer.InstanceID
                ? unit
                : null;
        }

        /// <summary>
        /// Returns building space including queued defenses that can compete with replacement work.
        /// </summary>
        /// <param name="destination">The planet receiving construction.</param>
        /// <returns>The actual or reclaimable building space.</returns>
        public int GetAvailableBuildingSpace(Planet destination)
        {
            int available = destination?.GetAvailableEnergy() ?? 0;
            if (_game == null || destination == null)
                return available;
            foreach (Building building in destination.GetAllBuildings())
            {
                if (
                    !building.IsDefenseFacility() || string.IsNullOrEmpty(building.ProducerPlanetID)
                )
                    continue;
                Planet producer = _game.GetSceneNodeByInstanceID<Planet>(building.ProducerPlanetID);
                if (
                    ReferenceEquals(
                        GetReplaceableManufacturingOrder(producer, ManufacturingType.Building),
                        building
                    )
                )
                    available++;
            }
            return available;
        }

        /// <summary>
        /// Creates an AI assessment from the faction-visible turn state.
        /// </summary>
        /// <param name="game">The game being assessed.</param>
        /// <param name="faction">The faction being assessed.</param>
        /// <param name="factionView">The faction-visible galaxy state.</param>
        /// <param name="officerBehaviors">Content-authored officer behaviors evaluated for this assessment.</param>
        public AIAssessment(
            GameRoot game,
            Faction faction,
            GalaxyMap factionView,
            IReadOnlyDictionary<string, OfficerAIBehavior> officerBehaviors = null
        )
            : this(game, faction, factionView, officerBehaviors, includeDecisionPlanning: true) { }

        /// <summary>
        /// Captures the faction information needed by the current turn's scheduled planners.
        /// </summary>
        /// <param name="game">The game being assessed.</param>
        /// <param name="faction">The faction being assessed.</param>
        /// <param name="factionView">The faction-visible galaxy state.</param>
        /// <param name="officerBehaviors">Content-authored officer behaviors evaluated for this assessment.</param>
        /// <param name="includeDecisionPlanning">Whether mission and production planners will run this turn.</param>
        internal AIAssessment(
            GameRoot game,
            Faction faction,
            GalaxyMap factionView,
            IReadOnlyDictionary<string, OfficerAIBehavior> officerBehaviors,
            bool includeDecisionPlanning
        )
        {
            _game = game;
            _faction = faction;
            _factionView = factionView;
            _heldOfficerIDs = BuildHeldOfficerIDs(officerBehaviors);
            _opposingFactionIds =
                game?.GetFactions()
                    .Where(candidate => candidate.InstanceID != faction?.InstanceID)
                    .Select(candidate => candidate.InstanceID)
                    .ToList()
                ?? new List<string>();
            (
                AvailableResourceNodeCapacity,
                AvailableMinedResourceCapacity,
                AvailableRefinementCapacity
            ) = ResourceProductionQueries.GetAvailableInputCapacities(_game, faction);
            AvailableMaterialCapacity = Math.Min(
                AvailableResourceNodeCapacity,
                Math.Min(AvailableMinedResourceCapacity, AvailableRefinementCapacity)
            );
            MaintenanceCapacityPerResourcePair =
                ResourceProductionQueries.CalculateMaintenanceCapacityPerFacility(game, faction);
            MaintenanceCapacity = IntegerMath.SaturatingMultiply(
                AvailableMaterialCapacity,
                MaintenanceCapacityPerResourcePair
            );
            int maintenanceCost = faction?.GetTotalProjectedMaintenanceCost() ?? 0;
            ProjectedMaintenanceHeadroom = IntegerMath.SaturateToInt(
                (long)AvailableMaterialCapacity * MaintenanceCapacityPerResourcePair
                    - maintenanceCost
            );
            ProjectedResourceNodeCapacity = faction?.GetTotalRawResourceNodes() ?? 0;
            ProjectedMinedResourceCapacity = faction?.GetTotalRawMinedResources() ?? 0;
            ProjectedRefinementCapacity = faction?.GetTotalRawRefinementCapacity() ?? 0;
            ProjectedMaterialCapacity = Math.Min(
                ProjectedResourceNodeCapacity,
                Math.Min(ProjectedMinedResourceCapacity, ProjectedRefinementCapacity)
            );
            ProjectedEconomyMaintenanceHeadroom = IntegerMath.SaturateToInt(
                (long)ProjectedMaterialCapacity * MaintenanceCapacityPerResourcePair
                    - maintenanceCost
            );
            RefinedMaterialSupply = IntegerMath.SaturatingMultiply(
                AvailableMaterialCapacity,
                faction?.Settings?.RefinementMultiplier ?? 0
            );
            RefinedMaterialStockpile = faction?.RefinedMaterialStockpile ?? 0;
            PendingRawMaterialRequestCount = faction?.PendingRawMaterialFacilityIDs?.Count ?? 0;
            PendingRefinedMaterialRequestCount =
                faction?.PendingRefinedMaterialFacilityIDs?.Count ?? 0;
            ActiveMissions = BuildActiveMissions();
            FactionViewPlanets = BuildFactionViewPlanets();
            UnexploredPlanets = FactionViewPlanets
                .Where(planet => planet.IsUnexploredView)
                .ToList();
            KnownColonizedPlanets = FactionViewPlanets
                .Where(planet =>
                    !planet.IsUnexploredView && planet.IsColonized && !planet.IsDestroyed
                )
                .ToList();
            KnownUncolonizedPlanets = FactionViewPlanets
                .Where(planet =>
                    !planet.IsUnexploredView
                    && !planet.IsColonized
                    && !planet.IsDestroyed
                    && string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                )
                .ToList();
            foreach (
                Planet planet in FactionViewPlanets.Where(planet =>
                    !planet.IsUnexploredView && !planet.IsDestroyed
                )
            )
                _knownPlanets[planet.InstanceID] = planet;
            foreach (
                IGrouping<string, Planet> system in _knownPlanets
                    .Values.GroupBy(GetPlanetSystemId)
                    .Where(system => !string.IsNullOrEmpty(system.Key))
            )
            {
                _knownPlanetsBySystemId[system.Key] = system
                    .OrderBy(planet => planet.InstanceID, StringComparer.Ordinal)
                    .ToList();
            }
            foreach (Planet planet in _knownPlanets.Values)
            {
                if (
                    planet
                        .GetAllRegiments()
                        .Any(regiment =>
                            regiment.ManufacturingStatus == ManufacturingStatus.Complete
                            && regiment.Movement == null
                        )
                )
                    _knownGarrisonedPlanetIds.Add(planet.InstanceID);
            }
            BuildVisibleForceIndex(includeDecisionPlanning);
            if (includeDecisionPlanning)
                BuildMissionDefenseBaselines();
            OwnedPlanets = BuildOwnedPlanets();
            foreach (Planet planet in OwnedPlanets)
                _ownedPlanetsById[planet.InstanceID] = planet;
            OwnedManufacturables =
                _faction?.GetOwnedUnitsByType<IManufacturable>() ?? new List<IManufacturable>();
            FactionHeadquarters = OwnedPlanets.FirstOrDefault(IsFactionHeadquarters);
            OwnedSpecialForces = BuildOwnedSpecialForces();
            UnfinishedPlanetStarfighterCount = OwnedPlanets
                .SelectMany(GetPlanetStarfighters)
                .Count(starfighter =>
                    starfighter.ManufacturingStatus != ManufacturingStatus.Complete
                );
            NearTermRefinedMaterialCommitment = GetNearTermRefinedMaterialCommitment();
            if (includeDecisionPlanning && game?.Config != null && faction != null)
            {
                var operating = new ResourceProductionQueries(game).GetOperatingEconomy(
                    faction,
                    Array.Empty<Building>()
                );
                int horizon = Math.Max(
                    0,
                    game.Config.AI.Selection.RefinedMaterialCommitmentHorizonTicks
                );
                NearTermRefinedMaterialProduction = (int)
                    Math.Min(
                        int.MaxValue,
                        Math.Max(
                            0,
                            Math.Floor(
                                Math.Min(
                                    faction.RawMaterialStockpile
                                        + operating.RawOutputPerTick * horizon,
                                    operating.RefinedOutputPerTick * horizon
                                )
                            )
                        )
                    );
            }
            long projectedRefinedMaterials = Math.Max(
                0,
                (long)RefinedMaterialStockpile - NearTermRefinedMaterialCommitment
            );
            ProjectedRefinedMaterialPercent =
                RefinedMaterialSupply <= 0
                    ? projectedRefinedMaterials > 0
                        ? 100
                        : 0
                    : (int)Math.Min(100, projectedRefinedMaterials * 100 / RefinedMaterialSupply);
            EnemyPlanets = BuildEnemyPlanets();
            NeutralPlanets = BuildNeutralPlanets();
            AvailableMissionParticipants = BuildAvailableMissionParticipants();
            MissionParticipantOrigins = (
                _faction?.GetOwnedUnitsByType<Officer>() ?? new List<Officer>()
            )
                .Cast<IMissionParticipant>()
                .Concat(OwnedSpecialForces)
                .ToDictionary(
                    participant => participant,
                    participant => participant.GetParentOfType<Planet>()
                );
            BuildMissionAgentIndex();
            TargetableEnemyOfficerMissionTargets = includeDecisionPlanning
                ? BuildTargetableEnemyOfficerMissionTargets()
                : Array.Empty<(Planet, Officer)>();
            OwnedFleets = BuildOwnedFleets();
            BuildFleetCompositionIndex();
            AttackOrderedFleets = BuildAttackOrderedFleets();
            foreach (Fleet fleet in AttackOrderedFleets)
            {
                if (!string.IsNullOrEmpty(fleet.Order?.TargetPlanetId))
                    _attackPreparationTargetIds.Add(fleet.Order.TargetPlanetId);
            }
            EngagementOrderedFleets = BuildEngagementOrderedFleets();
            ColonizationOrderedFleets = BuildColonizationOrderedFleets();
        }

        /// <summary>
        /// Returns whether this assessment restricts an owned officer to their current planet.
        /// </summary>
        /// <param name="officer">The officer being considered.</param>
        /// <returns>True when the officer's hold-position conditions matched.</returns>
        public bool IsOfficerHoldingPosition(Officer officer) =>
            officer != null
            && officer.OwnerInstanceID == _faction?.InstanceID
            && _heldOfficerIDs.Contains(officer.InstanceID);

        /// <summary>
        /// Returns whether an officer's position restriction permits an assignment at a planet.
        /// </summary>
        /// <param name="officer">The officer being assigned.</param>
        /// <param name="planet">The proposed assignment location.</param>
        /// <returns>True when the assignment respects the officer's position restriction.</returns>
        public bool CanAssignOfficerToPlanet(Officer officer, Planet planet) =>
            officer != null
            && planet != null
            && !IsOfficerReserved(officer)
            && (
                !IsOfficerHoldingPosition(officer)
                || officer.GetParentOfType<Planet>()?.InstanceID == planet.InstanceID
            );

        /// <summary>
        /// Returns whether an event currently holds an officer out of new AI assignments.
        /// </summary>
        /// <param name="officer">The officer being considered.</param>
        /// <returns>True when the officer has an active event reservation.</returns>
        internal bool IsOfficerReserved(Officer officer) =>
            officer != null && _game?.EventRuntime.IsOfficerReserved(officer.InstanceID) == true;

        /// <summary>
        /// Evaluates the active catalog's hold-position conditions once for this faction turn.
        /// </summary>
        /// <param name="behaviors">The content-only configuration indexed by officer identity.</param>
        /// <returns>The officers restricted to their current planet during this assessment.</returns>
        private HashSet<string> BuildHeldOfficerIDs(
            IReadOnlyDictionary<string, OfficerAIBehavior> behaviors
        )
        {
            HashSet<string> held = new(StringComparer.Ordinal);
            if (_game == null || _faction == null || behaviors == null)
                return held;
            foreach (KeyValuePair<string, OfficerAIBehavior> entry in behaviors)
            {
                Officer officer = _game.GetSceneNodeByInstanceID<Officer>(
                    entry.Key,
                    includeDisabled: true
                );
                if (officer == null || officer.OwnerInstanceID != _faction.InstanceID)
                    continue;
                if (entry.Value.Type != OfficerAIBehaviorType.HoldPosition)
                    throw new InvalidOperationException(
                        $"Unsupported officer AI behavior '{entry.Value.Type}'."
                    );
                if (
                    entry.Value.Conditionals.All(condition =>
                        GameConditionEvaluator.IsMet(condition, _game)
                    )
                )
                    held.Add(officer.InstanceID);
            }
            return held;
        }

        /// <summary>
        /// Returns whether a planet is the faction's active headquarters.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True when the planet is the active headquarters.</returns>
        public bool IsFactionHeadquarters(Planet planet)
        {
            return planet != null
                && _faction != null
                && planet.InstanceID == _faction.HQInstanceID
                && planet.GetOwnerInstanceID() == _faction.InstanceID;
        }

        /// <summary>
        /// Returns whether the faction controls another faction's fixed headquarters planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True when the planet is a captured enemy headquarters.</returns>
        public bool IsCapturedEnemyHeadquarters(Planet planet)
        {
            if (!IsOwnedPlanet(planet) || _game == null)
                return false;

            return _game
                .GetFactions()
                .Any(faction =>
                    faction != null
                    && faction.InstanceID != _faction.InstanceID
                    && faction.Settings?.Headquarters?.IsMobile != true
                    && faction.HQInstanceID == planet.InstanceID
                );
        }

        /// <summary>
        /// Returns whether a planet requires headquarters-level protection.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True for the faction headquarters or a captured enemy headquarters.</returns>
        public bool IsPriorityDefensePlanet(Planet planet)
        {
            return IsFactionHeadquarters(planet) || IsCapturedEnemyHeadquarters(planet);
        }

        /// <summary>
        /// Returns a known planet by instance identifier.
        /// </summary>
        /// <param name="instanceId">Planet instance identifier.</param>
        /// <returns>The known planet, or null.</returns>
        public Planet GetKnownPlanet(string instanceId)
        {
            return
                !string.IsNullOrEmpty(instanceId)
                && _knownPlanets.TryGetValue(instanceId, out Planet planet)
                ? planet
                : null;
        }

        /// <summary>
        /// Returns the age of the faction's intelligence for a planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>Intel age in ticks, or the maximum integer when unknown.</returns>
        public int GetPlanetIntelAge(Planet planet)
        {
            if (planet == null || _faction?.Fog == null || _game == null)
                return int.MaxValue;

            if (
                IsOwnedPlanet(planet)
                || GetFriendlyFleets(planet)
                    .Any(fleet => fleet.Movement == null && fleet.HasOperationalCapitalShips())
            )
                return 0;

            if (
                !_faction.Fog.PlanetToSector.TryGetValue(planet.InstanceID, out string sectorId)
                || !_faction.Fog.Snapshots.TryGetValue(
                    sectorId,
                    out PlanetSectorSnapshot sectorSnapshot
                )
                || !sectorSnapshot.Planets.TryGetValue(
                    planet.InstanceID,
                    out PlanetSnapshot snapshot
                )
            )
                return int.MaxValue;

            return snapshot.FullyObservedAtTick < 0
                ? int.MaxValue
                : Math.Max(0, _game.CurrentTick - snapshot.FullyObservedAtTick);
        }

        /// <summary>
        /// Returns the age of the last complete orbital observation independently of partial reports.
        /// </summary>
        /// <param name="planet">The planet whose orbital memory is evaluated.</param>
        /// <returns>The observation age in ticks, or the maximum integer when unknown.</returns>
        public int GetPlanetOrbitalIntelAge(Planet planet)
        {
            if (planet == null || _faction?.Fog == null || _game == null)
                return int.MaxValue;
            if (
                IsOwnedPlanet(planet)
                || GetFriendlyFleets(planet)
                    .Any(fleet => fleet.Movement == null && fleet.HasOperationalCapitalShips())
            )
                return 0;
            if (
                !_faction.Fog.PlanetToSector.TryGetValue(planet.InstanceID, out string sectorId)
                || !_faction.Fog.Snapshots.TryGetValue(sectorId, out PlanetSectorSnapshot sector)
                || !sector.Planets.TryGetValue(planet.InstanceID, out PlanetSnapshot snapshot)
                || snapshot.FleetsObservedAtTick < 0
            )
                return int.MaxValue;
            return Math.Max(0, _game.CurrentTick - snapshot.FleetsObservedAtTick);
        }

        /// <summary>
        /// Returns whether intelligence is recent enough to initiate a headquarters attack.
        /// </summary>
        /// <param name="planet">The prospective attack target.</param>
        /// <returns>True for non-headquarters targets or headquarters within the configured age limit.</returns>
        public bool HasCurrentHeadquartersAttackIntel(Planet planet)
        {
            return HasCurrentHeadquartersAttackIntel(planet, 0);
        }

        /// <summary>
        /// Returns whether headquarters intelligence remains usable after the expected journey.
        /// </summary>
        /// <param name="planet">The prospective attack target.</param>
        /// <param name="arrivalTicks">Ticks until the attacking fleet reaches the target.</param>
        /// <returns>True for non-headquarters targets or intelligence within the arrival-time age limit.</returns>
        internal bool HasCurrentHeadquartersAttackIntel(Planet planet, int arrivalTicks)
        {
            return planet != null
                && (
                    !planet.IsHeadquarters
                    || (long)Math.Max(GetPlanetIntelAge(planet), GetPlanetOrbitalIntelAge(planet))
                        + Math.Max(0, arrivalTicks)
                        <= Math.Max(
                            0,
                            _game.Config.AI.FleetDeployment.HeadquartersAttackMaximumIntelAgeTicks
                        )
                );
        }

        /// <summary>
        /// Returns whether the faction knows all military categories needed to assess mission defenders.
        /// </summary>
        /// <param name="planet">The planet whose observed defenders are required.</param>
        /// <returns>True when capital ships, fighters, ground forces, and officers have been observed.</returns>
        public bool HasMissionDefenseIntelligence(Planet planet)
        {
            return HasPlanetIntelligence(planet, _missionDefenseIntelligence);
        }

        /// <summary>
        /// Returns whether the faction snapshot contains each requested intelligence category.
        /// </summary>
        /// <param name="planet">Planet whose snapshot should be inspected.</param>
        /// <param name="categories">Intelligence categories required by the caller.</param>
        /// <returns>True when all requested categories are available.</returns>
        public bool HasPlanetIntelligence(Planet planet, PlanetIntelligenceCategory categories)
        {
            if (planet == null || _faction?.Fog == null)
                return false;

            if (
                IsOwnedPlanet(planet)
                || GetFriendlyFleets(planet)
                    .Any(fleet => fleet.Movement == null && fleet.HasOperationalCapitalShips())
            )
                return true;

            return _faction.Fog.PlanetToSector.TryGetValue(planet.InstanceID, out string sectorId)
                && _faction.Fog.Snapshots.TryGetValue(
                    sectorId,
                    out PlanetSectorSnapshot sectorSnapshot
                )
                && sectorSnapshot.Planets.TryGetValue(
                    planet.InstanceID,
                    out PlanetSnapshot snapshot
                )
                && snapshot.HasIntelligence(categories);
        }

        /// <summary>
        /// Returns whether a planet is owned by the faction.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True if the planet is owned by the faction.</returns>
        public bool IsOwnedPlanet(Planet planet)
        {
            return planet?.GetOwnerInstanceID() == _faction?.InstanceID;
        }

        /// <summary>
        /// Returns whether a planet is owned by an opposing faction.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True if the planet is enemy owned.</returns>
        public bool IsEnemyPlanet(Planet planet)
        {
            string ownerId = planet?.GetOwnerInstanceID();
            return !string.IsNullOrEmpty(ownerId) && ownerId != _faction?.InstanceID;
        }

        /// <summary>
        /// Returns whether a planet has no owner.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True if the planet is neutral.</returns>
        public bool IsNeutralPlanet(Planet planet)
        {
            return string.IsNullOrEmpty(planet?.GetOwnerInstanceID());
        }

        /// <summary>
        /// Starts reusing fleet capabilities while planning leaves unit state unchanged.
        /// </summary>
        internal void BeginPlanning()
        {
            _fleetCapabilities = new();
        }

        /// <summary>
        /// Restores live fleet measurements before command validation and execution.
        /// </summary>
        internal void BeginExecution()
        {
            _fleetCapabilities = null;
        }

        /// <summary>
        /// Returns the strategic value estimate for a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The planet value.</returns>
        public double GetPlanetValue(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _planetValues,
                planet.InstanceID,
                () =>
                    planet.GetRawResourceNodes()
                    + planet.GetEnergyCapacity()
                    + GetPlanetBuildingCount(planet)
                    + GetFactionPopularSupport(planet)
                    + planet.GetProductionRate(ManufacturingType.Building)
                    + planet.GetProductionRate(ManufacturingType.Ship)
                    + planet.GetProductionRate(ManufacturingType.Troop)
            );
        }

        /// <summary>
        /// Returns a planet's completed economic throughput relative to known diplomacy targets.
        /// </summary>
        /// <param name="planet">The known planet to evaluate.</param>
        /// <returns>Economic development from zero through one.</returns>
        public double GetPlanetEconomicDevelopment(Planet planet)
        {
            _highestDiplomacyEconomicOutput ??= KnownColonizedPlanets
                .Where(candidate =>
                    !candidate.IsDestroyed
                    && (IsOwnedPlanet(candidate) || IsNeutralPlanet(candidate))
                )
                .Select(GetPlanetEconomicOutput)
                .DefaultIfEmpty()
                .Max();
            double highest = _highestDiplomacyEconomicOutput.Value;
            return planet != null && highest > 0
                ? Math.Clamp(GetPlanetEconomicOutput(planet) / highest, 0, 1)
                : 0;
        }

        /// <summary>
        /// Measures completed resource and manufacturing throughput without political support bonuses.
        /// </summary>
        /// <param name="planet">The known planet whose facilities are measured.</param>
        /// <returns>The combined nominal output of its completed economic facilities.</returns>
        private double GetPlanetEconomicOutput(Planet planet)
        {
            return GetOrAdd(
                _planetEconomicOutputs,
                planet.InstanceID,
                () =>
                    GetPlanetBuildings(planet)
                        .Where(building =>
                            building.ManufacturingStatus == ManufacturingStatus.Complete
                            && building.Movement == null
                            && building.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                            && building.GetProcessRate() > 0
                            && building.GetBuildingType()
                                is BuildingType.Mine
                                    or BuildingType.Refinery
                                    or BuildingType.ConstructionFacility
                                    or BuildingType.Shipyard
                                    or BuildingType.TrainingFacility
                        )
                        .Sum(building => 1d / building.GetProcessRate())
            );
        }

        /// <summary>
        /// Returns the highest enemy planet value.
        /// </summary>
        /// <returns>The highest enemy planet value.</returns>
        public double GetHighestEnemyPlanetValue()
        {
            if (!_highestEnemyPlanetValue.HasValue)
            {
                _highestEnemyPlanetValue = EnemyPlanets
                    .Select(GetPlanetValue)
                    .DefaultIfEmpty()
                    .Max();
            }

            return _highestEnemyPlanetValue.Value;
        }

        /// <summary>
        /// Returns the distance from an origin to its farthest known enemy planet.
        /// </summary>
        /// <param name="origin">The origin planet.</param>
        /// <returns>The farthest enemy-planet distance.</returns>
        public double GetFarthestEnemyPlanetDistance(Planet origin)
        {
            if (origin == null)
                return 0;

            return GetOrAdd(
                _farthestEnemyPlanetDistances,
                origin.InstanceID,
                () =>
                    EnemyPlanets
                        .Select(planet => origin.GetRawDistanceTo(planet))
                        .DefaultIfEmpty()
                        .Max()
            );
        }

        /// <summary>
        /// Returns normalized proximity to the nearest headquarters or established Outer Rim colony.
        /// </summary>
        /// <param name="planet">Colonization candidate to inspect.</param>
        /// <returns>One for the nearest candidate and zero for the farthest candidate.</returns>
        public double GetColonizationAnchorProximity(Planet planet)
        {
            if (planet == null)
                return 0;

            BuildColonizationAnchorProximities();
            return _colonizationAnchorProximities.TryGetValue(
                planet.InstanceID,
                out double proximity
            )
                ? proximity
                : 0;
        }

        /// <summary>
        /// Builds turn-scoped colony-network proximity values for every unexplored Outer Rim planet.
        /// </summary>
        private void BuildColonizationAnchorProximities()
        {
            if (_colonizationAnchorProximitiesBuilt)
                return;

            _colonizationAnchorProximitiesBuilt = true;
            List<Planet> anchors = OwnedPlanets
                .Where(planet =>
                    IsFactionHeadquarters(planet)
                    || planet.IsColonized
                        && planet.GetParentOfType<PlanetSector>()?.SectorType
                            == PlanetSectorType.OuterRim
                )
                .ToList();
            if (anchors.Count == 0)
                return;

            List<(Planet Planet, double Distance)> distances = UnexploredPlanets
                .Where(planet =>
                    planet.GetParentOfType<PlanetSector>()?.SectorType == PlanetSectorType.OuterRim
                )
                .Select(planet => (planet, anchors.Min(anchor => anchor.GetRawDistanceTo(planet))))
                .ToList();
            double farthestDistance = distances
                .Select(candidate => candidate.Distance)
                .DefaultIfEmpty()
                .Max();
            foreach ((Planet candidate, double distance) in distances)
            {
                _colonizationAnchorProximities[candidate.InstanceID] =
                    farthestDistance > 0 ? 1 - Math.Min(1, distance / farthestDistance) : 1;
            }
        }

        /// <summary>
        /// Returns the containing system identifier for a planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The system identifier, or an empty string.</returns>
        public string GetPlanetSystemId(Planet planet)
        {
            return planet?.GetParentOfType<PlanetSector>()?.InstanceID ?? string.Empty;
        }

        /// <summary>
        /// Returns known enemy planets in a system.
        /// </summary>
        /// <param name="systemId">System instance identifier.</param>
        /// <returns>The ordered enemy planets.</returns>
        public IReadOnlyList<Planet> GetAttackCampaignPlanets(string systemId)
        {
            if (string.IsNullOrEmpty(systemId))
                return Array.Empty<Planet>();

            return GetOrAdd(
                _attackCampaignPlanetsBySystemId,
                systemId,
                () =>
                    EnemyPlanets
                        .Where(planet => GetPlanetSystemId(planet) == systemId)
                        .OrderBy(planet => planet.InstanceID, StringComparer.Ordinal)
                        .ToList()
            );
        }

        /// <summary>
        /// Returns all known planets in a system.
        /// </summary>
        /// <param name="systemId">System instance identifier.</param>
        /// <returns>The indexed known planets, or an empty collection.</returns>
        internal IReadOnlyList<Planet> GetKnownSystemPlanets(string systemId)
        {
            return
                !string.IsNullOrEmpty(systemId)
                && _knownPlanetsBySystemId.TryGetValue(systemId, out IReadOnlyList<Planet> planets)
                ? planets
                : Array.Empty<Planet>();
        }

        /// <summary>
        /// Returns the campaign planets associated with an attack target.
        /// </summary>
        /// <param name="targetPlanet">Primary attack target.</param>
        /// <returns>The ordered campaign planets.</returns>
        public IReadOnlyList<Planet> GetAttackCampaignPlanets(Planet targetPlanet)
        {
            if (targetPlanet == null)
                return Array.Empty<Planet>();

            List<Planet> targets = GetAttackCampaignPlanets(GetPlanetSystemId(targetPlanet))
                .ToList();
            if (
                IsEnemyPlanet(targetPlanet)
                && targets.All(planet => planet.InstanceID != targetPlanet.InstanceID)
            )
                targets.Add(targetPlanet);

            return targets;
        }

        /// <summary>
        /// Returns the faction's share of known planets in a system.
        /// </summary>
        /// <param name="systemId">System instance identifier.</param>
        /// <returns>A ratio from zero through one.</returns>
        public double GetOwnedSystemPresenceRatio(string systemId)
        {
            if (string.IsNullOrEmpty(systemId))
                return 0;

            List<Planet> systemPlanets = FactionViewPlanets
                .Where(planet => GetPlanetSystemId(planet) == systemId)
                .ToList();
            if (systemPlanets.Count == 0)
                return 0;

            return (double)systemPlanets.Count(IsOwnedPlanet) / systemPlanets.Count;
        }

        /// <summary>
        /// Returns the combined diplomacy rating of known active opposing officers in a system.
        /// </summary>
        /// <param name="systemId">The system to inspect.</param>
        /// <returns>The total known opposing diplomacy rating, counting each officer once.</returns>
        public double GetEnemyDiplomacyStrengthInSystem(string systemId)
        {
            if (string.IsNullOrEmpty(systemId))
                return 0;

            return GetOrAdd(
                _enemyDiplomacyStrengthsBySystemId,
                systemId,
                () =>
                    _knownPlanetsBySystemId.TryGetValue(systemId, out IReadOnlyList<Planet> planets)
                        ? planets
                            .SelectMany(GetKnownOfficers)
                            .Where(officer =>
                                _opposingFactionIds.Contains(officer.GetOwnerInstanceID())
                                && officer.IsEnabled
                                && !officer.IsCaptured
                                && !officer.IsKilled
                                && !officer.IsRetired
                                && officer.CanPerformMission(MissionTypeIDs.Diplomacy)
                            )
                            .GroupBy(officer => officer.InstanceID, StringComparer.Ordinal)
                            .Sum(group =>
                                (double)
                                    Math.Max(
                                        0,
                                        group.First().GetEffectiveRating(SkillRating.Diplomacy)
                                    )
                            )
                        : 0
            );
        }

        /// <summary>
        /// Returns the known enemy planet count in a system.
        /// </summary>
        /// <param name="systemId">System instance identifier.</param>
        /// <returns>The enemy planet count.</returns>
        public int GetEnemyPlanetCountInSystem(string systemId)
        {
            return GetAttackCampaignPlanets(systemId).Count;
        }

        /// <summary>
        /// Returns the combined strategic value of known enemy planets in a system.
        /// </summary>
        /// <param name="systemId">System instance identifier.</param>
        /// <returns>The combined strategic value.</returns>
        public double GetEnemySystemValue(string systemId)
        {
            return GetAttackCampaignPlanets(systemId).Sum(GetPlanetValue);
        }

        /// <summary>
        /// Returns the highest owned planet value.
        /// </summary>
        /// <returns>The highest owned planet value.</returns>
        public double GetHighestOwnedPlanetValue()
        {
            if (!_highestOwnedPlanetValue.HasValue)
            {
                _highestOwnedPlanetValue = OwnedPlanets
                    .Select(GetPlanetValue)
                    .DefaultIfEmpty()
                    .Max();
            }

            return _highestOwnedPlanetValue.Value;
        }

        /// <summary>
        /// Returns the highest known uncolonized planet value.
        /// </summary>
        /// <returns>The highest value.</returns>
        public double GetHighestKnownUncolonizedPlanetValue()
        {
            return KnownUncolonizedPlanets.Select(GetPlanetValue).DefaultIfEmpty().Max();
        }

        /// <summary>
        /// Returns the faction's popular support on a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The popular support value.</returns>
        public int GetFactionPopularSupport(Planet planet)
        {
            if (planet == null || _faction == null)
                return 0;

            return planet.GetPopularSupport(_faction.InstanceID);
        }

        /// <summary>
        /// Returns whether a colonized enemy planet has greater support for this faction than its owner.
        /// </summary>
        /// <param name="planet">The known planet.</param>
        /// <returns>True when local support favors this faction over the controlling enemy.</returns>
        public bool HasSupportAdvantage(Planet planet)
        {
            string ownerId = planet?.GetOwnerInstanceID();
            return planet?.IsColonized == true
                && !string.IsNullOrEmpty(ownerId)
                && ownerId != _faction?.InstanceID
                && GetFactionPopularSupport(planet) > planet.GetPopularSupport(ownerId);
        }

        /// <summary>
        /// Returns whether removing a known enemy garrison can exploit favorable popular support.
        /// </summary>
        /// <param name="planet">The known enemy planet.</param>
        /// <returns>True when an enemy garrison holds a colonized planet against greater friendly support.</returns>
        public bool HasSupportBombardmentOpportunity(Planet planet)
        {
            return HasSupportAdvantage(planet) && GetDefendingRegimentCount(planet) > 0;
        }

        /// <summary>
        /// Returns the known support leverage gained by capturing a planet.
        /// </summary>
        /// <param name="planet">The prospective attack target.</param>
        /// <returns>The target and follow-on planets exposed by the resulting support shift.</returns>
        public int GetOffensiveSupportLeverage(Planet planet)
        {
            if (planet == null || _faction == null)
                return 0;

            return GetOrAdd(
                _offensiveSupportLeverage,
                planet.InstanceID,
                () => CalculateSupportLeverage(planet, _faction.InstanceID)
            );
        }

        /// <summary>
        /// Returns the known sector-wide support risk created by losing an owned planet.
        /// </summary>
        /// <param name="planet">The owned planet being evaluated.</param>
        /// <returns>The target and follow-on planets exposed to the opposing faction.</returns>
        public int GetDefensiveSupportRisk(Planet planet)
        {
            if (planet == null || _faction == null || _game == null)
                return 0;

            return GetOrAdd(
                _defensiveSupportRisks,
                planet.InstanceID,
                () => CalculateSupportLeverage(planet, GetLeadingOpposingFactionId(planet))
            );
        }

        /// <summary>
        /// Returns the opposing faction with the greatest known support on a planet.
        /// </summary>
        /// <param name="planet">The planet being evaluated.</param>
        /// <returns>The leading opposing faction identifier, or null when none exists.</returns>
        private string GetLeadingOpposingFactionId(Planet planet)
        {
            string leadingFactionId = null;
            int leadingSupport = int.MinValue;
            foreach (string factionId in _opposingFactionIds)
            {
                int support = planet.GetPopularSupport(factionId);
                if (support <= leadingSupport)
                    continue;

                leadingFactionId = factionId;
                leadingSupport = support;
            }

            return leadingFactionId;
        }

        /// <summary>
        /// Calculates how many known planets a change of control places within one support shift
        /// of the beneficiary's ownership threshold.
        /// </summary>
        /// <param name="planet">The planet whose control may change.</param>
        /// <param name="beneficiaryFactionId">The faction receiving the support shift.</param>
        /// <returns>The number of directly and indirectly exposed planets.</returns>
        private int CalculateSupportLeverage(Planet planet, string beneficiaryFactionId)
        {
            if (
                planet == null
                || string.IsNullOrEmpty(beneficiaryFactionId)
                || _game?.Config?.SupportShift == null
            )
                return 0;

            int leverage = 0;
            string ownerId = planet.GetOwnerInstanceID();
            int ownerSupport = string.IsNullOrEmpty(ownerId)
                ? 0
                : planet.GetPopularSupport(ownerId);
            if (
                ownerId != beneficiaryFactionId
                && planet.GetPopularSupport(beneficiaryFactionId) > ownerSupport
            )
                leverage++;

            string systemId = GetPlanetSystemId(planet);
            if (
                !_knownPlanetsBySystemId.TryGetValue(
                    systemId,
                    out IReadOnlyList<Planet> systemPlanets
                )
            )
                return leverage;

            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            int shift = _game.Config.SupportShift.GarrisonRemovalSupportShift;
            foreach (Planet candidate in systemPlanets)
            {
                if (
                    candidate.InstanceID == planet.InstanceID
                    || candidate.GetOwnerInstanceID() == beneficiaryFactionId
                    || _knownGarrisonedPlanetIds.Contains(candidate.InstanceID)
                )
                    continue;

                int support = candidate.GetPopularSupport(beneficiaryFactionId);
                if (support < threshold && support + shift >= threshold)
                    leverage++;
            }

            return leverage;
        }

        /// <summary>
        /// Returns the total building count on a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The building count.</returns>
        public int GetPlanetBuildingCount(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _planetBuildingCounts,
                planet.InstanceID,
                () => planet.GetAllBuildings().Count
            );
        }

        /// <summary>
        /// Returns the total count of one building type during this assessment, including unfinished buildings.
        /// </summary>
        /// <param name="planet">The planet whose attached buildings are counted.</param>
        /// <param name="buildingType">The building category to count.</param>
        /// <returns>The cached total building count, or zero for a missing planet.</returns>
        public int GetPlanetBuildingCount(Planet planet, BuildingType buildingType)
        {
            if (planet == null)
                return 0;

            var key = (planet, buildingType);
            if (!_planetBuildingTypeCounts.TryGetValue(key, out int count))
            {
                count = planet.GetTotalBuildingTypeCount(buildingType);
                _planetBuildingTypeCounts.Add(key, count);
            }
            return count;
        }

        /// <summary>
        /// Returns the buildings attached to a planet during this AI turn.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The planet's buildings.</returns>
        public IReadOnlyList<Building> GetPlanetBuildings(Planet planet)
        {
            if (planet == null)
                return Array.Empty<Building>();

            return GetOrAdd(_planetBuildings, planet.InstanceID, planet.GetAllBuildings);
        }

        /// <summary>
        /// Returns whether an owned manufacturable is present in a planetary production queue.
        /// </summary>
        /// <param name="manufacturable">The manufacturable to inspect.</param>
        /// <returns>True when the manufacturable is currently queued.</returns>
        public bool IsQueuedForManufacturing(IManufacturable manufacturable)
        {
            if (manufacturable == null || string.IsNullOrEmpty(manufacturable.InstanceID))
                return false;

            _queuedManufacturableIds ??= BuildQueuedManufacturableIds();
            return _queuedManufacturableIds.Contains(manufacturable.InstanceID);
        }

        /// <summary>
        /// Builds the turn-scoped index of owned queued manufacturables.
        /// </summary>
        /// <returns>The queued manufacturable identifiers.</returns>
        private HashSet<string> BuildQueuedManufacturableIds()
        {
            HashSet<string> queuedIds = new(StringComparer.Ordinal);
            foreach (Planet planet in OwnedPlanets)
            {
                foreach (List<IManufacturable> queue in planet.GetManufacturingQueue().Values)
                {
                    foreach (IManufacturable item in queue)
                    {
                        if (!string.IsNullOrEmpty(item?.InstanceID))
                            queuedIds.Add(item.InstanceID);
                    }
                }
            }

            return queuedIds;
        }

        /// <summary>
        /// Returns the regiments attached to a planet during this AI turn.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The planet's regiments.</returns>
        public IReadOnlyList<Regiment> GetPlanetRegiments(Planet planet)
        {
            if (planet == null)
                return Array.Empty<Regiment>();

            return GetOrAdd(
                _planetRegiments,
                planet.InstanceID,
                () => planet.GetAllRegiments().ToList()
            );
        }

        /// <summary>
        /// Returns the completed, stationary regiments directly controlling a planet for a faction.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="factionInstanceId">The controlling faction identifier.</param>
        /// <returns>The active garrison regiment count.</returns>
        public int GetActiveGarrisonCount(Planet planet, string factionInstanceId)
        {
            if (planet == null || string.IsNullOrEmpty(factionInstanceId))
                return 0;

            return GetOrAdd(
                _activeGarrisonCounts,
                (planet.InstanceID, factionInstanceId),
                () =>
                    GetPlanetRegiments(planet)
                        .Count(regiment =>
                            regiment.GetParent() == planet
                            && regiment.GetOwnerInstanceID() == factionInstanceId
                            && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                            && regiment.Movement == null
                        )
            );
        }

        /// <summary>
        /// Returns whether the AI faction would control a planet if no active regiment did.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True when faction support wins the configured ownership threshold.</returns>
        public bool HasFactionControlSupport(Planet planet)
        {
            if (planet == null || _faction == null)
                return false;

            int factionSupport = GetFactionPopularSupport(planet);
            int highestOtherSupport = _opposingFactionIds
                .Select(planet.GetPopularSupport)
                .DefaultIfEmpty()
                .Max();
            return factionSupport >= _game.Config.SupportShift.OwnershipTransferThreshold
                && factionSupport > highestOtherSupport;
        }

        /// <summary>
        /// Returns whether another faction would control an AI-owned planet without its garrison.
        /// </summary>
        /// <param name="planet">The AI-owned planet to inspect.</param>
        /// <returns>True when opposing support wins the configured ownership threshold.</returns>
        public bool HasEnemyControlSupport(Planet planet)
        {
            if (planet == null || _faction == null)
                return false;

            int factionSupport = GetFactionPopularSupport(planet);
            int threshold = _game.Config.SupportShift.OwnershipTransferThreshold;
            return _opposingFactionIds.Any(factionId =>
                planet.GetPopularSupport(factionId) >= threshold
                && planet.GetPopularSupport(factionId) > factionSupport
            );
        }

        /// <summary>
        /// Returns the starfighters attached to a planet during this AI turn.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The planet's starfighters.</returns>
        public IReadOnlyList<Starfighter> GetPlanetStarfighters(Planet planet)
        {
            if (planet == null)
                return Array.Empty<Starfighter>();

            return GetOrAdd(_planetStarfighters, planet.InstanceID, planet.GetAllStarfighters);
        }

        /// <summary>
        /// Evaluates an officer team's encounter risk using observed defenses and intelligence uncertainty.
        /// </summary>
        /// <param name="queries">The shared mission probability calculations.</param>
        /// <param name="context">The mission and participant roles to evaluate.</param>
        /// <returns>The uncertainty-adjusted mission odds, or null for an invalid mission.</returns>
        internal MissionOdds GetMissionOdds(MissionQueries queries, MissionContext context) =>
            GetCachedMissionOdds(queries, context, false);

        /// <summary>
        /// Reuses commander lookups against the unchanged observed graph for this faction turn.
        /// </summary>
        /// <param name="detector">The observed defending unit.</param>
        /// <param name="planet">The observed encounter planet.</param>
        /// <returns>The eligible commander, or null when none is present.</returns>
        internal Officer GetMissionDetectorCommander(ISceneNode detector, Planet planet)
        {
            if (detector == null || planet == null)
                return null;
            ISceneNode container = (ISceneNode)detector.GetParentOfType<Fleet>() ?? planet;
            var key = (container, detector.GetOwnerInstanceID(), detector.GetType());
            if (!_missionCommanders.TryGetValue(key, out Officer commander))
            {
                commander = Mission.GetDetectorCommander(detector, planet);
                _missionCommanders.Add(key, commander);
            }
            return commander;
        }

        /// <summary>
        /// Evaluates operational mission odds using the same defense uncertainty as officer-risk checks.
        /// </summary>
        /// <param name="queries">The shared mission probability calculations.</param>
        /// <param name="context">The mission and participant roles to evaluate.</param>
        /// <returns>The adjusted objective and foil odds without the detailed personnel-loss calculation.</returns>
        internal MissionOdds GetOperationalMissionOdds(
            MissionQueries queries,
            MissionContext context
        ) => GetCachedMissionOdds(queries, context, true);

        /// <summary>
        /// Evaluates an assembling team with the same defense uncertainty as an immediate mission.
        /// </summary>
        /// <param name="queries">The shared mission calculations.</param>
        /// <param name="context">The complete planned participant roles.</param>
        /// <param name="departure">The planet receiving the inbound personnel.</param>
        /// <param name="operationalOnly">Whether to omit detailed personnel-loss odds.</param>
        /// <param name="minimumOverallProbability">The success floor below which evaluation may stop.</param>
        /// <returns>The adjusted arrival-time estimate, or null when the team cannot assemble.</returns>
        internal MissionOdds GetMissionOddsAfterArrival(
            MissionQueries queries,
            MissionContext context,
            Planet departure,
            bool operationalOnly,
            double minimumOverallProbability = 0
        )
        {
            return GetCachedMissionOdds(
                queries,
                context,
                operationalOnly,
                minimumOverallProbability,
                departure
            );
        }

        /// <summary>
        /// Evaluates a team after projecting all participants onto a proposed departure planet.
        /// </summary>
        /// <param name="queries">The shared mission calculations.</param>
        /// <param name="context">The complete planned participant roles.</param>
        /// <param name="departure">The proposed common departure planet.</param>
        /// <param name="operationalOnly">Whether to omit detailed personnel-loss odds.</param>
        /// <param name="minimumOverallProbability">The success floor below which evaluation may stop.</param>
        /// <returns>The adjusted projected odds, or null when the team cannot assemble.</returns>
        internal MissionOdds GetMissionOddsFromDeparture(
            MissionQueries queries,
            MissionContext context,
            Planet departure,
            bool operationalOnly,
            double minimumOverallProbability = 0
        )
        {
            return GetCachedMissionOdds(
                queries,
                context,
                operationalOnly,
                minimumOverallProbability,
                departure,
                requireArrival: false
            );
        }

        /// <summary>
        /// Evaluates exact operational odds only while the required success floor is reachable.
        /// </summary>
        /// <param name="queries">The shared mission calculations.</param>
        /// <param name="context">The candidate team and objective.</param>
        /// <param name="minimumOverallProbability">The required overall success percentage.</param>
        /// <param name="odds">The complete adjusted odds when the floor is met.</param>
        /// <returns>True when the adjusted success probability meets the floor.</returns>
        internal bool TryGetOperationalMissionOdds(
            MissionQueries queries,
            MissionContext context,
            double minimumOverallProbability,
            out MissionOdds odds
        )
        {
            odds = GetCachedMissionOdds(queries, context, true, minimumOverallProbability);
            return odds != null;
        }

        /// <summary>
        /// Tests whether any subset of candidate decoys could meet the mission's success floor.
        /// </summary>
        /// <param name="queries">The shared mission probability calculations.</param>
        /// <param name="context">The fixed primary team and complete candidate-decoy pool.</param>
        /// <param name="minimumOverallProbability">The required adjusted success percentage.</param>
        /// <param name="departure">Optional common departure planet.</param>
        /// <param name="requireArrival">Whether participants must already be present or traveling there.</param>
        /// <returns>False only when the optimistic success bound misses the required floor.</returns>
        internal bool CanMeetOperationalMissionSuccess(
            MissionQueries queries,
            MissionContext context,
            double minimumOverallProbability,
            Planet departure = null,
            bool requireArrival = true
        )
        {
            Mission mission;
            bool valid = queries.TryCreateForecastMission(
                context,
                departure,
                requireArrival,
                out mission
            );
            if (!valid)
                return false;

            double? observed = queries
                .GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    GetMissionDetectors,
                    includePersonnelLoss: false,
                    minimumOverallProbability: minimumOverallProbability,
                    reusableDecoys: true
                )
                ?.OverallSuccessProbability;
            if (!observed.HasValue)
                return false;
            Planet target = context.Location as Planet;
            double weight = GetMissionDefenseWeight(target);
            if (weight <= 0)
                return observed.Value >= minimumOverallProbability;
            double baselineFloor = Math.Max(
                0,
                (minimumOverallProbability - (1d - weight) * observed.Value) / weight
            );
            double? baseline = queries
                .GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    GetMissionDefenseBaselineSource(context, target),
                    includePersonnelLoss: false,
                    minimumOverallProbability: baselineFloor,
                    reusableDecoys: true
                )
                ?.OverallSuccessProbability;
            return baseline.HasValue
                && Math.Min(
                    observed.Value,
                    (1d - weight) * observed.Value + weight * baseline.Value
                ) >= minimumOverallProbability;
        }

        /// <summary>
        /// Reuses evaluations of an unchanged mission team within this faction-turn assessment.
        /// </summary>
        /// <param name="queries">The shared mission probability calculations.</param>
        /// <param name="context">The mission and exact participant roles being evaluated.</param>
        /// <param name="operationalOnly">Whether personnel-loss calculations may be omitted.</param>
        /// <param name="minimumOverallProbability">The required success floor, or zero for an unbounded evaluation.</param>
        /// <param name="departure">Optional common departure planet.</param>
        /// <param name="requireArrival">Whether participants must already be present or traveling there.</param>
        /// <returns>The cached or newly calculated uncertainty-adjusted mission odds.</returns>
        private MissionOdds GetCachedMissionOdds(
            MissionQueries queries,
            MissionContext context,
            bool operationalOnly,
            double minimumOverallProbability = 0,
            Planet departure = null,
            bool requireArrival = true
        )
        {
            if (context == null)
                return null;
            var key = (
                Mission: (
                    MissionType: context.MissionTypeID,
                    Owner: context.OwnerInstanceId,
                    Location: context.Location,
                    Target: context.SelectedTarget,
                    Discipline: context.Discipline,
                    IsRepeating: context.IsRepeating
                ),
                Participants: GetMissionParticipantKey(context, departure, requireArrival),
                OperationalOnly: operationalOnly,
                Departure: departure,
                RequireArrival: requireArrival,
                Minimum: 0d
            );
            bool hasCachedOdds = _missionOdds.TryGetValue(key, out MissionOdds odds);
            if (!hasCachedOdds && minimumOverallProbability > 0)
            {
                var boundedKey = key;
                boundedKey.Minimum = minimumOverallProbability;
                hasCachedOdds = _missionOdds.TryGetValue(boundedKey, out odds);
            }
            if (!hasCachedOdds)
            {
                var riskKey = (
                    Encounter: (
                        key.Mission.Owner,
                        key.Mission.Location,
                        TargetOwner: context.SelectedTarget?.GetOwnerInstanceID(),
                        PlanetaryObjective: MissionDetection.UsesPlanetaryDetectors(
                            MissionEncounterPhase.PreObjective,
                            context.SelectedTarget
                        )
                    ),
                    key.Participants,
                    key.OperationalOnly,
                    key.Departure,
                    key.RequireArrival
                );
                bool sharesSabotageEncounters =
                    context.MissionTypeID == MissionTypeIDs.Sabotage
                    && context.SelectedTarget is IManufacturable;
                if (
                    sharesSabotageEncounters
                    && _sabotageEncounterRisks.TryGetValue(riskKey, out var risk)
                )
                {
                    Mission mission;
                    bool valid = queries.TryCreateForecastMission(
                        context,
                        departure,
                        requireArrival,
                        out mission
                    );
                    if (!valid)
                        return null;
                    double objectiveProbability = mission.GetObjectiveSuccessProbability(
                        mission.GetMainParticipants(),
                        _game,
                        context.Location as Planet,
                        context.SelectedTarget
                    );
                    odds = new MissionOdds(objectiveProbability, risk.Foil, risk.PersonnelLoss);
                }
                else
                {
                    odds = GetMissionOddsCore(
                        queries,
                        context,
                        operationalOnly,
                        minimumOverallProbability,
                        departure,
                        requireArrival
                    );
                    if (sharesSabotageEncounters && odds != null)
                        _sabotageEncounterRisks[riskKey] = (
                            odds.FoilProbability,
                            odds.PersonnelLossProbability
                        );
                }
                if (odds != null || minimumOverallProbability <= 0)
                    _missionOdds.Add(key, odds);
                else if (minimumOverallProbability > 0)
                {
                    key.Minimum = minimumOverallProbability;
                    _missionOdds.Add(key, null);
                }
            }
            return odds?.OverallSuccessProbability >= minimumOverallProbability ? odds : null;
        }

        /// <summary>
        /// Blends observed encounter odds toward an enemy's observed defense baseline as confidence declines.
        /// </summary>
        /// <param name="queries">The shared mission probability calculations.</param>
        /// <param name="context">The mission configuration to evaluate.</param>
        /// <param name="operationalOnly">Whether personnel-loss calculations may be omitted.</param>
        /// <param name="minimumOverallProbability">The required success floor, or zero for an unbounded evaluation.</param>
        /// <param name="departure">Optional common departure planet.</param>
        /// <param name="requireArrival">Whether participants must already be present or traveling there.</param>
        /// <returns>The adjusted mission odds, or null when the mission cannot be created.</returns>
        private MissionOdds GetMissionOddsCore(
            MissionQueries queries,
            MissionContext context,
            bool operationalOnly,
            double minimumOverallProbability = 0,
            Planet departure = null,
            bool requireArrival = true
        )
        {
            Mission mission;
            bool valid = queries.TryCreateForecastMission(
                context,
                departure,
                requireArrival,
                out mission
            );
            if (!valid)
                return null;

            MissionOdds observed;
            if (departure != null)
                observed = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    GetMissionDetectors,
                    !operationalOnly,
                    minimumOverallProbability
                );
            else if (operationalOnly)
            {
                observed = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    GetMissionDetectors,
                    includePersonnelLoss: false,
                    minimumOverallProbability: minimumOverallProbability
                );
                if (
                    observed != null
                    && !(observed.OverallSuccessProbability >= minimumOverallProbability)
                )
                    observed = null;
            }
            else
                observed = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    GetMissionDetectors,
                    includePersonnelLoss: true
                );
            if (
                observed == null
                || context?.Location is not Planet target
                || !IsEnemyPlanet(target)
            )
                return observed;

            double weight = GetMissionDefenseWeight(target);
            if (weight <= 0)
                return observed;
            var baselineSource = GetMissionDefenseBaselineSource(context, target);
            MissionOdds baseline;
            if (departure != null)
            {
                baseline = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    baselineSource,
                    !operationalOnly,
                    Math.Max(
                        0,
                        (
                            minimumOverallProbability
                            - (1 - weight) * observed.OverallSuccessProbability
                        ) / weight
                    )
                );
                if (baseline == null && minimumOverallProbability > 0)
                    return null;
            }
            else if (operationalOnly)
            {
                double baselineFloor = Math.Max(
                    0,
                    (minimumOverallProbability - (1d - weight) * observed.OverallSuccessProbability)
                        / weight
                );
                baseline = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    baselineSource,
                    includePersonnelLoss: false,
                    minimumOverallProbability: baselineFloor
                );
                if (baseline == null || !(baseline.OverallSuccessProbability >= baselineFloor))
                    return null;
            }
            else
                baseline = queries.GetMissionOddsForValidatedMission(
                    context,
                    mission,
                    baselineSource,
                    includePersonnelLoss: true
                );
            if (baseline == null)
                return observed;

            return new MissionOdds(
                observed.ObjectiveSuccessProbability,
                observed.FoilProbability
                    + weight * Math.Max(0, baseline.FoilProbability - observed.FoilProbability),
                observed.PersonnelLossProbability
                    + weight
                        * Math.Max(
                            0,
                            baseline.PersonnelLossProbability - observed.PersonnelLossProbability
                        )
            );
        }

        /// <summary>
        /// Returns the defense-uncertainty weight used by complete and bounded mission evaluations.
        /// </summary>
        /// <param name="target">The observed mission target.</param>
        /// <returns>The baseline weight from zero through one.</returns>
        private double GetMissionDefenseWeight(Planet target)
        {
            if (target == null || !IsEnemyPlanet(target))
                return 0;
            int fullWeightTicks = _game
                .Config
                .AI
                .MissionPlanning
                .MissionDefenseIntelFullWeightTicks;
            if (fullWeightTicks <= 0)
                return 0;
            PlanetIntelligenceCategory defenseCategories =
                PlanetIntelligenceCategory.GroundForces
                | PlanetIntelligenceCategory.CapitalShips
                | PlanetIntelligenceCategory.Starfighters
                | PlanetIntelligenceCategory.Officers;
            return HasPlanetIntelligence(target, defenseCategories)
                ? Math.Clamp((double)GetPlanetIntelAge(target) / fullWeightTicks, 0, 1)
                : 1d;
        }

        /// <summary>
        /// Supplies the same observed reference defenses for complete and bounded evaluations.
        /// </summary>
        /// <param name="context">The mission whose target owner supplies the reference.</param>
        /// <param name="target">The observed mission destination.</param>
        /// <returns>The reference-defender provider.</returns>
        private Func<
            Mission,
            Planet,
            MissionEncounterPhase,
            ISceneNode,
            IReadOnlyList<ISceneNode>
        > GetMissionDefenseBaselineSource(MissionContext context, Planet target)
        {
            string enemyId =
                context.SelectedTarget?.GetOwnerInstanceID() ?? target.GetOwnerInstanceID();
            var key = (target, enemyId);
            if (_missionDefenseSources.TryGetValue(key, out var cached))
                return cached;
            Func<
                Mission,
                Planet,
                MissionEncounterPhase,
                ISceneNode,
                IReadOnlyList<ISceneNode>
            > baselineSource = (mission, planet, phase, objective) =>
            {
                if (planet?.InstanceID != target.InstanceID)
                    return GetMissionDetectors(mission, planet, phase, objective);
                bool orbital = !MissionDetection.UsesPlanetaryDetectors(phase, objective);
                if (
                    orbital
                    && phase != MissionEncounterPhase.PreObjective
                    && _missionDetectionBlockerPlanetIds.Contains(planet.InstanceID)
                )
                    return Array.Empty<ISceneNode>();
                return GetMissionDefenseBaseline(enemyId, orbital);
            };
            _missionDefenseSources.Add(key, baselineSource);
            return baselineSource;
        }

        /// <summary>
        /// Retains the strongest observed ground and orbital detection groups for each opposing faction.
        /// </summary>
        private void BuildMissionDefenseBaselines()
        {
            if (_game == null)
                return;
            MissionQueries queries = new(_game, GetMissionDetectorCommander);
            foreach (bool orbital in new[] { false, true })
            {
                Dictionary<string, List<ISceneNode>> index = orbital
                    ? _planetMissionFleetDetectors
                    : _planetMissionDetectors;
                foreach (
                    List<ISceneNode> detectors in index
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => pair.Value)
                )
                foreach (
                    IGrouping<string, ISceneNode> group in detectors.GroupBy(detector =>
                        detector.GetOwnerInstanceID()
                    )
                )
                {
                    if (string.IsNullOrEmpty(group.Key) || group.Key == _faction.InstanceID)
                        continue;
                    IReadOnlyList<ISceneNode> candidate = group.ToList();
                    long candidateStrength = GetMissionDefenseStrength(queries, candidate);
                    if (candidateStrength <= 0)
                        continue;
                    (string, bool) key = (group.Key, orbital);
                    if (
                        !_missionDefenseBaselines.TryGetValue(key, out var existing)
                        || candidateStrength > existing.Strength
                        || candidateStrength == existing.Strength
                            && (
                                candidate.Count > existing.Detectors.Count
                                || candidate.Count == existing.Detectors.Count
                                    && GetMissionDefenseCommanderCombat(candidate)
                                        > GetMissionDefenseCommanderCombat(existing.Detectors)
                            )
                    )
                        _missionDefenseBaselines[key] = (candidate, candidateStrength);
                }
            }
        }

        /// <summary>
        /// Totals the same defender contributions used by mission detection rolls.
        /// </summary>
        /// <param name="queries">The mission probability calculations.</param>
        /// <param name="detectors">The observed group to rank.</param>
        /// <returns>The group's combined detection pressure.</returns>
        private static long GetMissionDefenseStrength(
            MissionQueries queries,
            IReadOnlyList<ISceneNode> detectors
        ) => detectors.Sum(detector => (long)queries.GetMissionDetectorStrength(detector));

        /// <summary>
        /// Breaks equal detection-pressure ties using the observed commanders' confrontation ratings.
        /// </summary>
        /// <param name="detectors">The reference group to inspect.</param>
        /// <returns>The total Combat rating of distinct eligible commanders.</returns>
        private static int GetMissionDefenseCommanderCombat(IReadOnlyList<ISceneNode> detectors) =>
            detectors
                .Select(detector =>
                    Mission.GetDetectorCommander(detector, detector.GetParentOfType<Planet>())
                )
                .Where(commander => commander != null)
                .Distinct()
                .Sum(commander => commander.GetEffectiveRating(SkillRating.Combat));

        /// <summary>
        /// Returns an observed enemy reference group or a configured detached fallback.
        /// </summary>
        /// <param name="enemyId">The opposing faction being estimated.</param>
        /// <param name="orbital">Whether orbital rather than planetary detectors are required.</param>
        /// <returns>The assessment-local reference detectors, never attached to the active game.</returns>
        private IReadOnlyList<ISceneNode> GetMissionDefenseBaseline(string enemyId, bool orbital)
        {
            (string, bool) key = (enemyId, orbital);
            if (_missionDefenseBaselines.TryGetValue(key, out var baseline))
                return baseline.Detectors;
            IReadOnlyList<ISceneNode> detectors = CreateMissionDefenseFallback(enemyId, orbital);
            _missionDefenseBaselines[key] = (detectors, 0);
            return detectors;
        }

        /// <summary>
        /// Builds a detached defense case only when no observed group can supply that estimate.
        /// </summary>
        /// <param name="enemyId">The opposing faction represented by the case.</param>
        /// <param name="orbital">Whether the case needs capital ships instead of regiments.</param>
        /// <returns>The configured detectors with a local ranked commander.</returns>
        private IReadOnlyList<ISceneNode> CreateMissionDefenseFallback(string enemyId, bool orbital)
        {
            GameConfig.AIMissionPlanningConfig config = _game.Config.AI.MissionPlanning;
            int count = orbital
                ? config.MissionDefenseFallbackOrbitalDetectorCount
                : config.MissionDefenseFallbackGroundDetectorCount;
            if (count <= 0)
                return Array.Empty<ISceneNode>();
            Planet planet = new()
            {
                InstanceID = "mission-defense-" + enemyId,
                OwnerInstanceID = enemyId,
                IsColonized = true,
            };
            Fleet fleet = null;
            if (orbital)
            {
                fleet = new Fleet
                {
                    InstanceID = planet.InstanceID + "-fleet",
                    OwnerInstanceID = enemyId,
                };
                fleet.SetParent(planet);
                planet.AddChild(fleet);
            }
            List<ISceneNode> detectors = new();
            for (int index = 0; index < count; index++)
            {
                string id = planet.InstanceID + "-detector-" + index;
                ISceneNode detector = orbital
                    ? new CapitalShip
                    {
                        InstanceID = id,
                        OwnerInstanceID = enemyId,
                        DetectionRating = config.MissionDefenseFallbackDetectionRating,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    }
                    : new Regiment
                    {
                        InstanceID = id,
                        OwnerInstanceID = enemyId,
                        DetectionRating = config.MissionDefenseFallbackDetectionRating,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    };
                ISceneNode parent = (ISceneNode)fleet ?? planet;
                detector.SetParent(parent);
                parent.AddChild(detector);
                detectors.Add(detector);
            }
            Officer commander = new()
            {
                InstanceID = planet.InstanceID + "-commander",
                OwnerInstanceID = enemyId,
                CurrentRank = orbital ? OfficerRank.Admiral : OfficerRank.General,
            };
            commander.SetBaseRating(
                SkillRating.Espionage,
                config.MissionDefenseFallbackCommanderEspionage
            );
            commander.SetBaseRating(
                SkillRating.Combat,
                config.MissionDefenseFallbackCommanderCombat
            );
            ISceneNode commandParent = orbital ? detectors[0] : planet;
            commander.SetParent(commandParent);
            commandParent.AddChild(commander);
            return detectors;
        }

        /// <summary>
        /// Returns the known units that can attempt to detect this faction's missions at a planet.
        /// </summary>
        /// <param name="mission">The faction mission being estimated.</param>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="phase">The encounter checkpoint.</param>
        /// <param name="objective">The observed objective whose container determines detector scope.</param>
        /// <returns>The detector candidates indexed for this AI turn.</returns>
        internal IReadOnlyList<ISceneNode> GetMissionDetectors(
            Mission mission,
            Planet planet,
            MissionEncounterPhase phase,
            ISceneNode objective
        )
        {
            if (
                mission == null
                || planet == null
                || mission.GetOwnerInstanceID() != _faction.InstanceID
            )
                return Array.Empty<ISceneNode>();

            bool planetaryEncounter = MissionDetection.UsesPlanetaryDetectors(phase, objective);
            if (planetaryEncounter)
            {
                if (
                    string.IsNullOrEmpty(planet.GetOwnerInstanceID())
                    || planet.GetOwnerInstanceID() == mission.GetOwnerInstanceID()
                )
                    return Array.Empty<ISceneNode>();
            }
            else if (
                phase != MissionEncounterPhase.PreObjective
                && (
                    !_missionHostileFleetPlanetIds.Contains(planet.InstanceID)
                    || _missionDetectionBlockerPlanetIds.Contains(planet.InstanceID)
                )
            )
                return Array.Empty<ISceneNode>();

            Dictionary<string, List<ISceneNode>> index = planetaryEncounter
                ? _planetMissionDetectors
                : _planetMissionFleetDetectors;
            return index.TryGetValue(planet.InstanceID, out List<ISceneNode> detectors)
                ? detectors
                : Array.Empty<ISceneNode>();
        }

        /// <summary>
        /// Indexes visible fighting forces and the detector candidates used by mission planning.
        /// </summary>
        /// <param name="includeMissionDetectors">Whether mission planners need detection groups this turn.</param>
        private void BuildVisibleForceIndex(bool includeMissionDetectors)
        {
            if (_factionView == null)
                return;

            IReadOnlyList<ISceneNode> visibleNodes = _factionView.GetChildren(recursive: true);
            List<CapitalShip> capitalShips = new List<CapitalShip>();
            Dictionary<string, List<Starfighter>> starfightersByCapitalShip = new Dictionary<
                string,
                List<Starfighter>
            >(StringComparer.Ordinal);

            foreach (ISceneNode node in visibleNodes)
            {
                switch (node)
                {
                    case Fleet fleet:
                        IndexHostileFleet(fleet);
                        break;
                    case Building building when includeMissionDetectors:
                        IndexMissionDetectionBlocker(building);
                        break;
                    case Starfighter starfighter:
                        if (starfighter.GetParentOfType<CapitalShip>() == null)
                        {
                            IndexHostilePlanetaryStarfighter(starfighter);
                            if (
                                includeMissionDetectors
                                && starfighter.GetParent() is Planet
                                && Mission.IsEligibleDetectorForOwner(
                                    starfighter,
                                    _faction.InstanceID
                                )
                            )
                                AddMissionDetectorCandidate(starfighter, false);
                        }
                        IndexMissionDetector(starfighter, starfightersByCapitalShip);
                        break;
                    case Regiment regiment when includeMissionDetectors:
                        if (
                            regiment.GetParent() is Planet
                            && Mission.IsEligibleDetectorForOwner(regiment, _faction.InstanceID)
                        )
                            AddMissionDetectorCandidate(regiment, false);
                        break;
                    case CapitalShip capitalShip:
                        capitalShips.Add(capitalShip);
                        break;
                }
            }

            foreach (List<Fleet> fleets in _hostileFleetsByPlanetId.Values)
                fleets.Sort(
                    (left, right) =>
                        StringComparer.Ordinal.Compare(left.InstanceID, right.InstanceID)
                );

            foreach (CapitalShip capitalShip in capitalShips)
            {
                Fleet fleet = capitalShip.GetParentOfType<Fleet>();
                starfightersByCapitalShip.TryGetValue(
                    capitalShip.InstanceID,
                    out List<Starfighter> containedStarfighters
                );
                if (
                    fleet != null
                    && !string.IsNullOrEmpty(fleet.GetOwnerInstanceID())
                    && fleet.GetOwnerInstanceID() != _faction.InstanceID
                )
                {
                    IndexFleetComposition(
                        fleet,
                        capitalShip,
                        containedStarfighters != null
                            ? containedStarfighters
                            : Array.Empty<Starfighter>(),
                        includeProjected: false
                    );
                }

                if (
                    !includeMissionDetectors
                    || fleet == null
                    || fleet.GetOwnerInstanceID() == _faction.InstanceID
                    || fleet.Movement != null
                )
                    continue;

                if (Mission.IsEligibleDetectorForOwner(capitalShip, _faction.InstanceID))
                    AddMissionDetectorCandidate(capitalShip, true);
                if (containedStarfighters != null)
                {
                    foreach (Starfighter starfighter in containedStarfighters)
                        AddMissionDetectorCandidate(starfighter, true);
                }
            }
        }

        /// <summary>
        /// Indexes projected owned-fleet composition and inbound threats at owned planets.
        /// </summary>
        private void BuildFleetCompositionIndex()
        {
            if (_game == null || _faction == null)
                return;

            HashSet<string> ownedFleetIds = OwnedFleets
                .Select(fleet => fleet.InstanceID)
                .ToHashSet(StringComparer.Ordinal);
            List<CapitalShip> capitalShips = new List<CapitalShip>();
            Dictionary<string, List<Starfighter>> starfightersByCapitalShip = new Dictionary<
                string,
                List<Starfighter>
            >(StringComparer.Ordinal);

            foreach (
                ISceneNode node in _game.Galaxy.GetChildren(recursive: true, includeDisabled: true)
            )
            {
                if (node is Fleet hostileFleet)
                {
                    Planet planet = hostileFleet.GetParentOfType<Planet>();
                    if (
                        hostileFleet.Movement != null
                        && hostileFleet.GetOwnerInstanceID() != _faction.InstanceID
                        && planet?.GetOwnerInstanceID() == _faction.InstanceID
                    )
                        AddIndexedValue(_hostileFleetsByPlanetId, planet.InstanceID, hostileFleet);
                    continue;
                }

                if (node.GetOwnerInstanceID() != _faction.InstanceID)
                    continue;

                if (node is CapitalShip capitalShip)
                {
                    Fleet fleet = capitalShip.GetParentOfType<Fleet>();
                    if (fleet != null && ownedFleetIds.Contains(fleet.InstanceID))
                        capitalShips.Add(capitalShip);
                }
                else if (node is Starfighter starfighter)
                {
                    CapitalShip parentShip = starfighter.GetParentOfType<CapitalShip>();
                    Fleet fleet = parentShip?.GetParentOfType<Fleet>();
                    if (fleet != null && ownedFleetIds.Contains(fleet.InstanceID))
                        AddIndexedValue(
                            starfightersByCapitalShip,
                            parentShip.InstanceID,
                            starfighter
                        );
                }
            }

            foreach (CapitalShip capitalShip in capitalShips)
            {
                Fleet fleet = capitalShip.GetParentOfType<Fleet>();
                starfightersByCapitalShip.TryGetValue(
                    capitalShip.InstanceID,
                    out List<Starfighter> starfighters
                );
                IndexFleetComposition(
                    fleet,
                    capitalShip,
                    starfighters != null ? starfighters : Array.Empty<Starfighter>(),
                    includeProjected: true
                );
            }
        }

        /// <summary>
        /// Adds one ready hostile planetary fighter to the composition indexes.
        /// </summary>
        /// <param name="starfighter">The visible fighter to inspect.</param>
        private void IndexHostilePlanetaryStarfighter(Starfighter starfighter)
        {
            Planet planet = starfighter.GetParentOfType<Planet>();
            if (
                planet == null
                || starfighter.ManufacturingStatus != ManufacturingStatus.Complete
                || starfighter.Movement != null
                || string.IsNullOrEmpty(starfighter.GetOwnerInstanceID())
                || starfighter.GetOwnerInstanceID() == _faction.InstanceID
            )
                return;

            string planetId = planet.InstanceID;
            AddIndexedAmount(
                _hostilePlanetaryStarfighterFirepowerByPlanetId,
                planetId,
                SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstStarfighters(
                    starfighter
                )
            );
            AddIndexedAmount(_hostilePlanetaryStarfighterCountByPlanetId, planetId, 1);
        }

        /// <summary>
        /// Adds one visible capital-ship group's composition values to its fleet aggregates.
        /// </summary>
        /// <param name="fleet">The containing fleet.</param>
        /// <param name="capitalShip">The capital ship.</param>
        /// <param name="starfighters">The carried starfighters.</param>
        /// <param name="includeProjected">Whether to populate committed-unit aggregates.</param>
        private void IndexFleetComposition(
            Fleet fleet,
            CapitalShip capitalShip,
            IReadOnlyList<Starfighter> starfighters,
            bool includeProjected
        )
        {
            string fleetId = fleet.InstanceID;
            bool isReady =
                capitalShip.ManufacturingStatus == ManufacturingStatus.Complete
                && capitalShip.Movement == null
                && (capitalShip.MaxHullStrength <= 0 || capitalShip.CurrentHullStrength > 0);
            bool isProjected =
                capitalShip.ManufacturingStatus != ManufacturingStatus.Complete
                || capitalShip.MaxHullStrength <= 0
                || capitalShip.CurrentHullStrength > 0;

            if (
                includeProjected
                && capitalShip.IsEnabled
                && capitalShip.ManufacturingStatus == ManufacturingStatus.Complete
                && capitalShip.Movement == null
            )
            {
                var availability = _fleetDriveAvailability.GetValueOrDefault(fleetId);
                int rating = capitalShip.GetOperationalHyperdrive();
                if (rating > 0)
                    availability.MobileRating = Math.Max(availability.MobileRating, rating);
                else if (MovementQueries.HasDisabledHyperdrives(capitalShip))
                    availability.Damaged = true;
                else
                    availability.Stationary = true;
                _fleetDriveAvailability[fleetId] = availability;
            }

            int capitalFirepower = 0;
            int fighterFirepower = 0;
            if (isReady || includeProjected && isProjected)
            {
                capitalFirepower =
                    SpaceCombatStrengthCalculator.GetCapitalShipFirepowerAgainstCapitalShips(
                        capitalShip
                    );
                fighterFirepower = GetCapitalShipFirepowerAgainstStarfighters(capitalShip);
            }
            if (isReady)
            {
                AddIndexedAmount(_readyCapitalFirepowerByFleetId, fleetId, capitalFirepower);
                AddIndexedAmount(_readyStarfighterFirepowerByFleetId, fleetId, fighterFirepower);
            }

            if (includeProjected && isProjected)
            {
                AddIndexedAmount(_projectedCapitalFirepowerByFleetId, fleetId, capitalFirepower);
                AddIndexedAmount(
                    _projectedStarfighterFirepowerByFleetId,
                    fleetId,
                    fighterFirepower
                );
                if (IsArmedEscort(capitalShip))
                    AddIndexedAmount(_projectedArmedEscortCountByFleetId, fleetId, 1);
                if (capitalShip.HasGravityWell)
                    AddIndexedAmount(_projectedInterdictionCountByFleetId, fleetId, 1);
            }

            foreach (Starfighter starfighter in starfighters)
            {
                if (
                    isReady
                    && starfighter.ManufacturingStatus == ManufacturingStatus.Complete
                    && starfighter.Movement == null
                )
                {
                    AddIndexedAmount(
                        _readyCapitalFirepowerByFleetId,
                        fleetId,
                        SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstCapitalShips(
                            starfighter
                        )
                    );
                    AddIndexedAmount(
                        _readyStarfighterFirepowerByFleetId,
                        fleetId,
                        SpaceCombatStrengthCalculator.GetStarfighterFirepowerAgainstStarfighters(
                            starfighter
                        )
                    );
                    AddIndexedAmount(_readyStarfighterCountByFleetId, fleetId, 1);
                }

                if (includeProjected && isProjected)
                {
                    AddIndexedAmount(
                        _projectedCapitalFirepowerByFleetId,
                        fleetId,
                        SpaceCombatStrengthCalculator.GetProjectedStarfighterFirepowerAgainstCapitalShips(
                            starfighter
                        )
                    );
                    AddIndexedAmount(
                        _projectedStarfighterFirepowerByFleetId,
                        fleetId,
                        SpaceCombatStrengthCalculator.GetProjectedStarfighterFirepowerAgainstStarfighters(
                            starfighter
                        )
                    );
                }
            }
        }

        /// <summary>
        /// Adds an amount to an integer index entry.
        /// </summary>
        /// <param name="index">The index to update.</param>
        /// <param name="key">The entry key.</param>
        /// <param name="amount">The amount to add.</param>
        private static void AddIndexedAmount(IDictionary<string, int> index, string key, int amount)
        {
            index.TryGetValue(key, out int current);
            index[key] = current + amount;
        }

        /// <summary>
        /// Returns an indexed integer or zero when the key is unavailable.
        /// </summary>
        /// <param name="index">The index to read.</param>
        /// <param name="key">The entry key.</param>
        /// <returns>The indexed value.</returns>
        private static int GetIndexedAmount(IReadOnlyDictionary<string, int> index, string key)
        {
            return !string.IsNullOrEmpty(key) && index.TryGetValue(key, out int value) ? value : 0;
        }

        /// <summary>
        /// Indexes a visible hostile fleet by its known planet.
        /// </summary>
        /// <param name="fleet">The visible fleet to inspect.</param>
        private void IndexHostileFleet(Fleet fleet)
        {
            Planet planet = fleet.GetParentOfType<Planet>();
            if (
                planet != null
                && _knownPlanets.ContainsKey(planet.InstanceID)
                && !string.IsNullOrEmpty(fleet.GetOwnerInstanceID())
                && fleet.GetOwnerInstanceID() != _faction.InstanceID
            )
            {
                AddIndexedValue(_hostileFleetsByPlanetId, planet.InstanceID, fleet);
                _knownHostileFleetPlanetIds.Add(planet.InstanceID);
                if (fleet.Movement != null)
                {
                    (string PlanetId, string OwnerId) key = (
                        planet.InstanceID,
                        fleet.GetOwnerInstanceID()
                    );
                    _knownIncomingHostileFleetStrengthsByOwner.TryGetValue(
                        key,
                        out int currentOwnerStrength
                    );
                    int strength = (int)
                        Math.Min(
                            int.MaxValue,
                            (long)currentOwnerStrength + Math.Max(0, fleet.GetCombatValue())
                        );
                    _knownIncomingHostileFleetStrengthsByOwner[key] = strength;
                    if (
                        !_knownIncomingHostileFleetStrengths.TryGetValue(
                            planet.InstanceID,
                            out int currentStrength
                        )
                        || strength > currentStrength
                    )
                        _knownIncomingHostileFleetStrengths[planet.InstanceID] = strength;
                }
                if (fleet.Movement == null)
                    _missionHostileFleetPlanetIds.Add(planet.InstanceID);
            }
        }

        /// <summary>
        /// Indexes a completed friendly building that suppresses approach encounters.
        /// </summary>
        /// <param name="building">The visible building to inspect.</param>
        private void IndexMissionDetectionBlocker(Building building)
        {
            Planet planet = building.GetParentOfType<Planet>();
            if (
                planet != null
                && _knownPlanets.ContainsKey(planet.InstanceID)
                && building.IsDetectionBlocker
                && building.OwnerInstanceID == _faction.InstanceID
                && building.ManufacturingStatus == ManufacturingStatus.Complete
                && building.Movement == null
            )
                _missionDetectionBlockerPlanetIds.Add(planet.InstanceID);
        }

        /// <summary>
        /// Indexes a visible mission detector by its location.
        /// </summary>
        /// <param name="detector">The visible detector to inspect.</param>
        /// <param name="detectorsByCapitalShip">Contained detectors grouped by capital ship.</param>
        /// <typeparam name="T">The detector unit type.</typeparam>
        private void IndexMissionDetector<T>(
            T detector,
            IDictionary<string, List<T>> detectorsByCapitalShip
        )
            where T : ISceneNode
        {
            if (!Mission.IsEligibleDetectorForOwner(detector, _faction.InstanceID))
                return;

            CapitalShip capitalShip = detector.GetParentOfType<CapitalShip>();
            if (capitalShip != null)
                AddIndexedValue(detectorsByCapitalShip, capitalShip.InstanceID, detector);
        }

        /// <summary>
        /// Adds a value to an index entry while preserving traversal order.
        /// </summary>
        /// <param name="index">The index to update.</param>
        /// <param name="key">The entry key.</param>
        /// <param name="value">The value to append.</param>
        /// <typeparam name="T">The indexed value type.</typeparam>
        private static void AddIndexedValue<T>(
            IDictionary<string, List<T>> index,
            string key,
            T value
        )
        {
            if (!index.TryGetValue(key, out List<T> values))
            {
                values = new List<T>();
                index.Add(key, values);
            }

            values.Add(value);
        }

        /// <summary>
        /// Adds an eligible detector to its known planet's index entry.
        /// </summary>
        /// <param name="candidate">The detector to index.</param>
        /// <param name="isFleetDetector">Whether the detector is contained by a fleet.</param>
        private void AddMissionDetectorCandidate(ISceneNode candidate, bool isFleetDetector)
        {
            Planet planet = candidate?.GetParentOfType<Planet>();
            if (planet == null || !_knownPlanets.ContainsKey(planet.InstanceID))
                return;

            if (isFleetDetector)
                AddIndexedValue(_planetMissionFleetDetectors, planet.InstanceID, candidate);
            else
                AddIndexedValue(_planetMissionDetectors, planet.InstanceID, candidate);
        }

        /// <summary>
        /// Returns a planet's production facility count during this AI turn.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="manufacturingType">The manufacturing category to count.</param>
        /// <returns>The number of matching production facilities.</returns>
        public int GetPlanetProductionFacilityCount(
            Planet planet,
            ManufacturingType manufacturingType
        )
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _planetProductionFacilityCounts,
                (planet.InstanceID, manufacturingType),
                () => planet.GetProductionFacilityCount(manufacturingType)
            );
        }

        /// <summary>
        /// Returns a planet's production rate during this AI turn.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="manufacturingType">The manufacturing category to evaluate.</param>
        /// <returns>The matching production rate.</returns>
        public double GetPlanetProductionRate(Planet planet, ManufacturingType manufacturingType)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _planetProductionRates,
                (planet.InstanceID, manufacturingType),
                () => planet.GetProductionRate(manufacturingType)
            );
        }

        /// <summary>
        /// Selects one leading completed-production planet per lane for local espionage coverage.
        /// </summary>
        /// <returns>Distinct owned hubs, with a shared planet occupying only one coverage slot.</returns>
        public IReadOnlyList<Planet> GetManufacturingEspionagePlanets()
        {
            return _manufacturingEspionagePlanets ??= Enum.GetValues(typeof(ManufacturingType))
                .Cast<ManufacturingType>()
                .Where(type => type != ManufacturingType.None)
                .Select(type =>
                    OwnedPlanets
                        .Where(planet =>
                            planet.IsColonized
                            && !planet.IsDestroyed
                            && GetPlanetProductionRate(planet, type) > 0
                        )
                        .OrderByDescending(planet => GetPlanetProductionRate(planet, type))
                        .ThenBy(planet => planet.InstanceID, StringComparer.Ordinal)
                        .FirstOrDefault()
                )
                .Where(planet => planet != null)
                .Distinct()
                .ToArray();
        }

        /// <summary>
        /// Returns officers known to be present at a planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The known officers.</returns>
        public IEnumerable<Officer> GetKnownOfficers(Planet planet)
        {
            return planet?.GetChildren<Officer>(recursive: true) ?? Enumerable.Empty<Officer>();
        }

        /// <summary>
        /// Returns an owned planet from the turn-scoped ownership index.
        /// </summary>
        /// <param name="instanceId">The planet instance identifier.</param>
        /// <returns>The owned planet, or null when the identifier is not owned.</returns>
        internal Planet GetOwnedPlanet(string instanceId)
        {
            return
                !string.IsNullOrEmpty(instanceId)
                && _ownedPlanetsById.TryGetValue(instanceId, out Planet planet)
                ? planet
                : null;
        }

        /// <summary>
        /// Returns the active defending regiment count on a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The regiment count.</returns>
        public int GetDefendingRegimentCount(Planet planet)
        {
            string ownerId = planet?.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(ownerId))
                return 0;

            return planet
                .GetAllRegiments()
                .Count(regiment =>
                    regiment.GetOwnerInstanceID() == ownerId
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                );
        }

        /// <summary>
        /// Returns planetary defense strength.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The defense strength.</returns>
        public int GetPlanetDefenseStrength(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(_planetDefenseStrengths, planet.InstanceID, planet.GetDefenseStrength);
        }

        /// <summary>
        /// Returns completed defending regiment strength on a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The defending regiment strength.</returns>
        public int GetDefendingRegimentDefenseStrength(Planet planet)
        {
            if (planet == null || _game?.Config == null)
                return 0;

            int leadershipBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                planet.GetAllOfficers(),
                OfficerRank.General,
                planet.GetOwnerInstanceID(),
                _game.Config.Combat.PlanetaryAssault
            );
            return planet
                .GetAllRegiments()
                .Where(regiment =>
                    regiment.GetOwnerInstanceID() == planet.GetOwnerInstanceID()
                    && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                    && regiment.Movement == null
                )
                .Sum(regiment => regiment.DefenseRating + leadershipBonus);
        }

        /// <summary>
        /// Reads live strength for friendly fleets on the planet, including fleets created during execution.
        /// </summary>
        /// <param name="planet">The planet whose defense is being checked.</param>
        /// <param name="excludedFleet">A fleet whose departure is being evaluated.</param>
        /// <returns>The remaining local orbital strength.</returns>
        internal int GetLiveOrbitalDefenseStrength(Planet planet, Fleet excludedFleet = null)
        {
            int strength = 0;
            foreach (Fleet candidate in planet.GetChildren<Fleet>())
            {
                if (
                    candidate != excludedFleet
                    && candidate.Movement == null
                    && candidate.GetOwnerInstanceID() == _faction.InstanceID
                )
                    strength += GetReadyFleetCombatValue(candidate);
            }
            return strength;
        }

        /// <summary>
        /// Returns friendly fleets at a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>Friendly fleets at the planet.</returns>
        public IReadOnlyList<Fleet> GetFriendlyFleets(Planet planet)
        {
            if (planet == null)
                return Array.Empty<Fleet>();

            return GetOrAdd(
                _friendlyFleetsByPlanetId,
                planet.InstanceID,
                () =>
                    planet
                        .GetChildren<Fleet>()
                        .Where(fleet => fleet.GetOwnerInstanceID() == _faction?.InstanceID)
                        .OrderBy(fleet => fleet.InstanceID)
                        .ToList()
            );
        }

        /// <summary>
        /// Returns whether a fleet is committed to headquarters defense.
        /// </summary>
        /// <param name="planet">Headquarters planet to inspect.</param>
        /// <returns>True when a fleet is committed.</returns>
        public bool HasCommittedHeadquartersFleet(Planet planet)
        {
            if (!IsFactionHeadquarters(planet))
                return false;

            return GetFriendlyFleets(planet)
                .Any(fleet => fleet.GetChildren<CapitalShip>().Count > 0);
        }

        /// <summary>
        /// Returns the strongest committed headquarters defense.
        /// </summary>
        /// <param name="planet">Headquarters planet to inspect.</param>
        /// <returns>The committed defense strength.</returns>
        public int GetCommittedHeadquartersDefenseStrength(Planet planet)
        {
            if (!IsPriorityDefensePlanet(planet))
                return 0;

            return OwnedFleets
                .Where(fleet =>
                    GetFleetPlanet(fleet)?.InstanceID == planet.InstanceID
                    || fleet.Order?.OrderType == FleetOrderType.Defend
                        && fleet.Order.TargetPlanetId == planet.InstanceID
                        && fleet.Movement != null
                )
                .Sum(GetFleetCombatValue);
        }

        /// <summary>
        /// Returns the strongest hostile fleet visible to the faction.
        /// </summary>
        /// <returns>The hostile fleet strength.</returns>
        internal int GetStrongestKnownHostileFleetStrength()
        {
            if (!_strongestKnownHostileFleetStrength.HasValue)
            {
                _strongestKnownHostileFleetStrength = FactionViewPlanets
                    .SelectMany(planet => GetHostileFleets(planet))
                    .Select(GetFleetCombatValue)
                    .DefaultIfEmpty()
                    .Max();
            }

            return _strongestKnownHostileFleetStrength.Value;
        }

        /// <summary>
        /// Returns the faction's total fleet combat strength.
        /// </summary>
        /// <returns>Total fleet combat strength.</returns>
        internal int GetTotalFleetCombatStrength()
        {
            if (!_totalFleetCombatStrength.HasValue)
                _totalFleetCombatStrength = OwnedFleets.Sum(GetFleetCombatValue);

            return _totalFleetCombatStrength.Value;
        }

        /// <summary>
        /// Returns whether an owned planet has enough active shield generators to block a
        /// planetary assault under the configured combat rules.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True when the active shield count meets the configured limit.</returns>
        public bool HasFullShields(Planet planet)
        {
            if (!IsOwnedPlanet(planet) || _game?.Config == null)
                return false;

            int requiredCount = _game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit;
            return requiredCount > 0
                && GetPlanetBuildings(planet)
                    .Count(building =>
                        building.GetOwnerInstanceID() == _faction.InstanceID
                        && building.ManufacturingStatus == ManufacturingStatus.Complete
                        && building.Movement == null
                        && building.IsPlanetaryShieldGenerator()
                    ) >= requiredCount;
        }

        /// <summary>
        /// Returns hostile fleets at a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>Hostile fleets at the planet.</returns>
        public IReadOnlyList<Fleet> GetHostileFleets(Planet planet)
        {
            if (planet == null)
                return Array.Empty<Fleet>();

            return _hostileFleetsByPlanetId.TryGetValue(planet.InstanceID, out List<Fleet> fleets)
                ? fleets
                : Array.Empty<Fleet>();
        }

        /// <summary>
        /// Gets the first reported hostile arrival, accounting for the age of observed movements.
        /// </summary>
        /// <param name="planet">The threatened planet.</param>
        /// <returns>Zero for a fleet already in orbit, or null when no threat is known.</returns>
        internal int? GetFirstHostileArrivalTicks(Planet planet)
        {
            int? first = null;
            foreach (Fleet hostile in GetHostileFleets(planet))
            {
                if (hostile.GetOwnerInstanceID() == _faction.InstanceID)
                    continue;

                MovementState movement = hostile.Movement;
                int eta = movement?.TicksRemaining() ?? 0;
                if (movement is { IsObservation: true, ObservedAtTick: int observedAt })
                    eta = Math.Max(0, eta - Math.Max(0, _game.CurrentTick - observedAt));
                if (eta <= 0)
                    return 0;
                first = Math.Min(first ?? eta, eta);
            }
            return first;
        }

        /// <summary>
        /// Combines observed ready hostile forces at each incoming gravity-well fleet's arrival.
        /// </summary>
        /// <param name="planet">The planet whose known approaching forces are evaluated.</param>
        /// <returns>The strongest same-owner force available at a future trapping arrival.</returns>
        internal long GetKnownIncomingTrappingFleetStrength(Planet planet)
        {
            Planet knownPlanet = GetKnownPlanet(planet?.InstanceID);
            if (knownPlanet == null)
                return 0;

            List<(string Owner, int ArrivalTicks, int Strength, bool HasGravityWell)> forces =
                new();
            foreach (
                Fleet hostile in knownPlanet
                    .GetChildren<Fleet>()
                    .GroupBy(candidate => candidate.InstanceID, StringComparer.Ordinal)
                    .Select(group => group.Last())
            )
            {
                string owner = hostile.GetOwnerInstanceID();
                if (string.IsNullOrEmpty(owner) || owner == _faction.InstanceID)
                    continue;

                int arrivalTicks = 0;
                if (hostile.Movement is MovementState movement)
                {
                    long age = movement
                        is { IsObservation: true, ObservedAtTick: int observedAtTick }
                        ? Math.Max(0L, (long)_game.CurrentTick - observedAtTick)
                        : 0;
                    long remaining = (long)movement.TransitTicks - movement.TicksElapsed - age;
                    if (remaining <= 0)
                        continue;
                    arrivalTicks = (int)Math.Min(int.MaxValue, remaining);
                }

                forces.Add(
                    (
                        owner,
                        arrivalTicks,
                        GetReadyFleetCombatValueAgainstCapitalShips(hostile),
                        SpaceCombatQueries
                            .GetActiveCapitalShips(hostile)
                            .Any(ship => ship.HasGravityWell)
                    )
                );
            }

            long strongest = 0;
            foreach (var trapping in forces)
            {
                if (!trapping.HasGravityWell || trapping.ArrivalTicks <= 0)
                    continue;

                long combinedStrength = 0;
                foreach (var hostile in forces)
                    if (
                        hostile.Owner == trapping.Owner
                        && hostile.ArrivalTicks <= trapping.ArrivalTicks
                    )
                        combinedStrength += Math.Max(0, hostile.Strength);
                strongest = Math.Max(strongest, combinedStrength);
            }
            return strongest;
        }

        /// <summary>
        /// Returns whether the faction's current intelligence contains a hostile fleet at a
        /// planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True when a hostile fleet is known at the planet.</returns>
        public bool HasKnownHostileFleet(Planet planet)
        {
            return planet != null && _knownHostileFleetPlanetIds.Contains(planet.InstanceID);
        }

        /// <summary>
        /// Returns the strongest known hostile fleet approaching a planet.
        /// </summary>
        /// <param name="planet">The destination planet to inspect.</param>
        /// <returns>The strongest known incoming fleet combat value.</returns>
        public int GetKnownIncomingHostileFleetStrength(Planet planet)
        {
            return
                planet != null
                && _knownIncomingHostileFleetStrengths.TryGetValue(
                    planet.InstanceID,
                    out int strength
                )
                ? strength
                : 0;
        }

        /// <summary>
        /// Returns the ready orbital strength currently stationed at a faction headquarters.
        /// </summary>
        /// <param name="planet">The headquarters planet to inspect.</param>
        /// <returns>The combined ready fleet and planetary-fighter combat value.</returns>
        public int GetHeadquartersOrbitalDefenseStrength(Planet planet)
        {
            if (!IsFactionHeadquarters(planet))
                return 0;

            int fleetStrength = GetFriendlyFleets(planet)
                .Where(fleet => fleet.Movement == null)
                .Sum(GetReadyFleetCombatValue);
            int planetaryFighterStrength = GetPlanetStarfighters(planet)
                .Where(starfighter =>
                    starfighter.GetOwnerInstanceID() == _faction.InstanceID
                    && starfighter.ManufacturingStatus == ManufacturingStatus.Complete
                    && starfighter.Movement == null
                    && starfighter.CurrentSquadronSize > 0
                )
                .Sum(starfighter => starfighter.GetCombatValue());
            return fleetStrength + planetaryFighterStrength;
        }

        /// <summary>
        /// Returns the strongest hostile fleet strength at a planet.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The strongest hostile fleet strength.</returns>
        public int GetStrongestHostileFleetStrength(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _strongestHostileFleetStrengths,
                planet.InstanceID,
                () =>
                    GetHostileFleets(planet)
                        .Where(fleet => fleet.Movement == null)
                        .Select(GetFleetCombatValue)
                        .DefaultIfEmpty()
                        .Max()
            );
        }

        /// <summary>
        /// Returns the strongest hostile fleet's ready strength against capital ships.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The strongest hostile fleet's capital-target strength.</returns>
        public int GetStrongestHostileFleetCombatValueAgainstCapitalShips(Planet planet)
        {
            var fleets = GetHostileFleets(planet);
            if (fleets.Count == 0)
                return 0;

            return fleets
                .Where(fleet =>
                    fleet.Movement == null
                    && !string.IsNullOrEmpty(fleet.GetOwnerInstanceID())
                    && fleet.GetOwnerInstanceID() != _faction?.InstanceID
                )
                .Select(GetReadyFleetCombatValueAgainstCapitalShips)
                .DefaultIfEmpty()
                .Max();
        }

        /// <summary>
        /// Returns the strongest hostile fleet's ready strength against starfighters.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The strongest hostile fleet's fighter-target strength.</returns>
        public int GetStrongestHostileFleetFirepowerAgainstStarfighters(Planet planet)
        {
            var fleets = GetHostileFleets(planet);
            if (fleets.Count == 0)
                return 0;

            return fleets
                .Where(fleet => fleet.Movement == null)
                .Select(GetReadyFleetFirepowerAgainstStarfighters)
                .DefaultIfEmpty()
                .Max();
        }

        /// <summary>
        /// Returns the strongest hostile fleet's ready firepower against capital ships.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The strongest hostile fleet's capital-target firepower.</returns>
        public int GetStrongestHostileFleetFirepowerAgainstCapitalShips(Planet planet)
        {
            var fleets = GetHostileFleets(planet);
            if (fleets.Count == 0)
                return 0;

            return fleets
                .Where(fleet => fleet.Movement == null)
                .Select(GetReadyFleetFirepowerAgainstCapitalShips)
                .DefaultIfEmpty()
                .Max();
        }

        /// <summary>
        /// Returns the largest ready hostile fleet's carried-starfighter count.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The largest hostile carried-starfighter count.</returns>
        public int GetStrongestHostileFleetStarfighterCount(Planet planet)
        {
            var fleets = GetHostileFleets(planet);
            if (fleets.Count == 0)
                return 0;

            return fleets
                .Where(fleet => fleet.Movement == null)
                .Select(fleet =>
                    GetIndexedAmount(_readyStarfighterCountByFleetId, fleet.InstanceID)
                )
                .DefaultIfEmpty()
                .Max();
        }

        /// <summary>
        /// Returns ready hostile planetary fighter firepower against starfighters.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The fighter-target firepower.</returns>
        public int GetHostilePlanetaryFirepowerAgainstStarfighters(Planet planet)
        {
            return GetIndexedAmount(
                _hostilePlanetaryStarfighterFirepowerByPlanetId,
                planet?.InstanceID
            );
        }

        /// <summary>
        /// Returns the ready hostile planetary fighter count.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The fighter count.</returns>
        public int GetHostilePlanetaryStarfighterCount(Planet planet)
        {
            return GetIndexedAmount(
                _hostilePlanetaryStarfighterCountByPlanetId,
                planet?.InstanceID
            );
        }

        /// <summary>
        /// Returns the known hostile planetary starfighter strength.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The hostile starfighter strength.</returns>
        public int GetHostilePlanetaryStarfighterStrength(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _hostilePlanetaryStarfighterStrengths,
                planet.InstanceID,
                () =>
                    planet
                        .GetAllStarfighters()
                        .Where(starfighter =>
                            !string.IsNullOrEmpty(starfighter.GetOwnerInstanceID())
                            && starfighter.GetOwnerInstanceID() != _faction?.InstanceID
                        )
                        .Sum(starfighter => starfighter.GetCombatValue())
            );
        }

        /// <summary>
        /// Returns the strongest known fleet threat to a friendly planet.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>The hostile fleet strength.</returns>
        public int GetPlanetDefenseThreatStrength(Planet planet)
        {
            if (planet == null)
                return 0;

            return GetOrAdd(
                _planetDefenseThreatStrengths,
                planet.InstanceID,
                () => GetHostileFleets(planet).Select(GetFleetCombatValue).DefaultIfEmpty().Max()
            );
        }

        /// <summary>
        /// Returns whether a planet faces a known enemy presence: a hostile fleet in contact or
        /// a known enemy colony in the planet's sector.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>True when the planet is threatened.</returns>
        public bool IsPlanetThreatened(Planet planet)
        {
            if (planet == null)
                return false;

            if (GetPlanetDefenseThreatStrength(planet) > 0)
                return true;

            string sectorId = planet.GetParentOfType<PlanetSector>()?.InstanceID;
            if (string.IsNullOrEmpty(sectorId))
                return false;

            _hostileSectorIds ??= KnownColonizedPlanets
                .Where(known =>
                {
                    string ownerId = known.GetOwnerInstanceID();
                    return !string.IsNullOrEmpty(ownerId) && ownerId != _faction?.InstanceID;
                })
                .Select(known => known.GetParentOfType<PlanetSector>()?.InstanceID)
                .Where(id => !string.IsNullOrEmpty(id))
                .ToHashSet(StringComparer.Ordinal);

            return _hostileSectorIds.Contains(sectorId);
        }

        /// <summary>
        /// Returns whether destroying one enemy garrison regiment would destabilize the planet.
        /// </summary>
        /// <param name="planet">The hostile planet to inspect.</param>
        /// <returns>True when one loss starts an uprising or transfers control to the AI faction.</returns>
        public bool IsGarrisonSabotageCritical(Planet planet)
        {
            string ownerInstanceId = planet?.GetOwnerInstanceID();
            if (string.IsNullOrEmpty(ownerInstanceId) || ownerInstanceId == _faction?.InstanceID)
                return false;

            int activeGarrisonCount = GetActiveGarrisonCount(planet, ownerInstanceId);
            if (activeGarrisonCount <= 0)
                return false;

            Faction owner = _game.GetFactionByOwnerInstanceID(ownerInstanceId);
            int stabilityRequirement =
                owner == null
                    ? 0
                    : UprisingQueries.CalculateGarrisonRequirement(
                        planet,
                        owner,
                        _game.Config.AI.Garrison
                    );
            return activeGarrisonCount - 1 < stabilityRequirement
                || activeGarrisonCount == 1 && HasFactionControlSupport(planet);
        }

        /// <summary>
        /// Returns whether a planet belongs to an active attack campaign.
        /// </summary>
        /// <param name="planet">Planet to inspect.</param>
        /// <returns>True when the planet is an attack-preparation target.</returns>
        public bool IsAttackPreparationTarget(Planet planet)
        {
            return planet != null && _attackPreparationTargetIds.Contains(planet.InstanceID);
        }

        /// <summary>
        /// Returns the planet currently containing a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The fleet planet, or null.</returns>
        public Planet GetFleetPlanet(Fleet fleet)
        {
            if (fleet == null)
                return null;

            return GetOrAdd(_fleetPlanets, fleet.InstanceID, fleet.GetParentOfType<Planet>);
        }

        /// <summary>
        /// Returns the active enemy attack target assigned to a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The attack target planet, or null when the order is not actionable.</returns>
        public Planet GetAttackTargetPlanet(Fleet fleet)
        {
            string targetPlanetId = fleet?.Order?.TargetPlanetId;
            if (
                fleet?.Order?.OrderType != FleetOrderType.Attack
                || string.IsNullOrEmpty(targetPlanetId)
            )
                return null;

            Planet targetPlanet = GetKnownPlanet(targetPlanetId);
            return IsEnemyPlanet(targetPlanet) ? targetPlanet : null;
        }

        /// <summary>
        /// Returns whether another fleet already has an attack order for the enemy planet.
        /// </summary>
        /// <param name="targetPlanet">The prospective enemy target.</param>
        /// <param name="ignoredFleet">The fleet whose current order is ignored.</param>
        /// <returns>True when another fleet has an active attack assignment for the target.</returns>
        internal bool HasAttackFleetForTarget(Planet targetPlanet, Fleet ignoredFleet)
        {
            if (targetPlanet == null)
                return false;

            string ownerId = targetPlanet.GetOwnerInstanceID();
            return !string.IsNullOrEmpty(ownerId)
                && ownerId != _faction.InstanceID
                && AttackOrderedFleets.Any(fleet =>
                    fleet != ignoredFleet
                    && fleet.Order?.OrderType == FleetOrderType.Attack
                    && fleet.Order.TargetPlanetId == targetPlanet.InstanceID
                );
        }

        /// <summary>
        /// Returns whether a fleet has an attack order.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>True if the fleet has an attack order.</returns>
        private static bool HasAttackOrder(Fleet fleet)
        {
            return fleet?.Order?.OrderType == FleetOrderType.Attack;
        }

        /// <summary>
        /// Returns whether a fleet has a colonization order.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>True when the fleet is colonizing.</returns>
        private static bool HasColonizationOrder(Fleet fleet)
        {
            return fleet?.Order?.OrderType == FleetOrderType.Colonize;
        }

        /// <summary>
        /// Returns total combat value for a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The fleet combat value.</returns>
        public int GetFleetCombatValue(Fleet fleet)
        {
            if (fleet == null)
                return 0;

            return GetOrAdd(_fleetCombatValues, fleet.InstanceID, fleet.GetCombatValue);
        }

        /// <summary>
        /// Estimates the chance that a fleet captures a planet in an immediate ground assault.
        /// </summary>
        /// <param name="fleet">Fleet assigned to the attack.</param>
        /// <param name="targetPlanet">Planet being attacked.</param>
        /// <param name="minimumRemainingRegiments">The ready regiments that must survive capture.</param>
        /// <param name="projected">Whether to include troops and transports already committed to the fleet.</param>
        /// <returns>The conservative capture chance with the required survivors, from zero through one hundred.</returns>
        public int GetPlanetaryAssaultSuccessPercent(
            Fleet fleet,
            Planet targetPlanet,
            int minimumRemainingRegiments = 1,
            bool projected = false
        )
        {
            if (fleet == null || targetPlanet == null || _game?.Config == null)
                return 0;

            return PlanetaryAssaultResolver.EstimateSuccessPercent(
                new List<Fleet> { fleet },
                targetPlanet,
                _game.Config.Combat.PlanetaryAssault,
                minimumRemainingRegiments,
                projected
            );
        }

        /// <summary>
        /// Returns the planetary shield strength absorbed before bombardment strikes occur.
        /// </summary>
        /// <param name="planet">The planet whose shields are evaluated.</param>
        /// <returns>The bombardment strength absorbed by the shields.</returns>
        public int GetBombardmentShieldStrength(Planet planet)
        {
            return BombardmentQueries.GetBombardmentShieldStrength(planet);
        }

        /// <summary>
        /// Returns whether hostile military bombardment targets remain on a planet.
        /// </summary>
        /// <param name="targetPlanet">The target planet.</param>
        /// <returns>True when the bombardment targets condition is met; otherwise false.</returns>
        public bool HasBombardmentTargets(Planet targetPlanet)
        {
            if (targetPlanet == null)
                return false;

            return GetOrAdd(
                _activeHostileMilitaryTargets,
                targetPlanet.InstanceID,
                () =>
                    BombardmentQueries.HasActiveMilitaryTargets(
                        targetPlanet,
                        targetPlanet.GetOwnerInstanceID()
                    )
            );
        }

        /// <summary>
        /// Returns a turn-cached conservative volley against known planetary weapons.
        /// </summary>
        /// <param name="fleet">The ready attacking fleet.</param>
        /// <param name="targetPlanet">The faction-visible target supplying defense facts.</param>
        /// <returns>The bombardment remaining after concentrated known counterfire.</returns>
        internal int GetBombardmentStrengthAfterDefenseFire(Fleet fleet, Planet targetPlanet)
        {
            if (fleet == null || targetPlanet == null)
                return 0;

            return GetOrAdd(
                _bombardmentStrengthAfterDefenseFire,
                (fleet.InstanceID, targetPlanet.InstanceID),
                () =>
                    BombardmentQueries.GetBombardmentStrengthAfterDefenseFire(
                        new[] { fleet },
                        targetPlanet,
                        _game.Config.Combat.Bombardment
                    )
            );
        }

        /// <summary>
        /// Reuses the known planetary volley for all projected fleets targeting this planet.
        /// </summary>
        /// <param name="planet">The faction-visible planet being evaluated.</param>
        /// <returns>Shield and hull damage from its active weapons.</returns>
        internal (long Shield, long Hull) GetDepartureDefenseFire(Planet planet) =>
            GetOrAdd(
                _departureDefenseFire ??= new(StringComparer.Ordinal),
                planet.InstanceID,
                () =>
                    BombardmentQueries.GetDefenseFireDamage(planet, _game.Config.Combat.Bombardment)
            );

        /// <summary>
        /// Reuses the known ground defenders for all projected fleets targeting this planet.
        /// </summary>
        /// <param name="planet">The faction-visible planet being evaluated.</param>
        /// <returns>The defenders used to estimate assault outcomes.</returns>
        internal PlanetaryAssaultResolver.AssaultDefense GetDepartureAssaultDefense(
            Planet planet
        ) =>
            GetOrAdd(
                _departureAssaultDefenses ??= new(StringComparer.Ordinal),
                planet.InstanceID,
                () =>
                    PlanetaryAssaultResolver.GetAssaultDefense(
                        planet,
                        _game.Config.Combat.PlanetaryAssault
                    )
            );

        /// <summary>
        /// Checks whether an owned fleet can plan to travel after leaving ships with damaged drives behind.
        /// </summary>
        /// <param name="fleet">The owned fleet indexed for this turn.</param>
        /// <returns>True when the fleet can travel intact or can separate its damaged ships.</returns>
        public bool CanPlanFleetDeparture(Fleet fleet)
        {
            if (fleet == null)
                return false;

            var availability = _fleetDriveAvailability.GetValueOrDefault(fleet.InstanceID);
            return !availability.Stationary
                && (!availability.Damaged || availability.MobileRating > 0);
        }

        /// <summary>
        /// Reads the working rating of the slowest ship expected to depart after damage separation.
        /// </summary>
        /// <param name="fleet">The owned fleet indexed for this turn.</param>
        /// <returns>The departing rating, or zero when no damage separation is possible.</returns>
        internal int GetSplitFleetTravelRating(Fleet fleet)
        {
            var availability = _fleetDriveAvailability.GetValueOrDefault(fleet.InstanceID);
            return availability.Damaged && !availability.Stationary ? availability.MobileRating : 0;
        }

        /// <summary>
        /// Reads the fleet's limiting drive once while planning and live during execution.
        /// </summary>
        /// <param name="fleet">The fleet moving intact.</param>
        /// <param name="movement">The campaign movement rules.</param>
        /// <returns>The slowest effective drive rating for the current fleet.</returns>
        internal int GetFleetTravelRating(Fleet fleet, MovementQueries movement)
        {
            var key = (fleet, FleetCapability.TravelRating);
            if (_fleetCapabilities != null && _fleetCapabilities.TryGetValue(key, out int rating))
                return rating;

            rating = movement.GetMovementHyperdrive(fleet);
            _fleetCapabilities?.Add(key, rating);
            return rating;
        }

        /// <summary>
        /// Returns combat value from ready units in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready combat value.</returns>
        public int GetReadyFleetCombatValue(Fleet fleet)
        {
            return fleet?.GetCombatValue() ?? 0;
        }

        /// <summary>
        /// Returns combat value from ready fleet units against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready capital-target combat value.</returns>
        public int GetReadyFleetCombatValueAgainstCapitalShips(Fleet fleet)
        {
            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ReadyCapitalStrength),
                () =>
                    SpaceCombatStrengthCalculator.GetFleetCombatValueAgainstCapitalShips(
                        fleet,
                        _game.Config.Combat.SpaceCombat
                    )
            );
        }

        /// <summary>
        /// Returns combat value from ready fleet units against starfighters.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready fighter-target combat value.</returns>
        public int GetReadyFleetFirepowerAgainstStarfighters(Fleet fleet)
        {
            return GetIndexedAmount(_readyStarfighterFirepowerByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns composition firepower from ready fleet units against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready capital-target firepower.</returns>
        public int GetReadyFleetFirepowerAgainstCapitalShips(Fleet fleet)
        {
            return GetIndexedAmount(_readyCapitalFirepowerByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns fleet combat value including committed reinforcements.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>The projected combat value.</returns>
        public int GetProjectedFleetCombatValue(Fleet fleet)
        {
            if (fleet == null)
                return 0;

            return fleet.GetChildren<CapitalShip>().Sum(GetProjectedCapitalShipCombatValue);
        }

        /// <summary>
        /// Returns projected fleet combat value against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The projected capital-target combat value.</returns>
        public int GetProjectedFleetCombatValueAgainstCapitalShips(Fleet fleet)
        {
            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ProjectedCapitalStrength),
                () =>
                    SpaceCombatStrengthCalculator.GetProjectedFleetCombatValueAgainstCapitalShips(
                        fleet,
                        _game.Config.Combat.SpaceCombat
                    )
            );
        }

        /// <summary>
        /// Returns projected fleet combat value against starfighters.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The projected fighter-target combat value.</returns>
        public int GetProjectedFleetFirepowerAgainstStarfighters(Fleet fleet)
        {
            return GetIndexedAmount(_projectedStarfighterFirepowerByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns projected composition firepower against capital ships.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The projected capital-target firepower.</returns>
        public int GetProjectedFleetFirepowerAgainstCapitalShips(Fleet fleet)
        {
            return GetIndexedAmount(_projectedCapitalFirepowerByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns the projected armed escort count in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The armed escort count.</returns>
        public int GetProjectedFleetArmedEscortCount(Fleet fleet)
        {
            return GetIndexedAmount(_projectedArmedEscortCountByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns the projected interdiction-capable ship count in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The interdiction-capable ship count.</returns>
        public int GetProjectedFleetInterdictionCount(Fleet fleet)
        {
            return GetIndexedAmount(_projectedInterdictionCountByFleetId, fleet?.InstanceID);
        }

        /// <summary>
        /// Returns loaded ready regiments in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready regiment count.</returns>
        public int GetReadyFleetRegimentCount(Fleet fleet)
        {
            if (fleet == null)
                return 0;

            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ReadyRegiments),
                () =>
                    fleet
                        .GetChildren<CapitalShip>()
                        .Where(IsReadyCapitalShip)
                        .SelectMany(ship => ship.GetChildren<Regiment>())
                        .Count(IsReadyRegiment)
            );
        }

        /// <summary>
        /// Returns ready regiment capacity in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready regiment capacity.</returns>
        public int GetReadyFleetRegimentCapacity(Fleet fleet)
        {
            if (fleet == null)
                return 0;

            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ReadyRegimentCapacity),
                () =>
                    fleet
                        .GetChildren<CapitalShip>()
                        .Where(IsReadyCapitalShip)
                        .Sum(ship => ship.GetRegimentCapacity())
            );
        }

        /// <summary>
        /// Returns attack strength from ready loaded regiments in a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The ready loaded regiment attack strength.</returns>
        public int GetReadyFleetRegimentAttackStrength(Fleet fleet)
        {
            if (fleet == null || _game?.Config == null)
                return 0;

            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ReadyRegimentStrength),
                () =>
                {
                    int leadershipBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                        fleet.GetOfficers(),
                        OfficerRank.General,
                        fleet.GetOwnerInstanceID(),
                        _game.Config.Combat.PlanetaryAssault
                    );
                    return fleet
                        .GetChildren<CapitalShip>()
                        .Where(IsReadyCapitalShip)
                        .SelectMany(ship => ship.GetChildren<Regiment>())
                        .Where(IsReadyRegiment)
                        .Sum(regiment => regiment.AttackRating + leadershipBonus);
                }
            );
        }

        /// <summary>
        /// Returns loaded regiment strength including committed reinforcements.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>The projected regiment strength.</returns>
        public int GetProjectedFleetRegimentAttackStrength(Fleet fleet)
        {
            if (fleet == null || _game?.Config == null)
                return 0;

            return GetOrAdd(
                _fleetCapabilities,
                (fleet, FleetCapability.ProjectedRegimentStrength),
                () =>
                {
                    int leadershipBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                        fleet.GetOfficers(),
                        OfficerRank.General,
                        fleet.GetOwnerInstanceID(),
                        _game.Config.Combat.PlanetaryAssault
                    );
                    return fleet
                        .GetRegiments()
                        .Where(regiment => regiment != null)
                        .Sum(regiment => regiment.AttackRating + leadershipBonus);
                }
            );
        }

        /// <summary>
        /// Counts completed regiments already aboard or arriving within the supplied time.
        /// </summary>
        /// <param name="fleet">The fleet receiving reinforcements.</param>
        /// <param name="arrivalTicks">The number of ticks until another reinforcement arrives.</param>
        /// <returns>The regiment count and attack strength available by that time.</returns>
        public (int Count, int Strength) GetFleetRegimentCapabilitiesAtArrival(
            Fleet fleet,
            int arrivalTicks
        )
        {
            if (fleet == null || _game?.Config == null)
                return default;

            int horizon = Math.Max(0, arrivalTicks);
            int leadershipBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                fleet.GetOfficers(),
                OfficerRank.General,
                fleet.GetOwnerInstanceID(),
                _game.Config.Combat.PlanetaryAssault
            );
            int count = 0;
            int strength = 0;
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                if (
                    !IsReadyCapitalShip(ship)
                    && (
                        ship.ManufacturingStatus == ManufacturingStatus.Building
                        || ship.Movement == null
                        || ship.Movement.TicksRemaining() > horizon
                    )
                )
                    continue;
                foreach (Regiment regiment in ship.GetChildren<Regiment>())
                {
                    if (
                        !IsReadyRegiment(regiment)
                        && (
                            regiment.ManufacturingStatus == ManufacturingStatus.Building
                            || regiment.Movement == null
                            || regiment.Movement.TicksRemaining() > horizon
                        )
                    )
                        continue;
                    count++;
                    strength += regiment.AttackRating + leadershipBonus;
                }
            }
            return (count, strength);
        }

        /// <summary>
        /// Returns loaded ready regiments on a capital ship.
        /// </summary>
        /// <param name="capitalShip">The capital ship to inspect.</param>
        /// <returns>The ready regiment count.</returns>
        public int GetReadyCapitalShipRegimentCount(CapitalShip capitalShip)
        {
            if (!IsReadyCapitalShip(capitalShip))
                return 0;

            return capitalShip.GetChildren<Regiment>().Count(IsReadyRegiment);
        }

        /// <summary>
        /// Returns ready regiment capacity on a capital ship.
        /// </summary>
        /// <param name="capitalShip">The capital ship to inspect.</param>
        /// <returns>The ready regiment capacity.</returns>
        public int GetReadyCapitalShipRegimentCapacity(CapitalShip capitalShip)
        {
            if (!IsReadyCapitalShip(capitalShip))
                return 0;

            return capitalShip.GetRegimentCapacity();
        }

        /// <summary>
        /// Returns projected loaded regiment strength for a capital ship.
        /// </summary>
        /// <param name="targetFleet">Fleet containing the ship.</param>
        /// <param name="capitalShip">Capital ship to inspect.</param>
        /// <returns>The projected regiment strength.</returns>
        public int GetProjectedCapitalShipRegimentAttackStrength(
            Fleet targetFleet,
            CapitalShip capitalShip
        )
        {
            if (targetFleet == null || !IsReadyCapitalShip(capitalShip) || _game?.Config == null)
                return 0;

            int leadershipBonus = PlanetaryAssaultResolver.GetLeadershipBonus(
                targetFleet.GetOfficers(),
                OfficerRank.General,
                targetFleet.GetOwnerInstanceID(),
                _game.Config.Combat.PlanetaryAssault
            );
            return capitalShip
                .GetChildren<Regiment>()
                .Where(IsReadyRegiment)
                .Sum(regiment => regiment.AttackRating + leadershipBonus);
        }

        /// <summary>
        /// Returns fleet bombardment strength.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The fleet bombardment strength.</returns>
        public int GetFleetBombardmentStrength(Fleet fleet)
        {
            if (fleet == null || _game?.Config == null)
                return 0;

            return GetOrAdd(
                _fleetBombardmentStrengths,
                fleet.InstanceID,
                () =>
                    BombardmentQueries.GetBombardmentStrength(
                        new[] { fleet },
                        _game.Config.Combat.Bombardment
                    )
            );
        }

        /// <summary>
        /// Returns fleet bombardment strength including committed reinforcements.
        /// </summary>
        /// <param name="fleet">Fleet to inspect.</param>
        /// <returns>The projected bombardment strength.</returns>
        public int GetProjectedFleetBombardmentStrength(Fleet fleet)
        {
            if (fleet == null || _game?.Config == null)
                return 0;

            return GetOrAdd(
                _projectedFleetBombardmentStrengths,
                fleet.InstanceID,
                () =>
                    BombardmentQueries.GetProjectedBombardmentStrength(
                        fleet,
                        _game.Config.Combat.Bombardment
                    )
            );
        }

        /// <summary>
        /// Returns projected bombardment strength for a capital ship.
        /// </summary>
        /// <param name="fleet">Fleet containing the ship.</param>
        /// <param name="capitalShip">Capital ship to inspect.</param>
        /// <returns>The projected bombardment strength.</returns>
        public int GetProjectedCapitalShipBombardmentStrength(Fleet fleet, CapitalShip capitalShip)
        {
            if (fleet == null || capitalShip == null || _game?.Config == null)
                return 0;

            return BombardmentQueries.GetProjectedCapitalShipBombardmentStrength(
                fleet,
                capitalShip,
                _game.Config.Combat.Bombardment
            );
        }

        /// <summary>
        /// Measures whether one planned bombardment volley covers the known defending regiments with strike attempts.
        /// </summary>
        /// <remarks>Target selection and resistance determine the actual regiment losses.</remarks>
        /// <param name="fleet">The fleet being assessed.</param>
        /// <param name="targetPlanet">The known target planet.</param>
        /// <param name="projected">Whether to include units already committed to the fleet.</param>
        /// <param name="additionalBombardmentStrength">The contribution from proposed additional ships.</param>
        /// <param name="shieldStrength">Optional shield strength expected when the fleet attacks.</param>
        /// <returns>True when effective strike attempts cover the known defending regiment count.</returns>
        public bool CanBombardDefenders(
            Fleet fleet,
            Planet targetPlanet,
            bool projected,
            int additionalBombardmentStrength = 0,
            int? shieldStrength = null
        )
        {
            if (fleet == null || targetPlanet == null)
                return false;
            int defendingRegimentCount = GetDefendingRegimentCount(targetPlanet);
            if (defendingRegimentCount <= 0)
                return false;
            int current = projected
                ? GetProjectedFleetBombardmentStrength(fleet)
                : GetFleetBombardmentStrength(fleet);
            long total = (long)current + Math.Max(0, additionalBombardmentStrength);
            long strikeAttempts =
                total - (shieldStrength ?? GetBombardmentShieldStrength(targetPlanet));
            return strikeAttempts >= defendingRegimentCount;
        }

        /// <summary>
        /// Returns whether ready fleet bombardment can strike known military targets.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="targetPlanet">The target planet.</param>
        /// <returns>True when military targets are exposed to bombardment.</returns>
        public bool CanBombardMilitaryTargets(Fleet fleet, Planet targetPlanet)
        {
            return fleet != null
                && targetPlanet != null
                && GetFleetBombardmentStrength(fleet) > GetBombardmentShieldStrength(targetPlanet)
                && HasBombardmentTargets(targetPlanet);
        }

        /// <summary>
        /// Returns loaded regiment count for a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The loaded regiment count.</returns>
        public int GetFleetLoadedRegimentCount(Fleet fleet)
        {
            return fleet?.GetCurrentRegimentCount() ?? 0;
        }

        /// <summary>
        /// Returns regiment capacity for a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The regiment capacity.</returns>
        public int GetFleetRegimentCapacity(Fleet fleet)
        {
            return fleet?.GetRegimentCapacity() ?? 0;
        }

        /// <summary>
        /// Returns loaded starfighter count for a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <returns>The loaded starfighter count.</returns>
        public int GetFleetLoadedStarfighterCount(Fleet fleet)
        {
            return fleet?.GetCurrentStarfighterCount() ?? 0;
        }

        /// <summary>
        /// Returns owned planet count with idle production lanes for a manufacturing type.
        /// </summary>
        /// <param name="type">Manufacturing type to inspect.</param>
        /// <returns>The available production lane count.</returns>
        public int GetAvailableProductionLaneCount(ManufacturingType type)
        {
            if (type == ManufacturingType.None)
                return 0;

            return GetOrAdd(
                _availableProductionLaneCounts,
                type,
                () => OwnedPlanets.Sum(planet => planet.GetAvailableManufacturingCapacity(type))
            );
        }

        /// <summary>
        /// Returns total production throughput for a manufacturing type.
        /// </summary>
        /// <param name="type">Manufacturing type to inspect.</param>
        /// <returns>The total production throughput.</returns>
        public double GetProductionThroughput(ManufacturingType type)
        {
            if (type == ManufacturingType.None)
                return 0;

            return GetOrAdd(
                _productionThroughputs,
                type,
                () => OwnedPlanets.Sum(planet => planet.GetProductionRate(type))
            );
        }

        /// <summary>
        /// Returns queued production work for a manufacturing type.
        /// </summary>
        /// <param name="type">Manufacturing type to inspect.</param>
        /// <returns>The queued production work.</returns>
        public int GetQueuedProductionWork(ManufacturingType type)
        {
            if (type == ManufacturingType.None)
                return 0;

            return GetOrAdd(
                _queuedProductionWork,
                type,
                () => OwnedPlanets.Sum(planet => GetQueuedProductionWork(planet, type))
            );
        }

        /// <summary>
        /// Returns refined materials queued facilities can consume during the planning horizon.
        /// </summary>
        /// <returns>The near-term refined-material commitment.</returns>
        private int GetNearTermRefinedMaterialCommitment()
        {
            if (_game?.Config == null)
                return 0;

            long commitment = 0;
            int horizonTicks = Math.Max(
                0,
                _game.Config.AI.Selection.RefinedMaterialCommitmentHorizonTicks
            );
            foreach (Planet planet in OwnedPlanets)
            {
                foreach (
                    KeyValuePair<
                        ManufacturingType,
                        List<IManufacturable>
                    > entry in planet.GetManufacturingQueue()
                )
                {
                    long queuedWork = entry.Value.Sum(item =>
                        (long)
                            Math.Max(
                                0,
                                item.GetConstructionCost() - item.GetManufacturingProgress()
                            )
                    );
                    long horizonCapacity = (long)
                        Math.Ceiling(GetPlanetProductionRate(planet, entry.Key) * horizonTicks);
                    commitment += Math.Min(queuedWork, Math.Max(0, horizonCapacity));
                    if (commitment >= int.MaxValue)
                        return int.MaxValue;
                }
            }

            return (int)commitment;
        }

        /// <summary>
        /// Returns estimated queue clear time for one planet and manufacturing type.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="type">The manufacturing category.</param>
        /// <returns>The queued production clear ticks.</returns>
        public double GetProductionBacklogTicks(Planet planet, ManufacturingType type)
        {
            if (planet == null || type == ManufacturingType.None)
                return 0;

            (string PlanetId, ManufacturingType ManufacturingType) key = (planet.InstanceID, type);
            return GetOrAdd(
                _planetQueuedProductionClearTicks,
                key,
                () =>
                {
                    int work = GetOrAdd(
                        _planetQueuedProductionWork,
                        key,
                        () => GetQueuedProductionWork(planet, type)
                    );
                    if (work <= 0)
                        return 0;

                    double throughput = GetPlanetProductionRate(planet, type);
                    return throughput <= 0 ? double.PositiveInfinity : work / throughput;
                }
            );
        }

        /// <summary>
        /// Builds the known colonized planet list.
        /// </summary>
        /// <returns>Known colonized planets.</returns>
        private List<Planet> BuildFactionViewPlanets()
        {
            if (_factionView == null)
                return new List<Planet>();

            return _factionView
                .GetChildren<PlanetSector>()
                .SelectMany(sector => sector.GetChildren<Planet>())
                .ToList();
        }

        /// <summary>
        /// Builds the owned planet list.
        /// </summary>
        /// <returns>Owned planets.</returns>
        private List<Planet> BuildOwnedPlanets()
        {
            if (_faction == null)
                return new List<Planet>();

            return _faction
                .GetOwnedUnitsByType<Planet>()
                .Where(planet => planet != null)
                .OrderBy(GetPlanetSystemPositionX)
                .ThenBy(planet => planet.InstanceID)
                .ToList();
        }

        /// <summary>
        /// Builds the faction's owned special-forces list from its ownership index.
        /// </summary>
        /// <returns>Owned special-forces units.</returns>
        private List<SpecialForces> BuildOwnedSpecialForces()
        {
            return _faction?.GetOwnedUnitsByType<SpecialForces>() ?? new List<SpecialForces>();
        }

        /// <summary>
        /// Builds the enemy planet list.
        /// </summary>
        /// <returns>Enemy planets.</returns>
        private List<Planet> BuildEnemyPlanets()
        {
            return KnownColonizedPlanets.Where(IsEnemyPlanet).ToList();
        }

        /// <summary>
        /// Builds the neutral planet list.
        /// </summary>
        /// <returns>Neutral planets.</returns>
        private List<Planet> BuildNeutralPlanets()
        {
            return KnownColonizedPlanets.Where(IsNeutralPlanet).ToList();
        }

        /// <summary>
        /// Builds the available mission participant list.
        /// </summary>
        /// <returns>Available mission participants.</returns>
        private List<IMissionParticipant> BuildAvailableMissionParticipants()
        {
            if (_faction == null)
                return new List<IMissionParticipant>();

            List<IMissionParticipant> participants = _faction.GetAvailableMissionParticipants();
            if (_game?.EventRuntime.HasOfficerReservations == true)
                participants.RemoveAll(participant =>
                    participant is Officer officer && IsOfficerReserved(officer)
                );
            return participants;
        }

        /// <summary>
        /// Indexes agents with identical qualifications, ratings, and current or projected departure risks.
        /// Current forecasts share departure planets only when both are owned and have no hostile orbital detectors.
        /// </summary>
        private void BuildMissionAgentIndex()
        {
            if (_game == null || _faction == null)
                return;

            Dictionary<string, ISceneNode> registered = _game.NodesByInstanceID;
            foreach (bool projected in new[] { false, true })
            {
                IEnumerable<SpecialForces> agents = projected
                    ? OwnedSpecialForces
                    : AvailableMissionParticipants.OfType<SpecialForces>();
                foreach (
                    var group in agents
                        .Where(unit =>
                            unit.GetType() == typeof(SpecialForces)
                            && unit.Ratings != null
                            && unit.IsActive()
                            && (!projected || !unit.IsOnMission())
                            && registered.TryGetValue(unit.InstanceID, out ISceneNode node)
                            && ReferenceEquals(node, unit)
                        )
                        .Select(unit => new
                        {
                            Unit = unit,
                            Origin = MissionParticipantOrigins[unit],
                        })
                        .Where(agent => agent.Origin != null)
                        .GroupBy(agent => new
                        {
                            agent.Unit.TypeID,
                            agent.Unit.OwnerInstanceID,
                            agent.Unit.ManufacturingStatus,
                            agent.Unit.IsRetired,
                            Departure = projected
                            || _knownPlanets.TryGetValue(agent.Origin.InstanceID, out Planet known)
                                && IsOwnedPlanet(known)
                                && IsOwnedPlanet(agent.Origin)
                                && !_missionHostileFleetPlanetIds.Contains(known.InstanceID)
                                ? null
                                : agent.Unit.GetParent(),
                            Diplomacy = agent.Unit.GetEffectiveRating(SkillRating.Diplomacy),
                            Espionage = agent.Unit.GetEffectiveRating(SkillRating.Espionage),
                            Combat = agent.Unit.GetEffectiveRating(SkillRating.Combat),
                            Leadership = agent.Unit.GetEffectiveRating(SkillRating.Leadership),
                        })
                )
                {
                    Dictionary<string, string> keys = new(StringComparer.Ordinal);
                    foreach (var agent in group)
                    foreach (string missionType in agent.Unit.AllowedMissionTypeIDs)
                    {
                        if (string.IsNullOrEmpty(missionType))
                            continue;
                        if (!keys.TryGetValue(missionType, out string key))
                        {
                            key = $"{agent.Unit.InstanceID.Length}:{agent.Unit.InstanceID}";
                            keys.Add(missionType, key);
                        }
                        _missionAgentKeys[(agent.Unit, missionType, projected)] = key;
                    }
                }
            }
        }

        /// <summary>
        /// Identifies an exact team or equivalent agents for a current or projected forecast.
        /// Proposal participants and their deterministic selection order remain independent of this key.
        /// </summary>
        /// <param name="context">The mission and complete participant roles being evaluated.</param>
        /// <param name="departure">A projected departure, or null for the current departure.</param>
        /// <param name="requireArrival">Whether projected personnel must already be traveling to the departure.</param>
        /// <returns>The assessment-local participant key.</returns>
        private (
            bool Shared,
            string MainParticipants,
            string DecoyParticipants
        ) GetMissionParticipantKey(MissionContext context, Planet departure, bool requireArrival)
        {
            if (context.MainParticipants?.Count > 0)
            {
                if (
                    context.MainParticipants.Count == 1
                    && (context.DecoyParticipants == null || context.DecoyParticipants.Count == 0)
                )
                {
                    if (
                        context.MainParticipants[0] is SpecialForces unit
                        && _missionAgentKeys.TryGetValue(
                            (unit, context.MissionTypeID, departure != null),
                            out string key
                        )
                        && (
                            departure == null
                            || !requireArrival
                            || unit.ParentNode?.InstanceID == departure.InstanceID
                        )
                    )
                        return (true, key, string.Empty);

                    return (
                        false,
                        context.MainParticipants[0]?.InstanceID ?? string.Empty,
                        string.Empty
                    );
                }
                else
                {
                    var team = GetEquivalentMissionTeamKey(context, departure, requireArrival);
                    if (team.HasValue)
                        return (true, team.Value.MainParticipants, team.Value.DecoyParticipants);
                }
            }

            return (
                false,
                string.Join(
                    ",",
                    context.MainParticipants?.Select(participant => participant?.InstanceID)
                        ?? Enumerable.Empty<string>()
                ),
                string.Join(
                    ",",
                    context.DecoyParticipants?.Select(participant => participant?.InstanceID)
                        ?? Enumerable.Empty<string>()
                )
            );
        }

        /// <summary>
        /// Shares special-forces substitutions only when every live participant is distinct and has a valid departure.
        /// Officer identities and ordered participant roles remain exact.
        /// </summary>
        /// <param name="context">The proposed primary and decoy roles.</param>
        /// <param name="departure">A projected departure, or null for the current departure.</param>
        /// <param name="requireArrival">Whether projected personnel must already be traveling to the departure.</param>
        /// <returns>The ordered agent keys, or null when the roster requires exact identities.</returns>
        private (string MainParticipants, string DecoyParticipants)? GetEquivalentMissionTeamKey(
            MissionContext context,
            Planet departure,
            bool requireArrival
        )
        {
            IMissionParticipant first = context.MainParticipants[0];
            if (
                first == null
                || !MissionParticipantOrigins.TryGetValue(first, out Planet firstOrigin)
            )
                return null;
            string originId = firstOrigin?.InstanceID;
            if (string.IsNullOrEmpty(originId))
                return null;
            _missionRosterIds.Clear();
            _missionRosterKey.Clear();
            bool sharesAgent = false;
            if (
                !AppendMissionParticipantKeys(
                    context.MainParticipants,
                    context,
                    departure,
                    requireArrival,
                    originId,
                    ref sharesAgent
                )
            )
                return null;
            string mains = _missionRosterKey.ToString();
            _missionRosterKey.Clear();
            if (
                !AppendMissionParticipantKeys(
                    context.DecoyParticipants,
                    context,
                    departure,
                    requireArrival,
                    originId,
                    ref sharesAgent
                ) || !sharesAgent
            )
                return null;
            return (mains, _missionRosterKey.ToString());
        }

        /// <summary>
        /// Validates and encodes one ordered role without merging distinct officers or duplicate personnel.
        /// </summary>
        /// <param name="participants">The optional primary or decoy roster in encounter order.</param>
        /// <param name="context">The requested mission qualifications.</param>
        /// <param name="departure">An optional projected common departure planet.</param>
        /// <param name="requireArrival">Whether projected personnel must already be heading to the departure.</param>
        /// <param name="originId">The first primary participant's current planet identifier.</param>
        /// <param name="sharesAgent">Records whether either role contains an interchangeable agent.</param>
        /// <returns>True when the role can share a forecast with equivalent personnel.</returns>
        private bool AppendMissionParticipantKeys(
            IReadOnlyList<IMissionParticipant> participants,
            MissionContext context,
            Planet departure,
            bool requireArrival,
            string originId,
            ref bool sharesAgent
        )
        {
            for (int index = 0; index < (participants?.Count ?? 0); index++)
            {
                IMissionParticipant participant = participants[index];
                if (
                    participant == null
                    || !MissionParticipantOrigins.TryGetValue(participant, out Planet origin)
                    || origin == null
                    || (
                        departure == null
                            ? origin.InstanceID != originId
                            : requireArrival
                                && participant.ParentNode?.InstanceID != departure.InstanceID
                    )
                    || !_missionRosterIds.Add(participant.InstanceID)
                )
                    return false;
                if (
                    participant is SpecialForces unit
                    && _missionAgentKeys.TryGetValue(
                        (unit, context.MissionTypeID, departure != null),
                        out string key
                    )
                )
                {
                    _missionRosterKey.Append(key);
                    sharesAgent = true;
                }
                else if (participant is Officer)
                    _missionRosterKey
                        .Append(participant.InstanceID.Length)
                        .Append(':')
                        .Append(participant.InstanceID);
                else
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Builds the active mission list visible to the faction.
        /// </summary>
        /// <returns>The active missions.</returns>
        private List<Mission> BuildActiveMissions()
        {
            if (_game == null || _faction == null)
                return new List<Mission>();

            return _game
                .GetSceneNodesByType<Mission>()
                .Where(mission => mission.GetOwnerInstanceID() == _faction.InstanceID)
                .ToList();
        }

        /// <summary>
        /// Builds targetable enemy officer mission targets.
        /// </summary>
        /// <returns>Targetable enemy officer mission targets.</returns>
        private List<(
            Planet Planet,
            Officer TargetOfficer
        )> BuildTargetableEnemyOfficerMissionTargets()
        {
            if (_faction == null)
                return new List<(Planet Planet, Officer TargetOfficer)>();

            return KnownColonizedPlanets
                .SelectMany(planet =>
                    GetKnownOfficers(planet)
                        .Where(officer =>
                            IsTargetableEnemyOfficer(officer)
                            && (
                                IsEnemyPlanet(planet)
                                || TryGetOfficerMissionWindow(officer, out _, out _, out _)
                            )
                        )
                        .Select(officer => (Planet: planet, TargetOfficer: officer))
                )
                .OrderBy(candidate => GetPlanetSystemPositionX(candidate.Planet))
                .ThenBy(candidate => candidate.Planet.InstanceID)
                .ThenBy(candidate => candidate.TargetOfficer.InstanceID)
                .ToList();
        }

        /// <summary>
        /// Returns whether an officer can be targeted by hostile missions.
        /// </summary>
        /// <param name="officer">The officer to inspect.</param>
        /// <returns>True if the officer can be targeted.</returns>
        private bool IsTargetableEnemyOfficer(Officer officer)
        {
            return officer != null
                && officer.GetOwnerInstanceID() != _faction.InstanceID
                && !officer.IsCaptured
                && !officer.IsKilled;
        }

        /// <summary>
        /// Reuses arrival and mission-departure estimates for fixed intelligence while reading authoritative officers afresh.
        /// </summary>
        /// <param name="officer">The copied intelligence officer or authoritative officer to inspect.</param>
        /// <param name="arrivalTicks">Ticks until the officer is expected to arrive, or zero after arrival.</param>
        /// <param name="remainingTicks">Ticks until the observed mission is expected to finish.</param>
        /// <param name="reportAge">Ticks since the dated mission observation.</param>
        /// <returns>True when dated transit and unfinished mission progress define a usable window.</returns>
        internal bool TryGetOfficerMissionWindow(
            Officer officer,
            out int arrivalTicks,
            out int remainingTicks,
            out int reportAge
        )
        {
            if (officer == null)
            {
                arrivalTicks = 0;
                remainingTicks = 0;
                reportAge = 0;
                return false;
            }
            if (
                ReferenceEquals(
                    _game?.GetSceneNodeByInstanceID<Officer>(
                        officer.PeekInstanceID(),
                        includeDisabled: true
                    ),
                    officer
                )
            )
                return ComputeOfficerMissionWindow(
                    officer,
                    out arrivalTicks,
                    out remainingTicks,
                    out reportAge
                );

            if (!_observedOfficerMissionWindows.TryGetValue(officer, out var window))
            {
                bool available = ComputeOfficerMissionWindow(
                    officer,
                    out arrivalTicks,
                    out remainingTicks,
                    out reportAge
                );
                _observedOfficerMissionWindows.Add(
                    officer,
                    (available, arrivalTicks, remainingTicks, reportAge)
                );
                return available;
            }

            arrivalTicks = window.Arrival;
            remainingTicks = window.Remaining;
            reportAge = window.Age;
            return window.Available;
        }

        /// <summary>
        /// Calculates the mission window from the officer's current observed or authoritative state.
        /// </summary>
        /// <param name="officer">The officer whose mission and dated movement are inspected.</param>
        /// <param name="arrivalTicks">Ticks until the officer is expected to arrive, or zero after arrival.</param>
        /// <param name="remainingTicks">Ticks until the observed mission is expected to finish.</param>
        /// <param name="reportAge">Ticks since the dated mission observation.</param>
        /// <returns>True when dated transit and unfinished mission progress define a usable window.</returns>
        private bool ComputeOfficerMissionWindow(
            Officer officer,
            out int arrivalTicks,
            out int remainingTicks,
            out int reportAge
        )
        {
            arrivalTicks = 0;
            remainingTicks = 0;
            reportAge = 0;
            Mission mission = officer?.GetParentOfType<Mission>();
            if (
                mission?.HasInitiated != true
                || mission.GetOwnerInstanceID() == _faction.InstanceID
                || IsOwnedPlanet(mission.GetParentOfType<Planet>())
                    && !IsHostileMissionAtOwnedPlanet(mission.GetParentOfType<Planet>(), officer)
            )
                return false;
            MovementState[] movements = mission
                .GetAllParticipants()
                .Select(participant => participant.Movement)
                .Where(movement => movement != null)
                .ToArray();
            if (
                movements.Length == 0
                || movements.Any(movement =>
                    !movement.IsObservation || !movement.ObservedAtTick.HasValue
                )
            )
                return false;
            reportAge = Math.Max(
                0,
                _game.CurrentTick - movements.Min(movement => movement.ObservedAtTick.Value)
            );
            int teamArrival = movements.Max(movement => movement.TicksRemaining());
            arrivalTicks = Math.Max(0, (officer.Movement?.TicksRemaining() ?? 0) - reportAge);
            remainingTicks =
                teamArrival
                + Math.Max(0, mission.MaxProgress - mission.CurrentProgress)
                - reportAge;
            return remainingTicks > arrivalTicks;
        }

        /// <summary>
        /// Checks whether known enemy mission personnel are acting against an owned planet.
        /// </summary>
        /// <param name="planet">The destination of the observed mission.</param>
        /// <param name="officer">The observed enemy participant.</param>
        /// <returns>True for a hostile mission directed at a currently owned planet.</returns>
        internal bool IsHostileMissionAtOwnedPlanet(Planet planet, Officer officer)
        {
            Mission mission = officer?.GetParentOfType<Mission>();
            return IsOwnedPlanet(planet)
                && mission?.HasInitiated == true
                && mission.LocationInstanceID == planet.InstanceID
                && mission.GetOwnerInstanceID() != _faction.InstanceID
                && mission.ConfigKey
                    is MissionTypeIDs.Abduction
                        or MissionTypeIDs.Assassination
                        or MissionTypeIDs.Espionage
                        or MissionTypeIDs.InciteUprising
                        or MissionTypeIDs.Rescue
                        or MissionTypeIDs.Sabotage;
        }

        /// <summary>
        /// Builds the owned fleet list.
        /// </summary>
        /// <returns>Owned fleets.</returns>
        private List<Fleet> BuildOwnedFleets()
        {
            if (_faction == null)
                return new List<Fleet>();

            return _faction
                .GetOwnedUnitsByType<Fleet>()
                .Where(fleet => fleet != null)
                .OrderBy(fleet => fleet.InstanceID)
                .ToList();
        }

        /// <summary>
        /// Builds the attack-ordered fleet list.
        /// </summary>
        /// <returns>Attack-ordered fleets.</returns>
        private List<Fleet> BuildAttackOrderedFleets()
        {
            return OwnedFleets.Where(HasAttackOrder).ToList();
        }

        /// <summary>
        /// Builds the fleet list assigned to orbital engagements.
        /// </summary>
        /// <returns>Engagement-ordered fleets.</returns>
        private List<Fleet> BuildEngagementOrderedFleets()
        {
            return OwnedFleets
                .Where(fleet => fleet?.Order?.OrderType == FleetOrderType.Engage)
                .ToList();
        }

        /// <summary>
        /// Builds the owned fleet list with active colonization orders.
        /// </summary>
        /// <returns>The colonization fleets.</returns>
        private List<Fleet> BuildColonizationOrderedFleets()
        {
            return OwnedFleets.Where(HasColonizationOrder).ToList();
        }

        /// <summary>
        /// Returns a planet's system x position.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <returns>The system x position.</returns>
        private int GetPlanetSystemPositionX(Planet planet)
        {
            return planet.GetParentOfType<PlanetSector>()?.PositionX ?? 0;
        }

        /// <summary>
        /// Returns queued production work on a planet for a manufacturing type.
        /// </summary>
        /// <param name="planet">The planet to inspect.</param>
        /// <param name="type">Manufacturing type to inspect.</param>
        /// <returns>The queued production work.</returns>
        private int GetQueuedProductionWork(Planet planet, ManufacturingType type)
        {
            if (
                planet == null
                || !planet
                    .GetManufacturingQueue()
                    .TryGetValue(type, out List<IManufacturable> manufacturingQueue)
            )
                return 0;

            return manufacturingQueue.Sum(item =>
                Math.Max(0, item.GetConstructionCost() - item.ManufacturingProgress)
            );
        }

        /// <summary>
        /// Returns whether a capital ship is ready for planning.
        /// </summary>
        /// <param name="capitalShip">The capital ship to inspect.</param>
        /// <returns>True if the capital ship is ready.</returns>
        private static bool IsReadyCapitalShip(CapitalShip capitalShip)
        {
            return capitalShip != null
                && capitalShip.ManufacturingStatus == ManufacturingStatus.Complete
                && capitalShip.Movement == null;
        }

        /// <summary>
        /// Returns projected combat value for a capital ship.
        /// </summary>
        /// <param name="capitalShip">Capital ship to inspect.</param>
        /// <returns>The projected combat value.</returns>
        public int GetProjectedCapitalShipCombatValue(CapitalShip capitalShip)
        {
            if (capitalShip == null)
                return 0;

            int starfighterCombat = capitalShip
                .GetChildren<Starfighter>()
                .Where(starfighter => starfighter != null)
                .Sum(GetProjectedStarfighterCombatValue);

            return capitalShip.GetProjectedCombatValue() + starfighterCombat;
        }

        /// <summary>
        /// Returns projected capital-target combat value for a capital ship.
        /// </summary>
        /// <param name="capitalShip">Capital ship to inspect.</param>
        /// <returns>The projected capital-target combat value.</returns>
        public int GetProjectedCapitalShipCombatValueAgainstCapitalShips(CapitalShip capitalShip)
        {
            return SpaceCombatStrengthCalculator.GetProjectedCapitalShipCombatValueAgainstCapitalShips(
                capitalShip,
                _game.Config.Combat.SpaceCombat
            );
        }

        /// <summary>
        /// Returns current ready combat value for a capital ship.
        /// </summary>
        /// <param name="capitalShip">Capital ship to inspect.</param>
        /// <returns>The ready combat value.</returns>
        public int GetReadyCapitalShipCombatValue(CapitalShip capitalShip)
        {
            if (!IsReadyCapitalShip(capitalShip))
                return 0;

            return capitalShip.GetCombatValue()
                + capitalShip
                    .GetChildren<Starfighter>()
                    .Where(starfighter => starfighter != null)
                    .Sum(starfighter => starfighter.GetCombatValue());
        }

        /// <summary>
        /// Returns projected combat value for a starfighter unit.
        /// </summary>
        /// <param name="starfighter">Starfighter to inspect.</param>
        /// <returns>The projected combat value.</returns>
        private static int GetProjectedStarfighterCombatValue(Starfighter starfighter)
        {
            return starfighter.GetProjectedCombatValue();
        }

        /// <summary>
        /// Returns whether a regiment is ready for planning.
        /// </summary>
        /// <param name="regiment">The regiment to inspect.</param>
        /// <returns>True if the regiment is ready.</returns>
        private static bool IsReadyRegiment(Regiment regiment)
        {
            return regiment != null
                && regiment.ManufacturingStatus == ManufacturingStatus.Complete
                && regiment.Movement == null;
        }

        /// <summary>
        /// Returns a cached value by string key.
        /// </summary>
        /// <param name="cache">Cache to use.</param>
        /// <param name="key">Cache key.</param>
        /// <param name="createValue">Value factory used on cache miss.</param>
        /// <returns>The cached or created value.</returns>
        /// <typeparam name="TValue">The t value type.</typeparam>
        private static TValue GetOrAdd<TValue>(
            Dictionary<string, TValue> cache,
            string key,
            Func<TValue> createValue
        )
        {
            if (string.IsNullOrEmpty(key))
                return createValue();

            if (!cache.TryGetValue(key, out TValue value))
            {
                value = createValue();
                cache[key] = value;
            }

            return value;
        }

        /// <summary>
        /// Returns a cached value by manufacturing type.
        /// </summary>
        /// <param name="cache">Cache to use.</param>
        /// <param name="key">Cache key.</param>
        /// <param name="createValue">Value factory used on cache miss.</param>
        /// <returns>The cached or created value.</returns>
        /// <typeparam name="TValue">The t value type.</typeparam>
        private static TValue GetOrAdd<TValue>(
            Dictionary<ManufacturingType, TValue> cache,
            ManufacturingType key,
            Func<TValue> createValue
        )
        {
            if (!cache.TryGetValue(key, out TValue value))
            {
                value = createValue();
                cache[key] = value;
            }

            return value;
        }

        /// <summary>
        /// Returns a cached value by composite key.
        /// </summary>
        /// <param name="cache">The cache to use, or null for a live calculation.</param>
        /// <param name="key">Cache key.</param>
        /// <param name="createValue">Value factory used on cache miss.</param>
        /// <returns>The cached or created value.</returns>
        /// <typeparam name="TKey">The t key type.</typeparam>
        /// <typeparam name="TValue">The t value type.</typeparam>
        private static TValue GetOrAdd<TKey, TValue>(
            Dictionary<TKey, TValue> cache,
            TKey key,
            Func<TValue> createValue
        )
        {
            if (cache == null)
                return createValue();
            if (!cache.TryGetValue(key, out TValue value))
            {
                value = createValue();
                cache[key] = value;
            }

            return value;
        }
    }
}
