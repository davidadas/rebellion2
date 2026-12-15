using System;
using Rebellion.Game;
using Rebellion.Game.Factions;

namespace Rebellion.Gameplay
{
    internal static class SpaceCombatSupport
    {
        private const int _percentDivisor = 100;

        /// <summary>
        /// Resolves the leading gap scale for each participant from the saved campaign setup.
        /// </summary>
        /// <param name="config">The authored battle support configuration.</param>
        /// <param name="game">The campaign supplying the setup and participants.</param>
        /// <param name="attackerID">The attacking faction's instance ID.</param>
        /// <param name="defenderID">The defending faction's instance ID.</param>
        /// <param name="scales">The leading gap scales in campaign faction order.</param>
        /// <param name="factions">The participants in the same order.</param>
        /// <returns>True when the encounter has all inputs required for battle support.</returns>
        internal static bool TryResolveWeights(
            this GameConfig.SpaceCombatSupportConfig config,
            GameRoot game,
            string attackerID,
            string defenderID,
            out (int First, int Second) scales,
            out (Faction First, Faction Second) factions
        )
        {
            scales = default;
            factions = default;
            if (
                config?.HasAllSharedValues() != true
                || game?.Summary is not { } summary
                || game.Metadata == null
                || !SpaceCombatQueries.TryResolveBattleFactions(
                    game.GetFactions(),
                    attackerID,
                    defenderID,
                    out var participants
                )
            )
                return false;

            int human = config.HumanLeadingGapScale.Value;
            if (game.Metadata.IsMultiplayer)
                scales = (human, human);
            else
            {
                bool firstIsHuman = summary.PlayerFactionID == participants.First.InstanceID;
                if (
                    !firstIsHuman && summary.PlayerFactionID != participants.Second.InstanceID
                    || summary.Difficulty
                        is not (GameDifficulty.Easy or GameDifficulty.Medium or GameDifficulty.Hard)
                    || config.AILeadingGapScaleByDifficulty?.TryGetValue(
                        summary.Difficulty,
                        out int ai
                    ) != true
                )
                    return false;

                scales = firstIsHuman ? (human, ai) : (ai, human);
            }
            factions = participants;
            return true;
        }

        /// <summary>
        /// Calculates a support adjustment for a surviving configured side, selecting side two on ties.
        /// </summary>
        /// <param name="firstSideTotal">The current total unit value of configured side one.</param>
        /// <param name="secondSideTotal">The current total unit value of configured side two.</param>
        /// <param name="firstSideLoss">The accumulated lost unit value of configured side one.</param>
        /// <param name="secondSideLoss">The accumulated lost unit value of configured side two.</param>
        /// <param name="survivingSide">The surviving configured side, numbered one or two.</param>
        /// <param name="config">The shared support calculation inputs.</param>
        /// <param name="leadingGapScales">The gap weights for the first and second sides.</param>
        /// <param name="adjustment">The resulting support rule, or its default value for an invalid side.</param>
        /// <returns>True when the survivor identifies one of the two configured sides.</returns>
        public static bool TryCalculate(
            int firstSideTotal,
            int secondSideTotal,
            int firstSideLoss,
            int secondSideLoss,
            int survivingSide,
            GameConfig.SpaceCombatSupportConfig config,
            (int First, int Second) leadingGapScales,
            out Adjustment adjustment
        )
        {
            adjustment = default;
            if (survivingSide < 1 || survivingSide > 2)
                return false;

            bool firstSideLeads = firstSideTotal > secondSideTotal;
            int leadingSide = firstSideLeads ? 1 : 2;
            int leadingTotal = firstSideLeads ? firstSideTotal : secondSideTotal;
            int trailingTotal = firstSideLeads ? secondSideTotal : firstSideTotal;
            int leadingLoss = firstSideLeads ? firstSideLoss : secondSideLoss;
            int trailingLoss = firstSideLeads ? secondSideLoss : firstSideLoss;
            int leadingGapScale = firstSideLeads ? leadingGapScales.First : leadingGapScales.Second;

            int leadingTerm = 0;
            int trailingTerm = 0;
            if (leadingTotal != 0)
            {
                int gap = unchecked(leadingTotal - trailingTotal);
                leadingTerm = unchecked(
                    config.LeadingFlat.Value + MultiplyDivide(leadingGapScale, gap, leadingTotal)
                );
                trailingTerm = unchecked(
                    config.TrailingFlat.Value
                    + config.TrailingGapScale.Value
                    - MultiplyDivide(config.TrailingGapScale.Value, gap, leadingTotal)
                );
            }

            int leadingWeighted = MultiplyDivide(leadingLoss, leadingTerm, _percentDivisor);
            int trailingWeighted = MultiplyDivide(trailingLoss, trailingTerm, _percentDivisor);
            int numerator =
                leadingSide == survivingSide
                    ? unchecked(trailingWeighted * 2 - leadingWeighted)
                    : unchecked(leadingWeighted * 2 - trailingWeighted);
            int magnitude = numerator / config.Divisor.Value;
            int beneficiarySide = survivingSide;
            if (magnitude < 0)
            {
                magnitude = unchecked(-magnitude);
                beneficiarySide = 3 - beneficiarySide;
            }

            adjustment = new Adjustment(
                beneficiarySide,
                unchecked((uint)Math.Min(config.MagnitudeCap.Value, Math.Max(0, magnitude))),
                3 - beneficiarySide,
                config.SupportThreshold.Value
            );
            return true;
        }

        /// <summary>
        /// Divides the signed low 32 bits of an integer product with truncation toward zero.
        /// </summary>
        /// <param name="value">The first product operand.</param>
        /// <param name="multiplier">The second product operand.</param>
        /// <param name="divisor">The signed divisor.</param>
        /// <returns>The signed integer quotient.</returns>
        private static int MultiplyDivide(int value, int multiplier, int divisor) =>
            unchecked(value * multiplier) / divisor;

        /// <summary>
        /// Captures a calculated support shift using selectors for the configured first and second sides.
        /// </summary>
        internal readonly struct Adjustment
        {
            public int BeneficiarySide { get; }
            public uint Magnitude { get; }
            public int ComparisonSide { get; }
            public uint SupportThreshold { get; }

            /// <summary>
            /// Captures the calculated support rule without selecting destination planets.
            /// </summary>
            /// <param name="beneficiarySide">The benefiting configured side, numbered one or two.</param>
            /// <param name="magnitude">The raw magnitude bits after signed lower and upper bounds are applied.</param>
            /// <param name="comparisonSide">The opposing configured side used for support comparison.</param>
            /// <param name="supportThreshold">The comparison side's configured support threshold.</param>
            public Adjustment(
                int beneficiarySide,
                uint magnitude,
                int comparisonSide,
                uint supportThreshold
            )
            {
                BeneficiarySide = beneficiarySide;
                Magnitude = magnitude;
                ComparisonSide = comparisonSide;
                SupportThreshold = supportThreshold;
            }
        }
    }
}
