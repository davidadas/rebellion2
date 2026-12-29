using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rebellion.AI.Tactical;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Tactical;
using Rebellion.UI.SceneUI.TacticalCombat;
using Rebellion.Util.Random;
using SystemRandomProvider = global::Rebellion.Util.Random.SystemRandomProvider;
using Vector3 = global::System.Numerics.Vector3;

namespace Rebellion.Tests.Gameplay
{
    /// <summary>
    /// Tests strategy-level space combat detection, application, and reporting.
    /// </summary>
    [TestFixture]
    public partial class SpaceCombatCommandsTests : CombatTestBase
    {
        [TestCase(null, false)]
        [TestCase("alliance", false)]
        [TestCase("alliance", true)]
        public void Raid_ArrivalAtDefendedPlanet_StartsBattleAndVictorsReturn(
            string targetOwner,
            bool planetaryDefenders
        )
        {
            var (game, home, target, raider, _, combat) = CreateRaidEncounter(
                targetOwner,
                planetaryDefenders
            );
            Assert.IsTrue(combat.TryBeginFleetCombat(new HashSet<string>(), out var decision));
            Assert.AreEqual("empire", decision.AttackerOwnerInstanceID);
            Assert.AreEqual("alliance", decision.DefenderOwnerInstanceID);
            SpaceCombatResult result = GetCombatResult(combat.Resolve(decision, true));

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Active, result.AttackerOutcome);
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Attacker, result.Winner);
            Assert.IsNull(result.AttackerRetreatPlanetInstanceID);
            Assert.Greater(raider.CurrentSquadronSize, 0);
            Assert.AreSame(home, raider.GetParent());
            Assert.IsNotNull(raider.Movement);
            Assert.AreEqual(home.InstanceID, raider.RaidOriginPlanetInstanceID);
            Assert.AreEqual(targetOwner, target.OwnerInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Raid_Withdrawal_PrefersHomeAndClearsStateAfterFallback(bool homeCaptured)
        {
            var (game, home, target, raider, movement, combat) = CreateRaidEncounter("alliance");
            Starfighter wingmate = new()
            {
                InstanceID = "wingmate",
                OwnerInstanceID = "empire",
                Hyperdrive = 20,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                RaidOriginPlanetInstanceID = home.InstanceID,
            };
            game.AttachNode(wingmate, target);
            Planet nearby = new()
            {
                InstanceID = "nearby",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 1,
            };
            game.AttachNode(nearby, target.GetParent());
            if (homeCaptured)
                home.OwnerInstanceID = "alliance";
            game.SetFactionController("empire", "PLAYER1", PlayerControllerType.Human);
            new SpaceCombatTickProcessor(combat).ProcessTick(game).ToList();
            Assert.IsTrue(combat.HasPendingDecision);
            Assert.IsNotNull(combat.ResolvePendingRetreat("empire"));
            Planet expected = homeCaptured ? nearby : home;
            Assert.AreSame(expected, raider.GetParent());
            Assert.AreEqual(expected.InstanceID, raider.RaidOriginPlanetInstanceID);
            Assert.IsNotNull(raider.Movement);
            Assert.AreSame(expected, wingmate.GetParent());
            Assert.AreEqual(raider.Movement.TransitTicks, wingmate.Movement.TransitTicks);
            Assert.AreEqual(raider.Movement.MovementGroupID, wingmate.Movement.MovementGroupID);
            raider.Movement.Advance(raider.Movement.TransitTicks, expected.GetPosition());
            wingmate.Movement.Advance(wingmate.Movement.TransitTicks, expected.GetPosition());
            movement.UpdateMovements(new IMovable[] { raider, wingmate }, new List<GameResult>());
            Assert.IsNull(raider.Movement);
            Assert.IsNull(raider.RaidOriginPlanetInstanceID);
            Assert.IsNull(wingmate.RaidOriginPlanetInstanceID);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Raid_TacticalWithdrawal_IgnoresCarrierRecoveryAndReturnsHome(
            bool carrierDeparts
        )
        {
            var (game, home, target, raider, _, _) = CreateRaidEncounter("alliance");
            Fleet fleet = CreateFleet(game, "friendly-carrier", "empire", target, 1, 100, 1);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>()[0];
            carrier.StarfighterCapacity = 2;
            Starfighter fighter = new()
            {
                InstanceID = "ordinary-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
            };
            game.AttachNode(fighter, carrier);
            HashSet<ISceneNode> departures = new() { raider, fighter };
            if (carrierDeparts)
                departures.Add(carrier);
            SpaceCombatWithdrawalPlan plan = new SpaceCombatWithdrawalPlanner(
                new MovementQueries(game)
            ).CreateTacticalPlan(
                new[] { fleet },
                target,
                "empire",
                departures,
                new[]
                {
                    new FighterRecoveryResult { Fighter = raider, Carrier = carrier },
                    new FighterRecoveryResult { Fighter = fighter, Carrier = carrier },
                }
            );
            Assert.AreSame(home, plan.FighterDestinations[raider]);
            Assert.IsFalse(plan.FighterRecoveryAssignments.ContainsKey(raider));
            Assert.AreEqual(carrierDeparts, plan.Contains(fighter));
            if (carrierDeparts)
                Assert.AreSame(carrier, plan.FighterRecoveryAssignments[fighter]);
        }

        [Test]
        public void Raid_TacticalVictory_ReturnsSurvivingSquadronHome()
        {
            var (game, home, _, raider, _, _) = CreateRaidEncounter("alliance");
            game.SetConfig(TacticalTestData.ConfigureCampaignRules(game.Config));
            game.Summary.PlayerFactionID = "empire";
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            SpaceCombatCommands combat = CreateTacticalCommands(game);
            new SpaceCombatTickProcessor(combat).ProcessTick(game).ToList();
            TacticalCombatSession battle = combat.BeginTacticalCombat();
            foreach (
                CombatUnit target in battle.Units.Where(unit => unit.Side != battle.PlayerSide)
            )
            {
                target.Destroy();
                target.Status = CombatUnitStatus.Destroyed;
            }
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            SpaceCombatResult result = GetCombatResult(combat.CompleteTacticalCombat(battle));
            Assert.IsTrue(result.IsTacticalCombat);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Active, result.AttackerOutcome);
            Assert.AreSame(home, raider.GetParent());
            Assert.IsNotNull(raider.Movement);
            Assert.AreEqual(home.InstanceID, raider.RaidOriginPlanetInstanceID);
        }

        /// <summary>
        /// Creates a raid encounter with orbital or planetary defenders.
        /// </summary>
        /// <param name="targetOwner">The target planet's owner ID.</param>
        /// <param name="planetaryDefenders">Whether to use planetary fighters as defenders.</param>
        /// <returns>The game, planets, raider, movement commands, and combat commands.</returns>
        private (
            GameRoot Game,
            Planet Home,
            Planet Target,
            Starfighter Raider,
            MovementCommands Movement,
            SpaceCombatCommands Combat
        ) CreateRaidEncounter(string targetOwner, bool planetaryDefenders = false)
        {
            GameRoot game = CreateGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0;
            (Planet target, PlanetSector sector) = CreatePlanet(game, "raid-target", targetOwner);
            Planet home = new()
            {
                InstanceID = "raid-home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
            };
            game.AttachNode(home, sector);
            Starfighter raider = new()
            {
                InstanceID = "raider",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 80,
                SublightSpeed = 100,
                Agility = 100,
                LaserCannon = 10000,
                LaserRange = 10000,
                Torpedoes = 100,
                TorpedoRange = 10000,
            };
            game.AttachNode(raider, home);
            if (planetaryDefenders)
                game.AttachNode(
                    new Starfighter
                    {
                        InstanceID = "defender",
                        OwnerInstanceID = "alliance",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                        MaxSquadronSize = 1,
                        CurrentSquadronSize = 1,
                    },
                    target
                );
            else
                CreateFleet(game, "defenders", "alliance", target, 1, 1, 0, shieldRechargeRate: 0);
            MovementQueries queries = new(game);
            MovementCommands movement = new(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                queries
            );
            Assert.IsTrue(movement.TryRequestMove(new ISceneNode[] { raider }, target, "empire"));
            raider.Movement.Advance(raider.Movement.TransitTicks, target.GetPosition());
            movement.UpdateMovements(new IMovable[] { raider }, new List<GameResult>());
            Assert.AreSame(target, raider.GetParent());
            Assert.IsNull(raider.Movement);
            return (game, home, target, raider, movement, MakeSpaceCombat(game));
        }

        [Test]
        public void Resolve_TwoFactionFleets_RunsSpaceCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 10);
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>()[0];
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>()[0];
            empireShip.DisplayName = "Empire Ship";
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out List<GameResult> results);

            bool combatOccurred =
                HasDamageFor(results, empireShip) || HasDamageFor(results, allianceShip);
            SpaceCombatResult combatResult = GetCombatResult(results);
            Assert.IsTrue(combatOccurred, "Combat should occur between hostile factions");
            Assert.IsNotEmpty(combatResult.ShipDamage);
            foreach (ShipDamageResult damage in combatResult.ShipDamage)
            {
                int totalDamage = combatResult
                    .Events.OfType<GameObjectDamagedResult>()
                    .Where(result => result.GameObject == damage.Ship)
                    .Sum(result => result.DamageValue);
                Assert.AreEqual(damage.HullBefore - damage.HullAfter, totalDamage);
                if (damage.HullAfter > 0)
                {
                    Assert.Greater(damage.Ship.NextRepairTick, game.CurrentTick);
                    foreach (
                        var change in damage.ComponentDamage ?? Array.Empty<ComponentDamageResult>()
                    )
                    {
                        ShipComponent part = damage
                            .Ship.GetInstalledComponents()
                            .Single(component => component.ComponentID == change.ComponentID);
                        Assert.AreEqual(change.CurrentHealth, part.CurrentHealth ?? part.Health);
                    }
                }
            }
            CombatUnitSnapshot empireShipSnapshot = combatResult.AttackingUnits.Single(unit =>
                unit.Unit.GetInstanceID() == empireShip.GetInstanceID()
            );
            Assert.AreNotSame(empireShip, empireShipSnapshot.Unit);
            empireShip.DisplayName = "Renamed Ship";
            Assert.AreEqual("Empire Ship", empireShipSnapshot.Unit.GetDisplayName());
            Assert.IsFalse(results.OfType<GameObjectDamagedResult>().Any());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GetCommandModifiers_ZeroLeadership_DistinguishesSelectedAdmiralFromNoAdmiral(
            bool hasAdmiral
        )
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet { InstanceID = "planet", OwnerInstanceID = "empire" };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet fleet = CreateFleet(game, "fleet", "empire", planet, 1, 100, 10);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            if (hasAdmiral)
            {
                Officer admiral = new Officer
                {
                    InstanceID = "admiral",
                    OwnerInstanceID = "empire",
                    CurrentRank = OfficerRank.Admiral,
                };
                admiral.SetBaseRating(SkillRating.Leadership, 0);
                game.AttachNode(admiral, ship);
            }

            SpaceCombatCommandModifiers modifiers = SpaceCombatCommands.GetCommandModifiers(
                new[] { fleet },
                planet,
                "empire"
            );

            Assert.AreEqual(0, modifiers.AdmiralLeadership);
            Assert.AreSame(hasAdmiral ? ship : null, modifiers.AdmiralShip);
        }

        [TestCase(OfficerRank.Admiral, SkillRating.Leadership)]
        [TestCase(OfficerRank.Commander, SkillRating.Combat)]
        public void GetCommandModifiers_OfficerOnDestroyedCarrier_SelectsOfficerOnSurvivingShip(
            OfficerRank rank,
            SkillRating rating
        )
        {
            (GameRoot game, _, CapitalShip carrier) = CreateTacticalEncounter();
            Fleet fleet = carrier.GetParentOfType<Fleet>();
            CapitalShip survivor = (CapitalShip)carrier.CreateCopy();
            survivor.InstanceID = "surviving-command-ship";
            game.AttachNode(survivor, fleet);
            Officer wreckOfficer = new()
            {
                OwnerInstanceID = fleet.OwnerInstanceID,
                CurrentRank = rank,
            };
            wreckOfficer.SetBaseRating(rating, 80);
            game.AttachNode(wreckOfficer, carrier);
            Officer survivorOfficer = new()
            {
                OwnerInstanceID = fleet.OwnerInstanceID,
                CurrentRank = rank,
            };
            survivorOfficer.SetBaseRating(rating, 40);
            game.AttachNode(survivorOfficer, survivor);
            carrier.CurrentHullStrength = 0;

            SpaceCombatCommandModifiers modifiers = SpaceCombatCommands.GetCommandModifiers(
                new[] { fleet },
                fleet.GetParentOfType<Planet>(),
                fleet.OwnerInstanceID
            );

            Assert.AreSame(
                survivor,
                rank == OfficerRank.Admiral ? modifiers.AdmiralShip : modifiers.CommanderShip
            );
        }

        [Test]
        public void GetCommandModifiers_SelectedCommanderOnPlanet_DoesNotUseLowerRatedShipCommander()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet firstFleet = CreateFleet(game, "first", "empire", planet, 1, 100, 10);
            Fleet secondFleet = CreateFleet(game, "second", "empire", planet, 1, 100, 10);
            Officer firstAdmiral = new Officer
            {
                InstanceID = "first-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            firstAdmiral.SetBaseRating(SkillRating.Leadership, 40);
            Officer secondAdmiral = new Officer
            {
                InstanceID = "second-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            secondAdmiral.SetBaseRating(SkillRating.Leadership, 80);
            Officer fleetCommander = new Officer
            {
                InstanceID = "fleet-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            fleetCommander.SetBaseRating(SkillRating.Combat, 60);
            Officer systemCommander = new Officer
            {
                InstanceID = "system-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            systemCommander.SetBaseRating(SkillRating.Combat, 70);
            game.AttachNode(firstAdmiral, firstFleet.GetChildren<CapitalShip>().Single());
            game.AttachNode(fleetCommander, firstFleet.GetChildren<CapitalShip>().Single());
            game.AttachNode(secondAdmiral, secondFleet.GetChildren<CapitalShip>().Single());
            game.AttachNode(systemCommander, planet);

            SpaceCombatCommandModifiers modifiers = SpaceCombatCommands.GetCommandModifiers(
                new[] { firstFleet, secondFleet },
                planet,
                "empire"
            );

            Assert.AreEqual(80, modifiers.AdmiralLeadership);
            Assert.AreEqual(0, modifiers.CommanderCombat);
            Assert.AreSame(secondFleet.GetChildren<CapitalShip>().Single(), modifiers.AdmiralShip);
            Assert.IsNull(modifiers.CommanderShip);
        }

        [Test]
        public void GetCommandModifiers_UnavailableAndNonparticipatingOfficers_IgnoresThem()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet participating = CreateFleet(game, "participating", "empire", planet, 1, 100, 10);
            Fleet excluded = CreateFleet(game, "excluded", "empire", planet, 1, 100, 10);
            Officer activeAdmiral = new Officer
            {
                InstanceID = "active-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            activeAdmiral.SetBaseRating(SkillRating.Leadership, 30);
            Officer killedAdmiral = new Officer
            {
                InstanceID = "killed-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
                IsKilled = true,
            };
            killedAdmiral.SetBaseRating(SkillRating.Leadership, 100);
            Officer excludedAdmiral = new Officer
            {
                InstanceID = "excluded-admiral",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Admiral,
            };
            excludedAdmiral.SetBaseRating(SkillRating.Leadership, 90);
            Officer activeCommander = new Officer
            {
                InstanceID = "active-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            activeCommander.SetBaseRating(SkillRating.Combat, 40);
            Officer retiredCommander = new Officer
            {
                InstanceID = "retired-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
                IsRetired = true,
            };
            retiredCommander.SetBaseRating(SkillRating.Combat, 100);
            CapitalShip participatingShip = participating.GetChildren<CapitalShip>().Single();
            game.AttachNode(activeAdmiral, participatingShip);
            game.AttachNode(killedAdmiral, participatingShip);
            game.AttachNode(activeCommander, participatingShip);
            game.AttachNode(excludedAdmiral, excluded.GetChildren<CapitalShip>().Single());
            game.AttachNode(retiredCommander, planet);

            SpaceCombatCommandModifiers modifiers = SpaceCombatCommands.GetCommandModifiers(
                new[] { participating },
                planet,
                "empire"
            );

            Assert.AreEqual(30, modifiers.AdmiralLeadership);
            Assert.AreEqual(40, modifiers.CommanderCombat);
        }

        [Test]
        public void Resolve_SystemCommander_IncludesSelectedOfficerInCombatReport()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet empireFleet = CreateFleet(game, "empire-fleet", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(
                game,
                "alliance-fleet",
                "alliance",
                planet,
                1,
                100,
                10
            );
            Officer commander = new Officer
            {
                InstanceID = "system-commander",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.Commander,
            };
            commander.SetBaseRating(SkillRating.Combat, 70);
            game.AttachNode(commander, planet);
            SpaceCombatCommands commands = MakeSpaceCombat(game);

            TryResolveCombat(commands, empireFleet, allianceFleet, out List<GameResult> results);

            SpaceCombatResult combatResult = GetCombatResult(results);
            CombatReport report = CombatReport.Capture(combatResult, "empire", null, null);
            IReadOnlyList<CombatReportUnit> empireUnits =
                combatResult.AttackerOwnerInstanceID == "empire"
                    ? report.AttackingUnits
                    : report.DefendingUnits;
            Assert.IsTrue(empireUnits.Any(unit => unit.InstanceID == commander.InstanceID));
        }

        [Test]
        public void Resolve_CompletedEncounter_ReturnsAggregateDamage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                100,
                10,
                shieldRechargeRate: 0
            );
            Fleet allianceFleet = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                10,
                shieldRechargeRate: 0
            );
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out List<GameResult> results);

            SpaceCombatResult combatResult = GetCombatResult(results);
            Assert.IsNotEmpty(combatResult.ShipDamage);
            foreach (ShipDamageResult damage in combatResult.ShipDamage)
            {
                int reportedDamage = combatResult
                    .Events.OfType<GameObjectDamagedResult>()
                    .Where(result => result.GameObject == damage.Ship)
                    .Sum(result => result.DamageValue);
                Assert.AreEqual(100, damage.HullBefore);
                Assert.AreEqual(damage.Ship.CurrentHullStrength, damage.HullAfter);
                Assert.AreEqual(damage.HullBefore - damage.HullAfter, reportedDamage);
            }
        }

        [Test]
        public void Resolve_NoHostileFleets_DoesNotRunCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(empire);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet fleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            int initialHull = fleet.GetChildren<CapitalShip>()[0].CurrentHullStrength;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            bool detected = RunCombat(game, manager);

            Assert.IsFalse(detected, "No combat should be detected");
            Assert.AreEqual(
                initialHull,
                fleet.GetChildren<CapitalShip>()[0].CurrentHullStrength,
                "No combat should occur"
            );
        }

        [Test]
        public void Resolve_InTransitCapitalShipAttachedToFleet_DoesNotTakeCombatDamage()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1, 0);
            CapitalShip inTransitShip = new CapitalShip
            {
                InstanceID = "f1_ship_moving",
                OwnerInstanceID = "empire",
                MaxHullStrength = 1000,
                CurrentHullStrength = 1000,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 5,
                    ticksElapsed: 1,
                    originPosition: planet.GetPosition(),
                    currentPosition: planet.GetPosition()
                ),
            };
            game.AttachNode(inTransitShip, empireFleet);

            Fleet allianceFleet = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            allianceFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out _);

            Assert.AreEqual(1000, inTransitShip.CurrentHullStrength);
        }

        [Test]
        public void Resolve_InTransitStarfighterAttachedToFleet_DoesNotTakeCombatLosses()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1, 0);
            CapitalShip empireCarrier = empireFleet.GetChildren<CapitalShip>()[0];
            empireCarrier.StarfighterCapacity = 1;
            Starfighter inTransitFighter = new Starfighter
            {
                InstanceID = "f1_fighter_moving",
                OwnerInstanceID = "empire",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(
                    transitTicks: 5,
                    ticksElapsed: 1,
                    originPosition: planet.GetPosition(),
                    currentPosition: planet.GetPosition()
                ),
            };
            game.AttachNode(inTransitFighter, empireCarrier);

            Fleet allianceFleet = CreateFleetWithFighters(
                game,
                "f2",
                "alliance",
                planet,
                1,
                1000,
                0,
                100
            );
            allianceFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out List<GameResult> results);

            Assert.AreEqual(12, inTransitFighter.CurrentSquadronSize);
            Assert.IsFalse(
                GetCombatResult(results)
                    .AttackingUnits.Any(unit => unit.Unit.InstanceID == inTransitFighter.InstanceID)
            );
        }

        [Test]
        public void Resolve_SingleFactionFleets_DoesNotRunCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(empire);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet fleet1 = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet fleet2 = CreateFleet(game, "f2", "empire", planet, 1, 100, 10);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.AreEqual(100, fleet1.GetChildren<CapitalShip>()[0].CurrentHullStrength);
            Assert.AreEqual(100, fleet2.GetChildren<CapitalShip>()[0].CurrentHullStrength);
        }

        [Test]
        public void Resolve_MultipleAttackerFleets_IncludesEveryFleet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet1 = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet empireFleet2 = CreateFleet(game, "f2", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(game, "f3", "alliance", planet, 1, 100, 10);
            CapitalShip empireShip1 = empireFleet1.GetChildren<CapitalShip>()[0];
            CapitalShip empireShip2 = empireFleet2.GetChildren<CapitalShip>()[0];
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>()[0];
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryRunCombat(game, manager, out List<GameResult> results);

            HashSet<string> participatingShipIds = GetCombatResult(results)
                .AttackingUnits.Concat(GetCombatResult(results).DefendingUnits)
                .Select(unit => unit.Unit)
                .OfType<CapitalShip>()
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            CollectionAssert.AreEquivalent(
                new[] { empireShip1.InstanceID, empireShip2.InstanceID, allianceShip.InstanceID },
                participatingShipIds
            );
        }

        [Test]
        public void Resolve_AttackerDestroysDefender_ReturnsAttackerVictory()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1000, 100);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 1, 0);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.IsNull(
                game.GetSceneNodeByInstanceID<Fleet>(allianceFleet.InstanceID),
                "Defender fleet destroyed"
            );
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Fleet>("f1"), "Attacker survives");
        }

        [Test]
        public void Resolve_LastDefendingFleetDestroyed_ReportsBlockadeStart()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet { InstanceID = "planet", OwnerInstanceID = "empire" };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Fleet defendingFleet = CreateFleet(game, "defender", "empire", planet, 1, 1, 0);
            Fleet attackingFleet = CreateFleet(game, "attacker", "alliance", planet, 1, 1000, 100);

            TryResolveCombat(
                MakeSpaceCombat(game),
                attackingFleet,
                defendingFleet,
                out List<GameResult> results
            );

            Assert.IsTrue(BlockadeQueries.IsBlockaded(game, planet));
            BlockadeChangedResult blockade = results.OfType<BlockadeChangedResult>().Single();
            Assert.AreSame(planet, blockade.Planet);
            Assert.AreSame(attackingFleet, blockade.BlockadingFleet);
            Assert.IsTrue(blockade.Blockaded);
        }

        [Test]
        public void Resolve_DefenderDestroysAttacker_ReturnsDefenderVictory()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1, 0);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.IsNull(
                game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID),
                "Attacker fleet destroyed"
            );
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Fleet>("f2"), "Defender survives");
        }

        [Test]
        public void Resolve_MutualDestruction_RemovesBothFleets()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                10,
                3,
                shieldRechargeRate: 0
            );
            Fleet allianceFleet = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                10,
                3,
                shieldRechargeRate: 0
            );
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            bool anyDestroyed =
                game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID) == null
                || game.GetSceneNodeByInstanceID<Fleet>(allianceFleet.InstanceID) == null;
            Assert.IsTrue(
                anyDestroyed,
                "At least one fleet should be destroyed in evenly-matched combat"
            );
        }

        [Test]
        public void Resolve_ShipTakesDamage_ReducesCurrentHullStrength()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new SequenceRNG();
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 10);
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>()[0];
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryRunCombat(game, manager, out List<GameResult> results);

            Assert.IsTrue(
                HasDamageFor(results, empireShip),
                "Ships should take damage during combat"
            );
        }

        [Test]
        public void Resolve_ShipDestroyed_RemovedFromFleet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1000, 100);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 1, 0);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.AreEqual(
                0,
                allianceFleet.GetChildren<CapitalShip>().Count,
                "Destroyed ship removed from fleet"
            );
        }

        [Test]
        public void Resolve_DestroyedCarrierWithEmbarkedUnits_RecordsDestroyedOutcomes()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new SequenceRNG();
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });

            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            Planet planet = new Planet { InstanceID = "planet" };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);

            Fleet allianceFleet = new Fleet
            {
                InstanceID = "alliance-fleet",
                OwnerInstanceID = "alliance",
            };
            game.AttachNode(allianceFleet, planet);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1,
                CurrentHullStrength = 1,
                RegimentCapacity = 1,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
                WeaponRecharge = 2,
            };
            carrier.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1, 0, 0, 0, 100 });
            CapitalShip survivor = new CapitalShip
            {
                InstanceID = "survivor",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1000000,
                CurrentHullStrength = 1000000,
                RegimentCapacity = 1,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
                WeaponRecharge = 1,
            };
            survivor.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1000, 0, 0, 0, 100 });
            game.AttachNode(carrier, allianceFleet);
            game.AttachNode(survivor, allianceFleet);

            Regiment regiment = EntityFactory.CreateRegiment("regiment", "alliance");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "special-forces",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, carrier);
            game.AttachNode(specialForces, carrier);

            Fleet empireFleet = CreateFleet(
                game,
                "empire-fleet",
                "empire",
                planet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );

            TryResolveCombat(
                MakeSpaceCombat(game),
                empireFleet,
                allianceFleet,
                out List<GameResult> results
            );

            Assert.IsNull(
                game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID, includeDisabled: true)
            );
            Assert.IsNull(
                game.GetSceneNodeByInstanceID<SpecialForces>(
                    specialForces.InstanceID,
                    includeDisabled: true
                )
            );
            CollectionAssert.IsSubsetOf(
                new IGameEntity[] { regiment, specialForces },
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Select(destruction => destruction.DestroyedObject)
                    .ToList()
            );

            SpaceCombatResult combatResult = GetCombatResult(results);
            foreach (string instanceId in new[] { regiment.InstanceID, specialForces.InstanceID })
            {
                CombatUnitSnapshot snapshot = combatResult
                    .AttackingUnits.Concat(combatResult.DefendingUnits)
                    .Single(unit => unit.Unit.InstanceID == instanceId);
                Assert.IsTrue(snapshot.Destroyed);
            }
        }

        [Test]
        public void Resolve_CarrierDestroyedBeforeArrival_RedirectsIncomingTroopsToSurvivor()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            (Planet planet, _) = CreatePlanet(game, "planet", owner: "alliance");
            Fleet attackers = CreateFleet(game, "attackers", "empire", planet, 1, 1000, 100, 0);
            Fleet defenders = CreateFleet(game, "defenders", "alliance", planet, 2, 1, 1, 0);
            CapitalShip carrier = defenders.GetChildren<CapitalShip>()[0];
            CapitalShip survivor = defenders.GetChildren<CapitalShip>()[1];
            carrier.RegimentCapacity = survivor.RegimentCapacity = 1;
            carrier.WeaponRecharge = 2;
            survivor.MaxHullStrength = survivor.CurrentHullStrength = 1000000;
            survivor.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1000, 0, 0, 0, 100 });
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "alliance");
            SpecialForces team = new SpecialForces
            {
                InstanceID = "team",
                OwnerInstanceID = "alliance",
            };
            IManufacturable[] incoming = { regiment, team };
            foreach (IManufacturable unit in incoming)
            {
                unit.ManufacturingStatus = ManufacturingStatus.Complete;
                unit.Movement = TestMovement.Create(transitTicks: 5, ticksElapsed: 1);
                game.AttachNode(unit, carrier);
            }

            TryResolveCombat(
                MakeSpaceCombat(game),
                attackers,
                defenders,
                out List<GameResult> results
            );
            PublishMovementReactions(game, results);

            Assert.IsTrue(
                results.OfType<GameObjectDestroyedResult>().Any(e => e.DestroyedObject == carrier)
            );
            SpaceCombatResult battle = GetCombatResult(results);
            foreach (IManufacturable unit in incoming)
            {
                Assert.IsFalse(
                    results.OfType<GameObjectDestroyedResult>().Any(e => e.DestroyedObject == unit)
                );
                Assert.IsFalse(
                    battle.DefendingUnits.Any(entry => entry.Unit.InstanceID == unit.InstanceID)
                );
                Assert.AreSame(survivor, unit.GetParent());
                Assert.IsNotNull(unit.Movement);
            }
        }

        [Test]
        public void Resolve_FighterSquadronTakesLosses_ReducesCurrentSquadronSize()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            (Planet planet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1000, 2);
            Fleet allianceFleet = new Fleet { InstanceID = "f2", OwnerInstanceID = "alliance" };
            game.AttachNode(allianceFleet, planet);
            Starfighter allianceFighter = new Starfighter
            {
                InstanceID = "alliance-fighter",
                OwnerInstanceID = "alliance",
                MaxSquadronSize = 10,
                CurrentSquadronSize = 10,
                ShieldStrength = 1,
                Hyperdrive = 60,
                LaserCannon = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(allianceFighter, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out _);

            Assert.Less(allianceFighter.CurrentSquadronSize, 10);
        }

        [Test]
        public void Resolve_EmptyFleet_RemovedFromScene()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 1000, 100);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 1, 0);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(allianceFleet.InstanceID));
            bool foundFleet = false;
            foreach (Fleet fleet in planet.GetChildren<Fleet>())
            {
                if (fleet == allianceFleet)
                {
                    foundFleet = true;
                    break;
                }
            }
            Assert.IsFalse(foundFleet, "Destroyed fleet should not be in planet's children");
        }

        [Test]
        public void Resolve_BothSidesZeroWeapons_DestroysFleetsAndRecordsLosses()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 0);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 0);
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>().Single();
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>().Single();
            empireShip.Components.Hardpoints.Clear();
            allianceShip.Components.Hardpoints.Clear();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, empireFleet, allianceFleet, out List<GameResult> results);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(allianceFleet.InstanceID));
            CollectionAssert.AreEquivalent(
                new[] { empireShip.InstanceID, allianceShip.InstanceID },
                GetCombatResult(results)
                    .ShipDamage.Where(damage => damage.HullAfter == 0)
                    .Select(damage => damage.Ship.InstanceID)
            );
            Assert.IsFalse(HasOpposingReadyFleets(planet));
        }

        [TestCase(true, SpaceCombatResult.BattleOutcome.Defender)]
        [TestCase(false, SpaceCombatResult.BattleOutcome.Attacker)]
        public void Resolve_OnlyOneUnarmedSideCanEvacuate_ReportsStationarySideVictory(
            bool attackerCanEvacuate,
            SpaceCombatResult.BattleOutcome expectedWinner
        )
        {
            GameRoot game = CreateGame();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            string fallbackOwner = attackerCanEvacuate ? "empire" : "alliance";
            (Planet fallbackPlanet, _) = CreatePlanet(game, "fallback", owner: fallbackOwner);
            Fleet attacker = CreateFleet(game, "attacker", "empire", combatPlanet, 1, 100, 0);
            Fleet defender = CreateFleet(game, "defender", "alliance", combatPlanet, 1, 100, 0);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            SpaceCombatResult combatResult = GetCombatResult(results);
            Fleet retreatingFleet = attackerCanEvacuate ? attacker : defender;
            Fleet stationaryFleet = attackerCanEvacuate ? defender : attacker;
            Assert.AreEqual(expectedWinner, combatResult.Winner);
            Assert.AreEqual(
                attackerCanEvacuate
                    ? SpaceCombatResult.SideOutcome.Withdrawn
                    : SpaceCombatResult.SideOutcome.Active,
                combatResult.AttackerOutcome
            );
            Assert.AreEqual(
                attackerCanEvacuate
                    ? SpaceCombatResult.SideOutcome.Active
                    : SpaceCombatResult.SideOutcome.Withdrawn,
                combatResult.DefenderOutcome
            );
            Assert.AreEqual(
                attackerCanEvacuate ? fallbackPlanet.InstanceID : null,
                combatResult.AttackerRetreatPlanetInstanceID
            );
            Assert.AreEqual(
                attackerCanEvacuate ? null : fallbackPlanet.InstanceID,
                combatResult.DefenderRetreatPlanetInstanceID
            );
            Assert.AreSame(fallbackPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.AreSame(
                stationaryFleet,
                game.GetSceneNodeByInstanceID<Fleet>(stationaryFleet.InstanceID)
            );
            Assert.AreSame(combatPlanet, stationaryFleet.GetParentOfType<Planet>());
            Assert.IsNull(stationaryFleet.Movement);
        }

        [TestCase(PlayerControllerType.Human, PlayerControllerType.AI, true)]
        [TestCase(PlayerControllerType.AI, PlayerControllerType.AI, false)]
        [TestCase(PlayerControllerType.AI, PlayerControllerType.Human, false)]
        [TestCase(PlayerControllerType.Human, PlayerControllerType.Human, false)]
        public void ProcessTick_ControllerRetreatPolicies_UsesHumanOrConfiguredThreshold(
            PlayerControllerType weakerController,
            PlayerControllerType strongerController,
            bool waitsForStalemate
        )
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new FixedRandomProvider(new[] { 0.5 });
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.5;
            game.Config.Combat.SpaceCombat.AutoResolveStagnationIterations = 2;
            game.SetFactionController("empire", "empire-controller", weakerController);
            game.SetFactionController("alliance", "alliance-controller", strongerController);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            Fleet weakerFleet = CreateFleet(
                game,
                "weaker",
                "empire",
                combatPlanet,
                1,
                1000,
                1,
                shieldRechargeRate: 20
            );
            Fleet strongerFleet = CreateFleet(
                game,
                "stronger",
                "alliance",
                combatPlanet,
                1,
                1000,
                10,
                shieldRechargeRate: 20
            );
            weakerFleet.GetChildren<CapitalShip>().Single().MaxShieldStrength = 1000;
            strongerFleet.GetChildren<CapitalShip>().Single().MaxShieldStrength = 1000;
            SpaceCombatCommands commands = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(commands).ProcessTick(
                game
            );
            if (commands.HasPendingDecision)
                results = commands.ResolvePending(autoResolve: true);
            SpaceCombatResult result = GetCombatResult(results);

            if (waitsForStalemate)
                Assert.Greater(result.IterationsCompleted, 1);
            else
                Assert.AreEqual(1, result.IterationsCompleted);
            Assert.IsEmpty(result.ShipDamage);
            Assert.IsNotNull(weakerFleet.Movement);
            Assert.IsNull(strongerFleet.Movement);
        }

        [TestCase("empire", PlayerControllerType.Human, false)]
        [TestCase("empire", PlayerControllerType.Human, true)]
        [TestCase("alliance", PlayerControllerType.Human, false)]
        [TestCase("alliance", PlayerControllerType.Human, true)]
        [TestCase("empire", PlayerControllerType.AI, false)]
        [TestCase("empire", PlayerControllerType.AI, true)]
        [TestCase("alliance", PlayerControllerType.AI, false)]
        [TestCase("alliance", PlayerControllerType.AI, true)]
        public void ProcessTick_SuppressedArmedFleet_RespectsControllerRetreatPolicy(
            string owner,
            PlayerControllerType controller,
            bool losesSupportingFighter
        )
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            string opponent = owner == "empire" ? "alliance" : "empire";
            game.SetFactionController(owner, "fleet-controller", controller);
            game.SetFactionController(opponent, "fighter-controller", PlayerControllerType.AI);
            (Planet planet, _) = CreatePlanet(game, "combat", owner: opponent);
            CreatePlanet(game, "fleet-fallback", owner: owner);
            Fleet fleet = CreateFleet(game, "fleet", owner, planet, 1, 10000, 6, 0);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.SublightSpeed = 6;
            ship.Components.Hardpoints.Clear();
            ship.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, new[] { 60, 60, 60, 60, 100 });
            Starfighter enemy = new Starfighter
            {
                InstanceID = "enemy-fighter",
                OwnerInstanceID = opponent,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 5,
                LaserRange = 100,
                SublightSpeed = 8,
            };
            game.AttachNode(enemy, planet);
            Starfighter supportingFighter = null;
            if (losesSupportingFighter)
            {
                ship.StarfighterCapacity = 1;
                supportingFighter = new Starfighter
                {
                    InstanceID = "supporting-fighter",
                    OwnerInstanceID = owner,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 1,
                    CurrentSquadronSize = 1,
                    LaserCannon = 1,
                    LaserRange = 100,
                };
                game.AttachNode(supportingFighter, ship);
            }
            SpaceCombatCommands commands = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(commands).ProcessTick(
                game
            );
            if (commands.HasPendingDecision)
                results = commands.ResolvePending(autoResolve: true);
            SpaceCombatResult result = GetCombatResult(results);
            SpaceCombatResult.SideOutcome outcome =
                result.AttackerOwnerInstanceID == owner
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            if (controller == PlayerControllerType.Human)
            {
                Assert.AreEqual(SpaceCombatResult.SideOutcome.Active, outcome);
                Assert.IsNull(fleet.Movement);
                Assert.AreEqual(0, enemy.CurrentSquadronSize);
                Assert.Greater(ship.CurrentHullStrength, ship.MaxHullStrength / 2);
                Assert.Greater(result.IterationsCompleted, 2);
            }
            else
            {
                Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, outcome);
                Assert.IsNotNull(fleet.Movement);
            }
            if (losesSupportingFighter)
                Assert.AreEqual(0, supportingFighter.CurrentSquadronSize);
        }

        [Test]
        public void Resolve_WeaponFire_DamagesTargets()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new SequenceRNG();
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 20);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 20);
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>()[0];
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>()[0];
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryRunCombat(game, manager, out List<GameResult> results);

            Assert.IsTrue(HasDamageFor(results, empireShip));
            Assert.IsTrue(HasDamageFor(results, allianceShip));
        }

        [Test]
        public void Resolve_MaxShieldStrength_AbsorbsDamageBeforeHull()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                1,
                10,
                shieldRechargeRate: 0
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                100,
                shieldRechargeRate: 0
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.MaxShieldStrength = 100;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            Assert.AreEqual(100, defenderShip.CurrentHullStrength);
            Assert.IsFalse(HasDamageFor(results, defenderShip));
        }

        [Test]
        public void Resolve_ShieldRechargeRate_RestoresShieldStrengthBetweenRounds()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new MaximumRNG();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0;
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            CreatePlanet(game, "empireFallback", owner: "empire");
            CreatePlanet(game, "allianceFallback", owner: "alliance");

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                1000,
                10,
                shieldRechargeRate: 0
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                0,
                shieldRechargeRate: 40
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.MaxShieldStrength = 50;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            Assert.AreEqual(100, defenderShip.CurrentHullStrength);
            Assert.IsFalse(HasDamageFor(results, defenderShip));
        }

        [Test]
        public void Resolve_DepletedShieldStrength_PersistsBetweenRounds()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                1000,
                10,
                shieldRechargeRate: 0
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                0,
                shieldRechargeRate: 10
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.MaxShieldStrength = 50;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            Assert.AreEqual(0, defenderShip.CurrentHullStrength);
            ShipDamageResult damage = GetCombatResult(results)
                .ShipDamage.Single(result => result.Ship == defenderShip);
            Assert.AreEqual(100, damage.HullBefore - damage.HullAfter);
        }

        [Test]
        [Timeout(5000)]
        public void Resolve_ShieldDamageFullyRecharged_DestroysStrandedFleetsAndRecordsLosses()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new MaximumRNG();
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                100,
                1,
                shieldRechargeRate: 4
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                1,
                shieldRechargeRate: 4
            );
            CapitalShip attackerShip = attacker.GetChildren<CapitalShip>().Single();
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>().Single();
            attackerShip.MaxShieldStrength = 100;
            defenderShip.MaxShieldStrength = 100;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            SpaceCombatResult result = GetCombatResult(results);
            string[] expectedShipIds = { attackerShip.InstanceID, defenderShip.InstanceID };
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(attacker.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(defender.InstanceID));
            CollectionAssert.AreEquivalent(
                expectedShipIds,
                result
                    .ShipDamage.Where(damage => damage.HullAfter == 0)
                    .Select(damage => damage.Ship.InstanceID)
            );
            CollectionAssert.AreEquivalent(
                expectedShipIds,
                result
                    .AttackingUnits.Concat(result.DefendingUnits)
                    .Where(unit => unit.Destroyed)
                    .Select(unit => unit.Unit.GetInstanceID())
            );
            CombatReport report = CombatReport.Capture(
                result,
                "empire",
                "Battle",
                "Both fleets were destroyed."
            );
            CollectionAssert.AreEquivalent(
                expectedShipIds,
                report
                    .AttackingUnits.Concat(report.DefendingUnits)
                    .Where(unit => unit.Destroyed)
                    .Select(unit => unit.InstanceID)
            );
            Assert.That(HasOpposingReadyFleets(planet), Is.False);
        }

        [Test]
        [Timeout(5000)]
        public void Resolve_PreDamagedShipWithStableShields_DoesNotReportExistingHullDamage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new MaximumRNG();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0;
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            CreatePlanet(game, "empireFallback", owner: "empire");
            CreatePlanet(game, "allianceFallback", owner: "alliance");

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                1000,
                1,
                shieldRechargeRate: 0
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                0,
                shieldRechargeRate: 8
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.CurrentHullStrength = 50;
            defenderShip.MaxShieldStrength = 100;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            Assert.AreEqual(50, defenderShip.CurrentHullStrength);
            Assert.IsFalse(HasDamageFor(results, defenderShip));
        }

        [Test]
        [Timeout(5000)]
        public void Resolve_DamagedHull_ReducesShieldRechargeRate()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new MaximumRNG();
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet attacker = CreateFleet(
                game,
                "f1",
                "empire",
                planet,
                1,
                1000,
                3,
                shieldRechargeRate: 0
            );
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                0,
                shieldRechargeRate: 4
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.CurrentHullStrength = 50;
            defenderShip.MaxShieldStrength = 100;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out _);

            Assert.AreEqual(0, defenderShip.CurrentHullStrength);
        }

        [Test]
        public void Resolve_FighterDamage_IsAbsorbedByCapitalShipShields()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new MaximumRNG();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0;
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            CreatePlanet(game, "empireFallback", owner: "empire");
            CreatePlanet(game, "allianceFallback", owner: "alliance");

            Fleet attacker = CreateFleetWithFighters(game, "f1", "empire", planet, 1, 100, 0, 12);
            Fleet defender = CreateFleet(
                game,
                "f2",
                "alliance",
                planet,
                1,
                100,
                0,
                shieldRechargeRate: 120
            );
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            defenderShip.MaxShieldStrength = 200;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryResolveCombat(manager, attacker, defender, out List<GameResult> results);

            Assert.AreEqual(100, defenderShip.CurrentHullStrength);
            Assert.IsFalse(HasDamageFor(results, defenderShip));
        }

        [Test]
        public void Resolve_FightersAttackCapitalShips_ReportsDamage()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet fighterFleet = CreateFleetWithFighters(
                game,
                "f1",
                "empire",
                planet,
                1,
                50,
                5,
                12
            );
            Fleet targetFleet = CreateFleet(game, "f2", "alliance", planet, 1, 1000, 5);
            CapitalShip targetShip = targetFleet.GetChildren<CapitalShip>().Single();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            TryRunCombat(game, manager, out List<GameResult> results);

            ShipDamageResult damage = GetCombatResult(results)
                .ShipDamage.Single(result => result.Ship == targetShip);
            Assert.Less(damage.HullAfter, damage.HullBefore);
        }

        [Test]
        public void Resolve_EmptyFleets_DoesNotRunCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            Fleet allianceFleet = new Fleet { InstanceID = "f2", OwnerInstanceID = "alliance" };
            game.AttachNode(empireFleet, planet);
            game.AttachNode(allianceFleet, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            bool detected = RunCombat(game, manager);

            Assert.IsFalse(detected);
            Assert.IsFalse(empireFleet.IsInCombat);
            Assert.IsFalse(allianceFleet.IsInCombat);
        }

        [Test]
        public void Resolve_CombatWithSurvivors_ClearsIsInCombatOnSurvivingFleets()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 10000, 1);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 10000, 1);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Fleet survivingEmpireFleet = game.GetSceneNodeByInstanceID<Fleet>("f1");
            Fleet survivingAllianceFleet = game.GetSceneNodeByInstanceID<Fleet>("f2");

            if (survivingEmpireFleet != null)
                Assert.IsFalse(
                    survivingEmpireFleet.IsInCombat,
                    "IsInCombat should be cleared after resolution"
                );
            if (survivingAllianceFleet != null)
                Assert.IsFalse(
                    survivingAllianceFleet.IsInCombat,
                    "IsInCombat should be cleared after resolution"
                );
        }

        [Test]
        public void Resolve_DefenderWinsOnOwnPlanet_DoesNotChangeOwnership()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "alliance",
                IsColonized = true,
                PopularSupport = new Dictionary<string, int> { { "alliance", 80 } },
            };
            game.AttachNode(planet, planetSector);

            // Weak empire fleet vs strong alliance fleet; alliance defends
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", planet, 1, 1, 0);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", planet, 3, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            RunCombat(game, manager);

            Assert.AreEqual(
                "alliance",
                planet.GetOwnerInstanceID(),
                "Defender winning on own planet should not change ownership"
            );
        }

        [Test]
        public void ProcessTick_WithInTransitFleet_IgnoresInTransitFleet()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 10);
            empireFleet.Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 1,
                originPosition: planet.GetPosition(),
                currentPosition: planet.GetPosition()
            );

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            Assert.IsEmpty(results);
            Assert.IsFalse(empireFleet.IsInCombat);
            Assert.IsFalse(allianceFleet.IsInCombat);
        }

        [Test]
        public void ProcessTick_FleetsWithOnlyInTransitShips_DoesNotRunCombat()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "f1", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(game, "f2", "alliance", planet, 1, 100, 10);
            empireFleet.GetChildren<CapitalShip>()[0].Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 1,
                originPosition: planet.GetPosition(),
                currentPosition: planet.GetPosition()
            );
            allianceFleet.GetChildren<CapitalShip>()[0].Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 1,
                originPosition: planet.GetPosition(),
                currentPosition: planet.GetPosition()
            );

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            Assert.IsEmpty(results);
            Assert.IsFalse(empireFleet.IsInCombat);
            Assert.IsFalse(allianceFleet.IsInCombat);
        }

        [Test]
        public void ProcessTick_MultipleEncountersAllAI_ResolvesAll()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);

            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");

            for (int i = 1; i <= 3; i++)
            {
                PlanetSector planetSector = new PlanetSector { InstanceID = $"sector{i}" };
                Planet planet = new Planet { InstanceID = $"p{i}" };
                game.AttachNode(planetSector, game.Galaxy);
                game.AttachNode(planet, planetSector);
                CreateFleet(game, $"ef{i}", "empire", planet, 1, 1000, 20);
                CreateFleet(game, $"af{i}", "alliance", planet, 1, 1000, 20);
            }
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            Assert.IsFalse(
                results.OfType<PendingCombatResult>().Any(),
                "All AI encounters should auto-resolve with no pending decision"
            );

            for (int i = 1; i <= 3; i++)
            {
                Planet planet = game.GetSceneNodeByInstanceID<Planet>($"p{i}");
                Assert.IsFalse(HasHostileFleets(planet));
            }
        }

        [Test]
        public void ProcessTick_WeakerAIFleetCanRetreat_MovesToFriendlyPlanet()
        {
            GameRoot game = CreateGame();
            game.Random = new SequenceRNG();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 10);
            empireFleet.GetChildren<CapitalShip>().Single().SublightSpeed = 10;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.AreSame(empireHome, empireFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(empireFleet.Movement);
            Assert.AreSame(combatPlanet, allianceFleet.GetParentOfType<Planet>());
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_WeakerAIFleetDefendingHeadquarters_DoesNotRetreat()
        {
            GameRoot game = CreateGame();
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "empire-ai", PlayerControllerType.AI);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            game.GetFactionByOwnerInstanceID("empire").HQInstanceID = combatPlanet.InstanceID;
            combatPlanet.IsHeadquarters = true;

            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 10);
            empireFleet.GetChildren<CapitalShip>().Single().SublightSpeed = 10;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();
            SpaceCombatResult.SideOutcome empireOutcome =
                combatResult.AttackerOwnerInstanceID == "empire"
                    ? combatResult.AttackerOutcome
                    : combatResult.DefenderOutcome;
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, empireOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID));
            Assert.AreSame(combatPlanet, allianceFleet.GetParentOfType<Planet>());
        }

        [Test]
        public void ProcessTick_StalledEnemyWithdrawal_KeepsEntireVictoriousFleetAtCombatPlanet()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.LaserCannonCapitalDamageMultiplier = 1;
            game.Random = new SequenceRNG();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = double.MaxValue;
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            CreateFleet(game, "empire-fleet", "empire", combatPlanet, 1, 1, 0);
            Fleet allianceFleet = CreateFleet(
                game,
                "alliance-fleet",
                "alliance",
                combatPlanet,
                2,
                100,
                0
            );
            IReadOnlyList<CapitalShip> allianceShips = allianceFleet.GetChildren<CapitalShip>();
            allianceShips[0].SublightSpeed = 20;
            allianceShips[1].SublightSpeed = 10;
            Starfighter coveringFighter = new Starfighter
            {
                InstanceID = "covering-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 1,
                CurrentSquadronSize = 1,
                ShieldStrength = 1,
                Hyperdrive = 0,
                LaserCannon = 1,
                LaserRange = 100,
            };
            game.AttachNode(coveringFighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.AreSame(combatPlanet, allianceFleet.GetParentOfType<Planet>());
            Assert.IsNull(allianceFleet.Movement);
            Assert.AreEqual(2, allianceFleet.GetChildren<CapitalShip>().Count);
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_OneFleetCannotWithdraw_KeepsVictoriousForceAtCombatPlanet()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = double.MaxValue;
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            Fleet attacker = CreateFleet(game, "attacker", "empire", combatPlanet, 1, 1, 0);
            attacker.GetChildren<CapitalShip>().Single().Hyperdrive = 0;
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating-fleet",
                "alliance",
                combatPlanet,
                1,
                100,
                0
            );
            retreatingFleet.GetChildren<CapitalShip>().Single().SublightSpeed = 20;
            Fleet coveringFleet = CreateFleet(
                game,
                "covering-fleet",
                "alliance",
                combatPlanet,
                1,
                100,
                1
            );
            coveringFleet.GetChildren<CapitalShip>().Single().Hyperdrive = 0;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.AreSame(combatPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNull(retreatingFleet.Movement);
            Assert.AreSame(combatPlanet, coveringFleet.GetParentOfType<Planet>());
            Assert.IsNull(coveringFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(attacker.InstanceID));
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_WeakerAIFleetDestroyedDuringWithdrawal_RemovesFleet()
        {
            GameRoot game = CreateGame();
            game.Random = new SequenceRNG();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");

            CreateFleet(game, "ef1", "empire", combatPlanet, 1, 1, 1, shieldRechargeRate: 0);
            Fleet allianceFleet = CreateFleet(
                game,
                "af1",
                "alliance",
                combatPlanet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>("ef1"));
            Assert.AreSame(combatPlanet, allianceFleet.GetParentOfType<Planet>());
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_WeakerAIFleetBlockedByGravityWell_Fights()
        {
            GameRoot game = CreateGame();
            game.Random = new SequenceRNG();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");

            Fleet empireFleet = CreateFleet(
                game,
                "ef1",
                "empire",
                combatPlanet,
                1,
                1,
                1,
                shieldRechargeRate: 0
            );
            Fleet allianceFleet = CreateFleet(
                game,
                "af1",
                "alliance",
                combatPlanet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            allianceFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID));
            Assert.AreSame(combatPlanet, allianceFleet.GetParentOfType<Planet>());
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_UnarmedAIFleets_RetreatsBoth()
        {
            GameRoot game = CreateGame();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            (Planet allianceHome, _) = CreatePlanet(game, "allianceHome", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 0);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 100, 0);
            empireFleet.GetChildren<CapitalShip>()[0].Components.Hardpoints.Clear();
            allianceFleet.GetChildren<CapitalShip>()[0].Components.Hardpoints.Clear();

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.AreSame(empireHome, empireFleet.GetParentOfType<Planet>());
            Assert.AreSame(allianceHome, allianceFleet.GetParentOfType<Planet>());
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_UnarmedFleetsWithoutRetreatDestinations_DestroysAndReportsBoth()
        {
            GameRoot game = CreateGame();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 0);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 100, 0);
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>().Single();
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>().Single();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            SpaceCombatResult combatResult = GetCombatResult(results);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(allianceFleet.InstanceID));
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Draw, combatResult.Winner);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, combatResult.AttackerOutcome);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, combatResult.DefenderOutcome);
            CollectionAssert.AreEquivalent(
                new[] { empireShip.InstanceID, allianceShip.InstanceID },
                combatResult
                    .ShipDamage.Where(damage => damage.HullAfter == 0)
                    .Select(damage => damage.Ship.InstanceID)
            );
            CollectionAssert.AreEquivalent(
                new[] { empireShip.InstanceID, allianceShip.InstanceID },
                combatResult
                    .AttackingUnits.Concat(combatResult.DefendingUnits)
                    .Where(unit => unit.Destroyed)
                    .Select(unit => unit.Unit.GetInstanceID())
            );

            CombatReport report = CombatReport.Capture(
                combatResult,
                "empire",
                "Battle",
                "Both fleets were destroyed."
            );
            CollectionAssert.AreEquivalent(
                new[] { empireShip.InstanceID, allianceShip.InstanceID },
                report
                    .AttackingUnits.Concat(report.DefendingUnits)
                    .Where(unit => unit.Destroyed)
                    .Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void ProcessTick_MultipleUnarmedFleetsWithRetreatDestinations_RetreatsEveryFleet()
        {
            GameRoot game = CreateGame();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            (Planet allianceHome, _) = CreatePlanet(game, "allianceHome", owner: "alliance");
            List<Fleet> empireFleets = new List<Fleet>
            {
                CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 0),
                CreateFleet(game, "ef2", "empire", combatPlanet, 1, 100, 0),
            };
            List<Fleet> allianceFleets = new List<Fleet>
            {
                CreateFleet(game, "af1", "alliance", combatPlanet, 1, 100, 0),
                CreateFleet(game, "af2", "alliance", combatPlanet, 1, 100, 0),
            };
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.IsTrue(empireFleets.All(fleet => fleet.GetParentOfType<Planet>() == empireHome));
            Assert.IsTrue(
                allianceFleets.All(fleet => fleet.GetParentOfType<Planet>() == allianceHome)
            );
            Assert.IsTrue(empireFleets.Concat(allianceFleets).All(fleet => !fleet.IsInCombat));
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_MultipleUnarmedFleetsWithoutRetreatDestinations_DestroysEveryFleetAndReportsEveryShip()
        {
            GameRoot game = CreateGame();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            List<Fleet> fleets = new List<Fleet>
            {
                CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 0),
                CreateFleet(game, "ef2", "empire", combatPlanet, 1, 100, 0),
                CreateFleet(game, "af1", "alliance", combatPlanet, 1, 100, 0),
                CreateFleet(game, "af2", "alliance", combatPlanet, 1, 100, 0),
            };
            HashSet<string> expectedFleetIds = fleets.Select(fleet => fleet.InstanceID).ToHashSet();
            HashSet<string> expectedShipIds = fleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            SpaceCombatResult combatResult = GetCombatResult(results);
            Assert.IsTrue(
                expectedFleetIds.All(fleetId =>
                    game.GetSceneNodeByInstanceID<Fleet>(fleetId) == null
                )
            );
            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Draw, combatResult.Winner);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, combatResult.AttackerOutcome);
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, combatResult.DefenderOutcome);
            CollectionAssert.AreEquivalent(
                expectedShipIds,
                combatResult
                    .AttackingUnits.Concat(combatResult.DefendingUnits)
                    .Where(unit => unit.Destroyed)
                    .Select(unit => unit.Unit.GetInstanceID())
            );
            CollectionAssert.AreEquivalent(
                expectedShipIds,
                combatResult
                    .ShipDamage.Where(damage => damage.HullAfter == 0)
                    .Select(damage => damage.Ship.InstanceID)
            );
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [Test]
        public void ProcessTick_PlayerInvolvedEncounter_ReturnsPendingDecision()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            CreateFleet(game, "ef1", "empire", planet, 1, 1000, 10);
            CreateFleet(game, "af1", "alliance", planet, 1, 1000, 10);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );
            PendingCombatResult pending = results.OfType<PendingCombatResult>().SingleOrDefault();

            Assert.IsNotNull(
                pending,
                "Player-involved encounter should emit a PendingCombatResult"
            );
            Assert.AreEqual(planet.InstanceID, pending.PlanetInstanceID);
            Assert.IsTrue(manager.HasPendingDecision);
            Assert.IsEmpty(new SpaceCombatTickProcessor(manager).ProcessTick(game));

            List<GameResult> resolvedResults = manager.ResolvePending(autoResolve: true);

            Assert.IsFalse(manager.HasPendingDecision);
            Assert.IsNotEmpty(resolvedResults);
        }

        [Test]
        public void ProcessTick_PlayerInvolvedEncounter_ClearsFleetWaypointRoutes()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", planet, 1, 1000, 10);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", planet, 1, 1000, 10);
            empireFleet.Waypoints.Add("empire-next");
            allianceFleet.Waypoints.Add("alliance-next");
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            Assert.IsNotNull(results.OfType<PendingCombatResult>().SingleOrDefault());
            Assert.IsEmpty(empireFleet.Waypoints);
            Assert.IsEmpty(allianceFleet.Waypoints);
        }

        [Test]
        public void ProcessTick_PlayerFleetAgainstPlanetaryStarfighters_ReturnsPendingDecision()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet fleet = CreateFleet(game, "ef1", "empire", planet, 1, 1000, 10);
            Starfighter defender = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 5,
            };
            game.AttachNode(defender, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();

            Assert.AreEqual("empire", pending.AttackerOwnerInstanceID);
            Assert.AreEqual("alliance", pending.DefenderOwnerInstanceID);
            Assert.AreEqual(planet.InstanceID, pending.PlanetInstanceID);
            Assert.IsTrue(pending.AttackerCanRetreat);
            Assert.IsFalse(pending.DefenderCanRetreat);
        }

        [Test]
        public void ProcessTick_UnfinishedPlanetaryStarfighters_DoNotTriggerCombat()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "combat", owner: "alliance");
            Fleet fleet = CreateFleet(game, "ef1", "empire", planet, 1, 1000, 10);
            Starfighter defender = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Building,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 5,
            };
            game.AttachNode(defender, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );

            Assert.IsEmpty(results);
            Assert.IsFalse(manager.HasPendingDecision);
            Assert.IsFalse(fleet.IsInCombat);
        }

        [Test]
        public void ProcessTick_PlayerInvolvedEncounter_SetsRetreatAvailability()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction empire = new Faction { InstanceID = "empire" };
            Faction alliance = new Faction { InstanceID = "alliance" };
            game.GetFactions().Add(empire);
            game.GetFactions().Add(alliance);
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            CreatePlanet(game, "empire-fallback", owner: "empire");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", planet, 1, 1000, 10);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", planet, 1, 1000, 10);
            allianceFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;

            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();

            bool empireCanRetreat =
                pending.AttackerOwnerInstanceID == empireFleet.OwnerInstanceID
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            bool allianceCanRetreat =
                pending.AttackerOwnerInstanceID == allianceFleet.OwnerInstanceID
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;

            Assert.IsFalse(empireCanRetreat);
            Assert.IsTrue(allianceCanRetreat);
        }

        [Test]
        public void ResolvePending_MultipleColocatedFleets_IncludesEveryFleet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);

            Fleet firstEmpireFleet = CreateFleet(game, "ef1", "empire", planet, 1, 100, 10);
            Fleet secondEmpireFleet = CreateFleet(game, "ef2", "empire", planet, 1, 100, 10);
            Fleet firstAllianceFleet = CreateFleet(game, "af1", "alliance", planet, 1, 100, 10);
            Fleet secondAllianceFleet = CreateFleet(game, "af2", "alliance", planet, 1, 100, 10);
            List<Fleet> fleets = new List<Fleet>
            {
                firstEmpireFleet,
                secondEmpireFleet,
                firstAllianceFleet,
                secondAllianceFleet,
            };
            HashSet<string> expectedShipIds = fleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            Assert.IsTrue(fleets.All(fleet => fleet.IsInCombat));

            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();

            HashSet<string> actualShipIds = result
                .AttackingUnits.Concat(result.DefendingUnits)
                .Select(unit => unit.Unit)
                .OfType<CapitalShip>()
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            CollectionAssert.AreEquivalent(expectedShipIds, actualShipIds);
            Assert.AreEqual(planet.InstanceID, pending.PlanetInstanceID);
            Assert.IsFalse(HasHostileFleets(planet));
        }

        [Test]
        public void ResolvePending_MultipleColocatedFleets_DestroysEveryLosingFleetAndReportsEveryShip()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            List<Fleet> winningFleets = new List<Fleet>
            {
                CreateFleet(game, "ef1", "empire", planet, 1, 1000, 100, 0),
                CreateFleet(game, "ef2", "empire", planet, 1, 1000, 100, 0),
            };
            List<Fleet> losingFleets = new List<Fleet>
            {
                CreateFleet(game, "af1", "alliance", planet, 1, 1, 0, 0),
                CreateFleet(game, "af2", "alliance", planet, 1, 1, 0, 0),
            };
            HashSet<string> expectedLosingShipIds = losingFleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.IsTrue(
                losingFleets.All(fleet =>
                    game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID) == null
                )
            );
            Assert.IsTrue(
                winningFleets.All(fleet =>
                    game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID) == fleet
                    && fleet.GetParentOfType<Planet>() == planet
                    && !fleet.IsInCombat
                )
            );
            IEnumerable<CombatUnitSnapshot> losingSnapshots =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackingUnits
                    : result.DefendingUnits;
            SpaceCombatResult.SideOutcome losingOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, losingOutcome);
            CollectionAssert.AreEquivalent(
                expectedLosingShipIds,
                losingSnapshots
                    .Where(snapshot => snapshot.Destroyed)
                    .Select(snapshot => snapshot.Unit.GetInstanceID())
            );
            Assert.IsFalse(HasHostileFleets(planet));
        }

        [Test]
        public void ResolvePending_MultipleColocatedFleets_ExcludesInTransitSiblingFleet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planetSector, game.Galaxy);
            game.AttachNode(planet, planetSector);
            Fleet stationaryFleet = CreateFleet(game, "ef1", "empire", planet, 1, 1000, 100, 0);
            Fleet inTransitFleet = CreateFleet(game, "ef2", "empire", planet, 1, 1000, 100, 0);
            Fleet opposingFleet = CreateFleet(game, "af1", "alliance", planet, 1, 1, 0, 0);
            inTransitFleet.Movement = TestMovement.Create(
                transitTicks: 5,
                ticksElapsed: 1,
                originPosition: planet.GetPosition(),
                currentPosition: planet.GetPosition()
            );
            string inTransitShipId = inTransitFleet.GetChildren<CapitalShip>().Single().InstanceID;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);

            Assert.IsTrue(stationaryFleet.IsInCombat);
            Assert.IsFalse(inTransitFleet.IsInCombat);
            Assert.IsTrue(opposingFleet.IsInCombat);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            HashSet<string> participatingShipIds = result
                .AttackingUnits.Concat(result.DefendingUnits)
                .Select(snapshot => snapshot.Unit.GetInstanceID())
                .ToHashSet();
            Assert.IsFalse(participatingShipIds.Contains(inTransitShipId));
            Assert.AreSame(inTransitFleet, game.GetSceneNodeByInstanceID<Fleet>("ef2"));
            Assert.IsFalse(inTransitFleet.IsInCombat);
        }

        [Test]
        public void ResolvePending_PlanetaryStarfighters_ParticipateInCombat()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "combat", owner: "alliance");
            Fleet fleet = CreateFleet(
                game,
                "ef1",
                "empire",
                planet,
                1,
                1,
                0,
                shieldRechargeRate: 0
            );
            Starfighter defender = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 100,
                LaserRange = 100,
            };
            game.AttachNode(defender, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Defender, result.Winner);
            Assert.AreEqual("alliance", result.DefenderOwnerInstanceID);
            Assert.AreSame(planet, defender.GetParentOfType<Planet>());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
        }

        [Test]
        public void ResolvePending_PlanetaryHyperdriveFightersReachWithdrawalThreshold_WithdrawsFighters()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet allianceFallback, _) = CreatePlanet(
                game,
                "alliance-fallback",
                owner: "alliance"
            );
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackerFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                9,
                shieldRechargeRate: 20
            );
            attackerFleet.GetChildren<CapitalShip>().Single().MaxShieldStrength = 1000;
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                Hyperdrive = 60,
                LaserCannon = 1,
                LaserRange = 100,
                SublightSpeed = 10,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, allianceOutcome);
            Assert.IsNull(result.ManualRetreatingFactionID);
            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreSame(allianceFallback, fighter.GetParentOfType<Planet>());
            Assert.IsNotNull(fighter.Movement);
        }

        [Test]
        public void ResolvePending_PlanetaryNonHyperdriveFightersReachWithdrawalThreshold_DestroysFighters()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new MaximumRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackerFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                9,
                shieldRechargeRate: 20
            );
            attackerFleet.GetChildren<CapitalShip>().Single().MaxShieldStrength = 1000;
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                Hyperdrive = 0,
                LaserCannon = 1,
                LaserRange = 0,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, allianceOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
        }

        [Test]
        public void ResolvePending_FleetAndPlanetaryNonHyperdriveFightersWithdraw_DestroysStrandedFighters()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.75;
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet allianceFallback, _) = CreatePlanet(
                game,
                "alliance-fallback",
                owner: "alliance"
            );
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackerFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                76,
                shieldRechargeRate: 1000
            );
            Starfighter attackerFighter = new Starfighter
            {
                InstanceID = "attacker-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 9,
                CurrentSquadronSize = 9,
                ShieldStrength = 1,
                LaserCannon = 1,
            };
            CapitalShip attackerShip = attackerFleet.GetChildren<CapitalShip>().Single();
            attackerShip.MaxShieldStrength = 1000;
            attackerShip.StarfighterCapacity = 1;
            game.AttachNode(attackerFighter, attackerShip);
            Fleet defenderFleet = CreateFleet(
                game,
                "defender",
                "alliance",
                combatPlanet,
                1,
                1000,
                10,
                shieldRechargeRate: 0
            );
            CapitalShip defenderShip = defenderFleet.GetChildren<CapitalShip>().Single();
            defenderShip.SublightSpeed = 10;
            Starfighter defenderFighter = new Starfighter
            {
                InstanceID = "defender-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                Hyperdrive = 0,
                LaserCannon = 1,
            };
            game.AttachNode(defenderFighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, allianceOutcome);
            Assert.AreSame(allianceFallback, defenderFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(defenderFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(defenderFighter.InstanceID));
        }

        [Test]
        public void ResolvePending_OneFleetWithoutHyperdrive_WithdrawsCapableFleetAndDestroysTrappedFleetTogether()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.75;
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet allianceFallback, _) = CreatePlanet(
                game,
                "alliance-fallback",
                owner: "alliance"
            );
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackingFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                76,
                shieldRechargeRate: 1000
            );
            CapitalShip attackingShip = attackingFleet.GetChildren<CapitalShip>().Single();
            attackingShip.MaxShieldStrength = 1000;
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating-fleet",
                "alliance",
                combatPlanet,
                1,
                1000,
                10,
                shieldRechargeRate: 0
            );
            retreatingFleet.GetChildren<CapitalShip>().Single().SublightSpeed = 10;
            Fleet trappedFleet = CreateFleet(
                game,
                "trapped-fleet",
                "alliance",
                combatPlanet,
                1,
                1,
                10,
                shieldRechargeRate: 0
            );
            trappedFleet.GetChildren<CapitalShip>().Single().Hyperdrive = 0;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, allianceOutcome);
            Assert.AreSame(allianceFallback, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(trappedFleet.InstanceID));
            Assert.AreEqual(attackingShip.MaxHullStrength, attackingShip.CurrentHullStrength);
        }

        [TestCase(0)]
        [TestCase(60)]
        public void ResolvePending_WithdrawingFleetCarriesFighter_PreservesFighter(int hyperdrive)
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.75;
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet allianceFallback, _) = CreatePlanet(
                game,
                "alliance-fallback",
                owner: "alliance"
            );
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackerFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                200,
                shieldRechargeRate: 1000
            );
            Starfighter attackerFighter = new Starfighter
            {
                InstanceID = "attacker-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 9,
                CurrentSquadronSize = 9,
                ShieldStrength = 1,
                LaserCannon = 1,
            };
            CapitalShip attackerShip = attackerFleet.GetChildren<CapitalShip>().Single();
            attackerShip.MaxShieldStrength = 1000;
            attackerShip.StarfighterCapacity = 1;
            game.AttachNode(attackerFighter, attackerShip);
            Fleet defenderFleet = CreateFleet(
                game,
                "defender",
                "alliance",
                combatPlanet,
                1,
                1000,
                20,
                shieldRechargeRate: 0
            );
            CapitalShip defenderShip = defenderFleet.GetChildren<CapitalShip>().Single();
            defenderShip.SublightSpeed = 10;
            defenderShip.StarfighterCapacity = 1;
            Starfighter defenderFighter = new Starfighter
            {
                InstanceID = "defender-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                Hyperdrive = hyperdrive,
                SublightSpeed = 10,
                LaserCannon = 1,
            };
            game.AttachNode(defenderFighter, defenderShip);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, allianceOutcome);
            Assert.AreSame(allianceFallback, defenderFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(defenderFleet.Movement);
            Assert.AreSame(
                defenderFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(defenderFighter.InstanceID)
            );
            Assert.AreSame(defenderShip, defenderFighter.GetParent());
        }

        [Test]
        public void ResolvePending_CarrierDestroyedWithRecoveryCapacity_ReparentsFighterAndWithdrawsFleet()
        {
            (
                GameRoot game,
                Fleet retreatingFleet,
                CapitalShip destroyedCarrier,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                _,
                Planet fallbackPlanet,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 0 }
            );
            Starfighter fighter = displacedFighters.Single();
            SpaceCombatResult.SideOutcome retreatingOutcome =
                result.AttackerOwnerInstanceID == retreatingFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, retreatingOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedCarrier.InstanceID));
            Assert.AreSame(
                recoveryCarrier,
                game.GetSceneNodeByInstanceID<CapitalShip>(recoveryCarrier.InstanceID)
            );
            Assert.AreSame(fallbackPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreSame(recoveryCarrier, fighter.GetParent());
        }

        [Test]
        public void ResolvePending_CarrierBayFreedByDestroyedFighter_RecoversWithdrawnFighter()
        {
            (
                GameRoot game,
                _,
                _,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                List<Starfighter> existingFighters,
                _,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 0 },
                existingRecoveryFighterCount: 1,
                destroyExistingRecoveryFighters: true
            );
            Starfighter displacedFighter = displacedFighters.Single();
            Starfighter destroyedFighter = existingFighters.Single();

            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(destroyedFighter.InstanceID));
            Assert.AreSame(
                displacedFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(displacedFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, displacedFighter.GetParent());
            Assert.IsTrue(
                result.FighterLosses.Any(loss =>
                    loss.Fighter == destroyedFighter && loss.SquadsAfter == 0
                )
            );
            Assert.IsFalse(result.FighterLosses.Any(loss => loss.Fighter == displacedFighter));
        }

        [Test]
        public void ResolvePending_DestroyedSlowShip_CalculatesWithdrawalFromSurvivingShips()
        {
            (GameRoot game, Fleet retreatingFleet, CapitalShip destroyedShip, _, _, _, _, _) =
                ResolveCarrierDestructionWithdrawal(
                    recoveryCapacity: 0,
                    displacedFighterHyperdrives: Array.Empty<int>(),
                    destroyedCarrierHyperdrive: 100
                );

            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedShip.InstanceID));
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.AreEqual(1, retreatingFleet.Movement.TransitTicks);
        }

        [Test]
        public void ResolvePending_CarrierInOtherFleetHasRecoveryCapacity_ReparentsFighter()
        {
            (
                GameRoot game,
                Fleet recoveryFleet,
                CapitalShip destroyedCarrier,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                _,
                Planet fallbackPlanet,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 0 },
                recoveryCarrierInSeparateFleet: true,
                includeUnrelatedOutboundCarrier: true
            );
            Starfighter fighter = displacedFighters.Single();
            SpaceCombatResult.SideOutcome retreatingOutcome =
                result.AttackerOwnerInstanceID == recoveryFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, retreatingOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedCarrier.InstanceID));
            Assert.AreSame(fallbackPlanet, recoveryFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(recoveryFleet.Movement);
            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreSame(recoveryCarrier, fighter.GetParent());
        }

        [Test]
        public void ResolvePending_CarrierDestroyedWithoutRecoveryCapacity_DeletesStrandedFighter()
        {
            (
                GameRoot game,
                Fleet retreatingFleet,
                CapitalShip destroyedCarrier,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                _,
                Planet fallbackPlanet,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 0,
                displacedFighterHyperdrives: new[] { 0 }
            );
            Starfighter fighter = displacedFighters.Single();
            SpaceCombatResult.SideOutcome retreatingOutcome =
                result.AttackerOwnerInstanceID == retreatingFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, retreatingOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedCarrier.InstanceID));
            Assert.AreSame(
                recoveryCarrier,
                game.GetSceneNodeByInstanceID<CapitalShip>(recoveryCarrier.InstanceID)
            );
            Assert.AreSame(fallbackPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
        }

        [Test]
        public void ResolvePending_CarrierDestroyedWithPartiallyOccupiedRecoveryCapacity_PreservesOnlyAvailableFighters()
        {
            (
                GameRoot game,
                Fleet retreatingFleet,
                CapitalShip destroyedCarrier,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                List<Starfighter> existingFighters,
                Planet fallbackPlanet,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 2,
                displacedFighterHyperdrives: new[] { 0, 0 },
                existingRecoveryFighterCount: 1,
                recoverExistingFightersFirst: true
            );
            Starfighter existingFighter = existingFighters.Single();
            Starfighter recoveredFighter = displacedFighters[0];
            Starfighter strandedFighter = displacedFighters[1];
            SpaceCombatResult.SideOutcome retreatingOutcome =
                result.AttackerOwnerInstanceID == retreatingFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, retreatingOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedCarrier.InstanceID));
            Assert.AreSame(fallbackPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.AreSame(recoveryCarrier, existingFighter.GetParent());
            Assert.AreSame(recoveryCarrier, recoveredFighter.GetParent());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(strandedFighter.InstanceID));
        }

        [Test]
        public void ResolvePending_InTransitFighterOccupiesRecoveryCarrier_RecordsStrandedFighterLoss()
        {
            (
                GameRoot game,
                Fleet retreatingFleet,
                _,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                List<Starfighter> existingFighters,
                Planet fallbackPlanet,
                SpaceCombatResult result
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 0 },
                existingRecoveryFighterCount: 1,
                existingRecoveryFightersAreInTransit: true
            );
            Starfighter strandedFighter = displacedFighters.Single();
            Starfighter inTransitFighter = existingFighters.Single();
            FighterLossResult loss = result.FighterLosses.Single(candidate =>
                candidate.Fighter == strandedFighter
            );

            Assert.AreSame(fallbackPlanet, retreatingFleet.GetParentOfType<Planet>());
            Assert.AreSame(recoveryCarrier, inTransitFighter.GetParent());
            Assert.IsNotNull(inTransitFighter.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(strandedFighter.InstanceID));
            Assert.AreEqual(12, loss.SquadsBefore);
            Assert.AreEqual(0, loss.SquadsAfter);
        }

        [Test]
        public void ResolvePending_CarrierDestroyedWithLimitedCapacity_PrioritizesNonHyperdriveFighter()
        {
            (
                GameRoot game,
                _,
                _,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                _,
                Planet fallbackPlanet,
                _
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 1, 0 }
            );
            Starfighter hyperdriveFighter = displacedFighters[0];
            Starfighter nonHyperdriveFighter = displacedFighters[1];

            Assert.AreSame(
                nonHyperdriveFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(nonHyperdriveFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, nonHyperdriveFighter.GetParent());
            Assert.AreSame(
                hyperdriveFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(hyperdriveFighter.InstanceID)
            );
            Assert.AreSame(fallbackPlanet, hyperdriveFighter.GetParentOfType<Planet>());
            Assert.IsNotNull(hyperdriveFighter.Movement);
        }

        [Test]
        public void ResolvePending_HyperdriveFighterOccupiesRecoveryCarrier_EvacuatesHyperdriveFighterAndRecoversNonHyperdriveFighter()
        {
            (
                GameRoot game,
                _,
                _,
                CapitalShip recoveryCarrier,
                List<Starfighter> displacedFighters,
                List<Starfighter> existingFighters,
                Planet fallbackPlanet,
                _
            ) = ResolveCarrierDestructionWithdrawal(
                recoveryCapacity: 1,
                displacedFighterHyperdrives: new[] { 0 },
                existingRecoveryFighterCount: 1,
                existingRecoveryFighterHyperdrive: 1
            );
            Starfighter nonHyperdriveFighter = displacedFighters.Single();
            Starfighter hyperdriveFighter = existingFighters.Single();

            Assert.AreSame(
                nonHyperdriveFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(nonHyperdriveFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, nonHyperdriveFighter.GetParent());
            Assert.AreSame(
                hyperdriveFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(hyperdriveFighter.InstanceID)
            );
            Assert.AreSame(fallbackPlanet, hyperdriveFighter.GetParentOfType<Planet>());
            Assert.IsNotNull(hyperdriveFighter.Movement);
        }

        [Test]
        public void ResolvePending_AutomaticWithdrawalFleetWithoutHyperdrive_DestroysFleet()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.33;
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            CreatePlanet(game, "alliance-fallback", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            Fleet attackingFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                10
            );
            attackingFleet.GetChildren<CapitalShip>().Single().Hyperdrive = 0;
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating",
                "alliance",
                combatPlanet,
                1,
                100,
                1,
                shieldRechargeRate: 0
            );
            CapitalShip retreatingShip = retreatingFleet.GetChildren<CapitalShip>().Single();
            retreatingShip.Hyperdrive = 0;
            retreatingShip.SublightSpeed = 10;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();
            SpaceCombatResult.SideOutcome retreatingOutcome =
                result.AttackerOwnerInstanceID == retreatingFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;

            Assert.AreEqual(SpaceCombatResult.SideOutcome.Destroyed, retreatingOutcome);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(retreatingFleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(retreatingShip.InstanceID));
        }

        [Test]
        public void ResolvePending_AutomaticWithdrawalWithOneRemoteCarrierBay_WithdrawsOnlyReservedFighter()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 1.01;
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet recoveryPlanet, _) = CreatePlanet(game, "recovery");
            CreatePlanet(game, "empire-home", owner: "empire");
            CreateFleet(game, "attacker", "empire", combatPlanet, 1, 1000, 100);
            Fleet strandedFleet = CreateFleet(
                game,
                "stranded-fleet",
                "alliance",
                combatPlanet,
                1,
                100,
                1,
                shieldRechargeRate: 0
            );
            CapitalShip strandedShip = strandedFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            strandedShip.StarfighterCapacity = 2;
            Starfighter reservedFighter = new Starfighter
            {
                InstanceID = "reserved-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            Starfighter unreservedFighter = new Starfighter
            {
                InstanceID = "unreserved-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            game.AttachNode(reservedFighter, strandedShip);
            game.AttachNode(unreservedFighter, strandedShip);
            Fleet recoveryFleet = CreateFleet(
                game,
                "recovery-fleet",
                "alliance",
                recoveryPlanet,
                1,
                100,
                1
            );
            CapitalShip recoveryCarrier = recoveryFleet.GetChildren<CapitalShip>().Single();
            recoveryCarrier.StarfighterCapacity = 1;
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreSame(
                reservedFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(reservedFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, reservedFighter.GetParent());
            Assert.IsNotNull(reservedFighter.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(unreservedFighter.InstanceID));
            Assert.IsTrue(result.WithdrawnUnits.Contains(reservedFighter));
            Assert.IsFalse(result.WithdrawnUnits.Contains(unreservedFighter));
            Assert.IsTrue(
                result.FighterLosses.Any(loss =>
                    loss.Fighter == unreservedFighter && loss.SquadsAfter == 0
                )
            );
        }

        [Test]
        public void ResolvePending_CapitalShipAgainstPlanetaryFighter_DestroysFighter()
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Config.Combat.SpaceCombat.LaserCannonCapitalDamageMultiplier = 1;
            game.Random = new SequenceRNG();
            game.SetFactionController("alliance", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "combat", owner: "empire");
            Fleet fleet = new Fleet { InstanceID = "alliance-fleet", OwnerInstanceID = "alliance" };
            game.AttachNode(fleet, planet);

            CapitalShip ship = new CapitalShip
            {
                InstanceID = "capital-ship",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 500,
                CurrentHullStrength = 500,
                WeaponRecharge = 100,
            };
            ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 100, 0, 0, 0, 100 });
            game.AttachNode(ship, fleet);

            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                LaserCannon = 10,
                LaserRange = 100,
            };
            game.AttachNode(fighter, planet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            SpaceCombatResult result = manager
                .ResolvePending(autoResolve: true)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(SpaceCombatResult.BattleOutcome.Attacker, result.Winner);
            Assert.Less(ship.CurrentHullStrength, 500);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsNotNull(game.GetSceneNodeByInstanceID<Fleet>("alliance-fleet"));
        }

        [TestCase(0)]
        [TestCase(60)]
        public void ResolvePendingRetreat_CarriedFighter_BoardsRetreatingCarrier(int hyperdrive)
        {
            (
                GameRoot game,
                _,
                Planet home,
                Fleet fleet,
                IReadOnlyList<CapitalShip> carriers,
                SpaceCombatCommands commands
            ) = CreateCarrierWithdrawal("empire", 1);
            Starfighter fighter = AttachWithdrawalFighter(game, carriers[0], "fighter", hyperdrive);

            new SpaceCombatTickProcessor(commands).ProcessTick(game);
            List<GameResult> results = commands.ResolvePendingRetreat("empire");

            Assert.IsNotNull(results);
            Assert.AreSame(home, fleet.GetParentOfType<Planet>());
            Assert.IsNotNull(fleet.Movement);
            Assert.AreSame(carriers[0], fighter.GetParent());
            Assert.IsNull(fighter.Movement);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Resolve_SurvivingCarrierWithOccupiedBay_LandsDisplacedFighterOnFriendlyPlanet(
            bool hasHyperdrive
        )
        {
            (
                GameRoot game,
                Planet combat,
                _,
                Fleet fleet,
                IReadOnlyList<CapitalShip> carriers,
                SpaceCombatCommands commands
            ) = CreateCarrierWithdrawal("empire", 1, 1);
            CapitalShip destroyedCarrier = carriers[0];
            destroyedCarrier.MaxHullStrength = 1;
            destroyedCarrier.CurrentHullStrength = 1;
            destroyedCarrier.ShieldRechargeRate = 0;
            destroyedCarrier.WeaponRecharge = 2;
            CapitalShip survivor = carriers[1];
            survivor.MaxHullStrength = 1000000;
            survivor.CurrentHullStrength = 1000000;
            survivor.ShieldRechargeRate = 0;
            survivor.WeaponRecharge = 1;
            survivor.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1000, 0, 0, 0, 100 });
            Starfighter displaced = AttachWithdrawalFighter(
                game,
                destroyedCarrier,
                "displaced",
                hasHyperdrive ? 60 : 0
            );
            Starfighter resident = AttachWithdrawalFighter(game, survivor, "resident", 60);
            Fleet enemy = combat.GetChildren<Fleet>().Single(candidate => candidate != fleet);
            enemy.GetChildren<CapitalShip>().Single().ShieldRechargeRate = 0;

            TryResolveCombat(commands, enemy, fleet, out List<GameResult> results);

            Assert.AreEqual(
                SpaceCombatResult.SideOutcome.Active,
                GetCombatResult(results).DefenderOutcome
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(destroyedCarrier.InstanceID));
            Assert.AreSame(
                resident,
                game.GetSceneNodeByInstanceID<Starfighter>(resident.InstanceID)
            );
            Assert.AreSame(survivor, resident.GetParent());
            Assert.IsNull(resident.Movement);
            Assert.AreSame(combat, displaced.GetParent());
            Assert.That(displaced.CurrentSquadronSize, Is.GreaterThan(0));
            Assert.AreEqual(1, survivor.GetChildren<Starfighter>().Count);
        }

        [Test]
        public void ResolvePendingRetreat_HyperdriveFighter_UsesFirstCarrierWithSpace()
        {
            (
                GameRoot game,
                _,
                _,
                _,
                IReadOnlyList<CapitalShip> carriers,
                SpaceCombatCommands commands
            ) = CreateCarrierWithdrawal("empire", 1, 1);
            Starfighter fighter = AttachWithdrawalFighter(game, carriers[1], "fighter", 60);

            new SpaceCombatTickProcessor(commands).ProcessTick(game);
            commands.ResolvePendingRetreat("empire");

            Assert.AreSame(carriers[0], fighter.GetParent());
            Assert.IsEmpty(carriers[1].GetChildren<Starfighter>());
            Assert.IsNull(fighter.Movement);
        }

        [Test]
        public void ResolvePendingRetreat_LimitedCarrierSpace_OnlyOverflowTravelsIndependently()
        {
            (
                GameRoot game,
                Planet combat,
                Planet home,
                _,
                IReadOnlyList<CapitalShip> carriers,
                SpaceCombatCommands commands
            ) = CreateCarrierWithdrawal("empire", 1);
            Starfighter first = AttachWithdrawalFighter(game, combat, "first", 60);
            Starfighter overflow = AttachWithdrawalFighter(game, combat, "overflow", 60);

            new SpaceCombatTickProcessor(commands).ProcessTick(game);
            commands.ResolvePendingRetreat("empire");

            Assert.AreSame(carriers[0], first.GetParent());
            Assert.IsNull(first.Movement);
            Assert.AreSame(home, overflow.GetParent());
            Assert.IsNotNull(overflow.Movement);
            Assert.AreEqual(1, carriers[0].GetChildren<Starfighter>().Count);
        }

        [TestCase("empire")]
        [TestCase("alliance")]
        [TestCase(null)]
        public void ResolvePendingRetreat_RedistributedFighters_RespectsOccupiedBays(
            string combatOwner
        )
        {
            (
                GameRoot game,
                _,
                _,
                _,
                IReadOnlyList<CapitalShip> carriers,
                SpaceCombatCommands commands
            ) = CreateCarrierWithdrawal(combatOwner, 1, 1, 1);
            carriers[0].Hyperdrive = 0;
            Starfighter dependent = AttachWithdrawalFighter(game, carriers[0], "dependent", 0);
            Starfighter mobile = AttachWithdrawalFighter(game, carriers[1], "mobile", 60);

            new SpaceCombatTickProcessor(commands).ProcessTick(game);
            commands.ResolvePendingRetreat("empire");

            Assert.AreSame(carriers[1], dependent.GetParent());
            Assert.AreSame(carriers[2], mobile.GetParent());
            Assert.IsNull(dependent.Movement);
            Assert.IsNull(mobile.Movement);
            Assert.AreSame(
                dependent,
                game.GetSceneNodeByInstanceID<Starfighter>(dependent.InstanceID)
            );
            Assert.AreSame(mobile, game.GetSceneNodeByInstanceID<Starfighter>(mobile.InstanceID));
            Assert.AreEqual(2, game.GetSceneNodesByType<Starfighter>().Count);
            Assert.AreEqual(1, carriers[1].GetChildren<Starfighter>().Count);
            Assert.AreEqual(1, carriers[2].GetChildren<Starfighter>().Count);
        }

        [TestCase(FleetOrderType.Attack)]
        [TestCase(FleetOrderType.Engage)]
        public void ResolvePendingRetreat_PlayerFleetWithTargetingOrder_MovesToFriendlyPlanetAndClearsOrder(
            FleetOrderType orderType
        )
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            empireHome.PositionX = 100;
            CreatePlanet(game, "allianceHome", owner: "alliance");

            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            Fleet allianceFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            empireFleet.Order = new FleetOrder
            {
                OrderType = orderType,
                Status = FleetOrderStatus.Ready,
                TargetPlanetId = combatPlanet.InstanceID,
            };
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsNotNull(results);
            Assert.AreSame(empireHome, empireFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(empireFleet.Movement);
            Assert.IsNull(empireFleet.Order);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();
            Assert.AreSame(combatPlanet, combatResult.Planet);
            Assert.AreEqual("empire", combatResult.ManualRetreatingFactionID);
            bool empireWasAttacker = ReferenceEquals(combatResult.AttackerFleet, empireFleet);
            Assert.AreSame(
                allianceFleet,
                empireWasAttacker ? combatResult.DefenderFleet : combatResult.AttackerFleet
            );
            Assert.AreEqual(
                empireWasAttacker ? CombatSide.Defender : CombatSide.Attacker,
                combatResult.WinningSide
            );
            Assert.AreEqual(
                SpaceCombatResult.SideOutcome.Withdrawn,
                empireWasAttacker ? combatResult.AttackerOutcome : combatResult.DefenderOutcome
            );
            Assert.AreEqual(
                SpaceCombatResult.SideOutcome.Active,
                empireWasAttacker ? combatResult.DefenderOutcome : combatResult.AttackerOutcome
            );
        }

        [Test]
        public void ResolvePendingRetreat_OwningFleetLeavesHostileFleet_ReportsBlockadeStart()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            CreatePlanet(game, "empire-home", owner: "empire");
            CreatePlanet(game, "alliance-home", owner: "alliance");
            CreateFleet(game, "empire-fleet", "empire", combatPlanet, 1, 100, 1);
            Fleet blockadingFleet = CreateFleet(
                game,
                "alliance-fleet",
                "alliance",
                combatPlanet,
                1,
                1000,
                100
            );
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsTrue(BlockadeQueries.IsBlockaded(game, combatPlanet));
            BlockadeChangedResult blockade = results.OfType<BlockadeChangedResult>().Single();
            Assert.AreSame(combatPlanet, blockade.Planet);
            Assert.AreSame(blockadingFleet, blockade.BlockadingFleet);
            Assert.IsTrue(blockade.Blockaded);
        }

        [Test]
        public void ResolvePendingRetreat_PlanetaryHyperdriveFighter_MovesFighterAndDoesNotRestartCombat()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            bool empireCanRetreat =
                pending.AttackerOwnerInstanceID == "empire"
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsTrue(empireCanRetreat);
            Assert.IsNotNull(results);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();
            IEnumerable<CombatUnitSnapshot> retreatingUnits =
                combatResult.AttackerOwnerInstanceID == "empire"
                    ? combatResult.AttackingUnits
                    : combatResult.DefendingUnits;
            CollectionAssert.Contains(
                retreatingUnits.Select(unit => unit.Unit.GetInstanceID()),
                fighter.InstanceID
            );
            Assert.AreSame(empireHome, fighter.GetParentOfType<Planet>());
            Assert.IsNotNull(fighter.Movement);
            Assert.IsEmpty(new SpaceCombatTickProcessor(manager).ProcessTick(game));
            Assert.IsFalse(manager.HasPendingDecision);
        }

        [Test]
        public void ResolvePendingRetreat_PlanetaryHyperdriveFighterWithoutFleet_MovesFighterAndEndsCombat()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("alliance", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet allianceHome, _) = CreatePlanet(game, "allianceHome", owner: "alliance");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreateFleet(game, "ef1", "empire", combatPlanet, 1, 1000, 100);
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 60,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            bool allianceCanRetreat =
                pending.AttackerOwnerInstanceID == "alliance"
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            List<GameResult> results = manager.ResolvePendingRetreat("alliance");

            Assert.IsTrue(allianceCanRetreat);
            Assert.IsNotNull(results);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();
            string retreatPlanetInstanceId =
                combatResult.AttackerOwnerInstanceID == "alliance"
                    ? combatResult.AttackerRetreatPlanetInstanceID
                    : combatResult.DefenderRetreatPlanetInstanceID;
            Assert.AreEqual(allianceHome.InstanceID, retreatPlanetInstanceId);
            Assert.AreSame(allianceHome, fighter.GetParentOfType<Planet>());
            Assert.IsNotNull(fighter.Movement);
            Assert.IsEmpty(new SpaceCombatTickProcessor(manager).ProcessTick(game));
            Assert.IsFalse(manager.HasPendingDecision);
        }

        [Test]
        public void ResolvePendingRetreat_PlanetaryNonHyperdriveFighterWithoutCarrierCapacity_DestroysStrandedFighter()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 0,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            bool empireCanRetreat =
                pending.AttackerOwnerInstanceID == "empire"
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsTrue(empireCanRetreat);
            Assert.IsNotNull(results);
            Assert.AreSame(empireHome, empireFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(empireFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsTrue(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(destruction => destruction.DestroyedObject == fighter)
            );
            Assert.IsEmpty(new SpaceCombatTickProcessor(manager).ProcessTick(game));
        }

        [Test]
        public void ResolvePendingRetreat_PlanetaryNonHyperdriveFighterWithCarrierCapacity_BoardsWithdrawingCarrier()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            CapitalShip carrier = empireFleet.GetChildren<CapitalShip>().Single();
            carrier.StarfighterCapacity = 1;
            CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            Starfighter fighter = new Starfighter
            {
                InstanceID = "planet-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 0,
            };
            game.AttachNode(fighter, combatPlanet);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();

            Assert.AreSame(empireHome, empireFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(empireFleet.Movement);
            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreSame(carrier, fighter.GetParent());
            Assert.IsFalse(combatResult.FighterLosses.Any(loss => loss.Fighter == fighter));
        }

        [Test]
        public void ResolvePendingRetreat_FleetWithoutHyperdrive_DoesNotMoveFleet()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            empireFleet.GetChildren<CapitalShip>().Single().Hyperdrive = 0;
            CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            bool empireCanRetreat =
                pending.AttackerOwnerInstanceID == empireFleet.OwnerInstanceID
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsFalse(empireCanRetreat);
            Assert.IsNull(results);
            Assert.AreSame(combatPlanet, empireFleet.GetParentOfType<Planet>());
            Assert.IsNull(empireFleet.Movement);
        }

        [Test]
        public void ResolvePendingRetreat_FleetWithoutHyperdriveAndCarriedHyperdriveFighter_EvacuatesFighterAndDestroysFleet()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1);
            CapitalShip strandedShip = empireFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            strandedShip.StarfighterCapacity = 1;
            Starfighter fighter = new Starfighter
            {
                InstanceID = "carried-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            game.AttachNode(fighter, strandedShip);
            CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            PendingCombatResult pending = new SpaceCombatTickProcessor(manager)
                .ProcessTick(game)
                .OfType<PendingCombatResult>()
                .Single();
            bool empireCanRetreat =
                pending.AttackerOwnerInstanceID == "empire"
                    ? pending.AttackerCanRetreat
                    : pending.DefenderCanRetreat;
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsTrue(empireCanRetreat);
            Assert.IsNotNull(results);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(empireFleet.InstanceID));
            Assert.AreSame(empireHome, fighter.GetParentOfType<Planet>());
            Assert.IsNotNull(fighter.Movement);
            Assert.IsTrue(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(destruction => destruction.DestroyedObject == strandedShip)
            );
        }

        [Test]
        public void ResolvePendingRetreat_TwoFightersCompeteForOneRemoteCarrierBay_WithdrawsOnlyReservedFighter()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet recoveryPlanet, _) = CreatePlanet(game, "recovery");
            CreatePlanet(game, "alliance-home", owner: "alliance");
            Fleet strandedFleet = CreateFleet(
                game,
                "stranded-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            CapitalShip strandedShip = strandedFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            strandedShip.StarfighterCapacity = 2;
            Starfighter reservedFighter = new Starfighter
            {
                InstanceID = "reserved-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            Starfighter unreservedFighter = new Starfighter
            {
                InstanceID = "unreserved-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 1,
            };
            game.AttachNode(reservedFighter, strandedShip);
            game.AttachNode(unreservedFighter, strandedShip);
            Fleet recoveryFleet = CreateFleet(
                game,
                "recovery-fleet",
                "empire",
                recoveryPlanet,
                1,
                100,
                1
            );
            CapitalShip recoveryCarrier = recoveryFleet.GetChildren<CapitalShip>().Single();
            recoveryCarrier.StarfighterCapacity = 1;
            CreateFleet(game, "opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();

            Assert.AreSame(
                reservedFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(reservedFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, reservedFighter.GetParent());
            Assert.IsNotNull(reservedFighter.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(unreservedFighter.InstanceID));
            CollectionAssert.AreEquivalent(
                new ISceneNode[] { reservedFighter },
                combatResult.WithdrawnUnits
            );
            Assert.IsTrue(
                combatResult.FighterLosses.Any(loss =>
                    loss.Fighter == unreservedFighter && loss.SquadsAfter == 0
                )
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResolvePendingRetreat_MixedHyperdrives_MovesOnlyShipWithWorkingDrive(
            bool noInstalledDrive
        )
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet fleet = CreateFleet(game, "mixed-fleet", "empire", combatPlanet, 2, 100, 1);
            IReadOnlyList<CapitalShip> ships = fleet.GetChildren<CapitalShip>();
            CapitalShip withdrawingShip = ships[0];
            CapitalShip strandedShip = ships[1];
            withdrawingShip.Hyperdrive = 80;
            strandedShip.Hyperdrive = noInstalledDrive ? 0 : 80;
            if (!noInstalledDrive)
                foreach (Hyperdrive drive in strandedShip.Hyperdrives)
                    drive.CurrentHealth = 0;
            CreateFleet(game, "opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            Assert.IsFalse(MovementQueries.CanStartTravel(fleet, empireHome));
            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsNotNull(results, "Ships with working drives should be able to retreat.");
            SpaceCombatResult battle = GetCombatResult(results);
            CollectionAssert.AreEqual(new[] { withdrawingShip }, battle.WithdrawnUnits);
            Assert.AreSame(empireHome, fleet.GetParentOfType<Planet>());
            Assert.IsNotNull(fleet.Movement);
            Assert.AreSame(withdrawingShip, fleet.GetChildren<CapitalShip>().Single());
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(strandedShip.InstanceID));
        }

        [Test]
        public void ResolvePendingRetreat_OneFleetWithoutHyperdrive_DestroysStrandedFleet()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            Fleet strandedFleet = CreateFleet(
                game,
                "stranded-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            CapitalShip strandedShip = strandedFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            CreateFleet(game, "opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.AreSame(empireHome, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(strandedFleet.InstanceID));
            Assert.IsTrue(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(destruction => destruction.DestroyedObject == strandedShip)
            );
            Assert.IsEmpty(new SpaceCombatTickProcessor(manager).ProcessTick(game));
        }

        [Test]
        public void ResolvePendingRetreat_StrandedFleetCarriesNonHyperdriveFighter_DestroysFighter()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            CreateFleet(game, "retreating-fleet", "empire", combatPlanet, 1, 100, 1);
            Fleet strandedFleet = CreateFleet(
                game,
                "stranded-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            CapitalShip strandedShip = strandedFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            strandedShip.StarfighterCapacity = 1;
            Starfighter strandedFighter = new Starfighter
            {
                InstanceID = "stranded-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 0,
            };
            game.AttachNode(strandedFighter, strandedShip);
            CreateFleet(game, "opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");
            PublishMovementReactions(game, results);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(strandedFleet.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(strandedFighter.InstanceID));
            Assert.IsTrue(
                combatResult.FighterLosses.Any(loss =>
                    loss.Fighter == strandedFighter && loss.SquadsAfter == 0
                )
            );
            Assert.IsTrue(
                combatResult
                    .AttackingUnits.Concat(combatResult.DefendingUnits)
                    .Single(snapshot => snapshot.Unit.GetInstanceID() == strandedFighter.InstanceID)
                    .Destroyed
            );
        }

        [Test]
        public void ResolvePendingRetreat_OtherFleetHasRecoveryCapacity_RecoversStrandedFighter()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            CapitalShip recoveryCarrier = retreatingFleet.GetChildren<CapitalShip>().Single();
            recoveryCarrier.StarfighterCapacity = 1;
            Fleet strandedFleet = CreateFleet(
                game,
                "stranded-fleet",
                "empire",
                combatPlanet,
                1,
                100,
                1
            );
            CapitalShip strandedShip = strandedFleet.GetChildren<CapitalShip>().Single();
            strandedShip.Hyperdrive = 0;
            strandedShip.StarfighterCapacity = 1;
            Starfighter strandedFighter = new Starfighter
            {
                InstanceID = "stranded-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = 0,
            };
            game.AttachNode(strandedFighter, strandedShip);
            CreateFleet(game, "opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");
            PublishMovementReactions(game, results);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(strandedFleet.InstanceID));
            Assert.AreSame(empireHome, retreatingFleet.GetParentOfType<Planet>());
            Assert.IsNotNull(retreatingFleet.Movement);
            Assert.AreSame(
                strandedFighter,
                game.GetSceneNodeByInstanceID<Starfighter>(strandedFighter.InstanceID)
            );
            Assert.AreSame(recoveryCarrier, strandedFighter.GetParent());
            Assert.IsFalse(combatResult.FighterLosses.Any(loss => loss.Fighter == strandedFighter));
        }

        [Test]
        public void ResolvePendingRetreat_MultipleColocatedFleets_RetreatsEveryFleetAndReportsEveryShip()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat");
            (Planet empireHome, _) = CreatePlanet(game, "empireHome", owner: "empire");
            empireHome.PositionX = 100;
            CreatePlanet(game, "allianceHome", owner: "alliance");
            List<Fleet> retreatingFleets = new List<Fleet>
            {
                CreateFleet(game, "ef1", "empire", combatPlanet, 1, 100, 1),
                CreateFleet(game, "ef2", "empire", combatPlanet, 1, 100, 1),
            };
            Fleet opposingFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 1000, 100);
            HashSet<string> expectedRetreatingShipIds = retreatingFleets
                .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                .Select(ship => ship.InstanceID)
                .ToHashSet();
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePendingRetreat("empire");

            Assert.IsTrue(
                retreatingFleets.All(fleet =>
                    fleet.GetParentOfType<Planet>() == empireHome
                    && fleet.Movement != null
                    && !fleet.IsInCombat
                )
            );
            Assert.AreSame(combatPlanet, opposingFleet.GetParentOfType<Planet>());
            Assert.IsFalse(opposingFleet.IsInCombat);
            SpaceCombatResult combatResult = results.OfType<SpaceCombatResult>().Single();
            IEnumerable<CombatUnitSnapshot> retreatingSnapshots =
                combatResult.AttackerOwnerInstanceID == "empire"
                    ? combatResult.AttackingUnits
                    : combatResult.DefendingUnits;
            SpaceCombatResult.SideOutcome retreatingOutcome =
                combatResult.AttackerOwnerInstanceID == "empire"
                    ? combatResult.AttackerOutcome
                    : combatResult.DefenderOutcome;
            CollectionAssert.AreEquivalent(
                expectedRetreatingShipIds,
                retreatingSnapshots.Select(snapshot => snapshot.Unit.GetInstanceID())
            );
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, retreatingOutcome);
            Assert.IsFalse(HasHostileFleets(combatPlanet));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Resolve_LastShipDestroyed_OnlySurvivorsFaceCapture(bool fatal)
        {
            GameConfig config = TestConfig.Create();
            config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            config.DuelResolution.MinimumInjuryChance = 100;
            config.Assassination.KillProbability = fatal ? 100 : 0;
            GameRoot game = TestGame.Create(config);
            game.Random = new SequenceRNG();
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "battle" };
            Planet fallback = new()
            {
                InstanceID = "fallback",
                OwnerInstanceID = "alliance",
                IsColonized = true,
                PositionX = 100,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(fallback, sector);
            Fleet alliance = CreateFleet(
                game,
                "alliance-fleet",
                "alliance",
                planet,
                1,
                1,
                0,
                shieldRechargeRate: 0
            );
            CapitalShip allianceShip = alliance.GetChildren<CapitalShip>().Single();
            allianceShip.Hyperdrive = 0;
            Officer officer = new() { InstanceID = "officer", OwnerInstanceID = "alliance" };
            game.AttachNode(officer, allianceShip);
            Fleet empire = CreateFleet(game, "empire-fleet", "empire", planet, 1, 1000, 100);

            TryResolveCombat(MakeSpaceCombat(game), empire, alliance, out List<GameResult> results);
            Assert.IsTrue(
                results
                    .OfType<SpaceCombatResult>()
                    .SelectMany(result => result.Events)
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => result.DestroyedObject == allianceShip)
            );
            List<GameResult> settled = PublishMovementReactions(game, results);

            Assert.AreEqual(fatal, officer.IsKilled);
            Assert.AreEqual(!fatal, officer.IsCaptured);
            Assert.IsNull(officer.Movement);
            Assert.AreEqual(fatal ? 1 : 2, settled.OfType<OfficerInjuredResult>().Count());
            if (fatal)
            {
                Assert.IsEmpty(settled.OfType<OfficerCaptureStateResult>());
                Assert.AreSame(
                    officer,
                    settled.OfType<OfficerKilledResult>().Single().TargetOfficer
                );
                return;
            }

            var capture = settled.OfType<OfficerCaptureStateResult>().Single();
            Assert.AreSame(officer, capture.TargetOfficer);
            Assert.AreSame(planet, capture.Context);
            Assert.IsFalse(
                settled
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => result.GameObject == officer)
            );
        }

        [Test]
        public void Resolve_ShipDestroyedWithSurvivingShip_OfficerMovedToSurvivingShip()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            game.Random = new SequenceRNG();
            game.Config.Assassination.KillProbability = 0;
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });

            PlanetSector planetSector = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(planetSector, game.Galaxy);
            Planet planet = new Planet { InstanceID = "p1" };
            game.AttachNode(planet, planetSector);

            // Alliance fleet: two ships. Weak ship dies, strong ship survives.
            Fleet allianceFleet = new Fleet { InstanceID = "af1", OwnerInstanceID = "alliance" };
            CapitalShip weakShip = new CapitalShip
            {
                InstanceID = "weak",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1,
                CurrentHullStrength = 1,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
                WeaponRecharge = 2,
            };
            weakShip.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 1, 0, 0, 0, 100 });
            CapitalShip strongShip = new CapitalShip
            {
                InstanceID = "strong",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1000000,
                CurrentHullStrength = 1000000,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
                WeaponRecharge = 1,
            };
            strongShip.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new[] { 1000, 0, 0, 0, 100 }
            );
            allianceFleet.AddChild(weakShip);
            weakShip.SetParent(allianceFleet);
            allianceFleet.AddChild(strongShip);
            strongShip.SetParent(allianceFleet);
            game.AttachNode(allianceFleet, planet);

            Officer officer = new Officer { InstanceID = "han", OwnerInstanceID = "alliance" };
            game.AttachNode(officer, weakShip);

            // Overwhelming empire fleet destroys the weak ship.
            Fleet empireFleet = CreateFleet(
                game,
                "ef1",
                "empire",
                planet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            TryResolveCombat(
                MakeSpaceCombat(game),
                empireFleet,
                allianceFleet,
                out List<GameResult> results
            );
            PublishMovementReactions(game, results);

            Assert.AreSame(
                strongShip,
                officer.GetParent(),
                "Officer should be evacuated to the surviving ship"
            );
        }

        [Test]
        public void Resolve_LastShipDestroyed_OfficerEvacuatedToNearestFriendlyPlanet()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            game.Config.Assassination.KillProbability = 0;
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });

            PlanetSector sector1 = new PlanetSector { InstanceID = "sector1" };
            game.AttachNode(sector1, game.Galaxy);
            Planet combatPlanet = new Planet { InstanceID = "p1" };
            game.AttachNode(combatPlanet, sector1);

            PlanetSector sector2 = new PlanetSector { InstanceID = "sector2" };
            game.AttachNode(sector2, game.Galaxy);
            Planet alliancePlanet = new Planet
            {
                InstanceID = "p2",
                OwnerInstanceID = "alliance",
                IsColonized = true,
            };
            game.AttachNode(alliancePlanet, sector2);

            // Alliance fleet: single ship that is immediately destroyed.
            Fleet allianceFleet = new Fleet { InstanceID = "af1", OwnerInstanceID = "alliance" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship1",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1,
                CurrentHullStrength = 1,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            allianceFleet.AddChild(ship);
            ship.SetParent(allianceFleet);
            game.AttachNode(allianceFleet, combatPlanet);

            Officer officer = new Officer { InstanceID = "leia", OwnerInstanceID = "alliance" };
            game.AttachNode(officer, ship);

            Fleet empireFleet = CreateFleet(
                game,
                "ef1",
                "empire",
                combatPlanet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            TryResolveCombat(
                MakeSpaceCombat(game),
                empireFleet,
                allianceFleet,
                out List<GameResult> results
            );
            PublishMovementReactions(game, results);

            Assert.Contains(
                officer,
                alliancePlanet.GetChildren<Officer>().ToList(),
                "Officer should be evacuated to the nearest friendly planet"
            );
        }

        [Test]
        public void Resolve_LastShipDestroyedWithInactiveOfficer_EvacuatesWithoutActivating()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 0 } };
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });

            PlanetSector combatSector = new PlanetSector { InstanceID = "combat-sector" };
            Planet combatPlanet = new Planet { InstanceID = "combat-planet" };
            game.AttachNode(combatSector, game.Galaxy);
            game.AttachNode(combatPlanet, combatSector);

            PlanetSector fallbackSector = new PlanetSector { InstanceID = "fallback-sector" };
            Planet fallback = new Planet
            {
                InstanceID = "fallback",
                OwnerInstanceID = "alliance",
                IsColonized = true,
            };
            game.AttachNode(fallbackSector, game.Galaxy);
            game.AttachNode(fallback, fallbackSector);

            Fleet allianceFleet = new Fleet
            {
                InstanceID = "alliance-fleet",
                OwnerInstanceID = "alliance",
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "alliance-ship",
                OwnerInstanceID = "alliance",
                MaxHullStrength = 1,
                CurrentHullStrength = 1,
                ShieldRechargeRate = 0,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            allianceFleet.AddChild(ship);
            ship.SetParent(allianceFleet);
            game.AttachNode(allianceFleet, combatPlanet);
            Officer officer = new Officer
            {
                InstanceID = "inactive-officer",
                OwnerInstanceID = "alliance",
                IsEnabled = false,
            };
            game.AttachNode(officer, ship);

            Fleet empireFleet = CreateFleet(
                game,
                "empire-fleet",
                "empire",
                combatPlanet,
                1,
                1000,
                100,
                shieldRechargeRate: 0
            );
            TryResolveCombat(
                MakeSpaceCombat(game),
                empireFleet,
                allianceFleet,
                out List<GameResult> results
            );
            PublishMovementReactions(game, results);

            Assert.AreSame(
                officer,
                game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
            Assert.AreSame(fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.IsFalse(officer.IsEnabled);
        }

        [Test]
        public void ResolvePending_NoPendingEncounter_ThrowsInvalidOperationException()
        {
            SpaceCombatCommands commands = MakeSpaceCombat(CreateGame());

            Assert.Throws<InvalidOperationException>(() => commands.ResolvePending(true));
        }

        [Test]
        public void ResolvePendingRetreat_NoPendingEncounter_ThrowsInvalidOperationException()
        {
            SpaceCombatCommands commands = MakeSpaceCombat(CreateGame());

            Assert.Throws<InvalidOperationException>(() =>
                commands.ResolvePendingRetreat("empire")
            );
        }

        [Test]
        public void ResolvePending_ResolverThrows_RetainsPendingDecision()
        {
            (GameRoot game, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter(failResolution: true);

            Assert.Throws<InvalidOperationException>(() => commands.ResolvePending(true));

            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsFalse(empireFleet.IsInCombat);
            Assert.IsFalse(allianceFleet.IsInCombat);
            Assert.IsEmpty(new SpaceCombatTickProcessor(commands).ProcessTick(game));
        }

        [Test]
        public void ResolvePendingRetreat_UnrelatedFaction_KeepsPendingDecision()
        {
            (_, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter();

            List<GameResult> results = commands.ResolvePendingRetreat("unrelated");

            Assert.IsNull(results);
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsTrue(empireFleet.IsInCombat);
            Assert.IsTrue(allianceFleet.IsInCombat);
            Assert.IsNull(empireFleet.Movement);
            Assert.IsNull(allianceFleet.Movement);
        }

        [Test]
        public void ResolvePending_ManualResolutionWithoutSession_PreservesPendingEncounter()
        {
            (_, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter(failResolution: true);

            Assert.Throws<InvalidOperationException>(() => commands.ResolvePending(false));

            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsTrue(empireFleet.IsInCombat);
            Assert.IsTrue(allianceFleet.IsInCombat);
            Assert.AreEqual(100, empireFleet.GetChildren<CapitalShip>()[0].CurrentHullStrength);
            Assert.AreEqual(100, allianceFleet.GetChildren<CapitalShip>()[0].CurrentHullStrength);
        }

        [TestCase(1)]
        [TestCase(24)]
        public void ProcessTick_PlanetDestroyerWithdrawsWithoutEscort_RetainsCarriedSquadrons(
            int count
        )
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SystemRandomProvider(101);
            (Planet combat, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet home, _) = CreatePlanet(game, "home", owner: "empire");
            CreatePlanet(game, "enemy", owner: "alliance");
            Fleet fleet = CreateFleet(game, "station", "empire", combat, 1, 25000, 0);
            CapitalShip station = fleet.GetChildren<CapitalShip>().Single();
            station.TypeID = "planet-destroyer-type";
            station.CanDestroyPlanets = true;
            station.StarfighterCapacity = 24;
            CreateFleet(game, "attackers", "alliance", combat, 1, 100000, 500);
            List<Starfighter> squadrons = new();
            for (int i = 0; i < count; i++)
            {
                Starfighter fighter = new()
                {
                    InstanceID = "squadron-" + i,
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    LaserCannon = 1,
                    LaserRange = 100,
                    SublightSpeed = 8,
                };
                game.AttachNode(fighter, station);
                squadrons.Add(fighter);
            }
            var results = new SpaceCombatTickProcessor(MakeSpaceCombat(game)).ProcessTick(game);
            PublishMovementReactions(game, results);
            Assert.AreEqual(home.InstanceID, fleet.Movement?.DestinationPlanetInstanceID);
            Assert.AreSame(home, station.GetParentOfType<Planet>());
            foreach (Starfighter fighter in squadrons)
            {
                Assert.AreSame(station, fighter.GetParent());
                Assert.AreSame(
                    fighter,
                    game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID)
                );
                Assert.AreEqual(12, fighter.CurrentSquadronSize);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_TorpedoSquadronAgainstPlanetDestroyer_DestroysItUnlessAPlanetaryShieldProtectsIt(
            bool shielded
        )
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "empire");
            (Planet allianceHome, _) = CreatePlanet(game, "allianceHome", owner: "alliance");
            Fleet planetDestroyerFleet = CreateFleet(
                game,
                "ef1",
                "empire",
                combatPlanet,
                1,
                25000,
                0
            );
            CapitalShip planetDestroyer = planetDestroyerFleet.GetChildren<CapitalShip>().Single();
            planetDestroyer.TypeID = "planet-destroyer-type";
            planetDestroyer.CanDestroyPlanets = true;
            if (shielded)
            {
                combatPlanet.AddTestChild(
                    new Building
                    {
                        InstanceID = "planet-destroyer-shield",
                        OwnerInstanceID = "empire",
                        ManufacturingStatus = ManufacturingStatus.Complete,
                        ProtectedUnitTypeIDs = { "planet-destroyer-type" },
                    }
                );
            }

            Fleet strikeFleet = CreateFleet(game, "af1", "alliance", combatPlanet, 1, 100, 0);
            CapitalShip carrier = strikeFleet.GetChildren<CapitalShip>().Single();
            carrier.StarfighterCapacity = 1;
            carrier.Hyperdrive = 0;
            Starfighter torpedoSquadron = new Starfighter
            {
                InstanceID = "y-wing",
                OwnerInstanceID = "alliance",
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                ShieldStrength = 1,
                Hyperdrive = 1,
                SublightSpeed = 8,
                Torpedoes = 4,
                TorpedoRange = 7,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(torpedoSquadron, carrier);
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            IReadOnlyList<GameResult> results = new SpaceCombatTickProcessor(manager).ProcessTick(
                game
            );
            SpaceCombatResult result = results.OfType<SpaceCombatResult>().Single();

            bool planetDestroyerSurvived =
                game.GetSceneNodeByInstanceID<CapitalShip>(planetDestroyer.InstanceID) != null;
            Assert.AreEqual(shielded, planetDestroyerSurvived);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(carrier.InstanceID));
            Assert.AreSame(
                torpedoSquadron,
                game.GetSceneNodeByInstanceID<Starfighter>(torpedoSquadron.InstanceID)
            );
            Assert.AreSame(allianceHome, torpedoSquadron.GetParentOfType<Planet>());
            Assert.IsNotNull(torpedoSquadron.Movement);
            SpaceCombatResult.SideOutcome allianceOutcome =
                result.AttackerOwnerInstanceID == "alliance"
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, allianceOutcome);
            SpaceCombatResult.BattleOutcome expectedWinner =
                result.AttackerOwnerInstanceID == (shielded ? "empire" : "alliance")
                    ? SpaceCombatResult.BattleOutcome.Attacker
                    : SpaceCombatResult.BattleOutcome.Defender;
            Assert.AreEqual(expectedWinner, result.Winner);
        }

        [Test]
        public void TrySubmitResponse_UnarmedHumanSelectsAutomatic_WithdrawsHumanForce()
        {
            (GameRoot game, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter();
            CapitalShip empireShip = empireFleet.GetChildren<CapitalShip>().Single();
            CapitalShip allianceShip = allianceFleet.GetChildren<CapitalShip>().Single();
            empireShip.Components.Hardpoints.Clear();
            allianceShip.Components.Hardpoints.Clear();
            allianceShip.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new[] { 100, 0, 0, 0, 100 }
            );

            bool accepted = commands.TrySubmitResponse(
                empireFleet.OwnerInstanceID,
                retreat: false,
                out List<GameResult> results
            );

            Assert.IsTrue(accepted);
            SpaceCombatResult result = results.OfType<SpaceCombatResult>().Single();
            SpaceCombatResult.SideOutcome humanOutcome =
                result.AttackerOwnerInstanceID == empireFleet.OwnerInstanceID
                    ? result.AttackerOutcome
                    : result.DefenderOutcome;
            Assert.AreEqual(SpaceCombatResult.SideOutcome.Withdrawn, humanOutcome);
            Assert.AreEqual(1, result.IterationsCompleted);
            Assert.IsNotNull(empireFleet.Movement);
        }

        [Test]
        public void TryGetPendingCombat_GravityWellActivated_RefreshesRetreatAvailability()
        {
            (GameRoot game, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter(failResolution: true);
            Assert.IsTrue(commands.TryGetPendingCombat(out PendingCombatResult before));
            bool couldRetreat =
                before.AttackerOwnerInstanceID == empireFleet.OwnerInstanceID
                    ? before.AttackerCanRetreat
                    : before.DefenderCanRetreat;
            Assert.IsTrue(couldRetreat);
            allianceFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;
            game.CurrentTick = 42;

            Assert.IsTrue(commands.TryGetPendingCombat(out PendingCombatResult after));

            Assert.AreNotSame(before, after);
            Assert.IsFalse(
                after.AttackerOwnerInstanceID == empireFleet.OwnerInstanceID
                    ? after.AttackerCanRetreat
                    : after.DefenderCanRetreat
            );
            Assert.AreEqual(42, after.Tick);
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsNull(empireFleet.Movement);
        }

        [Test]
        public void BeginTacticalCombat_AuthoredEncounter_KeepsCampaignPendingAndUnitsUnchanged()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.AreEqual(2, battle.Units.Count);
            Assert.AreEqual(1000, attacker.CurrentHullStrength);
            Assert.IsTrue(attacker.GetParentOfType<Fleet>().IsInCombat);
            Assert.IsNotNull(game.ActiveBattle);
            Assert.AreEqual(
                battle.Units.Single(unit => unit.Side == CombatSide.Attacker).Unit.OwnerInstanceID,
                game.ActiveBattle.AttackingFactionIDs.Single()
            );
            Assert.AreEqual(
                battle.Units.Single(unit => unit.Side == CombatSide.Defender).Unit.OwnerInstanceID,
                game.ActiveBattle.DefendingFactionIDs.Single()
            );
            Assert.AreNotSame(attacker, game.ActiveBattle.GetCombatant(attacker.InstanceID).Unit);
        }

        [Test]
        public void BeginTacticalCombat_SixteenMatchingFighters_PreservesLeadersWhenSplittingBuckets()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            for (int index = 1; index <= 16; index++)
            {
                Starfighter fighter = new()
                {
                    InstanceID = $"split-fighter-{index}",
                    TypeID = "SFEM01",
                    OwnerInstanceID = attacker.OwnerInstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    SublightSpeed = 9,
                    Agility = 5,
                    LaserCannon = 5,
                    LaserRange = 12,
                };
                game.AttachNode(fighter, planet);
            }

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            TacticalCombatGroup[] groups = battle
                .Groups.Where(group => group.Side == battle.PlayerSide && group.IsFighterGroup)
                .OrderBy(group => group.ID)
                .ToArray();
            string[][] expected =
            {
                new[]
                {
                    "split-fighter-1",
                    "split-fighter-14",
                    "split-fighter-15",
                    "split-fighter-16",
                },
                new[]
                {
                    "split-fighter-2",
                    "split-fighter-7",
                    "split-fighter-8",
                    "split-fighter-9",
                },
                new[]
                {
                    "split-fighter-10",
                    "split-fighter-11",
                    "split-fighter-12",
                    "split-fighter-13",
                },
                new[]
                {
                    "split-fighter-3",
                    "split-fighter-4",
                    "split-fighter-5",
                    "split-fighter-6",
                },
            };
            Assert.AreEqual(expected.Length, groups.Length);
            for (int index = 0; index < expected.Length; index++)
            {
                Assert.AreEqual(index, groups[index].FighterCategory);
                CollectionAssert.AreEqual(
                    expected[index],
                    groups[index].Members.Select(unit => unit.InstanceID),
                    $"Fighter bucket {index}"
                );
            }
        }

        [Test]
        public void BeginTacticalCombat_MultiplePopulatedFighterBuckets_RegistersExistingCategoriesBeforeSplits()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            for (int index = 1; index <= 8; index++)
                CreateDeploymentFighter(
                    game,
                    planet,
                    attacker.OwnerInstanceID,
                    $"first-{index}",
                    "SFEM01"
                );
            CreateDeploymentFighter(
                game,
                planet,
                attacker.OwnerInstanceID,
                "third",
                "SFEM02",
                tacticalFormationSlot: 2
            );

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            TacticalCombatGroup[] groups = battle
                .Groups.Where(group => group.Side == battle.PlayerSide && group.IsFighterGroup)
                .OrderBy(group => group.ID)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { 0, 2, 1 },
                groups.Select(group => group.FighterCategory)
            );
            CollectionAssert.AreEqual(
                new[] { 1_000_011, 1_000_012, 1_000_013, 1_000_014 },
                battle
                    .Groups.Where(group => group.Side == battle.PlayerSide)
                    .Select(group => group.ID)
            );
            CollectionAssert.AreEqual(
                new[] { "first-1", "first-6", "first-7", "first-8" },
                groups[0].Members.Select(unit => unit.InstanceID)
            );
            CollectionAssert.AreEqual(
                new[] { "third" },
                groups[1].Members.Select(unit => unit.InstanceID)
            );
            CollectionAssert.AreEqual(
                new[] { "first-2", "first-3", "first-4", "first-5" },
                groups[2].Members.Select(unit => unit.InstanceID)
            );
            Assert.AreEqual("first-1", groups[0].PrimaryMember.InstanceID);
            Assert.AreEqual(0, groups[0].Formation.Position.X);
        }

        [Test]
        public void BeginTacticalCombat_SixteenMatchingCapitals_PartitionsCommandGroupsAtThreeLeaderPlanes()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Fleet extra = CreateFleet(
                game,
                "deployment",
                attacker.OwnerInstanceID,
                attacker.GetParentOfType<Planet>(),
                15,
                1000,
                0
            );
            CapitalShip[] ships = new[] { attacker }
                .Concat(extra.GetChildren<CapitalShip>())
                .ToArray();
            foreach (CapitalShip ship in ships)
                ConfigureDeploymentCapital(ship, 0, 0, 10, 20);

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            TacticalCombatGroup[] groups = battle
                .Groups.Where(group => group.Side == battle.PlayerSide && !group.IsFighterGroup)
                .OrderBy(group => group.ID)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { 5, 5, 6 },
                groups.Select(group => group.Members.Count)
            );
            CollectionAssert.AreEqual(
                new[] { 1_000_017, 1_000_018, 1_000_019 },
                groups.Select(group => group.ID)
            );
            CollectionAssert.AreEqual(
                new[] { ships[0].InstanceID, ships[5].InstanceID, ships[10].InstanceID },
                groups.Select(group => group.PrimaryMember.InstanceID)
            );
            CollectionAssert.AreEqual(
                new float[] { 0, 8, -8 },
                groups.Select(group => group.Formation.Position.Y)
            );
            CollectionAssert.AreEqual(
                new float[] { 0, 12, -12, 24, -24 },
                groups[0].Members.Select(unit => unit.Position.X)
            );
            foreach (TacticalCombatGroup group in groups)
            foreach (CombatUnit member in group.Members)
                Assert.AreEqual(group.Formation.Position.Y, member.Position.Y);
        }

        [Test]
        public void BeginTacticalCombat_ThreeCapitalWeaponClasses_AllocatesEightContiguousCommandPlanes()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Fleet extra = CreateFleet(
                game,
                "deployment",
                attacker.OwnerInstanceID,
                attacker.GetParentOfType<Planet>(),
                35,
                1000,
                0
            );
            CapitalShip[] ships = new[] { attacker }
                .Concat(extra.GetChildren<CapitalShip>())
                .ToArray();
            for (int index = 0; index < ships.Length; index++)
                ConfigureDeploymentCapital(
                    ships[index],
                    index is >= 4 and < 20 ? 10 : 0,
                    0,
                    index < 4 ? 10 : 0,
                    20
                );

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            TacticalCombatGroup[] groups = battle
                .Groups.Where(group => group.Side == battle.PlayerSide && !group.IsFighterGroup)
                .OrderBy(group => group.ID)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { 2, 2, 4, 4, 4, 4, 8, 8 },
                groups.Select(group => group.Members.Count)
            );
            CollectionAssert.AreEqual(
                new float[] { 0, 8, -8, 16, -16, 24, -24, 32 },
                groups.Select(group => group.Formation.Position.Y)
            );
            CollectionAssert.AreEqual(
                new[]
                {
                    ships[0].InstanceID,
                    ships[2].InstanceID,
                    ships[4].InstanceID,
                    ships[8].InstanceID,
                    ships[12].InstanceID,
                    ships[16].InstanceID,
                    ships[20].InstanceID,
                    ships[28].InstanceID,
                },
                groups.Select(group => group.PrimaryMember.InstanceID)
            );
        }

        [Test]
        public void BeginTacticalCombat_DamagedLongRangeCapital_KeepsScoredLeaderSeparateFromRegistryFirstMember()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Fleet extra = CreateFleet(
                game,
                "deployment",
                attacker.OwnerInstanceID,
                attacker.GetParentOfType<Planet>(),
                3,
                1000,
                0
            );
            CapitalShip[] ships = new[] { attacker }
                .Concat(extra.GetChildren<CapitalShip>())
                .ToArray();
            foreach (CapitalShip ship in ships)
                ConfigureDeploymentCapital(ship, 0, 0, 10, 10);
            ships[1].SetPrimaryWeaponRange(HardpointWeaponType.Turbolaser, 20);
            TacticalTestData.DamageComponents(ships[1], TacticalShipSystem.Weapons, 4);
            ships[0].SublightSpeed = 8;
            ships[2].SublightSpeed = 8;

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            TacticalCombatGroup[] groups = battle
                .Groups.Where(group => group.Side == battle.PlayerSide && !group.IsFighterGroup)
                .OrderBy(group => group.ID)
                .ToArray();
            CollectionAssert.AreEqual(
                new[] { ships[0].InstanceID, ships[1].InstanceID },
                groups[0].Members.Select(unit => unit.InstanceID)
            );
            Assert.AreEqual(ships[1].InstanceID, groups[0].PrimaryMember.InstanceID);
            CollectionAssert.AreEqual(
                new[] { ships[2].InstanceID, ships[3].InstanceID },
                groups[1].Members.Select(unit => unit.InstanceID)
            );
            Assert.AreEqual(12, groups[0].Members[0].Position.X);
            Assert.AreEqual(0, groups[0].PrimaryMember.Position.X);
        }

        [Test]
        public void BeginTacticalCombat_EmbarkedAdmiral_SeedsSupportedCommandBudgetBeforeUpdates()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Officer admiral = new()
            {
                InstanceID = "deployment-admiral",
                OwnerInstanceID = attacker.OwnerInstanceID,
                CurrentRank = OfficerRank.Admiral,
            };
            admiral.SetBaseRating(SkillRating.Leadership, 50);
            game.AttachNode(admiral, attacker);

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            CombatUnit unit = battle.Units.Single(candidate =>
                candidate.InstanceID == attacker.InstanceID
            );
            Assert.AreEqual(4, unit.CommandBudget);
            Assert.AreEqual(4, battle.GetSide(battle.PlayerSide).GetCommandBudget(false));
        }

        [Test]
        public void BeginTacticalCombat_CapitalLost_ReportsEveryAvailableDirectOfficerIncludingInjuredAndCaptured()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Officer available = new()
            {
                InstanceID = "available-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
            };
            Officer injured = new()
            {
                InstanceID = "injured-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
                InjuryPoints = 20,
            };
            Officer captured = new()
            {
                InstanceID = "captured-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
                CaptorInstanceID = "FNALL1",
            };
            Officer inTransit = new()
            {
                InstanceID = "moving-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
                Movement = new MovementState(new MovementLeg(5, default, null), null, null),
            };
            Officer disabled = new()
            {
                InstanceID = "disabled-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
                IsEnabled = false,
            };
            foreach (Officer officer in new[] { available, injured, captured, inTransit, disabled })
                game.AttachNode(officer, attacker);
            Planet origin = attacker.GetParentOfType<Planet>();
            game.AttachNode(
                new Officer
                {
                    InstanceID = "planet-passenger",
                    OwnerInstanceID = origin.OwnerInstanceID,
                },
                origin
            );
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit victim = battle.GetUnit(attacker.InstanceID);
            CombatUnit shooter = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
            string personnelClip = battle
                .Audio.GetClipPaths(battle.InstalledWeapons)
                .Single(clip => clip == "test-personnel-loss");
            int reports = 0;
            battle.Audio.Playback = (clip, _) =>
            {
                if (clip == personnelClip)
                    reports++;
                return null;
            };

            battle.Damage.ApplyHit(
                victim,
                HardpointWeaponType.Turbolaser,
                2000,
                1,
                1,
                new SystemRandomProvider(1),
                shooter.InstanceID
            );

            Assert.AreEqual(3, reports);
        }

        [Test]
        public void BeginTacticalCombat_TwoForwardMounts_ShareOneBattery()
        {
            (_, SpaceCombatCommands commands, CapitalShip attacker) = CreateTacticalEncounter();
            attacker.Components.Hardpoints.Add(
                new Hardpoint
                {
                    Banks = new()
                    {
                        new()
                        {
                            WeaponType = HardpointWeaponType.Turbolaser,
                            Projectile = new() { Damage = 12 },
                            Range = 20,
                        },
                    },
                }
            );
            int weaponStrength = attacker.GetWeaponStrength(
                HardpointWeaponType.Turbolaser,
                TacticalWeaponArc.Forward
            );

            Assert.IsTrue(commands.CanTakeCommand);
            TacticalCombatSession session = commands.BeginTacticalCombat();
            CombatUnit unit = session.GetUnit(attacker.InstanceID);

            Assert.AreEqual(
                weaponStrength,
                unit.GetWeaponStrength(TacticalWeaponArc.Forward, HardpointWeaponType.Turbolaser)
            );
            Assert.AreEqual(2, unit.GetHardpointsFacing(TacticalWeaponArc.Forward).Count);
        }

        [Test]
        public void BeginTacticalCombat_ShipWithoutArtwork_DeploysItsAuthoredGeometry()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            attacker.TypeID = "custom-ship";
            attacker.MovementCollision = new MovementCollision
            {
                Cylinder = new() { Diameter = 14 },
            };

            Assert.IsTrue(commands.CanTakeCommand);
            TacticalCombatSession session = commands.BeginTacticalCombat();

            Assert.AreEqual(7, session.GetUnit(attacker.InstanceID).CollisionRadius);
            Assert.IsNotNull(game.ActiveBattle.GetCombatant(attacker.InstanceID));
        }

        [Test]
        public void BeginTacticalCombat_ReportCaptureFails_AllowsPreparingPendingEncounterAgain()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Officer officer = new OfficerWithoutReportCopy
            {
                InstanceID = "uncopyable-passenger",
                OwnerInstanceID = attacker.OwnerInstanceID,
            };
            game.AttachNode(officer, attacker);

            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                commands.BeginTacticalCombat()
            );

            Assert.AreEqual("The passenger cannot be copied for the report.", error.Message);
            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsNull(commands.ActiveTacticalCombat);
            Assert.IsNull(game.ActiveBattle);
            game.DeleteNode(officer);
            Assert.AreSame(commands.BeginTacticalCombat(), commands.ActiveTacticalCombat);
            Assert.IsNotNull(game.ActiveBattle);
        }

        [Test]
        public void CancelTacticalPreparation_UnstartedEncounter_AllowsPreparingPendingEncounterAgain()
        {
            (GameRoot game, SpaceCombatCommands commands, _) = CreateTacticalEncounter();
            TacticalCombatSession prepared = commands.BeginTacticalCombat();

            commands.CancelTacticalPreparation(prepared);

            Assert.IsTrue(commands.HasPendingDecision);
            Assert.IsNull(game.ActiveBattle);
            TacticalCombatSession retried = commands.BeginTacticalCombat();
            Assert.AreNotSame(prepared, retried);
            CollectionAssert.AreEqual(
                prepared.Units.Select(unit => unit.InstanceID),
                retried.Units.Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void CancelTacticalPreparation_StartedEncounter_PreservesActiveEncounter()
        {
            (_, SpaceCombatCommands commands, _) = CreateTacticalEncounter();
            TacticalCombatSession prepared = commands.BeginTacticalCombat();
            for (int frame = 0; frame < 300 && prepared.SystemTime == 3; frame++)
                prepared.Advance(50);
            Assert.Greater(prepared.SystemTime, 3);

            Assert.Throws<InvalidOperationException>(() =>
                commands.CancelTacticalPreparation(prepared)
            );

            Assert.IsTrue(commands.HasPendingDecision);
            Assert.Throws<InvalidOperationException>(() => commands.BeginTacticalCombat());
        }

        [Test]
        public void CompleteTacticalCombat_UnfinishedEncounter_PreservesPendingDecision()
        {
            (_, SpaceCombatCommands commands, _) = CreateTacticalEncounter();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.Throws<InvalidOperationException>(() => commands.CompleteTacticalCombat(battle));
            Assert.IsTrue(commands.HasPendingDecision);
        }

        [Test]
        public void CompleteTacticalCombat_FinishedEncounter_CommitsLossesAndClearsPendingState()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit target = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
            battle.SetTarget(
                battle.Groups.Single(group => group.Side == battle.PlayerSide),
                target
            );
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(
                battle.IsComplete,
                string.Join(
                    "; ",
                    battle.Units.Select(unit =>
                        $"{unit.InstanceID}: hull={unit.Hull}, position={unit.Position}, state={unit.Status}"
                    )
                )
            );
            IReadOnlyList<GameResult> results = commands.CompleteTacticalCombat(battle);
            SpaceCombatResult combat = results.OfType<SpaceCombatResult>().Single();
            Assert.IsTrue(combat.IsTacticalCombat);
            Assert.IsFalse(commands.HasPendingDecision);
            Assert.IsNull(game.ActiveBattle);
            Assert.IsFalse(attacker.GetParentOfType<Fleet>().IsInCombat);
            Assert.AreEqual(
                1,
                TacticalTestData.ComponentDamage(attacker, TacticalShipSystem.Weapons)
            );
            Assert.AreEqual(
                0,
                combat
                    .ShipDamage.Single(damage => damage.Ship.OwnerInstanceID == "FNALL1")
                    .HullAfter
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteTacticalCombat_DestroyedShipOfficer_OnlySurvivorsFaceCapture(bool fatal)
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            game.Random = new SequenceRNG();
            game.Config.ProbabilityTables.Mission.Foil = new() { { -1000, 100 } };
            game.Config.ProbabilityTables.Mission.Evasion = new() { { -1000, 0 } };
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.Assassination.KillProbability = fatal ? 100 : 0;
            (Planet recoveryPlanet, _) = CreatePlanet(
                game,
                "tactical-alliance-recovery",
                owner: "FNALL1"
            );
            recoveryPlanet.PositionX = 100;
            CapitalShip enemy = attacker
                .GetParentOfType<Planet>()
                .GetChildren<Fleet>()
                .Single(fleet => fleet.OwnerInstanceID == "FNALL1")
                .GetChildren<CapitalShip>()
                .Single();
            Officer officer = new() { InstanceID = "enemy-officer", OwnerInstanceID = "FNALL1" };
            game.AttachNode(officer, enemy);
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.SetTarget(
                battle.Groups.Single(group => group.Side == battle.PlayerSide),
                battle.Units.Single(unit => unit.Side != battle.PlayerSide)
            );
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            Assert.AreEqual(0, officer.InjuryPoints);
            Assert.IsFalse(officer.IsKilled);
            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(enemy, officer.GetParent());

            List<GameResult> results = commands.CompleteTacticalCombat(battle);
            List<GameResult> settled = PublishMovementReactions(game, results);

            Assert.AreEqual(fatal, officer.IsKilled);
            Assert.AreEqual(!fatal, officer.IsCaptured);
            Assert.IsNull(officer.Movement);
            Assert.AreEqual(fatal ? 1 : 2, settled.OfType<OfficerInjuredResult>().Count());
            if (fatal)
            {
                Assert.IsEmpty(settled.OfType<OfficerCaptureStateResult>());
                Assert.AreSame(
                    officer,
                    settled.OfType<OfficerKilledResult>().Single().TargetOfficer
                );
                return;
            }

            var capture = settled.OfType<OfficerCaptureStateResult>().Single();
            Assert.AreSame(officer, capture.TargetOfficer);
            Assert.AreSame(attacker.GetParentOfType<Planet>(), capture.Context);
            Assert.IsFalse(
                settled
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => result.GameObject == officer)
            );
        }

        [Test]
        public void CompleteTacticalCombat_ImmediateResult_ContinuesFromImportedDamageAndPublishesOneResult()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Fleet fleet = attacker.GetParentOfType<Fleet>();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.GetUnit(attacker.InstanceID).ApplyHullLoss(100);
            Assert.AreEqual(1000, attacker.CurrentHullStrength);
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);

            List<GameResult> results = commands.CompleteTacticalCombat(battle);

            SpaceCombatResult combat = results.OfType<SpaceCombatResult>().Single();
            Assert.IsTrue(combat.IsTacticalCombat);
            ShipDamageResult damage = combat.ShipDamage.Single(item => item.Ship == attacker);
            Assert.AreEqual(battle.PlayerSide, combat.WinningSide);
            Assert.AreEqual(1000, damage.HullBefore);
            Assert.AreEqual(900, damage.HullAfter);
            Assert.AreEqual(900, attacker.CurrentHullStrength);
            Assert.AreEqual(
                1,
                TacticalTestData.ComponentDamage(attacker, TacticalShipSystem.Weapons)
            );
            Assert.AreEqual(
                100,
                combat
                    .Events.OfType<GameObjectDamagedResult>()
                    .Where(item => ReferenceEquals(item.GameObject, attacker))
                    .Sum(item => item.DamageValue)
            );
            List<CombatUnitSnapshot> playerSnapshots =
                combat.AttackerOwnerInstanceID == attacker.OwnerInstanceID
                    ? combat.AttackingUnits
                    : combat.DefendingUnits;
            CombatUnitSnapshot snapshot = playerSnapshots.Single(item =>
                item.Unit.GetInstanceID() == attacker.InstanceID
            );
            Assert.IsTrue(snapshot.Damaged);
            Assert.IsFalse(snapshot.Destroyed);
            Assert.AreEqual(1000, ((CapitalShip)snapshot.Unit).CurrentHullStrength);
            Assert.IsFalse(commands.HasPendingDecision);
            Assert.IsFalse(fleet.IsInCombat);
            Assert.AreSame(
                attacker,
                game.GetSceneNodeByInstanceID<CapitalShip>(attacker.InstanceID)
            );
            Assert.Throws<InvalidOperationException>(() => commands.CompleteTacticalCombat(battle));
        }

        [Test]
        public void CompleteTacticalCombat_ImmediateResultAfterShipLoss_PreservesBothPhasesAndOneBlockadeTransition()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            planet.OwnerInstanceID = "FNALL1";
            CapitalShip first = planet
                .GetChildren<CapitalShip>(recursive: true)
                .Single(ship => ship.OwnerInstanceID != attacker.OwnerInstanceID);
            CapitalShip second = (CapitalShip)first.CreateCopy();
            second.InstanceID = "second-tactical-defender";
            game.AttachNode(second, first.GetParent());
            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, planet));
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit casualty = battle.GetUnit(first.InstanceID);
            casualty.Destroy();
            casualty.Status = CombatUnitStatus.Destroyed;
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);

            List<GameResult> results = commands.CompleteTacticalCombat(battle);

            SpaceCombatResult combat = results.OfType<SpaceCombatResult>().Single();
            CollectionAssert.AreEquivalent(
                new[] { first, second },
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Select(item => item.DestroyedObject)
                    .OfType<CapitalShip>()
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(first.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(second.InstanceID));
            List<CombatUnitSnapshot> enemySnapshots =
                combat.AttackerOwnerInstanceID == first.OwnerInstanceID
                    ? combat.AttackingUnits
                    : combat.DefendingUnits;
            foreach (CapitalShip ship in new[] { first, second })
            {
                ShipDamageResult damage = combat.ShipDamage.Single(item => item.Ship == ship);
                Assert.AreEqual(10, damage.HullBefore);
                Assert.AreEqual(0, damage.HullAfter);
                CombatUnitSnapshot snapshot = enemySnapshots.Single(item =>
                    item.Unit.GetInstanceID() == ship.InstanceID
                );
                Assert.IsTrue(snapshot.Destroyed);
                Assert.AreEqual(10, ((CapitalShip)snapshot.Unit).CurrentHullStrength);
            }
            Assert.AreEqual(2, enemySnapshots.Count);
            Assert.AreSame(
                combat.Events.OfType<BlockadeChangedResult>().Single(),
                results.OfType<BlockadeChangedResult>().Single()
            );
            Assert.IsTrue(BlockadeQueries.IsBlockaded(null, planet));
            Assert.AreEqual(battle.PlayerSide, combat.WinningSide);
        }

        [Test]
        public void CompleteTacticalCombat_ImmediateResultDestroysRecoveredCarrier_ReportsFinalFighterLossAndNoStaleHost()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            CapitalShip carrier = planet
                .GetChildren<CapitalShip>(recursive: true)
                .Single(ship => ship.OwnerInstanceID != attacker.OwnerInstanceID);
            carrier.StarfighterCapacity = 1;
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "continuation-fighter";
            fighter.OwnerInstanceID = carrier.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            fighter.Hyperdrive = 0;
            fighter.LaserCannon = 0;
            fighter.Torpedoes = 0;
            game.AttachNode(fighter, carrier);
            int originalSquads = fighter.CurrentSquadronSize;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit unit = battle.GetUnit(fighter.InstanceID);
            Assert.AreEqual(CombatUnitStatus.Docked, unit.Status);
            unit.ApplyHullLoss(8);
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);
            Assert.AreEqual(
                carrier.InstanceID,
                battle.CaptureResult().FighterRecovery.Single().Carrier?.InstanceID
            );

            SpaceCombatResult combat = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            FighterLossResult loss = combat.FighterLosses.Single(item => item.Fighter == fighter);
            Assert.AreEqual(originalSquads, loss.SquadsBefore);
            Assert.AreEqual(0, loss.SquadsAfter);
            Assert.IsNull(combat.FighterRecovery.Single(item => item.Fighter == fighter).Carrier);
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(carrier.InstanceID));
            List<CombatUnitSnapshot> enemySnapshots =
                combat.AttackerOwnerInstanceID == fighter.OwnerInstanceID
                    ? combat.AttackingUnits
                    : combat.DefendingUnits;
            CombatUnitSnapshot snapshot = enemySnapshots.Single(item =>
                item.Unit.GetInstanceID() == fighter.InstanceID
            );
            Assert.IsTrue(snapshot.Destroyed);
            Assert.AreEqual(originalSquads, ((Starfighter)snapshot.Unit).CurrentSquadronSize);
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void CompleteTacticalCombat_ImmediateResultWithAirborneFighter_RecoversToFriendlyCarrier(
            bool destroyOpponentBeforeSwitch,
            bool destroyLaunchCarrierBeforeSwitch
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip carrier) =
                CreateTacticalEncounter();
            Planet planet = carrier.GetParentOfType<Planet>();
            planet.OwnerInstanceID = "FNALL1";
            carrier.StarfighterCapacity = 1;
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "airborne-continuation-fighter";
            fighter.OwnerInstanceID = carrier.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            game.AttachNode(fighter, carrier);
            CapitalShip recoveryCarrier = carrier;
            if (destroyLaunchCarrierBeforeSwitch)
            {
                recoveryCarrier = (CapitalShip)carrier.CreateCopy();
                recoveryCarrier.InstanceID = "replacement-carrier";
                game.AttachNode(recoveryCarrier, carrier.GetParent());
            }

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            TacticalCombatGroup group = battle.GetGroup(battle.GetUnit(carrier.InstanceID));
            battle.SetOrder(group, TacticalCombatOrder.HoldFire);
            CombatUnit fighterUnit = battle.GetUnit(fighter.InstanceID);
            for (
                int frame = 0;
                frame < 1000 && fighterUnit.Status == CombatUnitStatus.Docked;
                frame++
            )
                battle.Advance(50);
            Assert.AreEqual(CombatUnitStatus.Active, fighterUnit.Status);
            if (destroyOpponentBeforeSwitch)
            {
                CombatUnit opponent = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
                opponent.Destroy();
                opponent.Status = CombatUnitStatus.Destroyed;
            }
            if (destroyLaunchCarrierBeforeSwitch)
            {
                CombatUnit launchCarrier = battle.GetUnit(carrier.InstanceID);
                launchCarrier.Destroy();
                launchCarrier.Status = CombatUnitStatus.Destroyed;
            }
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(!destroyOpponentBeforeSwitch, result.IterationsCompleted > 0);
            Assert.AreSame(recoveryCarrier, fighter.GetParent());
            CollectionAssert.DoesNotContain(planet.GetChildren<Starfighter>(), fighter);
            if (destroyLaunchCarrierBeforeSwitch)
                Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(carrier.InstanceID));
            Assert.AreSame(
                recoveryCarrier,
                result.FighterRecovery.Single(recovery => recovery.Fighter == fighter).Carrier
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteTacticalCombat_IncomingSquadronReservesLastBay_PreservesItsOrder(
            bool withdraw
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip carrier) =
                CreateTacticalEncounter();
            Planet planet = carrier.GetParentOfType<Planet>();
            planet.OwnerInstanceID = carrier.OwnerInstanceID;
            Planet fallback = CreatePlanet(
                game,
                "friendly-fallback",
                carrier.OwnerInstanceID
            ).Item1;
            carrier.StarfighterCapacity = 1;
            Starfighter arriving = TacticalTestData.CreateFighter();
            Starfighter local = TacticalTestData.CreateFighter();
            arriving.InstanceID = "inbound";
            local.InstanceID = "local";
            foreach (Starfighter fighter in new[] { arriving, local })
            {
                fighter.OwnerInstanceID = carrier.OwnerInstanceID;
                fighter.ManufacturingStatus = ManufacturingStatus.Complete;
                fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
                fighter.Hyperdrive = 1;
            }
            arriving.Movement = TestMovement.Create(transitTicks: 4);
            var order = arriving.Movement;
            game.AttachNode(arriving, carrier);
            game.AttachNode(local, planet);

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            if (withdraw)
                FinishWithdrawal(battle);
            else
            {
                CombatUnit enemy = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
                enemy.Destroy();
                enemy.Status = CombatUnitStatus.Destroyed;
                for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                    battle.Advance(50);
                Assert.IsTrue(battle.IsComplete);
            }
            commands.CompleteTacticalCombat(battle);

            Assert.AreSame(carrier, arriving.GetParent());
            Assert.AreSame(order, arriving.Movement);
            Assert.AreSame(withdraw ? fallback : planet, local.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteTacticalCombat_WithdrawalWithStrandedCarrier_UsesMobileBay(
            bool mobileFirst
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip first) =
                CreateTacticalEncounter();
            Planet planet = first.GetParentOfType<Planet>();
            planet.OwnerInstanceID = first.OwnerInstanceID;
            CreatePlanet(game, "friendly-fallback", first.OwnerInstanceID);
            first.StarfighterCapacity = 1;
            first.DamageControl = 0;
            CapitalShip second = (CapitalShip)first.CreateCopy();
            second.InstanceID = "second";
            game.AttachNode(second, first.GetParent());
            CapitalShip stranded = mobileFirst ? second : first;
            CapitalShip mobile = mobileFirst ? first : second;
            foreach (Hyperdrive drive in stranded.Hyperdrives)
                drive.CurrentHealth = 0;
            Starfighter local = TacticalTestData.CreateFighter();
            local.InstanceID = "dependent";
            local.OwnerInstanceID = first.OwnerInstanceID;
            local.ManufacturingStatus = ManufacturingStatus.Complete;
            local.CurrentSquadronSize = local.MaxSquadronSize;
            local.Hyperdrive = 0;
            local.BackupHyperdrive = 0;
            game.AttachNode(local, planet);

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.SetAutomated(CombatSide.Attacker, false);
            battle.SetAutomated(CombatSide.Defender, false);
            FinishWithdrawal(battle);
            commands.CompleteTacticalCombat(battle);

            Assert.AreSame(mobile, local.GetParent());
            Assert.AreEqual(local.MaxSquadronSize, local.CurrentSquadronSize);
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void CompleteTacticalCombat_ContestedRecoveryBay_ReservesItForCarrierDependentFighter(
            bool mobileFirst,
            bool immediate
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip carrier) =
                CreateTacticalEncounter();
            carrier.GetParentOfType<Planet>().OwnerInstanceID = "FNALL1";
            Planet fallback = CreatePlanet(
                game,
                "friendly-fallback",
                carrier.OwnerInstanceID
            ).Item1;
            carrier.StarfighterCapacity = 2;
            CapitalShip replacement = (CapitalShip)carrier.CreateCopy();
            replacement.InstanceID = "single-bay-replacement";
            replacement.StarfighterCapacity = 1;
            game.AttachNode(replacement, carrier.GetParent());
            Starfighter mobile = TacticalTestData.CreateFighter();
            Starfighter dependent = TacticalTestData.CreateFighter();
            mobile.InstanceID = "mobile-fighter";
            dependent.InstanceID = "dependent-fighter";
            mobile.Hyperdrive = 1;
            dependent.Hyperdrive = 0;
            foreach (
                Starfighter fighter in mobileFirst
                    ? new[] { mobile, dependent }
                    : new[] { dependent, mobile }
            )
            {
                fighter.OwnerInstanceID = carrier.OwnerInstanceID;
                fighter.ManufacturingStatus = ManufacturingStatus.Complete;
                fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
                fighter.LaserCannon = 0;
                fighter.Torpedoes = 0;
                game.AttachNode(fighter, carrier);
            }

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit launchCarrier = battle.GetUnit(carrier.InstanceID);
            battle.SetOrder(battle.GetGroup(launchCarrier), TacticalCombatOrder.HoldFire);
            CombatUnit mobileUnit = battle.GetUnit(mobile.InstanceID);
            CombatUnit dependentUnit = battle.GetUnit(dependent.InstanceID);
            for (
                int frame = 0;
                frame < 1000
                    && (
                        mobileUnit.Status == CombatUnitStatus.Docked
                        || dependentUnit.Status == CombatUnitStatus.Docked
                    );
                frame++
            )
                battle.Advance(50);
            Assert.AreEqual(CombatUnitStatus.Active, mobileUnit.Status);
            Assert.AreEqual(CombatUnitStatus.Active, dependentUnit.Status);
            CombatUnit enemy = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
            enemy.Destroy();
            enemy.Status = CombatUnitStatus.Destroyed;
            launchCarrier.Destroy();
            launchCarrier.Status = CombatUnitStatus.Destroyed;
            if (immediate)
            {
                Assert.IsTrue(battle.RequestImmediateResult());
                battle.Advance(0);
            }
            else
            {
                for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                    battle.Advance(50);
                Assert.IsTrue(battle.IsComplete);
            }

            commands.CompleteTacticalCombat(battle);

            Assert.AreSame(replacement, dependent.GetParent());
            Assert.AreSame(fallback, mobile.GetParentOfType<Planet>());
        }

        [TestCase(2000)]
        [TestCase(1000)]
        public void CompleteTacticalCombat_LateCapitalDriveHit_CommitsExactlyOnce(
            int remainingEndingMilliseconds
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip ship) =
                CreateTacticalEncounter();
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { ComponentID = "primary-drive", Rating = 80 },
                new Hyperdrive { ComponentID = "backup-drive", Rating = 120 },
            };
            ship.DamageControl = 0;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit survivor = battle.GetUnit(ship.InstanceID);
            CombatUnit enemy = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
            battle.SetOrder(battle.GetGroup(survivor), TacticalCombatOrder.HoldFire);
            enemy.Destroy();
            enemy.Status = CombatUnitStatus.Destroyed;

            for (int frame = 0; frame < 500 && !battle.IsComplete; frame++)
            {
                battle.Advance(50);
                if (battle.IsComplete)
                    break;
                commands.CaptureTacticalCombat();
                if (
                    game.ActiveBattle.Resume.EndingMillisecondsRemaining
                    == remainingEndingMilliseconds
                )
                    break;
            }
            Assert.AreEqual(
                remainingEndingMilliseconds,
                game.ActiveBattle.Resume.EndingMillisecondsRemaining
            );
            survivor.RestorePools(survivor.Hull, 0);
            battle.Damage.ApplyHit(
                survivor,
                HardpointWeaponType.Turbolaser,
                1,
                1,
                1,
                new FixedRandomProvider(new[] { 0.999 }),
                enemy.InstanceID
            );

            for (int frame = 0; frame < 100 && !battle.IsComplete; frame++)
                battle.Advance(50);
            commands.CompleteTacticalCombat(battle);

            Assert.AreEqual(0, ship.Components.GetDrive(0).CurrentHealth);
            Assert.AreEqual(120, ship.GetOperationalHyperdrive());
        }

        [Test]
        public void CompleteTacticalCombat_UnchangedHull_EmitsNoHullDamageEvent()
        {
            (_, SpaceCombatCommands commands, _) = CreateTacticalEncounter();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit target = battle.Units.Single(unit => unit.Side != battle.PlayerSide);
            battle.SetTarget(
                battle.Groups.Single(group => group.Side == battle.PlayerSide),
                target
            );
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.IsNotEmpty(result.Events.OfType<GameObjectDamagedResult>());
            Assert.IsTrue(
                result
                    .Events.OfType<GameObjectDamagedResult>()
                    .All(damage => damage.DamageValue > 0)
            );
        }

        [Test]
        public void CompleteTacticalCombat_BothDrivesLostOnDeparture_DestroysLastShipAndRemovesFleet()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip ship) =
                CreateTacticalEncounter();
            CreatePlanet(game, "withdrawal-home", "FNEMP1");
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = ship.Hyperdrive },
                new Hyperdrive { Rating = 2 },
            };
            Fleet fleet = ship.GetParentOfType<Fleet>();
            ship.ClearPrimaryWeaponDamage();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            CombatUnit escaped = battle.GetUnit(ship.InstanceID);
            Assert.IsTrue(battle.HasDeparted(escaped));
            foreach (Hyperdrive drive in ((CapitalShip)escaped.Unit).Hyperdrives)
                drive.CurrentHealth = 0;

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.IsEmpty(result.WithdrawnUnits);
            Assert.IsEmpty(result.WithdrawnUnitInstanceIDs);
            Assert.AreEqual(
                SpaceCombatResult.SideOutcome.Destroyed,
                result.GetOutcome(battle.PlayerSide)
            );
            Assert.IsNull(result.AttackerRetreatPlanetInstanceID);
            Assert.IsNull(result.DefenderRetreatPlanetInstanceID);
            Assert.AreEqual(SpaceCombatResult.OpposingSide(battle.PlayerSide), result.WinningSide);
            Assert.Zero(result.ShipDamage.Single(damage => damage.Ship == ship).HullAfter);
            Assert.IsTrue(
                result
                    .AttackingUnits.Concat(result.DefendingUnits)
                    .Single(snapshot => snapshot.Unit.InstanceID == ship.InstanceID)
                    .Destroyed
            );
            Assert.AreEqual(
                1,
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Count(item => item.DestroyedObject == ship)
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(ship.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID));
            Assert.IsNull(fleet.Movement);
        }

        [Test]
        public void CompleteTacticalCombat_BackupDriveSurvives_MovesTheFleet()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip ship) =
                CreateTacticalEncounter();
            (Planet destination, _) = CreatePlanet(game, "withdrawal-home", "FNEMP1");
            Fleet fleet = ship.GetParentOfType<Fleet>();
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = ship.Hyperdrive },
                new Hyperdrive { Rating = 2 },
            };
            ship.ClearPrimaryWeaponDamage();
            ship.DamageControl = 0;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit combatant = battle.GetUnit(ship.InstanceID);
            TacticalCombatDamage.ApplyComponentEvent(
                combatant,
                TacticalShipSystem.Hyperdrive,
                false
            );
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(2, ship.GetOperationalHyperdrive());
            CollectionAssert.AreEqual(new[] { ship }, result.WithdrawnUnits);
            Assert.AreEqual(destination.InstanceID, fleet.Movement?.DestinationPlanetInstanceID);
        }

        [Test]
        public void CompleteTacticalCombat_DriveDisabledDuringWithdrawal_MovesOnlyMobileShip()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip damaged) =
                CreateTacticalEncounter();
            (Planet destination, _) = CreatePlanet(game, "withdrawal-home", "FNEMP1");
            Fleet fleet = damaged.GetParentOfType<Fleet>();
            damaged.DamageControl = 0;
            damaged.ClearPrimaryWeaponDamage();
            CapitalShip companion = (CapitalShip)damaged.CreateCopy();
            companion.InstanceID = "withdrawal-companion";
            game.AttachNode(companion, fleet);

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit damagedCombatant = battle.GetUnit(damaged.InstanceID);
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (
                int frame = 0;
                frame < 6000
                    && !battle.IsComplete
                    && damagedCombatant.Status != CombatUnitStatus.EnteringHyperspace;
                frame++
            )
                battle.Advance(50);
            Assert.AreEqual(CombatUnitStatus.EnteringHyperspace, damagedCombatant.Status);
            TacticalCombatDamage.ApplyComponentEvent(
                damagedCombatant,
                TacticalShipSystem.Hyperdrive,
                isRepair: false
            );
            Assert.Zero(((CapitalShip)damagedCombatant.Unit).GetOperationalHyperdrive());

            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            CollectionAssert.AreEqual(new[] { companion }, result.WithdrawnUnits);
            CollectionAssert.AreEqual(
                new[] { companion.InstanceID },
                result.WithdrawnUnitInstanceIDs
            );
            Assert.AreEqual(
                SpaceCombatResult.SideOutcome.Withdrawn,
                result.GetOutcome(battle.PlayerSide)
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(damaged.InstanceID));
            Assert.IsTrue(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(item => item.DestroyedObject == damaged)
            );
            Assert.Greater(companion.GetOperationalHyperdrive(), 0);
            Assert.AreSame(fleet, companion.GetParentOfType<Fleet>());
            Assert.AreEqual(destination.InstanceID, fleet.Movement?.DestinationPlanetInstanceID);
        }

        [TestCase(2, null)]
        [TestCase(1, 0)]
        public void CompleteTacticalCombat_WithdrawalWithOneRemoteBay_OnlyReportsReservedDepartures(
            int fighterCount,
            int? localBays
        )
        {
            var scenario = CreateTacticalWithdrawalScenario(fighterCount, 1, localBays);
            TacticalCombatSession battle = scenario.Battle;
            FinishWithdrawal(battle);
            var participants = scenario.Fighters.Cast<ISceneNode>().ToList();
            if (scenario.LocalShip != null)
                participants.Add(scenario.LocalShip);
            CollectionAssert.AreEquivalent(
                participants.Select(unit => unit.InstanceID),
                battle.CaptureResult().WithdrawnUnitInstanceIDs
            );

            SpaceCombatResult result = scenario
                .Commands.CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();
            Starfighter survivor = (Starfighter)result.WithdrawnUnits.Single();
            Assert.AreSame(scenario.RemoteCarrier, survivor.GetParent());
            Assert.IsNotNull(survivor.Movement);
            CollectionAssert.AreEqual(
                new[] { survivor.InstanceID },
                result.WithdrawnUnitInstanceIDs
            );
            Assert.AreEqual(
                scenario.RemoteCarrier.GetParentOfType<Planet>().InstanceID,
                result.DefenderRetreatPlanetInstanceID
            );
            ISceneNode loss = participants.Single(unit => unit != survivor);
            Assert.IsNull(scenario.Game.GetSceneNodeByInstanceID<ISceneNode>(loss.InstanceID));
            Assert.IsTrue(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(item => item.DestroyedObject == loss)
            );
            Assert.IsEmpty(
                scenario.Processor.ProcessTick(scenario.Game).OfType<PendingCombatResult>()
            );
            Assert.IsFalse(scenario.Commands.HasPendingDecision);
        }

        [Test]
        public void CompleteTacticalCombat_IndependentFightersDockedAfterJump_EscapeStrandedCarrier()
        {
            var scenario = CreateTacticalWithdrawalScenario(2, 6, 6);
            List<string> jumped = new();
            scenario.Battle.UnitWithdrawn += unit =>
            {
                if (unit.IsFighter)
                    jumped.Add(unit.InstanceID);
            };
            FinishWithdrawal(scenario.Battle);
            CollectionAssert.AreEquivalent(
                scenario.Fighters.Select(fighter => fighter.InstanceID),
                jumped
            );
            Assert.That(
                scenario
                    .Battle.CaptureResult()
                    .FighterRecovery.All(recovery =>
                        recovery.DepartedIndependently
                        && recovery.CarrierInstanceID == scenario.LocalShip.InstanceID
                    ),
                Is.True
            );

            SpaceCombatResult result = scenario
                .Commands.CompleteTacticalCombat(scenario.Battle)
                .OfType<SpaceCombatResult>()
                .Single();

            CollectionAssert.AreEquivalent(scenario.Fighters, result.WithdrawnUnits);
            Assert.That(
                scenario.Fighters.All(fighter =>
                    fighter.CurrentSquadronSize == 12
                    && fighter.GetParent() == scenario.RemoteCarrier
                    && fighter.Movement != null
                ),
                Is.True
            );
            CollectionAssert.AreEqual(
                new[] { scenario.LocalShip },
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Select(item => item.DestroyedObject)
            );
            Assert.IsEmpty(
                scenario.Processor.ProcessTick(scenario.Game).OfType<PendingCombatResult>()
            );
        }

        [TestCase(true, 0, 600)]
        [TestCase(false, 106, 494)]
        public void CompleteTacticalCombat_DamagedShipWithdrawal_ReportsOnlyDamageActuallyApplied(
            bool blockDestination,
            int expectedHull,
            int expectedDamage
        )
        {
            var scenario = CreateTacticalWithdrawalScenario(
                1,
                1,
                0,
                blockDestination: blockDestination,
                seed: 10
            );
            CombatUnit combatant = scenario.Battle.GetUnit(scenario.LocalShip.InstanceID);
            combatant.RestorePools(106, combatant.Shields);
            FinishWithdrawal(scenario.Battle);
            Assert.That(
                scenario
                    .Battle.CaptureResult()
                    .ShipDamage.Single(damage => damage.ShipInstanceID == combatant.InstanceID)
                    .HullAfter,
                Is.EqualTo(106)
            );

            SpaceCombatResult result = scenario
                .Commands.CompleteTacticalCombat(scenario.Battle)
                .OfType<SpaceCombatResult>()
                .Single();

            ShipDamageResult ship = result.ShipDamage.Single(damage =>
                damage.Ship == scenario.LocalShip
            );
            Assert.AreEqual(600, ship.HullBefore);
            Assert.AreEqual(expectedHull, ship.HullAfter);
            Assert.AreEqual(
                expectedDamage,
                result
                    .Events.OfType<GameObjectDamagedResult>()
                    .Where(item => item.GameObject == scenario.LocalShip)
                    .Sum(item => item.DamageValue)
            );
        }

        [Test]
        public void CompleteTacticalCombat_WithdrawalWithImmobileShip_MovesOnlyEscapedSurvivor()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            (Planet destination, _) = CreatePlanet(game, "withdrawal-home", "FNEMP1");
            Fleet fleet = attacker.GetParentOfType<Fleet>();
            CapitalShip stranded = (CapitalShip)attacker.CreateCopy();
            stranded.InstanceID = "immobile-companion";
            TacticalTestData.DamageComponents(stranded, TacticalShipSystem.Engines, 4);
            stranded.DamageControl = 0;
            game.AttachNode(stranded, fleet);
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
                ship.ClearPrimaryWeaponDamage();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreSame(fleet, attacker.GetParentOfType<Fleet>());
            Assert.AreSame(destination, fleet.GetParentOfType<Planet>());
            Assert.IsNotNull(fleet.Movement);
            CollectionAssert.AreEquivalent(new ISceneNode[] { attacker }, result.WithdrawnUnits);
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(stranded.InstanceID));
            Assert.IsTrue(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(item => ReferenceEquals(item.DestroyedObject, stranded))
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteTacticalCombat_UnchangedComponentHealth_PreservesTheInitialCondition(
            bool alreadyDamaged
        )
        {
            (_, SpaceCombatCommands commands, CapitalShip attacker) = CreateTacticalEncounter();
            attacker.Components.Items.Add(new DockingPort { Health = 10 });
            attacker.Components.Items.Add(new GravityWellGenerator { Health = 10 });
            attacker.DamageControl = 0;
            TacticalTestData.DamageComponents(attacker, TacticalShipSystem.Weapons, 0);
            Hardpoint weapon = attacker.GetHardpoints().First();
            weapon.Health = 10;
            weapon.CurrentHealth = alreadyDamaged ? 8 : null;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.Units.Single(unit => unit.Side != battle.PlayerSide).Status =
                CombatUnitStatus.Destroyed;
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.IsNull(
                result.ShipDamage.Single(damage => damage.Ship == attacker).ComponentDamage
            );
            Assert.AreEqual(
                alreadyDamaged,
                result
                    .AttackingUnits.Concat(result.DefendingUnits)
                    .Single(unit => unit.Unit.InstanceID == attacker.InstanceID)
                    .Damaged
            );
            Assert.AreEqual(alreadyDamaged ? 8 : (double?)null, weapon.CurrentHealth);
        }

        [Test]
        public void CompleteTacticalCombat_DisabledHardpoint_PersistsHealthForCampaignRepair()
        {
            (_, SpaceCombatCommands commands, CapitalShip attacker) = CreateTacticalEncounter();
            TacticalTestData.DamageComponents(attacker, TacticalShipSystem.Weapons, 0);
            Hardpoint turret = attacker.GetHardpoints().First();
            turret.ComponentID = "bow-turret";
            turret.Health = 10;
            turret.CurrentHealth = null;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CapitalShip detachedShip = (CapitalShip)battle.GetUnit(attacker.InstanceID).Unit;
            detachedShip
                .GetHardpoints()
                .Single(mount => mount.ComponentID == turret.ComponentID)
                .CurrentHealth = 0;
            battle.Units.Single(unit => unit.Side != battle.PlayerSide).Status =
                CombatUnitStatus.Destroyed;

            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);

            Assert.IsTrue(battle.IsComplete);
            Assert.IsNull(turret.CurrentHealth);
            commands.CompleteTacticalCombat(battle);
            Assert.AreEqual(0, turret.CurrentHealth);
            Assert.That(attacker.NextRepairTick, Is.GreaterThan(0));
        }

        [Test]
        public void CompleteTacticalCombat_DriveRepairedDuringBattle_MovesRepairedSurvivorWithFleet()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            (Planet destination, _) = CreatePlanet(game, "repair-withdrawal-home", "FNEMP1");
            Fleet fleet = attacker.GetParentOfType<Fleet>();
            attacker.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = attacker.Hyperdrive },
                new Hyperdrive { Rating = 2 },
            };
            CapitalShip companion = (CapitalShip)attacker.CreateCopy();
            companion.InstanceID = "mobile-companion";
            game.AttachNode(companion, fleet);
            attacker.Components.GetDrive(0).CurrentHealth = 0;
            attacker.Components.GetDrive(1).CurrentHealth = 0;
            foreach (CapitalShip ship in fleet.GetChildren<CapitalShip>())
            {
                ship.DamageControl = 0;
                ship.ClearPrimaryWeaponDamage();
            }
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.IsTrue(battle.CanWithdraw(battle.PlayerSide));
            Assert.AreEqual(0, attacker.GetOperationalHyperdrive());
            CombatUnit repaired = battle.GetUnit(attacker.InstanceID);
            TacticalCombatDamage.ApplyComponentEvent(repaired, TacticalShipSystem.Hyperdrive, true);
            TacticalCombatDamage.ApplyComponentEvent(repaired, TacticalShipSystem.Hyperdrive, true);
            Assert.IsTrue(repaired.HasHyperdrive);
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            Assert.AreEqual(0, attacker.GetOperationalHyperdrive());

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreSame(fleet, attacker.GetParentOfType<Fleet>());
            Assert.AreSame(fleet, companion.GetParentOfType<Fleet>());
            Assert.AreSame(destination, fleet.GetParentOfType<Planet>());
            Assert.IsNotNull(fleet.Movement);
            CollectionAssert.AreEquivalent(
                new ISceneNode[] { attacker, companion },
                result.WithdrawnUnits
            );
        }

        [Test]
        public void CompleteTacticalCombat_FinalComponentRepair_ClearsScheduleAndEmitsRepairResult()
        {
            (_, SpaceCombatCommands commands, CapitalShip attacker) = CreateTacticalEncounter();
            TacticalTestData.DamageComponents(attacker, TacticalShipSystem.Weapons, 0);
            attacker.Components.GetDrive(0).CurrentHealth = 0;
            attacker.ScheduleRepair(0, 30);
            attacker.DamageControl = 0;
            attacker.ClearPrimaryWeaponDamage();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit repaired = battle.GetUnit(attacker.InstanceID);
            TacticalCombatDamage.ApplyComponentEvent(repaired, TacticalShipSystem.Hyperdrive, true);
            battle.Units.Single(unit => unit.Side != battle.PlayerSide).Status =
                CombatUnitStatus.Destroyed;
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);

            List<GameResult> results = commands.CompleteTacticalCombat(battle);

            Assert.IsNull(attacker.Components.GetDrive(0).CurrentHealth);
            Assert.AreEqual(0, attacker.NextRepairTick);
            Assert.IsTrue(
                results.OfType<CapitalShipRepairedResult>().Any(repair => repair.Ship == attacker)
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CompleteTacticalCombat_UnrecoveredSurvivorAtEnemyPlanet_UsesFriendlyFallback(
            bool hasFriendlyFallback
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            planet.OwnerInstanceID = "FNALL1";
            Planet fallback = hasFriendlyFallback
                ? CreatePlanet(game, "friendly-recovery", attacker.OwnerInstanceID).Item1
                : null;
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "unrecovered-fighter";
            fighter.OwnerInstanceID = attacker.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            fighter.Hyperdrive = 1;
            fighter.LaserCannon = 0;
            fighter.Torpedoes = 0;
            attacker.StarfighterCapacity = 1;
            game.AttachNode(fighter, attacker);
            attacker.StarfighterCapacity = 0;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            TacticalCombatGroup group = battle.GetGroup(battle.GetUnit(attacker.InstanceID));
            battle.SetOrder(group, TacticalCombatOrder.HoldFire);
            for (
                int frame = 0;
                frame < 1000
                    && battle.GetUnit(fighter.InstanceID).Status == CombatUnitStatus.Docked;
                frame++
            )
                battle.Advance(50);
            Assert.AreEqual(CombatUnitStatus.Active, battle.GetUnit(fighter.InstanceID).Status);
            battle.SetOrder(group, TacticalCombatOrder.None);
            battle.SetTarget(group, battle.Units.Single(unit => unit.Side != battle.PlayerSide));
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreSame(fallback, fighter.GetParent());
            if (hasFriendlyFallback)
                Assert.IsNotNull(fighter.Movement);
            else
                Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreEqual("FNALL1", planet.OwnerInstanceID);
            Assert.AreEqual(attacker.OwnerInstanceID, fighter.OwnerInstanceID);
            Assert.IsNull(
                result.FighterRecovery.Single(recovery => recovery.Fighter == fighter).Carrier
            );
        }

        [Test]
        public void CompleteTacticalCombat_OutgoingCarrierPayload_AdmitsFinalIncomingSurvivor()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip first) =
                CreateTacticalEncounter();
            Planet planet = first.GetParentOfType<Planet>();
            CapitalShip second = (CapitalShip)first.CreateCopy();
            second.InstanceID = "survivor-carrier";
            second.TypeID = first.TypeID;
            second.StarfighterCapacity = 1;
            game.AttachNode(second, first.GetParent());
            Starfighter[] fighters = new Starfighter[2];
            for (int index = 0; index < fighters.Length; index++)
            {
                Starfighter fighter = TacticalTestData.CreateFighter();
                fighter.InstanceID = $"surviving-fighter-{index}";
                fighter.OwnerInstanceID = first.OwnerInstanceID;
                fighter.ManufacturingStatus = ManufacturingStatus.Complete;
                fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
                fighter.Hyperdrive = 1;
                fighter.LaserCannon = 0;
                fighter.Torpedoes = 0;
                fighters[index] = fighter;
            }
            first.StarfighterCapacity = 1;
            game.AttachNode(fighters[0], first);
            first.StarfighterCapacity = 0;
            game.AttachNode(fighters[1], second);
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.SetTarget(
                battle.GetGroup(battle.GetUnit(first.InstanceID)),
                battle.Units.Single(unit => unit.Side != battle.PlayerSide)
            );
            for (int frame = 0; frame < 12000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
            SpaceCombatResult pending = battle.CaptureResult();
            Assert.AreEqual(
                second.InstanceID,
                pending
                    .FighterRecovery.Single(item =>
                        item.Fighter.InstanceID == fighters[0].InstanceID
                    )
                    .Carrier?.InstanceID
            );
            Assert.IsNull(
                pending
                    .FighterRecovery.Single(item =>
                        item.Fighter.InstanceID == fighters[1].InstanceID
                    )
                    .Carrier?.InstanceID
            );

            commands.CompleteTacticalCombat(battle);

            Assert.AreSame(second, fighters[0].GetParent());
            Assert.AreSame(planet, fighters[1].GetParent());
            CollectionAssert.AreEqual(new[] { fighters[0] }, second.GetChildren<Starfighter>());
            Assert.AreSame(
                fighters[0],
                game.GetSceneNodeByInstanceID<Starfighter>(fighters[0].InstanceID)
            );
            Assert.AreSame(
                fighters[1],
                game.GetSceneNodeByInstanceID<Starfighter>(fighters[1].InstanceID)
            );
            Assert.IsFalse(commands.HasPendingDecision);
        }

        [Test]
        public void BeginTacticalCombat_CarriedAndPlanetaryFighters_OnlyDeployedSquadronsConsumeEntryPositions()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip carrier) =
                CreateTacticalEncounter();
            Planet planet = carrier.GetParentOfType<Planet>();
            carrier.StarfighterCapacity = 2;
            for (int index = 0; index < 3; index++)
            {
                Starfighter fighter = new()
                {
                    InstanceID = "placement-fighter-" + index,
                    TypeID = "SFEM01",
                    OwnerInstanceID = carrier.OwnerInstanceID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = index + 5,
                    Hyperdrive = index == 1 ? 1 : 0,
                    SublightSpeed = 9,
                    Agility = 5,
                    LaserCannon = 5,
                    LaserRange = 12,
                };
                ISceneNode parent = index == 2 ? planet : carrier;
                game.AttachNode(fighter, parent);
            }

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            CombatUnit docked = battle.GetUnit("placement-fighter-0");
            CombatUnit independent = battle.GetUnit("placement-fighter-1");
            CombatUnit planetary = battle.GetUnit("placement-fighter-2");
            Assert.AreEqual(CombatUnitStatus.Docked, docked.Status);
            Assert.AreEqual(Vector3.Zero, docked.Position);
            Assert.AreEqual(carrier.InstanceID, docked.CarrierID);
            Assert.AreEqual(40, docked.Hull);
            Assert.AreEqual(CombatUnitStatus.Active, independent.Status);
            Assert.AreEqual(CombatUnitStatus.Active, planetary.Status);
            Assert.AreEqual(0, independent.Position.X);
            Assert.AreEqual(5, planetary.Position.X);
            Assert.AreEqual(109, battle.BattleDepth);
            float forward = battle.GetSide(battle.PlayerSide).Forward.Z;
            Assert.AreEqual(forward * (-battle.BattleDepth * 0.5f + 20), independent.Position.Z);
            Assert.AreEqual(independent.Position.Z, planetary.Position.Z);
            Assert.AreEqual(forward, docked.Heading.Z);
            Assert.AreSame(battle.GetGroup(docked), battle.GetGroup(independent));
            Assert.AreSame(battle.GetGroup(docked), battle.GetGroup(planetary));
            Assert.AreSame(
                carrier,
                game.GetSceneNodeByInstanceID<Starfighter>(docked.InstanceID).GetParent()
            );
            Assert.AreSame(
                carrier,
                game.GetSceneNodeByInstanceID<Starfighter>(independent.InstanceID).GetParent()
            );
            Assert.AreSame(
                planet,
                game.GetSceneNodeByInstanceID<Starfighter>(planetary.InstanceID).GetParent()
            );
        }

        [Test]
        public void BeginTacticalCombat_CarriedFighters_RegistersFleetCapitalsBeforePayloads()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip first) =
                CreateTacticalEncounter();
            CapitalShip second = (CapitalShip)first.CreateCopy();
            second.InstanceID = "second-capital";
            game.AttachNode(second, first.GetParent());
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "carried-fighter";
            fighter.OwnerInstanceID = first.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            first.StarfighterCapacity = 1;
            game.AttachNode(fighter, first);

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            Assert.AreEqual(1000001, battle.GetUnit(first.InstanceID).Index);
            Assert.AreEqual(1000002, battle.GetUnit(second.InstanceID).Index);
            Assert.AreEqual(1000003, battle.GetUnit(fighter.InstanceID).Index);
            Assert.AreEqual(0, battle.GetUnit(first.InstanceID).PayloadCount);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BeginTacticalCombat_AssignedOfficer_IncreasesTargetPriorityOnlyAfterArrival(
            bool traveling
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip ship) =
                CreateTacticalEncounter();
            CapitalShip empty = (CapitalShip)ship.CreateCopy();
            empty.InstanceID = "empty";
            game.AttachNode(empty, ship.GetParent());
            Officer officer = EntityFactory.CreateOfficer("officer", ship.OwnerInstanceID);
            if (traveling)
                officer.Movement = TestMovement.Create(transitTicks: 5, ticksElapsed: 1);
            game.AttachNode(officer, ship);

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatSide enemy =
                battle.GetUnit(ship.InstanceID).Side == CombatSide.Attacker
                    ? CombatSide.Defender
                    : CombatSide.Attacker;
            battle.Targeting.PrepareCandidates(battle.GetSide(enemy));
            var targets = battle.Targeting.GetCapitalCandidates(enemy);
            float assignedScore = targets.Single(t => t.Unit.InstanceID == ship.InstanceID).Score;
            float emptyScore = targets.Single(t => t.Unit.InstanceID == empty.InstanceID).Score;

            if (traveling)
                Assert.AreEqual(emptyScore, assignedScore);
            else
                Assert.Less(assignedScore, emptyScore);
        }

        [TestCase(ManufacturingStatus.Building, false, 0)]
        [TestCase(ManufacturingStatus.Delivering, true, 0)]
        [TestCase(ManufacturingStatus.Complete, true, 0)]
        [TestCase(ManufacturingStatus.Complete, false, 2)]
        public void BeginTacticalCombat_AssignedTroops_RegistersOnlyEmbarkedPersonnel(
            ManufacturingStatus status,
            bool traveling,
            int expectedCount
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip ship) =
                CreateTacticalEncounter();
            ship.RegimentCapacity = 1;
            IManufacturable[] troops =
            {
                EntityFactory.CreateRegiment("regiment", ship.OwnerInstanceID),
                new SpecialForces { InstanceID = "team", OwnerInstanceID = ship.OwnerInstanceID },
            };
            foreach (IManufacturable unit in troops)
            {
                unit.ManufacturingStatus = status;
                if (traveling)
                    unit.Movement = TestMovement.Create(transitTicks: 5, ticksElapsed: 1);
                game.AttachNode(unit, ship);
            }
            Planet planet = ship.GetParentOfType<Planet>();
            Fleet nextFleet = CreateFleet(
                game,
                "next-fleet",
                ship.OwnerInstanceID,
                planet,
                1,
                1000,
                0
            );
            CapitalShip next = nextFleet.GetChildren<CapitalShip>().Single();
            next.TypeID = ship.TypeID;

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            CombatUnit carrier = battle.GetUnit(ship.InstanceID);
            Assert.AreEqual(
                carrier.Index + 1 + expectedCount,
                battle.GetUnit(next.InstanceID).Index
            );
            Assert.AreEqual(expectedCount, carrier.PayloadCount);
        }

        [Test]
        public void BeginTacticalCombat_CarriedPrisoner_UsesPrisonersFactionRegistrationCounter()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Officer prisoner = new()
            {
                InstanceID = "prisoner",
                OwnerInstanceID = "FNALL1",
                IsCaptured = true,
                CaptorInstanceID = "FNEMP1",
            };
            game.AttachNode(prisoner, attacker);
            Planet planet = attacker.GetParentOfType<Planet>();
            Fleet nextFleet = CreateFleet(game, "next-empire-fleet", "FNEMP1", planet, 1, 1000, 0);
            CapitalShip next = nextFleet.GetChildren<CapitalShip>()[0];
            next.TypeID = attacker.TypeID;

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            Assert.AreEqual(2, battle.Units.Single(unit => unit.Side != battle.PlayerSide).Index);
            Assert.AreEqual(1000002, battle.GetUnit(next.InstanceID).Index);
            Assert.AreEqual(1, battle.GetUnit(attacker.InstanceID).PayloadCount);
        }

        [TestCase(false, 1000004, 1000005)]
        [TestCase(true, 1000005, 1000006)]
        public void BeginTacticalCombat_ConstructionAcrossFleets_PreservesLastStationRegistration(
            bool emptyFleet,
            int nextIndex,
            int stationIndex
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            CapitalShip construction = TacticalTestData.CreateCapital(
                TacticalTestData.StationTypeID
            );
            construction.InstanceID = "station-construction";
            construction.OwnerInstanceID = attacker.OwnerInstanceID;
            construction.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(construction, attacker.GetParent());
            planet.OwnerInstanceID = attacker.OwnerInstanceID;
            planet.AddToManufacturingQueue(construction);
            if (emptyFleet)
                CreateFleet(game, "empty-fleet", "FNEMP1", planet, 0, 0, 0);
            Fleet nextFleet = CreateFleet(game, "next-empire-fleet", "FNEMP1", planet, 1, 1000, 0);
            CapitalShip next = nextFleet.GetChildren<CapitalShip>()[0];
            next.TypeID = attacker.TypeID;

            TacticalCombatSession battle = commands.BeginTacticalCombat();

            Assert.AreEqual(nextIndex, battle.GetUnit(next.InstanceID).Index);
            Assert.AreEqual(stationIndex, battle.BattleStation.Unit.Index);
        }

        [Test]
        public void BeginTacticalCombat_UnfinishedStation_CapturesNonoperationalConstruction()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            CapitalShip construction = TacticalTestData.CreateCapital(
                TacticalTestData.StationTypeID
            );
            construction.InstanceID = "station-construction";
            construction.OwnerInstanceID = attacker.OwnerInstanceID;
            construction.ManufacturingStatus = ManufacturingStatus.Building;
            planet.OwnerInstanceID = attacker.OwnerInstanceID;
            game.AttachNode(construction, attacker.GetParentOfType<Fleet>());
            planet.AddToManufacturingQueue(construction);
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.IsNotNull(battle.BattleStation);
            Assert.AreEqual(CombatUnitStatus.UnderConstruction, battle.BattleStation.Unit.Status);
            Assert.IsFalse(battle.BattleStation.IsOperational);
            Assert.IsFalse(battle.BattleStation.Unit.IsEngaged);
            Assert.AreSame(construction, planet.GetManufacturingQueue()[ManufacturingType.Ship][0]);
        }

        [TestCase(false, 0.9f)]
        [TestCase(true, 0f)]
        public void BeginTacticalCombat_HeadquartersDefense_UsesMobileHeadquartersRetreatRule(
            bool mobile,
            float expected
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            planet.OwnerInstanceID = attacker.OwnerInstanceID;
            planet.IsHeadquarters = true;
            game.GetFactionByOwnerInstanceID(
                attacker.OwnerInstanceID
            ).Settings.Headquarters.IsMobile = mobile;
            Starfighter fighter = TacticalTestData.CreateFighter();
            fighter.InstanceID = "ground-fighter";
            fighter.OwnerInstanceID = attacker.OwnerInstanceID;
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.CurrentSquadronSize = fighter.MaxSquadronSize;
            game.AttachNode(fighter, planet);
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            Assert.AreEqual(expected, battle.GetSide(battle.PlayerSide).RetreatStrengthRatio);
        }

        [Test]
        public void CompleteTacticalCombat_PartiallyDamagedShip_DoesNotRecordAWholeUnitLoss()
        {
            (_, SpaceCombatCommands commands, CapitalShip attacker) = CreateTacticalEncounter();
            attacker.UprisingDefense = 23;
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.GetUnit(attacker.InstanceID).ApplyHullLoss(100);
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(
                0,
                SpaceCombatAftermath
                    .CaptureLostMilitaryValues(result.Events, attacker.OwnerInstanceID, null)
                    .FirstSide
            );
        }

        [Test]
        public void CompleteTacticalCombat_ImmediateContinuation_AccumulatesAcceptedLossesFromBothPhases()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            Planet planet = attacker.GetParentOfType<Planet>();
            CapitalShip first = planet
                .GetChildren<CapitalShip>(recursive: true)
                .Single(ship => ship.OwnerInstanceID != attacker.OwnerInstanceID);
            first.UprisingDefense = 17;
            CapitalShip second = (CapitalShip)first.CreateCopy();
            second.InstanceID = "continuation-loss-defender";
            second.UprisingDefense = 19;
            game.AttachNode(second, first.GetParent());
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit casualty = battle.GetUnit(first.InstanceID);
            casualty.Destroy();
            casualty.Status = CombatUnitStatus.Destroyed;
            Assert.IsTrue(battle.RequestImmediateResult());
            battle.Advance(0);

            SpaceCombatResult result = commands
                .CompleteTacticalCombat(battle)
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(
                36,
                SpaceCombatAftermath
                    .CaptureLostMilitaryValues(result.Events, first.OwnerInstanceID, null)
                    .FirstSide
            );
        }

        [Test]
        public void ResolvePendingRetreat_DestroyedCarrier_RecordsAcceptedShipFighterAndRegimentValues()
        {
            GameRoot game = CreateGame();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "loss-ledger-combat");
            CreatePlanet(game, "loss-ledger-home", owner: "empire");
            CreatePlanet(game, "loss-ledger-opponent-home", owner: "alliance");
            Fleet fleet = CreateFleet(game, "loss-ledger-fleet", "empire", combatPlanet, 2, 100, 1);
            IReadOnlyList<CapitalShip> ships = fleet.GetChildren<CapitalShip>();
            CapitalShip carrier = ships[0];
            carrier.Hyperdrive = 0;
            carrier.RegimentCapacity = 4;
            carrier.StarfighterCapacity = 1;
            carrier.UprisingDefense = 7;
            ships[1].Hyperdrive = 1;
            ships[1].StarfighterCapacity = 0;
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = "loss-ledger-fighter",
                    OwnerInstanceID = "empire",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    Hyperdrive = 0,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    UprisingDefense = 13,
                },
                carrier
            );
            for (int index = 0; index < 4; index++)
                game.AttachNode(
                    new Regiment
                    {
                        InstanceID = $"loss-ledger-regiment-{index}",
                        OwnerInstanceID = "empire",
                        UprisingDefense = index == 0 ? 17 : 100,
                        ManufacturingStatus = index switch
                        {
                            1 => ManufacturingStatus.Building,
                            2 => ManufacturingStatus.Delivering,
                            _ => ManufacturingStatus.Complete,
                        },
                        Movement = index >= 2 ? new MovementState() : null,
                    },
                    carrier
                );
            CreateFleet(game, "loss-ledger-opponent", "alliance", combatPlanet, 1, 1000, 100);
            SpaceCombatCommands commands = MakeSpaceCombat(game);
            new SpaceCombatTickProcessor(commands).ProcessTick(game);

            SpaceCombatResult result = commands
                .ResolvePendingRetreat("empire")
                .OfType<SpaceCombatResult>()
                .Single();

            Assert.AreEqual(
                37,
                SpaceCombatAftermath
                    .CaptureLostMilitaryValues(result.Events, "empire", null)
                    .FirstSide
            );
            CollectionAssert.AreEqual(
                new[] { "loss-ledger-regiment-0" },
                result
                    .AttackingUnits.Concat(result.DefendingUnits)
                    .Where(entry => entry.Unit is Regiment)
                    .Select(entry => entry.Unit.InstanceID)
            );
        }

        /// <summary>
        /// Configures a runtime capital ship for an authored tactical deployment.
        /// </summary>
        /// <param name="ship">The runtime ship to configure.</param>
        /// <param name="laser">The forward laser count.</param>
        /// <param name="ion">The forward ion count.</param>
        /// <param name="turbolaser">The forward turbolaser count.</param>
        /// <param name="range">The range assigned to each weapon type.</param>
        private static void ConfigureDeploymentCapital(
            CapitalShip ship,
            int laser,
            int ion,
            int turbolaser,
            int range
        )
        {
            ship.TypeID = "CSEM006";
            ship.SublightSpeed = 4;
            ship.SetPrimaryWeapon(HardpointWeaponType.LaserCannon, new[] { laser, 0, 0, 0, range });
            ship.SetPrimaryWeapon(HardpointWeaponType.IonCannon, new[] { ion, 0, 0, 0, range });
            ship.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new[] { turbolaser, 0, 0, 0, range }
            );
        }

        /// <summary>
        /// Adds a runtime fighter squadron without changing the shared content catalog.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="planet">The squadron's location.</param>
        /// <param name="ownerID">The squadron's owner.</param>
        /// <param name="instanceID">The squadron identifier.</param>
        /// <param name="typeID">The authored fighter type.</param>
        /// <param name="tacticalFormationSlot">The initial classic tactical group.</param>
        private static void CreateDeploymentFighter(
            GameRoot game,
            Planet planet,
            string ownerID,
            string instanceID,
            string typeID,
            int tacticalFormationSlot = 0
        )
        {
            game.AttachNode(
                new Starfighter
                {
                    InstanceID = instanceID,
                    TypeID = typeID,
                    FormationOrder = tacticalFormationSlot,
                    OwnerInstanceID = ownerID,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    SublightSpeed = 9,
                    Agility = 5,
                    LaserCannon = 5,
                    LaserRange = 12,
                },
                planet
            );
        }

        /// <summary>
        /// Creates a pending content-backed tactical encounter with a decisive weapon advantage.
        /// </summary>
        /// <returns>The campaign, command owner, and surviving player ship.</returns>
        private (
            GameRoot Game,
            SpaceCombatCommands Commands,
            CapitalShip Attacker
        ) CreateTacticalEncounter()
        {
            GameRoot game = TestGame.Create(
                TacticalTestData.ConfigureCampaignRules(TestConfig.Create())
            );
            game.GetFactions().Add(new Faction { InstanceID = "FNALL1" });
            game.GetFactions().Add(new Faction { InstanceID = "FNEMP1" });
            game.Summary.PlayerFactionID = "FNEMP1";
            game.Random = new SystemRandomProvider(42);
            game.SetFactionController("FNEMP1", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "tactical-planet");
            Fleet player = CreateFleet(game, "tactical-attacker", "FNEMP1", planet, 1, 1000, 1000);
            Fleet enemy = CreateFleet(game, "tactical-defender", "FNALL1", planet, 1, 10, 0);
            CapitalShip attacker = player.GetChildren<CapitalShip>()[0];
            attacker.TypeID = "CSEM006";
            TacticalTestData.DamageComponents(attacker, TacticalShipSystem.Weapons, 1);
            attacker.SublightSpeed = 4;
            enemy.GetChildren<CapitalShip>()[0].TypeID = "ALCS008";
            SpaceCombatCommands commands = CreateTacticalCommands(game);
            Assert.IsNotEmpty(new SpaceCombatTickProcessor(commands).ProcessTick(game));
            return (game, commands, attacker);
        }

        /// <summary>
        /// Connects tactical commands to the campaign before or after a save.
        /// </summary>
        /// <param name="game">The campaign owning the forces.</param>
        /// <param name="seed">The random seed for the tactical encounter.</param>
        /// <returns>The combat commands that own the tactical encounter.</returns>
        private static SpaceCombatCommands CreateTacticalCommands(GameRoot game, uint seed = 42)
        {
            MovementQueries movementQueries = new(game);
            MovementCommands movement = new(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                movementQueries
            );
            SpaceCombatQueries queries = new(game, movementQueries);
            game.Config.Combat.SpaceCombat.WithdrawalDistancePercent = 100;
            TacticalCombatFactory factory = new(
                game,
                TacticalCombatAudio.CreateFactory(TacticalTestData.CreateAudio()),
                queries,
                TacticalCombatPlanner.Attach,
                () => new LinearCongruentialRandomProvider(seed)
            );
            return new(game, movement, queries, tacticalFactory: factory);
        }

        /// <summary>
        /// Creates a pending human encounter with evacuation destinations for both factions.
        /// </summary>
        /// <param name="failResolution">Whether all combat rolls should throw.</param>
        /// <returns>The game, pending-combat owner, and opposing fleets.</returns>
        private (
            GameRoot game,
            SpaceCombatCommands commands,
            Fleet empireFleet,
            Fleet allianceFleet
        ) CreatePendingEncounter(bool failResolution = false)
        {
            GameRoot game = CreateGame();
            game.Random = failResolution ? new ThrowingRNG() : new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet planet, _) = CreatePlanet(game, "combat");
            CreatePlanet(game, "empire-home", owner: "empire");
            CreatePlanet(game, "alliance-home", owner: "alliance");
            Fleet empireFleet = CreateFleet(game, "empire-fleet", "empire", planet, 1, 100, 10);
            Fleet allianceFleet = CreateFleet(
                game,
                "alliance-fleet",
                "alliance",
                planet,
                1,
                100,
                10
            );
            SpaceCombatCommands commands = MakeSpaceCombat(game);
            Assert.IsNotEmpty(new SpaceCombatTickProcessor(commands).ProcessTick(game));
            return (game, commands, empireFleet, allianceFleet);
        }

        /// <summary>
        /// Runs a full combat cycle: detect then resolve (auto).
        /// Returns true if combat was detected and resolved.
        /// </summary>
        /// <param name="game">The game being processed.</param>
        /// <param name="manager">The manager.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool RunCombat(GameRoot game, SpaceCombatCommands manager)
        {
            return TryRunCombat(game, manager, out _);
        }

        /// <summary>
        /// Attempts run combat.
        /// </summary>
        /// <param name="game">The game being processed.</param>
        /// <param name="manager">The manager.</param>
        /// <param name="results">Receives the results.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TryRunCombat(
            GameRoot game,
            SpaceCombatCommands manager,
            out List<GameResult> results
        )
        {
            results = new SpaceCombatTickProcessor(manager).ProcessTick(game).ToList();
            return results.Count > 0;
        }

        /// <summary>
        /// Attempts resolve combat.
        /// </summary>
        /// <param name="manager">The manager.</param>
        /// <param name="attacker">The attacker.</param>
        /// <param name="defender">The defender.</param>
        /// <param name="results">Receives the results.</param>
        /// <returns>True when the operation succeeds; otherwise false.</returns>
        private bool TryResolveCombat(
            SpaceCombatCommands manager,
            Fleet attacker,
            Fleet defender,
            out List<GameResult> results
        )
        {
            Planet planet =
                attacker.GetParentOfType<Planet>() ?? defender.GetParentOfType<Planet>();
            results = manager.Resolve(
                new SpaceCombatDecision
                {
                    AttackerFleetInstanceIDs = new List<string> { attacker.InstanceID },
                    DefenderFleetInstanceIDs = new List<string> { defender.InstanceID },
                    AttackerOwnerInstanceID = attacker.OwnerInstanceID,
                    DefenderOwnerInstanceID = defender.OwnerInstanceID,
                    PlanetInstanceID = planet?.InstanceID,
                },
                true
            );
            return results.Count > 0;
        }

        /// <summary>
        /// Publishes combat results through the movement observer used by the runtime.
        /// </summary>
        /// <param name="game">The game whose movement state receives reactions.</param>
        /// <param name="results">The combat results to publish.</param>
        /// <returns>The settled combat and movement results.</returns>
        private static List<GameResult> PublishMovementReactions(
            GameRoot game,
            IEnumerable<GameResult> results
        )
        {
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);
            return resultBus.Publish(results);
        }

        /// <summary>
        /// Checks whether the damage for condition is met.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <param name="ship">The ship.</param>
        /// <returns>True when the damage for condition is met; otherwise false.</returns>
        private static bool HasDamageFor(List<GameResult> results, CapitalShip ship)
        {
            return GetDamageResults(results)
                .Any(result => result.GameObject == ship && result.DamageValue > 0);
        }

        /// <summary>
        /// Gets damage results.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <returns>The requested damage results.</returns>
        private static IEnumerable<GameObjectDamagedResult> GetDamageResults(
            List<GameResult> results
        )
        {
            return results
                .OfType<SpaceCombatResult>()
                .SelectMany(result => result.Events)
                .OfType<GameObjectDamagedResult>();
        }

        /// <summary>
        /// Gets combat result.
        /// </summary>
        /// <param name="results">The results.</param>
        /// <returns>The requested combat result.</returns>
        private static SpaceCombatResult GetCombatResult(IEnumerable<GameResult> results)
        {
            return results.OfType<SpaceCombatResult>().Single();
        }

        /// <summary>
        /// Creates a pending human-controlled encounter with carrier bays and a friendly fallback.
        /// </summary>
        /// <param name="combatOwner">The owner of the contested planet.</param>
        /// <param name="capacities">The fighter capacity of each participating carrier.</param>
        /// <returns>The game, combat planet, fallback, fleet, carriers, and combat commands.</returns>
        private (
            GameRoot game,
            Planet combat,
            Planet home,
            Fleet fleet,
            IReadOnlyList<CapitalShip> carriers,
            SpaceCombatCommands commands
        ) CreateCarrierWithdrawal(string combatOwner, params int[] capacities)
        {
            GameRoot game = CreateGame();
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combat, _) = CreatePlanet(game, "combat", owner: combatOwner);
            (Planet home, _) = CreatePlanet(game, "empire-home", owner: "empire");
            home.PositionX = 100;
            CreatePlanet(game, "alliance-home", owner: "alliance");
            Fleet fleet = CreateFleet(
                game,
                "empire-fleet",
                "empire",
                combat,
                capacities.Length,
                100,
                1
            );
            CreateFleet(game, "alliance-fleet", "alliance", combat, 1, 1000, 100);
            IReadOnlyList<CapitalShip> carriers = fleet.GetChildren<CapitalShip>();
            for (int i = 0; i < capacities.Length; i++)
                carriers[i].StarfighterCapacity = capacities[i];
            return (game, combat, home, fleet, carriers, MakeSpaceCombat(game));
        }

        /// <summary>
        /// Attaches a completed squadron to the supplied combat location.
        /// </summary>
        /// <param name="game">The owning scene graph.</param>
        /// <param name="parent">The carrier or planet receiving the fighter.</param>
        /// <param name="id">The fighter identity.</param>
        /// <param name="hyperdrive">The fighter's independent travel rating.</param>
        /// <returns>The attached fighter.</returns>
        private static Starfighter AttachWithdrawalFighter(
            GameRoot game,
            ContainerNode parent,
            string id,
            int hyperdrive
        )
        {
            Starfighter fighter = new Starfighter
            {
                InstanceID = id,
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                Hyperdrive = hyperdrive,
            };
            game.AttachNode(fighter, parent);
            return fighter;
        }

        /// <summary>
        /// Resolves carrier destruction withdrawal.
        /// </summary>
        /// <param name="recoveryCapacity">The recovery capacity.</param>
        /// <param name="displacedFighterHyperdrives">The displaced fighter hyperdrives.</param>
        /// <param name="existingRecoveryFighterCount">The existing recovery fighter count.</param>
        /// <param name="existingRecoveryFighterHyperdrive">The existing recovery fighter hyperdrive.</param>
        /// <param name="existingRecoveryFightersAreInTransit">Whether existing recovery fighters are in transit.</param>
        /// <param name="recoveryCarrierInSeparateFleet">Whether the recovery carrier belongs to another fleet.</param>
        /// <param name="includeUnrelatedOutboundCarrier">Whether an unrelated outbound fleet has spare carrier capacity.</param>
        /// <param name="destroyExistingRecoveryFighters">Whether opposing fire destroys existing recovery-carrier fighters.</param>
        /// <param name="destroyedCarrierHyperdrive">The doomed carrier's hyperdrive rating.</param>
        /// <param name="recoverExistingFightersFirst">Whether the recovery carrier's squadrons precede displaced squadrons in recovery order.</param>
        /// <returns>The resolved carrier destruction withdrawal.</returns>
        private (
            GameRoot game,
            Fleet retreatingFleet,
            CapitalShip destroyedCarrier,
            CapitalShip recoveryCarrier,
            List<Starfighter> displacedFighters,
            List<Starfighter> existingFighters,
            Planet fallbackPlanet,
            SpaceCombatResult result
        ) ResolveCarrierDestructionWithdrawal(
            int recoveryCapacity,
            IReadOnlyList<int> displacedFighterHyperdrives,
            int existingRecoveryFighterCount = 0,
            int existingRecoveryFighterHyperdrive = 0,
            bool existingRecoveryFightersAreInTransit = false,
            bool recoveryCarrierInSeparateFleet = false,
            bool includeUnrelatedOutboundCarrier = false,
            bool destroyExistingRecoveryFighters = false,
            int destroyedCarrierHyperdrive = 1,
            bool recoverExistingFightersFirst = false
        )
        {
            GameRoot game = CreateAutomaticCombatGame();
            game.Random = new SequenceRNG();
            game.SetFactionController("empire", "player1", PlayerControllerType.Human);
            (Planet combatPlanet, _) = CreatePlanet(game, "combat", owner: "alliance");
            (Planet fallbackPlanet, _) = CreatePlanet(game, "alliance-fallback", owner: "alliance");
            CreatePlanet(game, "empire-fallback", owner: "empire");
            combatPlanet.PositionX = 0;
            fallbackPlanet.PositionX = 100;
            Fleet attackingFleet = CreateFleet(
                game,
                "attacker",
                "empire",
                combatPlanet,
                1,
                1000,
                10
            );
            if (destroyExistingRecoveryFighters)
            {
                game.Config.Combat.SpaceCombat.AutoResolveRetreatStrengthRatio = 0.01;
                CapitalShip fighterHunter = new CapitalShip
                {
                    InstanceID = "fighter-hunter",
                    OwnerInstanceID = "empire",
                    MaxHullStrength = 1000,
                    CurrentHullStrength = 1000,
                    MaxShieldStrength = 1000,
                    ShieldRechargeRate = 1000,
                    Hyperdrive = 1,
                    WeaponRecharge = 1000,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                fighterHunter.SetPrimaryWeapon(
                    HardpointWeaponType.LaserCannon,
                    new[] { 1000, 0, 0, 0, 100 }
                );
                game.AttachNode(fighterHunter, attackingFleet);
            }
            Fleet retreatingFleet = CreateFleet(
                game,
                "retreating",
                "alliance",
                combatPlanet,
                2,
                1000,
                1,
                shieldRechargeRate: 0
            );
            IReadOnlyList<CapitalShip> retreatingShips = retreatingFleet.GetChildren<CapitalShip>();
            CapitalShip destroyedCarrier = retreatingShips[0];
            destroyedCarrier.MaxHullStrength = 1;
            destroyedCarrier.CurrentHullStrength = 1;
            destroyedCarrier.Hyperdrive = destroyedCarrierHyperdrive;
            destroyedCarrier.StarfighterCapacity = displacedFighterHyperdrives.Count;
            destroyedCarrier.WeaponRecharge = 20;
            destroyedCarrier.SublightSpeed = 10;
            destroyedCarrier.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, 20, 0, 0, 0, 100);
            CapitalShip recoveryCarrier = retreatingShips[1];
            recoveryCarrier.StarfighterCapacity = recoveryCapacity;
            recoveryCarrier.SublightSpeed = 10;
            if (recoverExistingFightersFirst)
            {
                game.DetachNode(destroyedCarrier);
                game.AttachNode(destroyedCarrier, retreatingFleet);
            }
            if (recoveryCarrierInSeparateFleet)
            {
                Fleet recoveryFleet = new Fleet
                {
                    InstanceID = "recovery-fleet",
                    OwnerInstanceID = "alliance",
                };
                game.AttachNode(recoveryFleet, combatPlanet);
                game.MoveNode(recoveryCarrier, recoveryFleet);
                retreatingFleet = recoveryFleet;
            }
            if (includeUnrelatedOutboundCarrier)
            {
                Fleet unrelatedFleet = CreateFleet(
                    game,
                    "a-unrelated-fleet",
                    "alliance",
                    fallbackPlanet,
                    1,
                    1000,
                    0
                );
                unrelatedFleet.GetChildren<CapitalShip>().Single().StarfighterCapacity = 1;
                unrelatedFleet.Movement = TestMovement.Create(
                    originPosition: combatPlanet.GetPosition(),
                    currentPosition: combatPlanet.GetPosition()
                );
            }
            List<Starfighter> displacedFighters = new List<Starfighter>();
            for (int index = 0; index < displacedFighterHyperdrives.Count; index++)
            {
                Starfighter fighter = new Starfighter
                {
                    InstanceID = $"displaced-fighter-{index}",
                    OwnerInstanceID = "alliance",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    ShieldStrength = 1,
                    Hyperdrive = displacedFighterHyperdrives[index],
                    SublightSpeed = 10,
                    Agility = destroyExistingRecoveryFighters ? 1000 : 0,
                };
                game.AttachNode(fighter, destroyedCarrier);
                displacedFighters.Add(fighter);
            }
            List<Starfighter> existingFighters = new List<Starfighter>();
            for (int index = 0; index < existingRecoveryFighterCount; index++)
            {
                Starfighter fighter = new Starfighter
                {
                    InstanceID = $"existing-fighter-{index}",
                    OwnerInstanceID = "alliance",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    MaxSquadronSize = 12,
                    CurrentSquadronSize = 12,
                    ShieldStrength = 1,
                    Hyperdrive = existingRecoveryFighterHyperdrive,
                    SublightSpeed = destroyExistingRecoveryFighters ? 0 : 10,
                    IonCannon = destroyExistingRecoveryFighters ? 30 : 0,
                    IonRange = 100,
                };
                if (existingRecoveryFightersAreInTransit)
                {
                    fighter.Movement = TestMovement.Create(
                        currentPosition: combatPlanet.GetPosition()
                    );
                }
                game.AttachNode(fighter, recoveryCarrier);
                existingFighters.Add(fighter);
            }
            SpaceCombatCommands manager = MakeSpaceCombat(game);

            new SpaceCombatTickProcessor(manager).ProcessTick(game);
            List<GameResult> results = manager.ResolvePending(autoResolve: true);
            PublishMovementReactions(game, results);
            SpaceCombatResult result = results.OfType<SpaceCombatResult>().Single();

            return (
                game,
                retreatingFleet,
                destroyedCarrier,
                recoveryCarrier,
                displacedFighters,
                existingFighters,
                fallbackPlanet,
                result
            );
        }

        /// <summary>
        /// Creates automatic combat game.
        /// </summary>
        /// <returns>The created automatic combat game.</returns>
        private static GameRoot CreateAutomaticCombatGame()
        {
            GameConfig config = new GameConfig
            {
                Movement = new GameConfig.MovementConfig
                {
                    DistanceDivisor = 5,
                    MinTransitTicks = 1,
                    SameSectorMinTransitTicks = 1,
                    DefaultFighterHyperdrive = 60,
                    DefaultPersonnelHyperdrive = 100,
                },
                Combat = new GameConfig.CombatConfig
                {
                    SpaceCombat = new GameConfig.SpaceCombatConfig
                    {
                        AdmiralLeadershipDivisor = 10,
                        CommanderCombatDivisor = 20,
                        LaserCannonCapitalDamageMultiplier = 0.167,
                        TurbolaserFighterDamageMultiplier = 0.5,
                        AutoResolveWeaponDamagePerStrength = 4.0 / 15.0,
                        AutoResolveCapitalWeaponRechargeMultiplier = 3.75,
                        AutoResolveTorpedoDamagePerStrength = 0.53333336,
                        AutoResolveFighterWeaponRechargeMultiplier = 3.751,
                        AutoResolveFighterShieldRechargePerCraft = 0.025,
                        AutoResolveFighterHullPerCraft = 8,
                        AutoResolveStagnationIterations = 1200,
                        AutoResolveRetreatStrengthRatio = 0.33,
                        AutoResolveMinimumManeuverRatio = 0.1,
                        AttackRunSelectionMaximumEvaluations = 1001,
                        AttackRunSelectionThresholdMultiplier = 0.5,
                        AttackRunTorpedoBudgetMultiplier = 0.53333336,
                        PlanetDestroyerSuperlaserRechargeIterations = 300,
                        PlanetDestroyerAttackRunIterations = 120,
                        PlanetDestroyerWithdrawalIterations = 150,
                    },
                },
            };
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "alliance" });
            return game;
        }

        /// <summary>
        /// Checks whether the opposing ready fleets condition is met.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <returns>True when the opposing ready fleets condition is met; otherwise false.</returns>
        private bool HasOpposingReadyFleets(Planet planet)
        {
            return planet
                    .GetChildren<Fleet>()
                    .Where(fleet => fleet.Movement == null)
                    .Select(fleet => fleet.GetOwnerInstanceID())
                    .Where(ownerInstanceId => !string.IsNullOrEmpty(ownerInstanceId))
                    .Distinct()
                    .Count() > 1;
        }

        /// <summary>
        /// Creates fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="shipCount">The ship count.</param>
        /// <param name="hullStrength">The hull strength.</param>
        /// <param name="weaponPower">The weapon power.</param>
        /// <param name="shieldRechargeRate">The shield recharge rate.</param>
        /// <returns>The created fleet.</returns>
        private Fleet CreateFleet(
            GameRoot game,
            string instanceId,
            string ownerId,
            Planet planet,
            int shipCount,
            int hullStrength,
            int weaponPower,
            int shieldRechargeRate = 5
        )
        {
            Fleet fleet = new Fleet { InstanceID = instanceId, OwnerInstanceID = ownerId };

            for (int i = 0; i < shipCount; i++)
            {
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = $"{instanceId}_ship{i}",
                    OwnerInstanceID = ownerId,
                    MaxHullStrength = hullStrength,
                    CurrentHullStrength = hullStrength,
                    ShieldRechargeRate = shieldRechargeRate,
                    Hyperdrive = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                    WeaponRecharge = Math.Max(weaponPower, 0),
                };

                // Add weapon arcs
                if (weaponPower > 0)
                {
                    ship.SetPrimaryWeapon(
                        HardpointWeaponType.Turbolaser,
                        weaponPower,
                        0,
                        0,
                        0,
                        100
                    );
                }

                fleet.AddChild(ship);
                ship.SetParent(fleet);
            }

            game.AttachNode(fleet, planet);
            return fleet;
        }

        /// <summary>
        /// Checks whether the hostile fleets condition is met.
        /// </summary>
        /// <param name="planet">The planet.</param>
        /// <returns>True when the hostile fleets condition is met; otherwise false.</returns>
        private static bool HasHostileFleets(Planet planet)
        {
            List<string> owners = planet
                .GetChildren<Fleet>()
                .Where(fleet => fleet.Movement == null)
                .Select(fleet => fleet.GetOwnerInstanceID())
                .Where(owner => !string.IsNullOrEmpty(owner))
                .Distinct()
                .ToList();

            return owners.Count > 1;
        }

        /// <summary>
        /// Creates fleet with fighters.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="shipCount">The ship count.</param>
        /// <param name="hullStrength">The hull strength.</param>
        /// <param name="weaponPower">The weapon power.</param>
        /// <param name="squadronSize">The squadron size.</param>
        /// <returns>The created fleet with fighters.</returns>
        private Fleet CreateFleetWithFighters(
            GameRoot game,
            string instanceId,
            string ownerId,
            Planet planet,
            int shipCount,
            int hullStrength,
            int weaponPower,
            int squadronSize
        )
        {
            Fleet fleet = CreateFleet(
                game,
                instanceId,
                ownerId,
                planet,
                shipCount,
                hullStrength,
                weaponPower
            );

            // Add fighters to first ship
            if (fleet.GetChildren<CapitalShip>().Count > 0)
            {
                Starfighter fighter = new Starfighter
                {
                    InstanceID = $"{instanceId}_fighter",
                    OwnerInstanceID = ownerId,
                    MaxSquadronSize = squadronSize,
                    CurrentSquadronSize = squadronSize,
                    LaserCannon = 5,
                    LaserRange = 100,
                    IonCannon = 3,
                    IonRange = 100,
                    Torpedoes = 2,
                    TorpedoRange = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                fleet.GetChildren<CapitalShip>()[0].StarfighterCapacity = 1;
                game.AttachNode(fighter, fleet.GetChildren<CapitalShip>()[0]);
            }

            return fleet;
        }

        [Test]
        public void CaptureTacticalCombat_QueuedCompletion_DoesNotSaveAnEndedBattle()
        {
            (GameRoot game, SpaceCombatCommands commands, _) = CreateTacticalEncounter();
            TacticalCombatSession battle = commands.BeginTacticalCombat();
            battle.Selection.QueueImmediateResult();

            Assert.Throws<InvalidOperationException>(commands.CaptureTacticalCombat);

            Assert.IsTrue(battle.IsComplete);
            Assert.IsNull(game.ActiveBattle.Resume);
        }

        [Test]
        public void RestoreTacticalCombat_ReorderedHardpoints_KeepsTheQueuedBank()
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            attacker.Components.Hardpoints.Clear();
            foreach (
                string componentID in new[]
                {
                    "outer-turbolaser",
                    "blocked-turbolaser",
                    "inner-turbolaser",
                }
            )
                attacker.Components.Hardpoints.Add(
                    new Hardpoint
                    {
                        ComponentID = componentID,
                        FiringArcs = new()
                        {
                            new()
                            {
                                Mode =
                                    componentID == "blocked-turbolaser"
                                        ? FiringArcMode.Blocked
                                        : FiringArcMode.Fire,
                            },
                        },
                        Banks = new()
                        {
                            new()
                            {
                                BankID = "laser",
                                WeaponType = HardpointWeaponType.Turbolaser,
                                Range = 300,
                                Projectile = new() { Damage = 5 },
                            },
                        },
                    }
                );

            TacticalCombatSession battle = commands.BeginTacticalCombat();
            CombatUnit source = battle.GetUnit(attacker.InstanceID);
            battle.SetTarget(
                battle.GetGroup(source),
                battle.Units.Single(unit => unit.Side != source.Side)
            );

            ActiveBattle.CommandState queuedShot = null;
            for (int frame = 0; frame < 500 && queuedShot == null; frame++)
            {
                if (battle.CanCaptureForSave)
                {
                    commands.CaptureTacticalCombat();
                    queuedShot = FindQueuedHardpointHit();
                    if (queuedShot != null)
                        break;
                }
                battle.Advance(50);
            }

            Assert.IsNotNull(queuedShot, "The checkpoint must include an aimed hardpoint hit.");
            Assert.AreEqual("laser", queuedShot.BankID);
            List<Hardpoint> mounts = ((CapitalShip)source.Unit).Components.Hardpoints;
            Hardpoint innerMount = mounts[2];
            mounts.RemoveAt(2);
            mounts.Insert(0, innerMount);

            string xml = SerializationHelper.Serialize(game.ActiveBattle);
            StringAssert.Contains("<ComponentID>outer-turbolaser</ComponentID>", xml);
            StringAssert.Contains("<BankID>laser</BankID>", xml);
            game.ActiveBattle = SerializationHelper.Deserialize<ActiveBattle>(xml);
            commands = CreateTacticalCommands(game);
            Assert.IsTrue(commands.RestoreSavedTacticalCombat());
            commands.CaptureTacticalCombat();

            ActiveBattle.CommandState restoredShot = FindQueuedHardpointHit();
            Assert.IsNotNull(restoredShot);
            Assert.AreEqual(queuedShot.ComponentID, restoredShot.ComponentID);
            Assert.AreEqual(queuedShot.BankID, restoredShot.BankID);
            Assert.AreEqual(queuedShot.Iteration, restoredShot.Iteration);
            Assert.AreEqual(queuedShot.Strength, restoredShot.Strength);

            ActiveBattle.CommandState FindQueuedHardpointHit() =>
                game.ActiveBattle.Resume.Commands.Find(command =>
                    command.Kind == ActiveBattle.CommandKind.Hit
                    && command.SourceID == attacker.InstanceID
                    && command.ComponentID == "outer-turbolaser"
                );
        }

        [TestCase("gunnery")]
        [TestCase("carrier")]
        [TestCase("withdrawal")]
        [TestCase("auto")]
        [TestCase("station")]
        [TestCase("repair")]
        public void ResolveCombat_SeededScenario_RecordsComparisonTrace(string scenario)
        {
            (List<string> trace, List<string> cues) = RunSeededCombat(scenario);
            string outputDirectory = Environment.GetEnvironmentVariable(
                "REBELLION_BATTLE_COMPARISON"
            );
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllLines(Path.Combine(outputDirectory, scenario + ".txt"), trace);
                File.WriteAllLines(Path.Combine(outputDirectory, scenario + ".cues.txt"), cues);
            }
        }

        [TestCase("gunnery", 0)]
        [TestCase("gunnery", 137)]
        [TestCase("carrier", 212)]
        [TestCase("carrier", 531)]
        [TestCase("recovery", 382)]
        [TestCase("withdrawal", 253)]
        [TestCase("station", 409)]
        [TestCase("repair", 863)]
        [TestCase("installed-weapons", 84)]
        public void CompleteTacticalCombat_Reloaded_MatchesUninterruptedBattle(
            string scenario,
            int reloadFrame
        )
        {
            (List<string> battle, List<string> cues) = RunSeededCombat(scenario);
            (List<string> restoredBattle, List<string> restoredCues) = RunSeededCombat(
                scenario,
                reloadFrame
            );

            CollectionAssert.AreEqual(battle, restoredBattle);
            CollectionAssert.AreEqual(cues, restoredCues);
        }

        /// <summary>
        /// Records tactical effects and campaign aftermath for a seeded encounter.
        /// </summary>
        /// <param name="scenario">The forces and commands to exercise.</param>
        /// <param name="reloadFrame">The optional frame at which battle XML is round-tripped.</param>
        /// <returns>The mechanics and authored audio cues in execution order.</returns>
        private (List<string> Trace, List<string> Cues) RunSeededCombat(
            string scenario,
            int? reloadFrame = null
        )
        {
            (GameRoot game, SpaceCombatCommands commands, CapitalShip attacker) =
                CreateTacticalEncounter();
            game.UseDeterministicRuntimeIdentifiers = true;
            Fleet fleet = attacker.GetParentOfType<Fleet>();
            Planet planet = fleet.GetParentOfType<Planet>();
            if (scenario is "carrier" or "recovery")
            {
                Starfighter fighter = TacticalTestData.CreateFighter();
                fighter.InstanceID = "launch-squadron";
                fighter.OwnerInstanceID = attacker.OwnerInstanceID;
                fighter.Hyperdrive = 0;
                attacker.StarfighterCapacity = 2;
                game.AttachNode(fighter, attacker);
                foreach (CapitalShip enemy in planet.GetChildren<CapitalShip>(recursive: true))
                    if (enemy != attacker)
                        enemy.MaxHullStrength = enemy.CurrentHullStrength = 2000;
            }
            if (scenario == "withdrawal")
            {
                CreatePlanet(game, "withdrawal-home", "FNEMP1");
                attacker.ClearPrimaryWeaponDamage();
            }

            if (scenario == "installed-weapons")
            {
                attacker.Components.Hardpoints.Clear();
                attacker.Components.Hardpoints.Add(
                    SerializationHelper.Deserialize<Hardpoint>(
                        @"<Hardpoint ComponentID=""missile-mount"">
                            <Position X=""0"" Y=""1"" Z=""2"" />
                            <FacingDegrees>0</FacingDegrees>
                            <Banks><Bank BankID='missile'>
                              <WeaponType>MissileLauncher</WeaponType>
                              <Range>300</Range>
                              <ShotsPerVolley>3</ShotsPerVolley>
                              <FireIntervalSeconds>0.125</FireIntervalSeconds>
                              <RandomCooldownSeconds Min=""1.0345"" Max=""1.4"" />
                              <Accuracy>0.9</Accuracy>
                              <AccuracyByTarget>
                                <Entry><Key>CapitalShip</Key><Value>1</Value></Entry>
                              </AccuracyByTarget>
                              <Projectile>
                                <Damage>5</Damage>
                                <Speed>40</Speed>
                                <DamageMultiplierByTarget>
                                  <Entry><Key>CapitalShip</Key><Value>2</Value></Entry>
                                </DamageMultiplierByTarget>
                              </Projectile>
                            </Bank></Banks>
                          </Hardpoint>"
                    )
                );
                attacker.Components.Hardpoints.Add(new Hardpoint { ComponentID = "hardpoint-1" });
                CapitalShip defender = planet
                    .GetChildren<CapitalShip>(recursive: true)
                    .Single(ship => ship != attacker);
                defender.ShieldGenerator = SerializationHelper.Deserialize<ShieldGenerator>(
                    @"<ShieldGenerator>
                        <Capacity>75</Capacity>
                        <RechargeRate>3</RechargeRate>
                      </ShieldGenerator>"
                );
            }

            const string stationID = "battle-station";
            const string attackRunFighterID = "attack-run-squadron";
            if (scenario is "station" or "repair")
            {
                CapitalShip enemy = planet
                    .GetChildren<CapitalShip>(recursive: true)
                    .Single(ship => ship != attacker);
                enemy.MaxHullStrength = enemy.CurrentHullStrength = 2000;
                attacker.ClearPrimaryWeaponDamage();
                if (scenario == "station")
                {
                    CapitalShip station = TacticalTestData.CreateCapital(
                        TacticalTestData.StationTypeID
                    );
                    station.InstanceID = stationID;
                    station.OwnerInstanceID = attacker.OwnerInstanceID;
                    station.MaxHullStrength = station.CurrentHullStrength = 4000;
                    game.AttachNode(station, fleet);
                    Starfighter fighter = TacticalTestData.CreateFighter();
                    fighter.InstanceID = attackRunFighterID;
                    fighter.OwnerInstanceID = enemy.OwnerInstanceID;
                    fighter.Torpedoes = 100;
                    enemy.StarfighterCapacity = 2;
                    game.AttachNode(fighter, enemy);
                }
                else
                {
                    attacker.Hyperdrive = 2;
                    attacker.Hyperdrives = new[]
                    {
                        attacker.Hyperdrives[0],
                        new Hyperdrive { Rating = 2 },
                    };
                    TacticalTestData.DamageComponents(attacker, TacticalShipSystem.Engines, 2);
                    attacker.Components.GetDrive(0).CurrentHealth = 0;
                    attacker.Components.GetDrive(1).CurrentHealth = 0;
                    attacker.DamageControl = 100;
                }
            }

            static string GetTraceWeapon(HardpointWeaponType weapon) =>
                weapon == HardpointWeaponType.TorpedoLauncher ? "Torpedo" : weapon.ToString();

            List<string> trace = new();
            List<string> cues = new();
            List<GameResult> results;
            if (scenario == "auto")
            {
                results = commands.ResolvePending(autoResolve: true);
            }
            else
            {
                TacticalCombatSession battle = commands.BeginTacticalCombat();
                int frame = 0;
                CombatUnit repairShip = null;
                bool attackRunFinished = false;
                bool reloaded = false;

                void AttachTrace()
                {
                    TacticalCombatBriefingSequence.Attach(battle);
                    battle.Audio.CueRequested += (cue, _, loop) =>
                        cues.Add($"cue {frame} {battle.SystemTime} {cue} {loop}");
                    battle.ShotFired += shot =>
                    {
                        if (
                            scenario == "installed-weapons"
                            && shot.Weapon == HardpointWeaponType.MissileLauncher
                            && shot.Source.InstanceID == attacker.InstanceID
                        )
                            Assert.AreEqual("missile-mount", shot.Mount?.ComponentID);
                        trace.Add(
                            FormattableString.Invariant(
                                $"shot {frame} {battle.SystemTime} {shot.Source.InstanceID} {shot.Target.InstanceID} {GetTraceWeapon(shot.Weapon)} {shot.Strength:R} {shot.ImpactDelay}"
                            )
                        );
                    };
                    battle.ImpactApplied += (unit, weapon, kind, _) =>
                        trace.Add(
                            $"impact {frame} {battle.SystemTime} {unit.InstanceID} {GetTraceWeapon(weapon)} {kind}"
                        );
                    battle.UnitDestroyed += unit =>
                        trace.Add($"destroyed {frame} {unit.InstanceID}");
                    battle.UnitWithdrawn += unit =>
                        trace.Add($"withdrawn {frame} {unit.InstanceID}");
                    battle.FighterRecovered += unit =>
                        trace.Add($"recovered {frame} {unit.InstanceID} {unit.CarrierID}");
                    if (scenario != "station")
                        return;
                    battle.AttackRunMovieRequested += request =>
                    {
                        trace.Add(
                            $"attack-run {frame} {battle.SystemTime} {request.AttackRun.State}"
                        );
                        attackRunFinished = true;
                    };
                    battle.SuperlaserFired += (source, target) =>
                        trace.Add(
                            $"superlaser {frame} {battle.SystemTime} {source.InstanceID} {target.InstanceID}"
                        );
                }
                AttachTrace();
                if (scenario is "gunnery" or "carrier" or "recovery" or "installed-weapons")
                    battle.SetTarget(
                        battle.GetGroup(battle.GetUnit(attacker.InstanceID)),
                        battle.Units.Single(unit => unit.Side != battle.PlayerSide)
                    );
                if (scenario == "withdrawal")
                    Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));

                if (scenario == "repair")
                {
                    repairShip = battle.GetUnit(attacker.InstanceID);
                    Assert.AreEqual(
                        2,
                        TacticalCombatDamage.GetDamage(repairShip, TacticalShipSystem.Engines)
                    );
                    Assert.AreEqual(
                        2,
                        TacticalCombatDamage.GetDamage(repairShip, TacticalShipSystem.Hyperdrive)
                    );
                    Assert.IsFalse(repairShip.HasHyperdrive);
                }
                if (scenario == "station")
                {
                    CombatUnit fighter = battle.GetUnit(attackRunFighterID);
                    Assert.AreEqual(stationID, battle.BattleStation.Unit.InstanceID);
                    Assert.IsTrue(battle.CanAttackBattleStation(fighter.Side));
                    CombatUnit target = battle.Units.Single(unit =>
                        unit.Side == fighter.Side && !unit.IsFighter
                    );
                    battle.SetOrder(
                        battle.GetGroup(fighter),
                        TacticalCombatOrder.AttackBattleStation
                    );
                    Assert.IsTrue(battle.FireSuperlaser(target));
                }
                for (; frame < 6000 && !battle.IsComplete; frame++)
                {
                    if (scenario == "recovery" && frame == 300)
                        battle.SetOrder(
                            battle.GetGroup(battle.GetUnit("launch-squadron")),
                            TacticalCombatOrder.Recover
                        );
                    if (frame == reloadFrame)
                    {
                        commands.CaptureTacticalCombat();
                        if (scenario == "carrier" && frame == 212)
                            Assert.IsTrue(
                                game.ActiveBattle.Resume.Commands.Any(command =>
                                    command.Kind == ActiveBattle.CommandKind.Launch
                                )
                            );
                        if (scenario == "recovery")
                            Assert.IsTrue(
                                game.ActiveBattle.Resume.Carriers.Any(carrier =>
                                    carrier.Bays.Any(bay =>
                                        bay.Recoveries.Any(recovery => recovery.HoldsReservation)
                                    )
                                )
                            );
                        CombatUnit.WeaponTimer savedTimer = null;
                        if (scenario == "installed-weapons")
                        {
                            CombatUnit shooter = battle.GetUnit(attacker.InstanceID);
                            savedTimer = shooter.GetWeaponTimers().Single();
                            Assert.AreEqual("missile-mount", savedTimer.ComponentID);
                            Assert.AreEqual("missile", savedTimer.BankID);
                            Assert.AreEqual(
                                "missile-mount",
                                attacker.GetHardpoints()[0].ComponentID
                            );
                            Assert.IsTrue(
                                game.ActiveBattle.Resume.Commands.Any(command =>
                                    command.Kind == ActiveBattle.CommandKind.FireWeapon
                                    && command.ComponentID == savedTimer.ComponentID
                                    && command.DueMilliseconds.HasValue
                                ),
                                "The checkpoint must include an in-progress burst."
                            );
                            Assert.IsTrue(
                                game.ActiveBattle.Resume.Commands.Any(command =>
                                    command.Kind == ActiveBattle.CommandKind.Hit
                                    && command.Weapon == HardpointWeaponType.MissileLauncher
                                    && command.ComponentID == savedTimer.ComponentID
                                    && command.DueMilliseconds.HasValue
                                ),
                                "The checkpoint must include a missile still in flight."
                            );
                            ((CapitalShip)shooter.Unit).Components.Hardpoints.Reverse();
                        }
                        string xml = SerializationHelper.Serialize(game.ActiveBattle);
                        StringAssert.DoesNotContain("<HardpointIndex>", xml);
                        game.ActiveBattle = SerializationHelper.Deserialize<ActiveBattle>(xml);
                        commands = CreateTacticalCommands(game);
                        Assert.IsTrue(commands.RestoreSavedTacticalCombat());
                        battle = commands.ActiveTacticalCombat;
                        Assert.IsTrue(battle.IsPaused);
                        if (savedTimer != null)
                        {
                            CombatUnit.WeaponTimer restoredTimer = battle
                                .GetUnit(attacker.InstanceID)
                                .GetWeaponTimers()
                                .Single();
                            Assert.AreEqual(savedTimer.ComponentID, restoredTimer.ComponentID);
                            Assert.AreEqual(
                                savedTimer.ReadyAtMilliseconds,
                                restoredTimer.ReadyAtMilliseconds
                            );
                            Assert.AreEqual(savedTimer.FiringBurst, restoredTimer.FiringBurst);
                            Assert.AreEqual(1, restoredTimer.HardpointIndex);
                        }
                        battle.IsPaused = false;
                        if (repairShip != null)
                            repairShip = battle.GetUnit(attacker.InstanceID);
                        AttachTrace();
                        reloaded = true;
                    }
                    if (
                        frame == 1800
                        && scenario
                            is "carrier"
                                or "gunnery"
                                or "recovery"
                                or "repair"
                                or "installed-weapons"
                    )
                        battle.RequestImmediateResult();
                    battle.Advance(50);
                    if (battle.PendingAttackRunMovie is TacticalCombatMovieRequest movie)
                    {
                        movie.Complete();
                        battle.RequestImmediateResult();
                    }
                    if (frame % 20 == 0 || battle.IsComplete)
                    {
                        if (repairShip != null)
                            trace.Add(
                                $"components {frame} {battle.SystemTime} {TacticalCombatDamage.GetDamage(repairShip, TacticalShipSystem.Engines)} {TacticalCombatDamage.GetDamage(repairShip, TacticalShipSystem.Hyperdrive)} {repairShip.HasHyperdrive}"
                            );
                        foreach (CombatUnit unit in battle.Units)
                            trace.Add(
                                FormattableString.Invariant(
                                    $"unit {frame} {battle.SystemTime} {unit.InstanceID} {unit.Status} {unit.CarrierID} {unit.Position.X:R} {unit.Position.Y:R} {unit.Position.Z:R} {unit.Hull:R} {unit.Shields:R}"
                                )
                            );
                    }
                }
                Assert.IsTrue(battle.IsComplete, scenario);
                if (scenario == "recovery")
                    Assert.IsTrue(
                        trace.Any(item => item.StartsWith("recovered ", StringComparison.Ordinal))
                    );
                Assert.AreEqual(
                    reloadFrame.HasValue,
                    reloaded,
                    "The test must reach the save frame."
                );
                if (scenario == "station")
                {
                    Assert.IsTrue(attackRunFinished, "The station attack should reach its movie.");
                    Assert.IsTrue(
                        trace.Any(item => item.StartsWith("superlaser ", StringComparison.Ordinal))
                    );
                }
                if (repairShip != null)
                {
                    Assert.Less(
                        TacticalCombatDamage.GetDamage(repairShip, TacticalShipSystem.Engines)
                            + TacticalCombatDamage.GetDamage(
                                repairShip,
                                TacticalShipSystem.Hyperdrive
                            ),
                        4
                    );
                    Assert.AreEqual(5, TacticalTestData.TotalComponentDamage(attacker));
                }
                results = commands.CompleteTacticalCombat(battle);
                if (repairShip != null)
                {
                    Assert.Less(TacticalTestData.TotalComponentDamage(attacker), 5);
                    trace.Add(
                        $"campaign-components {TacticalTestData.ComponentDamage(attacker, TacticalShipSystem.Engines)} {(attacker.Components.GetDrive(0).IsOperational ? 0 : 1)} {(attacker.Components.GetDrive(1).IsOperational ? 0 : 1)}"
                    );
                }
            }

            SpaceCombatResult result = results.OfType<SpaceCombatResult>().Single();
            trace.Add(
                $"result {result.Winner} {result.AttackerOutcome} {result.DefenderOutcome} {result.IterationsCompleted}"
            );
            foreach (ShipDamageResult damage in result.ShipDamage)
                trace.Add(
                    $"damage {damage.Ship.InstanceID} {damage.HullBefore} {damage.HullAfter} {TacticalTestData.TotalComponentDamage(damage.Ship)}"
                );
            foreach (FighterLossResult loss in result.FighterLosses)
                trace.Add($"loss {loss.Fighter.InstanceID} {loss.SquadsBefore} {loss.SquadsAfter}");
            foreach (FighterRecoveryResult recovery in result.FighterRecovery)
                trace.Add($"landing {recovery.Fighter.InstanceID} {recovery.Carrier?.InstanceID}");
            RecordReportRows(trace, "attack", result.AttackingUnits);
            RecordReportRows(trace, "defend", result.DefendingUnits);
            foreach (GameResult item in result.Events)
            {
                string destroyed = (item as GameObjectDestroyedResult)?.DestroyedObject?.InstanceID;
                trace.Add($"battle-event {item.GetType().Name} {item.Tick} {destroyed}");
            }
            foreach (GameResult item in results)
                trace.Add($"event {item.GetType().Name} {item.Tick}");
            foreach (CapitalShip ship in game.GetSceneNodesByType<CapitalShip>())
                trace.Add(
                    $"ship {ship.InstanceID} {ship.ParentInstanceID} {ship.CurrentHullStrength} {TacticalTestData.TotalComponentDamage(ship)} {ship.NextRepairTick}"
                );
            foreach (Starfighter fighter in game.GetSceneNodesByType<Starfighter>())
                trace.Add(
                    $"fighter {fighter.InstanceID} {fighter.ParentInstanceID} {fighter.CurrentSquadronSize}"
                );
            foreach (Fleet remaining in game.GetSceneNodesByType<Fleet>())
                trace.Add(
                    $"fleet {remaining.InstanceID} {remaining.ParentInstanceID} {remaining.Movement?.TicksRemaining()}"
                );
            trace.Add($"campaign-random-index {game.RandomIndex}");
            return (trace, cues);
        }

        /// <summary>
        /// Appends the original order and damage state of the reported participants to the comparison trace.
        /// </summary>
        /// <param name="trace">The comparison trace receiving the report rows.</param>
        /// <param name="side">The side label written into the trace.</param>
        /// <param name="units">The detached snapshots in report order.</param>
        private static void RecordReportRows(
            List<string> trace,
            string side,
            List<CombatUnitSnapshot> units
        )
        {
            foreach (CombatUnitSnapshot row in units)
                trace.Add(
                    $"report {side} {row.Unit.InstanceID} {row.Unit.ParentInstanceID} {row.WasOperational} {row.Damaged} {row.Destroyed} {row.Captured}"
                );
        }

        private sealed class OfficerWithoutReportCopy : Officer
        {
            /// <summary>
            /// Fails when the encounter tries to detach this passenger for its report.
            /// </summary>
            /// <returns>No copy is available.</returns>
            protected override BaseSceneNode CreateNodeCopy() =>
                throw new InvalidOperationException(
                    "The passenger cannot be copied for the report."
                );
        }

        /// <summary>
        /// Starts a tactical encounter with configurable withdrawal destinations for the defenders.
        /// </summary>
        /// <param name="fighterCount">The number of defending squadrons on the planet.</param>
        /// <param name="remoteBays">The number of squadrons the remote carrier can receive.</param>
        /// <param name="localBays">The local ship's capacity, or null to omit that ship.</param>
        /// <param name="blockDestination">Whether to blockade the friendly fallback planet.</param>
        /// <param name="seed">The random seed for the campaign and tactical encounter.</param>
        /// <returns>The campaign, combat services, active battle, ships and defending squadrons.</returns>
        private (
            GameRoot Game,
            SpaceCombatCommands Commands,
            SpaceCombatTickProcessor Processor,
            TacticalCombatSession Battle,
            CapitalShip RemoteCarrier,
            CapitalShip LocalShip,
            IReadOnlyList<Starfighter> Fighters
        ) CreateTacticalWithdrawalScenario(
            int fighterCount,
            int remoteBays,
            int? localBays,
            bool blockDestination = true,
            int seed = 2
        )
        {
            const string defender = "FNALL1";
            const string attacker = "FNEMP1";
            GameRoot game = TestGame.Create(
                TacticalTestData.ConfigureCampaignRules(TestConfig.Create())
            );
            game.GetFactions().Add(new Faction { InstanceID = defender });
            game.GetFactions().Add(new Faction { InstanceID = attacker });
            game.Summary.PlayerFactionID = defender;
            game.Random = new SystemRandomProvider(seed);
            game.SetFactionController(defender, "player1", PlayerControllerType.Human);
            (Planet combat, _) = CreatePlanet(game, "combat", owner: defender);
            (Planet blocked, _) = CreatePlanet(game, "blocked", owner: defender);
            (Planet remote, _) = CreatePlanet(game, "remote", owner: attacker);
            if (blockDestination)
                CreateFleet(game, "blockading", attacker, blocked, 1, 1000, 100);
            Fleet enemy = CreateFleet(game, "enemy", attacker, combat, 1, 1000, 100);
            enemy.GetChildren<CapitalShip>().Single().TypeID = "CSEM006";
            Fleet carrierFleet = CreateFleet(game, "carrier", defender, remote, 1, 1000, 100);
            CapitalShip carrier = carrierFleet.GetChildren<CapitalShip>().Single();
            carrier.StarfighterCapacity = remoteBays;
            for (int index = 0; index < fighterCount; index++)
            {
                game.AttachNode(
                    new Starfighter
                    {
                        InstanceID = $"retreating-fighter-{index}",
                        TypeID = "SFAL01",
                        OwnerInstanceID = defender,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                        MaxSquadronSize = 12,
                        CurrentSquadronSize = 12,
                        Hyperdrive = 1,
                        SublightSpeed = 9,
                        Agility = 5,
                        LaserCannon = 5,
                        LaserRange = 12,
                    },
                    combat
                );
            }
            CapitalShip localShip = null;
            if (localBays.HasValue)
            {
                Fleet fleet = CreateFleet(game, "local-fleet", defender, combat, 1, 600, 0);
                localShip = fleet.GetChildren<CapitalShip>().Single();
                localShip.TypeID = "ALCS008";
                localShip.SublightSpeed = 4;
                localShip.StarfighterCapacity = localBays.Value;
            }
            SpaceCombatCommands manager = CreateTacticalCommands(game, (uint)seed);
            SpaceCombatTickProcessor processor = new(manager);
            Assert.IsNotEmpty(processor.ProcessTick(game));
            TacticalCombatSession battle = manager.BeginTacticalCombat();
            battle.SetAutomated(CombatSide.Attacker, false);
            battle.SetAutomated(CombatSide.Defender, false);
            return (
                game,
                manager,
                processor,
                battle,
                carrier,
                localShip,
                combat.GetChildren<Starfighter>()
            );
        }

        /// <summary>
        /// Orders the player to withdraw and checks that the encounter finishes.
        /// </summary>
        /// <param name="battle">The active tactical encounter.</param>
        private static void FinishWithdrawal(TacticalCombatSession battle)
        {
            Assert.IsTrue(battle.BeginWithdrawal(battle.PlayerSide));
            for (int frame = 0; frame < 6000 && !battle.IsComplete; frame++)
                battle.Advance(50);
            Assert.IsTrue(battle.IsComplete);
        }
    }
}
