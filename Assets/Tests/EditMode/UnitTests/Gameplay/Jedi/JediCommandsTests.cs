using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;

namespace Rebellion.Tests.Gameplay
{
    /// <summary>
    /// Tests for JediCommands force discovery state and force user discovery scanning.
    /// </summary>
    [TestFixture]
    public class JediCommandsTests
    {
        private GameRoot _game;
        private JediCommands _system;
        private GameResultBus _results;
        private Faction _alliance;
        private Faction _empire;
        private Planet _tatooine;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameConfig config = TestConfig.Create();
            _game = TestGame.Create(config);
            _results = new GameResultBus();
            _system = new JediCommands(_game, new FixedRNG());
            _system.Connect(_results);

            _alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            _empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            _game.GetFactions().Add(_alliance);
            _game.GetFactions().Add(_empire);

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "TATOO",
                PositionX = 0,
                PositionY = 0,
            };
            _game.AttachNode(planetSector, _game.GetGalaxyMap());

            _tatooine = new Planet
            {
                InstanceID = "TATOOINE",
                DisplayName = "Tatooine",
                OwnerInstanceID = "FNALL1",
                IsColonized = true,
            };
            _game.AttachNode(_tatooine, planetSector);
        }

        /// <summary>
        /// Releases the Force runtime's model subscription after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _system.Dispose();
        }

        [TestCase("LUKE_SKYWALKER", true)]
        [TestCase("DARTH_VADER", true)]
        [TestCase("EMPEROR_PALPATINE", false)]
        [TestCase("LEIA_ORGANA", false)]
        [Category("RequiresMedia")]
        public void ProcessTick_AuthoredOfficerAtDiscoveryRank_UsesTrainerQualification(
            string instanceID,
            bool expectedDiscovery
        )
        {
            Officer officer = (Officer)
                TestContent
                    .Data.Officers.Single(template => template.InstanceID == instanceID)
                    .CreateCopy();
            officer.OwnerInstanceID = _alliance.InstanceID;
            officer.ForceValue = _game.Config.Jedi.DiscoveringForceUserThreshold;
            _game.AttachNode(officer, _tatooine);
            _results.Publish(new UnitQueuedForProductionResult { GameObject = officer });

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.AreEqual(expectedDiscovery, officer.IsDiscoveringForceUser);
        }

        [Test]
        public void ProcessTick_ForceRankAboveThreshold_EntersDiscoveringState()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 85);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(ForceEventType.DiscoveringForceUser, results[0].EventType);
            Assert.AreEqual(85, results[0].ForceRank);
        }

        [Test]
        public void ProcessTick_ForceRankExactlyAtThreshold_EntersDiscoveringState()
        {
            // Default threshold is 80
            Officer luke = CreateJediTrainer("LUKE", forceValue: 80);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.AreEqual(1, results.Count);
        }

        [Test]
        public void ProcessTick_ForceRankBelowThreshold_NoDiscovery()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 79);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsFalse(luke.IsDiscoveringForceUser);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_CapturedOfficer_NoDiscoveringState()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 50);
            luke.IsCaptured = true;
            _results.Publish(
                new OfficerCaptureChangedResult { TargetOfficer = luke, IsCaptured = true }
            );
            luke.ForceValue = 100;
            _results.Publish(new ForceExperienceResult { Officer = luke });

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsFalse(luke.IsDiscoveringForceUser);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_AlreadyDiscovering_NoRepeatedEvent()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 100);

            new JediTickProcessor(_system).ProcessTick(_game);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_ForceRankDropsBelowThreshold_ClearsDiscoveringState()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 100);
            luke.ForceValue = 50;
            _results.Publish(new ForceExperienceResult { Officer = luke });

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsFalse(luke.IsDiscoveringForceUser);
        }

        [Test]
        public void ProcessTick_NonJediOfficer_DoesNotStartDiscovery()
        {
            Officer han = new Officer
            {
                InstanceID = "HAN",
                DisplayName = "Han",
                OwnerInstanceID = _alliance.InstanceID,
                IsForceSensitive = false,
                IsForceEligible = true,
                ForceValue = 100,
            };
            _game.AttachNode(han, _tatooine);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsFalse(han.IsDiscoveringForceUser);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_NonTrainerJedi_DoesNotStartDiscovery()
        {
            Officer luke = CreateKnownJedi("LUKE", forceValue: 100);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsFalse(luke.IsDiscoveringForceUser);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_TrainerAtZeroRank_DoesNotStartDiscovery()
        {
            Officer leia = CreateDormantJedi("LEIA");
            leia.IsJediTrainer = true;
            _results.Publish(new UnitQueuedForProductionResult { GameObject = leia });

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsFalse(leia.IsDiscoveringForceUser);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_EmptyGame_NoEvents()
        {
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_MultipleOfficers_AllProcessed()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 85);
            Officer vader = CreateJediTrainer("VADER", forceValue: 120);

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.IsTrue(vader.IsDiscoveringForceUser);
            Assert.AreEqual(2, results.Count);
        }

        [Test]
        public void ProcessTick_OfficerWithTrainingAdjustment_IncludesAdjustmentInRank()
        {
            // ForceValue 70 alone is below threshold 80, but with adjustment of 15 => rank 85
            Officer luke = CreateJediTrainer("LUKE", forceValue: 70);
            luke.ForceTrainingAdjustment = 15;
            _results.Publish(new ForceExperienceResult { Officer = luke });

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(85, results[0].ForceRank);
        }

        [Test]
        public void ProcessTick_DiscoveringJediWithDormantCandidate_DiscoversDormant()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsTrue(leia.IsForceEligible);
            Assert.Greater(leia.ForceValue, 0);
            Assert.AreEqual(1, results.Count);
            Assert.AreEqual(luke, results[0].Discoverer);
        }

        [Test]
        public void ProcessTick_EnemyDormantCandidate_DoesNotDiscover()
        {
            CreateJediTrainer("LUKE", forceValue: 120);
            Fleet fleet = new Fleet(_empire.InstanceID, "Imperial Fleet")
            {
                InstanceID = "IMPERIAL_FLEET",
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "IMPERIAL_SHIP",
                OwnerInstanceID = _empire.InstanceID,
            };
            Officer vader = new Officer
            {
                InstanceID = "VADER",
                DisplayName = "VADER",
                OwnerInstanceID = _empire.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = false,
                JediLevel = 10,
            };
            _game.AttachNode(fleet, _tatooine);
            _game.AttachNode(ship, fleet);
            _game.AttachNode(vader, ship);
            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(vader.IsForceEligible);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_ScannerAtDiscoveryThreshold_DiscoversCandidate()
        {
            Officer luke = CreateJediTrainer(
                "LUKE",
                _game.Config.Jedi.DiscoveringForceUserThreshold
            );
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsTrue(luke.IsDiscoveringForceUser);
            Assert.IsTrue(leia.IsForceEligible);
            Assert.AreEqual(10, leia.ForceValue);
            Assert.AreEqual(1, results.Count);
        }

        [Test]
        public void ProcessTick_BelowThresholdJedi_NoScan()
        {
            // ForceRank 50 is below threshold 80, so no discovering state
            Officer luke = CreateJediTrainer("LUKE", forceValue: 50);

            Officer leia = CreateDormantJedi("LEIA");

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(luke.IsDiscoveringForceUser);
            Assert.IsFalse(leia.IsForceEligible);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_AlreadyEligibleCandidate_Skipped()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;

            Officer vader = CreateKnownJedi("VADER", forceValue: 100);

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_CapturedCandidate_Skipped()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");
            leia.IsCaptured = true;
            _results.Publish(
                new OfficerCaptureChangedResult { TargetOfficer = leia, IsCaptured = true }
            );

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(leia.IsForceEligible);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_OnMissionCandidate_Skipped()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");

            // Put Leia on a mission; she should be skipped
            StubMission mission = new StubMission(_alliance.InstanceID, _tatooine.InstanceID);
            _game.AttachNode(mission, _tatooine);
            _game.MoveNode(leia, mission);

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(leia.IsForceEligible);
            Assert.AreEqual(0, results.Count);
        }

        [Test]
        public void ProcessTick_InTransitCandidate_DoesNotDiscoverCandidate()
        {
            CreateJediTrainer("LUKE", forceValue: 120);
            Officer leia = CreateDormantJedi("LEIA");
            leia.Movement = TestMovement.Create(transitTicks: 10);
            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            _game.CurrentTick++;

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(leia.IsForceEligible);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_CandidateAboardInTransitFleet_DoesNotDiscoverCandidate()
        {
            CreateJediTrainer("LUKE", forceValue: 120);
            Officer leia = CreateDormantJedi("LEIA");
            Fleet fleet = new Fleet(_alliance.InstanceID, "Alliance Fleet")
            {
                InstanceID = "ALLIANCE_FLEET",
                Movement = TestMovement.Create(transitTicks: 10),
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ALLIANCE_SHIP",
                OwnerInstanceID = _alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _tatooine);
            _game.AttachNode(ship, fleet);
            _game.MoveNode(leia, ship);
            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            _game.CurrentTick++;

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(leia.IsForceEligible);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_InTransitScanner_DoesNotDiscoverCandidate()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            luke.Movement = TestMovement.Create(transitTicks: 10);
            Officer leia = CreateDormantJedi("LEIA");
            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            _game.CurrentTick++;

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsFalse(luke.IsDiscoveringForceUser);
            Assert.IsFalse(leia.IsForceEligible);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_MaximumRandomRoll_DiscoversCandidate()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 101);
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");

            _system?.Dispose();
            _system = new JediCommands(_game, new MaximumRNG());
            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(r => r.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            Assert.IsTrue(leia.IsForceEligible);
            Assert.AreEqual(1, results.Count);
        }

        [Test]
        public void ProcessTick_OfficerWithTemplate_InitializesForceValue()
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;

            Officer leia = CreateDormantJedi("LEIA");
            leia.JediLevel = 10;
            leia.JediLevelVariance = 5;

            _system?.Dispose();
            _system = new JediCommands(_game, new FixedRNG(0.0));
            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsTrue(leia.IsForceEligible);
            Assert.AreEqual(10, leia.ForceValue);
        }

        [TestCase(25)]
        [TestCase(5)]
        [TestCase(-1)]
        public void ProcessTick_DormantOfficerWithForceValue_PreservesValueWithoutRandomRoll(
            int forceValue
        )
        {
            Officer luke = CreateJediTrainer("LUKE", forceValue: 120);
            _game.CurrentTick++;
            Officer leia = CreateDormantJedi("LEIA");
            leia.ForceValue = forceValue;
            _results.Publish(new ForceExperienceResult { Officer = leia });
            _system?.Dispose();
            _system = new JediCommands(_game, new ThrowingRNG());

            ForceExperienceResult result = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceExperienceResult>()
                .Single(r => r.Officer == leia);

            Assert.IsTrue(leia.IsForceEligible);
            Assert.AreEqual(forceValue, leia.ForceValue);
            Assert.Zero(result.ExperienceGained);
        }

        [TestCase("LUKE_SKYWALKER", false, false)]
        [TestCase("LUKE_SKYWALKER", true, true)]
        [TestCase("OTHER_TRAINER", true, false)]
        [Category("RequiresMedia")]
        public void ProcessTick_AuthoredDiscoveryRequirements_RequiresDiscovererAndEncounter(
            string discovererID,
            bool hasEncountered,
            bool expectedDiscovery
        )
        {
            CreateJediTrainer(discovererID, forceValue: 80);
            Officer leia = CreateDormantJedi("LEIA_ORGANA");
            Officer template = TestContent.Data.Officers.Single(officer =>
                officer.InstanceID == leia.InstanceID
            );
            leia.ForceDiscoveryConditionals = template.ForceDiscoveryConditionals;
            _game.EventRuntime.GetState("LUKE_ENCOUNTERS_VADER").ActivationCount = hasEncountered
                ? 1
                : 0;

            new JediTickProcessor(_system).ProcessTick(_game);
            _game.CurrentTick++;
            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.AreEqual(100, template.JediProbability);
            Assert.AreEqual(expectedDiscovery, leia.IsForceEligible);
        }

        [Test]
        public void ProcessTick_AuthoredDiscoveryRequirementsAfterSave_PreservesEligibilityGate()
        {
            CreateJediTrainer("OTHER_TRAINER", forceValue: 120);
            Officer leia = CreateDormantJedi("LEIA_ORGANA");
            leia.ForceDiscoveryConditionals.Add(
                new BindingIncludesUnitConditional
                {
                    Binding = "$discoverer",
                    UnitInstanceID = "LUKE_SKYWALKER",
                }
            );
            string xml = SerializationHelper.Serialize(leia);
            Officer restored = SerializationHelper.Deserialize<Officer>(xml);
            _game.DeleteNode(leia);
            _game.AttachNode(restored, _tatooine);

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsFalse(restored.IsForceEligible);
        }

        [TestCase(0, 0, true)]
        [TestCase(1, 1, true)]
        [TestCase(1, 2, false)]
        [TestCase(1, 0, false)]
        [TestCase(0, 1, false)]
        public void ProcessTick_OfficersAtSamePlanet_RequiresSameImmediateContainer(
            int scannerLocation,
            int candidateLocation,
            bool expectedDiscovery
        )
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 80);
            Officer candidate = CreateDormantJedi("STUDENT");
            Fleet fleet = new Fleet(_alliance.InstanceID, "Fleet") { InstanceID = "FLEET" };
            _game.AttachNode(fleet, _tatooine);
            CapitalShip firstShip = new CapitalShip
            {
                InstanceID = "FIRST_SHIP",
                OwnerInstanceID = _alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            CapitalShip secondShip = new CapitalShip
            {
                InstanceID = "SECOND_SHIP",
                OwnerInstanceID = _alliance.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(firstShip, fleet);
            _game.AttachNode(secondShip, fleet);
            ISceneNode[] locations = { _tatooine, firstShip, secondShip };
            _game.MoveNode(scanner, locations[scannerLocation]);
            _game.MoveNode(candidate, locations[candidateLocation]);

            new JediTickProcessor(_system).ProcessTick(_game);
            _game.CurrentTick++;
            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.AreEqual(expectedDiscovery, candidate.IsForceEligible);
        }

        [Test]
        public void ProcessTick_HiddenOfficersRegisteredOutOfOrder_DiscoversInRosterOrder()
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 80);
            _game.CurrentTick++;
            Officer third = CreateDormantJedi("THIRD");
            third.RosterOrder = 30;
            Officer first = CreateDormantJedi("FIRST");
            first.RosterOrder = 10;
            Officer second = CreateDormantJedi("SECOND");
            second.RosterOrder = 20;
            foreach (Officer candidate in new[] { first, second, third })
                candidate.JediLevelVariance = 10;
            _system?.Dispose();
            _system = new JediCommands(_game, new SequenceRNG(intValues: new[] { 1, 2, 3 }));

            List<ForceDiscoveryChangedResult> results = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            CollectionAssert.AreEqual(
                new[] { first, second, third },
                results.Select(result => result.Officer)
            );
            Assert.AreEqual(11, first.ForceValue);
            Assert.AreEqual(12, second.ForceValue);
            Assert.AreEqual(13, third.ForceValue);
        }

        [Test]
        public void ProcessTick_TravelCompletedBeforeTick_ScansOnFollowingTick()
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 80);
            scanner.Movement = TestMovement.Create();
            _results.Publish(
                new GameObjectEnrouteActiveResult { GameObject = scanner, IsActive = true }
            );
            Officer candidate = CreateDormantJedi("STUDENT");
            _game.CurrentTick = 20;
            scanner.Movement = null;
            _results.Publish(new UnitArrivedResult { Unit = scanner });
            _game.CurrentTick = 21;

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsTrue(candidate.IsForceEligible);
        }

        [Test]
        public void ProcessTick_NewScanner_WaitsUntilFollowingTick()
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 80);
            Officer candidate = CreateDormantJedi("STUDENT");

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsTrue(scanner.IsDiscoveringForceUser);
            Assert.IsFalse(candidate.IsForceEligible);

            _game.CurrentTick++;
            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsTrue(candidate.IsForceEligible);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ProcessTick_OfficerInTransit_DoesNotDiscover(bool scannerInTransit)
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 120);
            Officer candidate = CreateDormantJedi("STUDENT");
            Officer moving = scannerInTransit ? scanner : candidate;
            moving.Movement = TestMovement.Create();

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsFalse(candidate.IsForceEligible);
        }

        [Test]
        public void ProcessTick_InactiveTrainer_ClearsDiscoveringState()
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 120);
            _game.CurrentTick++;
            _game.SetNodeEnabled(scanner, false);
            Officer candidate = CreateDormantJedi("STUDENT");

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsFalse(scanner.IsDiscoveringForceUser);
            Assert.IsFalse(candidate.IsForceEligible);
        }

        [Test]
        public void ObserveResults_CaptureThenReleaseInOneBatch_RestartsScanOnNextTick()
        {
            Officer trainer = CreateJediTrainer("TRAINER", forceValue: 80);
            _game.CurrentTick = 8;

            _results.Publish(
                new GameResult[]
                {
                    new OfficerCaptureChangedResult { TargetOfficer = trainer, IsCaptured = true },
                    new OfficerCaptureChangedResult { TargetOfficer = trainer },
                }
            );

            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.AreEqual(9, trainer.NextForceDiscoveryTick);
        }

        [Test]
        public void ProcessTick_EqualDueScanners_DiscoveryFollowsActivationOrder()
        {
            Officer first = CreateJediTrainer("FIRST", forceValue: 50);
            Officer second = CreateJediTrainer("SECOND", forceValue: 80);
            first.ForceValue = 80;
            _results.Publish(new ForceExperienceResult { Officer = first });
            Officer candidate = CreateDormantJedi("STUDENT");
            _game.CurrentTick = 1;

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer == candidate);

            Assert.AreSame(second, discovery.Discoverer);
        }

        [Test]
        public void ProcessTick_OverdueScanners_DiscoveryFollowsEarliestDeadline()
        {
            Officer first = CreateJediTrainer("FIRST", forceValue: 50);
            Officer second = CreateJediTrainer("SECOND", forceValue: 80);
            _game.CurrentTick = 1;
            first.ForceValue = 80;
            _results.Publish(new ForceExperienceResult { Officer = first });
            Officer candidate = CreateDormantJedi("STUDENT");
            _game.CurrentTick = 3;

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer == candidate);

            Assert.AreSame(second, discovery.Discoverer);
            Assert.AreEqual(4, first.NextForceDiscoveryTick);
            Assert.AreEqual(4, second.NextForceDiscoveryTick);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void ProcessTick_OverdueScan_RechecksCandidatesAtEachMissedDeadline(int dueTick)
        {
            Officer scanner = CreateJediTrainer("TRAINER", forceValue: 80);
            scanner.NextForceDiscoveryTick = dueTick;
            Officer dependent = CreateDormantJedi("DEPENDENT");
            dependent.RosterOrder = 1;
            Officer prerequisite = CreateDormantJedi("PREREQUISITE");
            prerequisite.RosterOrder = 2;
            dependent.ForceDiscoveryConditionals.Add(
                new IsForceEligibleConditional { OfficerInstanceID = prerequisite.InstanceID }
            );
            _game.CurrentTick = 3;

            List<ForceDiscoveryChangedResult> discovered = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Where(result => result.EventType == ForceEventType.ForceUserDiscovered)
                .ToList();

            CollectionAssert.AreEqual(
                new[] { prerequisite, dependent },
                discovered.Select(result => result.Officer)
            );
            Assert.AreEqual(4, scanner.NextForceDiscoveryTick);
        }

        [Test]
        public void ProcessTick_RecurringScan_TakesItsPlaceAfterAlreadyScheduledPeers()
        {
            CreateJediTrainer("FIRST", forceValue: 80);
            Officer second = CreateJediTrainer("SECOND", forceValue: 50);
            _game.CurrentTick = 1;
            second.ForceValue = 80;
            _results.Publish(new ForceExperienceResult { Officer = second });
            new JediTickProcessor(_system).ProcessTick(_game);
            Officer candidate = CreateDormantJedi("STUDENT");
            _game.CurrentTick = 2;

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(_system)
                .ProcessTick(_game)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer == candidate);

            Assert.AreSame(second, discovery.Discoverer);
        }

        [Test]
        public void GalaxyReplacement_PreviousOfficerChangesRank_DoesNotScheduleDiscovery()
        {
            Officer oldTrainer = CreateJediTrainer("OLD_TRAINER", forceValue: 50);

            _game.Galaxy = new GalaxyMap();
            oldTrainer.ForceValue = 80;
            _results.Publish(new ForceExperienceResult { Officer = oldTrainer });

            Assert.IsFalse(oldTrainer.IsDiscoveringForceUser);
            Assert.Zero(oldTrainer.NextForceDiscoveryTick);
            CollectionAssert.DoesNotContain(_game.RegisteredOfficers, oldTrainer);
            Assert.IsEmpty(_system.TakeDiscoveryResults());
        }

        [Test]
        public void ProcessTick_ScannerRemovedDuringEarlierScan_DoesNotRunRemovedScan()
        {
            CreateJediTrainer("FIRST", forceValue: 80);
            Officer second = CreateJediTrainer("SECOND", forceValue: 80);
            Officer newTrainer = CreateDormantJedi("NEW_TRAINER");
            newTrainer.IsJediTrainer = true;
            _results.Publish(new UnitQueuedForProductionResult { GameObject = newTrainer });
            newTrainer.JediLevel = 80;
            Officer candidate = CreateDormantJedi("STUDENT");
            candidate.ForceDiscoveryConditionals.Add(
                new BindingIncludesUnitConditional
                {
                    Binding = "$discoverer",
                    UnitInstanceID = second.InstanceID,
                }
            );
            newTrainer.JediLevelVariance = 1;
            _system.Dispose();
            _system = new JediCommands(_game, new DetachOnRoll(() => _game.DetachNode(second)));
            _game.CurrentTick = 1;

            new JediTickProcessor(_system).ProcessTick(_game);

            Assert.IsTrue(newTrainer.IsForceEligible);
            Assert.IsFalse(candidate.IsForceEligible);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_RestoredScanners_PreservesSavedOrLegacyScanOrder(bool legacySave)
        {
            Officer first = CreateJediTrainer("FIRST", forceValue: 50);
            CreateJediTrainer("SECOND", forceValue: 80);
            first.ForceValue = 80;
            _results.Publish(new ForceExperienceResult { Officer = first });
            CreateDormantJedi("STUDENT");
            GameRoot restored = RestoreDiscoveryGame(legacySave);
            restored.CurrentTick = 1;
            using JediCommands commands = new(restored, new FixedRNG());

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(commands)
                .ProcessTick(restored)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer.InstanceID == "STUDENT");

            Assert.AreEqual(legacySave ? "FIRST" : "SECOND", discovery.Discoverer.InstanceID);
        }

        [Test]
        public void ProcessTick_ScannerMovedBeforeSave_PreservesDiscoveryPriorityAfterReload()
        {
            Officer first = CreateJediTrainer("FIRST", forceValue: 80);
            Officer second = CreateJediTrainer("SECOND", forceValue: 80);
            Planet otherPlanet = new()
            {
                InstanceID = "OTHER",
                OwnerInstanceID = _alliance.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(otherPlanet, _tatooine.GetParent());
            _game.MoveNode(first, otherPlanet);
            _game.MoveNode(first, _tatooine);
            CreateDormantJedi("STUDENT");
            GameRoot restored = RestoreDiscoveryGame(false);
            restored.CurrentTick = 1;
            using JediCommands commands = new(restored, new FixedRNG());

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(commands)
                .ProcessTick(restored)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer.InstanceID == "STUDENT");

            Assert.AreEqual(second.InstanceID, restored.RegisteredOfficers[0].InstanceID);
            Assert.AreEqual(first.InstanceID, discovery.Discoverer.InstanceID);
        }

        [Test]
        public void ProcessTick_RestoredScanners_AddingScannerDoesNotLoseItsScan()
        {
            CreateJediTrainer("EXISTING", forceValue: 80);
            Officer candidate = CreateDormantJedi("STUDENT");
            candidate.ForceDiscoveryConditionals.Add(
                new BindingIncludesUnitConditional
                {
                    Binding = "$discoverer",
                    UnitInstanceID = "NEW_TRAINER",
                }
            );
            GameRoot restored = RestoreDiscoveryGame(false);
            Officer newTrainer = new()
            {
                InstanceID = "NEW_TRAINER",
                OwnerInstanceID = _alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = true,
                IsJediTrainer = true,
                ForceValue = 80,
            };
            GameResultBus results = new();
            using JediCommands commands = new(restored, new FixedRNG());
            commands.Connect(results);
            restored.AttachNode(
                newTrainer,
                restored.GetSceneNodeByInstanceID<Planet>(_tatooine.InstanceID)
            );
            results.Publish(new UnitQueuedForProductionResult { GameObject = newTrainer });
            restored.CurrentTick = 1;

            ForceDiscoveryChangedResult discovery = new JediTickProcessor(commands)
                .ProcessTick(restored)
                .OfType<ForceDiscoveryChangedResult>()
                .Single(result => result.Officer.InstanceID == candidate.InstanceID);

            Assert.AreSame(newTrainer, discovery.Discoverer);
        }

        [Test]
        public void ProcessTick_LegacySaveWithoutDeadline_StartsWithoutReplayingPastScans()
        {
            CreateJediTrainer("TRAINER", forceValue: 80);
            Officer dependent = CreateDormantJedi("DEPENDENT");
            dependent.RosterOrder = 1;
            Officer prerequisite = CreateDormantJedi("PREREQUISITE");
            prerequisite.RosterOrder = 2;
            dependent.ForceDiscoveryConditionals.Add(
                new IsForceEligibleConditional { OfficerInstanceID = prerequisite.InstanceID }
            );
            _game.CurrentTick = 1000;
            GameRoot restored = RestoreDiscoveryGame(true, omitDeadline: true);
            Officer restoredDependent = restored.GetSceneNodeByInstanceID<Officer>(
                dependent.InstanceID
            );
            Officer restoredPrerequisite = restored.GetSceneNodeByInstanceID<Officer>(
                prerequisite.InstanceID
            );
            using JediCommands commands = new(restored, new FixedRNG());

            new JediTickProcessor(commands).ProcessTick(restored);
            Assert.IsFalse(restoredPrerequisite.IsForceEligible);
            restored.CurrentTick++;
            new JediTickProcessor(commands).ProcessTick(restored);

            Assert.IsTrue(restoredPrerequisite.IsForceEligible);
            Assert.IsFalse(restoredDependent.IsForceEligible);
            restored.CurrentTick++;
            new JediTickProcessor(commands).ProcessTick(restored);
            Assert.IsTrue(restoredDependent.IsForceEligible);
        }

        /// <summary>
        /// Reloads the campaign, optionally removing queue orders to represent an older save.
        /// </summary>
        /// <param name="legacySave">Whether to omit saved insertion orders.</param>
        /// <param name="omitDeadline">Whether to omit the deadline absent from older saves.</param>
        /// <returns>The restored campaign with its runtime Force rules reconnected.</returns>
        private GameRoot RestoreDiscoveryGame(bool legacySave, bool omitDeadline = false)
        {
            XDocument document = XDocument.Parse(SerializationHelper.Serialize(_game));
            if (legacySave)
                document.Descendants(nameof(Officer.ForceDiscoveryOrder)).Remove();
            if (omitDeadline)
                document.Descendants(nameof(Officer.NextForceDiscoveryTick)).Remove();
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(document.ToString());
            restored.SetConfig(_game.Config);
            restored.RebuildSceneState();
            return restored;
        }

        /// <summary>
        /// Creates jedi trainer.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="forceValue">The force value.</param>
        /// <returns>The created jedi trainer.</returns>
        private Officer CreateJediTrainer(string id, int forceValue)
        {
            Officer officer = CreateKnownJedi(id, forceValue);
            officer.IsJediTrainer = true;
            _results.Publish(new UnitQueuedForProductionResult { GameObject = officer });
            return officer;
        }

        /// <summary>
        /// Creates known jedi.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="forceValue">The force value.</param>
        /// <returns>The created known jedi.</returns>
        private Officer CreateKnownJedi(string id, int forceValue)
        {
            Officer officer = new Officer
            {
                InstanceID = id,
                DisplayName = id,
                OwnerInstanceID = _alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = forceValue,
                ForceTrainingAdjustment = 0,
            };
            _game.AttachNode(officer, _tatooine);
            return officer;
        }

        /// <summary>
        /// Creates dormant jedi.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <returns>The created dormant jedi.</returns>
        private Officer CreateDormantJedi(string id)
        {
            Officer officer = new Officer
            {
                InstanceID = id,
                DisplayName = id,
                OwnerInstanceID = _alliance.InstanceID,
                IsForceSensitive = true,
                IsForceEligible = false,
                ForceValue = 0,
                ForceTrainingAdjustment = 0,
                JediLevel = 10,
                JediLevelVariance = 0,
            };
            _game.AttachNode(officer, _tatooine);
            return officer;
        }

        /// <summary>
        /// Runs a scene change during the Force roll that reveals a hidden officer.
        /// </summary>
        private sealed class DetachOnRoll : IRandomNumberProvider
        {
            private readonly Action _detach;

            /// <summary>
            /// Creates a random provider that detaches one scanner during the next roll.
            /// </summary>
            /// <param name="detach">The scanner removal to perform.</param>
            public DetachOnRoll(Action detach) => _detach = detach;

            /// <summary>
            /// Returns the fixed fractional roll.
            /// </summary>
            /// <returns>A fixed fractional value.</returns>
            public double NextDouble() => 0.5;

            /// <summary>
            /// Detaches the scanner while another officer is being discovered.
            /// </summary>
            /// <param name="min">The inclusive minimum value.</param>
            /// <param name="max">The exclusive maximum value.</param>
            /// <returns>The inclusive minimum value.</returns>
            public int NextInt(int min, int max)
            {
                _detach();
                return min;
            }
        }
    }
}
