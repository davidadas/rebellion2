using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.EngineDiagnostics;
using UnityEngine;

/// <summary>
/// Builds standalone player artifacts without packaging external content.
/// </summary>
public static class StandalonePlayerBuild
{
    private const string _developmentContentAssetPrefix = "Assets/Content/";
    private const string _developmentModelAssetPrefix = "Assets/Art/Models/MainMenu/";
    private const string _gameIconPath = "Assets/Art/Branding/rebellion2_icon.png";
    private const string _bootScenePath = "Assets/Scenes/BootScene.unity";
    private const string _mainMenuScenePath = "Assets/Scenes/MainMenu.unity";
    private const string _strategyScenePath = "Assets/Scenes/StrategyView.unity";
    private const string _buildTargetArgument = "-buildTarget";
    private const string _buildPlayerPathArgument = "-buildPlayerPath";
    private const string _gameCIBuildPathArgument = "-customBuildPath";
    private const string _buildVersionArgument = "-buildVersion";
    private const string _nativeAuditArgument = "-nativeAuditBuild";

    private const string _enableDiagnosticsArgument = "-enableDiagnostics";
    private const string _enableAnalyticsArgument = "-enableAnalytics";
    private const string _analyticsScriptingDefine = "REBELLION_ANALYTICS_ENABLED";

#if UNITY_STANDALONE_WIN
    private const string _buildArchitectureArgument = "-buildArchitecture";

    // Unity has no built-in ARM64 symbol for Windows players, and the Epic Online Services plugin
    // only injects its own from the Build window, not for BuildPipeline.BuildPlayer callers. Its
    // pre-build guard also rejects scripted ARM64 builds unless the symbol is in the project's
    // Standalone defines, so it is set there for the duration of the build as well.
    private const string _epicWindowsArm64ScriptingDefine = "EOS_PLATFORM_WINDOWS_ARM64";
#endif

    /// <summary>
    /// Builds an external-content player for the active desktop target from the Unity editor.
    /// </summary>
    [MenuItem("Rebellion/Build/Build and Run Player", false, 100)]
    public static void BuildFromEditor()
    {
        BuildTarget target = EditorUserBuildSettings.activeBuildTarget;
        (string fileName, string extension) = GetDefaultArtifact(target);
        string projectRoot = GetProjectRoot();
        string contentPath = Path.Combine(Application.dataPath, "Content");
        string catalogPath = Path.Combine(contentPath, "catalog.xml");
        if (!File.Exists(catalogPath))
            throw new FileNotFoundException("Development content catalog not found.", catalogPath);

        string outputPath = EditorUtility.SaveFilePanel(
            "Build Rebellion",
            Path.Combine(projectRoot, "build"),
            fileName,
            extension
        );
        if (string.IsNullOrWhiteSpace(outputPath))
            return;

        try
        {
            string builtPlayerPath = BuildPlayerWithEditor(
                target,
                outputPath,
                enableDiagnostics: false,
                enableAnalytics: false
            );
            LaunchPlayer(target, builtPlayerPath, contentPath);
        }
        finally
        {
            UIBuilderMenu.BuildAll();
        }
    }

    /// <summary>
    /// Launches a successfully built desktop player.
    /// </summary>
    /// <param name="target">The desktop platform that was built.</param>
    /// <param name="outputPath">The player artifact path.</param>
    /// <param name="contentPath">The external development content root.</param>
    internal static void LaunchPlayer(BuildTarget target, string outputPath, string contentPath)
    {
        ProcessStartInfo startInfo;
        if (target == BuildTarget.StandaloneOSX)
        {
            startInfo = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            startInfo.ArgumentList.Add(outputPath);
            startInfo.ArgumentList.Add("--args");
        }
        else
        {
            startInfo = new ProcessStartInfo(outputPath)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(outputPath) ?? string.Empty,
            };
        }

