using System;
using System.IO;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>
/// Handles playback of a single cutscene instance.
/// This component is intended to be instantiated and managed by
/// <see cref="CutsceneManager"/>.
/// </summary>
public sealed class CutscenePlayer : MonoBehaviour
{
    private const double _firstFrameTimeoutSeconds = 10d;

    [SerializeField]
    private RawImage screen;

    [SerializeField]
    private VideoPlayer videoPlayer;

    [SerializeField]
    private AudioSource audioSource;

    private Action onFinished;
    private bool _isPlaying;
    private double _firstFrameDeadline;
    private Color authoredScreenColor;
    private readonly CutsceneSkipHold _skipHold = new();
    private CutsceneSkipPrompt _skipPrompt;
    private bool _hasFocus;
    private Rect authoredUvRect;
    private LinuxCutsceneDecoder linuxDecoder;
    private Texture2D decodedTexture;

    /// <summary>
    /// Gets the skip policy selected for this playback request.
    /// </summary>
    internal CutsceneSkipInput SkipInput { get; private set; } = CutsceneSkipInput.HoldToSkip;

    /// <summary>
    /// Gets whether a fresh key or pointer press can skip an unrestricted sequence.
    /// </summary>
    internal static bool AnySkipInputPressed =>
        Input.anyKeyDown
        || Input.GetMouseButtonDown(0)
        || Input.GetMouseButtonDown(1)
        || Input.GetKeyDown(KeyCode.Space)
        || Input.GetKeyDown(KeyCode.Escape);

    /// <summary>
    /// Applies the effective volume for video playback.
    /// </summary>
    /// <param name="volume">The master-scaled video volume.</param>
    internal void SetVolume(float volume)
    {
        audioSource.volume = Mathf.Clamp01(volume);
        linuxDecoder?.SetVolume(audioSource.volume);
    }

    /// <summary>
    /// Selects the input gestures admitted while this video's controls own focus.
    /// </summary>
    /// <param name="input">The skip gestures admitted by the caller.</param>
    internal void SetSkipInput(CutsceneSkipInput input)
    {
        SkipInput = input;
        ResetSkip();
    }

    /// <summary>
    /// Configures video playback defaults.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();

