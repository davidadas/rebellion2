using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.Logging;

namespace Rebellion.Modding
{
    /// <summary>
    /// Routes single-player encounters in load order and commits results only on the session thread.
    /// </summary>
    internal sealed class EncounterProviders
    {
        private readonly List<ModContext> _mods = new();
        private CancellationTokenSource _cancellation;
        private Action _complete;
        private Action _abandon;
        private Task _running;
        private bool _committing;

        internal bool HasMissionProvider => _mods.Exists(mod => mod.MissionProvider != null);
        internal bool HasAssaultProvider =>
            _mods.Exists(mod => mod.PlanetaryAssaultProvider != null);
        internal bool HasSpaceProvider => _mods.Exists(mod => mod.SpaceCombatProvider != null);
        internal bool IsPending => _cancellation != null;
        internal bool IsBusy => IsPending || _committing;

        /// <summary>
        /// Connects the providers of a loaded gameplay mod.
        /// </summary>
        /// <param name="mod">The active mod context.</param>
        internal void Connect(ModContext mod) => _mods.Add(mod);

        /// <summary>
        /// Removes an unloaded mod from consideration.
        /// </summary>
        /// <param name="mod">The departing mod context.</param>
        internal void Disconnect(ModContext mod) => _mods.Remove(mod);

        /// <summary>
        /// Finds the first provider that accepts the snapshot without starting it.
        /// </summary>
        /// <typeparam name="TEncounter">The detached encounter snapshot.</typeparam>
        /// <typeparam name="TOutcome">The provider response.</typeparam>
        /// <param name="encounter">The detached encounter.</param>
        /// <param name="select">Selects the relevant mod registration.</param>
        /// <returns>A deferred launch, or null to use the built-in resolver.</returns>
        internal Func<CancellationToken, Task<TOutcome>> Select<TEncounter, TOutcome>(
            TEncounter encounter,
            Func<ModContext, IEncounterProvider<TEncounter, TOutcome>> select
        )
        {
            if (IsPending)
                return null;
            foreach (ModContext mod in _mods)
            {
                var provider = select(mod);
                try
                {
                    if (provider?.CanResolve(encounter) == true)
                        return token => ResolveAsync(mod, provider, encounter, token);
                }
                catch (Exception error)
                {
                    mod.Log(
                        $"Could not check {typeof(TEncounter).Name}: {error}",
                        GameLogger.LogLevel.Error
                    );
                }
            }
            return null;
        }

        /// <summary>
        /// Contains mod failures so a failed launch cannot leave the campaign waiting.
        /// </summary>
        /// <typeparam name="TEncounter">The detached encounter snapshot.</typeparam>
        /// <typeparam name="TOutcome">The provider response.</typeparam>
        /// <param name="mod">The chosen mod.</param>
        /// <param name="provider">Its registered handler.</param>
        /// <param name="encounter">The accepted snapshot.</param>
        /// <param name="token">Session cancellation signal.</param>
        /// <returns>The supplied outcome, or null on failure.</returns>
        private static async Task<TOutcome> ResolveAsync<TEncounter, TOutcome>(
            ModContext mod,
            IEncounterProvider<TEncounter, TOutcome> provider,
            TEncounter encounter,
            CancellationToken token
        )
        {
            try
            {
                return await provider.ResolveAsync(encounter, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return default;
            }
            catch (Exception error)
            {
                mod.Log(
                    $"Could not resolve {typeof(TEncounter).Name}: {error}",
                    GameLogger.LogLevel.Error
                );
                return default;
            }
        }

        /// <summary>
        /// Reserves the session until the next pump that can settle the provider task.
        /// </summary>
        /// <typeparam name="TOutcome">The provider response.</typeparam>
        /// <typeparam name="TResult">The validated campaign result.</typeparam>
        /// <param name="launch">The accepted provider call.</param>
        /// <param name="apply">Validates and commits the outcome, handling null as a cancelled or failed attempt.</param>
        /// <returns>The campaign result, cancelled if this campaign is unloaded.</returns>
        internal Task<TResult> BeginAsync<TOutcome, TResult>(
            Func<CancellationToken, Task<TOutcome>> launch,
            Func<TOutcome, TResult> apply
        )
        {
            if (IsPending)
                throw new InvalidOperationException("Another encounter is in progress.");
            var result = new TaskCompletionSource<TResult>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            _abandon = () => result.TrySetCanceled();
            Task<TOutcome> task = launch(token);
            _running = task;
            _complete = () =>
            {
                try
                {
                    result.SetResult(
                        apply(
                            token.IsCancellationRequested ? default : task.GetAwaiter().GetResult()
                        )
                    );
                }
                catch (Exception error)
                {
                    result.SetException(error);
                    throw;
                }
            };
            return result.Task;
        }

        /// <summary>
        /// Requests fallback even if the external program ignores its token.
        /// </summary>
        internal void Cancel()
        {
            try
            {
                _cancellation?.Cancel();
            }
            catch (AggregateException error)
            {
                GameLogger.Log(
                    $"Encounter cancellation failed: {error}",
                    GameLogger.LogLevel.Error
                );
            }
        }

        /// <summary>
        /// Discards outstanding work without applying it to a replacement graph.
        /// </summary>
        internal void Abandon()
        {
            Cancel();
            _abandon?.Invoke();
            Clear();
        }

        /// <summary>
        /// Commits at most one ready encounter on the owning thread.
        /// </summary>
        internal void Pump()
        {
            if (
                _committing
                || _running == null
                || (!_running.IsCompleted && !_cancellation.IsCancellationRequested)
            )
                return;
            Action complete = _complete;
            Clear();
            _committing = true;
            try
            {
                complete();
            }
            finally
            {
                _committing = false;
            }
        }

        /// <summary>
        /// Releases the current reservation before settlement can start the next encounter.
        /// </summary>
        private void Clear()
        {
            _cancellation?.Dispose();
            _cancellation = null;
            _running = null;
            _complete = null;
            _abandon = null;
        }
    }
}
