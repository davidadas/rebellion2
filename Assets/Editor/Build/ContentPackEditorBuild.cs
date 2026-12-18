using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

/// <summary>
/// Builds the standalone content-pack editor beside a Rebellion 2 player artifact.
/// </summary>
public static class ContentPackEditorBuild
{
    private const string _editorProductName = "Rebellion 2 Content Pack Editor";
    private const string _editorIconPath = "Assets/GameIcon/rebellion2_editor_icon.png";
    private const string _editorScriptingDefine = "REBELLION_CONTENT_PACK_EDITOR";
    private const string _buildPlayerPathArgument = "-buildPlayerPath";

    /// <summary>
    /// Builds the standalone editor requested by the Unity command line.
    /// </summary>
    public static void Build()
    {
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        string outputPath = GetRequiredArgument(_buildPlayerPathArgument);
        Rebellion.Util.IO.EosBuildConfiguration.ValidateSource(target);
        BuildPlayer(target, outputPath, false);
    }

    /// <summary>
    /// Builds and runs the editor for the active desktop target.
    /// </summary>
    [MenuItem("Rebellion/Build/Build and Run Content Pack Editor", false, 101)]
    public static void BuildFromEditor()
    {
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        string outputPath = EditorUtility.SaveFilePanel(
            "Build Rebellion 2 Content Pack Editor",
            Path.Combine(Directory.GetCurrentDirectory(), "build"),
            GetArtifactFileName(target),
            GetArtifactExtension(target)
        );
        if (string.IsNullOrWhiteSpace(outputPath))
            return;

        Rebellion.Util.IO.EosBuildConfiguration.ValidateSource(target);
        string builtPath = BuildPlayer(target, outputPath, false);
        StandalonePlayerBuild.LaunchPlayer(
            target,
            builtPath,
            Path.Combine(Application.dataPath, "Content")
        );
    }

    /// <summary>
    /// Builds the editor artifact beside an already built game player.
    /// </summary>
    /// <param name="target">The desktop build target.</param>
    /// <param name="gamePlayerPath">The game player artifact path.</param>
    /// <param name="enableDiagnostics">Whether engine diagnostics remain enabled.</param>
    /// <returns>The editor artifact path.</returns>
    internal static string BuildBesideGame(
        BuildTarget target,
        string gamePlayerPath,
        bool enableDiagnostics
    )
    {
        if (target == BuildTarget.StandaloneOSX)
            return BuildEmbeddedMacEditor(gamePlayerPath, enableDiagnostics);

        string directory = Path.GetDirectoryName(gamePlayerPath) ?? string.Empty;
        string editorPath = Path.Combine(directory, GetArtifactFileName(target));
        return BuildPlayer(target, editorPath, enableDiagnostics);
    }

    /// <summary>
    /// Removes legacy companion compiler diagnostics from a host bundle before it is signed.
    /// </summary>
    /// <param name="target">The host player's desktop platform.</param>
    /// <param name="gamePlayerPath">The normalized host player artifact path.</param>
    internal static void PrepareGameBuild(BuildTarget target, string gamePlayerPath)
    {
        if (target != BuildTarget.StandaloneOSX)
            return;

        string diagnostics = Path.Combine(
            gamePlayerPath,
            "Contents",
            "Helpers",
            _editorProductName + "_BurstDebugInformation_DoNotShip"
        );
        if (Directory.Exists(diagnostics))
            Directory.Delete(diagnostics, true);
    }

    /// <summary>
    /// Builds the companion outside its host, embeds only the completed app, and signs the host again.
    /// </summary>
    /// <param name="gamePlayerPath">The completed host app bundle.</param>
    /// <param name="enableDiagnostics">Whether engine diagnostics remain enabled.</param>
    /// <returns>The embedded companion app path.</returns>
    private static string BuildEmbeddedMacEditor(string gamePlayerPath, bool enableDiagnostics)
    {
        string stagingDirectory = Path.Combine(
            Path.GetDirectoryName(gamePlayerPath) ?? string.Empty,
            ".rebellion2-editor-" + Guid.NewGuid().ToString("N")
        );
        try
        {
            Directory.CreateDirectory(stagingDirectory);
            string fileName = GetArtifactFileName(BuildTarget.StandaloneOSX);
            string builtPath = BuildPlayer(
                BuildTarget.StandaloneOSX,
                Path.Combine(stagingDirectory, fileName),
                enableDiagnostics
            );
            string helpers = Path.Combine(gamePlayerPath, "Contents", "Helpers");
            Directory.CreateDirectory(helpers);
            string embeddedPath = Path.Combine(helpers, fileName);
            if (Directory.Exists(embeddedPath))
                Directory.Delete(embeddedPath, true);
            Directory.Move(builtPath, embeddedPath);
#if UNITY_STANDALONE_OSX
            MacPlayerSigning.SignAppBundle(gamePlayerPath);
#endif
            return embeddedPath;
        }
        finally
        {
            if (Directory.Exists(stagingDirectory))
                Directory.Delete(stagingDirectory, true);
        }
    }

