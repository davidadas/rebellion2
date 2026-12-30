using Rebellion.Gameplay;

namespace Rebellion.Modding
{
    /// <summary>
    /// Provides the same configured queries as the active campaign's UI.
    /// Resolve individual queries again when a new campaign loads.
    /// </summary>
    public sealed class ModQueries
    {
        private readonly ModContext _context;

        public BombardmentQueries Bombardment =>
            _context.ActiveSession.GetService<BombardmentQueries>();
        public FogOfWarQueries FogOfWar => _context.ActiveSession.GetService<FogOfWarQueries>();
        public HeadquartersQueries Headquarters =>
            _context.ActiveSession.GetService<HeadquartersQueries>();
        public ManufacturingQueries Manufacturing =>
            _context.ActiveSession.GetService<ManufacturingQueries>();
        public MissionQueries Missions => _context.ActiveSession.GetService<MissionQueries>();
        public MovementQueries Movement => _context.ActiveSession.GetService<MovementQueries>();
        public PersonnelQueries Personnel => _context.ActiveSession.GetService<PersonnelQueries>();
        public PlanetaryAssaultQueries PlanetaryAssault =>
            _context.ActiveSession.GetService<PlanetaryAssaultQueries>();
        public PlanetaryControlQueries PlanetaryControl =>
            _context.ActiveSession.GetService<PlanetaryControlQueries>();
        public ResourceProductionQueries ResourceProduction =>
            _context.ActiveSession.GetService<ResourceProductionQueries>();
        public SpaceCombatQueries SpaceCombat =>
            _context.ActiveSession.GetService<SpaceCombatQueries>();
        public VictoryQueries Victory => _context.ActiveSession.GetService<VictoryQueries>();

        /// <summary>
        /// Follows the mod across campaign loads without retaining a previous session.
        /// </summary>
        /// <param name="context">The mod that owns these queries.</param>
        internal ModQueries(ModContext context)
        {
            _context = context;
        }
    }
}
