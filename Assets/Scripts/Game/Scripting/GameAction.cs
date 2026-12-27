using System.Collections.Generic;
using System.Linq;
using Rebellion.Util.Serialization;

namespace Rebellion.Game.Scripting
{
    /// <summary>
    /// Defines an authored operation performed during game-script execution.
    /// </summary>
    [PersistableObject]
    public abstract class GameAction
    {
        /// <summary>
        /// Visits every authored action in definition order, including branches that may never run.
        /// </summary>
        /// <param name="actions">The actions in an event or nested branch.</param>
        /// <returns>The actions to inspect during content loading and validation.</returns>
        internal static IEnumerable<GameAction> EnumerateDefinitions(
            IEnumerable<GameAction> actions
        )
        {
            foreach (GameAction action in actions ?? Enumerable.Empty<GameAction>())
            {
                yield return action;
                IEnumerable<GameAction> nested = action switch
                {
                    RollOutcomeAction roll => roll.Outcomes.SelectMany(outcome =>
                        outcome?.Actions ?? Enumerable.Empty<GameAction>()
                    ),
                    RollChanceAction chance => chance.Actions,
                    IfAction branch => branch.Actions.Concat(branch.Else),
                    PerformSkillCheckAction check => check.OnSuccess.Concat(check.OnFailure),
                    _ => null,
                };
                if (nested != null)
                    foreach (GameAction child in EnumerateDefinitions(nested))
                        yield return child;
            }
        }
    }
}
