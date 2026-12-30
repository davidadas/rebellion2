using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Gameplay;
using Rebellion.Multiplayer;
using UnityEngine;

namespace Rebellion.Tests.Multiplayer
{
    public sealed class MultiplayerRecoveryStoreTests
    {
        private string _directory;
        private MultiplayerRecoveryStore _store;
        private MultiplayerRecoveryRecord _record;
        private GameSession _session;

        /// <summary>
        /// Creates isolated storage and a deterministic two-player simulation.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(
                Path.GetTempPath(),
                "rebellion-recovery-test-" + Guid.NewGuid().ToString("N")
            );
            _store = new MultiplayerRecoveryStore(_directory);
            _record = MultiplayerRecoveryRecordTests.CreateRecord();
            GameRoot game = TestGame.Create(
                new GameSummary { Seed = 12345, PlayerFactionID = "FNALL1" },
                TestConfig.Create()
            );
            game.GetFactions()
                .AddRange(
                    new[]
                    {
                        new Faction { InstanceID = "FNALL1" },
                        new Faction { InstanceID = "FNEMP1" },
                    }
                );
            game.SetFactionController("FNALL1", "host-player", PlayerControllerType.Human);
            game.SetFactionController("FNEMP1", "guest-player", PlayerControllerType.Human);
            game.UseDeterministicRuntimeIdentifiers = true;
            MultiplayerCampaignAdmission.InitializeCampaign(
                game,
                new MultiplayerCampaignIdentity
                {
                    HostUserID = "host",
                    GuestUserID = "guest",
                    HostFactionID = "FNALL1",
                    GuestFactionID = "FNEMP1",
                },
                true
            );
            game.Metadata.CampaignID = _record.campaignID;
            _session = new GameSession(game, TestGameData.Create(game.Config));
            MultiplayerSnapshot initial = MultiplayerSnapshotCodec.Capture(_session);
            _session.ReplaceGame(MultiplayerSnapshotCodec.Restore(initial.Payload, initial.Hash));
        }

        /// <summary>
        /// Releases the simulation and deletes only this fixture's generated files.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, true);
        }

        [Test]
        public void ReadRecord_NoCheckpoint_ReturnsNull()
        {
            Assert.IsNull(_store.ReadRecord("host"));
        }

        [Test]
        public void HasCheckpoints_NoDirectory_ReturnsFalseWithoutCreatingStorage()
        {
            Assert.IsFalse(_store.HasCheckpoints);
            Assert.IsFalse(Directory.Exists(_directory));
        }

        [Test]
        public void HasCheckpoints_ManualSaveOnly_ReturnsFalse()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, "save_slot_1.sav"), "manual save");

            Assert.IsFalse(_store.HasCheckpoints);
        }

        [Test]
        public async Task HasCheckpoints_PublishedRecovery_ReturnsTrueAsync()
        {
            await WriteCheckpointAsync("host");

            Assert.IsTrue(_store.HasCheckpoints);
        }

        [Test]
        public async Task Delete_DeclinedRecovery_PreservesManualSaveAndMetadataAsync()
        {
            await WriteCheckpointAsync("host");
            string manualPath = Path.Combine(_directory, "save_slot_1.sav");
            string metadataPath = Path.Combine(_directory, "save_slot_1.metadata.xml");
            File.WriteAllText(manualPath, "manual save");
            File.WriteAllText(metadataPath, "manual metadata");

            _store.Delete("host", _record.campaignID);

            Assert.IsFalse(_store.HasCheckpoints);
            Assert.AreEqual("manual save", File.ReadAllText(manualPath));
            Assert.AreEqual("manual metadata", File.ReadAllText(metadataPath));
        }

        [Test]
        public async Task Delete_CompletedCampaign_RemovesReconnectCheckpointAsync()
        {
            await WriteCheckpointAsync("host");

            _store.Delete("host", _record.campaignID);

            Assert.IsNull(_store.ReadRecord("host"));
        }

        [Test]
        public async Task Delete_DifferentCampaign_PreservesCurrentCheckpointAsync()
        {
            await WriteCheckpointAsync("host");

            _store.Delete("host", Guid.NewGuid().ToString("N"));

            Assert.AreEqual(_record.campaignID, _store.ReadRecord("host").campaignID);
        }

        [Test]
        public void Delete_NoCheckpoint_DoesNotCreateStorage()
        {
            Assert.DoesNotThrow(() => _store.Delete("host", _record.campaignID));
            Assert.IsFalse(Directory.Exists(_directory));
        }

        [Test]
        public async Task Delete_OtherParticipant_PreservesItsCheckpointAsync()
        {
            await WriteCheckpointAsync("host");
            await WriteCheckpointAsync("guest");

            _store.Delete("host", _record.campaignID);

            Assert.IsNotNull(_store.ReadRecord("guest"));
        }

        [Test]
        public async Task WriteAsync_CompletedPublication_RestoresExactSimulationAndRandomPositionAsync()
        {
            _session.Game.Random.NextInt(int.MinValue, int.MaxValue);
            _session.Game.Random.NextDouble();
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            _record.snapshotHash = snapshot.Hash;
            await _store.WriteAsync("host", _record, snapshot);
            GameRoot state = _store.ReadState("host");
            using GameSession restored = new GameSession(
                state,
                TestGameData.Create(_session.Game.Config)
            );
            Assert.AreEqual(
                MultiplayerStateFingerprint.ComputeSimulation(_session),
                MultiplayerStateFingerprint.ComputeSimulation(restored)
            );
            Assert.AreEqual(_session.Game.Random.NextDouble(), restored.Game.Random.NextDouble());
        }

        [TestCase("host")]
        [TestCase("guest")]
        public async Task ReadState_CodeModsBeforeFirstSave_RestoresCampaignAsync(string account)
        {
            var game = new GameRoot
            {
                Summary = new GameSummary
                {
                    ModIDs = new[] { "xml", "scouts" },
                    ModVersions = new[] { "1.0.0", "1.0.0" },
                    ModCodeHashes = new[] { string.Empty, "scout-build" },
                },
            };
            game.Metadata.CampaignID = _record.campaignID;
            MultiplayerCampaignAdmission.InitializeCampaign(
                game,
                _session.Game.Metadata.MultiplayerCampaign,
                true
            );
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(game);
            _record.snapshotHash = snapshot.Hash;
            await _store.WriteAsync(account, _record, snapshot);

            GameRoot restored = _store.ReadState(account);

            CollectionAssert.AreEqual(game.Summary.ModCodeHashes, restored.Summary.ModCodeHashes);
        }

        [Test]
        public async Task ReadState_PreviouslyAdmittedCampaignWithChangedCode_RejectsMismatchAsync()
        {
            _session.Game.Summary.ModCodeHashes = new[] { "changed-build" };
            MultiplayerCampaignAdmission.InitializeCampaign(
                _session.Game,
                _session.Game.Metadata.MultiplayerCampaign,
                true
            );
            await WriteCheckpointAsync("host");

            Assert.Throws<InvalidDataException>(() => _store.ReadState("host"));
        }

        [Test]
        public async Task WriteAsync_NewStoreInstance_RetainsCampaignAndOriginalRoleAsync()
        {
            await WriteCheckpointAsync("guest");
            MultiplayerRecoveryStore restarted = new(_directory);
            MultiplayerRecoveryRecord record = restarted.ReadRecord("guest");
            Assert.AreEqual(_record.campaignID, record.campaignID);
            Assert.AreEqual(MultiplayerRole.Guest, record.GetRole("guest"));
            Assert.AreEqual(_record.campaignID, restarted.ReadState("guest").Metadata.CampaignID);
        }

        [TestCase("lobbyID", "obsolete-room")]
        [TestCase("simulationBuild", "previous-build")]
        [TestCase("gameplayContent", "previous-gameplay-data")]
        public async Task ReadRecord_ObsoleteMetadata_RestoresCampaignReservationAsync(
            string field,
            string value
        )
        {
            await WriteCheckpointAsync("guest");
            string path = Directory.GetFiles(_directory).Single();
            using BinaryReader reader = new(new MemoryStream(File.ReadAllBytes(path)));
            string signature = reader.ReadString();
            string header = reader.ReadString();
            byte[] payload = reader.ReadBytes(
                checked((int)(reader.BaseStream.Length - reader.BaseStream.Position))
            );
            header = header.Insert(header.LastIndexOf('}'), $",\"{field}\":\"{value}\"");
            using (BinaryWriter writer = new(File.Create(path), Encoding.UTF8))
            {
                writer.Write(signature);
                writer.Write(header);
                writer.Write(payload);
            }

            MultiplayerRecoveryRecord record = _store.ReadRecord("guest");
            Assert.That(record.campaignID, Is.EqualTo(_record.campaignID));
            Assert.That(record.GetRole("guest"), Is.EqualTo(MultiplayerRole.Guest));
            Assert.That(
                _store.ReadState("guest").Metadata.CampaignID,
                Is.EqualTo(_record.campaignID)
            );
        }

        [Test]
        public async Task WriteAsync_RecoveryMetadata_StoresIntegrityWithoutConnectionFingerprintsAsync()
        {
            await WriteCheckpointAsync("guest");
            using BinaryReader reader = new BinaryReader(
                File.OpenRead(Directory.GetFiles(_directory).Single())
            );
            reader.ReadString();
            string header = reader.ReadString();

            Assert.That(header, Does.Not.Contain("\"simulationBuild\""));
            Assert.That(header, Does.Not.Contain("\"gameplayContent\""));
            Assert.That(header, Does.Contain("\"snapshotHash\":\"" + _record.snapshotHash + "\""));
        }

        [Test]
        public async Task ReadRecord_DifferentAccount_DoesNotExposeAnotherPlayersRecoveryAsync()
        {
            await WriteCheckpointAsync("host");
            Assert.IsNull(_store.ReadRecord("other"));
        }

        [Test]
        public async Task ReadState_CorruptPayload_RejectsBeforeRestoringWorldAsync()
        {
            await WriteCheckpointAsync("host");
            string path = Directory.GetFiles(_directory).Single();
            byte[] bytes = File.ReadAllBytes(path);
            bytes[^1] ^= 127;
            File.WriteAllBytes(path, bytes);
            Assert.Catch<IOException>(() => _store.ReadState("host"));
        }

        [Test]
        public async Task ReadState_RemovedFactionMember_RestoresEarlierSaveAsync()
        {
            XmlDocument document = new XmlDocument();
            using MemoryStream source = new MemoryStream(
                MultiplayerSnapshotCodec.Serialize(typeof(GameRoot), _session.Game)
            );
            document.Load(source);
            XmlNode faction = document.SelectSingleNode("//Faction");
            Assert.IsNotNull(faction, "The fixture must serialize a faction.");
            XmlElement removed = document.CreateElement("MaintenanceShortfallNotified");
            removed.InnerText = "true";
            faction.AppendChild(removed);
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.CapturePayload(
                Encoding.UTF8.GetBytes(document.OuterXml)
            );
            _record.snapshotHash = snapshot.Hash;
            await _store.WriteAsync("host", _record, snapshot);

            GameRoot restored = _store.ReadState("host");

            Assert.AreEqual(_record.campaignID, restored.Metadata.CampaignID);
            Assert.AreEqual(
                MultiplayerSnapshotCodec.ComputeStateFingerprint(_session.Game),
                MultiplayerSnapshotCodec.ComputeStateFingerprint(restored)
            );
        }

        [Test]
        public async Task ReadState_TruncatedPublication_RejectsCheckpointAsync()
        {
            await WriteCheckpointAsync("host");
            using (FileStream stream = File.OpenWrite(Directory.GetFiles(_directory).Single()))
                stream.SetLength(stream.Length - 1);
            Assert.Throws<InvalidDataException>(() => _store.ReadState("host"));
        }

        [Test]
        public async Task WriteAsync_InvalidReplacement_PreservesPreviouslyPublishedCheckpointAsync()
        {
            await WriteCheckpointAsync("host");
            string previousHash = _store.ReadRecord("host").snapshotHash;
            Assert.Throws<InvalidDataException>(() =>
                _store.WriteAsync(
                    "host",
                    _record,
                    new MultiplayerSnapshot(new byte[] { 1 }, "wrong")
                )
            );
            Assert.AreEqual(previousHash, _store.ReadRecord("host").snapshotHash);
            Assert.DoesNotThrow(() => _store.ReadState("host"));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(int.MaxValue)]
        public async Task ReadState_InvalidDeclaredPayloadLength_RejectsCheckpointAsync(
            int declaredLength
        )
        {
            await WriteCheckpointAsync("host");
            string path = Directory.GetFiles(_directory).Single();
            long lengthOffset;
            using (BinaryReader reader = new(File.OpenRead(path), Encoding.UTF8))
            {
                reader.ReadString();
                reader.ReadString();
                lengthOffset = reader.BaseStream.Position;
            }
            using (BinaryWriter writer = new(File.OpenWrite(path), Encoding.UTF8))
            {
                writer.BaseStream.Position = lengthOffset;
                writer.Write(declaredLength);
            }

            Assert.Throws<InvalidDataException>(() => _store.ReadState("host"));
        }

        [Test]
        public async Task ReadState_TrailingBytes_RejectsCheckpointAsync()
        {
            await WriteCheckpointAsync("host");
            using (
                FileStream stream = File.Open(
                    Directory.GetFiles(_directory).Single(),
                    FileMode.Append
                )
            )
                stream.WriteByte(0);

            Assert.Throws<InvalidDataException>(() => _store.ReadState("host"));
        }

        [TestCase("version")]
        [TestCase("campaignID")]
        [TestCase("hostUserID")]
        [TestCase("guestUserID")]
        [TestCase("hostFactionID")]
        [TestCase("guestFactionID")]
        [TestCase("snapshotHash")]
        public async Task ReadState_InvalidHeader_RejectsCheckpointAsync(string field)
        {
            await WriteCheckpointAsync("host");
            string path = Directory.GetFiles(_directory).Single();
            string signature;
            MultiplayerRecoveryRecord changed;
            byte[] body;
            using (BinaryReader reader = new(File.OpenRead(path), Encoding.UTF8))
            {
                signature = reader.ReadString();
                changed = JsonUtility.FromJson<MultiplayerRecoveryRecord>(reader.ReadString());
                body = reader.ReadBytes(
                    (int)(reader.BaseStream.Length - reader.BaseStream.Position)
                );
            }
            switch (field)
            {
                case "version":
                    changed.version = 1;
                    break;
                case "campaignID":
                    changed.campaignID = "00000000000000000000000000000001";
                    break;
                case "hostUserID":
                    changed.hostUserID = "other-host";
                    break;
                case "guestUserID":
                    changed.guestUserID = "other-guest";
                    break;
                case "hostFactionID":
                    changed.hostFactionID = "other-host-faction";
                    break;
                case "guestFactionID":
                    changed.guestFactionID = "other-guest-faction";
                    break;
                case "snapshotHash":
                    changed.snapshotHash = new string('0', 64);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(field));
            }
            using (BinaryWriter writer = new(File.Create(path), Encoding.UTF8))
            {
                writer.Write(signature);
                writer.Write(JsonUtility.ToJson(changed));
                writer.Write(body);
            }

            Assert.Throws<InvalidDataException>(() => _store.ReadState("host"));
        }

        [Test]
        public async Task WriteAsync_ConcurrentAccountsAndManualSaves_PreservesEveryOwnedFileAsync()
        {
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            _record.snapshotHash = snapshot.Hash;
            SaveGameManager manual = new(_directory);

            await Task.WhenAll(
                _store.WriteAsync("host", _record, snapshot),
                _store.WriteAsync("guest", _record, snapshot),
                manual.SaveGameDataAsync(_session.Game, "manual-one", "Manual one"),
                manual.SaveGameDataAsync(_session.Game, "manual-two", "Manual two")
            );

            Assert.AreEqual(snapshot.Hash, _store.ReadRecord("host").snapshotHash);
            Assert.AreEqual(snapshot.Hash, _store.ReadRecord("guest").snapshotHash);
            Assert.AreEqual(_record.campaignID, _store.ReadState("host").Metadata.CampaignID);
            Assert.AreEqual(_record.campaignID, _store.ReadState("guest").Metadata.CampaignID);
            Assert.AreEqual(
                "Manual one",
                manual.LoadGameData("manual-one").Metadata.SaveDisplayName
            );
            Assert.AreEqual(
                "Manual two",
                manual.LoadGameData("manual-two").Metadata.SaveDisplayName
            );
            Assert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        [Test]
        public async Task WriteAsync_RecoveryPublication_LeavesManualSavesUntouchedAsync()
        {
            Directory.CreateDirectory(_directory);
            string manualPath = Path.Combine(_directory, "save_slot_1.sav");
            File.WriteAllText(manualPath, "manual checkpoint");
            await WriteCheckpointAsync("host");
            Assert.AreEqual("manual checkpoint", File.ReadAllText(manualPath));
            Assert.AreEqual(1, Directory.GetFiles(_directory, "*.sav").Length);
            Assert.IsEmpty(Directory.GetFiles(_directory, "*.tmp"));
        }

        /// <summary>
        /// Captures and publishes the fixture's current complete runtime boundary.
        /// </summary>
        /// <param name="userID">The participant owning the local recovery copy.</param>
        /// <returns>The durable publication.</returns>
        private Task WriteCheckpointAsync(string userID)
        {
            MultiplayerSnapshot snapshot = MultiplayerSnapshotCodec.Capture(_session);
            _record.snapshotHash = snapshot.Hash;
            return _store.WriteAsync(userID, _record, snapshot);
        }
    }
}
