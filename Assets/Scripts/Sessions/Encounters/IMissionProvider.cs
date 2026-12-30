namespace Rebellion.Modding
{
    /// <summary>
    /// Resolves player mission objectives after interception checks.
    /// </summary>
    public interface IMissionProvider
        : IEncounterProvider<MissionEncounter, MissionObjectiveOutcome> { }
}
