using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Content;
using Rebellion.Game.Results;
using Rebellion.Tactical;
using Rebellion.Tactical.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using Stopwatch = global::System.Diagnostics.Stopwatch;

namespace Rebellion.UI.SceneUI.TacticalCombat
{
    /// <summary>
    /// Translates tactical presentation input into encounter commands and projects live battle state.
    /// </summary>
    public sealed partial class TacticalCombatController : IDisposable
    {
        private readonly TacticalCombatSession _session;
        private readonly Action _detachBriefing;
        private readonly TacticalCombatView _view;
        private readonly Action<TacticalCombatSession> _complete;
        private readonly CancellationTokenSource _cancellation;
        private readonly CancellationToken _lifetime;
        private IReadOnlyList<TacticalCombatGroup> _selectedGroups => _session.Selection.Groups;
        private readonly TacticalCombatHudState _hud = new();
        private readonly bool[] _navigationSelected = new bool[4];
        private readonly bool[] _factionHighlighted = new bool[2];
        public event Action<TacticalCombatControl> MenuControlRequested;
        private ContentAssets _assets;
        private TacticalCombatCutsceneController _cutscenes;
        private TacticalCombatMoviePresentation _moviePresentation;
        private bool _ready;
        private bool _disposed;
        private bool _completing;
        private bool _waitingForMovie;
        private bool _stationControlsVisible;
        private bool _applicationMenuOpen;
        private bool _inspectionKeyHeld;
        private bool _escapeKeyHeld;
        private float _hudRefresh;
        private readonly TacticalCombatInspection _inspection;
        private readonly TacticalCombatRenderSettings _videoSettings;
        private readonly InputManager _inputManager;
        private readonly InputActionMap _tacticalInput;
        private readonly UserInputSettings _inputSettings;
        private readonly ITacticalCombatPresentationDriver _driver;

        /// <summary>
        /// Owns the authored view and its input subscriptions for one isolated battle.
        /// </summary>
        /// <param name="session">The deployed encounter.</param>
        /// <param name="view">The instantiated battle view owned by this controller.</param>
        /// <param name="complete">Commits the completed encounter.</param>
        /// <param name="cancellationToken">The campaign screen lifetime.</param>
        /// <param name="videoSettings">The active video settings, or null to use their authored defaults for an isolated encounter.</param>
        /// <param name="driver">The shared battle's presentation driver, or null for a local encounter.</param>
        /// <param name="inputManager">The shared action maps for camera commands.</param>
        /// <param name="inputSettings">The current camera sensitivity settings.</param>
        /// <param name="uiContext">Resolves campaign ships and their personnel artwork, when available.</param>
        public TacticalCombatController(
            TacticalCombatSession session,
            TacticalCombatView view,
            Action<TacticalCombatSession> complete,
            CancellationToken cancellationToken,
            UserVideoSettings videoSettings = null,
            ITacticalCombatPresentationDriver driver = null,
            InputManager inputManager = null,
            UserInputSettings inputSettings = null,
            UIContext uiContext = null
        )
        {
            this._session = session ?? throw new ArgumentNullException(nameof(session));
            if (driver != null && !ReferenceEquals(driver.Session, session))
                throw new ArgumentException(
                    "The presentation driver belongs to another encounter.",
                    nameof(driver)
                );
            _driver = driver;
            _inputManager = inputManager;
            _tacticalInput = inputManager?.Asset.FindActionMap("Tactical", true);
            _inputSettings = inputSettings ?? new UserInputSettings();
            _inspection = new TacticalCombatInspection(session, view.GetFighterLabel, uiContext);
            _videoSettings = new TacticalCombatRenderSettings(
                videoSettings ?? new UserVideoSettings()
            );
            this._view = view != null ? view : throw new ArgumentNullException(nameof(view));
            this._complete = complete ?? throw new ArgumentNullException(nameof(complete));
            _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _lifetime = _cancellation.Token;
            view.ControlRequested += HandleControl;
            session.Selection.ContextReplaced += HandleContextReplaced;
            session.Selection.StationControlsClosed += HandleStationControlsClosed;
            session.Selection.WithdrawalStarting += _hud.BeginWithdrawal;
            session.Selection.WithdrawalDispatched += _hud.CompleteWithdrawal;
            session.UnitWithdrawn += HandleStationDeparture;
            _stationControlsVisible =
                session.GetSide(session.PlayerSide).FactionIndex == 1
                && session.BattleStation != null;
            _hud.ReplaceContext(session.Selection.Kind);
            view.ViewportClicked += HandleViewportSelection;
            view.ViewportBoxSelected += HandleViewportBoxSelection;
            view.ViewportScrolled += HandleViewportScroll;
            view.ViewportDragged += HandleViewportDrag;
            view.KeyboardRequested += HandleKeyboardEvent;
            view.Renderer.ArrivalPresentationChanged += HandleArrivalStrobe;
            session.ShotFired += HandleShot;
            session.Audio.Playback = PlayNotification;
            _detachBriefing = TacticalCombatBriefingSequence.Attach(session);
            session.ImpactApplied += HandleImpact;
            session.DestructionEffectRequested += HandleDestructionEffect;
            session.SuperlaserFired += HandleSuperlaser;
            session.UnitDestroyed += HandleDestroyed;
            view.SetStatus(GameText.Label("Preparing battle…"));
            view.SetSelection(string.Empty);
            RefreshControls();
        }

