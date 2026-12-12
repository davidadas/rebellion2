using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Opens the installed launcher when startup detects that the base content catalog is missing.
/// </summary>
internal static class StartupContentRecovery
{
    /// <summary>
    /// Identifies a missing catalog by its filename from the startup file lookup.
    /// </summary>
    /// <param name="failure">The underlying startup exception.</param>
    /// <returns>True when startup could not find the base content catalog.</returns>
    internal static bool IsMissingCatalog(Exception failure) =>
        failure is FileNotFoundException missing
        && string.Equals(
            Path.GetFileName(missing.FileName),
            "catalog.xml",
            StringComparison.Ordinal
        );

    /// <summary>
    /// Finds the launcher passed to the player or supplied by the desktop installer.
    /// </summary>
    /// <param name="dataPath">The player's Unity data directory.</param>
    /// <param name="platform">The platform running the player.</param>
    /// <param name="arguments">The current player's command-line arguments.</param>
    /// <returns>The launcher executable path, or null when it cannot be located.</returns>
    internal static string FindLauncher(
        string dataPath,
        RuntimePlatform platform,
        string[] arguments
    )
    {
        for (int index = 0; index + 1 < arguments.Length; index++)
        {
            if (arguments[index] == "-playerLauncher" && File.Exists(arguments[index + 1]))
                return arguments[index + 1];
        }

        switch (platform)
        {
            case RuntimePlatform.WindowsPlayer:
                string executable = Path.Combine(
                    Path.GetDirectoryName(dataPath),
                    "rebellion2-launcher.exe"
                );
                return File.Exists(executable) ? executable : null;
            case RuntimePlatform.OSXPlayer:
                return FindMacLauncher(dataPath);
            case RuntimePlatform.LinuxPlayer:
                string appImage = Environment.GetEnvironmentVariable("APPIMAGE");
                return File.Exists(appImage) ? appImage : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// Finds the launcher inside the host macOS application bundle.
    /// </summary>
    /// <param name="dataPath">The player's Unity data directory.</param>
    /// <returns>The launcher executable path, or null when no host contains it.</returns>
    private static string FindMacLauncher(string dataPath)
    {
        for (
            DirectoryInfo directory = new(dataPath);
            directory != null;
            directory = directory.Parent
        )
        {
            if (directory.Name != "Contents" || directory.Parent?.Extension != ".app")
                continue;

            string executable = Path.Combine(directory.FullName, "MacOS", "rebellion2-launcher");
            if (File.Exists(executable))
                return executable;
        }

        return null;
    }

    /// <summary>
    /// Starts the launcher so it can offer the appropriate content repair.
    /// </summary>
    /// <param name="launcherPath">The executable selected for this installation.</param>
    /// <returns>True when a launcher process was started.</returns>
    internal static bool TryOpenLauncher(string launcherPath)
    {
        try
        {
            using Process launcher = Process.Start(
                new ProcessStartInfo
                {
                    FileName = launcherPath,
                    WorkingDirectory = Path.GetDirectoryName(launcherPath),
                    UseShellExecute = false,
                }
            );
            return launcher != null;
        }
        catch (Win32Exception exception)
        {
            GameLogger.LogException(exception);
            return false;
        }
    }
}
