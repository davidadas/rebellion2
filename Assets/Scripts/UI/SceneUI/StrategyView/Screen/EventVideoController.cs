using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Results;
using Rebellion.Gameplay;

/// <summary>
/// Queues videos requested by resolved authored events for strategy-scene playback.
/// </summary>
public sealed class EventVideoController : IDisposable
{
    private readonly GameResultPipeline pipeline;
    private readonly Action<string> enqueueVideo;

    /// <summary>
    /// Subscribes to the active session's ordered result stream.
    /// </summary>
    /// <param name="pipeline">The active session's ordered result pipeline.</param>
    /// <param name="enqueueVideo">Adds a content-addressed video to the presentation queue.</param>
    public EventVideoController(GameResultPipeline pipeline, Action<string> enqueueVideo)
    {
        this.pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        this.enqueueVideo = enqueueVideo ?? throw new ArgumentNullException(nameof(enqueueVideo));
        pipeline.ResultsResolved += HandleResults;
    }

    /// <summary>
    /// Detaches the presentation observer when the strategy scene or session is replaced.
    /// </summary>
    public void Dispose()
    {
        pipeline.ResultsResolved -= HandleResults;
    }

    /// <summary>
    /// Queues valid authored video paths in their settled result order.
    /// </summary>
    /// <param name="results">The settled gameplay results.</param>
    private void HandleResults(IReadOnlyList<GameResult> results)
    {
        foreach (
            string path in results
                .OfType<VideoPlaybackRequestedResult>()
                .Select(result => result.Path)
                .Where(path => !string.IsNullOrWhiteSpace(path))
        )
            enqueueVideo(path);
    }
}
