using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Game.Scripting;
using Rebellion.Game.Units;
using Rebellion.SceneGraph;

namespace Rebellion.Gameplay.Scripting
{
    /// <summary>
    /// Resolves scripted duels and reports their results.
    /// </summary>
    internal sealed class ScriptedDuelActions
    {
        private readonly DuelCommands _duelCommands;

        /// <summary>
        /// Binds the campaign services used by these actions.
        /// </summary>
        /// <param name="duelCommands">Resolves selected duel participants.</param>
        internal ScriptedDuelActions(DuelCommands duelCommands)
        {
            _duelCommands = duelCommands;
        }

        /// <summary>
        /// Requests duels among the selected mission participants.
        /// </summary>
        /// <param name="action">The authored action definition.</param>
        /// <param name="context">The context.</param>
        internal void Execute(TriggerDuelAction action, GameActionContext context)
        {
            if (action.Combatants?.Count > 0)
            {
                ExecuteSelectedDuels(action, context);
                return;
            }

            GameRoot game = context.Game;
            Officer first = game.GetSceneNodeByInstanceID<Officer>(action.FirstOfficerInstanceID);
            Officer second = game.GetSceneNodeByInstanceID<Officer>(action.SecondOfficerInstanceID);
            if (first == null || second == null)
                throw new InvalidOperationException(
                    $"TriggerDuel could not resolve officers '{action.FirstOfficerInstanceID}' and '{action.SecondOfficerInstanceID}'."
                );

            if (context.Evaluation?.TriggerResult is MissionCompletedResult completion)
            {
                bool firstParticipated = completion.Participants.Contains(first);
                bool secondParticipated = completion.Participants.Contains(second);
                if (firstParticipated == secondParticipated)
                    throw new InvalidOperationException(
                        "TriggerDuel requires exactly one configured officer to participate in the triggering mission."
                    );
                if (secondParticipated)
                    (first, second) = (second, first);
            }

            string imagePath = action.ImagePath;
            string audioPath = action.AudioPath;
            context.Defer(
                nameof(TriggerDuelAction),
                sourceEventInstanceID =>
                    (
                        _duelCommands
                        ?? throw new InvalidOperationException("Duel commands are not configured.")
                    ).Resolve(first, second, imagePath, audioPath, sourceEventInstanceID)
            );
        }

        /// <summary>
        /// Resolves selector-authored combatants and queues their encounter sequence.
        /// </summary>
        /// <param name="action">The selector-authored duel action.</param>
        /// <param name="context">The current activation.</param>
        private void ExecuteSelectedDuels(TriggerDuelAction action, GameActionContext context)
        {
            List<IMissionParticipant> combatants = new List<IMissionParticipant>();
            foreach (GameSelector selector in action.Combatants)
            {
                foreach (
                    ISceneNode selected in GameSelectorResolver.Select(
                        selector,
                        context.Game,
                        context.Random,
                        context.Evaluation
                    )
                )
                {
                    if (selected is not IMissionParticipant participant)
                        throw new InvalidOperationException(
                            $"TriggerDuel selector '{selector.GetType().Name}' selected unsupported '{selected.GetType().Name}'."
                        );
                    if (!combatants.Contains(participant))
                        combatants.Add(participant);
                }
            }

            IReadOnlyCollection<IMissionParticipant> triggeringParticipants =
                GetTriggerParticipants(context.Evaluation?.TriggerResult);
            if (triggeringParticipants.Count > 0)
            {
                combatants = combatants
                    .Where(triggeringParticipants.Contains)
                    .Concat(
                        combatants.Where(participant =>
                            !triggeringParticipants.Contains(participant)
                        )
                    )
                    .ToList();
            }

            string imagePath = action.ImagePath;
            string audioPath = action.AudioPath;
            context.Defer(
                nameof(TriggerDuelAction),
                sourceEventInstanceID =>
                    ResolveSelectedDuels(combatants, imagePath, audioPath, sourceEventInstanceID)
            );
        }

        /// <summary>
        /// Resolves enough pairings for every eligible selected participant to fight, reusing the
        /// healthiest eligible opponent when one side has more combatants.
        /// </summary>
        /// <param name="combatants">The selected combatants in deterministic priority order.</param>
        /// <param name="imagePath">The image accompanying each duel report.</param>
        /// <param name="audioPath">The audio accompanying each duel report.</param>
        /// <param name="sourceEventInstanceID">The event that initiated the encounter.</param>
        /// <returns>The ordered encounter consequences.</returns>
        private List<GameResult> ResolveSelectedDuels(
            IReadOnlyList<IMissionParticipant> combatants,
            string imagePath,
            string audioPath,
            string sourceEventInstanceID
        )
        {
            DuelCommands commands =
                _duelCommands
                ?? throw new InvalidOperationException("Duel commands are not configured.");
            List<GameResult> results = new List<GameResult>();
            HashSet<IMissionParticipant> fought = new HashSet<IMissionParticipant>();

            foreach (IMissionParticipant combatant in combatants)
            {
                if (fought.Contains(combatant) || !DuelResolver.IsEligible(combatant))
                    continue;

                IMissionParticipant opponent = combatants
                    .Where(candidate => candidate != combatant)
                    .Where(candidate => DuelResolver.CanResolveDuel(combatant, candidate))
                    .OrderBy(candidate => fought.Contains(candidate) ? 1 : 0)
                    .ThenByDescending(GetDuelHealth)
                    .ThenByDescending(candidate => candidate.GetEffectiveRating(SkillRating.Combat))
                    .ThenBy(candidate => candidate.GetInstanceID(), StringComparer.Ordinal)
                    .FirstOrDefault();
                if (opponent == null)
                    continue;

                results.AddRange(
                    commands.Resolve(
                        combatant,
                        opponent,
                        imagePath,
                        audioPath,
                        sourceEventInstanceID
                    )
                );
                fought.Add(combatant);
                fought.Add(opponent);
            }

            return results;
        }

        /// <summary>
        /// Returns the actual participants carried by a mission lifecycle trigger.
        /// </summary>
        /// <param name="result">The triggering simulation result.</param>
        /// <returns>The mission participants, or an empty collection for other triggers.</returns>
        private static IReadOnlyCollection<IMissionParticipant> GetTriggerParticipants(
            GameResult result
        ) =>
            result switch
            {
                MissionStartedResult started => started.Participants,
                MissionCompletedResult completed => completed.Participants,
                _ => Array.Empty<IMissionParticipant>(),
            };

        /// <summary>
        /// Returns a stable health score used when an already-engaged opponent must fight again.
        /// </summary>
        /// <param name="participant">The eligible participant.</param>
        /// <returns>A higher value for a healthier participant.</returns>
        private static int GetDuelHealth(IMissionParticipant participant) =>
            participant is Officer officer ? -officer.InjuryPoints : 0;
    }
}
