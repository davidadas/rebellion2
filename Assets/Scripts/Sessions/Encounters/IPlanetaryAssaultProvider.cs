namespace Rebellion.Modding
{
    /// <summary>
    /// Resolves player-ordered planetary assaults.
    /// </summary>
    public interface IPlanetaryAssaultProvider
        : IEncounterProvider<PlanetaryAssaultEncounter, PlanetaryAssaultOutcome> { }
}
