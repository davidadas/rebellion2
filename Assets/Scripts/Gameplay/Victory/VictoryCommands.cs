using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.Results;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Evaluates and records victory conditions.
    /// </summary>
    public class VictoryCommands : IImmediateResultSource
    {
        private readonly GameRoot _game;
        private readonly VictoryQueries _queries;

        /// <summary>
        /// Raised once for each completed immediate operation that produced results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Whether this campaign has already recorded a winner.
        /// </summary>
        public bool IsDeclared { get; private set; }

        /// <summary>
        /// Creates victory operations for one game.
        /// </summary>
        /// <param name="game">The game instance.</param>
        /// <param name="queries">The campaign's victory criteria.</param>
        public VictoryCommands(GameRoot game, VictoryQueries queries = null)
        {
            _game = game;
            _queries = queries ?? new VictoryQueries(game);
        }

        /// <summary>
        /// Declares victory if the candidate meets the campaign objectives against every opponent.
        /// </summary>
        /// <param name="candidate">The faction claiming victory.</param>
        /// <returns>True only for the first successful declaration.</returns>
        public bool TryDeclareVictory(Faction candidate)
        {
            if (IsDeclared || !_queries.HasDefeatedEveryOpponent(candidate))
                return false;
            VictoryResult victory = TryRecordVictory(candidate);
            if (victory == null)
                return false;
            ResultsProduced?.Invoke(new[] { victory });
            return true;
        }

        /// <summary>
        /// Declares the winning faction and creates the completed outcome.
        /// </summary>
        /// <param name="winner">The faction that won the game.</param>
        /// <returns>The declared outcome, or null when the request is invalid or already settled.</returns>
        internal VictoryResult TryRecordVictory(Faction winner)
        {
            Faction liveWinner = _queries.GetFaction(winner?.InstanceID);
            if (liveWinner == null)
                return null;

            List<Faction> defeatedFactions = _game
                .GetFactions()
                .Where(faction => faction != null && faction != liveWinner)
                .ToList();
            if (defeatedFactions.Count == 0)
                return null;

            return CreateVictory(liveWinner, defeatedFactions);
        }

        /// <summary>
        /// Records one terminal outcome without publishing it to presentation listeners.
        /// </summary>
        /// <param name="winner">The faction that won the game.</param>
        /// <param name="defeatedFactions">Every opposing faction defeated by the winner.</param>
        /// <returns>The recorded outcome, or null when the game is already settled.</returns>
        private VictoryResult CreateVictory(
            Faction winner,
            IReadOnlyCollection<Faction> defeatedFactions
        )
        {
            if (IsDeclared)
                return null;

            IsDeclared = true;
            return new VictoryResult
            {
                Winner = winner,
                DefeatedFactions = defeatedFactions.ToList(),
                GameMode = _game.Summary.VictoryCondition,
                Tick = _game.CurrentTick,
            };
        }
    }
}
