using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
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
            Assert.Throws<InvalidOperationException>(() => mod.OnGameLoaded(_ => { }));
            Assert.Throws<InvalidOperationException>(() => mod.OnGameUnloaded(_ => { }));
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
        public void OnGameLoaded_LocalCallbackThrows_StillCallsNextHandler()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            var mod = CreateMod(context =>
            {
                context.OnGameLoaded(_ => throw new Exception("broken"));
                context.OnGameLoaded(active => context.Data.Set(active, "loaded", "yes"));
            });
            LogAssert.Expect(LogType.Error, new Regex(@"\[raid\] OnGameLoaded failed: .*broken"));
            mod.Connect(session, false);
            Assert.IsTrue(mod.Data.TryGet(game, "loaded", out _));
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
        public void OnGameUnloaded_FailedCleanup_ReleasesGameAfterRemainingCallbacks()
        {
            var game = TestGame.Create(TestConfig.Create());
            using var session = new GameSession(game, TestGameData.Create(game.Config));
            int calls = 0;
            var mod = CreateMod(context =>
            {
                context.OnGameUnloaded(_ => throw new Exception("broken"));
                context.OnGameUnloaded(outgoing =>
                {
                    if (outgoing == game && context.Game == game)
                        calls++;
                });
            });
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
        /// <returns>The initialized context.</returns>
        private static ModContext CreateMod(Action<ModContext> initialize)
        {
            var context = new ModContext(
                ContentModDefinition.Create(
                    "raid",
                    "1",
                    "Raid",
                    new ContentPackDefinition { ID = "base", Version = "1" }
                )
            );
            context.Initialize(new TestMod(initialize));
            return context;
        }

        private sealed class TestMod : IGameMod
        {
            private readonly Action<ModContext> _initialize;

            /// <summary>
            /// Captures the registrations to perform at startup.
            /// </summary>
            /// <param name="initialize">The test's registration callback.</param>
            public TestMod(Action<ModContext> initialize) => _initialize = initialize;

            /// <summary>
            /// Runs the registrations with the supplied context.
            /// </summary>
            /// <param name="context">The mod under test.</param>
            public void Initialize(ModContext context) => _initialize(context);
        }
    }
}
