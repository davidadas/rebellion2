using System;
using System.Collections.Generic;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Projects faction artwork, advisor notifications and briefing segments onto the HUD.
/// </summary>
internal sealed class StrategyAdvisorProjector
{
    private readonly Func<string, Texture2D> getTexture;
    private readonly Func<string, float> getAudioDuration;
    private readonly Func<string, bool> isFrameUnavailable;

    /// <summary>
    /// Creates a projector using the caller's artwork and voice lookups.
    /// </summary>
    /// <param name="getTexture">Resolves a portrait or animation frame.</param>
    /// <param name="getAudioDuration">Gets the duration of a loaded voice.</param>
    /// <param name="isFrameUnavailable">Distinguishes missing artwork from pending notification loads.</param>
    internal StrategyAdvisorProjector(
        Func<string, Texture2D> getTexture,
        Func<string, float> getAudioDuration,
        Func<string, bool> isFrameUnavailable = null
    )
    {
        this.getTexture = getTexture ?? throw new ArgumentNullException(nameof(getTexture));
        this.getAudioDuration =
            getAudioDuration ?? throw new ArgumentNullException(nameof(getAudioDuration));
        this.isFrameUnavailable = isFrameUnavailable;
    }

    /// <summary>
    /// Creates immutable advisor idle presentation from a configured theme.
    /// </summary>
    /// <param name="advisorTheme">The configured advisor theme.</param>
    /// <returns>The complete idle presentation snapshot.</returns>
    internal StrategyAdvisorViewData Project(StrategyAdvisorTheme advisorTheme)
    {
        if (advisorTheme == null)
            return new StrategyAdvisorViewData(false, null, null, null, null, 0f);

        return new StrategyAdvisorViewData(
            true,
            ResolveTexture(advisorTheme.GetFramePath(advisorTheme.ProtocolIdleAnimation, 0, false)),
            ResolveTexture(advisorTheme.GetFramePath(advisorTheme.DroidIdleAnimation, 0, true)),
            ToRect(advisorTheme.ProtocolSourceLayout),
            ToRect(advisorTheme.DroidSourceLayout),
            advisorTheme.FrameIntervalSeconds
        );
    }

    /// <summary>
    /// Requests both roles together and returns the alert before the report.
    /// </summary>
    /// <param name="theme">The active advisor presentation.</param>
    /// <param name="notification">The selected notification.</param>
    /// <param name="announcementsEnabled">Whether gated reports may play.</param>
    /// <param name="playbacks">Receives the complete batch once its artwork is ready.</param>
    /// <returns>False while either role is waiting for artwork.</returns>
    internal bool TryProjectNotification(
        StrategyAdvisorTheme theme,
        StrategyAdvisorNotificationTheme notification,
        bool announcementsEnabled,
        out IReadOnlyList<StrategyAdvisorAnimationViewData> playbacks
    )
    {
        bool alertReady = TryProjectAnimation(
            theme,
            notification.Droid,
            true,
            out StrategyAdvisorAnimationViewData alert
        );
        StrategyAdvisorAnimationTheme report = notification.Protocol;
        if (report?.RequiresAnnouncementsEnabled == true && !announcementsEnabled)
            report = null;
        bool reportReady = TryProjectAnimation(
            theme,
            report,
            false,
            out StrategyAdvisorAnimationViewData response
        );

        playbacks = Array.Empty<StrategyAdvisorAnimationViewData>();
        if (!alertReady || !reportReady)
            return false;

        if (alert != null && response != null)
            playbacks = new[] { alert, response };
        else if (alert != null || response != null)
            playbacks = new[] { alert ?? response };
        return true;
    }

