using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Rebellion.SceneGraph;
using Rebellion.Util.Logging;
using UnityEngine;

/// <summary>
/// Owns project operations and media lifetimes for the standalone authoring workspace.
/// </summary>
public sealed class ContentPackEditorController : MonoBehaviour
{
    [SerializeField]
    private ContentPackEditorView view;

    [SerializeField]
    private string gameProductName;

    private string contentRootPath;
    private ContentPackEditorProject project;
    private ContentPackEditorWorkspaceController workspace;
    private ContentEditorModManagerController modManager;
    private ContentEditorProjectsController projects;
    private ModPackageStore packageStore;
    private readonly ThunderstoreClient thunderstore = new();
    private ThunderstorePublisher publisher;
    private ContentAssets assets;
    private ContentAssets applicationAssets;
    private bool quitApproved;
    private readonly ContentEditorOperation operation = new(Application.Quit);
    private bool audioPreviewLoading;
    private int audioPreviewRequest;
    private string previewAudioAddress;
    private ContentEditorSettingsManager settingsManager;
    private ContentEditorFileDrops fileDrops;
    private const string _colorModePreference = "ContentEditor.ColorMode";
    private const string _alphaNoticePreference = "ContentEditor.AlphaNoticeAcknowledged";

    /// <summary>
    /// Binds application operations without starting a game runtime.
    /// </summary>
    private void Awake()
    {
        UserDataPaths.ConfigureGameProfile(gameProductName);
        if (view == null)
            throw new MissingReferenceException("ContentPackEditorController has no view.");
        workspace = new ContentPackEditorWorkspaceController(view);
        publisher = new ThunderstorePublisher();
        publisher.AuthenticationRejected += HandleThunderstoreAuthenticationRejected;
        contentRootPath = ContentPackLoader.ResolveContentRootPath();
        view.CreateRequested += CreatePack;
        view.OpenRequested += ChooseOpenPack;
        view.BrowseFolderRequested += BrowsePackFolder;
        view.ImportRequested += ImportMedia;
        view.MediaReplacementRequested += ReplaceSharedMedia;
        view.OfficerStatusArtworkRequested += ApplyOfficerStatusArtwork;
        view.ArtworkCutsRequested += PreviewArtworkCuts;
        view.ArtworkEffectRequested += PreviewArtworkEffect;
        view.GameplayArtworkRequested += PreviewGameplayArtwork;
        view.SaveRequested += SavePack;
        view.ExportRequested += ExportPack;
        view.ConvertToModRequested += ConfirmConvertPack;
        packageStore = new ModPackageStore(contentRootPath, thunderstore);
        modManager = new ContentEditorModManagerController(
            view.ModManager,
            contentRootPath,
            () => project?.GetProtectedContentIDs() ?? Array.Empty<string>(),
            view.ShowPackageAction,
            RefreshPackChoices,
            packageStore,
            view.ShowMissingPack,
            page =>
            {
                view.SetWorkspaceNavigation(page);
                modManager.Show(page == ContentEditorPage.Library, refresh: false);
            },
            CloseProject,
            relocateProject: (source, target) => settingsManager.RelocateProject(source, target)
        );
        view.ModManagerRequested += ShowModManager;
        modManager.OperationChanged += view.RenderPackageOperation;
        view.CancelPackageOperationRequested += modManager.Cancel;
        view.PublishingRequested += ShowPublishing;
        view.Publishing.SaveRequested += SavePublishing;
        view.Publishing.CloseRequested += ClosePublishing;
        view.Publishing.BrowseIconRequested += BrowsePublishingIcon;
        view.Publishing.DependenciesRequested += ChoosePublishingDependencies;
        view.Publishing.ExportRequested += ExportThunderstorePackage;
        view.Publishing.CommunityRequested += OpenThunderstore;
        view.Publishing.PublishRequested += PublishThunderstorePackage;
        view.ThunderstoreConnectionRequested += ShowThunderstoreConnection;
        view.Publishing.ConnectionRequested += ShowThunderstoreConnection;
        view.Connection.ConnectRequested += ConnectThunderstore;
        view.Connection.DisconnectRequested += DisconnectThunderstore;
        view.Connection.TokenHelpRequested += OpenThunderstoreTeams;
        view.Connection.CancelRequested += CancelPublishingOperation;
        view.Publishing.CancelRequested += CancelPublishingOperation;
        view.ValidateRequested += ValidatePack;
        view.ModRuleRequested += ShowModRule;
        view.ModCompatibilityRequested += ApplyModCompatibility;
        view.MapLayoutRequested += ArrangeMap;
        view.UndoRequested += Undo;
        view.RedoRequested += Redo;
        view.CloseRequested += ClosePack;
        view.ExitRequested += RequestQuit;
        view.PlayRequested += PlayGame;
        view.BuildRequested += Build;
        view.CreateCodeRequested += CreateCode;
        view.OpenCodeRequested += OpenCode;
        view.CleanCodeRequested += CleanCode;
        view.PreviewRequested += PreviewMedia;
        view.AudioActionRequested += EditAudio;
        view.PreviewCancelled += InvalidateMediaPreview;
        Application.wantsToQuit += CanQuit;
        fileDrops = ContentEditorFileDrops.Create(Application.platform);
    }

    /// <summary>
    /// Loads shared UI artwork and discovers installed inheritance sources.
    /// </summary>
    private void Start()
    {
        RunOperation(() =>
        {
            settingsManager = new ContentEditorSettingsManager(
                Path.Combine(UserDataPaths.Root, "content-editor-settings.json"),
                new ContentEditorSettings
                {
                    ColorMode = (ContentEditorColorMode)PlayerPrefs.GetInt(_colorModePreference, 0),
                    AlphaNoticeAcknowledged = PlayerPrefs.GetInt(_alphaNoticePreference, 0) == 1,
                }
            );
            projects = new ContentEditorProjectsController(
                view.Projects,
                settingsManager,
                packageStore,
                () => project,
                () => publisher.Teams,
                OpenRecentProject,
                PublishRecentProject,
                ShowThunderstoreConnection,
                thunderstore.GetTeamPackagesAsync
            );
            view.ProjectsRequested += projects.Show;
            view.Projects.ImportRequested += ImportProject;
            view.Projects.RestoreRequested += RestoreProject;
            view.Projects.DeleteRequested += ConfirmDeleteProject;
            view.Projects.ManagePublishedRequested += ManagePublishedProject;
            projects.RefreshLocal();
            ContentEditorSettings settings = settingsManager.Load();
            view.ApplySettings(settings);
            view.ColorModeChanged += RememberColorMode;
            view.EditingModeChanged += RememberEditingMode;
            view.CodeNoticeAcknowledged += AcknowledgeCodeNotice;
            view.LayoutChanged += RememberLayout;
            applicationAssets = new ContentAssets(
                new ContentFileResolver(contentRootPath, contentRootPath)
            );
            ContentBindings.Apply(view.gameObject, applicationAssets);
            RefreshPackChoices();
            string[] arguments = Environment.GetCommandLineArgs();
            int packPathIndex = Array.IndexOf(arguments, "-packPath");
            int pageIndex = Array.IndexOf(arguments, "-startPage");
            ContentEditorPage page = ContentEditorPage.Projects;
            string folder = null;
            if (packPathIndex >= 0)
            {
                if (packPathIndex + 1 >= arguments.Length)
                    throw new ArgumentException("A content-pack folder must follow -packPath.");
                folder = arguments[packPathIndex + 1];
            }
            else if (pageIndex < 0)
                folder = settings
                    .ProjectFolders.Select(folder => ContentEditorLocalProject.Read(folder))
                    .FirstOrDefault(candidate => candidate.Error == null)
                    ?.Folder;
            else if (
                pageIndex + 1 >= arguments.Length
                || !Enum.TryParse(arguments[pageIndex + 1], true, out page)
                || !Enum.IsDefined(typeof(ContentEditorPage), page)
            )
                throw new ArgumentException(
                    "Choose Library, Browse, or Projects after -startPage."
                );

            if (folder != null)
            {
                if (settings.AlphaNoticeAcknowledged)
                    OpenStartupFolder(folder);
                else
                    view.ShowAlphaNotice(() =>
                        RunOperation(() =>
                        {
                            settingsManager.AcknowledgeAlphaNotice();
                            OpenStartupFolder(folder);
                        })
                    );
                return;
            }
            if (page == ContentEditorPage.Projects)
                view.ShowProjects();
            else
                ShowModManager(page);
            if (!settings.AlphaNoticeAcknowledged)
                view.ShowAlphaNotice(AcknowledgeAlphaNotice);
        });
    }

    /// <summary>
    /// Opens the startup project and leaves project navigation available after an error.
    /// </summary>
    /// <param name="folder">The working project chosen at startup.</param>
    private void OpenStartupFolder(string folder)
    {
        try
        {
            OpenWorkingFolder(folder);
        }
        catch
        {
            view.ShowProjects();
            throw;
        }
    }

    /// <summary>
    /// Persists explicit acknowledgement without tying it to a particular application version.
    /// </summary>
    private void AcknowledgeAlphaNotice()
    {
        RunOperation(() => settingsManager.AcknowledgeAlphaNotice());
    }

    /// <summary>
    /// Saves the editor's C# compatibility acknowledgement independently of code approvals.
    /// </summary>
    private void AcknowledgeCodeNotice() =>
        RunOperation(() => settingsManager.AcknowledgeCodeNotice());

    /// <summary>
    /// Routes native key events without losing repeated shortcuts between rendered frames.
    /// </summary>
    private void OnGUI()
    {
        Event key = Event.current;
        if (this.operation.IsRunning)
        {
            if (key.type == EventType.KeyDown && key.keyCode == KeyCode.Escape)
            {
                operation.Cancel();
                key.Use();
            }
            return;
        }
        view.HandleKeyboardShortcut(key);
    }

    /// <summary>
    /// Dispatches native file drops through the editor's current image import targets.
    /// </summary>
    private void Update()
    {
        if (fileDrops == null || !fileDrops.TryRead(out var drop))
            return;
        RunOperation(() =>
        {
            if (project == null)
                return;
            Vector2 position = drop.Position * new Vector2(Screen.width, Screen.height);
            view.TryImportDroppedImage(position, drop.Files, ImportSelectedMedia);
        });
    }

    /// <summary>
    /// Releases all subscriptions before destroying project-owned media.
    /// </summary>
    private void OnDestroy()
    {
        fileDrops?.Dispose();
        operation.Dispose();
        if (projects != null)
        {
            view.ProjectsRequested -= projects.Show;
            view.Projects.ImportRequested -= ImportProject;
            view.Projects.RestoreRequested -= RestoreProject;
            view.Projects.DeleteRequested -= ConfirmDeleteProject;
            view.Projects.ManagePublishedRequested -= ManagePublishedProject;
            projects.Dispose();
        }
        modManager?.Dispose();
        if (publisher != null)
        {
            publisher.AuthenticationRejected -= HandleThunderstoreAuthenticationRejected;
            publisher.Dispose();
        }
        Application.wantsToQuit -= CanQuit;
        if (view != null)
        {
            view.StopAudioPreview();
            view.CreateRequested -= CreatePack;
            view.OpenRequested -= ChooseOpenPack;
            view.BrowseFolderRequested -= BrowsePackFolder;
            view.ImportRequested -= ImportMedia;
            view.MediaReplacementRequested -= ReplaceSharedMedia;
            view.OfficerStatusArtworkRequested -= ApplyOfficerStatusArtwork;
            view.ArtworkCutsRequested -= PreviewArtworkCuts;
            view.ArtworkEffectRequested -= PreviewArtworkEffect;
            view.GameplayArtworkRequested -= PreviewGameplayArtwork;
            view.SaveRequested -= SavePack;
            view.ExportRequested -= ExportPack;
            view.ConvertToModRequested -= ConfirmConvertPack;
            view.ModManagerRequested -= ShowModManager;
            modManager.OperationChanged -= view.RenderPackageOperation;
            view.CancelPackageOperationRequested -= modManager.Cancel;
            view.PublishingRequested -= ShowPublishing;
            view.Publishing.SaveRequested -= SavePublishing;
            view.Publishing.CloseRequested -= ClosePublishing;
            view.Publishing.BrowseIconRequested -= BrowsePublishingIcon;
            view.Publishing.DependenciesRequested -= ChoosePublishingDependencies;
            view.Publishing.ExportRequested -= ExportThunderstorePackage;
            view.Publishing.CommunityRequested -= OpenThunderstore;
            view.Publishing.PublishRequested -= PublishThunderstorePackage;
            view.ThunderstoreConnectionRequested -= ShowThunderstoreConnection;
            view.Publishing.ConnectionRequested -= ShowThunderstoreConnection;
            view.Connection.ConnectRequested -= ConnectThunderstore;
            view.Connection.DisconnectRequested -= DisconnectThunderstore;
            view.Connection.TokenHelpRequested -= OpenThunderstoreTeams;
            view.Connection.CancelRequested -= CancelPublishingOperation;
            view.Publishing.CancelRequested -= CancelPublishingOperation;
            view.ValidateRequested -= ValidatePack;
            view.ModRuleRequested -= ShowModRule;
            view.ModCompatibilityRequested -= ApplyModCompatibility;
            view.MapLayoutRequested -= ArrangeMap;
            view.UndoRequested -= Undo;
            view.RedoRequested -= Redo;
            view.CloseRequested -= ClosePack;
            view.ExitRequested -= RequestQuit;
            view.ColorModeChanged -= RememberColorMode;
            view.EditingModeChanged -= RememberEditingMode;
            view.CodeNoticeAcknowledged -= AcknowledgeCodeNotice;
            view.LayoutChanged -= RememberLayout;
            view.PlayRequested -= PlayGame;
            view.BuildRequested -= Build;
            view.CreateCodeRequested -= CreateCode;
            view.OpenCodeRequested -= OpenCode;
            view.CleanCodeRequested -= CleanCode;
            view.PreviewRequested -= PreviewMedia;
            view.AudioActionRequested -= EditAudio;
            view.PreviewCancelled -= InvalidateMediaPreview;
        }
        workspace?.Dispose();
        assets?.Dispose();
        applicationAssets?.Dispose();
    }

    /// <summary>
    /// Resolves preview media while rejecting results from closed projects and superseded requests.
    /// </summary>
    /// <param name="mediaType">The type of asset to preview.</param>
    /// <param name="address">The selected content address or directory item.</param>
    /// <param name="resolution">The chosen fullscreen video resolution, if applicable.</param>
    private async void PreviewMedia(
        ContentPackEditorMediaType mediaType,
        string address,
        Vector2Int? resolution
    )
    {
        if (string.IsNullOrWhiteSpace(address))
            return;
        int request = audioPreviewRequest;
        try
        {
            if (mediaType == ContentPackEditorMediaType.Image)
            {
                Texture2D texture = assets.GetTexture(address);
                if (texture == null)
                    throw new FileNotFoundException(
                        "Image could not be opened. Check the file or use Import."
                    );
                view.ShowImagePreview(
                    texture,
                    address,
                    OpenAssetLocation(ResolveArtworkAddress(address))
                );
            }
            else if (mediaType == ContentPackEditorMediaType.Model)
            {
                string model =
                    assets.ResolveFile(address, ".glb")
                    ?? throw new FileNotFoundException(
                        "Model could not be opened. Check the file or use Import."
                    );
                await view.ShowModelPreviewAsync(assets, address, OpenAssetLocation(model));
            }
            else if (mediaType == ContentPackEditorMediaType.Video && resolution is { } size)
            {
                view.ShowVideoPreview(assets.GetVideoUrl(address), size);
            }
            else if (mediaType == ContentPackEditorMediaType.Audio)
            {
                if (
                    previewAudioAddress == address
                    && (view.IsPreviewAudioPlaying || audioPreviewLoading)
                )
                {
                    view.StopAudioPreview();
                    return;
                }
                view.StopAudioPreview();
                previewAudioAddress = address;
                audioPreviewLoading = true;
                request = audioPreviewRequest;
                ContentAssets requestedAssets = assets;
                AudioClip clip = await assets.LoadAudioAsync(address);
                if (this != null && assets == requestedAssets && audioPreviewRequest == request)
                {
                    audioPreviewLoading = false;
                    view.PlayPreviewAudio(clip);
                }
            }
            else
                view.RenderStatus(
                    "Asset file: " + assets.ResolveFile(address, Path.GetExtension(address)),
                    false
                );
        }
        catch (Exception exception)
        {
            if (
                this != null
                && (mediaType != ContentPackEditorMediaType.Audio || request == audioPreviewRequest)
            )
            {
                audioPreviewLoading = false;
                if (mediaType == ContentPackEditorMediaType.Audio)
                    view.StopAudioPreview();
                ReportError(
                    exception,
                    exception is ArgumentException ? "Use Import to choose a content file." : null
                );
            }
        }
    }

