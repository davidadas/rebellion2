using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.Logging;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Presents advisor idle frames and queued animations and emits semantic advisor input requests.
/// </summary>
public sealed class StrategyAdvisorView : MonoBehaviour
{
    private const float _delayToleranceSeconds = 0.0001f;

    [SerializeField]
    private RawImage protocolImage;

    [SerializeField]
    private RawImage droidImage;

    [SerializeField]
    private UIRaycastArea protocolInput;

    [SerializeField]
    private UIRaycastArea droidInput;

    /// <summary>
    /// Occurs when the view is destroyed.
    /// </summary>
    public event Action<StrategyAdvisorView> Destroyed;

    /// <summary>
    /// Occurs when the droid is clicked.
    /// </summary>
    public event Action DroidClicked;

    /// <summary>
    /// Occurs when a droid context request is raised.
    /// </summary>
    public event Action<int, int> DroidContextRequested;

    /// <summary>
    /// Occurs when playback starts.
    /// </summary>
    public event Action<StrategyAdvisorAnimationViewData> PlaybackStarted;

    /// <summary>
    /// Occurs after the active playback queue finishes.
    /// </summary>
    public event Action PlaybackCompleted;

    /// <summary>
    /// Occurs when a protocol context request is raised.
    /// </summary>
    public event Action<int, int> ProtocolContextRequested;

    private readonly Queue<StrategyAdvisorAnimationViewData> playbackQueue =
        new Queue<StrategyAdvisorAnimationViewData>();

    private StrategyAdvisorModel protocolModel;
    private StrategyAdvisorModel droidModel;
    private StrategyAdvisorModel activeModel;
    private AudioPlaybackHandle activeVoice;
    private ContentAssets portraitAssets;
    private StrategyAdvisorViewData presentation;
    private StrategyAdvisorAnimationViewData activeAnimation;
    private StrategyAdvisorPlaybackClock playbackClock;
    private int modelRevision;
    private int activeFrameIndex;
    private float delayRemainingSeconds;
    private float frameElapsedSeconds;
    private float playbackElapsedSeconds;
    private bool animationStarted;
    private bool framesCompleted;
    private bool eventsBound;
    private bool playbackPaused;
    private bool preparingModels;

    /// <summary>
    /// Cutscenes pause application audio independently of the briefing's own pause.
    /// </summary>
    private bool IsPlaybackPaused => playbackPaused || AudioListener.pause;

    /// <summary>
    /// The cue that has started and still owns the current playback.
    /// </summary>
    internal StrategyAdvisorAnimationViewData PlayingAnimation =>
        animationStarted ? activeAnimation : null;

    /// <summary>
    /// Tracks the voice so a completion callback cannot cut it off.
    /// </summary>
    /// <param name="voice">The controller's handle for this cue.</param>
    internal void WaitForVoice(AudioPlaybackHandle voice)
    {
        activeVoice = voice;
    }

    /// <summary>
    /// Validates authored references and subscribes advisor inputs when Unity creates the view.
    /// </summary>
    private void Awake()
    {
        VerifyReferences();
        BindEvents();
    }

    /// <summary>
    /// Advances local advisor animation timing using unscaled frame time.
    /// </summary>
    private void Update()
    {
        float delta = Time.unscaledDeltaTime;
        if (activeAnimation != null && !IsPlaybackPaused)
            delta = playbackClock.Step(Time.frameCount, Time.realtimeSinceStartupAsDouble, delta);
        AdvanceAnimation(delta);
    }

    /// <summary>
    /// Releases authored input subscriptions and informs the feature controller of destruction.
    /// </summary>
    private void OnDestroy()
    {
        UnbindEvents();
        modelRevision++;
        ReleaseModels();
        Destroyed?.Invoke(this);
    }

