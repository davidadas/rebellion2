using System;
using NUnit.Framework;
using Rebellion.Game;
using Rebellion.Gameplay;

namespace Rebellion.Tests.Gameplay
{
    [TestFixture]
    public class SpaceCombatSupportTests
    {
        private static readonly GameConfig.SpaceCombatSupportConfig _settings = Settings(
            100,
            80,
            50,
            1000,
            threshold: 83,
            divisor: 2
        );

        [TestCase(200, 100, 1, 16u, 2)]
        [TestCase(200, 100, 2, 14u, 1)]
        [TestCase(100, 200, 1, 25u, 2)]
        [TestCase(100, 200, 2, 3u, 1)]
        public void TryCalculate_UnequalTotals_UsesEachSidesLeadingGapScale(
            int firstTotal,
            int secondTotal,
            int survivingSide,
            uint expectedMagnitude,
            int expectedComparison
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                firstTotal,
                secondTotal,
                20,
                30,
                survivingSide,
                _settings,
                (100, 40)
            );

            Assert.AreEqual(survivingSide, adjustment.BeneficiarySide);
            Assert.AreEqual(expectedMagnitude, adjustment.Magnitude);
            Assert.AreEqual(expectedComparison, adjustment.ComparisonSide);
            Assert.AreEqual(83u, adjustment.SupportThreshold);
        }

        [TestCase(1, 17u, 2)]
        [TestCase(2, 11u, 1)]
        public void TryCalculate_EqualTotals_SelectsSecondSideAsLeader(
            int survivingSide,
            uint expectedMagnitude,
            int expectedComparison
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                100,
                100,
                20,
                30,
                survivingSide,
                _settings,
                (100, 40)
            );

