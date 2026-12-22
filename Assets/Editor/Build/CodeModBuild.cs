using System.IO;
using System.Linq;
using UnityEditor.Build;
using UnityEditor.PackageManager;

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
        // The standalone content editor inspects metadata without an installed SDK.
        string cecil = PackageInfo
            .FindForAssetPath("Packages/com.unity.nuget.mono-cecil")
            .resolvedPath;
        context.AddAdditionalPathToStreamingAssets(
            "Library/ScriptAssemblies/Rebellion.ModInspection.dll",
            "Modding/Rebellion.ModInspection.dll"
        );
        context.AddAdditionalPathToStreamingAssets(
            Path.Combine(cecil, "Mono.Cecil.dll"),
            "Modding/Mono.Cecil.dll"
        );
        context.AddAdditionalPathToStreamingAssets(
            Path.Combine(cecil, "Third Party Notices.md"),
            "Modding/Mono.Cecil.NOTICES.txt"
        );
        context.AddAdditionalPathToStreamingAssets(
            Path.Combine(cecil, "LICENSE.md"),
            "Modding/Mono.Cecil.LICENSE.txt"
        );
    }
}