    /// <summary>
    /// Prefers explicit artwork and maps retired faction directories to their model clips.
    /// </summary>
    /// <param name="theme">The faction's advisor settings.</param>
    /// <param name="animation">The configured alert or report.</param>
    /// <param name="usesDroid">Whether the alert role presents the cue.</param>
    /// <param name="playback">Receives the resolved cue, or null for an omitted role.</param>
    /// <param name="audio">An optional voice selected from the response variants.</param>
    /// <returns>False when a frame request is still pending.</returns>
    internal bool TryProjectAnimation(
        StrategyAdvisorTheme theme,
        StrategyAdvisorAnimationTheme animation,
        bool usesDroid,
        out StrategyAdvisorAnimationViewData playback,
        string audio = null
    )
    {
        playback = null;
        if (animation == null || animation.FrameCount <= 0)
            return true;

        bool explicitPath = !string.IsNullOrWhiteSpace(animation.AnimationPath);
        string directory = explicitPath
            ? animation.AnimationPath.Trim().TrimEnd('/', '\\')
            : theme.GetFrameDirectory(animation.Animation, usesDroid);
        StrategyAdvisorFrames source = new(directory, getTexture);
        string clip = explicitPath ? null : theme.GetModelClip(animation.Animation, usesDroid);
        IReadOnlyList<Texture2D> frames = null;
        if (clip == null)
        {
            frames = source.Read(animation.FrameCount, out string unresolved);
            if (unresolved != null && isFrameUnavailable?.Invoke(unresolved) != true)
                return false;

            if (frames == null)
            {
                clip = theme.GetModelClipForDirectory(directory, usesDroid);
                if (clip == null)
                    GameLogger.Warning(
                        $"Cannot load advisor frames from '{directory}'. Holding the idle portrait."
                    );
            }
        }

        string voice = audio ?? animation.Audio;
        string audioPath = animation.AudioPath;
        if (string.IsNullOrWhiteSpace(audioPath))
            audioPath = string.IsNullOrWhiteSpace(voice) ? null : theme.GetAudioPath(voice);
        float duration = GetDuration(audioPath);

        if (clip != null)
            playback = new StrategyAdvisorAnimationViewData(
                clip,
                animation.FrameCount,
                usesDroid,
                audioPath,
                animation.DelayBeforeSeconds,
                duration,
                fallbackFrames: explicitPath ? default : source
            );
        else if (frames != null)
            playback = new StrategyAdvisorAnimationViewData(
                frames,
                usesDroid,
                audioPath,
                animation.DelayBeforeSeconds,
                duration
            );
        else
            playback = new StrategyAdvisorAnimationViewData(
                animation.FrameCount,
                usesDroid,
                audioPath,
                animation.DelayBeforeSeconds,
                duration
            );
        return true;
    }

    /// <summary>
    /// Resolves one segment into resident advisor playback data.
    /// </summary>
    /// <param name="theme">The current briefing settings.</param>
    /// <param name="segment">The configured briefing segment.</param>
    /// <param name="holdFinalFrame">Whether the final frame remains visible between segments.</param>
    /// <returns>The resolved animation presentation.</returns>
    internal StrategyAdvisorAnimationViewData ProjectBriefing(
        StrategyBriefingTheme theme,
        StrategyBriefingSegmentTheme segment,
        bool holdFinalFrame = true
    )
    {
        if (segment == null || segment.FrameCount <= 0)
            throw new InvalidOperationException("Briefing contains an empty animation segment.");

        string audioPath = string.IsNullOrWhiteSpace(segment.Audio)
            ? null
            : theme.GetAudioPath(segment.Audio);
        float minimumPlaybackSeconds = GetDuration(audioPath);
        if (theme.UseProtocolModel)
        {
            return new StrategyAdvisorAnimationViewData(
                $"Briefings__{segment.Animation}",
                segment.FrameCount,
                false,
                audioPath,
                segment.DelayBeforeSeconds,
                minimumPlaybackSeconds,
                holdFinalFrame,
                new StrategyAdvisorFrames(theme.GetFrameDirectory(segment.Animation), getTexture)
            );
        }

        Texture2D[] frames = new Texture2D[segment.FrameCount];
        for (int frameIndex = 0; frameIndex < segment.FrameCount; frameIndex++)
        {
            string path = theme.GetFramePath(segment.Animation, frameIndex);
            frames[frameIndex] = getTexture(path);
            if (frames[frameIndex] == null)
                throw new InvalidOperationException($"Briefing frame is missing: {path}");
        }

        return new StrategyAdvisorAnimationViewData(
            frames,
            false,
            audioPath,
            segment.DelayBeforeSeconds,
            minimumPlaybackSeconds,
            holdFinalFrame
        );
    }

    /// <summary>
    /// Converts optional serialized source-space layout to immutable bounds.
    /// </summary>
    /// <param name="layout">The optional serialized layout.</param>
    /// <returns>The equivalent immutable bounds, or null.</returns>
    internal static RectInt? ToRect(SourceRectLayout layout)
    {
        return layout == null ? null : new RectInt(layout.X, layout.Y, layout.Width, layout.Height);
    }

    /// <summary>
    /// Resolves one non-empty configured texture path.
    /// </summary>
    /// <param name="path">The configured resource path.</param>
    /// <returns>The resolved texture, or null for an empty path.</returns>
    private Texture2D ResolveTexture(string path)
    {
        StrategyAdvisorFrames.TryRead(getTexture, path, out Texture2D image);
        return image;
    }

    /// <summary>
    /// Gets the minimum cue duration without requesting audio for silent animations.
    /// </summary>
    /// <param name="path">The optional voice address.</param>
    /// <returns>The known duration in seconds, or zero for a silent cue.</returns>
    private float GetDuration(string path) =>
        string.IsNullOrEmpty(path) ? 0f : getAudioDuration(path);
}
