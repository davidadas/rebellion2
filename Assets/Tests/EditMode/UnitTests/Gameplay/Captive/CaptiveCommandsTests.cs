using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using Rebellion.Util.Random;
using UnityEngine;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class CaptiveCommandsTests
    {
        [Test]
        public void ProcessTick_FirstEscapeDestinationRejectsOfficer_DoesNotLogWarnings()
        {
            (GameRoot game, Planet origin, Officer captive, MovementCommands movement) =
                BuildScene();
            AddRejectingEscapeFleet(game, origin, "first");
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0.0), movement);

            List<string> warnings = CaptureWarnings(() =>
                new CaptiveTickProcessor(commands).ProcessTick(game)
            );

            Assert.IsFalse(captive.IsCaptured);
            Assert.AreEqual("emp_planet", captive.GetParent().InstanceID);
            Assert.IsNotEmpty(movement.TakePendingResults().OfType<GameObjectEnrouteResult>());
            Assert.IsEmpty(warnings);
        }

        [Test]
        public void ProcessTick_AllEscapeDestinationsRejectOfficer_LogsOneFinalRejection()
        {
            (GameRoot game, Planet origin, Officer captive, MovementCommands movement) =
                BuildScene();
            game.ChangeOwnership(game.GetSceneNodeByInstanceID<Planet>("emp_planet"), "rebels");
            AddRejectingEscapeFleet(game, origin, "first");
            AddRejectingEscapeFleet(game, origin, "second");
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0.0), movement);

            List<string> warnings = CaptureWarnings(() =>
                new CaptiveTickProcessor(commands).ProcessTick(game)
            );

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.AreSame(origin, captive.GetParent());
            Assert.IsNull(captive.Movement);
            Assert.IsEmpty(movement.TakePendingResults());
            Assert.That(warnings, Has.Count.EqualTo(1));
            StringAssert.Contains("no capacity", warnings.Single());
        }

        [Test]
        public void TryCaptureOfficer_FreeOfficer_PublishesCaptureResult()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.IsCaptured = false;
            captive.CaptorInstanceID = null;
            captive.CanEscape = false;
            CaptiveCommands commands = CreateCommands(
                game,
                new SequenceRNG(intValues: new[] { 100 }),
                movement
            );
            IReadOnlyList<GameResult> published = null;
            commands.ResultsProduced += results => published = results;

            bool captured = commands.TryCaptureOfficer(
                captive,
                game.GetFactionByOwnerInstanceID(planet.OwnerInstanceID),
                canEscape: false
            );

            Assert.IsTrue(captured);
            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.IsFalse(captive.CanEscape);
            OfficerCaptureStateResult result = published
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreSame(captive, result.TargetOfficer);
            Assert.AreSame(planet, result.Context);
            Assert.AreEqual(game.CurrentTick, result.Tick);
        }

        [Test]
        public void TryReleaseOfficer_CaptiveOfficer_PublishesReleaseResult()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveCommands commands = CreateCommands(game, new ThrowingRNG(), movement);
            IReadOnlyList<GameResult> published = null;
            commands.ResultsProduced += results => published = results;

            bool released = commands.TryReleaseOfficer(captive);

            Assert.IsTrue(released);
            Assert.IsFalse(captive.IsCaptured);
            Assert.IsNull(captive.CaptorInstanceID);
            OfficerCaptureStateResult result = published
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.AreEqual("rebels", result.CaptorInstanceID);
            Assert.AreSame(planet, result.Context);
            Assert.AreEqual(game.CurrentTick, result.Tick);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TryReleaseOfficer_HeadquartersMoved_UsesFixedStartingPlanet(bool custom)
        {
            var (game, planet, captive, _) = BuildScene();
            GameConfig config = TestConfig.Create();
            config.Captive = game.Config.Captive;
            game.SetConfig(config);
            game.MoveNode(
                captive,
                game.GetOrCreatePrison(game.GetFactionByOwnerInstanceID("rebels"))
            );
            planet.TypeID = "fixed-start";
            planet.PositionX = 270;
            var nearest = new Planet
            {
                InstanceID = "nearest",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 265,
            };
            game.AttachNode(nearest, planet.GetParent());
            var headquarters = new Planet
            {
                InstanceID = "mobile-hq",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 300,
            };
            game.AttachNode(headquarters, planet.GetParent());
            var data = TestGameData.Create(game.Config);
            var setup = new GalaxyClassificationSection
            {
                FactionSetups = new List<FactionSetup>
                {
                    new()
                    {
                        FactionID = "empire",
                        StartingPlanets = new List<StartingPlanet>
                        {
                            new() { IsHeadquarters = true, PickFromRim = true },
                            new() { PlanetTypeID = planet.TypeID },
                        },
                    },
                },
            };
            if (custom)
                game.Summary.CustomSettings = new CustomGameSettings
                {
                    GenerationConfig = new GameGenerationConfig { GalaxyClassification = setup },
                };
            else
                data.GenerationConfig.GalaxyClassification = setup;
            using var session = new GameSession(game, data);
            game.GetFactionByOwnerInstanceID("empire").HQInstanceID = headquarters.InstanceID;

            Assert.IsTrue(session.GetService<CaptiveCommands>().TryReleaseOfficer(captive));

            Assert.AreSame(nearest, captive.GetParent());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TryReleaseOfficer_ReacquiredWorld_ReturnsToSamePlanetAfterReload(bool escape)
        {
            var (game, planet, captive, _) = BuildScene();
            GameConfig config = TestConfig.Create();
            config.Captive = game.Config.Captive;
            game.SetConfig(config);
            game.MoveNode(
                captive,
                game.GetOrCreatePrison(game.GetFactionByOwnerInstanceID("rebels"))
            );
            var first = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            var alternate = new Planet
            {
                InstanceID = "alternate",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 120,
            };
            game.AttachNode(alternate, planet.GetParent());
            using var liveSession = TestGameData.CreateSession(game);
            game.ChangeOwnership(first, "rebels");
            game.ChangeOwnership(first, "empire");
            GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                SerializationHelper.Serialize(game)
            );
            restored.SetConfig(game.Config.CreateCopy());
            restored.RebuildSceneState();

            using var loadedSession = TestGameData.CreateSession(restored);
            foreach (GameSession session in new[] { liveSession, loadedSession })
            {
                GameRoot world = session.Game;
                var prisoner = world.GetSceneNodeByInstanceID<Officer>(captive.InstanceID);
                var commands = CreateCommands(
                    world,
                    new FixedRNG(0),
                    session.GetService<MovementCommands>()
                );
                if (escape)
                    new CaptiveTickProcessor(commands).ProcessTick(world);
                else
                    Assert.IsTrue(commands.TryReleaseOfficer(prisoner));

                Assert.IsFalse(prisoner.IsCaptured);
                Assert.AreEqual(first.InstanceID, prisoner.ParentInstanceID);
            }
        }

        [Test]
        public void TryReleaseOfficer_PrisonerHasHome_SendsOfficerHomeAndPublishesRelease()
        {
            var (game, _, captive, movement) = BuildScene();
            OffMapLocation prison = game.GetOrCreatePrison(
                game.GetFactionByOwnerInstanceID("rebels")
            );
            game.MoveNode(captive, prison);
            var commands = CreateCommands(game, new ThrowingRNG(), movement);
            IReadOnlyList<GameResult> published = null;
            commands.ResultsProduced += results => published = results;

            Assert.IsTrue(commands.TryReleaseOfficer(captive));

            Assert.AreEqual("emp_planet", captive.GetParent().InstanceID);
            Assert.IsNotNull(captive.Movement);
            Assert.IsFalse(captive.IsCaptured);
            Assert.IsFalse(captive.CanEscape);
            Assert.IsNull(captive.CaptorInstanceID);
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
            var release = published.OfType<OfficerCaptureStateResult>().Single();
            Assert.AreSame(prison, release.Context);
            Assert.AreEqual("rebels", release.CaptorInstanceID);
            Assert.IsFalse(release.IsCaptured);
            Assert.AreEqual(1, published.OfType<GameObjectEnrouteResult>().Count());
            Assert.IsFalse(commands.TryReleaseOfficer(captive));
        }

        [Test]
        public void ProcessTick_PrisonerWithoutRoute_RetriesWhenFleetReturns()
        {
            var (game, planet, captive, movement) = BuildScene();
            game.ChangeOwnership(game.GetSceneNodeByInstanceID<Planet>("emp_planet"), "rebels");
            OffMapLocation prison = game.GetOrCreatePrison(
                game.GetFactionByOwnerInstanceID("rebels")
            );
            game.MoveNode(captive, prison);
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0), movement);
            var processor = new CaptiveTickProcessor(commands);

            Assert.IsFalse(commands.TryReleaseOfficer(captive));
            Assert.IsEmpty(processor.ProcessTick(game));
            Assert.AreSame(prison, captive.GetParent());
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.IsTrue(captive.IsCaptured);
            Assert.Greater(captive.NextEscapeAttemptTick, game.CurrentTick);

            Fleet fleet = EntityFactory.CreateFleet("return_fleet", "empire");
            game.AttachNode(fleet, planet);
            var ship = new CapitalShip
            {
                InstanceID = "return_ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            game.CurrentTick = captive.NextEscapeAttemptTick;
            var results = processor.ProcessTick(game);

            Assert.AreSame(ship, captive.GetParent());
            Assert.IsFalse(captive.IsCaptured);
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
            Assert.AreEqual(
                "rebels",
                results.OfType<OfficerCaptureStateResult>().Single().CaptorInstanceID
            );
            var arrivals = new MovementTickProcessor(movement).ProcessTick(game);
            Assert.AreEqual(1, arrivals.OfType<UnitArrivedResult>().Count());
            Assert.IsNull(captive.Movement);
            Assert.AreSame(ship, captive.GetParent());
        }

        [Test]
        public void ProcessTick_FailedPrisonEscape_KeepsCustodyAndReschedules()
        {
            var (game, _, captive, movement) = BuildScene();
            OffMapLocation prison = game.GetOrCreatePrison(
                game.GetFactionByOwnerInstanceID("rebels")
            );
            game.MoveNode(captive, prison);
            var commands = CreateCommands(game, new FixedRNG(0.99), movement);

            Assert.IsEmpty(new CaptiveTickProcessor(commands).ProcessTick(game));

            Assert.AreSame(prison, captive.GetParent());
            Assert.IsTrue(captive.IsCaptured);
            Assert.Greater(captive.NextEscapeAttemptTick, game.CurrentTick);
        }

        [Test]
        public void ProcessTick_ScriptedOffMapCaptivity_LeavesReleaseToTheEvent()
        {
            var (game, _, captive, movement) = BuildScene();
            var location = game.CreateOffMapLocation("story", "Story location");
            game.MoveNode(captive, location);
            var commands = CreateCommands(game, new ThrowingRNG(), movement);

            Assert.IsEmpty(new CaptiveTickProcessor(commands).ProcessTick(game));
            Assert.IsFalse(commands.TryReleaseOfficer(captive));
            Assert.IsTrue(captive.IsCaptured);
            Assert.AreSame(location, captive.GetParent());
        }

        [Test]
        public void ProcessTick_EscapeRollSucceeds_FreesOfficer()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(captive.IsCaptured, "Officer should be freed on successful escape");
            Assert.IsNull(captive.CaptorInstanceID, "CaptorInstanceID should be cleared");
            Assert.IsFalse(captive.CanEscape, "CanEscape should be cleared after escape");
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ProcessTick_DetectedDuringEscape_RemainsCapturedWithoutCombat(
            bool orbital,
            bool aboardFleet
        )
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.Config.ProbabilityTables.Mission.Foil = new() { [int.MinValue] = 100 };
            captive.InjuryPoints = 4;
            if (aboardFleet)
            {
                Fleet custodyFleet = EntityFactory.CreateFleet("custody-fleet", "rebels");
                CapitalShip custodyShip = new CapitalShip
                {
                    InstanceID = "custody-ship",
                    OwnerInstanceID = "rebels",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(custodyFleet, planet);
                game.AttachNode(custodyShip, custodyFleet);
                game.MoveNode(captive, custodyShip);
            }
            ISceneNode originalParent = captive.GetParent();
            if (orbital)
            {
                Fleet fleet = EntityFactory.CreateFleet("detector-fleet", "rebels");
                CapitalShip ship = new CapitalShip
                {
                    InstanceID = "detector-ship",
                    OwnerInstanceID = "rebels",
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                game.AttachNode(fleet, planet);
                game.AttachNode(ship, fleet);
            }
            else
            {
                Regiment regiment = EntityFactory.CreateRegiment("detector", "rebels");
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(regiment, planet);
            }
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(commands).ProcessTick(
                game
            );

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.AreSame(originalParent, captive.GetParent());
            Assert.IsFalse(captive.IsKilled);
            Assert.AreEqual(4, captive.InjuryPoints);
            Assert.IsNull(captive.Movement);
            Assert.AreEqual(101, captive.NextEscapeAttemptTick);
            Assert.IsEmpty(results);
            Assert.IsEmpty(movement.TakePendingResults());
        }

        [TestCase(0.75, false)]
        [TestCase(0.25, true)]
        public void ProcessTick_OrbitalDetectionAfterSurface_RequiresAvoidance(
            double orbitalRoll,
            bool remainsCaptured
        )
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.Config.ProbabilityTables.Mission.Foil = new() { [int.MinValue] = 50 };
            Regiment regiment = EntityFactory.CreateRegiment("detector", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, planet);
            Fleet fleet = EntityFactory.CreateFleet("detector-fleet", "rebels");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "detector-ship",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            CaptiveCommands commands = CreateCommands(
                game,
                new SequenceRNG(doubleValues: new[] { 0.0, 0.75, orbitalRoll }),
                movement
            );

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(commands).ProcessTick(
                game
            );

            Assert.AreEqual(remainsCaptured, captive.IsCaptured);
            Assert.IsFalse(captive.IsKilled);
            if (remainsCaptured)
            {
                Assert.AreSame(planet, captive.GetParent());
                Assert.IsNull(captive.Movement);
                Assert.IsEmpty(results);
            }
            else
            {
                Assert.IsNotNull(captive.Movement);
                Assert.IsFalse(captive.Movement.ResolveEncounterOnArrival);
                Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
            }
        }

        [Test]
        public void ProcessTick_SecondSurfaceDetectorFindsPrisoner_RemainsCaptured()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.Config.ProbabilityTables.Mission.Foil = new() { [int.MinValue] = 50 };
            foreach (string id in new[] { "first", "second" })
            {
                Regiment regiment = EntityFactory.CreateRegiment(id, "rebels");
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(regiment, planet);
            }
            CaptiveCommands commands = CreateCommands(
                game,
                new SequenceRNG(doubleValues: new[] { 0.0, 0.75, 0.25 }),
                movement
            );

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(commands).ProcessTick(
                game
            );

            Assert.IsTrue(captive.IsCaptured);
            Assert.IsFalse(captive.IsKilled);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_OrbitalFighterDetectsPrisoner_RemainsCaptured()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.SetBaseRating(SkillRating.Espionage, 150);
            game.Config.ProbabilityTables.Mission.Foil = new()
            {
                [int.MinValue] = 100,
                [0] = 0,
                [40] = 50,
            };
            Fleet fleet = EntityFactory.CreateFleet("detector-fleet", "rebels");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "detector-ship",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
                StarfighterCapacity = 1,
                DetectionRating = 150,
            };
            Starfighter fighter = EntityFactory.CreateStarfighter("detector-fighter", "rebels");
            fighter.ManufacturingStatus = ManufacturingStatus.Complete;
            fighter.DetectionRating = 100;
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(fighter, ship);
            CaptiveCommands commands = CreateCommands(
                game,
                new SequenceRNG(doubleValues: new[] { 0.0, 0.25 }),
                movement
            );

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(commands).ProcessTick(
                game
            );

            Assert.IsTrue(captive.IsCaptured);
            Assert.IsFalse(captive.IsKilled);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_MultipleEscapeDestinations_StopsAfterAcceptedMove()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            PlanetSector sector = planet.GetParentOfType<PlanetSector>();
            Planet alternateDestination = new Planet
            {
                InstanceID = "alternate_empire_planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 200,
                PositionY = 0,
            };
            game.AttachNode(alternateDestination, sector);
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0.0), movement);
            int transitRejections = 0;
            Application.LogCallback handler = (condition, _, _) =>
            {
                if (condition.Contains("already in transit", StringComparison.Ordinal))
                    transitRejections++;
            };
            Application.logMessageReceived += handler;

            try
            {
                new CaptiveTickProcessor(commands).ProcessTick(game);
            }
            finally
            {
                Application.logMessageReceived -= handler;
            }

            Assert.AreEqual(0, transitRejections);
            Assert.AreEqual("emp_planet", captive.GetParent()?.InstanceID);
            Assert.IsNotNull(captive.Movement);
        }

        [Test]
        public void ProcessTick_UnscheduledCaptive_SchedulesEscapeAttempt()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            captive.NextEscapeAttemptTick = 0;
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual(101, captive.NextEscapeAttemptTick);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_UnscheduledCaptiveUsesMaximumRoll_SchedulesMaximumInterval()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            captive.NextEscapeAttemptTick = 0;
            CaptiveCommands system = CreateCommands(game, new MaximumRNG(), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.AreEqual(1101, captive.NextEscapeAttemptTick);
        }

        [Test]
        public void ProcessTick_EscapeAttemptNotDue_SkipsEscapeRoll()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            captive.NextEscapeAttemptTick = 100;
            CaptiveCommands system = CreateCommands(game, new ThrowingRNG(), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured);
            Assert.IsEmpty(results);
        }

        [Test]
        public void ProcessTick_CaptivesWithDifferentSchedules_EvaluatesOnlyDueCaptive()
        {
            (GameRoot game, Planet planet, Officer dueCaptive, MovementCommands movement) =
                BuildScene();
            Officer waitingCaptive = EntityFactory.CreateOfficer("waiting", "empire");
            waitingCaptive.IsCaptured = true;
            waitingCaptive.CaptorInstanceID = "rebels";
            waitingCaptive.CanEscape = true;
            waitingCaptive.NextEscapeAttemptTick = game.CurrentTick + 10;
            game.AttachNode(waitingCaptive, planet);
            dueCaptive.NextEscapeAttemptTick = game.CurrentTick;
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(dueCaptive.IsCaptured);
            Assert.IsTrue(waitingCaptive.IsCaptured);
            Assert.AreEqual(game.CurrentTick + 10, waitingCaptive.NextEscapeAttemptTick);
            Assert.AreEqual(1, results.Count);
        }

        [Test]
        public void ProcessTick_EscapeRollFails_ReschedulesEscapeAttempt()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            captive.NextEscapeAttemptTick = game.CurrentTick;
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.99), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.AreEqual(101, captive.NextEscapeAttemptTick);
        }

        [TestCase(30, false)]
        [TestCase(-30, true)]
        public void ProcessTick_EscapeChanceTrait_AdjustsTheEscapeRoll(
            int points,
            bool remainsCaptured
        )
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            game.Config.Captive.EscapeTable = new() { [int.MinValue] = 50 };
            OfficerTraitDefinition trait = new()
            {
                ID = "escape",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.EscapeChance, Amount = points },
                },
            };
            captive.BindTraitDefinitions(
                new Dictionary<string, OfficerTraitDefinition> { [trait.ID] = trait }
            );
            captive.Traits.Add(trait.ID);
            captive.NextEscapeAttemptTick = game.CurrentTick;
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.6), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.AreEqual(remainsCaptured, captive.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedEscape_RollsEscapeBeforeNextInterval()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.Config.ProbabilityTables.Mission.Foil = new() { [int.MinValue] = 100 };
            Regiment regiment = EntityFactory.CreateRegiment("detector", "rebels");
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, planet);
            FixedRandomProvider random = new(new[] { 0.99, 0.25, 0.75 });
            CaptiveCommands commands = CreateCommands(game, random, movement);

            new CaptiveTickProcessor(commands).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual(351, captive.NextEscapeAttemptTick);
            Assert.AreEqual(0.75, random.NextDouble());
        }

        [Test]
        public void ProcessTick_OverdueEscape_AdvancesFromPreviousDueTick()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            game.CurrentTick = 20;
            captive.NextEscapeAttemptTick = 10;
            CaptiveCommands commands = CreateCommands(game, new FixedRNG(0.99), movement);

            new CaptiveTickProcessor(commands).ProcessTick(game);

            Assert.AreEqual(110, captive.NextEscapeAttemptTick);
        }

        [Test]
        public void ProcessTick_SuccessfulEscape_ConsumesIntervalRollWithoutRearmingTimer()
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            FixedRandomProvider random = new(new[] { 0.0, 0.25, 0.75 });
            CaptiveCommands commands = CreateCommands(game, random, movement);

            new CaptiveTickProcessor(commands).ProcessTick(game);

            Assert.IsFalse(captive.IsCaptured);
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
            Assert.AreEqual(0.75, random.NextDouble());
        }

        [Test]
        public void ProcessTick_EscapeRollFails_StaysCaptured()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.99), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured, "Officer should remain captured when escape fails");
        }

        [Test]
        public void ProcessTick_EscapeSucceeds_EmitsCaptureStateResult()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            OfficerCaptureStateResult result = results
                .OfType<OfficerCaptureStateResult>()
                .FirstOrDefault();
            Assert.IsNotNull(result, "Should emit OfficerCaptureStateResult");
            Assert.IsFalse(
                result.IsCaptured,
                "Result should indicate officer is no longer captured"
            );
            Assert.AreEqual(
                "rebels",
                result.CaptorInstanceID,
                "Result should retain the faction that lost custody"
            );
        }

        [Test]
        public void ProcessTick_EscapeSucceedsWithoutFriendlyDestination_RemainsCaptured()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet friendlyPlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.ChangeOwnership(friendlyPlanet, "rebels");
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.IsTrue(captive.CanEscape);
            Assert.AreSame(planet, captive.GetParent());
            Assert.IsNull(captive.Movement);
            Assert.IsEmpty(results.OfType<OfficerCaptureStateResult>());
        }

        [Test]
        public void ProcessTick_EscapeSucceedsWithFriendlyFleet_MovesOfficerToFleet()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet friendlyPlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.ChangeOwnership(friendlyPlanet, "rebels");
            Fleet fleet = EntityFactory.CreateFleet("friendly_fleet", "empire");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "friendly_ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(captive.IsCaptured);
            Assert.IsNull(captive.CaptorInstanceID);
            Assert.IsFalse(captive.CanEscape);
            Assert.AreSame(ship, captive.GetParent());
            Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
        }

        [Test]
        public void ProcessTick_FriendlyFleetFirstShipUnavailable_MovesOfficerToOperationalShip()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet friendlyPlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.ChangeOwnership(friendlyPlanet, "rebels");
            Fleet fleet = EntityFactory.CreateFleet("friendly_fleet", "empire");
            CapitalShip unavailableShip = new CapitalShip
            {
                InstanceID = "unavailable_ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            CapitalShip operationalShip = new CapitalShip
            {
                InstanceID = "operational_ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(unavailableShip, fleet);
            game.AttachNode(operationalShip, fleet);
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(captive.IsCaptured);
            Assert.AreSame(operationalShip, captive.GetParent());
            Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
        }

        [Test]
        public void ProcessTick_CanEscapeFalse_SkipsEscapeAttempt()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.CanEscape = false;

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured, "Officer with CanEscape=false should not escape");
        }

        [Test]
        public void ProcessTick_KilledOfficer_SkipsEscapeAttempt()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.IsKilled = true;

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured, "Killed officer should not attempt escape");
        }

        [Test]
        public void ProcessTick_StrongGarrison_LowerEscapeChance()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();

            Officer guard = EntityFactory.CreateOfficer("guard", "rebels");
            guard.SetBaseRating(SkillRating.Combat, 100);
            game.AttachNode(guard, planet);

            for (int i = 0; i < 10; i++)
            {
                Regiment regiment = new Regiment
                {
                    InstanceID = $"r{i}",
                    OwnerInstanceID = "rebels",
                    DefenseRating = 10,
                };
                game.AttachNode(regiment, planet);
            }

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.5), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(
                captive.IsCaptured,
                "Officer should not escape with strong garrison and moderate roll"
            );
        }

        [Test]
        public void ProcessTick_NoGarrison_HigherEscapeChance()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.SetBaseRating(SkillRating.Espionage, 80);
            captive.SetBaseRating(SkillRating.Combat, 80);

            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.2), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(
                captive.IsCaptured,
                "High-skill officer on ungarrisoned planet should escape with moderate roll"
            );
        }

        [Test]
        public void ProcessTick_CaptiveAboardFleet_UsesCaptorFleetGuards()
        {
            (
                GameRoot game,
                Planet _,
                Officer captive,
                Fleet _,
                CapitalShip ship,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            captive.SetBaseRating(SkillRating.Espionage, 40);
            captive.SetBaseRating(SkillRating.Combat, 40);
            Officer guard = EntityFactory.CreateOfficer("guard", "rebels");
            guard.SetBaseRating(SkillRating.Combat, 100);
            game.AttachNode(guard, ship);
            for (int index = 0; index < 10; index++)
            {
                Regiment regiment = EntityFactory.CreateRegiment($"guard-{index}", "rebels");
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(regiment, ship);
            }
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.2), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreSame(ship, captive.GetParent());
        }

        [Test]
        public void ProcessTick_CaptiveAboardFleet_IgnoresPlanetGarrison()
        {
            (
                GameRoot game,
                Planet planet,
                Officer captive,
                Fleet _,
                CapitalShip ship,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            captive.SetBaseRating(SkillRating.Espionage, 40);
            captive.SetBaseRating(SkillRating.Combat, 40);
            Officer planetGuard = EntityFactory.CreateOfficer("planet-guard", "empire");
            planetGuard.SetBaseRating(SkillRating.Combat, 100);
            game.AttachNode(planetGuard, planet);
            for (int index = 0; index < 10; index++)
            {
                Regiment regiment = EntityFactory.CreateRegiment(
                    $"planet-regiment-{index}",
                    "empire"
                );
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(regiment, planet);
            }
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.2), movement);

            new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsFalse(captive.IsCaptured);
            Assert.AreEqual("empire", captive.GetParentOfType<Planet>()?.OwnerInstanceID);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void ProcessTick_SuccessfulTransitAttempt_WaitsForArrivalWithoutFurtherRolls(
            int carrierType
        )
        {
            (
                GameRoot game,
                Planet _,
                Officer captive,
                Fleet fleet,
                CapitalShip ship,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            IMovable carrier = carrierType switch
            {
                0 => captive,
                1 => ship,
                _ => fleet,
            };
            carrier.Movement = TestMovement.Create(transitTicks: 200);
            CaptiveCommands system = CreateCommands(game, new FixedRNG(0.0), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(system).ProcessTick(game);

            Assert.IsTrue(captive.HasPendingEscapeAttempt);
            Assert.IsTrue(captive.IsCaptured);
            Assert.AreSame(ship, captive.GetParent());
            Assert.IsEmpty(results);
            game.CurrentTick += 150;
            CaptiveCommands waiting = CreateCommands(game, new ThrowingRNG(), movement);

            Assert.IsEmpty(new CaptiveTickProcessor(waiting).ProcessTick(game));
            Assert.IsTrue(captive.HasPendingEscapeAttempt);
            Assert.IsTrue(captive.IsCaptured);
        }

        [Test]
        public void ProcessTick_FailedTransitAttempt_ContinuesScheduledAttempts()
        {
            (
                GameRoot game,
                Planet _,
                Officer captive,
                Fleet fleet,
                CapitalShip _,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            fleet.Movement = TestMovement.Create(transitTicks: 200);
            CaptiveCommands failed = CreateCommands(game, new FixedRNG(0.99), movement);

            new CaptiveTickProcessor(failed).ProcessTick(game);

            Assert.IsFalse(captive.HasPendingEscapeAttempt);
            Assert.AreEqual(101, captive.NextEscapeAttemptTick);
            game.CurrentTick = 101;
            CaptiveCommands succeeded = CreateCommands(game, new FixedRNG(0), movement);

            new CaptiveTickProcessor(succeeded).ProcessTick(game);

            Assert.IsTrue(captive.HasPendingEscapeAttempt);
            Assert.IsTrue(captive.IsCaptured);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_DeferredArrival_ResolvesDetectionWithoutRepeatingEscapeRoll(
            bool detected
        )
        {
            (
                GameRoot game,
                Planet planet,
                Officer captive,
                Fleet fleet,
                CapitalShip ship,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            fleet.Movement = TestMovement.Create(transitTicks: 200);
            new CaptiveTickProcessor(CreateCommands(game, new FixedRNG(0), movement)).ProcessTick(
                game
            );
            Assert.IsTrue(captive.HasPendingEscapeAttempt);
            game.CurrentTick = 200;
            fleet.Movement = null;
            captive.InjuryPoints = 4;
            game.Config.Captive.EscapeTable = new() { [int.MinValue] = 0 };
            game.Config.ProbabilityTables.Mission.Foil = new()
            {
                [int.MinValue] = detected ? 100 : 0,
            };
            CaptiveCommands arrival = CreateCommands(game, new FixedRNG(0.5), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(arrival).ProcessTick(game);

            Assert.IsFalse(captive.HasPendingEscapeAttempt);
            Assert.AreEqual(detected, captive.IsCaptured);
            Assert.IsFalse(captive.IsKilled);
            Assert.AreEqual(4, captive.InjuryPoints);
            if (detected)
            {
                Assert.AreSame(ship, captive.GetParent());
                Assert.AreEqual(300, captive.NextEscapeAttemptTick);
                Assert.IsEmpty(results);
                Assert.IsEmpty(movement.TakePendingResults());
            }
            else
            {
                Assert.AreSame(planet, captive.GetParent());
                Assert.AreEqual(0, captive.NextEscapeAttemptTick);
                Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessTick_InvalidPendingAttempt_ClearsDeferredState(bool killed)
        {
            (GameRoot game, Planet _, Officer captive, MovementCommands movement) = BuildScene();
            captive.HasPendingEscapeAttempt = true;
            captive.IsKilled = killed;
            captive.CanEscape = killed;
            CaptiveCommands commands = CreateCommands(game, new ThrowingRNG(), movement);

            IReadOnlyList<GameResult> results = new CaptiveTickProcessor(commands).ProcessTick(
                game
            );

            Assert.IsFalse(captive.HasPendingEscapeAttempt);
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
            Assert.IsEmpty(results);
        }

        [Test]
        public void TryReleaseOfficer_OfficerAlreadyMoving_PreservesMovement()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            MovementState transfer = TestMovement.Create(transitTicks: 5);
            captive.Movement = transfer;
            captive.HasPendingEscapeAttempt = true;
            CaptiveCommands commands = CreateCommands(game, new ThrowingRNG(), movement);

            commands.TryReleaseOfficer(captive);

            Assert.AreSame(transfer, captive.Movement);
            Assert.IsFalse(captive.HasPendingEscapeAttempt);
        }

        [Test]
        public void TryReleaseOfficer_CaptiveReleased_PreservesLoyalty()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveCommands commands = CreateCommands(game, new ThrowingRNG(), movement);

            commands.TryReleaseOfficer(captive);

            Assert.AreEqual(80, captive.Loyalty);
        }

        /// <summary>
        /// Creates custody operations with the supplied movement and random providers.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="provider">The provider.</param>
        /// <param name="movement">The movement.</param>
        /// <returns>The custody operations for the test game.</returns>
        private static CaptiveCommands CreateCommands(
            GameRoot game,
            IRandomNumberProvider provider,
            MovementCommands movement
        )
        {
            return new CaptiveCommands(game, provider, movement);
        }

        /// <summary>
        /// Adds an eligible escape fleet whose container refuses personnel.
        /// </summary>
        /// <param name="game">The active scene.</param>
        /// <param name="planet">The fleet's location.</param>
        /// <param name="id">The fleet identifier.</param>
        private static void AddRejectingEscapeFleet(GameRoot game, Planet planet, string id)
        {
            Fleet fleet = EntityFactory.CreateFleet(id, "empire");
            CapitalShip ship = new RejectingCapitalShip
            {
                InstanceID = id + "-ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            Assert.IsTrue(fleet.HasOperationalCapitalShips());
        }

        /// <summary>
        /// Captures warning messages emitted by the supplied operation.
        /// </summary>
        /// <param name="action">The operation exercised with warnings enabled.</param>
        /// <returns>The warning messages emitted while the operation runs.</returns>
        private static List<string> CaptureWarnings(Action action)
        {
            List<string> warnings = new();
            GameLogger.LogLevel originalLevel = GameLogger.MinimumLevel;
            GameLogger.SetMinimumLevel(GameLogger.LogLevel.Warning);
            Application.LogCallback handler = (message, _, type) =>
            {
                if (type == LogType.Warning)
                    warnings.Add(message);
            };
            Application.logMessageReceived += handler;
            try
            {
                action();
            }
            finally
            {
                Application.logMessageReceived -= handler;
                GameLogger.SetMinimumLevel(originalLevel);
            }
            return warnings;
        }

        private sealed class RejectingCapitalShip : CapitalShip
        {
            /// <summary>
            /// Refuses personnel so escape must consider its next destination.
            /// </summary>
            /// <param name="child">The proposed occupant.</param>
            /// <returns>False for officers, otherwise the ordinary capacity decision.</returns>
            public override bool CanAcceptChild(ISceneNode child) =>
                child is not Officer && base.CanAcceptChild(child);
        }

        /// <summary>
        /// Builds scene.
        /// </summary>
        /// <returns>The constructed scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer captive,
            MovementCommands movement
        ) BuildScene()
        {
            GameConfig config = new GameConfig();
            config.Movement.DistanceDivisor = 5;
            config.Captive = new GameConfig.CaptiveConfig
            {
                EscapeAttemptInterval = new GameConfig.TickRangeConfig
                {
                    Minimum = 100,
                    Maximum = 1100,
                },
                EscapeTable = new Dictionary<int, int>
                {
                    { -50, 1 },
                    { -49, 2 },
                    { -31, 3 },
                    { -11, 5 },
                    { 10, 10 },
                    { 20, 15 },
                    { 30, 20 },
                    { 40, 25 },
                    { 50, 30 },
                },
            };
            GameRoot game = TestGame.Create(config);
            game.CurrentTick = 1;
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });

            PlanetSector planetSector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(planetSector, game.Galaxy);

            Planet empirePlanet = new Planet
            {
                InstanceID = "emp_planet",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(empirePlanet, planetSector);

            Planet rebelPlanet = new Planet
            {
                InstanceID = "reb_planet",
                OwnerInstanceID = "rebels",
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(rebelPlanet, planetSector);

            Officer captive = EntityFactory.CreateOfficer(
                "captive",
                "empire",
                canBetray: false,
                loyalty: 80
            );
            captive.IsCaptured = true;
            captive.CaptorInstanceID = "rebels";
            captive.CanEscape = true;
            captive.NextEscapeAttemptTick = game.CurrentTick;
            game.AttachNode(captive, rebelPlanet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FleetCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            return (game, rebelPlanet, captive, movement);
        }

        /// <summary>
        /// Builds fleet custody scene.
        /// </summary>
        /// <returns>The constructed fleet custody scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer captive,
            Fleet fleet,
            CapitalShip ship,
            MovementCommands movement
        ) BuildFleetCustodyScene()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.ChangeOwnership(planet, "empire");
            Fleet fleet = EntityFactory.CreateFleet("fleet", "rebels");
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = "rebels",
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 10,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.MoveNode(captive, ship);
            return (game, planet, captive, fleet, ship, movement);
        }
    }
}
