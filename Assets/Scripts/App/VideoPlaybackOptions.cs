using System;

/// <summary>
/// Shares the launcher's video opt-out across the game and the content pack editor.
/// </summary>
public static class VideoPlaybackOptions
{
    public const string DisableArgument = "--disable-videos";

    /// <summary>
    /// Whether this process must avoid initializing video decoders.
    /// </summary>
    public static bool Disabled { get; } =
        Array.Exists(Environment.GetCommandLineArgs(), argument => argument == DisableArgument);
}
