using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Contains the immutable idle presentation and timing configuration for the strategy advisors.
/// </summary>
public sealed class StrategyAdvisorViewData
{
    public bool Visible { get; }

    public Texture2D ProtocolIdleTexture { get; }

    public Texture2D DroidIdleTexture { get; }

    public RectInt? ProtocolBounds { get; }

    public RectInt? DroidBounds { get; }

    public float FrameIntervalSeconds { get; }

    /// <summary>
    /// Creates an immutable advisor presentation snapshot.
    /// </summary>
    /// <param name="visible">Whether advisor presentation and input are available.</param>
    /// <param name="protocolIdleTexture">The protocol advisor idle frame.</param>
    /// <param name="droidIdleTexture">The droid advisor idle frame.</param>
    /// <param name="protocolBounds">The protocol advisor source-space bounds.</param>
    /// <param name="droidBounds">The droid advisor source-space bounds.</param>
    /// <param name="frameIntervalSeconds">The unscaled interval between animation frames.</param>
    public StrategyAdvisorViewData(
        bool visible,
        Texture2D protocolIdleTexture,
        Texture2D droidIdleTexture,
        RectInt? protocolBounds,
        RectInt? droidBounds,
        float frameIntervalSeconds
    )
    {
        Visible = visible;
        ProtocolIdleTexture = protocolIdleTexture;
        DroidIdleTexture = droidIdleTexture;
        ProtocolBounds = protocolBounds;
        DroidBounds = droidBounds;
        FrameIntervalSeconds = frameIntervalSeconds;
    }
}

/// <summary>
/// Defines one immutable advisor animation queued for local playback.
/// </summary>
public sealed class StrategyAdvisorAnimationViewData
{
    private readonly IReadOnlyList<Texture2D> frames;
    private readonly StrategyAdvisorFrames fallbackFrames;

    public IReadOnlyList<Texture2D> Frames => frames;

    public int FrameCount { get; }

    internal string ModelClip { get; }

    public bool UsesDroid { get; }

    public string AudioPath { get; }

    public float DelayBeforeSeconds { get; }

    public float MinimumPlaybackSeconds { get; }

    public bool HoldFinalFrame { get; }

    /// <summary>
    /// Creates immutable advisor animation presentation data.
    /// </summary>
    /// <param name="frames">The animation frames in playback order.</param>
    /// <param name="usesDroid">Whether the droid image presents the animation.</param>
    /// <param name="audioPath">The audio cue requested when playback starts.</param>
    /// <param name="delayBeforeSeconds">The unscaled delay before playback starts.</param>
    /// <param name="minimumPlaybackSeconds">The minimum time the playback remains active.</param>
    /// <param name="holdFinalFrame">Whether the final frame remains visible after playback completes.</param>
    public StrategyAdvisorAnimationViewData(
        IReadOnlyList<Texture2D> frames,
        bool usesDroid,
        string audioPath,
        float delayBeforeSeconds = 0f,
        float minimumPlaybackSeconds = 0f,
        bool holdFinalFrame = false
    )
    {
        this.frames = Copy(frames);
        FrameCount = this.frames.Count;
        UsesDroid = usesDroid;
        AudioPath = audioPath;
        DelayBeforeSeconds = float.IsFinite(delayBeforeSeconds)
            ? Math.Max(0f, delayBeforeSeconds)
            : 0f;
        MinimumPlaybackSeconds = float.IsFinite(minimumPlaybackSeconds)
            ? Math.Max(0f, minimumPlaybackSeconds)
            : 0f;
        HoldFinalFrame = holdFinalFrame;
    }

    /// <summary>
    /// Queues a named model clip on the same clock as the authored cue.
    /// </summary>
    /// <param name="modelClip">The embedded glTF animation name.</param>
    /// <param name="frameCount">The number of source intervals to play.</param>
    /// <param name="usesDroid">Whether this cue targets the droid.</param>
    /// <param name="audioPath">The audio cue requested when playback starts.</param>
    /// <param name="delayBeforeSeconds">The unscaled delay before playback starts.</param>
    /// <param name="minimumPlaybackSeconds">The minimum time the playback remains active.</param>
    /// <param name="holdFinalFrame">Whether to retain the last pose on completion.</param>
    /// <param name="fallbackFrames">Alternative artwork for a missing clip.</param>
    internal StrategyAdvisorAnimationViewData(
        string modelClip,
        int frameCount,
        bool usesDroid,
        string audioPath,
        float delayBeforeSeconds,
        float minimumPlaybackSeconds,
        bool holdFinalFrame = false,
        StrategyAdvisorFrames fallbackFrames = default
    )
        : this(
            frameCount,
            usesDroid,
            audioPath,
            delayBeforeSeconds,
            minimumPlaybackSeconds,
            holdFinalFrame
        )
    {
        if (string.IsNullOrWhiteSpace(modelClip))
            throw new ArgumentException("A model cue requires a clip name.", nameof(modelClip));
        ModelClip = modelClip;
        this.fallbackFrames = fallbackFrames;
    }

    /// <summary>
    /// Holds the role's idle portrait for the authored interval when artwork is unavailable.
    /// </summary>
    /// <param name="frameCount">The number of source intervals to play.</param>
    /// <param name="usesDroid">Whether the cue targets the droid.</param>
    /// <param name="audioPath">The voice or effect.</param>
    /// <param name="delayBeforeSeconds">Delay before starting the cue.</param>
    /// <param name="minimumPlaybackSeconds">The minimum duration of the cue.</param>
    /// <param name="holdFinalFrame">Whether to hold the portrait between segments.</param>
    internal StrategyAdvisorAnimationViewData(
        int frameCount,
        bool usesDroid,
        string audioPath,
        float delayBeforeSeconds,
        float minimumPlaybackSeconds,
        bool holdFinalFrame = false
    )
        : this(
            null,
            usesDroid,
            audioPath,
            delayBeforeSeconds,
            minimumPlaybackSeconds,
            holdFinalFrame
        )
    {
        if (frameCount <= 0)
            throw new ArgumentOutOfRangeException(nameof(frameCount));

        FrameCount = frameCount;
    }

    /// <summary>
    /// Uses a complete image sequence or retains the idle portrait on the same playback clock.
    /// </summary>
    /// <returns>A cue that no longer requires a model.</returns>
    internal StrategyAdvisorAnimationViewData ResolveMissingClip()
    {
        var images = fallbackFrames.Read(FrameCount, out _);
        if (images != null)
            return new StrategyAdvisorAnimationViewData(
                images,
                UsesDroid,
                AudioPath,
                DelayBeforeSeconds,
                MinimumPlaybackSeconds,
                HoldFinalFrame
            );

        return new StrategyAdvisorAnimationViewData(
            FrameCount,
            UsesDroid,
            AudioPath,
            DelayBeforeSeconds,
            MinimumPlaybackSeconds,
            HoldFinalFrame
        );
    }

    /// <summary>
    /// Copies animation frames into an isolated read-only snapshot.
    /// </summary>
    /// <param name="source">The source animation frames.</param>
    /// <returns>The isolated read-only frame list.</returns>
    private static IReadOnlyList<Texture2D> Copy(IReadOnlyList<Texture2D> source)
    {
        if (source == null || source.Count == 0)
            return Array.Empty<Texture2D>();

        Texture2D[] copy = new Texture2D[source.Count];
        for (int i = 0; i < source.Count; i++)
            copy[i] = source[i];

        return Array.AsReadOnly(copy);
    }
}