        /// <summary>
        /// Loads required battle media before allowing any simulation progress.
        /// </summary>
        /// <param name="models">The application's shared model cache.</param>
        /// <param name="assets">The selected pack's media source.</param>
        /// <param name="getTheme">Resolves Neutral and faction themes by campaign identity.</param>
        /// <param name="planetImagePath">The optional image of the planet hosting the battle.</param>
        /// <returns>The asynchronous preparation operation.</returns>
        public async Task PrepareAsync(
            ContentModelCache models,
            ContentAssets assets,
            Func<string, FactionTheme> getTheme,
            string planetImagePath
        )
        {
            _lifetime.ThrowIfCancellationRequested();
            _assets = assets;
            if (_session.BattleStation != null)
            {
                CombatSide attackRunSide =
                    _session.GetSide(CombatSide.Attacker).FactionIndex == 0
                        ? CombatSide.Attacker
                        : CombatSide.Defender;
                SpaceCombatTheme attackRunTheme = getTheme(
                    _session.GetFactionID(attackRunSide)
                ).SpaceCombat;
                _cutscenes = new TacticalCombatCutsceneController(
                    _session,
                    attackRunTheme,
                    PlayAttackRunMovie,
                    SetMoviePresentation,
                    ReportMovieError,
                    PostMovieCompletion,
                    _driver == null ? null : _driver.AcknowledgeMovie,
                    disableVideos: LaunchArguments.DisableVideos
                );
                if (!LaunchArguments.DisableVideos)
                {
                    _ = assets.GetVideoUrl(attackRunTheme.AttackRunSuccessMoviePath);
                    _ = assets.GetVideoUrl(attackRunTheme.AttackRunFailureMoviePath);
                }
            }
            await Task.WhenAll(
                _session
                    .Audio.GetClipPaths(_session.InstalledWeapons)
                    .Where(path => !string.IsNullOrWhiteSpace(path))
                    .Distinct(StringComparer.Ordinal)
                    .Select(assets.LoadAudioAsync)
            );
            _lifetime.ThrowIfCancellationRequested();
            FactionTheme neutral = getTheme(null);
            _view.PrepareArtwork(
                neutral,
                getTheme(_session.GetFactionID(_session.PlayerSide)),
                assets
            );
            SpaceCombatTheme presentation = neutral.SpaceCombat;
            await _view.Renderer.PrepareAsync(
                _session,
                models,
                assets,
                _lifetime,
                _videoSettings,
                _driver?.ReplicaPlayback,
                presentation,
                planetImagePath
            );
            _lifetime.ThrowIfCancellationRequested();
            Texture2D starfield =
                _videoSettings.ShowStarfield
                && !string.IsNullOrWhiteSpace(presentation?.BackgroundImagePath)
                    ? assets.GetTexture(presentation.BackgroundImagePath)
                    : null;
            if (!_view.Renderer.TrySetShipBackdrop(starfield))
                _view.SetBackgroundTexture(starfield);
            TacticalCombatArrival arrival = _session.WasRestored
                ? null
                : TacticalCombatArrival.CreateFor(
                    _session,
                    _view.Renderer,
                    TacticalCombatRenderer.GetHyperspaceStagger
                );
            if (_driver != null)
                _driver.Prepare(arrival);
            else
            {
                Stopwatch clock = Stopwatch.StartNew();
                _session.ConfigureClockedAdvance(() => unchecked((uint)clock.ElapsedMilliseconds));
                if (arrival != null)
                    _session.BeginArrival(arrival);
            }
            CaptureHeldKeys();
            if (_tacticalInput != null)
            {
                _inputManager.ShortcutInput += HandleTacticalShortcut;
                _tacticalInput.actionTriggered += HandleTacticalRelease;
                if (!_applicationMenuOpen)
                    _tacticalInput.Enable();
            }
            _ready = true;
            RefreshHud();
            RefreshControls();
        }