        startInfo.ArgumentList.Add("-contentPath");
        startInfo.ArgumentList.Add(contentPath);
        Process.Start(startInfo);
    }

    /// <summary>
    /// Runs the standalone player build requested by the Unity command line.
    /// </summary>
    public static void Build()
    {
        BuildTarget target = GetBuildTarget();
        string outputPath = ResolveProjectPath(
            GetRequiredArgument(_buildPlayerPathArgument, _gameCIBuildPathArgument)
        );
        string originalVersion = PlayerSettings.bundleVersion;
#if UNITY_STANDALONE_OSX
        UnityEditor.Build.OSArchitecture originalMacArchitecture = default;
        if (target == BuildTarget.StandaloneOSX)
        {
            originalMacArchitecture = UnityEditor.OSXStandalone.UserBuildSettings.architecture;
        }
#endif
        try
        {
            ApplyBuildVersion();
#if UNITY_STANDALONE_OSX
            ApplyBuildArchitecture(target);
#endif
            BuildPlayerWithEditor(
                target,
                outputPath,
                HasArgument(_enableDiagnosticsArgument),
                HasArgument(_enableAnalyticsArgument)
            );
        }
        finally
        {
            PlayerSettings.bundleVersion = originalVersion;
#if UNITY_STANDALONE_OSX
            if (target == BuildTarget.StandaloneOSX)
            {
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = originalMacArchitecture;
            }
#endif
        }
    }

    /// <summary>
    /// Builds the game and companion editor in the order required by each desktop package layout.
    /// Windows and Linux build the game last so game-level post-processing owns their shared output
    /// directory. macOS embeds and signs the editor only after the game application exists.
    /// </summary>
    /// <param name="target">The desktop platform to build.</param>
    /// <param name="outputPath">The requested game player artifact path.</param>
    /// <param name="enableDiagnostics">Whether the built players may report engine diagnostics.</param>
    /// <param name="enableAnalytics">Whether the game player may send opted-in analytics.</param>
    /// <returns>The platform-correct game player artifact path.</returns>
    private static string BuildPlayerWithEditor(
        BuildTarget target,
        string outputPath,
        bool enableDiagnostics,
        bool enableAnalytics
    )
    {
        Rebellion.Util.IO.EosBuildConfiguration.ValidateSource(target);

        if (target != BuildTarget.StandaloneOSX)
            ContentPackEditorBuild.BuildBesideGame(target, outputPath, enableDiagnostics);

        string builtPlayerPath = BuildPlayer(
            target,
            outputPath,
            enableDiagnostics,
            enableAnalytics
        );
        if (target == BuildTarget.StandaloneOSX)
            ContentPackEditorBuild.BuildBesideGame(target, builtPlayerPath, enableDiagnostics);
        return builtPlayerPath;
    }

#if UNITY_STANDALONE_OSX
    /// <summary>
    /// Builds macOS releases for both Intel and Apple Silicon.
    /// </summary>
    /// <param name="target">The desktop platform being built.</param>
    private static void ApplyBuildArchitecture(BuildTarget target)
    {
        if (target == BuildTarget.StandaloneOSX)
        {
            UnityEditor.OSXStandalone.UserBuildSettings.architecture = UnityEditor
                .Build
                .OSArchitecture
                .x64ARM64;
        }
    }
