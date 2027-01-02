using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.AI.Demands;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;
using Rebellion.AI.Selectors;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Mathematics;
using Rebellion.Util.Random;

namespace Rebellion.AI
{
    /// <summary>
    /// Describes how the AI intends to use an available special-forces unit this turn.
    /// </summary>
    public enum SpecialForcesIntent
    {
        PrimaryAgent,
        Decoy,
        Reserve,
    }

    /// <summary>
    /// Shared state for one faction AI turn.
    /// </summary>
    public sealed class AITurnContext
    {
        // Turn Dependencies.
        public GameRoot Game { get; }
        public Faction Faction { get; }
        public IRandomNumberProvider Random { get; }
        public MissionCommands Missions { get; }
        public MissionQueries MissionQueries { get; }
        public MovementCommands Movement { get; }
        public MovementQueries MovementQueries { get; }
        public HeadquartersCommands Headquarters { get; }
        public HeadquartersQueries HeadquartersQueries { get; }
        public PersonnelCommands OfficerCommands { get; }
        public ManufacturingCommands Manufacturing { get; }
        public MaintenanceCommands Maintenance { get; }
        public BombardmentCommands Bombardment { get; }
        public BombardmentQueries BombardmentQueries { get; }
        public PlanetaryAssaultCommands PlanetaryAssault { get; }
        public PlanetaryAssaultQueries PlanetaryAssaultQueries { get; }
        public GalaxyMap FactionView { get; }
        public AIAssessment Assessment { get; }
        public AIStrategicPlan StrategicPlan { get; }
        public IReadOnlyList<SpecialForces> UnlockedSpecialForcesTemplates { get; }
        public int AvailableProjectedMaintenanceHeadroom
        {
            get
            {
                EnsureManufacturingBudget();
                return _availableManufacturingHeadroom;
            }
        }

        // Turn Output.
        /// <summary>
        /// Gets whether this turn can assign new strategic objectives and resources.
        /// </summary>
        internal bool IsDecisionTick { get; set; } = true;

        public bool HasGeneratedProductionDemands { get; private set; }
        public IReadOnlyCollection<AIAttackDemand> AttackDemands => _attackDemands.Values;
        public IReadOnlyList<AIProductionDemand> ProductionDemands => _productionDemands;
        public IReadOnlyList<Fleet> FleetProductionPriorities { get; private set; } =
            Array.Empty<Fleet>();
        public IReadOnlyList<AIProposal> Proposals => _proposals;
        public IReadOnlyList<AIProposal> SelectedProposals => _selectedProposals;

        /// <summary>
        /// Gets or sets shared reservations for selection stages within this faction turn.
        /// </summary>
        internal AISelectionState SelectionState { get; set; }

        /// <summary>
        /// Gets or sets the production selector retaining this turn's accepted budgets and claims.
        /// </summary>
        internal AIProductionSelector ProductionSelector { get; set; }

        /// <summary>
        /// Gets or sets the proposal boundary already considered by an earlier selection stage.
        /// </summary>
        internal int SelectionProposalCount { get; set; }
        public IReadOnlyList<GameResult> Results => _results;

        private IReadOnlyList<AIProductionDemand> _productionDemands =
            Array.Empty<AIProductionDemand>();
        private readonly Dictionary<string, AIAttackDemand> _attackDemands = new(
            StringComparer.Ordinal
        );
        private readonly Dictionary<
            (string Fleet, string Planet),
            AIAttackDemand
        > _fleetAttackDemands = new();
        private Dictionary<Fleet, AIFleetDeparture> _fleetDepartures;
        private readonly Dictionary<string, int> _readyAttackActionTicks = new(
            StringComparer.Ordinal
        );
        private readonly List<AIProposal> _proposals = new List<AIProposal>();
        private readonly List<AIProposal> _selectedProposals = new List<AIProposal>();
        private readonly List<GameResult> _results = new List<GameResult>();
        private readonly Dictionary<SpecialForces, SpecialForcesIntent> _specialForcesIntents =
            new Dictionary<SpecialForces, SpecialForcesIntent>();
        private readonly Dictionary<
            string,
            Mission.MissionEvaluationState
        > _missionEvaluationStates = new Dictionary<string, Mission.MissionEvaluationState>(
            StringComparer.Ordinal
        );
        private readonly HashSet<SpecialForces> _headquartersEspionageAgents;
        private readonly HashSet<SpecialForces> _localEspionageAgents;
        private readonly HashSet<SpecialForces> _manufacturingInterceptionAgents;
        private readonly HashSet<string> _unlockedSpecialForcesMissionTypes;
        private bool _hasManufacturingBudget;
        private int _availableManufacturingHeadroom;
        private AIProductionProposalScorer.InfrastructureAssessment _infrastructureScoring;

        /// <summary>
        /// Gets the infrastructure input shared by the current synchronous scoring pass.
        /// </summary>
        internal AIProductionProposalScorer.InfrastructureAssessment InfrastructureScoring =>
            _infrastructureScoring ?? new AIProductionProposalScorer.InfrastructureAssessment(this);

        /// <summary>
        /// Reuses physical infrastructure measurements while a synchronous pass leaves the map unchanged.
        /// </summary>
        /// <returns>A scope to dispose before yielding control or executing commands.</returns>
        internal InfrastructureScoringScope BeginInfrastructureScoring()
        {
            InfrastructureScoringScope scope = new(this, _infrastructureScoring);
            _infrastructureScoring ??= new AIProductionProposalScorer.InfrastructureAssessment(
                this
            );
            return scope;
        }

        /// <summary>
        /// Restores the previous scoring scope when a synchronous pass completes.
        /// </summary>
        internal readonly struct InfrastructureScoringScope : IDisposable
        {
            private readonly AITurnContext _context;
            private readonly AIProductionProposalScorer.InfrastructureAssessment _previous;

            /// <summary>
            /// Captures the assessment previously assigned to the context.
            /// </summary>
            /// <param name="context">The turn context holding the assessment.</param>
            /// <param name="previous">The enclosing assessment, if any.</param>
            public InfrastructureScoringScope(
                AITurnContext context,
                AIProductionProposalScorer.InfrastructureAssessment previous
            )
            {
                _context = context;
                _previous = previous;
            }

            /// <summary>
            /// Ends reuse of the assessment when the scoring pass finishes.
            /// </summary>
            public void Dispose()
            {
                _context._infrastructureScoring = _previous;
            }
        }

