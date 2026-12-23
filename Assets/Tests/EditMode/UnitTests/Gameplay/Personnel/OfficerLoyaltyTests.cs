using System;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class OfficerLoyaltyTests
    {
        private const string _ownerId = "owner";

        private GameRoot _game;
        private Planet _planet;

        /// <summary>
        /// Sets up.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _game = TestGame.Create(TestConfig.Create());
            _game.GetFactions().Add(new Faction { InstanceID = _ownerId });
            PlanetSector sector = new PlanetSector { InstanceID = "sector" };
            _game.AttachNode(sector, _game.Galaxy);
            _planet = new Planet
            {
                InstanceID = "planet",
                OwnerInstanceID = _ownerId,
                IsColonized = true,
            };
            _game.AttachNode(_planet, sector);
        }

        [Test]
        public void ApplyShift_RegisteredOfficers_UsesFactionRelativeSign()
        {
            Faction favoredFaction = _game.GetFactions().Single();
            Faction opposingFaction = new Faction { InstanceID = "opposing" };
            _game.GetFactions().Add(opposingFaction);
            Officer favoredOfficer = EntityFactory.CreateOfficer(
                "favored",
                favoredFaction.InstanceID,
                canBetray: true,
                loyalty: 50
            );
            Officer opposingOfficer = EntityFactory.CreateOfficer(
                "opposing",
                opposingFaction.InstanceID,
                canBetray: true,
                loyalty: 50
            );
            Planet opposingPlanet = new Planet
            {
                InstanceID = "opposing-planet",
                OwnerInstanceID = opposingFaction.InstanceID,
                IsColonized = true,
            };
            _game.AttachNode(opposingPlanet, _planet.GetParent());
            _game.AttachNode(favoredOfficer, _planet);
            _game.AttachNode(opposingOfficer, opposingPlanet);

            OfficerLoyalty.ApplyShift(_game, favoredFaction, 7);

            Assert.AreEqual(57, favoredOfficer.Loyalty);
            Assert.AreEqual(43, opposingOfficer.Loyalty);
        }

        [TestCase(false, false, "first", 65)]
        [TestCase(false, false, "second", 65)]
        [TestCase(true, false, "first", 85)]
        [TestCase(true, false, "second", 65)]
        [TestCase(false, true, "first", 65)]
        [TestCase(false, true, "second", 85)]
        [TestCase(true, true, "first", 65)]
        [TestCase(true, true, "second", 65)]
        public void ApplyShift_RecruitmentFactionFlags_ChoosesRelativeDirection(
            bool first,
            bool second,
            string favored,
            int expected
        )
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, null);
            if (first)
                officer.RecruitingFactionInstanceIDs.Add("first");
            if (second)
                officer.RecruitingFactionInstanceIDs.Add("second");

            ApplyLoyaltyShift(10, favored, favored == "first" ? "second" : "first");

            Assert.AreEqual(expected, officer.Loyalty);
        }

        [Test]
        public void ApplyShift_ChangedCurrentOwner_KeepsRecruitmentFactionDirection()
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, "first");
            officer.OwnerInstanceID = "second";

            ApplyLoyaltyShift(10, "first", "second");

            Assert.AreEqual(85, officer.Loyalty);
        }

        [Test]
        public void ApplyShift_ChangedRecruitmentFlags_UsesTheSameFlagsAsRecruitment()
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, "first");
            officer.RecruitingFactionInstanceIDs.Clear();
            officer.RecruitingFactionInstanceIDs.Add("second");

            ApplyLoyaltyShift(10, "first", "second");

            Assert.AreEqual(65, officer.Loyalty);
        }

        [Test]
        public void ApplyShift_ProtectedOfficer_DoesNotChangeLoyalty()
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, null, false);

            ApplyLoyaltyShift(int.MaxValue, "first", "second");

            Assert.AreEqual(75, officer.Loyalty);
        }

        [Test]
        public void ApplyShift_ZeroChange_DoesNotChangeLoyalty()
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, null);

            ApplyLoyaltyShift(0, "first", "second");

            Assert.AreEqual(75, officer.Loyalty);
        }

        [TestCase("first", "")]
        [TestCase("", "second")]
        [TestCase("first", "first")]
        public void ApplyShift_InvalidCombatantPair_DoesNotChangeLoyalty(
            string favored,
            string opposing
        )
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, "first");

            ApplyLoyaltyShift(10, favored, opposing);

            Assert.AreEqual(75, officer.Loyalty);
        }

        [TestCase(75, 10, 85)]
        [TestCase(75, -10, 65)]
        [TestCase(75, 1000, 100)]
        [TestCase(75, -1000, 0)]
        [TestCase(0, -1, 0)]
        [TestCase(100, 1, 100)]
        [TestCase(75, int.MaxValue, 0)]
        [TestCase(75, int.MinValue, 0)]
        public void ApplyShift_SignedAdjustment_WrapsBeforeClamping(
            int initial,
            int adjustment,
            int expected
        )
        {
            Officer officer = CreateBattleLoyaltyOfficer(initial, "first");

            ApplyLoyaltyShift(adjustment, "first", "second");

            Assert.AreEqual(expected, officer.Loyalty);
        }

        [Test]
        public void ApplyShift_OpposingMinimumChange_RetainsLow32Negation()
        {
            Officer officer = CreateBattleLoyaltyOfficer(75, "second");

            ApplyLoyaltyShift(int.MinValue, "first", "second");

            Assert.AreEqual(0, officer.Loyalty);
        }

        [TestCase(32768, 1, 0)]
        [TestCase(65535, 2, 1)]
        [TestCase(65536, 1, 1)]
        [TestCase(-32769, -1, 100)]
        public void ApplyShift_SerializedBase_ReadsSigned16BitsBeforeAddition(
            int initial,
            int adjustment,
            int expected
        )
        {
            Officer officer = CreateBattleLoyaltyOfficer(initial, "first");

            ApplyLoyaltyShift(adjustment, "first", "second");

            Assert.AreEqual(expected, officer.Loyalty);
        }

        [TestCase(40, 80, 80, 1)]
        [TestCase(80, 40, 80, 0)]
        [TestCase(81, 0, 80, -1)]
        [TestCase(0, 81, 80, 2)]
        [TestCase(0, -15, 10, -2)]
        [TestCase(-101, 99, 10, 29)]
        [TestCase(40, 80, -80, -1)]
        [TestCase(0, int.MinValue + 1, -1, -2)]
        [TestCase(int.MinValue, int.MinValue, int.MinValue, 1)]
        public void CalculateBattleLossLoyalty_FractionalLossWeights_TruncatesEachDivisionTowardZero(
            int favoredLoss,
            int opposingLoss,
            int divisor,
            int expected
        )
        {
            Assert.AreEqual(
                expected,
                OfficerLoyalty.CalculateBattleLossLoyalty(favoredLoss, opposingLoss, divisor)
            );
        }

        [TestCase(int.MinValue, 0, int.MinValue)]
        [TestCase(0, int.MaxValue, -2)]
        [TestCase(int.MinValue, int.MaxValue, int.MaxValue - 1)]
        [TestCase(int.MaxValue, int.MinValue, int.MinValue + 1)]
        public void CalculateBattleLossLoyalty_OverflowingLossWeights_WrapsDifferenceAndFinalSum(
            int favoredLoss,
            int opposingLoss,
            int expected
        )
        {
            Assert.AreEqual(
                expected,
                OfficerLoyalty.CalculateBattleLossLoyalty(favoredLoss, opposingLoss, 1)
            );
        }

        [Test]
        public void CalculateBattleLossLoyalty_ZeroDivisor_PropagatesDivisionFault()
        {
            Assert.Throws<DivideByZeroException>(() =>
                OfficerLoyalty.CalculateBattleLossLoyalty(0, 0, 0)
            );
        }

        [TestCase(int.MinValue, 0)]
        [TestCase(0, int.MinValue)]
        [TestCase(int.MinValue, int.MinValue)]
        public void CalculateBattleLossLoyalty_UnrepresentableQuotient_PropagatesDivisionFault(
            int favoredLoss,
            int opposingLoss
        )
        {
            Assert.Throws<OverflowException>(() =>
                OfficerLoyalty.CalculateBattleLossLoyalty(favoredLoss, opposingLoss, -1)
            );
        }

        /// <summary>
        /// Creates an officer with one retained recruitment-faction flag and a saved base loyalty.
        /// </summary>
        /// <param name="loyalty">The saved base loyalty.</param>
        /// <param name="faction">The flagged faction, or null for neither combatant.</param>
        /// <param name="canBetray">Whether loyalty changes are allowed.</param>
        /// <returns>The officer.</returns>
        private Officer CreateBattleLoyaltyOfficer(
            int loyalty,
            string faction,
            bool canBetray = true
        )
        {
            Officer officer = SerializationHelper.Deserialize<Officer>(
                new XElement(
                    "Officer",
                    new XElement("CanBetray", canBetray),
                    new XElement("Loyalty", loyalty)
                ).ToString()
            );
            if (faction != null)
                officer.RecruitingFactionInstanceIDs.Add(faction);
            officer.InstanceID = "battle-officer";
            officer.OwnerInstanceID = _ownerId;
            _game.AttachNode(officer, _planet);
            return officer;
        }

        /// <summary>
        /// Applies battle aftermath through the normal personnel command.
        /// </summary>
        /// <param name="adjustment">The shift relative to the favored faction.</param>
        /// <param name="favored">The favored faction's ID.</param>
        /// <param name="opposing">The opposing faction's ID.</param>
        private void ApplyLoyaltyShift(int adjustment, string favored, string opposing) =>
            OfficerLoyalty.ApplyShift(
                _game,
                new Faction { InstanceID = favored },
                adjustment,
                new Faction { InstanceID = opposing }
            );
    }
}
