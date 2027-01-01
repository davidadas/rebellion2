using System.Linq;
using NUnit.Framework;
using Rebellion.AI;
using Rebellion.AI.Phases;
using Rebellion.AI.Planners;
using Rebellion.AI.Proposals;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI.Proposals
{
    [TestFixture]
    public class AIMaintenanceRecoveryProposalTests
    {
        private GameRoot _game;
        private Faction _faction;
        private Planet _planet;
        private AITurnContext _context;

        /// <summary>
        /// Creates a faction whose effective deficit is smaller than its base deficit.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = AITestSceneBuilder.CreateGame(out _faction, out Faction _, TestConfig.Create());
            _game.Summary = new GameSummary { Difficulty = GameDifficulty.Hard };
            _game.SetFactionController(_faction.InstanceID, "ai", PlayerControllerType.AI);
            _game.Config.DifficultyModifiers[GameDifficulty.Hard] = new DifficultyModifiers
            {
                MaintenanceCapacityPercent = 125,
            };
            _game.Config.AI.Selection.MaintenanceRecovery.Enabled = true;
            _game.Config.AI.Selection.MaintenanceRecovery.TargetHeadroom = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(_game, "sector");
            _planet = AITestSceneBuilder.AddPlanet(
                _game,
                sector,
                "planet",
                _faction.InstanceID,
                rawResourceNodes: 2
            );
            AddResourcePair("initial");
            for (int index = 0; index < 4; index++)
            {
                Regiment regiment = AITestSceneBuilder.CreateRegiment(
                    "regiment-" + index,
                    _faction.InstanceID
                );
                regiment.MaintenanceCost = 20;
                _game.AttachNode(regiment, _planet);
            }
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
        }

        /// <summary>
        /// Revalidates effective solvency even when the assessment still records a deficit.
        /// </summary>
        [Test]
        public void CanSelect_HardBonusCoversLiveCosts_ReturnsFalse()
        {
            AIMaintenanceRecoveryProposal proposal = CreateProposal();
            _game.DeleteNode(_planet.GetChildren<Regiment>().First());

            Assert.AreEqual(
                -10,
                ResourceProductionQueries.GetBaseMaintenanceHeadroom(_game, _faction)
            );
            Assert.IsFalse(proposal.CanSelect(_context));
        }

        /// <summary>
        /// Retires only enough units to cover the effective deficit.
        /// </summary>
        [Test]
        public void Execute_HardBonusReducesDeficit_RetiresOneUnit()
        {
            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            proposal.Execute(_context);

            Assert.AreEqual(3, _planet.GetChildren<Regiment>().Count);
        }

        /// <summary>
        /// Includes unfinished production in the effective maintenance deficit.
        /// </summary>
        [Test]
        public void Execute_UnfinishedOrders_ReservesTheirMaintenance()
        {
            Regiment unfinished = AITestSceneBuilder.CreateRegiment(
                "unfinished",
                _faction.InstanceID
            );
            unfinished.MaintenanceCost = 20;
            unfinished.ManufacturingStatus = ManufacturingStatus.Building;
            _game.AttachNode(unfinished, _planet);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            proposal.Execute(_context);

            Assert.AreEqual(
                2,
                _planet
                    .GetChildren<Regiment>()
                    .Count(unit => unit.ManufacturingStatus == ManufacturingStatus.Complete)
            );
            Assert.AreSame(unfinished, _game.GetSceneNodeByInstanceID<Regiment>("unfinished"));
        }

        /// <summary>
        /// Keeps the base budget when the faction has no maintenance bonus.
        /// </summary>
        /// <param name="difficulty">The active difficulty.</param>
        /// <param name="controller">The faction controller type.</param>
        [TestCase(GameDifficulty.Hard, PlayerControllerType.Human)]
        [TestCase(GameDifficulty.Medium, PlayerControllerType.AI)]
        public void Execute_WithoutAiMaintenanceBonus_RetiresTwoUnits(
            GameDifficulty difficulty,
            PlayerControllerType controller
        )
        {
            _game.Summary.Difficulty = difficulty;
            _game.SetFactionController(_faction.InstanceID, "controller", controller);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            proposal.Execute(_context);

            Assert.AreEqual(2, _planet.GetChildren<Regiment>().Count);
        }

        /// <summary>
        /// Does not execute an obsolete recovery action after capacity increases.
        /// </summary>
        [Test]
        public void Execute_CapacityRecoversAfterSelection_RetiresNoUnits()
        {
            AIMaintenanceRecoveryProposal proposal = SelectProposal();
            AddResourcePair("recovered");

            proposal.Execute(_context);

            Assert.AreEqual(4, _planet.GetChildren<Regiment>().Count);
        }

        /// <summary>
        /// Stops after a scrap handler restores the live effective recovery target.
        /// </summary>
        [Test]
        public void Execute_CapacityRecoversDuringScrapping_StopsAfterFirstUnit()
        {
            _game.Config.AI.Selection.MaintenanceRecovery.TargetHeadroom = 30;
            AIMaintenanceRecoveryProposal proposal = SelectProposal();
            _context.Maintenance.ResultsProduced += _ => AddResourcePair("recovered");

            proposal.Execute(_context);

            Assert.AreEqual(3, _planet.GetChildren<Regiment>().Count);
        }

        [TestCase(0)]
        [TestCase(50)]
        public void Select_ExpensiveShipWithDamagedDrive_RetiresCheaperUnit(int backupRating)
        {
            CapitalShip ship = AttachShipWithDamagedDrive(100, backupRating);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.That(proposal.SelectedUnits.All(choice => choice.Unit != ship), Is.True);
        }

        [TestCase("a", "b")]
        [TestCase("b", "a")]
        public void Select_VisiblePlanetDestroyer_KeepsSpecialistOverSurplusAgent(
            string specialistId,
            string surplusId
        )
        {
            foreach (Regiment regiment in _planet.GetChildren<Regiment>())
                regiment.MaintenanceCost = 0;
            _game.Config.AI.Infrastructure.SaboteursPerEnemyDefense = 1;
            _game.Config.AI.Selection.MaintenanceRecovery.AgentWeight = 1;
            Faction enemy = _game.GetFactions().Single(faction => faction != _faction);
            Planet target = AITestSceneBuilder.AddPlanet(
                _game,
                _planet.GetParentOfType<PlanetSector>(),
                "target",
                enemy.InstanceID
            );
            MissionSceneBuilder.AddPlanetDestroyer(_game, target, enemy.InstanceID);
            AITestSceneBuilder.RevealPlanet(_game, _faction, target);
            SpecialForces specialist = AITestSceneBuilder.CreateSpecialForces(
                specialistId,
                _faction.InstanceID,
                MissionTypeIDs.DeathStarSabotage
            );
            SpecialForces surplus = AITestSceneBuilder.CreateSpecialForces(
                surplusId,
                _faction.InstanceID,
                MissionTypeIDs.Sabotage
            );
            specialist.InstanceID = specialistId;
            surplus.InstanceID = surplusId;
            specialist.MaintenanceCost = surplus.MaintenanceCost = 40;
            _game.AttachNode(specialist, _planet);
            _game.AttachNode(surplus, _planet);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            Assert.That(
                ResourceProductionQueries.CalculateMaintenanceHeadroom(_game, _faction),
                Is.InRange(-surplus.MaintenanceCost, -1)
            );

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.AreSame(surplus, proposal.SelectedUnits.Single().Unit);
        }

        [Test]
        public void Select_SingleCutCostsLessThanMultipleCuts_RetiresOneUnit()
        {
            _game.Config.AI.Selection.MaintenanceRecovery.ReplacementCostWeight = 1;
            int capacity = ResourceProductionQueries.CalculateMaintenanceCapacity(_game, _faction);
            Regiment[] regiments = _planet.GetChildren<Regiment>().ToArray();
            regiments[0].MaintenanceCost = 6;
            regiments[0].ConstructionCost = 7;
            regiments[1].MaintenanceCost = 6;
            regiments[1].ConstructionCost = 7;
            regiments[2].MaintenanceCost = 10;
            regiments[2].ConstructionCost = 12;
            regiments[3].MaintenanceCost = capacity - 12;
            regiments[3].ConstructionCost = 1000;
            _context = AITestSceneBuilder.CreateContext(_game, _faction);

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.That(
                proposal.SelectedUnits.Select(choice => choice.Unit),
                Is.EqualTo(new[] { regiments[2] })
            );
        }

        [Test]
        public void Select_StrandedShipWithPassengers_KeepsShip()
        {
            CapitalShip ship = AttachShipWithDamagedDrive(100, 0);
            Officer passenger = EntityFactory.CreateOfficer("passenger", _faction.InstanceID);
            _game.AttachNode(passenger, ship);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.That(
                proposal.SelectedUnits.Any(candidate => ReferenceEquals(candidate.Unit, ship)),
                Is.False
            );
        }

        [Test]
        public void Select_StrandedShipDefendingAgainstInboundFleet_KeepsShip()
        {
            _game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            CapitalShip ship = AttachShipWithDamagedDrive(100, 0);
            Faction enemy = _game.GetFactions().Single(faction => faction != _faction);
            Fleet hostile = EntityFactory.CreateFleet("inbound", enemy.InstanceID);
            _game.AttachNode(hostile, _planet);
            _game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "enemy-ship",
                    enemy.InstanceID,
                    combatStrength: 50
                ),
                hostile
            );
            hostile.Movement = TestMovement.Create(
                transitTicks: 3,
                destinationPlanetInstanceID: _planet.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(_game, _faction, _planet);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            Assert.That(
                _context.StrategicPlan.GetPlanetDefenseStrength(_planet),
                Is.GreaterThan(0)
            );

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.That(
                proposal.SelectedUnits.Any(candidate => ReferenceEquals(candidate.Unit, ship)),
                Is.False
            );
        }

        [Test]
        public void Select_StrandedShipProtectingHeadquarters_KeepsShip()
        {
            _faction.HQInstanceID = _planet.InstanceID;
            _game.Config.AI.FleetDeployment.MinimumDefenseStrength = 100;
            CapitalShip ship = AttachShipWithDamagedDrive(100, 0);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);

            AIMaintenanceRecoveryProposal proposal = SelectProposal();

            Assert.That(
                proposal.SelectedUnits.Any(candidate => ReferenceEquals(candidate.Unit, ship)),
                Is.False
            );
        }

        [Test]
        public void Execute_SplitLeavesANewDefenseFleet_CountsItsStrengthAfterDispatch()
        {
            PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
            Planet home = AITestSceneBuilder.AddPlanet(_game, sector, "home", _faction.InstanceID);
            Planet relief = AITestSceneBuilder.AddPlanet(
                _game,
                sector,
                "relief",
                _faction.InstanceID,
                positionX: 1
            );
            relief.IsHeadquarters = true;
            _faction.HQInstanceID = relief.InstanceID;
            CapitalShip stranded = AttachShipWithDamagedDrive(100, 0, home);
            Fleet mixed = stranded.GetParentOfType<Fleet>();
            _game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("escort", _faction.InstanceID, 200),
                mixed
            );
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            Assert.That(_context.Assessment.GetFriendlyFleets(home), Has.Count.EqualTo(1));

            new AIFleetDefenseProposal(mixed, relief).Execute(_context);

            Assert.That(mixed.Movement?.DestinationPlanetInstanceID, Is.EqualTo(relief.InstanceID));
            Fleet local = stranded.GetParentOfType<Fleet>();
            Assert.AreNotSame(mixed, local);
            Assert.That(
                _context.Assessment.GetLiveOrbitalDefenseStrength(home),
                Is.EqualTo(local.GetCombatValue()).And.Positive
            );
        }

        [Test]
        public void Execute_OnTimeReliefLeavesTheStrandedShipAsOnlyDefender_KeepsTheDefender()
        {
            _game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
            Planet home = AITestSceneBuilder.AddPlanet(_game, sector, "home", _faction.InstanceID);
            Planet relief = AITestSceneBuilder.AddPlanet(
                _game,
                sector,
                "relief",
                _faction.InstanceID,
                positionX: 1
            );
            home.SetPopularSupport(_faction.InstanceID, 100);
            relief.SetPopularSupport(_faction.InstanceID, 100);
            CapitalShip stranded = AttachShipWithDamagedDrive(100, 0, home);
            stranded.ConstructionCost = 0;

            Fleet mobile = EntityFactory.CreateFleet("mobile", _faction.InstanceID);
            mobile.RoleType = FleetRoleType.Battle;
            _game.AttachNode(mobile, home);
            CapitalShip escort = AITestSceneBuilder.CreateCapitalShip(
                "escort",
                _faction.InstanceID,
                combatStrength: 200
            );
            _game.AttachNode(escort, mobile);

            Faction enemy = _game.GetFactions().Single(faction => faction != _faction);
            foreach (var (target, travel) in new[] { (home, 3), (relief, 100) })
            {
                Fleet inbound = EntityFactory.CreateFleet(
                    "inbound-" + target.InstanceID,
                    enemy.InstanceID
                );
                _game.AttachNode(inbound, target);
                CapitalShip attacker = AITestSceneBuilder.CreateCapitalShip(
                    "enemy-" + target.InstanceID,
                    enemy.InstanceID,
                    combatStrength: 50
                );
                _game.AttachNode(attacker, inbound);
                inbound.Movement = TestMovement.Create(
                    transitTicks: travel,
                    destinationPlanetInstanceID: target.InstanceID
                );
                AITestSceneBuilder.RevealPlanet(_game, _faction, target);
            }

            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            AIMaintenanceRecoveryProposal recovery = CreateProposal();
            recovery.SetScore(1);
            _context.AddProposal(recovery);
            AIFleetDefenseProposal reinforce = new(mobile, relief);
            reinforce.SetScore(1);
            _context.AddProposal(reinforce);

            new AISelectionPhase().Execute(_context);
            new AIExecutionPhase().Execute(_context);

            Assert.That(
                mobile.Movement?.DestinationPlanetInstanceID,
                Is.EqualTo(relief.InstanceID)
            );
            Assert.That(
                _game.GetSceneNodeByInstanceID<CapitalShip>(stranded.InstanceID),
                Is.SameAs(stranded)
            );
        }

        [Test]
        public void Select_TransferWouldRemoveRequiredStrengthAfterRetirement_KeepsTransport()
        {
            foreach (Regiment regiment in _planet.GetChildren<Regiment>())
                regiment.MaintenanceCost = 0;
            int capacity = ResourceProductionQueries.CalculateMaintenanceCapacity(_game, _faction);
            _planet
                .GetChildren<Building>()
                .Single(building => building.BuildingType == BuildingType.Mine)
                .MaintenanceCost = capacity - 1;
            _planet.SetPopularSupport(_faction.InstanceID, 100);
            CapitalShip stranded = AttachShipWithDamagedDrive(100, 0);
            stranded.ConstructionCost = 0;

            Fleet donor = EntityFactory.CreateFleet("donor", _faction.InstanceID);
            donor.RoleType = FleetRoleType.Battle;
            _game.AttachNode(donor, _planet);
            CapitalShip defender = AITestSceneBuilder.CreateCapitalShip(
                "defender",
                _faction.InstanceID
            );
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport",
                _faction.InstanceID
            );
            transport.Roles.Add(CapitalShipRole.Transport);
            _game.AttachNode(defender, donor);
            _game.AttachNode(transport, donor);

            PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
            Planet rally = AITestSceneBuilder.AddPlanet(
                _game,
                sector,
                "rally",
                _faction.InstanceID
            );
            Faction enemy = _game.GetFactions().Single(faction => faction != _faction);
            Planet target = AITestSceneBuilder.AddPlanet(_game, sector, "enemy", enemy.InstanceID);
            Fleet threat = EntityFactory.CreateFleet("threat", enemy.InstanceID);
            _game.AttachNode(threat, _planet);
            CapitalShip attacker = AITestSceneBuilder.CreateCapitalShip(
                "attacker",
                enemy.InstanceID
            );
            _game.AttachNode(attacker, threat);
            threat.Movement = TestMovement.Create(
                transitTicks: 3,
                destinationPlanetInstanceID: _planet.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(_game, _faction, _planet);
            _game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = (int)
                System.Math.Ceiling(
                    (defender.GetCombatValue() + 1) * 100d / attacker.GetCombatValue()
                );

            Fleet receiver = EntityFactory.CreateFleet("receiver", _faction.InstanceID);
            receiver.RoleType = FleetRoleType.Battle;
            receiver.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            _game.AttachNode(receiver, rally);
            _context = AITestSceneBuilder.CreateContext(_game, _faction);
            var transfer = new AITransferUnitProposal(donor, receiver, transport, receiver, target);
            transfer.SetScore(1);
            Assert.That(transfer.CanSelect(_context), Is.True);
            _context.AddProposal(transfer);
            var recovery = CreateProposal();
            recovery.SetScore(1);
            _context.AddProposal(recovery);

            var selected = new AISelectionPhase().Select(_context);

            Assert.That(
                selected
                    .OfType<AIMaintenanceRecoveryProposal>()
                    .Single()
                    .SelectedUnits.Single()
                    .Unit,
                Is.SameAs(stranded)
            );
            Assert.That(selected.Contains(transfer), Is.False);
        }

        /// <summary>
        /// Attaches a ship with a disabled primary drive to a new friendly battle fleet.
        /// </summary>
        /// <param name="primaryRating">The rating of the disabled primary drive.</param>
        /// <param name="backupRating">The rating of the working backup, or zero if absent.</param>
        /// <param name="planet">The planet receiving the ship, or the fixture's source planet.</param>
        /// <returns>The ship attached to the fleet.</returns>
        private CapitalShip AttachShipWithDamagedDrive(
            int primaryRating,
            int backupRating,
            Planet planet = null
        )
        {
            _game.Config.AI.Selection.MaintenanceRecovery.ReplacementCostWeight = 1;
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            _game.AttachNode(fleet, planet ?? _planet);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip("ship", _faction.InstanceID);
            ship.ConstructionCost = 1000;
            ship.MaintenanceCost = 20;
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = primaryRating, CurrentHealth = 0 },
                new Hyperdrive { Rating = backupRating },
            };
            _game.AttachNode(ship, fleet);
            return ship;
        }

        /// <summary>
        /// Builds a recovery request through the planner's public contract.
        /// </summary>
        /// <returns>The current recovery request.</returns>
        private AIMaintenanceRecoveryProposal CreateProposal()
        {
            return new AIMaintenanceRecoveryPlanner()
                .Plan(_context)
                .OfType<AIMaintenanceRecoveryProposal>()
                .Single();
        }

        /// <summary>
        /// Resolves recovery through the public selection phase.
        /// </summary>
        /// <returns>The executable recovery action.</returns>
        private AIMaintenanceRecoveryProposal SelectProposal()
        {
            AIMaintenanceRecoveryProposal proposal = CreateProposal();
            proposal.SetScore(1);
            _context.AddProposal(proposal);
            return new AISelectionPhase()
                .Select(_context)
                .OfType<AIMaintenanceRecoveryProposal>()
                .Single();
        }

        /// <summary>
        /// Adds one operational resource pair without changing the committed unit costs.
        /// </summary>
        /// <param name="id">The unique suffix for both facilities.</param>
        private void AddResourcePair(string id)
        {
            AITestSceneBuilder.AddProductionFacility(
                _game,
                _planet,
                "mine-" + id,
                BuildingType.Mine,
                ManufacturingType.None
            );
            AITestSceneBuilder.AddProductionFacility(
                _game,
                _planet,
                "refinery-" + id,
                BuildingType.Refinery,
                ManufacturingType.None
            );
        }
    }
}