#endif

    /// <summary>
    /// Applies the release version supplied by the build environment, when present.
    /// </summary>
    private static void ApplyBuildVersion()
    {
        string buildVersion = GetOptionalArgument(_buildVersionArgument);
        if (string.IsNullOrWhiteSpace(buildVersion))
            return;

        PlayerSettings.bundleVersion = buildVersion.Trim();
    }

    /// <summary>
    /// Builds and verifies an external-content player at the requested path.
    /// </summary>
    /// <param name="target">The desktop platform to build.</param>
    /// <param name="outputPath">The player artifact path.</param>
    /// <param name="enableDiagnostics">Whether the built player may report engine diagnostics.</param>
    /// <param name="enableAnalytics">Whether the built player may send opted-in analytics.</param>
    /// <returns>The platform-correct player artifact path.</returns>
    private static string BuildPlayer(
        BuildTarget target,
        string outputPath,
        bool enableDiagnostics,
        bool enableAnalytics
    )
    {
        _ = GetDefaultArtifact(target);
        outputPath = NormalizeOutputPath(target, outputPath);
        ContentPackEditorBuild.PrepareGameBuild(target, outputPath);
        UIBuilderMenu.BuildRuntimeUI();
        string builtPlayerPath = BuildBrandedPlayer(
            target,
            outputPath,
            enableDiagnostics,
            _gameIconPath,
            new[] { _bootScenePath, _mainMenuScenePath, _strategyScenePath },
            (enableAnalytics ? new[] { _analyticsScriptingDefine } : Array.Empty<string>())
                .Concat(
                    Environment.GetCommandLineArgs().Contains(_nativeAuditArgument)
                        ? new[] { "REBELLION_NATIVE_AUDIT" }
                        : Array.Empty<string>()
                )
                .ToArray()
        );
        Rebellion.Util.IO.EosBuildConfiguration.ValidateBuiltPlayer(target, builtPlayerPath);
        return builtPlayerPath;
    }

    /// <summary>
    /// Builds a desktop application with its own icon and restores the project icon settings.
    /// </summary>
    /// <param name="target">The desktop platform to build.</param>
    /// <param name="outputPath">The normalized player artifact path.</param>
    /// <param name="enableDiagnostics">Whether the built player may report engine diagnostics.</param>
    /// <param name="iconPath">The Unity texture to embed as the desktop application icon.</param>
    /// <param name="scenes">The generated scenes to include in the player.</param>
    /// <param name="extraScriptingDefines">Build-only symbols that select companion assemblies.</param>
    /// <returns>The platform-correct player artifact path.</returns>
    internal static string BuildBrandedPlayer(
        BuildTarget target,
        string outputPath,
        bool enableDiagnostics,
        string iconPath,
        string[] scenes,
        string[] extraScriptingDefines
    )
    {
        Texture2D icon =
            AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath)
            ?? throw new FileNotFoundException("Desktop application icon not found.", iconPath);
        Texture2D[] originalDefaultIcons = PlayerSettings.GetIcons(
            NamedBuildTarget.Unknown,
            IconKind.Any
        );
        Texture2D[] originalStandaloneIcons = PlayerSettings.GetIcons(
            NamedBuildTarget.Standalone,
            IconKind.Any
        );
        try
        {
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
            PlayerSettings.SetIcons(
                NamedBuildTarget.Standalone,
                Array.Empty<Texture2D>(),
                IconKind.Any
            );
            return BuildGeneratedPlayer(
                target,
                outputPath,
                enableDiagnostics,
                scenes,
                extraScriptingDefines
            );
        }
        finally
        {
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, originalDefaultIcons, IconKind.Any);
            PlayerSettings.SetIcons(
                NamedBuildTarget.Standalone,
                originalStandaloneIcons,
                IconKind.Any
            );
        }
    }

    /// <summary>
    /// Builds the player after all generated UI and scene assets are ready.
    /// </summary>
    /// <param name="target">The desktop platform to build.</param>
    /// <param name="outputPath">The normalized player artifact path.</param>
    /// <param name="enableDiagnostics">Whether the built player may report engine diagnostics.</param>
    /// <param name="scenes">The generated scenes to include in the player.</param>
    /// <param name="extraScriptingDefines">Build-only symbols that select companion assemblies.</param>
    /// <returns>The platform-correct player artifact path.</returns>
    internal static string BuildGeneratedPlayer(
        BuildTarget target,
        string outputPath,
        bool enableDiagnostics,
        string[] scenes,
        string[] extraScriptingDefines
    )
    {
        string outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }
        string missingScene = scenes.FirstOrDefault(path => !File.Exists(path));
        if (missingScene != null)
            throw new FileNotFoundException("Generated player scene not found.", missingScene);

        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            target = target,
            options = BuildOptions.None,
            extraScriptingDefines = extraScriptingDefines,
        };

        bool originalDiagnosticsEnabled = EngineDiagnosticsSettings.enabled;
#if UNITY_STANDALONE_WIN
        OSArchitecture originalWindowsArchitecture = UnityEditor
            .WindowsStandalone
            .UserBuildSettings
            .architecture;
        string originalStandaloneDefines = PlayerSettings.GetScriptingDefineSymbols(
            NamedBuildTarget.Standalone
        );