        /// <summary>
        /// Creates a turn context.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="faction">The faction being processed.</param>
        /// <param name="missions">Mission system used by mission proposals.</param>
        /// <param name="movement">Movement system used by movement proposals.</param>
        /// <param name="manufacturing">Manufacturing system used by production proposals.</param>
        /// <param name="bombardment">Bombardment system used by fleet attack proposals.</param>
        /// <param name="planetaryAssault">Planetary-assault system used by fleet attack proposals.</param>
        /// <param name="random">RNG provider used by probabilistic decisions.</param>
        /// <param name="assessment">The completed faction assessment for this turn.</param>
        /// <param name="strategicPlan">The strategic allocations derived from the assessment.</param>
        /// <param name="factionView">The faction-visible galaxy state for this turn.</param>
        /// <param name="maintenance">Maintenance system used to project production capacity.</param>
        /// <param name="headquarters">Headquarters system used by relocation proposals.</param>
        /// <param name="officerCommands">Officer command appointment operations.</param>
        /// <param name="missionQueries">Optional mission queries prepared for the current assessment.</param>
        public AITurnContext(
            GameRoot game,
            Faction faction,
            MissionCommands missions,
            MovementCommands movement,
            ManufacturingCommands manufacturing,
            BombardmentCommands bombardment,
            PlanetaryAssaultCommands planetaryAssault,
            IRandomNumberProvider random,
            AIAssessment assessment,
            AIStrategicPlan strategicPlan,
            GalaxyMap factionView = null,
            MaintenanceCommands maintenance = null,
            HeadquartersCommands headquarters = null,
            PersonnelCommands officerCommands = null,
            MissionQueries missionQueries = null
        )
        {
            Game = game;
            Faction = faction;
            Missions = missions;
            MissionQueries =
                missionQueries
                ?? (
                    game == null ? null
                    : assessment == null ? new MissionQueries(game)
                    : new MissionQueries(
                        game,
                        assessment.GetMissionDetectorCommander,
                        new MissionEncounterOdds.Cache(
                            game.Config.AI.MissionPlanning.EncounterCacheCapacity
                        ),
                        reuseObservedState: true
                    )
                );
            Movement = movement;
            MovementQueries = game == null ? null : new MovementQueries(game);
            Headquarters = headquarters;
            OfficerCommands = officerCommands;
            HeadquartersQueries = game == null ? null : new HeadquartersQueries(game);
            Manufacturing = manufacturing;
            Maintenance = maintenance;
            Bombardment = bombardment;
            BombardmentQueries = game == null ? null : new BombardmentQueries(game);
            PlanetaryAssault = planetaryAssault;
            PlanetaryAssaultQueries = game == null ? null : new PlanetaryAssaultQueries(game);
            Random = random;
            FactionView = factionView;
            Assessment = assessment;
            StrategicPlan = strategicPlan;
            UnlockedSpecialForcesTemplates =
                faction
                    ?.GetUnlockedTechnologies(ManufacturingType.Troop)
                    .Select(technology => technology.GetReference())
                    .OfType<SpecialForces>()
                    .ToList()
                ?? new List<SpecialForces>();
            _unlockedSpecialForcesMissionTypes = UnlockedSpecialForcesTemplates
                .SelectMany(unit => unit.AllowedMissionTypeIDs)
                .ToHashSet(StringComparer.Ordinal);
            _headquartersEspionageAgents =
                faction?.Settings?.Headquarters?.IsMobile == true
                && assessment?.FactionHeadquarters != null
                    ? assessment
                        .AvailableMissionParticipants.OfType<SpecialForces>()
                        .Where(unit =>
                            unit.CanPerformMission(MissionTypeIDs.Espionage)
                            && unit.GetParentOfType<Planet>() == assessment.FactionHeadquarters
                        )
                        .ToHashSet()
                    : new HashSet<SpecialForces>();
            _localEspionageAgents = BuildLocalEspionageAgents();
            _manufacturingInterceptionAgents = BuildManufacturingInterceptionAgents();
            StrategicPlan?.SetManufacturingInterceptionAgents(_manufacturingInterceptionAgents);
        }

        /// <summary>
        /// Replaces the score-free attack demands generated for this turn.
        /// </summary>
        /// <param name="demands">The generated attack demands.</param>
        public void SetAttackDemands(IEnumerable<AIAttackDemand> demands)
        {
            _attackDemands.Clear();
            _fleetAttackDemands.Clear();
            if (demands == null)
                return;

            foreach (AIAttackDemand demand in demands)
            {
                string targetId = demand?.TargetPlanet?.InstanceID;
                if (!string.IsNullOrEmpty(targetId))
                    _attackDemands[targetId] = demand;
            }
        }

        /// <summary>
        /// Returns the observed mission odds for a proposal during this AI turn.
        /// </summary>
        /// <param name="proposal">The mission proposal to evaluate.</param>
        /// <param name="includePersonnelLoss">Whether to calculate personnel-loss risk.</param>
        /// <returns>The mission odds, or null when the proposal cannot create a mission.</returns>
        internal MissionOdds GetMissionOdds(
            AIMissionProposal proposal,
            bool includePersonnelLoss = true
        )
        {
            if (proposal?.TargetPlanet == null || MissionQueries == null || Assessment == null)
                return null;

            string planetId = proposal.TargetPlanet.InstanceID;
            if (
                !_missionEvaluationStates.TryGetValue(
                    planetId,
                    out Mission.MissionEvaluationState evaluationState
                )
            )
            {
                evaluationState = new Mission.MissionEvaluationState(Game, proposal.TargetPlanet);
                _missionEvaluationStates.Add(planetId, evaluationState);
            }

            return MissionQueries.GetMissionOdds(
                proposal.CreateContext(),
                Assessment.GetMissionDetectors,
                includePersonnelLoss,
                evaluationState
            );
        }

