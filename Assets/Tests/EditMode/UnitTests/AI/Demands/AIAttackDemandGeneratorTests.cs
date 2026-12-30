using NUnit.Framework;
using Rebellion.AI;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Tests.AI.Helpers;

namespace Rebellion.Tests.AI.Demands
{
    [TestFixture]
    [Category("RequiresMedia")]
    public sealed class AIAttackDemandGeneratorTests
    {
        [TestCase(19, 0, 1100)]
        [TestCase(20, 0, 1100)]
        [TestCase(21, 0, 100)]
        [TestCase(30, 10, 1100)]
        [TestCase(31, 10, 100)]
        public void Generate_KnownInboundShip_CountsOnlyArrivalsByAttacker(
            int inboundTicks,
            int intelAge,
            int expectedStrength
        )
        {
            AITurnContext context = CreateArrivalContext(
                inboundTicks,
                intelAge,
                true,
                true,
                out Fleet attacker,
                out Planet target,
                out CapitalShip inbound
            );

            Assert.AreEqual(
                expectedStrength,
                context.GetAttackDemand(target, attacker).CombatStrength
            );
        }

        [Test]
        public void Generate_UnobservedReinforcement_DoesNotReadLiveEnemyState()
        {
            AITurnContext context = CreateArrivalContext(
                10,
                0,
                false,
                true,
                out Fleet attacker,
                out Planet target,
                out _
            );

            Assert.AreEqual(100, context.GetAttackDemand(target, attacker).CombatStrength);
        }

        [TestCase(20, 1100)]
        [TestCase(21, 100)]
        public void Generate_InboundEnemyFleet_UsesFleetArrivalTime(
            int fleetTicks,
            int expectedStrength
        )
        {
            AITurnContext context = CreateArrivalContext(
                10,
                0,
                true,
                true,
                out Fleet attacker,
                out Planet target,
                out CapitalShip inbound
            );
            Fleet arrivingFleet = EntityFactory.CreateFleet(
                "arriving-fleet",
                inbound.OwnerInstanceID
            );
            arrivingFleet.Movement = TestMovement.Create(transitTicks: fleetTicks);
            context.Game.AttachNode(arrivingFleet, target);
            context.Game.MoveNode(inbound, arrivingFleet);
            inbound.Movement = null;
            AITestSceneBuilder.RevealPlanet(context.Game, context.Faction, target);
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            Assert.AreEqual(
                expectedStrength,
                context.GetAttackDemand(target, attacker).CombatStrength
            );
        }

        [Test]
        public void Generate_CarriedFightersArriveWithCarrier_IncludesTheirCapabilities()
        {
            AITurnContext context = CreateArrivalContext(
                10,
                0,
                true,
                true,
                out Fleet attacker,
                out Planet target,
                out CapitalShip inbound
            );
            Starfighter fighter = AITestSceneBuilder.CreateStarfighter(
                "carried",
                inbound.OwnerInstanceID
            );
            context.Game.AttachNode(fighter, inbound);
            AITestSceneBuilder.RevealPlanet(context.Game, context.Faction, target);
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            Assert.AreEqual(1, context.GetAttackDemand(target, attacker).StarfighterCount);
            Assert.Greater(
                context.GetAttackDemand(target, attacker).StarfighterFirepower,
                context.GetAttackDemand(target).StarfighterFirepower
            );
        }

        [Test]
        public void Generate_DifferentAttackerArrivalTimes_KeepsRequirementsSeparate()
        {
            AITurnContext context = CreateArrivalContext(
                15,
                0,
                true,
                true,
                out Fleet slow,
                out Planet target,
                out _
            );
            Fleet fast = EntityFactory.CreateFleet("fast", context.Faction.InstanceID);
            fast.RoleType = FleetRoleType.Battle;
            fast.Movement = TestMovement.Create(transitTicks: 5);
            context.Game.AttachNode(fast, target);
            context.Game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("fast-ship", context.Faction.InstanceID, 1000),
                fast
            );
            context = AITestSceneBuilder.CreateContext(context.Game, context.Faction);

            Assert.AreEqual(100, context.GetAttackDemand(target, fast).CombatStrength);
            Assert.AreEqual(1100, context.GetAttackDemand(target, slow).CombatStrength);
        }

