using System;
using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Video;

/// <summary>
/// Manages the playback lifecycle of cutscenes within the active scene.
///
/// Responsibilities:
/// - Instantiates and controls a <see cref="CutscenePlayer"/>
/// - Ensures only one cutscene plays at a time
/// - Pauses gameplay time and application audio during playback
/// - Restores application state and invokes a completion callback when finished
/// </summary>
public sealed class CutsceneManager : MonoBehaviour
{
    private const float _pausedTimeScale = 0f;
    private const float _runningTimeScale = 1f;

    private static readonly IDisposable _skippedPlayback = new PlaybackOwnership(null, null);
    private static int _presentationCount;

    private bool videosDisabled;
    private GameObject cutscenePrefab;
    private ContentAssets contentAssets;
    private AudioManager audioManager;
    private InputManager _inputManager;
    private IDisposable _shortcutSuppression;
    private EventSystem _suspendedNavigation;

    private CutscenePlayer activePlayer;
    private Coroutine pendingCompletion;
    private object playbackOwner;
    private bool _audioPauseApplied;
    private bool _presentationPauseApplied;
    private bool ownsTimePause;
    private bool previousAudioPause;
    private float previousTimeScale = _runningTimeScale;

    /// <summary>
    /// Gets whether a full-screen movie owns input, including the frame when its player exits.
    /// Direct keyboard polling and selected controls bypass the navigation event switch.
    /// </summary>
    internal static bool HasInputFocus => _presentationCount > 0;

    /// <summary>
    /// Occurs when full-screen video takes ownership of presentation.
    /// </summary>
    internal event Action PlaybackStarting;

    /// <summary>
    /// Occurs when full-screen video releases presentation.
    /// </summary>
    internal event Action PlaybackFinished;

    /// <summary>
    /// Binds the authored player prefab used for cutscene instances.
    /// </summary>
    /// <param name="prefab">The player prefab, omitted when playback is disabled.</param>
    /// <param name="disableVideos">Complete requests without loading or playing video.</param>
    internal void Initialize(GameObject prefab, bool disableVideos = false)
    {
        if (!disableVideos && prefab == null)
            throw new ArgumentNullException(nameof(prefab), "Cutscene prefab is missing.");
        videosDisabled = disableVideos;
        cutscenePrefab = prefab;
    }

    /// <summary>
    /// Binds the application-owned external content assets used for addressed videos.
    /// </summary>
    /// <param name="assets">The active content asset store.</param>
    internal void InitializeContent(ContentAssets assets)
    {
        contentAssets = assets ?? throw new ArgumentNullException(nameof(assets));
    }

    /// <summary>
    /// Binds the application audio settings used by cutscene playback.
    /// </summary>
    /// <param name="manager">The active application audio manager.</param>
    internal void InitializeAudio(AudioManager manager)
    {
        audioManager = manager ?? throw new ArgumentNullException(nameof(manager));
    }

    /// <summary>
    /// Binds the shortcut owner so movie controls cannot also operate the underlying screen.
    /// </summary>
    /// <param name="manager">The application's input manager.</param>
    internal void InitializeInput(InputManager manager)
    {
        _inputManager = manager ?? throw new ArgumentNullException(nameof(manager));
    }

    /// <summary>
    /// Cancels active playback and restores application state on destruction.
    /// </summary>
    private void OnDestroy()
    {
        playbackOwner = null;
        CancelPendingCompletion();
        DestroyActivePlayer();
        RestoreApplicationAudio();
        RestoreTimeScale();
        RestorePresentation();
    }

    /// <summary>
    /// Plays a video from a content address and completes the supplied callback afterward.
    /// </summary>
    /// <param name="clipAddress">The video content address.</param>
    /// <param name="onFinished">The callback invoked after playback completes.</param>
    public void Play(string clipAddress, Action onFinished) =>
        Play(clipAddress, onFinished, CutsceneSkipInput.HoldToSkip);

    /// <summary>
    /// Plays an addressed video with the skip controls selected by the caller.
    /// </summary>
    /// <param name="clipAddress">The video content address.</param>
    /// <param name="onFinished">The callback invoked after playback completes.</param>
    /// <param name="skipInput">How the player may skip this video.</param>
    internal void Play(string clipAddress, Action onFinished, CutsceneSkipInput skipInput)
    {
        CancelPlayback();
        if (videosDisabled || string.IsNullOrWhiteSpace(clipAddress))
        {
            onFinished?.Invoke();
            return;
        }

        if (contentAssets == null)
            throw new InvalidOperationException(
                "CutsceneManager has not been initialized with a content asset store."
            );

        StartPlayback(contentAssets.GetVideoUrl(clipAddress), onFinished, skipInput);
    }

