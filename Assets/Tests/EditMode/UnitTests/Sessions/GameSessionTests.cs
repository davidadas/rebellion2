using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.FogOfWar;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.GameEvents;
using Rebellion.Generation;
using Rebellion.Multiplayer;
using Rebellion.SceneGraph;
using Rebellion.Util.DependencyInjection;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public sealed class GameSessionTests
    {
        private GameRoot _game;
        private Faction _faction;
        private Planet _planet;
        private GameSession _session;

        /// <summary>
        /// Creates one prepared graph and its connected runtime components.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _faction = new Faction
            {
                InstanceID = "owner",
                Settings = new FactionSettings { BattleLossLoyaltyDivisor = 80 },
            };
            _game.GetFactions().Add(_faction);
            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector",
                SectorType = PlanetSectorType.OuterRim,
            };
            _game.AttachNode(sector, _game.Galaxy);
            _planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = _faction.InstanceID,
                IsColonized = true,
            };
            _planet.SetPopularSupport(_faction.InstanceID, 80);
            _game.AttachNode(_planet, sector);
            _session = new GameSession(_game, TestGameData.Create(_game.Config));
        }

        /// <summary>
        /// Releases the subscriptions owned by the test session.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
        }

        [TestCase(1)]
        [TestCase(0)]
        public void ReplaceGame_SavedFighterAtHostilePlanet_ResolvesItsStationing(int hyperdrive)
        {
            (GameRoot restored, string planetId, string fighterId) =
                CreateSavedGameWithDisplacedFighter(hyperdrive);

            _session.ReplaceGame(restored);

            Planet restoredHost = restored.GetSceneNodeByInstanceID<Planet>(planetId);
            Assert.IsEmpty(restoredHost.GetAllStarfighters());
            Starfighter repaired = restored.GetSceneNodeByInstanceID<Starfighter>(fighterId);
            if (hyperdrive > 0)
            {
                Assert.AreEqual(_planet.InstanceID, repaired.GetParentOfType<Planet>().InstanceID);
                Assert.IsNotNull(repaired.Movement);
            }
            else
            {
                Assert.IsNull(repaired);
            }
        }

        [Test]
        public void ReplaceGame_UnrecoverableSavedFighter_DeliversLossReportToOwner()
        {
            (GameRoot restored, string planetId, _) = CreateSavedGameWithDisplacedFighter(
                hyperdrive: 0
            );

            _session.ReplaceGame(restored);

            Faction restoredOwner = restored.GetFactionByOwnerInstanceID(_faction.InstanceID);
            Message report = restoredOwner.Messages[MessageType.Fleet].Single();
            Assert.AreEqual("Stranded squadrons lost", report.Title);
            StringAssert.Contains("Displaced Squadron", report.Body);
            Assert.AreEqual(planetId, report.NavigationTargetInstanceID);
            Assert.IsEmpty(
                restored.GetFactionByOwnerInstanceID("enemy").Messages[MessageType.Fleet]
            );
        }

        [Test]
        public void ReplaceGame_SavedFighterWithoutOwner_PreservesSquadron()
        {
            (GameRoot restored, string planetId, string fighterId) =
                CreateSavedGameWithDisplacedFighter(hyperdrive: 0, ownerless: true);

            _session.ReplaceGame(restored);

            Starfighter fighter = restored.GetSceneNodeByInstanceID<Starfighter>(fighterId);
            Assert.AreEqual(planetId, fighter.GetParentOfType<Planet>().InstanceID);
        }

        [Test]
        public void ReplaceGame_QueuedProduction_RebuildsPriorityWithoutChangingSavedSequences()
        {
            _planet.EnergyCapacity = 2;
            Building first = new Building
            {
                InstanceID = "recovery-first-order",
                OwnerInstanceID = _faction.InstanceID,
                ProducerPlanetID = _planet.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingQueueSequence = 51,
                ManufacturingProgress = 3,
            };
            Building second = new Building
            {
                InstanceID = "recovery-second-order",
                OwnerInstanceID = _faction.InstanceID,
                ProducerPlanetID = _planet.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Building,
                ManufacturingQueueSequence = 19,
                ManufacturingProgress = 7,
            };
            _game.AttachNode(first, _planet);
            _game.AttachNode(second, _planet);
            _planet.ManufacturingQueue[ManufacturingType.Building] = new List<IManufacturable>
            {
                second,
                first,
            };
            long randomPosition = _game.RandomIndex;
            long identityPosition = _game.IDCounter;
            int published = 0;
            _session.Pipeline.ResultsResolved += _ => published++;

            CompleteModelChanges(_session);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_game.Config)
            );

            List<IManufacturable> queue = recovered
                .Game.GetSceneNodeByInstanceID<Planet>(_planet.InstanceID)
                .ManufacturingQueue[ManufacturingType.Building];
            CollectionAssert.AreEqual(
                new[] { second.InstanceID, first.InstanceID },
                queue.Select(item => item.InstanceID)
            );
            CollectionAssert.AreEqual(
                new long[] { 19, 51 },
                queue.Select(item => item.ManufacturingQueueSequence)
            );
            CollectionAssert.AreEqual(
                new double[] { 7, 3 },
                queue.Select(item => item.ManufacturingProgress)
            );
            Assert.That(first.ManufacturingQueueSequence, Is.EqualTo(51));
            Assert.That(second.ManufacturingQueueSequence, Is.EqualTo(19));
            Assert.That(_game.RandomIndex, Is.EqualTo(randomPosition));
            Assert.That(_game.IDCounter, Is.EqualTo(identityPosition));
            Assert.That(published, Is.Zero);
        }

        [Test]
        public void Capture_ExecutingIncrementalTick_RejectsWithoutInterruptingIterator()
        {
            _game.Config.AI.TickInterval = 1;
            _game.SetFactionController(_faction.InstanceID, "recovery-ai", PlayerControllerType.AI);
            IEnumerator iterator = _session.Tick.ProcessTickIncrementally();
            try
            {
                Assert.That(iterator.MoveNext(), Is.True);

                Assert.That(_session.CanCaptureSettledState, Is.False);
                Assert.Throws<InvalidOperationException>(() =>
                    MultiplayerSnapshotCodec.Capture(_session)
                );
                Assert.That(_session.Tick.CanAcceptPlayerActions, Is.False);
            }
            finally
            {
                (iterator as IDisposable)?.Dispose();
            }
        }

        [Test]
        public void Capture_ResultObserverDispatch_RejectsReentrantCapture()
        {
            bool observed = false;
            using IDisposable observation = _session.Results.Observe<GameResult>(_ =>
            {
                observed = true;
                Assert.That(_session.CanCaptureSettledState, Is.False);
                Assert.Throws<InvalidOperationException>(() =>
                    MultiplayerSnapshotCodec.Capture(_session)
                );
            });

            _session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new MaintenanceRequiredResult
                    {
                        Faction = _faction,
                        Amount = 1,
                        Tick = _game.CurrentTick,
                    },
                },
                processMessages: false
            );

            Assert.That(observed, Is.True);
            Assert.That(_session.CanCaptureSettledState, Is.True);
        }

        [Test]
        public void Capture_PendingHumanCombat_RejectsWithoutChangingBattle()
        {
            Faction opponent = new Faction { InstanceID = "recovery-opponent" };
            _game.GetFactions().Add(opponent);
            _game.SetFactionController(
                _faction.InstanceID,
                "recovery-human",
                PlayerControllerType.Human
            );
            Fleet first = CreateCombatFleet(
                _game,
                "recovery-own-fleet",
                _faction.InstanceID,
                _planet,
                1000,
                100
            );
            Fleet second = CreateCombatFleet(
                _game,
                "recovery-other-fleet",
                opponent.InstanceID,
                _planet,
                1000,
                100
            );
            _session.Tick.ProcessTick();
            int tick = _game.CurrentTick;
            long randomPosition = _game.RandomIndex;

            Assert.That(_session.CanCaptureSettledState, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerSnapshotCodec.Capture(_session)
            );
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerSnapshotCodec.Capture(_session)
            );
            Assert.That(_session.GetService<SpaceCombatCommands>().HasPendingDecision, Is.True);
            Assert.That(first.IsInCombat && second.IsInCombat, Is.True);
            Assert.That(_game.CurrentTick, Is.EqualTo(tick));
            Assert.That(_game.RandomIndex, Is.EqualTo(randomPosition));
            Assert.That(_session.Tick.IsSettled, Is.False);
            Assert.That(_session.CanCaptureSettledState, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReplaceGame_OwnershipTransfer_RebuildsFactionMembership(bool enabled)
        {
            Faction opponent = new Faction { InstanceID = "recovery-transfer-owner" };
            _game.GetFactions().Add(opponent);
            Regiment first = new Regiment
            {
                InstanceID = "recovery-first-regiment",
                OwnerInstanceID = _faction.InstanceID,
                IsEnabled = enabled,
            };
            Regiment second = new Regiment
            {
                InstanceID = "recovery-second-regiment",
                OwnerInstanceID = _faction.InstanceID,
            };
            _game.AttachNode(first, _planet);
            _game.AttachNode(second, _planet);
            _game.ChangeOwnership(first, opponent.InstanceID);
            _game.ChangeOwnership(first, _faction.InstanceID);

            CompleteModelChanges(_session);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            _session.ReplaceGame(MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash));
            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_game.Config)
            );
            Faction restoredFaction = recovered.Game.GetFactionByOwnerInstanceID(
                _faction.InstanceID
            );
            CollectionAssert.AreEquivalent(
                new[] { first.InstanceID, second.InstanceID },
                restoredFaction
                    .GetOwnedUnitsByType<Regiment>(includeDisabled: true)
                    .Select(unit => unit.InstanceID)
            );
            Assert.That(
                restoredFaction.GetOwnedUnitsByType<Regiment>(),
                Has.Count.EqualTo(enabled ? 2 : 1)
            );
            Assert.That(
                recovered
                    .Game.GetFactionByOwnerInstanceID(opponent.InstanceID)
                    .GetOwnedUnitsByType<Regiment>(includeDisabled: true),
                Is.Empty
            );
            Assert.That(
                MultiplayerStateFingerprint.VerifyLoadedGame(
                    recovered,
                    MultiplayerStateFingerprint.ComputeSimulation(_session)
                ),
                Is.Not.Empty
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReplaceGame_PendingCombat_RestoresCompletedCheckpointAndAllowsNewDecision(
            bool retreat
        )
        {
            Faction opponent = new Faction { InstanceID = "recovery-resolve-opponent" };
            _game.GetFactions().Add(opponent);
            _game.SetFactionController(
                _faction.InstanceID,
                "recovery-resolve-human",
                PlayerControllerType.Human
            );
            _game.UseDeterministicRuntimeIdentifiers = true;
            Planet safePlanet = new Planet
            {
                InstanceID = "recovery-safe-planet",
                OwnerInstanceID = _faction.InstanceID,
                IsColonized = true,
                PositionX = 100,
            };
            _game.AttachNode(safePlanet, _planet.GetParent());
            Fleet ownFleet = CreateCombatFleet(
                _game,
                "recovery-resolve-own",
                _faction.InstanceID,
                _planet,
                1000,
                100
            );
            ownFleet.GetChildren<CapitalShip>().Single().Hyperdrive = 1;
            CreateCombatFleet(
                _game,
                "recovery-resolve-other",
                opponent.InstanceID,
                _planet,
                1000,
                100
            );
            CompleteModelChanges(_session);
            MultiplayerSnapshot checkpoint = MultiplayerSnapshotCodec.Capture(_session);
            _session.ReplaceGame(
                MultiplayerSnapshotCodec.Restore(checkpoint.Payload, checkpoint.Hash)
            );
            string fingerprint = MultiplayerStateFingerprint.ComputeSimulation(_session);
            int completedTick = _game.CurrentTick;
            int completed = 0;
            _session.Tick.TickCompleted += () => completed++;
            _session.Tick.ProcessTick();
            Assert.That(_session.Tick.IsSettled, Is.False);

            _session.ReplaceGame(
                MultiplayerSnapshotCodec.Restore(checkpoint.Payload, checkpoint.Hash)
            );

            Assert.That(_session.Tick.IsSettled, Is.True);
            Assert.That(_session.Game.CurrentTick, Is.EqualTo(completedTick));
            Assert.That(_session.GetService<SpaceCombatCommands>().HasPendingDecision, Is.False);
            Assert.That(
                _session.Game.GetSceneNodesByType<Fleet>().All(fleet => !fleet.IsInCombat),
                Is.True
            );
            Assert.That(
                MultiplayerStateFingerprint.VerifyLoadedGame(_session, fingerprint),
                Is.Not.Empty
            );
            _session.Tick.ProcessTick();
            Assert.That(
                _session
                    .GetService<SpaceCombatCommands>()
                    .TryGetPendingCombat(out PendingCombatResult pending),
                Is.True
            );
            Assert.That(pending.AttackerHasResponded || pending.DefenderHasResponded, Is.False);
            SpaceCombatResult result = retreat
                ? _session.Tick.ResolveCombatRetreat(_faction.InstanceID)
                : _session.Tick.ResolveCombat(autoResolve: true);
            Assert.That(result, Is.Not.Null);
            Assert.That(_session.Tick.IsSettled, Is.True);
            Assert.That(_session.Game.CurrentTick, Is.EqualTo(completedTick + 1));
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(_session.CanCaptureSettledState, Is.True);
        }

        [Test]
        public void ReplaceGame_DecodedBoundary_PreservesFacadesAndSubscriptionsWhileDetachingOldProducers()
        {
            Regiment regiment = new Regiment
            {
                InstanceID = "recovery-old-regiment",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(regiment, _planet);
            MaintenanceCommands previousCommands = _session.GetService<MaintenanceCommands>();
            GameTickProcessor tick = _session.Tick;
            GameResultPipeline pipeline = _session.Pipeline;
            CompleteModelChanges(_session);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            GameRoot decoded = MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash);
            int observed = 0;
            pipeline.ResultsResolved += _ => observed++;

            _session.ReplaceGame(decoded);
            Assert.That(
                previousCommands.TryScrap(new IManufacturable[] { regiment }, _faction.InstanceID),
                Is.True
            );
            Assert.That(observed, Is.Zero);
            _session.Pipeline.ProcessResults(
                new GameResult[]
                {
                    new MaintenanceRequiredResult
                    {
                        Faction = _session.Game.GetFactions().Single(),
                        Amount = 1,
                    },
                },
                processMessages: false
            );

            Assert.That(_session.Tick, Is.SameAs(tick));
            Assert.That(_session.Pipeline, Is.SameAs(pipeline));
            Assert.That(_session.Game, Is.SameAs(decoded));
            Assert.That(observed, Is.EqualTo(1));
        }

        [Test]
        public void ReplaceGame_SuppressionShipWithPreviousParentID_RebuildsMembership()
        {
            Fleet fleet = CreateCombatFleet(
                _game,
                "recovery-suppression-fleet",
                _faction.InstanceID,
                _planet,
                1000,
                0
            );
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.SectorSuppression = 7;
            Fleet historicalParent = new Fleet { InstanceID = "recovery-detached-history" };
            ship.LastParentNode = historicalParent;
            ship.LastParentInstanceID = historicalParent.InstanceID;
            string parentID = ship.ParentInstanceID;
            CompleteModelChanges(_session);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);

            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_game.Config)
            );

            CapitalShip restoredShip = recovered.Game.GetSceneNodeByInstanceID<CapitalShip>(
                ship.InstanceID
            );
            PlanetSector sector = restoredShip.GetParentOfType<PlanetSector>();
            Assert.That(sector.GetSectorSuppressionDivisor(_faction.InstanceID), Is.EqualTo(7));
            Assert.That(restoredShip.ParentInstanceID, Is.EqualTo(parentID));
            Assert.That(restoredShip.LastParentInstanceID, Is.EqualTo(historicalParent.InstanceID));
            Assert.That(restoredShip.LastParentNode, Is.Null);
            Assert.That(
                recovered.Game.GetSceneNodeByInstanceID<Fleet>(historicalParent.InstanceID),
                Is.Null
            );
        }

        [Test]
        public void Constructor_LoadedFleetAndActiveBattle_BindsShipModelsFromCatalog()
        {
            CapitalShip capitalTemplate = new()
            {
                TypeID = "carrier-type",
                MaxHullStrength = 100,
                Model = new ShipModel
                {
                    ModelPath = "Pack/Models/carrier",
                    Scale = 3,
                    HyperspaceVariantOffset = 4,
                },
            };
            Starfighter fighterTemplate = new()
            {
                TypeID = "fighter-type",
                Model = new ShipModel
                {
                    LevelOfDetails = new()
                    {
                        new() { SpritePaths = new() { "Pack/Images/fighter" } },
                    },
                },
            };
            GameDataCatalog gameData = TestGameData.Create(
                _game.Config,
                capitalShips: new[] { capitalTemplate },
                starfighters: new[]
                {
                    fighterTemplate,
                    new Starfighter { TypeID = fighterTemplate.TypeID },
                }
            );
            Fleet fleet = CreateCombatFleet(_game, "fleet", _faction.InstanceID, _planet, 100, 0);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.TypeID = capitalTemplate.TypeID;
            ship.Model = capitalTemplate.Model.CreateCopy();
            ship.CurrentHullStrength = 70;
            Starfighter fighter = new()
            {
                InstanceID = "fighter",
                OwnerInstanceID = _faction.InstanceID,
                TypeID = fighterTemplate.TypeID,
                Model = fighterTemplate.Model.CreateCopy(),
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 9,
            };
            _game.AttachNode(fighter, _planet);
            _game.ActiveBattle = new ActiveBattle
            {
                Kind = BattleKind.Space,
                PlanetInstanceID = _planet.InstanceID,
                AttackingFactionIDs = { _faction.InstanceID },
            };
            CapitalShip battleShip = (CapitalShip)_game.ActiveBattle.AddCombatant(ship).Unit;
            battleShip.CurrentHullStrength = 51;
            _game.ActiveBattle.AddCombatant(fighter);

            using MemoryStream save = new();
            new GameSerializer(typeof(GameRoot)).Serialize(save, _game);
            save.Position = 0;
            GameRoot loaded = SaveGameManager.DeserializeGame(save);
            Assert.IsNull(
                ((CapitalShip)loaded.ActiveBattle.GetCombatant(ship.InstanceID).Unit).Model
            );
            using GameSession session = new(loaded, gameData);

            CapitalShip loadedShip = session.Game.GetSceneNodeByInstanceID<CapitalShip>(
                ship.InstanceID
            );
            Starfighter loadedFighter = session.Game.GetSceneNodeByInstanceID<Starfighter>(
                fighter.InstanceID
            );
            ActiveBattle loadedBattle = session.Game.ActiveBattle;
            CapitalShip loadedBattleShip = (CapitalShip)
                loadedBattle.GetCombatant(ship.InstanceID).Unit;
            Starfighter loadedBattleFighter = (Starfighter)
                loadedBattle.GetCombatant(fighter.InstanceID).Unit;

            Assert.That(loadedShip.Model?.ModelPath, Is.EqualTo(capitalTemplate.Model.ModelPath));
            Assert.That(loadedShip.Model?.Scale, Is.EqualTo(3f));
            Assert.That(loadedBattleShip.Model?.HyperspaceVariantOffset, Is.EqualTo(4));
            Assert.That(loadedBattleShip.Model, Is.Not.SameAs(loadedShip.Model));
            Assert.That(loadedShip.CurrentHullStrength, Is.EqualTo(70));
            Assert.That(loadedBattleShip.CurrentHullStrength, Is.EqualTo(51));
            Assert.That(
                loadedFighter.Model?.LevelOfDetails[0].SpritePaths,
                Is.EqualTo(fighterTemplate.Model.LevelOfDetails[0].SpritePaths)
            );
            Assert.That(
                loadedBattleFighter.Model?.LevelOfDetails[0].SpritePaths,
                Is.EqualTo(fighterTemplate.Model.LevelOfDetails[0].SpritePaths)
            );
            Assert.That(loadedBattleFighter.CurrentSquadronSize, Is.EqualTo(9));
        }

        [Test]
        public void ReplaceGame_MissionRosterChanged_PreservesExistingAbortDetection()
        {
            ReconnaissanceMission mission = new ReconnaissanceMission
            {
                InstanceID = "recovery-roster-mission",
                OwnerInstanceID = _faction.InstanceID,
                LocationInstanceID = _planet.InstanceID,
            };
            _game.AttachNode(mission, _planet);
            Officer first = new Officer
            {
                InstanceID = "recovery-roster-first",
                OwnerInstanceID = _faction.InstanceID,
            };
            Officer second = new Officer
            {
                InstanceID = "recovery-roster-second",
                OwnerInstanceID = _faction.InstanceID,
            };
            _game.AttachNode(first, mission);
            _game.AttachNode(second, mission);
            mission.Initiate(20);
            _game.MoveNode(first, _planet);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);

            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_game.Config)
            );

            Mission restored = recovered.Game.GetSceneNodeByInstanceID<Mission>(mission.InstanceID);
            Assert.That(restored.GetMainParticipants().Count, Is.EqualTo(1));
            Assert.That(
                restored.GetAbortReason(recovered.Game),
                Is.EqualTo(MissionCompletionReason.Failure)
            );
        }

        [Test]
        public void Capture_UnpublishedOwnershipChange_RequiresCompletedReactions()
        {
            Faction opponent = new() { InstanceID = "ownership-opponent" };
            _game.GetFactions().Add(opponent);
            PlanetOwnershipChangedResult change = _session
                .GetService<PlanetaryControlCommands>()
                .TransferPlanet(_planet, opponent);
            Assert.That(_session.CanCaptureSettledState, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerSnapshotCodec.Capture(_session)
            );

            _session
                .ExecuteCommandAsync(() =>
                {
                    _session.Pipeline.ProcessResults(
                        new GameResult[] { change },
                        processMessages: false
                    );
                    return true;
                })
                .GetAwaiter()
                .GetResult();
            MultiplayerSnapshot checkpoint = MultiplayerSnapshotCodec.Capture(_session);
            _session.ReplaceGame(
                MultiplayerSnapshotCodec.Restore(checkpoint.Payload, checkpoint.Hash)
            );
            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(checkpoint.Payload, checkpoint.Hash),
                TestGameData.Create(_game.Config)
            );

            Assert.That(
                recovered.Game.GetSceneNodeByInstanceID<Planet>(_planet.InstanceID).OwnerInstanceID,
                Is.EqualTo(opponent.InstanceID)
            );
            Assert.That(
                MultiplayerStateFingerprint.ComputeSimulation(recovered),
                Is.EqualTo(MultiplayerStateFingerprint.ComputeSimulation(_session))
            );
        }

        [Test]
        public void Constructor_StaleSavedEventDefinition_UsesCurrentCatalogActions()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameEvent previous = new GameEvent
            {
                InstanceID = "listener",
                Triggers = new List<GameTrigger> { new UnitCreatedTrigger() },
                Actions = new List<GameAction>
                {
                    new SetEventVariableAction { Key = "value", Operand = 1 },
                },
            };
            game.GetEventPool().Add(previous);
            GameEvent current = new GameEvent
            {
                InstanceID = "listener",
                Triggers = new List<GameTrigger> { new UnitCreatedTrigger() },
                Actions = new List<GameAction>
                {
                    new SetEventVariableAction { Key = "value", Operand = 2 },
                },
            };
            using GameSession session = new(
                game,
                TestGameData.Create(game.Config, gameEvents: new[] { current })
            );

            session.Results.Publish(new GameObjectCreatedResult());

            Assert.AreEqual(2, game.EventRuntime.GetVariable("value"));
        }

        [Test]
        public void Constructor_RetiredSavedEvent_RemovesDefinitionAndPreservesHistory()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "retired",
                        Triggers = new List<GameTrigger> { new UnitCreatedTrigger() },
                    }
                );
            game.EventRuntime.GetState("retired").ActivationCount = 3;
            using GameSession session = new(game, TestGameData.Create(game.Config));

            Assert.IsEmpty(game.GetEventPool());
            Assert.AreEqual(3, game.EventRuntime.GetState("retired").ActivationCount);
        }

        [Test]
        public void Constructor_NewForceScanner_ArmsFirstScanForNextTick()
        {
            Officer trainer = new Officer
            {
                InstanceID = "trainer",
                OwnerInstanceID = _faction.InstanceID,
                IsJediTrainer = true,
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = _game.Config.Jedi.DiscoveringForceUserThreshold,
            };
            _game.AttachNode(trainer, _planet);
            _session.Dispose();

            _session = new GameSession(_game, TestGameData.Create(_game.Config));

            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.AreEqual(_game.CurrentTick + 1, trainer.NextForceDiscoveryTick);
        }

        [Test]
        public void ForceDiscovery_MissionFoiledBeforeDeparture_ReschedulesUncapturedTrainer()
        {
            (GameRoot game, Planet planet, CapitalShip ship, Officer trainer, Regiment target) =
                CreateFleetMissionCaptureScene();
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            game.Config.ProbabilityTables.Mission.Evasion = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            trainer.IsJediTrainer = true;
            trainer.IsForceSensitive = true;
            trainer.IsForceEligible = true;
            trainer.ForceValue = game.Config.Jedi.DiscoveringForceUserThreshold;
            trainer.GrowsForceOnMission = false;
            using GameSession session = TestGameData.CreateSession(game);
            List<GameResult> resolved = new();
            session.Pipeline.ResultsResolved += resolved.AddRange;
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            game.CurrentTick = 10;

            Assert.IsTrue(
                session
                    .GetService<MissionCommands>()
                    .InitiateMission(CreateFleetMissionContext(game, planet, trainer, target))
            );

            Assert.AreEqual(
                MissionOutcome.Foiled,
                resolved.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.IsFalse(trainer.IsCaptured);
            Assert.AreSame(ship, trainer.GetParent());
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.AreEqual(11, trainer.NextForceDiscoveryTick);
        }

        [Test]
        public void ForceDiscovery_MissionAbortedAndOfficerMoved_ResumesAfterArrival()
        {
            Officer trainer = new Officer
            {
                InstanceID = "trainer",
                OwnerInstanceID = _faction.InstanceID,
                IsJediTrainer = true,
                IsForceSensitive = true,
                IsForceEligible = true,
                ForceValue = _game.Config.Jedi.DiscoveringForceUserThreshold,
            };
            _game.AttachNode(trainer, _planet);
            Planet destination = new Planet
            {
                InstanceID = "trainer-destination",
                OwnerInstanceID = _faction.InstanceID,
                IsColonized = true,
                PositionX = 20,
            };
            _game.AttachNode(destination, _planet.GetParent());
            _session.Dispose();
            _session = new GameSession(_game, TestGameData.Create(_game.Config));

            MissionCommands missions = _session.GetService<MissionCommands>();
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.IsTrue(
                missions.InitiateMission(
                    new MissionContext
                    {
                        MissionTypeID = DiplomacyMission.MissionTypeID,
                        Location = _planet,
                        MainParticipants = new() { trainer },
                    }
                )
            );
            Assert.IsFalse(trainer.IsDiscoveringForceUser);
            Assert.IsTrue(missions.AbortMission(trainer.GetParent().InstanceID));
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.AreEqual(_game.CurrentTick + 1, trainer.NextForceDiscoveryTick);

            Assert.IsTrue(
                _session
                    .GetService<MovementCommands>()
                    .TryRequestMove(new ISceneNode[] { trainer }, destination, _faction.InstanceID)
            );
            Assert.IsFalse(trainer.IsDiscoveringForceUser);
            int travelTicks = trainer.Movement.TicksRemaining();
            for (int tick = 0; tick < travelTicks; tick++)
                _session.Tick.ProcessTick();

            Assert.IsNull(trainer.Movement);
            Assert.IsTrue(trainer.IsDiscoveringForceUser);
            Assert.AreEqual(_game.CurrentTick + 1, trainer.NextForceDiscoveryTick);
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        public void ProcessResults_PlanetDestructionDestroysHeadquarters_PublishesLossAndVictory(
            bool mobileHeadquarters,
            bool neutral,
            bool selfDestruct
        )
        {
            Faction attacker = new Faction { InstanceID = "attacker" };
            _game.GetFactions().Add(attacker);
            Planet attackerHeadquarters = new Planet
            {
                InstanceID = "attacker-headquarters",
                OwnerInstanceID = attacker.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(attackerHeadquarters, _planet.GetParent());
            attacker.HQInstanceID = attackerHeadquarters.InstanceID;
            _faction.Settings.Headquarters = new HeadquartersSettings
            {
                IsMobile = mobileHeadquarters,
                FacilityTypeID = "headquarters",
            };
            _faction.HQInstanceID = _planet.InstanceID;
            _planet.IsHeadquarters = true;
            _planet.EnergyCapacity = 2;
            Building headquarters = null;
            if (mobileHeadquarters)
            {
                headquarters = new Building
                {
                    InstanceID = "headquarters",
                    TypeID = "headquarters",
                    OwnerInstanceID = _faction.InstanceID,
                    BuildingType = BuildingType.Headquarters,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                };
                _game.AttachNode(headquarters, _planet);
                _faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
            }
            if (neutral)
            {
                PlanetaryControlCommands control = _session.GetService<PlanetaryControlCommands>();
                _session.Pipeline.ProcessImmediate(new[] { control.ClearPlanetOwnership(_planet) });
            }
            Faction destroyer = selfDestruct ? _faction : attacker;
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            BombardmentResult bombardment = DestroyPlanet(_planet, destroyer);

            Assert.IsTrue(bombardment.PlanetDestroyed);
            Assert.IsTrue(bombardment.HeadquartersDestroyed);
            Assert.IsInstanceOf<HeadquartersDestroyedResult>(loss);
            Assert.IsEmpty(bombardment.Events.OfType<HeadquartersLostResult>());
            Assert.AreSame(headquarters, ((HeadquartersDestroyedResult)loss).Headquarters);
            Assert.AreSame(_faction, loss.Defender);
            Assert.AreSame(destroyer, loss.Attacker);
            Assert.AreSame(attacker, victory.Winner);
            CollectionAssert.AreEqual(new[] { _faction }, victory.DefeatedFactions);
            Assert.IsNull(_faction.HQInstanceID);
            PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
            foreach (Faction faction in new[] { _faction, attacker })
            {
                PlanetSnapshot snapshot = faction.Fog.Snapshots[sector.InstanceID].Planets[
                    _planet.InstanceID
                ];
                Assert.IsTrue(snapshot.IsDestroyed);
                Assert.IsFalse(snapshot.IsColonized);
                Assert.IsNull(snapshot.OwnerInstanceID);
            }
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Tick_PlacingFleetAndPassengersTogether_ScrapsOnlySelectedUnit(
            bool fleetFirst,
            bool scrapCarrier
        )
        {
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetFullPopularSupport(_faction.InstanceID);
            _game.AttachNode(destination, _planet.GetParent());
            Fleet fleet = CreateCombatFleet(_game, "fleet", _faction.InstanceID, _planet, 100, 0);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            carrier.Hyperdrive = 100;
            carrier.RegimentCapacity = 1;
            carrier.MaintenanceCost = scrapCarrier ? 1 : 0;
            Officer officer = EntityFactory.CreateOfficer("officer", _faction.InstanceID);
            _game.AttachNode(officer, carrier);
            Regiment regiment = CreateRegiment();
            regiment.MaintenanceCost = scrapCarrier ? 0 : 1;
            _game.MoveNode(regiment, carrier);
            IManufacturable victim = scrapCarrier ? carrier : regiment;
            victim.ConstructionCost = 20;
            Assert.IsTrue(
                _session.GetService<MovementCommands>().TryRequestMove(fleet, destination)
            );
            Assert.Greater(fleet.Movement.TicksRemaining(), 1);
            List<GameSelector> units = new()
            {
                new SelectFleets { InstanceID = fleet.InstanceID },
                new SelectOfficers { InstanceID = officer.InstanceID },
                new SelectRegiments { InstanceID = regiment.InstanceID },
            };
            if (!fleetFirst)
                units.Reverse();
            GameEvent placement = ScheduleAction(
                "PLACE",
                new PlaceUnitsAction { Units = units, DestinationInstanceID = _planet.InstanceID }
            );
            _session.GameEventCommands.InstallDefinitions(new[] { placement });
            _faction.NextMaintenanceAutoscrapTick = 1;
            int stockpile = _faction.RefinedMaterialStockpile;
            List<GameObjectAutoscrappedResult> losses = new();
            using var observation = _session.Results.Observe<GameObjectAutoscrappedResult>(
                results => losses.AddRange(results)
            );

            _session.Tick.ProcessTick();

            Assert.AreSame(victim, losses.Single().DestroyedObject);
            Assert.AreEqual(placement.InstanceID, losses.Single().SourceEventInstanceID);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<ISceneNode>(victim.InstanceID, true));
            Assert.AreEqual(
                stockpile + 20 / _game.Config.Production.ScrapRefundDivisor,
                _faction.RefinedMaterialStockpile
            );
            Assert.AreSame(_planet, officer.GetParent());
            Assert.AreSame(officer, _game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID));
            Assert.AreEqual(scrapCarrier, _planet.GetChildren<Regiment>().Contains(regiment));
            IManufacturable survivor = scrapCarrier ? regiment : carrier;
            Assert.AreSame(
                survivor,
                _game.GetSceneNodeByInstanceID<IManufacturable>(survivor.InstanceID)
            );
        }

        [Test]
        public void Tick_RepeatedPlacementOfAutoscrappedRegiment_DoesNotRestoreIt()
        {
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetFullPopularSupport(_faction.InstanceID);
            _game.AttachNode(destination, _planet.GetParent());
            Regiment regiment = CreateRegiment();
            regiment.MaintenanceCost = 1;
            Assert.IsTrue(
                _session.GetService<MovementCommands>().TryRequestMove(regiment, destination)
            );
            Assert.Greater(regiment.Movement.TicksRemaining(), 1);
            GameEvent placement = ScheduleAction(
                "PLACE",
                new PlaceUnitsAction
                {
                    UnitInstanceID = regiment.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            placement.Actions.Add(
                new PlaceUnitsAction
                {
                    UnitInstanceID = regiment.InstanceID,
                    DestinationInstanceID = _planet.InstanceID,
                }
            );
            _session.GameEventCommands.InstallDefinitions(new[] { placement });
            _faction.NextMaintenanceAutoscrapTick = 1;

            _session.Tick.ProcessTick();

            Assert.IsNull(regiment.GetParent());
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID, true));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Tick_FirstDestinationScrappedByEarlierOrder_UsesNextLiveDestination(bool send)
        {
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetFullPopularSupport(_faction.InstanceID);
            _game.AttachNode(destination, _planet.GetParent());
            Fleet fleet = CreateCombatFleet(_game, "fleet", _faction.InstanceID, _planet, 100, 0);
            CapitalShip carrier = fleet.GetChildren<CapitalShip>().Single();
            carrier.Hyperdrive = 100;
            carrier.RegimentCapacity = 1;
            carrier.MaintenanceCost = 1;
            Regiment regiment = CreateRegiment();
            Assert.IsTrue(
                _session.GetService<MovementCommands>().TryRequestMove(fleet, destination)
            );
            Assert.Greater(fleet.Movement.TicksRemaining(), 1);
            GameEvent placement = ScheduleAction(
                "PLACE",
                new PlaceUnitsAction
                {
                    UnitInstanceID = fleet.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            UnitTransferAction transfer = send ? new SendUnitsAction() : new PlaceUnitsAction();
            transfer.UnitInstanceID = regiment.InstanceID;
            transfer.Destination.Add(
                new SelectFirst
                {
                    Selectors =
                    {
                        new SelectCapitalShips { InstanceID = carrier.InstanceID },
                        new SelectPlanets { InstanceID = destination.InstanceID },
                    },
                }
            );
            placement.Actions.Add(transfer);
            _session.GameEventCommands.InstallDefinitions(new[] { placement });
            _faction.NextMaintenanceAutoscrapTick = 1;

            _session.Tick.ProcessTick();

            Assert.IsNull(_game.GetSceneNodeByInstanceID<CapitalShip>(carrier.InstanceID, true));
            Assert.AreSame(destination, regiment.GetParent());
            Assert.AreEqual(send, regiment.Movement != null);
        }

        [Test]
        public void Tick_SentUnitAutoscrappedOnArrival_TriggersLossForSendingEvent()
        {
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetFullPopularSupport(_faction.InstanceID);
            _game.AttachNode(destination, _planet.GetParent());
            Regiment regiment = CreateRegiment();
            regiment.MaintenanceCost = 1;
            GameEvent send = ScheduleAction(
                "SEND",
                new SendUnitsAction
                {
                    UnitInstanceID = regiment.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            GameEvent loss = new()
            {
                InstanceID = "LOSS",
                Triggers =
                {
                    new UnitDestroyedTrigger
                    {
                        UnitInstanceID = regiment.InstanceID,
                        SourceEventInstanceID = send.InstanceID,
                        Reason = UnitDestructionReason.Maintenance,
                    },
                },
            };
            GameEvent arrival = new()
            {
                InstanceID = "ARRIVAL",
                Triggers = { new UnitArrivedTrigger { UnitInstanceID = regiment.InstanceID } },
            };
            _session.GameEventCommands.InstallDefinitions(new[] { send, loss, arrival });
            _session.Tick.ProcessTick();
            Assert.AreEqual(send.InstanceID, regiment.Movement?.SourceEventInstanceID);
            TestMovement.AdvanceTo(regiment.Movement, regiment.Movement.TransitTicks - 1);
            _faction.NextMaintenanceAutoscrapTick = _game.CurrentTick + 1;

            _session.Tick.ProcessTick();

            Assert.IsNull(_game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID, true));
            Assert.AreEqual(1, _game.EventRuntime.GetState(loss.InstanceID).ActivationCount);
            Assert.Zero(_game.EventRuntime.GetState(arrival.InstanceID).ActivationCount);
        }

        [Test]
        public void Tick_PlacedMobileHeadquarters_ReportsLossAtNewLocation()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            GameEvent placement = ScheduleAction(
                "PLACE_HQ",
                new PlaceUnitsAction
                {
                    UnitInstanceID = headquarters.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                destination,
                HeadquartersLossOutcome.Destroyed,
                attacker: attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { placement, reaction });
            _session.Tick.ProcessTick();

            Assert.AreSame(destination, headquarters.GetParent());
            Assert.IsFalse(_planet.IsHeadquarters);
            Assert.IsTrue(destination.IsHeadquarters);
            Assert.AreEqual(destination.InstanceID, _faction.HQInstanceID);
            Assert.IsTrue(DestroyPlanet(destination, attacker).HeadquartersDestroyed);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [Test]
        public void ProcessResults_ReclaimedCapitalWithMobileHeadquarters_RemainsAnObjective()
        {
            (Faction empire, Building hq) = ConfigureMobileHeadquartersVictory();
            _game.Summary.VictoryCondition = GameVictoryCondition.Conquest;
            empire.Settings.ConquestOfficerInstanceIDs.Add("leader");
            _faction.Settings.ConquestOfficerInstanceIDs.Add("hero");
            Planet capital = _game.GetSceneNodeByInstanceID<Planet>(empire.HQInstanceID);
            capital.EnergyCapacity = 2;
            capital.PositionX = 100;
            capital.SetPopularSupport(_faction.InstanceID, 100);
            Planet refuge = CreatePlanet("refuge", empire.InstanceID, 75);
            refuge.SetPopularSupport(empire.InstanceID, 100);
            _game.AttachNode(refuge, _planet.GetParent());
            Officer leader = EntityFactory.CreateOfficer("leader", empire.InstanceID);
            _game.AttachNode(leader, refuge);
            _game.AttachNode(EntityFactory.CreateOfficer("hero", _faction.InstanceID), _planet);
            PlanetaryControlCommands control = _session.GetService<PlanetaryControlCommands>();
            _session.Pipeline.ProcessImmediate(new[] { control.TransferPlanet(capital, _faction) });
            GameEvent placement = ScheduleAction(
                "PLACE_HQ",
                new PlaceUnitsAction
                {
                    UnitInstanceID = hq.InstanceID,
                    DestinationInstanceID = capital.InstanceID,
                }
            );
            _session.GameEventCommands.InstallDefinitions(new[] { placement });
            _session.Tick.ProcessTick();
            Assert.AreEqual(capital.InstanceID, _faction.HQInstanceID);
            VictoryResult victory = null;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            _session.Pipeline.ProcessImmediate(new[] { control.TransferPlanet(capital, empire) });

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsTrue(capital.IsHeadquarters);
            Assert.IsFalse(empire.HasLostHeadquarters);
            Assert.IsTrue(DestroyPlanet(capital, _faction).HeadquartersDestroyed);
            Assert.IsTrue(empire.HasLostHeadquarters);
            Assert.IsNull(victory);
            Assert.IsTrue(
                _session.GetService<CaptiveCommands>().TryCaptureOfficer(leader, _faction)
            );
            Assert.AreSame(_faction, victory?.Winner);
        }

        [Test]
        public void ProcessResults_PlanetDestroyed_DisabledMobileHeadquartersIsLost()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            headquarters.IsEnabled = false;
            HeadquartersLostResult loss = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;

            BombardmentResult bombardment = DestroyPlanet(_planet, attacker);

            CollectionAssert.Contains(bombardment.DestroyedBuildings, headquarters);
            Assert.AreSame(headquarters, ((HeadquartersDestroyedResult)loss).Headquarters);
            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<Building>(
                    headquarters.InstanceID,
                    includeDisabled: true
                )
            );
        }

        [Test]
        public void ProcessResults_MilitaryBombardmentDestroysHeadquarters_DeclaresVictory()
        {
            _game.Summary.VictoryCondition = GameVictoryCondition.Headquarters;
            _faction.Settings.Headquarters = new HeadquartersSettings { IsBombardable = true };
            _faction.HQInstanceID = _planet.InstanceID;
            _planet.IsHeadquarters = true;
            _planet.EnergyCapacity = 1;
            Faction attacker = new Faction { InstanceID = "attacker" };
            _game.GetFactions().Add(attacker);
            Planet attackerHeadquarters = new Planet
            {
                InstanceID = "attacker-headquarters",
                OwnerInstanceID = attacker.InstanceID,
                IsColonized = true,
                IsHeadquarters = true,
            };
            _game.AttachNode(attackerHeadquarters, _planet.GetParent());
            attacker.HQInstanceID = attackerHeadquarters.InstanceID;
            Fleet fleet = EntityFactory.CreateFleet("bombardment-fleet", attacker.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "bombardment-ship",
                OwnerInstanceID = attacker.InstanceID,
                Bombardment = 1,
                CurrentHullStrength = 100,
                MaxHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(ship, fleet);
            _game.Random = new MaximumRNG();
            _session.Dispose();
            _session = new GameSession(_game, TestGameData.Create(_game.Config));
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            BombardmentResult bombardment = _session
                .GetService<BombardmentCommands>()
                .TryExecute(new[] { fleet }, _planet, BombardmentType.Military);

            Assert.IsTrue(bombardment.HeadquartersDestroyed);
            Assert.IsInstanceOf<HeadquartersDestroyedResult>(loss);
            Assert.AreSame(_faction, loss.Defender);
            Assert.AreSame(attacker, loss.Attacker);
            Assert.AreSame(attacker, victory.Winner);
        }

        [TestCase(BombardmentType.Military, 6)]
        [TestCase(BombardmentType.General, 14)]
        public void ProcessResults_BombardedMobileHeadquarters_TriggersOneLossAndVictory(
            BombardmentType type,
            int seed
        )
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            _faction.Settings.Headquarters.IsBombardable = true;
            Fleet fleet = CreateCombatFleet(
                _game,
                "bombardment",
                attacker.InstanceID,
                _planet,
                100,
                0
            );
            fleet.GetChildren<CapitalShip>().Single().Bombardment = 1;
            // Keep the first seeded roll for bombardment when the session initializes.
            attacker.ResearchState.NextRefreshTick = 1;
            _game.Random = new SystemRandomProvider(seed);
            _session.Dispose();
            _session = new GameSession(_game, TestGameData.Create(_game.Config));
            GameEvent reaction = HeadquartersLossEvent(
                _planet,
                HeadquartersLossOutcome.Destroyed,
                attacker: attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { reaction });
            List<HeadquartersLostResult> losses = new();
            _session.Pipeline.HeadquartersLost += losses.Add;
            VictoryResult victory = null;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            BombardmentResult bombardment = _session
                .GetService<BombardmentCommands>()
                .TryExecute(new[] { fleet }, _planet, type);

            Assert.IsTrue(bombardment.HeadquartersDestroyed);
            CollectionAssert.AreEqual(new[] { headquarters }, bombardment.DestroyedBuildings);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID));
            Assert.IsFalse(_planet.IsHeadquarters);
            Assert.AreSame(
                headquarters,
                ((HeadquartersDestroyedResult)losses.Single()).Headquarters
            );
            Assert.AreSame(attacker, victory?.Winner);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProcessResults_NeutralFixedHeadquarters_OnlyEnemyCaptureWins(bool reclaimed)
        {
            _game.Summary.VictoryCondition = GameVictoryCondition.Headquarters;
            _faction.Settings.Headquarters = new HeadquartersSettings();
            _faction.HQInstanceID = _planet.InstanceID;
            _planet.IsHeadquarters = true;
            Faction opponent = new Faction { InstanceID = "opponent" };
            _game.GetFactions().Add(opponent);
            Planet opponentHeadquarters = new Planet
            {
                InstanceID = "opponent-headquarters",
                OwnerInstanceID = opponent.InstanceID,
                IsColonized = true,
                IsHeadquarters = true,
            };
            _game.AttachNode(opponentHeadquarters, _planet.GetParent());
            opponent.HQInstanceID = opponentHeadquarters.InstanceID;
            GameEvent neutralized = HeadquartersLossEvent(
                _planet,
                HeadquartersLossOutcome.Neutralized
            );
            GameEvent captured = HeadquartersLossEvent(
                _planet,
                HeadquartersLossOutcome.Captured,
                "CAPTURE",
                opponent
            );
            captured.InstanceID = "HQ_CAPTURED";
            _session.GameEventCommands.InstallDefinitions(new[] { neutralized, captured });
            List<HeadquartersLostResult> losses = new();
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += losses.Add;
            _session.Pipeline.VictoryDeclared += result => victory = result;
            PlanetaryControlCommands control = _session.GetService<PlanetaryControlCommands>();

            _session.Pipeline.ProcessImmediate(new[] { control.ClearPlanetOwnership(_planet) });

            Assert.IsInstanceOf<HeadquartersNeutralizedResult>(losses.Single());
            Assert.AreSame(_faction, losses[0].Defender);
            Assert.IsNull(losses[0].Attacker);
            Assert.AreEqual(1, _game.EventRuntime.GetState(neutralized.InstanceID).ActivationCount);
            Assert.IsNull(victory);
            Assert.AreEqual(_planet.InstanceID, _faction.HQInstanceID);
            Assert.IsFalse(_faction.HasLostHeadquarters);

            PlanetOwnershipChangedResult change = control.TransferPlanet(
                _planet,
                reclaimed ? _faction : opponent
            );
            change.SourceEventInstanceID = "CAPTURE";
            _session.Pipeline.ProcessImmediate(new[] { change });

            Assert.AreEqual(reclaimed, _planet.IsHeadquarters);
            Assert.AreEqual(!reclaimed, _faction.HasLostHeadquarters);
            Assert.AreEqual(reclaimed ? 1 : 2, losses.Count);
            Assert.AreEqual(
                reclaimed ? 0 : 1,
                _game.EventRuntime.GetState(captured.InstanceID).ActivationCount
            );
            Assert.AreSame(reclaimed ? null : opponent, victory?.Winner);
        }

        [Test]
        public void ProcessResults_SabotagedMobileHeadquarters_DeclaresVictory()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;
            Officer saboteur = EntityFactory.CreateOfficer("saboteur", attacker.InstanceID);
            _game.DeleteNode(headquarters);

            _session.Pipeline.ProcessImmediate(
                new GameResult[]
                {
                    new GameObjectSabotagedResult
                    {
                        DestroyedObject = headquarters,
                        DestroyedBy = saboteur,
                        Context = _planet,
                    },
                }
            );

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsNull(_faction.HQInstanceID);
            Assert.IsInstanceOf<HeadquartersDestroyedResult>(loss);
            Assert.AreSame(attacker, loss.Attacker);
            Assert.AreSame(attacker, victory.Winner);
        }

        [TestCase(true, true, HeadquartersLossOutcome.Destroyed)]
        [TestCase(false, false, HeadquartersLossOutcome.Destroyed)]
        [TestCase(false, true, HeadquartersLossOutcome.Captured)]
        public void Tick_HeadquartersLostOnArrival_TriggersForSendingEvent(
            bool blockaded,
            bool canTransfer,
            HeadquartersLossOutcome expectedOutcome
        )
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            headquarters.ManufacturingFactionInstanceIDs = new List<string> { _faction.InstanceID };
            if (canTransfer)
                headquarters.ManufacturingFactionInstanceIDs.Add(attacker.InstanceID);

            GameEvent send = ScheduleAction(
                "MOVE_HQ",
                new SendUnitsAction
                {
                    UnitInstanceID = headquarters.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                destination,
                expectedOutcome,
                send.InstanceID,
                attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { send, reaction });
            _session.Tick.ProcessTick();
            Assert.AreEqual(send.InstanceID, headquarters.Movement?.SourceEventInstanceID);

            // The journey is complete when control changes. There is no time to divert.
            TestMovement.AdvanceTo(headquarters.Movement, headquarters.Movement.TransitTicks);
            if (blockaded)
            {
                _planet.EnergyCapacity = 0;
                CreateCombatFleet(_game, "blockade", attacker.InstanceID, destination, 100, 0);
            }
            else
            {
                PlanetOwnershipChangedResult change = _session
                    .GetService<PlanetaryControlCommands>()
                    .TransferPlanet(destination, attacker);
                _session.Pipeline.ProcessImmediate(new[] { change });
            }

            _session.Tick.ProcessTick();

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [Test]
        public void Tick_HeadquartersSentAfterRecapture_IgnoresEarlierTransfer()
        {
            (Faction attacker, Building hq) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            GameEvent orders = ScheduleAction("ORDERS", Transfer(destination, attacker));
            orders.Actions.Add(Transfer(destination, _faction));
            orders.Actions.Add(
                new SendUnitsAction
                {
                    UnitInstanceID = hq.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            orders.Actions.Add(Transfer(_planet, attacker));
            _session.GameEventCommands.InstallDefinitions(new[] { orders });
            List<VictoryResult> victories = new();
            _session.Pipeline.VictoryDeclared += victories.Add;

            _session.Tick.ProcessTick();

            Assert.AreSame(destination, hq.GetParent());
            Assert.IsNull(hq.Movement.NextLeg);
            TestMovement.AdvanceTo(hq.Movement, hq.Movement.TransitTicks);
            _session.Tick.ProcessTick();
            Assert.AreEqual(destination.InstanceID, _faction.HQInstanceID);
            Assert.IsFalse(_faction.HasLostHeadquarters);
            Assert.IsEmpty(victories);

            static ChangeOwnerAction Transfer(Planet planet, Faction owner) =>
                new()
                {
                    FactionInstanceID = owner.InstanceID,
                    Planets = { new SelectPlanets { InstanceID = planet.InstanceID } },
                };
        }

        [Test]
        public void Tick_PlayerRelocationCutOffByScript_IdentifiesCaptureEvent()
        {
            (Faction attacker, Building hq) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            Assert.IsTrue(_session.GetService<HeadquartersCommands>().TryRelocate(hq, destination));
            GameEvent capture = ScheduleAction(
                "CAPTURE",
                new ChangeOwnerAction
                {
                    FactionInstanceID = attacker.InstanceID,
                    Planets =
                    {
                        new SelectPlanets { InstanceID = _planet.InstanceID },
                        new SelectPlanets { InstanceID = destination.InstanceID },
                    },
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                destination,
                HeadquartersLossOutcome.Destroyed,
                capture.InstanceID,
                attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { capture, reaction });

            _session.Tick.ProcessTick();

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Tick_ScriptedBlockadeCutsOffHeadquarters_ResolvesLossOnArrival(
            bool scriptedRelocation
        )
        {
            (Faction attacker, Building hq) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            Planet staging = _game.GetSceneNodeByInstanceID<Planet>(attacker.HQInstanceID);
            staging.PositionX = 99;
            Fleet fleet = CreateCombatFleet(
                _game,
                "blockade",
                attacker.InstanceID,
                staging,
                100,
                0
            );
            GameEvent blockade = ScheduleAction(
                "BLOCKADE",
                new SendUnitsAction
                {
                    UnitInstanceID = fleet.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            blockade.Schedule.At.Tick = 2;
            List<GameEvent> events = new() { blockade };
            if (scriptedRelocation)
                events.Add(
                    ScheduleAction(
                        "MOVE_HQ",
                        new SendUnitsAction
                        {
                            UnitInstanceID = hq.InstanceID,
                            DestinationInstanceID = destination.InstanceID,
                        }
                    )
                );
            else
                Assert.IsTrue(
                    _session.GetService<HeadquartersCommands>().TryRelocate(hq, destination)
                );

            GameEvent reaction = HeadquartersLossEvent(
                destination,
                HeadquartersLossOutcome.Destroyed,
                scriptedRelocation ? "MOVE_HQ" : null,
                attacker
            );
            events.Add(reaction);
            _session.GameEventCommands.InstallDefinitions(events);
            _session.Tick.ProcessTick();
            Assert.IsNotNull(hq.Movement);
            _planet.EnergyCapacity = 0;
            _session.Tick.ProcessTick();
            Assert.AreEqual(blockade.InstanceID, fleet.Movement?.SourceEventInstanceID);

            _session.Tick.ProcessTick();

            Assert.IsFalse(_faction.HasLostHeadquarters);
            Assert.IsNotNull(hq.Movement);
            hq.Movement.Advance(hq.Movement.TicksRemaining() - 1, destination.GetPosition());
            _session.Tick.ProcessTick();

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [Test]
        public void Tick_DisabledHeadquartersArrivingAtBlockade_DivertsAfterReactivation()
        {
            (Faction attacker, Building hq) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            GameEvent send = ScheduleAction(
                "MOVE_HQ",
                new SendUnitsAction
                {
                    UnitInstanceID = hq.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            send.Actions.Add(
                new SetNodeStateAction
                {
                    InstanceID = hq.InstanceID,
                    State = SceneNodeState.Inactive,
                }
            );
            GameEvent resume = ScheduleAction(
                "RESUME",
                new SetNodeStateAction { InstanceID = hq.InstanceID, State = SceneNodeState.Active }
            );
            resume.Schedule.At.Tick = 3;
            _session.GameEventCommands.InstallDefinitions(new[] { send, resume });
            _session.Tick.ProcessTick();
            Planet staging = _game.GetSceneNodeByInstanceID<Planet>(attacker.HQInstanceID);
            staging.PositionX = 99;
            Fleet fleet = CreateCombatFleet(
                _game,
                "blockade",
                attacker.InstanceID,
                staging,
                100,
                0
            );
            Assert.IsTrue(
                _session.GetService<MovementCommands>().TryRequestMove(fleet, destination)
            );

            _session.Tick.ProcessTick();

            Assert.IsFalse(hq.IsEnabled);
            Assert.AreSame(destination, hq.GetParent());
            Assert.AreEqual(send.InstanceID, hq.Movement.SourceEventInstanceID);
            _session.Tick.ProcessTick();
            Assert.IsTrue(hq.IsEnabled);
            Assert.AreSame(destination, hq.GetParent());
            hq.Movement.Advance(hq.Movement.TicksRemaining() - 1, destination.GetPosition());
            _session.Tick.ProcessTick();

            Assert.AreSame(_planet, hq.GetParent());
            Assert.IsNotNull(hq.Movement);
            Assert.AreEqual(send.InstanceID, hq.Movement.SourceEventInstanceID);
            hq.Movement.Advance(hq.Movement.TicksRemaining() - 1, _planet.GetPosition());
            _session.Tick.ProcessTick();
            Assert.IsTrue(_planet.IsHeadquarters);
            Assert.IsFalse(_faction.HasLostHeadquarters);
        }

        [TestCase(typeof(BlockadeChangedResult), true)]
        [TestCase(typeof(BlockadeChangedResult), false)]
        [TestCase(typeof(PlanetOwnershipChangedResult), true)]
        [TestCase(typeof(PlanetOwnershipChangedResult), false)]
        [TestCase(typeof(BombardmentResult), true)]
        [TestCase(typeof(BombardmentResult), false)]
        public void Tick_MobileHeadquartersDestinationLost_DivertsOrReportsSendingEvent(
            Type cause,
            bool canReturn
        )
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            GameEvent send = ScheduleAction(
                "MOVE_HQ",
                new SendUnitsAction
                {
                    UnitInstanceID = headquarters.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                destination,
                HeadquartersLossOutcome.Destroyed,
                send.InstanceID,
                attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { send, reaction });
            _session.Tick.ProcessTick();
            Assert.Greater(headquarters.Movement.TicksRemaining(), 1);
            Assert.IsFalse(_planet.IsHeadquarters);
            Assert.IsNull(_faction.HQInstanceID);

            if (!canReturn)
                _planet.EnergyCapacity = 0;

            if (cause == typeof(BombardmentResult))
            {
                Assert.IsTrue(DestroyPlanet(destination, attacker).PlanetDestroyed);
            }
            else if (cause == typeof(BlockadeChangedResult))
            {
                Planet staging = _game.GetSceneNodeByInstanceID<Planet>(attacker.HQInstanceID);
                staging.PositionX = 99;
                Fleet fleet = CreateCombatFleet(
                    _game,
                    "blockade",
                    attacker.InstanceID,
                    staging,
                    100,
                    0
                );
                Assert.IsTrue(
                    _session.GetService<MovementCommands>().TryRequestMove(fleet, destination)
                );
                _session.Tick.ProcessTick();

                Assert.AreSame(destination, headquarters.GetParent());
                Assert.IsNotNull(headquarters.Movement);
                Assert.IsFalse(_faction.HasLostHeadquarters);

                headquarters.Movement.Advance(
                    headquarters.Movement.TicksRemaining() - 1,
                    destination.GetPosition()
                );
                _session.Tick.ProcessTick();
            }
            else
            {
                PlanetOwnershipChangedResult change = _session
                    .GetService<PlanetaryControlCommands>()
                    .TransferPlanet(destination, attacker);
                _session.Pipeline.ProcessImmediate(new[] { change });
            }

            if (!canReturn)
            {
                Assert.IsNull(_game.GetSceneNodeByInstanceID<Building>(headquarters.InstanceID));
                Assert.IsTrue(_faction.HasLostHeadquarters);
                Assert.AreEqual(
                    1,
                    _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount
                );
                return;
            }

            Assert.AreSame(_planet, headquarters.GetParent());
            Assert.AreEqual(send.InstanceID, headquarters.Movement.SourceEventInstanceID);
            if (cause == typeof(BlockadeChangedResult))
            {
                Assert.AreEqual(
                    _planet.InstanceID,
                    headquarters.Movement.DestinationPlanetInstanceID
                );
                Assert.IsNull(headquarters.Movement.NextLeg);
            }
            else
            {
                Assert.AreEqual(
                    destination.InstanceID,
                    headquarters.Movement.DestinationPlanetInstanceID
                );
                Assert.AreEqual(
                    _planet.InstanceID,
                    headquarters.Movement.NextLeg.DestinationPlanetInstanceID
                );
            }
            Assert.IsFalse(_planet.IsHeadquarters);
            headquarters.Movement.Advance(
                headquarters.Movement.TicksRemaining() - 1,
                _planet.GetPosition()
            );
            _session.Tick.ProcessTick();

            Assert.IsNull(headquarters.Movement);
            Assert.IsTrue(_planet.IsHeadquarters);
            Assert.IsFalse(_faction.HasLostHeadquarters);
            Assert.AreEqual(0, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [TestCase(90, false, HeadquartersLossOutcome.Captured)]
        [TestCase(49, false, HeadquartersLossOutcome.Neutralized)]
        [TestCase(50, false, HeadquartersLossOutcome.Captured)]
        [TestCase(59, false, HeadquartersLossOutcome.Captured)]
        [TestCase(90, true, HeadquartersLossOutcome.Neutralized)]
        public void Tick_ScriptedLastRegimentDeparture_IdentifiesSendingEvent(
            int opposingSupport,
            bool neighboringHeadquarters,
            HeadquartersLossOutcome outcome
        )
        {
            Faction attacker = new() { InstanceID = "attacker" };
            _game.GetFactions().Add(attacker);
            Planet headquarters = _planet;
            if (neighboringHeadquarters)
            {
                headquarters = CreatePlanet("headquarters", _faction.InstanceID, 20);
                headquarters.SetPopularSupport(_faction.InstanceID, 60);
                headquarters.SetPopularSupport(attacker.InstanceID, 40);
                _game.AttachNode(headquarters, _planet.GetParent());
            }
            _faction.Settings.Headquarters = new HeadquartersSettings();
            _faction.HQInstanceID = headquarters.InstanceID;
            headquarters.IsHeadquarters = true;
            _planet.SetPopularSupport(_faction.InstanceID, 100 - opposingSupport);
            _planet.SetPopularSupport(attacker.InstanceID, opposingSupport);
            Regiment guard = CreateRegiment();
            Planet destination = CreatePlanet("destination", _faction.InstanceID, 100);
            destination.SetPopularSupport(_faction.InstanceID, 100);
            _game.AttachNode(destination, _planet.GetParent());
            GameEvent send = ScheduleAction(
                "WITHDRAW",
                new SendUnitsAction
                {
                    UnitInstanceID = guard.InstanceID,
                    DestinationInstanceID = destination.InstanceID,
                }
            );
            GameEvent reaction = HeadquartersLossEvent(headquarters, outcome, send.InstanceID);
            GameEvent anyLoss = new()
            {
                InstanceID = "ANY_LOSS",
                Triggers = { new HeadquartersLostTrigger() },
            };
            _session.GameEventCommands.InstallDefinitions(new[] { send, reaction, anyLoss });
            List<HeadquartersLostResult> losses = new();
            _session.Pipeline.HeadquartersLost += losses.Add;

            _session.Tick.ProcessTick();

            Assert.AreEqual(1, losses.Count);
            Assert.AreEqual(1, _game.EventRuntime.GetState(anyLoss.InstanceID).ActivationCount);
            Assert.AreEqual(send.InstanceID, guard.Movement?.SourceEventInstanceID);
            Assert.IsFalse(headquarters.IsHeadquarters);
            Assert.AreEqual(
                headquarters.OwnerInstanceID == attacker.InstanceID,
                _faction.HasLostHeadquarters
            );
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [TestCase(false, HeadquartersLossOutcome.Captured)]
        [TestCase(true, HeadquartersLossOutcome.Destroyed)]
        public void Tick_HeadquartersCapturedBeforeCleanup_UsesFirstLoss(
            bool capturePlanet,
            HeadquartersLossOutcome outcome
        )
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            ChangeOwnerAction transfer = new() { FactionInstanceID = attacker.InstanceID };
            if (capturePlanet)
                transfer.Planets.Add(new SelectPlanets { InstanceID = _planet.InstanceID });
            else
                transfer.Units.Add(new SelectBuildings { InstanceID = headquarters.InstanceID });
            GameEvent capture = ScheduleAction("CAPTURE", transfer);
            GameEvent cleanup = ScheduleAction(
                "CLEANUP",
                new DestroyUnitsAction
                {
                    Selectors = { new SelectBuildings { InstanceID = headquarters.InstanceID } },
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                _planet,
                outcome,
                capture.InstanceID,
                attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { capture, cleanup, reaction });
            List<HeadquartersLostResult> losses = new();
            _session.Pipeline.HeadquartersLost += losses.Add;

            _session.Tick.ProcessTick();

            Assert.AreEqual(1, _game.EventRuntime.GetState(cleanup.InstanceID).ActivationCount);
            Assert.AreEqual(capture.InstanceID, losses.Single().SourceEventInstanceID);
            Assert.AreSame(_planet, losses.Single().Planet);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [Test]
        public void Tick_InactiveHeadquartersPlanetCaptured_RecordsLossBeforeReload()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            GameEvent disable = ScheduleAction(
                "DISABLE",
                new SetNodeStateAction
                {
                    InstanceID = headquarters.InstanceID,
                    State = SceneNodeState.Inactive,
                }
            );
            GameEvent capture = ScheduleAction(
                "CAPTURE",
                new ChangeOwnerAction
                {
                    FactionInstanceID = attacker.InstanceID,
                    Planets = { new SelectPlanets { InstanceID = _planet.InstanceID } },
                }
            );
            GameEvent reaction = HeadquartersLossEvent(
                _planet,
                HeadquartersLossOutcome.Destroyed,
                capture.InstanceID,
                attacker
            );
            _session.GameEventCommands.InstallDefinitions(new[] { disable, capture, reaction });
            VictoryResult victory = null;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            _session.Tick.ProcessTick();

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsFalse(_planet.IsHeadquarters);
            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<Building>(
                    headquarters.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(attacker, victory?.Winner);
            Assert.AreEqual(1, _game.EventRuntime.GetState(reaction.InstanceID).ActivationCount);
        }

        [Test]
        public void ProcessResults_MobileHeadquartersDestroyedOnArrival_DeclaresVictory()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;
            Fleet blockadingFleet = EntityFactory.CreateFleet("blockade", attacker.InstanceID);
            _game.DeleteNode(headquarters);

            _session.Pipeline.ProcessImmediate(
                new GameResult[]
                {
                    new GameObjectDestroyedOnArrivalResult
                    {
                        DestroyedObject = headquarters,
                        DestroyedBy = blockadingFleet,
                        Context = _planet,
                    },
                }
            );

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsNull(_faction.HQInstanceID);
            Assert.IsInstanceOf<HeadquartersDestroyedResult>(loss);
            Assert.AreSame(attacker, loss.Attacker);
            Assert.AreSame(attacker, victory.Winner);
        }

        [Test]
        public void ProcessResults_MobileHeadquartersOwnershipTransferred_DeclaresVictory()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            List<GameResult> ownershipChanges = _session
                .GetService<PlanetaryControlCommands>()
                .ChangeOwnership(
                    attacker,
                    Array.Empty<Planet>(),
                    new ISceneNode[] { headquarters }
                );
            _session.Pipeline.ProcessImmediate(ownershipChanges);

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsNull(_faction.HQInstanceID);
            Assert.IsInstanceOf<HeadquartersCapturedResult>(loss);
            Assert.AreSame(attacker, loss.Attacker);
            Assert.AreEqual(attacker.InstanceID, headquarters.OwnerInstanceID);
            Assert.AreSame(attacker, victory.Winner);
        }

        [Test]
        public void ProcessResults_ScrappedMobileHeadquarters_DeclaresVictory()
        {
            (Faction attacker, Building headquarters) = ConfigureMobileHeadquartersVictory();
            HeadquartersLostResult loss = null;
            VictoryResult victory = null;
            _session.Pipeline.HeadquartersLost += result => loss = result;
            _session.Pipeline.VictoryDeclared += result => victory = result;

            bool scrapped = _session
                .GetService<MaintenanceCommands>()
                .TryScrap(new IManufacturable[] { headquarters }, _faction.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsNull(_faction.HQInstanceID);
            Assert.IsInstanceOf<HeadquartersDestroyedResult>(loss);
            Assert.AreSame(attacker, victory.Winner);
        }

        [Test]
        public void Constructor_LoadedDestroyedProducer_ClearsLocalAndRemoteOrdersBeforeTick()
        {
            string saveDirectoryPath = Path.Combine(
                Path.GetTempPath(),
                "rebellion-destroyed-production-" + Guid.NewGuid().ToString("N")
            );
            try
            {
                _planet.EnergyCapacity = 5;
                Planet remote = new Planet
                {
                    InstanceID = "remote-destination",
                    OwnerInstanceID = _faction.InstanceID,
                    IsColonized = true,
                };
                _game.AttachNode(remote, _planet.GetParent());
                Building localOrder = new Building
                {
                    InstanceID = "local-order",
                    OwnerInstanceID = _faction.InstanceID,
                    ProducerOwnerID = _faction.InstanceID,
                    ProducerPlanetID = _planet.InstanceID,
                    BuildingType = BuildingType.Mine,
                    ManufacturingStatus = ManufacturingStatus.Building,
                    MaintenanceCost = 7,
                };
                Regiment remoteOrder = new Regiment
                {
                    InstanceID = "remote-order",
                    OwnerInstanceID = _faction.InstanceID,
                    ProducerOwnerID = _faction.InstanceID,
                    ProducerPlanetID = _planet.InstanceID,
                    ManufacturingStatus = ManufacturingStatus.Building,
                    MaintenanceCost = 11,
                };
                _game.AttachNode(localOrder, _planet);
                _game.AttachNode(remoteOrder, remote);
                _planet.IsDestroyed = true;
                Assert.AreEqual(18, _faction.GetTotalProjectedMaintenanceCost());
                SaveGameManager saves = new SaveGameManager(saveDirectoryPath);
                saves.SaveGameData(_game, "destroyed-production");
                GameRoot loaded = saves.LoadGameData("destroyed-production");
                using GameSession session = new GameSession(
                    loaded,
                    TestGameData.Create(_game.Config)
                );
                Planet producer = loaded.GetSceneNodeByInstanceID<Planet>(_planet.InstanceID);
                Faction owner = loaded.GetFactionByOwnerInstanceID(_faction.InstanceID);

                Assert.That(session.CanCaptureSettledState, Is.True);
                Assert.IsNull(producer.OwnerInstanceID);
                Assert.IsEmpty(producer.GetManufacturingQueue());
                Assert.IsNull(loaded.GetSceneNodeByInstanceID<ISceneNode>(localOrder.InstanceID));
                Assert.IsNull(loaded.GetSceneNodeByInstanceID<ISceneNode>(remoteOrder.InstanceID));
                Assert.Zero(owner.GetTotalProjectedMaintenanceCost());

                new ManufacturingTickProcessor(
                    session.GetService<ManufacturingCommands>(),
                    session.GetService<MovementCommands>()
                ).ProcessTick(loaded);

                Assert.IsEmpty(producer.GetManufacturingQueue());
                Assert.Zero(owner.GetTotalProjectedMaintenanceCost());
                Assert.IsFalse(producer.IsColonized);
                Assert.IsTrue(
                    loaded.GetSceneNodeByInstanceID<Planet>(remote.InstanceID).IsColonized
                );
            }
            finally
            {
                if (Directory.Exists(saveDirectoryPath))
                    Directory.Delete(saveDirectoryPath, recursive: true);
            }
        }

        [Test]
        public void Constructor_NullContent_ThrowsArgumentNullException()
        {
            ArgumentNullException exception = Assert.Throws<ArgumentNullException>(() =>
                new GameSession(_game, null)
            );

            Assert.AreEqual("gameData", exception.ParamName);
        }

        [Test]
        public void Constructor_NullGame_ThrowsInvalidOperationException()
        {
            Assert.Throws<InvalidOperationException>(() =>
                new GameSession(null, TestGameData.Create(_game.Config))
            );
        }

        [Test]
        public void Constructor_FactionWithoutResearchTimer_SchedulesRefresh()
        {
            Assert.Greater(_faction.ResearchState.NextRefreshTick, _game.CurrentTick);
        }

        [Test]
        public void Constructor_MobileHeadquarters_EnablesRelocation()
        {
            _faction.Settings = new FactionSettings
            {
                Headquarters = new HeadquartersSettings { IsMobile = true },
            };
            _faction.HQInstanceID = _planet.InstanceID;
            _planet.EnergyCapacity = 1;
            Building headquarters = new Building
            {
                InstanceID = "headquarters",
                OwnerInstanceID = _faction.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _planet);
            _faction.HeadquartersUnitInstanceID = headquarters.InstanceID;
            Planet destination = new Planet
            {
                InstanceID = "destination",
                OwnerInstanceID = _faction.InstanceID,
                IsColonized = true,
                EnergyCapacity = 1,
                PositionX = 100,
            };
            _game.AttachNode(destination, _planet.GetParent());

            Assert.IsTrue(
                _session.GetService<HeadquartersCommands>().TryRelocate(headquarters, destination)
            );
        }

        [Test]
        public void Constructor_ResultPublished_InvokesRegisteredReaction()
        {
            _session.Results.Publish(CreateSupportShift());

            Assert.AreEqual(85, _planet.GetPopularSupport(_faction.InstanceID));
        }

        [Test]
        public void Constructor_PlanetOwnershipPublished_DoesNotChangeOfficerLoyalty()
        {
            Faction opponent = new Faction { InstanceID = "opponent" };
            _game.GetFactions().Add(opponent);
            Officer officer = EntityFactory.CreateOfficer(
                "officer",
                _faction.InstanceID,
                canBetray: true,
                loyalty: 50
            );
            _game.AttachNode(officer, _planet);
            _game.ChangeOwnership(_planet, opponent.InstanceID);

            _session.Results.Publish(
                new PlanetOwnershipChangedResult
                {
                    Planet = _planet,
                    PreviousOwner = _faction,
                    NewOwner = opponent,
                }
            );

            Assert.AreEqual(50, officer.Loyalty);
        }

        [Test]
        public void Constructor_CompletedSpaceBattle_AppliesConnectedOfficerLoyaltyReaction()
        {
            Faction opponent = new Faction { InstanceID = "opponent" };
            _game.GetFactions().Add(opponent);
            Officer favoredOfficer = EntityFactory.CreateOfficer(
                "favored-officer",
                _faction.InstanceID,
                canBetray: true,
                loyalty: 50
            );
            _game.AttachNode(favoredOfficer, _planet);
            Planet opponentPlanet = new Planet
            {
                InstanceID = "opponent-planet",
                OwnerInstanceID = opponent.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(opponentPlanet, _planet.GetParent());
            Officer opponentOfficer = EntityFactory.CreateOfficer(
                "opponent-officer",
                opponent.InstanceID,
                canBetray: true,
                loyalty: 50
            );
            _game.AttachNode(opponentOfficer, opponentPlanet);
            CombatUnitSnapshot destroyedShip = new CombatUnitSnapshot(
                new CapitalShip { InstanceID = "destroyed", UprisingDefense = 80 }
            )
            {
                Destroyed = true,
            };

            _session.Results.Publish(
                new SpaceCombatResult
                {
                    AttackerOwnerInstanceID = _faction.InstanceID,
                    DefenderOwnerInstanceID = opponent.InstanceID,
                    AttackerOutcome = SpaceCombatResult.SideOutcome.Active,
                    DefenderOutcome = SpaceCombatResult.SideOutcome.Destroyed,
                    DefendingUnits = new List<CombatUnitSnapshot> { destroyedShip },
                }
            );

            Assert.AreEqual(52, favoredOfficer.Loyalty);
            Assert.AreEqual(48, opponentOfficer.Loyalty);
        }

        [Test]
        public void Constructor_ImmediateScrap_ForwardsOneBatch()
        {
            Regiment regiment = CreateRegiment();
            int batches = 0;
            _session.Pipeline.ResultsResolved += _ => batches++;

            Assert.IsTrue(
                _session
                    .GetService<MaintenanceCommands>()
                    .TryScrap(new[] { regiment }, _faction.InstanceID)
            );

            Assert.AreEqual(1, batches);
        }

        [Test]
        public void Constructor_ImmediateCarrierScrap_RelocatesOfficerThroughConnectedObservers()
        {
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", _faction.InstanceID);
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(officer, carrier);

            bool scrapped = _session
                .GetService<MaintenanceCommands>()
                .TryScrap(new IManufacturable[] { carrier }, _faction.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.AreSame(
                officer,
                _game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
            Assert.AreSame(_planet, officer.GetParent());
            Assert.IsNull(officer.Movement);
        }

        [Test]
        public void Constructor_CivilianBombardmentExecuted_ConnectsPlanetaryControlReaction()
        {
            GameConfig config = new GameConfig();
            config.Combat.Bombardment.AttackerLeadershipDivisor = 40;
            config.Combat.Bombardment.DefenderLeadershipDivisor = 40;
            config.Combat.Bombardment.StrikeRollMinimum = 1;
            config.Combat.Bombardment.StrikeRollMaximum = 10;
            config.Combat.Bombardment.CivilianSupportPenalty = -20;
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            config.SupportShift.OwnershipTransferThreshold = 60;
            config.SupportShift.ControlChangeSupportShift = 0;
            GameRoot game = TestGame.Create(config);
            game.Random = new SequenceRNG(intValues: new[] { 0, 10 });
            Faction attacker = new Faction
            {
                InstanceID = "attacker",
                Settings = new FactionSettings { CivilianBombardmentOuterRimSupportPenalty = -2 },
            };
            Faction defender = new Faction { InstanceID = "defender" };
            game.GetFactions().Add(attacker);
            game.GetFactions().Add(defender);
            PlanetSector sector = new PlanetSector
            {
                InstanceID = "sector",
                SectorType = PlanetSectorType.OuterRim,
            };
            Planet target = CreatePlanet("target", defender.InstanceID, 0);
            target.SetPopularSupport(attacker.InstanceID, 30);
            target.SetPopularSupport(defender.InstanceID, 70);
            Planet neighbor = CreatePlanet("neighbor", defender.InstanceID, 1);
            neighbor.SetPopularSupport(attacker.InstanceID, 30);
            neighbor.SetPopularSupport(defender.InstanceID, 70);
            Building mine = new Building
            {
                InstanceID = "mine",
                OwnerInstanceID = defender.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Fleet fleet = EntityFactory.CreateFleet("fleet", attacker.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "ship",
                OwnerInstanceID = attacker.InstanceID,
                Bombardment = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(target, sector);
            game.AttachNode(neighbor, sector);
            game.AttachNode(mine, target);
            game.AttachNode(fleet, target);
            game.AttachNode(ship, fleet);
            using GameSession session = new GameSession(game, TestGameData.Create(config));
            IReadOnlyList<GameResult> resolvedResults = null;
            session.Pipeline.ResultsResolved += results => resolvedResults = results;

            BombardmentResult result = session
                .GetService<BombardmentCommands>()
                .TryExecute(new[] { fleet }, target, BombardmentType.Civilian);

            Assert.IsNotNull(result);
            CollectionAssert.Contains(result.DestroyedBuildings, mine);
            CollectionAssert.Contains(resolvedResults, result);
            Assert.AreEqual(8, target.GetPopularSupport(attacker.InstanceID));
            Assert.AreEqual(28, neighbor.GetPopularSupport(attacker.InstanceID));
        }

        [Test]
        public void Constructor_CarrierScrappedOverOwnedUncolonizedPlanet_RelocatesOfficerLocally()
        {
            _planet.IsColonized = false;
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", _faction.InstanceID);
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(officer, carrier);

            bool scrapped = _session
                .GetService<MaintenanceCommands>()
                .TryScrap(new IManufacturable[] { carrier }, _faction.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.AreSame(_planet, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsFalse(officer.IsCaptured);
        }

        [Test]
        public void Constructor_DestroyUnitsCarrier_RelocatesImplicitOfficerOccupants()
        {
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer activeOfficer = EntityFactory.CreateOfficer(
                "active-officer",
                _faction.InstanceID
            );
            Officer inactiveOfficer = EntityFactory.CreateOfficer(
                "inactive-officer",
                _faction.InstanceID
            );
            inactiveOfficer.IsEnabled = false;
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(activeOfficer, carrier);
            _game.AttachNode(inactiveOfficer, carrier);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                PlanetInstanceID = _planet.InstanceID,
                Selectors = new List<GameSelector>
                {
                    new SelectCapitalShips { InstanceID = carrier.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(_game);
            _session.Results.Publish(results);

            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<CapitalShip>(
                    carrier.InstanceID,
                    includeDisabled: true
                )
            );
            Assert.AreSame(_planet, activeOfficer.GetParent());
            Assert.AreSame(_planet, inactiveOfficer.GetParent());
            Assert.IsTrue(activeOfficer.IsEnabled);
            Assert.IsFalse(inactiveOfficer.IsEnabled);
            CollectionAssert.DoesNotContain(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Select(result => result.DestroyedObject)
                    .ToList(),
                activeOfficer
            );
            CollectionAssert.DoesNotContain(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Select(result => result.DestroyedObject)
                    .ToList(),
                inactiveOfficer
            );
        }

        [Test]
        public void Constructor_DestroyUnitsFormerCarrier_LeavesMissionOfficerUnaffected()
        {
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", _faction.InstanceID);
            StubMission mission = new StubMission(_faction.InstanceID, _planet.InstanceID)
            {
                InstanceID = "mission",
            };
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(officer, carrier);
            _game.AttachNode(mission, _planet);
            _session
                .GetService<MovementCommands>()
                .SendToMission(new IMissionParticipant[] { officer }, mission);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                PlanetInstanceID = _planet.InstanceID,
                Selectors = new List<GameSelector>
                {
                    new SelectCapitalShips { InstanceID = carrier.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(_game);
            _session.Results.Publish(results);

            Assert.AreSame(mission, officer.GetParent());
            Assert.AreSame(
                officer,
                _game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
            Assert.IsFalse(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Any(result => ReferenceEquals(result.DestroyedObject, officer))
            );
        }

        [Test]
        public void Constructor_DestroyUnitsCarrierAndOfficer_DestroysExplicitOfficerSelection()
        {
            Fleet fleet = EntityFactory.CreateFleet("fleet", _faction.InstanceID);
            CapitalShip carrier = new CapitalShip
            {
                InstanceID = "carrier",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Officer officer = EntityFactory.CreateOfficer("officer", _faction.InstanceID);
            _game.AttachNode(fleet, _planet);
            _game.AttachNode(carrier, fleet);
            _game.AttachNode(officer, carrier);
            DestroyUnitsAction action = new DestroyUnitsAction
            {
                PlanetInstanceID = _planet.InstanceID,
                Selectors = new List<GameSelector>
                {
                    new SelectCapitalShips { InstanceID = carrier.InstanceID },
                    new SelectOfficers { InstanceID = officer.InstanceID },
                },
            };

            List<GameResult> results = action.Execute(_game);
            _session.Results.Publish(results);

            Assert.IsNull(
                _game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID, includeDisabled: true)
            );
            CollectionAssert.Contains(
                results
                    .OfType<GameObjectDestroyedResult>()
                    .Select(result => result.DestroyedObject)
                    .ToList(),
                officer
            );
        }

        [Test]
        public void GetService_RegisteredCommand_ReturnsActiveSessionInstance()
        {
            IServiceLocator services = _session;

            Assert.AreSame(
                _session.GetService<MovementCommands>(),
                services.GetService<MovementCommands>()
            );
            Assert.AreSame(
                _session.GetService<MovementCommands>(),
                services.GetService(typeof(MovementCommands))
            );
        }

        [Test]
        public void GetService_RegisteredMessageObserver_ReturnsConnectedInstance()
        {
            Assert.AreSame(_session.MessageObserver, _session.GetService<MessageObserver>());
        }

        [Test]
        public void GetService_RegisteredGameEventCommands_ReturnsConnectedInstance()
        {
            Assert.AreSame(_session.GameEventCommands, _session.GetService<GameEventCommands>());
        }

        [Test]
        public void ReplaceGame_ExistingLocator_ResolvesReplacementObserver()
        {
            IServiceLocator services = _session;
            MessageObserver previous = services.GetService<MessageObserver>();

            _session.ReplaceGame(TestGame.Create(_game.Config));

            Assert.AreNotSame(previous, services.GetService<MessageObserver>());
            Assert.AreSame(_session.MessageObserver, services.GetService<MessageObserver>());
        }

        [Test]
        public void ReplaceGame_ExistingLocator_ResolvesReplacementCommand()
        {
            IServiceLocator services = _session;
            MovementCommands previous = services.GetService<MovementCommands>();

            _session.ReplaceGame(TestGame.Create(_game.Config));

            Assert.AreNotSame(previous, services.GetService<MovementCommands>());
            Assert.AreSame(
                _session.GetService<MovementCommands>(),
                services.GetService<MovementCommands>()
            );
        }

        [Test]
        public void ReplaceGame_ValidReplacement_DetachesPreviousBus()
        {
            GameResultBus previousBus = _session.Results;
            _session.ReplaceGame(TestGame.Create(_game.Config));

            previousBus.Publish(CreateSupportShift());

            Assert.AreEqual(80, _planet.GetPopularSupport(_faction.InstanceID));
        }

        [Test]
        public void ReplaceGame_ValidReplacement_DetachesPreviousProducer()
        {
            Regiment regiment = CreateRegiment();
            MaintenanceCommands previousMaintenance = _session.GetService<MaintenanceCommands>();
            int batches = 0;
            _session.Pipeline.ResultsResolved += _ => batches++;
            _session.ReplaceGame(TestGame.Create(_game.Config));

            Assert.IsTrue(previousMaintenance.TryScrap(new[] { regiment }, _faction.InstanceID));

            Assert.AreEqual(0, batches);
        }

        [Test]
        public void ReplaceGame_InvalidEvent_PreservesPreviousBusConnections()
        {
            GameResultBus previousBus = _session.Results;
            GameRoot replacement = TestGame.Create(_game.Config);
            replacement
                .GetEventPool()
                .Add(new GameEvent { InstanceID = "INVALID", MaximumActivations = 0 });

            Assert.Throws<InvalidOperationException>(() => _session.ReplaceGame(replacement));
            _session.Results.Publish(CreateSupportShift());

            Assert.AreSame(previousBus, _session.Results);
            Assert.AreEqual(85, _planet.GetPopularSupport(_faction.InstanceID));
        }

        [Test]
        public void Dispose_PublishedResult_DoesNotInvokeOwnedReactions()
        {
            _session.Dispose();

            _session.Results.Publish(CreateSupportShift());

            Assert.AreEqual(80, _planet.GetPopularSupport(_faction.InstanceID));
        }

        [Test]
        public void Dispose_ImmediateScrap_DoesNotForwardBatch()
        {
            Regiment regiment = CreateRegiment();
            MaintenanceCommands maintenance = _session.GetService<MaintenanceCommands>();
            int batches = 0;
            _session.Pipeline.ResultsResolved += _ => batches++;
            _session.Dispose();

            Assert.IsTrue(maintenance.TryScrap(new[] { regiment }, _faction.InstanceID));

            Assert.AreEqual(0, batches);
        }

        [Test]
        public void Constructor_WithFactions_RebuildsResearchCatalogs()
        {
            GameRoot game = new GameRoot();
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);

            Assume.That(
                alliance.ResearchCatalog,
                Is.Empty,
                "Catalog must start empty to prove the rebuild populates it"
            );
            Assume.That(empire.ResearchCatalog, Is.Empty);

            CapitalShip ship = new CapitalShip { TypeID = "test-ship", DisplayName = "Test ship" };
            using GameSession session = new GameSession(
                game,
                TestGameData.Create(TestConfig.Create(), capitalShips: new[] { ship })
            );

            Assert.IsNotEmpty(
                alliance.ResearchCatalog,
                "Alliance research catalog should be rebuilt after GameSession construction"
            );
            Assert.IsNotEmpty(
                empire.ResearchCatalog,
                "Empire research catalog should be rebuilt after GameSession construction"
            );
        }

        [Test]
        public void Constructor_UnrecruitedOfficer_BindsTraitDefinitionsBeforeRecruitment()
        {
            OfficerTraitDefinition trait = new OfficerTraitDefinition
            {
                ID = "leadership",
                Modifiers = new()
                {
                    new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                },
            };
            Officer officer = EntityFactory.CreateOfficer("unrecruited", _faction.InstanceID);
            officer.SetBaseRating(SkillRating.Leadership, 40);
            _game.GetUnrecruitedOfficers().Add(officer);
            _session.Dispose();
            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officerTraits: new[] { trait })
            );

            _game.RemoveUnrecruitedOfficer(officer);
            _game.AttachNode(officer, _planet);
            bool granted = officer.GrantTrait(trait.ID, "event");

            Assert.IsTrue(granted);
            Assert.AreEqual(60, officer.GetEffectiveRating(SkillRating.Leadership));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Constructor_SavedOfficerWithStaleProtection_RestoresAuthoredProtection(
            bool canBetray
        )
        {
            Officer template = EntityFactory.CreateOfficer(
                "definition",
                "authored-owner",
                canBetray: canBetray,
                loyalty: 99
            );
            template.TypeID = "officer-type";
            Officer officer = EntityFactory.CreateOfficer(
                "saved",
                _faction.InstanceID,
                canBetray: !canBetray,
                loyalty: 37
            );
            officer.TypeID = template.TypeID;
            officer = SerializationHelper.Deserialize<Officer>(
                SerializationHelper.Serialize(officer)
            );
            _game.AttachNode(officer, _planet);
            _session.Dispose();

            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officers: new[] { template })
            );

            Assert.AreEqual(canBetray, officer.CanBetray);
            Assert.AreEqual(37, officer.Loyalty);
            Assert.AreEqual(_faction.InstanceID, officer.OwnerInstanceID);
            Assert.AreEqual(canBetray, officer.TryAdjustLoyalty(5));
            Assert.AreEqual(canBetray ? 42 : 37, officer.Loyalty);
        }

        [Test]
        public void Constructor_UnrecruitedOfficer_RestoresAuthoredProtection()
        {
            Officer template = EntityFactory.CreateOfficer(
                "definition",
                "authored-owner",
                canBetray: false
            );
            template.TypeID = "officer-type";
            Officer officer = EntityFactory.CreateOfficer(
                "unrecruited",
                _faction.InstanceID,
                canBetray: true
            );
            officer.TypeID = template.TypeID;
            _game.GetUnrecruitedOfficers().Add(officer);
            _session.Dispose();

            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officers: new[] { template })
            );
            _game.RemoveUnrecruitedOfficer(officer);
            _game.AttachNode(officer, _planet);

            Assert.IsFalse(officer.CanBetray);
        }

        [Test]
        public void Constructor_RememberedOfficer_RestoresAuthoredProtection()
        {
            Officer template = EntityFactory.CreateOfficer(
                "definition",
                "authored-owner",
                canBetray: false
            );
            template.TypeID = "officer-type";
            Officer remembered = EntityFactory.CreateOfficer(
                "remembered",
                "opponent",
                canBetray: true,
                loyalty: 37
            );
            remembered.TypeID = template.TypeID;
            PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
            PlanetSnapshot snapshot = new PlanetSnapshot
            {
                OwnerInstanceID = "opponent",
                IsColonized = true,
            };
            snapshot.Officers.Add(remembered);
            _faction.Fog.Snapshots[sector.InstanceID] = new PlanetSectorSnapshot();
            _faction.Fog.Snapshots[sector.InstanceID].Planets["remembered-planet"] = snapshot;
            _session.Dispose();

            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officers: new[] { template })
            );

            Assert.IsFalse(remembered.CanBetray);
            Assert.AreEqual(37, remembered.Loyalty);
            Assert.IsNull(_game.GetSceneNodeByInstanceID<Officer>(remembered.InstanceID));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Constructor_SavedOfficerWithStaleForceRules_BindsAuthoredRules(bool trainer)
        {
            Officer template = CreateForceTemplate(trainer);
            Officer officer = EntityFactory.CreateOfficer("saved", _faction.InstanceID);
            officer.TypeID = template.TypeID;
            officer.IsJediTrainer = !trainer;
            officer.GrowsForceOnMission = !template.GrowsForceOnMission;
            officer.JediProbability = -1;
            officer.JediLevel = -1;
            officer.JediLevelVariance = -1;
            officer.RosterOrder = -1;
            officer.IsKnownJedi = !template.IsKnownJedi;
            officer.ForceValue = 37;
            officer.ForceTrainingAdjustment = 9;
            officer.IsForceSensitive = true;
            officer.IsForceEligible = false;
            _game.AttachNode(officer, _planet);
            _session.Dispose();

            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officers: new[] { template })
            );

            Assert.AreEqual(trainer, officer.IsJediTrainer);
            Assert.AreEqual(template.JediProbability, officer.JediProbability);
            Assert.AreEqual(template.JediLevel, officer.JediLevel);
            Assert.AreEqual(template.JediLevelVariance, officer.JediLevelVariance);
            Assert.AreEqual(template.RosterOrder, officer.RosterOrder);
            Assert.AreEqual(template.IsKnownJedi, officer.IsKnownJedi);
            Assert.AreEqual(template.GrowsForceOnMission, officer.GrowsForceOnMission);
            CollectionAssert.AreEqual(
                template.ForceDiscoveryConditionals,
                officer.ForceDiscoveryConditionals
            );
            Assert.AreNotSame(
                template.ForceDiscoveryConditionals,
                officer.ForceDiscoveryConditionals
            );
            Assert.AreEqual(37, officer.ForceValue);
            Assert.AreEqual(9, officer.ForceTrainingAdjustment);
            Assert.IsTrue(officer.IsForceSensitive);
            Assert.IsFalse(officer.IsForceEligible);
        }

        [Test]
        public void Constructor_UnrecruitedOfficer_BindsForceRulesBeforeRecruitment()
        {
            Officer template = CreateForceTemplate(true);
            Officer officer = EntityFactory.CreateOfficer("unrecruited", _faction.InstanceID);
            officer.TypeID = template.TypeID;
            _game.GetUnrecruitedOfficers().Add(officer);
            _session.Dispose();

            _session = new GameSession(
                _game,
                TestGameData.Create(_game.Config, officers: new[] { template })
            );

            Assert.IsTrue(officer.IsJediTrainer);
            Assert.IsTrue(officer.GrowsForceOnMission);
        }

        [Test]
        public void Constructor_LoadedInvisibleSnapshot_BindsRememberedOfficerTraits()
        {
            const string authoredTraitID = "authored-leadership";
            const string grantedTraitID = "granted-leadership";
            string saveDirectoryPath = Path.Combine(
                Path.GetTempPath(),
                $"rebellion2-snapshot-traits-{Guid.NewGuid():N}"
            );
            try
            {
                Faction opponent = new Faction { InstanceID = "opponent" };
                _game.GetFactions().Add(opponent);
                PlanetSector sector = _planet.GetParentOfType<PlanetSector>();
                Planet hiddenPlanet = new Planet
                {
                    InstanceID = "hidden-planet",
                    OwnerInstanceID = opponent.InstanceID,
                    IsColonized = true,
                };
                _game.AttachNode(hiddenPlanet, sector);
                Officer rememberedOfficer = EntityFactory.CreateOfficer(
                    "remembered-officer",
                    opponent.InstanceID
                );
                rememberedOfficer.SetBaseRating(SkillRating.Leadership, 40);
                rememberedOfficer.Traits.Add(authoredTraitID);
                rememberedOfficer.TraitGrants.Add(
                    new OfficerTraitGrant
                    {
                        TraitID = grantedTraitID,
                        SourceID = "remembered-event",
                    }
                );
                PlanetSnapshot planetSnapshot = new PlanetSnapshot
                {
                    OwnerInstanceID = opponent.InstanceID,
                    IsColonized = true,
                };
                planetSnapshot.Officers.Add(rememberedOfficer);
                _faction.Fog.Snapshots[sector.InstanceID] = new PlanetSectorSnapshot();
                _faction.Fog.Snapshots[sector.InstanceID].Planets[hiddenPlanet.InstanceID] =
                    planetSnapshot;

                Directory.CreateDirectory(saveDirectoryPath);
                SaveGameManager saveManager = new SaveGameManager(saveDirectoryPath);
                GameConfig config = _game.Config;
                saveManager.SaveGameData(_game, "snapshot-traits");
                GameRoot loadedGame = saveManager.LoadGameData("snapshot-traits");
                GameDataCatalog gameData = TestGameData.Create(
                    config,
                    officerTraits: new[]
                    {
                        new OfficerTraitDefinition
                        {
                            ID = authoredTraitID,
                            Modifiers = new()
                            {
                                new() { Stat = OfficerTraitStat.Leadership, Percent = 50 },
                            },
                        },
                        new OfficerTraitDefinition
                        {
                            ID = grantedTraitID,
                            Modifiers = new()
                            {
                                new() { Stat = OfficerTraitStat.Leadership, Percent = 25 },
                            },
                        },
                    }
                );

                using GameSession loadedSession = new GameSession(loadedGame, gameData);

                Faction loadedFaction = loadedGame
                    .GetFactions()
                    .Single(faction => faction.InstanceID == _faction.InstanceID);
                Officer loadedOfficer = loadedFaction
                    .Fog.Snapshots[sector.InstanceID]
                    .Planets[hiddenPlanet.InstanceID]
                    .Officers.Single();
                Assert.AreEqual(70, loadedOfficer.GetEffectiveRating(SkillRating.Leadership));
                CollectionAssert.AreEqual(new[] { authoredTraitID }, loadedOfficer.Traits);
                Assert.AreEqual(1, loadedOfficer.TraitGrants.Count);
                Assert.AreEqual(grantedTraitID, loadedOfficer.TraitGrants[0].TraitID);
                Assert.AreEqual("remembered-event", loadedOfficer.TraitGrants[0].SourceID);
            }
            finally
            {
                if (Directory.Exists(saveDirectoryPath))
                    Directory.Delete(saveDirectoryPath, recursive: true);
            }
        }

        [Test]
        public void ReplaceGame_InvalidEvent_LeavesReplacementGameAssigned()
        {
            GameConfig config = TestConfig.Create();
            GameSession manager = new(TestGame.Create(config), TestGameData.Create(config));
            GameRoot replacement = TestGame.Create(config);
            replacement
                .GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "INVALID",
                        MaximumActivations = 0,
                        Schedule = new GameEventSchedule { At = new AtTick { Tick = 0 } },
                    }
                );

            Assert.Throws<InvalidOperationException>(() => manager.ReplaceGame(replacement));

            Assert.AreSame(replacement, manager.Game);
        }

        [Test]
        public void ReplaceGame_NullGame_PreservesActiveRuntime()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameSession manager = new(game, TestGameData.Create(game.Config));
            MovementCommands movement = manager.GetService<MovementCommands>();

            Assert.Throws<InvalidOperationException>(() => manager.ReplaceGame(null));

            Assert.AreSame(game, manager.Game);
            Assert.AreSame(movement, manager.GetService<MovementCommands>());
        }

        [Test]
        public void ReplaceGame_InvalidEvent_RetainsEarlierComponentReplacement()
        {
            GameConfig config = TestConfig.Create();
            GameSession manager = new(TestGame.Create(config), TestGameData.Create(config));
            MovementCommands movement = manager.GetService<MovementCommands>();
            GameRoot replacement = TestGame.Create(config);
            replacement
                .GetEventPool()
                .Add(new GameEvent { InstanceID = "INVALID", MaximumActivations = 0 });

            Assert.Throws<InvalidOperationException>(() => manager.ReplaceGame(replacement));

            Assert.AreNotSame(movement, manager.GetService<MovementCommands>());
        }

        [Test]
        public void Tick_ContestedPlayerFleet_RestoresPendingCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.CurrentTick = 40;
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(alliance.InstanceID, "player", PlayerControllerType.Human);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet planet = CreatePlanet("PLANET", empire.InstanceID, 0);
            game.AttachNode(planet, sector);
            CreateCombatFleet(
                game,
                "ALLIANCE_FLEET",
                alliance.InstanceID,
                planet,
                hullStrength: 1000,
                weaponPower: 100
            );
            CreateCombatFleet(
                game,
                "EMPIRE_FLEET",
                empire.InstanceID,
                planet,
                hullStrength: 1000,
                weaponPower: 100
            );
            GameSession manager = TestGameData.CreateSession(game);
            int decisionsRequired = 0;
            int completedTicks = 0;
            manager.Tick.CombatDecisionRequired += () => decisionsRequired++;
            manager.Tick.TickCompleted += () => completedTicks++;

            manager.Tick.ReconcileLoadedState();

            Assert.AreEqual(40, game.CurrentTick);
            Assert.IsTrue(manager.GetService<SpaceCombatCommands>().HasPendingDecision);
            Assert.IsFalse(manager.Tick.IsSettled);
            Assert.AreEqual(1, decisionsRequired);

            manager.Tick.ResolveCombat(true);

            Assert.AreEqual(40, game.CurrentTick);
            Assert.AreEqual(1, completedTicks);
            Assert.IsTrue(manager.Tick.IsSettled);
        }

        [Test]
        public void ResolveCombat_DestroyedDefenderAfterAttackerLeaves_DoesNotRestoreSnapshotGhost()
        {
            GameConfig config = CreateSpaceCombatConfig();
            GameRoot game = TestGame.Create(config);
            game.Random = new FixedRNG();
            Faction alliance = new Faction { InstanceID = "ALLIANCE" };
            Faction empire = new Faction { InstanceID = "EMPIRE" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(alliance.InstanceID, "PLAYER", PlayerControllerType.Human);

            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet origin = CreatePlanet("ORIGIN", alliance.InstanceID, 0);
            Planet battlePlanet = CreatePlanet("BATTLE", empire.InstanceID, 10);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(origin, sector);
            game.AttachNode(battlePlanet, sector);
            Fleet attacker = CreateCombatFleet(
                game,
                "ATTACKER",
                alliance.InstanceID,
                battlePlanet,
                hullStrength: 10000,
                weaponPower: 10000
            );
            Fleet defender = CreateCombatFleet(
                game,
                "DEFENDER",
                empire.InstanceID,
                battlePlanet,
                hullStrength: 1,
                weaponPower: 0
            );
            string defenderShipId = defender.GetChildren<CapitalShip>().Single().InstanceID;
            GameSession manager = new GameSession(game, TestGameData.Create(config));
            FogOfWarCommands fogCommands = manager.GetService<FogOfWarCommands>();
            FogOfWarQueries fogQueries = manager.GetService<FogOfWarQueries>();
            fogCommands.ObservePlanet(alliance, battlePlanet);
            PlanetSnapshot arrivalSnapshot = alliance.Fog.Snapshots[sector.InstanceID].Planets[
                battlePlanet.InstanceID
            ];
            Assert.IsTrue(
                arrivalSnapshot.Fleets.Any(fleet =>
                    fleet.GetChildren<CapitalShip>().Any(ship => ship.InstanceID == defenderShipId)
                ),
                "The test must begin with the defender in the pre-combat snapshot."
            );

            manager.Tick.ProcessTick();
            Assert.IsTrue(manager.GetService<SpaceCombatCommands>().HasPendingDecision);

            SpaceCombatResult result = manager.Tick.ResolveCombat(autoResolve: true);
            game.MoveNode(attacker, origin);
            GalaxyMap view = fogQueries.BuildFactionView(alliance);
            Planet rememberedBattlePlanet = view.GetChildren<PlanetSector>()
                .Single(candidate => candidate.InstanceID == sector.InstanceID)
                .GetChildren<Planet>()
                .Single(candidate => candidate.InstanceID == battlePlanet.InstanceID);

            Assert.IsTrue(
                result.DefendingUnits.Any(unit =>
                    unit.Unit.InstanceID == defenderShipId && unit.Destroyed
                )
            );
            Assert.IsNull(game.GetSceneNodeByInstanceID<CapitalShip>(defenderShipId));
            Assert.IsFalse(fogQueries.IsPlanetVisible(battlePlanet, alliance));
            Assert.IsFalse(
                rememberedBattlePlanet
                    .GetChildren<CapitalShip>(recursive: true)
                    .Any(ship => ship.InstanceID == defenderShipId)
            );
        }

        [Test]
        public void AdvisorAutomationCommands_ManageNaming_AssignsNameImmediately()
        {
            GameRoot game = new GameRoot();
            Faction faction = new Faction { InstanceID = "FACTION", ManageNaming = true };
            faction.ShipNamePools.Add(
                new FactionNamePool
                {
                    NamePoolID = "POOL",
                    Names = new List<string> { "Named Ship" },
                }
            );
            game.GetFactions().Add(faction);
            game.SetFactionController(faction.InstanceID, "PLAYER", PlayerControllerType.Human);
            GameSession manager = TestGameData.CreateSession(game);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "SHIP",
                TypeID = "SHIP_TYPE",
                DisplayName = "Generic Ship",
                OwnerInstanceID = faction.InstanceID,
                ShipNamePoolID = "POOL",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            faction.AddOwnedUnit(ship);

            manager.GetService<AdvisorAutomationCommands>().ProcessFaction(faction);
            manager.GetService<NamingCommands>().ProcessFaction(faction);

            Assert.AreEqual("Named Ship", ship.DisplayName);
            Assert.IsTrue(ship.HasAssignedName);
        }

        [Test]
        public void Tick_AdvisorOrderCompletes_RefillsReleasedLaneOnly()
        {
            const string factionId = "FACTION";
            const string regimentTypeId = "GARRISON";
            GameConfig config = TestConfig.Create();
            config.AI.Garrison.SupportThreshold = 50;
            config.AI.Garrison.GarrisonDivisor = 10;
            config.AI.Garrison.UprisingMultiplier = 2;
            config.AI.Garrison.MinimumGarrisonTarget = 1;
            config.AI.Garrison.ResourceFacilitiesPerGarrison = 2;
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction
            {
                InstanceID = factionId,
                ManageGarrisons = true,
                ManageProduction = false,
            };
            faction.Settings.ResourceProcessingPointsPerFacility = 50;
            game.GetFactions().Add(faction);
            game.SetFactionController(factionId, "PLAYER", PlayerControllerType.Human);

            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet producer = CreatePlanet("PRODUCER", factionId, 0);
            producer.EnergyCapacity = 10;
            producer.NumRawResourceNodes = 2;
            Planet destination = CreatePlanet("DESTINATION", factionId, 100);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(producer, sector);
            game.AttachNode(destination, sector);
            game.AttachNode(
                new Building
                {
                    InstanceID = "TRAINING",
                    OwnerInstanceID = factionId,
                    BuildingType = BuildingType.TrainingFacility,
                    ProductionType = ManufacturingType.Troop,
                    ProcessRate = 1,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                producer
            );
            for (int index = 0; index < 2; index++)
            {
                game.AttachNode(
                    new Building
                    {
                        InstanceID = $"MINE_{index}",
                        OwnerInstanceID = factionId,
                        BuildingType = BuildingType.Mine,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    producer
                );
                game.AttachNode(
                    new Building
                    {
                        InstanceID = $"REFINERY_{index}",
                        OwnerInstanceID = factionId,
                        BuildingType = BuildingType.Refinery,
                        ManufacturingStatus = ManufacturingStatus.Complete,
                    },
                    producer
                );
            }

            GameSession manager = new GameSession(
                game,
                CreateAutomationGameData(config, factionId, regimentTypeId)
            );
            Regiment completingOrder = new Regiment
            {
                InstanceID = "COMPLETING_ORDER",
                TypeID = regimentTypeId,
                OwnerInstanceID = factionId,
                ConstructionCost = 1,
                ManufacturingStatus = ManufacturingStatus.Building,
            };
            Assert.IsTrue(
                manager
                    .GetService<ManufacturingCommands>()
                    .Enqueue(producer, completingOrder, destination)
            );

            manager.Tick.ProcessTick();

            Assert.AreEqual(ManufacturingStatus.Delivering, completingOrder.ManufacturingStatus);
            Assert.AreEqual(1, producer.GetManufacturingQueue()[ManufacturingType.Troop].Count);
            Assert.AreEqual(
                ManufacturingStatus.Building,
                producer
                    .GetManufacturingQueue()[ManufacturingType.Troop]
                    .Single()
                    .ManufacturingStatus
            );
            Assert.IsFalse(
                producer
                    .GetManufacturingQueue()
                    .TryGetValue(
                        ManufacturingType.Building,
                        out List<IManufacturable> buildingOrders
                    )
                    && buildingOrders.Count > 0
            );
        }

        [Test]
        public void Tick_EventResults_DoesNotAddAutomaticMessages()
        {
            GameRoot game = new GameRoot();
            Faction faction = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            game.GetFactions().Add(faction);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet planet = CreatePlanet("PLANET", faction.InstanceID, 0);
            Officer officer = EntityFactory.CreateOfficer("OFFICER", faction.InstanceID);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(officer, planet);
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "EVENT_INJURY",
                        Schedule = new GameEventSchedule { At = new AtTick { Tick = 1 } },
                        Actions = new List<GameAction>
                        {
                            new ApplyOfficerInjuryAction
                            {
                                OfficerInstanceID = officer.InstanceID,
                                MinimumInjury = 1,
                                MaximumInjury = 1,
                            },
                        },
                    }
                );
            GameSession manager = TestGameData.CreateSession(
                game,
                CreateMessageDefinition(MessageResultType.OfficerInjured, MessageType.Mission)
            );
            List<OfficerInjuredResult> injuries = new List<OfficerInjuredResult>();
            manager.Pipeline.ResultsResolved += results =>
                injuries.AddRange(results.OfType<OfficerInjuredResult>());

            manager.Tick.ProcessTick();

            Assert.That(injuries, Has.Count.EqualTo(1));
            Assert.IsFalse(
                faction
                    .Messages.Values.SelectMany(messages => messages)
                    .Any(message => message.ResultType == MessageResultType.OfficerInjured)
            );
        }

        [Test]
        public void Tick_FullyRecoveredUnits_DeliversRecoveryMessages()
        {
            (GameSession manager, Officer officer, CapitalShip ship, Starfighter fighter) =
                CreateRecoveryGame();
            List<MessageResultType> deliveredResultTypes = new List<MessageResultType>();
            manager.Pipeline.MessageDelivered += result =>
                deliveredResultTypes.Add(result.Message.ResultType);

            manager.Tick.ProcessTick();

            Assert.AreEqual(0, officer.InjuryPoints);
            Assert.AreEqual(ship.MaxHullStrength, ship.CurrentHullStrength);
            Assert.AreEqual(fighter.MaxSquadronSize, fighter.CurrentSquadronSize);
            CollectionAssert.AreEquivalent(
                new[]
                {
                    MessageResultType.OfficerRecovered,
                    MessageResultType.CapitalShipRepaired,
                    MessageResultType.StarfighterRepaired,
                },
                deliveredResultTypes
            );
        }

        [Test]
        public void Tick_HullRepairsBeforeDrivesAndShields_DeliversOneNoticeAfterLastRepair()
        {
            (GameSession manager, _, CapitalShip ship, _) = CreateRecoveryGame();
            ship.Hyperdrives = new[]
            {
                new Hyperdrive { Rating = 80, CurrentHealth = 0 },
                new Hyperdrive { Rating = 180, CurrentHealth = 0 },
            };
            ship.ShieldGenerator = new ShieldGenerator { RechargeRate = 10, CurrentHealth = 50 };
            ship.DamageControl = 0;
            int notices = 0;
            manager.Pipeline.MessageDelivered += result =>
            {
                if (result.Message.ResultType == MessageResultType.CapitalShipRepaired)
                    notices++;
            };

            manager.Tick.ProcessTick();

            Assert.AreEqual(ship.MaxHullStrength, ship.CurrentHullStrength);
            Assert.AreEqual(0, notices);
            ship.DamageControl = 100;
            for (int pulse = 0; pulse < 3; pulse++)
                manager.Tick.ProcessTick();

            Assert.AreEqual(0, notices);
            manager.Tick.ProcessTick();
            Assert.IsFalse(ship.HasDamagedComponents);
            Assert.AreEqual(1, notices);
            manager.Tick.ProcessTick();
            Assert.AreEqual(1, notices);
        }

        [Test]
        public void Tick_InjuredOfficerAtFriendlyPlanet_Heals()
        {
            GameConfig config = TestConfig.Create();
            config.Jedi.FastHealThreshold = 80;
            config.Recovery.NormalHealAmount = 1;
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction { InstanceID = "FNALL1" };
            game.GetFactions().Add(faction);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
            };
            Officer officer = EntityFactory.CreateOfficer("OFFICER", faction.InstanceID);
            officer.InjuryPoints = 2;
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(officer, planet);
            GameSession manager = TestGameData.CreateSession(game);

            manager.Tick.ProcessTick();

            Assert.AreEqual(1, officer.InjuryPoints);
        }

        [Test]
        public void Tick_CapturedOfficerWithDueEscapeAttempt_FreesOfficer()
        {
            GameConfig config = new GameConfig();
            config.Movement.DistanceDivisor = 5;
            config.Captive.EscapeTable = new Dictionary<int, int> { { 0, 100 } };
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            GameRoot game = TestGame.Create(config);
            Faction owner = new Faction { InstanceID = "OWNER" };
            Faction captor = new Faction { InstanceID = "CAPTOR" };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(captor);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet ownerPlanet = CreatePlanet("OWNER_PLANET", owner.InstanceID, 0);
            Planet captorPlanet = CreatePlanet("CAPTOR_PLANET", captor.InstanceID, 100);
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(ownerPlanet, sector);
            game.AttachNode(captorPlanet, sector);
            Officer captive = EntityFactory.CreateOfficer("CAPTIVE", owner.InstanceID);
            captive.IsCaptured = true;
            captive.CaptorInstanceID = captor.InstanceID;
            captive.CanEscape = true;
            captive.NextEscapeAttemptTick = 1;
            game.AttachNode(captive, captorPlanet);
            GameSession manager = new GameSession(game, TestGameData.Create(config));

            manager.Tick.ProcessTick();

            Assert.IsFalse(captive.IsCaptured);
        }

        [Test]
        public void Tick_CaptureBeforeDeactivation_CompletesCaptureLifecycleInActionOrder()
        {
            GameConfig config = new GameConfig();
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            GameRoot game = TestGame.Create(config);
            Faction owner = new Faction { InstanceID = "OWNER" };
            Faction captor = new Faction { InstanceID = "CAPTOR" };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(captor);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            Planet captorPlanet = new Planet
            {
                InstanceID = "CAPTOR_PLANET",
                OwnerInstanceID = captor.InstanceID,
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);
            game.AttachNode(captorPlanet, sector);
            Officer officer = EntityFactory.CreateOfficer("OFFICER", owner.InstanceID);
            DiplomacyMission mission = new DiplomacyMission
            {
                InstanceID = "MISSION",
                OwnerInstanceID = owner.InstanceID,
                LocationInstanceID = planet.InstanceID,
            };
            game.AttachNode(officer, planet);
            game.AttachNode(mission, planet);
            game.MoveNode(officer, mission);
            mission.Initiate(100);
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "CAPTURE_OFFICER",
                        Schedule = new GameEventSchedule { At = new AtTick { Tick = 1 } },
                        Actions = new List<GameAction>
                        {
                            new SetCaptureStatusAction
                            {
                                OfficerInstanceID = officer.InstanceID,
                                IsCaptured = true,
                                CaptorFactionInstanceID = captor.InstanceID,
                            },
                            new SetNodeStateAction
                            {
                                InstanceID = officer.InstanceID,
                                State = SceneNodeState.Inactive,
                            },
                        },
                    }
                );
            GameSession manager = new GameSession(
                game,
                TestGameData.Create(config, gameEvents: game.GetEventPool().ToArray())
            );

            manager.Tick.ProcessTick();

            Assert.IsNull(game.GetSceneNodeByInstanceID<Mission>(mission.InstanceID));
            Assert.AreSame(captorPlanet, officer.GetParent());
            Assert.IsNull(officer.Movement);
            Assert.IsTrue(officer.IsCaptured);
            Assert.IsFalse(officer.IsEnabled);
            Assert.AreEqual(captor.InstanceID, officer.CaptorInstanceID);
            PlanetSnapshot snapshot = owner.Fog.Snapshots[sector.InstanceID].Planets[
                captorPlanet.InstanceID
            ];
            Officer observed = snapshot.Officers.Single(candidate =>
                candidate.InstanceID == officer.InstanceID
            );
            Assert.IsTrue(observed.IsCaptured);
            Assert.IsNull(observed.Movement);
        }

        /// <summary>
        /// Verifies departure capture finishes before a paused game can be saved or displayed.
        /// </summary>
        /// <param name="reload">Whether to replace the session with a serialized copy.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void MissionCommands_DepartureCaptureWhilePaused_EstablishesEnemyCustody(bool reload)
        {
            (GameRoot game, Planet planet, CapitalShip ship, Officer officer, Regiment target) =
                CreateFleetMissionCaptureScene();
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            using GameSession session = TestGameData.CreateSession(game);
            List<GameResult> resolved = new List<GameResult>();
            session.Pipeline.ResultsResolved += resolved.AddRange;
            int tick = game.CurrentTick;

            Assert.IsTrue(
                session
                    .GetService<MissionCommands>()
                    .InitiateMission(CreateFleetMissionContext(game, planet, officer, target))
            );

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsFalse(ship.GetChildren<Officer>().Contains(officer));
            Assert.IsNull(officer.Movement);
            Assert.Greater(officer.NextEscapeAttemptTick, tick);
            Assert.AreEqual(1, resolved.OfType<OfficerCaptureStateResult>().Count());
            Assert.AreEqual(
                MissionOutcome.Foiled,
                resolved.OfType<MissionCompletedResult>().Single().Outcome
            );
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());

            if (reload)
            {
                GameRoot restored = SerializationHelper.Deserialize<GameRoot>(
                    SerializationHelper.Serialize(game)
                );
                session.ReplaceGame(restored);
                officer = restored.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
                Assert.IsTrue(officer.IsCaptured);
                Assert.AreEqual("rebels", officer.CaptorInstanceID);
                Assert.AreEqual(planet.InstanceID, officer.GetParent().InstanceID);
            }

            session.Tick.ProcessTick();
            Assert.AreEqual(tick, session.Game.CurrentTick);
            Assert.AreEqual(1, resolved.OfType<OfficerCaptureStateResult>().Count());
        }

        /// <summary>
        /// Verifies an encounter during an immediate mission return settles in the abort operation.
        /// </summary>
        [Test]
        public void MissionCommands_AbortReturnCapturedInOrbit_EstablishesEnemyCustodyImmediately()
        {
            (GameRoot game, Planet planet, CapitalShip ship, Officer officer, Regiment target) =
                CreateFleetMissionCaptureScene();
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int> { { -1000, 0 } };
            using GameSession session = TestGameData.CreateSession(game);
            Assert.IsTrue(
                session
                    .GetService<MissionCommands>()
                    .InitiateMission(CreateFleetMissionContext(game, planet, officer, target))
            );
            Mission mission = game.GetSceneNodesByType<Mission>().Single();
            officer.Movement = null;
            game.Config.ProbabilityTables.Mission.Foil = new Dictionary<int, int>
            {
                { -1000, 100 },
            };
            List<GameResult> resolved = new List<GameResult>();
            session.Pipeline.ResultsResolved += resolved.AddRange;

            Assert.IsTrue(session.GetService<MissionCommands>().AbortMission(mission.InstanceID));

            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual("rebels", officer.CaptorInstanceID);
            Assert.AreSame(planet, officer.GetParent());
            Assert.IsFalse(ship.GetChildren<Officer>().Contains(officer));
            Assert.AreEqual(1, resolved.OfType<OfficerCaptureStateResult>().Count());
            Assert.IsEmpty(
                session
                    .GetService<MovementCommands>()
                    .TakePendingResults()
                    .OfType<OfficerCaptureStateResult>()
            );
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
        }

        [Test]
        public void CaptiveCommands_TryCaptureOfficer_CompletesCustodyLifecycle()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = "OWNER" };
            Faction captor = new Faction { InstanceID = "CAPTOR" };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(captor);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet capturePlanet = CreatePlanet("CAPTURE", owner.InstanceID, 0);
            Planet custodyPlanet = CreatePlanet("CUSTODY", captor.InstanceID, 100);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(capturePlanet, sector);
            game.AttachNode(custodyPlanet, sector);
            Officer officer = EntityFactory.CreateOfficer("OFFICER", owner.InstanceID);
            game.AttachNode(officer, capturePlanet);
            GameSession manager = TestGameData.CreateSession(game);
            IReadOnlyList<GameResult> resolved = null;
            manager.Pipeline.ResultsResolved += results => resolved = results;

            bool captured = manager
                .GetService<CaptiveCommands>()
                .TryCaptureOfficer(officer, captor);

            Assert.IsTrue(captured);
            Assert.IsTrue(officer.IsCaptured);
            Assert.AreEqual(captor.InstanceID, officer.CaptorInstanceID);
            Assert.AreSame(custodyPlanet, officer.GetParent());
            Assert.IsTrue(
                resolved
                    .OfType<OfficerCaptureStateResult>()
                    .Any(result => result.TargetOfficer == officer && result.IsCaptured == true)
            );
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(false, false)]
        public void ProcessResults_BothHeadquartersLost_ResolvesTieOrKeepsFirstWinner(
            bool mobileLostFirst,
            bool sameBatch
        )
        {
            (Faction empire, _) = ConfigureMobileHeadquartersVictory();
            Planet capital = _game.GetSceneNodeByInstanceID<Planet>(empire.HQInstanceID);
            PlanetaryControlCommands control = _session.GetService<PlanetaryControlCommands>();
            List<VictoryResult> victories = new();
            _session.Pipeline.VictoryDeclared += victories.Add;

            PlanetOwnershipChangedResult first = mobileLostFirst
                ? control.TransferPlanet(_planet, empire)
                : control.TransferPlanet(capital, _faction);
            if (!sameBatch)
                _session.Pipeline.ProcessImmediate(new[] { first });
            PlanetOwnershipChangedResult second = mobileLostFirst
                ? control.TransferPlanet(capital, _faction)
                : control.TransferPlanet(_planet, empire);
            _session.Pipeline.ProcessImmediate(
                sameBatch ? new[] { first, second } : new[] { second }
            );

            Assert.IsTrue(_faction.HasLostHeadquarters);
            Assert.IsTrue(empire.HasLostHeadquarters);
            Assert.AreSame(
                mobileLostFirst && !sameBatch ? empire : _faction,
                victories.Single().Winner
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CaptiveCommands_LastConquestOfficerCaptured_RaisesVictoryDeclaredImmediately(
            bool lostOwnHeadquarters
        )
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Summary = new GameSummary { VictoryCondition = GameVictoryCondition.Conquest };
            Faction defender = new Faction { InstanceID = "DEFENDER", HasLostHeadquarters = true };
            defender.Settings.ConquestOfficerInstanceIDs.Add("LEADER");
            Faction attacker = new Faction { InstanceID = "ATTACKER" };
            game.GetFactions().Add(defender);
            game.GetFactions().Add(attacker);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet capturePlanet = CreatePlanet("CAPTURE", defender.InstanceID, 0);
            Planet custodyPlanet = CreatePlanet("CUSTODY", attacker.InstanceID, 100);
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(capturePlanet, sector);
            game.AttachNode(custodyPlanet, sector);
            if (lostOwnHeadquarters)
            {
                attacker.HasLostHeadquarters = true;
                attacker.Settings.ConquestOfficerInstanceIDs.Add("FREE_LEADER");
                game.AttachNode(
                    EntityFactory.CreateOfficer("FREE_LEADER", attacker.InstanceID),
                    custodyPlanet
                );
            }
            else
            {
                attacker.HQInstanceID = custodyPlanet.InstanceID;
                custodyPlanet.IsHeadquarters = true;
            }
            Officer leader = EntityFactory.CreateOfficer("LEADER", defender.InstanceID);
            game.AttachNode(leader, capturePlanet);
            GameSession manager = TestGameData.CreateSession(game);
            VictoryResult declared = null;
            manager.Pipeline.VictoryDeclared += result => declared = result;

            bool captured = manager
                .GetService<CaptiveCommands>()
                .TryCaptureOfficer(leader, attacker);

            Assert.IsTrue(captured);
            Assert.IsNotNull(declared);
            Assert.AreSame(attacker, declared.Winner);
            CollectionAssert.AreEqual(new[] { defender }, declared.DefeatedFactions);
        }

        [Test]
        public void PlanetaryAssaultCommands_CompletedAssault_RaisesResolvedEvent()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction attacker = new Faction { InstanceID = "ATTACKER" };
            Faction defender = new Faction { InstanceID = "DEFENDER" };
            game.GetFactions().Add(attacker);
            game.GetFactions().Add(defender);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet planet = CreatePlanet("PLANET", defender.InstanceID, 0);
            Fleet fleet = EntityFactory.CreateFleet("FLEET", attacker.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "SHIP",
                OwnerInstanceID = attacker.InstanceID,
                RegimentCapacity = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment regiment = EntityFactory.CreateRegiment("REGIMENT", attacker.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(regiment, ship);
            GameSession manager = TestGameData.CreateSession(game);
            IReadOnlyList<PlanetaryAssaultResult> observedResults = null;
            manager.Pipeline.PlanetaryAssaultsResolved += results => observedResults = results;

            PlanetaryAssaultResult result = manager
                .GetService<PlanetaryAssaultCommands>()
                .TryExecute(new[] { fleet }, planet);

            Assert.IsNotNull(result);
            Assert.That(observedResults, Has.Count.EqualTo(1));
            Assert.AreSame(result, observedResults[0]);
        }

        [TestCase(45, MessageResultType.UprisingStarted)]
        [TestCase(55, MessageResultType.UprisingEnded)]
        public void PlanetaryAssaultCommands_CapturingRevoltingPlanet_ReportsFinalUprisingState(
            int attackerSupport,
            MessageResultType expectedReport
        )
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction attacker = new() { InstanceID = "attacker" };
            Faction defender = new() { InstanceID = "defender" };
            game.GetFactions().Add(attacker);
            game.GetFactions().Add(defender);
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = CreatePlanet("planet", defender.InstanceID, 0);
            planet.SetPopularSupport(defender.InstanceID, 100 - attackerSupport);
            planet.SetPopularSupport(attacker.InstanceID, attackerSupport);
            planet.BeginUprising();
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            Regiment garrison = EntityFactory.CreateRegiment("garrison", defender.InstanceID);
            garrison.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(garrison, planet);
            Fleet fleet = CreateCombatFleet(game, "fleet", attacker.InstanceID, planet, 100, 0);
            CapitalShip ship = fleet.GetChildren<CapitalShip>().Single();
            ship.RegimentCapacity = 1;
            Regiment troop = EntityFactory.CreateRegiment("troop", attacker.InstanceID);
            troop.ManufacturingStatus = ManufacturingStatus.Complete;
            troop.AttackRating = game.Config.Combat.PlanetaryAssault.AttackerWinsMinimum;
            game.AttachNode(troop, ship);
            using GameSession session = TestGameData.CreateSession(
                game,
                CreateMessageDefinition(
                    MessageResultType.UprisingStarted,
                    MessageType.PopularSupport
                ),
                CreateMessageDefinition(MessageResultType.UprisingEnded, MessageType.PopularSupport)
            );

            PlanetaryAssaultResult result = session
                .GetService<PlanetaryAssaultCommands>()
                .TryExecute(new[] { fleet }, planet);

            Assert.IsTrue(result.Success);
            Assert.AreEqual(
                expectedReport == MessageResultType.UprisingStarted,
                planet.IsInUprising
            );
            MessageResultType[] reports = attacker
                .Messages[MessageType.PopularSupport]
                .Select(message => message.ResultType)
                .ToArray();
            Assert.That(reports, Is.EqualTo(new[] { expectedReport }), string.Join(", ", reports));
        }

        [Test]
        public void PlanetaryAssaultCommands_HeadquartersCapture_PreservesNotificationOrder()
        {
            (GameSession manager, Fleet fleet, Planet target) = CreateHeadquartersAssaultGame();
            List<string> calls = new();
            manager.Pipeline.ResultsResolved += _ => calls.Add("results");
            manager.Pipeline.PlanetaryAssaultsResolved += _ => calls.Add("assaults");
            manager.Pipeline.VictoriesResolved += _ => calls.Add("victories");
            manager.Pipeline.MessageDelivered += _ => calls.Add("message");
            manager.Pipeline.HeadquartersLost += _ => calls.Add("headquarters");
            manager.Pipeline.VictoryDeclared += _ => calls.Add("victory");

            manager.GetService<PlanetaryAssaultCommands>().TryExecute(new[] { fleet }, target);

            CollectionAssert.AreEqual(
                new[]
                {
                    "results",
                    "assaults",
                    "victories",
                    "message",
                    "message",
                    "headquarters",
                    "victory",
                },
                calls
            );
        }

        [Test]
        public void PlanetaryAssaultCommands_ResolvedObserverThrows_DoesNotDeliverMessages()
        {
            (GameSession manager, Fleet fleet, Planet target) = CreateHeadquartersAssaultGame();
            InvalidOperationException failure = new("presentation failed");
            manager.Pipeline.ResultsResolved += _ => throw failure;

            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                manager.GetService<PlanetaryAssaultCommands>().TryExecute(new[] { fleet }, target)
            );

            Assert.AreSame(failure, actual);
            Assert.IsEmpty(
                manager
                    .Game.GetFactions()
                    .SelectMany(faction => faction.Messages.Values)
                    .SelectMany(messages => messages)
            );
        }

        [Test]
        public void PlanetaryAssaultCommands_MessageObserverThrows_SkipsLaterNotifications()
        {
            (GameSession manager, Fleet fleet, Planet target) = CreateHeadquartersAssaultGame();
            InvalidOperationException failure = new("message presentation failed");
            List<string> calls = new();
            manager.Pipeline.MessageDelivered += _ => throw failure;
            manager.Pipeline.HeadquartersLost += _ => calls.Add("headquarters");
            manager.Pipeline.VictoryDeclared += _ => calls.Add("victory");

            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                manager.GetService<PlanetaryAssaultCommands>().TryExecute(new[] { fleet }, target)
            );

            Assert.AreSame(failure, actual);
            Assert.IsEmpty(calls);
        }

        [Test]
        public void PlanetaryAssaultCommands_MessageObserverThrows_RetainsDeliveredMessages()
        {
            (GameSession manager, Fleet fleet, Planet target) = CreateHeadquartersAssaultGame();
            manager.Pipeline.MessageDelivered += _ =>
                throw new InvalidOperationException("presentation failed");

            Assert.Throws<InvalidOperationException>(() =>
                manager.GetService<PlanetaryAssaultCommands>().TryExecute(new[] { fleet }, target)
            );

            Assert.AreEqual(
                2,
                manager
                    .Game.GetFactions()
                    .SelectMany(faction => faction.Messages.Values)
                    .Sum(messages => messages.Count)
            );
        }

        [Test]
        public void Tick_ExpiredMessage_RemovesMessageAfterTickAdvances()
        {
            GameConfig config = TestConfig.Create();
            config.Messages.RetentionTicks = 300;
            GameRoot game = TestGame.Create(config);
            game.CurrentTick = 400;
            Faction faction = new Faction { InstanceID = "FACTION" };
            game.GetFactions().Add(faction);
            faction.AddMessage(
                new StatusMessage(MessageType.Conflict, "Expired", "Expired") { CreatedTick = 100 }
            );
            GameSession manager = TestGameData.CreateSession(game);

            manager.Tick.ProcessTick();

            Assert.IsEmpty(faction.Messages[MessageType.Conflict]);
        }

        [Test]
        public void Tick_BlockadeStarts_DefenderOwnedInboundStarfighterContinuesToDestination()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = "OWNER" };
            Faction opposition = new Faction { InstanceID = "OPPOSITION" };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(opposition);

            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "ORIGIN",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PositionX = 0,
                PositionY = 0,
            };
            Planet destination = new Planet
            {
                InstanceID = "DESTINATION",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PositionX = 100,
                PositionY = 0,
            };
            Planet fallback = new Planet
            {
                InstanceID = "FALLBACK",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PositionX = 120,
                PositionY = 0,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(destination, sector);
            game.AttachNode(fallback, sector);

            Starfighter starfighter = EntityFactory.CreateStarfighter(
                "STARFIGHTER",
                owner.InstanceID
            );
            starfighter.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(starfighter, origin);

            GameSession manager = TestGameData.CreateSession(game);
            manager.GetService<MovementCommands>().RequestMove(starfighter, destination);

            Fleet blockadingFleet = EntityFactory.CreateFleet(
                "BLOCKADING_FLEET",
                opposition.InstanceID
            );
            CapitalShip blockadingShip = new CapitalShip
            {
                InstanceID = "BLOCKADING_SHIP",
                OwnerInstanceID = opposition.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(blockadingFleet, destination);
            game.AttachNode(blockadingShip, blockadingFleet);

            manager.Tick.ProcessTick();

            Assert.AreSame(destination, starfighter.GetParent());
            Assert.IsNotNull(starfighter.Movement);
        }

        [Test]
        public void Tick_SabotageResult_RemovesDestroyedObjectFromActorSnapshot()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(
                alliance.InstanceID,
                "alliance_player",
                PlayerControllerType.Human
            );
            game.SetFactionController(
                empire.InstanceID,
                "empire_player",
                PlayerControllerType.Human
            );

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                DisplayName = "Sector",
            };
            game.AttachNode(sector, game.GetGalaxyMap());

            Planet planet = new Planet
            {
                InstanceID = "PLANET1",
                DisplayName = "Coruscant",
                OwnerInstanceID = empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(planet, sector);

            Building mine = new Building
            {
                InstanceID = "MINE1",
                DisplayName = "Mine",
                OwnerInstanceID = empire.InstanceID,
                BuildingType = BuildingType.Mine,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(mine, planet);

            Officer han = EntityFactory.CreateOfficer("HAN", alliance.InstanceID);
            FogOfWarCommands fog = new FogOfWarCommands(game);
            fog.ObservePlanet(alliance, planet);
            Assert.IsTrue(
                alliance
                    .Fog.Snapshots["SECTOR1"]
                    .Planets["PLANET1"]
                    .Buildings.Any(b => b.InstanceID == "MINE1")
            );

            game.Random = new FixedRNG(0.0);
            Mission mission = SabotageMission.TryCreate(
                new MissionContext
                {
                    Game = game,
                    OwnerInstanceId = alliance.InstanceID,
                    Location = planet,
                    MainParticipants = new List<IMissionParticipant> { han },
                    DecoyParticipants = new List<IMissionParticipant>(),
                    SelectedTarget = mine,
                }
            );
            Assert.IsNotNull(mission);
            game.AttachNode(mission, planet);
            game.AttachNode(han, mission);
            mission.Initiate(1);
            mission.DetectionResolved = true;

            GameSession manager = TestGameData.CreateSession(game);

            manager.Tick.ProcessTick();

            GalaxyMap view = manager.GetService<FogOfWarQueries>().BuildFactionView(alliance);
            Planet viewedPlanet = view.GetChildren<PlanetSector>()
                .Single(s => s.InstanceID == "SECTOR1")
                .GetChildren<Planet>()
                .Single(p => p.InstanceID == "PLANET1");
            Assert.IsFalse(viewedPlanet.GetChildren<Building>().Any(b => b.InstanceID == "MINE1"));
        }

        [Test]
        public void Tick_FleetDestroyedAfterArrival_AddsFleetArrivalAndBattleMessages()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Random = new QueueRNG(0.5, 0.5, 0.5, 0.5);
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                DisplayName = "Sector",
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "ORIGIN",
                DisplayName = "Origin",
                OwnerInstanceID = alliance.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Planet destination = new Planet
            {
                InstanceID = "DEST",
                DisplayName = "Destination",
                OwnerInstanceID = empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(destination, sector);

            Fleet arrivingFleet = CreateCombatFleet(
                game,
                "ARRIVING",
                alliance.InstanceID,
                origin,
                hullStrength: 1,
                weaponPower: 0
            );
            Fleet defendingFleet = CreateCombatFleet(
                game,
                "DEFENDING",
                empire.InstanceID,
                destination,
                hullStrength: 1000,
                weaponPower: 100
            );
            defendingFleet.GetChildren<CapitalShip>()[0].HasGravityWell = true;

            GameSession manager = TestGameData.CreateSession(
                game,
                new MessageDefinition
                {
                    ResultType = MessageResultType.FleetArrived,
                    MessageType = MessageType.Fleet,
                    Subject = "Fleet arrival",
                    Body = "{fleet} has arrived at {system}.",
                },
                new MessageDefinition
                {
                    ResultType = MessageResultType.SpaceBattle,
                    MessageType = MessageType.Conflict,
                    Outcome = MessageResultOutcome.Defeat,
                    Subject = "Battle at {system}",
                    Body = "Combat with {opponent}.",
                }
            );
            manager
                .GetService<MovementCommands>()
                .RequestMove(new List<IMovable> { arrivingFleet }, destination);

            manager.Tick.ProcessTick();

            Assert.IsNull(game.GetSceneNodeByInstanceID<Fleet>(arrivingFleet.InstanceID));
            List<Message> fleetMessages = alliance.Messages.TryGetValue(
                MessageType.Fleet,
                out List<Message> messages
            )
                ? messages
                : new List<Message>();
            Assert.IsTrue(
                fleetMessages.Any(message => message.Body == "ARRIVING has arrived at Destination.")
            );

            List<Message> conflictMessages = alliance.Messages.TryGetValue(
                MessageType.Conflict,
                out List<Message> battles
            )
                ? battles
                : new List<Message>();
            Assert.IsTrue(
                conflictMessages.Any(message => message.Title == "Battle at Destination")
            );
        }

        [Test]
        public void Tick_LoadedConvergingMultipleFleets_ResolvesSingleCombinedCombat()
        {
            string saveDirectoryPath = Path.Combine(
                Path.GetTempPath(),
                nameof(GameSessionTests),
                Guid.NewGuid().ToString("N")
            );

            try
            {
                GameConfig config = TestConfig.Create();
                GameRoot game = TestGame.Create(config);
                Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
                Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
                game.GetFactions().Add(alliance);
                game.GetFactions().Add(empire);
                game.SetFactionController(
                    alliance.InstanceID,
                    "player",
                    PlayerControllerType.Human
                );

                PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
                game.AttachNode(sector, game.GetGalaxyMap());
                Planet origin = CreatePlanet("ORIGIN", alliance.InstanceID, 0);
                Planet destination = CreatePlanet("DESTINATION", empire.InstanceID, 1);
                game.AttachNode(origin, sector);
                game.AttachNode(destination, sector);

                List<Fleet> attackingFleets = new List<Fleet>
                {
                    CreateCombatFleet(game, "ATTACKER_1", alliance.InstanceID, origin, 1, 0),
                    CreateCombatFleet(game, "ATTACKER_2", alliance.InstanceID, origin, 1, 0),
                    CreateCombatFleet(game, "ATTACKER_3", alliance.InstanceID, origin, 1, 0),
                };
                List<Fleet> defendingFleets = new List<Fleet>
                {
                    CreateCombatFleet(
                        game,
                        "DEFENDER_1",
                        empire.InstanceID,
                        destination,
                        1000,
                        100
                    ),
                    CreateCombatFleet(
                        game,
                        "DEFENDER_2",
                        empire.InstanceID,
                        destination,
                        1000,
                        100
                    ),
                };
                foreach (Fleet fleet in defendingFleets)
                    fleet.GetChildren<CapitalShip>().Single().HasGravityWell = true;

                GameSession initialManager = new GameSession(game, TestGameData.Create(config));
                foreach (Fleet fleet in attackingFleets)
                {
                    initialManager
                        .GetService<MovementCommands>()
                        .RequestMove(new List<IMovable> { fleet }, destination);
                }

                HashSet<string> expectedShipIds = attackingFleets
                    .Concat(defendingFleets)
                    .SelectMany(fleet => fleet.GetChildren<CapitalShip>())
                    .Select(ship => ship.InstanceID)
                    .ToHashSet();
                SaveGameManager saveManager = new SaveGameManager(saveDirectoryPath);
                saveManager.SaveGameData(game, "multi-fleet-combat");

                GameRoot loadedGame = saveManager.LoadGameData("multi-fleet-combat");
                GameSession loadedManager = new GameSession(
                    loadedGame,
                    TestGameData.Create(config)
                );
                for (
                    int tick = 0;
                    tick < 100
                        && !loadedManager.GetService<SpaceCombatCommands>().HasPendingDecision;
                    tick++
                )
                {
                    loadedManager.Tick.ProcessTick();
                }

                Assert.IsTrue(loadedManager.GetService<SpaceCombatCommands>().HasPendingDecision);
                SpaceCombatResult result = loadedManager.Tick.ResolveCombat(autoResolve: true);
                HashSet<string> participatingShipIds = result
                    .AttackingUnits.Concat(result.DefendingUnits)
                    .Select(unit => unit.Unit)
                    .OfType<CapitalShip>()
                    .Select(ship => ship.InstanceID)
                    .ToHashSet();
                CollectionAssert.AreEquivalent(expectedShipIds, participatingShipIds);
                Assert.IsTrue(
                    attackingFleets.All(fleet =>
                        loadedGame.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID) == null
                    )
                );
                Assert.IsTrue(
                    defendingFleets.All(fleet =>
                        loadedGame.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID) != null
                    )
                );
            }
            finally
            {
                if (Directory.Exists(saveDirectoryPath))
                    Directory.Delete(saveDirectoryPath, recursive: true);
            }
        }

        [Test]
        public void Tick_FleetArrivesAtPlanetaryStarfighters_CreatesPendingCombat()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(alliance.InstanceID, "player", PlayerControllerType.Human);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                DisplayName = "Sector",
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = new Planet
            {
                InstanceID = "ORIGIN",
                DisplayName = "Origin",
                OwnerInstanceID = alliance.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            Planet destination = new Planet
            {
                InstanceID = "DEST",
                DisplayName = "Destination",
                OwnerInstanceID = empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(origin, sector);
            game.AttachNode(destination, sector);

            Fleet arrivingFleet = CreateCombatFleet(
                game,
                "ARRIVING",
                alliance.InstanceID,
                origin,
                hullStrength: 1000,
                weaponPower: 100
            );
            Starfighter defender = new Starfighter
            {
                InstanceID = "DEFENDER",
                OwnerInstanceID = empire.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 12,
                LaserCannon = 5,
            };
            game.AttachNode(defender, destination);
            game.GetEventPool()
                .Add(
                    new GameEvent
                    {
                        InstanceID = "UNRELATED_SOURCE_FILTERED_ARRIVAL",
                        Triggers = new List<GameTrigger>
                        {
                            new UnitArrivedTrigger { SourceEventInstanceID = "SOME_OTHER_EVENT" },
                        },
                    }
                );

            GameSession manager = TestGameData.CreateSession(game);
            manager
                .GetService<MovementCommands>()
                .RequestMove(new List<IMovable> { arrivingFleet }, destination);

            manager.Tick.ProcessTick();

            Assert.IsTrue(
                manager
                    .GetService<SpaceCombatCommands>()
                    .TryGetPendingCombat(out PendingCombatResult pending)
            );
            Assert.AreEqual(alliance.InstanceID, pending.AttackerOwnerInstanceID);
            Assert.AreEqual(empire.InstanceID, pending.DefenderOwnerInstanceID);
            Assert.AreEqual(destination.InstanceID, pending.PlanetInstanceID);
        }

        [Test]
        public void Tick_FleetReachesWaypoint_StartsNextLegAfterCombatDetection()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            game.GetFactions().Add(alliance);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = CreatePlanet("ORIGIN", alliance.InstanceID, 0);
            Planet waypoint = CreatePlanet("WAYPOINT", alliance.InstanceID, 10);
            Planet destination = CreatePlanet("DESTINATION", alliance.InstanceID, 20);
            game.AttachNode(origin, sector);
            game.AttachNode(waypoint, sector);
            game.AttachNode(destination, sector);
            Fleet fleet = CreateCombatFleet(
                game,
                "ROUTE_FLEET",
                alliance.InstanceID,
                origin,
                hullStrength: 1000,
                weaponPower: 100
            );
            GameSession manager = TestGameData.CreateSession(game);
            Assert.IsTrue(
                manager
                    .GetService<MovementCommands>()
                    .TrySetFleetWaypointRoute(
                        new ISceneNode[] { fleet },
                        new[] { waypoint.InstanceID, destination.InstanceID },
                        alliance.InstanceID
                    )
            );
            TestMovement.AdvanceTo(fleet.Movement, fleet.Movement.TransitTicks - 1);

            manager.Tick.ProcessTick();

            Assert.IsFalse(manager.GetService<SpaceCombatCommands>().HasPendingDecision);
            Assert.AreSame(destination, fleet.GetParent());
            Assert.IsNotNull(fleet.Movement);
            CollectionAssert.AreEqual(new[] { destination.InstanceID }, fleet.Waypoints);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Tick_PendingPrisonerEscape_ResolvesBeforeWaypointContinuation(bool reload)
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Config.Movement.SameSectorMinTransitTicks = reload ? 2 : 1;
            game.Config.Captive.EscapeTable = new() { [int.MinValue] = 100 };
            game.Config.Captive.EscapeAttemptInterval.Minimum = 100;
            game.Config.Captive.EscapeAttemptInterval.Maximum = 100;
            game.Config.ProbabilityTables.Mission.Foil = new() { [int.MinValue] = 100 };
            Faction captor = new() { InstanceID = "CAPTOR", DisplayName = "Captor" };
            Faction owner = new() { InstanceID = "OWNER", DisplayName = "Owner" };
            game.GetFactions().Add(captor);
            game.GetFactions().Add(owner);
            PlanetSector sector = new() { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = CreatePlanet("ORIGIN", captor.InstanceID, 0);
            Planet waypoint = CreatePlanet("WAYPOINT", captor.InstanceID, 10);
            Planet destination = CreatePlanet("DESTINATION", captor.InstanceID, 20);
            Planet refuge = CreatePlanet("REFUGE", owner.InstanceID, 30);
            game.AttachNode(origin, sector);
            game.AttachNode(waypoint, sector);
            game.AttachNode(destination, sector);
            game.AttachNode(refuge, sector);
            Fleet fleet = CreateCombatFleet(
                game,
                "ROUTE_FLEET",
                captor.InstanceID,
                origin,
                1000,
                100
            );
            Officer captive = EntityFactory.CreateOfficer("PRISONER", owner.InstanceID);
            captive.IsCaptured = true;
            captive.CaptorInstanceID = captor.InstanceID;
            captive.CanEscape = true;
            captive.NextEscapeAttemptTick = 1;
            game.AttachNode(captive, fleet.GetChildren<CapitalShip>().Single());
            using GameSession session = TestGameData.CreateSession(game);
            Assert.IsTrue(
                session
                    .GetService<MovementCommands>()
                    .TrySetFleetWaypointRoute(
                        new ISceneNode[] { fleet },
                        new[] { waypoint.InstanceID, destination.InstanceID },
                        captor.InstanceID
                    )
            );

            if (reload)
            {
                session.Tick.ProcessTick();
                Assert.IsTrue(captive.EscapeRequested);
                using MemoryStream save = new();
                new GameSerializer(typeof(GameRoot)).Serialize(save, game);
                save.Position = 0;
                game = SaveGameManager.DeserializeGame(save);
                session.ReplaceGame(game);
                captive = game.GetSceneNodeByInstanceID<Officer>(captive.InstanceID);
                fleet = game.GetSceneNodeByInstanceID<Fleet>(fleet.InstanceID);
                destination = game.GetSceneNodeByInstanceID<Planet>(destination.InstanceID);
                refuge = game.GetSceneNodeByInstanceID<Planet>(refuge.InstanceID);
                Assert.IsTrue(captive.EscapeRequested);
                Assert.AreEqual(101, captive.NextEscapeAttemptTick);
            }
            TestMovement.AdvanceTo(fleet.Movement, fleet.Movement.TransitTicks - 1);

            session.Tick.ProcessTick();

            Assert.IsFalse(captive.EscapeRequested);
            Assert.IsFalse(captive.IsCaptured);
            Assert.IsFalse(captive.IsKilled);
            Assert.IsNotNull(fleet.Movement);
            Assert.AreSame(destination, fleet.GetParent());
            Assert.AreSame(refuge, captive.GetParent());
            Assert.IsNull(captive.GetParentOfType<Fleet>());
            Assert.AreEqual(0, captive.NextEscapeAttemptTick);
        }

        [Test]
        public void Tick_PendingCombat_CompletesTickAfterResolution()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(alliance.InstanceID, "player", PlayerControllerType.Human);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR1",
                DisplayName = "Sector",
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "DEST",
                DisplayName = "Destination",
                OwnerInstanceID = empire.InstanceID,
                IsColonized = true,
                EnergyCapacity = 10,
            };
            game.AttachNode(planet, sector);

            CreateCombatFleet(
                game,
                "ALLIANCE",
                alliance.InstanceID,
                planet,
                hullStrength: 1000,
                weaponPower: 100
            );
            CreateCombatFleet(
                game,
                "EMPIRE",
                empire.InstanceID,
                planet,
                hullStrength: 1000,
                weaponPower: 100
            );

            GameSession manager = TestGameData.CreateSession(game);
            int completedTicks = 0;
            manager.Tick.TickCompleted += () => completedTicks++;

            manager.Tick.ProcessTick();
            int pendingCombatTick = game.CurrentTick;
            manager.Tick.ProcessTick();

            Assert.AreEqual(pendingCombatTick, game.CurrentTick);
            Assert.AreEqual(0, completedTicks);
            Assert.IsFalse(manager.Tick.IsSettled);

            manager.Tick.ResolveCombat(true);

            Assert.AreEqual(1, completedTicks);
            Assert.IsTrue(manager.Tick.IsSettled);
        }

        [Test]
        public void Tick_PausedGame_DoesNotAdvanceTick()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameSession manager = TestGameData.CreateSession(game);
            manager.Game.SetGameSpeed(TickSpeed.Paused);

            manager.Tick.ProcessTick();

            Assert.AreEqual(0, game.CurrentTick);
        }

        [Test]
        public void Tick_UnrelatedFleetReachedWaypoint_StartsDeferredNextLeg()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction alliance = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            Faction empire = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            game.GetFactions().Add(alliance);
            game.GetFactions().Add(empire);
            game.SetFactionController(alliance.InstanceID, "player", PlayerControllerType.Human);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet origin = CreatePlanet("ORIGIN", alliance.InstanceID, 0);
            Planet waypoint = CreatePlanet("WAYPOINT", alliance.InstanceID, 10);
            Planet destination = CreatePlanet("DESTINATION", alliance.InstanceID, 20);
            Planet combatPlanet = CreatePlanet("COMBAT", empire.InstanceID, 30);
            game.AttachNode(origin, sector);
            game.AttachNode(waypoint, sector);
            game.AttachNode(destination, sector);
            game.AttachNode(combatPlanet, sector);
            Fleet routeFleet = CreateCombatFleet(
                game,
                "ROUTE_FLEET",
                alliance.InstanceID,
                origin,
                hullStrength: 1000,
                weaponPower: 100
            );
            CreateCombatFleet(
                game,
                "ALLIANCE_COMBAT",
                alliance.InstanceID,
                combatPlanet,
                hullStrength: 1000,
                weaponPower: 100
            );
            CreateCombatFleet(
                game,
                "EMPIRE_COMBAT",
                empire.InstanceID,
                combatPlanet,
                hullStrength: 1000,
                weaponPower: 100
            );
            GameSession manager = TestGameData.CreateSession(game);
            Assert.IsTrue(
                manager
                    .GetService<MovementCommands>()
                    .TrySetFleetWaypointRoute(
                        new ISceneNode[] { routeFleet },
                        new[] { waypoint.InstanceID, destination.InstanceID },
                        alliance.InstanceID
                    )
            );
            TestMovement.AdvanceTo(routeFleet.Movement, routeFleet.Movement.TransitTicks - 1);

            manager.Tick.ProcessTick();

            Assert.IsTrue(manager.GetService<SpaceCombatCommands>().HasPendingDecision);
            Assert.AreSame(waypoint, routeFleet.GetParent());
            Assert.IsNull(routeFleet.Movement);
            CollectionAssert.AreEqual(new[] { destination.InstanceID }, routeFleet.Waypoints);

            manager.Tick.ResolveCombat(autoResolve: true);

            Assert.AreSame(destination, routeFleet.GetParent());
            Assert.IsNotNull(routeFleet.Movement);
            CollectionAssert.AreEqual(new[] { destination.InstanceID }, routeFleet.Waypoints);
        }

        [Test]
        public void Tick_DisposedBeforeCompletion_AllowsNextTick()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.GetFactions().Add(new Faction { InstanceID = "AI", DisplayName = "AI" });
            GameSession manager = TestGameData.CreateSession(game);
            IEnumerator tick = manager.Tick.ProcessTickIncrementally();
            Assert.IsTrue(tick.MoveNext());

            (tick as IDisposable)?.Dispose();
            manager.Tick.ProcessTick();

            Assert.AreEqual(2, game.CurrentTick);
        }

        [Test]
        public void Tick_CompletionObserverThrows_AllowsSubsequentTick()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            GameSession manager = new(game, TestGameData.Create(game.Config));
            manager.Game.SetGameSpeed(TickSpeed.Fast);
            InvalidOperationException expected = new("observer failure");
            Action fail = () => throw expected;
            manager.Tick.TickCompleted += fail;

            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(
                manager.Tick.ProcessTick
            );
            manager.Tick.TickCompleted -= fail;
            manager.Tick.ProcessTick();

            Assert.AreSame(expected, actual);
            Assert.AreEqual(2, game.CurrentTick);
        }

        [Test]
        public void MovementCommands_SurfaceRegimentCreatesGarrisonDeficit_StartsUprisingImmediately()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = "OWNER", DisplayName = "Owner" };
            Faction opposition = new Faction
            {
                InstanceID = "OPPOSITION",
                DisplayName = "Opposition",
            };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(opposition);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR",
                SectorType = PlanetSectorType.OuterRim,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                DisplayName = "Planet",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { owner.InstanceID, 10 },
                    { opposition.InstanceID, 90 },
                },
            };
            game.AttachNode(planet, sector);
            planet.AddVisitor(owner.InstanceID);
            Planet home = new Planet
            {
                InstanceID = "HOME_PLANET",
                TypeID = "HOME",
                DisplayName = "Home",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PositionX = 100,
            };
            game.AttachNode(home, sector);

            Officer diplomat = EntityFactory.CreateOfficer("DIPLOMAT", owner.InstanceID);
            game.AttachNode(diplomat, home);

            Regiment departingRegiment = null;
            for (int i = 0; i < 5; i++)
            {
                Regiment regiment = EntityFactory.CreateRegiment($"REGIMENT_{i}", owner.InstanceID);
                regiment.ManufacturingStatus = ManufacturingStatus.Complete;
                game.AttachNode(regiment, planet);
                departingRegiment ??= regiment;
            }

            Fleet fleet = EntityFactory.CreateFleet("FLEET", owner.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "SHIP",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            GameSession manager = TestGameData.CreateSession(
                game,
                CreateMessageDefinition(
                    MessageResultType.UprisingStarted,
                    MessageType.PopularSupport
                )
            );
            Assert.IsTrue(
                manager
                    .GetService<MissionCommands>()
                    .InitiateMission(
                        new MissionContext
                        {
                            MissionTypeID = DiplomacyMission.MissionTypeID,
                            Location = planet,
                            MainParticipants = new List<IMissionParticipant> { diplomat },
                        }
                    )
            );
            Assert.IsNotNull(diplomat.Movement);

            Assert.IsTrue(
                manager
                    .GetService<MovementCommands>()
                    .TryRequestMove(new ISceneNode[] { departingRegiment }, ship, owner.InstanceID)
            );

            Assert.AreEqual(0, game.CurrentTick);
            Assert.IsTrue(planet.IsInUprising);
            Mission diplomacyMission = game.GetSceneNodesByType<Mission>().Single();
            Assert.AreSame(diplomacyMission, diplomat.GetParent());
            Assert.IsNotNull(diplomat.Movement);
            Assert.IsTrue(
                owner
                    .Messages[MessageType.PopularSupport]
                    .Any(message => message.ResultType == MessageResultType.UprisingStarted)
            );
            Assert.IsEmpty(opposition.Messages[MessageType.PopularSupport]);

            diplomat.Movement = null;
            IReadOnlyList<GameResult> missionResults = new MissionTickProcessor(
                manager.GetService<MissionResolver>()
            ).ProcessTick(game);

            Assert.AreEqual(
                MissionCompletionReason.Failure,
                missionResults.OfType<MissionCompletedResult>().Single().CompletionReason
            );
            Assert.IsEmpty(game.GetSceneNodesByType<Mission>());
            Assert.AreSame(planet, diplomat.GetParent());
            Assert.IsNull(diplomat.Movement);
        }

        [Test]
        public void MovementCommands_LastSurfaceRegimentNeutralizesPlanet_ReportsImmediately()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = "FNEMP1", DisplayName = "Empire" };
            Faction opposition = new Faction { InstanceID = "FNALL1", DisplayName = "Alliance" };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(opposition);

            PlanetSector sector = new PlanetSector
            {
                InstanceID = "SECTOR",
                SectorType = PlanetSectorType.OuterRim,
            };
            game.AttachNode(sector, game.GetGalaxyMap());

            int ownershipThreshold = game.Config.SupportShift.OwnershipTransferThreshold;
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                DisplayName = "Planet",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { owner.InstanceID, ownershipThreshold - 1 },
                    { opposition.InstanceID, 100 - ownershipThreshold + 1 },
                },
            };
            game.AttachNode(planet, sector);

            Regiment departingRegiment = EntityFactory.CreateRegiment("REGIMENT", owner.InstanceID);
            departingRegiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(departingRegiment, planet);

            Fleet fleet = EntityFactory.CreateFleet("FLEET", owner.InstanceID);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "SHIP",
                OwnerInstanceID = owner.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                RegimentCapacity = 1,
            };
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            GameSession manager = TestGameData.CreateSession(
                game,
                CreateMessageDefinition(
                    MessageResultType.PlanetDeclaredNeutralityBySupport,
                    MessageType.PopularSupport
                )
            );

            Assert.IsTrue(
                manager
                    .GetService<MovementCommands>()
                    .TryRequestMove(new ISceneNode[] { departingRegiment }, ship, owner.InstanceID)
            );

            Assert.AreEqual(0, game.CurrentTick);
            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.IsTrue(
                owner
                    .Messages[MessageType.PopularSupport]
                    .Any(message =>
                        message.ResultType == MessageResultType.PlanetDeclaredNeutralityBySupport
                    )
            );
        }

        [Test]
        public void MaintenanceCommands_LastSurfaceRegiment_ReconcilesPlanetImmediately()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            Faction owner = new Faction { InstanceID = "OWNER", DisplayName = "Owner" };
            Faction opposition = new Faction
            {
                InstanceID = "OPPOSITION",
                DisplayName = "Opposition",
            };
            game.GetFactions().Add(owner);
            game.GetFactions().Add(opposition);

            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            game.AttachNode(sector, game.GetGalaxyMap());
            int ownershipThreshold = game.Config.SupportShift.OwnershipTransferThreshold;
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                OwnerInstanceID = owner.InstanceID,
                IsColonized = true,
                PopularSupport = new Dictionary<string, int>
                {
                    { owner.InstanceID, ownershipThreshold - 1 },
                    { opposition.InstanceID, 100 - ownershipThreshold + 1 },
                },
            };
            game.AttachNode(planet, sector);
            Regiment regiment = EntityFactory.CreateRegiment("REGIMENT", owner.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(regiment, planet);
            GameSession manager = TestGameData.CreateSession(game);

            bool scrapped = manager
                .GetService<MaintenanceCommands>()
                .TryScrap(new IManufacturable[] { regiment }, owner.InstanceID);

            Assert.IsTrue(scrapped);
            Assert.IsNull(planet.GetOwnerInstanceID());
            Assert.IsNull(game.GetSceneNodeByInstanceID<Regiment>(regiment.InstanceID));
        }

        [Test]
        public void ExecuteCommandAsync_ProductionQueued_CompletesCreationCallbacksBeforeSaving()
        {
            _planet.EnergyCapacity = 2;
            Building item = new()
            {
                InstanceID = "queued",
                OwnerInstanceID = _faction.InstanceID,
                ConstructionCost = 1,
            };
            int creations = 0;
            using IDisposable subscription = _session.Results.Subscribe<GameObjectCreatedResult>(
                results => creations += results.Count
            );

            Task<bool> command = _session.ExecuteCommandAsync(() =>
                _session.GetService<ManufacturingCommands>().Enqueue(_planet, item, _planet)
            );

            Assert.That(command.Result, Is.True);
            Assert.That(creations, Is.EqualTo(1));
            Assert.That(_session.CanCaptureSettledState, Is.True);
            Assert.That(_session.GetService<ManufacturingCommands>().HasPendingResults, Is.False);
            MultiplayerSnapshot checkpoint = MultiplayerSnapshotCodec.Capture(_session);
            using GameSession recovered = new GameSession(
                MultiplayerSnapshotCodec.Restore(checkpoint.Payload, checkpoint.Hash),
                TestGameData.Create(_game.Config)
            );
            int replayedCreations = 0;
            using IDisposable restoredSubscription =
                recovered.Results.Subscribe<GameObjectCreatedResult>(results =>
                    replayedCreations += results.Count
                );
            recovered.Tick.ProcessTick();
            Assert.That(replayedCreations, Is.Zero);
        }

        [Test]
        public void CanCaptureSettledState_UnprocessedProduction_RejectedUntilOperationCompletes()
        {
            _planet.EnergyCapacity = 2;
            Building item = new()
            {
                InstanceID = "queued",
                OwnerInstanceID = _faction.InstanceID,
                ConstructionCost = 1,
            };
            Assert.That(
                _session.GetService<ManufacturingCommands>().Enqueue(_planet, item, _planet),
                Is.True
            );

            Assert.That(_session.CanCaptureSettledState, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerSnapshotCodec.Capture(_session)
            );
            Assert.That(_session.ExecuteCommandAsync(() => true).Result, Is.True);
            Assert.That(_session.CanCaptureSettledState, Is.True);
        }

        [Test]
        public void ExecuteCommandAsync_UnpublishedOwnershipFact_RejectsIncompleteOperation()
        {
            Faction opponent = new() { InstanceID = "ownership-opponent" };
            _game.GetFactions().Add(opponent);

            Task<PlanetOwnershipChangedResult> command = _session.ExecuteCommandAsync(() =>
                _session.GetService<PlanetaryControlCommands>().TransferPlanet(_planet, opponent)
            );

            Assert.That(command.IsFaulted, Is.True);
            Assert.That(_session.CanCaptureSettledState, Is.False);
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerSnapshotCodec.Capture(_session)
            );
        }

        [Test]
        public void ExecuteCommandAsync_CreationCallbackThrows_PreventsCheckpointAndLaterCommands()
        {
            _planet.EnergyCapacity = 2;
            Building item = new()
            {
                InstanceID = "queued",
                OwnerInstanceID = _faction.InstanceID,
                ConstructionCost = 1,
            };
            using IDisposable subscription = _session.Results.Subscribe<GameObjectCreatedResult>(
                _ => throw new InvalidOperationException("reaction failed")
            );

            Task<bool> command = _session.ExecuteCommandAsync(() =>
                _session.GetService<ManufacturingCommands>().Enqueue(_planet, item, _planet)
            );

            Assert.That(command.IsFaulted, Is.True);
            Assert.That(_session.CanCaptureSettledState, Is.False);
            Assert.That(_session.ExecuteCommandAsync(() => true).IsFaulted, Is.True);
        }

        [Test]
        public void ExecuteCommandAsync_SuspendedTick_DefersUntilTickFinishes()
        {
            _game.SetGameSpeed(TickSpeed.Fast);
            IEnumerator tick = _session.Tick.ProcessTickIncrementally();
            try
            {
                Assert.IsTrue(tick.MoveNext());
                Task<int> command = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
                Assert.IsFalse(command.IsCompleted);
                while (tick.MoveNext()) { }
                _session.PumpCommands();
                Assert.AreEqual(1, command.GetAwaiter().GetResult());
            }
            finally
            {
                (tick as IDisposable)?.Dispose();
            }
        }

        [Test]
        public void ExecuteCommandAsync_ResultObserver_DefersUntilWholePipelineReturns()
        {
            Task<int> command = null;
            _session.Pipeline.ResultsResolved += _ =>
            {
                command = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
                Assert.IsFalse(command.IsCompleted);
                _session.PumpCommands();
                Assert.IsFalse(command.IsCompleted);
            };
            _session.Pipeline.ProcessResults(new[] { CreateSupportShift() }, false);
            _session.PumpCommands();
            Assert.AreEqual(1, command.GetAwaiter().GetResult());
        }

        [Test]
        public void ExecuteCommandAsync_ReentrantSubmission_PreservesSubmissionOrder()
        {
            List<int> order = new();
            Task<int> nested = null;
            Task<int> first = _session.ExecuteCommandAsync(() =>
            {
                order.Add(1);
                nested = _session.ExecuteCommandAsync(() =>
                {
                    order.Add(3);
                    return 3;
                });
                Assert.IsFalse(nested.IsCompleted);
                order.Add(2);
                return 1;
            });
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, order);
            Assert.AreEqual(1, first.Result);
            Assert.AreEqual(3, nested.Result);
        }

        [Test]
        public void ReplaceGame_QueuedCommand_CancelsWithoutMutatingReplacement()
        {
            Task<int> command = null;
            _session.Pipeline.ResultsResolved += _ =>
                command = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
            _session.Pipeline.ProcessResults(new[] { CreateSupportShift() }, false);
            _session.ReplaceGame(TestGame.Create(TestConfig.Create()));
            _session.PumpCommands();
            Assert.IsTrue(command.IsCanceled);
            Assert.AreEqual(0, _planet.EnergyCapacity);
        }

        [Test]
        public void Dispose_QueuedCommand_CancelsWithoutExecution()
        {
            Task<int> command = null;
            _session.Pipeline.ResultsResolved += _ =>
                command = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
            _session.Pipeline.ProcessResults(new[] { CreateSupportShift() }, false);
            _session.Dispose();
            Assert.IsTrue(command.IsCanceled);
            Assert.AreEqual(0, _planet.EnergyCapacity);
        }

        [Test]
        public void ExecuteCommandAsync_ThrowingMutation_StopsSubsequentCommandsAndTicks()
        {
            InvalidOperationException failure = new("mutation failure");
            Task<int> pending = null;
            Task<int> failed = _session.ExecuteCommandAsync<int>(() =>
            {
                _planet.EnergyCapacity++;
                pending = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
                throw failure;
            });
            Assert.AreSame(failure, failed.Exception.InnerException);
            Assert.AreSame(failure, _session.CommandFailure);
            Assert.IsTrue(pending.IsCanceled);
            Assert.IsTrue(_session.ExecuteCommandAsync(() => 1).IsFaulted);
            _game.SetGameSpeed(TickSpeed.Fast);
            _session.Tick.ProcessTick();
            Assert.AreEqual(0, _game.CurrentTick);
            Assert.AreEqual(1, _planet.EnergyCapacity);
        }

        [Test]
        public void ReplaceGame_InsideCommand_RejectsReplacementBeforeChangingGraph()
        {
            GameRoot replacement = TestGame.Create(TestConfig.Create());
            _session
                .ExecuteCommandAsync(() =>
                {
                    Assert.Throws<InvalidOperationException>(() =>
                        _session.ReplaceGame(replacement)
                    );
                    return 0;
                })
                .GetAwaiter()
                .GetResult();
            Assert.AreSame(_game, _session.Game);
        }

        [Test]
        public void ExecuteCommandAsync_WorkerSubmission_RejectsBeforeMutation()
        {
            Task worker = Task.Run(() =>
                Assert.Throws<InvalidOperationException>(() =>
                    _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity)
                )
            );
            worker.GetAwaiter().GetResult();
            Assert.AreEqual(0, _planet.EnergyCapacity);
        }

        [Test]
        public void CanCaptureSettledState_CompletedTick_AllowsSaveWhileKeepingCommandsDeferred()
        {
            bool observed = false;
            _game.SetGameSpeed(TickSpeed.Fast);
            _session.Tick.TickCompleted += () =>
            {
                observed = true;
                Assert.IsTrue(_session.CanCaptureSettledState);
                Assert.IsFalse(_session.CanExecuteCommands);
            };
            _session.Tick.ProcessTick();
            Assert.IsTrue(observed);
        }

        [Test]
        public void CanCaptureSettledState_ExecutingCommand_BlocksSave()
        {
            _session
                .ExecuteCommandAsync(() =>
                {
                    Assert.IsFalse(_session.CanCaptureSettledState);
                    return 0;
                })
                .GetAwaiter()
                .GetResult();
            Assert.IsTrue(_session.CanCaptureSettledState);
        }

        [Test]
        public void ReplaceGame_AfterCommandFailure_ResumesAgainstReplacement()
        {
            Task<int> failed = _session.ExecuteCommandAsync<int>(() =>
                throw new InvalidOperationException("failed mutation")
            );
            Assert.IsTrue(failed.IsFaulted);
            _session.ReplaceGame(TestGame.Create(TestConfig.Create()));
            Assert.IsNull(_session.CommandFailure);
            Assert.AreEqual(42, _session.ExecuteCommandAsync(() => 42).GetAwaiter().GetResult());
        }

        [Test]
        public void CancelPendingCommands_AuthorityChange_DiscardsUnstartedMutation()
        {
            Task<int> command = null;
            _session.Pipeline.ResultsResolved += _ =>
                command = _session.ExecuteCommandAsync(() => ++_planet.EnergyCapacity);
            _session.Pipeline.ProcessResults(new[] { CreateSupportShift() }, false);
            _session.CancelPendingCommands();
            _session.PumpCommands();
            Assert.IsTrue(command.IsCanceled);
            Assert.AreEqual(0, _planet.EnergyCapacity);
            Assert.IsTrue(_session.CanExecuteCommands);
        }

        /// <summary>
        /// Schedules an authored action for the first campaign tick.
        /// </summary>
        /// <param name="instanceID">The event ID to match on its results.</param>
        /// <param name="action">The action to execute.</param>
        /// <returns>The one-shot event definition.</returns>
        private static GameEvent ScheduleAction(string instanceID, GameAction action) =>
            new()
            {
                InstanceID = instanceID,
                Schedule = new GameEventSchedule { At = new AtTick { Tick = 1 } },
                Actions = { action },
            };

        /// <summary>
        /// Matches an expected loss of the test faction's headquarters.
        /// </summary>
        /// <param name="planet">Where the headquarters is lost.</param>
        /// <param name="outcome">The expected kind of loss.</param>
        /// <param name="sourceEventInstanceID">The required source event, when specified.</param>
        /// <param name="attacker">The required attacking faction, when specified.</param>
        /// <returns>The event whose activation records the match.</returns>
        private GameEvent HeadquartersLossEvent(
            Planet planet,
            HeadquartersLossOutcome outcome,
            string sourceEventInstanceID = null,
            Faction attacker = null
        ) =>
            new()
            {
                InstanceID = "HQ_LOST",
                Triggers =
                {
                    new HeadquartersLostTrigger
                    {
                        SourceEventInstanceID = sourceEventInstanceID,
                        PlanetInstanceID = planet.InstanceID,
                        DefenderFactionInstanceID = _faction.InstanceID,
                        AttackerFactionInstanceID = attacker?.InstanceID,
                        Outcome = outcome,
                    },
                },
            };

        /// <summary>
        /// Destroys the target through the live bombardment command and result pipeline.
        /// </summary>
        /// <param name="planet">The target planet.</param>
        /// <param name="attacker">The faction firing the superlaser.</param>
        /// <returns>The bombardment result.</returns>
        private BombardmentResult DestroyPlanet(Planet planet, Faction attacker)
        {
            Fleet fleet = CreateCombatFleet(
                _game,
                "destroyer-fleet",
                attacker.InstanceID,
                planet,
                100,
                0
            );
            fleet.GetChildren<CapitalShip>().Single().CanDestroyPlanets = true;
            return _session
                .GetService<BombardmentCommands>()
                .TryExecute(new[] { fleet }, planet, BombardmentType.DestroyPlanet);
        }

        /// <summary>
        /// Configures the prepared game for a mobile-headquarters loss that should declare the
        /// opposing faction victorious.
        /// </summary>
        /// <returns>The opposing faction and mobile headquarters building.</returns>
        private (Faction Attacker, Building Headquarters) ConfigureMobileHeadquartersVictory()
        {
            _game.Summary.VictoryCondition = GameVictoryCondition.Headquarters;
            _faction.Settings.Headquarters = new HeadquartersSettings
            {
                FacilityTypeID = "mobile-headquarters",
                IsMobile = true,
            };
            _faction.HQInstanceID = _planet.InstanceID;
            _planet.IsHeadquarters = true;
            _planet.EnergyCapacity = 1;
            Building headquarters = new Building
            {
                InstanceID = "mobile-headquarters",
                TypeID = "mobile-headquarters",
                OwnerInstanceID = _faction.InstanceID,
                BuildingType = BuildingType.Headquarters,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(headquarters, _planet);
            _faction.HeadquartersUnitInstanceID = headquarters.InstanceID;

            Faction attacker = new Faction { InstanceID = "attacker" };
            _game.GetFactions().Add(attacker);
            Planet attackerHeadquarters = new Planet
            {
                InstanceID = "attacker-headquarters",
                OwnerInstanceID = attacker.InstanceID,
                IsColonized = true,
                IsHeadquarters = true,
            };
            _game.AttachNode(attackerHeadquarters, _planet.GetParent());
            attacker.HQInstanceID = attackerHeadquarters.InstanceID;
            return (attacker, headquarters);
        }

        /// <summary>
        /// Creates an existing support result that exercises a registered gameplay reaction.
        /// </summary>
        /// <returns>The requested support shift.</returns>
        private PopularSupportShiftResult CreateSupportShift()
        {
            return new PopularSupportShiftResult
            {
                Planet = _planet,
                Faction = _faction,
                Shift = 5,
            };
        }

        /// <summary>
        /// Adds a complete regiment eligible for the existing immediate scrap operation.
        /// </summary>
        /// <returns>The attached regiment.</returns>
        private Regiment CreateRegiment()
        {
            Regiment regiment = new Regiment
            {
                InstanceID = "regiment",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            _game.AttachNode(regiment, _planet);
            return regiment;
        }

        /// <summary>
        /// Creates combat fleet.
        /// </summary>
        /// <param name="game">The game.</param>
        /// <param name="instanceId">The instance id.</param>
        /// <param name="ownerId">The owner id.</param>
        /// <param name="planet">The planet.</param>
        /// <param name="hullStrength">The hull strength.</param>
        /// <param name="weaponPower">The weapon power.</param>
        /// <returns>The created combat fleet.</returns>
        private static Fleet CreateCombatFleet(
            GameRoot game,
            string instanceId,
            string ownerId,
            Planet planet,
            int hullStrength,
            int weaponPower
        )
        {
            Fleet fleet = new Fleet
            {
                InstanceID = instanceId,
                DisplayName = instanceId,
                OwnerInstanceID = ownerId,
            };
            CapitalShip ship = new CapitalShip
            {
                InstanceID = instanceId + "_SHIP",
                DisplayName = instanceId + " Ship",
                OwnerInstanceID = ownerId,
                MaxHullStrength = hullStrength,
                CurrentHullStrength = hullStrength,
                ShieldRechargeRate = 0,
                WeaponRecharge = Math.Max(weaponPower, 0),
                ManufacturingStatus = ManufacturingStatus.Complete,
                Hyperdrive = 1,
            };

            if (weaponPower > 0)
            {
                ship.SetPrimaryWeapon(
                    HardpointWeaponType.Turbolaser,
                    weaponPower,
                    weaponPower,
                    weaponPower,
                    weaponPower,
                    100
                );
            }

            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            return fleet;
        }

        /// <summary>
        /// Creates synthetic configuration sufficient for an automatic space battle.
        /// </summary>
        /// <returns>The synthetic game configuration.</returns>
        private static GameConfig CreateSpaceCombatConfig()
        {
            GameConfig config = new GameConfig();
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            config.Combat.SpaceCombat = new GameConfig.SpaceCombatConfig
            {
                AdmiralLeadershipDivisor = 10,
                CommanderCombatDivisor = 20,
                LaserCannonCapitalDamageMultiplier = 1.0 / 6.0,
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
            };
            return config;
        }

        /// <summary>
        /// Restores a saved campaign with a squadron stationed at an enemy planet.
        /// </summary>
        /// <param name="hyperdrive">The squadron's hyperdrive rating.</param>
        /// <param name="ownerless">Whether to clear the squadron's faction before saving.</param>
        /// <returns>The restored game and the identifiers of the squadron and its planet.</returns>
        private (
            GameRoot Game,
            string PlanetId,
            string FighterId
        ) CreateSavedGameWithDisplacedFighter(int hyperdrive, bool ownerless = false)
        {
            Faction enemy = new() { InstanceID = "enemy" };
            _game.GetFactions().Add(enemy);
            Planet enemyPlanet = CreatePlanet("enemy-planet", _faction.InstanceID, 10);
            _game.AttachNode(enemyPlanet, _planet.GetParent());
            Starfighter fighter = new()
            {
                InstanceID = "displaced-squadron",
                DisplayName = "Displaced Squadron",
                OwnerInstanceID = _faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 3,
                CurrentSquadronSize = 3,
                Hyperdrive = hyperdrive,
            };
            _game.AttachNode(fighter, enemyPlanet);
            _game.ChangeOwnership(enemyPlanet, enemy.InstanceID);
            if (ownerless)
                _game.ChangeOwnership(fighter, null);

            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_game);
            return (
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                enemyPlanet.InstanceID,
                fighter.InstanceID
            );
        }

        /// <summary>
        /// Creates a colonized planet for a session test.
        /// </summary>
        /// <param name="instanceId">The planet identifier.</param>
        /// <param name="ownerId">The owning faction's identifier.</param>
        /// <param name="positionX">The planet's horizontal coordinate.</param>
        /// <returns>The created planet.</returns>
        private static Planet CreatePlanet(string instanceId, string ownerId, int positionX)
        {
            return new Planet
            {
                InstanceID = instanceId,
                DisplayName = instanceId,
                OwnerInstanceID = ownerId,
                IsColonized = true,
                EnergyCapacity = 10,
                PositionX = positionX,
            };
        }

        /// <summary>
        /// Creates an undefended fixed headquarters and an invasion fleet with deterministic capture.
        /// </summary>
        /// <returns>The manager, attacking fleet, and target headquarters planet.</returns>
        private static (
            GameSession Manager,
            Fleet Fleet,
            Planet Target
        ) CreateHeadquartersAssaultGame()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Summary = new GameSummary { VictoryCondition = GameVictoryCondition.Headquarters };
            Faction attacker = new() { InstanceID = "ATTACKER", DisplayName = "Attacker" };
            Faction defender = new()
            {
                InstanceID = "DEFENDER",
                DisplayName = "Defender",
                HQInstanceID = "HEADQUARTERS",
            };
            game.GetFactions().Add(attacker);
            game.GetFactions().Add(defender);
            PlanetSector sector = new() { InstanceID = "SECTOR" };
            Planet target = CreatePlanet("HEADQUARTERS", defender.InstanceID, 0);
            target.IsHeadquarters = true;
            Planet attackerHeadquarters = CreatePlanet(
                "ATTACKER-HEADQUARTERS",
                attacker.InstanceID,
                100
            );
            attacker.HQInstanceID = attackerHeadquarters.InstanceID;
            Fleet fleet = EntityFactory.CreateFleet("FLEET", attacker.InstanceID);
            CapitalShip ship = new()
            {
                InstanceID = "SHIP",
                OwnerInstanceID = attacker.InstanceID,
                RegimentCapacity = 1,
                MaxHullStrength = 100,
                CurrentHullStrength = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            Regiment regiment = EntityFactory.CreateRegiment("REGIMENT", attacker.InstanceID);
            regiment.ManufacturingStatus = ManufacturingStatus.Complete;
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(target, sector);
            game.AttachNode(attackerHeadquarters, sector);
            game.AttachNode(fleet, target);
            game.AttachNode(ship, fleet);
            game.AttachNode(regiment, ship);
            GameSession manager = new(
                game,
                TestGameData.Create(
                    game.Config,
                    new[]
                    {
                        new MessageDefinition
                        {
                            ResultType = MessageResultType.PlanetaryAssault,
                            MessageType = MessageType.Conflict,
                            Outcome = MessageResultOutcome.Success,
                            PlanetOwnership = MessagePlanetOwnership.Owned,
                            Subject = "Headquarters assaulted",
                            Body = "Headquarters assaulted",
                        },
                    }
                )
            );
            return (manager, fleet, target);
        }

        /// <summary>
        /// Creates recovery game.
        /// </summary>
        /// <returns>The created recovery game.</returns>
        private static (
            GameSession manager,
            Officer officer,
            CapitalShip ship,
            Starfighter fighter
        ) CreateRecoveryGame()
        {
            GameConfig config = new GameConfig();
            config.Jedi.FastHealThreshold = 80;
            config.Recovery.NormalHealAmount = 1;
            config.Recovery.FastRepairIntervalTicks = 1;
            config.Recovery.FastReplacementIntervalTicks = 1;
            config.Smuggling.LossPercentByMinimumSupport[0] = 0;
            GameRoot game = TestGame.Create(config);
            Faction faction = new Faction { InstanceID = "FACTION", DisplayName = "Faction" };
            game.GetFactions().Add(faction);
            game.SetFactionController(faction.InstanceID, "PLAYER", PlayerControllerType.Human);
            PlanetSector sector = new PlanetSector { InstanceID = "SECTOR" };
            Planet planet = new Planet
            {
                InstanceID = "PLANET",
                DisplayName = "Planet",
                OwnerInstanceID = faction.InstanceID,
                IsColonized = true,
                EnergyCapacity = 1,
            };
            game.AttachNode(sector, game.GetGalaxyMap());
            game.AttachNode(planet, sector);

            Officer officer = EntityFactory.CreateOfficer("OFFICER", faction.InstanceID);
            officer.DisplayName = "Officer";
            officer.InjuryPoints = 1;
            Fleet fleet = EntityFactory.CreateFleet("FLEET", faction.InstanceID);
            fleet.DisplayName = "Fleet";
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "SHIP",
                DisplayName = "Ship",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxHullStrength = 100,
                CurrentHullStrength = 99,
                NextRepairTick = 1,
                RepairIntervalTicks = 1,
                StarfighterCapacity = 1,
            };
            Starfighter fighter = new Starfighter
            {
                InstanceID = "FIGHTER",
                DisplayName = "Fighter",
                OwnerInstanceID = faction.InstanceID,
                ManufacturingStatus = ManufacturingStatus.Complete,
                MaxSquadronSize = 12,
                CurrentSquadronSize = 11,
                NextReplacementTick = 1,
                ReplacementIntervalTicks = 1,
            };
            game.AttachNode(officer, planet);
            game.AttachNode(
                new Building
                {
                    InstanceID = "SHIPYARD",
                    OwnerInstanceID = faction.InstanceID,
                    BuildingType = BuildingType.Shipyard,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                planet
            );
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);
            game.AttachNode(fighter, ship);

            MessageDefinition[] definitions =
            {
                CreateMessageDefinition(MessageResultType.OfficerRecovered, MessageType.Mission),
                CreateMessageDefinition(MessageResultType.CapitalShipRepaired, MessageType.Fleet),
                CreateMessageDefinition(MessageResultType.StarfighterRepaired, MessageType.Fleet),
            };
            GameSession manager = new GameSession(game, TestGameData.Create(config, definitions));
            return (manager, officer, ship, fighter);
        }

        /// <summary>
        /// Creates message definition.
        /// </summary>
        /// <param name="resultType">The result type.</param>
        /// <param name="messageType">The message type.</param>
        /// <returns>The created message definition.</returns>
        private static MessageDefinition CreateMessageDefinition(
            MessageResultType resultType,
            MessageType messageType
        )
        {
            return new MessageDefinition
            {
                ResultType = resultType,
                MessageType = messageType,
                Subject = resultType.ToString(),
                Body = resultType.ToString(),
            };
        }

        /// <summary>
        /// Creates a Force-sensitive officer template for session tests.
        /// </summary>
        /// <param name="trainer">Whether the officer can train other officers.</param>
        /// <returns>The fixture officer template.</returns>
        private static Officer CreateForceTemplate(bool trainer)
        {
            return new Officer
            {
                TypeID = "force-template",
                IsJediTrainer = trainer,
                GrowsForceOnMission = trainer,
                IsKnownJedi = trainer,
                JediProbability = 70,
                JediLevel = 40,
                JediLevelVariance = 5,
                RosterOrder = 4,
                ForceDiscoveryConditionals = new List<GameConditional>
                {
                    new HasEventActivatedConditional { EventInstanceID = "force-discovery" },
                },
            };
        }

        /// <summary>
        /// Creates a paused officer mission originating aboard a friendly ship in contested orbit.
        /// </summary>
        /// <returns>The game, target planet, friendly ship, officer, and sabotage target.</returns>
        private static (
            GameRoot game,
            Planet planet,
            CapitalShip ship,
            Officer officer,
            Regiment target
        ) CreateFleetMissionCaptureScene()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.SetGameSpeed(TickSpeed.Paused);
            game.Random = new FixedRNG(0.01);
            game.GetFactions().Add(new Faction { InstanceID = "empire" });
            game.GetFactions().Add(new Faction { InstanceID = "rebels" });
            PlanetSector sector = new PlanetSector { InstanceID = "capture-sector" };
            game.AttachNode(sector, game.Galaxy);
            Planet planet = CreatePlanet("enemy-planet", "rebels", 0);
            game.AttachNode(planet, sector);
            Fleet fleet = new Fleet { InstanceID = "own-fleet", OwnerInstanceID = "empire" };
            game.AttachNode(fleet, planet);
            CapitalShip ship = new CapitalShip
            {
                InstanceID = "own-ship",
                OwnerInstanceID = "empire",
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(ship, fleet);
            Fleet enemyFleet = new Fleet { InstanceID = "enemy-fleet", OwnerInstanceID = "rebels" };
            game.AttachNode(enemyFleet, planet);
            game.AttachNode(
                new CapitalShip
                {
                    InstanceID = "enemy-ship",
                    OwnerInstanceID = "rebels",
                    DetectionRating = 100,
                    ManufacturingStatus = ManufacturingStatus.Complete,
                },
                enemyFleet
            );
            Officer officer = EntityFactory.CreateOfficer("Needa", "empire");
            game.AttachNode(officer, ship);
            Regiment target = new Regiment
            {
                InstanceID = "enemy-regiment",
                OwnerInstanceID = "rebels",
                DetectionRating = 100,
                ManufacturingStatus = ManufacturingStatus.Complete,
            };
            game.AttachNode(target, planet);
            game.Config.ProbabilityTables.Mission.Evasion = new Dictionary<int, int>
            {
                { -1000, 0 },
            };
            game.Config.DuelResolution.MinimumInjuryChance = 0;
            game.Config.DuelResolution.CaptureEvasionInjuryBaseChance = 0;
            return (game, planet, ship, officer, target);
        }

        /// <summary>
        /// Describes a sabotage mission for one officer against an enemy regiment.
        /// </summary>
        /// <param name="game">The active game.</param>
        /// <param name="planet">The target planet.</param>
        /// <param name="officer">The assigned officer.</param>
        /// <param name="target">The target regiment.</param>
        /// <returns>The mission request.</returns>
        private static MissionContext CreateFleetMissionContext(
            GameRoot game,
            Planet planet,
            Officer officer,
            Regiment target
        )
        {
            return new MissionContext
            {
                Game = game,
                MissionTypeID = SabotageMission.MissionTypeID,
                OwnerInstanceId = officer.OwnerInstanceID,
                Location = planet,
                SelectedTarget = target,
                MainParticipants = new List<IMissionParticipant> { officer },
                DecoyParticipants = new List<IMissionParticipant>(),
            };
        }

        /// <summary>
        /// Creates the minimal content catalog required for advisor-managed garrison production.
        /// </summary>
        /// <param name="config">The game configuration shared with the test game.</param>
        /// <param name="factionId">The faction allowed to manufacture the garrison.</param>
        /// <param name="regimentTypeId">The configured garrison regiment type.</param>
        /// <returns>A catalog containing the requested garrison template.</returns>
        private static GameDataCatalog CreateAutomationGameData(
            GameConfig config,
            string factionId,
            string regimentTypeId
        )
        {
            GameGenerationConfig generationConfig = new GameGenerationConfig();
            Regiment garrison = new Regiment
            {
                TypeID = regimentTypeId,
                ConstructionCost = 1,
                BaseBuildSpeed = 1,
                ManufacturingFactionInstanceIDs = new List<string> { factionId },
            };
            return new GameDataCatalog(
                config,
                generationConfig,
                new[]
                {
                    new Faction { InstanceID = factionId, GarrisonTroopTypeID = regimentTypeId },
                },
                Array.Empty<PlanetSector>(),
                Array.Empty<Building>(),
                Array.Empty<CapitalShip>(),
                Array.Empty<Starfighter>(),
                new[] { garrison },
                Array.Empty<SpecialForces>(),
                Array.Empty<Officer>(),
                Array.Empty<GameEvent>(),
                Array.Empty<MessageDefinition>(),
                new EncyclopediaEntries(),
                new FactionThemes()
            );
        }

        /// <summary>
        /// Completes fixture mutations while isolating tests from cosmetic message creation.
        /// </summary>
        /// <param name="session">The session owning the fixture changes.</param>
        private static void CompleteModelChanges(GameSession session)
        {
            session
                .ExecuteCommandAsync(() =>
                {
                    session.Pipeline.ProcessResults(
                        Array.Empty<GameResult>(),
                        processMessages: false
                    );
                    return true;
                })
                .GetAwaiter()
                .GetResult();
        }
    }
}
