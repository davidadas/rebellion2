using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// A deferred advisor image sequence. The model path only reads these frames when its clip is absent.
/// </summary>
internal readonly struct StrategyAdvisorFrames
{
    private readonly string directory;
    private readonly Func<string, Texture2D> getTexture;

    /// <summary>
    /// Captures the authored directory and texture provider for this cue.
    /// </summary>
    /// <param name="directory">The folder containing numbered frames.</param>
    /// <param name="getTexture">The active pack's texture lookup.</param>
    internal StrategyAdvisorFrames(string directory, Func<string, Texture2D> getTexture)
    {
        this.directory = directory;
        this.getTexture = getTexture;
    }

    /// <summary>
    /// Reads the entire sequence or reports the first unresolved frame without exposing partial artwork.
    /// </summary>
    /// <param name="count">The number of frames requested by the cue.</param>
    /// <param name="unresolved">An address to check for pending loading, or null for an invalid address.</param>
    /// <returns>Complete frames, or null when the cue needs another presentation.</returns>
    internal IReadOnlyList<Texture2D> Read(int count, out string unresolved)
    {
        unresolved = null;
        if (string.IsNullOrWhiteSpace(directory))
            return null;

        var frames = new List<Texture2D>();
        for (int index = 0; index < count; index++)
        {
            string path = $"{directory}/frame-{index:D3}";
            if (!TryRead(getTexture, path, out Texture2D image))
                return null;
            if (image == null)
            {
                unresolved = path;
                return null;
            }
            frames.Add(image);
        }
        return frames;
    }

    /// <summary>
    /// Keeps invalid optional artwork addresses out of the retry queue.
    /// </summary>
    /// <param name="getTexture">The active texture lookup.</param>
    /// <param name="path">A single frame or idle portrait address.</param>
    /// <param name="image">The loaded texture, if available.</param>
    /// <returns>Whether the provider accepted the address.</returns>
    internal static bool TryRead(
        Func<string, Texture2D> getTexture,
        string path,
        out Texture2D image
    )
    {
        image = null;
        if (string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            image = getTexture(path);
            return true;
        }
        catch (Exception exception)
            when (exception
                    is ArgumentException
                        or InvalidDataException
                        or IOException
                        or NotSupportedException
                        or UnauthorizedAccessException
            )
        {
            return false;
        }
    }
}