    /// <summary>
    /// Creates the file-location action for a resolved content file.
    /// </summary>
    /// <param name="file">The effective image or model file, including inherited content.</param>
    /// <returns>The action that opens its containing folder, when known.</returns>
    private static Action OpenAssetLocation(string file) =>
        file == null
            ? null
            : () => Application.OpenURL(new Uri(Path.GetDirectoryName(file)).AbsoluteUri);

    /// <summary>
    /// Invalidates an outstanding preview when its UI is stopped, rebound, or destroyed.
    /// </summary>
    private void InvalidateMediaPreview()
    {
        audioPreviewRequest++;
        previewAudioAddress = null;
        audioPreviewLoading = false;
    }

    /// <summary>
    /// Resolves the selected recording, then refreshes content bindings after a file change.
    /// </summary>
    /// <param name="clip">The recording in the visible inspector.</param>
    /// <param name="action">The requested preview or edit.</param>
    private async void EditAudio(ContentEditorAudioClip clip, ContentEditorAudioAction action)
    {
        if (action == ContentEditorAudioAction.Preview)
        {
            PreviewMedia(ContentPackEditorMediaType.Audio, clip.Address, null);
            if (audioPreviewLoading || view.IsPreviewAudioPlaying)
                view.ShowAudioPreview(clip);
            return;
        }
        await RunOperationAsync(async cancellationToken =>
        {
            if (project == null || !view.CommitFields())
                return;
            ContentPackEditorProject owner = project;
            owner.RequireOwnedRecord(clip.Field.Record);
            if (action == ContentEditorAudioAction.Restore)
                ContentEditorAudioEdits.Restore(owner, clip);
            else
            {
                bool append = action == ContentEditorAudioAction.Add;
                string source = await ContentEditorFileDialog.OpenFileAsync(
                    clip.FilePath != null
                        ? Path.GetDirectoryName(clip.FilePath)
                        : owner.PackRootPath,
                    ContentEditorAudioEdits.Extensions(clip, append),
                    cancellationToken
                );
                if (string.IsNullOrEmpty(source) || project != owner)
                    return;
                ContentEditorAudioEdits.Import(owner, clip, source, append);
            }
            OpenProject(owner);
            if (action is ContentEditorAudioAction.Add or ContentEditorAudioAction.Replace)
                view.ShowEditedAudioClip(clip, action == ContentEditorAudioAction.Add);
        });
    }

    /// <summary>
    /// Remembers only the editor appearance in the companion application's preferences.
    /// </summary>
    /// <param name="mode">The selected presentation.</param>
    private void RememberColorMode(ContentEditorColorMode mode)
    {
        RunOperation(() => settingsManager.SaveColorMode(mode));
    }

    /// <summary>
    /// Saves the author's explicit editing mode choice.
    /// </summary>
    /// <param name="advanced">Whether the author chose the full editor.</param>
    private void RememberEditingMode(bool advanced) =>
        RunOperation(() => settingsManager.SaveEditingMode(advanced));

    /// <summary>
    /// Persists content zoom and the splitter position as application preferences.
    /// </summary>
    /// <param name="zoom">The content scale.</param>
    /// <param name="split">The navigation width fraction.</param>
    private void RememberLayout(float zoom, float split) =>
        RunOperation(() => settingsManager.SaveLayout(zoom, split));

    /// <summary>
    /// Creates an editable starter project and opens it in the preferred IDE.
    /// </summary>
    private void CreateCode() =>
        RunOperation(() =>
        {
            var code = new ContentEditorCodeProject(project);
            code.Create();
            view.RenderStatus("Created Source/RebellionMod.csproj.", false);
            ContentEditorIde.Open(code);
        });

    /// <summary>
    /// Opens the project or reveals its source folder.
    /// </summary>
    /// <param name="choice">Optional preferred application.</param>
    /// <param name="folder">Whether to reveal the directory instead.</param>
    private void OpenCode(string choice, bool folder) =>
        RunOperation(() =>
            ContentEditorIde.Open(new ContentEditorCodeProject(project), choice, folder: folder)
        );

    /// <summary>
    /// Removes the generated gameplay assembly without touching source files.
    /// </summary>
    private void CleanCode() =>
        RunOperation(() =>
        {
            new ContentEditorCodeProject(project).Clean();
            view.RenderStatus("Removed the compiled mod DLL.", false);
        });

    /// <summary>
    /// Runs an explicit code build using the standard cancellation controls.
    /// </summary>
    private async void Build() =>
        await RunOperationAsync(async token =>
        {
            if (await EnsureBuiltAsync(token))
                view.RenderStatus(
                    "Build succeeded. "
                        + Path.GetFileName(new ContentEditorCodeProject(project).Output),
                    false
                );
        });

    /// <summary>
    /// Prevents test or release operations from consuming an outdated DLL.
    /// </summary>
    /// <param name="token">The active operation token.</param>
    /// <returns>Whether the operation may continue.</returns>
    private async Task<bool> EnsureBuiltAsync(CancellationToken token)
    {
        if (!ContentEditorCodeProject.Available(project))
            return true;
        var code = new ContentEditorCodeProject(project);
        if (!code.RequiresBuild(token))
            return true;
        view.RenderStatus("Building C# mod. Press Escape to cancel.", false);
        try
        {
            var issues = await code.BuildAsync(token);
            if (issues.Count == 0)
                return true;
            if (view.Publishing.IsOpen)
                ClosePublishing();
            view.RenderBuildErrors(
                issues,
                issue => RunOperation(() => ContentEditorIde.Open(code, issue: issue))
            );
        }
        catch (ContentEditorCodeProject.MissingSdkException error)
        {
            if (view.Publishing.IsOpen)
                ClosePublishing();
            view.RenderStatus(error.Message, true);
            view.ShowMissingSdk();
        }
        return false;
    }