    /// <summary>
    /// Plays an addressed video and returns ownership that cancels only this request.
    /// </summary>
    /// <param name="clipAddress">The required video content address.</param>
    /// <param name="onFinished">Completes the caller's presentation ownership after playback.</param>
    /// <param name="skipInput">The inputs admitted by the video's skip control.</param>
    /// <returns>Ownership that cancels this request without completing it.</returns>
    public IDisposable PlayOwned(
        string clipAddress,
        Action onFinished,
        CutsceneSkipInput skipInput = CutsceneSkipInput.HoldToSkip
    )
    {
        CancelPlayback();
        if (videosDisabled)
        {
            onFinished?.Invoke();
            return _skippedPlayback;
        }
        if (string.IsNullOrWhiteSpace(clipAddress))
            throw new ArgumentException(
                "A video content address is required.",
                nameof(clipAddress)
            );
        if (contentAssets == null)
            throw new InvalidOperationException(
                "CutsceneManager has not been initialized with a content asset store."
            );

        object owner = new();
        playbackOwner = owner;
        try
        {
            StartPlayback(contentAssets.GetVideoUrl(clipAddress), onFinished, skipInput);
            return new PlaybackOwnership(this, owner);
        }
        catch
        {
            CancelOwnedPlayback(owner);
            throw;
        }
    }

    /// <summary>
    /// Plays the specified <see cref="VideoClip"/> and invokes a callback
    /// when playback completes.
    ///
    /// A missing clip or disabled playback completes immediately.
    /// </summary>
    /// <param name="clip">The video clip to play.</param>
    /// <param name="onFinished">
    /// Action invoked after playback completes and gameplay time is restored.
    /// </param>
    public void Play(VideoClip clip, Action onFinished)
    {
        CancelPlayback();
        if (videosDisabled || clip == null)
        {
            onFinished?.Invoke();
            return;
        }

        StartPlayback(clip, onFinished);
    }

    /// <summary>
    /// Creates a player instance and begins playback from an imported video clip.
    /// </summary>
    /// <param name="clip">The imported video clip.</param>
    /// <param name="onFinished">The callback invoked after playback completes.</param>
    private void StartPlayback(VideoClip clip, Action onFinished)
    {
        if (cutscenePrefab == null)
            throw new InvalidOperationException("CutsceneManager has not been initialized.");

        GameObject playerObject = Instantiate(cutscenePrefab);
        CutscenePlayer player = playerObject.GetComponent<CutscenePlayer>();
        if (player == null)
        {
            Destroy(playerObject);
            throw new MissingComponentException(
                $"{cutscenePrefab.name} has no CutscenePlayer component."
            );
        }

        activePlayer = player;
        player.SetVolume(GetVideoVolume());
        try
        {
            PausePresentation();
            PauseApplicationAudio();
            PauseTimeScale();
            player.Play(clip, () => FinishPlayback(player, onFinished));
        }
        catch
        {
            DestroyActivePlayer();
            RestoreApplicationAudio();
            RestoreTimeScale();
            RestorePresentation();
            throw;
        }
    }

    /// <summary>
    /// Creates a player instance and begins playback from a local video URL.
    /// </summary>
    /// <param name="videoUrl">The local video file URL.</param>
    /// <param name="onFinished">The callback invoked after playback completes.</param>
    /// <param name="skipInput">The inputs admitted by the video's skip control.</param>
    private void StartPlayback(string videoUrl, Action onFinished, CutsceneSkipInput skipInput)
    {
        if (cutscenePrefab == null)
            throw new InvalidOperationException("CutsceneManager has not been initialized.");

        GameObject playerObject = Instantiate(cutscenePrefab);
        CutscenePlayer player = playerObject.GetComponent<CutscenePlayer>();
        if (player == null)
        {
            Destroy(playerObject);
            throw new MissingComponentException(
                $"{cutscenePrefab.name} has no CutscenePlayer component."
            );
        }

        activePlayer = player;
        player.SetVolume(GetVideoVolume());
        player.SetSkipInput(skipInput);
        try
        {
            PausePresentation();
            PauseApplicationAudio();
            PauseTimeScale();
            player.Play(videoUrl, () => FinishPlayback(player, onFinished));
        }
        catch
        {
            DestroyActivePlayer();
            RestoreApplicationAudio();
            RestoreTimeScale();
            RestorePresentation();
            throw;
        }
    }

    /// <summary>
    /// Gets the effective volume for a newly created cutscene player.
    /// </summary>
    /// <returns>The master-scaled video volume.</returns>
    private float GetVideoVolume()
    {
        return audioManager?.EffectiveVideoVolume ?? 1f;
    }

    /// <summary>
    /// Restores application state, destroys the active player, and completes the request.
    /// </summary>
    /// <param name="player">The player that completed playback.</param>
    /// <param name="onFinished">The callback supplied with the playback request.</param>
    private void FinishPlayback(CutscenePlayer player, Action onFinished)
    {
        if (activePlayer != player)
            return;

        DestroyActivePlayer();
        RestoreApplicationAudio();
        RestoreTimeScale();

        // Keep input captured until the player is gone. Submit can still run later this frame
        // and restart Credits before its completion callback restores the menu music.
        pendingCompletion = StartCoroutine(CompleteAfterPlayerRelease(onFinished));
    }