#endif
        try
        {
            EngineDiagnosticsSettings.enabled = enableDiagnostics;
#if UNITY_STANDALONE_WIN
            if (target == BuildTarget.StandaloneWindows64)
            {
                OSArchitecture architecture = ResolveWindowsArchitecture(
                    GetOptionalArgument(_buildArchitectureArgument),
                    RuntimeInformation.ProcessArchitecture
                );
                UnityEditor.WindowsStandalone.UserBuildSettings.architecture = architecture;
                if (architecture == OSArchitecture.ARM64)
                {
                    options.extraScriptingDefines = (
                        options.extraScriptingDefines ?? Array.Empty<string>()
                    )
                        .Append(_epicWindowsArm64ScriptingDefine)
                        .ToArray();
                    PlayerSettings.SetScriptingDefineSymbols(
                        NamedBuildTarget.Standalone,
                        AppendScriptingDefine(
                            originalStandaloneDefines,
                            _epicWindowsArm64ScriptingDefine
                        )
                    );
                }
                else
                {
                    PlayerSettings.SetScriptingDefineSymbols(
                        NamedBuildTarget.Standalone,
                        originalStandaloneDefines
                            .Split(';')
                            .Where(define => define != _epicWindowsArm64ScriptingDefine)
                            .ToArray()
                    );
                }
            }
#endif
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Player build failed with result {report.summary.result}."
                );
            }

            VerifyDevelopmentContentWasNotPacked(report);
            CopyLegalDocuments(target, outputPath);

            if (!File.Exists(outputPath) && !Directory.Exists(outputPath))
            {
                throw new InvalidOperationException(
                    $"Player build output not found at {outputPath}."
                );
            }

            return outputPath;
        }
        finally
        {
            EngineDiagnosticsSettings.enabled = originalDiagnosticsEnabled;
#if UNITY_STANDALONE_WIN
            UnityEditor.WindowsStandalone.UserBuildSettings.architecture =
                originalWindowsArchitecture;
            if (
                PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Standalone)
                != originalStandaloneDefines
            )
            {
                PlayerSettings.SetScriptingDefineSymbols(
                    NamedBuildTarget.Standalone,
                    originalStandaloneDefines
                );
            }
