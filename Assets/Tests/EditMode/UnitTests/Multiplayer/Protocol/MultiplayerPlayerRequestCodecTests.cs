using System.IO;
using System.Text;
using NUnit.Framework;
using Rebellion.Content;
using Rebellion.Game.Galaxy;
using Rebellion.Game.PlayerRequests;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Multiplayer;

namespace Rebellion.Tests.Multiplayer
{
    public sealed class MultiplayerPlayerRequestCodecTests
    {
        [Test]
        public void Deserialize_RetargetManufacturing_PreservesAllLanesInOneRequest()
        {
            RetargetManufacturingRequest action = new()
            {
                ProducerPlanetID = "producer",
                DestinationID = "target",
                ManufacturingType = ManufacturingType.Ship,
                AdditionalTypes = new[] { ManufacturingType.Troop, ManufacturingType.Building },
            };
            var restored = (RetargetManufacturingRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    action.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(action)
                );
            Assert.AreEqual(action.ProducerPlanetID, restored.ProducerPlanetID);
            Assert.AreEqual(action.DestinationID, restored.DestinationID);
            Assert.AreEqual(action.ManufacturingType, restored.ManufacturingType);
            CollectionAssert.AreEqual(action.AdditionalTypes, restored.AdditionalTypes);
        }

        [Test]
        public void Deserialize_Move_PreservesOrderedSelectionAndDestination()
        {
            MoveRequest action = new()
            {
                ItemIDs = new[] { "ship-b", "ship-a" },
                DestinationID = "destination",
            };

            MoveRequest restored = (MoveRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    action.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(action)
                );

            Assert.That(restored.ItemIDs, Is.EqualTo(action.ItemIDs));
            Assert.That(restored.DestinationID, Is.EqualTo(action.DestinationID));
        }

        [TestCase("\u00c9toile <ship> & \"name\"")]
        [TestCase(" \t\r\n ")]
        public void Deserialize_Rename_PreservesLiteralUnicodeText(string text)
        {
            RenameRequest action = new() { EntityID = "ship", Name = text };

            RenameRequest restored = (RenameRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    action.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(action)
                );

            Assert.That(restored.Name, Is.EqualTo(action.Name));
        }

        [Test]
        public void Deserialize_Mission_PreservesObservedTargetInsteadOfResolvingHiddenState()
        {
            StartMissionRequest action = new()
            {
                MissionTypeID = "mission",
                ObservedLocation = new Planet { InstanceID = "location" },
                ObservedTarget = new Officer { InstanceID = "target", DisplayName = "Observed" },
                MainParticipantIDs = new[] { "agent" },
                DecoyParticipantIDs = new[] { "decoy" },
                IsRepeating = true,
            };

            StartMissionRequest restored = (StartMissionRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    action.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(action)
                );

            Assert.That(restored.ObservedTarget, Is.TypeOf<Officer>());
            Assert.That(restored.ObservedTarget.DisplayName, Is.EqualTo("Observed"));
            Assert.That(restored.ObservedLocation.InstanceID, Is.EqualTo("location"));
            Assert.That(restored.MainParticipantIDs, Is.EqualTo(action.MainParticipantIDs));
            Assert.That(restored.DecoyParticipantIDs, Is.EqualTo(action.DecoyParticipantIDs));
            Assert.That(restored.IsRepeating, Is.True);
        }

        [Test]
        public void Deserialize_TacticalBegin_PreservesHostEncounterIdentityAndSeeds()
        {
            BeginTacticalCombatRequest request = new()
            {
                PlanetID = "battle-planet",
                Tick = 17,
                BattleID = "0123456789abcdef0123456789abcdef",
                Seed = uint.MaxValue,
                ScenerySeed = 12345,
            };

            BeginTacticalCombatRequest restored = (BeginTacticalCombatRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    request.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(request)
                );

            Assert.AreEqual(request.PlanetID, restored.PlanetID);
            Assert.AreEqual(request.Tick, restored.Tick);
            Assert.AreEqual(request.BattleID, restored.BattleID);
            Assert.AreEqual(request.Seed, restored.Seed);
            Assert.AreEqual(request.ScenerySeed, restored.ScenerySeed);
        }

