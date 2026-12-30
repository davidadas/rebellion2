using System;
using System.IO;
using Rebellion.Content;
using Rebellion.Game.Combat;
using Rebellion.Tactical;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Owns battle-station movies, their presentation visibility, and completion acknowledgements.
    /// </summary>
    public sealed class TacticalCombatCutsceneController : IDisposable
    {
        private readonly TacticalCombatSession session;
        private readonly SpaceCombatTheme _theme;
        private readonly Func<string, Action, IDisposable> play;
        private readonly Action<bool> setPresentationActive;
        private readonly Action<Exception> reportPlaybackError;
        private readonly Action<Action> postCompletion;
        private readonly Action<TacticalCombatMovieRequest> completeMovie;
        private TacticalCombatMovieRequest activeRequest;
        private TacticalCombatMovieRequest acknowledgedRequest;
        private IDisposable activePlayback;
        private readonly bool disableVideos;
        private bool disposed;
        public bool IsPlaying => activeRequest != null;
        public bool IsWaitingForPeer =>
            acknowledgedRequest != null
            && ReferenceEquals(acknowledgedRequest, session.PendingAttackRunMovie);

        /// <summary>
        /// Binds required movie addresses and the playback ownership supplied by the active scene.
        /// </summary>
        /// <param name="session">The battle whose movie pauses are acknowledged.</param>
        /// <param name="theme">The attack-run faction theme supplying the movie paths.</param>
        /// <param name="play">Begins scoped playback and invokes its completion callback afterward.</param>
        /// <param name="setPresentationActive">Hides or restores the battle while video owns focus.</param>
        /// <param name="reportPlaybackError">Reports a playback failure before its deferred acknowledgement.</param>
        /// <param name="postCompletion">Posts failure acknowledgement after the current command finishes.</param>
        /// <param name="completeMovie">Acknowledges shared playback, or null to release a local movie directly.</param>
        /// <param name="disableVideos">Acknowledge movies without taking focus or opening a player.</param>
        public TacticalCombatCutsceneController(
            TacticalCombatSession session,
            SpaceCombatTheme theme,
            Func<string, Action, IDisposable> play,
            Action<bool> setPresentationActive,
            Action<Exception> reportPlaybackError,
            Action<Action> postCompletion,
            Action<TacticalCombatMovieRequest> completeMovie = null,
            bool disableVideos = false
        )
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            _theme = theme;
            this.play = play ?? throw new ArgumentNullException(nameof(play));
            this.setPresentationActive =
                setPresentationActive
                ?? throw new ArgumentNullException(nameof(setPresentationActive));
            this.reportPlaybackError =
                reportPlaybackError ?? throw new ArgumentNullException(nameof(reportPlaybackError));
            this.postCompletion =
                postCompletion ?? throw new ArgumentNullException(nameof(postCompletion));
            this.completeMovie = completeMovie ?? CompleteLocalMovie;
            this.disableVideos = disableVideos;
            if (
                !disableVideos
                && session.BattleStation != null
                && (
                    string.IsNullOrWhiteSpace(theme?.AttackRunSuccessMoviePath)
                    || string.IsNullOrWhiteSpace(theme?.AttackRunFailureMoviePath)
                )
            )
                throw new InvalidDataException(
                    "Tactical combat requires success and failure movie addresses for battle-station attacks."
                );
            session.AttackRunMovieRequested += HandleMovie;
        }

        /// <summary>
        /// Cancels this controller's video and releases its simulation and presentation ownership.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            session.AttackRunMovieRequested -= HandleMovie;
            if (activeRequest != null)
                FinishMovie(activeRequest);
        }

        /// <summary>
        /// Starts the selected outcome movie while the attack's conclusion finishes synchronously.
        /// </summary>
        /// <param name="request">The simulation pause and terminal attack state being presented.</param>
        private void HandleMovie(TacticalCombatMovieRequest request)
        {
            if (disableVideos)
            {
                AcknowledgeMovie(request);
                return;
            }

            if (activeRequest != null)
                FinishMovie(activeRequest);
            activeRequest = request;
            setPresentationActive(true);
            try
            {
                string path =
                    request.AttackRun.State == TacticalCombatAttackRunState.Succeeded
                        ? _theme.AttackRunSuccessMoviePath
                        : _theme.AttackRunFailureMoviePath;
                IDisposable playback = play(path, () => FinishMovie(request));
                if (ReferenceEquals(activeRequest, request))
                    activePlayback = playback;
                else
                    playback?.Dispose();
            }
            catch (Exception exception)
            {
                reportPlaybackError(exception);
                postCompletion(() => FinishMovie(request));
            }
        }

        /// <summary>
        /// Restores the battle only when the callback still owns the active movie.
        /// </summary>
        /// <param name="request">The movie that completed or was cancelled.</param>
        private void FinishMovie(TacticalCombatMovieRequest request)
        {
            if (!ReferenceEquals(activeRequest, request))
                return;
            activeRequest = null;
            IDisposable playback = activePlayback;
            activePlayback = null;
            playback?.Dispose();
            AcknowledgeMovie(request);
            setPresentationActive(false);
        }

        /// <summary>
        /// Distinguishes a locally finished movie from one the guest has yet to present.
        /// </summary>
        /// <param name="request">The exact movie completed or skipped on this machine.</param>
        private void AcknowledgeMovie(TacticalCombatMovieRequest request)
        {
            completeMovie(request);
            acknowledgedRequest = ReferenceEquals(session.PendingAttackRunMovie, request)
                ? request
                : null;
        }

        /// <summary>
        /// Releases the pause belonging to a locally owned movie.
        /// </summary>
        /// <param name="request">The completed movie's ownership token.</param>
        private static void CompleteLocalMovie(TacticalCombatMovieRequest request) =>
            request.Complete();
    }
}
