using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Rebellion.Game;
using Rebellion.Game.Missions;
using Rebellion.Game.Results;
using Rebellion.Game.Units;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Records successful mission executions for their primary officer participants.
    /// </summary>
    internal sealed class MissionStatisticsObserver : IResultObserver, IDisposable
    {
        private readonly GameRoot _game;
        private readonly ConditionalWeakTable<MissionCompletedResult, object> _recorded = new();
        private IDisposable _subscription;

        /// <summary>
        /// Creates an observer for the game owning the counters.
        /// </summary>
        /// <param name="game">The game owning the counters.</param>
        public MissionStatisticsObserver(GameRoot game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
        }

        /// <summary>
        /// Subscribes to settled mission completion results.
        /// </summary>
        /// <param name="results">The game result bus.</param>
        public void Connect(GameResultBus results)
        {
            if (_subscription != null)
                throw new InvalidOperationException(
                    "Mission statistics observer is already connected."
                );
            if (results == null)
                throw new ArgumentNullException(nameof(results));

            _subscription = results.Observe<MissionCompletedResult>(HandleResults);
        }

        /// <summary>
        /// Stops observing completions.
        /// </summary>
        public void Dispose()
        {
            _subscription?.Dispose();
        }

        /// <summary>
        /// Credits each unique primary officer in every successful execution.
        /// </summary>
        /// <param name="results">The settled mission results.</param>
        private void HandleResults(IReadOnlyList<MissionCompletedResult> results)
        {
            foreach (MissionCompletedResult result in results)
            {
                if (
                    result.Outcome != MissionOutcome.Success
                    || string.IsNullOrEmpty(result.MissionTypeID)
                    || _recorded.TryGetValue(result, out _)
                    || !MissionCompletionStatisticsSnapshot.TryGet(
                        result,
                        out MissionCompletionStatisticsSnapshot snapshot
                    )
                    || string.IsNullOrEmpty(snapshot.OwnerInstanceID)
                )
                    continue;

                _recorded.Add(result, new object());
                HashSet<string> credited = new();
                foreach (IMissionParticipant participant in result.Participants)
                {
                    if (
                        participant is not Officer officer
                        || string.IsNullOrEmpty(officer.InstanceID)
                        || !snapshot.MainParticipantIDs.Contains(officer.InstanceID)
                        || !credited.Add(officer.InstanceID)
                    )
                        continue;

                    FactionCampaignStatistics faction = _game.CampaignStatistics.ForFaction(
                        snapshot.OwnerInstanceID
                    );
                    if (
                        !faction.Officers.TryGetValue(
                            officer.InstanceID,
                            out OfficerCampaignStatistics statistics
                        )
                    )
                    {
                        statistics = new OfficerCampaignStatistics();
                        faction.Officers.Add(officer.InstanceID, statistics);
                    }

                    statistics.Name = officer.GetDisplayName();
                    statistics.SuccessfulMissions.TryGetValue(result.MissionTypeID, out long count);
                    statistics.SuccessfulMissions[result.MissionTypeID] = count + 1;
                }
            }
        }
    }
}