        /// <summary>
        /// Returns the generated attack demand for a known planet.
        /// </summary>
        /// <param name="planet">The known target planet.</param>
        /// <param name="fleet">Optional attacking fleet whose arrival was assessed.</param>
        /// <returns>The attack demand, or null when the target has no generated demand.</returns>
        public AIAttackDemand GetAttackDemand(Planet planet, Fleet fleet = null)
        {
            if (
                planet != null
                && fleet != null
                && _fleetAttackDemands.TryGetValue(
                    (fleet.InstanceID, planet.InstanceID),
                    out AIAttackDemand arrivalDemand
                )
            )
                return arrivalDemand;
            return
                planet != null
                && _attackDemands.TryGetValue(planet.InstanceID, out AIAttackDemand demand)
                ? demand
                : null;
        }

        /// <summary>
        /// Resolves ground-force requirements against the turn's measured attack demand.
        /// </summary>
        /// <param name="planet">The target whose current defenses are assessed.</param>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="projected">Whether to include units committed to the fleet.</param>
        /// <param name="additionalBombardmentStrength">Additional proposed bombardment strength.</param>
        /// <returns>The required regiment count and attack strength after available bombardment.</returns>
        internal (int Count, int Strength) GetAttackRegimentRequirements(
            Planet planet,
            Fleet fleet,
            bool projected = false,
            int additionalBombardmentStrength = 0
        )
        {
            AIAttackDemand demand = GetAttackDemand(planet, fleet);
            if (demand == null)
                return (0, 0);
            AIFleetDeparture departure = GetFleetDeparture(fleet, planet);
            var departingRegiments = departure?.GetRegiments();
            int defendingRegiments =
                departure == null ? 0 : Assessment.GetDefendingRegimentCount(planet);
            bool canBombard =
                departure == null
                    ? Assessment.CanBombardDefenders(
                        fleet,
                        planet,
                        projected,
                        additionalBombardmentStrength,
                        demand.ShieldStrength
                    )
                    : defendingRegiments > 0
                        && (long)departure.GetBombardmentStrength()
                            + Math.Max(0, additionalBombardmentStrength)
                            - demand.ShieldStrength
                            >= defendingRegiments;
            var required = demand.GetRegimentRequirements(
                canBombard,
                departingRegiments?.Capacity
                    ?? (
                        projected
                            ? Assessment.GetFleetRegimentCapacity(fleet)
                            : Assessment.GetReadyFleetRegimentCapacity(fleet)
                    )
            );
            if (
                required.Strength > 0
                && !demand.IsAssaultBlockedByShields
                && fleet?.Order?.OrderType == FleetOrderType.Attack
                && fleet.Order.TargetPlanetId == planet.InstanceID
                && Assessment.IsEnemyPlanet(planet)
            )
            {
                int committedCount =
                    departingRegiments?.Count
                    ?? (
                        projected
                            ? fleet.GetAssignedRegimentCount()
                            : Assessment.GetReadyFleetRegimentCount(fleet)
                    );
                if (
                    committedCount >= required.Count
                    && (
                        departure?.GetAssaultSuccessPercent(planet)
                        ?? Assessment.GetPlanetaryAssaultSuccessPercent(
                            fleet,
                            planet,
                            projected: projected
                        )
                    ) < Game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultSuccessPercent
                )
                    required.Count = committedCount + 1;
            }
            return required;
        }

        /// <summary>
        /// Returns whether ready bombardment can damage military targets at the assessed arrival.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="planet">The known attack target.</param>
        /// <returns>True when bombardment exceeds the expected shields and has military targets.</returns>
        internal bool CanBombardAttackTarget(Fleet fleet, Planet planet)
        {
            AIAttackDemand demand = GetAttackDemand(planet, fleet);
            int shieldStrength = Math.Max(
                demand?.ShieldStrength ?? 0,
                Assessment.GetBombardmentShieldStrength(planet)
            );
            return fleet != null
                && planet != null
                && (
                    GetFleetDeparture(fleet, planet)?.GetBombardmentStrength()
                    ?? Assessment.GetFleetBombardmentStrength(fleet)
                ) > shieldStrength
                && (Assessment.HasBombardmentTargets(planet) || shieldStrength > 0);
        }

        /// <summary>
        /// Returns whether ready forces can clear military targets and complete the resulting occupation.
        /// </summary>
        /// <param name="fleet">The fleet supplying ready bombardment.</param>
        /// <param name="planet">The faction-visible target.</param>
        /// <returns>True when surviving bombardment penetrates shields and the required occupation force is ready.</returns>
        internal bool CanUseMilitaryBombardment(Fleet fleet, Planet planet)
        {
            if (fleet == null || planet == null || !Assessment.HasBombardmentTargets(planet))
                return false;

            AIAttackDemand demand = GetAttackDemand(planet, fleet);
            if (demand == null)
                return false;

            AIFleetDeparture departure = GetFleetDeparture(fleet, planet);
            var departingRegiments = departure?.GetRegiments();
            var required = demand.GetRegimentRequirements(
                canBombardDefenders: true,
                departingRegiments?.Capacity ?? Assessment.GetReadyFleetRegimentCapacity(fleet)
            );
            if (
                (departingRegiments?.Count ?? Assessment.GetReadyFleetRegimentCount(fleet))
                < required.Count
            )
                return false;

            int shields = Math.Max(
                demand.ShieldStrength,
                Assessment.GetBombardmentShieldStrength(planet)
            );
            return (
                    departure?.GetBombardmentStrengthAfterDefense(planet)
                    ?? Assessment.GetBombardmentStrengthAfterDefenseFire(fleet, planet)
                ) > shields;
        }

        /// <summary>
        /// Returns whether a fleet can launch bombardment with the force required to secure the target.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="planet">The faction-visible attack target.</param>
        /// <returns>True when naval departure, surviving bombardment, and occupation requirements are satisfied.</returns>
        internal bool CanLaunchBombardment(Fleet fleet, Planet planet)
        {
            return Assessment.GetPlanetOrbitalIntelAge(planet) != int.MaxValue
                && HasAttackNavalReadiness(fleet, planet, GetAttackDemand(planet, fleet))
                && CanUseMilitaryBombardment(fleet, planet);
        }

