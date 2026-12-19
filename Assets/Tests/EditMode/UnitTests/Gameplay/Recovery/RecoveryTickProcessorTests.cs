using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class RecoveryTickProcessorTests
    {
        [TestCase(ComponentDisableBehavior.Never, 0)]
        [TestCase(ComponentDisableBehavior.BattleOnly, 0)]
        [TestCase(ComponentDisableBehavior.UntilRepaired, 10)]
        public void ProcessTick_FighterComponentDamage_RepairsOnlyPersistentDamage(
            ComponentDisableBehavior behavior,
            double expectedHealth
        )
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.Config.Recovery.NormalRepairIntervalTicks = 2;
            game.CurrentTick = 1;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.MaxSquadronSize = 12;
            fighter.CurrentSquadronSize = 12;
            fighter.Components.Items.Add(
                new Hyperdrive
                {
                    ComponentID = "drive",
                    Rating = 80,
                    CurrentHealth = 0,
                    DisableBehavior = behavior,
                }
            );
            game.AttachNode(fighter, planet);
            RecoveryTickProcessor processor = new();
            processor.ProcessTick(game);

            Starfighter restored = SerializationHelper.Deserialize<Starfighter>(
                SerializationHelper.Serialize(fighter)
            );
            game.DetachNode(fighter);
            game.AttachNode(restored, planet);
            game.CurrentTick = 3;
            processor.ProcessTick(game);

            Hyperdrive drive = restored.GetHyperdrive(0);
            Assert.AreEqual(behavior, drive.DisableBehavior);
            Assert.AreEqual(expectedHealth, drive.CurrentHealth);
            Assert.AreEqual(12, restored.CurrentSquadronSize);
        }

        [TestCase(1d)]
        [TestCase(100d)]
        public void ProcessTick_TenComponentRepairPulses_ClearsRepairs(double maximumHealth)
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.Config.Recovery.NormalRepairIntervalTicks = 2;
            Starfighter fighter = EntityFactory.CreateStarfighter("fighter", "empire");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.MaxSquadronSize = fighter.CurrentSquadronSize = 12;
            Hyperdrive drive = new()
            {
                Rating = 80,
                Health = maximumHealth,
                CurrentHealth = 0,
                DisableBehavior = ComponentDisableBehavior.UntilRepaired,
            };
            fighter.Components.Items.Add(drive);
            game.AttachNode(fighter, planet);
            RecoveryTickProcessor processor = new();

            for (int pulse = 0; pulse <= 10; pulse++)
            {
                game.CurrentTick = 1 + 2 * pulse;
                processor.ProcessTick(game);
            }

            Assert.That(drive.CurrentHealth, Is.Null);
            Assert.That(fighter.NextComponentRepairTick, Is.Zero);
        }

        [TestCase(79, 9)]
        [TestCase(80, 8)]
        [Category("RequiresMedia")]
        public void ProcessTick_AuthoredHealingThreshold_UsesConfiguredForceBoundary(
            int rank,
            int expectedInjury
        )
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.SetConfig(TestContent.Data.GameConfig.CreateCopy());
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.ForceValue = rank;
            officer.InjuryPoints = 10;
            game.AttachNode(officer, planet);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(expectedInjury, officer.InjuryPoints);
        }

        [Test]
        public void ProcessTick_InjuredOfficerAtFriendlyPlanet_ReducesInjury()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(9, officer.InjuryPoints, "Officer should heal 1 point per tick");
        }

        [TestCase(50, 7)]
        [TestCase(-50, 9)]
        public void ProcessTick_HealingRateTrait_KeepsFractionalProgressThroughSave(
            int percent,
            int expectedInjury
        )
        {
            (GameRoot game, Planet planet) = BuildScene();
            Officer officer = EntityFactory.CreateOfficer("officer", "empire");
            officer.InjuryPoints = 10;
            OfficerTraitDefinition trait = new()
            {
                ID = "recovery",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.HealingRate, Percent = percent },
                },
            };
            Dictionary<string, OfficerTraitDefinition> traits = new() { [trait.ID] = trait };
            officer.Traits.Add(trait.ID);
            game.AttachNode(officer, planet);
            officer.BindTraitDefinitions(traits);

            new RecoveryTickProcessor().ProcessTick(game);
            Officer restored = SerializationHelper.Deserialize<Officer>(
                SerializationHelper.Serialize(officer)
            );
            restored.BindTraitDefinitions(traits);
            restored.RecoverInjury(game.Config.Recovery.NormalHealAmount);

            Assert.AreEqual(expectedInjury, restored.InjuryPoints);
        }

        [Test]
        public void ProcessTick_InjuredHighRankForceSensitiveOfficer_HealsMorePerTick()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            officer.IsForceSensitive = true;
            officer.ForceValue = game.Config.Jedi.FastHealThreshold;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(
                7,
                officer.InjuryPoints,
                "High-rank Force-sensitive officer should heal 3 points per tick"
            );
        }

        [Test]
        public void ProcessTick_InjuredLowRankForceSensitiveOfficer_HealsNormally()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            officer.IsForceSensitive = true;
            officer.ForceValue = game.Config.Jedi.FastHealThreshold - 1;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(9, officer.InjuryPoints);
        }

        [Test]
        public void ProcessTick_InjuredOfficerAtEnemyPlanet_DoesNotHeal()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            game.AttachNode(officer, planet);
            planet.OwnerInstanceID = "rebels";

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(10, officer.InjuryPoints, "Officer at enemy planet should not heal");
        }

        [Test]
        public void ProcessTick_InjuredOfficerAboardFriendlyFleet_ReducesInjury()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(officer, ship);
            planet.OwnerInstanceID = "rebels";

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(9, officer.InjuryPoints, "Officer aboard friendly fleet should heal");
        }

        [Test]
        public void ProcessTick_CapturedOfficer_DoesNotHeal()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            officer.IsCaptured = true;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(10, officer.InjuryPoints, "Captured officer should not heal");
        }

        [Test]
        public void ProcessTick_OfficerInTransit_DoesNotHeal()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            officer.Movement = TestMovement.Create(transitTicks: 10);
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(10, officer.InjuryPoints, "Officer in transit should not heal");
        }

        [Test]
        public void ProcessTick_OfficerAboardFleetInTransit_DoesNotHeal()
        {
            (GameRoot game, Planet planet) = BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            fleet.Movement = TestMovement.Create(transitTicks: 10);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(officer, ship);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(10, officer.InjuryPoints);
        }

        [Test]
        public void ProcessTick_OfficerOnMission_DoesNotHeal()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(officer, mission);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(10, officer.InjuryPoints, "Officer on mission should not heal");
        }

        [Test]
        public void ProcessTick_OfficerFullyHealed_EmitsResult()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 1;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsTrue(
                results.Any(r => r is OfficerInjuredResult),
                "Fully healed officer should produce result"
            );
        }

        [Test]
        public void ProcessTick_OfficerPartiallyHealed_NoResult()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 10;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsFalse(
                results.Any(r => r is OfficerInjuredResult),
                "Partially healed officer should not produce result"
            );
        }

        [Test]
        public void ProcessTick_HealingClampsToZero_DoesNotGoNegative()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Officer officer = EntityFactory.CreateOfficer("o1", "empire");
            officer.InjuryPoints = 1;
            officer.IsForceSensitive = true;
            game.AttachNode(officer, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(0, officer.InjuryPoints, "Injury should clamp to 0, not go negative");
        }

        [Test]
        public void ProcessTick_DamagedShipAtFriendlyShipyard_RepairsTenPercentAtFastInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);
            Assert.AreEqual(80, ship.CurrentHullStrength);
            Assert.AreEqual(12, ship.NextRepairTick);

            game.CurrentTick = 12;
            system.ProcessTick(game);

            Assert.AreEqual(90, ship.CurrentHullStrength);
            Assert.AreEqual(14, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_RepairAndReplacementIntervalsDiffer_UsesRepairIntervalForShip()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            game.Config.Recovery.FastRepairIntervalTicks = 7;
            game.Config.Recovery.FastReplacementIntervalTicks = 2;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(7, ship.RepairIntervalTicks);
            Assert.AreEqual(17, ship.NextRepairTick);
        }

        [TestCase(true, 7)]
        [TestCase(false, 11)]
        public void ProcessTick_RepairIntervalMissing_UsesMatchingReplacementInterval(
            bool hasShipyard,
            int expectedInterval
        )
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            game.Config.Recovery.FastRepairIntervalTicks = 0;
            game.Config.Recovery.NormalRepairIntervalTicks = 0;
            game.Config.Recovery.FastReplacementIntervalTicks = 7;
            game.Config.Recovery.NormalReplacementIntervalTicks = 11;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            if (hasShipyard)
            {
                game.AttachNode(
                    new Building
                    {
                        InstanceID = "shipyard",
                        OwnerInstanceID = "empire",
                        BuildingType = BuildingType.Shipyard,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    planet
                );
            }

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(expectedInterval, ship.RepairIntervalTicks);
            Assert.AreEqual(10 + expectedInterval, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_DamagedShipWithoutShipyard_RepairsTenPercentAtNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();
            system.ProcessTick(game);
            game.CurrentTick = 39;
            system.ProcessTick(game);

            Assert.AreEqual(80, ship.CurrentHullStrength);

            game.CurrentTick = 40;
            system.ProcessTick(game);

            Assert.AreEqual(90, ship.CurrentHullStrength);
        }

        [Test]
        public void ProcessTick_DamagedThreeThousandHullShip_RestoresThreeHundredHullPerPulse()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 40;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 3000,
                CurrentHullStrength = 1500,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 40,
                RepairIntervalTicks = 30,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(1800, ship.CurrentHullStrength);
            Assert.AreEqual(70, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_DamagedLowStrengthShip_RestoresAtLeastOneHullPerPulse()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 40;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 2,
                CurrentHullStrength = 1,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 40,
                RepairIntervalTicks = 30,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(2, ship.CurrentHullStrength);
            Assert.AreEqual(0, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_DamagedShipAtIncompleteFriendlyShipyard_UsesNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Building,
                },
                planet
            );

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(80, ship.CurrentHullStrength);
            Assert.AreEqual(30, ship.RepairIntervalTicks);
            Assert.AreEqual(40, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_DamagedShipInTransit_DoesNotRepair()
        {
            (GameRoot game, Planet planet) = BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            fleet.Movement = TestMovement.Create(transitTicks: 10);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(80, ship.CurrentHullStrength);
        }

        [Test]
        public void ProcessTick_DamagedShipWithDirectTransit_DoesNotRepair()
        {
            (GameRoot game, Planet planet) = BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
                Movement = TestMovement.Create(transitTicks: 10),
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(80, ship.CurrentHullStrength);
        }

        [Test]
        public void HandleResults_FullSquadronWithDamagedDrive_SchedulesRepairFromArrivalTick()
        {
            (GameRoot game, Planet planet) = BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("fleet", "empire");
            CapitalShip carrier = new()
            {
                InstanceID = "carrier",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 1,
            };
            Starfighter squadron = EntityFactory.CreateStarfighter("squadron", "empire");
            squadron.ManufacturingStatus = ManufacturingStatus.Complete;
            squadron.MaxSquadronSize = squadron.CurrentSquadronSize = 12;
            Hyperdrive drive = new()
            {
                Rating = 80,
                CurrentHealth = 0,
                DisableBehavior = ComponentDisableBehavior.UntilRepaired,
            };
            squadron.Components.Items.Add(drive);
            game.AttachNode(fleet, planet);
            game.AttachNode(carrier, fleet);
            game.AttachNode(squadron, carrier);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            using RecoveryObserver observer = new(game);
            observer.HandleResults(
                new[]
                {
                    new UnitArrivedResult { Unit = fleet, Tick = 4 },
                }
            );
            game.CurrentTick = 6;

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.That(drive.CurrentHealth, Is.EqualTo(10));
        }

        [Test]
        public void HandleResults_DamagedShipArrivesAtFriendlyShipyard_UsesFastInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            Fleet fleet = EntityFactory.CreateFleet("f1", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 100,
                RepairIntervalTicks = 30,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            new RecoveryObserver(game).HandleResults(
                new[]
                {
                    new UnitArrivedResult { Unit = fleet, Tick = 10 },
                }
            );

            Assert.AreEqual(2, ship.RepairIntervalTicks);
            Assert.AreEqual(12, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_DamagedShipAtEnemyPlanet_UsesNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            planet.OwnerInstanceID = "rebels";

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(80, ship.CurrentHullStrength);
            Assert.AreEqual(30, ship.RepairIntervalTicks);
            Assert.AreEqual(40, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_ShipAtMaxHull_NoChange()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(100, ship.CurrentHullStrength, "Undamaged ship should not change");
        }

        [Test]
        public void ProcessTick_RepairClampsToMax_DoesNotExceedHull()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 98,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 10,
                RepairIntervalTicks = 2,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );

            RecoveryTickProcessor system = new RecoveryTickProcessor();
            game.CurrentTick = 10;

            system.ProcessTick(game);

            Assert.AreEqual(
                100,
                ship.CurrentHullStrength,
                "Repair should clamp to MaxHullStrength"
            );
        }

        [Test]
        public void ProcessTick_ShipFullyRepaired_EmitsResult()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 99,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 10,
                RepairIntervalTicks = 30,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();
            game.CurrentTick = 10;

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsTrue(
                results.Any(r => r is ShipHullDamageResult),
                "Fully repaired ship should produce result"
            );
        }

        [Test]
        public void ProcessTick_ShipPartiallyRepaired_NoResult()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 80,
                ManufacturingStatus = ManufacturingStatus.Complete,
                NextRepairTick = 10,
                RepairIntervalTicks = 30,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();
            game.CurrentTick = 10;

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsFalse(
                results.Any(r => r is ShipHullDamageResult),
                "Partially repaired ship should not produce result"
            );
        }

        [Test]
        public void ProcessTick_DepletedSquadronWithoutShipyard_WaitsForNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);
            game.CurrentTick = 39;
            system.ProcessTick(game);

            Assert.AreEqual(8, squadron.CurrentSquadronSize);

            game.CurrentTick = 40;
            system.ProcessTick(game);

            Assert.AreEqual(
                9,
                squadron.CurrentSquadronSize,
                "A friendly planet without a shipyard should use the normal interval"
            );
        }

        [Test]
        public void ProcessTick_DepletedSquadronAtFriendlyShipyard_UsesFastInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(squadron, planet);
            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);
            game.CurrentTick = 11;
            system.ProcessTick(game);

            Assert.AreEqual(8, squadron.CurrentSquadronSize);

            game.CurrentTick = 12;
            system.ProcessTick(game);

            Assert.AreEqual(9, squadron.CurrentSquadronSize);
        }

        [Test]
        public void ProcessTick_SquadronInTransitToFriendlyShipyard_UsesNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            Fleet fleet = new Fleet
            {
                InstanceID = "f1",
                OwnerInstanceID = "empire",
                Movement = TestMovement.Create(transitTicks: 10),
            };
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 20,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(carrier, fleet);
            game.AttachNode(squadron, carrier);

            new RecoveryTickProcessor().ProcessTick(game);

            Assert.AreEqual(30, squadron.ReplacementIntervalTicks);
            Assert.AreEqual(40, squadron.NextReplacementTick);
        }

        [Test]
        public void ProcessTick_DepletedSquadronAtEnemyPlanet_UsesNormalInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            planet.OwnerInstanceID = "rebels";

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier1",
                OwnerInstanceID = "empire",
                StarfighterCapacity = 20,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(carrier, fleet);
            game.AttachNode(squadron, carrier);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);
            game.CurrentTick = 40;
            system.ProcessTick(game);

            Assert.AreEqual(
                9,
                squadron.CurrentSquadronSize,
                "Squadron at enemy planet should replace one fighter after the normal interval"
            );
        }

        [Test]
        public void ProcessTick_SquadronReachesFriendlyShipyard_ReschedulesForFastInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;
            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(squadron, planet);
            RecoveryTickProcessor system = new RecoveryTickProcessor();
            system.ProcessTick(game);

            game.AttachNode(
                new Building
                {
                    InstanceID = "shipyard",
                    OwnerInstanceID = "empire",
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            game.CurrentTick = 11;
            system.ProcessTick(game);

            Assert.AreEqual(2, squadron.ReplacementIntervalTicks);
            Assert.AreEqual(13, squadron.NextReplacementTick);
        }

        [Test]
        public void ProcessTick_FullSquadron_ClearsReplacementSchedule()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                NextReplacementTick = 20,
                ReplacementIntervalTicks = 30,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(0, squadron.NextReplacementTick);
            Assert.AreEqual(0, squadron.ReplacementIntervalTicks);
        }

        [Test]
        public void ProcessTick_ReplacementClampsToMax_DoesNotExceedSquadronSize()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 11,
                NextReplacementTick = 10,
                ReplacementIntervalTicks = 30,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(
                12,
                squadron.CurrentSquadronSize,
                "Replacement should clamp to MaxSquadronSize"
            );
        }

        [Test]
        public void ProcessTick_SquadronFullyReplaced_EmitsResult()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 11,
                NextReplacementTick = 10,
                ReplacementIntervalTicks = 30,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsTrue(
                results.Any(r => r is FighterDamageResult),
                "Fully replaced squadron should produce result"
            );
        }

        [Test]
        public void ProcessTick_SquadronPartiallyReplaced_NoResult()
        {
            (GameRoot game, Planet planet) = BuildScene();
            game.CurrentTick = 10;

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
                NextReplacementTick = 10,
                ReplacementIntervalTicks = 30,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            IReadOnlyList<GameResult> results = system.ProcessTick(game);

            Assert.IsFalse(
                results.Any(r => r is FighterDamageResult),
                "Partially replaced squadron should not produce result"
            );
        }

        [Test]
        public void ProcessTick_ShipUnderConstruction_NotRepaired()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Fleet fleet = new Fleet { InstanceID = "f1", OwnerInstanceID = "empire" };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "s1",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 50,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(
                50,
                ship.CurrentHullStrength,
                "Ship still under construction should not be repaired"
            );
        }

        [Test]
        public void ProcessTick_SquadronUnderConstruction_NotReplaced()
        {
            (GameRoot game, Planet planet) = BuildScene();

            Starfighter squadron = new Starfighter
            {
                InstanceID = "sf1",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 8,
            };
            game.AttachNode(squadron, planet);

            RecoveryTickProcessor system = new RecoveryTickProcessor();

            system.ProcessTick(game);

            Assert.AreEqual(
                8,
                squadron.CurrentSquadronSize,
                "Squadron still under construction should not have fighters replaced"
            );
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void ProcessTick_SystemRepairDue_RepairsWeightedComponent(int selected)
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            ship.ShieldGenerator = new ShieldGenerator { CurrentHealth = 75 };
            var weapon = new Hardpoint { CurrentHealth = 75 };
            ship.Components.Hardpoints.Add(weapon);
            var tractor = new TractorBeam { CurrentHealth = 75 };
            ship.Components.Items.Add(tractor);
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 1, CurrentHealth = 0 },
                new Hyperdrive { Rating = 2, CurrentHealth = 0 },
            };
            game.Random = new FixedRandomProvider(new[] { 0.0, (selected + 0.5) / 6 });
            game.CurrentTick = 10;
            RecoveryTickProcessor processor = new();
            processor.ProcessTick(game);
            game.CurrentTick = 40;
            processor.ProcessTick(game);
            ShipComponent[] parts =
            {
                ship.ShieldGenerator,
                weapon,
                tractor,
                ship.SublightEngine,
                ship.Hyperdrives[0],
                ship.Hyperdrives[1],
            };
            Assert.IsNull(parts[selected].CurrentHealth);
            Assert.AreEqual(5, parts.Count(part => part.NeedsRepair));
        }

        [Test]
        public void ProcessTick_SystemRepairNotDue_LeavesComponentsDamaged()
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            game.CurrentTick = 10;
            RecoveryTickProcessor processor = new();
            processor.ProcessTick(game);
            game.CurrentTick = 39;
            processor.ProcessTick(game);
            Assert.AreEqual(75, ship.SublightEngine.CurrentHealth);
        }

        [Test]
        public void ProcessTick_ShipyardAvailable_RearmsSystemRepairAtFastInterval()
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            RecoveryTickProcessor processor = new();
            game.CurrentTick = 10;
            processor.ProcessTick(game);
            Building shipyard = new()
            {
                InstanceID = "shipyard",
                OwnerInstanceID = "empire",
                BuildingType = BuildingType.Shipyard,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(shipyard, planet);
            game.CurrentTick = 11;
            processor.ProcessTick(game);
            Assert.AreEqual(13, ship.NextRepairTick);
        }

        [Test]
        public void ProcessTick_FailedSystemRepairRoll_RetainsComponentDamage()
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            ship.DamageControl = 50;
            game.Random = new FixedRandomProvider(new[] { 0.99 });
            game.CurrentTick = 10;
            RecoveryTickProcessor processor = new();
            processor.ProcessTick(game);
            game.CurrentTick = 40;
            processor.ProcessTick(game);
            Assert.AreEqual(75, ship.SublightEngine.CurrentHealth);
        }

        [Test]
        public void ProcessTick_MixedDamage_UsesExistingHullRepairPulse()
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            ship.CurrentHullStrength = 90;
            ship.ScheduleRepair(1, 30);
            game.Random = new FixedRandomProvider(new[] { 0.0, 0.0 });
            game.CurrentTick = 30;
            RecoveryTickProcessor processor = new();
            processor.ProcessTick(game);

            Assert.AreEqual(90, ship.CurrentHullStrength);
            Assert.AreEqual(75, ship.SublightEngine.CurrentHealth);

            game.CurrentTick = 31;
            processor.ProcessTick(game);

            Assert.AreEqual(100, ship.CurrentHullStrength);
            Assert.IsNull(ship.SublightEngine.CurrentHealth);
            Assert.AreEqual(0, ship.NextRepairTick);
        }

        [TestCase(100, true, 100, 0.0, 25)]
        [TestCase(2000, true, 100, 0.0, 25)]
        [TestCase(100, false, 100, 0.0, 25)]
        [TestCase(2000, false, 100, 0.0, 25)]
        [TestCase(100, true, 0, 0.0, 20)]
        [TestCase(100, true, 50, 0.99, 20)]
        [TestCase(100, false, 50, 0.99, 20)]
        public void ProcessTick_PartialComponentRepair_UsesDamageControlAndComponentHealth(
            int hull,
            bool hyperdrive,
            int damageControl,
            double roll,
            int expectedHealth
        )
        {
            (GameRoot game, Planet planet) = BuildScene();
            CapitalShip ship = CreateSystemDamagedShip(game, planet);
            ship.MaxHullStrength = hull;
            ship.CurrentHullStrength = hull;
            ship.SublightEngine.CurrentHealth = null;
            ShipComponent part = hyperdrive
                ? new Hyperdrive { Rating = 100 }
                : new GravityWellGenerator();
            part.Health = 50;
            part.CurrentHealth = 20;
            ship.Components.Items.Add(part);
            ship.DamageControl = damageControl;
            game.Random = new FixedRandomProvider(new[] { roll });

            RecoveryTickProcessor processor = new();
            game.CurrentTick = 10;
            processor.ProcessTick(game);
            game.CurrentTick = 40;
            processor.ProcessTick(game);

            Assert.AreEqual(expectedHealth, part.CurrentHealth);
        }

        /// <summary>
        /// Creates a fully built ship with one damaged system.
        /// </summary>
        /// <param name="game">The fixture's campaign graph.</param>
        /// <param name="planet">The ship's repair location.</param>
        /// <returns>The attached damaged ship.</returns>
        private static CapitalShip CreateSystemDamagedShip(GameRoot game, Planet planet)
        {
            CapitalShip ship = new()
            {
                InstanceID = "repair-ship",
                OwnerInstanceID = "empire",
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
                DamageControl = 100,
            };
            ship.SublightEngine = new SublightEngine { ComponentID = "engine", CurrentHealth = 75 };
            Fleet fleet = EntityFactory.CreateFleet("repair-fleet", "empire");
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            return ship;
        }

        /// <summary>
        /// Builds scene.
        /// </summary>
        /// <returns>The constructed scene.</returns>
        private (GameRoot game, Planet planet) BuildScene()
        {
            GameConfig config = TestConfig.Create();
            config.Jedi.FastHealThreshold = 80;
            config.Recovery = new GameConfig.RecoveryConfig
            {
                NormalHealAmount = 1,
                FastHealAmount = 3,
                NormalRepairIntervalTicks = 30,
                FastRepairIntervalTicks = 2,
                NormalReplacementIntervalTicks = 30,
                FastReplacementIntervalTicks = 2,
            };
            GameRoot game = TestGame.Create(config);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planetSector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                OwnerInstanceID = "empire",
                IsColonized = true,
                EnergyCapacity = 1,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planet, planetSector);

            return (game, planet);
        }
    }
}