        [Test]
        public void Deserialize_LegacyTacticalCompletion_PreservesWireFormat()
        {
            const string xml =
                @"<?xml version=""1.0"" encoding=""utf-8""?>"
                + "<CompleteTacticalCombatRequest><PlanetID>planet</PlanetID><Tick>17</Tick><BattleID>battle</BattleID>"
                + "<Result><Winner>Defender</Winner><AttackerOutcome>Unknown</AttackerOutcome>"
                + "<DefenderOutcome>Unknown</DefenderOutcome><ShipDamage /><FighterLosses />"
                + "<FighterRecovery /><WithdrawnUnitInstanceIDs />"
                + "<IterationsCompleted>5</IterationsCompleted><Tick>0</Tick></Result>"
                + "</CompleteTacticalCombatRequest>";
            byte[] payload = Encoding.UTF8.GetBytes("\uFEFF" + xml);
            var request = (CompleteTacticalCombatRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    PlayerRequestKind.CompleteTacticalCombat,
                    payload
                );
            Assert.AreEqual(
                SpaceCombatCompletedResult.BattleOutcome.Defender,
                request.Result.Winner
            );
            Assert.AreEqual(5, request.Result.IterationsCompleted);
            CollectionAssert.AreEqual(payload, MultiplayerPlayerRequestCodec.Serialize(request));
        }

        [Test]
        public void Deserialize_TacticalCompletion_PreservesTypedLossesAndSideOutcomes()
        {
            CompleteTacticalCombatRequest request = new()
            {
                PlanetID = "battle-planet",
                Tick = 17,
                BattleID = "0123456789abcdef0123456789abcdef",
                Result = new SpaceCombatCompletedResult
                {
                    Winner = SpaceCombatCompletedResult.BattleOutcome.Attacker,
                    AttackerOutcome = SpaceCombatCompletedResult.SideOutcome.Active,
                    DefenderOutcome = SpaceCombatCompletedResult.SideOutcome.Withdrawn,
                    ShipDamage = new()
                    {
                        new()
                        {
                            ShipInstanceID = "ship",
                            HullAfter = 37,
                            ComponentDamage = new[]
                            {
                                new ComponentDamageResult
                                {
                                    ComponentID = "engine",
                                    CurrentHealth = 50,
                                },
                            },
                        },
                    },
                    FighterLosses = new()
                    {
                        new() { FighterInstanceID = "fighter", SquadsAfter = 5 },
                    },
                    FighterRecovery = new()
                    {
                        new()
                        {
                            FighterInstanceID = "fighter",
                            CarrierInstanceID = "ship",
                            DepartedIndependently = true,
                        },
                    },
                    WithdrawnUnitInstanceIDs = new() { "ship", "fighter" },
                },
            };

            CompleteTacticalCombatRequest restored = (CompleteTacticalCombatRequest)
                MultiplayerPlayerRequestCodec.Deserialize(
                    request.Kind,
                    MultiplayerPlayerRequestCodec.Serialize(request)
                );

            Assert.AreEqual(request.BattleID, restored.BattleID);
            Assert.AreEqual(37, restored.Result.ShipDamage[0].HullAfter);
            Assert.AreEqual(50, restored.Result.ShipDamage[0].ComponentDamage[0].CurrentHealth);
            CollectionAssert.AreEqual(
                new[] { "ship", "fighter" },
                restored.Result.WithdrawnUnitInstanceIDs
            );
            Assert.AreEqual(5, restored.Result.FighterLosses[0].SquadsAfter);
            Assert.AreEqual("ship", restored.Result.FighterRecovery[0].CarrierInstanceID);
            Assert.IsTrue(restored.Result.FighterRecovery[0].DepartedIndependently);
            Assert.AreEqual(request.Result.Winner, restored.Result.Winner);
            Assert.AreEqual(request.Result.AttackerOutcome, restored.Result.AttackerOutcome);
            Assert.AreEqual(request.Result.DefenderOutcome, restored.Result.DefenderOutcome);
        }

        [Test]
        public void Deserialize_UnknownKind_RejectsRequest()
        {
            Assert.Throws<InvalidDataException>(() =>
                MultiplayerPlayerRequestCodec.Deserialize(
                    (PlayerRequestKind)9999,
                    Encoding.UTF8.GetBytes("<UnknownRequest />")
                )
            );
        }

        [TestCase(
            "<RenameRequest><EntityID>ship</EntityID><actorFactionID>opponent</actorFactionID></RenameRequest>"
        )]
        [TestCase("<FileInfo />")]
        [TestCase("<RenameRequest /><RenameRequest />")]
        [TestCase("<MoveRequest />")]
        public void Deserialize_ParametersOutsideSchema_RejectsRequest(string xml)
        {
            Assert.That(
                () =>
                    MultiplayerPlayerRequestCodec.Deserialize(
                        PlayerRequestKind.Rename,
                        Encoding.UTF8.GetBytes(xml)
                    ),
                Throws.Exception
            );
        }
    }
}
