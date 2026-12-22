using Rebellion.Game;

namespace Rebellion.Modding
{
    /// <summary>
    /// The entry point for one gameplay mod. The same instance serves successive campaigns.
    /// </summary>
    public abstract class GameMod
    {
        /// <summary>
        /// The mod's context, available from initialization onward.
        /// </summary>
        public ModContext Context { get; internal set; }

        /// <summary>
        /// Runs once at startup before Harmony patches are applied. Register result observers here.
        /// </summary>
        /// <param name="context">Storage and subscriptions for this mod.</param>
        public virtual void Initialize(ModContext context) { }

        /// <summary>
        /// Runs after observers attach to a new, restored or replaced campaign.
        /// </summary>
        /// <param name="game">The active campaign.</param>
        public virtual void OnGameLoaded(GameRoot game) { }

        /// <summary>
        /// Runs after observers detach and before the context releases the outgoing campaign.
        /// </summary>
        /// <param name="game">The departing campaign.</param>
        public virtual void OnGameUnloaded(GameRoot game) { }
    }
}
