using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Util.Random;

/// <summary>
/// Verifies terminal participant changes reconcile missions at their current planets.
/// </summary>
namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class MissionObserverTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_InjuredOfficerWithRemainingPrimary_WithdrawsOnlyInjuredOfficer(
            bool decoy
        )
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                true
            );
            Officer injured = new Officer { InstanceID = "injured", OwnerInstanceID = "empire" };
            game.AttachNode(injured, planet);
            StubMission mission = CreateMission(game, planet, officer);
            if (decoy)
                mission.AddDecoyParticipant(injured);
            else
                mission.AddChild(injured);
            game.MoveNode(officer, mission);
            game.MoveNode(injured, mission);
            mission.Initiate(10);
            injured.ApplyInjury(1, 100);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerInjuredResult
                    {
                        Officer = injured,
                        ParentAtInjury = mission,
                        Severity = 1,
                    },
                }
            );

            MissionOfficersReleasedResult release = results
                .OfType<MissionOfficersReleasedResult>()
                .Single();
            Assert.AreEqual(mission.InstanceID, release.MissionInstanceID);
            CollectionAssert.AreEqual(new[] { injured }, release.Officers);
            Assert.AreSame(planet, injured.GetParent());
            Assert.AreSame(mission, officer.GetParent());
            Assert.AreSame(planet, mission.GetParent());
        }

        [Test]
        public void HandleResults_LastPrimaryInjured_EndsMissionAndWithdrawsDecoys()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                true
            );
            Officer decoy = new Officer { InstanceID = "decoy", OwnerInstanceID = "empire" };
            game.AttachNode(decoy, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddDecoyParticipant(decoy);
            game.MoveNode(officer, mission);
            game.MoveNode(decoy, mission);
            mission.Initiate(10);
            officer.ApplyInjury(1, 100);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            observer.HandleResults(
                new[]
                {
                    new OfficerInjuredResult
                    {
                        Officer = officer,
                        ParentAtInjury = mission,
                        Severity = 1,
                    },
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.AreSame(planet, decoy.GetParent());
        }

        [Test]
        public void HandleResults_InjuredOfficerAtHostilePlanet_ReturnsToRecordedFriendlyPlanet()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                true
            );
            Planet home = new Planet
            {
                InstanceID = "home",
                OwnerInstanceID = "empire",
                IsColonized = true,
                PositionX = 100,
            };
            game.AttachNode(home, planet.GetParentOfType<PlanetSector>());
            Officer injured = new Officer
            {
                InstanceID = "injured",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = home.InstanceID,
                MissionReturnLocationInstanceID = home.InstanceID,
            };
            game.AttachNode(injured, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddDecoyParticipant(injured);
            game.MoveNode(officer, mission);
            game.MoveNode(injured, mission);
            mission.Initiate(10);
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            planet.OwnerInstanceID = "rebels";
            injured.ApplyInjury(1, 100);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            observer.HandleResults(
                new[]
                {
                    new OfficerInjuredResult
                    {
                        Officer = injured,
                        ParentAtInjury = mission,
                        Severity = 1,
                    },
                }
            );

            Assert.AreSame(home, injured.GetParent());
            Assert.IsNotNull(injured.Movement);
            Assert.AreSame(mission, officer.GetParent());
        }

        [Test]
        public void HandleResults_RecoveryNotice_LeavesMissionParticipantsAssigned()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerInjuredResult
                    {
                        Officer = officer,
                        ParentAtInjury = mission,
                        Severity = 0,
                    },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(mission, officer.GetParent());
        }

        [Test]
        public void HandleResults_ReleasedParticipant_DoesNotInterruptMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerCaptureStateResult { TargetOfficer = officer, IsCaptured = false },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(mission, officer.GetParent());
        }

        [Test]
        public void HandleResults_DestroyedUnassignedSpecialForces_DoesNotAffectMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            SpecialForces specialForces = CreateSpecialForces("unassigned");
            game.AttachNode(specialForces, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.Initiate(10);
            MissionObserver observer = CreateMissionObserver(game, movement, new ThrowingRNG());
            game.DeleteNode(specialForces);

            List<GameResult> results = observer.HandleResults(
                new[] { new GameObjectDestroyedResult { DestroyedObject = specialForces } }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(officer, mission.GetMainParticipants().Single());
        }

        [Test]
        public void HandleResults_DestroyedSpecialForcesDecoy_ReconcilesDirectMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            SpecialForces decoy = CreateSpecialForces("decoy");
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddDecoyParticipant(decoy);
            game.AttachNode(decoy, mission);
            mission.Initiate(10);
            MissionObserver observer = CreateMissionObserver(game, movement, new ThrowingRNG());
            game.DeleteNode(decoy);

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new GameObjectDestroyedResult { DestroyedObject = decoy, Context = planet },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(officer, mission.GetMainParticipants().Single());
            Assert.IsEmpty(mission.GetDecoyParticipants(includeDisabled: true));
        }

        [Test]
        public void HandleResults_DestroyedOneOfTwoSpecialForcesPrimary_PreservesRemainingMission()
        {
            (GameRoot game, Planet planet, _, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            SpecialForces destroyed = CreateSpecialForces("destroyed-primary");
            SpecialForces remaining = CreateSpecialForces("remaining-primary");
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.AttachNode(destroyed, mission);
            game.AttachNode(remaining, mission);
            mission.Initiate(10);
            MissionObserver observer = CreateMissionObserver(game, movement, new StubRNG());
            game.DeleteNode(destroyed);

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new GameObjectDestroyedResult { DestroyedObject = destroyed, Context = planet },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(remaining, mission.GetMainParticipants().Single());
        }

        [Test]
        public void HandleResults_DestroyedLastSpecialForcesPrimary_InterruptsMissionWithoutDeletingTwice()
        {
            (GameRoot game, Planet planet, _, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            SpecialForces primary = CreateSpecialForces("primary", planet);
            game.AttachNode(primary, planet);
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            game.MoveNode(primary, mission);
            mission.Initiate(10);
            MissionObserver observer = CreateMissionObserver(game, movement, new StubRNG());
            GameResultBus resultBus = new();
            observer.Connect(resultBus);
            game.DeleteNode(primary);

            List<GameResult> results = resultBus.Publish(
                new[]
                {
                    new GameObjectDestroyedResult { DestroyedObject = primary, Context = planet },
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreEqual(
                1,
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Count(result => ReferenceEquals(result.DestroyedObject, primary))
            );
            Assert.IsEmpty(mission.GetAllParticipants(includeDisabled: true));
        }

        [Test]
        public void HandleResults_NullEntry_ReturnsNoResults()
        {
            (GameRoot game, Planet _, Officer _, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            Assert.IsEmpty(observer.HandleResults(new OfficerCaptureStateResult[] { null }));
        }

        [Test]
        public void HandleResults_MissingOfficer_DoesNotInterruptRecordedMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            observer.HandleResults(
                new[]
                {
                    new OfficerCaptureStateResult { IsCaptured = true, ParentAtCapture = mission },
                }
            );

            Assert.AreSame(planet, mission.GetParent());
        }

        [Test]
        public void Constructor_NullParticipants_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new MissionObserver(null)
            );

            Assert.AreEqual("participants", exception.ParamName);
        }

        [Test]
        public void Connect_CapturedMissionParticipant_RegistersInterruption()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "rebels";
            officer.IsEnabled = false;
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            GameResultBus results = new GameResultBus();
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(system)
            );
            observer.Connect(results);
            results.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    ParentAtCapture = mission,
                    Context = planet,
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsFalse(officer.IsEnabled);
        }

        [Test]
        public void Connect_KilledMissionParticipant_RegistersInterruption()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(officer);
            MissionCommands system = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );

            GameResultBus results = new GameResultBus();
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(system)
            );
            observer.Connect(results);
            results.Publish(
                new OfficerKilledResult
                {
                    TargetOfficer = officer,
                    ParentAtDeath = mission,
                    Context = planet,
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsTrue(officer.IsKilled);
            Assert.IsFalse(officer.IsEnabled);
        }

        [Test]
        public void HandleResults_KilledMainParticipantHasSurvivingMain_ContinuesMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer survivor = new Officer
            {
                InstanceID = "o2",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = planet.InstanceID,
                MissionReturnLocationInstanceID = planet.InstanceID,
            };
            game.AttachNode(survivor, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddChild(survivor);
            game.MoveNode(officer, mission);
            game.MoveNode(survivor, mission);
            mission.Initiate(1);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(officer);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerKilledResult
                    {
                        TargetOfficer = officer,
                        ParentAtDeath = mission,
                        Context = planet,
                    },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
            Assert.AreSame(mission, survivor.GetParent());
            CollectionAssert.AreEqual(
                new IMissionParticipant[] { survivor },
                mission.GetMainParticipants(includeDisabled: true)
            );
            Assert.IsNull(mission.GetAbortReason(game));
        }

        [Test]
        public void HandleResults_KilledDecoyParticipant_ContinuesMissionWithoutDecoy()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer decoy = new Officer
            {
                InstanceID = "decoy",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = planet.InstanceID,
                MissionReturnLocationInstanceID = planet.InstanceID,
            };
            game.AttachNode(decoy, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddDecoyParticipant(decoy);
            game.MoveNode(officer, mission);
            game.MoveNode(decoy, mission);
            mission.Initiate(1);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(decoy);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerKilledResult
                    {
                        TargetOfficer = decoy,
                        ParentAtDeath = mission,
                        Context = planet,
                    },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(mission, officer.GetParent());
            Assert.AreSame(planet, decoy.GetParent());
            Assert.IsEmpty(mission.GetDecoyParticipants(includeDisabled: true));
            Assert.IsNull(mission.GetAbortReason(game));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandleResults_CapturedOfficerWithRemainingPrimary_ContinuesMission(bool decoy)
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer captured = new Officer
            {
                InstanceID = "captured",
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = planet.InstanceID,
                MissionReturnLocationInstanceID = planet.InstanceID,
            };
            game.AttachNode(captured, planet);
            StubMission mission = CreateMission(game, planet, officer);
            if (decoy)
                mission.AddDecoyParticipant(captured);
            else
                mission.AddChild(captured);
            game.MoveNode(officer, mission);
            game.MoveNode(captured, mission);
            mission.Initiate(10);
            captured.TryCapture(
                "rebels",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                game.Random
            );
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            observer.HandleResults(
                new[]
                {
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = captured,
                        IsCaptured = true,
                        ParentAtCapture = mission,
                        Context = planet,
                    },
                }
            );

            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(mission, officer.GetParent());
            Assert.AreSame(planet, captured.GetParent());
            CollectionAssert.AreEqual(
                new IMissionParticipant[] { officer },
                mission.GetAllParticipants(true)
            );
            Assert.IsNull(mission.GetAbortReason(game));
        }

        [Test]
        public void HandleResults_CapturedOfficerMovedBeforeDelivery_PreservesRemainingPrimary()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            Officer survivor = new Officer { InstanceID = "survivor", OwnerInstanceID = "empire" };
            game.AttachNode(survivor, planet);
            StubMission mission = CreateMission(game, planet, officer);
            mission.AddChild(survivor);
            game.MoveNode(officer, mission);
            game.MoveNode(survivor, mission);
            mission.Initiate(10);
            officer.TryCapture(
                "rebels",
                game.Config?.Captive?.EscapeAttemptInterval,
                game.CurrentTick,
                game.Random
            );
            game.MoveNode(officer, planet);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new(TestSystems.GetMissionParticipants(commands));

            observer.HandleResults(
                new[]
                {
                    new OfficerCaptureStateResult
                    {
                        TargetOfficer = officer,
                        IsCaptured = true,
                        ParentAtCapture = mission,
                        Context = planet,
                    },
                }
            );

            Assert.AreSame(planet, mission.GetParent());
            Assert.AreSame(mission, survivor.GetParent());
            Assert.IsNull(mission.GetAbortReason(game));
        }

        [Test]
        public void HandleResults_OfficerMovedBeforeDelivery_InterruptsRecordedMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "rebels";
            officer.IsEnabled = false;
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            GameResultBus results = new GameResultBus();
            results.Subscribe<OfficerCaptureStateResult>(_ => game.MoveNode(officer, planet));
            new MissionObserver(TestSystems.GetMissionParticipants(commands)).Connect(results);

            results.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    ParentAtCapture = mission,
                    Context = planet,
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
        }

        [Test]
        public void HandleResults_KilledOfficerMovedBeforeDelivery_InterruptsRecordedMission()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            mission.Initiate(1);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(officer);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            GameResultBus results = new GameResultBus();
            results.Subscribe<OfficerKilledResult>(_ => game.MoveNode(officer, planet));
            new MissionObserver(TestSystems.GetMissionParticipants(commands)).Connect(results);

            results.Publish(
                new OfficerKilledResult
                {
                    TargetOfficer = officer,
                    ParentAtDeath = mission,
                    Context = planet,
                }
            );

            Assert.IsNull(mission.GetParent());
            Assert.AreSame(planet, officer.GetParent());
        }

        [Test]
        public void HandleResults_RecordedMissionAlreadyDetached_ReturnsNoResults()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            game.MoveNode(officer, planet);
            game.DetachNode(mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new ThrowingRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            List<GameResult> results = observer.HandleResults(
                new[]
                {
                    new OfficerKilledResult
                    {
                        TargetOfficer = officer,
                        ParentAtDeath = mission,
                        Context = planet,
                    },
                }
            );

            Assert.IsEmpty(results);
            Assert.AreSame(planet, officer.GetParent());
        }

        [Test]
        public void Constructor_CapturedMissionParticipant_DoesNotSubscribe()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            GameResultBus results = new GameResultBus();
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );

            results.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    Context = planet,
                }
            );

            Assert.AreSame(mission, officer.GetParent());
            observer.Dispose();
        }

        [Test]
        public void Connect_AlreadyConnected_ThrowsInvalidOperationException()
        {
            (GameRoot game, _, _, MovementCommands movement) = BuildScene(factionOwnsPlanet: true);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );
            observer.Connect(new GameResultBus());

            Assert.Throws<InvalidOperationException>(() => observer.Connect(new GameResultBus()));
        }

        [Test]
        public void Dispose_CapturedMissionParticipant_StopsInterruption()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            officer.IsCaptured = true;
            officer.CaptorInstanceID = "rebels";
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            GameResultBus results = new GameResultBus();
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );
            observer.Connect(results);
            observer.Dispose();

            results.Publish(
                new OfficerCaptureStateResult
                {
                    TargetOfficer = officer,
                    IsCaptured = true,
                    Context = planet,
                }
            );

            Assert.AreSame(mission, officer.GetParent());
        }

        [Test]
        public void Dispose_KilledMissionParticipant_StopsInterruption()
        {
            (GameRoot game, Planet planet, Officer officer, MovementCommands movement) = BuildScene(
                factionOwnsPlanet: true
            );
            StubMission mission = CreateMission(game, planet, officer);
            game.MoveNode(officer, mission);
            new PersonnelCommands(game, new PersonnelQueries(game)).MarkOfficerKilled(officer);
            MissionCommands commands = TestSystems.CreateMissionCommands(
                game,
                new StubRNG(),
                movement
            );
            GameResultBus results = new GameResultBus();
            MissionObserver observer = new MissionObserver(
                TestSystems.GetMissionParticipants(commands)
            );
            observer.Connect(results);
            observer.Dispose();

            results.Publish(
                new OfficerKilledResult
                {
                    TargetOfficer = officer,
                    ParentAtDeath = mission,
                    Context = planet,
                }
            );

            Assert.AreSame(mission, officer.GetParent());
        }

        /// <summary>
        /// Creates a mission observer backed by the supplied game services.
        /// </summary>
        /// <param name="game">The game containing the observed missions.</param>
        /// <param name="movement">The movement commands used by mission resolution.</param>
        /// <param name="random">The random number provider used by mission resolution.</param>
        /// <returns>The configured mission observer.</returns>
        private static MissionObserver CreateMissionObserver(
            GameRoot game,
            MovementCommands movement,
            IRandomNumberProvider random
        )
        {
            MissionCommands commands = TestSystems.CreateMissionCommands(game, random, movement);
            return new MissionObserver(TestSystems.GetMissionParticipants(commands));
        }

        /// <summary>
        /// Creates a special-forces unit with an optional return location.
        /// </summary>
        /// <param name="instanceId">The unit instance identifier.</param>
        /// <param name="home">The optional planet to use as the unit's return location.</param>
        /// <returns>The configured special-forces unit.</returns>
        private static SpecialForces CreateSpecialForces(string instanceId, Planet home = null)
        {
            return new SpecialForces
            {
                InstanceID = instanceId,
                OwnerInstanceID = "empire",
                MissionReturnParentInstanceID = home?.InstanceID,
                MissionReturnLocationInstanceID = home?.InstanceID,
            };
        }

        /// <summary>
        /// Builds scene.
        /// </summary>
        /// <param name="factionOwnsPlanet">Whether faction owns planet.</param>
        /// <returns>The constructed scene.</returns>
        private (
            GameRoot game,
            Planet planet,
            Officer officer,
            MovementCommands movement
        ) BuildScene(bool factionOwnsPlanet)
        {
            GameConfig config = TestConfig.Create();
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction { InstanceID = "empire" };
            game.GetFactions().Add(faction);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector1",
                PositionX = 0,
                PositionY = 0,
            };
            game.AttachNode(sector, game.Galaxy);

            Planet planet = new Planet
            {
                InstanceID = "p1",
                TypeID = "home-planet",
                OwnerInstanceID = factionOwnsPlanet ? "empire" : null,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
                PopularSupport = new Dictionary<string, int> { { "empire", 50 } },
            };
            game.AttachNode(planet, sector);

            Officer officer = new Officer
            {
                InstanceID = "o1",
                OwnerInstanceID = "empire",
                Movement = null,
                MissionReturnParentInstanceID = planet.InstanceID,
                MissionReturnLocationInstanceID = planet.InstanceID,
            };
            // Parent to planet so IsOnMission() = false and IsMovable() = true.
            game.AttachNode(officer, planet);

            MovementCommands movement = new MovementCommands(
                game,
                new FogOfWarCommands(game),
                new FogOfWarQueries(game),
                new MovementQueries(game)
            );
            return (game, planet, officer, movement);
        }

        /// <summary>
        /// Creates mission.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="officer">The officer.</param>
        /// <returns>The created mission.</returns>
        private StubMission CreateMission(GameRoot game, Planet planet, Officer officer)
        {
            StubMission mission = new StubMission("empire", planet.InstanceID);
            game.AttachNode(mission, planet);
            mission.AddChild(officer);
            return mission;
        }
    }
}