        /// <summary>
        /// Checks the naval requirements shared by capture and bombardment departures.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="planet">The faction-visible attack target.</param>
        /// <param name="demand">The assessed combat and bombardment requirements.</param>
        /// <returns>True when ready ships satisfy the existing departure requirements.</returns>
        private bool HasAttackNavalReadiness(Fleet fleet, Planet planet, AIAttackDemand demand)
        {
            if (
                fleet == null
                || demand == null
                || !HasCurrentHeadquartersAttackIntel(fleet, planet)
                || !StrategicPlan.CanPrepareFleetDeparture(fleet, this)
            )
                return false;

            AIFleetDeparture departure = GetFleetDeparture(fleet, planet);
            if (departure == null && !fleet.HasOperationalCapitalShips())
                return false;
            int combat =
                departure?.CombatStrength
                ?? Assessment.GetReadyFleetCombatValueAgainstCapitalShips(fleet);
            return combat > 0
                && combat >= demand.CombatStrength
                && (
                    departure?.GetBombardmentStrength()
                    ?? Assessment.GetFleetBombardmentStrength(fleet)
                ) >= demand.BombardmentStrength;
        }

        /// <summary>
        /// Checks whether a fleet can plan a local move or an interplanetary route that supports detachment.
        /// </summary>
        /// <param name="fleet">The owned fleet indexed for this turn.</param>
        /// <param name="destination">The prospective destination.</param>
        /// <returns>True when the route can proceed or be prepared with the assessed fleet composition.</returns>
        internal bool CanPlanFleetTravel(Fleet fleet, Planet destination) =>
            fleet != null
            && destination != null
            && (
                Assessment.GetFleetPlanet(fleet)?.InstanceID == destination.InstanceID
                || fleet.Movement != null
                || Assessment.CanPlanFleetDeparture(fleet)
            );

        /// <summary>
        /// Estimates the remaining journey to one fleet's prospective attack target.
        /// </summary>
        /// <param name="fleet">The fleet being assessed.</param>
        /// <param name="planet">The known destination.</param>
        /// <returns>The arrival delay, or the maximum integer when the fleet has no known location.</returns>
        internal int GetAttackArrivalTicks(Fleet fleet, Planet planet)
        {
            Planet origin = Assessment.GetFleetPlanet(fleet);
            if (origin == null || planet == null || MovementQueries == null)
                return int.MaxValue;

            long arrivalTicks = fleet.Movement?.TicksRemaining() ?? 0;
            if (origin.InstanceID != planet.InstanceID)
            {
                int splitRating =
                    fleet.Movement == null ? Assessment.GetSplitFleetTravelRating(fleet) : 0;
                int rating =
                    splitRating > 0
                        ? splitRating
                        : Assessment.GetFleetTravelRating(fleet, MovementQueries);
                arrivalTicks += MovementQueries.CalculateShipTransitTicks(origin, planet, rating);
            }
            return (int)Math.Min(int.MaxValue, arrivalTicks);
        }

        /// <summary>
        /// Checks headquarters intelligence at the time a fleet is expected to reach its target.
        /// </summary>
        /// <param name="fleet">The fleet whose journey is assessed.</param>
        /// <param name="planet">The prospective attack target.</param>
        /// <returns>True when the headquarters age limit permits this journey.</returns>
        internal bool HasCurrentHeadquartersAttackIntel(Fleet fleet, Planet planet)
        {
            return Assessment.HasCurrentHeadquartersAttackIntel(
                planet,
                planet?.IsHeadquarters == true ? GetAttackArrivalTicks(fleet, planet) : 0
            );
        }

        /// <summary>
        /// Separates fleet launch readiness from the regiments needed to complete the attack.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="planet">The faction-visible attack target.</param>
        /// <param name="additionalRegimentCapacity">Additional ready troop berths to assess without changing the fleet.</param>
        /// <returns>Whether the fleet and its regiments satisfy their launch requirements.</returns>
        internal (bool FleetReady, bool RegimentsReady) GetAttackReadiness(
            Fleet fleet,
            Planet planet,
            int additionalRegimentCapacity = 0
        )
        {
            return GetAttackReadiness(fleet, planet, out _, additionalRegimentCapacity);
        }

        /// <summary>
        /// Separates launch readiness while returning the ready army requirements measured during this evaluation.
        /// </summary>
        /// <param name="fleet">The attacking fleet.</param>
        /// <param name="planet">The faction-visible attack target.</param>
        /// <param name="readyRequirements">Receives ready regiment requirements after naval readiness passes, or the default tuple otherwise.</param>
        /// <param name="additionalRegimentCapacity">Additional ready troop berths to assess without changing the fleet.</param>
        /// <returns>Whether the fleet and its regiments satisfy their launch requirements.</returns>
        internal (bool FleetReady, bool RegimentsReady) GetAttackReadiness(
            Fleet fleet,
            Planet planet,
            out (int Count, int Strength) readyRequirements,
            int additionalRegimentCapacity = 0
        )
        {
            readyRequirements = default;
            AIAttackDemand demand = GetAttackDemand(planet, fleet);
            if (!HasAttackNavalReadiness(fleet, planet, demand))
                return default;

            readyRequirements = GetAttackRegimentRequirements(planet, fleet);
            AIFleetDeparture departure = GetFleetDeparture(fleet, planet);
            var departingRegiments = departure?.GetRegiments();
            if (
                (long)(
                    departingRegiments?.Capacity ?? Assessment.GetReadyFleetRegimentCapacity(fleet)
                ) + Math.Max(0, additionalRegimentCapacity)
                < readyRequirements.Count
            )
                return default;

            bool canBombard = CanBombardAttackTarget(fleet, planet);
            if (!canBombard && demand.IsAssaultBlockedByShields)
                return default;

            bool regimentsReady =
                (departingRegiments?.Count ?? Assessment.GetReadyFleetRegimentCount(fleet))
                    >= readyRequirements.Count
                && (
                    departingRegiments?.Strength
                    ?? Assessment.GetReadyFleetRegimentAttackStrength(fleet)
                ) >= readyRequirements.Strength
                && (
                    canBombard
                    || (
                        departure?.GetAssaultSuccessPercent(planet)
                        ?? Assessment.GetPlanetaryAssaultSuccessPercent(fleet, planet)
                    ) >= Game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultSuccessPercent
                );
            return (true, regimentsReady);
        }

