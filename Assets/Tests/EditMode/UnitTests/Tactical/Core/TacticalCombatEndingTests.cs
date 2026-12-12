using NUnit.Framework;
using Rebellion.Tactical;

namespace Rebellion.Tests.Tactical
{
    [TestFixture]
    public sealed class TacticalCombatEndingTests
    {
        [Test]
        public void RestoreRemainingMilliseconds_SavedEnding_ResumesWithoutRecapturingForces()
        {
            TacticalCombatEnding first = new();
            Assert.IsTrue(first.TryBegin(Force(1), Force(0), false, false));
            Assert.IsFalse(first.AdvanceTerminalTick());

            TacticalCombatEnding restored = new();
            restored.RestoreRemainingMilliseconds(first.CaptureRemainingMilliseconds().Value);

            Assert.IsFalse(restored.TryBegin(Force(0), Force(1), false, false));
            Assert.IsFalse(restored.AdvanceTerminalTick());
            Assert.IsFalse(restored.AdvanceTerminalTick());
            Assert.IsTrue(restored.AdvanceTerminalTick());
        }

        [Test]
        public void TryBegin_BothFactionsActive_LeavesEndingPending()
        {
            TacticalCombatEnding ending = new();
            Assert.IsFalse(ending.TryBegin(Force(1), Force(1), false, false));
            Assert.AreEqual(0, ending.RemainingMilliseconds);
        }

        [Test]
        public void TryBegin_OperationalStationAndAllianceActive_KeepsBattleActive()
        {
            TacticalCombatEnding ending = new();
            Assert.IsFalse(ending.TryBegin(Force(1), Force(0), true, false));
            Assert.AreEqual(0, ending.RemainingMilliseconds);
        }

        [Test]
        public void TryBegin_AllianceInactive_EndsEvenWithOperationalStation()
        {
            TacticalCombatEnding ending = new();
            Assert.IsTrue(ending.TryBegin(Force(0), Force(1), true, false));
            Assert.AreEqual("FleetDestroyed", ending.GetTerminalVoice(0));
        }

