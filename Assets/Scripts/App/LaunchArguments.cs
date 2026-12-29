using System;

/// <summary>
/// Reads command-line switches shared by the game and the content pack editor.
/// </summary>
public static class LaunchArguments
{
    public const string DisableVideosFlag = "--disable-videos";

    /// <summary>
    /// Whether this process should skip video playback and decoding.
    /// </summary>
    public static bool DisableVideos { get; } =
        Array.IndexOf(Environment.GetCommandLineArgs(), DisableVideosFlag) >= 0;
}
