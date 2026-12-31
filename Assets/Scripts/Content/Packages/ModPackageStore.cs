using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Rebellion.Util.IO;
using UnityEngine;

/// <summary>
/// Installs community content into Mods while retaining package ownership and previous archives.
/// </summary>
public sealed partial class ModPackageStore
{
    private const int _maximumArchiveEntries = 100000;
    private const long _maximumExtractedBytes = 16L * 1024 * 1024 * 1024;
    private const long _maximumEntryBytes = 4L * 1024 * 1024 * 1024;

    // The 96-bit prefix saves at least 42 characters over the content ID plus the full SHA-256 hash.
    // That leaves more room for staging directories and nested files under Windows MAX_PATH.
    private const int _managedFolderHashLength = 24;
    private readonly string _contentRoot;
    private readonly string _packsRoot;
    private readonly string _modsRoot;
    private readonly string _stateRoot;
    private readonly IThunderstoreClient _client;
    private string RegistryPath => ContentInstallationRegistry.GetPath(_contentRoot);

    public ThunderstoreCatalog Catalog { get; }
    public string BundledPackID => ContentPackLoader.GetDefaultPackID(_contentRoot);

    /// <summary>
    /// Combines catalog releases with recorded download identities so an older installation can be repaired offline.
    /// </summary>
    /// <returns>Known community releases, including previously installed releases absent from the cached catalog.</returns>
    public IReadOnlyList<ThunderstorePackage> GetAvailablePackages() => GetAvailablePackages(out _);

    /// <summary>
    /// Shares the same installation records with callers matching native content to package releases.
    /// </summary>
    /// <param name="receipts">Community installations represented by the returned catalogue.</param>
    /// <returns>Cached listings including the recorded versions.</returns>
    public IReadOnlyList<ThunderstorePackage> GetAvailablePackages(
        out InstalledModPackage[] receipts
    )
    {
        var packages = Catalog
            .Read()
            .ToDictionary(package => package.full_name, StringComparer.Ordinal);
        receipts = ReadRegistry().Packages.Where(package => !package.Local).ToArray();
        foreach (var group in receipts.GroupBy(package => package.PackageID))
        {
            InstalledModPackage receipt = group.First();
            if (!packages.TryGetValue(group.Key, out ThunderstorePackage listing))
            {
                listing = new ThunderstorePackage
                {
                    full_name = receipt.PackageID,
                    name = receipt.Name,
                    owner = receipt.Author,
                    package_url = receipt.Website,
                    versions = Array.Empty<ThunderstorePackageVersion>(),
                };
            }
            var releases = listing.versions.ToList();
            foreach (InstalledModPackage installed in group)
            {
                if (releases.Any(release => release.version_number == installed.Version))
                    continue;
                ThunderstorePackage.ValidateName(installed.Author, "package author");
                ThunderstorePackage.ValidateName(installed.Name, "package name");
                ThunderstorePackage.ValidateVersion(installed.Version);
                releases.Add(
                    new ThunderstorePackageVersion
                    {
                        version_number = installed.Version,
                        description = installed.Description,
                        dependencies = installed.Dependencies,
                        download_url =
                            "https://thunderstore.io/package/download/"
                            + installed.Author
                            + "/"
                            + installed.Name
                            + "/"
                            + installed.Version
                            + "/",
                    }
                );
            }
            packages[group.Key] = new ThunderstorePackage
            {
                full_name = listing.full_name,
                name = listing.name,
                owner = listing.owner,
                package_url = listing.package_url,
                date_updated = listing.date_updated,
                date_created = listing.date_created,
                categories = listing.categories,
                is_deprecated = listing.is_deprecated,
                has_nsfw_content = listing.has_nsfw_content,
                rating_score = listing.rating_score,
                versions = releases
                    .OrderByDescending(
                        release => release.version_number,
                        ContentPackageManifest.VersionComparer
                    )
                    .ToArray(),
            };
        }
        return packages.Values.ToArray();
    }

    /// <summary>
    /// Finds recorded community releases known to provide the requested native pack identity.
    /// </summary>
    /// <param name="id">The required native game-pack identifier.</param>
    /// <param name="version">The required native version, or null for any version.</param>
    /// <returns>Verified installation records whose community release can be repaired.</returns>
    public IReadOnlyList<InstalledModPackage> FindPackSources(string id, string version)
    {
        var required = new ContentPackDependency { ID = id, Version = version };
        return ReadRegistry()
            .Packages.Where(package => !package.Local && ProvidesPack(package.Content, required))
            .OrderByDescending(package => package.Version, ContentPackageManifest.VersionComparer)
            .ToArray();
    }

    /// <summary>
    /// Binds package management to the same external content root used by the game.
    /// </summary>
    /// <param name="contentRoot">The installed Content directory.</param>
    /// <param name="client">The public package transport.</param>
    public ModPackageStore(string contentRoot, IThunderstoreClient client)
    {
        _contentRoot = Path.GetFullPath(contentRoot);
        _packsRoot = Path.Combine(_contentRoot, "Packs");
        _modsRoot = ContentFileResolver.ResolveModsRootPath(contentRoot);
        _stateRoot = ContentInstallationRegistry.GetStateRoot(_contentRoot);
        _client = client ?? throw new ArgumentNullException(nameof(client));
        Catalog = new ThunderstoreCatalog(_stateRoot, _client);
    }