    /// <summary>
    /// Launches the actual game using an isolated snapshot of the current authored content.
    /// </summary>
    /// <param name="options">The requested playable faction and generation choices.</param>
    private async void PlayGame(ContentEditorPlayOptions options)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (project == null || !view.CheckEventConnections() || !view.CommitFields())
                return;
            if (!await EnsureBuiltAsync(cancellationToken))
                return;
            view.RenderStatus("Preparing test game. Press Escape to cancel.", false);
            ContentEditorPlaySession session = await ContentEditorPlaySession.PrepareAsync(
                project,
                options,
                cancellationToken
            );
            if (session.PendingApproval is CodeModApproval pending)
            {
                session.Dispose();
                view.RenderStatus("Test game requires code approval.", false);
                view.ShowPackageAction(
                    CodeModApprovalPrompt.Format(pending, showChoices: false),
                    "Approve and test",
                    () =>
                        RunOperation(() =>
                        {
                            pending.Approve();
                            PlayGame(options);
                        }),
                    CodeModApprovalPrompt.Reminder
                );
                return;
            }
            try
            {
                session.Launch(Application.dataPath, Application.platform);
            }
            catch
            {
                session.Dispose();
                throw;
            }
            view.RenderStatus(
                "Test game opened. Its saves and settings are separate from your normal games.",
                false
            );
        });
    }

    /// <summary>
    /// Refreshes all selectable releases at startup and after the installed library changes.
    /// </summary>
    private void RefreshPackChoices() =>
        view.Initialize(
            ContentPackLoader.DiscoverPackReleases(contentRootPath, includeInstalledReleases: true),
            contentRootPath
        );

    /// <summary>
    /// Creates a working project after the author handles pending edits.
    /// </summary>
    /// <param name="basePack">The installed inheritance source, or null for an independent game pack.</param>
    /// <param name="packID">The new identity.</param>
    /// <param name="displayName">The new display name.</param>
    /// <param name="version">The initial version.</param>
    /// <param name="folder">The new working folder.</param>
    /// <param name="asMod">Whether to create a stackable mod.</param>
    private void CreatePack(
        ContentPackDefinition basePack,
        string packID,
        string displayName,
        string version,
        string folder,
        bool asMod
    )
    {
        bool clientOnly = asMod && view.CreatesVisualMod;
        bool allPacks = asMod && view.CreatesUniversalMod;
        ContinueAfterChanges(() =>
        {
            try
            {
                ContentEditorPaths.VerifyProjectParent(folder);
                OpenProject(
                    ContentPackEditorStorage.CreateInFolder(
                        contentRootPath,
                        basePack?.ID,
                        Path.Combine(folder, packID),
                        packID,
                        displayName,
                        version,
                        asMod: asMod,
                        basePackVersion: basePack?.Version,
                        clientOnly: clientOnly,
                        allPacks: allPacks
                    )
                );
            }
            catch (Exception exception)
                when (!modManager.IsBusy
                    && ContentPackNotFoundException.FromException(exception) != null
                )
            {
                GameLogger.Warning(exception.ToString());
                modManager.RecoverMissingPack(
                    ContentPackNotFoundException.FromException(exception),
                    () => CreatePack(basePack, packID, displayName, version, folder, asMod)
                );
            }
        });
    }

    /// <summary>
    /// Opens a working pack independently of the installation directory.
    /// </summary>
    /// <param name="folder">The folder containing the package manifest.</param>
    private void OpenFolder(string folder)
    {
        ContinueAfterChanges(() => OpenWorkingFolder(folder));
    }

    /// <summary>
    /// Opens a working package after the author supplies any missing package type.
    /// </summary>
    /// <param name="folder">The folder containing the package manifest.</param>
    /// <param name="afterOpen">An optional action to perform after a successful open.</param>
    private void OpenWorkingFolder(string folder, Action afterOpen = null)
    {
        ContentEditorPaths.VerifyProjectLocation(contentRootPath, folder);
        string manifest = ContentPackageManifest.Find(folder, ContentPackageType.GamePack);
        if (ContentPackageManifest.ReadType(manifest) == ContentPackageType.Unknown)
        {
            view.ChoosePackageType(type =>
                RunOperation(() =>
                {
                    ContentPackEditorStorage.SetPackageType(contentRootPath, folder, type);
                    OpenWorkingFolder(folder, afterOpen);
                })
            );
            return;
        }
        try
        {
            OpenProject(ContentPackEditorStorage.OpenFolder(contentRootPath, folder));
        }
        catch (Exception exception)
            when (!modManager.IsBusy
                && ContentPackNotFoundException.FromException(exception) != null
            )
        {
            GameLogger.Warning(exception.ToString());
            modManager.RecoverMissingPack(
                ContentPackNotFoundException.FromException(exception),
                () => ContinueAfterChanges(() => OpenWorkingFolder(folder, afterOpen))
            );
            return;
        }
        afterOpen?.Invoke();
    }

    /// <summary>
    /// Resumes an open editor without rebuilding its draft, or opens another remembered folder safely.
    /// </summary>
    /// <param name="folder">The selected local working folder.</param>
    private void OpenRecentProject(string folder)
    {
        if (!view.CanUseProjects)
            return;
        if (!ContentPackageManifest.Exists(folder))
            ChooseProjectFolder(folder);
        else if (project?.ProjectRootPath == folder)
            view.EditCurrentProject();
        else
            OpenFolder(folder);
    }

    /// <summary>
    /// Imports a release while leaving the active project's draft untouched.
    /// </summary>
    /// <param name="package">The published package to import.</param>
    private async void ImportProject(ThunderstorePackage package)
    {
        if (!view.CanUseProjects)
            return;
        await RunOperationAsync(async token =>
        {
            bool created = await projects.ImportAsync(
                package,
                (message, _) => ReportValidationProgress(message),
                token
            );
            if (this != null)
                view.RenderStatus(
                    created
                        ? $"Imported {package.DisplayName}."
                        : $"Linked {package.DisplayName} to your existing project. Local files are unchanged.",
                    false
                );
        });
    }

    /// <summary>
    /// Restores the backup selected on the Projects page and opens its new working copy.
    /// </summary>
    /// <param name="item">The missing project and the backup shown on its row.</param>
    private void RestoreProject(ContentEditorLocalProject item)
    {
        if (!view.CanUseProjects || item.BackupFolder == null)
            return;
        ContinueAfterChanges(() =>
            RunOperation(() =>
            {
                string restored = packageStore.RestoreMissingProject(
                    item.Folder,
                    item.BackupFolder
                );
                if (restored == null)
                {
                    projects.RefreshLocal();
                    throw new IOException(
                        "The backup or project folder changed. Check the updated project list."
                    );
                }
                settingsManager.RelocateProject(item.Folder, restored);
                projects.RefreshLocal();
                OpenWorkingFolder(restored);
            })
        );
    }

    /// <summary>
    /// Opens publishing for a local project after resolving any pending edits in another project.
    /// </summary>
    /// <param name="folder">The selected working folder.</param>
    private void PublishRecentProject(string folder)
    {
        if (!view.CanUseProjects)
            return;
        if (project?.ProjectRootPath == folder)
        {
            ShowPublishing();
            return;
        }
        ContinueAfterChanges(() => OpenWorkingFolder(folder, ShowPublishing));
    }

    /// <summary>
    /// Confirms deletion and closes an open project through the usual unsaved-changes flow.
    /// </summary>
    /// <param name="item">The working project selected in Projects.</param>
    private void ConfirmDeleteProject(ContentEditorLocalProject item)
    {
        if (!view.CanUseProjects)
            return;
        RunOperation(() =>
        {
            var current = project;
            bool dependency = current?.UsesDependencyFolder(item.Folder) == true;
            bool close =
                dependency
                || (
                    current != null
                    && ContentEditorPaths.Contains(item.Folder, current.ProjectRootPath)
                );
            if (close)
                ContentPackEditorStorage.ValidateLocalProjectRemoval(
                    contentRootPath,
                    item.Folder,
                    packageStore,
                    null
                );
            view.ConfirmDeleteProject(
                item.Name,
                item.Folder,
                () =>
                {
                    if (current != project)
                        return;
                    if (close)
                        RunOperation(() =>
                        {
                            item.VerifyDeletionTarget();
                            CloseProject(() => DeleteLocalProject(item));
                        });
                    else
                        DeleteLocalProject(item);
                },
                dependency ? current.DisplayName : null
            );
        });
    }

    /// <summary>
    /// Deletes the selected project and refreshes local inventory and remembered folders.
    /// </summary>
    /// <param name="item">The confirmed working project.</param>
    private void DeleteLocalProject(ContentEditorLocalProject item) =>
        RunOperation(() =>
        {
            InstalledModContent removed = ContentPackEditorStorage.DeleteLocalProject(
                contentRootPath,
                item,
                packageStore,
                project
            );
            settingsManager.ForgetProject(item.Folder);
            modManager.RefreshAfterRemoval(new[] { removed });
            projects.RefreshLocal();
            view.Projects.ShowLocalStatus($"Deleted {item.Name}.");
        });

    /// <summary>
    /// Hands package management to the authenticated Thunderstore listing.
    /// </summary>
    /// <param name="item">The published package owned by a connected team.</param>
    private void ManagePublishedProject(ThunderstorePackage item)
    {
        if (
            !Uri.TryCreate(item.package_url, UriKind.Absolute, out Uri url)
            || url.Scheme != Uri.UriSchemeHttps
            || url.Host != "thunderstore.io"
        )
            return;
        view.ShowPackageAction(
            $"Manage {item.DisplayName} on Thunderstore. Sign in as a team member and choose Manage Package to change its deprecation status.",
            "Open Thunderstore",
            () => Application.OpenURL(url.AbsoluteUri),
            null
        );
    }

    /// <summary>
    /// Selects a working pack folder through the native picker before handling pending project edits.
    /// </summary>
    private void ChooseOpenPack() => ChooseProjectFolder(null);

    /// <summary>
    /// Replaces a missing project link only after the chosen folder has opened successfully.
    /// </summary>
    /// <param name="missing">The stale path to forget, or null for a regular open.</param>
    private async void ChooseProjectFolder(string missing)
    {
        string folder = null;
        await RunOperationAsync(async cancellationToken =>
        {
            string projectsRoot = ContentFileResolver.ResolveProjectsRootPath(contentRootPath);
            Directory.CreateDirectory(projectsRoot);
            folder = await ContentEditorFileDialog.OpenFolderAsync(projectsRoot, cancellationToken);
        });
        if (string.IsNullOrEmpty(folder) || this == null)
            return;
        RunOperation(() =>
        {
            if (!ContentPackageManifest.Exists(folder))
                throw new ArgumentException("Choose a folder with a package manifest.");
            if (missing == null || missing == folder)
                OpenFolder(folder);
            else
                ContinueAfterChanges(() =>
                    OpenWorkingFolder(
                        folder,
                        () =>
                        {
                            settingsManager.ForgetProject(missing);
                            projects.RefreshLocal();
                        }
                    )
                );
        });
    }

    /// <summary>
    /// Selects a creation destination without giving the dialog ownership of filesystem operations.
    /// </summary>
    /// <param name="currentFolder">The parent directory entered in the creation form.</param>
    private async void BrowsePackFolder(string currentFolder)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (
                currentFolder == ContentFileResolver.ResolveProjectsRootPath(contentRootPath)
                || currentFolder == ContentFileResolver.ResolveModsRootPath(contentRootPath)
            )
                Directory.CreateDirectory(currentFolder);
            string initial = Directory.Exists(currentFolder)
                ? currentFolder
                : Path.GetDirectoryName(currentFolder);
            string folder = await ContentEditorFileDialog.OpenFolderAsync(
                initial,
                cancellationToken
            );
            if (!string.IsNullOrEmpty(folder))
                view.SetPackLocation(folder);
        });
    }

    /// <summary>
    /// Confirms an explicit request to share one officer status image across every faction.
    /// </summary>
    /// <param name="field">The selected status image whose assignments will be shared.</param>
    private void ApplyOfficerStatusArtwork(ContentPackEditorField field)
    {
        RunOperation(() =>
        {
            if (project == null || !view.CommitFields())
                return;
            project.RequireOwnedRecord(field.Record);
            int count = project
                .GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Count(record => record.Kind == "Officer");
            view.ConfirmOfficerStatusArtwork(
                field,
                count,
                () =>
                    RunOperation(() =>
                    {
                        int changed = project.ApplyOfficerStatusArtwork(field);
                        OpenProject(project);
                        view.RenderStatus(
                            $"Artwork applied to {changed} officers. Undo restores their previous images.",
                            false
                        );
                    })
            );
        });
    }

    /// <summary>
    /// Imports a selected file and applies its content address through the project's normal editing API.
    /// </summary>
    /// <param name="field">The field receiving the imported content address.</param>
    private async void ImportMedia(ContentPackEditorField field)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (project == null || !view.CommitFields())
                return;
            string source = await ContentEditorFileDialog.OpenFileAsync(
                field.MediaType switch
                {
                    ContentPackEditorMediaType.Image => GetImageImportDirectory(),
                    ContentPackEditorMediaType.Model => project.PackRootPath,
                    _ => GetAssetPickerDirectory(field),
                },
                field.MediaExtensions,
                cancellationToken
            );
            if (!string.IsNullOrEmpty(source))
                ImportSelectedMedia(field, source);
        });
    }

    /// <summary>
    /// Confirms a shared image replacement that writes only into the working pack.
    /// </summary>
    /// <param name="field">The selected planet artwork slot.</param>
    private async void ReplaceSharedMedia(ContentPackEditorField field)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (project == null || !view.CommitFields())
                return;
            project.RequireOwnedRecord(field.Record);
            string target =
                ContentEditorPlanetArtwork.GetReplacementPath(project, field)
                ?? throw new ArgumentException("Choose an existing pack image.");
            string source = await ContentEditorFileDialog.OpenFileAsync(
                GetImageImportDirectory(),
                field.MediaExtensions,
                cancellationToken
            );
            if (!string.IsNullOrEmpty(source))
                view.ConfirmMediaReplacement(
                    Path.GetFileName(target),
                    ContentPackEditorStorage.HasMatchingMediaFormat(source, target)
                        ? () =>
                            RunOperation(() =>
                            {
                                ContentEditorPlanetArtwork.Replace(project, field, source);
                                RememberImageImportDirectory(source);
                                OpenProject(project);
                            })
                        : null,
                    () => RunOperation(() => ApplyMediaImport(field, source, false))
                );
        });
    }

    /// <summary>
    /// Uses the same preview and replacement flow for selected and dropped files.
    /// </summary>
    /// <param name="field">The media slot receiving the file.</param>
    /// <param name="source">The selected or dropped file.</param>
    private void ImportSelectedMedia(ContentPackEditorField field, string source)
    {
        if (
            !field.MediaExtensions.Contains(
                Path.GetExtension(source),
                StringComparer.OrdinalIgnoreCase
            )
        )
            throw new ArgumentException("Unsupported file type.");
        if (!File.Exists(source))
            throw new FileNotFoundException("The selected media file does not exist.", source);
        if (ContentEditorPlanetArtwork.IsImageField(field))
        {
            ApplyMediaImport(field, source, false);
            return;
        }
        string current = ContentPackEditorStorage.GetReplaceableAssetPath(project, field);
        if (current == null)
        {
            ApplyMediaImport(field, source, false);
            return;
        }
        Action replace = ContentPackEditorStorage.HasMatchingMediaFormat(source, current)
            ? () => RunOperation(() => ApplyMediaImport(field, source, true))
            : null;
        view.ConfirmMediaReplacement(
            Path.GetFileName(current),
            replace,
            () => RunOperation(() => ApplyMediaImport(field, source, false))
        );
    }

    /// <summary>
    /// Opens image imports in the last source folder, falling back to the current pack.
    /// </summary>
    /// <returns>The starting directory for an image picker.</returns>
    private string GetImageImportDirectory()
    {
        string previous = settingsManager.Load().ImageImportDirectory;
        return Directory.Exists(previous) ? previous : project.PackRootPath;
    }

    /// <summary>
    /// Records the source folder without interrupting a successful image import.
    /// </summary>
    /// <param name="source">The successfully imported image.</param>
    private void RememberImageImportDirectory(string source)
    {
        try
        {
            settingsManager.SaveImageImportDirectory(Path.GetDirectoryName(source));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning(
                "The image import folder could not be remembered: " + exception.Message
            );
        }
    }

    /// <summary>
    /// Opens non-image imports beside the asset currently resolved by the pack.
    /// </summary>
    /// <param name="field">The field being changed.</param>
    /// <returns>The current file's folder, or the pack folder for a new image.</returns>
    private string GetAssetPickerDirectory(ContentPackEditorField field)
    {
        if (!string.IsNullOrWhiteSpace(field.Value))
            try
            {
                string address = field.GetMediaAddress(field.Value);
                foreach (string extension in field.MediaExtensions)
                {
                    string file = assets.ResolveFile(address, extension);
                    if (file != null)
                        return Path.GetDirectoryName(file);
                }
            }
            catch (ArgumentException)
            {
                // An unresolved address can still be repaired through the file picker.
            }
        return project.PackRootPath;
    }

    /// <summary>
    /// Applies one selected media file either in place or as a separately addressed pack asset.
    /// </summary>
    /// <param name="field">The media field receiving the selected file.</param>
    /// <param name="source">The absolute selected file path.</param>
    /// <param name="replace">Whether to overwrite the field's current pack-owned file.</param>
    private void ApplyMediaImport(ContentPackEditorField field, string source, bool replace)
    {
        if (project == null)
            return;
        bool shipModel = ContentPackEditorFieldMetadata.IsShipModelPath(field);
        if (shipModel)
        {
            using (project.BeginEdit("Change ship model"))
            {
                string address = field.Value;
                if (replace)
                    ContentPackEditorStorage.ReplaceAsset(project, source, field);
                else
                    address = ContentPackEditorStorage.ImportAsset(project, source, field);
                project.SetField(field, address);
            }
            OpenProject(project);
            return;
        }

        if (replace)
        {
            ContentPackEditorStorage.ReplaceAsset(project, source, field);
            if (field.MediaType == ContentPackEditorMediaType.Image)
                RememberImageImportDirectory(source);
            OpenProject(project);
            return;
        }

        ContentPackEditorField[] emptyCuts = GetFirstArtworkCutTargets(field);
        using (
            project.BeginEdit(
                field.MediaType == ContentPackEditorMediaType.Audio
                    ? "Import audio clip"
                    : "Import artwork"
            )
        )
        {
            string address = ContentPackEditorStorage.ImportAsset(project, source, field);
            if (field.IsList)
                project.SetFieldValues(
                    field,
                    field.Values.Where(value => !string.IsNullOrWhiteSpace(value)).Append(address)
                );
            else
                project.SetField(field, address);
        }
        if (field.MediaType == ContentPackEditorMediaType.Image)
            RememberImageImportDirectory(source);
        OpenProject(project);
        if (emptyCuts.Length > 0)
        {
            Vector2Int sourceSize = GetArtworkSourceSize(field);
            emptyCuts = emptyCuts
                .Where(target =>
                    ContentEditorUnitArtworkLayout.TryGetCutDimensions(
                        field,
                        target,
                        sourceSize,
                        out _
                    )
                )
                .ToArray();
        }
        if (emptyCuts.Length > 0)
            view.ConfirmFirstArtworkCuts(
                emptyCuts.Length,
                () => PreviewArtworkCuts(field, emptyCuts)
            );
    }

    /// <summary>
    /// Finds the empty standard slots to check after importing a unit's first image.
    /// </summary>
    /// <param name="source">The field receiving the image.</param>
    /// <returns>The empty cut destinations, when the unit has no previous artwork.</returns>
    private ContentPackEditorField[] GetFirstArtworkCutTargets(ContentPackEditorField source)
    {
        if (
            !ContentEditorUnitArtworkLayout.IsCutSource(source)
            || ResolveArtworkFile(source) != null
        )
            return Array.Empty<ContentPackEditorField>();
        var others = ContentEditorUnitArtworkLayout
            .GetMembers(source.Record)
            .Where(member => member != source.MemberName)
            .Select(source.Record.GetField)
            .Where(ContentEditorUnitArtworkLayout.IsCutSource)
            .ToArray();
        return others.Any(field => ResolveArtworkFile(field) != null)
            ? Array.Empty<ContentPackEditorField>()
            : others
                .Where(field =>
                    ContentEditorUnitArtworkLayout.IsCutTarget(field)
                    && string.IsNullOrWhiteSpace(field.Value)
                )
                .ToArray();
    }

    /// <summary>
    /// Generates preview textures from the exact PNGs the author can choose to save.
    /// </summary>
    /// <param name="source">The large source image field.</param>
    /// <param name="targets">The ordinary output fields to replace with generated PNGs.</param>
    private void PreviewArtworkCuts(
        ContentPackEditorField source,
        IReadOnlyList<ContentPackEditorField> targets
    )
    {
        RunOperation(() =>
        {
            if (project == null || source == null || targets == null || targets.Count == 0)
                return;
            project.RequireOwnedRecord(source.Record);
            if (string.IsNullOrWhiteSpace(source.Value))
                throw new InvalidOperationException("Choose a large source image first.");
            string sourcePath =
                ResolveArtworkFile(source)
                ?? throw new FileNotFoundException("The selected source image could not be found.");
            Vector2Int sourceSize = GetArtworkSourceSize(source);

            var outputs = targets
                .Distinct()
                .Select(field =>
                {
                    project.RequireOwnedRecord(field.Record);
                    if (field.Record.Element != source.Record.Element)
                        throw new ArgumentException("Artwork outputs must belong to one unit.");
                    if (
                        !ContentEditorUnitArtworkLayout.TryGetCutDimensions(
                            source,
                            field,
                            sourceSize,
                            out Vector2Int dimensions
                        )
                    )
                        throw new ArgumentException(
                            "Choose compatible artwork outputs within the source resolution."
                        );
                    return new { Field = field, Dimensions = dimensions };
                })
                .ToArray();
            Vector2[] offsets = new Vector2[outputs.Length];
            bool[] selected = new bool[outputs.Length];
            Array.Fill(selected, true);
            var encyclopedia = outputs.SingleOrDefault(output =>
                ContentEditorUnitArtworkLayout.IsShipEncyclopediaCut(output.Field)
            );
            Texture2D starfield =
                encyclopedia == null
                    ? null
                    : view.GetShipEncyclopediaCutBackground(encyclopedia.Field);
            ShowCuts();

            void ShowCuts()
            {
                var placements = outputs
                    .Select((output, index) => (output.Dimensions, offsets[index]))
                    .ToArray();
                var gameplay = placements
                    .Where((_, index) => outputs[index] != encyclopedia)
                    .ToArray();
                var cuts =
                    gameplay.Length == 0
                        ? null
                        : ContentEditorArtworkCutGenerator.GeneratePlacedPngCuts(
                            sourcePath,
                            gameplay,
                            fitEntireSource: source.MemberName == "DisplayImagePath",
                            preserveVisibleSubject: true,
                            fillOpaqueSource: true,
                            preventUpscaling: true
                        );
                var images = outputs
                    .Select(
                        (output, index) =>
                            (
                                output.Field,
                                Png: output == encyclopedia
                                    ? ContentEditorArtworkCutGenerator.GenerateFramedPngCut(
                                        sourcePath,
                                        output.Dimensions,
                                        offsets[index]
                                    )
                                    : cuts[placements[index]]
                            )
                    )
                    .ToArray();
                List<(ContentPackEditorField Field, Texture2D Texture)> previews = new();
                try
                {
                    foreach (var image in images)
                    {
                        Texture2D preview = new(2, 2, TextureFormat.RGBA32, false);
                        previews.Add((image.Field, preview));
                        if (!ImageConversion.LoadImage(preview, image.Png, true))
                            throw new InvalidDataException(
                                "A generated cut could not be displayed."
                            );
                    }
                    view.ShowArtworkCuts(
                        previews,
                        selected,
                        included =>
                            RunOperation(() =>
                                ApplyGeneratedArtwork(
                                    "Generate standard artwork cuts",
                                    included
                                        .Select(index =>
                                        {
                                            var image = images[index];
                                            return
                                                outputs[index] == encyclopedia && starfield != null
                                                ? (
                                                    image.Field,
                                                    Png: ContentEditorArtworkCutGenerator.AddBackground(
                                                        image.Png,
                                                        starfield
                                                    )
                                                )
                                                : image;
                                        })
                                        .ToArray()
                                )
                            ),
                        (index, delta) =>
                            RunOperation(() =>
                            {
                                Vector2 offset = offsets[index] + delta;
                                offsets[index] = new Vector2(
                                    Mathf.Clamp(offset.x, -0.5f, 0.5f),
                                    Mathf.Clamp(offset.y, -0.5f, 0.5f)
                                );
                                ShowCuts();
                            }),
                        encyclopediaBackground: starfield
                    );
                }
                catch
                {
                    foreach (var preview in previews)
                        Destroy(preview.Texture);
                    throw;
                }
            }
        });
    }

    /// <summary>
    /// Reads the decoded pixel dimensions through the same cache used by the artwork previews.
    /// </summary>
    /// <param name="field">The field supplying the source image.</param>
    /// <returns>The source dimensions, or zero when the image could not be decoded.</returns>
    private Vector2Int GetArtworkSourceSize(ContentPackEditorField field)
    {
        Texture2D texture = assets.GetTexture(field.GetMediaAddress(field.Value));
        return texture == null ? Vector2Int.zero : new Vector2Int(texture.width, texture.height);
    }

    /// <summary>
    /// Resolves readable artwork from the pack or one of its inherited layers.
    /// </summary>
    /// <param name="field">The image field holding the source reference.</param>
    /// <returns>The file path, or null if the field has no readable source.</returns>
    private string ResolveArtworkFile(ContentPackEditorField field)
    {
        if (field == null || string.IsNullOrWhiteSpace(field.Value))
            return null;
        return ResolveArtworkAddress(field.GetMediaAddress(field.Value));
    }

    /// <summary>
    /// Resolves a pack artwork address to its readable source file.
    /// </summary>
    /// <param name="address">The pack or application image address.</param>
    /// <returns>The readable source file, when available.</returns>
    private string ResolveArtworkAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;
        return assets.ResolveFile(address, ".png")
            ?? assets.ResolveFile(address, ".jpg")
            ?? assets.ResolveFile(address, ".jpeg");
    }

    /// <summary>
    /// Resolves the authored travel artwork with the display image it was registered against.
    /// </summary>
    /// <param name="record">The unit defining the pattern.</param>
    /// <param name="member">The exact gameplay image slot being built.</param>
    /// <param name="displayMember">The matching normal artwork slot.</param>
    /// <returns>The authored pair, or an empty pattern for procedural artwork.</returns>
    private ContentEditorTravelPattern GetRegisteredTravelPattern(
        ContentPackEditorRecord record,
        string member,
        string displayMember
    )
    {
        ContentPackEditorField field = record.GetField(member);
        string authored = field.Value;
        string image =
            string.IsNullOrWhiteSpace(authored)
            || authored.Contains("/Generated/", StringComparison.Ordinal)
                ? null
                : ResolveArtworkAddress(field.GetMediaAddress(authored));
        bool inherited = image == null || field.IsInherited;
        if (image == null)
        {
            authored = field.Document.GetInheritedRecordMember(record.Element, member);
            if (
                string.IsNullOrWhiteSpace(authored)
                || authored.Contains("/Generated/", StringComparison.Ordinal)
            )
                return default;
            image = ResolveArtworkAddress(field.GetMediaAddress(authored));
            if (image == null)
                return default;
        }

        foreach (
            string name in new[]
            {
                displayMember,
                "DisplayImagePath",
                "SmallDisplayImagePath",
            }.Distinct()
        )
        {
            ContentPackEditorField subject = record.GetField(name);
            string value = inherited
                ? field.Document.GetInheritedRecordMember(record.Element, name) ?? subject.Value
                : subject.Value;
            if (string.IsNullOrWhiteSpace(value))
                continue;
            string path = ResolveArtworkAddress(subject.GetMediaAddress(value));
            if (path != null)
                return new ContentEditorTravelPattern(image, path);
        }
        return default;
    }

    /// <summary>
    /// Reuses the existing artwork workspace to edit a unit's combined layer order.
    /// </summary>
    /// <param name="record">The unit being edited.</param>
    /// <param name="frame">The linked gameplay images with their current placement.</param>
    private void PreviewGameplayArtwork(
        ContentPackEditorRecord record,
        ArtworkEffectPreviewFrame frame
    )
    {
        RunOperation(() =>
        {
            var editor = new ContentEditorGameplayArtworkEditor(
                view,
                project,
                record,
                frame,
                () =>
                {
                    ContentPackEditorStorage.Save(project);
                    workspace.RenderProject(project, assets);
                },
                RunOperation
            );
            editor.Show();
        });
    }

    /// <summary>
    /// Applies the active effect to every card size belonging to the selected ship type.
    /// </summary>
    /// <param name="record">The selected ship definition.</param>
    /// <param name="templates">The active effect fitted to each of this ship's output sizes.</param>
    private async void ApplyArtworkToAllCards(
        ContentPackEditorRecord record,
        IReadOnlyList<ContentEditorShipArtworkVariants> templates
    )
    {
        int? changed = null;
        await RunOperationAsync(async cancellationToken =>
        {
            view.RenderStatus("Preparing card artwork. Press Escape to cancel.", false);
            IReadOnlyList<ContentPackEditorCatalog> catalogs = project.GetCatalogs();
            try
            {
                changed = await ContentEditorShipArtworkVariants.ApplyAsync(
                    project,
                    record,
                    templates,
                    ResolveArtworkFile,
                    view.GetShipEffectBackground,
                    cancellationToken
                );
            }
            catch
            {
                if (this != null && project.GetCatalogs() != catalogs)
                    OpenProject(project);
                throw;
            }
        });
        if (changed is not int count || this == null)
            return;
        RunOperation(() =>
        {
            Action reopen = view.CaptureArtworkReopen();
            OpenProject(project);
            reopen?.Invoke();
            view.RenderStatus(
                $"Artwork applied to {count} cards for {record.Name}. Save pack to keep the changes. Undo restores the entire edit.",
                false
            );
        });
    }

    /// <summary>
    /// Begins a repeatable preview of the applicable gameplay images for one unit.
    /// </summary>
    /// <param name="selectedField">The state image selected on the artwork page.</param>
    /// <param name="effect">The gameplay effect to edit or generate.</param>
    /// <param name="generate">Whether to generate the missing outputs directly on the unit page.</param>
    private void PreviewArtworkEffect(
        ContentPackEditorField selectedField,
        ContentEditorArtworkEffect effect,
        bool generate
    )
    {
        RunOperation(() =>
        {
            ContentPackEditorRecord record = selectedField.Record;
            string recordKey = record.Key;
            project.RequireOwnedRecord(record);
            if (!ContentEditorArtworkEffectGenerator.TryGetStyle(record, effect, out var style))
                throw new ArgumentException(
                    "This unit has no artwork slot for that effect.",
                    nameof(effect)
                );
            string prefix = effect == ContentEditorArtworkEffect.Travel ? "InTransit" : "Damaged";
            var fields = ContentEditorUnitArtworkLayout
                .GetMembers(record)
                .ToDictionary(
                    member => member,
                    member => record.GetField(member),
                    StringComparer.Ordinal
                );
            string display = ResolveArtworkFile(fields.GetValueOrDefault("DisplayImagePath"));
            string compact = ResolveArtworkFile(fields.GetValueOrDefault("SmallDisplayImagePath"));
            string battle = ResolveArtworkFile(fields.GetValueOrDefault("BattleResultImagePath"));
            var outputs = new[]
            {
                (
                    Member: prefix + "SmallImagePath",
                    Caption: "Small",
                    SubjectMember: "SmallDisplayImagePath",
                    Source: compact ?? display,
                    MatchSource: style == ContentEditorArtworkEffectStyle.FacilityTravel
                        && compact != null
                ),
                (
                    Member: prefix + "ImagePath",
                    Caption: "Large",
                    SubjectMember: "DisplayImagePath",
                    Source: display ?? compact,
                    MatchSource: false
                ),
                (
                    Member: "BattleResult" + prefix + "ImagePath",
                    Caption: "Battle result",
                    SubjectMember: "BattleResultImagePath",
                    Source: battle ?? compact ?? display,
                    MatchSource: false
                ),
            }
                .Where(output => fields.ContainsKey(output.Member))
                .Select(output =>
                {
                    ContentPackEditorField field = fields[output.Member];
                    if (
                        !ContentPackEditorFieldMetadata.TryGetExpectedImageDimensions(
                            field,
                            out Vector2Int dimensions
                        )
                    )
                        throw new InvalidOperationException(
                            "The gameplay image has no configured output size."
                        );
                    return (
                        Field: field,
                        output.Caption,
                        output.SubjectMember,
                        output.Source,
                        Existing: ResolveArtworkFile(field),
                        Size: output.MatchSource ? (Vector2Int?)null : dimensions,
                        ExpectedSize: dimensions,
                        StretchSource: record.Kind == "CapitalShip"
                            && output.Member == prefix + "ImagePath"
                    );
                })
                .ToArray();
            if (outputs.Length == 0)
                throw new InvalidOperationException(
                    "This unit has no output for that gameplay effect."
                );

            bool shipEffects =
                style
                is ContentEditorArtworkEffectStyle.ShipTravel
                    or ContentEditorArtworkEffectStyle.Damage;
            GameplayArtworkLayer artworkLayer =
                effect == ContentEditorArtworkEffect.Travel
                    ? GameplayArtworkLayer.Travel
                    : GameplayArtworkLayer.Damage;
            Texture2D previewBackground =
                style == ContentEditorArtworkEffectStyle.RegimentTravel
                    ? view.GetTroopTransitBackground()
                : style == ContentEditorArtworkEffectStyle.PersonnelTravel
                    ? view.GetPersonnelTransitBackground()
                : null;
            int initialFrame = Math.Max(
                0,
                Array.FindIndex(
                    outputs,
                    output => output.Field.MemberName == selectedField.MemberName
                )
            );
            int defaultSeed = ContentEditorArtworkEffectGenerator.GetSeed(record.ID, effect);
            if (outputs[initialFrame].Source == null && outputs[initialFrame].Existing == null)
                throw new InvalidOperationException(
                    "Choose a display image or a small image first."
                );
            int activeOutput = initialFrame;
            var drafts = new ContentEditorArtworkRecipe[outputs.Length];
            var savedRecipes = new string[outputs.Length];
            var frames = new ContentEditorArtworkEffectGenerator.EditableFrame[outputs.Length];
            var initialPlacement = new bool?[outputs.Length];
            ContentEditorArtworkEffectGenerator.EditableFrame[] currentFrames = null;
            ContentEditorTravelPattern[] travelPatterns = null;
            Dictionary<string, byte[]> pendingLayerSources = new(StringComparer.Ordinal);
            Stack<(int Output, string Recipe)> undo = new();
            Stack<(int Output, string Recipe)> redo = new();
            int selected = -1;
            try
            {
                for (int index = 0; index < outputs.Length; index++)
                {
                    var output = outputs[index];
                    if (generate && output.Existing != null)
                        continue;
                    var draft = generate
                        ? null
                        : ContentEditorArtworkRecipe.ReadForOutput(
                            ContentPackEditorStorage.ReadGeneratedLayers(project, output.Field),
                            output.Field.MemberName,
                            index,
                            outputs.Length,
                            shipEffects
                        );
                    bool initialize = draft == null;
                    draft ??= new ContentEditorArtworkRecipe
                    {
                        OutputMember = output.Field.MemberName,
                        Seed = defaultSeed,
                        UsesExisting = output.Existing != null,
                    };
                    drafts[index] = draft;
                    frames[index] = BuildFrame(draft, index);
                    bool upgradedComposition = false;
                    if (initialize)
                        CreateDefaultLayers(index);
                    else if (draft.NeedsCompositionLayerUpgrade)
                    {
                        UpgradeCompositionLayers(index);
                        upgradedComposition = true;
                    }
                    if (shipEffects)
                    {
                        if (!initialize)
                            ContentEditorGameplayArtworkOrder.AlignWithSharedPlacement(
                                record,
                                artworkLayer,
                                draft.Layers
                            );
                        initialPlacement[index] =
                            ContentEditorGameplayArtworkOrder.HasForegroundPlacement(draft.Layers);
                    }
                    if (output.Existing != null || index != initialFrame)
                        savedRecipes[index] = upgradedComposition
                            ? null
                            : JsonUtility.ToJson(draft);
                }
                if (generate)
                {
                    Save();
                    DisposeFrames(frames);
                }
                else
                {
                    SelectDefaultLayer();
                    Refresh();
                }
            }
            catch
            {
                DisposeFrames(frames);
                throw;
            }

            static void DisposeFrames(ContentEditorArtworkEffectGenerator.EditableFrame[] values)
            {
                if (values == null)
                    return;
                foreach (var frame in values)
                    frame?.Dispose();
                Array.Clear(values, 0, values.Length);
            }

            string ExistingSource(ContentEditorArtworkRecipe draft, int index)
            {
                if (!draft.UsesExisting)
                    return null;
                return draft.HasStoredSources
                    ? ResolveArtworkAddress(draft.ExistingSources[0])
                    : outputs[index].Existing;
            }

            ContentEditorTravelPattern[] ResolveTravelPatterns()
            {
                ContentEditorTravelPattern shared = new(
                    ResolveArtworkAddress(view.GetUnitTravelBackgroundAddress()),
                    null
                );
                var candidates = project
                    .GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(candidate =>
                        candidate.Kind == record.Kind && candidate.Element != record.Element
                    )
                    .OrderByDescending(candidate =>
                        candidate.Element.Element("BuildingType")?.Value
                        == record.Element.Element("BuildingType")?.Value
                    )
                    .ThenByDescending(candidate =>
                        candidate.Catalog.Faction == record.Catalog.Faction
                    )
                    .ToArray();
                ContentPackEditorRecord shipDonor = null;
                bool selectedDonor = false;
                return outputs
                    .Select(output =>
                    {
                        if (style == ContentEditorArtworkEffectStyle.RegimentTravel)
                            return shared;
                        string member = output.Field.MemberName;
                        ContentEditorTravelPattern exact = GetRegisteredTravelPattern(
                            record,
                            member,
                            output.SubjectMember
                        );
                        if (exact.Image == null)
                            exact = ContentEditorTravelReference.ResolveUnitPattern(
                                project,
                                record,
                                member,
                                output.SubjectMember
                            );
                        if (exact.Image != null)
                            return exact;
                        if (style == ContentEditorArtworkEffectStyle.ShipTravel)
                        {
                            if (!selectedDonor)
                            {
                                var examples = candidates
                                    .Select(candidate =>
                                        (
                                            Record: candidate,
                                            Pattern: GetRegisteredTravelPattern(
                                                candidate,
                                                "InTransitSmallImagePath",
                                                "SmallDisplayImagePath"
                                            )
                                        )
                                    )
                                    .Where(candidate => candidate.Pattern.Image != null)
                                    .ToArray();
                                var donor =
                                    ContentEditorArtworkEffectGenerator.SelectShipTravelPattern(
                                        compact ?? display,
                                        examples.Select(candidate => candidate.Pattern).ToArray()
                                    );
                                shipDonor = examples
                                    .FirstOrDefault(candidate => candidate.Pattern.Equals(donor))
                                    .Record;
                                selectedDonor = true;
                            }
                            return shipDonor == null
                                ? default
                                : GetRegisteredTravelPattern(
                                    shipDonor,
                                    member,
                                    output.SubjectMember
                                );
                        }
                        if (style == ContentEditorArtworkEffectStyle.FacilityTravel)
                        {
                            var facility = candidates
                                .Where(candidate =>
                                    ContentPackEditorFieldMetadata.TryGetExpectedImageDimensions(
                                        candidate.GetField(member),
                                        out Vector2Int dimensions
                                    )
                                    && dimensions == output.ExpectedSize
                                )
                                .Select(candidate =>
                                    GetRegisteredTravelPattern(
                                        candidate,
                                        member,
                                        output.SubjectMember
                                    )
                                )
                                .FirstOrDefault(candidate => candidate.Image != null);
                            if (facility.Image != null)
                                return facility;
                        }
                        return shared;
                    })
                    .ToArray();
            }

            ContentEditorTravelPattern GetTravelPattern(ContentEditorArtworkRecipe draft, int index)
            {
                if (draft.TravelPatterns?.Length == 1 && draft.TravelSubjects?.Length == 1)
                {
                    return new ContentEditorTravelPattern(
                        ResolveArtworkAddress(draft.TravelPatterns[0]),
                        ResolveArtworkAddress(draft.TravelSubjects[0])
                    );
                }
                return (travelPatterns ??= ResolveTravelPatterns())[index];
            }

            byte[] LoadLayerSource(string address)
            {
                if (pendingLayerSources.TryGetValue(address, out byte[] image))
                    return image;
                string path = ResolveArtworkAddress(address);
                return path == null ? null : File.ReadAllBytes(path);
            }

            ContentEditorArtworkEffectGenerator.EditableFrame BuildFrame(
                ContentEditorArtworkRecipe draft,
                int index
            )
            {
                ContentEditorArtworkEffectGenerator.EditableFrame frame;
                var output = outputs[index];
                var shipBackground = shipEffects
                    ? view.GetShipEffectBackground(output.Field)
                    : default;
                string existing = ExistingSource(draft, index);
                bool completeTravel =
                    effect == ContentEditorArtworkEffect.Travel
                    && draft.RenderVersion >= 5
                    && !draft.UsesExisting;
                ContentEditorTravelPattern pattern =
                    completeTravel
                    || (
                        effect == ContentEditorArtworkEffect.Travel
                        && draft.RenderVersion >= 5
                        && style == ContentEditorArtworkEffectStyle.FacilityTravel
                    )
                        ? GetTravelPattern(draft, index)
                        : default;
                bool facilityCard =
                    style == ContentEditorArtworkEffectStyle.FacilityTravel
                    && output.ExpectedSize == new Vector2Int(302, 158);
                int? clearance =
                    draft.RenderVersion < 4 || !facilityCard ? 0
                    : draft.FacilityClearance >= 0 ? draft.FacilityClearance
                    : null;
                string reference =
                    clearance == null && !(output.Field.Value?.Contains("/Generated/") ?? false)
                        ? output.Existing
                    : clearance == null && pattern.Subject == output.Source ? pattern.Image
                    : null;
                try
                {
                    frame = ContentEditorArtworkEffectGenerator.CreateEditableFrame(
                        output.Source,
                        completeTravel ? output.ExpectedSize : output.Size,
                        style,
                        draft.Seed,
                        output.StretchSource,
                        shipEffects ? shipBackground.Texture : previewBackground,
                        existing,
                        draft.Variant,
                        legacyStreaks: draft.RenderVersion == 2,
                        facilityClearance: clearance,
                        facilityReferencePath: reference,
                        completeTravel: completeTravel,
                        travelPattern: pattern,
                        preserveRegisteredTravel: completeTravel && draft.RenderVersion >= 6,
                        varyShipWakes: draft.VaryShipWakes,
                        loadLayerSource: LoadLayerSource,
                        backdropUv: shipBackground.Texture == null ? null : shipBackground.Uv
                    );
                }
                catch (InvalidDataException)
                    when (style == ContentEditorArtworkEffectStyle.FacilityTravel
                        && output.Source == compact
                        && display != null
                        && display != compact
                    )
                {
                    ContentEditorTravelPattern fallback =
                        pattern.Subject == null
                            ? pattern
                            : new ContentEditorTravelPattern(
                                ResolveArtworkAddress(view.GetUnitTravelBackgroundAddress()),
                                null
                            );
                    if (
                        completeTravel
                        && travelPatterns != null
                        && draft.TravelPatterns?.Length != 1
                    )
                        travelPatterns[index] = fallback;
                    frame = ContentEditorArtworkEffectGenerator.CreateEditableFrame(
                        display,
                        output.ExpectedSize,
                        style,
                        draft.Seed,
                        false,
                        shipEffects ? shipBackground.Texture : previewBackground,
                        existing,
                        draft.Variant,
                        legacyStreaks: draft.RenderVersion == 2,
                        facilityClearance: clearance,
                        completeTravel: completeTravel,
                        travelPattern: fallback,
                        loadLayerSource: LoadLayerSource,
                        backdropUv: shipBackground.Texture == null ? null : shipBackground.Uv
                    );
                }
                if (draft.RenderVersion >= 4 && draft.FacilityClearance < 0)
                    draft.FacilityClearance = frame.FacilityClearance;
                return frame;
            }

            void CreateDefaultLayers(int index)
            {
                var draft = drafts[index];
                draft.Layers = frames[index].CreateDefaultLayers();
                if (shipEffects)
                    ContentEditorGameplayArtworkOrder.AlignWithSharedPlacement(
                        record,
                        artworkLayer,
                        draft.Layers
                    );
                draft.UpgradeCompositionLayerVersion();
            }

            void UpgradeCompositionLayers(int index)
            {
                var recipe = drafts[index];
                var frame = frames[index];
                var linked = frame
                    .CreateDefaultLayers()
                    .Where(layer => layer.Role != ContentEditorArtworkLayerRole.Effect)
                    .ToArray();
                foreach (var layer in linked)
                {
                    int insertion =
                        layer.Role == ContentEditorArtworkLayerRole.Background ? 0
                        : style
                            is ContentEditorArtworkEffectStyle.ShipTravel
                                or ContentEditorArtworkEffectStyle.Damage
                            ? recipe.Layers.FindLastIndex(item =>
                                item.Role == ContentEditorArtworkLayerRole.Background
                            ) + 1
                        : recipe.Layers.Count;
                    recipe.Layers.Insert(Mathf.Max(0, insertion), layer);
                }
                recipe.UpgradeCompositionLayerVersion();
            }

            void SelectDefaultLayer()
            {
                var layers = drafts[activeOutput].Layers;
                int facility = frames[activeOutput].FacilityLayerIndex;
                int preferred =
                    facility >= 0
                        ? layers.FindIndex(layer =>
                            layer.Role == ContentEditorArtworkLayerRole.Effect
                            && layer.Source == facility
                        )
                        : layers.FindIndex(layer =>
                            layer.Role == ContentEditorArtworkLayerRole.Effect
                        );
                selected = layers.Count == 0 ? -1 : Mathf.Max(0, preferred);
            }

            void RememberEdit()
            {
                undo.Push((activeOutput, JsonUtility.ToJson(drafts[activeOutput])));
                redo.Clear();
            }

            void RestoreEdit(
                Stack<(int Output, string Recipe)> from,
                Stack<(int Output, string Recipe)> to
            )
            {
                if (from.Count == 0)
                    return;
                var entry = from.Peek();
                int index = entry.Output;
                var current = drafts[index];
                var restored = JsonUtility.FromJson<ContentEditorArtworkRecipe>(entry.Recipe);
                if (
                    current.Seed != restored.Seed
                    || current.Variant != restored.Variant
                    || current.RenderVersion != restored.RenderVersion
                    || current.FacilityClearance != restored.FacilityClearance
                    || current.UsesExisting != restored.UsesExisting
                    || current.VaryShipWakes != restored.VaryShipWakes
                )
                {
                    var frame = BuildFrame(restored, index);
                    frames[index].Dispose();
                    frames[index] = frame;
                }
                to.Push((index, JsonUtility.ToJson(current)));
                from.Pop();
                drafts[index] = restored;
                bool switched = activeOutput != index;
                activeOutput = index;
                if (switched)
                    SelectDefaultLayer();
                else
                    selected = Mathf.Min(selected < 0 ? 0 : selected, restored.Layers.Count - 1);
                Refresh();
            }

            void MoveLayer(int index, Vector2 offset)
            {
                var recipe = drafts[activeOutput];
                if (
                    index < 0
                    || index >= recipe.Layers.Count
                    || recipe.Layers[index].Role != ContentEditorArtworkLayerRole.Effect
                    || offset.sqrMagnitude < float.Epsilon
                )
                    return;
                selected = index;
                RememberEdit();
                ContentEditorArtworkLayer layer = recipe.Layers[index];
                layer.Offset += offset;
                recipe.Layers[index] = layer;
                Refresh();
            }

            void ResizeLayer(int index, int percent)
            {
                var recipe = drafts[activeOutput];
                if (index < 0 || index >= recipe.Layers.Count)
                    return;
                ContentEditorArtworkLayer layer = recipe.Layers[index];
                if (
                    !frames[activeOutput].CanScaleLayer(layer)
                    || percent == layer.EffectiveScalePercent
                )
                    return;
                selected = index;
                RememberEdit();
                layer.ScalePercent =
                    percent == ContentEditorArtworkLayer.DefaultScalePercent ? 0 : percent;
                recipe.Layers[index] = layer;
                Refresh();
            }

            void RemoveLayer()
            {
                var recipe = drafts[activeOutput];
                if (selected < 0)
                    return;
                if (recipe.Layers[selected].Role != ContentEditorArtworkLayerRole.Effect)
                    return;
                RememberEdit();
                recipe.Layers.RemoveAt(selected);
                selected = Mathf.Min(selected, recipe.Layers.Count - 1);
                Refresh();
            }

            void AddLayer()
            {
                var recipe = drafts[activeOutput];
                RememberEdit();
                var layer = new ContentEditorArtworkLayer
                {
                    Source = -1,
                    Seed = unchecked(recipe.Seed + ++recipe.NextAddition * 7919),
                    MeasuredStreaks = true,
                    VisibleStreakGroup = true,
                };
                layer.Name = LayerName(layer, recipe.Layers.Count, frames[activeOutput], recipe);
                InsertLayer(layer);
            }

            int LayerInsertionIndex(ContentEditorArtworkRecipe recipe)
            {
                if (shipEffects)
                    return ContentEditorGameplayArtworkOrder.GetEffectInsertionIndex(
                        recipe.Layers,
                        initialPlacement[activeOutput]
                            ?? ContentEditorGameplayArtworkOrder.HasForegroundPlacement(
                                recipe.Layers
                            )
                    );
                int facility = frames[activeOutput].FacilityLayerIndex;
                int foreground =
                    facility < 0 ? -1 : recipe.Layers.FindIndex(item => item.Source == facility);
                if (
                    foreground < 0
                    && style
                        is ContentEditorArtworkEffectStyle.PersonnelTravel
                            or ContentEditorArtworkEffectStyle.RegimentTravel
                )
                    foreground = recipe.Layers.FindIndex(item =>
                        item.Role == ContentEditorArtworkLayerRole.Subject
                    );
                return foreground < 0 ? recipe.Layers.Count : foreground;
            }

            void InsertLayer(ContentEditorArtworkLayer layer)
            {
                var recipe = drafts[activeOutput];
                selected = LayerInsertionIndex(recipe);
                recipe.Layers.Insert(selected, layer);
                Refresh();
            }

            async void PickLayerImage()
            {
                await RunOperationAsync(async cancellationToken =>
                {
                    string path = await ContentEditorFileDialog.OpenFileAsync(
                        GetImageImportDirectory(),
                        outputs[activeOutput].Field.MediaExtensions,
                        cancellationToken
                    );
                    if (!string.IsNullOrEmpty(path))
                        ImportLayer(path);
                });
            }

            void ImportLayer(string path)
            {
                string extension = Path.GetExtension(path);
                if (
                    !outputs[activeOutput]
                        .Field.MediaExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
                )
                    throw new ArgumentException("Choose a PNG or JPEG image.");

                byte[] image = File.ReadAllBytes(path);
                string address = ContentPackEditorStorage.GetArtworkLayerSourceAddress(
                    image,
                    extension
                );
                var layer = new ContentEditorArtworkLayer
                {
                    Source = -1,
                    ImageSource = address,
                    Name = Path.GetFileNameWithoutExtension(path),
                };
                bool staged = pendingLayerSources.TryAdd(address, image);
                try
                {
                    frames[activeOutput].GetLayer(layer);
                }
                catch
                {
                    if (staged)
                        pendingLayerSources.Remove(address);
                    throw;
                }
                RememberEdit();
                InsertLayer(layer);
                RememberImageImportDirectory(path);
            }

            void DuplicateLayer()
            {
                var recipe = drafts[activeOutput];
                if (selected < 0 || selected >= recipe.Layers.Count)
                    return;
                if (recipe.Layers[selected].Role != ContentEditorArtworkLayerRole.Effect)
                    return;
                RememberEdit();
                ContentEditorArtworkLayer copy = recipe.Layers[selected];
                string name = LayerName(copy, selected, frames[activeOutput], recipe) + " copy";
                copy.Name = name;
                for (int suffix = 2; recipe.Layers.Any(layer => layer.Name == copy.Name); suffix++)
                    copy.Name = $"{name} {suffix}";
                recipe.Layers.Insert(++selected, copy);
                Refresh();
            }

            void ToggleLayer(int index)
            {
                var recipe = drafts[activeOutput];
                if (index < 0 || index >= recipe.Layers.Count)
                    return;
                if (recipe.Layers[index].Role != ContentEditorArtworkLayerRole.Effect)
                    return;
                RememberEdit();
                ContentEditorArtworkLayer layer = recipe.Layers[index];
                layer.Hidden = !layer.Hidden;
                recipe.Layers[index] = layer;
                selected = index;
                Refresh();
            }

            void ReorderLayer(int index, int target)
            {
                var recipe = drafts[activeOutput];
                if (
                    index < 0
                    || index >= recipe.Layers.Count
                    || target < 0
                    || target >= recipe.Layers.Count
                    || target == index
                )
                    return;
                RememberEdit();
                (recipe.Layers[index], recipe.Layers[target]) = (
                    recipe.Layers[target],
                    recipe.Layers[index]
                );
                selected = target;
                Refresh();
            }

            void Regenerate(bool varyShipWakes)
            {
                if (outputs[activeOutput].Source == null)
                    throw new InvalidOperationException(
                        "Choose a display image or a small image first."
                    );
                var recipe = drafts[activeOutput];
                var replacement = new ContentEditorArtworkRecipe
                {
                    OutputMember = outputs[activeOutput].Field.MemberName,
                    Seed = varyShipWakes
                        ? Guid.NewGuid().GetHashCode()
                        : unchecked(recipe.Seed + 104729),
                    VaryShipWakes = varyShipWakes,
                    Variant =
                        varyShipWakes
                        || recipe.VaryShipWakes
                        || recipe.UsesExisting
                        || style == ContentEditorArtworkEffectStyle.FacilityTravel
                            ? 0
                            : (recipe.Variant + 1) % 3,
                };
                var frame = BuildFrame(replacement, activeOutput);
                RememberEdit();
                frames[activeOutput].Dispose();
                frames[activeOutput] = frame;
                drafts[activeOutput] = replacement;
                CreateDefaultLayers(activeOutput);
                replacement.Layers.InsertRange(
                    LayerInsertionIndex(replacement),
                    recipe.Layers.Where(layer => !string.IsNullOrEmpty(layer.ImageSource))
                );
                SelectDefaultLayer();
                Refresh();
            }

            bool HasChanges(int index) =>
                drafts[index] != null
                && (
                    drafts[index].NeedsImageLayerUpgrade
                    || savedRecipes[index] != JsonUtility.ToJson(drafts[index])
                );

            ContentEditorShipArtworkVariants[] CaptureCardArtwork()
            {
                var draft = JsonUtility.FromJson<ContentEditorArtworkRecipe>(
                    JsonUtility.ToJson(drafts[activeOutput])
                );
                for (int index = 0; index < draft.Layers.Count; index++)
                {
                    var layer = draft.Layers[index];
                    layer.Name = LayerName(layer, index, frames[activeOutput], draft);
                    draft.Layers[index] = layer;
                }
                return outputs
                    .Select(output => new ContentEditorShipArtworkVariants(
                        output.Field,
                        frames[activeOutput],
                        draft
                    ))
                    .ToArray();
            }

            void ApplyToAllCards()
            {
                view.ConfirmShipArtworkCards(
                    record,
                    effect == ContentEditorArtworkEffect.Travel ? "hyperspace" : "damage",
                    () => RunOperation(() => ApplyArtworkToAllCards(record, CaptureCardArtwork()))
                );
            }

            void Save()
            {
                if (
                    !generate
                    && shipEffects
                    && Enumerable
                        .Range(0, drafts.Length)
                        .Any(index =>
                            HasChanges(index)
                            && initialPlacement[index].HasValue
                            && initialPlacement[index].Value
                                != ContentEditorGameplayArtworkOrder.HasForegroundPlacement(
                                    drafts[index].Layers
                                )
                        )
                )
                    throw new InvalidOperationException(
                        "Layer placement is shared by every card size. Use Apply to all cards to move this effect in front of or behind the ship."
                    );
                var images = new List<(ContentPackEditorField Field, byte[] Png, string Layers)>();
                HashSet<string> layerSourcesToSave = new(StringComparer.Ordinal);
                for (int index = 0; index < outputs.Length; index++)
                {
                    var draft = drafts[index];
                    if (draft == null || (!generate && !HasChanges(index)))
                        continue;
                    var output = outputs[index];
                    if (draft.UsesExisting && !draft.HasStoredSources && output.Existing != null)
                    {
                        string address = ContentPackEditorStorage.StageArtworkLayerSource(
                            output.Existing,
                            pendingLayerSources
                        );
                        layerSourcesToSave.Add(address);
                        draft.ExistingSources = new[] { address };
                    }
                    if (
                        effect == ContentEditorArtworkEffect.Travel
                        && draft.RenderVersion >= 5
                        && !draft.UsesExisting
                        && draft.TravelPatterns?.Length != 1
                    )
                    {
                        var pattern = GetTravelPattern(draft, index);
                        string imageAddress = ContentPackEditorStorage.StageArtworkLayerSource(
                            pattern.Image,
                            pendingLayerSources
                        );
                        string subjectAddress = ContentPackEditorStorage.StageArtworkLayerSource(
                            pattern.Subject,
                            pendingLayerSources
                        );
                        draft.TravelPatterns = new[] { imageAddress };
                        draft.TravelSubjects = new[] { subjectAddress };
                        if (imageAddress != null)
                            layerSourcesToSave.Add(imageAddress);
                        if (subjectAddress != null)
                            layerSourcesToSave.Add(subjectAddress);
                    }
                    byte[] png = frames[index].Bake(draft.Layers);
                    draft.UpgradeImageLayerVersion();
                    images.Add((output.Field, png, JsonUtility.ToJson(draft)));
                    foreach (string address in draft.SourceAddresses)
                        if (pendingLayerSources.ContainsKey(address))
                            layerSourcesToSave.Add(address);
                }

                bool persist = !project.IsDirty;
                ApplyGeneratedArtwork(
                    $"Save {effect.ToString().ToLowerInvariant()} artwork",
                    images,
                    persist,
                    layerSourcesToSave.ToDictionary(
                        address => address,
                        address => pendingLayerSources[address]
                    )
                );
                string saved = generate
                    ? $"Generated {images.Count} travel {(images.Count == 1 ? "image" : "images")}."
                    : "Artwork saved.";
                view.RenderStatus(
                    persist
                        ? saved
                        : "Artwork applied. Save pack to write the updated assignments.",
                    false
                );
            }

            string LayerName(
                ContentEditorArtworkLayer definition,
                int index,
                ContentEditorArtworkEffectGenerator.EditableFrame frame,
                ContentEditorArtworkRecipe draft
            )
            {
                if (!string.IsNullOrWhiteSpace(definition.Name))
                    return definition.Name;
                if (definition.Role == ContentEditorArtworkLayerRole.Background)
                    return "Background";
                if (definition.Role == ContentEditorArtworkLayerRole.Subject)
                    return "Unit artwork";
                int ordinal = definition.Source < 0 ? index + 1 : definition.Source + 1;
                return style switch
                {
                    ContentEditorArtworkEffectStyle.ShipTravel => $"Wake {ordinal}",
                    ContentEditorArtworkEffectStyle.Damage => $"Explosion {ordinal}",
                    ContentEditorArtworkEffectStyle.FacilityTravel
                        when definition.Source == frame.FacilityLayerIndex
                            && definition.Source >= 0 => "Facility",
                    ContentEditorArtworkEffectStyle.PersonnelTravel
                        when draft.UsesExisting && definition.Source >= 3 =>
                        $"Existing accent {definition.Source - 2}",
                    _ when draft.RenderVersion >= 6
                            && !draft.UsesExisting
                            && definition.Source == 0 => "Travel field",
                    _ => $"Streaks {ordinal}",
                };
            }

            ArtworkEffectPreviewFrame MakePreview(
                ContentEditorArtworkEffectGenerator.EditableFrame frame,
                int index,
                IReadOnlyList<ContentEditorArtworkLayer> definitions,
                ContentEditorArtworkRecipe draft,
                bool missing = false
            )
            {
                var layers = new List<ArtworkEffectLayerPreview>();
                Vector2 size = frame.Size;
                for (int layerIndex = 0; layerIndex < definitions.Count; layerIndex++)
                {
                    var definition = definitions[layerIndex];
                    var piece = frame.GetLayer(definition);
                    RectInt placement = frame.GetLayerBounds(definition, piece.Bounds);
                    Rect bounds = new(
                        (Vector2)placement.min / size,
                        (Vector2)placement.size / size
                    );
                    layers.Add(
                        new ArtworkEffectLayerPreview(
                            layerIndex,
                            LayerName(definition, layerIndex, frame, draft),
                            piece.Texture,
                            bounds,
                            definition.Role == ContentEditorArtworkLayerRole.Effect
                                ? definition.Offset
                                : default,
                            definition.Hidden
                                && definition.Role == ContentEditorArtworkLayerRole.Effect,
                            linked: definition.Role != ContentEditorArtworkLayerRole.Effect,
                            scalePercent: frame.CanScaleLayer(definition)
                                ? definition.EffectiveScalePercent
                                : null
                        )
                    );
                }
                return new ArtworkEffectPreviewFrame(
                    outputs[index].Caption,
                    frame.BaseImage,
                    layers,
                    missing
                );
            }

            IReadOnlyList<ArtworkEffectPreviewFrame> ReadCurrent()
            {
                if (currentFrames == null)
                {
                    var replacement = new ContentEditorArtworkEffectGenerator.EditableFrame[
                        outputs.Length
                    ];
                    try
                    {
                        for (int index = 0; index < outputs.Length; index++)
                        {
                            var currentDraft = CurrentDraft();
                            replacement[index] = BuildFrame(currentDraft, index);
                        }
                    }
                    catch
                    {
                        DisposeFrames(replacement);
                        throw;
                    }
                    currentFrames = replacement;
                }
                return currentFrames
                    .Select(
                        (frame, index) =>
                        {
                            bool missing = outputs[index].Existing == null;
                            List<ContentEditorArtworkLayer> layers = missing
                                ? frame
                                    .CreateDefaultLayers()
                                    .Where(layer =>
                                        layer.Role != ContentEditorArtworkLayerRole.Effect
                                        || layer.Source == frame.FacilityLayerIndex
                                    )
                                    .ToList()
                                : frame.CreateDefaultLayers();
                            if (shipEffects)
                                ContentEditorGameplayArtworkOrder.AlignWithSharedPlacement(
                                    record,
                                    artworkLayer,
                                    layers
                                );
                            return MakePreview(frame, index, layers, CurrentDraft(), missing);
                        }
                    )
                    .ToArray();
            }

            ContentEditorArtworkRecipe CurrentDraft() =>
                new() { Seed = defaultSeed, UsesExisting = true };

            void Refresh()
            {
                var previews = frames
                    .Select(
                        (frame, index) =>
                            MakePreview(frame, index, drafts[index].Layers, drafts[index])
                    )
                    .ToArray();
                bool hasChanges = Enumerable.Range(0, drafts.Length).Any(HasChanges);
                view.ShowGeneratedArtwork(
                    effect == ContentEditorArtworkEffect.Travel
                        ? "Travel artwork"
                        : "Damage artwork",
                    record.Name,
                    previews,
                    activeOutput,
                    selected,
                    hasChanges,
                    new ArtworkEffectActions
                    {
                        Select = index => selected = index,
                        OutputChanged = index =>
                        {
                            activeOutput = index;
                            SelectDefaultLayer();
                            return selected;
                        },
                        Move = (index, offset) => RunOperation(() => MoveLayer(index, offset)),
                        Resize = (index, percent) =>
                            RunOperation(() => ResizeLayer(index, percent)),
                        Toggle = index => RunOperation(() => ToggleLayer(index)),
                        Reorder = (index, target) =>
                            RunOperation(() => ReorderLayer(index, target)),
                        Add = () => RunOperation(AddLayer),
                        Import = PickLayerImage,
                        ImportDroppedImage = path => RunOperation(() => ImportLayer(path)),
                        Duplicate = () => RunOperation(DuplicateLayer),
                        Remove = () => RunOperation(RemoveLayer),
                        Rebuild = () => RunOperation(() => Regenerate(false)),
                        VaryShipWakes =
                            style == ContentEditorArtworkEffectStyle.ShipTravel
                                ? () => RunOperation(() => Regenerate(true))
                                : null,
                        AddLabel = style switch
                        {
                            ContentEditorArtworkEffectStyle.ShipTravel => "Add wake",
                            ContentEditorArtworkEffectStyle.Damage => "Add explosion",
                            _ => "Add streaks",
                        },
                        RebuildLabel =
                            effect == ContentEditorArtworkEffect.Travel
                                ? "Rebuild travel artwork"
                                : "Regenerate damage artwork",
                        Save = () => RunOperation(Save),
                        ApplyToAllCards = shipEffects ? () => RunOperation(ApplyToAllCards) : null,
                        Undo =
                            undo.Count == 0
                                ? null
                                : () => RunOperation(() => RestoreEdit(undo, redo)),
                        Redo =
                            redo.Count == 0
                                ? null
                                : () => RunOperation(() => RestoreEdit(redo, undo)),
                        ReadCurrent = () =>
                        {
                            IReadOnlyList<ArtworkEffectPreviewFrame> result = null;
                            RunOperation(() => result = ReadCurrent());
                            return result;
                        },
                        Reopen = output =>
                        {
                            var refreshed = project
                                .GetCatalogs()
                                .SelectMany(catalog => catalog.Records)
                                .FirstOrDefault(candidate => candidate.Key == recordKey);
                            if (refreshed != null)
                                PreviewArtworkEffect(
                                    refreshed.GetField(outputs[output].Field.MemberName),
                                    effect,
                                    false
                                );
                        },
                        Close = () =>
                        {
                            DisposeFrames(frames);
                            DisposeFrames(currentFrames);
                        },
                    }
                );
            }
        });
    }

    /// <summary>
    /// Applies standard cuts without attaching any layer metadata.
    /// </summary>
    /// <param name="description">The description of the operation in the undo history.</param>
    /// <param name="images">The previewed images and their destination fields.</param>
    private void ApplyGeneratedArtwork(
        string description,
        IReadOnlyList<(ContentPackEditorField Field, byte[] Png)> images
    ) =>
        ApplyGeneratedArtwork(
            description,
            images.Select(image => (image.Field, image.Png, (string)null)).ToArray(),
            false
        );

    /// <summary>
    /// Writes approved artwork before replacing its unit references in one undo step.
    /// </summary>
    /// <param name="description">The description of the operation in the undo history.</param>
    /// <param name="images">The previewed images and their destination fields.</param>
    /// <param name="persist">Whether the current project can be saved with this change.</param>
    /// <param name="layerSources">New source images owned by the same artwork edit.</param>
    private void ApplyGeneratedArtwork(
        string description,
        IReadOnlyList<(ContentPackEditorField Field, byte[] Png, string Layers)> images,
        bool persist,
        IReadOnlyDictionary<string, byte[]> layerSources = null
    )
    {
        IReadOnlyList<ContentPackEditorCatalog> catalogs = project.GetCatalogs();
        try
        {
            ContentPackEditorStorage.ApplyGeneratedArtwork(
                project,
                description,
                images,
                layerSources
            );
        }
        catch
        {
            if (project.GetCatalogs() != catalogs)
                OpenProject(project);
            throw;
        }
        if (persist)
            ContentPackEditorStorage.Save(project);
        OpenProject(project);
    }

    /// <summary>
    /// Creates replacement assets and rebinds the current records if reloading fails.
    /// </summary>
    /// <param name="value">The project to open.</param>
    private void OpenProject(ContentPackEditorProject value)
    {
        bool differentProject = project?.ProjectRootPath != value.ProjectRootPath;
        ContentAssets previous = assets;
        ContentAssets replacement = null;
        try
        {
            replacement = ContentPackEditorStorage.CreateAssets(value);
            workspace.RenderProject(value, replacement);
        }
        catch
        {
            try
            {
                // Discard can replace a ship and its mounts before the asset store is ready.
                if (
                    project != null
                    && (replacement != null || (value == project && workspace.IsEditingCapitalShip))
                )
                    workspace.RenderProject(project, previous);
                else if (replacement != null)
                {
                    workspace.ClearProject();
                    ContentBindings.Apply(view.gameObject, applicationAssets);
                }
            }
            finally
            {
                replacement?.Dispose();
            }
            throw;
        }
        project = value;
        assets = replacement;
        previous?.Dispose();
        if (differentProject)
            projects?.Remember(value);
    }

    /// <summary>
    /// Checks the working project before saving all changed documents.
    /// </summary>
    private async void SavePack() => await SaveCurrentProjectAsync();

    /// <summary>
    /// Checks the working definitions and lets the author save with validation errors.
    /// </summary>
    /// <param name="saved">The action to run once all pending edits have been saved.</param>
    /// <returns>The completion of the check and immediate save or confirmation.</returns>
    private async Task SaveCurrentProjectAsync(Action saved = null)
    {
        ContentPackEditorProject source = project;
        if (source == null)
            return;
        if (!view.CheckEventConnections())
            return;
        bool hasUnappliedInput = false;
        IReadOnlyList<ContentEditorValidationIssue> errors = null;
        await RunOperationAsync(async cancellationToken =>
        {
            if (source == null)
                return;
            hasUnappliedInput = !view.CommitFields();
            try
            {
                IReadOnlyList<ContentEditorValidationIssue> issues =
                    ContentEditorPackValidator.GetFieldErrors(source);
                if (issues.Count == 0 && !hasUnappliedInput)
                {
                    view.RenderStatus("Checking project...", false);
                    await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                        source,
                        ReportValidationProgress,
                        cancellationToken,
                        checkStartupAndMedia: false
                    );
                }
                errors = issues;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                GameLogger.Warning(exception.ToString());
                errors = new[]
                {
                    ContentEditorValidationIssue.FromException(exception)
                        ?? new ContentEditorValidationIssue(exception),
                };
            }
            if (cancellationToken.IsCancellationRequested)
                errors = null;
            cancellationToken.ThrowIfCancellationRequested();
        });

        if (this == null || project != source || errors == null)
            return;
        RunOperation(() =>
        {
            if (!hasUnappliedInput && errors.Count == 0)
            {
                PersistCurrentProject(saved);
                return;
            }

            if (errors.Any(issue => issue.BlocksSave))
            {
                view.RenderValidationErrors(errors);
                return;
            }
            if (errors.Count > 0 && !hasUnappliedInput)
                view.RenderValidationErrors(errors);
            view.ConfirmSaveWithErrors(
                hasUnappliedInput,
                () =>
                    RunOperation(() =>
                    {
                        if (project == source)
                            PersistCurrentProject(
                                hasUnappliedInput ? null : saved,
                                errors: errors,
                                keepUnappliedInput: hasUnappliedInput
                            );
                    })
            );
        });
    }

    /// <summary>
    /// Saves committed edits and presents a decision when a source changed on disk.
    /// </summary>
    /// <param name="saved">The action to run once the save succeeds.</param>
    /// <param name="overwrites">Approved replacements for this save attempt.</param>
    /// <param name="errors">The content errors accepted for this save.</param>
    /// <param name="keepUnappliedInput">Whether input must remain open for correction.</param>
    private void PersistCurrentProject(
        Action saved = null,
        Dictionary<ContentPackEditorDocument, ContentPackEditorFileConflict> overwrites = null,
        IReadOnlyList<ContentEditorValidationIssue> errors = null,
        bool keepUnappliedInput = false
    )
    {
        var previousRoots = project.PackRoots;
        try
        {
            ContentPackEditorStorage.Save(
                project,
                overwrites,
                allowContentErrors: keepUnappliedInput || errors is { Count: > 0 },
                allowBaseChange: !keepUnappliedInput
            );
        }
        catch (IOException exception)
            when (ContentPackEditorFileConflict.FromException(exception)
                    is { Document: not null } conflict
            )
        {
            ResolveSaveConflict(conflict, saved, overwrites, errors, keepUnappliedInput);
            return;
        }
        if (
            !previousRoots.SequenceEqual(project.PackRoots, StringComparer.Ordinal)
            || !string.IsNullOrEmpty(project.ArtworkConversionReport)
        )
            OpenProject(project);
        else
            view.RefreshProjectState();
        if (keepUnappliedInput)
            view.RenderStatus("Project saved. The highlighted input is still open.", false);
        else if (errors is { Count: > 0 })
            view.RenderValidationErrors(errors, projectSaved: true);
        else
        {
            view.RenderStatus("Project saved. " + project.ArtworkConversionReport, false);
            view.RenderDeprecatedFieldWarnings(
                ContentEditorPackValidator.GetDeprecatedFieldWarnings(project),
                "Project saved."
            );
        }
        saved?.Invoke();
    }

    /// <summary>
    /// Loads the disk version or retries the save with an approved replacement.
    /// </summary>
    /// <param name="conflict">The changed file and its observed disk revision.</param>
    /// <param name="saved">The continuation after the requested save.</param>
    /// <param name="overwrites">The earlier approvals for this save.</param>
    /// <param name="errors">The accepted validation errors for the save.</param>
    /// <param name="keepUnappliedInput">Whether input must remain open for correction.</param>
    private void ResolveSaveConflict(
        ContentPackEditorFileConflict conflict,
        Action saved,
        Dictionary<ContentPackEditorDocument, ContentPackEditorFileConflict> overwrites,
        IReadOnlyList<ContentEditorValidationIssue> errors = null,
        bool keepUnappliedInput = false
    )
    {
        ContentPackEditorProject source = project;
        view.ConfirmFileConflict(
            ContentEditorPaths.Contains(source.ProjectRootPath, conflict.FilePath)
                ? Path.GetRelativePath(source.ProjectRootPath, conflict.FilePath)
                : conflict.FilePath,
            () =>
                RunOperation(() =>
                {
                    if (project != source)
                        return;
                    ContentPackEditorStorage.ReloadDocument(source, conflict.Document);
                    OpenProject(source);
                    if (view.Publishing.IsOpen)
                        view.Publishing.RefreshRelease(source, LoadPublishingCatalog());
                    view.RenderStatus(
                        "Reloaded " + Path.GetFileName(conflict.FilePath) + " from disk.",
                        false
                    );
                    if (!source.IsDirty)
                        saved?.Invoke();
                }),
            conflict.CanOverwrite
                ? () =>
                    RunOperation(() =>
                    {
                        if (project != source)
                            return;
                        overwrites ??= new();
                        overwrites[conflict.Document] = conflict;
                        PersistCurrentProject(saved, overwrites, errors, keepUnappliedInput);
                    })
                : null,
            hasUnappliedInput: keepUnappliedInput
        );
    }

    /// <summary>
    /// Validates the current edits with the production loader using a temporary snapshot.
    /// </summary>
    private async void ValidatePack()
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (
                project == null
                || !view.CheckEventConnections()
                || !view.CommitFields("Fix the highlighted fields before validating.")
            )
                return;
            IReadOnlyList<ContentEditorValidationIssue> fieldErrors =
                ContentEditorPackValidator.GetFieldErrors(project);
            if (fieldErrors.Count > 0)
            {
                view.RenderValidationErrors(fieldErrors);
                return;
            }
            if (!await EnsureBuiltAsync(cancellationToken))
                return;
            view.RenderStatus("Validating project. Press Escape to cancel.", false);
            IReadOnlyList<string> warnings =
                await ContentPackEditorExporter.ValidateWorkingCopyAsync(
                    project,
                    ReportValidationProgress,
                    cancellationToken
                );
            var deprecated = ContentEditorPackValidator.GetDeprecatedFieldWarnings(project);
            if (deprecated.Count == 0)
                view.RenderValidationResult("Project validated successfully.", warnings);
            else
                view.RenderDeprecatedFieldWarnings(
                    deprecated,
                    "Project validated successfully.",
                    warnings
                );
        });
    }

    /// <summary>
    /// Resolves pending edits before changing the mod's compatibility or its preview.
    /// </summary>
    /// <param name="preview">The chosen working pack.</param>
    /// <param name="clientOnly">Whether to limit edits to visuals and audio.</param>
    /// <param name="allPacks">Whether to omit a specific game pack requirement.</param>
    private void ApplyModCompatibility(
        ContentPackDefinition preview,
        bool clientOnly,
        bool allPacks
    )
    {
        ContinueAfterChanges(() =>
        {
            OpenProject(
                ContentPackEditorStorage.SaveModCompatibility(
                    project,
                    preview,
                    clientOnly,
                    allPacks
                )
            );
            view.RenderStatus("Previewing " + preview.DisplayName + ".", false);
        });
    }

    /// <summary>
    /// Shows a mod's requirement or relative placement rule using compatible installed targets.
    /// </summary>
    /// <param name="rule">The author rule selected from Mod settings.</param>
    private void ShowModRule(ContentEditorModRule rule)
    {
        RunOperation(() =>
        {
            if (project?.Mod == null)
                return;
            string title = rule switch
            {
                ContentEditorModRule.Requires => "Required mods",
                ContentEditorModRule.LoadBefore => "Load this mod before",
                ContentEditorModRule.LoadAfter => "Load this mod after",
                _ => throw new ArgumentOutOfRangeException(nameof(rule)),
            };
            var choices = ContentPackLoader
                .DiscoverCompatibleMods(
                    contentRootPath,
                    project.Definition.ID,
                    project.Definition.Version,
                    UserSettingsManager
                        .ReadContentSelection()
                        .GetSelectedProjects(project.Definition.ID, project.Definition.Version),
                    project.Dependencies
                )
                .Where(mod =>
                    mod.ID != project.ID && (!project.Mod.SupportsAllPacks || mod.SupportsAllPacks)
                )
                .ToDictionary(mod => mod.ID, mod => mod.DisplayName, StringComparer.Ordinal);
            IReadOnlyList<string> current = ContentEditorModRules.GetIDs(project.Mod, rule);
            view.ShowModRuleChoices(
                title,
                choices,
                current,
                selection =>
                {
                    string[] selected = selection
                        .OrderBy(id => id, StringComparer.Ordinal)
                        .ToArray();
                    if (current.ToHashSet(StringComparer.Ordinal).SetEquals(selected))
                        return;
                    ContinueAfterChanges(() =>
                    {
                        OpenProject(ContentPackEditorStorage.SaveModRule(project, rule, selected));
                        view.RenderStatus("Mod settings saved.", false);
                    });
                }
            );
        });
    }

    /// <summary>
    /// Runs map-layout calculations without blocking rendering or cancellation input.
    /// </summary>
    /// <param name="layout">The captured source geometry and requested records.</param>
    private async void ArrangeMap(ContentEditorMapLayout layout)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            view.RenderStatus("Arranging map. Press Escape to cancel.", false);
            int moved = await workspace.ArrangeMapAsync(layout, cancellationToken);
            view.RenderStatus(
                moved == 0
                    ? "No layout changes needed."
                    : "Map arranged. Undo to restore the previous positions.",
                false
            );
        });
    }

    /// <summary>
    /// Opens community browsing without requiring an editable project.
    /// </summary>
    /// <param name="page">The installed library or community browsing page.</param>
    private void ShowModManager(ContentEditorPage page)
    {
        view.SetWorkspaceNavigation(page);
        modManager.Show(page == ContentEditorPage.Library);
    }

    /// <summary>
    /// Opens the saved listing draft for the currently authored pack.
    /// </summary>
    private void ShowPublishing()
    {
        RunOperation(() =>
        {
            if (
                project?.IsInstalled != false
                || !view.CheckEventConnections()
                || !view.CommitFields()
            )
                return;
            ContentEditorPublishingSettings settings = ContentEditorPublishingStorage.Load(project);
            view.Publishing.Show(project, settings, LoadPublishingCatalog());
            view.Publishing.RenderConnection(publisher.Teams);
            RenderPublishingIcon(settings.IconPath);
        });
    }

    /// <summary>
    /// Updates the dependency picker and supplies the matching installed sources for the release review.
    /// </summary>
    /// <returns>Receipts for the available community releases.</returns>
    private InstalledModPackage[] LoadPublishingCatalog()
    {
        var catalog = packageStore.GetAvailablePackages(out var receipts);
        view.Publishing.Dependencies.SetCatalog(catalog.ToArray());
        return receipts;
    }

    /// <summary>
    /// Checks saved credentials on request and opens account controls when needed.
    /// </summary>
    private async void ShowThunderstoreConnection()
    {
        if (this.operation.IsRunning)
            return;
        bool manageAccount = publisher.Teams.Length > 0;
        await RunOperationAsync(
            async cancellationToken =>
            {
                view.RenderThunderstoreConnection("checking connection…");
                try
                {
                    await publisher.RestoreAsync(cancellationToken);
                    if (this == null)
                        return;
                    view.Publishing.RenderConnection(publisher.Teams);
                    RenderThunderstoreConnection();
                    view.Connection.ShowAfterVerification(publisher.Teams, manageAccount);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    if (this != null)
                        RenderThunderstoreConnection();
                    throw;
                }
                catch (Exception exception)
                    when (IsConnectionError(exception) || exception is OperationCanceledException)
                {
                    if (this == null)
                        return;
                    view.RenderThunderstoreConnection("couldn’t verify connection", isError: true);
                    view.Connection.Show();
                    view.Connection.RenderConnection(publisher.Teams, true);
                    view.Connection.ShowStatus(
                        "The saved connection could not be verified. Close this window and click the connection status to retry; its token has not been removed. "
                            + exception.Message,
                        true
                    );
                }
            },
            connecting: true
        );
    }

    /// <summary>
    /// Clears rejected account access from every account display while retaining its saved credential.
    /// </summary>
    private void HandleThunderstoreAuthenticationRejected()
    {
        if (this == null)
            return;
        view.Publishing.RenderConnection(publisher.Teams);
        view.Connection.RenderConnection(publisher.Teams, true);
        RenderThunderstoreConnection();
        view.RenderThunderstoreConnection("connection needs attention", isError: true);
    }

    /// <summary>
    /// Shows the current authenticated team names without exposing its token.
    /// </summary>
    private void RenderThunderstoreConnection()
    {
        view.RenderThunderstoreConnection(
            publisher.Teams.Length > 0
                ? "connected as " + string.Join(", ", publisher.Teams)
                : "click to connect",
            connected: publisher.Teams.Length > 0
        );
        projects?.ConnectionChanged();
    }

    /// <summary>
    /// Opens the release page or the community listing.
    /// </summary>
    /// <param name="url">The current submission's URL, when available.</param>
    private void OpenThunderstore(string url) =>
        Application.OpenURL(url ?? ThunderstoreClient.CommunityUrl);

    /// <summary>
    /// Saves the listing and release version independently of the working project.
    /// </summary>
    private void SavePublishing()
    {
        RunOperation(() =>
        {
            PersistPublishingDraft();
            view.Publishing.ShowStatus("Publishing draft saved.");
        });
    }

    /// <summary>
    /// Retains the current listing before returning to ordinary authoring.
    /// </summary>
    private void ClosePublishing()
    {
        try
        {
            PersistPublishingDraft();
            view.Publishing.Hide();
        }
        catch (Exception exception)
        {
            ReportError(exception);
            view.ConfirmDiscard(view.Publishing.Hide);
        }
    }

    /// <summary>
    /// Saves the publishing draft without committing project edits.
    /// </summary>
    /// <param name="settings">The checked draft, or null to read the visible fields.</param>
    private void PersistPublishingDraft(ContentEditorPublishingSettings settings = null)
    {
        settings ??= view.Publishing.ReadSettings();
        ContentEditorPublishingStorage.Save(project, settings);
        projects?.RefreshLocal();
        RenderPublishingIcon(settings.IconPath);
    }

    /// <summary>
    /// Opens searchable package choices backed by the same catalogue as community browsing.
    /// </summary>
    private async void ChoosePublishingDependencies()
    {
        await RunOperationAsync(
            async cancellationToken =>
            {
                view.Publishing.ShowStatus("Loading Thunderstore packages…");
                try
                {
                    await packageStore.Catalog.RefreshAsync(cancellationToken);
                }
                catch (IOException)
                {
                    // Previously installed releases remain selectable offline.
                }
                if (this == null)
                    return;
                var catalog = packageStore.GetAvailablePackages();
                if (catalog.Count == 0)
                {
                    view.Publishing.ShowStatus(
                        "Packages could not be loaded. Check your connection and choose packages again to retry.",
                        true
                    );
                    return;
                }
                view.Publishing.Dependencies.SetCatalog(catalog.ToArray());
                view.Publishing.ShowStatus(string.Empty);
                view.ShowDependencyChoices(
                    view.Publishing.Dependencies.GetChoices(),
                    view.Publishing.Dependencies.GetSelection(),
                    selected => view.Publishing.Dependencies.ApplySelection(selected.Keys)
                );
            },
            publishing: true
        );
    }

    /// <summary>
    /// Chooses a package icon without changing the pack's artwork assignments.
    /// </summary>
    private async void BrowsePublishingIcon()
    {
        await RunOperationAsync(cancellationToken =>
            workspace.CropPublishingIconAsync(
                ContentEditorFileDialog.OpenFileAsync(
                    GetImageImportDirectory(),
                    new[] { ".png", ".jpg", ".jpeg" },
                    cancellationToken
                ),
                RememberImageImportDirectory
            )
        );
    }

    /// <summary>
    /// Reads a validated package icon before handing its bytes to the publishing presentation.
    /// </summary>
    /// <param name="path">The selected or saved icon path.</param>
    private void RenderPublishingIcon(string path)
    {
        view.Publishing.SetIcon(
            path,
            string.IsNullOrEmpty(path) ? null : ContentEditorPublishingStorage.ReadIcon(path)
        );
    }

    /// <summary>
    /// Validates a service-account connection without writing its credential to project storage.
    /// </summary>
    /// <param name="token">The credential entered in the masked connection field.</param>
    private async void ConnectThunderstore(string token)
    {
        await RunOperationAsync(
            async cancellationToken =>
            {
                view.Connection.ShowStatus("Connecting to Thunderstore…");
                view.RenderThunderstoreConnection("connecting…");
                try
                {
                    await publisher.ConnectAsync(token, cancellationToken);
                    if (this != null)
                    {
                        view.Publishing.RenderConnection(publisher.Teams);
                        view.Connection.RenderConnection(publisher.Teams);
                        view.Connection.Hide();
                        RenderThunderstoreConnection();
                    }
                }
                catch (Exception exception) when (IsConnectionError(exception))
                {
                    if (this != null)
                    {
                        if (publisher.Teams.Length > 0)
                            RenderThunderstoreConnection();
                        else
                            view.RenderThunderstoreConnection("connection failed", isError: true);
                        view.Connection.ShowStatus(exception.Message, true);
                    }
                }
                catch (OperationCanceledException)
                {
                    if (this != null)
                        RenderThunderstoreConnection();
                    throw;
                }
            },
            connecting: true
        );
    }

    /// <summary>
    /// Forgets the saved credential and clears the live connection while retaining the release draft.
    /// </summary>
    private async void DisconnectThunderstore()
    {
        await RunOperationAsync(
            async cancellationToken =>
            {
                try
                {
                    await publisher.DisconnectAsync(cancellationToken);
                    if (this != null)
                    {
                        view.Publishing.RenderConnection(publisher.Teams);
                        view.Connection.RenderConnection(publisher.Teams);
                        RenderThunderstoreConnection();
                        view.Connection.ShowStatus(
                            "Disconnected. The saved token was removed from this device."
                        );
                    }
                }
                catch (Exception exception) when (IsConnectionError(exception))
                {
                    if (this != null)
                        view.Connection.ShowStatus(
                            "The saved connection could not be removed. " + exception.Message,
                            true
                        );
                }
            },
            connecting: true
        );
    }

    /// <summary>
    /// Keeps expected connection failures in their dialog while preserving unexpected error reporting.
    /// </summary>
    /// <param name="exception">The failed connection operation.</param>
    /// <returns>Whether the author can resolve the failure by correcting input or device access.</returns>
    private static bool IsConnectionError(Exception exception) =>
        exception
            is ArgumentException
                or InvalidOperationException
                or IOException
                or HttpRequestException
                or TimeoutException
                or PlatformNotSupportedException;

    /// <summary>
    /// Opens team settings for creating a publishing service account.
    /// </summary>
    private void OpenThunderstoreTeams() =>
        Application.OpenURL("https://thunderstore.io/settings/teams/");

    /// <summary>
    /// Requests cancellation through the owner of the active publishing operation.
    /// </summary>
    private void CancelPublishingOperation() => operation.Cancel();

    /// <summary>
    /// Checks availability before preparing and publishing the selected release.
    /// </summary>
    private async void PublishThunderstorePackage()
    {
        await RunOperationAsync(
            async cancellationToken =>
            {
                ContentEditorPublishingSettings settings = view.Publishing.ReadSettings();
                string version = settings.ReleaseVersion;
                settings.Validate(project.ID, version);
                view.Publishing.SetPackagePage(null);
                view.Publishing.ShowStatus("Checking release version…");
                bool published = await publisher.IsVersionPublishedAsync(
                    settings.TeamName,
                    settings.PackageName,
                    version,
                    cancellationToken
                );
                if (this == null)
                    return;
                if (published)
                {
                    view.Publishing.ShowDuplicateVersion(version);
                    return;
                }
                if (!view.CheckEventConnections() || !view.CommitFields())
                    return;
                PersistPublishingDraft(settings);
                if (!await EnsureBuiltAsync(cancellationToken))
                    return;

                string archive = Path.Combine(
                    Path.GetTempPath(),
                    "rebellion2-publish-" + Guid.NewGuid().ToString("N") + ".zip"
                );
                try
                {
                    IReadOnlyList<string> warnings =
                        await ThunderstorePackageExporter.WriteArchiveAsync(
                            project,
                            settings,
                            archive,
                            ReportValidationProgress,
                            cancellationToken
                        );
                    view.Publishing.SetPackagePage(
                        ThunderstorePublisher.GetPackageUrl(
                            settings.TeamName,
                            settings.PackageName,
                            version
                        )
                    );
                    Progress<float> progress = new Progress<float>(value =>
                    {
                        if (this != null)
                            view.Publishing.ShowProgress(
                                value < 0.95f
                                    ? "Uploading package… " + Math.Round(value / 0.9f * 100) + "%"
                                    : "Publishing release…",
                                value
                            );
                    });
                    string url = await publisher.PublishAsync(
                        archive,
                        settings.TeamName,
                        settings.PackageName,
                        version,
                        progress,
                        cancellationToken
                    );
                    if (this != null)
                    {
                        string message =
                            $"Published {settings.TeamName}/{settings.PackageName} v{version}.";
                        try
                        {
                            ContentEditorPublishingStorage.RecordRelease(project, settings);
                        }
                        catch (Exception error)
                            when (error
                                    is IOException
                                        or UnauthorizedAccessException
                                        or InvalidDataException
                            )
                        {
                            message += "\nThe local link could not be saved. " + error.Message;
                        }
                        view.ShowPublishedRelease(
                            message,
                            () => Application.OpenURL(url),
                            warnings
                        );
                        projects?.RefreshAfterPublication(settings.TeamName, settings.PackageName);
                    }
                }
                finally
                {
                    if (File.Exists(archive))
                        File.Delete(archive);
                }
            },
            publishing: true
        );
    }

    /// <summary>
    /// Exports a validated Thunderstore release using the current project snapshot and listing draft.
    /// </summary>
    private async void ExportThunderstorePackage()
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (!view.CheckEventConnections() || !view.CommitFields())
                return;
            ContentEditorPublishingSettings settings = view.Publishing.ReadSettings();
            settings.Validate(project.ID, settings.ReleaseVersion);
            string destination = await ContentEditorFileDialog.SaveFileAsync(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                settings.PackageName + "-" + settings.ReleaseVersion + ".zip",
                new[] { ".zip" },
                cancellationToken
            );
            if (string.IsNullOrEmpty(destination))
                return;
            PersistPublishingDraft(settings);
            if (!await EnsureBuiltAsync(cancellationToken))
                return;

            view.RenderStatus("Validating and exporting release. Press Escape to cancel.", false);
            IReadOnlyList<string> warnings = await ThunderstorePackageExporter.WriteArchiveAsync(
                project,
                settings,
                destination,
                ReportValidationProgress,
                cancellationToken
            );
            view.RenderValidationResult("Package exported to " + destination, warnings);
        });
    }

    /// <summary>
    /// Exports the working snapshot without silently saving it over the source project.
    /// </summary>
    private async void ExportPack()
    {
        await RunOperationAsync(async cancellationToken =>
        {
            if (project == null || !view.CheckEventConnections() || !view.CommitFields())
                return;
            string filePath = await ContentEditorFileDialog.SaveFileAsync(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                project.ID + ".zip",
                new[] { ".zip" },
                cancellationToken
            );
            if (string.IsNullOrEmpty(filePath))
                return;
            if (!await EnsureBuiltAsync(cancellationToken))
                return;
            view.RenderStatus("Validating and exporting. Press Escape to cancel.", false);
            IReadOnlyList<string> warnings = await ContentPackEditorExporter.WriteArchiveAsync(
                project,
                filePath,
                ReportValidationProgress,
                cancellationToken
            );
            view.RenderValidationResult("Exported to " + filePath, warnings);
        });
    }

    /// <summary>
    /// Confirms converting the current editable game pack into a separate mod.
    /// </summary>
    private void ConfirmConvertPack()
    {
        RunOperation(() =>
        {
            if (project == null || !view.CommitFields())
                return;
            ContentPackEditorProject source = project;
            view.ConfirmConvertToMod(() => ConvertPack(source));
        });
    }

    /// <summary>
    /// Writes the converted mod to a new folder chosen by the author.
    /// </summary>
    /// <param name="source">The editable game pack to convert.</param>
    private async void ConvertPack(ContentPackEditorProject source)
    {
        await RunOperationAsync(async cancellationToken =>
        {
            string folder = await ContentEditorFileDialog.OpenFolderAsync(
                Path.GetDirectoryName(source.ProjectRootPath),
                cancellationToken
            );
            if (string.IsNullOrEmpty(folder))
                return;
            string destination = Path.Combine(
                folder,
                new DirectoryInfo(source.ProjectRootPath).Name + "-mod"
            );
            IReadOnlyList<string> warnings = await ContentPackEditorExporter.ConvertToModAsync(
                source,
                destination,
                ReportValidationProgress,
                cancellationToken
            );
            settingsManager.RememberProject(destination);
            projects?.RefreshLocal();
            view.RenderValidationResult("Converted mod saved to " + destination, warnings);
        });
    }

    /// <summary>
    /// Restores one project edit, retaining the selected record where possible.
    /// </summary>
    private void Undo()
    {
        RunOperation(() =>
        {
            if (view.UndoText())
                return;
            if (project != null && view.CommitFields() && project.Undo())
                OpenProject(project);
        });
    }

    /// <summary>
    /// Reapplies one project edit, retaining the selected record where possible.
    /// </summary>
    private void Redo()
    {
        RunOperation(() =>
        {
            if (view.RedoText())
                return;
            if (project != null && view.CommitFields() && project.Redo())
                OpenProject(project);
        });
    }

    /// <summary>
    /// Closes the project after saving or explicitly discarding pending edits.
    /// </summary>
    private void ClosePack() => CloseProject(null);

    /// <summary>
    /// Releases project files through the existing unsaved-change guard before continuing.
    /// </summary>
    /// <param name="continued">The operation waiting for the project to close.</param>
    private void CloseProject(Action continued)
    {
        ContinueAfterChanges(() =>
        {
            workspace.ClearProject();
            project = null;
            projects?.RefreshLocal();
            assets?.Dispose();
            assets = null;
            ContentBindings.Apply(view.gameObject, applicationAssets);
            continued?.Invoke();
        });
    }

    /// <summary>
    /// Guards project replacement without treating elapsed time as consent to discard edits.
    /// </summary>
    /// <param name="next">The operation to run after resolving pending edits.</param>
    private void ContinueAfterChanges(Action next)
    {
        RunOperation(() =>
        {
            if (!view.CommitFields() && project?.IsDirty != true)
            {
                view.ConfirmDiscard(() => RunOperation(() => DiscardCurrentProject(next)));
                return;
            }
            if (project?.IsDirty == true)
                view.ConfirmUnsaved(
                    async () => await SaveCurrentProjectAsync(next),
                    () => RunOperation(() => DiscardCurrentProject(next))
                );
            else
                next();
        });
    }

    /// <summary>
    /// Restores saved edits or preserves the disk files when the user confirms a conflict.
    /// </summary>
    /// <param name="next">The transition to run after discarding editor changes.</param>
    /// <param name="keepArtworkOnDisk">Whether the user has approved keeping the disk files.</param>
    private void DiscardCurrentProject(Action next, bool keepArtworkOnDisk = false)
    {
        if (project != null)
        {
            try
            {
                workspace.DiscardChanges(keepArtworkOnDisk);
            }
            catch (IOException exception)
                when (ContentPackEditorFileConflict.FromException(exception) is { } conflict)
            {
                ContentPackEditorProject source = project;
                view.ConfirmFileConflict(
                    conflict.FilePath,
                    () =>
                        RunOperation(() =>
                        {
                            if (project == source)
                                DiscardCurrentProject(next, keepArtworkOnDisk: true);
                        }),
                    discarding: true
                );
                return;
            }
            view.DiscardPendingEventDraft();
            OpenProject(project);
        }
        next();
    }

    /// <summary>
    /// Routes the File menu exit through the same native window-close guard.
    /// </summary>
    private void RequestQuit()
    {
        Application.Quit();
    }

    /// <summary>
    /// Prevents native window closure until pending edits have been handled.
    /// </summary>
    /// <returns>True when the application can close.</returns>
    private bool CanQuit()
    {
        if (quitApproved)
            return true;
        if (modManager?.CanQuit() == false)
            return false;
        if (!operation.CanQuit())
            return false;
        if (view.Publishing.IsOpen)
        {
            try
            {
                PersistPublishingDraft();
            }
            catch (Exception exception)
            {
                ReportError(exception);
                return false;
            }
        }
        if (view.ConfirmPendingArtwork(RequestQuit))
            return false;
        if (!view.CommitFields() && project?.IsDirty != true)
        {
            view.ConfirmDiscard(() => RunOperation(() => DiscardCurrentProject(ApproveQuit)));
            return false;
        }
        if (project?.IsDirty != true)
            return true;
        view.ConfirmUnsaved(
            async () => await SaveCurrentProjectAsync(ApproveQuit),
            () => RunOperation(() => DiscardCurrentProject(ApproveQuit))
        );
        return false;
    }

    /// <summary>
    /// Quits after the requested project changes have been resolved.
    /// </summary>
    private void ApproveQuit()
    {
        quitApproved = true;
        Application.Quit();
    }

    /// <summary>
    /// Reports operation errors without losing the open working project.
    /// </summary>
    /// <param name="operation">The requested operation.</param>
    private void RunOperation(Action operation)
    {
        if (this.operation.IsRunning)
            return;
        try
        {
            operation();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    /// <summary>
    /// Owns a cancellable validation/export operation and restores input before any deferred quit.
    /// </summary>
    /// <param name="operation">The operation receiving its cancellation token.</param>
    /// <param name="publishing">Whether the publishing dialog owns its input and cancel controls.</param>
    /// <param name="connecting">Whether the shared connection dialog owns its input and cancel controls.</param>
    /// <returns>The completion of execution and workspace cleanup.</returns>
    private async Task RunOperationAsync(
        Func<CancellationToken, Task> operation,
        bool publishing = false,
        bool connecting = false
    )
    {
        await this.operation.RunAsync(
            operation,
            value =>
            {
                if (this == null)
                    return;
                if (connecting)
                    view.Connection.SetBusy(value);
                else if (publishing)
                    view.Publishing.SetBusy(value);
                else
                    view.SetBusy(value);
            },
            exception => ReportError(exception),
            () => view.RenderStatus("Operation cancelled.", false)
        );
    }

    /// <summary>
    /// Displays the active validation check without hiding the operation's cancellation shortcut.
    /// </summary>
    /// <param name="message">The current validation stage or media address.</param>
    private void ReportValidationProgress(string message)
    {
        if (this != null)
            view.RenderStatus(message + ". Press Escape to cancel.", false);
    }

    /// <summary>
    /// Reports expected authoring errors concisely and logs unexpected failures with their stack.
    /// </summary>
    /// <param name="exception">The operation failure.</param>
    /// <param name="message">An optional user-facing explanation of the failure.</param>
    private void ReportError(Exception exception, string message = null)
    {
        for (Exception detail = exception; detail != null; detail = detail.InnerException)
        {
            if (detail is not ContentPackNotFoundException missing || modManager.IsBusy)
                continue;
            GameLogger.Warning(exception.ToString());
            modManager.RecoverMissingPack(missing);
            return;
        }
        if (
            ContentPackEditorFileConflict.FromException(exception)
                is { Document: not null } conflict
            && project?.AllDocuments.Contains(conflict.Document) == true
        )
        {
            ResolveSaveConflict(conflict, null, null);
            return;
        }
        ContentEditorValidationIssue issue = ContentEditorValidationIssue.FromException(exception);
        if (issue?.Field == null && exception.InnerException != null)
            GameLogger.Warning(exception.ToString());
        if (
            issue?.Field == null
            && exception is not ArgumentException
            && exception is not IOException
            && exception is not XmlException
            && exception is not UnauthorizedAccessException
        )
            GameLogger.LogException(exception);
        if (message == null && issue != null)
        {
            if (view.Publishing.IsOpen)
                ClosePublishing();
            view.RenderValidationIssue(issue);
        }
        else
            view.RenderStatus(message ?? exception.Message, true);
    }
}
