using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    /// <summary>
    /// Tests strategy-level space combat detection, application, and reporting.
    /// </summary>
    [TestFixture]
    public class SpaceCombatCommandsTests : CombatTestBase
    {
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

            TryResolveCombat(manager, empireFleet, allianceFleet, out _);

            Assert.AreEqual(12, inTransitFighter.CurrentSquadronSize);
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

        [Test]
        public void Resolve_SurvivingCarrierWithHyperdriveFighter_PreservesOccupiedBay()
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
            Starfighter displaced = AttachWithdrawalFighter(game, destroyedCarrier, "displaced", 0);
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
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(displaced.InstanceID));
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
                empireWasAttacker
                    ? SpaceCombatResult.BattleOutcome.Defender
                    : SpaceCombatResult.BattleOutcome.Attacker,
                combatResult.Winner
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

        [Test]
        public void ResolvePendingRetreat_MixedHyperdrives_MovesOnlyShipWithWorkingDrive()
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
            strandedShip.Hyperdrive = 80;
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

        [Test]
        public void Resolve_ShipDestroyedWithSurvivingShip_OfficerMovedToSurvivingShip()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new SequenceRNG();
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
        public void ResolvePending_ManualResolution_ClearsPendingWithoutDamage()
        {
            (_, SpaceCombatCommands commands, Fleet empireFleet, Fleet allianceFleet) =
                CreatePendingEncounter(failResolution: true);

            List<GameResult> results = commands.ResolvePending(false);

            Assert.IsEmpty(results);
            Assert.IsFalse(commands.HasPendingDecision);
            Assert.IsFalse(empireFleet.IsInCombat);
            Assert.IsFalse(allianceFleet.IsInCombat);
            Assert.AreEqual(100, empireFleet.GetChildren<CapitalShip>()[0].CurrentHullStrength);
            Assert.AreEqual(100, allianceFleet.GetChildren<CapitalShip>()[0].CurrentHullStrength);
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
            destroyedCarrier.SetPrimaryWeapon(
                HardpointWeaponType.Turbolaser,
                new int[] { 20, 0, 0, 0, 100 }
            );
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
                        new int[] { weaponPower, 0, 0, 0, 100 }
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
    }
}
