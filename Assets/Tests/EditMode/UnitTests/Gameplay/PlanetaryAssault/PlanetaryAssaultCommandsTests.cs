using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class PlanetaryAssaultCommandsTests : CombatTestBase
    {
        [Test]
        public void TryAssaultPlanet_ValidAssault_ReturnsSuccessfulResult()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            PlanetaryAssaultCommands system = MakePlanetaryAssault(game, new SequenceRNG());
            int publications = 0;
            system.ResultsProduced += _ => publications++;

            Assert.IsTrue(
                system.TryAssaultPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    out PlanetaryAssaultResult result
                )
            );

            Assert.IsTrue(result.Success);
            CollectionAssert.AreEqual(new[] { fleet }, result.AttackingFleets);
            Assert.AreEqual(1, publications);
        }

        [Test]
        public void TryAssaultPlanet_OperationalDefendingFleet_ReturnsNullWithoutMutatingOrPublishing()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet attacker = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            Regiment attackingRegiment = attacker
                .GetChildren<CapitalShip>()[0]
                .GetChildren<Regiment>()[0];
            Fleet defender = AddAssaultFleet(game, planet, "alliance", regimentCount: 0);
            Regiment defendingRegiment = AddDefender(game, planet, "defender");
            int energyBefore = planet.EnergyCapacity;
            PlanetaryAssaultCommands commands = MakePlanetaryAssault(game, new ThrowingRNG());
            int publications = 0;
            commands.ResultsProduced += _ => publications++;

            Assert.IsFalse(
                commands.TryAssaultPlanet(
                    new[] { attacker },
                    planet,
                    out PlanetaryAssaultResult result
                )
            );

            Assert.IsNull(result);
            Assert.AreEqual(0, publications);
            Assert.AreEqual("alliance", planet.OwnerInstanceID);
            Assert.AreEqual(energyBefore, planet.EnergyCapacity);
            Assert.AreSame(
                attackingRegiment,
                game.GetSceneNodeByInstanceID<Regiment>(attackingRegiment.InstanceID)
            );
            Assert.AreSame(
                defendingRegiment,
                game.GetSceneNodeByInstanceID<Regiment>(defendingRegiment.InstanceID)
            );
            Assert.IsFalse(attacker.IsInCombat);
            Assert.IsFalse(defender.IsInCombat);
        }

        [Test]
        public void TryAssaultPlanet_InTransitDefendingFleet_OmitsFleetUnitsFromResult()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Regiment defender = AddDefender(game, planet, "defender");
            Fleet defendingFleet = AddAssaultFleet(game, planet, "alliance", regimentCount: 1);
            defendingFleet.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 1);
            CapitalShip inTransitShip = defendingFleet.GetChildren<CapitalShip>()[0];
            Regiment inTransitRegiment = inTransitShip.GetChildren<Regiment>()[0];
            Fleet attackingFleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new List<Fleet> { attackingFleet },
                        planet,
                        out PlanetaryAssaultResult result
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
            CollectionAssert.DoesNotContain(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                inTransitRegiment.GetInstanceID()
            );
        }

        [Test]
        public void TryAssaultPlanet_InboundOfficer_DefenderReportListsOnlyOfficersAboard()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            Officer inbound = EntityFactory.CreateOfficer("inbound", "empire");
            inbound.Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 2);
            game.AttachNode(inbound, ship);
            game.AttachNode(EntityFactory.CreateOfficer("aboard", "empire"), ship);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(new[] { fleet }, planet, out PlanetaryAssaultResult result)
            );
            CombatReport report = CombatReport.Capture(result, "alliance", null, null);

            CollectionAssert.AreEqual(
                new[] { "aboard" },
                report
                    .AttackingUnits.Where(unit =>
                        unit.Category == CombatReportUnitCategory.Personnel
                    )
                    .Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void TryAssaultPlanet_InboundCarrier_DefenderReportOmitsCarrierAndItsFighters()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            CapitalShip transport = fleet.GetChildren<CapitalShip>().Single();
            transport.StarfighterCapacity = 1;
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(transitTicks: 10, ticksElapsed: 2),
            };
            game.AttachNode(carrier, fleet);
            Starfighter present = EntityFactory.CreateStarfighter("present", "empire");
            Starfighter inbound = EntityFactory.CreateStarfighter("inbound", "empire");
            present.ManufacturingStatus = ManufacturingStatus.Complete;
            inbound.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(present, transport);
            game.AttachNode(inbound, carrier);
            CollectionAssert.AreEqual(new[] { inbound }, carrier.GetEmbarkedUnits<Starfighter>());

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(new[] { fleet }, planet, out PlanetaryAssaultResult result)
            );
            CombatReport report = CombatReport.Capture(result, "alliance", null, null);

            CollectionAssert.AreEquivalent(
                new[] { transport.InstanceID, "present" },
                report
                    .AttackingUnits.Where(unit =>
                        unit.Category
                            is CombatReportUnitCategory.CapitalShip
                                or CombatReportUnitCategory.Starfighter
                    )
                    .Select(unit => unit.InstanceID)
            );
        }

        [Test]
        public void CaptureFleetUnits_MovingFleet_KeepsPassengersAboardButOmitsFleetAtDestination()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            Officer incoming = EntityFactory.CreateOfficer("incoming", "empire");
            incoming.Movement = TestMovement.Create();
            game.AttachNode(incoming, ship);
            fleet.Movement = TestMovement.Create();

            Assert.AreEqual(1, ship.GetEmbarkedPersonnelCount());
            Assert.AreEqual(1, fleet.GetOperationalCapitalShipCount());
            Assert.IsEmpty(planet.GetStationedUnits<Fleet>());
            Assert.IsEmpty(CombatUnitSnapshot.CaptureFleetUnits(new[] { fleet }));
        }

        [Test]
        public void TryAssaultPlanet_ShieldedPlanet_ReturnsNullWithoutPublishing()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            AddDefenseBuilding(game, planet, "shield1", shieldStrength: 1);
            AddDefenseBuilding(game, planet, "shield2", shieldStrength: 1);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            PlanetaryAssaultCommands system = MakePlanetaryAssault(game, new ThrowingRNG());
            int publications = 0;
            system.ResultsProduced += _ => publications++;

            Assert.IsFalse(
                system.TryAssaultPlanet(new[] { fleet }, planet, out PlanetaryAssaultResult result)
            );

            Assert.IsNull(result);
            Assert.AreEqual(0, publications);
            Assert.AreEqual("alliance", planet.OwnerInstanceID);
        }

        [Test]
        public void Execute_ShieldedPlanet_PreservesBlockedReportWithoutPublishing()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            AddDefenseBuilding(game, planet, "shield1", shieldStrength: 1);
            AddDefenseBuilding(game, planet, "shield2", shieldStrength: 1);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            PlanetaryAssaultCommands commands = MakePlanetaryAssault(game, new ThrowingRNG());
            commands.ResultsProduced += _ =>
                Assert.Fail("Only the turn processor publishes this order.");

            PlanetaryAssaultResult result = commands.Execute(new List<Fleet> { fleet }, planet);

            Assert.IsTrue(result.BlockedByShields);
            CollectionAssert.AreEqual(new[] { fleet }, result.AttackingFleets);
            Assert.IsFalse(fleet.IsInCombat);
            Assert.AreEqual("alliance", planet.OwnerInstanceID);
        }

        [Test]
        public void TryAssaultPlanet_ListenerThrows_PreservesCompletedAssault()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            PlanetaryAssaultCommands system = MakePlanetaryAssault(game, new SequenceRNG());
            InvalidOperationException failure = new InvalidOperationException("listener failed");
            system.ResultsProduced += _ => throw failure;

            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                system.TryAssaultPlanet(new[] { fleet }, planet, out _)
            );

            Assert.AreSame(failure, actual);
            Assert.AreEqual("empire", planet.OwnerInstanceID);
            Assert.AreEqual(1, planet.GetAllRegiments().Count);
            Assert.IsFalse(fleet.IsInCombat);
        }

        [Test]
        public void TryAssaultPlanet_NullFleetAlongsideReadyFleet_ExecutesAssault()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new[] { null, fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Success);
        }

        [Test]
        public void TryAssaultPlanet_TwoShieldGenerators_RejectsAssault()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            AddDefenseBuilding(game, planet, "shield1", shieldStrength: 1);
            AddDefenseBuilding(game, planet, "shield2", shieldStrength: 1);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsFalse(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsNull(result);
            Assert.AreEqual("alliance", planet.GetOwnerInstanceID());
        }

        [Test]
        public void TryAssaultPlanet_DeathStarShield_DoesNotBlockAssault()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            AddDefenseBuilding(game, planet, "shield", shieldStrength: 1);
            AddDefenseBuilding(game, planet, "death-star-shield", protectedUnitTypeId: "CSEM015");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsFalse(result.BlockedByShields);
            Assert.IsTrue(result.Success);
        }

        [Test]
        public void TryAssaultPlanet_AttackingFleetWithWaypoints_ClearsRoute()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            AddDefender(game, planet, "defender");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            fleet.Waypoints.Add("next-planet");

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, 6, 99 }))
                    .TryAssaultPlanet(new List<Fleet> { fleet }, planet, out _)
            );

            Assert.IsEmpty(fleet.Waypoints);
        }

        [Test]
        public void TryAssaultPlanet_DefenseFire_UsesInitialAttackerIndexRange()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Building first = AddDefenseBuilding(
                game,
                planet,
                "kdy",
                weaponEffect: DefenseWeaponEffect.ShieldDamage
            );
            first.WeaponPower = 500;
            Building second = AddDefenseBuilding(game, planet, "lnr");
            second.WeaponPower = 500;
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 2);
            Regiment attacker = fleet.GetChildren<CapitalShip>()[0].GetChildren<Regiment>()[0];

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, 0, 0, 1 }))
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.AreEqual(1, result.DestroyedAttackerRegiments.Count);
            Assert.AreEqual(1, result.RemainingAttackerRegimentCount);
            Assert.IsTrue(result.Success);
            Assert.AreEqual("empire", result.AttackerOwnerInstanceID);
            Assert.AreEqual("alliance", result.DefenderOwnerInstanceID);
            CollectionAssert.Contains(
                result.AttackingUnits.Select(unit => unit.Unit.GetInstanceID()),
                attacker.GetInstanceID()
            );
            CollectionAssert.Contains(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                first.GetInstanceID()
            );
            CollectionAssert.Contains(
                result.DefendingUnits.Select(unit => unit.Unit.GetInstanceID()),
                second.GetInstanceID()
            );
            Assert.IsTrue(
                result
                    .AttackingUnits.Single(unit =>
                        unit.Unit.GetInstanceID() == attacker.GetInstanceID()
                    )
                    .Destroyed
            );
        }

        [TestCase(4, true, false)]
        [TestCase(5, false, false)]
        [TestCase(6, false, true)]
        public void TryAssaultPlanet_ContestScore_UsesSourceThresholds(
            int contestRoll,
            bool defenderWins,
            bool attackerWins
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Regiment defender = AddDefender(game, planet, "defender");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            Regiment attacker = fleet.GetChildren<CapitalShip>()[0].GetChildren<Regiment>()[0];

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, contestRoll, 99 }))
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.AreEqual(defenderWins, result.DestroyedAttackerRegiments.Contains(attacker));
            Assert.AreEqual(attackerWins, result.DestroyedDefenderRegiments.Contains(defender));
            Assert.AreEqual(attackerWins, result.Success);
        }

        [Test]
        public void TryAssaultPlanet_EachTroop_UsesGeneralFromItsOwnFleet()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Regiment firstDefender = AddDefender(game, planet, "defender1");
            Regiment secondDefender = AddDefender(game, planet, "defender2");
            Fleet uncommandedFleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            Fleet commandedFleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            Officer general = new Officer
            {
                InstanceID = "general",
                OwnerInstanceID = "empire",
                CurrentRank = OfficerRank.General,
            };
            general.SetBaseRating(SkillRating.Leadership, 60);
            game.AttachNode(general, commandedFleet.GetChildren<CapitalShip>()[0]);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, 4, 0, 4, 99, 99 }))
                    .TryAssaultPlanet(
                        new List<Fleet> { uncommandedFleet, commandedFleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.AreEqual(1, result.DestroyedAttackerRegiments.Count);
            Assert.AreEqual(1, result.DestroyedDefenderRegiments.Count);
            CollectionAssert.Contains(result.DestroyedDefenderRegiments, firstDefender);
            CollectionAssert.DoesNotContain(result.DestroyedDefenderRegiments, secondDefender);
        }

        [Test]
        public void TryAssaultPlanet_CollateralDamage_CanDestroyCivilianFacilityAndExcludesHeadquarters()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 2);
            planet.IsHeadquarters = true;
            Building mine = AddCollateralBuilding(game, planet, "mine");
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = "alliance",
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(headquarters, planet);
            AddDefender(game, planet, "defender");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, 5, 0, 0 }))
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsTrue(planet.IsHeadquarters);
            Assert.AreSame(
                headquarters,
                game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID)
            );
            CollectionAssert.Contains(result.CollateralDestroyedBuildings, mine);
            Assert.AreEqual(2, planet.EnergyCapacity);
            Assert.IsFalse(result.Success);
        }

        [Test]
        public void TryAssaultPlanet_CollateralDamage_RollsAllTrialsBeforeSelectingTargets()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 1);
            AddDefender(game, planet, "defender1");
            AddDefender(game, planet, "defender2");
            Building mine = AddCollateralBuilding(game, planet, "mine");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 2);

            Assert.IsTrue(
                MakePlanetaryAssault(
                        game,
                        new SequenceRNG(intValues: new[] { 0, 5, 0, 5, 0, 99, 0 })
                    )
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            CollectionAssert.Contains(result.CollateralDestroyedBuildings, mine);
            Assert.AreEqual(1, planet.EnergyCapacity);
        }

        [Test]
        public void TryAssaultPlanet_Capture_LandsAtMostRequiredGarrison()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 7);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsTrue(result.Success);
            Assert.AreEqual("empire", planet.GetOwnerInstanceID());
            Assert.AreEqual(6, result.LandedRegiments.Count);
            Assert.AreEqual(6, planet.GetAllRegiments().Count);
            Assert.AreEqual(1, fleet.GetChildren<CapitalShip>()[0].GetChildren<Regiment>().Count);
            Assert.AreSame(
                planet,
                result.Events.OfType<PlanetGarrisonChangedResult>().Single().Planet
            );
        }

        [Test]
        public void TryAssaultPlanet_CaptureWithFewerTroops_LandsEverySurvivor()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 2);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG())
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsTrue(result.Success);
            Assert.AreEqual(2, result.LandedRegiments.Count);
            Assert.AreEqual(2, planet.GetAllRegiments().Count);
        }

        [Test]
        public void TryAssaultPlanet_DetectedByLandedTroops_CapturesOfficerWithViableRetreat()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "alliance");
            CreatePlanet(game, "refuge", "alliance");
            Officer officer = AddDefendingOfficer(game, planet);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            ConfigureOfficerEncounter(game, evasionProbability: 0);

            List<GameResult> results = ExecuteAssaultWithOwnershipReactions(game, fleet, planet);

            Regiment landedTroop = planet.GetChildren<Regiment>().Single();
            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(officer, capture.TargetOfficer);
            Assert.AreSame(landedTroop, capture.CapturingUnit);
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TryAssaultPlanet_EvadesInterception_OnlyMinorOfficerCanDieFromInjury(
            bool isMain
        )
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "alliance");
            (Planet refuge, _) = CreatePlanet(game, "refuge", "alliance");
            refuge.PositionX = 1000;
            Officer officer = AddDefendingOfficer(game, planet);
            officer.IsMain = isMain;
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            ConfigureOfficerEncounter(game, evasionProbability: 100);
            game.Config.Assassination.KillProbability = 100;

            List<GameResult> results = ExecuteAssaultWithOwnershipReactions(game, fleet, planet);

            Assert.IsTrue(
                results.OfType<OfficerInjuredResult>().Any(result => result.Officer == officer)
            );
            Assert.AreEqual(!isMain, officer.IsKilled);
            Assert.IsFalse(officer.IsCaptured);
            Assert.AreSame(isMain ? refuge : planet, officer.GetParent());
        }

        [Test]
        public void TryAssaultPlanet_OfficerHasNoRetreat_RollsInjuryBeforeCapture()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "target", "alliance");
            Officer officer = AddDefendingOfficer(game, planet);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            ConfigureOfficerEncounter(game, evasionProbability: 100);

            List<GameResult> results = ExecuteAssaultWithOwnershipReactions(game, fleet, planet);

            OfficerInjuredResult injury = results.OfType<OfficerInjuredResult>().Single();
            OfficerCaptureStateResult capture = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(officer, injury.Officer);
            Assert.AreSame(officer, capture.TargetOfficer);
            Assert.Less(results.IndexOf(injury), results.IndexOf(capture));
            Assert.IsTrue(officer.IsCaptured);
        }

        [Test]
        public void TryAssaultPlanet_AttackersDestroyed_DoesNotCapturePlanet()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            AddDefender(game, planet, "defender");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);

            Assert.IsTrue(
                MakePlanetaryAssault(game, new SequenceRNG(intValues: new[] { 0, 4, 99 }))
                    .TryAssaultPlanet(
                        new List<Fleet> { fleet },
                        planet,
                        out PlanetaryAssaultResult result
                    )
            );

            Assert.IsFalse(result.Success);
            Assert.AreEqual("alliance", planet.GetOwnerInstanceID());
            Assert.IsNull(result.OwnershipChange);
        }

        [Test]
        public void TryAssaultPlanet_RngFailure_ClearsFleetCombatState()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            AddDefender(game, planet, "defender");
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            Fleet defenderFleet = AddAssaultFleet(game, planet, "alliance", regimentCount: 0);
            defenderFleet.GetChildren<CapitalShip>()[0].ManufacturingStatus =
                ManufacturingStatus.Building;

            Assert.Throws<InvalidOperationException>(() =>
                MakePlanetaryAssault(game, new ThrowingRNG())
                    .TryAssaultPlanet(new List<Fleet> { fleet }, planet, out _)
            );

            Assert.IsFalse(fleet.IsInCombat);
            Assert.IsFalse(defenderFleet.IsInCombat);
        }

        [Test]
        public void TryAssaultPlanet_TwoReadyAndSixMovingRegiments_UsesReadyRegiments()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 8);
            foreach (
                Regiment regiment in fleet
                    .GetChildren<CapitalShip>()[0]
                    .GetChildren<Regiment>()
                    .Skip(2)
            )
                regiment.Movement = TestMovement.Create();
            PlanetaryAssaultCommands system = MakePlanetaryAssault(game, new SequenceRNG());

            Assert.IsTrue(
                system.TryAssaultPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    out PlanetaryAssaultResult result
                )
            );

            Assert.AreEqual(2, result.InitialAttackerRegimentCount);
            Assert.IsTrue(result.Success);
        }

        [Test]
        public void TryAssaultPlanet_ValidCommand_PublishesCompletedResultBatch()
        {
            GameRoot game = CreateGame();
            (Planet planet, _) = CreatePlanet(game, "p1", "alliance", energy: 10);
            Fleet fleet = AddAssaultFleet(game, planet, "empire", regimentCount: 1);
            PlanetaryAssaultCommands system = MakePlanetaryAssault(game, new SequenceRNG());
            IReadOnlyList<GameResult> publishedResults = null;
            system.ResultsProduced += results => publishedResults = results;

            Assert.IsTrue(
                system.TryAssaultPlanet(
                    new List<Fleet> { fleet },
                    planet,
                    out PlanetaryAssaultResult result
                )
            );

            Assert.IsNotNull(publishedResults);
            Assert.AreSame(result, publishedResults[0]);
            Assert.IsTrue(publishedResults.OfType<PlanetGarrisonChangedResult>().Any());
            Assert.Contains(result.OwnershipChange, publishedResults.ToList());
        }

        /// <summary>
        /// Stations an active defending officer at the target planet.
        /// </summary>
        /// <param name="game">The game receiving the officer.</param>
        /// <param name="planet">The planet where the officer is stationed.</param>
        /// <returns>The stationed officer.</returns>
        private static Officer AddDefendingOfficer(GameRoot game, Planet planet)
        {
            Officer officer = EntityFactory.CreateOfficer("defending-officer", "alliance");
            officer.IsMain = true;
            game.AttachNode(officer, planet);
            return officer;
        }

        /// <summary>
        /// Configures guaranteed detection and injury with a controlled evasion chance.
        /// </summary>
        /// <param name="game">The game whose encounter rules are configured.</param>
        /// <param name="evasionProbability">The chance to evade a detector.</param>
        private static void ConfigureOfficerEncounter(GameRoot game, int evasionProbability)
        {
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.Config.ProbabilityTables.Mission.Evasion = new Dictionary<int, int>
            {
                { -1000, evasionProbability },
            };
            game.Config.DuelResolution.MinimumInjuryChance = 100;
            game.Config.Assassination.KillProbability = 0;
        }

        /// <summary>
        /// Executes an assault and delivers the resulting ownership change to its observers.
        /// </summary>
        /// <param name="game">The game containing the battle.</param>
        /// <param name="fleet">The fleet performing the assault.</param>
        /// <param name="planet">The assault target.</param>
        /// <returns>The assault results and their reactions.</returns>
        private List<GameResult> ExecuteAssaultWithOwnershipReactions(
            GameRoot game,
            Fleet fleet,
            Planet planet
        )
        {
            GameResultBus bus = new();
            PlanetaryAssaultCommands commands = MakePlanetaryAssault(game, new SequenceRNG(), bus);
            List<GameResult> settledResults = null;
            commands.ResultsProduced += batch => settledResults = bus.Publish(batch);
            Assert.IsTrue(
                commands.TryAssaultPlanet(
                    new[] { fleet },
                    planet,
                    out PlanetaryAssaultResult landing
                )
            );
            Assert.IsTrue(landing.Success);
            return settledResults;
        }

        /// <summary>
        /// Adds assault fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="regimentCount">The regiment count.</param>
        /// <returns>The result of add assault fleet.</returns>
        private static Fleet AddAssaultFleet(
            GameRoot game,
            Planet planet,
            string ownerId,
            int regimentCount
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
                OwnerInstanceID = ownerId,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                RegimentCapacity = regimentCount,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);

            for (int index = 0; index < regimentCount; index++)
            {
                game.AttachNode(
                    new Regiment
                    {
                        InstanceID = Guid.NewGuid().ToString(),
                        OwnerInstanceID = ownerId,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    ship
                );
            }

            return fleet;
        }

        /// <summary>
        /// Adds defender.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The result of add defender.</returns>
        private static Regiment AddDefender(GameRoot game, Planet planet, string instanceId)
        {
            Regiment regiment = new Regiment
            {
                InstanceID = instanceId,
                OwnerInstanceID = planet.GetOwnerInstanceID(),
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(regiment, planet);
            return regiment;
        }

        /// <summary>
        /// Adds defense building.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="shieldStrength">The shield strength.</param>
        /// <param name="weaponEffect">The weapon effect.</param>
        /// <param name="protectedUnitTypeId">The protected unit type id.</param>
        /// <returns>The result of add defense building.</returns>
        private static Building AddDefenseBuilding(
            GameRoot game,
            Planet planet,
            string instanceId,
            int shieldStrength = 0,
            DefenseWeaponEffect weaponEffect = DefenseWeaponEffect.HullDamage,
            string protectedUnitTypeId = null
        )
        {
            Building building = new Building
            {
                InstanceID = instanceId,
                OwnerInstanceID = planet.GetOwnerInstanceID(),
                BuildingType =
                    shieldStrength > 0 || protectedUnitTypeId != null
                        ? BuildingType.Defense
                        : BuildingType.Weapon,
                ShieldStrength = shieldStrength,
                DefenseWeaponEffect = weaponEffect,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            if (protectedUnitTypeId != null)
                building.ProtectedUnitTypeIDs.Add(protectedUnitTypeId);
            game.AttachNode(building, planet);
            return building;
        }

        /// <summary>
        /// Adds collateral building.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <returns>The result of add collateral building.</returns>
        private static Building AddCollateralBuilding(
            GameRoot game,
            Planet planet,
            string instanceId
        )
        {
            Building building = new Building
            {
                InstanceID = instanceId,
                OwnerInstanceID = planet.GetOwnerInstanceID(),
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(building, planet);
            return building;
        }
    }
}
