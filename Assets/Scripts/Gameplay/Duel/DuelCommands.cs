using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.Util.Random;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Completes officer comparisons and their authored reactions before the next operation runs.
    /// </summary>
    public sealed class DuelCommands
    {
        private readonly DuelResolver _resolver;
        private readonly Func<DuelCompletedResult, List<GameResult>> _completeEncounter;

        /// <summary>
        /// Creates comparison execution with its synchronous authored completion handler.
        /// </summary>
        /// <param name="game">The current game state.</param>
        /// <param name="random">The deterministic simulation random source.</param>
        /// <param name="completeEncounter">Executes scripts for the completed comparison.</param>
        /// <param name="jediCommands">The Force progression operations.</param>
        public DuelCommands(
            GameRoot game,
            IRandomNumberProvider random,
            Func<DuelCompletedResult, List<GameResult>> completeEncounter,
            JediCommands jediCommands = null
        )
        {
            _resolver = new DuelResolver(game, random, jediCommands);
            _completeEncounter =
                completeEncounter ?? throw new ArgumentNullException(nameof(completeEncounter));
        }

        /// <summary>
        /// Resolves a comparison and applies its authored effects before returning its consequences.
        /// The comparison context is consumed by its completion handler rather than published again.
        /// </summary>
        /// <param name="encountered">The participant facing capture, destruction, or evasion.</param>
        /// <param name="opposing">The opposing participant.</param>
        /// <param name="imagePath">The image accompanying the duel report.</param>
        /// <param name="audioPath">The audio accompanying the duel report.</param>
        /// <param name="sourceEventInstanceID">The authored event initiating the encounter, when applicable.</param>
        /// <returns>The capture, injury, progression, and authored reaction results.</returns>
        public List<GameResult> Resolve(
            IMissionParticipant encountered,
            IMissionParticipant opposing,
            string imagePath = null,
            string audioPath = null,
            string sourceEventInstanceID = null
        )
        {
            List<GameResult> results = _resolver.Resolve(
                encountered,
                opposing,
                imagePath,
                audioPath,
                sourceEventInstanceID
            );
            DuelCompletedResult encounter = results.OfType<DuelCompletedResult>().SingleOrDefault();
            if (encounter == null)
                return results;

            results.Remove(encounter);
            results.AddRange(_completeEncounter(encounter));
            foreach (GameResult result in results)
                result.ReportContext ??= encounter;
            return results;
        }
    }
}