    /// <summary>
    /// Generates the editor scene and builds its standalone player.
    /// </summary>
    /// <param name="target">The desktop build target.</param>
    /// <param name="outputPath">The requested editor artifact path.</param>
    /// <param name="enableDiagnostics">Whether engine diagnostics remain enabled.</param>
    /// <returns>The platform-correct editor artifact path.</returns>
    private static string BuildPlayer(BuildTarget target, string outputPath, bool enableDiagnostics)
    {
        UIBuilderMenu.BuildRuntimeContentPackEditor();
        string originalProductName = PlayerSettings.productName;
        string originalIdentifier = PlayerSettings.GetApplicationIdentifier(
            NamedBuildTarget.Standalone
        );
        bool originalResizableWindow = PlayerSettings.resizableWindow;
        bool originalRunInBackground = PlayerSettings.runInBackground;
        FullScreenMode originalFullScreenMode = PlayerSettings.fullScreenMode;
        int originalScreenWidth = PlayerSettings.defaultScreenWidth;
        int originalScreenHeight = PlayerSettings.defaultScreenHeight;
        Texture2D[] originalIcons = PlayerSettings.GetIcons(
            NamedBuildTarget.Standalone,
            IconKind.Any
        );
        Texture2D[] originalDefaultIcons = PlayerSettings.GetIcons(
            NamedBuildTarget.Unknown,
            IconKind.Any
        );
        try
        {
            Texture2D icon =
                AssetDatabase.LoadAssetAtPath<Texture2D>(_editorIconPath)
                ?? throw new FileNotFoundException(
                    "Content editor icon not found.",
                    _editorIconPath
                );
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            PlayerSettings.SetIcons(
                NamedBuildTarget.Standalone,
                Array.Empty<Texture2D>(),
                IconKind.Any
            );
            ConfigureNativeDialogPlugins(true);
            PlayerSettings.productName = _editorProductName;
            PlayerSettings.SetApplicationIdentifier(
                NamedBuildTarget.Standalone,
                originalIdentifier + ".editor"
            );
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            string builtPath = StandalonePlayerBuild.BuildGeneratedPlayer(
                target,
                outputPath,
                enableDiagnostics,
                new[] { ContentPackEditorPrefabBuilder.ScenePath },
                new[] { _editorScriptingDefine }
            );
            CopyThirdPartyNotices(target, builtPath);
#if UNITY_STANDALONE_OSX
            if (target == BuildTarget.StandaloneOSX)
                MacPlayerSigning.SignAppBundle(builtPath);
#endif
            return builtPath;
        }
        finally
        {
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, originalDefaultIcons, IconKind.Any);
            PlayerSettings.SetIcons(NamedBuildTarget.Standalone, originalIcons, IconKind.Any);
            ConfigureNativeDialogPlugins(false);
            PlayerSettings.productName = originalProductName;
            PlayerSettings.SetApplicationIdentifier(
                NamedBuildTarget.Standalone,
                originalIdentifier
            );
            PlayerSettings.resizableWindow = originalResizableWindow;
            PlayerSettings.runInBackground = originalRunInBackground;
            PlayerSettings.fullScreenMode = originalFullScreenMode;
            PlayerSettings.defaultScreenWidth = originalScreenWidth;
            PlayerSettings.defaultScreenHeight = originalScreenHeight;
            AssetDatabase.SaveAssets();
        }
    }

    /// <summary>
    /// Excludes editor dialog libraries from ordinary players until an editor build requests them.
    /// </summary>
    [InitializeOnLoadMethod]
    private static void ExcludeNativeDialogPlugins()
    {
        ConfigureNativeDialogPlugins(false);
    }

    /// <summary>
    /// Restricts native file dialog libraries to the companion editor artifact.
    /// </summary>
    /// <param name="include">Whether an editor player is being built.</param>
    private static void ConfigureNativeDialogPlugins(bool include)
    {
        foreach (PluginImporter plugin in PluginImporter.GetAllImporters())
            if (
                plugin.assetPath.StartsWith(
                    "Assets/Plugins/NativeFileDialog/",
                    StringComparison.Ordinal
                )
            )
            {
                PluginImporter dialogPlugin = plugin;
                plugin.SetIncludeInBuildDelegate(_ =>
                    include && MatchesWindowsPlayerArchitecture(dialogPlugin)
                );
            }
    }

    /// <summary>
    /// Keeps only the dialog library built for the CPU of a 64-bit Windows player. Unity copies
    /// both the x64 and ARM64 libraries into either player because they share one build target.
    /// </summary>
    /// <param name="plugin">The native dialog library being considered for the build.</param>
    /// <returns>True when the library is not a 64-bit Windows one or matches the player CPU.</returns>
    private static bool MatchesWindowsPlayerArchitecture(PluginImporter plugin)
    {
        if (!plugin.GetCompatibleWithPlatform(BuildTarget.StandaloneWindows64))
            return true;

        bool arm64Library = string.Equals(
            plugin.GetPlatformData(BuildTarget.StandaloneWindows64, "CPU"),
            "ARM64",
            StringComparison.OrdinalIgnoreCase
        );
        bool arm64Player = string.Equals(
            EditorUserBuildSettings.GetPlatformSettings(
                BuildPipeline.GetBuildTargetName(BuildTarget.StandaloneWindows64),
                "Architecture"
            ),
            "ARM64",
            StringComparison.OrdinalIgnoreCase
        );
        return arm64Library == arm64Player;
    }

    /// <summary>
    /// Includes dependency and instructional artwork notices with the editor player.
    /// </summary>
    /// <param name="target">The desktop platform.</param>
    /// <param name="playerPath">The completed editor artifact.</param>
    private static void CopyThirdPartyNotices(BuildTarget target, string playerPath)
    {
        string dataPath =
            target == BuildTarget.StandaloneOSX
                ? Path.Combine(playerPath, "Contents", "Resources")
                : Path.Combine(
                    Path.GetDirectoryName(playerPath),
                    Path.GetFileNameWithoutExtension(playerPath) + "_Data"
                );
        string noticesPath = Path.Combine(dataPath, "ThirdPartyNotices");
        Directory.CreateDirectory(noticesPath);
        string sourcePath = Path.Combine(Application.dataPath, "Plugins", "NativeFileDialog");
        File.WriteAllText(
            Path.Combine(noticesPath, "NativeFileDialog.txt"),
            File.ReadAllText(Path.Combine(sourcePath, "NOTICE.txt"))
                + Environment.NewLine
                + File.ReadAllText(Path.Combine(sourcePath, "LICENSE.txt"))
        );
        File.Copy(
            Path.Combine(
                Application.dataPath,
                "Art",
                "ContentEditor",
                "Thunderstore",
                "NOTICE.txt"
            ),
            Path.Combine(noticesPath, "ThunderstoreScreenshots.txt"),
            true
        );
    }

    /// <summary>
    /// Returns the editor artifact file name for a supported desktop target.
    /// </summary>
    /// <param name="target">The desktop build target.</param>
    /// <returns>The platform-specific artifact name.</returns>
    private static string GetArtifactFileName(BuildTarget target)
    {
        return target switch
        {
            BuildTarget.StandaloneWindows => "rebellion2-editor.exe",
            BuildTarget.StandaloneWindows64 => "rebellion2-editor.exe",
            BuildTarget.StandaloneLinux64 => "rebellion2-editor.x86_64",
            BuildTarget.StandaloneOSX => "rebellion2-editor.app",
            _ => throw new InvalidOperationException(
                $"Content-pack editor builds do not support target '{target}'."
            ),
        };
    }

    /// <summary>
    /// Returns the file-panel extension for a supported desktop target.
    /// </summary>
    /// <param name="target">The desktop build target.</param>
    /// <returns>The artifact extension without a leading period.</returns>
    private static string GetArtifactExtension(BuildTarget target)
    {
        return target switch
        {
            BuildTarget.StandaloneWindows => "exe",
            BuildTarget.StandaloneWindows64 => "exe",
            BuildTarget.StandaloneLinux64 => "x86_64",
            BuildTarget.StandaloneOSX => "app",
            _ => throw new InvalidOperationException(
                $"Content-pack editor builds do not support target '{target}'."
            ),
        };
    }

    /// <summary>
    /// Reads a required value from the Unity command line.
    /// </summary>
    /// <param name="name">The command-line argument name.</param>
    /// <returns>The following argument value.</returns>
    private static string GetRequiredArgument(string name)
    {
        string[] arguments = Environment.GetCommandLineArgs();
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(arguments[index + 1]);
        }
        throw new ArgumentException($"Required command-line argument '{name}' is missing.");
    }
}
