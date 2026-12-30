using System;

/// <summary>
/// Excludes loading or paused time that preceded a cue in the same Unity frame.
/// </summary>
internal struct StrategyAdvisorPlaybackClock
{
    private int? firstFrame;
    private double startTime;

    /// <summary>
    /// Marks the point at which a cue or its configured delay starts or resumes.
    /// </summary>
    /// <param name="frame">The current Unity frame number.</param>
    /// <param name="now">The unscaled real time in seconds.</param>
    internal void Start(int frame, double now)
    {
        firstFrame = frame;
        startTime = now;
    }

    /// <summary>
    /// Limits the first step to time spent on this cue, then follows the normal frame clock.
    /// </summary>
    /// <param name="frame">The current Unity frame number.</param>
    /// <param name="now">The unscaled real time in seconds.</param>
    /// <param name="delta">Unity's unscaled frame interval in seconds.</param>
    /// <returns>The elapsed time attributable to playback.</returns>
    internal float Step(int frame, double now, float delta)
    {
        if (!firstFrame.HasValue)
            return delta;
        if (frame == firstFrame.Value)
            return 0f;

        firstFrame = null;
        return Math.Min(delta, (float)Math.Max(0d, now - startTime));
    }
}
