using Rebellion.Game.Factions;
using Rebellion.Game.PlayerRequests;
using Rebellion.Gameplay;

namespace Rebellion.PlayerRequests
{
    public sealed partial class PlayerRequestExecutor
    {
        /// <summary>
        /// Toggles one persisted advisor setting and runs newly enabled delegated work.
        /// </summary>
        /// <param name="actor">The issuing faction.</param>
        /// <param name="request">The setting to toggle.</param>
        /// <returns>The completed setting-change outcome.</returns>
        private PlayerRequestOutcome ToggleAdvisorOption(
            Faction actor,
            ToggleAdvisorOptionRequest request
        )
        {
            AdvisorCommands advisor = _session.GetService<AdvisorCommands>();
            switch (request.Option)
            {
                case PlayerAdvisorOption.ManageGarrisons:
                    advisor.SetManageGarrisons(actor, !actor.ManageGarrisons);
                    break;
                case PlayerAdvisorOption.ManageProduction:
                    advisor.SetManageProduction(actor, !actor.ManageProduction);
                    break;
                case PlayerAdvisorOption.ManageNaming:
                    advisor.SetManageNaming(actor, !actor.ManageNaming);
                    break;
                case PlayerAdvisorOption.TranslateCounterpart:
                    advisor.SetTranslateCounterpart(actor, !actor.TranslateCounterpart);
                    break;
                case PlayerAdvisorOption.AgentAdvice:
                    advisor.SetAgentAdvice(actor, !actor.AgentAdvice);
                    break;
                default:
                    return Reject("The advisor option is unsupported.");
            }
            return new PlayerRequestOutcome(true);
        }
    }
}