            Assert.AreEqual(survivingSide, adjustment.BeneficiarySide);
            Assert.AreEqual(expectedMagnitude, adjustment.Magnitude);
            Assert.AreEqual(expectedComparison, adjustment.ComparisonSide);
            Assert.AreEqual(83u, adjustment.SupportThreshold);
        }

        [TestCase(200, 100, 60, 1, 1, 2, 11u, 1)]
        [TestCase(100, 200, 1, 60, 2, 1, 11u, 2)]
        public void TryCalculate_NegativeResult_FlipsBeneficiaryAndAppliesSharedCap(
            int firstTotal,
            int secondTotal,
            int firstLoss,
            int secondLoss,
            int survivingSide,
            int expectedBeneficiary,
            uint expectedMagnitude,
            int expectedComparison
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                firstTotal,
                secondTotal,
                firstLoss,
                secondLoss,
                survivingSide,
                Settings(100, 100, cap: 11, threshold: 83)
            );

            Assert.AreEqual(expectedBeneficiary, adjustment.BeneficiarySide);
            Assert.AreEqual(expectedMagnitude, adjustment.Magnitude);
            Assert.AreEqual(expectedComparison, adjustment.ComparisonSide);
            Assert.AreEqual(83u, adjustment.SupportThreshold);
        }

        [TestCase(1, 0, 99, 7u)]
        [TestCase(2, 99, 0, 7u)]
        public void TryCalculate_PositiveResult_AppliesSharedCap(
            int survivingSide,
            int firstLoss,
            int secondLoss,
            uint expectedMagnitude
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                survivingSide == 1 ? 200 : 100,
                survivingSide == 2 ? 200 : 100,
                firstLoss,
                secondLoss,
                survivingSide,
                Settings(100, 100, cap: 7)
            );

            Assert.AreEqual(survivingSide, adjustment.BeneficiarySide);
            Assert.AreEqual(expectedMagnitude, adjustment.Magnitude);
        }

        [TestCase(0, 0)]
        [TestCase(0, -7)]
        [TestCase(-7, 0)]
        public void TryCalculate_ZeroLeadingTotal_LeavesBothWeightsZero(
            int firstTotal,
            int secondTotal
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                firstTotal,
                secondTotal,
                int.MaxValue,
                int.MinValue,
                1,
                _settings
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(0u, adjustment.Magnitude);
            Assert.AreEqual(2, adjustment.ComparisonSide);
            Assert.AreEqual(83u, adjustment.SupportThreshold);
        }

        [Test]
        public void TryCalculate_FractionalGapWeight_TruncatesBeforeApplyingLosses()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                3,
                2,
                100,
                100,
                1,
                Settings(0, 100),
                (50, 0)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(184u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_FractionalWeightedLosses_TruncatesEachSideBeforeCombining()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(2, 1, 9, 9, 1, Settings(11, 13));

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(2u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_NegativeWeightedLoss_TruncatesTowardZero()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(2, 1, 3, 0, 1, Settings(-50, 0));

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(1u, adjustment.Magnitude);
        }

        [TestCase(13, 4, 2, 2, 2u)]
        [TestCase(4, 13, 3, 1, 7u)]
        [TestCase(4, 13, -3, 2, 7u)]
        public void TryCalculate_FractionalFinalQuotient_TruncatesTowardZero(
            int firstLoss,
            int secondLoss,
            int divisor,
            int expectedBeneficiary,
            uint expectedMagnitude
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                2,
                1,
                firstLoss,
                secondLoss,
                1,
                Settings(100, 100, divisor: divisor)
            );

            Assert.AreEqual(expectedBeneficiary, adjustment.BeneficiarySide);
            Assert.AreEqual(expectedMagnitude, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_GapProductOverflow_UsesLow32ProductBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                int.MaxValue,
                0,
                100,
                100,
                1,
                Settings(100, 100),
                (2, 0)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(100u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_TotalGapOverflow_UsesLow32DifferenceBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                int.MaxValue,
                -1,
                100,
                100,
                1,
                Settings(100, 100),
                (1, 0)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(101u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_LeadingWeightOverflow_UsesLow32SumBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                2,
                0,
                1,
                0,
                1,
                Settings(int.MaxValue, 0),
                (1, 0)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(21474836u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_TrailingWeightOverflow_UsesLow32SumBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                2,
                1,
                0,
                1,
                1,
                Settings(0, int.MaxValue, 1)
            );

            Assert.AreEqual(2, adjustment.BeneficiarySide);
            Assert.AreEqual(42949672u, adjustment.Magnitude);
        }

        [Test]
        public void TryCalculate_WeightedLossProductOverflow_UsesLow32ProductBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                2,
                1,
                int.MaxValue,
                0,
                1,
                Settings(100, 0)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(1u, adjustment.Magnitude);
        }

        [TestCase(1, 2, uint.MaxValue)]
        [TestCase(2, 1, 0u)]
        public void TryCalculate_ZeroLosses_PreservesThresholdBits(
            int survivingSide,
            int expectedComparison,
            uint expectedThreshold
        )
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                1,
                1,
                0,
                0,
                survivingSide,
                Settings(100, 100, threshold: expectedThreshold)
            );

            Assert.AreEqual(survivingSide, adjustment.BeneficiarySide);
            Assert.AreEqual(0u, adjustment.Magnitude);
            Assert.AreEqual(expectedComparison, adjustment.ComparisonSide);
            Assert.AreEqual(expectedThreshold, adjustment.SupportThreshold);
        }

        [Test]
        public void TryCalculate_NegativeCap_PreservesSignedClampOrderAndUnsignedResultBits()
        {
            SpaceCombatSupport.Adjustment adjustment = Calculate(
                2,
                1,
                0,
                1,
                1,
                Settings(100, 100, cap: -7)
            );

            Assert.AreEqual(1, adjustment.BeneficiarySide);
            Assert.AreEqual(4294967289u, adjustment.Magnitude);
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(3)]
        [TestCase(int.MinValue)]
        [TestCase(int.MaxValue)]
        public void TryCalculate_InvalidSurvivor_ReturnsNoRuleWithoutDividing(int survivingSide)
        {
            bool calculated = SpaceCombatSupport.TryCalculate(
                1,
                1,
                1,
                1,
                survivingSide,
                Settings(100, 100, divisor: 0),
                (100, 40),
                out SpaceCombatSupport.Adjustment adjustment
            );

            Assert.IsFalse(calculated);
            Assert.AreEqual(0, adjustment.BeneficiarySide);
            Assert.AreEqual(0u, adjustment.Magnitude);
            Assert.AreEqual(0, adjustment.ComparisonSide);
            Assert.AreEqual(0u, adjustment.SupportThreshold);
        }

        [TestCase(0)]
        [TestCase(1)]
        public void TryCalculate_ZeroDivisor_ThrowsWithoutFabricatingAMagnitude(int total)
        {
            Assert.Throws<DivideByZeroException>(() =>
                Calculate(total, total, 0, 0, 1, Settings(100, 100, divisor: 0))
            );
        }

        [Test]
        public void TryCalculate_UnrepresentableGapQuotient_ThrowsWithoutFabricatingAMagnitude()
        {
            Assert.Throws<OverflowException>(() =>
                Calculate(-1, -2, 0, 0, 1, Settings(0, 0), (int.MinValue, 0))
            );
        }

        /// <summary>
        /// Calculates a support rule for a valid survivor and asserts that one was produced.
        /// </summary>
        /// <param name="firstTotal">The first configured side's total value.</param>
        /// <param name="secondTotal">The second configured side's total value.</param>
        /// <param name="firstLoss">The first configured side's loss value.</param>
        /// <param name="secondLoss">The second configured side's loss value.</param>
        /// <param name="survivingSide">The surviving configured side.</param>
        /// <param name="settings">Shared calculation settings.</param>
        /// <param name="scales">Leading gap scales in campaign faction order.</param>
        /// <returns>The calculated support adjustment.</returns>
        private static SpaceCombatSupport.Adjustment Calculate(
            int firstTotal,
            int secondTotal,
            int firstLoss,
            int secondLoss,
            int survivingSide,
            GameConfig.SpaceCombatSupportConfig settings,
            (int First, int Second) scales = default
        )
        {
            bool calculated = SpaceCombatSupport.TryCalculate(
                firstTotal,
                secondTotal,
                firstLoss,
                secondLoss,
                survivingSide,
                settings,
                scales,
                out SpaceCombatSupport.Adjustment adjustment
            );
            Assert.IsTrue(calculated);
            return adjustment;
        }

        /// <summary>
        /// Builds the shared values used by the support calculation.
        /// </summary>
        /// <param name="leadingFlat">The flat weight for the leading faction.</param>
        /// <param name="trailingFlat">The flat weight for the trailing faction.</param>
        /// <param name="trailingGapScale">The weight applied to the trailing faction's gap.</param>
        /// <param name="cap">The maximum support shift.</param>
        /// <param name="threshold">The threshold for selecting affected planets.</param>
        /// <param name="divisor">The signed divisor for the result.</param>
        /// <returns>Shared battle support settings.</returns>
        private static GameConfig.SpaceCombatSupportConfig Settings(
            int leadingFlat,
            int trailingFlat,
            int trailingGapScale = 0,
            int cap = int.MaxValue,
            uint threshold = 0,
            int divisor = 1
        ) =>
            new()
            {
                Divisor = divisor,
                LeadingFlat = leadingFlat,
                TrailingFlat = trailingFlat,
                TrailingGapScale = trailingGapScale,
                MagnitudeCap = cap,
                SupportThreshold = threshold,
            };
    }
}
