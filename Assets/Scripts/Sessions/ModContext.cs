using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Gameplay;
using Rebellion.SceneGraph;

namespace Rebellion.Modding
{
    /// <summary>
    /// Marks the one public entry class in a gameplay mod assembly.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class ModApiAttribute : Attribute
    {
        public int Version { get; }

        /// <summary>
        /// Records the API version used to compile this mod.
        /// </summary>
        /// <param name="version">The required API version.</param>
        public ModApiAttribute(int version) => Version = version;
    }

    /// <summary>
    /// One instance is initialized at startup, before the first campaign.
    /// </summary>
    public interface IGameMod
    {
        /// <summary>
        /// Registers campaign callbacks before attributed Harmony patches are applied.
        /// </summary>
        /// <param name="context">The context granted to this enabled gameplay mod.</param>
        void Initialize(ModContext context);
    }

    /// <summary>
    /// Provides persistent storage and session-scoped gameplay notifications.
    /// </summary>
    public sealed class ModContext
    {
        public const int ApiVersion = 1;
        public string ID { get; }
        public ModData Data { get; }
        private readonly List<Func<GameSession, IDisposable>> subscriptions = new();

        /// <summary>
        /// Grants a mod its own namespace when its code is activated.
        /// </summary>
        /// <param name="mod">The resolved gameplay manifest.</param>
        internal ModContext(ContentModDefinition mod)
        {
            if (mod.ClientOnly)
                throw new InvalidOperationException("Client-only mods cannot run gameplay code.");
            ID = mod.ID;
            Data = new ModData(ID);
        }

        /// <summary>
        /// Observes settled results across campaign loads and reconnects.
        /// </summary>
        /// <typeparam name="T">The result type to observe.</typeparam>
        /// <param name="handler">Receives the current campaign and each result.</param>
        public void Observe<T>(Action<ModCampaign, T> handler)
            where T : GameResult
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            subscriptions.Add(session =>
            {
                var campaign = new ModCampaign(session);
                return session.Results.Observe<T>(results =>
                {
                    foreach (T result in results)
                        handler(campaign, result);
                });
            });
        }

        /// <summary>
        /// Attaches callbacks for the lifetime of one loaded game.
        /// </summary>
        /// <param name="session">The newly connected session.</param>
        /// <param name="disconnect">Cleanup operations invoked on replacement or disposal.</param>
        internal void Connect(GameSession session, List<Action> disconnect)
        {
            foreach (var subscribe in subscriptions)
                disconnect.Add(subscribe(session).Dispose);
        }
    }

    /// <summary>
    /// Exposes campaign operations within a gameplay callback.
    /// </summary>
    public sealed class ModCampaign
    {
        private readonly GameSession session;
        public GameRoot Game { get; }

        /// <summary>
        /// Binds the callback to a single campaign.
        /// </summary>
        /// <param name="session">The active game session.</param>
        internal ModCampaign(GameSession session)
        {
            this.session = session;
            Game = session.Game;
        }

        /// <summary>
        /// Looks up an active scene object.
        /// </summary>
        /// <typeparam name="T">The expected node type.</typeparam>
        /// <param name="id">The instance identifier in this campaign.</param>
        /// <returns>The matching node, or null.</returns>
        public T Find<T>(string id)
            where T : class, ISceneNode => Game.GetSceneNodeByInstanceID<T>(id);

        /// <summary>
        /// Requests a deterministic group move using the campaign movement rules.
        /// </summary>
        /// <param name="units">The selected nodes.</param>
        /// <param name="destination">The receiving location.</param>
        /// <param name="ownerID">The controlling faction.</param>
        /// <returns>Whether the move was accepted.</returns>
        public bool TryMove(
            IReadOnlyList<ISceneNode> units,
            ContainerNode destination,
            string ownerID
        ) =>
            ReferenceEquals(session.Game, Game)
            && session.GetService<MovementCommands>().TryRequestMove(units, destination, ownerID);
    }
}
