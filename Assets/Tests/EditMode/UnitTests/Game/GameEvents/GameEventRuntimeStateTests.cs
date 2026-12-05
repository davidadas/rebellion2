using System.Collections.Generic;
using NUnit.Framework;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Scripting;

namespace Rebellion.Tests.Game.GameEvents
{
    [TestFixture]
    public sealed class GameEventRuntimeStateTests
    {
        [Test]
        public void GetState_NewEvent_ReturnsIncompleteState()
        {
            GameEventRuntimeState state = new GameEventRuntimeState();

            GameEventState result = state.GetState("EVENT1");

            Assert.IsFalse(result.IsComplete);
        }

        [Test]
        public void GetState_SameEvent_ReturnsCanonicalState()
        {
            GameEventRuntimeState state = new GameEventRuntimeState();

            GameEventState first = state.GetState("EVENT1");
            GameEventState second = state.GetState("EVENT1");

            Assert.AreSame(first, second);
        }

        [Test]
        public void GetState_SerializedScopedCompletion_PreservesTargetHistory()
        {
            GameEventRuntimeState runtime = new GameEventRuntimeState();
            GameEventState state = runtime.GetState("event");
            state.ActivationCount = 3;
            state.LastActivationTick = 30;
            state.ScopedStates.Add(
                "target",
                new GameEventState
                {
                    IsInitialized = true,
                    IsComplete = true,
                    ActivationCount = 2,
                    LastActivationTick = 20,
                }
            );

            GameEventRuntimeState restored = SerializationHelper.Deserialize<GameEventRuntimeState>(
                SerializationHelper.Serialize(runtime)
            );

            Assert.AreEqual(3, restored.GetState("event").ActivationCount);
            Assert.IsTrue(restored.GetState("event").ScopedStates["target"].IsComplete);
            Assert.AreEqual(2, restored.GetState("event").ScopedStates["target"].ActivationCount);
        }

        [Test]
        public void IsOfficerReserved_SavedReservation_PersistsUntilRelease()
        {
            GameEventRuntimeState runtime = new GameEventRuntimeState();
            runtime.ReserveOfficers(
                "escort",
                new EventOfficerReservation
                {
                    OfficerInstanceIDs = new List<string> { "escort-officer" },
                    Until = new List<GameConditional>
                    {
                        new HasEventActivatedConditional { EventInstanceID = "arrived" },
                    },
                }
            );
            GameEventRuntimeState restored = SerializationHelper.Deserialize<GameEventRuntimeState>(
                SerializationHelper.Serialize(runtime)
            );

            Assert.IsTrue(restored.IsOfficerReserved("escort-officer"));
            Assert.IsTrue(
                restored.OfficerReservations["escort"].Until[0]
                    is HasEventActivatedConditional { EventInstanceID: "arrived" }
            );
            restored.ReleaseOfficerReservation("escort");
            Assert.IsFalse(restored.IsOfficerReserved("escort-officer"));
        }

        [Test]
        public void GetVariable_MissingKey_ReturnsZero()
        {
            GameEventRuntimeState state = new GameEventRuntimeState();

            int value = state.GetVariable("unset");

            Assert.AreEqual(0, value);
        }
    }
}
