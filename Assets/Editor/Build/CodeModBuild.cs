using System.Linq;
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
        if (
            context.BuildPlayerOptions.scenes?.Contains(ContentPackEditorPrefabBuilder.ScenePath)
            != true
        )
            return;
        context.AddAdditionalPathToStreamingAssets(
            "Tools/Modding/Check.csproj.txt",
            "Modding/Check.csproj.txt"
        );
        context.AddAdditionalPathToStreamingAssets("Tools/Modding/Check.cs", "Modding/Check.cs");
        context.AddAdditionalPathToStreamingAssets(
            "Assets/Scripts/Sessions/ModEntryPoint.cs",
            "Modding/ModEntryPoint.cs"
        );
    }
}
