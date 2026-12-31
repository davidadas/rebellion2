using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Game;
using Rebellion.Util.Logging;
using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Owns a frozen working-pack copy and an isolated profile for one desktop test game.
/// </summary>
public sealed class ContentEditorPlaySession : IDisposable
{
    private Process process;
    private bool disposed;
    private readonly string contentRoot;

    internal CodeModApproval PendingApproval { get; private set; }
    public string DirectoryPath { get; }
    public string RequestPath => Path.Combine(DirectoryPath, "launch.xml");
    public string ProfilePath => Path.Combine(DirectoryPath, "UserData");
    public string PackPath => Path.Combine(DirectoryPath, "Pack");

    /// <summary>
    /// Takes ownership of one newly created, private test workspace.
    /// </summary>
    /// <param name="directory">The fixture-independent temporary directory.</param>
    /// <param name="contentRootPath">The shared, read-only application and base content.</param>
    private ContentEditorPlaySession(string directory, string contentRootPath)
    {
        DirectoryPath = directory;
        contentRoot = contentRootPath;
    }

    /// <summary>
    /// Freezes current edits and checks the requested campaign without saving the author's project.
    /// </summary>
    /// <param name="project">The current working content.</param>
    /// <param name="options">The selected scenario, faction, size and difficulty.</param>
    /// <param name="cancellationToken">Cancellation before the game starts.</param>
    /// <returns>The prepared test workspace, owned by the caller until launch succeeds.</returns>
    public static async Task<ContentEditorPlaySession> PrepareAsync(
        ContentPackEditorProject project,
        ContentEditorPlayOptions options,
        CancellationToken cancellationToken = default
    )
    {
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        if (
            !Enum.IsDefined(typeof(GameSize), options.GalaxySize)
            || !Enum.IsDefined(typeof(GameDifficulty), options.Difficulty)
        )
            throw new ArgumentException(
                "Select a valid galaxy size and difficulty.",
                nameof(options)
            );
        cancellationToken.ThrowIfCancellationRequested();
        string directory = Path.Combine(
            Path.GetTempPath(),
            "rebellion2-play-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(directory);
        ContentEditorPlaySession session = new ContentEditorPlaySession(
            directory,
            project.ContentRootPath
        );
        try
        {
            Directory.CreateDirectory(session.PackPath);
            await ContentPackEditorExporter.WriteSnapshotAsync(
                project,
                session.PackPath,
                cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            using ContentPackEditorProject snapshot = ContentPackEditorStorage.OpenSnapshot(
                project,
                session.PackPath
            );
            ContentEditorPackValidator.ValidateFields(snapshot);
            ContentPack pack = ContentPackLoader.OpenFolder(
                project.ContentRootPath,
                session.PackPath,
                options.ScenarioID,
                project.Definition.ID,
                project.Definition.Version,
                snapshot.Dependencies
            );
            CampaignContentValidator.ValidateDefinitions(pack);
            GameSummary summary = pack.CreateDefaultGameSummary();
            if (!pack.Scenario.PlayableFactionIDs.Contains(options.FactionID))
                throw new ArgumentException(
                    "Select a playable faction for this scenario.",
                    nameof(options)
                );
            summary.PlayerFactionID = options.FactionID;
            summary.GalaxySize = options.GalaxySize;
            summary.Difficulty = options.Difficulty;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            ContentEditorPackValidator.ValidateStartup(pack, summary);
            Directory.CreateDirectory(session.ProfilePath);
            session.PendingApproval = CodeModStartup.Player.PrepareProfile(
                pack,
                session.ProfilePath
            );
            using FileStream output = new FileStream(
                session.RequestPath,
                FileMode.CreateNew,
                FileAccess.Write
            );
            new GameSerializer(typeof(NewGameLaunchRequest)).Serialize(
                output,
                new NewGameLaunchRequest
                {
                    PackDirectory = session.PackPath,
                    Summary = summary,
                    DependencyVersions = snapshot.Dependencies.Versions.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value
                    ),
                    DependencyProjects = snapshot.Dependencies.Projects.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value
                    ),
                }
            );
            cancellationToken.ThrowIfCancellationRequested();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Starts the bundled game and retains its temporary content until that process exits.
    /// </summary>
    /// <param name="dataPath">The editor player's Unity data path.</param>
    /// <param name="platform">The desktop player platform.</param>
    public void Launch(string dataPath, RuntimePlatform platform)
    {
        if (disposed || process != null)
            throw new InvalidOperationException(
                "This test session has already been launched or closed."
            );
        if (PendingApproval != null)
            throw new InvalidOperationException("Approve the test mod's code before launching.");
        ProcessStartInfo startInfo = CreateStartInfo(dataPath, platform);
        process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.Exited += HandleGameExited;
        try
        {
            if (!process.Start())
                throw new IOException("The test game could not be started.");
        }
        catch
        {
            process.Exited -= HandleGameExited;
            process.Dispose();
            process = null;
            throw;
        }
    }

    /// <summary>
    /// Resolves the companion game artifact and supplies structured launch arguments.
    /// </summary>
    /// <param name="dataPath">The editor player's Unity data path.</param>
    /// <param name="platform">The desktop player platform.</param>
    /// <returns>The native game process configuration.</returns>
    public ProcessStartInfo CreateStartInfo(string dataPath, RuntimePlatform platform)
    {
        string playerDirectory =
            Directory.GetParent(Path.GetFullPath(dataPath))?.FullName
            ?? throw new IOException("The editor's installation directory could not be found.");
        ProcessStartInfo info;
        string gameData;
        if (platform == RuntimePlatform.OSXPlayer)
        {
            string gameBundle =
                Directory.GetParent(playerDirectory)?.Parent?.Parent?.FullName
                ?? throw new IOException("The companion game application could not be found.");
            if (
                !gameBundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(gameBundle)
            )
                throw new IOException("The companion game application could not be found.");
            gameData = Path.Combine(gameBundle, "Contents", "Resources", "Data");
            info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            info.ArgumentList.Add("-n");
            info.ArgumentList.Add("-W");
            info.ArgumentList.Add(gameBundle);
            info.ArgumentList.Add("--args");
        }
        else
        {
            string extension = platform switch
            {
                RuntimePlatform.WindowsPlayer => ".exe",
                RuntimePlatform.LinuxPlayer => ".x86_64",
                _ => throw new InvalidOperationException(
                    "Run test games from the built desktop editor."
                ),
            };
            string executable = FindGameExecutable(playerDirectory, dataPath, extension);
            gameData = Path.Combine(
                playerDirectory,
                Path.GetFileNameWithoutExtension(executable) + "_Data"
            );
            info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = playerDirectory,
            };
        }
        if (LaunchArguments.DisableVideos)
        {
            string options = Path.Combine(gameData, "StreamingAssets", "player-options.txt");
            if (
                !File.Exists(options)
                || !File.ReadLines(options)
                    .Any(line => line.Trim() == LaunchArguments.DisableVideosFlag)
            )
                throw new IOException(
                    "The companion game cannot confirm support for disabling videos. Update or repair the game before starting a test game."
                );
            info.ArgumentList.Add(LaunchArguments.DisableVideosFlag);
        }
        info.ArgumentList.Add("-contentPath");
        info.ArgumentList.Add(contentRoot);
        info.ArgumentList.Add("-newGame");
        info.ArgumentList.Add(RequestPath);
        info.ArgumentList.Add("-userDataPath");
        info.ArgumentList.Add(ProfilePath);
        info.ArgumentList.Add("-logFile");
        info.ArgumentList.Add(Path.Combine(DirectoryPath, "Player.log"));
        return info;
    }

    /// <summary>
    /// Finds the companion Unity player by its managed data folder, including custom build names.
    /// </summary>
    /// <param name="directory">The shared installation directory.</param>
    /// <param name="editorDataPath">The current editor player's data folder.</param>
    /// <param name="extension">The platform's executable suffix.</param>
    /// <returns>The single companion game executable.</returns>
    private static string FindGameExecutable(
        string directory,
        string editorDataPath,
        string extension
    )
    {
        StringComparison comparison =
            extension == ".exe" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string[] candidates = Directory
            .EnumerateDirectories(directory, "*_Data")
            .Where(data =>
                !string.Equals(Path.GetFullPath(data), Path.GetFullPath(editorDataPath), comparison)
                && File.Exists(Path.Combine(data, "Managed", "Rebellion.App.dll"))
            )
            .Select(data => data[..^5] + extension)
            .Where(File.Exists)
            .ToArray();
        if (candidates.Length == 0)
            throw new IOException(
                "The editor couldn't find Rebellion 2 in its folder. "
                    + "Open the Content Pack Editor from the full game installation."
            );
        if (candidates.Length > 1)
            throw new IOException(
                "The editor found more than one copy of Rebellion 2 in its folder. "
                    + "Open the Content Pack Editor from a folder with only one copy of the game."
            );
        return candidates[0];
    }

    /// <summary>
    /// Releases the snapshot only after the child process has closed its content files.
    /// </summary>
    /// <param name="sender">The completed desktop process.</param>
    /// <param name="eventArgs">The process completion notification.</param>
    private void HandleGameExited(object sender, EventArgs eventArgs)
    {
        try
        {
            Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning("Test game cleanup could not complete: " + exception.Message);
        }
    }

    /// <summary>
    /// Deletes only this session's private workspace, leaving running child games and authored files intact.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        if (process?.HasExited == false)
            return;
        disposed = true;
        if (process != null)
        {
            process.Exited -= HandleGameExited;
            process.Dispose();
            process = null;
        }
        if (Directory.Exists(DirectoryPath))
            Directory.Delete(DirectoryPath, true);
    }
}