        [Test]
        public void Generate_UnfinishedReinforcement_DoesNotAssumeManufacturingCompletion()
        {
            AITurnContext context = CreateArrivalContext(
                10,
                0,
                true,
                false,
                out Fleet attacker,
                out Planet target,
                out _
            );

            Assert.AreEqual(100, context.GetAttackDemand(target, attacker).CombatStrength);
        }

        [Test]
        public void Generate_ProjectedArrival_DoesNotChangeObservedOrLiveMovement()
        {
            AITurnContext context = CreateArrivalContext(
                20,
                0,
                true,
                true,
                out Fleet attacker,
                out Planet target,
                out CapitalShip inbound
            );
            Planet known = context.Assessment.GetKnownPlanet(target.InstanceID);
            CapitalShip observed = known.GetChildren<Fleet>()[0].GetChildren<CapitalShip>()[1];

            Assert.AreEqual(20, inbound.Movement.TicksRemaining());
            Assert.AreEqual(20, observed.Movement.TicksRemaining());
        }

        [Test]
        public void BuildDemands_WithoutOrbitalDefenders_UsesMinimumCombatStrength()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1400;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(1400, context.GetAttackDemand(target).CombatStrength);
        }

        [Test]
        public void BuildDemands_WithStaleIntelligence_IncreasesCombatStrength()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1000;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 100;
            game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks = 20;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Fleet defender = EntityFactory.CreateFleet("defender", rebels.InstanceID);
            game.AttachNode(defender, target);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("defending-ship", rebels.InstanceID, 1000),
                defender
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick =
                game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks * 3;

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.Greater(context.GetAttackDemand(target).CombatStrength, 1000);
        }

        [Test]
        public void BuildDemands_WithExtremelyStaleIntelligence_CapsCombatStrength()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1000;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 100;
            game.Config.AI.FleetDeployment.StaleIntelMaximumAttackStrengthPercent = 250;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Fleet defender = EntityFactory.CreateFleet("defender", rebels.InstanceID);
            game.AttachNode(defender, target);
            game.AttachNode(
                AITestSceneBuilder.CreateCapitalShip("defending-ship", rebels.InstanceID, 1000),
                defender
            );
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            game.CurrentTick = 10000;

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(2500, context.GetAttackDemand(target).CombatStrength);
        }

        [Test]
        public void BuildDemands_WithHostileFleetElsewhereInSystem_UsesTargetDefense()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 150;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Planet defended = AITestSceneBuilder.AddPlanet(
                game,
                system,
                "defended",
                rebels.InstanceID
            );
            Fleet fleet = EntityFactory.CreateFleet("fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip(
                "ship",
                rebels.InstanceID,
                combatStrength: 1000
            );
            game.AttachNode(fleet, defended);
            game.AttachNode(ship, fleet);
            AITestSceneBuilder.RevealPlanet(game, empire, target);
            AITestSceneBuilder.RevealPlanet(game, empire, defended);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(100, context.GetAttackDemand(target).CombatStrength);
        }

        [Test]
        public void BuildDemands_WithHostileFleetAtTarget_UsesLocalDefense()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 100;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 150;
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Fleet fleet = EntityFactory.CreateFleet("fleet", rebels.InstanceID);
            CapitalShip ship = AITestSceneBuilder.CreateCapitalShip(
                "ship",
                rebels.InstanceID,
                combatStrength: 1000
            );
            game.AttachNode(fleet, target);
            game.AttachNode(ship, fleet);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(1500, context.GetAttackDemand(target).CombatStrength);
        }

        [Test]
        public void BuildDemands_WithPlanetaryStarfighter_UsesAssaultCompositionTargets()
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out Faction empire,
                out Faction rebels
            );
            PlanetSector system = AITestSceneBuilder.AddSector(game, "system");
            Planet target = AITestSceneBuilder.AddPlanet(game, system, "target", rebels.InstanceID);
            Starfighter fighter = AITestSceneBuilder.CreateStarfighter(
                "fighter",
                rebels.InstanceID
            );
            game.AttachNode(fighter, target);
            AITestSceneBuilder.RevealPlanet(game, empire, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, empire);

            Assert.AreEqual(0, context.GetAttackDemand(target).CapitalShipFirepower);
            Assert.AreEqual(180, context.GetAttackDemand(target).StarfighterFirepower);
            Assert.AreEqual(1, context.GetAttackDemand(target).StarfighterCount);
        }

        [TestCase(20, false)]
        [TestCase(21, true)]
        public void Generate_AdmiralJoiningSingleInterdictorFleet_ChecksArrivalBeforeLaunch(
            int officerTicks,
            bool canLaunch
        )
        {
            GameRoot game = CreateAttackGame(
                170,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip defender
            );
            game.Config.Combat.SpaceCombat.AdmiralLeadershipDivisor = 10;
            defender.HasGravityWell = true;
            Officer admiral = EntityFactory.CreateOfficer("admiral", defender.OwnerInstanceID);
            admiral.CurrentRank = OfficerRank.Admiral;
            admiral.SetBaseRating(SkillRating.Leadership, 50);
            admiral.Movement = TestMovement.Create(transitTicks: officerTicks);
            game.AttachNode(admiral, defender);
            AITestSceneBuilder.RevealPlanet(game, faction, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(
                canLaunch,
                context.CanLaunchAttack(
                    attacker,
                    context.Assessment.GetKnownPlanet(target.InstanceID)
                )
            );
        }

        [Test]
        public void Generate_StrongerPlanetaryCommander_ExcludesShipboardBonusFromLaunchCheck()
        {
            GameRoot game = CreateAttackGame(
                103,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip defender
            );
            game.Config.Combat.SpaceCombat.CommanderCombatDivisor = 10;
            defender.HasGravityWell = true;
            game.AttachNode(
                AITestSceneBuilder.CreateStarfighter("fighter", defender.OwnerInstanceID),
                defender
            );
            Officer aboard = EntityFactory.CreateOfficer("aboard", defender.OwnerInstanceID);
            aboard.CurrentRank = OfficerRank.Commander;
            aboard.SetBaseRating(SkillRating.Combat, 50);
            game.AttachNode(aboard, defender);
            Officer local = EntityFactory.CreateOfficer("local", defender.OwnerInstanceID);
            local.CurrentRank = OfficerRank.Commander;
            local.SetBaseRating(SkillRating.Combat, 80);
            game.AttachNode(local, target);
            AITestSceneBuilder.RevealPlanet(game, faction, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.IsTrue(
                context.CanLaunchAttack(
                    attacker,
                    context.Assessment.GetKnownPlanet(target.InstanceID)
                )
            );
        }

        [TestCase(20, false)]
        [TestCase(21, true)]
        public void Generate_NewerOfficerReport_UsesOfficerObservationTimeForLaunch(
            int officerTicks,
            bool canLaunch
        )
        {
            GameRoot game = CreateAttackGame(
                170,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip defender
            );
            game.Config.Combat.SpaceCombat.AdmiralLeadershipDivisor = 10;
            game.Config.AI.FleetDeployment.LocalAttackMinimumStrengthPercent = 65;
            game.Config.AI.FleetDeployment.LocalAttackMaximumIntelAgeTicks = 100;
            game.CurrentTick = 10;
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            game.CurrentTick = 20;
            Officer admiral = EntityFactory.CreateOfficer("admiral", defender.OwnerInstanceID);
            admiral.CurrentRank = OfficerRank.Admiral;
            admiral.SetBaseRating(SkillRating.Leadership, 50);
            admiral.Movement = TestMovement.Create(transitTicks: officerTicks);
            game.AttachNode(admiral, defender);
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                faction,
                target,
                target.GetParentOfType<PlanetSector>(),
                game.CurrentTick,
                PlanetIntelligenceCategory.Officers
            );

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(
                canLaunch,
                context.CanLaunchAttack(
                    attacker,
                    context.Assessment.GetKnownPlanet(target.InstanceID)
                )
            );
        }

        [TestCase(20, 100)]
        [TestCase(21, 0)]
        public void Generate_NewerFleetReport_UsesFleetObservationTime(
            int fleetTicks,
            int expectedStrength
        )
        {
            GameRoot game = CreateAttackGame(
                170,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip defender
            );
            game.CurrentTick = 10;
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            game.CurrentTick = 20;
            defender.GetParentOfType<Fleet>().Movement = TestMovement.Create(
                transitTicks: fleetTicks
            );
            new FogOfWarRecorder().RecordIntelligenceSnapshot(
                faction,
                target,
                target.GetParentOfType<PlanetSector>(),
                game.CurrentTick,
                PlanetIntelligenceCategory.Fleets
            );

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(
                expectedStrength,
                context.GetAttackDemand(target, attacker).OrbitalStrength
            );
        }

        [TestCase(false, 19, false)]
        [TestCase(false, 20, false)]
        [TestCase(false, 21, true)]
        [TestCase(true, 19, false)]
        [TestCase(true, 20, false)]
        [TestCase(true, 21, true)]
        public void Generate_LocalAttackWithIncomingInterdictor_ChecksWithdrawalAtArrival(
            bool travelsWithFleet,
            int transitTicks,
            bool canLaunch
        )
        {
            GameRoot game = CreateAttackGame(
                750,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip interdictor
            );
            var deployment = game.Config.AI.FleetDeployment;
            deployment.MinimumAttackStrength = 1400;
            deployment.LocalAttackMinimumStrengthPercent = 50;
            deployment.LocalAttackMaximumIntelAgeTicks = 120;
            interdictor.HasGravityWell = true;
            IMovable traveler = travelsWithFleet
                ? interdictor.GetParentOfType<Fleet>()
                : interdictor;
            traveler.Movement = TestMovement.Create(transitTicks: transitTicks);
            AITestSceneBuilder.RevealPlanet(game, faction, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(
                canLaunch,
                context.CanLaunchAttack(
                    attacker,
                    context.Assessment.GetKnownPlanet(target.InstanceID)
                )
            );
        }

        [TestCase(30, false)]
        [TestCase(31, true)]
        public void Generate_SupportBombardmentWithObservedInterdictor_AccountsForIntelAge(
            int transitTicks,
            bool expectedOpportunity
        )
        {
            GameRoot game = CreateAttackGame(
                750,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip interdictor
            );
            var deployment = game.Config.AI.FleetDeployment;
            deployment.LocalAttackMinimumStrengthPercent = 100;
            deployment.SupportOpportunityMinimumAttackStrengthPercent = 50;
            deployment.SupportOpportunityMaximumIntelAgeTicks = 60;
            deployment.SupportOpportunityMaximumTravelTicks = 50;
            target.SetPopularSupport(faction.InstanceID, 90);
            target.SetPopularSupport(target.OwnerInstanceID, 10);
            game.AttachNode(
                AITestSceneBuilder.CreateRegiment("garrison", target.OwnerInstanceID),
                target
            );
            interdictor.HasGravityWell = true;
            interdictor.Movement = TestMovement.Create(transitTicks: transitTicks);
            game.CurrentTick = 10;
            AITestSceneBuilder.RevealPlanet(game, faction, target);
            game.CurrentTick = 20;

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(
                expectedOpportunity,
                context.GetAttackDemand(target, attacker).IsSupportOpportunity
            );
        }

        [TestCase(ManufacturingStatus.Building, 100)]
        [TestCase(ManufacturingStatus.Complete, 0)]
        public void Generate_InactiveInterdictor_AllowsLocalAttack(
            ManufacturingStatus status,
            int hull
        )
        {
            GameRoot game = CreateAttackGame(
                750,
                out Faction faction,
                out Fleet attacker,
                out Planet target,
                out CapitalShip interdictor
            );
            var deployment = game.Config.AI.FleetDeployment;
            deployment.MinimumAttackStrength = 1400;
            deployment.LocalAttackMinimumStrengthPercent = 50;
            deployment.LocalAttackMaximumIntelAgeTicks = 120;
            interdictor.HasGravityWell = true;
            interdictor.ManufacturingStatus = status;
            interdictor.CurrentHullStrength = hull;
            AITestSceneBuilder.RevealPlanet(game, faction, target);

            AITurnContext context = AITestSceneBuilder.CreateContext(game, faction);

            Assert.AreEqual(700, context.GetAttackDemand(target, attacker).CombatStrength);
        }

        /// <summary>
        /// Creates two opposing fleets twenty turns apart before any intelligence is recorded.
        /// </summary>
        /// <param name="attackingStrength">The attacking ship's combat strength.</param>
        /// <param name="faction">The attacking faction.</param>
        /// <param name="attacker">The attacking fleet with six regiments.</param>
        /// <param name="target">The enemy planet.</param>
        /// <param name="ship">The defending ship in orbit.</param>
        /// <returns>The game ready for the test's observations.</returns>
        private static GameRoot CreateAttackGame(
            int attackingStrength,
            out Faction faction,
            out Fleet attacker,
            out Planet target,
            out CapitalShip ship
        )
        {
            GameRoot game = AITestSceneBuilder.CreateFleetPlanningGame(
                out faction,
                out Faction enemy
            );
            game.Config.AI.FleetDeployment.MinimumAttackStrength = 1;
            game.Config.AI.FleetDeployment.AttackStrengthPercentOfStrongestHostileFleet = 100;
            game.Config.AI.FleetDeployment.AssaultFleetCompositionReservePercent = 100;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultRegimentCount = 0;
            game.Config.AI.FleetDeployment.MinimumPlanetaryAssaultSuccessPercent = 0;
            game.Config.AI.MissionPlanning.HostileMissionMaximumIntelAgeTicks = 1000;
            game.Config.Movement.MinTransitTicks = 20;
            game.Config.Movement.SameSectorMinTransitTicks = 20;
            PlanetSector sector = AITestSceneBuilder.AddSector(game, "sector");
            Planet staging = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "staging",
                faction.InstanceID
            );
            target = AITestSceneBuilder.AddPlanet(
                game,
                sector,
                "target",
                enemy.InstanceID,
                positionX: 1
            );
            attacker = EntityFactory.CreateFleet("attacker", faction.InstanceID);
            attacker.RoleType = FleetRoleType.Battle;
            CapitalShip attackingShip = AITestSceneBuilder.CreateCapitalShip(
                "attacking-ship",
                faction.InstanceID,
                attackingStrength,
                regimentCapacity: 6
            );
            game.AttachNode(attacker, staging);
            game.AttachNode(attackingShip, attacker);
            for (int i = 0; i < 6; i++)
                game.AttachNode(
                    AITestSceneBuilder.CreateRegiment("troop-" + i, faction.InstanceID),
                    attackingShip
                );
            Fleet defender = EntityFactory.CreateFleet("defender", enemy.InstanceID);
            game.AttachNode(defender, target);
            ship = AITestSceneBuilder.CreateCapitalShip("ready", enemy.InstanceID, 100);
            game.AttachNode(ship, defender);
            return game;
        }

        /// <summary>
        /// Creates a known defender with one ready ship and one incoming reinforcement.
        /// </summary>
        /// <param name="inboundTicks">The observed reinforcement travel time.</param>
        /// <param name="intelAge">Ticks elapsed since observation.</param>
        /// <param name="observeInbound">Whether the reinforcement is included in intelligence.</param>
        /// <param name="completed">Whether the reinforcement has completed manufacturing.</param>
        /// <param name="attacker">The ready attacking fleet, twenty travel ticks away.</param>
        /// <param name="target">The hostile target.</param>
        /// <param name="inbound">The incoming capital ship.</param>
        /// <returns>The assessed turn context.</returns>
        private static AITurnContext CreateArrivalContext(
            int inboundTicks,
            int intelAge,
            bool observeInbound,
            bool completed,
            out Fleet attacker,
            out Planet target,
            out CapitalShip inbound
        )
        {
            GameRoot game = CreateAttackGame(
                1000,
                out Faction faction,
                out attacker,
                out target,
                out CapitalShip ship
            );
            Fleet defender = ship.GetParentOfType<Fleet>();
            if (!observeInbound)
                AITestSceneBuilder.RevealPlanet(game, faction, target);
            inbound = AITestSceneBuilder.CreateCapitalShip(
                "inbound",
                defender.OwnerInstanceID,
                1000
            );
            inbound.ManufacturingStatus = completed
                ? ManufacturingStatus.Delivering
                : ManufacturingStatus.Building;
            inbound.Movement = TestMovement.Create(transitTicks: inboundTicks);
            game.AttachNode(inbound, defender);
            if (observeInbound)
                AITestSceneBuilder.RevealPlanet(game, faction, target);
            game.CurrentTick = intelAge;
            return AITestSceneBuilder.CreateContext(game, faction);
        }
    }
}
