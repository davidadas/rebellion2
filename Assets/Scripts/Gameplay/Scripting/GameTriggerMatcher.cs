using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Matches authored triggers against simulation results and their argument contracts.
    /// </summary>
    internal static class GameTriggerMatcher
    {
        /// <summary>
        /// Evaluates a subscription directly against the published result.
        /// </summary>
        /// <param name="definition">Authored subscription.</param>
        /// <param name="result">Simulation result.</param>
        /// <param name="game">Campaign supplying force rank thresholds.</param>
        /// <returns>Whether this result can activate the event.</returns>
        internal static bool Matches(
            GameTrigger definition,
            GameResult result,
            GameRoot game = null
        )
        {
            if (
                !definition.ResultType.IsInstanceOfType(result)
                || !MatchesInstanceID(
                    definition.SourceEventInstanceID,
                    result.SourceEventInstanceID
                )
            )
                return false;
            foreach (var pair in definition.Filters)
            {
                if (pair.Value is string text && string.IsNullOrWhiteSpace(text))
                    continue;
                var filter = definition.Contract.Filters[pair.Key];
                object actual = filter.Property.GetValue(result);
                if (actual is IGameEntity entity)
                    actual = entity.InstanceID;
                else if (actual is int rankValue && filter.Type == typeof(ForceRankLabel))
                    actual = game.GetConfig().Jedi.GetRankLabel(rankValue);
                if (
                    actual is IEnumerable<IGameEntity> entities
                        ? !entities.Any(item => item?.InstanceID == (string)pair.Value)
                        : !Equals(actual, pair.Value)
                )
                    return false;
            }
            foreach (var binding in definition.Bindings)
            {
                var property = definition.Contract.Argument(binding.Argument);
                if (property.PropertyType == typeof(Officer) && property.GetValue(result) == null)
                    return false;
            }
            return result switch
            {
                CommandKindChangedResult rank => rank.Officer != null
                    && rank.CommandKind != rank.Detail,
                ForceProgressionResult force => force.Officer != null
                    && game.GetConfig().Jedi.GetRankLabel(force.PreviousForceRank)
                        != game.GetConfig().Jedi.GetRankLabel(force.CurrentForceRank),
                MissionStartedResult started => Matches(
                    definition.Participants,
                    started.Participants,
                    started.Location
                ),
                MissionCompletedResult completed => Matches(
                    definition.Participants,
                    completed.Participants,
                    completed.Location
                ),
                _ => true,
            };
        }

        /// <summary>
        /// Compares an optional authored instance ID with an actual instance ID.
        /// </summary>
        /// <param name="expected">The optional authored instance ID.</param>
        /// <param name="actual">The actual instance ID.</param>
        /// <returns>True when no value was authored or the instance IDs match.</returns>
        private static bool MatchesInstanceID(string expected, string actual) =>
            string.IsNullOrWhiteSpace(expected)
            || string.Equals(expected, actual, StringComparison.Ordinal);

        /// <summary>
        /// Checks whether a mission satisfies the authored participant filter.
        /// </summary>
        /// <param name="definition">The authored participant filter.</param>
        /// <param name="participants">The mission's actual participants.</param>
        /// <param name="location">The mission location captured by the triggering result.</param>
        /// <returns>True when no filter is authored or at least one participant is selected.</returns>
        private static bool Matches(
            MissionParticipantFilter definition,
            IReadOnlyCollection<IMissionParticipant> participants,
            Planet location
        )
        {
            if (definition == null)
                return true;

            IReadOnlyCollection<GameSelector> selectors = definition.Selectors;
            if (selectors == null || selectors.Count == 0)
                return true;
            return (participants ?? Array.Empty<IMissionParticipant>()).Any(participant =>
                selectors.Any(selector =>
                    GameSelectorResolver.MatchesMissionParticipant(selector, participant, location)
                )
            );
        }
    }
}