    /// <summary>
    /// Loads both configured roles and queues incoming cues until the pair is ready.
    /// </summary>
    /// <param name="theme">The current faction's presentation.</param>
    /// <param name="cache">The model cache for the active content pack.</param>
    /// <param name="assets">The portrait artwork source.</param>
    /// <param name="cancellationToken">Cancels loading when the strategy view is closed.</param>
    /// <returns>A task that completes once both roles are ready to play.</returns>
    internal async Task PrepareModelsAsync(
        StrategyAdvisorTheme theme,
        ContentModelCache cache,
        ContentAssets assets,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Transform parent = transform;
        int revision = ++modelRevision;
        ClearPlayback();
        ReleaseModels();
        portraitAssets = assets;
        preparingModels = true;
        StrategyAdvisorModel protocol = null;
        StrategyAdvisorModel droid = null;
        try
        {
            protocol = await LoadRoleAsync(theme, false, cache, assets, parent, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (revision != modelRevision || parent == null)
                return;

            droid = await LoadRoleAsync(theme, true, cache, assets, parent, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (revision != modelRevision || parent == null)
                return;

            protocolModel = protocol;
            droidModel = droid;
            protocol = null;
            droid = null;
        }
        finally
        {
            protocol?.Dispose();
            droid?.Dispose();
            if (revision == modelRevision)
                preparingModels = false;
        }

        if (presentation?.Visible == true)
        {
            SetIdleFrame(false);
            SetIdleFrame(true);
        }
        StartNextAnimation();
    }

    /// <summary>
    /// Loads one role independently so missing or incompatible artwork cannot disable its partner.
    /// </summary>
    /// <param name="theme">The requested faction's portrait settings.</param>
    /// <param name="droid">Whether to load the alert role.</param>
    /// <param name="cache">The pack's model cache.</param>
    /// <param name="assets">The pack's artwork.</param>
    /// <param name="parent">The owner of this instance.</param>
    /// <param name="cancellationToken">Cancels a departing presentation.</param>
    /// <returns>The prepared role, or null to keep using its image presentation.</returns>
    private static async Task<StrategyAdvisorModel> LoadRoleAsync(
        StrategyAdvisorTheme theme,
        bool droid,
        ContentModelCache cache,
        ContentAssets assets,
        Transform parent,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await StrategyAdvisorModel.LoadAsync(
                theme,
                droid,
                cache,
                assets,
                parent,
                cancellationToken
            );
        }
        catch (Exception exception)
            when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = droid ? theme?.DroidModelPath : theme?.ProtocolModelPath;
            GameLogger.Warning(
                $"Cannot load advisor model '{path}'. Using portrait artwork. {exception.Message}"
            );
            return null;
        }
    }

    /// <summary>
    /// Distinguishes a failed lookup in the active pack from a frame that may still arrive.
    /// </summary>
    /// <param name="path">The requested frame address.</param>
    /// <returns>Whether the content loader recorded an unavailable frame.</returns>
    internal bool IsFrameUnavailable(string path) =>
        portraitAssets?.IsTextureUnavailable(path) == true;

    /// <summary>
    /// Returns both portrait targets and their hidden model instances to the renderer.
    /// </summary>
    private void ReleaseModels()
    {
        protocolModel?.Dispose();
        droidModel?.Dispose();
        protocolModel = null;
        droidModel = null;
        portraitAssets = null;
    }