        /// <summary>
        /// Counts the current attack capabilities satisfied by a fleet.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The attack target.</param>
        /// <returns>The number of satisfied attack capabilities.</returns>
        internal int CountCurrentAttackCapabilities(Fleet fleet, Planet targetPlanet)
        {
            var ready = GetAttackCapabilities(fleet, targetPlanet);
            return (ready.Operational ? 1 : 0)
                + (ready.Combat ? 1 : 0)
                + (ready.Regiments ? 1 : 0)
                + (ready.Capacity ? 1 : 0)
                + (ready.Strength ? 1 : 0)
                + (ready.Bombardment ? 1 : 0);
        }

        /// <summary>
        /// Checks each attack requirement against the ships and passengers that can depart.
        /// </summary>
        /// <param name="fleet">The fleet preparing to attack.</param>
        /// <param name="target">The known attack target.</param>
        /// <returns>The capability checks shared by allocation and readiness reporting.</returns>
        public (
            bool Operational,
            bool Combat,
            bool Regiments,
            bool Capacity,
            bool Strength,
            bool Bombardment
        ) GetAttackCapabilities(Fleet fleet, Planet target)
        {
            AIAttackDemand demand = GetAttackDemand(target, fleet);
            if (demand == null)
                return default;
            var required = GetAttackRegimentRequirements(target, fleet);
            AIFleetDeparture departure = GetFleetDeparture(fleet, target);
            var troops = departure?.GetRegiments();
            int combat =
                departure?.CombatStrength
                ?? Assessment.GetReadyFleetCombatValueAgainstCapitalShips(fleet);
            return (
                fleet?.HasOperationalCapitalShips() == true,
                combat > 0 && combat >= demand.CombatStrength,
                (troops?.Count ?? Assessment.GetReadyFleetRegimentCount(fleet)) >= required.Count,
                (troops?.Capacity ?? Assessment.GetReadyFleetRegimentCapacity(fleet))
                    >= required.Count,
                (troops?.Strength ?? Assessment.GetReadyFleetRegimentAttackStrength(fleet))
                    >= required.Strength,
                (
                    departure?.GetBombardmentStrength()
                    ?? Assessment.GetFleetBombardmentStrength(fleet)
                ) >= demand.BombardmentStrength
            );
        }

        /// <summary>
        /// Measures the force available for an attack when considering ship transfers.
        /// </summary>
        /// <param name="fleet">The fleet requesting reinforcements.</param>
        /// <param name="target">The attack destination.</param>
        /// <returns>Combat, troop and bombardment values after any necessary split.</returns>
        internal (
            int Combat,
            int Count,
            int Capacity,
            int Strength,
            int Bombardment
        ) GetProjectedAttackForce(Fleet fleet, Planet target)
        {
            AIFleetDeparture departure = GetFleetDeparture(fleet, target);
            var troops = departure?.GetRegiments();
            return (
                departure?.CombatStrength
                    ?? Assessment.GetProjectedFleetCombatValueAgainstCapitalShips(fleet),
                troops?.Count ?? Assessment.GetFleetLoadedRegimentCount(fleet),
                troops?.Capacity ?? Assessment.GetFleetRegimentCapacity(fleet),
                troops?.Strength ?? Assessment.GetProjectedFleetRegimentAttackStrength(fleet),
                departure?.GetBombardmentStrength()
                    ?? Assessment.GetProjectedFleetBombardmentStrength(fleet)
            );
        }

        /// <summary>
        /// Returns whether a fleet can defeat known orbital defenders.
        /// </summary>
        /// <param name="fleet">The fleet to inspect.</param>
        /// <param name="targetPlanet">The target planet.</param>
        /// <param name="projected">Whether an existing order may count committed reinforcements.</param>
        /// <param name="refreshDeparture">Whether to recheck the live ships before departure.</param>
        /// <returns>True when ready combat strength satisfies the orbital demand.</returns>
        internal bool CanWinOrbitalCombat(
            Fleet fleet,
            Planet targetPlanet,
            bool projected = false,
            bool refreshDeparture = false
        )
        {
            int required = GetAttackDemand(targetPlanet, fleet)?.OrbitalStrength ?? 0;
            return required > 0
                && fleet != null
                && GetOrbitalEngagementStrength(fleet, targetPlanet, projected, refreshDeparture)
                    >= required;
        }

        /// <summary>
        /// Checks whether this engagement needs a projected departure after separating damaged ships.
        /// </summary>
        /// <param name="fleet">The fleet being evaluated.</param>
        /// <param name="target">The orbital engagement target.</param>
        /// <returns>True when the target is remote and only part of the fleet can travel.</returns>
        internal bool RequiresSplitDeparture(Fleet fleet, Planet target) =>
            fleet != null
            && target != null
            && fleet.Movement == null
            && Assessment.GetFleetPlanet(fleet)?.InstanceID != target.InstanceID
            && Assessment.GetSplitFleetTravelRating(fleet) > 0;

        /// <summary>
        /// Returns the force available for a remote attack that requires splitting the fleet.
        /// </summary>
        /// <param name="fleet">The fleet being evaluated.</param>
        /// <param name="target">The prospective destination.</param>
        /// <param name="refresh">Whether to recheck the live departure before committing orders.</param>
        /// <returns>The departing force, or null when the full fleet can be used.</returns>
        internal AIFleetDeparture GetFleetDeparture(
            Fleet fleet,
            Planet target,
            bool refresh = false
        ) => RequiresSplitDeparture(fleet, target) ? GetSplitDeparture(fleet, refresh) : null;

        /// <summary>
        /// Shares the projected ships and transfers for a split across the turn's decisions.
        /// </summary>
        /// <param name="fleet">The stationary fleet under consideration.</param>
        /// <param name="refresh">Whether to recheck the live composition.</param>
        /// <returns>The projected split, or null when separate departure is unavailable.</returns>
        internal AIFleetDeparture GetSplitDeparture(Fleet fleet, bool refresh = false)
        {
            if (
                fleet == null
                || fleet.Movement != null
                || Assessment.GetSplitFleetTravelRating(fleet) <= 0
            )
                return null;

            _fleetDepartures ??= new();
            if (refresh || !_fleetDepartures.TryGetValue(fleet, out AIFleetDeparture departure))
            {
                departure = AIFleetMovement.ProjectDeparture(this, fleet);
                _fleetDepartures[fleet] = departure;
            }
            return departure;
        }

