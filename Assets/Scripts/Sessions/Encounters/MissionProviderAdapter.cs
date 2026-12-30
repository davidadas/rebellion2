using System.Linq;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Game.Missions;
using Rebellion.Game.Units;

namespace Rebellion.Modding
{
    /// <summary>
    /// Binds a mod's objective result to an eligible main participant.
    /// </summary>
    internal static class MissionProviderAdapter
    {
        /// <summary>
        /// Offers the mission to providers registered for the human faction.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        /// <param name="providers">This session's registrations.</param>
        /// <param name="mission">The mission ready to attempt its objective.</param>
        /// <returns>The pending attempt, or null to roll normally.</returns>
        internal static Task<MissionAttempt> BeginAsync(
            GameRoot game,
            EncounterProviders providers,
            Mission mission
        )
        {
            if (
                game.Metadata?.IsMultiplayer == true
                || game.GetFactionPlayer(mission.OwnerInstanceID)?.ControllerType
                    != PlayerControllerType.Human
            )
                return null;

            var participants = mission.GetMainParticipants();
            if (participants.Count == 0)
                return null;
            var encounter = new MissionEncounter(
                mission.InstanceID,
                mission.TypeID,
                mission.OwnerInstanceID,
                mission.LocationInstanceID,
                (mission as IEntityTargetingMission)?.TargetEntityInstanceID,
                participants.Select(p => new EncounterUnit(p.InstanceID, p.TypeID))
            );
            var launch = providers.Select<MissionEncounter, MissionObjectiveOutcome>(
                encounter,
                mod => mod.MissionProvider
            );
            if (launch == null)
                return null;
            return providers.BeginAsync(
                launch,
                outcome =>
                {
                    if (outcome == null)
                        return null;
                    if (outcome.SuccessfulParticipantID == null)
                        return new MissionAttempt(null);
                    IMissionParticipant participant = participants.FirstOrDefault(p =>
                        p.InstanceID == outcome.SuccessfulParticipantID
                    );
                    if (
                        participant == null
                        || !mission.GetMainParticipants().Contains(participant)
                        || (
                            mission is ResearchMission or JediTrainingMission
                            && participant is not Officer
                        )
                    )
                        return null;
                    return new MissionAttempt(participant);
                }
            );
        }
    }
}
