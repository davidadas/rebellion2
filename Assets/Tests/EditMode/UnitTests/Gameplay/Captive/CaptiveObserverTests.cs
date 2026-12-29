using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class CaptiveObserverTests
    {
        [Test]
        public void HandleResults_DuplicateCaptureInBatch_RetainsFirstObservation()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(
                game,
                system,
                new[] { CaptureResult(captive, planet, 4), CaptureResult(captive, planet, 9) }
            );

            Assert.AreEqual(4, GetOfficerOwnerSnapshot(game, captive, planet).TickCaptured);
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(1, true)]
        public void HandleResults_PendingEscapeArrival_RequiresCompletedTransit(
            int carrierType,
            bool stillTravelling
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
            captive.HasPendingEscapeAttempt = true;
            captive.NextEscapeAttemptTick = 101;
            if (stillTravelling)
                fleet.Movement = TestMovement.Create(transitTicks: 10);
            IGameEntity arrivalUnit = carrierType switch
            {
                0 => captive,
                1 => ship,
                _ => fleet,
            };
            CaptiveObserver observer = CreateObserver(game, movement);
            UnitArrivedResult arrival = new() { Unit = arrivalUnit, Destination = planet };

            List<GameResult> results = observer.HandleResults(new[] { arrival, arrival });

            Assert.AreEqual(stillTravelling, captive.HasPendingEscapeAttempt);
            Assert.AreEqual(stillTravelling, captive.IsCaptured);
            Assert.AreEqual(stillTravelling ? 101 : 0, captive.NextEscapeAttemptTick);
            Assert.AreEqual(stillTravelling ? 0 : 1, results.Count);
        }

        [Test]
        public void HandleResults_ArrivalWithoutRefuge_PreservesNextScheduledAttempt()
        {
            var (game, planet, captive, fleet, _, movement) = BuildFleetCustodyScene();
            game.ChangeOwnership(planet, "rebels");
            game.ChangeOwnership(game.GetSceneNodeByInstanceID<Planet>("emp_planet"), "rebels");
            captive.HasPendingEscapeAttempt = true;
            captive.NextEscapeAttemptTick = 101;
            using CaptiveObserver observer = CreateObserver(game, movement);
            UnitArrivedResult arrival = new() { Unit = fleet, Destination = planet };

            List<GameResult> results = observer.HandleResults(new[] { arrival, arrival });

            Assert.IsEmpty(results);
            Assert.IsTrue(captive.IsCaptured);
            Assert.IsFalse(captive.HasPendingEscapeAttempt);
            Assert.AreEqual(101, captive.NextEscapeAttemptTick);
        }

        [Test]
        public void Connect_PlacementEndsFleetJourney_ResolvesEscapeBeforeAnotherDeparture()
        {
            var (game, planet, captive, fleet, _, movement) = BuildFleetCustodyScene();
            fleet.Movement = TestMovement.Create(transitTicks: 20);
            captive.HasPendingEscapeAttempt = true;
            captive.NextEscapeAttemptTick = 101;
            GameResultBus bus = new();
            using CaptiveObserver observer = CreateObserver(game, movement);
            observer.Connect(bus);
            List<GameResult> placements = new();
            Assert.IsTrue(movement.TryPlaceUnits(new() { fleet }, new[] { planet }, placements));
            Assert.IsNull(fleet.Movement);

            List<GameResult> results = bus.Publish(placements);

            Assert.IsFalse(captive.IsCaptured);
            Assert.AreSame(planet, captive.GetParent());
            Assert.AreEqual(1, results.OfType<OfficerCaptureStateResult>().Count());
        }

        [Test]
        public void HandleResults_CaptureInSeparateBatches_RefreshesObservation()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveObserver system = CreateObserver(game, movement);
            HandleResults(game, system, new[] { CaptureResult(captive, planet, 4) });

            HandleResults(game, system, new[] { CaptureResult(captive, planet, 9) });

            Assert.AreEqual(9, GetOfficerOwnerSnapshot(game, captive, planet).TickCaptured);
        }

        [Test]
        public void HandleResults_ReleaseBetweenDuplicateCaptures_LeavesScheduleCleared()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            captive.NextEscapeAttemptTick = 0;
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(
                game,
                system,
                new[]
                {
                    CaptureResult(captive, planet),
                    new OfficerCaptureStateResult { TargetOfficer = captive, IsCaptured = false },
                    CaptureResult(captive, planet),
                }
            );

            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_MissingOwnerOnFreeOfficer_DoesNotThrow(bool capturedResult)
        {
            (GameRoot game, _, Officer captive, MovementCommands movement) = BuildScene();
            captive.OwnerInstanceID = "missing";
            captive.IsCaptured = false;
            CaptiveObserver system = CreateObserver(game, movement);

            Assert.DoesNotThrow(() =>
                HandleResults(
                    game,
                    system,
                    new[]
                    {
                        new OfficerCaptureStateResult
                        {
                            TargetOfficer = captive,
                            IsCaptured = capturedResult,
                        },
                    }
                )
            );
        }

        [Test]
        public void HandleResults_NullCaptureBatch_ReturnsNoReactions()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveObserver system = CreateObserver(game, movement);

            Assert.IsEmpty(
                HandleResults(game, system, (IReadOnlyList<OfficerCaptureStateResult>)null)
            );
        }

        [Test]
        public void HandleResults_OwnershipChangeFromEarlierTick_PreservesReleaseTick()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.CurrentTick = 20;
            CaptiveObserver system = CreateObserver(game, movement);

            List<GameResult> results = HandleResults(
                game,
                system,
                new[]
                {
                    new PlanetOwnershipChangedResult
                    {
                        Planet = planet,
                        NewOwner = game.GetFactionByOwnerInstanceID(captive.OwnerInstanceID),
                        Tick = 4,
                    },
                }
            );

            Assert.AreEqual(4, results.OfType<OfficerCaptureStateResult>().Single().Tick);
        }

        [Test]
        public void HandleResults_CaptureAtCaptorPlanet_RecordsImmediateCustody()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, planet) });

            Assert.AreSame(planet, captive.GetParent());
            Assert.IsNull(captive.Movement);
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, planet);
            Officer observed = snapshot.Officers.Single(officer =>
                officer.InstanceID == captive.InstanceID
            );
            Assert.AreNotSame(captive, observed);
            Assert.IsTrue(observed.IsCaptured);
            Assert.IsNull(observed.Movement);
        }

        [Test]
        public void HandleResults_CaptorPreviouslyObservedOfficerElsewhere_ReplacesOldLocation()
        {
            (GameRoot game, Planet custodyPlanet, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet previousPlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            PlanetSector sector = previousPlanet.GetParentOfType<PlanetSector>();
            Faction captor = game.GetFactionByOwnerInstanceID(captive.CaptorInstanceID);
            captive.IsCaptured = false;
            captive.CaptorInstanceID = null;
            game.MoveNode(captive, previousPlanet);
            FogOfWarCommands fogOfWar = new FogOfWarCommands(game);
            game.CurrentTick = 1;
            fogOfWar.ObservePlanet(captor, previousPlanet);
            captive.IsCaptured = true;
            captive.CaptorInstanceID = captor.InstanceID;
            CaptiveObserver observer = new CaptiveObserver(
                game,
                movement,
                new MovementQueries(game),
                new CaptiveCommands(game, game.Random, movement)
            );

            HandleResults(game, observer, new[] { CaptureResult(captive, previousPlanet, 2) });

            PlanetSnapshot previousSnapshot = captor.Fog.Snapshots[sector.InstanceID].Planets[
                previousPlanet.InstanceID
            ];
            PlanetSnapshot custodySnapshot = captor.Fog.Snapshots[sector.InstanceID].Planets[
                custodyPlanet.InstanceID
            ];
            Assert.IsFalse(
                previousSnapshot.Officers.Any(officer => officer.InstanceID == captive.InstanceID)
            );
            Assert.AreEqual(
                1,
                custodySnapshot.Officers.Count(officer => officer.InstanceID == captive.InstanceID)
            );
            Assert.AreEqual(
                custodyPlanet.InstanceID,
                captor.Fog.EntityLastSeenAt[captive.InstanceID]
            );
        }

        [Test]
        public void HandleResults_CaptureInsideForeignContainerAtCaptorPlanet_MovesToPlanet()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            StubMission mission = new StubMission
            {
                InstanceID = "mission",
                OwnerInstanceID = captive.OwnerInstanceID,
            };
            game.AttachNode(mission, planet);
            game.MoveNode(captive, mission);
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, planet) });

            Assert.AreSame(planet, captive.GetParent());
            Assert.IsNull(captive.Movement);
        }

        [Test]
        public void HandleResults_CaptureByShipAwayFromCaptorPlanet_BoardsCapturingShip()
        {
            (
                GameRoot game,
                Planet capturePlanet,
                Officer captive,
                Fleet fleet,
                CapitalShip ship,
                MovementCommands movement
            ) = BuildFleetCustodyScene();
            game.MoveNode(captive, capturePlanet);
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(
                game,
                system,
                new[] { CaptureResult(captive, capturePlanet, capturingUnit: ship) }
            );

            Assert.AreSame(ship, captive.GetParent());
            Assert.IsNull(captive.Movement);
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, capturePlanet);
            Officer observed = snapshot
                .Fleets.Single(candidate => candidate.InstanceID == fleet.InstanceID)
                .GetChildren<CapitalShip>()
                .Single(candidate => candidate.InstanceID == ship.InstanceID)
                .GetChildren<Officer>()
                .Single(candidate => candidate.InstanceID == captive.InstanceID);
            Assert.IsTrue(observed.IsCaptured);

            Planet destination = new Planet
            {
                InstanceID = "captor-destination",
                OwnerInstanceID = captive.CaptorInstanceID,
                IsColonized = true,
                PositionX = 200,
                PositionY = 0,
            };
            game.AttachNode(destination, capturePlanet.GetParent());

            movement.RequestMove(fleet, destination);

            Assert.AreSame(destination, fleet.GetParent());
            Assert.AreSame(ship, captive.GetParent());
            Assert.AreSame(fleet.Movement, ((IMovable)captive).GetTransitMovement());
            Assert.AreEqual(
                capturePlanet.InstanceID,
                game.GetFactionByOwnerInstanceID(captive.OwnerInstanceID).Fog.EntityLastSeenAt[
                    captive.InstanceID
                ]
            );
        }

        [Test]
        public void HandleResults_CaptureWithoutPhysicalCaptor_PlacesAtCustodyDestination()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.MoveNode(captive, capturePlanet);
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, capturePlanet) });

            Assert.AreSame(destination, captive.GetParent());
            Assert.AreEqual(captive.CaptorInstanceID, destination.OwnerInstanceID);
            Assert.IsNull(captive.Movement);
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, destination);
            Officer observed = snapshot.Officers.Single(officer =>
                officer.InstanceID == captive.InstanceID
            );
            Assert.IsTrue(observed.IsCaptured);
            Assert.IsNull(observed.Movement);
            Assert.AreEqual(
                destination.InstanceID,
                game.GetFactionByOwnerInstanceID(captive.OwnerInstanceID).Fog.EntityLastSeenAt[
                    captive.InstanceID
                ]
            );
        }

        [Test]
        public void HandleResults_CaptureAtUncolonizedCaptorPlanet_UsesFallbackDestination()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.MoveNode(captive, capturePlanet);
            capturePlanet.OwnerInstanceID = captive.CaptorInstanceID;
            capturePlanet.IsColonized = false;
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, capturePlanet) });

            Assert.AreSame(destination, captive.GetParent());
            Assert.IsNull(captive.Movement);
        }

        [Test]
        public void HandleResults_CaptureByOfficerAwayFromCaptorPlanet_MovesWithEscort()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            Officer escort = EntityFactory.CreateOfficer("captor", captive.CaptorInstanceID);
            StubMission mission = new StubMission
            {
                InstanceID = "captor-mission",
                OwnerInstanceID = captive.CaptorInstanceID,
            };
            game.AttachNode(mission, capturePlanet);
            game.AttachNode(escort, mission);
            game.MoveNode(captive, capturePlanet);
            CaptiveObserver system = CreateObserver(game, movement);

            List<GameResult> results = HandleResults(
                game,
                system,
                new[] { CaptureResult(captive, capturePlanet, capturingUnit: escort) }
            );

            Assert.AreSame(destination, escort.GetParent());
            Assert.AreSame(destination, captive.GetParent());
            Assert.IsNotNull(escort.Movement);
            Assert.IsNotNull(captive.Movement);
            Assert.AreEqual(escort.Movement.MovementGroupID, captive.Movement.MovementGroupID);
            Assert.IsTrue(
                results
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => ReferenceEquals(result.GameObject, escort))
            );
            Assert.IsTrue(
                results
                    .OfType<GameObjectEnrouteResult>()
                    .Any(result => ReferenceEquals(result.GameObject, captive))
            );
        }

        [Test]
        public void HandleResults_CaptureWithEstablishedTransfer_PreservesTransfer()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            MovementState establishedMovement = TestMovement.Create(
                transitTicks: 5,
                movementGroupID: "return-group",
                originPosition: capturePlanet.GetPosition(),
                currentPosition: capturePlanet.GetPosition()
            );
            game.MoveNode(captive, destination);
            captive.Movement = establishedMovement;
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, capturePlanet) });

            Assert.AreSame(destination, captive.GetParent());
            Assert.AreSame(establishedMovement, captive.Movement);
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, destination);
            Officer observed = snapshot.Officers.Single(officer =>
                officer.InstanceID == captive.InstanceID
            );
            Assert.AreEqual("return-group", observed.Movement.MovementGroupID);
        }

        [Test]
        public void HandleResults_CaptureAfterOfficerKilled_DoesNotRelocatePersonnel()
        {
            (GameRoot game, _, Officer captive, MovementCommands movement) = BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.MoveNode(captive, capturePlanet);
            OfficerCaptureStateResult capture = CaptureResult(captive, capturePlanet);
            new PersonnelCommands(game, new PersonnelQueries(game)).KillOfficer(captive);
            CaptiveObserver observer = CreateObserver(game, movement);

            observer.HandleResults(new[] { capture });

            Assert.AreSame(capturePlanet, captive.GetParent());
            Assert.IsTrue(captive.IsKilled);
            Assert.IsFalse(captive.IsEnabled);
            Assert.IsNull(captive.Movement);
        }

        [Test]
        public void HandleResults_CaptureAfterOfficerKilled_DoesNotRevealCustody()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            OfficerCaptureStateResult capture = CaptureResult(captive, planet);
            new PersonnelCommands(game, new PersonnelQueries(game)).KillOfficer(captive);
            CaptiveObserver observer = CreateObserver(game, movement);

            List<GameResult> reactions = observer.HandleResults(new[] { capture });

            Assert.IsEmpty(reactions.OfType<IntelligenceRevealedResult>());
        }

        [Test]
        public void HandleResults_InactiveCaptureAwayFromCaptorPlanet_PlacesAtCustodyDestination()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.MoveNode(captive, capturePlanet);
            captive.IsEnabled = false;
            CaptiveObserver system = CreateObserver(game, movement);

            HandleResults(game, system, new[] { CaptureResult(captive, capturePlanet) });

            Assert.AreSame(destination, captive.GetParent());
            Assert.AreEqual(captive.CaptorInstanceID, destination.OwnerInstanceID);
            Assert.IsNull(captive.Movement);
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, destination);
            Officer observed = snapshot.Officers.Single(officer =>
                officer.InstanceID == captive.InstanceID
            );
            Assert.IsNull(observed.Movement);
        }

        [Test]
        public void HandleResults_CustodyTransferArrives_DoesNotRefreshCaptureSnapshot()
        {
            (GameRoot game, Planet destination, Officer captive, MovementCommands movement) =
                BuildScene();
            Planet capturePlanet = game.GetSceneNodeByInstanceID<Planet>("emp_planet");
            game.MoveNode(captive, capturePlanet);
            Officer escort = EntityFactory.CreateOfficer("captor", captive.CaptorInstanceID);
            StubMission mission = new StubMission
            {
                InstanceID = "captor-mission",
                OwnerInstanceID = captive.CaptorInstanceID,
            };
            game.AttachNode(mission, capturePlanet);
            game.AttachNode(escort, mission);
            game.CurrentTick = 11;
            CaptiveObserver system = CreateObserver(game, movement);
            HandleResults(
                game,
                system,
                new[] { CaptureResult(captive, capturePlanet, 10, capturingUnit: escort) }
            );
            PlanetSnapshot snapshot = GetOfficerOwnerSnapshot(game, captive, destination);
            Officer observed = snapshot.Officers.Single(officer =>
                officer.InstanceID == captive.InstanceID
            );
            captive.Movement = TestMovement.WithDuration(captive.Movement, 1);

            game.CurrentTick = 12;
            new MovementTickProcessor(movement).ProcessTick(game);

            Assert.IsNull(captive.Movement);
            Assert.AreEqual(10, snapshot.TickCaptured);
            Assert.IsNotNull(observed.Movement);
            Assert.AreEqual(0, observed.Movement.TicksElapsed);
        }

        [Test]
        public void HandleResults_OwnerRecapturesCaptivePlanet_ReleasesOfficer()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            Faction owner = game.GetFactionByOwnerInstanceID(captive.OwnerInstanceID);
            CaptiveObserver system = CreateObserver(game, movement);

            List<GameResult> results = HandleResults(
                game,
                system,
                new[]
                {
                    new PlanetOwnershipChangedResult
                    {
                        Planet = planet,
                        NewOwner = owner,
                        Tick = game.CurrentTick,
                    },
                }
            );

            OfficerCaptureStateResult release = results
                .OfType<OfficerCaptureStateResult>()
                .Single();
            Assert.IsFalse(captive.IsCaptured);
            Assert.IsNull(captive.CaptorInstanceID);
            Assert.IsFalse(captive.CanEscape);
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
            Assert.AreSame(captive, release.TargetOfficer);
            Assert.IsFalse(release.IsCaptured);
            Assert.AreEqual("rebels", release.CaptorInstanceID);
            Assert.AreSame(planet, release.Context);
        }

        [Test]
        public void HandleResults_OwnerRecapturesDisabledCaptivePlanet_PreservesCustody()
        {
            (GameRoot game, Planet planet, Officer captive, MovementCommands movement) =
                BuildScene();
            game.SetNodeEnabled(captive, false);
            Faction owner = game.GetFactionByOwnerInstanceID(captive.OwnerInstanceID);
            game.ChangeOwnership(planet, owner.InstanceID);
            CaptiveObserver observer = CreateObserver(game, movement);

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new PlanetOwnershipChangedResult
                    {
                        Planet = planet,
                        NewOwner = owner,
                        Tick = game.CurrentTick,
                    },
                }
            );

            Assert.IsTrue(captive.IsCaptured);
            Assert.AreEqual("rebels", captive.CaptorInstanceID);
            Assert.IsEmpty(results);
        }

        /// <summary>
        /// Handles capture changes and applies their settled intelligence effects.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="observer">The custody observer under test.</param>
        /// <param name="results">The capture changes to handle.</param>
        /// <returns>The custody reactions.</returns>
        private static List<GameResult> HandleResults(
            GameRoot game,
            CaptiveObserver observer,
            IReadOnlyList<OfficerCaptureStateResult> results
        )
        {
            List<GameResult> reactions = observer.HandleResults(results);
            RecordKnowledge(
                game,
                (results ?? Array.Empty<OfficerCaptureStateResult>())
                    .Cast<GameResult>()
                    .Concat(reactions)
            );
            return reactions;
        }

        /// <summary>
        /// Handles ownership changes and applies their settled intelligence effects.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="observer">The custody observer under test.</param>
        /// <param name="results">The ownership changes to handle.</param>
        /// <returns>The custody reactions.</returns>
        private static List<GameResult> HandleResults(
            GameRoot game,
            CaptiveObserver observer,
            IReadOnlyList<PlanetOwnershipChangedResult> results
        )
        {
            List<GameResult> reactions = observer.HandleResults(results);
            RecordKnowledge(
                game,
                (results ?? Array.Empty<PlanetOwnershipChangedResult>())
                    .Cast<GameResult>()
                    .Concat(reactions)
            );
            return reactions;
        }

        /// <summary>
        /// Applies settled custody results to faction intelligence.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="results">The settled results to observe.</param>
        private static void RecordKnowledge(GameRoot game, IEnumerable<GameResult> results)
        {
            FogOfWarRecorder recorder = new FogOfWarRecorder();
            new FogOfWarObserver(
                game,
                new FogOfWarCommands(game, recorder),
                new FogOfWarQueries(game),
                recorder
            ).ProcessResults(results.ToList());
        }

        /// <summary>
        /// Creates the custody listener and its operation dependencies.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="movement">The movement.</param>
        /// <returns>The custody listener for the test game.</returns>
        private static CaptiveObserver CreateObserver(GameRoot game, MovementCommands movement)
        {
            return new CaptiveObserver(
                game,
                movement,
                new MovementQueries(game),
                new CaptiveCommands(game, game.Random, movement)
            );
        }

        /// <summary>
        /// Captures result.
        /// </summary>
        /// <param name="officer">The officer.</param>
        /// <param name="context">The context.</param>
        /// <param name="tick">The tick.</param>
        /// <param name="capturingUnit">The capturing unit.</param>
        /// <returns>The result of capture result.</returns>
        private static OfficerCaptureStateResult CaptureResult(
            Officer officer,
            Planet context,
            int tick = 0,
            ISceneNode capturingUnit = null
        )
        {
            return new OfficerCaptureStateResult
            {
                TargetOfficer = officer,
                IsCaptured = true,
                CapturingUnit = capturingUnit,
                Context = context,
                Tick = tick,
            };
        }

        /// <summary>
        /// Gets officer owner snapshot.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="officer">The officer.</param>
        /// <param name="planet">The planet.</param>
        /// <returns>The requested officer owner snapshot.</returns>
        private static PlanetSnapshot GetOfficerOwnerSnapshot(
            GameRoot game,
            Officer officer,
            Planet planet
        )
        {
            Faction owner = game.GetFactionByOwnerInstanceID(officer.OwnerInstanceID);
            PlanetSector sector = planet.GetParentOfType<PlanetSector>();
            return owner.Fog.Snapshots[sector.InstanceID].Planets[planet.InstanceID];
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
                Hyperdrive = 1,
                RegimentCapacity = 10,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.MoveNode(captive, ship);
            return (game, planet, captive, fleet, ship, movement);
        }
    }
}