        /// <summary>
        /// Checks whether the current force can launch an assault or a bombardment.
        /// </summary>
        /// <param name="fleet">The fleet preparing to depart.</param>
        /// <param name="target">The destination known to the faction.</param>
        /// <returns>Whether an attack can begin with the available ships and troops.</returns>
        internal bool CanLaunchAttack(Fleet fleet, Planet target)
        {
            if (Assessment.GetPlanetOrbitalIntelAge(target) == int.MaxValue)
                return false;

            var readiness = GetAttackReadiness(fleet, target);
            return (readiness.FleetReady && readiness.RegimentsReady)
                || CanLaunchBombardment(fleet, target);
        }

        /// <summary>
        /// Checks whether the departing ships can support assigning the fleet an attack target.
        /// </summary>
        /// <param name="fleet">The fleet requesting the target.</param>
        /// <param name="target">The prospective target.</param>
        /// <returns>True when an intact fleet or a sufficient departing force can claim the target.</returns>
        internal bool CanClaimAttackTarget(Fleet fleet, Planet target) =>
            CanPlanFleetTravel(fleet, target)
            && (!RequiresSplitDeparture(fleet, target) || CanLaunchAttack(fleet, target));

        /// <summary>
        /// Checks whether a fleet can take enough ready troops to a remote colony.
        /// </summary>
        /// <param name="fleet">The colonization fleet.</param>
        /// <param name="target">The proposed colony or campaign entry.</param>
        /// <param name="refresh">Whether to reassess passage immediately before leaving.</param>
        /// <returns>True when the troops can reach the colony or the fleet is already committed in transit.</returns>
        internal bool CanCarryColonists(Fleet fleet, Planet target, bool refresh = false)
        {
            if (
                fleet.Movement != null
                || Assessment.GetFleetPlanet(fleet)?.InstanceID == target.InstanceID
            )
                return true;

            int regiments =
                GetFleetDeparture(fleet, target, refresh)?.GetRegiments().Count
                ?? Assessment.GetReadyFleetRegimentCount(fleet);
            return regiments
                >= Math.Max(
                    1,
                    Game.Config.AI.FleetDeployment.ColonizationFleetMinimumRegimentCount
                );
        }

        /// <summary>
        /// Returns the strength a fleet can actually bring to a defense target.
        /// </summary>
        /// <param name="fleet">The prospective defender.</param>
        /// <param name="target">The threatened planet.</param>
        /// <returns>The strength of the ships and passengers that can reach the target.</returns>
        internal int GetDefenseCombatValue(Fleet fleet, Planet target) =>
            GetFleetDeparture(fleet, target)?.GetCombatValue()
            ?? Assessment.GetFleetCombatValue(fleet);

        /// <summary>
        /// Reads the force that can reach the target using one split projection per turn.
        /// </summary>
        /// <param name="fleet">The fleet being evaluated.</param>
        /// <param name="target">The orbital engagement target.</param>
        /// <param name="projected">Whether an existing order may count committed reinforcements.</param>
        /// <param name="refreshDeparture">Whether execution must check the current split composition.</param>
        /// <returns>The capital-target combat value available for the engagement.</returns>
        private int GetOrbitalEngagementStrength(
            Fleet fleet,
            Planet target,
            bool projected = false,
            bool refreshDeparture = false
        )
        {
            AIFleetDeparture departure = GetFleetDeparture(fleet, target, refreshDeparture);
            if (departure != null)
                return departure.CombatStrength;

            if (projected)
                return Assessment.GetProjectedFleetCombatValueAgainstCapitalShips(fleet);
            return fleet.HasOperationalCapitalShips()
                ? Assessment.GetReadyFleetCombatValueAgainstCapitalShips(fleet)
                : 0;
        }

        /// <summary>
        /// Stores an arrival-specific demand during attack assessment.
        /// </summary>
        /// <param name="fleet">The fleet whose travel time was assessed.</param>
        /// <param name="demand">The measured requirements at that fleet's arrival.</param>
        internal void SetFleetAttackDemand(Fleet fleet, AIAttackDemand demand)
        {
            _fleetAttackDemands[(fleet.InstanceID, demand.TargetPlanet.InstanceID)] = demand;
        }

        /// <summary>
        /// Reuses the nearest ready attack duration within this unchanged faction turn.
        /// </summary>
        /// <param name="fleet">The fleet whose attack alternatives are evaluated.</param>
        /// <param name="calculate">Calculates the nearest eligible action duration on a cache miss.</param>
        /// <returns>The shortest action duration, or the maximum integer when none is ready.</returns>
        internal int GetReadyAttackActionTicks(Fleet fleet, Func<int> calculate)
        {
            if (!_readyAttackActionTicks.TryGetValue(fleet.InstanceID, out int ticks))
            {
                ticks = calculate();
                _readyAttackActionTicks.Add(fleet.InstanceID, ticks);
            }
            return ticks;
        }

        /// <summary>
        /// Replaces the production demands generated for this turn.
        /// </summary>
        /// <param name="demands">The generated production demands in strategic order.</param>
        public void SetProductionDemands(IEnumerable<AIProductionDemand> demands)
        {
            _productionDemands =
                demands?.Where(demand => demand != null).ToArray()
                ?? Array.Empty<AIProductionDemand>();
            HasGeneratedProductionDemands = true;
        }

        /// <summary>
        /// Finds the current requirement for an exact queued manufacturing order.
        /// </summary>
        /// <param name="order">The queued object evaluated by production selection.</param>
        /// <returns>The first matching requirement, or null when the order has no current demand.</returns>
        internal AIProductionDemand GetCurrentProductionDemand(IManufacturable order)
        {
            if (order == null)
                return null;
            foreach (AIProductionDemand demand in _productionDemands)
                if (ReferenceEquals(demand.ExistingOrder, order))
                    return demand;
            return null;
        }

