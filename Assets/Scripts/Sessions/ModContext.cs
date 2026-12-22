using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Gameplay;
using Rebellion.Util.Logging;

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

        /// <summary>
        /// The active campaign, or null outside a campaign. Available throughout unload callbacks.
        /// </summary>
        public GameRoot Game { get; private set; }

        private readonly List<Action<GameRoot>> _loaded = new();
        private readonly List<Action<GameRoot>> _unloaded = new();
        private readonly List<Func<GameResultBus, IDisposable>> _observers = new();
        private readonly List<IDisposable> _connections = new();
        private bool _initializing;
        private bool _coordinated;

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
        /// Writes an informational message tagged with this mod's manifest ID.
        /// </summary>
        /// <param name="message">The message to log.</param>
        public void Log(string message) => Log(message, GameLogger.LogLevel.Info);

        /// <summary>
        /// Writes a diagnostic tagged with this mod's manifest ID at the specified level.
        /// </summary>
        /// <param name="message">The message to log.</param>
        /// <param name="level">The severity of this message.</param>
        public void Log(string message, GameLogger.LogLevel level) =>
            GameLogger.Log($"[{ID}] {message}", level);

        /// <summary>
        /// Registers a callback during initialization for new, restored and replaced campaigns.
        /// </summary>
        /// <param name="handler">Receives the newly active campaign.</param>
        public void OnGameLoaded(Action<GameRoot> handler)
        {
            CheckRegistration(handler);
            _loaded.Add(handler);
        }

        /// <summary>
        /// Registers a cleanup callback during initialization for each departing campaign.
        /// </summary>
        /// <param name="handler">Receives the outgoing campaign after its observers detach.</param>
        public void OnGameUnloaded(Action<GameRoot> handler)
        {
            CheckRegistration(handler);
            _unloaded.Add(handler);
        }

        /// <summary>
        /// Observes settled results across campaign loads and reconnects.
        /// </summary>
        /// <typeparam name="T">The result type to observe.</typeparam>
        /// <param name="handler">Receives the current campaign and each result.</param>
        public void Observe<T>(Action<GameRoot, T> handler)
            where T : GameResult
        {
            CheckRegistration(handler);
            _observers.Add(bus =>
                bus.ObserveAll(results =>
                {
                    // Mod callbacks consume one result at a time. Share the settled batch across them.
                    for (int i = 0; i < results.Count; i++)
                    {
                        if (results[i] is not T result)
                            continue;
                        try
                        {
                            handler(Game, result);
                        }
                        catch (Exception error)
                        {
                            ReportFailure(typeof(T).Name, error);
                        }
                    }
                })
            );
        }

        /// <summary>
        /// Limits registration to the entry point so reloading cannot multiply callbacks.
        /// </summary>
        /// <param name="mod">The approved mod instance.</param>
        internal void Initialize(IGameMod mod)
        {
            _initializing = true;
            try
            {
                mod.Initialize(this);
            }
            finally
            {
                _initializing = false;
            }
        }

        /// <summary>
        /// Attaches observers to a playable campaign before reporting its arrival.
        /// </summary>
        /// <param name="session">The active session.</param>
        /// <param name="coordinated">Whether failures must abort coordinated gameplay.</param>
        internal void Connect(GameSession session, bool coordinated)
        {
            Game = session.Game;
            _coordinated = coordinated;
            foreach (var observe in _observers)
                _connections.Add(observe(session.Results));
            Notify(_loaded, nameof(OnGameLoaded));
        }

        /// <summary>
        /// Releases the outgoing campaign even when a mod's cleanup fails.
        /// </summary>
        internal void Disconnect()
        {
            if (Game == null)
                return;
            foreach (var connection in _connections)
                connection.Dispose();
            _connections.Clear();
            _coordinated = false;
            try
            {
                Notify(_unloaded, nameof(OnGameUnloaded));
            }
            finally
            {
                Game = null;
            }
        }

        /// <summary>
        /// Rejects callbacks that would miss a connection or be registered more than once.
        /// </summary>
        /// <param name="handler">The requested callback.</param>
        private void CheckRegistration(Delegate handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            if (!_initializing)
                throw new InvalidOperationException(
                    $"[{ID}] Register callbacks during IGameMod.Initialize."
                );
        }

        /// <summary>
        /// Delivers a lifecycle notification in registration order.
        /// </summary>
        /// <param name="handlers">The handlers for this transition.</param>
        /// <param name="name">The callback name for diagnostics.</param>
        private void Notify(List<Action<GameRoot>> handlers, string name)
        {
            foreach (var handler in handlers)
            {
                try
                {
                    handler(Game);
                }
                catch (Exception error)
                {
                    ReportFailure(name, error);
                }
            }
        }

        /// <summary>
        /// Isolates local failures and propagates coordinated failures to the session owner.
        /// </summary>
        /// <param name="name">The failing callback or result type.</param>
        /// <param name="error">The exception raised by the mod.</param>
        private void ReportFailure(string name, Exception error)
        {
            string message = $"[{ID}] {name} failed";
            GameLogger.Log($"{message}: {error}", GameLogger.LogLevel.Error);
            // The session owner may forward the outer message to another player.
            if (_coordinated)
                throw new InvalidOperationException(message, error);
        }
    }
}