    /// <summary>
    /// Releases menu input and completes playback after Unity has destroyed the stopped player.
    /// </summary>
    /// <param name="onFinished">The callback supplied with the playback request.</param>
    /// <returns>An enumerator that waits for the stopped player to be released.</returns>
    private IEnumerator CompleteAfterPlayerRelease(Action onFinished)
    {
        yield return null;
        pendingCompletion = null;
        playbackOwner = null;
        RestorePresentation();
        onFinished?.Invoke();
    }

    /// <summary>
    /// Notifies presentation owners before full-screen video starts.
    /// </summary>
    private void PausePresentation()
    {
        if (_presentationPauseApplied)
            return;

        _presentationPauseApplied = true;
        _presentationCount++;
        _shortcutSuppression = _inputManager?.SuppressApplicationShortcuts();
        // Space also submits the selected menu button. A pointer blocker cannot consume Submit.
        EventSystem events = EventSystem.current;
        if (events && events.sendNavigationEvents)
        {
            _suspendedNavigation = events;
            events.sendNavigationEvents = false;
        }
        PlaybackStarting?.Invoke();
    }

    /// <summary>
    /// Notifies presentation owners after full-screen video ends or is cancelled.
    /// </summary>
    private void RestorePresentation()
    {
        if (!_presentationPauseApplied)
            return;

        _presentationPauseApplied = false;
        _presentationCount--;
        _shortcutSuppression?.Dispose();
        _shortcutSuppression = null;
        if (_suspendedNavigation != null)
            _suspendedNavigation.sendNavigationEvents = true;
        _suspendedNavigation = null;
        PlaybackFinished?.Invoke();
    }

    /// <summary>
    /// Pauses application audio while allowing the cutscene player to remain audible.
    /// </summary>
    private void PauseApplicationAudio()
    {
        if (!_audioPauseApplied)
            previousAudioPause = AudioListener.pause;

        AudioListener.pause = true;
        _audioPauseApplied = true;
    }

    /// <summary>
    /// Restores the audio-listener state that preceded cutscene playback.
    /// </summary>
    private void RestoreApplicationAudio()
    {
        if (!_audioPauseApplied)
            return;

        AudioListener.pause = previousAudioPause;
        _audioPauseApplied = false;
    }

    /// <summary>
    /// Pauses scaled gameplay time for the active cutscene.
    /// </summary>
    private void PauseTimeScale()
    {
        if (!ownsTimePause)
            previousTimeScale = Time.timeScale;

        Time.timeScale = _pausedTimeScale;
        ownsTimePause = true;
    }

    /// <summary>
    /// Restores scaled gameplay time after this manager's pause.
    /// </summary>
    private void RestoreTimeScale()
    {
        if (!ownsTimePause)
            return;

        Time.timeScale = previousTimeScale;
        ownsTimePause = false;
    }

    /// <summary>
    /// Destroys the current player without completing an interrupted request.
    /// </summary>
    private void DestroyActivePlayer()
    {
        if (activePlayer == null)
            return;

        GameObject playerObject = activePlayer.gameObject;
        activePlayer = null;
        if (Application.isPlaying)
            Destroy(playerObject);
        else
            DestroyImmediate(playerObject);
    }

    /// <summary>
    /// Cancels the current playback request without invoking its completion callback.
    /// </summary>
    private void CancelPlayback()
    {
        playbackOwner = null;
        CancelPendingCompletion();
        DestroyActivePlayer();
        RestoreApplicationAudio();
        RestoreTimeScale();
        RestorePresentation();
    }

    /// <summary>
    /// Cancels playback only while its original caller still owns the active request.
    /// </summary>
    /// <param name="owner">The identity captured by the caller's ownership token.</param>
    private void CancelOwnedPlayback(object owner)
    {
        if (ReferenceEquals(playbackOwner, owner))
            CancelPlayback();
    }

    /// <summary>
    /// Releases one caller's playback without affecting a replacement video.
    /// </summary>
    private sealed class PlaybackOwnership : IDisposable
    {
        private CutsceneManager manager;
        private readonly object owner;

        /// <summary>
        /// Captures the manager and request identity being owned.
        /// </summary>
        /// <param name="manager">The manager hosting the request.</param>
        /// <param name="owner">The request identity.</param>
        public PlaybackOwnership(CutsceneManager manager, object owner)
        {
            this.manager = manager;
            this.owner = owner;
        }

        /// <summary>
        /// Cancels the captured request once when it remains active.
        /// </summary>
        public void Dispose()
        {
            CutsceneManager current = manager;
            manager = null;
            current?.CancelOwnedPlayback(owner);
        }
    }

    /// <summary>
    /// Cancels a completion callback that is waiting for the previous player to be released.
    /// </summary>
    private void CancelPendingCompletion()
    {
        if (pendingCompletion == null)
            return;

        StopCoroutine(pendingCompletion);
        pendingCompletion = null;
    }
}
