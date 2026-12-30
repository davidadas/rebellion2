namespace Rebellion.Modding
{
    /// <summary>
    /// Resolves manual space battles.
    /// </summary>
    public interface ISpaceCombatProvider
        : IEncounterProvider<SpaceCombatEncounter, SpaceCombatOutcome> { }
}