#endif
        }
    }

    /// <summary>
    /// Adds a symbol to a semicolon-separated scripting define list unless it is already present.
    /// </summary>
    /// <param name="defines">The existing semicolon-separated defines, which may be empty.</param>
    /// <param name="define">The symbol to add.</param>
    /// <returns>The define list containing the symbol exactly once.</returns>
    internal static string AppendScriptingDefine(string defines, string define)
    {
        string[] existing = (defines ?? string.Empty).Split(
            new[] { ';' },
            StringSplitOptions.RemoveEmptyEntries
        );
        return existing.Contains(define, StringComparer.Ordinal)
            ? string.Join(";", existing)
            : string.Join(";", existing.Append(define));
    }

    /// <summary>
    /// Chooses the 64-bit Windows player architecture, preferring an explicit request and otherwise
    /// matching the editor process so local builds run natively on the machine that built them.
    /// </summary>
    /// <param name="requested">The requested architecture name, or null to match the editor.</param>
    /// <param name="editorArchitecture">The architecture of the running editor process.</param>
    /// <returns>The Windows player architecture to build.</returns>
    internal static OSArchitecture ResolveWindowsArchitecture(
        string requested,
        Architecture editorArchitecture
    )
    {
        if (string.IsNullOrWhiteSpace(requested))
        {
            return editorArchitecture == Architecture.Arm64
                ? OSArchitecture.ARM64
                : OSArchitecture.x64;
        }

        switch (requested.Trim().ToLowerInvariant())
        {
            case "x64":
            case "x86_64":
            case "amd64":
                return OSArchitecture.x64;
            case "arm64":
            case "aarch64":
                return OSArchitecture.ARM64;
            default:
                throw new InvalidOperationException(
                    $"Unsupported Windows build architecture '{requested}'. Use x64 or arm64."
                );
        }
    }

    /// <summary>
    /// Includes readable copies of the bundled documents in every desktop installation payload.
    /// </summary>
    /// <param name="target">The platform being packaged.</param>
    /// <param name="outputPath">The built player artifact path.</param>
    internal static void CopyLegalDocuments(BuildTarget target, string outputPath)
    {
        string root =
            target == BuildTarget.StandaloneOSX
                ? Path.Combine(outputPath, "Contents", "Resources")
                : Path.GetDirectoryName(outputPath);
        string destination = Path.Combine(root, "Legal");
        Directory.CreateDirectory(destination);
        foreach (string name in new[] { "EULA.txt", "Privacy.txt" })
            File.Copy(
                Path.Combine(Application.dataPath, "Legal", name),
                Path.Combine(destination, name),
                true
            );
    }

    /// <summary>
    /// Adds the desktop artifact extension when a build caller supplies only its base name.
    /// </summary>
    /// <param name="target">The desktop platform being built.</param>
    /// <param name="outputPath">The requested player artifact path.</param>
    /// <returns>The output path Unity creates for the target platform.</returns>
    private static string NormalizeOutputPath(BuildTarget target, string outputPath)
    {
        string extension = "." + GetDefaultArtifact(target).Extension;
        return !outputPath.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            ? outputPath + extension
            : outputPath;
    }

    /// <summary>
    /// Returns the conventional artifact name for a supported desktop target.
    /// </summary>
    /// <param name="target">The active Unity build target.</param>
    /// <returns>The default file name and extension.</returns>
    private static (string FileName, string Extension) GetDefaultArtifact(BuildTarget target)
    {
        switch (target)
        {
            case BuildTarget.StandaloneOSX:
                return ("rebellion2", "app");
            case BuildTarget.StandaloneWindows:
            case BuildTarget.StandaloneWindows64:
                return ("rebellion2", "exe");
            case BuildTarget.StandaloneLinux64:
                return ("rebellion2", "x86_64");
            default:
                throw new InvalidOperationException(
                    $"Rebellion player builds do not support target '{target}'."
                );
        }
    }

    /// <summary>
    /// Fails the build if editor-only preview content leaked into Unity's player data.
    /// </summary>
    /// <param name="report">The report.</param>
    private static void VerifyDevelopmentContentWasNotPacked(BuildReport report)
    {
        string[] packedDevelopmentAssets = report
            .packedAssets.SelectMany(packed => packed.contents)
            .Select(info => info.sourceAssetPath)
            .Where(IsStrippedDevelopmentAsset)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
        if (packedDevelopmentAssets.Length == 0)
            return;

        throw new InvalidOperationException(
            "Development content was packed into the player:\n"
                + string.Join("\n", packedDevelopmentAssets.Take(20))
        );
    }

    /// <summary>
    /// Determines whether a packed asset is development content that must never ship in the player.
    /// </summary>
    /// <param name="path">The packed source asset path.</param>
    /// <returns>True when the asset is stripped development content.</returns>
    private static bool IsStrippedDevelopmentAsset(string path)
    {
        if (path.StartsWith(_developmentContentAssetPrefix, StringComparison.Ordinal))
            return true;

        // Main-menu 3D models ship as GLB in the content pack; only their runtime-rendered
        // RenderTextures may remain baked in the player.
        return path.StartsWith(_developmentModelAssetPrefix, StringComparison.Ordinal)
            && !path.EndsWith(".renderTexture", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reads the requested Unity build target from the command line.
    /// </summary>
    /// <returns>The parsed build target.</returns>
    private static BuildTarget GetBuildTarget()
    {
        string value = GetRequiredArgument(_buildTargetArgument);
        if (string.Equals(value, "Win64", StringComparison.OrdinalIgnoreCase))
        {
            value = nameof(BuildTarget.StandaloneWindows64);
        }

        if (Enum.TryParse(value, true, out BuildTarget target))
        {
            return target;
        }

        throw new InvalidOperationException($"Unsupported build target '{value}'.");
    }

    /// <summary>
    /// Reads a required command-line argument value.
    /// </summary>
    /// <param name="arguments">The equivalent argument names to find.</param>
    /// <returns>The non-empty value following the argument.</returns>
    private static string GetRequiredArgument(params string[] arguments)
    {
        return GetOptionalArgument(arguments)
            ?? throw new InvalidOperationException(
                $"Required argument missing: {string.Join(" or ", arguments)}."
            );
    }

    /// <summary>
    /// Reads an optional command-line argument value.
    /// </summary>
    /// <param name="arguments">The equivalent argument names to find.</param>
    /// <returns>The non-empty value following the argument, or null when it is absent.</returns>
    private static string GetOptionalArgument(params string[] arguments)
    {
        string[] args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (
                arguments.Any(argument =>
                    string.Equals(args[i], argument, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                string value = args[i + 1];
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Determines whether a command-line switch was supplied.
    /// </summary>
    /// <param name="argument">The switch to find.</param>
    /// <returns>True when the switch is present.</returns>
    private static bool HasArgument(string argument)
    {
        return Environment
            .GetCommandLineArgs()
            .Any(value => string.Equals(value, argument, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Resolves a build output path relative to the Unity project root.
    /// </summary>
    /// <param name="path">The absolute or project-relative path to resolve.</param>
    /// <returns>The absolute output path.</returns>
    private static string ResolveProjectPath(string path)
    {
        if (Path.IsPathRooted(path))
        {
            return path;
        }

        return Path.Combine(GetProjectRoot(), path);
    }

    /// <summary>
    /// Resolves the Unity project directory that owns the Assets folder.
    /// </summary>
    /// <returns>The absolute project directory.</returns>
    private static string GetProjectRoot()
    {
        DirectoryInfo projectDirectory = Directory.GetParent(Application.dataPath);
        return projectDirectory?.FullName
            ?? throw new InvalidOperationException("Could not resolve project directory.");
    }
}