        /// <summary>
        /// Advances the encounter and projects one screen frame while campaign ticking remains suspended.
        /// </summary>
        /// <param name="elapsedSeconds">The unscaled presentation interval.</param>
        public void Advance(float elapsedSeconds)
        {
            if (_disposed || !_ready)
                return;
            if (_driver != null)
                _driver.Advance(elapsedSeconds);
            else
                _session.AdvanceClocked(elapsedSeconds * 1000);
            if (_disposed)
                return;
            if (_session.IsComplete && !_completing && _driver?.CompletionReady != false)
            {
                _completing = true;
                _complete(_session);
                return;
            }
            bool waiting = _driver != null && _cutscenes?.IsWaitingForPeer == true;
            if (_waitingForMovie != waiting)
            {
                _waitingForMovie = waiting;
                _view.SetStatus(
                    waiting
                        ? GameText.Get(
                            "Tactical.WaitingForOpponent",
                            "Waiting for the other player to finish the cutscene?"
                        )
                        : string.Empty
                );
                RefreshControls();
            }
            if (_session.PendingAttackRunMovie != null)
            {
                _view.CancelViewportSelection();
                _view.Renderer.CancelZoom();
                return;
            }
            Vector2Int size = _view.PixelSize;
            _view.Renderer.Resize(size.x, size.y);
            _view.SetViewportTexture(_view.Renderer.Target);
            AdvanceCameraInput(elapsedSeconds);
            _view.Renderer.AdvanceEffects(elapsedSeconds);
            _view.Renderer.RenderUnits(elapsedSeconds);
            RefreshNavigationSelection();
            _hudRefresh -= elapsedSeconds;
            if (_hudRefresh <= 0)
            {
                RefreshHud();
                RefreshControls();
                _hudRefresh = 0.1f;
            }
        }

        /// <summary>
        /// Cancels pending preparation, removes subscriptions, and destroys the owned authored screen.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_tacticalInput != null)
            {
                _inputManager.ShortcutInput -= HandleTacticalShortcut;
                _tacticalInput.actionTriggered -= HandleTacticalRelease;
                _tacticalInput.Disable();
            }
            _cutscenes?.Dispose();
            _cutscenes = null;
            _moviePresentation?.Dispose();
            _moviePresentation = null;
            _driver?.Dispose();
            _cancellation.Cancel();
            _cancellation.Dispose();
            _view.ControlRequested -= HandleControl;
            _session.Selection.ContextReplaced -= HandleContextReplaced;
            _session.Selection.StationControlsClosed -= HandleStationControlsClosed;
            _session.Selection.WithdrawalStarting -= _hud.BeginWithdrawal;
            _session.Selection.WithdrawalDispatched -= _hud.CompleteWithdrawal;
            _session.UnitWithdrawn -= HandleStationDeparture;
            _view.ViewportClicked -= HandleViewportSelection;
            _view.ViewportBoxSelected -= HandleViewportBoxSelection;
            _view.ViewportScrolled -= HandleViewportScroll;
            _view.ViewportDragged -= HandleViewportDrag;
            _view.KeyboardRequested -= HandleKeyboardEvent;
            _view.Renderer.ArrivalPresentationChanged -= HandleArrivalStrobe;
            _session.ShotFired -= HandleShot;
            _session.Audio.Playback = null;
            _detachBriefing();
            _session.Selection.Dispose();
            _session.Audio.Dispose();
            _session.ImpactApplied -= HandleImpact;
            _session.DestructionEffectRequested -= HandleDestructionEffect;
            _session.SuperlaserFired -= HandleSuperlaser;
            _session.UnitDestroyed -= HandleDestroyed;
            if (_view != null)
                UnityEngine.Object.Destroy(_view.gameObject);
        }
    }
}
