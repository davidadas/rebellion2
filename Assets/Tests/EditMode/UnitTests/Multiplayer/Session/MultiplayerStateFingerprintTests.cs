using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;
using InvalidOperationException = global::System.InvalidOperationException;

namespace Rebellion.Tests.Multiplayer
{
    [TestFixture]
    public sealed class MultiplayerStateFingerprintTests
    {
        private GameSession _source;
        private GameSession _restored;

        /// <summary>
        /// Creates independent source and restored sessions for continuation comparisons.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Summary.Seed = 123;
            game.GetFactions().Add(new Faction { InstanceID = "owner" });
            game.SetFactionController("owner", "participant", PlayerControllerType.Human);
            _source = new GameSession(game, TestGameData.Create(game.Config));
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_source);
            _source.ReplaceGame(MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash));
            _restored = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_source.Game.Config)
            );
        }

        /// <summary>
        /// Releases both session-owned service scopes.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _source.Dispose();
            _restored.Dispose();
        }

        [Test]
        public void ComputeSimulation_DifferentResultNames_DetectsSubscriptionChange()
        {
            var first = CreateEventDefinition();
            var second = CreateEventDefinition();
            second.Triggers[0] = new GameTrigger("UnitDestroyed");
            _source.Game.GetEventPool().Add(first);
            _restored.Game.GetEventPool().Add(second);
            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_FilterValuesDiffer_DetectsChangeRegardlessOfAttributeOrder()
        {
            var first = CreateEventDefinition();
            var second = CreateEventDefinition();
            first.Triggers[0] = new GameTrigger("BlockadeChanged")
            {
                Filters = { ["PlanetInstanceID"] = "p", ["IsBlockaded"] = false },
            };
            second.Triggers[0] = new GameTrigger("BlockadeChanged")
            {
                Filters = { ["IsBlockaded"] = false, ["PlanetInstanceID"] = "p" },
            };
            _source.Game.GetEventPool().Add(first);
            _restored.Game.GetEventPool().Add(second);
            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
            second.Triggers[0].Filters["IsBlockaded"] = true;
            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_DifferentModState_RejectsMatch()
        {
            new ModData("raid").Set(_source.Game, "state", "returning");
            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_ModKeysReusedAfterRecovery_ReturnsSameFingerprint()
        {
            var data = new ModData("raid");
            data.Set(_source.Game, "old", "removed");
            foreach (var session in new[] { _source, _restored })
                data.Set(session.Game, "alpha", "value");
            data.Remove(_source.Game, "old");
            foreach (var session in new[] { _source, _restored })
                data.Set(session.Game, "zulu", "value");
            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_EquivalentRecovery_ReturnsSameFingerprint()
        {
            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [TestCase(null, "owner")]
        [TestCase("owner", "other")]
        public void ComputeSimulation_OfficerRecruitmentFlagsDiffer_DetectsBattleAllegianceChange(
            string first,
            string second
        )
        {
            _source
                .ExecuteCommandAsync(() =>
                {
                    AttachOfficer(_source.Game, first);
                    return true;
                })
                .GetAwaiter()
                .GetResult();
            _restored
                .ExecuteCommandAsync(() =>
                {
                    AttachOfficer(_restored.Game, second);
                    return true;
                })
                .GetAwaiter()
                .GetResult();

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_DifferentLivePlayerName_DetectsDifference()
        {
            _restored.Game.GetFactionPlayer("owner").DisplayName = "Current player";

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_DifferentLiveSpeedRevision_DetectsDifference()
        {
            _restored.Game.GetFactionPlayer("owner").GameSpeedSelectionRevision++;

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_DifferentRuntimeIdentityMode_DetectsDifference()
        {
            _restored.Game.UseDeterministicRuntimeIdentifiers = true;

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_IndependentEventDefinitions_MatchAfterSnapshotRestore()
        {
            GameRoot game = TestGame.Create(TestConfig.Create());
            using GameSession source = new(
                game,
                TestGameData.Create(game.Config, gameEvents: new[] { CreateEventDefinition() })
            );
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(source);
            source.ReplaceGame(MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash));
            using GameSession restored = new(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(game.Config, gameEvents: new[] { CreateEventDefinition() })
            );

            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(source),
                MultiplayerStateFingerprint.ComputeSimulation(restored)
            );
        }

        [Test]
        public void ComputeSimulation_LocalUIChange_IgnoresPresentation()
        {
            _restored.Game.GetFactionPlayer("owner").UIState.GetOrCreateSection("Selection").Values[
                "selected"
            ] = "local-selection";

            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_FactionRuntimeRuleChange_DetectsDifference()
        {
            _restored.Game.GetFactionByOwnerInstanceID("owner").Settings.BattleLossLoyaltyDivisor++;

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_RuntimeConfigurationChanged_DetectsDifference()
        {
            _restored.Game.Config.Production.MaintenanceShortfallAutoscrapInterval++;

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void ComputeSimulation_DifferentActualRandomSeed_DetectsDifference()
        {
            GameRoot state = _restored.Game;
            state.Random = new SystemRandomProvider(456, state.RandomIndex);
            state.Summary.Seed = _source.Game.Summary.Seed;
            _restored.ReplaceGame(state);
            Assert.AreEqual(_source.Game.Summary.Seed, _restored.Game.Summary.Seed);
            Assert.AreEqual(_source.Game.RandomIndex, _restored.Game.RandomIndex);

            Assert.AreNotEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_source),
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void VerifyLoadedGame_EquivalentContinuation_AdmitsRestoredSession()
        {
            string expected = MultiplayerStateFingerprint.ComputeSimulation(_source);
            Assert.AreEqual(
                expected,
                MultiplayerStateFingerprint.VerifyLoadedGame(_restored, expected)
            );
        }

        [TestCase(0.125f, 0f, 0f)]
        [TestCase(0f, 0.125f, 0f)]
        [TestCase(0f, 0f, 0.125f)]
        public void VerifyLoadedGame_ShipComponentPosition_VerifiesEveryCoordinate(
            float x,
            float y,
            float z
        )
        {
            GameRoot game = _source.Game;
            PlanetSector sector = new() { InstanceID = "sector" };
            Planet planet = new() { InstanceID = "planet" };
            Fleet fleet = new() { InstanceID = "fleet", OwnerInstanceID = "owner" };
            CapitalShip ship = new() { InstanceID = "ship", OwnerInstanceID = "owner" };
            ship.Components.Items.Add(
                new SublightEngine
                {
                    ComponentID = "engine",
                    Position = new Vector3(-0.125f, 0.25f, -0.5f),
                }
            );
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(fleet, planet);
            game.AttachNode(ship, fleet);

            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_source);
            _restored.ReplaceGame(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash)
            );
            string expected = MultiplayerStateFingerprint.ComputeSimulation(_source);
            Assert.AreEqual(
                expected,
                MultiplayerStateFingerprint.VerifyLoadedGame(_restored, expected)
            );

            CapitalShip restoredShip = _restored.Game.GetSceneNodeByInstanceID<CapitalShip>("ship");
            restoredShip.Components.Items[0].Position += new Vector3(x, y, z);
            Assert.Throws<System.InvalidOperationException>(() =>
                MultiplayerStateFingerprint.VerifyLoadedGame(_restored, expected)
            );
        }

        [Test]
        public void VerifyLoadedGame_ChangedRestoredRule_RejectsBeforeGameplay()
        {
            string expected = MultiplayerStateFingerprint.ComputeSimulation(_source);
            _restored.Game.GetFactionByOwnerInstanceID("owner").Settings.BattleLossLoyaltyDivisor++;
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerStateFingerprint.VerifyLoadedGame(_restored, expected)
            );
        }

        [TestCase(null)]
        [TestCase("")]
        public void VerifyLoadedGame_MissingSourceFingerprint_RejectsBeforeGameplay(string expected)
        {
            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerStateFingerprint.VerifyLoadedGame(_restored, expected)
            );
        }

        [Test]
        public void VerifyLoadedGame_ActualSeedDiffersFromSummary_PreservesNextWideDraw()
        {
            _source.Dispose();
            GameRoot game = TestGame.Create(TestConfig.Create());
            game.Summary.Seed = 123;
            game.Random = new SystemRandomProvider(456);
            game.Random.NextInt(int.MinValue, int.MaxValue);
            _source = new GameSession(game, TestGameData.Create(game.Config));
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_source);
            _restored.Dispose();
            _restored = new GameSession(
                MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                TestGameData.Create(_source.Game.Config)
            );

            MultiplayerStateFingerprint.VerifyLoadedGame(
                _restored,
                MultiplayerStateFingerprint.ComputeSimulation(_source)
            );
            Assert.AreEqual(
                _source.Game.Random.NextInt(int.MinValue, int.MaxValue),
                _restored.Game.Random.NextInt(int.MinValue, int.MaxValue)
            );
        }

        [Test]
        public void VerifyLoadedGame_RepeatedRecoveryAndDraws_PreservesIndependentContinuation()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_source);
                _restored.Dispose();
                _restored = new GameSession(
                    MultiplayerSnapshotCodec.Restore(snapshot.Payload, snapshot.Hash),
                    TestGameData.Create(_source.Game.Config)
                );
                MultiplayerStateFingerprint.VerifyLoadedGame(
                    _restored,
                    MultiplayerStateFingerprint.ComputeSimulation(_source)
                );

                for (int draw = 0; draw < 8; draw++)
                    Assert.AreEqual(
                        _source.Game.Random.NextInt(int.MinValue, int.MaxValue),
                        _restored.Game.Random.NextInt(int.MinValue, int.MaxValue)
                    );
            }
        }

        [Test]
        public void ComputeSimulation_ReplacedModelRandomWithoutServiceRebind_RejectsSplitOwnership()
        {
            _restored.Game.Random = new SystemRandomProvider(456);

            Assert.Throws<InvalidOperationException>(() =>
                MultiplayerStateFingerprint.ComputeSimulation(_restored)
            );
        }

        [Test]
        public void Compute_UnassignedPrototypeIdentity_DoesNotAllocateIdentifier()
        {
            CapitalShip prototype = new() { TypeID = "prototype" };

            MultiplayerStateFingerprint.Compute(prototype);

            Assert.IsNull(prototype.PeekInstanceID());
        }

        [Test]
        public void Compute_CachedPrivateFieldReader_DetectsMutation()
        {
            AccessorState state = new();
            string before = MultiplayerStateFingerprint.Compute(state);

            state.SetCount(2);

            Assert.AreNotEqual(before, MultiplayerStateFingerprint.Compute(state));
        }

        [TestCase(null, 2)]
        [TestCase(2, null)]
        public void Compute_CachedNullablePropertyReader_DetectsMutation(int? before, int? after)
        {
            AccessorState state = new() { Pending = before };
            string fingerprint = MultiplayerStateFingerprint.Compute(state);

            state.Pending = after;

            Assert.AreNotEqual(fingerprint, MultiplayerStateFingerprint.Compute(state));
        }

        /// <summary>
        /// Attaches one identified officer beneath an owned planet without changing the random stream.
        /// </summary>
        /// <param name="game">The authoritative graph receiving the officer.</param>
        /// <param name="recruitingFactionID">The current authored allegiance, or null when unspecified.</param>
        private static void AttachOfficer(GameRoot game, string recruitingFactionID)
        {
            PlanetSector sector = new() { InstanceID = "loyalty-sector" };
            Planet planet = new()
            {
                InstanceID = "loyalty-planet",
                OwnerInstanceID = "owner",
                IsColonized = true,
            };
            planet.SetFullPopularSupport("owner");
            game.AttachNode(sector, game.Galaxy);
            game.AttachNode(planet, sector);
            game.AttachNode(
                new Officer
                {
                    InstanceID = "loyalty-officer",
                    TypeID = "authored-officer",
                    OwnerInstanceID = "owner",
                    RecruitingFactionInstanceIDs =
                        recruitingFactionID == null
                            ? new List<string>()
                            : new List<string> { recruitingFactionID },
                },
                planet
            );
        }

        /// <summary>
        /// Creates a separately loaded event expression with no scene identity.
        /// </summary>
        /// <returns>The independently authored event definition.</returns>
        private static GameEvent CreateEventDefinition() =>
            new()
            {
                InstanceID = "event",
                Triggers = { new GameTrigger("UnitQueuedForProduction") },
                Conditionals = { new TickCountConditional { Ticks = 5 } },
            };

        [PersistableObject]
        private sealed class AccessorState
        {
            [PersistableMember]
            private int _count = 1;

            public int? Pending { get; set; }

            /// <summary>
            /// Changes the persisted private field through the helper's public behavior.
            /// </summary>
            /// <param name="count">The replacement count.</param>
            public void SetCount(int count) => _count = count;
        }
    }
}