    /// <summary>
    /// Applies advisor idle presentation and clears playback from the previous theme.
    /// </summary>
    /// <param name="data">The advisor presentation snapshot.</param>
    public void Render(StrategyAdvisorViewData data)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));

        VerifyReferences();
        ClearPlayback();
        presentation = data;
        if (!data.Visible)
        {
            SetImage(protocolImage, null);
            SetImage(droidImage, null);
            protocolInput.gameObject.SetActive(false);
            droidInput.gameObject.SetActive(false);
            return;
        }

        SetSourceRect(protocolImage.rectTransform, data.ProtocolBounds);
        SetSourceRect(droidImage.rectTransform, data.DroidBounds);
        protocolInput.Render(data.ProtocolBounds);
        droidInput.Render(data.DroidBounds);
        SetIdleFrame(false);
        SetIdleFrame(true);
    }

    /// <summary>
    /// Applies newly loaded idle frames without interrupting active or queued playback.
    /// </summary>
    /// <param name="protocolIdleTexture">The available protocol advisor idle frame.</param>
    /// <param name="droidIdleTexture">The available droid advisor idle frame.</param>
    internal void RefreshIdleFrames(Texture2D protocolIdleTexture, Texture2D droidIdleTexture)
    {
        if (presentation?.Visible != true)
            return;

        presentation = new StrategyAdvisorViewData(
            true,
            protocolIdleTexture ?? presentation.ProtocolIdleTexture,
            droidIdleTexture ?? presentation.DroidIdleTexture,
            presentation.ProtocolBounds,
            presentation.DroidBounds,
            presentation.FrameIntervalSeconds
        );

        bool animatingDroid = activeAnimation?.UsesDroid == true;
        bool animatingProtocol = activeAnimation?.UsesDroid == false;
        if (!animatingProtocol && protocolModel == null)
            SetIdleFrame(false);
        if (!animatingDroid && droidModel == null)
            SetIdleFrame(true);
    }

    /// <summary>
    /// Queues a complete ordered advisor playback batch and starts it when the view is idle.
    /// </summary>
    /// <param name="animations">The animations in playback order.</param>
    public void EnqueuePlaybacks(IReadOnlyList<StrategyAdvisorAnimationViewData> animations)
    {
        if (animations == null)
            return;

        for (int i = 0; i < animations.Count; i++)
        {
            StrategyAdvisorAnimationViewData animation = animations[i];
            if (animation?.FrameCount > 0)
                playbackQueue.Enqueue(animation);
        }

        StartNextAnimation();
    }

    /// <summary>
    /// Cancels active and queued advisor animation and restores the idle presentation.
    /// </summary>
    public void CancelPlayback() => CancelPlayback(false);

    /// <summary>
    /// Cancels a cue without resuming a paused presentation while the next segment is queued.
    /// </summary>
    /// <param name="preservePause">Keep the current portrait and pause state during replacement.</param>
    internal void CancelPlayback(bool preservePause)
    {
        bool hold = preservePause && playbackPaused;
        bool hadPlayback = activeAnimation != null || playbackQueue.Count > 0;
        ClearPlayback();
        playbackPaused = hold;
        if (!hold)
        {
            SetIdleFrame(false);
            SetIdleFrame(true);
        }
        if (hadPlayback)
            PlaybackCompleted?.Invoke();
    }

    /// <summary>
    /// Pauses animation and delay advancement without discarding playback state.
    /// </summary>
    public void PausePlayback()
    {
        playbackPaused = true;
    }

    /// <summary>
    /// Resumes animation and delay advancement from the paused position.
    /// </summary>
    public void ResumePlayback()
    {
        if (playbackPaused && activeAnimation != null)
            playbackClock.Start(Time.frameCount, Time.realtimeSinceStartupAsDouble);
        playbackPaused = false;
        StartNextAnimation();
    }

    /// <summary>
    /// Advances playback by an explicit unscaled duration for runtime and deterministic tests.
    /// </summary>
    /// <param name="elapsedSeconds">The unscaled elapsed duration.</param>
    internal void AdvanceAnimation(float elapsedSeconds)
    {
        if (presentation == null || !float.IsFinite(elapsedSeconds) || elapsedSeconds <= 0f)
            return;

        if (IsPlaybackPaused)
        {
            protocolModel?.Settle(0f);
            droidModel?.Settle(0f);
            return;
        }

        if (!animationStarted || activeModel != protocolModel)
            protocolModel?.Settle(elapsedSeconds);
        if (!animationStarted || activeModel != droidModel)
            droidModel?.Settle(elapsedSeconds);
        if (activeAnimation == null)
        {
            if (playbackQueue.Count > 0)
                StartNextAnimation();
            return;
        }

        if (!animationStarted)
        {
            delayRemainingSeconds -= elapsedSeconds;
            if (delayRemainingSeconds > _delayToleranceSeconds)
                return;

            elapsedSeconds = Mathf.Max(0f, -delayRemainingSeconds);
            var starting = activeAnimation;
            BeginAnimation();
            if (IsPlaybackPaused || !ReferenceEquals(activeAnimation, starting))
                return;
            // The voice was requested just now. Time before that request cannot advance it.
            if (!string.IsNullOrEmpty(starting.AudioPath))
            {
                playbackClock.Start(Time.frameCount, Time.realtimeSinceStartupAsDouble);
                return;
            }
        }

        playbackElapsedSeconds += elapsedSeconds;
        float interval = presentation.FrameIntervalSeconds;
        float duration = activeAnimation.FrameCount * interval;
        if (!float.IsFinite(duration) || interval <= 0f)
        {
            TryFinishAnimation();
            return;
        }
        if (activeAnimation.Frames.Count == 0)
        {
            float lastPose = (activeAnimation.FrameCount - 1) * interval;
            activeModel?.Sample(Mathf.Min(playbackElapsedSeconds, lastPose), elapsedSeconds);
            if (playbackElapsedSeconds >= duration)
                TryFinishAnimation();
            return;
        }

        if (framesCompleted)
        {
            TryFinishAnimation();
            return;
        }

        frameElapsedSeconds += elapsedSeconds;
        while (activeAnimation != null && frameElapsedSeconds >= presentation.FrameIntervalSeconds)
        {
            frameElapsedSeconds -= presentation.FrameIntervalSeconds;
            activeFrameIndex++;
            if (activeFrameIndex >= activeAnimation.Frames.Count)
            {
                framesCompleted = true;
                activeFrameIndex = activeAnimation.Frames.Count - 1;
                TryFinishAnimation();
                return;
            }

            SetActiveFrame();
        }
    }

    /// <summary>
    /// Subscribes authored advisor hit areas exactly once.
    /// </summary>
    private void BindEvents()
    {
        if (eventsBound)
            return;

        protocolInput.ContextRequested += HandleProtocolContextRequested;
        droidInput.Clicked += HandleDroidClicked;
        droidInput.ContextRequested += HandleDroidContextRequested;
        eventsBound = true;
    }

    /// <summary>
    /// Releases subscriptions to the authored advisor hit areas.
    /// </summary>
    private void UnbindEvents()
    {
        if (!eventsBound)
            return;

        protocolInput.ContextRequested -= HandleProtocolContextRequested;
        droidInput.Clicked -= HandleDroidClicked;
        droidInput.ContextRequested -= HandleDroidContextRequested;
        eventsBound = false;
    }

    /// <summary>
    /// Begins the next queued animation without disturbing an active animation.
    /// </summary>
    private void StartNextAnimation()
    {
        if (
            IsPlaybackPaused
            || preparingModels
            || activeAnimation != null
            || playbackQueue.Count == 0
            || presentation == null
        )
            return;

        StrategyAdvisorAnimationViewData next = playbackQueue.Dequeue();
        if (next.ModelClip != null)
        {
            StrategyAdvisorModel role = next.UsesDroid ? droidModel : protocolModel;
            if (role?.HasClip(next.ModelClip) == true)
                activeModel = role;
            else
            {
                string missing = next.ModelClip;
                next = next.ResolveMissingClip();
                if (next.Frames.Count == 0)
                    GameLogger.Warning(
                        $"Advisor clip '{missing}' has no matching artwork. Holding the idle portrait."
                    );
            }
        }
        activeAnimation = next;
        playbackClock.Start(Time.frameCount, Time.realtimeSinceStartupAsDouble);
        activeFrameIndex = 0;
        delayRemainingSeconds = activeAnimation.DelayBeforeSeconds;
        frameElapsedSeconds = 0f;
        playbackElapsedSeconds = 0f;
        animationStarted = false;
        framesCompleted = false;
        if (delayRemainingSeconds <= 0f)
            BeginAnimation();
    }

    /// <summary>
    /// Presents the first frame and emits playback only after the configured delay elapses.
    /// </summary>
    private void BeginAnimation()
    {
        animationStarted = true;
        delayRemainingSeconds = 0f;
        if (activeAnimation.UsesDroid)
            SetIdleFrame(false);
        if (activeModel != null)
        {
            activeModel.Begin(activeAnimation.ModelClip);
            activeModel.Sample(0f, 0f);
            SetImage(activeAnimation.UsesDroid ? droidImage : protocolImage, activeModel.Portrait);
        }
        else if (activeAnimation.Frames.Count == 0)
            SetIdleFrame(activeAnimation.UsesDroid);
        else
            SetActiveFrame();

        PlaybackStarted?.Invoke(activeAnimation);
    }

    /// <summary>
    /// Applies the current active animation frame to its advisor image.
    /// </summary>
    private void SetActiveFrame()
    {
        RawImage image = activeAnimation.UsesDroid ? droidImage : protocolImage;
        SetImage(image, activeAnimation.Frames[activeFrameIndex]);
    }

    /// <summary>
    /// Advances queued responses on their authored clock and guards the final voice before handoff.
    /// </summary>
    private void TryFinishAnimation()
    {
        if (playbackElapsedSeconds < activeAnimation.MinimumPlaybackSeconds)
            return;

        // A queued response leaves the preceding sound playing. Completing the batch can
        // stop it when the next briefing segment takes over. Uncached voices have no timer.
        if (
            activeVoice?.IsActive == true
            && (playbackQueue.Count == 0 || activeAnimation.MinimumPlaybackSeconds == 0f)
        )
            return;

        if (!activeAnimation.HoldFinalFrame)
            SetIdleFrame(activeAnimation.UsesDroid);
        ClearActiveAnimation();
        if (playbackQueue.Count == 0)
            PlaybackCompleted?.Invoke();
        else
            StartNextAnimation();
    }

    /// <summary>
    /// Restores one advisor image to its configured idle frame.
    /// </summary>
    /// <param name="droid">Whether to restore the droid rather than the protocol advisor.</param>
    private void SetIdleFrame(bool droid)
    {
        if (presentation == null)
            return;

        RawImage image = droid ? droidImage : protocolImage;
        StrategyAdvisorModel model = droid ? droidModel : protocolModel;
        if (model != null)
        {
            model.ShowIdle();
            SetImage(image, model.Portrait);
            return;
        }

        SetImage(image, droid ? presentation.DroidIdleTexture : presentation.ProtocolIdleTexture);
    }

    /// <summary>
    /// Clears all local animation state without changing current presentation data.
    /// </summary>
    private void ClearPlayback()
    {
        playbackQueue.Clear();
        ClearActiveAnimation();
        playbackPaused = false;
    }

    /// <summary>
    /// Releases the current cue without dropping any subsequent cues.
    /// </summary>
    private void ClearActiveAnimation()
    {
        activeVoice = null;
        activeModel = null;
        activeAnimation = null;
        activeFrameIndex = 0;
        delayRemainingSeconds = 0f;
        frameElapsedSeconds = 0f;
        playbackElapsedSeconds = 0f;
        animationStarted = false;
        framesCompleted = false;
    }

    /// <summary>
    /// Cancels advisor playback and restores the configured idle presentation.
    /// </summary>
    internal void ResetPlayback()
    {
        ClearPlayback();
        SetIdleFrame(false);
        SetIdleFrame(true);
    }

    /// <summary>
    /// Emits the semantic request to open the messages window.
    /// </summary>
    /// <param name="area">The droid hit area.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDroidClicked(UIRaycastArea area, PointerEventData eventData)
    {
        DroidClicked?.Invoke();
    }

    /// <summary>
    /// Emits the protocol advisor menu request with source-space pointer coordinates.
    /// </summary>
    /// <param name="area">The protocol advisor hit area.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleProtocolContextRequested(UIRaycastArea area, PointerEventData eventData)
    {
        if (
            UILayout.TryGetSourcePosition(
                transform as RectTransform,
                eventData,
                out Vector2Int sourcePosition
            )
        )
            ProtocolContextRequested?.Invoke(sourcePosition.x, sourcePosition.y);
    }

    /// <summary>
    /// Emits the droid notification-menu request with source-space pointer coordinates.
    /// </summary>
    /// <param name="area">The droid hit area.</param>
    /// <param name="eventData">The pointer event.</param>
    private void HandleDroidContextRequested(UIRaycastArea area, PointerEventData eventData)
    {
        if (
            UILayout.TryGetSourcePosition(
                transform as RectTransform,
                eventData,
                out Vector2Int sourcePosition
            )
        )
            DroidContextRequested?.Invoke(sourcePosition.x, sourcePosition.y);
    }

    /// <summary>
    /// Applies optional source-space bounds to an advisor image.
    /// </summary>
    /// <param name="rect">The advisor image transform.</param>
    /// <param name="bounds">The optional source-space bounds.</param>
    private static void SetSourceRect(RectTransform rect, RectInt? bounds)
    {
        if (rect == null || bounds == null)
            return;

        RectInt sourceRect = bounds.Value;
        UILayout.SetSourceRect(
            rect,
            sourceRect.x,
            sourceRect.y,
            sourceRect.width,
            sourceRect.height
        );
    }

    /// <summary>
    /// Applies advisor image content while preserving authored hierarchy and raycast ownership.
    /// </summary>
    /// <param name="image">The advisor image.</param>
    /// <param name="texture">The frame texture.</param>
    private static void SetImage(RawImage image, Texture texture)
    {
        image.texture = texture;
        image.enabled = texture != null;
        image.raycastTarget = false;
    }

    /// <summary>
    /// Verifies every authored advisor image and hit-area reference.
    /// </summary>
    private void VerifyReferences()
    {
        if (protocolImage == null)
            throw new MissingReferenceException($"{name}/ProtocolImage is missing.");
        if (droidImage == null)
            throw new MissingReferenceException($"{name}/DroidImage is missing.");
        if (protocolInput == null)
            throw new MissingReferenceException($"{name}/ProtocolInput is missing.");
        if (droidInput == null)
            throw new MissingReferenceException($"{name}/DroidInput is missing.");
    }
}
