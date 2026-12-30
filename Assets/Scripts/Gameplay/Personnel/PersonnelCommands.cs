using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Galaxy;
using Rebellion.Game.Results;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay
{
    /// <summary>
    /// Changes personnel lifecycle, command, and loyalty state.
    /// </summary>
    public sealed class PersonnelCommands : IImmediateResultSource
    {
        private readonly PersonnelQueries _queries;
        private readonly GameRoot _game;

        /// <summary>
        /// Raised after an immediate personnel operation produces results.
        /// </summary>
        public event Action<IReadOnlyList<GameResult>> ResultsProduced;

        /// <summary>
        /// Creates personnel commands using the active game's eligibility rules.
        /// </summary>
        /// <param name="game">The active game graph.</param>
        /// <param name="queries">The personnel queries for the active game.</param>
        public PersonnelCommands(GameRoot game, PersonnelQueries queries)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _queries = queries ?? throw new ArgumentNullException(nameof(queries));
        }

        /// <summary>
        /// Kills an active officer and reports the death at the officer's current assignment.
        /// </summary>
        /// <param name="officer">The officer or an identifying snapshot.</param>
        /// <returns>True when the registered officer was killed.</returns>
        public bool TryKillOfficer(Officer officer)
        {
            if (string.IsNullOrEmpty(officer?.InstanceID))
                return false;
            Officer live = _game.GetSceneNodeByInstanceID<Officer>(officer.InstanceID);
            if (live?.IsKilled != false || live.IsRetired)
                return false;

            OfficerKilledResult death = new()
            {
                TargetOfficer = live,
                ParentAtDeath = live.GetParent(),
                Context = live.GetParentOfType<Planet>(),
                Tick = _game.CurrentTick,
            };
            MarkOfficerKilled(live);
            ResultsProduced?.Invoke(new[] { death });
            return true;
        }

        /// <summary>
        /// Marks an officer as killed and disables it while preserving historical references.
        /// </summary>
        /// <param name="officer">The officer to kill and retain.</param>
        internal void MarkOfficerKilled(Officer officer)
        {
            if (officer == null)
                throw new ArgumentNullException(nameof(officer));

            officer.IsEnabled = false;
            officer.IsKilled = true;
            officer.Movement = null;
            officer.CanEscape = false;
            officer.CancelEscapeAttempts();
        }

        /// <summary>
        /// Retires an entire validated personnel selection.
        /// </summary>
        /// <param name="personnel">The personnel or their snapshots.</param>
        /// <param name="ownerInstanceId">The faction authorized to retire the personnel.</param>
        /// <returns>True when every selected person was retired.</returns>
        public bool TryRetirePersonnel(IReadOnlyList<ISceneNode> personnel, string ownerInstanceId)
        {
            if (
                !_queries.TryResolveRetirementSelection(
                    personnel,
                    ownerInstanceId,
                    out List<ISceneNode> live
                )
            )
                return false;

            foreach (ISceneNode person in live)
            {
                person.IsEnabled = false;
                if (person is Officer officer)
                    officer.IsRetired = true;
                else if (person is SpecialForces specialForces)
                    specialForces.IsRetired = true;
            }

            return true;
        }

        /// <summary>
        /// Selecting the current rank resigns the officer. Selecting another rank replaces
        /// the incumbent in the same system or fleet. Pass None to resign explicitly.
        /// </summary>
        /// <param name="officerInstanceId">The selected officer's live instance identifier.</param>
        /// <param name="rank">The requested command post, or None to resign.</param>
        /// <param name="requestingFactionInstanceId">The faction issuing the order.</param>
        /// <returns>True when an appointment changed.</returns>
        public bool TryToggleOfficerRank(
            string officerInstanceId,
            OfficerRank rank,
            string requestingFactionInstanceId
        )
        {
            Officer officer = _game.GetSceneNodeByInstanceID<Officer>(officerInstanceId);
            if (
                officer == null
                || string.IsNullOrWhiteSpace(requestingFactionInstanceId)
                || !string.Equals(
                    officer.GetOwnerInstanceID(),
                    requestingFactionInstanceId,
                    StringComparison.Ordinal
                )
                || !PersonnelQueries.CanChangeOfficerRank(officer, rank)
            )
                return false;

            ISceneNode commandTarget = GetCommandTarget(officer);
            List<GameResult> results = new List<GameResult>();
            if (rank != OfficerRank.None && officer.CurrentRank == rank)
                rank = OfficerRank.None;

            if (rank != OfficerRank.None)
            {
                foreach (
                    Officer incumbent in GetCommandOfficers(commandTarget)
                        .Where(candidate =>
                            !ReferenceEquals(candidate, officer)
                            && candidate.CurrentRank == rank
                            && string.Equals(
                                candidate.GetOwnerInstanceID(),
                                requestingFactionInstanceId,
                                StringComparison.Ordinal
                            )
                        )
                        .ToList()
                )
                    ApplyRank(
                        incumbent,
                        OfficerRank.None,
                        commandTarget,
                        results,
                        _game.CurrentTick
                    );
            }

            if (officer.CurrentRank == rank)
            {
                if (results.Count == 0)
                    return false;

                ResultsProduced?.Invoke(results);
                return true;
            }

            ApplyRank(officer, rank, commandTarget, results, _game.CurrentTick);
            ResultsProduced?.Invoke(results);
            return true;
        }

        /// <summary>
        /// Removes an ineligible officer from command within the originating operation.
        /// </summary>
        /// <param name="officer">The officer leaving command.</param>
        /// <param name="tick">The tick of the change.</param>
        /// <param name="results">The operation's result collection.</param>
        /// <param name="previousCommandTarget">The former post if the officer has already moved.</param>
        /// <param name="sourceEventInstanceID">The event responsible for the change, if any.</param>
        internal static void RelieveCommand(
            Officer officer,
            int tick,
            ICollection<GameResult> results,
            ISceneNode previousCommandTarget = null,
            string sourceEventInstanceID = null
        )
        {
            if (officer.CurrentRank != OfficerRank.None)
                ApplyRank(
                    officer,
                    OfficerRank.None,
                    previousCommandTarget ?? GetCommandTarget(officer),
                    results,
                    tick,
                    sourceEventInstanceID
                );
        }

        /// <summary>
        /// Changes one officer's post and records both command notifications.
        /// </summary>
        /// <param name="officer">The officer to update.</param>
        /// <param name="rank">The new command post.</param>
        /// <param name="commandTarget">The command associated with the change.</param>
        /// <param name="results">The destination result collection.</param>
        /// <param name="tick">The tick of the command change.</param>
        /// <param name="sourceEventInstanceID">The originating event, if any.</param>
        private static void ApplyRank(
            Officer officer,
            OfficerRank rank,
            ISceneNode commandTarget,
            ICollection<GameResult> results,
            int tick,
            string sourceEventInstanceID = null
        )
        {
            OfficerRank previousRank = officer.CurrentRank;
            officer.CurrentRank = rank;
            results.Add(
                new CommandKindChangedResult
                {
                    Officer = officer,
                    CommandKind = (int)rank,
                    Detail = (int)previousRank,
                    Tick = tick,
                    SourceEventInstanceID = sourceEventInstanceID,
                }
            );
            results.Add(
                new OfficerCommandingResult
                {
                    Officer = officer,
                    CommandTarget = rank == OfficerRank.None ? null : commandTarget,
                    Context = commandTarget,
                    Tick = tick,
                    SourceEventInstanceID = sourceEventInstanceID,
                }
            );
        }

        /// <summary>
        /// Finds the fleet or planetary system receiving an explicit command appointment.
        /// </summary>
        /// <param name="officer">The officer being appointed.</param>
        /// <returns>The containing fleet or planet.</returns>
        private static ISceneNode GetCommandTarget(Officer officer) =>
            officer.GetParentOfType<Fleet>() ?? (ISceneNode)officer.GetParentOfType<Planet>();

        /// <summary>
        /// Enumerates officers competing for posts in one fleet or planetary system.
        /// </summary>
        /// <param name="commandTarget">The fleet or planet.</param>
        /// <returns>The officers in that command.</returns>
        private static IEnumerable<Officer> GetCommandOfficers(ISceneNode commandTarget)
        {
            if (commandTarget is Fleet fleet)
                return fleet.GetChildren<Officer>(recursive: true);

            if (commandTarget is Planet planet)
            {
                return planet
                    .GetChildren<Officer>(recursive: true)
                    .Where(officer => officer.GetParentOfType<Fleet>() == null);
            }

            return Enumerable.Empty<Officer>();
        }
    }
}
