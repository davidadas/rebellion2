using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using NUnit.Framework;
using Rebellion.AI;
using Rebellion.AI.Demands;
using Rebellion.AI.Phases;
using Rebellion.AI.Planners;
using Rebellion.AI.Proposals;
using Rebellion.AI.Scorers;
using Rebellion.AI.Selectors;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Research;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI.Fleets
{
    [TestFixture]
    [Category("RequiresMedia")]
    public class AIFleetPlannerTests
    {
        [TestCase(false, 49, true)]
        [TestCase(false, 50, false)]
        [TestCase(true, 49, true)]
        [TestCase(true, 50, false)]
        public void Plan_HeadquartersIntelAge_FiltersNewAndExistingAttacks(
            bool existingOrder,
            int intelAge,
            bool expectedAttack
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            game.Config.Movement.MinTransitTicks = 1;
            game.Config.Movement.SameSectorMinTransitTicks = 1;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "staging",
                faction.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", enemy.InstanceID);
            target.IsHeadquarters = true;
            Fleet fleet = AddBattleFleet(game, staging, faction.InstanceID, "fleet");
            if (existingOrder)
                fleet.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Attack,
                    Status = FleetOrderStatus.Building,
                    TargetPlanetId = target.InstanceID,
                };
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            game.CurrentTick = intelAge;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.AreEqual(
                expectedAttack,
                proposals.OfType<AIFleetAttackProposal>().Any(proposal => proposal.Fleet == fleet)
            );
        }

        [TestCase(false, 0, false, false)]
        [TestCase(false, 1, false, false)]
        [TestCase(false, 5, false, true)]
        [TestCase(true, 3, false, true)]
        [TestCase(true, 5, false, true)]
        [TestCase(true, 5, true, false)]
        public void Plan_EligibleBombardmentDonor_OffersItsTransfer(
            bool assaultBlocked,
            int donorBombardment,
            bool driveDisabled,
            bool expectedTransfer
        )
        {
            AITurnContext context = AITestSceneBuilder.CreateBombardmentDonorContext(
                assaultBlocked,
                donorBombardment,
                out Fleet receiver,
                out CapitalShip donor
            );
            if (driveDisabled)
                foreach (var drive in donor.Hyperdrives)
                    drive.CurrentHealth = 0;
            Planet target = context.Assessment.GetKnownPlanet(receiver.Order.TargetPlanetId);
            Assert.AreEqual(3, context.GetAttackDemand(target).RegimentCount);
            Assert.AreEqual(1, context.GetAttackDemand(target).OccupationRegimentCount);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.AreEqual(
                expectedTransfer,
                proposals
                    .OfType<AITransferUnitProposal>()
                    .Any(proposal => proposal.Unit == donor && proposal.TargetFleet == receiver)
            );
            if (assaultBlocked && donorBombardment == 3)
            {
                Assert.Less(
                    context.Assessment.GetFleetBombardmentStrength(receiver) + donorBombardment,
                    context.GetAttackDemand(target).BombardmentStrength
                );
                Assert.Greater(
                    new AIFleetProposalScorer().ScoreTransferReadinessGain(
                        context,
                        receiver,
                        target,
                        donor
                    ),
                    0
                );
            }
        }

        [Test]
        public void Plan_BombardingFleetHasOccupation_DoesNotRequestUnneededTroopCapacity()
        {
            AITurnContext context = AITestSceneBuilder.CreateBombardmentReinforcementContext(
                false,
                true,
                out Fleet bombardFleet,
                out Fleet otherFleet,
                out _
            );
            context.Game.DeleteNode(otherFleet);
            context = AITestSceneBuilder.AddReinforcementDonor(context, false, out _);
            Assert.IsTrue(
                new AIFleetAttackProposal(
                    bombardFleet,
                    FleetOrderType.Attack,
                    FleetOrderStatus.Building,
                    context.Assessment.GetKnownPlanet(bombardFleet.Order.TargetPlanetId)
                ).CanLaunch(context)
            );

            var transfers = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal =>
                    proposal.Unit is CapitalShip && proposal.TargetFleet == bombardFleet
                )
                .ToList();

            Assert.IsEmpty(transfers);
        }

        [Test]
        public void Plan_BombardingFleetNeedsOccupation_PrioritizesLoadedReinforcement()
        {
            AITurnContext context = AITestSceneBuilder.CreateBombardmentReinforcementContext(
                false,
                false,
                out Fleet bombardFleet,
                out _,
                out _
            );
            context = AITestSceneBuilder.AddReinforcementDonor(context, true, out CapitalShip ship);

            var transfers = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.Unit == ship)
                .ToList();

            Assert.IsNotEmpty(transfers);
            Assert.IsTrue(transfers.All(proposal => proposal.TargetFleet == bombardFleet));
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        public void Plan_BombardingFleetNeedsOccupation_PrioritizesItsRemainingGroundRequirement(
            bool shielded,
            bool occupied,
            bool expectsBombardFleet
        )
        {
            AITurnContext context = AITestSceneBuilder.CreateBombardmentReinforcementContext(
                shielded,
                occupied,
                out Fleet bombardFleet,
                out Fleet otherFleet,
                out _
            );
            AIAttackDemand demand = context.GetAttackDemand(
                context.Assessment.GetKnownPlanet(bombardFleet.Order.TargetPlanetId)
            );
            Assert.AreEqual(3, demand.RegimentCount);
            Assert.AreEqual(1, demand.OccupationRegimentCount);
            if (!shielded && !occupied)
                Assert.Greater(
                    AIFleetProductionAllocationScorer.ScoreAttack(
                        context,
                        bombardFleet,
                        context.Assessment.GetKnownPlanet(bombardFleet.Order.TargetPlanetId),
                        0
                    ),
                    AIFleetProductionAllocationScorer.ScoreAttack(
                        context,
                        otherFleet,
                        context.Assessment.GetKnownPlanet(otherFleet.Order.TargetPlanetId),
                        0
                    )
                );

            var transfers = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.Unit is Regiment)
                .ToList();

            Assert.IsNotEmpty(transfers);
            Assert.IsTrue(
                transfers.All(proposal =>
                    proposal.TargetFleet == (expectsBombardFleet ? bombardFleet : otherFleet)
                )
            );
        }

        [TestCase(false, 1, 0)]
        [TestCase(false, 2, 1)]
        [TestCase(true, 1, 1)]
        [TestCase(true, 2, 1)]
        public void Plan_WithStablePlanetGarrison_OffersOneTransferPreservingOwnership(
            bool isColonized,
            int regimentCount,
            int expectedTransfers
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet source = AITestSceneBuilder.AddPlanet(game, sector, "source", empire.InstanceID);
            source.IsColonized = isColonized;
            source.SetPopularSupport(empire.InstanceID, 100);
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "staging",
                empire.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", rebels.InstanceID);
            target.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            for (int index = 0; index < regimentCount; index++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("regiment-" + index, empire.InstanceID),
                    source
                );
            Fleet fleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "fleet",
                combatStrength: 2000
            );
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            int transfers = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Count(proposal => proposal.SourceContainer == source && proposal.Unit is Regiment);

            Assert.AreEqual(expectedTransfers, transfers);
        }

        [Test]
        public void Plan_CompletedCaptureWithReadyTarget_MovesFleetAndLeavesPlanetaryGarrison()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet target,
                out Regiment garrison
            );

            ExecuteFleetPlan(context);

            Assert.IsNotNull(fleet.Movement);
            Assert.AreEqual(target.InstanceID, fleet.Order.TargetPlanetId);
            Assert.AreSame(captured, garrison.GetParent());
        }

        [Test]
        public void Plan_CompletedCaptureWithoutReadyTarget_DoesNotMoveFleet()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet _,
                out Planet _,
                out Regiment _
            );
            context.Game.Config.AI.FleetDeployment.MinimumAttackStrength = int.MaxValue;
            context.Game.Config.AI.FleetDeployment.LocalAttackMinimumStrengthPercent = 100;
            context.Game.Config.AI.FleetDeployment.SupportOpportunityMinimumAttackStrengthPercent =
                100;
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void Plan_CompletedCaptureWithUnreadyPreferredTarget_SelectsReadyAlternative()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet target,
                out Regiment _
            );
            target.IsHeadquarters = true;
            context.Game.Config.AI.FleetDeployment.AttackUtility.Headquarters.Weight = 10;
            context.Game.Config.Combat.PlanetaryAssault.ShieldGeneratorLimit = 1;
            AddShield(context.Game, target, "shield", target.OwnerInstanceID);
            Planet alternative = AITestSceneBuilder.AddPlanet(
                context.Game,
                captured.GetParentOfType<PlanetSector>(),
                "alternative",
                target.OwnerInstanceID,
                positionX: 5000
            );
            AITestSceneBuilder.RevealPlanet(context.Game, context.Faction, target);
            AITestSceneBuilder.RevealPlanet(context.Game, context.Faction, alternative);
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.AreEqual(alternative.InstanceID, fleet.Order?.TargetPlanetId);
            Assert.IsNotNull(fleet.Movement);
        }

        [Test]
        public void Plan_CompletedCaptureWithAlreadyAssignedTarget_DoesNotDuplicateAttack()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet target,
                out Regiment _
            );
            Fleet assigned = AddBattleFleet(
                context.Game,
                captured,
                context.Faction.InstanceID,
                "assigned"
            );
            assigned.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void Plan_CompletedCaptureWithoutEnemyTargets_DoesNotMoveFleet()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet _,
                out Planet target,
                out Regiment _
            );
            target.OwnerInstanceID = context.Faction.InstanceID;
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.IsNull(fleet.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_CompletedCaptureAtHeadquarters_DoesNotMoveFleet(bool enemyHeadquarters)
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet _,
                out Regiment _
            );
            Faction headquartersOwner = enemyHeadquarters
                ? context.Game.GetFactions().First(faction => faction != context.Faction)
                : context.Faction;
            headquartersOwner.HQInstanceID = captured.InstanceID;
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void Plan_CompletedCaptureWithHostileFleet_UsesFleetForLocalDefense()
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet _,
                out Regiment _
            );
            Faction enemy = context.Game.GetFactions().First(faction => faction != context.Faction);
            AddBattleFleet(context.Game, captured, enemy.InstanceID, "hostile", combatStrength: 1);
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.AreEqual(FleetOrderType.Defend, fleet.Order?.OrderType);
            Assert.AreEqual(captured.InstanceID, fleet.Order?.TargetPlanetId);
            Assert.IsNull(fleet.Movement);
        }

        [TestCase(1000, 1, true)]
        [TestCase(10, 5000, false)]
        public void Plan_CompletedCaptureWithCompetingDefense_SelectsHigherValueOrder(
            int energyCapacity,
            int distance,
            bool defends
        )
        {
            AITurnContext context = CreateCompletedCaptureContext(
                out Fleet fleet,
                out Planet captured,
                out Planet nextTarget,
                out Regiment _
            );
            context.Game.Config.AI.FleetDeployment.AttackUtility =
                new GameConfig.AIAttackUtilityConfig
                {
                    Ready = new GameConfig.AIConsiderationConfig { Weight = 0.2 },
                };
            Faction enemy = context.Game.GetFactions().First(faction => faction != context.Faction);
            Planet threatened = AITestSceneBuilder.AddPlanet(
                context.Game,
                captured.GetParentOfType<PlanetSector>(),
                "threatened",
                context.Faction.InstanceID,
                positionX: distance,
                energyCapacity: energyCapacity
            );
            AddBattleFleet(
                context.Game,
                threatened,
                enemy.InstanceID,
                "hostile",
                combatStrength: 1
            );
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            ExecuteFleetPlan(context);

            Assert.AreEqual(
                defends ? FleetOrderType.Defend : FleetOrderType.Attack,
                fleet.Order?.OrderType
            );
            Assert.AreEqual(
                (defends ? threatened : nextTarget).InstanceID,
                fleet.Order?.TargetPlanetId
            );
            Assert.IsNotNull(fleet.Movement);
        }

        [TestCase(true, 1000, true)]
        [TestCase(false, 1000, true)]
        [TestCase(true, 999, false)]
        public void Plan_HeadquartersDonor_TransfersOnlySpareStrength(
            bool defending,
            int retainedStrength,
            bool expected
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "hq",
                faction.InstanceID
            );
            headquarters.IsHeadquarters = true;
            faction.HQInstanceID = headquarters.InstanceID;
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "enemy", enemy.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            Fleet donor = AddBattleFleet(
                game,
                headquarters,
                faction.InstanceID,
                "donor",
                retainedStrength
            );
            if (defending)
                donor.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Defend,
                    Status = FleetOrderStatus.Ready,
                    TargetPlanetId = headquarters.InstanceID,
                };
            FleetOrder order = donor.Order;
            CapitalShip spare = AITestSceneBuilder.CreateCapitalShip(
                "spare",
                faction.InstanceID,
                500
            );
            game.AttachNode(spare, donor);
            Fleet receiver = AddBattleFleet(game, headquarters, faction.InstanceID, "receiver");
            receiver.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);
            context.SetAttackDemands(
                new[] { new AIAttackDemand(target, 2000, 2000, 0, 0, 0, 0, 0, 0, 0, false) }
            );

            var proposals = new AIFleetPlanner().Plan(context).OfType<AITransferUnitProposal>();

            Assert.AreEqual(expected, proposals.Any(proposal => proposal.Unit == spare));
            Assert.AreSame(order, donor.Order);
        }

        [Test]
        public void Plan_MixedFleet_SeparatesStationAndPreservesMobileShips()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out _);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "system");
            Planet planet = AITestSceneBuilder.AddPlanet(game, sector, "owned", empire.InstanceID);
            Fleet fleet = AddBattleFleet(game, planet, empire.InstanceID, "fleet");
            CapitalShip mobile = fleet.GetChildren<CapitalShip>().Single();
            CapitalShip station = AITestSceneBuilder.CreateCapitalShip(
                "station",
                empire.InstanceID
            );
            station.Hyperdrive = 0;
            game.AttachNode(station, fleet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);
            AIFleetStationSeparationProposal proposal = proposals
                .OfType<AIFleetStationSeparationProposal>()
                .Single(item => item.Fleet == fleet);
            Assert.IsFalse(MovementQueries.CanTravelBetweenPlanets(fleet));
            Assert.IsTrue(proposal.CanExecute(context));
            context.AddProposals(proposals);
            new AIScoringPhase().Execute(context);
            context.SetSelectedProposals(new AISelectionPhase().Select(context));
            CollectionAssert.Contains(context.SelectedProposals, proposal);
            new AIExecutionPhase().Execute(context);

            Assert.AreSame(fleet, mobile.GetParent());
            Assert.AreNotSame(fleet, station.GetParent());
            Assert.AreSame(planet, station.GetParentOfType<Planet>());
            Assert.IsTrue(MovementQueries.CanTravelBetweenPlanets(fleet));
            Assert.IsFalse(proposal.CanExecute(context));
        }

        [Test]
        public void Plan_WithUntypedMixedFleet_ExtractsOnlyDedicatedTransport()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            transport.Roles.Add(CapitalShipRole.Transport);
            CapitalShip warship = AITestSceneBuilder.CreateCapitalShip(
                "warship",
                empire.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 3,
                starfighterCapacity: 0
            );
            warship.Roles.Add(CapitalShipRole.PrimaryLine);
            game.AttachNode(fleet, owned);
            game.AttachNode(transport, fleet);
            game.AttachNode(warship, fleet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetRoleProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetRoleProposal>()
                .Single(item => item.Fleet == fleet);

            Assert.AreEqual(FleetRoleType.Colonization, proposal.Role);
            CollectionAssert.AreEqual(new[] { transport }, proposal.Ships);
        }

        [Test]
        public void Plan_WithUntypedTroopCarryingWarship_AssignsBattleRole()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            CapitalShip warship = AITestSceneBuilder.CreateCapitalShip(
                "warship",
                empire.InstanceID,
                combatStrength: 1000,
                regimentCapacity: 3,
                starfighterCapacity: 0
            );
            warship.Roles.Add(CapitalShipRole.PrimaryLine);
            game.AttachNode(fleet, owned);
            game.AttachNode(warship, fleet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetRoleProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetRoleProposal>()
                .Single(item => item.Fleet == fleet);

            Assert.AreEqual(FleetRoleType.Battle, proposal.Role);
            Assert.IsEmpty(proposal.Ships);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_WithIdleBattleFleetAndEnemyPlanet_AddsAttackProposal(bool addDamagedShip)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            if (addDamagedShip)
            {
                CapitalShip damaged = AITestSceneBuilder.CreateCapitalShip(
                    "damaged",
                    empire.InstanceID
                );
                damaged.Hyperdrives = new[]
                {
                    new Hyperdrive { Rating = 100, CurrentHealth = 0 },
                };
                game.AttachNode(damaged, fleet);
            }
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == fleet
                        && proposal.TargetPlanet.InstanceID == enemy.InstanceID
                        && proposal.OrderType == FleetOrderType.Attack
                    )
            );
        }

        [Test]
        public void Plan_WithIdleFleetAtUnattackableEnemyPlanet_ReturnsFleetToFriendlyTerritory()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            AITestSceneBuilder.AddPlanet(game, system, "friendly", empire.InstanceID);
            Planet hostile = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hostile",
                rebels.InstanceID
            );
            AddShield(game, hostile, "shield-1", rebels.InstanceID);
            AddShield(game, hostile, "shield-2", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, hostile);
            Fleet fleet = AddBattleFleet(game, hostile, empire.InstanceID, "fleet");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreSame(hostile, proposal.CurrentPlanet);
        }

        [Test]
        public void Plan_FleetCannotCoverArrivalThreatWithoutStrandedShip_DoesNotEvacuate()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet friendly = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "friendly",
                empire.InstanceID,
                positionX: 100
            );
            Planet hostile = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hostile",
                rebels.InstanceID
            );
            AddShield(game, hostile, "shield-1", rebels.InstanceID);
            AddShield(game, hostile, "shield-2", rebels.InstanceID);
            Fleet fleet = AddBattleFleet(
                game,
                hostile,
                empire.InstanceID,
                "fleet",
                combatStrength: 100
            );
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                1000
            );
            stranded.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 100, CurrentHealth = 0 },
            };
            game.AttachNode(stranded, fleet);
            Fleet incoming = AddBattleFleet(
                game,
                friendly,
                rebels.InstanceID,
                "incoming",
                combatStrength: 500
            );
            incoming.Movement = TestMovement.Create(transitTicks: 1);
            AITestSceneBuilder.RevealPlanet(game, empire, friendly);
            AITestSceneBuilder.RevealPlanet(game, empire, hostile);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.That(
                new AIFleetPlanner()
                    .Plan(context)
                    .OfType<AIFleetEvacuationProposal>()
                    .Where(proposal => proposal.Fleet == fleet),
                Is.Empty
            );
            AIFleetEvacuationProposal attempt = new(fleet, hostile, friendly);
            attempt.Execute(context);
            Assert.That(stranded.GetParent(), Is.SameAs(fleet));
        }

        [TestCase(FleetOrderType.Attack)]
        [TestCase(FleetOrderType.Colonize)]
        [TestCase(FleetOrderType.Defend)]
        [TestCase(FleetOrderType.Engage)]
        public void Plan_WithAssignedFleetAtUnattackableEnemyPlanet_ReturnsFleetToFriendlyTerritory(
            FleetOrderType orderType
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            AITestSceneBuilder.AddPlanet(game, system, "friendly", empire.InstanceID);
            Planet hostile = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hostile",
                rebels.InstanceID
            );
            AddShield(game, hostile, "shield-1", rebels.InstanceID);
            AddShield(game, hostile, "shield-2", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, hostile);
            Fleet fleet = AddBattleFleet(game, hostile, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = orderType,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = hostile.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreSame(hostile, proposal.CurrentPlanet);
        }

        [Test]
        public void Plan_RequiredEvacuationWithStrandedShip_EscapesBeforeInterdictorArrives()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet threatened = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "colony",
                empire.InstanceID
            );
            Planet safe = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "safe",
                empire.InstanceID,
                positionX: 100
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, sector, "enemy", rebels.InstanceID);
            Fleet fleet = AddBattleFleet(game, threatened, empire.InstanceID, "escaping");
            CapitalShip mobile = fleet.GetChildren<CapitalShip>().Single();
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, fleet);
            Fleet interdictor = AddBattleFleet(
                game,
                threatened,
                rebels.InstanceID,
                "interdictor",
                combatStrength: 4000
            );
            interdictor.GetChildren<CapitalShip>().Single().HasGravityWell = true;
            interdictor.Movement = TestMovement.Create(
                transitTicks: 1,
                destinationPlanetInstanceID: threatened.InstanceID,
                previousLocationInstanceID: enemy.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, threatened);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIFleetEvacuationProposal evacuation = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(proposal => proposal.Fleet == fleet);
            int hull = mobile.CurrentHullStrength;

            evacuation.Execute(context);
            Assert.That(fleet.Movement?.DestinationPlanetInstanceID, Is.EqualTo(safe.InstanceID));
            Assert.That(stranded.GetParentOfType<Fleet>(), Is.Not.SameAs(fleet));
            Assert.That(stranded.GetParentOfType<Planet>(), Is.SameAs(threatened));
            new MovementTickProcessor(context.Movement).ProcessTick(game);
            Assert.That(interdictor.Movement, Is.Null);
            Assert.That(interdictor.GetParentOfType<Planet>(), Is.SameAs(threatened));
            new SpaceCombatTickProcessor(
                new SpaceCombatCommands(
                    game,
                    context.Movement,
                    new SpaceCombatQueries(game, context.MovementQueries)
                )
            ).ProcessTick(game);

            Assert.That(fleet.IsInCombat, Is.False);
            Assert.That(
                game.GetSceneNodeByInstanceID<CapitalShip>(mobile.InstanceID),
                Is.SameAs(mobile)
            );
            Assert.That(mobile.GetParentOfType<Fleet>(), Is.SameAs(fleet));
            Assert.That(mobile.CurrentHullStrength, Is.EqualTo(hull));
        }

        [Test]
        public void Plan_WithMultipleIdleBattleFleets_OffersAlternativesForOneAcceptedAttack()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet weaker = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "weaker",
                combatStrength: 100
            );
            Fleet stronger = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "stronger",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIFleetProposalScorer scorer = new AIFleetProposalScorer();
            AIFleetAttackProposal expected = new[] { weaker, stronger }
                .SelectMany(fleet =>
                    context.Assessment.EnemyPlanets.Select(target => new AIFleetAttackProposal(
                        fleet,
                        FleetOrderType.Attack,
                        FleetOrderStatus.Staging,
                        target
                    ))
                )
                .OrderByDescending(proposal => scorer.Score(context, proposal))
                .ThenBy(proposal => proposal.GetSortKey())
                .First();

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .ToList();

            Assert.AreEqual(2, proposals.Count);
            CollectionAssert.AreEquivalent(
                new[] { weaker, stronger },
                proposals.Select(proposal => proposal.Fleet)
            );
            Assert.IsTrue(
                proposals.All(proposal => proposal.TargetPlanet.InstanceID == enemy.InstanceID)
            );
            context.AddProposals(proposals);
            new AIScoringPhase().Execute(context);
            AIFleetAttackProposal selected = new AISelectionPhase()
                .Select(context)
                .OfType<AIFleetAttackProposal>()
                .Single();
            Assert.AreEqual(scorer.Score(context, expected), selected.Score);
            Assert.AreSame(expected.TargetPlanet, selected.TargetPlanet);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_OnlyStrandedShipsMeetAttackDemand_LeavesTargetForMobileFleet(
            bool existingFullyStrandedOrder
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet near = AITestSceneBuilder.AddPlanet(game, sector, "near", empire.InstanceID);
            Planet far = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "far",
                empire.InstanceID,
                positionX: 30
            );
            Planet target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "target",
                rebels.InstanceID,
                positionX: 10
            );
            AddBattleFleet(game, target, rebels.InstanceID, "defenders", combatStrength: 500);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet mixed = AddBattleFleet(
                game,
                near,
                empire.InstanceID,
                "mixed",
                combatStrength: 100
            );
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                900
            );
            stranded.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 80, CurrentHealth = 0 },
            };
            game.AttachNode(stranded, mixed);
            if (existingFullyStrandedOrder)
            {
                foreach (CapitalShip ship in mixed.GetChildren<CapitalShip>())
                    ship.Hyperdrives.Single().CurrentHealth = 0;
                mixed.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Attack,
                    Status = FleetOrderStatus.Building,
                    TargetPlanetId = target.InstanceID,
                };
            }
            Fleet mobile = AddBattleFleet(
                game,
                far,
                empire.InstanceID,
                "mobile",
                combatStrength: 1300
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            context.AddProposals(
                new AIFleetPlanner().Plan(context).OfType<AIFleetAttackProposal>()
            );
            new AIScoringPhase().Execute(context);
            var selected = new AISelectionPhase()
                .Select(context)
                .OfType<AIFleetAttackProposal>()
                .Single(proposal => proposal.Fleet != mixed);

            Assert.That(selected.Fleet, Is.SameAs(mobile));
            Assert.That(selected.TargetPlanet.InstanceID, Is.EqualTo(target.InstanceID));
        }

        [Test]
        public void Plan_ReplacementTransportArrivesAfterAttackOrder_RequestsItsTroops()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 3;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 0;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 3;
            game.Config.AI.Infrastructure.AssaultRegimentLoadPercent = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet home = AITestSceneBuilder.AddPlanet(game, sector, "home", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "enemy",
                rebels.InstanceID,
                positionX: 10
            );
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet mixed = AddBattleFleet(game, home, empire.InstanceID, "mixed", 1000);
            mixed.GetChildren<CapitalShip>().Single().RegimentCapacity = 0;
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                0,
                3
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, mixed);
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("stranded-" + index, empire.InstanceID),
                    stranded
                );
            AITurnContext first = AITestSceneBuilder.CreateContext(game, empire);
            first.AddProposals(new AIFleetPlanner().Plan(first).OfType<AIFleetAttackProposal>());
            new AIScoringPhase().Execute(first);
            new AISelectionPhase().Execute(first);
            new AIExecutionPhase().Execute(first);
            Assert.That(mixed.Order?.TargetPlanetId, Is.EqualTo(enemy.InstanceID));

            Fleet reserve = EntityFactory.CreateFleet("reserve", empire.InstanceID);
            reserve.RoleType = FleetRoleType.Battle;
            game.AttachNode(reserve, home);
            CapitalShip mobile = AITestSceneBuilder.CreateCapitalShip(
                "mobile",
                empire.InstanceID,
                0,
                3
            );
            game.AttachNode(mobile, reserve);
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("mobile-" + index, empire.InstanceID),
                    mobile
                );
            AITurnContext second = AITestSceneBuilder.CreateContext(game, empire);
            second.AddProposals(new AIFleetPlanner().Plan(second));
            new AIScoringPhase().Execute(second);
            Assert.IsTrue(
                new AISelectionPhase()
                    .Select(second)
                    .OfType<AITransferUnitProposal>()
                    .Any(proposal =>
                        proposal.Unit == mobile
                        && proposal.TargetFleet == mixed
                        && proposal.Score > 0
                    )
            );
        }

        [Test]
        public void Plan_ReplacementTransportAtUnownedPlanet_LaunchesWithoutTransferring()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 3;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 0;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 3;
            game.Config.AI.Infrastructure.AssaultRegimentLoadPercent = 0;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet home = AITestSceneBuilder.AddPlanet(game, sector, "home", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "enemy",
                rebels.InstanceID,
                positionX: 10
            );
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet mixed = AddBattleFleet(game, home, empire.InstanceID, "mixed", 1000);
            mixed.GetChildren<CapitalShip>().Single().RegimentCapacity = 0;
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                0,
                3
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, mixed);
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("stranded-" + index, empire.InstanceID),
                    stranded
                );
            AITurnContext first = AITestSceneBuilder.CreateContext(game, empire);
            first.AddProposals(new AIFleetPlanner().Plan(first).OfType<AIFleetAttackProposal>());
            new AIScoringPhase().Execute(first);
            new AISelectionPhase().Execute(first);
            new AIExecutionPhase().Execute(first);
            Assert.That(mixed.Order?.TargetPlanetId, Is.EqualTo(enemy.InstanceID));

            Fleet reserve = EntityFactory.CreateFleet("reserve", empire.InstanceID);
            reserve.RoleType = FleetRoleType.Battle;
            Planet rally = AITestSceneBuilder.AddPlanet(game, sector, "rally", null, positionX: 16);
            game.AttachNode(reserve, rally);
            CapitalShip mobile = AITestSceneBuilder.CreateCapitalShip(
                "mobile",
                empire.InstanceID,
                1000,
                3
            );
            game.AttachNode(mobile, reserve);
            for (int index = 0; index < 3; index++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("mobile-" + index, empire.InstanceID),
                    mobile
                );
            AITurnContext second = AITestSceneBuilder.CreateContext(game, empire);
            second.AddProposals(new AIFleetPlanner().Plan(second));
            new AIScoringPhase().Execute(second);
            new AISelectionPhase().Execute(second);
            new AIExecutionPhase().Execute(second);
            Assert.AreSame(reserve, mobile.GetParent());
            Assert.That(
                reserve.Movement?.DestinationPlanetInstanceID,
                Is.EqualTo(enemy.InstanceID)
            );
        }

        [Test]
        public void Plan_TwoMixedFleetsBelowThreshold_StartsOneAssemblyOrder()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet home = AITestSceneBuilder.AddPlanet(game, sector, "home", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "enemy",
                rebels.InstanceID,
                positionX: 10
            );
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            foreach (string id in new[] { "one", "two" })
            {
                Fleet fleet = AddBattleFleet(game, home, empire.InstanceID, id, 300);
                CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                    id + "-stranded",
                    empire.InstanceID,
                    900
                );
                stranded.Hyperdrives.Single().CurrentHealth = 0;
                game.AttachNode(stranded, fleet);
            }
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.AddProposals(new AIFleetPlanner().Plan(context));
            new AIScoringPhase().Execute(context);
            var selected = new AISelectionPhase()
                .Select(context)
                .OfType<AIFleetAttackProposal>()
                .Single();
            Assert.That(selected.TargetPlanet.InstanceID, Is.EqualTo(enemy.InstanceID));
            Assert.IsFalse(selected.CanLaunch(context));
        }

        [Test]
        public void Plan_WithTransportOnlyFleetAndEnemyPlanet_DoesNotAddAttackProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet fleet = EntityFactory.CreateFleet("transport-fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            game.AttachNode(fleet, owned);
            game.AttachNode(transport, fleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("regiment", empire.InstanceID),
                transport
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals.OfType<AIFleetAttackProposal>().Any(proposal => proposal.Fleet == fleet)
            );
        }

        [Test]
        public void Plan_WithAssemblingCampaign_AddsAttackOrderForDifferentSystem()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector firstSystem = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(
                game,
                firstSystem,
                "owned",
                empire.InstanceID
            );
            Planet firstEnemy = AITestSceneBuilder.AddPlanet(
                game,
                firstSystem,
                "first-enemy",
                rebels.InstanceID
            );
            PlanetSector secondSystem = AITestSceneBuilder.AddSector(game, "sys2");
            Planet secondEnemy = AITestSceneBuilder.AddPlanet(
                game,
                secondSystem,
                "second-enemy",
                rebels.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, firstEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, secondEnemy);
            Fleet assemblingFleet = AddBattleFleet(game, owned, empire.InstanceID, "assembling");
            assemblingFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = firstEnemy.InstanceID,
            };
            Fleet idleFleet = AddBattleFleet(game, owned, empire.InstanceID, "idle");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == idleFleet
                        && proposal.TargetPlanet.InstanceID == secondEnemy.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithEnemySystems_PrioritizesGreatestFriendlyPresence()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackUtility.StrategicValue.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.SectorSupport.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.SystemPresence.Weight = 1;
            game.Config.AI.FleetDeployment.AttackUtility.Readiness.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.CaptureViability.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.TravelEfficiency.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.ExpectedLossRisk.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.OpportunityCost.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.Headquarters.Weight = 0;
            game.Config.AI.FleetDeployment.AttackUtility.OrbitalAdvantage.Weight = 0;
            PlanetSector establishedSystem = AITestSceneBuilder.AddSector(
                game,
                "established-system"
            );
            Planet fleetPlanet = AITestSceneBuilder.AddPlanet(
                game,
                establishedSystem,
                "fleet-world",
                empire.InstanceID
            );
            AITestSceneBuilder.AddPlanet(
                game,
                establishedSystem,
                "established-owned-2",
                empire.InstanceID
            );
            AITestSceneBuilder.AddPlanet(
                game,
                establishedSystem,
                "established-owned-3",
                empire.InstanceID
            );
            Planet establishedEnemy = AITestSceneBuilder.AddPlanet(
                game,
                establishedSystem,
                "established-enemy",
                rebels.InstanceID
            );
            PlanetSector remoteSystem = AITestSceneBuilder.AddSector(game, "remote-system");
            AITestSceneBuilder.AddPlanet(game, remoteSystem, "remote-owned", empire.InstanceID);
            Planet remoteEnemy = AITestSceneBuilder.AddPlanet(
                game,
                remoteSystem,
                "remote-enemy",
                rebels.InstanceID
            );
            remoteEnemy.IsHeadquarters = true;
            AITestSceneBuilder.RevealPlanet(game, empire, establishedEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, remoteEnemy);
            Fleet fleet = AddBattleFleet(game, fleetPlanet, empire.InstanceID, "fleet");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal =>
                    proposal.TargetPlanet.InstanceID == establishedEnemy.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithInsufficientHeadquartersForce_PrefersOrdinaryEnemySystem()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector stagingSystem = AITestSceneBuilder.AddSector(game, "staging-system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                stagingSystem,
                "staging",
                empire.InstanceID
            );
            PlanetSector ordinarySystem = AITestSceneBuilder.AddSector(game, "ordinary-system");
            Planet ordinaryEnemy = AITestSceneBuilder.AddPlanet(
                game,
                ordinarySystem,
                "ordinary-enemy",
                rebels.InstanceID
            );
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(
                game,
                "headquarters-system"
            );
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                rebels.InstanceID
            );
            headquarters.IsHeadquarters = true;
            rebels.HQInstanceID = headquarters.InstanceID;
            AITestSceneBuilder.RevealPlanet(game, empire, ordinaryEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, headquarters);
            Fleet fleet = AddBattleFleet(game, staging, empire.InstanceID, "fleet");
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("assault-regiment", empire.InstanceID),
                fleet.GetChildren<CapitalShip>().First()
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal =>
                    proposal.TargetPlanet.InstanceID == ordinaryEnemy.InstanceID
                ),
                string.Join(
                    ", ",
                    proposals.Select(proposal =>
                        $"{proposal.TargetPlanet.InstanceID}:{proposal.Score}"
                    )
                )
            );
        }

        [Test]
        public void Plan_WithViableAlternative_DoesNotStageAgainstFortifiedHeadquarters()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 100;
            PlanetSector stagingSystem = AITestSceneBuilder.AddSector(game, "staging-system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                stagingSystem,
                "staging",
                empire.InstanceID
            );
            PlanetSector viableSystem = AITestSceneBuilder.AddSector(game, "viable-system");
            Planet viableEnemy = AITestSceneBuilder.AddPlanet(
                game,
                viableSystem,
                "viable-enemy",
                rebels.InstanceID
            );
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(
                game,
                "headquarters-system"
            );
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                rebels.InstanceID
            );
            headquarters.IsHeadquarters = true;
            rebels.HQInstanceID = headquarters.InstanceID;
            AddBattleFleet(
                game,
                headquarters,
                rebels.InstanceID,
                "headquarters-defense",
                combatStrength: 1000
            );
            AITestSceneBuilder.RevealPlanet(game, empire, viableEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, headquarters);
            Fleet fleet = AddBattleFleet(game, staging, empire.InstanceID, "fleet");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            Assert.IsNotEmpty(proposals);
            Assert.IsTrue(
                proposals.All(proposal =>
                    proposal.TargetPlanet.InstanceID == viableEnemy.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithStagedAttackOrder_AddsAlternativeTargetProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet firstEnemy = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "first-enemy",
                rebels.InstanceID
            );
            Planet secondEnemy = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "second-enemy",
                rebels.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, firstEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, secondEnemy);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = firstEnemy.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            CollectionAssert.AreEquivalent(
                new[] { firstEnemy.InstanceID, secondEnemy.InstanceID },
                proposals.Select(proposal => proposal.TargetPlanet.InstanceID)
            );
        }

        [Test]
        public void Plan_WithShieldBlockedAttackAtHostileTarget_ReturnsWithoutRetargeting()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector blockedSystem = AITestSceneBuilder.AddSector(game, "blocked-system");
            Planet blockedTarget = AITestSceneBuilder.AddPlanet(
                game,
                blockedSystem,
                "blocked-target",
                rebels.InstanceID
            );
            PlanetSector alternativeSystem = AITestSceneBuilder.AddSector(
                game,
                "alternative-system"
            );
            Planet alternativeTarget = AITestSceneBuilder.AddPlanet(
                game,
                alternativeSystem,
                "alternative-target",
                rebels.InstanceID
            );
            AITestSceneBuilder.AddPlanet(
                game,
                alternativeSystem,
                "friendly-destination",
                empire.InstanceID
            );
            AddShield(game, blockedTarget, "shield-1", rebels.InstanceID);
            AddShield(game, blockedTarget, "shield-2", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, blockedTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, alternativeTarget);
            Fleet fleet = AddBattleFleet(game, blockedTarget, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = blockedTarget.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetEvacuationProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            Assert.AreEqual(1, proposals.Count);
            Assert.AreSame(blockedTarget, proposals[0].CurrentPlanet);
        }

        [Test]
        public void Plan_WithStalledAttackAndNoAlternative_ReturnsFleetToFriendlyTerritory()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, target, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreSame(target, proposal.CurrentPlanet);
        }

        [Test]
        public void Plan_WithDeliveryOnlyFleetAtUnattackableTarget_ReturnsFleetToFriendlyTerritory()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, target, empire.InstanceID, "fleet");
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.ManufacturingStatus = ManufacturingStatus.Delivering;
            ship.Movement = TestMovement.Create(transitTicks: 10);
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreSame(target, proposal.CurrentPlanet);
        }

        [Test]
        public void Plan_WithDeliveryOnlyFleetAndUnfinishedShipsAtBlockadedOwnedPlanet_AddsPlayerValidatedRedirectionProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet friendly = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "friendly",
                empire.InstanceID
            );
            foreach (
                Planet planet in empire
                    .GetOwnedColonizedPlanets()
                    .Where(planet => planet != owned && planet != friendly)
            )
                planet.PositionX = -100000;
            owned.PositionX = 100;
            friendly.PositionX = 0;
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AddBattleFleet(
                game,
                owned,
                rebels.InstanceID,
                "blockading-fleet",
                combatStrength: 1000
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", empire.InstanceID);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, owned);
            CapitalShip unfinishedShip = AITestSceneBuilder.CreateCapitalShip(
                "unfinished-ship",
                empire.InstanceID,
                combatStrength: 50
            );
            unfinishedShip.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(unfinishedShip, fleet);
            CapitalShip inboundShip = AITestSceneBuilder.CreateCapitalShip(
                "inbound-ship",
                empire.InstanceID,
                combatStrength: 50
            );
            game.AttachNode(inboundShip, fleet);
            inboundShip.Movement = TestMovement.Create(
                transitTicks: 10,
                ticksElapsed: 1,
                currentPosition: new Point(10, 0)
            );
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetReinforcementRedirectionProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetReinforcementRedirectionProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.IsTrue(proposal.CanSelect(context));
            Assert.AreSame(friendly, proposal.DestinationPlanet);

            MovementState previousInboundMovement = inboundShip.Movement;
            proposal.Execute(context);

            Assert.AreSame(owned, fleet.GetParentOfType<Planet>());
            Assert.IsNull(fleet.Movement);
            Assert.AreSame(previousInboundMovement, inboundShip.Movement);
            Assert.AreSame(fleet, inboundShip.GetParentOfType<Fleet>());
            Assert.AreSame(friendly, unfinishedShip.GetParentOfType<Planet>());
            Assert.AreNotSame(fleet, unfinishedShip.GetParentOfType<Fleet>());
            Assert.IsNull(unfinishedShip.Movement);
        }

        [Test]
        public void Plan_WithOperationalFleetAndIncomingThreat_DoesNotAddReinforcementRedirectionProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Fleet incomingEnemy = AddBattleFleet(
                game,
                owned,
                rebels.InstanceID,
                "incoming-enemy",
                combatStrength: 1000
            );
            incomingEnemy.Movement = TestMovement.Create(transitTicks: 20, ticksElapsed: 1);
            AITestSceneBuilder.RevealPlanet(game, empire, owned);
            Fleet fleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "fleet",
                combatStrength: 100
            );
            CapitalShip unfinishedShip = AITestSceneBuilder.CreateCapitalShip(
                "unfinished-ship",
                empire.InstanceID,
                combatStrength: 50
            );
            unfinishedShip.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(unfinishedShip, fleet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIFleetReinforcementRedirectionProposal>()
                    .Any(candidate => candidate.Fleet == fleet)
            );
        }

        [Test]
        public void Plan_WithIncapableAttackFleetAtHostileNonTarget_ReturnsFleetToFriendlyTerritory()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            AITestSceneBuilder.AddPlanet(game, system, "friendly", empire.InstanceID);
            Planet hostileStaging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hostile-staging",
                rebels.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment(
                    "hostile-defender",
                    rebels.InstanceID,
                    defenseRating: 10
                ),
                hostileStaging
            );
            AITestSceneBuilder.RevealPlanet(game, empire, hostileStaging);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, hostileStaging, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreSame(hostileStaging, proposal.CurrentPlanet);
        }

        [Test]
        public void Plan_WithDecisivePlanetAdvantageAndStagedAttack_ContinuesCurrentCampaign()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector stagingSystem = AITestSceneBuilder.AddSector(game, "staging-system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                stagingSystem,
                "staging",
                empire.InstanceID
            );
            AITestSceneBuilder.AddPlanet(game, stagingSystem, "owned-2", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(game, stagingSystem, "owned-3", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(game, stagingSystem, "owned-4", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(game, stagingSystem, "owned-5", empire.InstanceID);
            PlanetSector ordinarySystem = AITestSceneBuilder.AddSector(game, "ordinary-system");
            Planet ordinaryEnemy = AITestSceneBuilder.AddPlanet(
                game,
                ordinarySystem,
                "ordinary-enemy",
                rebels.InstanceID
            );
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(
                game,
                "headquarters-system"
            );
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                rebels.InstanceID
            );
            headquarters.IsHeadquarters = true;
            rebels.HQInstanceID = headquarters.InstanceID;
            AITestSceneBuilder.RevealPlanet(game, empire, ordinaryEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, headquarters);
            Fleet fleet = AddBattleFleet(game, staging, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = ordinaryEnemy.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            CollectionAssert.AreEquivalent(
                new[] { ordinaryEnemy.InstanceID },
                proposals.Select(proposal => proposal.TargetPlanet.InstanceID)
            );
        }

        [Test]
        public void Plan_WithDecisivePlanetAdvantageAndMobileEnemyHeadquarters_AddsAttackProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(game, system, "owned-2", empire.InstanceID);
            AITestSceneBuilder.AddPlanet(game, system, "owned-3", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            rebels.Settings.Headquarters.IsMobile = true;
            rebels.HQInstanceID = null;
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .ToList();

            Assert.IsTrue(
                proposals.Any(proposal =>
                    proposal.Fleet == fleet && proposal.TargetPlanet.InstanceID == enemy.InstanceID
                )
            );
        }

        [Test]
        public void Plan_WithAttackFleetInTransit_DoesNotAddAlternativeTargetProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet firstEnemy = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "first-enemy",
                rebels.InstanceID
            );
            Planet secondEnemy = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "second-enemy",
                rebels.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, firstEnemy);
            AITestSceneBuilder.RevealPlanet(game, empire, secondEnemy);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Readying,
                TargetPlanetId = firstEnemy.InstanceID,
            };
            fleet.Movement = TestMovement.Create(transitTicks: 10);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetAttackProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetAttackProposal>()
                .Where(proposal => proposal.Fleet == fleet)
                .ToList();

            Assert.AreEqual(1, proposals.Count);
            Assert.AreEqual(firstEnemy.InstanceID, proposals[0].TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithInvalidAttackOrder_DefersOrderCleanupUntilExecution()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            FleetOrder staleOrder = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = "missing-target",
            };
            fleet.Order = staleOrder;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIClearFleetOrderProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIClearFleetOrderProposal>()
                .Single();

            Assert.AreSame(staleOrder, fleet.Order);

            proposal.Execute(context);

            Assert.IsNull(fleet.Order);
        }

        [Test]
        public void Plan_WithAnotherAttackOrder_AddsAttackProposalForIdleFleet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet assignedTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "assigned-target",
                rebels.InstanceID
            );
            PlanetSector idleSystem = AITestSceneBuilder.AddSector(game, "sys2");
            Planet idleTarget = AITestSceneBuilder.AddPlanet(
                game,
                idleSystem,
                "idle-target",
                rebels.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, assignedTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, idleTarget);
            Fleet assignedFleet = AddBattleFleet(game, owned, empire.InstanceID, "assigned");
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = assignedTarget.InstanceID,
            };
            Fleet idleFleet = AddBattleFleet(game, owned, empire.InstanceID, "idle");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == idleFleet
                        && proposal.TargetPlanet.InstanceID == idleTarget.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithAnotherAttackOrderInSameSystem_AddsAttackProposalForDifferentPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet assignedTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "assigned-target",
                rebels.InstanceID
            );
            Planet availableTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "available-target",
                rebels.InstanceID
            );
            availableTarget.SetPopularSupport(empire.InstanceID, 100);
            availableTarget.SetPopularSupport(rebels.InstanceID, 0);
            AddBattleFleet(
                game,
                availableTarget,
                rebels.InstanceID,
                "weak-defender",
                combatStrength: 100
            );
            AITestSceneBuilder.RevealPlanet(game, empire, assignedTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, availableTarget);
            Fleet assignedFleet = AddBattleFleet(game, owned, empire.InstanceID, "assigned");
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = assignedTarget.InstanceID,
            };
            Fleet idleFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "idle",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            AIFleetAttackProposal recapture = proposals
                .OfType<AIFleetAttackProposal>()
                .Single(proposal =>
                    proposal.Fleet == idleFleet
                    && proposal.TargetPlanet.InstanceID == availableTarget.InstanceID
                );
            recapture.Execute(context);

            Assert.AreEqual(FleetOrderType.Attack, idleFleet.Order?.OrderType);
            Assert.AreEqual(availableTarget.InstanceID, idleFleet.Order?.TargetPlanetId);
            Assert.IsFalse(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == idleFleet
                        && proposal.TargetPlanet.InstanceID == assignedTarget.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithAnotherAttackOrderAndFavorableOrbitalTarget_AddsResponseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet assignedTarget = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "assigned-target",
                rebels.InstanceID
            );
            PlanetSector responseSystem = AITestSceneBuilder.AddSector(game, "sys2");
            Planet responseTarget = AITestSceneBuilder.AddPlanet(
                game,
                responseSystem,
                "response-target",
                rebels.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, assignedTarget);
            AddBattleFleet(game, responseTarget, rebels.InstanceID, "hostile", combatStrength: 500);
            AITestSceneBuilder.RevealPlanet(game, empire, responseTarget);
            Fleet assignedFleet = AddBattleFleet(game, owned, empire.InstanceID, "assigned");
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = assignedTarget.InstanceID,
            };
            Fleet responseFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "response",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == responseFleet
                        && proposal.TargetPlanet.InstanceID == responseTarget.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithInsufficientFleetAssignedToOrbitalTarget_DoesNotSplitCampaign()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AddBattleFleet(game, target, rebels.InstanceID, "hostile", combatStrength: 1000);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet assignedFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "assigned",
                combatStrength: 1000
            );
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = target.InstanceID,
            };
            Fleet responseFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "response",
                combatStrength: 1500
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == responseFleet
                        && proposal.TargetPlanet.InstanceID == target.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithCapableFleetAssignedToOrbitalTarget_DoesNotAddAnotherResponseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AddBattleFleet(game, target, rebels.InstanceID, "hostile", combatStrength: 1000);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet assignedFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "assigned",
                combatStrength: 1500
            );
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Readying,
                TargetPlanetId = target.InstanceID,
            };
            Fleet responseFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "response",
                combatStrength: 1500
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Any(proposal =>
                        proposal.Fleet == responseFleet
                        && proposal.TargetPlanet.InstanceID == target.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithInboundCapitalShipFillingAttackNeed_DoesNotAddTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, owned, empire.InstanceID, "target-fleet");
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            CapitalShip targetShip = targetFleet.GetChildren<CapitalShip>().Single();
            targetShip.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 100, 0, 0, 0 });
            CapitalShip inboundShip = AITestSceneBuilder.CreateCapitalShip(
                "inbound-ship",
                empire.InstanceID,
                combatStrength: 400
            );
            inboundShip.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(inboundShip, targetFleet);
            Fleet sourceFleet = AddBattleFleet(game, owned, empire.InstanceID, "source-fleet");
            CapitalShip donor = AITestSceneBuilder.CreateCapitalShip(
                "donor",
                empire.InstanceID,
                combatStrength: 400
            );
            game.AttachNode(donor, sourceFleet);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AITransferUnitProposal>()
                    .Any(proposal => proposal.TargetFleet == targetFleet)
            );
        }

        [Test]
        public void Plan_WithInboundRegimentFillingAttackNeed_DoesNotAddTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfDefense = 100;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment(
                    "defender",
                    rebels.InstanceID,
                    defenseRating: 100
                ),
                enemy
            );
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, owned, empire.InstanceID, "target-fleet");
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            CapitalShip inboundShip = AITestSceneBuilder.CreateCapitalShip(
                "inbound-ship",
                empire.InstanceID
            );
            inboundShip.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(inboundShip, targetFleet);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment(
                    "inbound-regiment",
                    empire.InstanceID,
                    attackRating: 100
                ),
                inboundShip
            );
            for (int index = 2; index <= 3; index++)
            {
                CapitalShip additionalInboundShip = AITestSceneBuilder.CreateCapitalShip(
                    $"inbound-ship-{index}",
                    empire.InstanceID
                );
                additionalInboundShip.Movement = TestMovement.Create(transitTicks: 10);
                game.AttachNode(additionalInboundShip, targetFleet);
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment(
                        $"inbound-regiment-{index}",
                        empire.InstanceID,
                        attackRating: 100
                    ),
                    additionalInboundShip
                );
            }
            Fleet sourceFleet = AddBattleFleet(game, owned, empire.InstanceID, "source-fleet");
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("donor", empire.InstanceID),
                sourceFleet
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.TargetFleet == targetFleet)
                .ToList();

            Assert.IsEmpty(proposals);
        }

        [Test]
        public void Plan_WithCarriedStarfightersProvidingMissingCombat_AddsTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AddBattleFleet(game, enemy, rebels.InstanceID, "hostile", combatStrength: 400);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, owned, empire.InstanceID, "target-fleet");
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("target-regiment", empire.InstanceID),
                targetFleet.GetChildren<CapitalShip>().Single()
            );
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(game, owned, empire.InstanceID, "source-fleet");
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 0,
                starfighterCapacity: 1
            );
            Starfighter fighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                LaserCannon = 400,
                MaxSquadronSize = 1,
                CurrentSquadronSize = 1,
            };
            game.AttachNode(carrier, sourceFleet);
            game.AttachNode(fighter, carrier);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .ToList();

            Assert.IsTrue(
                proposals.Any(proposal => proposal.Unit.InstanceID == carrier.InstanceID)
            );
        }

        [Test]
        public void Plan_WithCarriedStarfightersRequiredForLocalDefense_DoesNotTransferCarrier()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, staging, empire.InstanceID, "target-fleet");
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(game, staging, empire.InstanceID, "source-fleet");
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 1
            );
            Starfighter fighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                LaserCannon = 400,
                MaxSquadronSize = 1,
                CurrentSquadronSize = 1,
            };
            AddBattleFleet(game, staging, rebels.InstanceID, "hostile-fleet", combatStrength: 300);
            game.AttachNode(carrier, sourceFleet);
            game.AttachNode(fighter, carrier);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .ToList();

            Assert.IsFalse(proposals.Any(proposal => proposal.Unit == carrier));
        }

        [Test]
        public void Plan_WithSplitLocalDefenseBelowHostileFleet_DoesNotTransferCapitalShip()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "target-fleet",
                combatStrength: 100
            );
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "source-fleet",
                combatStrength: 100
            );
            CapitalShip donor = AITestSceneBuilder.CreateCapitalShip(
                "donor",
                empire.InstanceID,
                combatStrength: 300
            );
            game.AttachNode(donor, sourceFleet);
            AddBattleFleet(game, staging, empire.InstanceID, "local-fleet", combatStrength: 400);
            AddBattleFleet(game, staging, rebels.InstanceID, "hostile-fleet", combatStrength: 500);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .ToList();

            Assert.IsFalse(proposals.Any(proposal => proposal.Unit == donor));
        }

        [Test]
        public void Plan_WithPendingCarriedStarfighter_NotCountedAsCurrentSourceDefense()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AddBattleFleet(game, enemy, rebels.InstanceID, "target-hostile", combatStrength: 400);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "target-fleet",
                combatStrength: 200
            );
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("target-regiment", empire.InstanceID),
                targetFleet.GetChildren<CapitalShip>().Single()
            );
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(game, staging, empire.InstanceID, "source-fleet");
            CapitalShip carrier = AITestSceneBuilder.CreateCapitalShip(
                "carrier",
                empire.InstanceID,
                combatStrength: 100,
                regimentCapacity: 0,
                starfighterCapacity: 1
            );
            Starfighter pendingFighter = new Starfighter
            {
                InstanceID = "pending-fighter",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Building,
                LaserCannon = 400,
                MaxSquadronSize = 1,
            };
            Fleet incomingHostile = AddBattleFleet(
                game,
                staging,
                rebels.InstanceID,
                "hostile-fleet"
            );
            incomingHostile.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            AITestSceneBuilder.RevealPlanet(game, empire, staging);
            Fleet localDefense = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "local-defense",
                combatStrength: 200
            );
            localDefense.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = staging.InstanceID,
            };
            game.AttachNode(carrier, sourceFleet);
            game.AttachNode(pendingFighter, carrier);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .ToList();

            Assert.IsTrue(
                proposals.Any(proposal => proposal.Unit.InstanceID == carrier.InstanceID)
            );
        }

        [Test]
        public void Plan_WithCapitalShipProductionAvailable_StillAddsTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 0;
            game.Config.AI.Selection.MaintenanceHeadroomReserve = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            AITestSceneBuilder.AddProductionFacility(
                game,
                staging,
                "shipyard",
                BuildingType.Shipyard,
                ManufacturingType.Ship
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AddBattleFleet(game, enemy, rebels.InstanceID, "hostile", combatStrength: 400);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, staging, empire.InstanceID, "target-fleet");
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("target-regiment", empire.InstanceID),
                targetFleet.GetChildren<CapitalShip>().Single()
            );
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(game, staging, empire.InstanceID, "source-fleet");
            CapitalShip donor = AITestSceneBuilder.CreateCapitalShip(
                "donor",
                empire.InstanceID,
                combatStrength: 400
            );
            game.AttachNode(donor, sourceFleet);
            CapitalShip template = AITestSceneBuilder.CreateCapitalShip(
                "template",
                empire.InstanceID,
                combatStrength: 400
            );
            template.TypeID = "capital-template";
            template.MaintenanceCost = 0;
            empire.ResearchQueue[ManufacturingType.Ship] = new List<Technology>
            {
                new Technology(template),
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .ToList();

            Assert.IsTrue(proposals.Any(proposal => proposal.Unit.InstanceID == donor.InstanceID));
        }

        [Test]
        public void Plan_WithCapacityAndCombatGaps_TransfersTransportFirst()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, staging, empire.InstanceID, "target-fleet");
            targetFleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 0;
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = enemy.InstanceID,
            };
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "transport",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            CapitalShip combatShip = AITestSceneBuilder.CreateCapitalShip(
                "combat-ship",
                empire.InstanceID,
                combatStrength: 500,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            AddDonorFleet(game, staging, empire.InstanceID, "transport-source", transport);
            AddDonorFleet(game, staging, empire.InstanceID, "combat-source", combatShip);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.TargetFleet == targetFleet)
                .ToList();

            Assert.IsTrue(proposals.Any(proposal => proposal.Unit == transport));
            Assert.IsFalse(proposals.Any(proposal => proposal.Unit == combatShip));
        }

        [Test]
        public void Plan_WithBombardmentAndCombatGaps_TransfersBombardmentShipFirst()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 1;
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            Building firstShield = AITestSceneBuilder.CreateBuildingTemplate(
                "shield-1",
                BuildingType.Defense
            );
            firstShield.OwnerInstanceID = rebels.InstanceID;
            firstShield.ShieldStrength = 10;
            Building secondShield = AITestSceneBuilder.CreateBuildingTemplate(
                "shield-2",
                BuildingType.Defense
            );
            secondShield.OwnerInstanceID = rebels.InstanceID;
            secondShield.ShieldStrength = 10;
            game.AttachNode(firstShield, enemy);
            game.AttachNode(secondShield, enemy);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, staging, empire.InstanceID, "target-fleet");
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = enemy.InstanceID,
            };
            CapitalShip bombardmentShip = AITestSceneBuilder.CreateCapitalShip(
                "bombardment-ship",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            bombardmentShip.Bombardment = 25;
            CapitalShip combatShip = AITestSceneBuilder.CreateCapitalShip(
                "combat-ship",
                empire.InstanceID,
                combatStrength: 500,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            AddDonorFleet(game, staging, empire.InstanceID, "bombardment-source", bombardmentShip);
            AddDonorFleet(game, staging, empire.InstanceID, "combat-source", combatShip);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.TargetFleet == targetFleet)
                .ToList();

            Assert.IsTrue(proposals.Any(proposal => proposal.Unit == bombardmentShip));
            Assert.IsFalse(proposals.Any(proposal => proposal.Unit == combatShip));
        }

        [Test]
        public void Plan_WithGroundAndCombatGaps_TransfersLoadedRegimentFirst()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 500;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            enemy.SetPopularSupport(empire.InstanceID, game.Config.AI.Garrison.SupportThreshold);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet targetFleet = AddBattleFleet(game, staging, empire.InstanceID, "target-fleet");
            targetFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = enemy.InstanceID,
            };
            CapitalShip regimentCarrier = AITestSceneBuilder.CreateCapitalShip(
                "regiment-carrier",
                empire.InstanceID,
                combatStrength: 0,
                regimentCapacity: 1,
                starfighterCapacity: 0
            );
            AddDonorFleet(game, staging, empire.InstanceID, "regiment-source", regimentCarrier);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("regiment", empire.InstanceID),
                regimentCarrier
            );
            CapitalShip combatShip = AITestSceneBuilder.CreateCapitalShip(
                "combat-ship",
                empire.InstanceID,
                combatStrength: 500,
                regimentCapacity: 0,
                starfighterCapacity: 0
            );
            AddDonorFleet(game, staging, empire.InstanceID, "combat-source", combatShip);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.TargetFleet == targetFleet)
                .ToList();

            Assert.IsTrue(proposals.Any(proposal => proposal.Unit == regimentCarrier));
            Assert.IsFalse(proposals.Any(proposal => proposal.Unit == combatShip));
        }

        [Test]
        public void Plan_WithIdleColonizationFleetAndUncolonizedPlanet_AddsColonizationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", null);
            target.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIColonizationProposal>()
                    .Any(proposal =>
                        proposal.Fleet == fleet
                        && proposal.TargetPlanet.InstanceID == target.InstanceID
                    )
            );
        }

        [Test]
        public void Plan_WithColonizationFleetReservedAtHeadquarters_AddsColonizationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", null);
            target.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, headquarters, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            Assert.IsFalse(context.StrategicPlan.CanFleetDepart(fleet));

            AIColonizationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIColonizationProposal>()
                .Single(candidate => candidate.Fleet == fleet);

            Assert.AreEqual(target.InstanceID, proposal.TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithUnexploredOuterRimSystem_SurveysBeforeColonizing()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector core = AITestSceneBuilder.AddSector(game, "core");
            Planet owned = AITestSceneBuilder.AddPlanet(game, core, "owned", empire.InstanceID);
            PlanetSector outerRim = AITestSceneBuilder.AddSector(game, "outer-rim");
            outerRim.SectorType = PlanetSectorType.OuterRim;
            Planet small = AITestSceneBuilder.AddPlanet(
                game,
                outerRim,
                "small",
                null,
                energyCapacity: 1
            );
            small.IsColonized = false;
            Planet large = AITestSceneBuilder.AddPlanet(
                game,
                outerRim,
                "large",
                null,
                energyCapacity: 8
            );
            large.IsColonized = false;
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AddColonizationRegiment(game, fleet, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            AIColonizationCampaignProposal campaign = proposals
                .OfType<AIColonizationCampaignProposal>()
                .Single(proposal => proposal.Fleet == fleet);
            Assert.AreEqual(outerRim.InstanceID, campaign.SystemId);
            CollectionAssert.AreEquivalent(
                new[] { small.InstanceID, large.InstanceID },
                campaign.UnexploredPlanets.Select(planet => planet.InstanceID)
            );
            Assert.IsFalse(
                proposals.OfType<AIColonizationProposal>().Any(proposal => proposal.Fleet == fleet)
            );
        }

        [Test]
        public void Plan_WithColonizationFleetStrandedAtHostilePlanet_AddsEvacuationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "outer-rim");
            system.SectorType = PlanetSectorType.OuterRim;
            Planet hostile = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "hostile",
                rebels.InstanceID
            );
            Planet friendly = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "friendly",
                empire.InstanceID
            );
            AITestSceneBuilder.AddPlanet(game, system, "unexplored", null).IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, hostile);
            Fleet fleet = AddBattleFleet(game, hostile, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Readying,
                TargetSystemId = system.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetEvacuationProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetEvacuationProposal>()
                .Single();

            Assert.AreSame(hostile, proposal.CurrentPlanet);
            Assert.AreSame(friendly, proposal.DestinationPlanet);
        }

        [Test]
        public void Plan_WithCompletedSurvey_SelectsHighestEnergyPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "outer-rim");
            system.SectorType = PlanetSectorType.OuterRim;
            Planet small = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "small",
                null,
                energyCapacity: 1,
                rawResourceNodes: 20
            );
            small.IsColonized = false;
            Planet large = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "large",
                null,
                energyCapacity: 8
            );
            large.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, small);
            AITestSceneBuilder.RevealPlanet(game, empire, large);
            Fleet fleet = AddBattleFleet(game, small, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Readying,
                TargetSystemId = system.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIColonizationCampaignProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIColonizationCampaignProposal>()
                .Single();

            Assert.AreEqual(large.InstanceID, proposal.ColonyTarget.InstanceID);
            Assert.IsEmpty(proposal.UnexploredPlanets);
        }

        [Test]
        public void Plan_WithCompletedSurvey_UsesConfiguredColonyTargetUtility()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.ColonizationTargetUtility.Energy.Weight = 0;
            game.Config.AI.FleetDeployment.ColonizationTargetUtility.Resources.Weight = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "outer-rim");
            system.SectorType = PlanetSectorType.OuterRim;
            Planet resourceWorld = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "resource-world",
                null,
                energyCapacity: 1,
                rawResourceNodes: 20
            );
            resourceWorld.IsColonized = false;
            Planet energyWorld = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "energy-world",
                null,
                energyCapacity: 8,
                rawResourceNodes: 0
            );
            energyWorld.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, resourceWorld);
            AITestSceneBuilder.RevealPlanet(game, empire, energyWorld);
            Fleet fleet = AddBattleFleet(game, resourceWorld, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Readying,
                TargetSystemId = system.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIColonizationCampaignProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIColonizationCampaignProposal>()
                .Single();

            Assert.AreEqual(resourceWorld.InstanceID, proposal.ColonyTarget.InstanceID);
        }

        [Test]
        public void Plan_WithUnloadedBattleFleetAndUncolonizedPlanet_DoesNotAddColonizationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", null);
            target.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals.OfType<AIColonizationProposal>().Any(proposal => proposal.Fleet == fleet)
            );
        }

        [Test]
        public void Plan_WithConquestAndColonizationTargets_OffersEachFleetItsRoleOrder()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            Planet uncolonized = AITestSceneBuilder.AddPlanet(game, system, "uncolonized", null);
            uncolonized.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            AITestSceneBuilder.RevealPlanet(game, empire, uncolonized);
            Fleet conquestFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "conquest",
                combatStrength: 1000
            );
            Fleet colonizationFleet = AddBattleFleet(
                game,
                owned,
                empire.InstanceID,
                "colonization",
                combatStrength: 100
            );
            colonizationFleet.RoleType = FleetRoleType.Colonization;
            colonizationFleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            AddColonizationRegiment(game, conquestFleet, empire.InstanceID);
            AddColonizationRegiment(game, colonizationFleet, empire.InstanceID);
            AddColonizationRegiment(game, colonizationFleet, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            CollectionAssert.AreEqual(
                new[] { conquestFleet.InstanceID },
                proposals
                    .OfType<AIFleetAttackProposal>()
                    .Select(proposal => proposal.Fleet.InstanceID)
                    .Distinct()
                    .OrderBy(instanceId => instanceId)
                    .ToArray()
            );
            CollectionAssert.AreEqual(
                new[] { colonizationFleet.InstanceID },
                proposals
                    .OfType<AIColonizationProposal>()
                    .Select(proposal => proposal.Fleet.InstanceID)
                    .Distinct()
                    .OrderBy(instanceId => instanceId)
                    .ToArray()
            );
        }

        [Test]
        public void Plan_WithExistingColonizationOrder_AddsContinuationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", null);
            target.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet fleet = AddBattleFleet(game, owned, empire.InstanceID, "fleet");
            fleet.RoleType = FleetRoleType.Colonization;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Readying,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            AIColonizationProposal proposal = proposals.OfType<AIColonizationProposal>().Single();
            Assert.AreSame(fleet, proposal.Fleet);
            Assert.AreEqual(target.InstanceID, proposal.TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithAnotherColonizationOrder_AddsProposalForIdleFleet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sys1");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet firstTarget = AITestSceneBuilder.AddPlanet(game, system, "target-1", null);
            firstTarget.IsColonized = false;
            Planet secondTarget = AITestSceneBuilder.AddPlanet(game, system, "target-2", null);
            secondTarget.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, firstTarget);
            AITestSceneBuilder.RevealPlanet(game, empire, secondTarget);
            Fleet assignedFleet = AddBattleFleet(game, owned, empire.InstanceID, "assigned");
            assignedFleet.RoleType = FleetRoleType.Colonization;
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = firstTarget.InstanceID,
            };
            Fleet idleFleet = AddBattleFleet(game, owned, empire.InstanceID, "idle");
            idleFleet.RoleType = FleetRoleType.Colonization;
            idleFleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            AddColonizationRegiment(game, idleFleet, empire.InstanceID);
            AddColonizationRegiment(game, idleFleet, empire.InstanceID);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsTrue(
                proposals
                    .OfType<AIColonizationProposal>()
                    .Any(proposal => proposal.Fleet == idleFleet)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Plan_StrandedColonizer_OnlyReservesItsCurrentPlanet(bool alreadyAssigned)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet local = AITestSceneBuilder.AddPlanet(game, system, "local", null);
            Planet remote = AITestSceneBuilder.AddPlanet(game, system, "remote", null);
            foreach (Planet colony in new[] { local, remote })
            {
                colony.IsColonized = false;
                AITestSceneBuilder.RevealPlanet(game, empire, colony);
            }
            Fleet stranded = AddBattleFleet(game, local, empire.InstanceID, "stranded");
            Fleet replacement = AddBattleFleet(game, local, empire.InstanceID, "replacement");
            foreach (Fleet fleet in new[] { stranded, replacement })
            {
                fleet.RoleType = FleetRoleType.Colonization;
                fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
                AddColonizationRegiment(game, fleet, empire.InstanceID);
                AddColonizationRegiment(game, fleet, empire.InstanceID);
            }
            CapitalShip ship = stranded.GetChildren<CapitalShip>().Single();
            ship.Hyperdrive = 80;
            ship.Hyperdrives.Single().CurrentHealth = 0;
            if (alreadyAssigned)
                stranded.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Colonize,
                    Status = FleetOrderStatus.Readying,
                    TargetPlanetId = remote.InstanceID,
                };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);
            var orders = proposals.OfType<AIColonizationProposal>().ToList();
            Assert.IsFalse(
                orders.Any(order =>
                    order.Fleet == stranded && order.TargetPlanet.InstanceID == remote.InstanceID
                )
            );
            Assert.IsTrue(
                orders.Any(order =>
                    order.Fleet == replacement && order.TargetPlanet.InstanceID == remote.InstanceID
                )
            );
            if (alreadyAssigned)
            {
                proposals
                    .OfType<AIClearFleetOrderProposal>()
                    .Single(order => order.Fleet == stranded)
                    .Execute(context);
                Assert.IsNull(stranded.Order);
                return;
            }
            var landing = orders.Single(order =>
                order.Fleet == stranded && order.TargetPlanet.InstanceID == local.InstanceID
            );
            landing.Execute(context);
            Assert.AreEqual(empire.InstanceID, local.GetOwnerInstanceID());
        }

        [Test]
        public void Plan_ColonizationTroopsCannotLeaveStrandedTransport_ReleasesColonyForAnotherFleet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet owned = AITestSceneBuilder.AddPlanet(game, system, "owned", empire.InstanceID);
            Planet colony = AITestSceneBuilder.AddPlanet(game, system, "colony", null);
            colony.IsColonized = false;
            AITestSceneBuilder.RevealPlanet(game, empire, colony);
            Fleet mixed = AddBattleFleet(game, owned, empire.InstanceID, "mixed");
            Fleet ready = AddBattleFleet(game, owned, empire.InstanceID, "ready");
            mixed.RoleType = ready.RoleType = FleetRoleType.Colonization;
            mixed.GetChildren<CapitalShip>().Single().RegimentCapacity = 0;
            ready.GetChildren<CapitalShip>().Single().RegimentCapacity = 2;
            CapitalShip transport = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                regimentCapacity: 2
            );
            transport.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(transport, mixed);
            for (int index = 0; index < 2; index++)
            {
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("stranded-" + index, empire.InstanceID),
                    transport
                );
                AddColonizationRegiment(game, ready, empire.InstanceID);
            }
            mixed.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Colonize,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = colony.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            var proposals = new AIFleetPlanner().Plan(context);
            proposals
                .OfType<AIClearFleetOrderProposal>()
                .Single(proposal => proposal.Fleet == mixed)
                .Execute(context);

            Assert.That(
                proposals.OfType<AIColonizationProposal>().Single().Fleet,
                Is.SameAs(ready)
            );
            Assert.That(mixed.Order, Is.Null);
            Assert.That(transport.GetParent(), Is.SameAs(mixed));
        }

        [Test]
        public void Plan_DamagedDefenderAtHeadquarters_KeepsItsReadyOrder()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet hq = AITestSceneBuilder.AddPlanet(game, system, "hq", empire.InstanceID);
            empire.HQInstanceID = hq.InstanceID;
            hq.IsHeadquarters = true;
            Fleet fleet = AddBattleFleet(game, hq, empire.InstanceID, "defender");
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.Hyperdrive = 80;
            ship.Hyperdrives.Single().CurrentHealth = 0;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = hq.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            Assert.AreNotSame(hq, context.Assessment.GetKnownPlanet(hq.InstanceID));
            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);
            Assert.IsFalse(
                proposals.OfType<AIClearFleetOrderProposal>().Any(order => order.Fleet == fleet)
            );
            var defense = proposals
                .OfType<AIFleetDefenseProposal>()
                .Single(order => order.Fleet == fleet);
            defense.Execute(context);
            Assert.AreEqual(FleetOrderStatus.Ready, fleet.Order.Status);
            Assert.IsNull(fleet.Movement);
        }

        [TestCase(1, false, false)]
        [TestCase(0, false, false)]
        [TestCase(1, true, false)]
        [TestCase(1, true, true)]
        public void Plan_HeadquartersDefense_AssignsNearestMobileFleet(
            int driveRating,
            bool stranded,
            bool assigned
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(game, "hq-system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            PlanetSector nearSystem = AITestSceneBuilder.AddSector(
                game,
                "near-system",
                positionX: 5
            );
            Planet nearPlanet = AITestSceneBuilder.AddPlanet(
                game,
                nearSystem,
                "near",
                empire.InstanceID
            );
            PlanetSector farSystem = AITestSceneBuilder.AddSector(
                game,
                "far-system",
                positionX: 100
            );
            Planet farPlanet = AITestSceneBuilder.AddPlanet(
                game,
                farSystem,
                "far",
                empire.InstanceID
            );
            Fleet nearFleet = AddBattleFleet(
                game,
                nearPlanet,
                empire.InstanceID,
                "near-fleet",
                combatStrength: 1000
            );
            Fleet farFleet = AddBattleFleet(
                game,
                farPlanet,
                empire.InstanceID,
                "far-fleet",
                combatStrength: 2000
            );
            CapitalShip ship = nearFleet.GetChildren<CapitalShip>().Single();
            ship.Hyperdrive = driveRating;
            if (stranded)
            {
                Assert.Greater(ship.GetOperationalHyperdrive(), 0);
                foreach (var drive in ship.Hyperdrives)
                    drive.CurrentHealth = 0;
                Assert.AreEqual(0, ship.GetOperationalHyperdrive());
            }
            if (assigned)
                nearFleet.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Defend,
                    Status = FleetOrderStatus.Readying,
                    TargetPlanetId = headquarters.InstanceID,
                };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            bool immobile = stranded || driveRating <= 0;
            Assert.AreEqual(!immobile, context.StrategicPlan.CanFleetDepart(nearFleet));

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(immobile ? farFleet : nearFleet, proposal.Fleet);
            Assert.AreSame(headquarters, proposal.TargetPlanet);
            Assert.IsTrue(proposal.CanSelect(context));
            proposal.Execute(context);
            Assert.IsNotNull(proposal.Fleet.Movement);
            if (immobile)
                Assert.IsNull(nearFleet.Movement);
        }

        [Test]
        public void Plan_WithFleetRequiredAtItsPlanet_DoesNotAssignItToHeadquarters()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet capturedEnemyHeadquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "captured-headquarters",
                empire.InstanceID
            );
            rebels.HQInstanceID = capturedEnemyHeadquarters.InstanceID;
            AddBattleFleet(
                game,
                capturedEnemyHeadquarters,
                empire.InstanceID,
                "required-fleet",
                combatStrength: 2000
            );
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                empire.InstanceID
            );
            Fleet reserveFleet = AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single(candidate => candidate.TargetPlanet == headquarters);

            Assert.AreSame(reserveFleet, proposal.Fleet);
        }

        [Test]
        public void Plan_WithBlockadedHeadquarters_HoldsRemoteDefenders()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(game, "hq-system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            AddBattleFleet(
                game,
                headquarters,
                rebels.InstanceID,
                "hostile-fleet",
                combatStrength: 2000
            );
            PlanetSector nearSystem = AITestSceneBuilder.AddSector(
                game,
                "near-system",
                positionX: 5
            );
            Planet nearPlanet = AITestSceneBuilder.AddPlanet(
                game,
                nearSystem,
                "near",
                empire.InstanceID
            );
            PlanetSector farSystem = AITestSceneBuilder.AddSector(
                game,
                "far-system",
                positionX: 100
            );
            Planet farPlanet = AITestSceneBuilder.AddPlanet(
                game,
                farSystem,
                "far",
                empire.InstanceID
            );
            AddBattleFleet(game, nearPlanet, empire.InstanceID, "near-fleet", combatStrength: 1000);
            AddBattleFleet(game, farPlanet, empire.InstanceID, "far-fleet", combatStrength: 3000);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.That(
                new AIFleetPlanner().Plan(context).OfType<AIFleetDefenseProposal>(),
                Is.Empty
            );
        }

        [Test]
        public void Plan_SlowerNearbyHeadquartersDefender_DispatchesFleetBeforeContact()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Movement.DistanceDivisor = 1;
            game.Config.Movement.SameSectorMinTransitTicks = 1;
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet hq = AITestSceneBuilder.AddPlanet(game, sector, "hq", empire.InstanceID);
            hq.IsHeadquarters = true;
            empire.HQInstanceID = hq.InstanceID;
            Fleet hostile = AddBattleFleet(game, hq, rebels.InstanceID, "inbound", 500);
            hostile.Movement = TestMovement.Create(transitTicks: 9);
            AITestSceneBuilder.RevealPlanet(game, empire, hq);
            Planet near = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "near",
                empire.InstanceID,
                positionX: 10
            );
            Planet far = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "far",
                empire.InstanceID,
                positionX: 16
            );
            Fleet slow = AddBattleFleet(game, near, empire.InstanceID, "slow", 1300);
            Fleet fast = AddBattleFleet(game, far, empire.InstanceID, "fast", 1300);
            slow.GetChildren<CapitalShip>().Single().Hyperdrive = 100;
            fast.GetChildren<CapitalShip>().Single().Hyperdrive = 50;
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, slow);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            AIFleetDefenseProposal defense = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();
            defense.Execute(context);
            Assert.That(fast.Movement?.TicksRemaining(), Is.LessThan(9));
            Assert.That(slow.Movement, Is.Null);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Plan_LateInboundHeadquartersDefense_DispatchesBackupBeforeContact(bool assigned)
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Movement.DistanceDivisor = 1;
            game.Config.Movement.SameSectorMinTransitTicks = 1;
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet hq = AITestSceneBuilder.AddPlanet(game, sector, "hq", empire.InstanceID);
            hq.IsHeadquarters = true;
            empire.HQInstanceID = hq.InstanceID;
            Fleet hostile = AddBattleFleet(game, hq, rebels.InstanceID, "inbound", 500);
            hostile.Movement = TestMovement.Create(transitTicks: 9);
            AITestSceneBuilder.RevealPlanet(game, empire, hq);
            Planet near = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "near",
                empire.InstanceID,
                positionX: 10
            );
            Planet far = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "far",
                empire.InstanceID,
                positionX: 16
            );
            Fleet slow = AddBattleFleet(game, near, empire.InstanceID, "slow", 1300);
            Fleet fast = AddBattleFleet(game, far, empire.InstanceID, "fast", 1300);
            slow.GetChildren<CapitalShip>().Single().Hyperdrive = 100;
            fast.GetChildren<CapitalShip>().Single().Hyperdrive = 50;
            game.DetachNode(slow);
            game.AttachNode(slow, hq);
            slow.Movement = TestMovement.Create(transitTicks: 11);
            var journey = slow.Movement;
            if (assigned)
                slow.Order = new FleetOrder
                {
                    OrderType = FleetOrderType.Defend,
                    Status = FleetOrderStatus.Readying,
                    TargetPlanetId = hq.InstanceID,
                };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.AddProposals(new AIFleetPlanner().Plan(context));
            new AIScoringPhase().Execute(context);
            new AISelectionPhase().Execute(context);
            new AIExecutionPhase().Execute(context);

            Assert.That(fast.Movement?.DestinationPlanetInstanceID, Is.EqualTo(hq.InstanceID));
            Assert.That(fast.Movement.TicksRemaining(), Is.LessThan(9));
            Assert.AreSame(journey, slow.Movement);
        }

        [Test]
        public void Plan_OnlyOneTimelyLocalDefender_CoversBothThreatenedColonies()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.Movement.DistanceDivisor = 1;
            game.Config.Movement.SameSectorMinTransitTicks = 1;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet local = AITestSceneBuilder.AddPlanet(game, sector, "z-local", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "a-target",
                empire.InstanceID,
                positionX: 4
            );
            Planet far = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "far",
                empire.InstanceID,
                positionX: 10
            );
            AddBattleFleet(game, local, rebels.InstanceID, "first", 500).Movement =
                TestMovement.Create(transitTicks: 3);
            AddBattleFleet(game, target, rebels.InstanceID, "second", 500).Movement =
                TestMovement.Create(transitTicks: 8);
            AITestSceneBuilder.RevealPlanet(game, empire, local);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet defender = AddBattleFleet(game, local, empire.InstanceID, "defender", 900);
            Fleet reserve = AddBattleFleet(game, far, empire.InstanceID, "reserve", 900);
            defender.GetChildren<CapitalShip>().Single().Hyperdrive = 100;
            reserve.GetChildren<CapitalShip>().Single().Hyperdrive = 100;
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, defender);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            var assignments = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .ToDictionary(proposal => proposal.Fleet, proposal => proposal.TargetPlanet);
            Assert.That(assignments[defender], Is.SameAs(local));
            Assert.That(assignments[reserve], Is.SameAs(target));
        }

        [Test]
        public void Plan_LocalDefenseNeedsRelief_DispatchesOneReserveThroughSelection()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            game.Config.Movement.DistanceDivisor = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "sector");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", empire.InstanceID);
            Planet origin = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                null,
                positionX: 5
            );
            Fleet local = AddBattleFleet(game, target, empire.InstanceID, "local", 400);
            local.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = target.InstanceID,
            };
            AddBattleFleet(game, target, rebels.InstanceID, "hostile", 500).Movement =
                TestMovement.Create(transitTicks: 10);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet reserve = AddBattleFleet(game, origin, empire.InstanceID, "relief", 700);
            Fleet other = AddBattleFleet(game, origin, empire.InstanceID, "other", 700);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            context.AddProposals(
                new AIFleetPlanner().Plan(context).OfType<AIFleetDefenseProposal>()
            );
            var selected = context
                .Proposals.OfType<AIFleetDefenseProposal>()
                .Single(item => item.Fleet != local);
            context.AddProposal(
                new AIFleetDefenseProposal(selected.Fleet == reserve ? other : reserve, target)
            );
            foreach (var proposal in context.Proposals)
                proposal.SetScore(
                    proposal is AIFleetDefenseProposal defense && defense.Fleet == local ? 1 : 0.5
                );
            new AISelectionPhase().Execute(context);
            new AIExecutionPhase().Execute(context);
            Assert.That(context.SelectedProposals.Count, Is.EqualTo(2));
            Assert.That(local.Order.Status, Is.EqualTo(FleetOrderStatus.Ready));
            Assert.That(
                new[] { reserve, other }.Count(fleet =>
                    fleet.Movement?.DestinationPlanetInstanceID == target.InstanceID
                ),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void Plan_HeadquartersThreatWithMixedFleet_SendsSufficientMobileDefender()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "hq",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet enemy = AddBattleFleet(
                game,
                headquarters,
                rebels.InstanceID,
                "enemy",
                combatStrength: 500
            );
            enemy.Movement = TestMovement.Create(transitTicks: 6);
            AITestSceneBuilder.RevealPlanet(game, empire, headquarters);
            Planet near = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "near",
                empire.InstanceID,
                positionX: 3
            );
            Planet far = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "far",
                empire.InstanceID,
                positionX: 5
            );
            Fleet mixed = AddBattleFleet(
                game,
                near,
                empire.InstanceID,
                "mixed",
                combatStrength: 100
            );
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "stranded",
                empire.InstanceID,
                combatStrength: 900
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, mixed);
            Fleet mobile = AddBattleFleet(
                game,
                far,
                empire.InstanceID,
                "mobile",
                combatStrength: 1300
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            var defense = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();
            defense.Execute(context);

            Assert.That(defense.Fleet, Is.SameAs(mobile));
            Assert.That(
                mobile.Movement?.DestinationPlanetInstanceID,
                Is.EqualTo(headquarters.InstanceID)
            );
            Assert.That(mixed.Movement, Is.Null);
        }

        [Test]
        public void Plan_WithOnlyInsufficientFleetForThreat_AddsStagingDefenseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector headquartersSystem = AITestSceneBuilder.AddSector(game, "hq-system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet hostile = AddBattleFleet(
                game,
                headquarters,
                rebels.InstanceID,
                "hostile-fleet",
                combatStrength: 2000
            );
            hostile.Movement = TestMovement.Create(
                transitTicks: 6,
                destinationPlanetInstanceID: headquarters.InstanceID
            );
            AITestSceneBuilder.RevealPlanet(game, empire, headquarters);
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                headquartersSystem,
                "reserve",
                empire.InstanceID
            );
            Fleet reserveFleet = AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 2000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(reserveFleet, proposal.Fleet);
            Assert.AreSame(headquarters, proposal.TargetPlanet);
        }

        [Test]
        public void Plan_WithExistingHeadquartersDefenseOrder_AddsContinuationProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet fleetPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "fleet-world",
                empire.InstanceID
            );
            Fleet fleet = AddBattleFleet(
                game,
                fleetPlanet,
                empire.InstanceID,
                "defense-fleet",
                combatStrength: 1000
            );
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = headquarters.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(fleet, proposal.Fleet);
            Assert.AreEqual(headquarters.InstanceID, proposal.TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithUnderstrengthHeadquartersOrder_ReinforcesAssignedFleet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet assignedFleet = AddBattleFleet(
                game,
                headquarters,
                empire.InstanceID,
                "assigned-fleet",
                combatStrength: 400
            );
            assignedFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = headquarters.InstanceID,
            };
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                empire.InstanceID
            );
            Fleet reserveFleet = AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 600
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIFleetDefenseProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .ToList();

            Assert.IsTrue(
                proposals.Any(candidate =>
                    candidate.Fleet == assignedFleet && candidate.TargetPlanet == headquarters
                )
            );
            Assert.IsFalse(proposals.Any(candidate => candidate.Fleet == reserveFleet));
        }

        [Test]
        public void Plan_WithMultipleHeadquartersDefenseOrders_ClearsWeakerOrder()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet weakerFleet = AddBattleFleet(
                game,
                headquarters,
                empire.InstanceID,
                "weaker-fleet",
                combatStrength: 400
            );
            Fleet strongerFleet = AddBattleFleet(
                game,
                headquarters,
                empire.InstanceID,
                "stronger-fleet",
                combatStrength: 600
            );
            weakerFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = headquarters.InstanceID,
            };
            strongerFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = headquarters.InstanceID,
            };

            List<AIProposal> proposals = new AIFleetPlanner().Plan(
                AITestSceneBuilder.CreateContext(game, empire)
            );

            Assert.IsTrue(
                proposals
                    .OfType<AIFleetDefenseProposal>()
                    .Any(candidate =>
                        candidate.Fleet == strongerFleet && candidate.TargetPlanet == headquarters
                    )
            );
            Assert.IsTrue(
                proposals
                    .OfType<AIClearFleetOrderProposal>()
                    .Any(candidate => candidate.Fleet == weakerFleet)
            );
        }

        [Test]
        public void Plan_DefenseWithIdleAlternative_PreservesCommittedAttackFleet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            game.Config.AI.FleetDeployment.DefenseUtility = new GameConfig.AIDefenseUtilityConfig
            {
                Base = new GameConfig.AIConsiderationConfig { Weight = 1 },
                OpportunityCost = new GameConfig.AIConsiderationConfig { Weight = 1 },
            };
            game.Config.AI.FleetDeployment.AttackUtility = new GameConfig.AIAttackUtilityConfig
            {
                ExistingOrder = new GameConfig.AIConsiderationConfig { Weight = 1 },
            };
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet origin = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "origin",
                faction.InstanceID
            );
            Planet target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "target",
                faction.InstanceID
            );
            Planet attack = AITestSceneBuilder.AddPlanet(game, sector, "attack", enemy.InstanceID);
            AddBattleFleet(game, target, enemy.InstanceID, "enemy", 10);
            Fleet committed = AddBattleFleet(game, origin, faction.InstanceID, "committed", 100);
            committed.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = attack.InstanceID,
            };
            Fleet idle = AddBattleFleet(game, origin, faction.InstanceID, "idle", 100);
            AITestSceneBuilder.RevealPlanet(game, faction, attack);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            AIFleetDefenseProposal defense = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(idle, defense.Fleet);
        }

        [Test]
        public void Plan_WithThreatenedOwnedPlanet_AddsNearestSufficientDefenseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector targetSystem = AITestSceneBuilder.AddSector(game, "target-system");
            Planet targetPlanet = AITestSceneBuilder.AddPlanet(
                game,
                targetSystem,
                "target",
                empire.InstanceID
            );
            AddBattleFleet(
                game,
                targetPlanet,
                rebels.InstanceID,
                "hostile-fleet",
                combatStrength: 500
            );
            PlanetSector nearSystem = AITestSceneBuilder.AddSector(
                game,
                "near-system",
                positionX: 5
            );
            Planet nearPlanet = AITestSceneBuilder.AddPlanet(
                game,
                nearSystem,
                "near",
                empire.InstanceID
            );
            Fleet nearFleet = AddBattleFleet(
                game,
                nearPlanet,
                empire.InstanceID,
                "near-fleet",
                combatStrength: 700
            );
            PlanetSector farSystem = AITestSceneBuilder.AddSector(
                game,
                "far-system",
                positionX: 100
            );
            Planet farPlanet = AITestSceneBuilder.AddPlanet(
                game,
                farSystem,
                "far",
                empire.InstanceID
            );
            AddBattleFleet(game, farPlanet, empire.InstanceID, "far-fleet", combatStrength: 1000);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(nearFleet, proposal.Fleet);
            Assert.AreSame(targetPlanet, proposal.TargetPlanet);
        }

        [TestCase(400, 0, 5, true)]
        [TestCase(900, 0, 5, false)]
        [TestCase(900, 8, 5, false)]
        [TestCase(900, 10, 5, true)]
        [TestCase(900, 12, 5, true)]
        [TestCase(900, 12, 2000, false)]
        public void Plan_WithExistingDefender_OnlyAddsReliefWhenDefenseCannotMeetThreat(
            int localStrength,
            int arrivalTicks,
            int reserveDistance,
            bool needsRelief
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            game.Config.Movement.DistanceDivisor = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", empire.InstanceID);
            Planet reserveOrigin = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve-origin",
                ownerInstanceId: null,
                positionX: reserveDistance
            );
            Fleet local = AddBattleFleet(game, target, empire.InstanceID, "local", localStrength);
            if (arrivalTicks > 0)
                local.Movement = TestMovement.Create(transitTicks: arrivalTicks);
            local.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = target.InstanceID,
            };
            Fleet hostile = AddBattleFleet(game, target, rebels.InstanceID, "hostile", 500);
            hostile.Movement = TestMovement.Create(transitTicks: 10);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Fleet reserve = AddBattleFleet(game, reserveOrigin, empire.InstanceID, "reserve", 700);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);
            Assert.That(
                context.GetAttackArrivalTicks(reserve, target) < hostile.Movement.TicksRemaining(),
                Is.EqualTo(reserveDistance == 5)
            );

            Fleet[] defenders = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Where(proposal => proposal.TargetPlanet.InstanceID == target.InstanceID)
                .Select(proposal => proposal.Fleet)
                .ToArray();

            Assert.That(
                defenders,
                Is.EquivalentTo(needsRelief ? new[] { local, reserve } : new[] { local })
            );
        }

        [TestCase(false, 0)]
        [TestCase(true, 1)]
        public void Plan_InboundHostileFleet_DispatchesDefenseOnlyWhenObserved(
            bool observed,
            int expectedDefenders
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, sector, "target", empire.InstanceID);
            Planet reserve = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "reserve",
                empire.InstanceID,
                positionX: 5
            );
            AddBattleFleet(game, reserve, empire.InstanceID, "defender", 700);
            AddBattleFleet(game, target, rebels.InstanceID, "hostile", 500).Movement =
                TestMovement.Create(transitTicks: 10);
            if (observed)
                AITestSceneBuilder.RevealPlanet(game, empire, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(
                expectedDefenders,
                new AIFleetPlanner().Plan(context).OfType<AIFleetDefenseProposal>().Count()
            );
        }

        [TestCase(0, 80)]
        [TestCase(100, 80)]
        [TestCase(1000, 80)]
        [TestCase(1000, 1000)]
        public void Plan_WithInboundHostileFleet_DispatchesDefenseBeforeArrival(
            int mixedCombatStrength,
            int strandedDriveRating
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet targetPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "target",
                empire.InstanceID
            );
            Fleet hostileFleet = AddBattleFleet(
                game,
                targetPlanet,
                rebels.InstanceID,
                "hostile-fleet",
                combatStrength: 500
            );
            hostileFleet.Movement = TestMovement.Create(transitTicks: 10);
            AITestSceneBuilder.RevealPlanet(game, empire, targetPlanet);
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                empire.InstanceID,
                positionX: 5
            );
            Fleet reserveFleet = AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 700
            );
            Fleet mixed = null;
            if (mixedCombatStrength > 0)
            {
                Planet nearer = AITestSceneBuilder.AddPlanet(
                    game,
                    system,
                    "near",
                    empire.InstanceID,
                    positionX: 2
                );
                mixed = AddBattleFleet(
                    game,
                    nearer,
                    empire.InstanceID,
                    "mixed",
                    combatStrength: mixedCombatStrength
                );
                CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                    "stranded",
                    empire.InstanceID,
                    combatStrength: 900
                );
                stranded.Hyperdrives.Single().Rating = strandedDriveRating;
                stranded.Hyperdrives.Single().CurrentHealth = 0;
                game.AttachNode(stranded, mixed);
            }
            if (mixedCombatStrength >= 625)
            {
                game.Config.AI.FleetDeployment.DefenseAllocationUtility.TravelEfficiency.Weight = 1;
                game.Config.AI.FleetDeployment.DefenseAllocationUtility.ForceEfficiency.Weight = 0;
            }
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIFleetDefenseProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIFleetDefenseProposal>()
                .Single();

            Assert.AreSame(mixedCombatStrength >= 625 ? mixed : reserveFleet, proposal.Fleet);
            Assert.AreSame(targetPlanet, proposal.TargetPlanet);
            Assert.AreEqual(625, context.StrategicPlan.GetPlanetDefenseStrength(targetPlanet));
            proposal.Execute(context);
            Assert.That(
                proposal.Fleet.Movement?.TicksRemaining(),
                Is.LessThan(hostileFleet.Movement.TicksRemaining())
            );
        }

        [TestCase(false, 1500, true)]
        [TestCase(true, 1500, true)]
        [TestCase(false, 100, false)]
        [TestCase(true, 100, false)]
        public void CanPrepareFleetDeparture_WithStrandedHeadquartersDefense_RequiresEnoughLocalStrength(
            bool detached,
            int strandedStrength,
            bool shouldDispatch
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "split-guard");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "home",
                empire.InstanceID,
                positionX: 2
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet mobile = AddBattleFleet(game, headquarters, empire.InstanceID, "mobile", 1500);
            Fleet local = mobile;
            if (detached)
            {
                local = EntityFactory.CreateFleet("local", empire.InstanceID);
                game.AttachNode(local, headquarters);
            }
            CapitalShip stranded = AITestSceneBuilder.CreateCapitalShip(
                "guard",
                empire.InstanceID,
                strandedStrength
            );
            stranded.Hyperdrives.Single().CurrentHealth = 0;
            game.AttachNode(stranded, local);
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(
                1000,
                context.StrategicPlan.GetHeadquartersDefenseStrength(headquarters)
            );
            Assert.AreEqual(
                shouldDispatch,
                context.StrategicPlan.CanPrepareFleetDeparture(mobile, context)
            );
        }

        [Test]
        public void Plan_WithThreatenedOwnedPlanetAndNoSufficientFleet_DoesNotAddDefenseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 125;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet targetPlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "target",
                empire.InstanceID
            );
            AddBattleFleet(
                game,
                targetPlanet,
                rebels.InstanceID,
                "hostile-fleet",
                combatStrength: 1000
            );
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                empire.InstanceID
            );
            AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(
                proposals
                    .OfType<AIFleetDefenseProposal>()
                    .Any(proposal => proposal.TargetPlanet == targetPlanet)
            );
        }

        [Test]
        public void Plan_WithAttackFleetRequiredAtHeadquarters_AddsOrderCleanupProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet enemy = AITestSceneBuilder.AddPlanet(game, system, "enemy", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, enemy);
            Fleet fleet = AddBattleFleet(
                game,
                headquarters,
                empire.InstanceID,
                "attack-fleet",
                combatStrength: 1000
            );
            FleetOrder order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = enemy.InstanceID,
            };
            fleet.Order = order;
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AIClearFleetOrderProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AIClearFleetOrderProposal>()
                .Single();

            Assert.AreSame(order, fleet.Order);

            proposal.Execute(context);

            Assert.IsNull(fleet.Order);
        }

        [Test]
        public void Plan_WithUnderstrengthHeadquartersDefenseFleet_AddsTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Fleet defenseFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "defense-fleet",
                combatStrength: 100
            );
            defenseFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = headquarters.InstanceID,
            };
            Fleet sourceFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "source-fleet",
                combatStrength: 100
            );
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "reinforcement",
                    empire.InstanceID,
                    combatStrength: 500
                ),
                sourceFleet
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AITransferUnitProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .FirstOrDefault(candidate => candidate.TargetFleet == defenseFleet);

            Assert.IsNotNull(proposal);
            Assert.AreSame(sourceFleet, proposal.SourceContainer);
            Assert.AreEqual(headquarters.InstanceID, proposal.TargetPlanet.InstanceID);
        }

        [Test]
        public void Plan_WithProjectedHeadquartersDefenseStrengthMet_DoesNotAddTransferProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Fleet defenseFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "defense-fleet",
                combatStrength: 100
            );
            defenseFleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Defend,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = headquarters.InstanceID,
            };
            CapitalShip inboundShip = AITestSceneBuilder.CreateCapitalShip(
                "inbound-ship",
                empire.InstanceID,
                combatStrength: 900
            );
            inboundShip.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(inboundShip, defenseFleet);
            Fleet sourceFleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "source-fleet",
                combatStrength: 100
            );
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    "reinforcement",
                    empire.InstanceID,
                    combatStrength: 500
                ),
                sourceFleet
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.TargetFleet == defenseFleet)
                .ToList();

            Assert.IsEmpty(proposals);
        }

        [Test]
        public void Plan_WithEquivalentRegimentSources_UsesDeterministicOrder()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet lessSecure = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "less-secure",
                empire.InstanceID
            );
            Planet secure = AITestSceneBuilder.AddPlanet(game, system, "secure", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            lessSecure.SetPopularSupport(empire.InstanceID, 70);
            secure.SetPopularSupport(empire.InstanceID, 100);
            target.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Regiment lessSecureRegiment = AITestSceneBuilder.CreateRegiment(
                "less-secure-regiment",
                empire.InstanceID
            );
            Regiment secureRegiment = AITestSceneBuilder.CreateRegiment(
                "secure-regiment",
                empire.InstanceID
            );
            game.AttachNode(lessSecureRegiment, lessSecure);
            game.AttachNode(secureRegiment, secure);
            Fleet fleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "attack-fleet",
                combatStrength: 2000
            );
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 1;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AITransferUnitProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Single(candidate => candidate.Unit is Regiment);

            Assert.AreSame(lessSecure, proposal.SourceContainer);
            Assert.AreSame(lessSecureRegiment, proposal.Unit);
            Assert.AreSame(fleet, proposal.Destination);
        }

        /// <summary>
        /// Verifies that a suppressed low-support source keeps one regiment to retain control.
        /// </summary>
        [Test]
        public void Plan_WithSuppressedLowSupportRegimentSource_RetainsOneRegimentForControl()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 2;
            game.Config.AI.Garrison.SupportThreshold = 60;
            game.Config.AI.Garrison.GarrisonDivisor = 10;
            game.Config.SupportShift.OwnershipTransferThreshold = 60;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            Planet source = AITestSceneBuilder.AddPlanet(game, system, "source", empire.InstanceID);
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            source.SetPopularSupport(empire.InstanceID, 55);
            target.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("first-regiment", empire.InstanceID),
                source
            );
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("second-regiment", empire.InstanceID),
                source
            );
            Fleet fleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "attack-fleet",
                combatStrength: 2000
            );
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.RegimentCapacity = 2;
            ship.SectorSuppression = 2;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AITransferUnitProposal> proposals = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Where(proposal => proposal.Unit is Regiment && proposal.SourceContainer == source)
                .ToList();

            Assert.AreEqual(1, proposals.Count);
        }

        [Test]
        public void Plan_WithEquallySecureRegimentSources_PrefersNearestPlanet()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction rebels);
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "staging",
                empire.InstanceID
            );
            staging.PositionX = 0;
            Planet near = AITestSceneBuilder.AddPlanet(game, system, "near", empire.InstanceID);
            near.PositionX = 10;
            Planet far = AITestSceneBuilder.AddPlanet(game, system, "far", empire.InstanceID);
            far.PositionX = 100;
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            near.SetPopularSupport(empire.InstanceID, 100);
            far.SetPopularSupport(empire.InstanceID, 100);
            target.SetPopularSupport(empire.InstanceID, 100);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            Regiment nearRegiment = AITestSceneBuilder.CreateRegiment(
                "near-regiment",
                empire.InstanceID
            );
            game.AttachNode(nearRegiment, near);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("far-regiment", empire.InstanceID),
                far
            );
            Fleet fleet = AddBattleFleet(
                game,
                staging,
                empire.InstanceID,
                "attack-fleet",
                combatStrength: 2000
            );
            fleet.GetChildren<CapitalShip>().Single().RegimentCapacity = 1;
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Building,
                TargetPlanetId = target.InstanceID,
            };
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            AITransferUnitProposal proposal = new AIFleetPlanner()
                .Plan(context)
                .OfType<AITransferUnitProposal>()
                .Single(candidate => candidate.Unit is Regiment);

            Assert.AreSame(near, proposal.SourceContainer);
            Assert.AreSame(nearRegiment, proposal.Unit);
        }

        [Test]
        public void Plan_WithInboundHeadquartersDefense_DoesNotAddAnotherDefenseProposal()
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction empire, out Faction _);
            game.Config.AI.FleetDeployment.MinimumDefenseStrength = 1000;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet headquarters = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "headquarters",
                empire.InstanceID
            );
            headquarters.IsHeadquarters = true;
            empire.HQInstanceID = headquarters.InstanceID;
            Fleet inboundFleet = AddBattleFleet(
                game,
                headquarters,
                empire.InstanceID,
                "inbound-fleet",
                combatStrength: 1000
            );
            inboundFleet.Movement = TestMovement.Create(transitTicks: 10);
            Planet reservePlanet = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "reserve",
                empire.InstanceID
            );
            AddBattleFleet(
                game,
                reservePlanet,
                empire.InstanceID,
                "reserve-fleet",
                combatStrength: 1000
            );
            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            List<AIProposal> proposals = new AIFleetPlanner().Plan(context);

            Assert.IsFalse(proposals.OfType<AIFleetDefenseProposal>().Any());
        }

        /// <summary>
        /// Creates a completed capture with a ready fleet and another enemy target.
        /// </summary>
        /// <param name="fleet">Receives the fleet awaiting its next assignment.</param>
        /// <param name="captured">Receives the newly friendly planet.</param>
        /// <param name="target">Receives the next possible enemy target.</param>
        /// <param name="garrison">Receives the regiment stationed on the captured planet.</param>
        /// <returns>The current faction turn context.</returns>
        private static AITurnContext CreateCompletedCaptureContext(
            out Fleet fleet,
            out Planet captured,
            out Planet target,
            out Regiment garrison
        )
        {
            GameRoot game = AITestSceneBuilder.CreateGame(out Faction faction, out Faction enemy);
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 1;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultSuccessPercent = 0;
            game.Config.Combat.PlanetaryAssault.CaptureGarrisonCount = 1;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            captured = AITestSceneBuilder.AddPlanet(game, sector, "captured", faction.InstanceID);
            captured.SetPopularSupport(faction.InstanceID, 100);
            target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "next-target",
                enemy.InstanceID,
                positionX: 10000
            );
            target.SetPopularSupport(faction.InstanceID, 100);
            fleet = AddBattleFleet(
                game,
                captured,
                faction.InstanceID,
                "fleet",
                combatStrength: 1000
            );
            fleet.Order = new FleetOrder
            {
                OrderType = FleetOrderType.Attack,
                Status = FleetOrderStatus.Staging,
                TargetPlanetId = captured.InstanceID,
            };
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("carried", faction.InstanceID),
                fleet.GetChildren<CapitalShip>().Single()
            );
            garrison = AITestSceneBuilder.CreateRegiment("garrison", faction.InstanceID);
            game.AttachNode(garrison, captured);
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            return AITestSceneBuilder.CreateContext(game, faction);
        }

        /// <summary>
        /// Plans, scores, selects, and executes ordinary fleet assignments.
        /// </summary>
        /// <param name="context">The faction turn to execute.</param>
        private static void ExecuteFleetPlan(AITurnContext context)
        {
            context.AddProposals(new AIFleetPlanner().Plan(context));
            new AIScoringPhase().Execute(context);
            context.SetSelectedProposals(new AISelectionPhase().Select(context));
            new AIExecutionPhase().Execute(context);
        }

        /// <summary>
        /// Adds battle fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="fleetId">The fleet id.</param>
        /// <param name="combatStrength">The combat strength.</param>
        /// <returns>The result of add battle fleet.</returns>
        private static Fleet AddBattleFleet(
            GameRoot game,
            Planet planet,
            string ownerInstanceId,
            string fleetId,
            int combatStrength = 100
        )
        {
            Fleet fleet = EntityFactory.CreateFleet(fleetId, ownerInstanceId);
            fleet.RoleType = FleetRoleType.Battle;
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip(
                $"{fleetId}-ship",
                ownerInstanceId,
                combatStrength
            );
            fleet.AddChild(ship);
            ship.SetParent(fleet);
            game.AttachNode(fleet, planet);
            return fleet;
        }

        /// <summary>
        /// Adds shield.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        private static void AddShield(
            GameRoot game,
            Planet planet,
            string instanceId,
            string ownerInstanceId
        )
        {
            Building shield = AITestSceneBuilder.CreateBuildingTemplate(
                instanceId,
                BuildingType.Defense
            );
            shield.OwnerInstanceID = ownerInstanceId;
            shield.ShieldStrength = 10;
            game.AttachNode(shield, planet);
        }

        /// <summary>
        /// Adds donor fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        /// <param name="fleetId">The fleet id.</param>
        /// <param name="donor">The donor.</param>
        /// <returns>The result of add donor fleet.</returns>
        private static Fleet AddDonorFleet(
            GameRoot game,
            Planet planet,
            string ownerInstanceId,
            string fleetId,
            CapitalShip donor
        )
        {
            Fleet fleet = EntityFactory.CreateFleet(fleetId, ownerInstanceId);
            fleet.RoleType = FleetRoleType.Battle;
            game.AttachNode(fleet, planet);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip(
                    $"{fleetId}-anchor",
                    ownerInstanceId,
                    combatStrength: 1,
                    regimentCapacity: 0,
                    starfighterCapacity: 0
                ),
                fleet
            );
            game.AttachNode(donor, fleet);
            return fleet;
        }

        /// <summary>
        /// Adds colonization regiment.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="fleet">The fleet.</param>
        /// <param name="ownerInstanceId">The owner instance id.</param>
        private static void AddColonizationRegiment(
            GameRoot game,
            Fleet fleet,
            string ownerInstanceId
        )
        {
            Regiment regiment = AITestSceneBuilder.CreateRegiment(
                $"{fleet.InstanceID}-regiment-{fleet.GetAssignedRegimentCount()}",
                ownerInstanceId
            );
            game.AttachNode(regiment, fleet.GetChildren<CapitalShip>().First());
        }
    }
}
