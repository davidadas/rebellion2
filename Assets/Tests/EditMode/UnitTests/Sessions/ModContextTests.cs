using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Modding;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.TestTools;

namespace Rebellion.Tests.Sessions
{
    public sealed class ModContextTests
    {
        [Test]
        public void Queries_BeforeFirstCampaign_RejectsQuery()
        {
            var mod = CreateMod(_ => { });
            Assert.Throws<InvalidOperationException>(() => _ = mod.Queries.Movement);
        }

        [Test]
        public void Queries_ActiveCampaign_UsesSessionInstances()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var mod = CreateMod(_ => { });
            mod.Connect(session, false);
            var queries = mod.Queries;
            Assert.AreSame(session.GetService<BombardmentQueries>(), queries.Bombardment);
            Assert.AreSame(session.GetService<FogOfWarQueries>(), queries.FogOfWar);
            Assert.AreSame(session.GetService<HeadquartersQueries>(), queries.Headquarters);
            Assert.AreSame(session.GetService<ManufacturingQueries>(), queries.Manufacturing);
            Assert.AreSame(session.GetService<MissionQueries>(), queries.Missions);
            Assert.AreSame(session.GetService<MovementQueries>(), queries.Movement);
            Assert.AreSame(session.GetService<PersonnelQueries>(), queries.Personnel);
            Assert.AreSame(session.GetService<PlanetaryAssaultQueries>(), queries.PlanetaryAssault);
            Assert.AreSame(session.GetService<PlanetaryControlQueries>(), queries.PlanetaryControl);
            Assert.AreSame(
                session.GetService<ResourceProductionQueries>(),
                queries.ResourceProduction
            );
            Assert.AreSame(session.GetService<SpaceCombatQueries>(), queries.SpaceCombat);
            Assert.AreSame(session.GetService<VictoryQueries>(), queries.Victory);
            mod.Disconnect();
        }

        [Test]
        public void Queries_ReconnectedMod_UsesCurrentCampaignQueries()
        {
            var first = TestGame.Create(TestConfig.Create());
            var next = TestGame.Create(TestConfig.Create());
            using var firstSession = new GameSession(first, TestGameData.Create(first.Config));
            using var nextSession = new GameSession(next, TestGameData.Create(next.Config));
            var mod = CreateMod(_ => { });
            mod.Connect(firstSession, false);
            var queries = mod.Queries;
            Assert.AreSame(firstSession.GetService<MovementQueries>(), queries.Movement);
            mod.Disconnect();
            mod.Connect(nextSession, false);
            Assert.AreSame(nextSession.GetService<MovementQueries>(), queries.Movement);
            mod.Disconnect();
        }

