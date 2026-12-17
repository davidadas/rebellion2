using UnityEditor.Build;

/// <summary>
/// Ships Harmony outside Unity script compilation and Burst analysis.
/// </summary>
internal sealed class CodeModBuild : BuildPlayerProcessor
{
    /// <summary>
    /// Bundles the shared runtime and its license with each desktop player.
    /// </summary>
    /// <param name="context">The current player build.</param>
    public override void PrepareForBuild(BuildPlayerContext context)
    {
        context.AddAdditionalPathToStreamingAssets(
            "Tools/Modding/0Harmony.dll",
            "Modding/0Harmony.dll"
        );
        context.AddAdditionalPathToStreamingAssets(
            "Tools/Modding/LICENSE.txt",
            "Modding/LICENSE.txt"
        );
    }
}