        /// <summary>
        /// Sets attack fleets in the order they receive suitable production capacity this turn.
        /// </summary>
        /// <param name="fleets">The ranked fleets, or null when no attack fleet needs production.</param>
        public void SetFleetProductionPriorities(IEnumerable<Fleet> fleets)
        {
            FleetProductionPriorities =
                fleets?.Where(fleet => fleet != null).Distinct().ToArray() ?? Array.Empty<Fleet>();
        }

        /// <summary>
        /// Adds one proposal to the turn.
        /// </summary>
        /// <param name="proposal">The proposal to add.</param>
        public void AddProposal(AIProposal proposal)
        {
            if (proposal != null)
                _proposals.Add(proposal);
        }

        /// <summary>
        /// Adds a batch of proposals to the turn.
        /// </summary>
        /// <param name="proposals">The proposals to add.</param>
        public void AddProposals(IEnumerable<AIProposal> proposals)
        {
            if (proposals == null)
                return;

            foreach (AIProposal proposal in proposals)
                AddProposal(proposal);
        }

        /// <summary>
        /// Replaces the selected proposal set.
        /// </summary>
        /// <param name="proposals">The selected proposals.</param>
        public void SetSelectedProposals(IEnumerable<AIProposal> proposals)
        {
            _selectedProposals.Clear();

            if (proposals == null)
                return;

            foreach (AIProposal proposal in proposals)
            {
                if (proposal != null)
                    _selectedProposals.Add(proposal);
            }
        }

        /// <summary>
        /// Returns the real maintenance capacity that must remain after one production order.
        /// </summary>
        /// <param name="demand">The production need being funded.</param>
        /// <returns>The upkeep buffer after accounting for the demand's economic role.</returns>
        internal int GetMinimumManufacturingHeadroom(AIProductionDemand demand)
        {
            if (demand?.RestoresMaintenanceCapacity == true)
                return 0;

            int reserve = Game.Config.AI.Selection.MaintenanceHeadroomReserve;
            if (
                demand?.Kind
                    is AIProductionDemandKind.ConstructionFacility
                        or AIProductionDemandKind.Shipyard
                && demand.InfrastructureHubIndex == 0
            )
                return Math.Max(0, reserve - StrategicPlan.ExpectedDiplomacyMaintenanceGain);

            return demand?.UsesDefensiveReserve == true
                ? Math.Max(
                    reserve,
                    IntegerMath.ScaleByPercentRoundedUp(
                        Assessment.MaintenanceCapacity,
                        Game.Config.AI.Infrastructure.PlanetaryDefenseMaintenanceReservePercent
                    )
                )
                : reserve;
        }

        /// <summary>
        /// Records the maintenance change produced by one manufacturing command.
        /// </summary>
        /// <param name="addedMaintenance">Maintenance committed by queued items.</param>
        /// <param name="releasedMaintenance">Maintenance released by removed items.</param>
        internal void RecordManufacturingMutation(int addedMaintenance, int releasedMaintenance)
        {
            if (!_hasManufacturingBudget)
            {
                EnsureManufacturingBudget();
                return;
            }

            long available =
                (long)_availableManufacturingHeadroom
                + Math.Max(0, releasedMaintenance)
                - Math.Max(0, addedMaintenance);
            _availableManufacturingHeadroom = (int)
                Math.Max(int.MinValue, Math.Min(int.MaxValue, available));
        }

        /// <summary>
        /// Invalidates manufacturing headroom after another proposal may have changed economy state.
        /// </summary>
        internal void InvalidateManufacturingBudget()
        {
            _hasManufacturingBudget = false;
        }

        /// <summary>
        /// Initializes the turn-scoped manufacturing budget from live economy state.
        /// </summary>
        private void EnsureManufacturingBudget()
        {
            if (_hasManufacturingBudget)
                return;

            _availableManufacturingHeadroom = CalculateAvailableManufacturingHeadroom();
            _hasManufacturingBudget = true;
        }