        [TestCase(0, "EnemyFleetDestroyed")]
        [TestCase(1, "FleetDestroyed")]
        public void TryBegin_EmpireDestroyed_SelectsPlayerFactionTerminalCue(
            int faction,
            string message
        )
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(1), Force(0), false, false);
            Assert.AreEqual(message, ending.GetTerminalVoice(faction));
        }

        [TestCase(0, "FleetDestroyed")]
        [TestCase(1, "EnemyFleetDestroyed")]
        public void TryBegin_AllianceDestroyed_SelectsPlayerFactionTerminalCue(
            int faction,
            string message
        )
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0), Force(1), false, false);
            Assert.AreEqual(message, ending.GetTerminalVoice(faction));
        }

        [TestCase(0, "WithdrawalComplete")]
        [TestCase(1, "EnemyFleetWithdrawing")]
        public void TryBegin_AllianceDeparted_PrioritizesWithdrawalCue(int faction, string message)
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0, 3, departed: true), Force(1), false, false);
            Assert.AreEqual(message, ending.GetTerminalVoice(faction));
        }

        [TestCase(0, "EnemyFleetWithdrawing")]
        [TestCase(1, "WithdrawalComplete")]
        public void TryBegin_EmpireShipDepartedWithoutStation_PrioritizesWithdrawalCue(
            int faction,
            string message
        )
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(1), Force(0, 4, departed: true), false, false);
            Assert.AreEqual(message, ending.GetTerminalVoice(faction));
        }

        [Test]
        public void TryBegin_StationDeparted_QueuesEmpireWithdrawalCues()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(1), Force(0, 5), false, true);
            Assert.AreEqual("EnemyFleetWithdrawing", ending.GetTerminalVoice(0));
            Assert.AreEqual("WithdrawalComplete", ending.GetTerminalVoice(1));
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(3, true)]
        [TestCase(4, true)]
        [TestCase(5, true)]
        [TestCase(6, false)]
        public void TryBegin_WithdrawalLifecycle_UsesOnlyAdmittedDepartureStates(
            int state,
            bool expected
        )
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0, state, departed: true), Force(1), false, false);
            Assert.AreEqual(
                expected ? "WithdrawalComplete" : "FleetDestroyed",
                ending.GetTerminalVoice(0)
            );
        }

        [Test]
        public void TryBegin_DepartedMemberWithStillActiveRoster_DoesNotMarkFactionWithdrawn()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0, 3, stillActive: true, departed: true), Force(1), false, false);
            Assert.AreEqual("FleetDestroyed", ending.GetTerminalVoice(0));
        }

        [Test]
        public void TryBegin_WithdrawRequestedWithoutDeparture_DoesNotMarkFactionWithdrawn()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0, 3), Force(1), false, false);
            Assert.AreEqual("FleetDestroyed", ending.GetTerminalVoice(0));
        }

        [Test]
        public void TryBegin_MutualDestruction_OmitsBothTerminalCues()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(0), Force(0), false, false);
            Assert.IsNull(ending.GetTerminalVoice(0));
            Assert.IsNull(ending.GetTerminalVoice(1));
        }

        [Test]
        public void TryBegin_RepeatedAssessment_PreservesTheFirstAssessment()
        {
            TacticalCombatEnding ending = new();
            Assert.IsTrue(ending.TryBegin(Force(1), Force(0), false, false));
            Assert.IsFalse(ending.TryBegin(Force(0), Force(1), false, false));
            Assert.AreEqual("EnemyFleetDestroyed", ending.GetTerminalVoice(0));
            Assert.AreEqual("FleetDestroyed", ending.GetTerminalVoice(1));
        }

        [Test]
        public void AdvanceTerminalTick_BeforeAssessment_DoesNotComplete()
        {
            TacticalCombatEnding ending = new();
            Assert.IsFalse(ending.AdvanceTerminalTick());
        }

        [Test]
        public void AdvanceTerminalTick_FourAdmittedTickBoundaries_CompletesOnFourth()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(1), Force(0), false, false);
            Assert.AreEqual(4000, ending.RemainingMilliseconds);
            for (int tick = 0; tick < 3; tick++)
                Assert.IsFalse(ending.AdvanceTerminalTick());
            Assert.AreEqual(1000, ending.RemainingMilliseconds);
            Assert.IsTrue(ending.AdvanceTerminalTick());
            Assert.AreEqual(0, ending.RemainingMilliseconds);
        }

        [Test]
        public void FinishWithoutAssessment_AdmittedCommand_CompletesWithoutDelay()
        {
            TacticalCombatEnding ending = new();
            ending.FinishWithoutAssessment();
            Assert.IsTrue(ending.IsComplete);
            Assert.IsTrue(ending.ImmediateResultRequested);
            Assert.AreEqual(0, ending.RemainingMilliseconds);
        }

        [Test]
        public void FinishWithoutAssessment_AfterCapturedResult_PreservesTerminalCue()
        {
            TacticalCombatEnding ending = new();
            ending.TryBegin(Force(1), Force(0), false, false);
            ending.FinishWithoutAssessment();
            Assert.AreEqual("EnemyFleetDestroyed", ending.GetTerminalVoice(0));
            Assert.IsTrue(ending.ImmediateResultRequested);
        }

        /// <summary>
        /// Captures explicit active-root and roster facts for one faction.
        /// </summary>
        /// <param name="count">The active-root count.</param>
        /// <param name="state">The withdrawal lifecycle state.</param>
        /// <param name="stillActive">Whether a qualifying roster member remains active.</param>
        /// <param name="departed">Whether a roster member completed departure.</param>
        /// <returns>The force assessment.</returns>
        private static TacticalCombatForceAssessment Force(
            int count,
            int state = 0,
            bool stillActive = false,
            bool departed = false
        ) => new(count, state, stillActive, departed);
    }
}
