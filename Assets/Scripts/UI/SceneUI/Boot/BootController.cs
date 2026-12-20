using System;
using System.Threading.Tasks;
using Rebellion.Modding;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Controls the initial boot sequence of the application.
/// Relies on <see cref="CutsceneManager"/> for video playback orchestration.
/// </summary>
public sealed class BootController : MonoBehaviour
{
    [SerializeField]
    private ConfirmationDialogView codeConsent;

    private string[] bootVideoPaths;
    private int currentVideoIndex;

    /// <summary>
    /// Begins the boot video sequence when the scene starts.
    /// </summary>
    private async void Start()
    {
        bool loadingCode = false;
        try
        {
            NewGameLaunchRequest request = NewGameLaunchRequest.Read(
                Environment.GetCommandLineArgs()
            );
            AppBootstrap bootstrap = AppBootstrap.EnsureExists(
                request?.OpenContent(ContentPackLoader.ResolveContentRootPath())
            );
            loadingCode = true;
            var pack = bootstrap.GetContentPack();
            var mods = await Task.Run(() => pack.CodeMods);
            CodeModRuntime.RequireCodeSupport(mods);
            foreach (CodeMod mod in mods)
            {
                string key = "ApprovedCode." + mod.Manifest.ID + "." + mod.Digest;
                if (PlayerPrefs.GetInt(key) == 1)
                    continue;
                if (!await ConfirmCodeAsync(pack.FileResolver.ContentRootPath, mod))
                {
                    Application.Quit();
                    return;
                }
                PlayerPrefs.SetInt(key, 1);
                PlayerPrefs.Save();
            }
            CodeModRuntime.Start(mods);
            loadingCode = false;
            await bootstrap.InitializeMainMenuContentAsync();
            if (request != null)
            {
                GameLaunchContext.ApplyCustomGameSummary(request.Summary);
                bootstrap.LoadScene("StrategyView");
                return;
            }
            bootVideoPaths = GetVideoPaths(bootstrap.GetContentPack().Definition);
            PlayNext();
        }
        catch (Exception exception)
        {
            GameLogger.LogException(exception);
            LoadingScreenController.ShowStartupFailure(exception, loadingCode);
        }
    }

    /// <summary>
    /// Requests explicit permission before loading a new or changed assembly.
    /// </summary>
    /// <param name="contentRoot">The installed application artwork root.</param>
    /// <param name="mod">The assembly awaiting permission.</param>
    /// <returns>Whether the player trusts the mod.</returns>
    private async Task<bool> ConfirmCodeAsync(string contentRoot, CodeMod mod)
    {
        var response = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        void Accept() => response.TrySetResult(true);
        void Decline() => response.TrySetResult(false);
        using var trustedAssets = new ContentAssets(
            new ContentFileResolver(contentRoot, contentRoot)
        );
        codeConsent.InitializeContent(trustedAssets);
        codeConsent.MessageAreaTransform.GetComponent<TMPro.TextMeshProUGUI>().richText = false;
        codeConsent.Confirmed += Accept;
        codeConsent.Canceled += Decline;
        try
        {
            codeConsent.Show(
                $"Trust {mod.Manifest.ID}? Its code can access your files. Choose No to quit.",
                takeFocus: false
            );
            return await response.Task;
        }
        finally
        {
            codeConsent.Confirmed -= Accept;
            codeConsent.Canceled -= Decline;
            codeConsent.Hide();
        }
    }

    /// <summary>
    /// Resolves the two startup video addresses in playback order.
    /// </summary>
    /// <param name="definition">The active pack's settings.</param>
    /// <returns>The startup intro and opening crawl, using the built-in addresses for empty slots.</returns>
    internal static string[] GetVideoPaths(ContentPackDefinition definition) =>
        new[]
        {
            string.IsNullOrWhiteSpace(definition.StartupIntroVideoPath)
                ? ContentPackDefinition.DefaultStartupIntroVideoPath
                : definition.StartupIntroVideoPath,
            string.IsNullOrWhiteSpace(definition.OpeningCrawlVideoPath)
                ? ContentPackDefinition.DefaultOpeningCrawlVideoPath
                : definition.OpeningCrawlVideoPath,
        };

    /// <summary>
    /// Plays the next boot video in sequence.
    /// If all videos have been played, transitions to the MainMenu scene.
    /// </summary>
    private void PlayNext()
    {
        if (currentVideoIndex >= bootVideoPaths.Length)
        {
            AppBootstrap.Instance.LoadScene("MainMenu");
            return;
        }

        string path = bootVideoPaths[currentVideoIndex];
        currentVideoIndex++;

        AppBootstrap.Instance.GetCutsceneManager().Play(path, PlayNext);
    }
}
