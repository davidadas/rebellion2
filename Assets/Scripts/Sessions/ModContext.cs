using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Gameplay;

namespace Rebellion.Modding
{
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
        public void Observe<T>(Action<GameRoot, T> handler)
            where T : GameResult
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            subscriptions.Add(session =>
            {
                var campaign = session.Game;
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
}