        [Test]
        public void Queries_DuringUnload_DoesNotResolveReplacementServices()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            ModContext mod = null;
            InvalidOperationException failure = null;
            mod = CreateMod(
                _ => { },
                unloaded: outgoing =>
                {
                    Assert.AreSame(game, outgoing);
                    failure = Assert.Throws<InvalidOperationException>(() =>
                        _ = mod.Queries.Movement
                    );
                }
            );
            mod.Connect(session, false);
            session.ReplaceGame(TestGame.Create(TestConfig.Create()));
            Assert.Throws<InvalidOperationException>(() => _ = mod.Queries.Movement);
            mod.Disconnect();
            Assert.IsNotNull(failure);
            Assert.Throws<InvalidOperationException>(() => _ = mod.Queries.Movement);
        }

        [Test]
        public void Observe_ReconnectedMod_ReceivesCurrentCampaign()
        {
            var first = TestGame.Create(TestConfig.Create());
            var next = TestGame.Create(TestConfig.Create());
            using var firstSession = new GameSession(first, TestGameData.Create(first.Config));
            using var nextSession = new GameSession(next, TestGameData.Create(next.Config));
            var mod = CreateMod(context =>
                context.Observe<UnitArrivedResult>(
                    (game, _) => context.Data.Set(game, "arrival", "seen")
                )
            );
            mod.Connect(firstSession, false);
            mod.Disconnect();
            mod.Connect(nextSession, false);

            nextSession.Results.Publish(
                new UnitArrivedResult { Unit = new Starfighter(), Destination = new Planet() }
            );

            Assert.IsTrue(mod.Data.TryGet(next, "arrival", out _));
            Assert.IsFalse(mod.Data.TryGet(first, "arrival", out _));
        }

        [Test]
        public void Observe_ArrivalAfterDisconnect_LeavesLastRecordedPlanetIntact()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var squadron = new Starfighter();
            var mod = CreateMod(context =>
                context.Observe<UnitArrivedResult>(
                    (_, result) =>
                    {
                        if (result.Unit is Starfighter fighter && result.Destination != null)
                            context.Data.Set(fighter, "lastPlanet", result.Destination.InstanceID);
                    }
                )
            );
            mod.Connect(session, false);
            session.Results.Publish(
                new UnitArrivedResult
                {
                    Unit = squadron,
                    Destination = new Planet { InstanceID = "home" },
                }
            );
            mod.Disconnect();
            session.Results.Publish(
                new UnitArrivedResult
                {
                    Unit = squadron,
                    Destination = new Planet { InstanceID = "away" },
                }
            );
            Assert.IsTrue(mod.Data.TryGet(squadron, "lastPlanet", out var id));
            Assert.AreEqual("home", id);
        }

        [Test]
        public void Observe_MixedBatchWithLocalFailure_KeepsRegistrationAndArrivalOrder()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var delivered = new System.Collections.Generic.List<string>();
            var mod = CreateMod(context =>
            {
                context.Observe<UnitArrivedResult>(
                    (_, result) =>
                    {
                        delivered.Add("first-" + result.MovementGroupID);
                        if (result.MovementGroupID == "a")
                            throw new InvalidOperationException("first arrival failed");
                    }
                );
                context.Observe<UnitArrivedResult>(
                    (_, result) => delivered.Add("second-" + result.MovementGroupID)
                );
            });
            mod.Connect(session, false);
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[raid\] UnitArrivedResult failed: .*first arrival failed")
            );
            session.Results.Publish(
                new GameResult[]
                {
                    new UnitArrivedResult
                    {
                        MovementGroupID = "a",
                        Unit = new Starfighter(),
                        Destination = new Planet(),
                    },
                    new OtherResult(),
                    new UnitArrivedResult
                    {
                        MovementGroupID = "b",
                        Unit = new Starfighter(),
                        Destination = new Planet(),
                    },
                }
            );
            CollectionAssert.AreEqual(
                new[] { "first-a", "first-b", "second-a", "second-b" },
                delivered
            );
            mod.Disconnect();
        }

        [Test]
        public void Initialize_AfterReturning_RejectsFurtherRegistration()
        {
            var mod = CreateMod(_ => { });
            Assert.Throws<InvalidOperationException>(() =>
                mod.Observe<UnitArrivedResult>((_, _) => { })
            );
        }

        [Test]
        public void Observe_LocalCallbackThrows_LogsModAndDeliversNextCallback()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            int calls = 0;
            var mod = CreateMod(context =>
            {
                context.Observe<UnitArrivedResult>(
                    (_, _) => throw new InvalidOperationException("broken")
                );
                context.Observe<UnitArrivedResult>((_, _) => calls++);
            });
            mod.Connect(session, false);
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[raid\] UnitArrivedResult failed: .*broken")
            );
            session.Results.Publish(
                new UnitArrivedResult { Unit = new Starfighter(), Destination = new Planet() }
            );
            Assert.AreEqual(1, calls);
        }

        [Test]
        public void Log_DuringInitialization_IdentifiesMod()
        {
            var previous = GameLogger.MinimumLevel;
            try
            {
                GameLogger.SetMinimumLevel(GameLogger.LogLevel.Info);
                LogAssert.Expect(LogType.Log, new Regex(@"\[Info\] \[raid\] ready"));
                CreateMod(context => context.Log("ready"));
            }
            finally
            {
                GameLogger.SetMinimumLevel(previous);
            }
        }

        [TestCase(GameLogger.LogLevel.Warning, LogType.Warning)]
        [TestCase(GameLogger.LogLevel.Error, LogType.Error)]
        [TestCase(GameLogger.LogLevel.Debug, LogType.Log)]
        public void Log_ExplicitLevel_EmitsTaggedMessageAtRequestedSeverity(
            GameLogger.LogLevel level,
            LogType expectedType
        )
        {
            var previous = GameLogger.MinimumLevel;
            try
            {
                GameLogger.SetMinimumLevel(GameLogger.LogLevel.Debug);
                LogAssert.Expect(expectedType, new Regex($@"\[{level}\] \[raid\] ready"));
                CreateMod(context => context.Log("ready", level));
            }
            finally
            {
                GameLogger.SetMinimumLevel(previous);
            }
        }

        [Test]
        public void Connect_LocalLoadThrows_KeepsObserversConnected()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var mod = CreateMod(
                context =>
                    context.Observe<OtherResult>(
                        (active, _) => context.Data.Set(active, "observed", "yes")
                    ),
                loaded: _ => throw new Exception("broken")
            );
            LogAssert.Expect(LogType.Error, new Regex(@"\[raid\] OnGameLoaded failed: .*broken"));
            mod.Connect(session, false);
            session.Results.Publish(new OtherResult());
            Assert.IsTrue(mod.Data.TryGet(game, "observed", out _));
        }

        [Test]
        public void Observe_CoordinatedCallbackThrows_PropagatesModAndCause()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var failure = new Exception("broken");
            var mod = CreateMod(context =>
                context.Observe<UnitArrivedResult>((_, _) => throw failure)
            );
            mod.Connect(session, true);
            LogAssert.Expect(
                LogType.Error,
                new Regex(@"\[raid\] UnitArrivedResult failed: .*broken")
            );
            var error = Assert.Throws<InvalidOperationException>(() =>
                session.Results.Publish(
                    new UnitArrivedResult { Unit = new Starfighter(), Destination = new Planet() }
                )
            );
            Assert.AreEqual("[raid] UnitArrivedResult failed", error.Message);
            Assert.AreSame(failure, error.InnerException);
        }

        [Test]
        public void Disconnect_FailedCleanup_ReleasesOutgoingGameOnce()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            int calls = 0;
            ModContext mod = null;
            mod = CreateMod(
                _ => { },
                unloaded: outgoing =>
                {
                    if (outgoing == game && mod.Game == game)
                        calls++;
                    throw new Exception("broken");
                }
            );
            mod.Connect(session, true);
            LogAssert.Expect(LogType.Error, new Regex(@"\[raid\] OnGameUnloaded failed: .*broken"));
            mod.Disconnect();
            mod.Disconnect();
            Assert.AreEqual(1, calls);
            Assert.IsNull(mod.Game);
        }

        private sealed class OtherResult : GameResult { }

        /// <summary>
        /// Registers the test callbacks through the mod entry point.
        /// </summary>
        /// <param name="initialize">The registrations for this test.</param>
        /// <param name="loaded">Optional action when a campaign is ready.</param>
        /// <param name="unloaded">Optional action when a campaign ends.</param>
        /// <returns>The initialized context.</returns>
        private static ModContext CreateMod(
            Action<ModContext> initialize,
            Action<GameRoot> loaded = null,
            Action<GameRoot> unloaded = null
        )
        {
            var context = new ModContext(
                ContentModDefinition.Create(
                    "raid",
                    "1",
                    "Raid",
                    new ContentPackDefinition { ID = "base", Version = "1" }
                )
            );
            context.Initialize(new TestMod(initialize, loaded, unloaded));
            return context;
        }

        private sealed class TestMod : GameMod
        {
            private readonly Action<ModContext> _initialize;
            private readonly Action<GameRoot> _loaded;
            private readonly Action<GameRoot> _unloaded;

            /// <summary>
            /// Captures the actions to run at each stage of the mod lifecycle.
            /// </summary>
            /// <param name="initialize">Startup action.</param>
            /// <param name="loaded">Campaign load action.</param>
            /// <param name="unloaded">Campaign cleanup action.</param>
            public TestMod(
                Action<ModContext> initialize,
                Action<GameRoot> loaded,
                Action<GameRoot> unloaded
            )
            {
                _initialize = initialize;
                _loaded = loaded;
                _unloaded = unloaded;
            }

            /// <summary>
            /// Registers result observers for this test.
            /// </summary>
            /// <param name="context">The mod's context.</param>
            public override void Initialize(ModContext context) => _initialize(context);

            /// <summary>
            /// Runs the test's campaign load action.
            /// </summary>
            /// <param name="game">The incoming campaign.</param>
            public override void OnGameLoaded(GameRoot game) => _loaded?.Invoke(game);

            /// <summary>
            /// Runs the test's campaign cleanup action.
            /// </summary>
            /// <param name="game">The outgoing campaign.</param>
            public override void OnGameUnloaded(GameRoot game) => _unloaded?.Invoke(game);
        }
    }
}