        videoPlayer.playOnAwake = false;
        videoPlayer.isLooping = false;
        videoPlayer.errorReceived += HandlePlaybackError;
        audioSource.playOnAwake = false;
        audioSource.ignoreListenerPause = true;
        authoredScreenColor = screen.color;
        authoredUvRect = screen.uvRect;
        BlankScreen();
    }

    /// <summary>
    /// Releases playback callbacks without completing an interrupted request.
    /// </summary>
    private void OnDestroy()
    {
        if (videoPlayer != null)
        {
            videoPlayer.errorReceived -= HandlePlaybackError;
            videoPlayer.loopPointReached -= HandleFinished;
        }

        BlankScreen();
        ReleaseLinuxPlayback();
        onFinished = null;
    }

    /// <summary>
    /// Resets playback state and blocks pointer events from reaching controls behind the movie.
    /// </summary>
    /// <param name="finished">The completion callback for this request.</param>
    private void BeginPlayback(Action finished)
    {
        _isPlaying = true;
        _firstFrameDeadline = Time.unscaledTimeAsDouble + _firstFrameTimeoutSeconds;
        onFinished = finished;
        BlankScreen();
        if (SkipInput != CutsceneSkipInput.AnyInput && TryGetComponent(out Canvas _))
        {
            if (!TryGetComponent(out GraphicRaycaster _))
                gameObject.AddComponent<GraphicRaycaster>();
            if (TryGetComponent(out Image background))
                background.raycastTarget = true;
        }
    }

    /// <summary>
    /// Begins playback of the specified <see cref="VideoClip"/>.
    /// </summary>
    /// <param name="clip">The video clip to play.</param>
    /// <param name="finished">The callback invoked after playback ends or is skipped.</param>
    public void Play(VideoClip clip, Action finished)
    {
        ReleaseLinuxPlayback();
        BeginPlayback(finished);
        WaitForFirstFrame();
        videoPlayer.loopPointReached += HandleFinished;
        videoPlayer.source = VideoSource.VideoClip;
        videoPlayer.clip = clip;

        videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
        videoPlayer.SetTargetAudioSource(0, audioSource);

        videoPlayer.Play();
        audioSource.Play();
    }

    /// <summary>
    /// Begins playback from a local video URL.
    /// </summary>
    /// <param name="videoUrl">The local video file URL.</param>
    /// <param name="finished">The callback invoked after playback ends or is skipped.</param>
    public void Play(string videoUrl, Action finished)
    {
        ReleaseLinuxPlayback();
        if (TryPlayLinuxMp4(videoUrl, finished))
            return;

        ConfigureUrlPlayback(videoUrl, finished);
        videoPlayer.Play();
        audioSource.Play();
    }

    /// <summary>
    /// Starts local MP4 playback through the Linux decoder when available.
    /// </summary>
    /// <param name="videoUrl">The local video file URL.</param>
    /// <param name="finished">The callback invoked after playback ends or is skipped.</param>
    /// <returns>Whether the Linux decoder started playback.</returns>
    private bool TryPlayLinuxMp4(string videoUrl, Action finished)
    {
        if (
            Application.platform != RuntimePlatform.LinuxPlayer
            || !Uri.TryCreate(videoUrl, UriKind.Absolute, out Uri uri)
            || !uri.IsFile
            || !string.Equals(
                Path.GetExtension(uri.LocalPath),
                ".mp4",
                StringComparison.OrdinalIgnoreCase
            )
        )
            return false;

        linuxDecoder = LinuxCutsceneDecoder.TryOpen(videoUrl, audioSource.volume, out string error);
        if (linuxDecoder == null)
        {
            GameLogger.Warning($"Linux cutscene decoder unavailable: {error}", this);
            return false;
        }

        BeginPlayback(finished);
        return true;
    }

    /// <summary>
    /// Configures URL playback without starting the platform video decoder.
    /// </summary>
    /// <param name="videoUrl">The local video file URL.</param>
    /// <param name="finished">The callback invoked after playback ends or is skipped.</param>
    internal void ConfigureUrlPlayback(string videoUrl, Action finished)
    {
        if (string.IsNullOrWhiteSpace(videoUrl))
            throw new ArgumentException("A video URL is required.", nameof(videoUrl));

        BeginPlayback(finished);
        WaitForFirstFrame();
        videoPlayer.loopPointReached += HandleFinished;
        videoPlayer.source = VideoSource.Url;
        videoPlayer.url = videoUrl;

        videoPlayer.audioOutputMode = VideoAudioOutputMode.AudioSource;
        videoPlayer.SetTargetAudioSource(0, audioSource);
    }

    /// <summary>
    /// Allows skipping during startup and releases playback if no picture arrives.
    /// </summary>
    private void Update()
    {
        if (!_isPlaying)
            return;

        if (IsSkipPressed())
        {
            Skip();
            return;
        }

        if (linuxDecoder != null)
            UpdateLinuxPlayback();

        // An audio-only pipeline can keep playing without a decoder error or a video frame.
        if (
            _isPlaying
            && screen.texture == null
            && Time.unscaledTimeAsDouble >= _firstFrameDeadline
        )
            HandlePlaybackError(videoPlayer, "Timed out waiting for the first video frame.");
    }

    /// <summary>
    /// Presents the latest Linux frame or completes playback when the decoder stops.
    /// </summary>
    private void UpdateLinuxPlayback()
    {
        switch (linuxDecoder.Poll(out LinuxCutsceneDecoder.Frame frame))
        {
            case LinuxCutsceneDecoder.PlaybackState.FrameReady:
                UploadLinuxFrame(frame);
                break;
            case LinuxCutsceneDecoder.PlaybackState.Error:
                GameLogger.Warning($"Cutscene playback failed: {linuxDecoder.Error}", this);
                EndCutscene();
                break;
            case LinuxCutsceneDecoder.PlaybackState.Finished:
                EndCutscene();
                break;
        }
    }

    /// <summary>
    /// Uploads a decoded frame and reveals the display when the frame is ready.
    /// </summary>
    /// <param name="frame">The pixels and dimensions supplied by the Linux decoder.</param>
    private void UploadLinuxFrame(LinuxCutsceneDecoder.Frame frame)
    {
        if (
            decodedTexture == null
            || decodedTexture.width != frame.Width
            || decodedTexture.height != frame.Height
        )
        {
            if (decodedTexture != null)
                Destroy(decodedTexture);

            decodedTexture = new Texture2D(frame.Width, frame.Height, TextureFormat.RGBA32, false);
        }

        decodedTexture.LoadRawTextureData(frame.Pixels, frame.ByteCount);
        decodedTexture.Apply(false);
        if (screen.texture == decodedTexture)
            return;

        screen.uvRect = new Rect(
            authoredUvRect.x,
            1f - authoredUvRect.y,
            authoredUvRect.width,
            -authoredUvRect.height
        );
        RevealFrame(decodedTexture);
    }

    /// <summary>
    /// Stops the Linux audio and video pipeline and releases its Unity texture.
    /// </summary>
    private void ReleaseLinuxPlayback()
    {
        linuxDecoder?.Dispose();
        linuxDecoder = null;
        if (decodedTexture == null)
            return;

        Destroy(decodedTexture);
        decodedTexture = null;
    }

    /// <summary>
    /// Stops the active cutscene in response to player input.
    /// </summary>
    public void Skip()
    {
        EndCutscene();
    }

    /// <summary>
    /// Allows one-press startup skips and fresh holds even while waiting for the first frame.
    /// </summary>
    /// <returns>
    /// True if a skip-triggering input was detected; otherwise false.
    /// </returns>
    private bool IsSkipPressed()
    {
        if (SkipInput == CutsceneSkipInput.AnyInput)
            return AnySkipInputPressed;
        if (!_hasFocus)
            return false;

        bool skip = _skipHold.Advance(SkipInput, Time.unscaledTimeAsDouble);
        if (_skipPrompt == null)
        {
            if (_skipHold.Opacity <= 0f)
                return false;
            _skipPrompt = CutsceneSkipPrompt.Create(screen.rectTransform);
        }
        _skipPrompt.Render(_skipHold);
        return skip;
    }

    /// <summary>
    /// Samples initial focus even when a movie starts while the app is in the background.
    /// </summary>
    private void OnEnable()
    {
        _hasFocus = Application.isFocused;
    }

    /// <summary>
    /// Discards unfinished gestures whenever focus changes.
    /// </summary>
    /// <param name="hasFocus">Whether the game now owns input.</param>
    internal void OnApplicationFocus(bool hasFocus)
    {
        _hasFocus = hasFocus;
        ResetSkip();
    }

    /// <summary>
    /// Prevents suspended time from counting toward a skip.
    /// </summary>
    /// <param name="paused">Whether the application has been suspended.</param>
    private void OnApplicationPause(bool paused)
    {
        if (paused)
            ResetSkip();
    }

    /// <summary>
    /// Requires a fresh gesture after the player is re-enabled.
    /// </summary>
    private void OnDisable()
    {
        ResetSkip();
    }

    /// <summary>
    /// Clears any partial hold and dismisses its prompt.
    /// </summary>
    private void ResetSkip()
    {
        _skipHold.Reset();
        if (_skipPrompt != null)
            _skipPrompt.gameObject.SetActive(false);
    }

    /// <summary>
    /// Invoked automatically when the video reaches its end.
    /// </summary>
    /// <param name="vp">The video player that finished playback.</param>
    private void HandleFinished(VideoPlayer vp)
    {
        EndCutscene();
    }

    /// <summary>
    /// Reports decoder failures and releases a cutscene that cannot begin playback.
    /// </summary>
    /// <param name="source">The video player that reported the failure.</param>
    /// <param name="message">The platform decoder's error message.</param>
    private void HandlePlaybackError(VideoPlayer source, string message)
    {
        GameLogger.Warning($"Cutscene playback failed: {message}", source);
        EndCutscene();
    }

    /// <summary>
    /// Reveals the cutscene surface when the current clip produces its first frame.
    /// </summary>
    /// <param name="source">The video player that produced the frame.</param>
    /// <param name="frameIndex">The decoded frame index.</param>
    private void HandleFirstFrameReady(VideoPlayer source, long frameIndex)
    {
        Texture texture = source.texture;
        if (texture == null || texture.height <= 0)
            return;

        RevealFrame(texture);
    }

    /// <summary>
    /// Presents one decoded frame using its native texture and aspect ratio.
    /// </summary>
    /// <param name="texture">The decoder-owned video texture.</param>
    private void RevealFrame(Texture texture)
    {
        videoPlayer.frameReady -= HandleFirstFrameReady;
        videoPlayer.sendFrameReadyEvents = false;
        screen.texture = texture;
        screen.GetComponent<AspectRatioFitter>().aspectRatio =
            (float)texture.width / texture.height;
        screen.color = authoredScreenColor;
    }

    /// <summary>
    /// Stops playback, prevents duplicate termination, and
    /// invokes the completion callback.
    /// </summary>
    private void EndCutscene()
    {
        if (!_isPlaying)
            return;

        _isPlaying = false;

        videoPlayer.loopPointReached -= HandleFinished;
        BlankScreen();
        ReleaseLinuxPlayback();

        videoPlayer.Stop();
        audioSource.Stop();

        Action finished = onFinished;
        onFinished = null;
        finished?.Invoke();
    }

    /// <summary>
    /// Reveals the video when Unity produces its first frame.
    /// </summary>
    private void WaitForFirstFrame()
    {
        videoPlayer.frameReady -= HandleFirstFrameReady;
        videoPlayer.frameReady += HandleFirstFrameReady;
        videoPlayer.sendFrameReadyEvents = true;
    }

    /// <summary>
    /// Blanks the cutscene surface and releases first-frame callbacks.
    /// </summary>
    private void BlankScreen()
    {
        ResetSkip();
        if (screen != null)
        {
            screen.texture = null;
            screen.color = Color.black;
            screen.uvRect = authoredUvRect;
        }
        if (videoPlayer == null)
            return;

        videoPlayer.frameReady -= HandleFirstFrameReady;
        videoPlayer.sendFrameReadyEvents = false;
    }

    /// <summary>
    /// Verifies the authored playback components required by this player.
    /// </summary>
    private void VerifyReferences()
    {
        if (screen == null)
            throw new MissingReferenceException($"{name}/VideoScreenImage is missing.");
        if (videoPlayer == null)
            throw new MissingReferenceException($"{name}/VideoPlayer is missing.");
        if (audioSource == null)
            throw new MissingReferenceException($"{name}/AudioSource is missing.");
    }
}