    /// <summary>
    /// Records current parent choices before another installation or removal could change an implicit dependency.
    /// </summary>
    /// <param name="registry">The current distribution ownership and pack dependency records.</param>
    private void PreservePackDependencies(ContentInstallationRegistry registry)
    {
        var bindings = new List<ContentPackBinding>(
            registry.PackBindings ?? Array.Empty<ContentPackBinding>()
        );
        foreach (ContentPackDefinition pack in ContentPackLoader.DiscoverPackReleases(_contentRoot))
        {
            if (
                string.IsNullOrEmpty(pack.BasePackID)
                || pack.InheritedPacks is { Count: > 0 }
                || bindings.Any(binding => binding.ID == pack.ID && binding.Version == pack.Version)
            )
                continue;
            try
            {
                ContentFileResolver resolver = ContentPackLoader.CreatePackResolver(
                    _contentRoot,
                    pack.ID,
                    pack.Version
                );
                bindings.Add(
                    new ContentPackBinding
                    {
                        ID = pack.ID,
                        Version = pack.Version,
                        Parents = resolver
                            .PackRootPaths.Skip(1)
                            .Select(root =>
                            {
                                ContentPackDefinition parent =
                                    ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                                        Path.Combine(root, ContentPackageManifest.FileName)
                                    );
                                return new ContentPackDependency
                                {
                                    ID = parent.ID,
                                    Version = parent.Version,
                                };
                            })
                            .ToArray(),
                    }
                );
            }
            catch (Exception exception)
                when (exception is InvalidDataException or InvalidOperationException or IOException)
            {
                Rebellion.Util.Logging.GameLogger.Warning(
                    "Unable to record parent releases for "
                        + pack.DisplayName
                        + ": "
                        + exception.Message
                );
            }
        }
        if (bindings.Count == registry.PackBindings?.Length)
            return;
        registry.PackBindings = bindings.ToArray();
        registry.Revision = Guid.NewGuid().ToString("N");
        WriteRegistry(registry);
    }

    /// <summary>
    /// Restores or completes an interrupted filesystem publication before presenting installed content.
    /// </summary>
    public void RecoverInterruptedInstallations()
    {
        using FileStream lease = AcquireLease();
    }

    /// <summary>
    /// Finds native project folders in Projects and Mods that are not owned by an installation receipt.
    /// </summary>
    /// <returns>The existing project folders not owned by an installation receipt.</returns>
    public string[] GetUnmanagedProjectFolders() => GetUnmanagedProjectFolders(out _);

    /// <summary>
    /// Discovers editable folders and the receipts used to exclude installed releases.
    /// </summary>
    /// <param name="receipts">The installation records for matching older working copies.</param>
    /// <returns>The editable project folders.</returns>
    public string[] GetUnmanagedProjectFolders(out InstalledModPackage[] receipts)
    {
        receipts = ReadRegistry().Packages;
        return EnumerateProjectFolders(
                receipts,
                _modsRoot,
                ContentFileResolver.ResolveProjectsRootPath(_contentRoot)
            )
            .ToArray();
    }

    /// <summary>
    /// Identifies working folders using the same receipt snapshot as the caller.
    /// </summary>
    /// <param name="receipts">Packages that own installed folders.</param>
    /// <param name="roots">Directories to search for projects.</param>
    /// <returns>Unmanaged folders with a content definition.</returns>
    private IEnumerable<string> EnumerateProjectFolders(
        InstalledModPackage[] receipts,
        params string[] roots
    )
    {
        var managed = GetManagedDirectories(_contentRoot, receipts)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return roots
            .Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateDirectories(root))
            .Where(folder => !managed.Contains(folder) && HasDefinition(folder))
            .OrderBy(folder => folder, StringComparer.Ordinal);
    }

    /// <summary>
    /// Lists the installation state directory and content folders owned by package receipts.
    /// </summary>
    /// <returns>The absolute paths reserved for package management.</returns>
    public string[] GetManagedDirectories() =>
        GetManagedDirectories(_contentRoot, ReadRegistry().Packages);

    /// <summary>
    /// Maps an installation snapshot to its reserved storage locations.
    /// </summary>
    /// <param name="contentRoot">The shared content installation.</param>
    /// <param name="receipts">An optional installation snapshot.</param>
    /// <returns>All reserved directories.</returns>
    public static string[] GetManagedDirectories(
        string contentRoot,
        InstalledModPackage[] receipts = null
    )
    {
        string mods = ContentFileResolver.ResolveModsRootPath(contentRoot);
        return (receipts ?? ContentInstallationRegistry.Read(contentRoot).Packages)
            .SelectMany(package => package.Content)
            .Select(content => Path.Combine(mods, content.Folder))
            .Prepend(ContentInstallationRegistry.GetStateRoot(contentRoot))
            .ToArray();
    }

    /// <summary>
    /// Maps a validated native mod to its selection and compatibility fields.
    /// </summary>
    /// <param name="mod">The mod release to represent.</param>
    /// <returns>The mod identity and required game pack.</returns>
    private static InstalledModContent DescribeMod(ContentModDefinition mod) =>
        new()
        {
            ID = mod.ID,
            Version = mod.Version,
            DisplayName = mod.DisplayName,
            BasePackID = mod.BasePackID,
            BasePackVersion = mod.BasePackVersion,
        };

    /// <summary>
    /// Includes editable mods in the editor Library without making them installation targets.
    /// </summary>
    /// <returns>Installed packages and separately selectable development copies.</returns>
    public IReadOnlyList<InstalledModPackage> GetLibrary()
    {
        var library = GetInstalled().ToList();
        // A project can share a version picker with a single-mod package. Never treat a
        // project as a replacement for an entire bundle or guess between publishers.
        var owners = library
            .Where(package => package.Content.Length == 1 && !package.Content[0].IsPack)
            .GroupBy(package => package.Content[0].ID, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.PackageID).Distinct().ToArray()
            );
        foreach (var (mod, root) in ContentFileResolver.GetDevelopmentMods(_contentRoot))
        {
            string installedPackageID =
                owners.TryGetValue(mod.ID, out var matches) && matches.Length == 1
                    ? matches[0]
                    : null;
            InstalledModContent content = DescribeMod(mod);
            content.ProjectRoot = root;
            library.Add(
                new InstalledModPackage
                {
                    PackageID = "project-" + HashText(root),
                    InstalledPackageID = installedPackageID,
                    Name = mod.DisplayName,
                    Author = "Local",
                    Version = mod.Version,
                    Local = true,
                    Content = new[] { content },
                }
            );
        }
        return library;
    }

    /// <summary>
    /// Lists managed packages and manually installed native content without changing either.
    /// </summary>
    /// <returns>The installed package identities.</returns>
    public IReadOnlyList<InstalledModPackage> GetInstalled()
    {
        var receipts = ReadRegistry().Packages;
        var result = receipts.ToList();
        foreach (string folder in EnumerateProjectFolders(receipts, _modsRoot))
        {
            string name = Path.GetFileName(folder);
            try
            {
                InstalledModContent content = ReadContent(folder);
                content.Folder = name;
                result.Add(
                    new InstalledModPackage
                    {
                        PackageID = "local-" + HashText(name),
                        Name = content.DisplayName,
                        Author = "Local",
                        Version = content.Version,
                        Local = true,
                        IsLooseProject = true,
                        Content = new[] { content },
                    }
                );
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or InvalidDataException
                            or InvalidOperationException
                            or System.Xml.XmlException
                            or FormatException
                )
            {
                result.Add(
                    new InstalledModPackage
                    {
                        PackageID = "local-" + HashText(name),
                        Name = name,
                        Author = "Local",
                        Description =
                            "The content definition could not be read: " + exception.Message,
                        Local = true,
                        Content = new[]
                        {
                            new InstalledModContent
                            {
                                Folder = name,
                                ID = name,
                                DisplayName = name,
                            },
                        },
                    }
                );
            }
        }
        return result.OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>
    /// Verifies that an unmanaged local project can be removed without breaking installed content.
    /// </summary>
    /// <param name="folder">The exact local project folder selected for deletion.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <param name="validateSelection">Checks saved dependencies for the copies that would disappear.</param>
    /// <returns>The native content definition that will be removed.</returns>
    public InstalledModContent ValidateLocalProjectRemoval(
        string folder,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<IReadOnlyList<InstalledModContent>> validateSelection = null
    )
    {
        using FileStream lease = AcquireLease();
        string target = Path.GetFullPath(folder)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        InstalledModContent content = ReadContent(target);
        string parent = Path.GetDirectoryName(target);
        StringComparison pathComparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        if (
            !content.IsPack
            && string.Equals(
                parent,
                ContentFileResolver.ResolveProjectsRootPath(_contentRoot),
                pathComparison
            )
        )
        {
            content.ProjectRoot = target;
            validateSelection?.Invoke(new[] { content });
            return content;
        }
        if (!string.Equals(parent, _modsRoot, pathComparison))
            return content;

        string name = Path.GetFileName(target);
        IReadOnlyList<InstalledModPackage> installed = GetInstalled();
        InstalledModPackage current = installed.SingleOrDefault(package =>
            package.Content.Any(item =>
                string.Equals(item.Folder, name, StringComparison.OrdinalIgnoreCase)
            )
        );
        if (current == null)
            throw new InvalidOperationException(
                "This project is no longer installed. Refresh the project list."
            );
        EnsurePackageCanBeRemoved(
            current,
            installed,
            ReadPackCopies(),
            protectedContentIDs,
            validateSelection
        );
        return current.Content.Single(item =>
            string.Equals(item.Folder, name, StringComparison.OrdinalIgnoreCase)
        );
    }

    /// <summary>
    /// Returns missing or incompatible base-pack requirements without hiding installed content.
    /// </summary>
    /// <param name="package">The installed package.</param>
    /// <returns>The requirement preventing activation, or an empty string.</returns>
    public string GetCompatibilityIssue(InstalledModPackage package) =>
        GetCompatibilityError(package)?.Message ?? string.Empty;

    /// <summary>
    /// Identifies missing packs separately from damaged files so the editor can offer the appropriate repair.
    /// </summary>
    /// <param name="package">The installed release to check.</param>
    /// <param name="installed">The caller's already validated inventory snapshot, when available.</param>
    /// <returns>The compatibility failure, or null for compatible content.</returns>
    public Exception GetCompatibilityError(
        InstalledModPackage package,
        IReadOnlyList<InstalledModPackage> installed = null
    )
    {
        IReadOnlyList<InstalledModPackage> requirements;
        try
        {
            requirements = GetRequiredPackages(package, installed);
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
        catch (InvalidDataException exception)
        {
            return exception;
        }
        var gaps = new List<ContentPackNotFoundException>();
        foreach (
            InstalledModContent content in requirements.SelectMany(required => required.Content)
        )
        {
            try
            {
                InstalledModContent actual =
                    content.ProjectRoot == null
                        ? ReadContent(ResolveFolder(content.Folder))
                        : DescribeMod(ContentFileResolver.ReadValidatedMod(content.ProjectRoot));
                if (
                    actual.ID != content.ID
                    || actual.Version != content.Version
                    || actual.IsPack != content.IsPack
                )
                    return new InvalidDataException(
                        "The installed content definition differs from its package record. Reinstall or import the edited content again."
                    );
                if (actual.SupportsAllPacks)
                    continue;
                string packID = actual.IsPack ? actual.ID : actual.BasePackID;
                ContentPackLoader.CreatePackResolver(
                    _contentRoot,
                    packID,
                    actual.IsPack ? actual.Version : actual.BasePackVersion
                );
            }
            catch (ContentPackNotFoundException missing)
            {
                gaps.Add(missing);
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or InvalidDataException
                            or InvalidOperationException
                            or System.Xml.XmlException
                            or ArgumentException
                )
            {
                return exception;
            }
        }
        if (gaps.Count < 2)
            return gaps.FirstOrDefault();
        var missingPacks = gaps.SelectMany(gap => gap.MissingPacks)
            .GroupBy(pack => (pack.ID, pack.Version))
            .Select(group => group.First())
            .ToArray();
        return new ContentPackNotFoundException(
            missingPacks[0].ID,
            missingPacks[0].Version,
            string.Join(Environment.NewLine, gaps.Select(gap => gap.DiagnosticDetails)),
            missingPacks
        );
    }

    /// <summary>
    /// Keeps the required native identity paired with the release or ZIP selected to supply it.
    /// </summary>
    public sealed class ReleaseRequest
    {
        internal ThunderstorePackage Package { get; }
        internal ThunderstorePackageVersion Version { get; }
        internal string Archive { get; }
        public ContentPackDependency RequiredPack { get; }
        public string PackageReference { get; }

        /// <summary>
        /// Selects a community release and its declared dependencies.
        /// </summary>
        /// <param name="package">The selected listing.</param>
        /// <param name="version">The exact release.</param>
        /// <param name="requiredPack">The optional native pack this release must supply.</param>
        public ReleaseRequest(
            ThunderstorePackage package,
            ThunderstorePackageVersion version,
            ContentPackDependency requiredPack = null
        )
        {
            Package = package;
            Version = version;
            RequiredPack = requiredPack;
            PackageReference = package.full_name + "-" + version.version_number;
        }

        /// <summary>
        /// Selects a local archive for a native or exact distribution requirement.
        /// </summary>
        /// <param name="archive">The local ZIP path.</param>
        /// <param name="requiredPack">The optional native pack this ZIP must supply.</param>
        /// <param name="packageReference">The exact distribution reference to check against the manifest.</param>
        public ReleaseRequest(
            string archive,
            ContentPackDependency requiredPack,
            string packageReference = null
        )
        {
            Archive = archive;
            RequiredPack = requiredPack;
            PackageReference = packageReference;
        }
    }

    /// <summary>
    /// Identifies source choices that need correction before any content can be committed.
    /// </summary>
    public sealed class RejectedSources : InvalidOperationException
    {
        public IReadOnlyList<ReleaseRequest> Requests { get; }

        /// <summary>
        /// Associates a failed verification with its original selections.
        /// </summary>
        /// <param name="requests">The rejected release choices.</param>
        /// <param name="message">The verification failure.</param>
        internal RejectedSources(IReadOnlyList<ReleaseRequest> requests, string message)
            : base(message)
        {
            Requests = requests;
        }
    }

    /// <summary>
    /// Installs a release and its exact dependencies only after every payload has been staged.
    /// </summary>
    /// <param name="package">The selected community package.</param>
    /// <param name="version">The selected release.</param>
    /// <param name="catalog">The catalog used to resolve exact dependency references.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <param name="progress">The user-facing operation progress.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="requiredPack">An optional native pack that must be supplied before any installation is published.</param>
    /// <returns>The completion of the transaction.</returns>
    public Task InstallAsync(
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
        IReadOnlyList<ThunderstorePackage> catalog,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<string, float> progress,
        CancellationToken cancellationToken,
        ContentPackDependency requiredPack = null
    ) =>
        InstallRequestsAsync(
            new[] { new ReleaseRequest(package, version, requiredPack) },
            catalog,
            protectedContentIDs,
            progress,
            cancellationToken,
            true
        );

    /// <summary>
    /// Installs approved sources together and reports all incorrect native matches to the review.
    /// </summary>
    /// <param name="requests">The approved requirements paired with their sources.</param>
    /// <param name="catalog">Available dependency releases.</param>
    /// <param name="protectedContentIDs">Content currently in use.</param>
    /// <param name="progress">Visible installation progress.</param>
    /// <param name="cancellationToken">Cancellation before commit.</param>
    /// <returns>Completion of the transaction.</returns>
    public Task InstallReleasesAsync(
        IReadOnlyList<ReleaseRequest> requests,
        IReadOnlyList<ThunderstorePackage> catalog,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<string, float> progress,
        CancellationToken cancellationToken
    ) =>
        InstallRequestsAsync(
            requests,
            catalog,
            protectedContentIDs,
            progress,
            cancellationToken,
            false
        );

    /// <summary>
    /// Stages each release once and commits only the dependency chains of verified sources.
    /// A bundle may satisfy later requests without another download.
    /// </summary>
    /// <param name="requests">The approved source for each requirement.</param>
    /// <param name="catalog">Available releases, or null for a standalone ZIP import.</param>
    /// <param name="protectedContentIDs">Content currently in use.</param>
    /// <param name="progress">Visible installation progress.</param>
    /// <param name="cancellationToken">Cancellation before commit.</param>
    /// <param name="explicitInstall">Whether to reinstall one explicitly chosen release.</param>
    /// <returns>The receipts for the selected releases that were needed.</returns>
    private async Task<List<InstalledModPackage>> InstallRequestsAsync(
        IReadOnlyList<ReleaseRequest> requests,
        IReadOnlyList<ThunderstorePackage> catalog,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<string, float> progress,
        CancellationToken cancellationToken,
        bool explicitInstall
    )
    {
        using FileStream lease = AcquireLease();
        ContentInstallationRegistry registry = ReadRegistry();
        PreservePackDependencies(registry);
        string transaction = CreateTransaction();
        try
        {
            var staged = new Dictionary<string, (InstalledModPackage Receipt, string Payload)>(
                StringComparer.Ordinal
            );
            var archives = new Dictionary<string, InstalledModPackage>(StringComparer.Ordinal);
            var plans = await PreparePlansAsync(
                requests,
                staged,
                archives,
                transaction,
                explicitInstall,
                cancellationToken
            );
            catalog ??= plans.Any(plan => plan.Target.Version?.dependencies?.Length > 0)
                ? GetAvailablePackages()
                : Array.Empty<ThunderstorePackage>();
            ResolveDependencies(plans, catalog);
            // Exact releases cannot be supplied by another bundle. Report all known
            // mismatches before a download can hide them behind a transport error.
            VerifyRequests(
                plans.Where(plan => plan.Request.RequiredPack == null && plan.Rejection != null),
                Array.Empty<InstalledModContent>(),
                explicitInstall
            );
            var installed = registry.Packages.ToDictionary(
                p => p.ReleaseID,
                StringComparer.Ordinal
            );
            var failures = new Dictionary<string, ExceptionDispatchInfo>(StringComparer.Ordinal);
            var accepted = new HashSet<string>(StringComparer.Ordinal);
            var prepared = new List<(InstalledModPackage Receipt, string Payload)>();
            var provided = new List<InstalledModContent>();
            var roots = new List<InstalledModPackage>();
            int total = plans
                .SelectMany(plan => plan.Releases)
                .Select(item => item.Package.full_name + "-" + item.Version.version_number)
                .Distinct()
                .Count();
            foreach (var plan in plans)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var request = plan.Request;
                if (plan.Rejection != null || plan.Missing.Count > 0 || plan.IsCoveredBy(provided))
                    continue;
                var chain = new List<(InstalledModPackage Receipt, string Payload)>();
                foreach (var item in plan.Releases)
                {
                    string id = item.Package.full_name + "-" + item.Version.version_number;
                    if (failures.TryGetValue(id, out var failure))
                    {
                        plan.Failure = failure;
                        break;
                    }
                    if (!staged.TryGetValue(id, out var source))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (
                            (!explicitInstall || id != request.PackageReference)
                            && installed.TryGetValue(id, out var current)
                            && await Task.Run(
                                () => InspectInstallation(current, cancellationToken),
                                cancellationToken
                            ) == InstallationState.Intact
                        )
                            source = (current, null);
                        else
                        {
                            int index = staged.Count + failures.Count;
                            try
                            {
                                source = await PrepareReleaseAsync(
                                    item.Package,
                                    item.Version,
                                    Path.Combine(
                                        transaction,
                                        index.ToString(CultureInfo.InvariantCulture)
                                    ),
                                    (message, fraction) =>
                                        progress?.Invoke(
                                            total == 1
                                                ? message
                                                : $"{index + 1} of {total} · {message}",
                                            (index + fraction) / total
                                        ),
                                    cancellationToken
                                );
                            }
                            catch (Exception error)
                                when (!explicitInstall
                                    && request.RequiredPack != null
                                    && (error is IOException || IsInvalidArchive(error))
                                )
                            {
                                cancellationToken.ThrowIfCancellationRequested();
                                // Another verified bundle may supply this pack. Never accept a partial chain.
                                plan.Failure = ExceptionDispatchInfo.Capture(error);
                                failures.Add(id, plan.Failure);
                                break;
                            }
                        }
                        staged.Add(id, source);
                    }
                    chain.Add(source);
                }
                if (plan.Failure != null || !plan.VerifyChain(chain))
                    continue;
                roots.Add(chain[^1].Receipt);
                foreach (var source in chain)
                {
                    if (!accepted.Add(source.Receipt.ReleaseID))
                        continue;
                    provided.AddRange(source.Receipt.Content);
                    if (source.Payload != null)
                        prepared.Add(source);
                }
            }
            VerifyRequests(plans, provided, explicitInstall);
            foreach (var archive in archives)
                if (accepted.Contains(archive.Value.ReleaseID))
                    CacheLocalArchive(archive.Key, archive.Value);
            await CommitAsync(
                registry,
                prepared,
                protectedContentIDs,
                transaction,
                progress,
                cancellationToken
            );
            return roots;
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Reads local manifests before resolving dependencies so an exact ZIP can satisfy another selection.
    /// </summary>
    /// <param name="requests">The selected releases and local archives.</param>
    /// <param name="staged">Staged content indexed by release identifier.</param>
    /// <param name="archives">Receipts indexed by local path for reuse and caching.</param>
    /// <param name="transaction">The private staging directory.</param>
    /// <param name="explicitInstall">Whether the caller is installing a single release directly.</param>
    /// <param name="cancellationToken">Cancellation during extraction.</param>
    /// <returns>One plan per selection, including any source validation errors.</returns>
    private static async Task<List<ReleasePlan>> PreparePlansAsync(
        IReadOnlyList<ReleaseRequest> requests,
        Dictionary<string, (InstalledModPackage Receipt, string Payload)> staged,
        Dictionary<string, InstalledModPackage> archives,
        string transaction,
        bool explicitInstall,
        CancellationToken cancellationToken
    )
    {
        var plans = new List<ReleasePlan>(requests.Count);
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plan = new ReleasePlan(request);
            plans.Add(plan);
            if (request.Archive == null)
            {
                plan.Target = (request.Package, request.Version);
                continue;
            }
            try
            {
                if (!archives.TryGetValue(request.Archive, out var receipt))
                {
                    var local = await PrepareAsync(
                        request.Archive,
                        Path.Combine(transaction, "local-" + plans.Count),
                        null,
                        null,
                        cancellationToken,
                        request.PackageReference
                    );
                    receipt = local.Receipt;
                    if (!staged.TryAdd(receipt.ReleaseID, local))
                        throw new InvalidDataException(
                            "Two selected archives declare the same release."
                        );
                    archives.Add(request.Archive, receipt);
                }
                if (
                    request.PackageReference != null
                    && request.PackageReference != receipt.ReleaseID
                )
                    throw new InvalidDataException(
                        "The same ZIP cannot supply two different package releases."
                    );
                plan.Target = LocalRelease(receipt);
            }
            catch (Exception error)
                when (!explicitInstall
                    && (
                        IsInvalidArchive(error)
                        || error is FileNotFoundException or DirectoryNotFoundException
                    )
                )
            {
                cancellationToken.ThrowIfCancellationRequested();
                plan.Rejection = error.Message;
            }
        }

        return plans;
    }

    /// <summary>
    /// Verifies every selection against complete chains before caching or committing anything.
    /// A native requirement can be covered by another bundle. An exact package must match its own source.
    /// </summary>
    /// <param name="plans">The dependencies and verification result for each requested source.</param>
    /// <param name="provided">Content from independently verified source chains.</param>
    /// <param name="explicitInstall">Whether the single-release caller expects a validation error.</param>
    private static void VerifyRequests(
        IEnumerable<ReleasePlan> plans,
        IReadOnlyList<InstalledModContent> provided,
        bool explicitInstall
    )
    {
        var missing = new HashSet<string>(StringComparer.Ordinal);
        var rejected = new List<ReleaseRequest>();
        string message = null;
        ExceptionDispatchInfo failure = null;
        foreach (var plan in plans)
        {
            if (plan.IsCoveredBy(provided))
                continue;
            if (plan.Rejection != null)
            {
                message ??= plan.Rejection;
                rejected.Add(plan.Request);
            }
            else if (plan.Failure != null)
                failure ??= plan.Failure;
            else if (plan.Missing.Count > 0)
                missing.UnionWith(plan.Missing);
        }
        if (rejected.Count > 0)
        {
            if (explicitInstall)
                throw new InvalidDataException(message);
            throw new RejectedSources(
                rejected,
                rejected.Count == 1
                    ? message
                    : $"{rejected.Count} sources could not be verified. Choose replacements for the listed requirements. No installed content was changed."
            );
        }
        failure?.Throw();
        if (missing.Count > 0)
            throw new DependencyUnavailable(missing);
    }

    /// <summary>
    /// Checks a native game pack identity, including its version when pinned.
    /// </summary>
    /// <param name="provided">The contents of a release and its declared dependencies.</param>
    /// <param name="required">The native requirement.</param>
    /// <returns>Whether this source supplies the requested game pack.</returns>
    private static bool ProvidesPack(
        IEnumerable<InstalledModContent> provided,
        ContentPackDependency required
    ) =>
        provided.Any(content =>
            content.IsPack && content.ID == required.ID && required.MatchesVersion(content.Version)
        );

    /// <summary>
    /// Identifies archive, manifest and content parsing failures for cached and downloaded releases.
    /// </summary>
    /// <param name="error">The exception raised while preparing the release.</param>
    /// <returns>Whether the archive failed validation or decoding.</returns>
    private static bool IsInvalidArchive(Exception error) =>
        error
            is InvalidDataException
                or System.Xml.XmlException
                or EndOfStreamException
                or InvalidOperationException
                or ArgumentException;

    /// <summary>
    /// Creates a separate editable folder from a single published project. The installed release
    /// and registry stay unchanged. The editor prepares listing data before the folder becomes visible.
    /// </summary>
    /// <param name="package">The selected team's package.</param>
    /// <param name="prepareProject">Receives the staged content folder, archive root and native identity.</param>
    /// <param name="progress">Reports release preparation and download progress.</param>
    /// <param name="cancellationToken">Cancels before the project is committed.</param>
    /// <param name="linkExisting">Checks the validated release against known working copies before creating a folder.</param>
    /// <returns>The new folder, or null when an existing project was linked.</returns>
    public async Task<string> ImportProjectAsync(
        ThunderstorePackage package,
        Action<string, string, InstalledModContent> prepareProject,
        Action<string, float> progress,
        CancellationToken cancellationToken,
        Func<InstalledModContent, bool> linkExisting = null
    )
    {
        using FileStream lease = AcquireLease();
        string transaction = CreateTransaction();
        try
        {
            string stage = Path.Combine(transaction, "release");
            var (receipt, payload) = await PrepareReleaseAsync(
                package,
                package.Latest,
                stage,
                progress,
                cancellationToken
            );
            if (receipt.Content.Length != 1)
                throw new InvalidDataException("Import requires a release containing one project.");
            InstalledModContent content = receipt.Content[0];
            cancellationToken.ThrowIfCancellationRequested();
            if (linkExisting?.Invoke(content) == true)
                return null;
            string source = Path.Combine(payload, content.Folder);
            string projects = ContentFileResolver.ResolveProjectsRootPath(_contentRoot);
            EnsureNoLinks(projects);
            string destination = Path.Combine(projects, content.ID);
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("A project already exists at " + destination + ".");
            cancellationToken.ThrowIfCancellationRequested();
            prepareProject(source, Path.Combine(stage, "archive"), content);
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(projects);
            Directory.Move(source, destination);
            return destination;
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Uses a validated cache entry or prepares one fresh download before caching it.
    /// </summary>
    /// <param name="package">The requested package identity.</param>
    /// <param name="version">The exact release to prepare.</param>
    /// <param name="staging">The transaction-owned extraction directory.</param>
    /// <param name="progress">The download and preparation status sink.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The validated receipt and staged payload.</returns>
    private async Task<(InstalledModPackage Receipt, string Payload)> PrepareReleaseAsync(
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
        string staging,
        Action<string, float> progress,
        CancellationToken cancellationToken
    )
    {
        string archive = ArchivePath(package.full_name, version.version_number);
        if (
            File.Exists(archive)
            && (version.file_size <= 0 || new FileInfo(archive).Length == version.file_size)
        )
        {
            try
            {
                progress?.Invoke("Preparing " + package.name, 0);
                return await PrepareAsync(archive, staging, package, version, cancellationToken);
            }
            catch (Exception exception) when (IsInvalidArchive(exception))
            {
                cancellationToken.ThrowIfCancellationRequested();
                File.Delete(archive);
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(archive));
        string temporary = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await _client.DownloadAsync(
                version,
                temporary,
                value => progress?.Invoke("Downloading " + package.name, value),
                cancellationToken
            );
            progress?.Invoke("Preparing " + package.name, 1);
            var staged = await PrepareAsync(
                temporary,
                staging,
                package,
                version,
                cancellationToken
            );
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(archive))
                File.Replace(temporary, archive, null);
            else
                File.Move(temporary, archive);
            return staged;
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    /// <summary>
    /// Resolves every exact installed dependency before changing enabled content.
    /// </summary>
    /// <param name="package">The installed package being enabled.</param>
    /// <param name="installed">The caller's validated inventory snapshot, or null to read the registry.</param>
    /// <returns>The package and its complete installed dependency chain in dependency order.</returns>
    public IReadOnlyList<InstalledModPackage> GetRequiredPackages(
        InstalledModPackage package,
        IReadOnlyList<InstalledModPackage> installed = null
    )
    {
        Dictionary<string, InstalledModPackage> available = (installed ?? GetInstalled())
            .Where(item => !item.IsDevelopment)
            .ToDictionary(item => item.ReleaseID, StringComparer.Ordinal);
        List<InstalledModPackage> result = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        HashSet<string> visiting = new(StringComparer.Ordinal);
        var missing = new HashSet<string>(StringComparer.Ordinal);
        VisitInstalledRequirement(package, available, seen, visiting, result, missing);
        if (missing.Count > 0)
            throw new DependencyUnavailable(missing);
        return result;
    }

    /// <summary>
    /// Places each installed dependency ahead of the package that uses it.
    /// </summary>
    /// <param name="package">The installed package being visited.</param>
    /// <param name="available">All installed exact package releases.</param>
    /// <param name="seen">The packages already in the result.</param>
    /// <param name="visiting">The current dependency path.</param>
    /// <param name="result">The dependency-first accumulation.</param>
    /// <param name="missing">All unavailable references reached from this package.</param>
    private static void VisitInstalledRequirement(
        InstalledModPackage package,
        IReadOnlyDictionary<string, InstalledModPackage> available,
        ISet<string> seen,
        ISet<string> visiting,
        ICollection<InstalledModPackage> result,
        ISet<string> missing
    )
    {
        if (seen.Contains(package.ReleaseID))
            return;
        if (!visiting.Add(package.ReleaseID))
            throw new InvalidDataException(
                "The installed packages contain a dependency cycle at " + package.PackageID + "."
            );
        foreach (string reference in package.Dependencies)
        {
            if (!available.TryGetValue(reference, out InstalledModPackage required))
                missing.Add(reference);
            else
                VisitInstalledRequirement(required, available, seen, visiting, result, missing);
        }
        visiting.Remove(package.ReleaseID);
        seen.Add(package.ReleaseID);
        result.Add(package);
    }

    /// <summary>
    /// Installs a native archive, associating a requested community release only after its manifest matches.
    /// </summary>
    /// <param name="archive">The archive selected by the player.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <param name="progress">The user-facing operation progress.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="requiredPack">An optional native pack required by the recovery workflow.</param>
    /// <param name="requiredPackageReference">The explicitly requested community release, or null for an independent local import.</param>
    /// <returns>The installed archive identity after its transaction commits.</returns>
    public async Task<InstalledModPackage> InstallLocalAsync(
        string archive,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<string, float> progress,
        CancellationToken cancellationToken,
        ContentPackDependency requiredPack = null,
        string requiredPackageReference = null
    )
    {
        var roots = await InstallRequestsAsync(
            new[] { new ReleaseRequest(archive, requiredPack, requiredPackageReference) },
            null,
            protectedContentIDs,
            progress,
            cancellationToken,
            true
        );
        return roots.Single();
    }

    /// <summary>
    /// Moves the existing installation identified by an install conflict to recovery storage.
    /// </summary>
    /// <param name="conflict">The exact conflict reported during installation.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <param name="cancellationToken">Cancels work before the removal is committed.</param>
    /// <param name="validateSelection">Checks saved dependencies for the copies that would disappear.</param>
    /// <returns>The native content removed from the library.</returns>
    public InstalledModContent[] RemoveConflictingInstallation(
        InstallationConflict conflict,
        IReadOnlyCollection<string> protectedContentIDs,
        CancellationToken cancellationToken = default,
        Action<IReadOnlyList<InstalledModContent>> validateSelection = null
    )
    {
        if (!conflict.InPacksDirectory)
        {
            Uninstall(conflict.Existing, protectedContentIDs, cancellationToken, validateSelection);
            return conflict.Existing.Content;
        }

        cancellationToken.ThrowIfCancellationRequested();
        using FileStream lease = AcquireLease();
        PreservePackDependencies(ReadRegistry());
        InstalledModContent expected = conflict.Existing.Content.Single();
        ValidateFolderName(expected.Folder);
        string source = Path.Combine(_packsRoot, expected.Folder);
        EnsureNoLinks(_packsRoot);
        EnsureNoLinks(source);
        if (!HasDefinition(source))
            throw new InvalidOperationException("The existing copy has already been removed.");
        InstalledModContent current = ReadContent(source);
        if (current.ID != expected.ID || current.Version != expected.Version)
            throw new InvalidOperationException(
                "The existing copy has changed. Try installing again."
            );
        EnsureNotProtected(current, protectedContentIDs);
        EnsureNotDefaultPack(current);
        EnsureNoPackDependents(
            current,
            GetInstalled()
                .SelectMany(package => package.Content)
                .Concat(ReadPackCopies().Where(copy => copy.Folder != current.Folder))
        );

        cancellationToken.ThrowIfCancellationRequested();
        string removed = Path.Combine(_stateRoot, "removed");
        EnsureNoLinks(removed);
        string recovery = Path.Combine(removed, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(recovery);
        Directory.Move(source, Path.Combine(recovery, expected.Folder));
        return conflict.Existing.Content;
    }

    /// <summary>
    /// Moves a confirmed working project out of Mods before retrying an installation.
    /// Rechecks ownership and identity under the same lease as package publication.
    /// </summary>
    /// <param name="conflict">The exact working project shown in the confirmation.</param>
    /// <param name="protectedContentIDs">Content used by the open project.</param>
    /// <param name="cancellationToken">Cancels before moving the folder.</param>
    /// <param name="validateSelection">Checks saved dependencies for the copies that would disappear.</param>
    /// <returns>The removed selection and actual paths for updating the project history.</returns>
    public (InstalledModContent Content, string Source, string Destination) MoveConflictingProject(
        InstallationConflict conflict,
        IReadOnlyCollection<string> protectedContentIDs,
        CancellationToken cancellationToken = default,
        Action<IReadOnlyList<InstalledModContent>> validateSelection = null
    )
    {
        using FileStream lease = AcquireLease();
        if (!conflict.CanMoveToProjects)
            throw new InvalidOperationException("Only working projects can move to Projects.");
        InstalledModContent expected = conflict.Existing.Content.Single();
        string source = ResolveFolder(expected.Folder);
        string projects = ContentFileResolver.ResolveProjectsRootPath(_contentRoot);
        EnsureNoLinks(_modsRoot);
        EnsureNoLinks(source);
        EnsureNoLinks(projects);
        var installed = GetInstalled();
        var current = installed.SingleOrDefault(item =>
            item.ReleaseID == conflict.Existing.ReleaseID
        );
        if (
            current?.IsLooseProject != true
            || current.Content[0].ID != expected.ID
            || current.Content[0].IsPack != expected.IsPack
            || current.Content[0].Folder != expected.Folder
        )
            throw new InvalidOperationException(
                "The existing copy has changed. Try installing again."
            );
        EnsurePackageCanBeRemoved(
            current,
            installed,
            ReadPackCopies(),
            protectedContentIDs,
            validateSelection
        );
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(projects);
        string destination = Path.Combine(projects, expected.Folder);
        for (int suffix = 2; Directory.Exists(destination) || File.Exists(destination); suffix++)
            destination = Path.Combine(projects, $"{expected.Folder} ({suffix})");
        Directory.Move(source, destination);
        return (expected, source, destination);
    }

    /// <summary>
    /// Removes one package while preserving its files in a recovery folder and retaining its archives.
    /// </summary>
    /// <param name="package">The exact installed package selected by the player.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <param name="cancellationToken">Cancels inspection before the removal is committed.</param>
    /// <param name="validateSelection">Checks saved dependencies for the copies that would disappear.</param>
    public void Uninstall(
        InstalledModPackage package,
        IReadOnlyCollection<string> protectedContentIDs,
        CancellationToken cancellationToken = default,
        Action<IReadOnlyList<InstalledModContent>> validateSelection = null
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream lease = AcquireLease();
        ContentInstallationRegistry registry = ReadRegistry();
        PreservePackDependencies(registry);
        IReadOnlyList<InstalledModPackage> installed = GetInstalled();
        InstalledModPackage current =
            installed.SingleOrDefault(item => item.ReleaseID == package.ReleaseID)
            ?? throw new InvalidOperationException(
                "This package is no longer installed. Refresh the list."
            );
        if (current.Version != package.Version)
            throw new InvalidOperationException("The existing copy has changed. Refresh the list.");
        EnsurePackageCanBeRemoved(
            current,
            installed,
            ReadPackCopies(),
            protectedContentIDs,
            validateSelection
        );
        InstallationState state = InspectInstallation(current, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        string transaction = CreateTransaction();
        try
        {
            ContentInstallationRegistry replacement = new ContentInstallationRegistry
            {
                PackBindings = registry.PackBindings,
                Packages = registry
                    .Packages.Where(item => item.ReleaseID != current.ReleaseID)
                    .ToArray(),
            };
            PublishFolders(
                replacement,
                current
                    .Content.Where(content =>
                        !replacement.Packages.Any(other =>
                            other.Content.Any(owned => owned.Folder == content.Folder)
                        )
                    )
                    .Select(content => (content.Folder, (string)null)),
                transaction,
                true,
                state == InstallationState.Intact
                    ? current.Content.ToDictionary(
                        content => content.Folder,
                        StringComparer.OrdinalIgnoreCase
                    )
                    : null
            );
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Retains the selected ZIP for future repairs once its content has been checked.
    /// </summary>
    /// <param name="archive">The local source file.</param>
    /// <param name="receipt">The verified release identity.</param>
    private void CacheLocalArchive(string archive, InstalledModPackage receipt)
    {
        string cache = ArchivePath(receipt.PackageID, receipt.Version);
        Directory.CreateDirectory(Path.GetDirectoryName(cache));
        if (!File.Exists(cache))
            File.Copy(archive, cache);
    }

    /// <summary>
    /// Projects an archive receipt into the same dependency graph as a community listing.
    /// </summary>
    /// <param name="receipt">The staged local release.</param>
    /// <returns>The package and release requested by the import.</returns>
    private static (ThunderstorePackage Package, ThunderstorePackageVersion Version) LocalRelease(
        InstalledModPackage receipt
    ) =>
        (
            new ThunderstorePackage { full_name = receipt.PackageID, name = receipt.Name },
            new ThunderstorePackageVersion
            {
                version_number = receipt.Version,
                dependencies = receipt.Dependencies,
            }
        );

    /// <summary>
    /// Tracks one source's dependency chain separately so a redundant source cannot request extra downloads.
    /// </summary>
    private sealed class ReleasePlan
    {
        internal readonly ReleaseRequest Request;
        internal (ThunderstorePackage Package, ThunderstorePackageVersion Version) Target;
        internal string Rejection;
        internal readonly List<(
            ThunderstorePackage Package,
            ThunderstorePackageVersion Version
        )> Releases = new();
        internal readonly HashSet<string> Missing = new(StringComparer.Ordinal);
        internal ExceptionDispatchInfo Failure;

        /// <summary>
        /// Keeps the source and its requirement together throughout verification.
        /// </summary>
        /// <param name="request">The selected source.</param>
        internal ReleasePlan(ReleaseRequest request)
        {
            Request = request;
        }

        /// <summary>
        /// Checks whether another verified chain already supplies this native requirement.
        /// </summary>
        /// <param name="provided">Content accepted for installation.</param>
        /// <returns>True when this source is redundant.</returns>
        internal bool IsCoveredBy(IEnumerable<InstalledModContent> provided) =>
            Request.RequiredPack != null && ProvidesPack(provided, Request.RequiredPack);

        /// <summary>
        /// Requires the requested game pack to come from this release or its dependencies.
        /// Records a mismatch for review in case no other verified bundle supplies the pack.
        /// </summary>
        /// <param name="chain">The complete set of releases for this selection.</param>
        /// <returns>Whether the chain may contribute to the installation.</returns>
        internal bool VerifyChain(List<(InstalledModPackage Receipt, string Payload)> chain)
        {
            var pack = Request.RequiredPack;
            if (pack == null || IsCoveredBy(chain.SelectMany(item => item.Receipt.Content)))
                return true;
            Rejection =
                $"This release does not provide game pack '{pack.ID}'"
                + (string.IsNullOrEmpty(pack.Version) ? string.Empty : $" version '{pack.Version}'")
                + ". Choose another release or import the required pack. No installed content was changed.";
            return false;
        }
    }

    /// <summary>
    /// Finds exact dependencies using the catalog and validated selections.
    /// </summary>
    /// <param name="plans">The sources requested together.</param>
    /// <param name="catalog">The available dependency listings.</param>
    private static void ResolveDependencies(
        List<ReleasePlan> plans,
        IReadOnlyList<ThunderstorePackage> catalog
    )
    {
        Dictionary<
            string,
            (ThunderstorePackage Package, ThunderstorePackageVersion Version)
        > releases = catalog
            .SelectMany(item => item.versions.Select(release => (Package: item, Version: release)))
            .ToDictionary(
                item => item.Package.full_name + "-" + item.Version.version_number,
                StringComparer.Ordinal
            );
        var targets = plans.Where(plan => plan.Rejection == null).ToArray();
        foreach (var plan in targets)
        {
            var item = plan.Target;
            releases[item.Package.full_name + "-" + item.Version.version_number] = item;
        }
        foreach (var plan in targets)
        {
            try
            {
                VisitDependency(
                    plan.Target.Package,
                    plan.Target.Version,
                    releases,
                    new HashSet<string>(StringComparer.Ordinal),
                    new HashSet<string>(StringComparer.Ordinal),
                    plan
                );
            }
            catch (InvalidDataException error)
            {
                plan.Rejection = error.Message;
            }
        }
    }

    /// <summary>
    /// Adds one release after all of its exact dependencies have been resolved.
    /// </summary>
    /// <param name="package">The package being visited.</param>
    /// <param name="version">The selected release.</param>
    /// <param name="releases">Every available exact reference.</param>
    /// <param name="selected">The versions already selected for this transaction.</param>
    /// <param name="visiting">The recursion path used to detect cycles.</param>
    /// <param name="result">The dependency-first result.</param>
    private static void VisitDependency(
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
        IReadOnlyDictionary<
            string,
            (ThunderstorePackage Package, ThunderstorePackageVersion Version)
        > releases,
        ISet<string> selected,
        ISet<string> visiting,
        ReleasePlan result
    )
    {
        string releaseID = package.full_name + "-" + version.version_number;
        if (visiting.Contains(releaseID))
            throw new InvalidDataException(
                "The package dependencies contain a cycle at " + package.full_name + "."
            );
        if (!selected.Add(releaseID))
            return;
        visiting.Add(releaseID);
        foreach (string dependency in version.dependencies ?? Array.Empty<string>())
        {
            if (!releases.TryGetValue(dependency, out var next))
                result.Missing.Add(dependency);
            else
                VisitDependency(next.Package, next.Version, releases, selected, visiting, result);
        }
        visiting.Remove(releaseID);
        result.Releases.Add((package, version));
    }

    /// <summary>
    /// Extracts a supported native payload and records its content identities before installation.
    /// </summary>
    /// <param name="archivePath">The downloaded or locally selected archive.</param>
    /// <param name="staging">The owned package staging directory.</param>
    /// <param name="package">The verified listing, or null for a local import.</param>
    /// <param name="version">The verified release, or null for a local import.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <param name="requiredPackageReference">The explicit import identity whose name and version must match the archive manifest.</param>
    /// <returns>The package receipt and staged payload root.</returns>
    private static async Task<(InstalledModPackage Receipt, string Payload)> PrepareAsync(
        string archivePath,
        string staging,
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
        CancellationToken cancellationToken,
        string requiredPackageReference = null
    )
    {
        Directory.CreateDirectory(staging);
        string extracted = Path.Combine(staging, "archive");
        Directory.CreateDirectory(extracted);
        await Task.Run(
            () => ExtractArchiveAsync(archivePath, extracted, cancellationToken),
            cancellationToken
        );
        string manifestPath = Path.Combine(extracted, "manifest.json");
        Manifest manifest = File.Exists(manifestPath)
            ? JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath))
            : null;
        if (
            package != null
            && (manifest?.name != package.name || manifest.version_number != version.version_number)
        )
            throw new InvalidDataException(
                "The archive identity does not match the selected Thunderstore release."
            );
        string importedAuthor = null;
        if (requiredPackageReference != null)
        {
            string suffix = "-" + manifest?.name + "-" + manifest?.version_number;
            if (
                manifest == null
                || !requiredPackageReference.EndsWith(suffix, StringComparison.Ordinal)
            )
                throw new InvalidDataException(
                    "This ZIP does not match required package '"
                        + requiredPackageReference
                        + "'. Choose its exact release. No installed content was changed."
                );
            importedAuthor = requiredPackageReference[..^suffix.Length];
            ThunderstorePackage.ValidateName(importedAuthor, "package author");
            ThunderstorePackage.ValidateName(manifest.name, "package name");
            ThunderstorePackage.ValidateVersion(manifest.version_number);
        }
        string[] roots = HasDefinition(extracted)
            ? new[] { extracted }
            : new[]
            {
                extracted,
                Path.Combine(extracted, "Mods"),
                Path.Combine(extracted, "Content", "Packs"),
            }
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateDirectories)
                .Where(HasDefinition)
                .ToArray();
        if (roots.Length == 0)
            throw new InvalidDataException(
                "The archive contains no supported pack.xml or mod.xml content."
            );
        var assemblyRoots = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            string file in Directory.EnumerateFiles(extracted, "*", SearchOption.AllDirectories)
        )
        {
            if (!Path.GetExtension(file).Equals(".dll", StringComparison.OrdinalIgnoreCase))
                continue;
            string root = Path.GetDirectoryName(Path.GetDirectoryName(file));
            if (
                !roots.Contains(root, StringComparer.Ordinal)
                || !assemblyRoots.Add(root)
                || ContentPackageManifest.ReadType(ContentPackageManifest.Find(root))
                    != ContentPackageType.Mod
                || ContentFileResolver
                    .ReadModDefinition(ContentPackageManifest.Find(root))
                    .ClientOnly
            )
                throw new InvalidDataException(
                    "Only gameplay mods may include one DLL directly inside Assemblies."
                );
        }
        string payload = Path.Combine(staging, "payload");
        Directory.CreateDirectory(payload);
        List<InstalledModContent> contents = new();
        foreach (string root in roots)
        {
            InstalledModContent content = ReadContent(root);
            ValidateFolderName(content.ID);
            if (contents.Any(item => item.ID == content.ID))
                throw new InvalidDataException(
                    "The archive declares the same content ID more than once: " + content.ID
                );
            content.Folder = ReleaseKey(content)[.._managedFolderHashLength];
            if (root == extracted && File.Exists(manifestPath))
                File.Delete(manifestPath);
            Directory.Move(root, Path.Combine(payload, content.Folder));
            contents.Add(content);
        }
        InstalledModPackage receipt = new InstalledModPackage
        {
            PackageID =
                package?.full_name
                ?? (
                    importedAuthor == null
                        ? "local-" + HashText(contents[0].ID)
                        : importedAuthor + "-" + manifest.name
                ),
            Name =
                package?.name
                ?? (requiredPackageReference == null ? contents[0].DisplayName : manifest.name),
            Author = package?.owner ?? importedAuthor ?? "Local",
            Version = version?.version_number ?? manifest?.version_number ?? contents[0].Version,
            Description = version?.description ?? manifest?.description ?? string.Empty,
            Website = package?.package_url ?? manifest?.website_url ?? string.Empty,
            Dependencies = version?.dependencies ?? manifest?.dependencies ?? Array.Empty<string>(),
            Content = contents.ToArray(),
            Local = package == null && requiredPackageReference == null,
        };
        receipt.Files = await Task.Run(
            () =>
                EnumerateFiles(payload)
                    .Select(path =>
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        return new InstalledModFile
                        {
                            Path = Path.GetRelativePath(payload, path).Replace('\\', '/'),
                            SHA256 = HashFile(path),
                        };
                    })
                    .ToArray(),
            cancellationToken
        );
        return (receipt, payload);
    }

    /// <summary>
    /// Identifies local sources, scripts and binaries that cannot be installed as content.
    /// Gameplay DLLs have separate checks for their owning mod and location.
    /// </summary>
    /// <param name="path">The file being packaged or installed.</param>
    /// <returns>Whether the file must stay outside the archive.</returns>
    public static bool IsUnsupportedBuildFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant()
            is ".cs"
                or ".exe"
                or ".dylib"
                or ".so"
                or ".asmdef"
                or ".asmref"
                or ".rsp"
                or ".sh"
                or ".bat"
                or ".ps1";

    /// <summary>
    /// Extracts ordinary content files on a worker without retaining the rendering context.
    /// </summary>
    /// <param name="archivePath">The owned source archive.</param>
    /// <param name="extracted">The empty extraction directory.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The completion of path-checked extraction.</returns>
    private static async Task ExtractArchiveAsync(
        string archivePath,
        string extracted,
        CancellationToken cancellationToken
    )
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        using (ZipArchive archive = ZipFile.OpenRead(archivePath))
        {
            if (archive.Entries.Count > _maximumArchiveEntries)
                throw new InvalidDataException(
                    "The archive contains too many entries. The limit is 100,000."
                );
            long remaining = _maximumExtractedBytes;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (entry.Length > _maximumEntryBytes || entry.Length > remaining)
                    throw new InvalidDataException(
                        "The archive exceeds the extraction limits: 4 GiB per file and 16 GiB in total."
                    );
                remaining -= entry.Length;
            }
            StringComparison pathComparison =
                Path.DirectorySeparatorChar == '\\'
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
            var compactFolders = GetCompactArchiveFolders(
                archive,
                pathComparison,
                cancellationToken
            );
            long extractedBytes = 0;
            byte[] buffer = new byte[81920];
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string name = entry.FullName.Replace('\\', '/');
                if (string.IsNullOrEmpty(name))
                    continue;
                string[] parts = name.TrimEnd('/').Split('/');
                if (
                    parts.Any(part =>
                        string.IsNullOrEmpty(part) || part is "." or ".." || part.Contains(':')
                    )
                    || name.StartsWith("/", StringComparison.Ordinal)
                    || ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000
                )
                    throw new InvalidDataException("The archive contains an unsafe path: " + name);
                string relative = name;
                if (compactFolders.Count > 0)
                {
                    int wrapperEnd = GetArchiveWrapperEnd(name, pathComparison);
                    if (
                        wrapperEnd >= 0
                        && compactFolders.TryGetValue(name[..wrapperEnd], out string folder)
                    )
                        relative = folder + name[wrapperEnd..];
                }
                string target = Path.GetFullPath(Path.Combine(extracted, relative));
                if (
                    !target.StartsWith(
                        extracted + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase
                    ) || !names.Add(name.TrimEnd('/'))
                )
                    throw new InvalidDataException(
                        "The archive contains overlapping or invalid paths: " + name
                    );
                if (name.EndsWith("/", StringComparison.Ordinal))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }
                if (
                    name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(name) == ".DS_Store"
                )
                    continue;
                if (
                    (
                        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                        && (parts.Length < 2 || parts[^2] != "Assemblies")
                    ) || IsUnsupportedBuildFile(name)
                )
                    throw new InvalidDataException(
                        "This content manager does not install executable code: " + name
                    );
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using Stream input = entry.Open();
                using FileStream output = new FileStream(
                    target,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    81920,
                    true
                );
                long written = 0;
                int count;
                while (
                    (
                        count = await input
                            .ReadAsync(buffer, 0, buffer.Length, cancellationToken)
                            .ConfigureAwait(false)
                    ) > 0
                )
                {
                    if (
                        count > entry.Length - written
                        || count > _maximumExtractedBytes - extractedBytes
                    )
                        throw new InvalidDataException(
                            "The archive expands beyond its declared size or the extraction limit."
                        );
                    await output
                        .WriteAsync(buffer, 0, count, cancellationToken)
                        .ConfigureAwait(false);
                    written += count;
                    extractedBytes += count;
                }
                if (written != entry.Length)
                    throw new InvalidDataException("An archive entry is incomplete: " + name);
            }
        }
    }

    /// <summary>
    /// Finds native content wrappers that can be shortened before files are written to staging.
    /// </summary>
    /// <param name="archive">The package archive.</param>
    /// <param name="comparison">The extraction filesystem's name comparison.</param>
    /// <param name="cancellationToken">Cancels the archive scan.</param>
    /// <returns>Replacement paths for long wrapper directories that are discarded on install.</returns>
    private static Dictionary<string, string> GetCompactArchiveFolders(
        ZipArchive archive,
        StringComparison comparison,
        CancellationToken cancellationToken
    )
    {
        StringComparer comparer = StringComparer.FromComparison(comparison);
        var compact = new Dictionary<string, string>(comparer);
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = entry.FullName.Replace('\\', '/');
            int wrapperEnd = GetArchiveWrapperEnd(name, comparison);
            if (wrapperEnd >= 0)
                occupied.Add(name[..wrapperEnd]);

            int separator = name.LastIndexOf('/');
            if (!ContentPackageManifest.IsManifestFileName(name.AsSpan(separator + 1), comparison))
                continue;
            if (separator < 0)
            {
                compact.Clear();
                return compact;
            }
            if (separator != wrapperEnd)
                continue;

            string wrapper = name[..wrapperEnd];
            int start = wrapper.LastIndexOf('/') + 1;
            if (wrapper.Length - start > _managedFolderHashLength)
                compact[wrapper] = wrapper[..start] + HashText(wrapper)[.._managedFolderHashLength];
        }
        foreach (string folder in compact.Values)
            if (!occupied.Add(folder))
                throw new InvalidDataException("The archive contains overlapping content folders.");
        return compact;
    }

    /// <summary>
    /// Finds the separator after a potential native package wrapper.
    /// </summary>
    /// <param name="entry">The ZIP entry with forward-slash separators.</param>
    /// <param name="comparison">The extraction filesystem's name comparison.</param>
    /// <returns>The separator index, or minus one if there is no wrapper path.</returns>
    private static int GetArchiveWrapperEnd(string entry, StringComparison comparison)
    {
        const string mods = "Mods/";
        const string packs = "Content/Packs/";
        int start =
            entry.StartsWith(mods, comparison) ? mods.Length
            : entry.StartsWith(packs, comparison) ? packs.Length
            : 0;
        return entry.IndexOf('/', start);
    }

    /// <summary>
    /// Moves prepared folders into place and rolls back the entire operation if publication fails.
    /// </summary>
    /// <param name="registry">The prior ownership registry.</param>
    /// <param name="prepared">The validated package payloads.</param>
    /// <param name="protectedIDs">Content currently in use.</param>
    /// <param name="transaction">The transaction's owned recovery directory.</param>
    /// <param name="progress">The user-facing status callback.</param>
    /// <param name="cancellationToken">The requested cancellation before publication.</param>
    /// <returns>The completion of the committed installation.</returns>
    private async Task CommitAsync(
        ContentInstallationRegistry registry,
        IEnumerable<(InstalledModPackage Receipt, string Payload)> prepared,
        IReadOnlyCollection<string> protectedIDs,
        string transaction,
        Action<string, float> progress,
        CancellationToken cancellationToken
    )
    {
        var packages = prepared.ToArray();
        IReadOnlyList<InstalledModPackage> installed = GetInstalled();
        InstalledModContent[] packCopies = ReadPackCopies().ToArray();
        Dictionary<string, InstalledModPackage> folders = new(StringComparer.OrdinalIgnoreCase);
        List<string> duplicateFolders = new();
        var retained = new Dictionary<string, InstalledModContent>(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (var item in packages)
        {
            InstalledModPackage previous = registry.Packages.SingleOrDefault(package =>
                package.ReleaseID == item.Receipt.ReleaseID
            );
            foreach (
                InstalledModContent content in previous?.Content
                    ?? Array.Empty<InstalledModContent>()
            )
                EnsureNotProtected(content, protectedIDs);
            if (previous != null)
            {
                InstallationState state = await Task.Run(
                    () => InspectInstallation(previous, cancellationToken),
                    cancellationToken
                );
                if (state == InstallationState.Modified)
                {
                    EnsurePackageCanBeRemoved(previous, installed, packCopies, protectedIDs);
                    throw new InstallationConflict(previous, previous.Name + " has local edits.");
                }
                if (state == InstallationState.Intact)
                    foreach (InstalledModContent old in previous.Content)
                        if (!item.Receipt.Content.Any(next => ReleaseKey(next) == ReleaseKey(old)))
                            retained.Add(old.Folder, old);
                foreach (InstalledModContent content in item.Receipt.Content)
                {
                    InstalledModContent owned = previous.Content.FirstOrDefault(old =>
                        ReleaseKey(old) == ReleaseKey(content)
                    );
                    if (owned != null)
                        MovePreparedContent(item.Receipt, content, item.Payload, owned.Folder);
                }
            }
            foreach (InstalledModContent content in item.Receipt.Content)
            {
                InstalledModContent copy = content.IsPack
                    ? packCopies.FirstOrDefault(existing =>
                        existing.IsPack
                        && existing.ID == content.ID
                        && existing.Version == content.Version
                    )
                    : null;
                if (copy != null)
                {
                    EnsureNotDefaultPack(copy);
                    EnsureNoPackDependents(
                        copy,
                        installed
                            .SelectMany(package => package.Content)
                            .Concat(packCopies.Where(pack => pack.Folder != copy.Folder))
                    );
                    throw new InstallationConflict(
                        new InstalledModPackage
                        {
                            Name = copy.DisplayName,
                            Version = copy.Version,
                            Content = new[] { copy },
                        },
                        copy.DisplayName + " is already installed.",
                        inPacksDirectory: true
                    );
                }
                InstalledModPackage conflicting = installed.FirstOrDefault(existing =>
                    existing.ReleaseID != previous?.ReleaseID
                    && existing.Content.Any(entry =>
                        (entry.ID == content.ID && ReleaseKey(entry) == ReleaseKey(content))
                        || entry.Folder.Equals(content.Folder, StringComparison.OrdinalIgnoreCase)
                    )
                );
                if (
                    conflicting != null
                    && (
                        await Task.Run(
                            () => InspectInstallation(conflicting, cancellationToken),
                            cancellationToken
                        ) == InstallationState.Modified
                        || !TryReuseContent(item.Receipt, content, item.Payload, conflicting)
                    )
                )
                {
                    EnsurePackageCanBeRemoved(conflicting, installed, packCopies, protectedIDs);
                    throw new InstallationConflict(
                        conflicting,
                        conflicting.Name + " is already installed."
                    );
                }
                if (folders.TryGetValue(content.Folder, out InstalledModPackage preparedOwner))
                {
                    if (
                        !SameContentFiles(
                            preparedOwner,
                            content.Folder,
                            item.Receipt,
                            content.Folder
                        )
                    )
                        throw new InvalidDataException(
                            "Two packages provide different files for the same native content release: "
                                + content.DisplayName
                                + " "
                                + content.Version
                                + "."
                        );
                    duplicateFolders.Add(Path.Combine(item.Payload, content.Folder));
                }
                else
                    folders.Add(content.Folder, item.Receipt);
                string destination = ResolveFolder(content.Folder);
                if (
                    Directory.Exists(destination)
                    && !installed.Any(existing =>
                        existing.Content.Any(owned =>
                            owned.Folder == content.Folder
                            && ReleaseKey(owned) == ReleaseKey(content)
                        )
                    )
                    && previous?.Content.Any(old =>
                        old.Folder.Equals(content.Folder, StringComparison.OrdinalIgnoreCase)
                    ) != true
                )
                    throw new InvalidOperationException(
                        "A different or locally authored mod already uses "
                            + content.Folder
                            + ". It will not be overwritten."
                    );
            }
        }
        HashSet<string> replaced = new(
            packages.Select(item => item.Receipt.ReleaseID),
            StringComparer.Ordinal
        );
        ContentInstallationRegistry replacement = new ContentInstallationRegistry
        {
            PackBindings = registry.PackBindings,
            Packages = registry
                .Packages.Where(item => !replaced.Contains(item.ReleaseID))
                .Concat(packages.Select(item => item.Receipt))
                .ToArray(),
        };
        EnsureDependenciesSatisfied(replacement.Packages);
        RecordPreparedPackDependencies(replacement, packages);
        foreach (string duplicate in duplicateFolders)
            Directory.Delete(duplicate, true);
        List<(string Folder, string Source)> changes = new();
        foreach (var item in packages)
        {
            InstalledModPackage previous = registry.Packages.SingleOrDefault(package =>
                package.ReleaseID == item.Receipt.ReleaseID
            );
            foreach (
                string folder in (previous?.Content ?? Array.Empty<InstalledModContent>())
                    .Concat(item.Receipt.Content)
                    .Select(content => content.Folder)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
            )
            {
                string source = Path.Combine(item.Payload, folder);
                InstalledModPackage owner = installed.FirstOrDefault(package =>
                    package.Content.Any(content => content.Folder == folder)
                );
                if (owner != null && Directory.Exists(source))
                {
                    if (
                        await Task.Run(
                            () => InspectInstallation(owner, cancellationToken),
                            cancellationToken
                        ) == InstallationState.Intact
                        && SameContentFiles(owner, folder, item.Receipt, folder)
                    )
                        continue;
                    EnsureNotProtected(
                        owner.Content.First(content => content.Folder == folder),
                        protectedIDs
                    );
                }
                if (
                    !Directory.Exists(source)
                    && replacement.Packages.Any(package =>
                        package.Content.Any(content => content.Folder == folder)
                    )
                )
                    continue;
                changes.Add((folder, Directory.Exists(source) ? source : null));
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Invoke("Installing prepared packages", 1);
        // Publishing may have to compare a previous installation with a retained release.
        await Task.Run(
            () => PublishFolders(replacement, changes, transaction, false, retained),
            cancellationToken
        );
    }

    /// <summary>
    /// Captures newly installed children's exact parent chains inside the recoverable registry commit.
    /// </summary>
    /// <param name="replacement">The prospective ownership registry.</param>
    /// <param name="prepared">The dependency-first staged package releases.</param>
    private void RecordPreparedPackDependencies(
        ContentInstallationRegistry replacement,
        IReadOnlyList<(InstalledModPackage Receipt, string Payload)> prepared
    )
    {
        var packs = prepared
            .SelectMany(package =>
                package
                    .Receipt.Content.Where(content => content.IsPack)
                    .Select(content =>
                    {
                        string root = Path.Combine(package.Payload, content.Folder);
                        var definition =
                            ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                                Path.Combine(root, ContentPackageManifest.FileName)
                            );
                        string required =
                            string.IsNullOrEmpty(definition.BasePackID)
                            || definition.InheritedPacks is { Count: > 0 }
                                ? null
                                : FindRequiredPackVersion(
                                    package.Receipt,
                                    definition.BasePackID,
                                    replacement.Packages
                                );
                        return (Definition: definition, Root: root, Required: required);
                    })
            )
            .ToArray();
        var bindings = (replacement.PackBindings ?? Array.Empty<ContentPackBinding>()).ToDictionary(
            binding => (binding.ID, binding.Version),
            binding => binding.Parents
        );
        string[] roots = packs.Select(pack => pack.Root).ToArray();
        var defaults = ContentPackLoader
            .DiscoverPackReleases(_contentRoot)
            .Concat(packs.Select(pack => pack.Definition))
            .GroupBy(pack => pack.ID, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group =>
                    group
                        .Select(pack => pack.Version)
                        .OrderByDescending(
                            version => version,
                            ContentPackageManifest.VersionComparer
                        )
                        .First(),
                StringComparer.Ordinal
            );
        var owners = packs
            .Select((pack, index) => (pack.Definition.ID, pack.Definition.Version, Index: index))
            .ToLookup(pack => (pack.ID, pack.Version), pack => pack.Index);
        var followers = packs.Select(_ => new List<int>()).ToArray();
        var incoming = new int[packs.Length];
        for (int index = 0; index < packs.Length; index++)
        {
            var pack = packs[index];
            string parentID = pack.Definition.BasePackID;
            if (string.IsNullOrEmpty(parentID))
                continue;
            bindings.TryGetValue((pack.Definition.ID, pack.Definition.Version), out var recorded);
            defaults.TryGetValue(parentID, out string fallback);
            string parentVersion =
                pack.Required
                ?? pack.Definition.InheritedPacks?.FirstOrDefault()?.Version
                ?? recorded?.FirstOrDefault()?.Version
                ?? fallback;
            foreach (int parent in owners[(parentID, parentVersion)])
            {
                followers[parent].Add(index);
                incoming[index]++;
            }
        }
        var ready = new Queue<int>(
            Enumerable.Range(0, packs.Length).Where(index => incoming[index] == 0)
        );
        int processed = 0;
        while (ready.Count > 0)
        {
            int index = ready.Dequeue();
            var pack = packs[index];
            ContentPackDefinition definition = pack.Definition;
            if (
                !string.IsNullOrEmpty(definition.BasePackID)
                && definition.InheritedPacks is not { Count: > 0 }
            )
            {
                var required = new Dictionary<string, string>(StringComparer.Ordinal);
                if (pack.Required != null)
                    required.Add(definition.BasePackID, pack.Required);
                try
                {
                    bindings[(definition.ID, definition.Version)] =
                        ContentPackLoader.ResolvePackDependencies(
                            _contentRoot,
                            definition.ID,
                            definition.Version,
                            roots,
                            bindings,
                            required
                        );
                }
                catch (ContentPackNotFoundException) when (pack.Required == null)
                {
                    // Missing undeclared parents are recovered by the installation's caller.
                }
            }
            processed++;
            foreach (int follower in followers[index])
                if (--incoming[follower] == 0)
                    ready.Enqueue(follower);
        }
        if (processed != packs.Length)
            throw new InvalidDataException("The prepared game packs contain an inheritance cycle.");
        replacement.PackBindings = bindings
            .Select(binding => new ContentPackBinding
            {
                ID = binding.Key.ID,
                Version = binding.Key.Version,
                Parents = binding.Value,
            })
            .ToArray();
    }

    /// <summary>
    /// Finds the nearest exact distribution requirement supplying a child's native parent.
    /// </summary>
    /// <param name="package">The package supplying the child.</param>
    /// <param name="parentID">The child's native parent identifier.</param>
    /// <param name="installed">The complete prospective installation inventory.</param>
    /// <returns>The required native parent version, or null when no package requirement supplies it.</returns>
    private string FindRequiredPackVersion(
        InstalledModPackage package,
        string parentID,
        IReadOnlyList<InstalledModPackage> installed
    )
    {
        var available = GetRequiredPackages(package, installed)
            .ToDictionary(item => item.ReleaseID, StringComparer.Ordinal);
        var level = new[] { package };
        var visited = new HashSet<string>(StringComparer.Ordinal) { package.ReleaseID };
        while (level.Length > 0)
        {
            string[] versions = level
                .SelectMany(item => item.Content)
                .Where(content => content.IsPack && content.ID == parentID)
                .Select(content => content.Version)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (versions.Length > 1)
                throw new InvalidDataException(
                    $"Package '{package.Name}' requires multiple native releases of '{parentID}'. Declare the child's inherited pack versions explicitly."
                );
            if (versions.Length == 1)
                return versions[0];
            level = level
                .SelectMany(item => item.Dependencies)
                .Where(visited.Add)
                .Select(reference => available[reference])
                .ToArray();
        }
        return null;
    }

    /// <summary>
    /// Shares an unchanged native release between distribution versions without changing its existing folder.
    /// </summary>
    /// <param name="receipt">The prepared distribution receipt.</param>
    /// <param name="content">Its native content release.</param>
    /// <param name="payload">The transaction-owned prepared files.</param>
    /// <param name="existing">The managed distribution that already owns this release.</param>
    /// <returns>Whether the prepared release can share the existing native files.</returns>
    private static bool TryReuseContent(
        InstalledModPackage receipt,
        InstalledModContent content,
        string payload,
        InstalledModPackage existing
    )
    {
        InstalledModContent owned = existing.Content.FirstOrDefault(candidate =>
            ReleaseKey(candidate) == ReleaseKey(content)
        );
        if (
            existing.Files.Length == 0
            || owned == null
            || !SameContentFiles(existing, owned.Folder, receipt, content.Folder)
        )
            return false;
        MovePreparedContent(receipt, content, payload, owned.Folder);
        return true;
    }

    /// <summary>
    /// Keeps a native release's recorded folder when preparing a reinstall or shared distribution.
    /// </summary>
    /// <param name="receipt">The prepared ownership record.</param>
    /// <param name="content">The prepared native release.</param>
    /// <param name="payload">The transaction's staged payload root.</param>
    /// <param name="folder">The existing native installation folder.</param>
    private static void MovePreparedContent(
        InstalledModPackage receipt,
        InstalledModContent content,
        string payload,
        string folder
    )
    {
        if (content.Folder == folder)
            return;
        Directory.Move(Path.Combine(payload, content.Folder), Path.Combine(payload, folder));
        string prefix = content.Folder + "/";
        foreach (
            InstalledModFile file in receipt.Files.Where(file =>
                file.Path.StartsWith(prefix, StringComparison.Ordinal)
            )
        )
            file.Path = folder + file.Path[(prefix.Length - 1)..];
        content.Folder = folder;
    }

    /// <summary>
    /// Compares the owned native files independently of their installation folder and archive metadata.
    /// </summary>
    /// <param name="left">The existing receipt.</param>
    /// <param name="leftFolder">Its native content folder.</param>
    /// <param name="right">The prepared or other installed receipt.</param>
    /// <param name="rightFolder">Its native content folder.</param>
    /// <returns>Whether both receipts describe the same native files.</returns>
    private static bool SameContentFiles(
        InstalledModPackage left,
        string leftFolder,
        InstalledModPackage right,
        string rightFolder
    ) => ContentFiles(left, leftFolder).SequenceEqual(ContentFiles(right, rightFolder));

    /// <summary>
    /// Gets stable native file identities without distribution-only archive metadata.
    /// </summary>
    /// <param name="package">The owning distribution receipt.</param>
    /// <param name="folder">The native content folder.</param>
    /// <returns>Relative native paths and their checksums in stable order.</returns>
    private static IEnumerable<(string Path, string Checksum)> ContentFiles(
        InstalledModPackage package,
        string folder
    ) =>
        package
            .Files.Where(file =>
                file.Path.StartsWith(folder + "/", StringComparison.Ordinal)
                && file.Path != folder + "/manifest.json"
            )
            .Select(file => (Path: file.Path[(folder.Length + 1)..], Checksum: file.SHA256))
            .OrderBy(file => file.Path, StringComparer.Ordinal);

    /// <summary>
    /// Rejects a proposed package inventory that no longer satisfies an installed exact requirement.
    /// </summary>
    /// <param name="packages">The complete inventory after the proposed installation.</param>
    private static void EnsureDependenciesSatisfied(IEnumerable<InstalledModPackage> packages)
    {
        InstalledModPackage[] proposed = packages.ToArray();
        HashSet<string> releases = proposed
            .Select(item => item.PackageID + "-" + item.Version)
            .ToHashSet(StringComparer.Ordinal);
        foreach (InstalledModPackage package in proposed)
        foreach (string dependency in package.Dependencies)
        {
            if (releases.Contains(dependency))
                continue;
            InstalledModPackage replacement = proposed
                .OrderByDescending(item => item.PackageID.Length)
                .FirstOrDefault(item =>
                    dependency.StartsWith(item.PackageID + "-", StringComparison.Ordinal)
                );
            string requirement =
                replacement == null
                    ? dependency
                    : replacement.Name + " " + dependency[(replacement.PackageID.Length + 1)..];
            string operation =
                replacement == null
                    ? "Cannot install the selected versions. "
                    : "Cannot install " + replacement.Name + " " + replacement.Version + ": ";
            throw new DependencyConflict(
                package.PackageID,
                package.Name,
                operation
                    + package.Name
                    + " requires "
                    + requirement
                    + ". Update or uninstall "
                    + package.Name
                    + " first.",
                package.Version
            );
        }
    }

    /// <summary>
    /// Publishes a prepared folder set using the same recoverable transaction for installs and removals.
    /// </summary>
    /// <param name="replacement">The complete resulting ownership registry.</param>
    /// <param name="folders">Each affected folder and its prepared replacement, or null for removal.</param>
    /// <param name="transaction">The transaction's owned staging directory.</param>
    /// <param name="retainPrevious">Whether removed content must remain available for manual recovery.</param>
    /// <param name="retainedReleases">Verified native releases needed for exact-version restoration.</param>
    private void PublishFolders(
        ContentInstallationRegistry replacement,
        IEnumerable<(string Folder, string Source)> folders,
        string transaction,
        bool retainPrevious,
        IReadOnlyDictionary<string, InstalledModContent> retainedReleases
    )
    {
        var changes = folders.ToArray();
        Directory.CreateDirectory(_modsRoot);
        Directory.CreateDirectory(Path.Combine(transaction, "previous"));
        // A repair needs a distinct commit identity even when package metadata is unchanged.
        replacement.Revision = Guid.NewGuid().ToString("N");
        InstallJournal journal = new InstallJournal
        {
            PreviousRegistry = File.Exists(RegistryPath)
                ? AtomicTextFile.ReadAllText(RegistryPath)
                : string.Empty,
            NextRegistry = JsonUtility.ToJson(replacement, true),
            RetainPrevious = retainPrevious,
            Changes = changes
                .Select(change =>
                {
                    string destination = ResolveFolder(change.Folder);
                    EnsureNoLinks(destination);
                    return new FolderChange
                    {
                        Folder = change.Folder,
                        Backup = HashText(change.Folder),
                        HadPrevious = Directory.Exists(destination),
                        RetainedRelease =
                            retainedReleases != null
                            && retainedReleases.TryGetValue(
                                change.Folder,
                                out InstalledModContent release
                            )
                                ? ReleaseKey(release)
                                : null,
                    };
                })
                .ToArray(),
        };
        AtomicTextFile.WriteAllText(
            Path.Combine(transaction, "pending.json"),
            JsonUtility.ToJson(journal, true)
        );
        try
        {
            for (int i = 0; i < changes.Length; i++)
            {
                string destination = ResolveFolder(changes[i].Folder);
                if (journal.Changes[i].HadPrevious)
                    Directory.Move(
                        destination,
                        Path.Combine(transaction, "previous", journal.Changes[i].Backup)
                    );
                if (changes[i].Source != null)
                    Directory.Move(changes[i].Source, destination);
            }
            WriteRegistry(replacement);
        }
        catch
        {
            RecoverTransaction(transaction);
            throw;
        }
        RecoverTransaction(transaction);
        // Only the live publisher compares files. Reopening the Library needs only moves.
        DiscardDuplicateBackups(transaction, journal.Changes);
    }

    /// <summary>
    /// Completes publication cleanup or restores pre-install folders after an interrupted operation.
    /// </summary>
    /// <param name="transaction">The owned transaction directory.</param>
    private void RecoverTransaction(string transaction)
    {
        string journalPath = Path.Combine(transaction, "pending.json");
        if (!File.Exists(journalPath))
            return;
        EnsureNoLinks(Path.Combine(transaction, "previous"));
        InstallJournal journal = JsonUtility.FromJson<InstallJournal>(
            AtomicTextFile.ReadAllText(journalPath)
        );
        if (
            journal?.Changes == null
            || journal.NextRegistry == null
            || journal.PreviousRegistry == null
        )
            throw new InvalidDataException(
                "An interrupted mod installation needs recovery: " + transaction
            );
        string current = File.Exists(RegistryPath)
            ? AtomicTextFile.ReadAllText(RegistryPath)
            : string.Empty;
        if (current != journal.NextRegistry || journal.NextRegistry == journal.PreviousRegistry)
        {
            if (current != journal.PreviousRegistry)
                throw new InvalidDataException(
                    "The installation records changed during an interrupted transaction. Retained files: "
                        + transaction
                );
            foreach (FolderChange change in journal.Changes.AsEnumerable().Reverse())
            {
                if (
                    change == null
                    || !Regex.IsMatch(change.Backup ?? string.Empty, "^[A-F0-9]{64}$")
                )
                    throw new InvalidDataException(
                        "An interrupted installation contains an invalid recovery path."
                    );
                string destination = ResolveFolder(change.Folder);
                string backup = Path.Combine(transaction, "previous", change.Backup);
                EnsureNoLinks(destination);
                EnsureNoLinks(backup);
                if (change.HadPrevious && !Directory.Exists(backup))
                    continue;
                if (Directory.Exists(destination))
                {
                    string recovery = Path.Combine(
                        _stateRoot,
                        "removed",
                        Guid.NewGuid().ToString("N")
                    );
                    Directory.CreateDirectory(recovery);
                    Directory.Move(destination, Path.Combine(recovery, change.Folder));
                }
                if (change.HadPrevious)
                    Directory.Move(backup, destination);
            }
        }
        else
        {
            foreach (FolderChange change in journal.Changes)
            {
                if (!journal.RetainPrevious && string.IsNullOrEmpty(change.RetainedRelease))
                    continue;
                ValidateFolderName(change.Folder);
                if (!Regex.IsMatch(change.Backup ?? string.Empty, "^[A-F0-9]{64}$"))
                    throw new InvalidDataException(
                        "An interrupted removal contains an invalid recovery path."
                    );
                string backup = Path.Combine(transaction, "previous", change.Backup);
                if (!Directory.Exists(backup))
                    continue;
                EnsureNoLinks(backup);
                string retained = null;
                if (!string.IsNullOrEmpty(change.RetainedRelease))
                {
                    if (!Regex.IsMatch(change.RetainedRelease, "^[A-F0-9]{64}$"))
                        throw new InvalidDataException(
                            "A retained release has an invalid recovery path."
                        );
                    string retainedRoot = Path.Combine(_stateRoot, "retained");
                    EnsureNoLinks(retainedRoot);
                    retained = RetainedReleasePath(retainedRoot, change.RetainedRelease);
                    EnsureNoLinks(retained);
                    if (!Directory.Exists(retained))
                    {
                        Directory.CreateDirectory(retainedRoot);
                        Directory.Move(backup, retained);
                        continue;
                    }
                }
                string removed = Path.Combine(_stateRoot, "removed");
                EnsureNoLinks(removed);
                string recovery = Path.Combine(removed, Path.GetFileName(transaction));
                EnsureNoLinks(recovery);
                Directory.CreateDirectory(recovery);
                string displaced = Path.Combine(recovery, change.Folder);
                if (retained == null)
                {
                    Directory.Move(backup, displaced);
                    continue;
                }
                // Keep the existing copy safe and give saves the freshly verified release.
                try
                {
                    Directory.Move(retained, displaced);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Publish beside a locked copy so saves immediately see the verified files.
                    Directory.Move(
                        backup,
                        ContentInstallationRegistry.NextRetainedReleaseFolder(retained)
                    );
                    TryRemoveEmptyDirectory(recovery);
                    continue;
                }
                // On interruption the journal still owns backup. The empty retained slot
                // is filled by the first-move path above when recovery runs again.
                Directory.Move(backup, retained);
            }
        }
        File.Delete(journalPath);
    }

    /// <summary>
    /// Uses the same current copy as the save loader, defaulting to the first publication path.
    /// </summary>
    /// <param name="root">The retained release directory.</param>
    /// <param name="key">The verified native release key.</param>
    /// <returns>The current folder or the destination of the first retained copy.</returns>
    private static string RetainedReleasePath(string root, string key) =>
        ContentInstallationRegistry.GetRetainedReleaseCopies(root, key).FirstOrDefault()?.First()
        ?? Path.Combine(root, key);

    /// <summary>
    /// Removes disposable staging while retaining any unfinished recovery journal and its backups.
    /// </summary>
    /// <param name="transaction">The owned transaction directory.</param>
    private static void CleanTransaction(string transaction)
    {
        if (
            File.Exists(Path.Combine(transaction, "pending.json")) || !Directory.Exists(transaction)
        )
            return;
        try
        {
            Directory.Delete(transaction, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A locked staging file cannot undo a completed publication. The next lease
            // preserves any stranded previous files before it retries staging cleanup.
        }
    }

    /// <summary>
    /// Distinguishes missing files from changed or additional files before reuse or replacement.
    /// </summary>
    /// <param name="package">The prior package ownership receipt.</param>
    /// <param name="cancellationToken">The requested cancellation during inspection.</param>
    /// <returns>Whether the installation is intact, incomplete, or locally modified.</returns>
    private InstallationState InspectInstallation(
        InstalledModPackage package,
        CancellationToken cancellationToken
    )
    {
        HashSet<string> actual = new(StringComparer.Ordinal);
        bool missing = false;
        foreach (InstalledModContent content in package.Content)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string folder = ResolveFolder(content.Folder);
            if (!Directory.Exists(folder))
            {
                missing = true;
                continue;
            }
            foreach (string path in EnumerateFiles(folder))
            {
                string relative = Path.GetRelativePath(_modsRoot, path).Replace('\\', '/');
                if (relative != content.Folder + "/manifest.json")
                    actual.Add(relative);
            }
        }
        HashSet<string> expected = new(
            package.Files.Select(file => file.Path),
            StringComparer.Ordinal
        );
        if (actual.Except(expected).Any())
            return InstallationState.Modified;
        foreach (InstalledModFile file in package.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Path.Combine(_modsRoot, file.Path);
            if (!File.Exists(path))
                missing = true;
            else if (HashFile(path) != file.SHA256)
                return InstallationState.Modified;
        }
        return missing ? InstallationState.Missing : InstallationState.Intact;
    }

    /// <summary>
    /// Reads one supported native definition without converting its identity or version.
    /// </summary>
    /// <param name="folder">The extracted or installed content directory.</param>
    /// <returns>The native content identity and its requirements.</returns>
    private static InstalledModContent ReadContent(string folder)
    {
        string manifest = ContentPackageManifest.Find(folder);
        ContentPackageType type = ContentPackageManifest.ReadType(manifest);
        if (type == ContentPackageType.Unknown)
            throw new InvalidDataException(
                "Set the project type in the content editor before installing it."
            );
        InstalledModContent content;
        if (type == ContentPackageType.GamePack)
        {
            ContentPackDefinition pack =
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(manifest);
            content = new InstalledModContent
            {
                ID = pack.ID,
                Version = pack.Version,
                DisplayName = pack.DisplayName,
                BasePackID = pack.BasePackID,
                IsPack = true,
            };
        }
        else
        {
            ContentModDefinition mod = ContentFileResolver.ReadValidatedMod(folder);
            content = DescribeMod(mod);
        }
        if (
            string.IsNullOrWhiteSpace(content.ID)
            || string.IsNullOrWhiteSpace(content.Version)
            || string.IsNullOrWhiteSpace(content.DisplayName)
        )
            throw new InvalidDataException(
                "Content definitions must declare an ID, version, and display name."
            );
        return content;
    }

    /// <summary>
    /// Tests whether a directory contains a native content definition.
    /// </summary>
    /// <param name="folder">The candidate directory.</param>
    /// <returns>Whether a supported definition exists.</returns>
    private static bool HasDefinition(string folder) => ContentPackageManifest.Exists(folder);

    /// <summary>
    /// Enumerates ordinary content files without following symbolic links.
    /// </summary>
    /// <param name="folder">The managed content directory.</param>
    /// <returns>The ordinary files below it.</returns>
    private static IEnumerable<string> EnumerateFiles(string folder)
    {
        EnsureNoLinks(folder);
        foreach (string path in Directory.EnumerateFileSystemEntries(folder))
        {
            EnsureNoLinks(path);
            if (Directory.Exists(path))
            {
                foreach (string child in EnumerateFiles(path))
                    yield return child;
            }
            else if (
                !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(path) != ".DS_Store"
            )
                yield return path;
        }
    }

    /// <summary>
    /// Rejects linked paths before reading, moving, or removing managed content.
    /// </summary>
    /// <param name="path">The managed path.</param>
    private static void EnsureNoLinks(string path)
    {
        if (
            (File.Exists(path) || Directory.Exists(path))
            && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0
        )
            throw new IOException(
                "Linked content paths cannot be replaced by the mod manager: " + path
            );
    }

    /// <summary>
    /// Resolves one receipt-owned folder without allowing access outside Mods.
    /// </summary>
    /// <param name="folder">The direct child folder name.</param>
    /// <returns>The absolute content folder.</returns>
    private string ResolveFolder(string folder)
    {
        ValidateFolderName(folder);
        return Path.Combine(_modsRoot, folder);
    }

    /// <summary>
    /// Reads copies installed directly under the content pack root.
    /// </summary>
    /// <returns>The native definitions with their current folder names.</returns>
    private IEnumerable<InstalledModContent> ReadPackCopies()
    {
        if (!Directory.Exists(_packsRoot))
            yield break;
        foreach (string folder in Directory.EnumerateDirectories(_packsRoot).Where(HasDefinition))
        {
            InstalledModContent content = ReadContent(folder);
            content.Folder = Path.GetFileName(folder);
            yield return content;
        }
    }

    /// <summary>
    /// Protects the catalog's fallback pack from removal.
    /// </summary>
    /// <param name="content">The existing content involved in the conflict.</param>
    private void EnsureNotDefaultPack(InstalledModContent content)
    {
        if (content.ID == ContentPackLoader.GetDefaultPackID(_contentRoot))
            throw new InvalidOperationException(
                content.DisplayName + " is required by the game and cannot be removed."
            );
    }

    /// <summary>
    /// Verifies that an installed package can be detached from the library.
    /// </summary>
    /// <param name="current">The package whose files would be removed.</param>
    /// <param name="installed">The current library, including managed and manually installed mods.</param>
    /// <param name="packCopies">The packs installed directly in the content root.</param>
    /// <param name="protectedIDs">Content currently in use by the caller.</param>
    /// <param name="validateSelection">Checks saved dependencies for the copies that would disappear.</param>
    private void EnsurePackageCanBeRemoved(
        InstalledModPackage current,
        IReadOnlyList<InstalledModPackage> installed,
        IEnumerable<InstalledModContent> packCopies,
        IReadOnlyCollection<string> protectedIDs,
        Action<IReadOnlyList<InstalledModContent>> validateSelection = null
    )
    {
        string reference = current.ReleaseID;
        InstalledModPackage dependent = installed.FirstOrDefault(item =>
            item.ReleaseID != current.ReleaseID && item.Dependencies.Contains(reference)
        );
        if (dependent != null)
            throw new DependencyConflict(
                dependent.PackageID,
                dependent.Name,
                dependent.Name
                    + " requires "
                    + current.Name
                    + " "
                    + current.Version
                    + ". Update or uninstall "
                    + dependent.Name
                    + " first.",
                dependent.Version
            );
        var otherContent = installed
            .Where(item => item.ReleaseID != current.ReleaseID)
            .SelectMany(item => item.Content)
            .ToArray();
        // A shared native folder stays installed until its last receipt is removed.
        validateSelection?.Invoke(
            current
                .Content.Where(content =>
                    !content.IsPack && !otherContent.Any(other => other.Folder == content.Folder)
                )
                .ToArray()
        );
        var possiblePackDependents = otherContent.Concat(packCopies).ToArray();
        ContentModDefinition[] otherMods = current.Content.All(content => content.IsPack)
            ? Array.Empty<ContentModDefinition>()
            : otherContent
                .Where(content => !content.IsPack)
                .Select(content => ReadInstalledMod(content.Folder))
                .OfType<ContentModDefinition>()
                .ToArray();
        foreach (InstalledModContent content in current.Content)
        {
            EnsureNotProtected(content, protectedIDs);
            EnsureNoPackDependents(content, possiblePackDependents);
            if (!content.IsPack && ReadInstalledMod(content.Folder) is ContentModDefinition mod)
                EnsureNoModDependents(mod, otherMods);
        }
    }

    /// <summary>
    /// Reads the live manifest for an installed add-on, since a receipt can predate rule edits.
    /// </summary>
    /// <param name="folder">The installed add-on's folder name.</param>
    /// <returns>The manifest, or null if the installation does not have a valid manifest.</returns>
    private ContentModDefinition ReadInstalledMod(string folder)
    {
        try
        {
            return ContentFileResolver.ReadValidatedMod(ResolveFolder(folder));
        }
        catch (Exception exception)
            when (ContentFileResolver.IsInvalidModDefinitionException(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// Protects an add-on that is the only installed release satisfying another mod's requirement.
    /// </summary>
    /// <param name="content">The release to remove.</param>
    /// <param name="installed">The readable add-on manifests outside the package being removed.</param>
    private static void EnsureNoModDependents(
        ContentModDefinition content,
        IEnumerable<ContentModDefinition> installed
    )
    {
        ContentModDefinition[] compatible = installed
            .Where(mod =>
                mod.SupportsPack(content.BasePackID, content.BasePackVersion)
                || content.SupportsAllPacks
            )
            .ToArray();
        ContentModDefinition dependent = compatible.FirstOrDefault(mod =>
            mod.ID != content.ID
            && mod.Requires.Any(requirement =>
                requirement.MatchesRelease(content)
                && !compatible.Any(other =>
                    other.SupportsPack(mod.BasePackID, mod.BasePackVersion)
                    && requirement.MatchesRelease(other)
                )
            )
        );
        if (dependent != null)
            throw new DependencyConflict(
                dependent.ID,
                dependent.DisplayName,
                dependent.DisplayName
                    + " requires "
                    + content.DisplayName
                    + ". Update or uninstall "
                    + dependent.DisplayName
                    + " first.",
                dependent.Version
            );
    }

    /// <summary>
    /// Protects a pack from removal while other installed content inherits from it.
    /// </summary>
    /// <param name="content">The existing content that would be removed.</param>
    /// <param name="installed">The other content currently installed.</param>
    private void EnsureNoPackDependents(
        InstalledModContent content,
        IEnumerable<InstalledModContent> installed
    )
    {
        if (!content.IsPack)
            return;
        InstalledModContent[] candidates = installed.ToArray();
        IReadOnlyList<ContentPackDefinition> definitions = ContentPackLoader.DiscoverPackReleases(
            _contentRoot
        );
        foreach (InstalledModContent dependent in candidates)
        {
            string requiredVersion =
                dependent.BasePackID == content.ID ? dependent.BasePackVersion : null;
            bool requiresPack = dependent.BasePackID == content.ID;
            if (dependent.IsPack)
            {
                ContentPackDefinition definition = definitions.FirstOrDefault(pack =>
                    pack.ID == dependent.ID && pack.Version == dependent.Version
                );
                IReadOnlyList<ContentPackDependency> parents =
                    definition == null
                        ? null
                        : ContentPackLoader.GetInheritedPacks(_contentRoot, definition);
                if (definition != null)
                {
                    requiresPack = definition.BasePackID == content.ID;
                    requiredVersion = null;
                }
                ContentPackDependency requirement = parents?.FirstOrDefault(parent =>
                    parent.ID == content.ID
                );
                if (requirement != null)
                {
                    requiresPack = true;
                    requiredVersion = requirement.Version;
                }
            }
            if (
                !requiresPack
                || (!string.IsNullOrEmpty(requiredVersion) && requiredVersion != content.Version)
                || candidates.Any(other =>
                    other.IsPack
                    && other.ID == content.ID
                    && (string.IsNullOrEmpty(requiredVersion) || other.Version == requiredVersion)
                )
            )
                continue;
            throw new DependencyConflict(
                dependent.ID,
                dependent.DisplayName,
                "Cannot remove "
                    + content.DisplayName
                    + ": "
                    + dependent.DisplayName
                    + " requires "
                    + content.DisplayName
                    + (string.IsNullOrEmpty(requiredVersion) ? string.Empty : " " + requiredVersion)
                    + ". Update or uninstall "
                    + dependent.DisplayName
                    + " first.",
                dependent.Version
            );
        }
    }

    /// <summary>
    /// Prevents filesystem operations on content whose assets are currently in use.
    /// </summary>
    /// <param name="content">The native identity being changed.</param>
    /// <param name="protectedIDs">The caller's in-use content identities.</param>
    private static void EnsureNotProtected(
        InstalledModContent content,
        IReadOnlyCollection<string> protectedIDs
    )
    {
        if (protectedIDs?.Contains(content.ID) == true)
            throw new ContentInUse(content.DisplayName);
    }

    /// <summary>
    /// Reads the ownership registry without treating damaged metadata as an empty installation.
    /// </summary>
    /// <returns>The recorded packages.</returns>
    private ContentInstallationRegistry ReadRegistry()
    {
        ContentInstallationRegistry registry = ContentInstallationRegistry.Read(_contentRoot);
        if (
            registry?.Packages == null
            || registry.FormatVersion > 1
            || registry.Packages.Any(package =>
                package?.Content == null || package.Files == null || package.Dependencies == null
            )
        )
            throw new InvalidDataException(
                "The mod manager's installation records could not be read."
            );
        if (
            registry.Packages.Any(package => string.IsNullOrEmpty(package.PackageID))
            || registry
                .Packages.Select(package => package.ReleaseID)
                .Distinct(StringComparer.Ordinal)
                .Count() != registry.Packages.Length
        )
            throw new InvalidDataException(
                "The mod manager's package records contain duplicate or missing identities."
            );
        Dictionary<
            string,
            (InstalledModPackage Package, InstalledModContent Content)
        > ownedFolders = new(StringComparer.OrdinalIgnoreCase);
        foreach (InstalledModPackage package in registry.Packages)
        {
            package.Files = package
                .Files.Where(file =>
                    file == null
                    || !package.Content.Any(content =>
                        content != null && file.Path == content.Folder + "/manifest.json"
                    )
                )
                .ToArray();
            foreach (InstalledModContent content in package.Content)
            {
                if (content == null || string.IsNullOrWhiteSpace(content.ID))
                    throw new InvalidDataException(
                        "The mod manager's content records contain a missing identity."
                    );
                ValidateFolderName(content.Folder);
                if (
                    ownedFolders.TryGetValue(content.Folder, out var owner)
                    && (
                        ReleaseKey(owner.Content) != ReleaseKey(content)
                        || !SameContentFiles(
                            owner.Package,
                            owner.Content.Folder,
                            package,
                            content.Folder
                        )
                    )
                )
                    throw new InvalidDataException(
                        "The mod manager's content records contain overlapping folders."
                    );
                ownedFolders[content.Folder] = (package, content);
            }
            foreach (InstalledModFile file in package.Files)
                if (
                    file == null
                    || string.IsNullOrEmpty(file.Path)
                    || !package.Content.Any(content =>
                        file.Path.StartsWith(content.Folder + "/", StringComparison.Ordinal)
                    )
                    || !Regex.IsMatch(file.SHA256 ?? string.Empty, "^[A-F0-9]{64}$")
                )
                    throw new InvalidDataException(
                        "The mod manager's file records do not match their owning package."
                    );
        }
        foreach (InstalledModFile file in registry.Packages.SelectMany(package => package.Files))
            if (
                string.IsNullOrEmpty(file.Path)
                || file.Path.Split('/')
                    .Any(part => part is ".." or "." || string.IsNullOrEmpty(part))
                || file.Path.Contains('\\')
                || file.Path.Contains(':')
                || Path.IsPathRooted(file.Path)
            )
                throw new InvalidDataException(
                    "The mod manager's file records contain an invalid path."
                );
        return registry;
    }

    /// <summary>
    /// Atomically publishes the complete ownership registry.
    /// </summary>
    /// <param name="registry">The successfully installed package set.</param>
    private void WriteRegistry(ContentInstallationRegistry registry) =>
        registry.Write(_contentRoot);

    /// <summary>
    /// Acquires the installation lease shared by game and editor processes.
    /// </summary>
    /// <param name="recover">Whether to finish interrupted publications before returning.</param>
    /// <returns>The lease released when its stream is disposed.</returns>
    private FileStream AcquireLease(bool recover = true)
    {
        EnsureNoLinks(_modsRoot);
        EnsureNoLinks(_stateRoot);
        Directory.CreateDirectory(_stateRoot);
        FileStream lease;
        try
        {
            lease = new FileStream(
                Path.Combine(_stateRoot, "install.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None
            );
        }
        catch (IOException exception)
        {
            throw new IOException(
                "Another mod installation is in progress. Wait for it to finish and retry.",
                exception
            );
        }
        try
        {
            string transactions = Path.Combine(_stateRoot, "transactions");
            EnsureNoLinks(transactions);
            if (Directory.Exists(transactions))
                foreach (string transaction in Directory.EnumerateDirectories(transactions))
                {
                    EnsureNoLinks(transaction);
                    bool pending = File.Exists(Path.Combine(transaction, "pending.json"));
                    if (!recover)
                    {
                        if (pending)
                            throw new InvalidOperationException(
                                "Reopen the Library to finish an interrupted installation before cleaning up."
                            );
                        continue;
                    }
                    if (pending)
                        RecoverTransaction(transaction);
                    else if (!PreserveUnjournaledBackups(transaction))
                        continue;
                    CleanTransaction(transaction);
                }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Preserves orphaned previous files whose journal can no longer prove they are disposable.
    /// </summary>
    /// <param name="transaction">The unjournaled staging directory.</param>
    /// <returns>Whether the remaining staging files can be discarded.</returns>
    private bool PreserveUnjournaledBackups(string transaction)
    {
        string previous = Path.Combine(transaction, "previous");
        try
        {
            EnsureNoLinks(previous);
            if (
                !Directory.Exists(previous) || !Directory.EnumerateFileSystemEntries(previous).Any()
            )
                return true;
            string removed = Path.Combine(_stateRoot, "removed");
            EnsureNoLinks(removed);
            Directory.CreateDirectory(removed);
            Directory.Move(previous, Path.Combine(removed, Guid.NewGuid().ToString("N")));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Retry preservation on the next lease without blocking unrelated installations.
            return false;
        }
    }

    /// <summary>
    /// Creates a transaction directory with a compact name to leave room for nested archive paths.
    /// </summary>
    /// <returns>The created staging and recovery directory.</returns>
    private string CreateTransaction()
    {
        string path = Path.Combine(_stateRoot, "transactions", NewTransactionID());
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Generates a compact folder name for isolated installation or recovery work.
    /// </summary>
    /// <returns>A unique path segment safe to use on every supported platform.</returns>
    private static string NewTransactionID() =>
        Convert
            .ToBase64String(Guid.NewGuid().ToByteArray())
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    /// <summary>
    /// Returns the stable archive-cache path for one exact package release.
    /// </summary>
    /// <param name="packageID">The package identity.</param>
    /// <param name="version">The distribution version.</param>
    /// <returns>The cached archive path.</returns>
    private string ArchivePath(string packageID, string version) =>
        Path.Combine(_stateRoot, "archives", HashText(packageID + "\0" + version) + ".zip");

    /// <summary>
    /// Validates a direct, portable Mods child directory name.
    /// </summary>
    /// <param name="name">The content folder name.</param>
    private static void ValidateFolderName(string name)
    {
        if (
            string.IsNullOrWhiteSpace(name)
            || name is "." or ".."
            || name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) >= 0
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
        )
            throw new InvalidDataException("Content has an invalid installation folder name.");
    }

    /// <summary>
    /// Computes a stable file checksum for managed-file ownership checks.
    /// </summary>
    /// <param name="path">The ordinary file path.</param>
    /// <returns>The uppercase SHA-256 digest.</returns>
    private static string HashFile(string path)
    {
        using SHA256 hash = SHA256.Create();
        using FileStream stream = File.OpenRead(path);
        return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", string.Empty);
    }

    /// <summary>
    /// Produces a filesystem-safe cache key without changing the displayed package identity.
    /// </summary>
    /// <param name="value">The exact identity to key.</param>
    /// <returns>The stable SHA-256 cache key.</returns>
    private static string HashText(string value)
    {
        using SHA256 hash = SHA256.Create();
        return BitConverter
            .ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value)))
            .Replace("-", string.Empty);
    }

    /// <summary>
    /// Identifies one immutable native release across reinstallations and downgrades.
    /// </summary>
    /// <param name="content">The verified installed release.</param>
    /// <returns>A stable key for its retained directory.</returns>
    private static string ReleaseKey(InstalledModContent content) =>
        HashText(
            string.Concat(
                new[]
                {
                    content.IsPack.ToString(),
                    content.ID,
                    content.Version,
                    content.BasePackID,
                    content.BasePackVersion,
                }.Select(value => $"{value?.Length ?? 0}:{value}")
            )
        );

    /// <summary>
    /// Retains enough filesystem intent to recover an interrupted installation.
    /// </summary>
    [Serializable]
    private sealed class InstallJournal
    {
        public string PreviousRegistry;
        public string NextRegistry;
        public bool RetainPrevious;
        public FolderChange[] Changes;
    }

    /// <summary>
    /// Describes one owned folder replacement without storing a path outside the manager's roots.
    /// </summary>
    [Serializable]
    private sealed class FolderChange
    {
        public string Folder;
        public string Backup;
        public bool HadPrevious;
        public string RetainedRelease;
    }

    /// <summary>
    /// Describes whether an installation can be reused or repaired without replacing local edits.
    /// </summary>
    private enum InstallationState
    {
        Intact,
        Missing,
        Modified,
    }

    /// <summary>
    /// Identifies content whose files are held by the open editor project.
    /// </summary>
    public sealed class ContentInUse : InvalidOperationException
    {
        /// <summary>
        /// Explains why the project must close before its content files can change.
        /// </summary>
        /// <param name="name">The display name of the content in use.</param>
        internal ContentInUse(string name)
            : base(
                name + " is used by the open project. Close the project before changing its files."
            ) { }
    }

    /// <summary>
    /// Identifies an exact dependency absent from the available release metadata.
    /// </summary>
    public sealed class DependencyUnavailable : InvalidOperationException
    {
        public IReadOnlyList<string> References { get; }
        public string Reference => References[0];

        /// <summary>
        /// Records every missing reference found before the transaction can proceed.
        /// </summary>
        /// <param name="references">The distinct missing distribution releases.</param>
        internal DependencyUnavailable(ISet<string> references)
            : base(
                references.Count == 1
                    ? $"Required package '{references.First()}' could not be found. Refresh the catalog or import that release from file."
                    : $"{references.Count} required packages could not be found. Refresh the catalog or import the missing releases."
            )
        {
            References = references
                .OrderBy(reference => reference, StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>
    /// Identifies the dependent package to inspect when its requirement blocks a content operation.
    /// </summary>
    public sealed class DependencyConflict : InvalidOperationException
    {
        public string DependentID { get; }
        public string DependentName { get; }
        public string DependentVersion { get; }

        /// <summary>
        /// Records the dependent's identity and the requirement preventing the operation.
        /// </summary>
        /// <param name="dependentID">The installed package identity or native content ID.</param>
        /// <param name="dependentName">The dependent's display name.</param>
        /// <param name="message">The requirement and the available corrective action.</param>
        /// <param name="dependentVersion">The exact distribution or native release that needs attention.</param>
        internal DependencyConflict(
            string dependentID,
            string dependentName,
            string message,
            string dependentVersion
        )
            : base(message)
        {
            DependentID = dependentID;
            DependentName = dependentName;
            DependentVersion = dependentVersion;
        }
    }

    /// <summary>
    /// Identifies the existing installation that must be removed before a package can be installed.
    /// </summary>
    public sealed class InstallationConflict : InvalidOperationException
    {
        internal InstalledModPackage Existing { get; }
        internal bool InPacksDirectory { get; }
        public bool CanMoveToProjects => Existing.IsLooseProject;
        public string Name => Existing.Name;
        public string Version => Existing.Version;

        /// <summary>
        /// Records the exact installation that blocked the operation.
        /// </summary>
        /// <param name="existing">The existing package or native copy.</param>
        /// <param name="message">The reason the installation stopped.</param>
        /// <param name="inPacksDirectory">Whether the copy is installed directly in Packs.</param>
        internal InstallationConflict(
            InstalledModPackage existing,
            string message,
            bool inPacksDirectory = false
        )
            : base(message)
        {
            Existing = existing;
            InPacksDirectory = inPacksDirectory;
        }
    }

    /// <summary>
    /// Reads standard package identity when inspecting an archive.
    /// </summary>
    [Serializable]
    private sealed class Manifest
    {
        public string name;
        public string version_number;
        public string description;
        public string website_url;
        public string[] dependencies;
    }
}
