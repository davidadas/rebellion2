using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class BombardmentCommandsTests : CombatTestBase
    {
        [Test]
        public void TryBombardPlanet_DuplicateFleetSnapshots_RejectsWithoutPublishing()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            Fleet copy = new Fleet { InstanceID = fleet.InstanceID };
            Fleet[] selected = { fleet, copy };
            BombardmentCommands commands = MakeBombardment(game, new ThrowingRNG());
            commands.ResultsProduced += _ => Assert.Fail("Rejected orders cannot publish.");

            Assert.IsFalse(
                new BombardmentQueries(game).CanBombardPlanet(
                    selected,
                    planet,
                    BombardmentType.Military
                )
            );
            Assert.IsFalse(
                commands.TryBombardPlanet(
                    selected,
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );
            Assert.IsNull(result);
            Assert.IsFalse(fleet.IsInCombat);
        }

        [Test]
        public void TryBombardPlanet_ValidCommand_PublishesCompletedResultBatch()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            IReadOnlyList<GameResult> publishedResults = null;
            system.ResultsProduced += results => publishedResults = results;

            Assert.IsTrue(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            Assert.IsNotNull(publishedResults);
            Assert.AreSame(result, publishedResults[0]);
            Assert.IsTrue(publishedResults.OfType<PlanetGarrisonChangedResult>().Any());
        }

        [Test]
        public void TryBombardPlanet_MilitaryBombardment_TargetsDefendersOnly()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Regiment regiment = AddRegiment(game, planet, "defender", "empire");
            Building mine = AddBuilding(game, planet, "mine", "empire", BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            CollectionAssert.Contains(result.DestroyedRegiments, regiment);
            CollectionAssert.DoesNotContain(result.DestroyedBuildings, mine);
            Assert.AreEqual("alliance", result.AttackerOwnerInstanceID);
            Assert.AreEqual("empire", result.DefenderOwnerInstanceID);
            CollectionAssert.Contains(
                result.AttackingUnits.Select(unit => unit.Unit.GetInstanceID()),
                fleet.GetChildren<CapitalShip>()[0].GetInstanceID()
            );
            CollectionAssert.Contains(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                regiment.GetInstanceID()
            );
            CollectionAssert.Contains(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                mine.GetInstanceID()
            );
            Assert.AreNotSame(
                fleet.GetChildren<CapitalShip>()[0],
                result
                    .AttackingUnits.Single(unit =>
                        unit.Unit.GetInstanceID()
                        == fleet.GetChildren<CapitalShip>()[0].GetInstanceID()
                    )
                    .Unit
            );
            Assert.AreSame(
                planet,
                result.Events.OfType<PlanetGarrisonChangedResult>().Single().Planet
            );
            Assert.AreEqual(10, planet.EnergyCapacity);
        }

        [Test]
        public void TryBombardPlanet_InboundDefender_ReportListsOnlyOfficersAtPlanet()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Officer inbound = EntityFactory.CreateOfficer("inbound", "empire");
            inbound.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 2);
            game.AttachNode(inbound, planet);
            game.AttachNode(EntityFactory.CreateOfficer("present", "empire"), planet);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new[] { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );
            CombatReport report = CombatReport.Capture(result, "alliance", null, null);

            CollectionAssert.AreEqual(
                new[] { "present" },
                report
                    .DefendingUnits.Where(unit =>
                        unit.Category == CombatReportUnitCategory.Personnel
                    )
                    .Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void TryBombardPlanet_InTransitDefendingFleet_OmitsFleetUnitsFromResult()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Regiment defender = AddRegiment(game, planet, "defender", "empire");
            Fleet defendingFleet = AddBombardmentFleet(game, planet, "empire", bombardment: 0);
            defendingFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            CapitalShip inTransitShip = defendingFleet.GetChildren<CapitalShip>()[0];
            Fleet attackingFleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { attackingFleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            CollectionAssert.Contains(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                defender.GetInstanceID()
            );
            CollectionAssert.DoesNotContain(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                inTransitShip.GetInstanceID()
            );
        }

        [Test]
        public void TryBombardPlanet_AttackingFleetWithWaypoints_ClearsRoute()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            fleet.Waypoints.Add("next-planet");

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out _
                    )
            );

            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public void TryBombardPlanet_CivilianTargetDestroyed_DoesNotApplyPoliticalReaction()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector sector) = CreatePlanet(game, "p1", "empire", energy: 10);
            planet.PopularSupport["alliance"] = 30;
            planet.PopularSupport["empire"] = 70;
            Planet secondPlanet = AddPlanet(game, sector, "p2", "empire");
            secondPlanet.PopularSupport["alliance"] = 30;
            secondPlanet.PopularSupport["empire"] = 70;
            AddBuilding(game, planet, "mine", "empire", BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Civilian,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(30, planet.GetPopularSupport("alliance"));
            Assert.AreEqual(30, secondPlanet.GetPopularSupport("alliance"));
            Assert.IsNull(result.OwnershipChange);
        }

        [Test]
        public void TryBombardPlanet_CivilianBombardment_AppliesCoreSupportPenalties()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                "empire",
                energy: 10
            );
            planet.PopularSupport["alliance"] = 30;
            planet.PopularSupport["empire"] = 70;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", "empire");
            secondPlanet.PopularSupport["alliance"] = 30;
            secondPlanet.PopularSupport["empire"] = 70;
            Building mine = AddBuilding(game, planet, "mine", "empire", BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentResult result = TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Civilian
            );

            CollectionAssert.Contains(result.DestroyedBuildings, mine);
            Assert.AreEqual(6, planet.GetPopularSupport("alliance"));
            Assert.AreEqual(94, planet.GetPopularSupport("empire"));
            Assert.AreEqual(26, secondPlanet.GetPopularSupport("alliance"));
            Assert.AreEqual(74, secondPlanet.GetPopularSupport("empire"));
        }

        [Test]
        public void TryBombardPlanet_CivilianBombardment_SupportFlipCarriesNotificationContext()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", owner: null, energy: 10);
            planet.PopularSupport["alliance"] = 61;
            planet.PopularSupport["empire"] = 39;
            AddBuilding(game, planet, "mine", ownerId: null, BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentResult result = TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Civilian
            );

            Assert.AreEqual("empire", planet.GetOwnerInstanceID());
            Assert.AreEqual(
                PlanetOwnershipChangeReason.PopularSupport,
                result.OwnershipChange.Reason
            );
            CollectionAssert.Contains(
                result.OwnershipChange.ObserverFactionInstanceIDs,
                "alliance"
            );
        }

        [Test]
        public void TryBombardPlanet_CivilianBombardment_ShiftsSectorSupport()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                owner: null,
                energy: 10
            );
            planet.PopularSupport["alliance"] = 61;
            planet.PopularSupport["empire"] = 39;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", "empire");
            secondPlanet.PopularSupport["alliance"] = 30;
            secondPlanet.PopularSupport["empire"] = 70;
            AddBuilding(game, planet, "mine", ownerId: null, BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Civilian
            );

            Assert.AreEqual(25, secondPlanet.GetPopularSupport("alliance"));
            Assert.AreEqual(75, secondPlanet.GetPopularSupport("empire"));
        }

        [Test]
        public void TryBombardPlanet_EmpireCivilianBombardment_AppliesFullCorePenalty()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            planet.PopularSupport["alliance"] = 70;
            planet.PopularSupport["empire"] = 30;
            AddBuilding(game, planet, "mine", "alliance", BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "empire", bombardment: 1);

            TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Civilian
            );

            Assert.AreEqual(7, planet.GetPopularSupport("empire"));
            Assert.AreEqual(93, planet.GetPopularSupport("alliance"));
        }

        [TestCase("alliance", "empire", 8, 28)]
        [TestCase("empire", "alliance", 9, 29)]
        public void TryBombardPlanet_CivilianBombardment_AppliesOuterRimSupportPenalties(
            string attackerId,
            string defenderId,
            int expectedTargetSupport,
            int expectedPlanetSupport
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                defenderId,
                energy: 10
            );
            planetSector.SectorType = PlanetSectorType.OuterRim;
            planet.PopularSupport[attackerId] = 30;
            planet.PopularSupport[defenderId] = 70;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", defenderId);
            secondPlanet.PopularSupport[attackerId] = 30;
            secondPlanet.PopularSupport[defenderId] = 70;
            AddBuilding(game, planet, "mine", defenderId, BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, attackerId, bombardment: 1);

            TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Civilian
            );

            Assert.AreEqual(expectedTargetSupport, planet.GetPopularSupport(attackerId));
            Assert.AreEqual(expectedPlanetSupport, secondPlanet.GetPopularSupport(attackerId));
        }

        [Test]
        public void TryBombardPlanet_GeneralBombardment_CanDamageEnergyAndRawResources()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            planet.NumRawResourceNodes = 1;
            planet.AllocatedEnergy = 3;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 2);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 10, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(1, result.EnergyCapacityDamage);
            Assert.AreEqual(1, result.RawResourceDamage);
            Assert.Zero(planet.EnergyCapacity);
            Assert.Zero(planet.NumRawResourceNodes);
            Assert.AreEqual(3, planet.AllocatedEnergy);
        }

        [Test]
        public void TryBombardPlanet_TwoPlanetaryShields_AbsorbTheirFullCombinedStrength()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Building firstShield = AddBuilding(
                game,
                planet,
                "shield-1",
                "empire",
                BuildingType.Defense
            );
            firstShield.ShieldStrength = 40;
            Building secondShield = AddBuilding(
                game,
                planet,
                "shield-2",
                "empire",
                BuildingType.Defense
            );
            secondShield.ShieldStrength = 40;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 5);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(5, result.BombardmentStrength);
            Assert.AreEqual(80, result.ShieldStrength);
            Assert.Zero(result.StrikeAttempts);
        }

        [Test]
        public void TryBombardPlanet_DeathStarShield_DoesNotReduceBombardment()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building shield = AddBuilding(
                game,
                planet,
                "death-star-shield",
                "empire",
                BuildingType.Defense
            );
            shield.ProtectedUnitTypeIDs.Add("CSEM015");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            Assert.Zero(result.ShieldStrength);
            Assert.AreEqual(1, result.StrikeAttempts);
        }

        [Test]
        public void TryBombardPlanet_DamagedShipAndFighter_UseEffectiveBombardment()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Fleet fleet = AddBombardmentFleet(
                game,
                planet,
                "alliance",
                bombardment: 10,
                currentHull: 50
            );
            CapitalShip ship = fleet.GetChildren<CapitalShip>()[0];
            ship.StarfighterCapacity = 1;
            Starfighter fighter = new Starfighter
            {
                InstanceID = "fighter",
                OwnerInstanceID = "alliance",
                Bombardment = 10,
                MaxSquadronSize = 10,
                CurrentSquadronSize = 5,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fighter, ship);
            Officer admiral = new Officer
            {
                InstanceID = "admiral",
                OwnerInstanceID = "alliance",
                CurrentRank = OfficerRank.Admiral,
            };
            admiral.SetBaseRating(SkillRating.Leadership, 40);
            game.AttachNode(admiral, ship);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(20, result.BombardmentStrength);
        }

        [Test]
        public void TryBombardPlanet_KdyAndLnr_ResolveShieldBeforeHullDamage()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 30;
            Building kdy = AddBuilding(game, planet, "kdy", "empire", BuildingType.Weapon);
            kdy.DefenseWeaponEffect = DefenseWeaponEffect.ShieldDamage;
            kdy.WeaponPower = 30;
            Officer captive = new Officer
            {
                InstanceID = "captive",
                OwnerInstanceID = "alliance",
                IsMain = true,
                IsCaptured = true,
                CurrentRank = OfficerRank.General,
            };
            captive.SetBaseRating(SkillRating.Leadership, 400);
            game.AttachNode(captive, planet);
            Officer general = AddOfficer(game, planet, "general", "empire", isMain: true);
            general.CurrentRank = OfficerRank.General;
            general.SetBaseRating(SkillRating.Leadership, 40);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip ship = fleet.GetChildren<CapitalShip>()[0];
            ship.MaxShieldStrength = 100;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 0 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(80, ship.CurrentHullStrength);
            Assert.AreEqual(1, result.AttackerShipDamage.Count);
            Assert.AreEqual(
                20,
                result.AttackerShipDamage[0].HullBefore - result.AttackerShipDamage[0].HullAfter
            );
            Assert.AreEqual(100, result.DefenseFireAbsorbedByShields);
            Assert.Greater(ship.NextRepairTick, game.CurrentTick);
        }

        [Test]
        public void TryBombardPlanet_DefenseFireAbsorbedByShields_RecordsShieldEffectWithoutHullDamage()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 30;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip ship = fleet.GetChildren<CapitalShip>()[0];
            ship.MaxShieldStrength = 100;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(100, ship.CurrentHullStrength);
            Assert.IsEmpty(result.AttackerShipDamage);
            Assert.AreEqual(30, result.DefenseFireAbsorbedByShields);
        }

        [Test]
        public void TryBombardPlanet_DefenseFireBelowSystemDamageThreshold_PreservesComponents()
        {
            (GameRoot game, Planet planet, Fleet fleet, CapitalShip ship) =
                CreateSystemDamageBattle();

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 29 }))
                    .TryBombardPlanet(
                        new[] { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.IsNull(result.AttackerShipDamage.Single().ComponentDamage);
            Assert.IsFalse(ship.GetInstalledComponents().Any(part => part.CurrentHealth.HasValue));
        }

        [TestCase(0, "shield", 75)]
        [TestCase(16, "weapon", 75)]
        [TestCase(31, "tractor", 75)]
        [TestCase(41, "engine", 75)]
        [TestCase(46, "drive", 0)]
        public void TryBombardPlanet_DefenseFireSystemDamageRoll_DamagesSelectedComponent(
            int outcome,
            string componentId,
            double expectedHealth
        )
        {
            (GameRoot game, Planet planet, Fleet fleet, CapitalShip ship) =
                CreateSystemDamageBattle();

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 30, outcome }))
                    .TryBombardPlanet(
                        new[] { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            ComponentDamageResult change = result
                .AttackerShipDamage.Single()
                .ComponentDamage.Single();
            Assert.AreEqual(componentId, change.ComponentID);
            Assert.AreEqual(expectedHealth, change.CurrentHealth);
            Assert.AreEqual(
                expectedHealth,
                ship.GetInstalledComponents()
                    .Single(part => part.ComponentID == componentId)
                    .CurrentHealth
            );
        }

        [Test]
        public void TryBombardPlanet_DefenseFire_DeterminesSurvivingBombardmentStrength()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 100;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip destroyedShip = fleet.GetChildren<CapitalShip>()[0];
            CapitalShip survivingShip = new CapitalShip
            {
                InstanceID = "survivor",
                OwnerInstanceID = "alliance",
                Bombardment = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(survivingShip, fleet);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 1, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            CollectionAssert.Contains(result.DestroyedCapitalShips, destroyedShip);
            Assert.AreEqual(1, result.BombardmentStrength);
            Assert.AreEqual(1, result.StrikeAttempts);
            Assert.AreEqual(1, result.EnergyCapacityDamage);
        }

        [Test]
        public void TryBombardPlanet_DefenseFireDestroysLastBlockadingShip_ReportsBlockadeEnd()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            Building groundCannon = AddBuilding(
                game,
                planet,
                "ground-cannon",
                "empire",
                BuildingType.Weapon
            );
            groundCannon.WeaponPower = 100;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, planet));
            BlockadeChangedResult blockade = result.Events.OfType<BlockadeChangedResult>().Single();
            Assert.AreSame(planet, blockade.Planet);
            Assert.IsNull(blockade.BlockadingFleet);
            Assert.IsFalse(blockade.Blockaded);
        }

        [Test]
        public void TryBombardPlanet_AssignedReinforcements_ReportsOnlyUnitsThatHaveArrived()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            carrier.StarfighterCapacity = 2;
            Starfighter building = EntityFactory.CreateStarfighter("building", "alliance");
            building.ManufacturingStatus = ManufacturingStatus.Building;
            game.AttachNode(building, carrier);
            Starfighter delivering = EntityFactory.CreateStarfighter("delivering", "alliance");
            delivering.ManufacturingStatus = ManufacturingStatus.Delivering;
            game.AttachNode(delivering, carrier);
            Officer inbound = EntityFactory.CreateOfficer("incoming", "empire");
            inbound.Movement = TestMovement.Create();
            game.AttachNode(inbound, planet);
            Regiment queued = AddRegiment(game, planet, "queued", "empire");
            queued.ManufacturingStatus = ManufacturingStatus.Building;
            Regiment defender = AddRegiment(game, planet, "defender", "empire");

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 1, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(0, carrier.GetExcessStarfighterCapacity());
            Assert.AreEqual(carrier.InstanceID, result.AttackingUnits.Single().Unit.InstanceID);
            Assert.AreEqual(defender.InstanceID, result.DefendingUnits.Single().Unit.InstanceID);
            CombatReport report = CombatReport.Capture(result, "alliance", null, null);
            Assert.AreEqual(carrier.InstanceID, report.AttackingUnits.Single().InstanceID);
            Assert.AreEqual(defender.InstanceID, report.DefendingUnits.Single().InstanceID);
        }

        [Test]
        public void TryBombardPlanet_GroundCannonDestroysCarrier_DestroysEmbarkedCombatUnits()
        {
            var (game, fallback, carrier, _, bombard) = CreateCarrierBattle();
            carrier.StarfighterCapacity = 2;
            carrier.RegimentCapacity = 2;
            Starfighter starfighter = EntityFactory.CreateStarfighter(
                "embarked-starfighter",
                "alliance"
            );
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            starfighter.Hyperdrive = 1;
            Regiment regiment = EntityFactory.CreateRegiment("embarked-regiment", "alliance");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "embarked-special-forces",
                OwnerInstanceID = "alliance",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(starfighter, carrier);
            game.AttachNode(regiment, carrier);
            game.AttachNode(specialForces, carrier);
            Starfighter inbound = EntityFactory.CreateStarfighter("incoming", "alliance");
            inbound.ManufacturingStatus = ManufacturingStatus.Complete;
            inbound.Hyperdrive = 1;
            inbound.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 2);
            game.AttachNode(inbound, carrier);
            Regiment reinforcement = EntityFactory.CreateRegiment("reinforcement", "alliance");
            reinforcement.ManufacturingStatus = ManufacturingStatus.Complete;
            reinforcement.Movement = TestMovement.Create(transitTicks: 12, ticksElapsed: 3);
            game.AttachNode(reinforcement, carrier);

            BombardmentResult result = bombard();

            CollectionAssert.Contains(result.DestroyedCapitalShips, carrier);
            Assert.AreSame(fallback, inbound.GetParent());
            Assert.AreSame(fallback, reinforcement.GetParent());
            Assert.AreEqual(3, reinforcement.Movement.TicksElapsed);
            Assert.AreEqual(2, inbound.Movement.TicksElapsed);
            Assert.AreSame(inbound, game.GetSceneNodeByInstanceID<Starfighter>(inbound.InstanceID));
            Assert.IsFalse(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(loss =>
                        loss.DestroyedObject == inbound || loss.DestroyedObject == reinforcement
                    )
            );
            CollectionAssert.AreEquivalent(
                new[]
                {
                    carrier.InstanceID,
                    starfighter.InstanceID,
                    regiment.InstanceID,
                    specialForces.InstanceID,
                },
                result.AttackingUnits.Select(unit => unit.Unit.InstanceID)
            );
            Assert.IsTrue(result.AttackingUnits.All(unit => unit.Destroyed));
            Assert.IsNull(
                game.GetSceneNodeByInstanceID<Starfighter>(
                    starfighter.InstanceID,
                    includeDisabled: true
                )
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
            CollectionAssert.Contains(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Select(destruction => destruction.DestroyedObject)
                    .ToList(),
                specialForces
            );
        }

        [Test]
        public void TryBombardPlanet_CarrierDestroyed_ReportIncludesAllEmbarkedLosses()
        {
            var (game, _, carrier, _, bombard) = CreateCarrierBattle();
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "alliance");
            Regiment regiment = EntityFactory.CreateRegiment("regiment", "alliance");
            SpecialForces team = new SpecialForces
            {
                InstanceID = "team",
                OwnerInstanceID = "alliance",
            };
            foreach (IManufacturable unit in new IManufacturable[] { fighter, regiment, team })
            {
                unit.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(unit, carrier);
            }

            CombatReport report = CombatReport.Capture(bombard(), "empire", null, null);

            CollectionAssert.AreEquivalent(
                new[]
                {
                    carrier.InstanceID,
                    fighter.InstanceID,
                    regiment.InstanceID,
                    team.InstanceID,
                },
                report.AttackingUnits.Where(unit => unit.Destroyed).Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void TryBombardPlanet_CarrierDestroyedBeforeArrival_RedirectsIncomingFighter()
        {
            var (game, home, carrier, movement, bombard) = CreateCarrierBattle();
            Starfighter fighter = EntityFactory.CreateStarfighter("incoming", "alliance");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.Hyperdrive = 1;
            game.AttachNode(fighter, home);
            Assert.IsTrue(movement.TryMoveUnits(new[] { fighter }, carrier, "alliance"));
            MovementState journey = fighter.Movement;

            BombardmentResult result = bombard();

            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.AreSame(home, fighter.GetParent());
            Assert.AreSame(journey, fighter.Movement);
            Assert.AreEqual(home.InstanceID, journey.NextLeg.DestinationPlanetInstanceID);
            Assert.IsFalse(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(e => e.DestroyedObject == fighter)
            );
        }

        [Test]
        public void TryBombardPlanet_CarrierDestroyedDuringConstruction_KeepsOrderAtShipyard()
        {
            var (game, home, carrier, movement, bombard) = CreateCarrierBattle();
            var (fighter, production) = OrderFighter(game, home, carrier, movement);

            BombardmentResult result = bombard();

            Assert.AreSame(home, fighter.GetParent());
            Assert.AreSame(fighter, home.GetManufacturingQueue()[ManufacturingType.Ship].Single());
            Assert.IsNull(fighter.ManufacturingDestinationID);
            Assert.IsNull(fighter.Movement);
            Assert.IsFalse(
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Any(e => e.DestroyedObject == fighter)
            );
            production.ProcessTick(game);
            Assert.AreEqual(ManufacturingStatus.Complete, fighter.ManufacturingStatus);
            Assert.AreSame(fighter, game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
        }

        [Test]
        public void TryBombardPlanet_CarrierDestroyedDuringDelivery_RedirectsFighterToProducer()
        {
            var (game, home, carrier, movement, bombard) = CreateCarrierBattle();
            var (fighter, production) = OrderFighter(game, home, carrier, movement);
            production.ProcessTick(game);
            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
            MovementState outbound = fighter.Movement;

            bombard();

            Assert.AreSame(home, fighter.GetParent());
            Assert.AreSame(outbound, fighter.Movement);
            Assert.AreEqual(home.InstanceID, outbound.NextLeg.DestinationPlanetInstanceID);
            Assert.AreEqual(ManufacturingStatus.Delivering, fighter.ManufacturingStatus);
        }

        [Test]
        public void TryBombardPlanet_UnfinishedFighter_DefenderReportExcludesOrder()
        {
            var (game, home, carrier, movement, bombard) = CreateCarrierBattle(weaponPower: 0);
            OrderFighter(game, home, carrier, movement);

            CombatReport report = CombatReport.Capture(bombard(), "empire", null, null);

            CollectionAssert.AreEqual(
                new[] { carrier.InstanceID },
                report.AttackingUnits.Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void TryBombardPlanet_DefenseFireDestroysCarrier_RelocatesInactiveOfficer()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            (Planet fallback, _) = CreatePlanet(game, "fallback", "alliance", energy: 1);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 100;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            Officer officer = new Officer
            {
                InstanceID = "officer",
                OwnerInstanceID = "alliance",
                IsEnabled = false,
            };
            game.AttachNode(officer, carrier);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0 })
            );
            system.ResultsProduced += results => resultBus.Publish(results);

            Assert.IsTrue(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.General,
                    out _
                )
            );

            Assert.AreSame(fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.IsFalse(officer.IsEnabled);
        }

        [Test]
        public void TryBombardPlanet_DefenseFireDestroysCarrier_RelocatesActiveOfficer()
        {
            GameRoot game = CreateGame();
            game.Config.Assassination.KillProbability = 0;
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            (Planet fallback, _) = CreatePlanet(game, "fallback", "alliance", energy: 1);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 100;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            Officer officer = new Officer { InstanceID = "officer", OwnerInstanceID = "alliance" };
            game.AttachNode(officer, carrier);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, new MovementQueries(game)).Connect(resultBus);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0 })
            );
            system.ResultsProduced += results => resultBus.Publish(results);

            Assert.IsTrue(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.General,
                    out _
                )
            );

            Assert.AreSame(
                officer,
                game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
            Assert.AreSame(fallback, officer.GetParent());
            Assert.IsNotNull(officer.Movement);
            Assert.IsTrue(officer.IsEnabled);
        }

        [Test]
        public void TryBombardPlanet_StrikeResistance_MustBeLowerThanRoll()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building mine = AddBuilding(game, planet, "mine", "empire", BuildingType.Mine);
            mine.Bombardment = 9;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 2);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 9, 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Civilian,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(1, result.SuccessfulStrikes);
            CollectionAssert.Contains(result.DestroyedBuildings, mine);
        }

        [Test]
        public void TryBombardPlanet_MilitaryCollateral_CanDestroyCivilianTarget()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Regiment regiment = AddRegiment(game, planet, "defender", "empire");
            Building mine = AddBuilding(game, planet, "mine", "empire", BuildingType.Mine);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentResult result = TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 0, 10, 0, 10 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.Military
            );

            CollectionAssert.Contains(result.DestroyedRegiments, regiment);
            CollectionAssert.Contains(result.DestroyedBuildings, mine);
            Assert.AreEqual(2, result.SuccessfulStrikes);
            Assert.Less(planet.GetPopularSupport("alliance"), 50);
            Assert.AreEqual("empire", planet.GetOwnerInstanceID());
            Assert.IsNull(result.OwnershipChange);
        }

        [Test]
        public void TryBombardPlanet_AllianceHeadquarters_ReportsDestructionWithoutApplyingHeadquartersState()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            planet.IsHeadquarters = true;
            game.GetFactionByOwnerInstanceID("alliance").HQInstanceID = planet.InstanceID;
            Fleet fleet = AddBombardmentFleet(game, planet, "empire", bombardment: 1);
            BombardmentCommands commands = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            Assert.IsTrue(result.HeadquartersDestroyed);
            Assert.IsTrue(planet.IsHeadquarters);
            Assert.AreEqual(
                planet.InstanceID,
                game.GetFactionByOwnerInstanceID("alliance").HQInstanceID
            );
            Assert.IsFalse(game.GetFactionByOwnerInstanceID("alliance").HasLostHeadquarters);
            Assert.IsFalse(planet.IsDestroyed);
            Assert.IsEmpty(result.Events.OfType<HeadquartersLostResult>());
        }

        [TestCase(false, true)]
        [TestCase(false, false)]
        [TestCase(true, true)]
        public void TryBombardPlanet_MobileHeadquarters_OnlyHitsStationaryTrackedBuilding(
            bool inTransit,
            bool marker
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            planet.IsHeadquarters = marker;
            Building decoy = AddBuilding(
                game,
                planet,
                "decoy",
                "alliance",
                BuildingType.Headquarters
            );
            Building headquarters = AddBuilding(
                game,
                planet,
                "hq",
                "alliance",
                BuildingType.Headquarters
            );
            var defender = game.GetFactionByOwnerInstanceID("alliance");
            defender.Settings.Headquarters.IsMobile = true;
            defender.HQInstanceID = planet.InstanceID;
            defender.HeadquartersUnitInstanceID = headquarters.InstanceID;
            if (inTransit)
                headquarters.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "empire", bombardment: 3);

            Assert.IsTrue(
                MakeBombardment(game, new MaximumRNG())
                    .TryBombardPlanet(
                        new[] { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(!inTransit, result.HeadquartersDestroyed);
            Assert.AreEqual(inTransit ? 0 : 1, result.SuccessfulStrikes);
            Assert.AreSame(decoy, game.GetSceneNodeByInstanceID<Building>(decoy.InstanceID));
            Assert.AreSame(
                inTransit ? headquarters : null,
                game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID)
            );
            Assert.IsFalse(defender.HasLostHeadquarters);
        }

        [Test]
        public void TryBombardPlanet_EmpireHeadquarters_IsNotAMilitaryTarget()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            planet.IsHeadquarters = true;
            game.GetFactionByOwnerInstanceID("empire").HQInstanceID = planet.InstanceID;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.Military,
                        out BombardmentResult result
                    )
            );

            Assert.IsFalse(result.HeadquartersDestroyed);
            Assert.IsTrue(planet.IsHeadquarters);
            Assert.Zero(result.SuccessfulStrikes);
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanetWithDeathStar_DestroysPlanetAndMinorPersonnel()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                "empire",
                energy: 10
            );
            planet.PopularSupport["alliance"] = 30;
            planet.PopularSupport["empire"] = 70;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", "empire");
            secondPlanet.PopularSupport["alliance"] = 30;
            secondPlanet.PopularSupport["empire"] = 70;
            Officer minor = AddOfficer(game, planet, "minor", "empire", isMain: false);
            Officer main = AddOfficer(game, planet, "main", "empire", isMain: true);
            Officer killedMinor = AddOfficer(game, planet, "killed-minor", "empire", isMain: false);
            killedMinor.IsKilled = true;
            killedMinor.InjuryPoints = 2;
            Fleet fleet = AddBombardmentFleet(
                game,
                planet,
                "alliance",
                bombardment: 0,
                typeId: "CSEM015"
            );
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            BombardmentResult result = TryExecuteBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 0 }),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.DestroyPlanet
            );

            Assert.IsTrue(result.PlanetDestroyed);
            Assert.AreEqual("CSEM015", result.PlanetDestroyerTypeID);
            Assert.IsTrue(planet.IsDestroyed);
            Assert.IsTrue(minor.IsKilled);
            Assert.AreSame(planet, minor.GetParent());
            Assert.IsFalse(minor.IsActive());
            Assert.AreSame(
                minor,
                game.GetSceneNodeByInstanceID<Officer>(minor.InstanceID, includeDisabled: true)
            );
            Assert.IsFalse(main.IsKilled);
            Assert.AreEqual(2, killedMinor.InjuryPoints);
            Assert.AreEqual(planet, killedMinor.GetParent());
            Assert.AreEqual(30, planet.GetPopularSupport("alliance"));
            Assert.AreEqual(20, secondPlanet.GetPopularSupport("alliance"));
            Assert.AreEqual(1, result.Events.OfType<OfficerInjuredResult>().Count());
            Assert.AreEqual(1, result.Events.OfType<OfficerKilledResult>().Count());
            Assert.AreSame(
                planet,
                result.Events.OfType<OfficerKilledResult>().Single().ParentAtDeath
            );
            Assert.IsEmpty(result.Events.OfType<OfficerAssassinatedResult>());
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanetMinorPersonnelSurvivesDeathRoll_RemainsInjured()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Officer minor = AddOfficer(game, planet, "minor", "empire", isMain: false);
            Fleet fleet = AddBombardmentFleet(
                game,
                planet,
                "alliance",
                bombardment: 0,
                typeId: "planet-destroyer"
            );
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 99 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(1, minor.InjuryPoints);
            Assert.IsFalse(minor.IsKilled);
            Assert.AreSame(planet, minor.GetParent());
            Assert.AreEqual(1, result.Events.OfType<OfficerInjuredResult>().Count());
            Assert.IsEmpty(result.Events.OfType<OfficerKilledResult>());
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_DestroyedWeaponsCannotReturnFire()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building lnr = AddBuilding(game, planet, "lnr", "empire", BuildingType.Weapon);
            lnr.WeaponPower = 100;
            Fleet fleet = AddBombardmentFleet(
                game,
                planet,
                "alliance",
                bombardment: 0,
                typeId: "CSEM015"
            );
            CapitalShip deathStar = fleet.GetChildren<CapitalShip>()[0];
            deathStar.CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0 }))
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.IsTrue(result.PlanetDestroyed);
            Assert.IsTrue(planet.IsDestroyed);
            CollectionAssert.Contains(result.DestroyedBuildings, lnr);
            Assert.IsEmpty(result.DestroyedCapitalShips);
            Assert.AreEqual(100, deathStar.CurrentHullStrength);
            Assert.AreEqual(deathStar.TypeID, result.PlanetDestroyerTypeID);
            Assert.Zero(result.StrikeAttempts);
        }

        [TestCase(BuildingType.Mine)]
        [TestCase(BuildingType.Refinery)]
        [TestCase(BuildingType.Shipyard)]
        [TestCase(BuildingType.ConstructionFacility)]
        [TestCase(BuildingType.TrainingFacility)]
        [TestCase(BuildingType.Defense)]
        [TestCase(BuildingType.Weapon)]
        public void TryBombardPlanet_DestroyPlanet_RemovesAndReportsEveryFacilityType(
            BuildingType type
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building building = AddBuilding(game, planet, "facility", "empire", type);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", 0);
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.IsNull(building.GetParent());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Building>(building.InstanceID));
            CollectionAssert.Contains(result.DestroyedBuildings, building);
            CombatReport report = CombatReport.Capture(result, "alliance", null, null);
            Assert.IsTrue(
                report
                    .DefendingUnits.Single(unit => unit.InstanceID == building.InstanceID)
                    .Destroyed
            );
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_RemovesStationedUnitsAndPreservesOrbitingFleet()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Regiment regiment = AddRegiment(game, planet, "garrison", "empire");
            Starfighter fighter = new Starfighter
            {
                InstanceID = "grounded-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            SpecialForces specialForces = new SpecialForces
            {
                InstanceID = "grounded-personnel",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fighter, planet);
            game.AttachNode(specialForces, planet);
            Fleet defender = AddBombardmentFleet(game, planet, "empire", 0);
            CapitalShip defenderShip = defender.GetChildren<CapitalShip>()[0];
            Starfighter embarkedFighter = new Starfighter
            {
                InstanceID = "embarked-fighter",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            defenderShip.StarfighterCapacity = 1;
            game.AttachNode(embarkedFighter, defenderShip);
            Fleet attacker = AddBombardmentFleet(game, planet, "alliance", 0);
            attacker.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { attacker },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.IsNull(regiment.GetParent());
            Assert.IsNull(fighter.GetParent());
            Assert.IsNull(specialForces.GetParent());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Starfighter>(fighter.InstanceID));
            Assert.IsNull(game.GetSceneNodeByInstanceID<SpecialForces>(specialForces.InstanceID));
            Assert.AreSame(planet, defender.GetParent());
            Assert.AreSame(defender, defenderShip.GetParent());
            Assert.AreSame(defenderShip, embarkedFighter.GetParent());
            Assert.IsTrue(result.DefendingUnits.All(unit => unit.Destroyed));
            Assert.AreEqual(3, result.Events.OfType<GameObjectDestroyedResult>().Count());
            Assert.AreEqual(1, result.Events.OfType<PlanetGarrisonChangedResult>().Count());
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_PreservesUnitsAlreadyInTransit()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Regiment regiment = AddRegiment(game, planet, "departed", "empire");
            regiment.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", 0);
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.AreSame(planet, regiment.GetParent());
            Assert.IsNotNull(regiment.Movement);
            Assert.IsEmpty(result.DestroyedRegiments);
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_RemovesHeadquartersDespiteBombardmentImmunity()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            planet.IsHeadquarters = true;
            game.GetFactionByOwnerInstanceID("empire").HQInstanceID = planet.InstanceID;
            Building headquarters = AddBuilding(
                game,
                planet,
                "hq",
                "empire",
                BuildingType.Headquarters
            );
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", 0);
            CapitalShip planetDestroyer = fleet.GetChildren<CapitalShip>()[0];
            planetDestroyer.CanDestroyPlanets = true;

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.IsTrue(result.HeadquartersDestroyed);
            Assert.IsFalse(planet.IsHeadquarters);
            Assert.IsNull(game.GetFactionByOwnerInstanceID("empire").HQInstanceID);
            Assert.IsFalse(game.GetFactionByOwnerInstanceID("empire").HasLostHeadquarters);
            Assert.IsEmpty(result.Events.OfType<HeadquartersLostResult>());
            Assert.AreSame(
                planetDestroyer,
                result
                    .Events.OfType<GameObjectDestroyedResult>()
                    .Single(destroyed => destroyed.DestroyedObject == headquarters)
                    .DestroyedBy
            );
            Assert.IsNull(headquarters.GetParent());
        }

        [Test]
        public void TryBombardPlanet_MixedDestroyerFleet_RecordsFirstOperationalDestroyerType()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", 0, typeId: "ordinary");
            foreach (
                (string typeId, ManufacturingStatus status, int hull) in new[]
                {
                    ("building", ManufacturingStatus.Building, 100),
                    ("destroyed", ManufacturingStatus.Complete, 0),
                    ("first-destroyer", ManufacturingStatus.Complete, 100),
                    ("second-destroyer", ManufacturingStatus.Complete, 100),
                }
            )
            {
                game.AttachNode(
                    new CapitalShip
                    {
                        TypeID = typeId,
                        OwnerInstanceID = "alliance",
                        CanDestroyPlanets = true,
                        ManufacturingStatus = status,
                        MaxHullStrength = 100,
                        CurrentHullStrength = hull,
                    },
                    fleet
                );
            }

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        BombardmentType.DestroyPlanet,
                        out BombardmentResult result
                    )
            );

            Assert.IsTrue(result.PlanetDestroyed);
            Assert.AreEqual("first-destroyer", result.PlanetDestroyerTypeID);
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_PenalizesOuterRimSupportBelowThreshold()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                "empire",
                energy: 10
            );
            planetSector.SectorType = PlanetSectorType.OuterRim;
            planet.PopularSupport["alliance"] = 30;
            planet.PopularSupport["empire"] = 70;
            (Planet lowSupportPlanet, PlanetSector affectedSector) = CreatePlanet(
                game,
                "p2",
                "alliance"
            );
            affectedSector.SectorType = PlanetSectorType.OuterRim;
            lowSupportPlanet.PopularSupport["alliance"] = 89;
            lowSupportPlanet.PopularSupport["empire"] = 11;
            Planet thresholdPlanet = AddPlanet(game, affectedSector, "p3", "alliance");
            thresholdPlanet.PopularSupport["alliance"] = 90;
            thresholdPlanet.PopularSupport["empire"] = 10;
            Fleet fleet = AddBombardmentFleet(
                game,
                planet,
                "alliance",
                bombardment: 0,
                typeId: "CSEM015"
            );
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            TryExecuteBombardment(
                game,
                new SequenceRNG(),
                new List<Fleet> { fleet },
                planet,
                BombardmentType.DestroyPlanet
            );

            Assert.AreEqual(87, lowSupportPlanet.GetPopularSupport("alliance"));
            Assert.AreEqual(90, thresholdPlanet.GetPopularSupport("alliance"));
        }

        [TestCase(null)]
        [TestCase("empire")]
        public void TryBombardPlanet_DestroyPlanet_ReleasesControlWithoutProducingPoliticalCapture(
            string ownerId
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector sector) = CreatePlanet(
                game,
                "target",
                ownerId,
                energy: 10
            );
            sector.SectorType = PlanetSectorType.OuterRim;
            planet.PopularSupport["alliance"] = 40;
            planet.PopularSupport["empire"] = 60;
            planet.BeginUprising();
            planet.NextUprisingIncidentTick = 100;
            Planet neighbor = AddPlanet(game, sector, "neighbor", null);
            neighbor.SetPopularSupport("alliance", 50);
            neighbor.SetPopularSupport("empire", 50);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", 0);
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;
            BombardmentCommands commands = MakeBombardment(game, new SequenceRNG());
            GameResultBus bus = new GameResultBus();
            ConnectPlanetaryControl(game, bus);
            IReadOnlyList<GameResult> resolved = null;
            commands.ResultsProduced += produced => resolved = bus.Publish(produced);

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new[] { fleet },
                    planet,
                    BombardmentType.DestroyPlanet,
                    out BombardmentResult result
                )
            );

            Assert.IsTrue(result.PlanetDestroyed);
            Assert.IsNull(planet.OwnerInstanceID);
            Assert.IsFalse(planet.IsColonized);
            Assert.IsFalse(planet.IsPopulated());
            Assert.IsFalse(planet.IsInUprising);
            Assert.Zero(planet.NextUprisingIncidentTick);
            Assert.IsFalse(BlockadeQueries.IsBlockaded(null, planet));
            Assert.IsNull(result.OwnershipChange);
            Assert.IsEmpty(resolved.OfType<PlanetOwnershipChangedResult>());
            Assert.IsNull(neighbor.OwnerInstanceID);
            Assert.AreEqual(48, neighbor.GetPopularSupport("alliance"));
            Assert.AreEqual("alliance", fleet.OwnerInstanceID);
            Assert.AreSame(planet, fleet.GetParent());
            Assert.IsFalse(
                game.GetFactions().Any(f => f.GetOwnedUnitsByType<Planet>().Contains(planet))
            );
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanet_AppliesConfiguredSupportLossAcrossSectorsWithoutForcingFactionChanges()
        {
            GameRoot game = CreateGame();
            (Planet target, PlanetSector origin) = CreatePlanet(game, "target", "empire");
            origin.SectorType = PlanetSectorType.Core;
            (Planet remoteCore, PlanetSector core) = CreatePlanet(game, "core", "alliance");
            core.SectorType = PlanetSectorType.Core;
            remoteCore.SetPopularSupport("alliance", 80);
            remoteCore.SetPopularSupport("empire", 20);
            (Planet remoteRim, PlanetSector rim) = CreatePlanet(game, "rim", null);
            rim.SectorType = PlanetSectorType.OuterRim;
            remoteRim.SetPopularSupport("alliance", 50);
            remoteRim.SetPopularSupport("empire", 50);
            Planet loyalRim = AddPlanet(game, rim, "loyal-rim", "alliance");
            loyalRim.SetPopularSupport("alliance", 90);
            loyalRim.SetPopularSupport("empire", 10);
            Fleet fleet = AddBombardmentFleet(game, target, "alliance", 0);
            fleet.GetChildren<CapitalShip>()[0].CanDestroyPlanets = true;

            TryExecuteBombardment(
                game,
                new SequenceRNG(),
                new[] { fleet },
                target,
                BombardmentType.DestroyPlanet
            );

            Assert.AreEqual(70, remoteCore.GetPopularSupport("alliance"));
            Assert.AreEqual("alliance", remoteCore.OwnerInstanceID);
            Assert.AreEqual(48, remoteRim.GetPopularSupport("alliance"));
            Assert.IsNull(remoteRim.OwnerInstanceID);
            Assert.AreEqual(90, loyalRim.GetPopularSupport("alliance"));
            Assert.AreEqual("alliance", loyalRim.OwnerInstanceID);
        }

        [Test]
        public void TryBombardPlanet_DestroyPlanetWithoutDeathStar_DoesNotBombard()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 })
            );

            Assert.IsFalse(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.DestroyPlanet,
                    out BombardmentResult result
                )
            );

            Assert.IsNull(result);
            Assert.AreEqual(1, planet.EnergyCapacity);
        }

        [Test]
        public void TryBombardPlanet_DestroyedGarrison_ReportsGarrisonRemovedOwnershipChange()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                "empire",
                energy: 10
            );
            planet.PopularSupport["alliance"] = 60;
            planet.PopularSupport["empire"] = 40;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", ownerId: null);
            Regiment regiment = AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentCommands commands = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            GameResultBus results = new GameResultBus();
            ConnectPlanetaryControl(game, results);
            commands.ResultsProduced += produced => results.Publish(produced);

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            CollectionAssert.Contains(result.DestroyedRegiments, regiment);
            Assert.AreEqual("alliance", planet.GetOwnerInstanceID());
            Assert.AreEqual(71, planet.GetPopularSupport("alliance"));
            Assert.AreEqual(61, secondPlanet.GetPopularSupport("alliance"));
            Assert.AreEqual("alliance", secondPlanet.GetOwnerInstanceID());
            Assert.IsEmpty(result.Events.OfType<PlanetOwnershipChangedResult>());
            Assert.AreEqual("empire", result.OwnershipChange.PreviousOwner.InstanceID);
            Assert.AreEqual("alliance", result.OwnershipChange.NewOwner.InstanceID);
            Assert.AreEqual(
                PlanetOwnershipChangeReason.GarrisonRemoved,
                result.OwnershipChange.Reason
            );
        }

        [Test]
        public void TryBombardPlanet_DestroyedGarrison_CanLeavePlanetNeutral()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector planetSector) = CreatePlanet(
                game,
                "p1",
                "empire",
                energy: 10
            );
            planet.PopularSupport["alliance"] = 49;
            planet.PopularSupport["empire"] = 51;
            Planet secondPlanet = AddPlanet(game, planetSector, "p2", "empire");
            secondPlanet.PopularSupport["alliance"] = 20;
            secondPlanet.PopularSupport["empire"] = 80;
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentCommands commands = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            GameResultBus results = new GameResultBus();
            ConnectPlanetaryControl(game, results);
            commands.ResultsProduced += produced => results.Publish(produced);

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.AreEqual(59, planet.GetPopularSupport("alliance"));
            Assert.AreEqual(30, secondPlanet.GetPopularSupport("alliance"));
            Assert.IsNull(result.OwnershipChange.NewOwner);
            Assert.AreEqual(
                PlanetOwnershipChangeReason.GarrisonRemoved,
                result.OwnershipChange.Reason
            );
        }

        [Test]
        public void TryBombardPlanet_DestroyedGarrison_ReportsNeutralOwnershipChange()
        {
            GameRoot game = CreateGame();
            game.Config.SupportShift.GarrisonRemovalSupportShift = 0;
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            BombardmentCommands commands = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            GameResultBus results = new GameResultBus();
            ConnectPlanetaryControl(game, results);
            commands.ResultsProduced += produced => results.Publish(produced);

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.AreEqual(50, planet.GetPopularSupport("alliance"));
            Assert.AreEqual("empire", result.OwnershipChange.PreviousOwner.InstanceID);
            Assert.IsNull(result.OwnershipChange.NewOwner);
            Assert.AreEqual(
                PlanetOwnershipChangeReason.GarrisonRemoved,
                result.OwnershipChange.Reason
            );
        }

        [Test]
        public void TryBombardPlanet_GarrisonReactionChangesControlAgain_PreservesEventsAndSummarizesReport()
        {
            GameRoot game = CreateGame();
            (Planet planet, PlanetSector sector) = CreatePlanet(game, "p1", "empire", energy: 10);
            sector.SectorType = PlanetSectorType.OuterRim;
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            BombardmentCommands commands = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            GameResultBus results = new GameResultBus();
            ConnectPlanetaryControl(game, results);
            IReadOnlyList<GameResult> settled = null;
            commands.ResultsProduced += produced => settled = results.Publish(produced);

            Assert.IsTrue(
                commands.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            List<PlanetOwnershipChangedResult> ownershipChanges = settled
                .OfType<PlanetOwnershipChangedResult>()
                .Where(change => change.Planet == planet)
                .ToList();
            Assert.AreEqual(2, ownershipChanges.Count);
            Assert.AreEqual("empire", ownershipChanges[0].PreviousOwner.InstanceID);
            Assert.IsNull(ownershipChanges[0].NewOwner);
            Assert.IsNull(ownershipChanges[1].PreviousOwner);
            Assert.AreEqual("alliance", ownershipChanges[1].NewOwner.InstanceID);
            Assert.AreEqual("empire", result.OwnershipChange.PreviousOwner.InstanceID);
            Assert.AreEqual("alliance", result.OwnershipChange.NewOwner.InstanceID);
        }

        [Test]
        public void TryBombardPlanet_RemoteOrMixedFleets_DoNotAttack()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            (Planet remote, _) = CreatePlanet(game, "p2", "empire", energy: 10);
            Fleet remoteFleet = AddBombardmentFleet(game, remote, "alliance", bombardment: 10);
            Fleet localEnemyFleet = AddBombardmentFleet(game, planet, "empire", bombardment: 10);

            Assert.IsFalse(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { remoteFleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult remoteResult
                    )
            );
            Assert.IsFalse(
                MakeBombardment(game, new SequenceRNG())
                    .TryBombardPlanet(
                        new List<Fleet> { remoteFleet, localEnemyFleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult mixedResult
                    )
            );

            Assert.IsNull(remoteResult);
            Assert.IsNull(mixedResult);
        }

        [Test]
        public void TryBombardPlanet_NoBombardmentStrength_ReturnsNullWithoutPublishing()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "empire", energy: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 0);
            BombardmentCommands system = MakeBombardment(game, new ThrowingRNG());
            int publications = 0;
            system.ResultsProduced += _ => publications++;

            Assert.IsFalse(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.General,
                    out BombardmentResult result
                )
            );

            Assert.IsNull(result);
            Assert.Zero(publications);
            Assert.AreEqual(1, planet.EnergyCapacity);
        }

        [Test]
        public void TryBombardPlanet_ListenerThrows_PreservesCompletedBombardment()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "empire", energy: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 0, 10 })
            );
            InvalidOperationException failure = new InvalidOperationException("Listener failure");
            system.ResultsProduced += _ => throw failure;

            InvalidOperationException thrown = Assert.Throws<InvalidOperationException>(() =>
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.General,
                    out _
                )
            );

            Assert.AreSame(failure, thrown);
            Assert.Zero(planet.EnergyCapacity);
            Assert.IsFalse(fleet.IsInCombat);
        }

        [Test]
        public void TryBombardPlanet_RandomProviderThrows_ClearsCombatState()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "empire", energy: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            fleet.Waypoints.Add("next-planet");
            BombardmentCommands system = MakeBombardment(game, new ThrowingRNG());

            Assert.Throws<InvalidOperationException>(() =>
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.General,
                    out _
                )
            );

            Assert.IsFalse(fleet.IsInCombat);
            Assert.IsEmpty(fleet.Waypoints);
            Assert.AreEqual(1, planet.EnergyCapacity);
        }

        [Test]
        public void TryBombardPlanet_NullFleetAlongsideReadyFleet_ExecutesBombardment()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "empire", energy: 1);
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);

            Assert.IsTrue(
                MakeBombardment(game, new SequenceRNG(intValues: new[] { 0, 10 }))
                    .TryBombardPlanet(
                        new List<Fleet> { null, fleet },
                        planet,
                        BombardmentType.General,
                        out BombardmentResult result
                    )
            );

            Assert.AreEqual(1, result.EnergyCapacityDamage);
        }

        [Test]
        public void TryBombardPlanet_GarrisonDestroyed_PublishesOrderedCompletedBatch()
        {
            GameRoot game = CreateGame();
            game.CurrentTick = 42;
            game.Config.SupportShift.GarrisonRemovalSupportShift = 0;
            (Planet planet, _) = CreatePlanet(game, "target", "empire", energy: 10);
            AddRegiment(game, planet, "defender", "empire");
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            BombardmentCommands system = MakeBombardment(
                game,
                new SequenceRNG(intValues: new[] { 1, 0, 10 })
            );
            GameResultBus resultBus = new GameResultBus();
            ConnectPlanetaryControl(game, resultBus);
            IReadOnlyList<GameResult> published = null;
            IReadOnlyList<GameResult> settled = null;
            bool inCombatAtPublication = true;
            system.ResultsProduced += results =>
            {
                published = results;
                inCombatAtPublication = fleet.IsInCombat;
                settled = resultBus.Publish(results);
            };

            Assert.IsTrue(
                system.TryBombardPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    BombardmentType.Military,
                    out BombardmentResult result
                )
            );

            Assert.IsNotNull(result.OwnershipChange);
            PlanetOwnershipChangedResult ownershipChange = settled
                .OfType<PlanetOwnershipChangedResult>()
                .Single();
            CollectionAssert.AreEqual(new GameResult[] { result }.Concat(result.Events), published);
            CollectionAssert.AreEqual(published.Append(ownershipChange), settled);
            Assert.AreEqual(ownershipChange.PreviousOwner, result.OwnershipChange.PreviousOwner);
            Assert.AreEqual(ownershipChange.NewOwner, result.OwnershipChange.NewOwner);
            Assert.AreEqual(ownershipChange.Reason, result.OwnershipChange.Reason);
            Assert.AreEqual(42, result.Tick);
            Assert.IsFalse(inCombatAtPublication);
        }

        /// <summary>
        /// Queues a fighter for the carrier's fleet that can finish in one production tick.
        /// </summary>
        /// <param name="game">The campaign under test.</param>
        /// <param name="home">The planet building the fighter.</param>
        /// <param name="carrier">The ship reserving the fighter's berth.</param>
        /// <param name="movement">The movement commands used for delivery.</param>
        /// <returns>The queued fighter and its production processor.</returns>
        private static (Starfighter fighter, ManufacturingTickProcessor production) OrderFighter(
            GameRoot game,
            Planet home,
            CapitalShip carrier,
            MovementCommands movement
        )
        {
            Building yard = AddBuilding(game, home, "yard", "alliance", BuildingType.Shipyard);
            yard.ProductionType = ManufacturingType.Ship;
            yard.ProcessRate = 1;
            game.GetFactionByOwnerInstanceID("alliance").RefinedMaterialStockpile = 100;
            ManufacturingCommands commands = new ManufacturingCommands(
                game,
                new ManufacturingQueries(game),
                movement
            );
            Starfighter fighter = EntityFactory.CreateStarfighter("order", "alliance");
            fighter.ConstructionCost = 1;
            fighter.BaseBuildSpeed = 1;
            Assert.IsTrue(commands.Enqueue(home, fighter, carrier.GetParentOfType<Fleet>()));
            Assert.AreSame(carrier, fighter.GetParent());
            return (fighter, new ManufacturingTickProcessor(commands, movement));
        }

        /// <summary>
        /// Sets up a carrier under planetary fire and connects the movement observer.
        /// </summary>
        /// <param name="weaponPower">The defending cannon's firepower.</param>
        /// <returns>The campaign, friendly planet, carrier, movement commands and bombardment action.</returns>
        private (
            GameRoot game,
            Planet home,
            CapitalShip carrier,
            MovementCommands movement,
            Func<BombardmentResult> bombard
        ) CreateCarrierBattle(int weaponPower = 100)
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 1);
            (Planet home, _) = CreatePlanet(game, "fallback", "alliance");
            home.PositionX = 500;
            Building cannon = AddBuilding(game, planet, "cannon", "empire", BuildingType.Weapon);
            cannon.WeaponPower = weaponPower;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            carrier.StarfighterCapacity = 1;
            carrier.RegimentCapacity = 1;
            MovementQueries queries = new MovementQueries(game);
            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                queries
            );
            GameResultBus resultBus = new GameResultBus();
            new MovementObserver(game, movement, queries).Connect(resultBus);
            BombardmentCommands commands = MakeBombardment(game, new SequenceRNG());
            commands.ResultsProduced += results => resultBus.Publish(results);
            return (
                game,
                home,
                carrier,
                movement,
                () =>
                    commands.TryBombardPlanet(
                        new[] { fleet },
                        planet,
                        BombardmentType.General,
                        out var resolved
                    )
                        ? resolved
                        : null
            );
        }

        /// <summary>
        /// Executes bombardment with the production planetary-control reactions connected.
        /// </summary>
        /// <param name="game">The game containing the combatants.</param>
        /// <param name="provider">The deterministic random-number provider.</param>
        /// <param name="fleets">The fleets performing the bombardment.</param>
        /// <param name="planet">The bombardment target.</param>
        /// <param name="type">The bombardment target profile.</param>
        /// <returns>The completed bombardment result.</returns>
        private BombardmentResult TryExecuteBombardment(
            GameRoot game,
            IRandomNumberProvider provider,
            IReadOnlyList<Fleet> fleets,
            Planet planet,
            BombardmentType type
        )
        {
            BombardmentCommands commands = MakeBombardment(game, provider);
            GameResultBus results = new GameResultBus();
            ConnectPlanetaryControl(game, results);
            commands.ResultsProduced += produced => results.Publish(produced);
            return commands.TryBombardPlanet(fleets, planet, type, out BombardmentResult resolved)
                ? resolved
                : null;
        }

        /// <summary>
        /// Adds bombardment fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="bombardment">The bombardment.</param>
        /// <param name="currentHull">The current hull.</param>
        /// <param name="typeId">The type id.</param>
        /// <returns>The result of add bombardment fleet.</returns>
        private static Fleet AddBombardmentFleet(
            GameRoot game,
            Planet planet,
            string ownerId,
            int bombardment,
            int currentHull = 100,
            string typeId = null
        )
        {
            Fleet fleet = new Fleet
            {
                InstanceID = Guid.NewGuid().ToString(),
                OwnerInstanceID = ownerId,
            };
            game.AttachNode(fleet, planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = Guid.NewGuid().ToString(),
                TypeID = typeId,
                OwnerInstanceID = ownerId,
                Bombardment = bombardment,
                MaxHullStrength = 100,
                CurrentHullStrength = currentHull,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            return fleet;
        }

        /// <summary>
        /// Adds building.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="type">The type.</param>
        /// <param name="weaponEffect">The weapon effect.</param>
        /// <returns>The result of add building.</returns>
        private static Building AddBuilding(
            GameRoot game,
            Planet planet,
            string id,
            string ownerId,
            BuildingType type,
            DefenseWeaponEffect weaponEffect = DefenseWeaponEffect.HullDamage
        )
        {
            Building building = new Building
            {
                InstanceID = id,
                OwnerInstanceID = ownerId,
                BuildingType = type,
                DefenseWeaponEffect = weaponEffect,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(building, planet);
            return building;
        }

        /// <summary>
        /// Creates a bombardment with one ship containing every damageable system.
        /// </summary>
        /// <returns>The game, target, attacking fleet, and ship.</returns>
        private (
            GameRoot Game,
            Planet Planet,
            Fleet Fleet,
            CapitalShip Ship
        ) CreateSystemDamageBattle()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "empire", energy: 10);
            Building weapon = AddBuilding(game, planet, "weapon", "empire", BuildingType.Weapon);
            weapon.WeaponPower = 20;
            Fleet fleet = AddBombardmentFleet(game, planet, "alliance", bombardment: 1);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.Components.Items.Add(
                new ShieldGenerator
                {
                    ComponentID = "shield",
                    Capacity = 0,
                    Health = 100,
                }
            );
            ship.Components.Items.Add(
                new TractorBeam
                {
                    ComponentID = "tractor",
                    Power = 10,
                    Health = 100,
                }
            );
            ship.Components.Items.Add(new SublightEngine { ComponentID = "engine", Health = 100 });
            ship.Components.Items.Add(
                new Hyperdrive
                {
                    ComponentID = "drive",
                    Rating = 100,
                    Health = 100,
                }
            );
            ship.Components.Hardpoints.Add(new Hardpoint { ComponentID = "weapon", Health = 100 });
            return (game, planet, fleet, ship);
        }

        /// <summary>
        /// Adds regiment.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The result of add regiment.</returns>
        private static Regiment AddRegiment(GameRoot game, Planet planet, string id, string ownerId)
        {
            Regiment regiment = new Regiment
            {
                InstanceID = id,
                OwnerInstanceID = ownerId,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, planet);
            return regiment;
        }

        /// <summary>
        /// Adds officer.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="isMain">Whether is main.</param>
        /// <returns>The result of add officer.</returns>
        private static Officer AddOfficer(
            GameRoot game,
            Planet planet,
            string id,
            string ownerId,
            bool isMain
        )
        {
            Officer officer = new Officer
            {
                InstanceID = id,
                OwnerInstanceID = ownerId,
                IsMain = isMain,
            };
            game.AttachNode(officer, planet);
            return officer;
        }

        /// <summary>
        /// Adds planet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planetSector">The planet sector.</param>
        /// <param name="id">The id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <returns>The result of add planet.</returns>
        private static Planet AddPlanet(
            GameRoot game,
            PlanetSector planetSector,
            string id,
            string ownerId
        )
        {
            Planet planet = new Planet
            {
                InstanceID = id,
                OwnerInstanceID = ownerId,
                IsColonized = true,
                EnergyCapacity = 10,
                PopularSupport = new Dictionary<string, int>
                {
                    { "empire", 50 },
                    { "alliance", 50 },
                },
            };
            game.AttachNode(planet, planetSector);
            return planet;
        }
    }
}
