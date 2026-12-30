using System;
using System.Collections.Generic;
using Rebellion.Game;
using Rebellion.Game.Results;
using Rebellion.Gameplay;
using Rebellion.Util.Logging;

namespace Rebellion.Modding
{
    /// <summary>
    /// Provides persistent storage and session-scoped gameplay notifications.
    /// </summary>
    public sealed class ModContext
    {
        public string ID { get; }
        public ModData Data { get; }

        /// <summary>
        /// Gameplay queries available from OnGameLoaded until campaign unloading begins.
        /// </summary>
        public ModQueries Queries { get; }

        /// <summary>
        /// The active campaign, or null outside a campaign. Available throughout unload callbacks.
        /// </summary>
        public GameRoot Game { get; private set; }

        internal GameSession ActiveSession =>
            _session != null && ReferenceEquals(_session.Game, Game)
                ? _session
                : throw new InvalidOperationException(
                    $"[{ID}] Queries require an active campaign."
                );

        private readonly List<Action<IReadOnlyList<GameResult>>> _observers = new();
        private readonly List<IDisposable> _connections = new();
        private GameMod _mod;
        private GameSession _session;
        private bool _initializing;
        private bool _coordinated;

        internal ISpaceCombatProvider SpaceCombatProvider { get; private set; }

        internal IPlanetaryAssaultProvider PlanetaryAssaultProvider { get; private set; }

        internal IMissionProvider MissionProvider { get; private set; }

        /// <summary>
        /// Registers this mod's single-player space combat provider during initialization.
        /// </summary>
        /// <param name="provider">The provider to offer encounters to in load order.</param>
        public void RegisterSpaceCombatProvider(ISpaceCombatProvider provider)
        {
            if (!_initializing || SpaceCombatProvider != null)
                throw new InvalidOperationException(
                    $"[{ID}] Register one SpaceCombat provider during GameMod.Initialize."
                );
            SpaceCombatProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        /// <summary>
        /// Registers this mod's single-player planetary assault provider during initialization.
        /// </summary>
        /// <param name="provider">The provider to offer encounters to in load order.</param>
        public void RegisterPlanetaryAssaultProvider(IPlanetaryAssaultProvider provider)
        {
            if (!_initializing || PlanetaryAssaultProvider != null)
                throw new InvalidOperationException(
                    $"[{ID}] Register one PlanetaryAssault provider during GameMod.Initialize."
                );
            PlanetaryAssaultProvider =
                provider ?? throw new ArgumentNullException(nameof(provider));
        }

        /// <summary>
        /// Registers this mod's single-player mission provider during initialization.
        /// </summary>
        /// <param name="provider">The provider to offer encounters to in load order.</param>
        public void RegisterMissionProvider(IMissionProvider provider)
        {
            if (!_initializing || MissionProvider != null)
                throw new InvalidOperationException(
                    $"[{ID}] Register one Mission provider during GameMod.Initialize."
                );
            MissionProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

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
            Queries = new ModQueries(this);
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
        /// Observes settled results across campaign loads and reconnects.
        /// </summary>
        /// <typeparam name="T">The result type to observe.</typeparam>
        /// <param name="handler">Receives the current campaign and each result.</param>
        public void Observe<T>(Action<GameRoot, T> handler)
            where T : GameResult
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));
            if (!_initializing)
                throw new InvalidOperationException(
                    $"[{ID}] Register observers during GameMod.Initialize."
                );
            _observers.Add(results =>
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
            });
        }

        /// <summary>
        /// Limits registration to the entry point so reloading cannot multiply callbacks.
        /// </summary>
        /// <param name="mod">The approved mod instance.</param>
        internal void Initialize(GameMod mod)
        {
            _mod = mod;
            mod.Context = this;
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
        /// <param name="restored">Settled results from reconstruction, delivered only to mod observers.</param>
        internal void Connect(
            GameSession session,
            bool coordinated,
            IReadOnlyList<GameResult> restored = null
        )
        {
            _session = session;
            Game = session.Game;
            _coordinated = coordinated;
            if (
                !coordinated
                && Game.Metadata?.IsMultiplayer != true
                && (
                    SpaceCombatProvider != null
                    || PlanetaryAssaultProvider != null
                    || MissionProvider != null
                )
            )
                session.Encounters.Connect(this);
            foreach (var observe in _observers)
                _connections.Add(session.Results.ObserveAll(observe));
            try
            {
                _mod.OnGameLoaded(Game);
            }
            catch (Exception error)
            {
                ReportFailure(nameof(GameMod.OnGameLoaded), error);
            }
            if (restored is { Count: > 0 })
                foreach (var observe in _observers)
                    observe(restored);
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
            _session.Encounters.Disconnect(this);
            _session = null;
            _coordinated = false;
            try
            {
                _mod.OnGameUnloaded(Game);
            }
            catch (Exception error)
            {
                ReportFailure(nameof(GameMod.OnGameUnloaded), error);
            }
            finally
            {
                Game = null;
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