        /// <summary>
        /// Calculates current maintenance capacity minus projected maintenance cost.
        /// </summary>
        /// <returns>The faction's current manufacturing headroom.</returns>
        private int CalculateAvailableManufacturingHeadroom()
        {
            if (Game == null || Faction == null)
                return Assessment?.ProjectedMaintenanceHeadroom ?? 0;

            long available =
                (long)ResourceProductionQueries.CalculateMaintenanceCapacity(Game, Faction)
                - Faction.GetTotalProjectedMaintenanceCost();
            return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, available));
        }

        /// <summary>
        /// Records how a special-forces unit should be used during this AI turn.
        /// </summary>
        /// <param name="unit">The special-forces unit being assigned.</param>
        /// <param name="intent">The unit's turn-scoped staffing intent.</param>
        public void SetSpecialForcesIntent(SpecialForces unit, SpecialForcesIntent intent)
        {
            if (unit != null)
                _specialForcesIntents[unit] = intent;
        }

        /// <summary>
        /// Returns how a special-forces unit should be used during this AI turn.
        /// </summary>
        /// <param name="unit">The special-forces unit to inspect.</param>
        /// <returns>The assigned intent, or primary agent when no intent has been assigned.</returns>
        public SpecialForcesIntent GetSpecialForcesIntent(SpecialForces unit)
        {
            return unit != null && _specialForcesIntents.TryGetValue(unit, out var intent)
                ? intent
                : SpecialForcesIntent.PrimaryAgent;
        }

        /// <summary>
        /// Returns whether this faction can manufacture special forces for a mission type.
        /// </summary>
        /// <param name="missionTypeId">The mission capability to inspect.</param>
        /// <returns>True when an unlocked special-forces template supports the mission.</returns>
        public bool HasUnlockedSpecialForcesForMission(string missionTypeId)
        {
            return !string.IsNullOrEmpty(missionTypeId)
                && _unlockedSpecialForcesMissionTypes.Contains(missionTypeId);
        }

        /// <summary>
        /// Returns whether an available special-forces unit is an espionage agent stationed at
        /// this mobile faction's headquarters for the current turn.
        /// </summary>
        /// <param name="unit">The special-forces unit to inspect.</param>
        /// <returns>True when the unit is an available headquarters espionage agent.</returns>
        public bool IsHeadquartersEspionageAgent(SpecialForces unit)
        {
            return unit != null && _headquartersEspionageAgents.Contains(unit);
        }

        /// <summary>
        /// Returns whether this turn assigns the available agent to local headquarters or hub espionage.
        /// </summary>
        /// <param name="unit">The special-forces unit to inspect.</param>
        /// <returns>True for the selected available local agent at a covered planet.</returns>
        public bool IsLocalEspionageAgent(SpecialForces unit)
        {
            return unit != null && _localEspionageAgents.Contains(unit);
        }

        /// <summary>
        /// Returns the available special forces retained for local interceptions at a leading hub.
        /// </summary>
        /// <param name="unit">The available unit to inspect.</param>
        /// <returns>True when this turn reserves the unit for local abduction or assassination.</returns>
        public bool IsManufacturingInterceptionAgent(SpecialForces unit)
        {
            return unit != null && _manufacturingInterceptionAgents.Contains(unit);
        }

        /// <summary>
        /// Keeps a hub's interception agents on missions at their stationed planet.
        /// </summary>
        /// <param name="unit">The potential main participant or decoy.</param>
        /// <param name="missionTypeId">The proposed mission capability.</param>
        /// <param name="target">The mission's target planet.</param>
        /// <returns>True for unrestricted units or local officer-targeting work.</returns>
        public bool CanAssignManufacturingInterceptor(
            SpecialForces unit,
            string missionTypeId,
            Planet target
        )
        {
            return !IsManufacturingInterceptionAgent(unit)
                || missionTypeId is MissionTypeIDs.Abduction or MissionTypeIDs.Assassination
                    && target?.InstanceID == unit.GetParentOfType<Planet>()?.InstanceID;
        }

        /// <summary>
        /// Counts local interception personnel, including active missions, deliveries, and construction.
        /// </summary>
        /// <param name="planet">The hub to supply.</param>
        /// <param name="excluded">An existing manufacturing order omitted when measuring its continuation.</param>
        /// <returns>The supplied abduction-capable units after preserving one local spy.</returns>
        public int GetManufacturingInterceptionSupply(Planet planet, SpecialForces excluded = null)
        {
            return GetManufacturingInterceptionCandidates(planet)
                .Count(unit => !ReferenceEquals(unit, excluded));
        }

        /// <summary>
        /// Selects one available local spy per manufacturing hub or mobile headquarters.
        /// </summary>
        /// <returns>The strongest available spy at each covered planet.</returns>
        private HashSet<SpecialForces> BuildLocalEspionageAgents()
        {
            if (Assessment == null)
                return new HashSet<SpecialForces>();

            HashSet<Planet> planets = Assessment.GetManufacturingEspionagePlanets().ToHashSet();
            if (
                Faction?.Settings?.Headquarters?.IsMobile == true
                && Assessment.FactionHeadquarters != null
            )
                planets.Add(Assessment.FactionHeadquarters);

            return Assessment
                .AvailableMissionParticipants.OfType<SpecialForces>()
                .Where(unit =>
                    unit.CanPerformMission(MissionTypeIDs.Espionage)
                    && planets.Contains(unit.GetParentOfType<Planet>())
                )
                .GroupBy(unit => unit.GetParentOfType<Planet>())
                .Select(group =>
                    group
                        .OrderByDescending(unit => unit.GetEffectiveRating(SkillRating.Espionage))
                        .ThenBy(unit => unit.InstanceID, StringComparer.Ordinal)
                        .First()
                )
                .ToHashSet();
        }

        /// <summary>
        /// Selects each manufacturing hub's available interception complement after its spy.
        /// </summary>
        /// <returns>The available guards selected for manufacturing hubs.</returns>
        private HashSet<SpecialForces> BuildManufacturingInterceptionAgents()
        {
            if (Assessment == null)
                return new HashSet<SpecialForces>();

            HashSet<IMissionParticipant> available =
                Assessment.AvailableMissionParticipants.ToHashSet();
            return Assessment
                .GetManufacturingEspionagePlanets()
                .SelectMany(planet =>
                    GetManufacturingInterceptionCandidates(planet)
                        .Where(available.Contains)
                        .OrderByDescending(unit => unit.GetEffectiveRating(SkillRating.Combat))
                        .ThenBy(unit => unit.InstanceID, StringComparer.Ordinal)
                        .Take(
                            Math.Max(
                                0,
                                Game.Config.AI.Infrastructure.ManufacturingInterceptionAgentCount
                            )
                        )
                )
                .ToHashSet();
        }

        /// <summary>
        /// Identifies local abduction personnel without counting the same unit as a hub's spy.
        /// </summary>
        /// <param name="planet">The local mission base or delivery destination.</param>
        /// <returns>Owned abduction-capable units assigned directly to the planet or its missions.</returns>
        private IEnumerable<SpecialForces> GetManufacturingInterceptionCandidates(Planet planet)
        {
            List<SpecialForces> local = Assessment
                .OwnedSpecialForces.Where(unit =>
                    !unit.IsRetired
                    && unit.GetParent() is Planet or Mission
                    && unit.GetParentOfType<Planet>() == planet
                )
                .ToList();
            SpecialForces spy = local
                .Where(unit => unit.CanPerformMission(MissionTypeIDs.Espionage))
                .OrderByDescending(IsLocalEspionageAgent)
                .ThenBy(unit => unit.InstanceID, StringComparer.Ordinal)
                .FirstOrDefault();
            return local.Where(unit =>
                unit != spy && unit.CanPerformMission(MissionTypeIDs.Abduction)
            );
        }

        /// <summary>
        /// Adds one result to the turn.
        /// </summary>
        /// <param name="result">The result to add.</param>
        public void AddResult(GameResult result)
        {
            if (result != null)
                _results.Add(result);
        }

        /// <summary>
        /// Adds a batch of results to the turn.
        /// </summary>
        /// <param name="results">The results to add.</param>
        public void AddResults(IEnumerable<GameResult> results)
        {
            if (results == null)
                return;

            foreach (GameResult result in results)
                AddResult(result);
        }
    }
}
