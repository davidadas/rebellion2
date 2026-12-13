using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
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
public sealed class ModPackageStore
{
    private const int _maximumArchiveEntries = 100000;
    private const long _maximumExtractedBytes = 16L * 1024 * 1024 * 1024;
    private const long _maximumEntryBytes = 4L * 1024 * 1024 * 1024;
    private readonly string _contentRoot;
    private readonly string _packsRoot;
    private readonly string _modsRoot;
    private readonly string _stateRoot;
    private readonly IThunderstoreClient _client;
    private string RegistryPath => ContentInstallationRegistry.GetPath(_contentRoot);

    public ThunderstoreCatalog Catalog { get; }

    /// <summary>
    /// Combines catalog releases with recorded download identities so an older installation can be repaired offline.
    /// </summary>
    /// <returns>Known community releases, including previously installed releases absent from the cached catalog.</returns>
    public IReadOnlyList<ThunderstorePackage> GetAvailablePackages()
    {
        var packages = Catalog
            .Read()
            .ToDictionary(package => package.full_name, StringComparer.Ordinal);
        foreach (
            var group in ReadRegistry()
                .Packages.Where(package => !package.Local)
                .GroupBy(package => package.PackageID)
        )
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
    public IReadOnlyList<InstalledModPackage> FindPackSources(string id, string version) =>
        ReadRegistry()
            .Packages.Where(package =>
                !package.Local
                && package.Content.Any(content =>
                    content.IsPack
                    && content.ID == id
                    && (string.IsNullOrEmpty(version) || content.Version == version)
                )
            )
            .OrderByDescending(package => package.Version, ContentPackageManifest.VersionComparer)
            .ToArray();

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
    /// Finds native project folders in Mods that are not owned by an installation receipt.
    /// </summary>
    /// <returns>The existing project folders not owned by an installation receipt.</returns>
    public string[] GetUnmanagedProjectFolders()
    {
        HashSet<string> managed = new(
            ReadRegistry()
                .Packages.SelectMany(package => package.Content)
                .Select(content => content.Folder),
            StringComparer.OrdinalIgnoreCase
        );
        return Directory.Exists(_modsRoot)
            ? Directory
                .EnumerateDirectories(_modsRoot)
                .Where(folder =>
                    !managed.Contains(Path.GetFileName(folder)) && HasDefinition(folder)
                )
                .OrderBy(folder => folder, StringComparer.Ordinal)
                .ToArray()
            : Array.Empty<string>();
    }

    /// <summary>
    /// Lists managed packages and manually installed native content without changing either.
    /// </summary>
    /// <returns>The installed package identities.</returns>
    public IReadOnlyList<InstalledModPackage> GetInstalled()
    {
        List<InstalledModPackage> result = ReadRegistry().Packages.ToList();
        HashSet<string> managed = new HashSet<string>(
            result.SelectMany(package => package.Content).Select(content => content.Folder),
            StringComparer.OrdinalIgnoreCase
        );
        if (Directory.Exists(_modsRoot))
            foreach (
                string folder in Directory
                    .EnumerateDirectories(_modsRoot)
                    .OrderBy(path => path, StringComparer.Ordinal)
            )
            {
                string name = Path.GetFileName(folder);
                if (managed.Contains(name) || !HasDefinition(folder))
                    continue;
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
        foreach (
            InstalledModContent content in requirements.SelectMany(required => required.Content)
        )
        {
            try
            {
                InstalledModContent actual = ReadContent(ResolveFolder(content.Folder));
                if (
                    actual.ID != content.ID
                    || actual.Version != content.Version
                    || actual.IsPack != content.IsPack
                )
                    return new InvalidDataException(
                        "The installed content definition differs from its package record. Reinstall or import the edited content again."
                    );
                string packID = actual.IsPack ? actual.ID : actual.BasePackID;
                ContentPackLoader.CreatePackResolver(
                    _contentRoot,
                    packID,
                    actual.IsPack ? actual.Version : actual.BasePackVersion
                );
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
        return null;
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
    public async Task InstallAsync(
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
        IReadOnlyList<ThunderstorePackage> catalog,
        IReadOnlyCollection<string> protectedContentIDs,
        Action<string, float> progress,
        CancellationToken cancellationToken,
        ContentPackDependency requiredPack = null
    )
    {
        using FileStream lease = AcquireLease();
        ContentInstallationRegistry registry = ReadRegistry();
        PreservePackDependencies(registry);
        List<(ThunderstorePackage Package, ThunderstorePackageVersion Version)> plan = BuildPlan(
            package,
            version,
            catalog
        );
        HashSet<string> plannedIDs = plan.Select(item =>
                item.Package.full_name + "-" + item.Version.version_number
            )
            .ToHashSet(StringComparer.Ordinal);
        cancellationToken.ThrowIfCancellationRequested();
        EnsureDependenciesSatisfied(
            registry
                .Packages.Where(item => !plannedIDs.Contains(item.ReleaseID))
                .Concat(
                    plan.Select(item => new InstalledModPackage
                    {
                        PackageID = item.Package.full_name,
                        Name = item.Package.name,
                        Version = item.Version.version_number,
                        Dependencies = item.Version.dependencies ?? Array.Empty<string>(),
                    })
                )
        );
        string transaction = CreateTransaction();
        try
        {
            var (prepared, provided) = await PreparePlanAsync(
                plan,
                registry,
                transaction,
                package.full_name + "-" + version.version_number,
                progress,
                cancellationToken
            );
            VerifyRequiredPack(provided, requiredPack);
            await CommitAsync(
                registry,
                prepared,
                protectedContentIDs,
                transaction,
                progress,
                cancellationToken
            );
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Reuses intact dependencies and stages missing releases through the same path for downloads and ZIP imports.
    /// </summary>
    /// <param name="plan">The exact dependency-first release plan.</param>
    /// <param name="registry">The current installation records.</param>
    /// <param name="transaction">The transaction-owned staging folder.</param>
    /// <param name="reinstallRelease">The explicitly selected release to reinstall even when intact, or null for dependencies only.</param>
    /// <param name="progress">The visible preparation progress.</param>
    /// <param name="cancellationToken">The requested cancellation.</param>
    /// <returns>The staged replacements and all native content supplied by the plan.</returns>
    private async Task<(
        List<(InstalledModPackage Receipt, string Payload)> Prepared,
        List<InstalledModContent> Provided
    )> PreparePlanAsync(
        IEnumerable<(ThunderstorePackage Package, ThunderstorePackageVersion Version)> plan,
        ContentInstallationRegistry registry,
        string transaction,
        string reinstallRelease,
        Action<string, float> progress,
        CancellationToken cancellationToken
    )
    {
        List<(InstalledModPackage Receipt, string Payload)> prepared = new();
        List<InstalledModContent> provided = new();
        foreach (var item in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string release = item.Package.full_name + "-" + item.Version.version_number;
            InstalledModPackage current = registry.Packages.SingleOrDefault(installed =>
                installed.ReleaseID == release
            );
            if (
                release != reinstallRelease
                && current != null
                && await Task.Run(
                    () => InspectInstallation(current, cancellationToken),
                    cancellationToken
                ) == InstallationState.Intact
            )
            {
                provided.AddRange(current.Content);
                continue;
            }
            var staged = await PrepareReleaseAsync(
                item.Package,
                item.Version,
                Path.Combine(transaction, prepared.Count.ToString(CultureInfo.InvariantCulture)),
                progress,
                cancellationToken
            );
            prepared.Add(staged);
            provided.AddRange(staged.Receipt.Content);
        }
        return (prepared, provided);
    }

    /// <summary>
    /// Rejects an unrelated search result before its staged files can affect installed content.
    /// </summary>
    /// <param name="provided">The native content supplied by verified or staged releases.</param>
    /// <param name="required">The native pack requested by the recovery workflow.</param>
    private static void VerifyRequiredPack(
        IEnumerable<InstalledModContent> provided,
        ContentPackDependency required
    )
    {
        if (
            required == null
            || provided.Any(content =>
                content.IsPack
                && content.ID == required.ID
                && (string.IsNullOrEmpty(required.Version) || content.Version == required.Version)
            )
        )
            return;
        throw new InvalidDataException(
            "This release does not provide game pack '"
                + required.ID
                + "'"
                + (
                    string.IsNullOrEmpty(required.Version)
                        ? string.Empty
                        : " version '" + required.Version + "'"
                )
                + ". Choose another release or import the required pack. No installed content was changed."
        );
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
            catch (Exception exception)
                when (exception
                        is InvalidDataException
                            or System.Xml.XmlException
                            or EndOfStreamException
                            or InvalidOperationException
                            or ArgumentException
                )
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
            progress?.Invoke("Preparing " + package.name, 0);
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
        Dictionary<string, InstalledModPackage> available = (
            installed ?? GetInstalled()
        ).ToDictionary(item => item.PackageID + "-" + item.Version, StringComparer.Ordinal);
        List<InstalledModPackage> result = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        HashSet<string> visiting = new(StringComparer.Ordinal);
        VisitInstalledRequirement(package, available, seen, visiting, result);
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
    private static void VisitInstalledRequirement(
        InstalledModPackage package,
        IReadOnlyDictionary<string, InstalledModPackage> available,
        ISet<string> seen,
        ISet<string> visiting,
        ICollection<InstalledModPackage> result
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
                throw new DependencyUnavailable(reference);
            VisitInstalledRequirement(required, available, seen, visiting, result);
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
        using FileStream lease = AcquireLease();
        ContentInstallationRegistry registry = ReadRegistry();
        PreservePackDependencies(registry);
        string transaction = CreateTransaction();
        try
        {
            var staged = await PrepareAsync(
                archive,
                Path.Combine(transaction, "local"),
                null,
                null,
                cancellationToken,
                requiredPackageReference
            );
            List<(InstalledModPackage Receipt, string Payload)> prepared = new();
            List<InstalledModContent> provided = new(staged.Receipt.Content);
            if (staged.Receipt.Dependencies.Length > 0)
            {
                var local = new ThunderstorePackage
                {
                    full_name = staged.Receipt.PackageID,
                    name = staged.Receipt.Name,
                };
                var release = new ThunderstorePackageVersion
                {
                    version_number = staged.Receipt.Version,
                    dependencies = staged.Receipt.Dependencies,
                };
                var plan = BuildPlan(local, release, GetAvailablePackages());
                var dependencies = await PreparePlanAsync(
                    plan.Where(item => item.Package != local),
                    registry,
                    transaction,
                    null,
                    progress,
                    cancellationToken
                );
                prepared.AddRange(dependencies.Prepared);
                provided.AddRange(dependencies.Provided);
            }
            prepared.Add(staged);
            VerifyRequiredPack(provided, requiredPack);
            string cache = ArchivePath(staged.Receipt.PackageID, staged.Receipt.Version);
            Directory.CreateDirectory(Path.GetDirectoryName(cache));
            if (!File.Exists(cache))
                File.Copy(archive, cache);
            await CommitAsync(
                registry,
                prepared,
                protectedContentIDs,
                transaction,
                progress,
                cancellationToken
            );
            return staged.Receipt;
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Moves the existing installation identified by an install conflict to recovery storage.
    /// </summary>
    /// <param name="conflict">The exact conflict reported during installation.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    /// <returns>The native content removed from the library.</returns>
    public InstalledModContent[] RemoveConflictingInstallation(
        InstallationConflict conflict,
        IReadOnlyCollection<string> protectedContentIDs
    )
    {
        if (!conflict.InPacksDirectory)
        {
            Uninstall(conflict.Existing, protectedContentIDs);
            return conflict.Existing.Content;
        }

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

        string removed = Path.Combine(_stateRoot, "removed");
        EnsureNoLinks(removed);
        string recovery = Path.Combine(removed, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(recovery);
        Directory.Move(source, Path.Combine(recovery, expected.Folder));
        return conflict.Existing.Content;
    }

    /// <summary>
    /// Removes one package while preserving its files in a recovery folder and retaining its archives.
    /// </summary>
    /// <param name="package">The exact installed package selected by the player.</param>
    /// <param name="protectedContentIDs">Content currently in use by the caller.</param>
    public void Uninstall(
        InstalledModPackage package,
        IReadOnlyCollection<string> protectedContentIDs
    )
    {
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
        EnsurePackageCanBeRemoved(current, installed, ReadPackCopies(), protectedContentIDs);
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
                InspectInstallation(current, CancellationToken.None) == InstallationState.Intact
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
    /// Lists managed releases and redundant downloads with their size and any known reason to keep them.
    /// </summary>
    /// <param name="uses">Content requirements from current selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="cancellationToken">The requested cancellation of inspection.</param>
    /// <returns>The storage items available for review.</returns>
    public IReadOnlyList<ModCleanupItem> GetCleanupItems(
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        CancellationToken cancellationToken
    )
    {
        using FileStream lease = AcquireLease();
        return ReadCleanupTargets(ReadRegistry(), uses, protectedIDs, cancellationToken)
            .Select(target => target.Item)
            .ToArray();
    }

    /// <summary>
    /// Verifies a proposed batch against the releases that would remain installed or available to saves.
    /// </summary>
    /// <param name="keys">The storage items chosen for removal.</param>
    /// <param name="uses">Content requirements from current selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="cancellationToken">The requested cancellation of inspection.</param>
    /// <returns>The verified removal preview and total reclaimable bytes.</returns>
    public ModCleanupPlan ReviewCleanup(
        IReadOnlyCollection<string> keys,
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        CancellationToken cancellationToken
    )
    {
        using FileStream lease = AcquireLease();
        return PrepareCleanup(ReadRegistry(), keys, uses, protectedIDs, cancellationToken).Plan;
    }

    /// <summary>
    /// Permanently removes the reviewed managed files after rechecking ownership and requirements.
    /// </summary>
    /// <param name="reviewed">The removal plan approved by the player.</param>
    /// <param name="uses">The latest requirements from selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="cancellationToken">The requested cancellation before removal begins.</param>
    /// <returns>The file bytes removed.</returns>
    public long CleanUp(
        ModCleanupPlan reviewed,
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        CancellationToken cancellationToken
    )
    {
        using FileStream lease = AcquireLease();
        ContentInstallationRegistry registry = ReadRegistry();
        if (registry.Revision != reviewed.Revision)
            throw new InvalidOperationException("The library changed. Review cleanup again.");
        var prepared = PrepareCleanup(
            registry,
            reviewed.Items.Select(item => item.Key).ToArray(),
            uses,
            protectedIDs,
            cancellationToken
        );
        if (
            prepared.Plan.Bytes != reviewed.Bytes
            || !prepared
                .Plan.Items.Select(item => (item.Key, item.Bytes))
                .SequenceEqual(reviewed.Items.Select(item => (item.Key, item.Bytes)))
        )
            throw new InvalidOperationException("The files changed. Review cleanup again.");
        cancellationToken.ThrowIfCancellationRequested();
        if (prepared.Remaining.Length != registry.Packages.Length || prepared.Retained.Length > 0)
        {
            string transaction = CreateTransaction();
            try
            {
                registry.Packages = prepared.Remaining;
                PublishFolders(
                    registry,
                    prepared.Folders.Select(folder => (folder, (string)null)),
                    transaction,
                    false,
                    null,
                    prepared.Retained.Select(Path.GetFileName)
                );
            }
            finally
            {
                CleanTransaction(transaction);
            }
        }
        foreach (string archive in prepared.Downloads)
        {
            EnsureNoLinks(archive);
            File.Delete(archive);
        }
        return prepared.Plan.Bytes;
    }

    /// <summary>
    /// Builds the selected removal against surviving receipts and native manifests.
    /// </summary>
    /// <param name="registry">The current managed ownership records.</param>
    /// <param name="keys">The selected storage items.</param>
    /// <param name="uses">Content requirements from current selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="cancellationToken">The requested cancellation of inspection.</param>
    /// <returns>The reviewed storage and the exact owned paths affected by removal.</returns>
    private (
        ModCleanupPlan Plan,
        InstalledModPackage[] Remaining,
        string[] Folders,
        string[] Retained,
        string[] Downloads
    ) PrepareCleanup(
        ContentInstallationRegistry registry,
        IReadOnlyCollection<string> keys,
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        CancellationToken cancellationToken
    )
    {
        var selectedKeys = keys.ToHashSet(StringComparer.Ordinal);
        CleanupTarget[] targets = ReadCleanupTargets(
                registry,
                uses,
                protectedIDs,
                cancellationToken
            )
            .Where(target => selectedKeys.Contains(target.Item.Key))
            .OrderBy(target => target.Item.Key, StringComparer.Ordinal)
            .ToArray();
        if (targets.Length == 0 || targets.Length != selectedKeys.Count)
            throw new ArgumentException("The selected files changed. Review cleanup again.");
        foreach (CleanupTarget target in targets)
        {
            if (target.Item.RetentionReason != null)
                throw new ArgumentException(target.Item.RetentionReason);
            if (
                target.Package != null
                && InspectInstallation(target.Package, cancellationToken)
                    != InstallationState.Intact
            )
                throw new ArgumentException(
                    target.Item.Name + " has missing files or local changes and was kept."
                );
        }

        CleanupTarget[] releases = targets.Where(target => target.Download == null).ToArray();
        var removedPackages = releases
            .Where(target => target.Package != null)
            .Select(target => target.Package.ReleaseID)
            .ToHashSet(StringComparer.Ordinal);
        var removedRetained = releases
            .Where(target => target.Retained != null)
            .Select(target => target.Retained)
            .ToHashSet(StringComparer.Ordinal);
        InstalledModPackage[] remaining = registry
            .Packages.Where(package => !removedPackages.Contains(package.ReleaseID))
            .ToArray();
        if (releases.Length > 0)
            VerifyCleanupDependencies(removedPackages, removedRetained, releases);

        var survivingFolders = remaining
            .SelectMany(package => package.Content)
            .Select(content => content.Folder)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] folders = releases
            .Where(target => target.Package != null)
            .SelectMany(target => target.Package.Content)
            .Select(content => content.Folder)
            .Where(folder => !survivingFolders.Contains(folder))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string[] downloads = targets
            .Select(target =>
                target.Download
                ?? (
                    target.Package == null
                        ? null
                        : ArchivePath(target.Package.PackageID, target.Package.Version)
                )
            )
            .Where(path => path != null && File.Exists(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        long bytes =
            folders.Sum(folder => DirectoryBytes(ResolveFolder(folder)))
            + removedRetained.Sum(DirectoryBytes)
            + downloads.Sum(FileBytes);
        return (
            new ModCleanupPlan(
                targets.Select(target => target.Item).ToArray(),
                bytes,
                registry.Revision
            ),
            remaining,
            folders,
            removedRetained.ToArray(),
            downloads
        );
    }

    /// <summary>
    /// Reuses the existing native dependency checks after excluding the complete proposed batch.
    /// </summary>
    /// <param name="removedPackages">The exact managed releases selected together.</param>
    /// <param name="removedRetained">The archived native release directories selected together.</param>
    /// <param name="releases">The selected release targets.</param>
    private void VerifyCleanupDependencies(
        HashSet<string> removedPackages,
        HashSet<string> removedRetained,
        IReadOnlyList<CleanupTarget> releases
    )
    {
        InstalledModPackage[] remaining = GetInstalled()
            .Where(package => !removedPackages.Contains(package.ReleaseID))
            .ToArray();
        foreach (
            InstalledModPackage package in releases
                .Select(target => target.Package)
                .OfType<InstalledModPackage>()
        )
            EnsureNoPackageDependents(package, remaining);

        var roots = remaining
            .SelectMany(package => package.Content)
            .Where(content => HasDefinition(ResolveFolder(content.Folder)))
            .Select(content => (Content: content, Root: ResolveFolder(content.Folder)))
            .Concat(
                ReadPackCopies()
                    .Select(pack => (Content: pack, Root: Path.Combine(_packsRoot, pack.Folder)))
            )
            .Concat(
                ContentInstallationRegistry
                    .GetRetainedReleaseFolders(_contentRoot)
                    .Concat(ContentFileResolver.GetArchivedPackageFolders(_contentRoot))
                    .Where(root => !removedRetained.Contains(root) && HasDefinition(root))
                    .Select(root => (Content: ReadContent(root), Root: root))
            )
            .Distinct()
            .ToArray();
        InstalledModContent[] nativeContent = roots.Select(item => item.Content).ToArray();
        ContentPackDefinition[] packs = roots
            .Where(item => item.Content.IsPack)
            .Select(item =>
                ContentDefinitionSerializer.Deserialize<ContentPackDefinition>(
                    ContentPackageManifest.Find(item.Root, ContentPackageType.GamePack)
                )
            )
            .ToArray();
        foreach (ContentPackDefinition pack in packs)
            if (
                !string.IsNullOrEmpty(pack.BasePackID)
                && ContentPackLoader.GetInheritedPacks(_contentRoot, pack) == null
            )
                pack.InheritedPacks = ContentPackLoader
                    .ResolvePackDependencies(_contentRoot, pack.ID, pack.Version, null, null, null)
                    .ToList();
        ContentModDefinition[] mods = roots
            .Where(item => !item.Content.IsPack)
            .Select(item => ReadModForRemoval(item.Root))
            .OfType<ContentModDefinition>()
            .ToArray();
        foreach (CleanupTarget target in releases)
        {
            foreach (InstalledModContent content in target.Content)
            {
                EnsureNoPackDependents(content, nativeContent, packs);
                if (
                    !content.IsPack
                    && ReadModForRemoval(target.Retained ?? ResolveFolder(content.Folder))
                        is { } mod
                )
                    EnsureNoModDependents(mod, mods);
            }
        }
    }

    /// <summary>
    /// Reads the store's exact release folders and downloads with known installed copies.
    /// </summary>
    /// <param name="registry">The managed ownership records.</param>
    /// <param name="uses">Content requirements from current selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="cancellationToken">The requested cancellation of inspection.</param>
    /// <returns>The current storage inventory.</returns>
    private IEnumerable<CleanupTarget> ReadCleanupTargets(
        ContentInstallationRegistry registry,
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        CancellationToken cancellationToken
    )
    {
        string defaultPackID = ContentPackLoader.GetDefaultPackID(_contentRoot);
        string archivesRoot = Path.Combine(_stateRoot, "archives");
        EnsureNoLinks(archivesRoot);
        var managedDownloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (InstalledModPackage package in registry.Packages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = package.Name + " " + package.Version;
            string archive = ArchivePath(package.PackageID, package.Version);
            managedDownloads.Add(archive);
            long downloadBytes = FileBytes(archive);
            long bytes = package.Content.Sum(content =>
                DirectoryBytes(ResolveFolder(content.Folder))
            );
            string reason = package
                .Content.Select(content =>
                    CleanupRetentionReason(content, uses, protectedIDs, defaultPackID)
                )
                .FirstOrDefault(value => value != null);
            yield return new CleanupTarget
            {
                Item = new ModCleanupItem(
                    "installed/" + package.ReleaseID,
                    name,
                    bytes + downloadBytes,
                    reason
                ),
                Package = package,
                Content = package.Content,
            };
            if (downloadBytes > 0)
                yield return new CleanupTarget
                {
                    Item = new ModCleanupItem(
                        "download/" + package.ReleaseID,
                        name + " (download)",
                        downloadBytes
                    ),
                    Package = package,
                    Download = archive,
                };
        }
        if (Directory.Exists(archivesRoot))
        {
            var files = Directory
                .EnumerateFiles(archivesRoot, "*.zip")
                .Where(path => !managedDownloads.Contains(path))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (files.Count > 0)
                foreach (ThunderstorePackage package in Catalog.Read())
                foreach (ThunderstorePackageVersion release in package.versions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string archive = ArchivePath(package.full_name, release.version_number);
                    if (!files.Remove(archive))
                        continue;
                    yield return new CleanupTarget
                    {
                        Item = new ModCleanupItem(
                            "download/" + package.full_name + "-" + release.version_number,
                            package.name + " " + release.version_number + " (download)",
                            FileBytes(archive)
                        ),
                        Download = archive,
                    };
                }
        }
        EnsureNoLinks(Path.Combine(_stateRoot, "retained"));
        foreach (string root in ContentInstallationRegistry.GetRetainedReleaseFolders(_contentRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoLinks(root);
            if (!Regex.IsMatch(Path.GetFileName(root), "^[A-F0-9]{64}$") || !HasDefinition(root))
                continue;
            InstalledModContent content = ReadContent(root);
            if (Path.GetFileName(root) != ReleaseKey(content))
                continue;
            yield return new CleanupTarget
            {
                Item = new ModCleanupItem(
                    "retained/" + Path.GetFileName(root),
                    content.DisplayName + " " + content.Version + " (retained)",
                    DirectoryBytes(root),
                    CleanupRetentionReason(content, uses, protectedIDs, defaultPackID)
                ),
                Retained = root,
                Content = new[] { content },
            };
        }
    }

    /// <summary>
    /// Explains why a native release must remain available.
    /// </summary>
    /// <param name="content">The installed or retained native release.</param>
    /// <param name="uses">Content requirements from current selections and saves.</param>
    /// <param name="protectedIDs">Content in use by the editor.</param>
    /// <param name="defaultPackID">The bundled campaign identity from the catalog.</param>
    /// <returns>The first applicable reason to retain the release, or null.</returns>
    private static string CleanupRetentionReason(
        InstalledModContent content,
        IReadOnlyList<ContentVersionUse> uses,
        IReadOnlyCollection<string> protectedIDs,
        string defaultPackID
    )
    {
        if (content.IsPack && content.ID == defaultPackID)
            return "Required by the game.";
        if (protectedIDs?.Contains(content.ID) == true)
            return "In use by the open project.";
        return uses.FirstOrDefault(use =>
            use.IsPack == content.IsPack
            && use.ID == content.ID
            && (string.IsNullOrEmpty(use.Version) || use.Version == content.Version)
        )?.Reason;
    }

    /// <summary>
    /// Counts the ordinary bytes beneath a managed directory.
    /// </summary>
    /// <param name="folder">The resolved managed directory.</param>
    /// <returns>The combined length of its files.</returns>
    private static long DirectoryBytes(string folder) =>
        Directory.Exists(folder) ? EnumerateFiles(folder).Sum(FileBytes) : 0;

    /// <summary>
    /// Counts a file without following links.
    /// </summary>
    /// <param name="path">The resolved managed file.</param>
    /// <returns>The length of the file, or zero if it is missing.</returns>
    private static long FileBytes(string path)
    {
        EnsureNoLinks(path);
        return File.Exists(path) ? new FileInfo(path).Length : 0;
    }

    /// <summary>
    /// Finds exact dependency releases and rejects cycles before staging files.
    /// </summary>
    /// <param name="package">The requested package.</param>
    /// <param name="version">The requested release.</param>
    /// <param name="catalog">The available dependency listings.</param>
    /// <returns>A dependency-first installation order.</returns>
    private static List<(
        ThunderstorePackage Package,
        ThunderstorePackageVersion Version
    )> BuildPlan(
        ThunderstorePackage package,
        ThunderstorePackageVersion version,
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
        List<(ThunderstorePackage Package, ThunderstorePackageVersion Version)> result = new();
        HashSet<string> visiting = new(StringComparer.Ordinal);
        HashSet<string> selected = new(StringComparer.Ordinal);
        VisitDependency(package, version, releases, selected, visiting, result);
        return result;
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
        ICollection<(ThunderstorePackage Package, ThunderstorePackageVersion Version)> result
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
                throw new DependencyUnavailable(dependency);
            VisitDependency(next.Package, next.Version, releases, selected, visiting, result);
        }
        visiting.Remove(releaseID);
        result.Add((package, version));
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
            content.Folder = content.ID + "-" + ReleaseKey(content);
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
                string target = Path.GetFullPath(Path.Combine(extracted, name));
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
                string extension = Path.GetExtension(name).ToLowerInvariant();
                if (
                    extension
                    is ".cs"
                        or ".dll"
                        or ".exe"
                        or ".dylib"
                        or ".so"
                        or ".asmdef"
                        or ".asmref"
                        or ".rsp"
                        or ".sh"
                        or ".bat"
                        or ".ps1"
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
        PublishFolders(replacement, changes, transaction, false, retained);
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
    /// <param name="removedRetainedFolders">Exact retained folder names selected for permanent removal.</param>
    private void PublishFolders(
        ContentInstallationRegistry replacement,
        IEnumerable<(string Folder, string Source)> folders,
        string transaction,
        bool retainPrevious,
        IReadOnlyDictionary<string, InstalledModContent> retainedReleases,
        IEnumerable<string> removedRetainedFolders = null
    )
    {
        var changes = folders
            .Select(folder => (folder.Folder, folder.Source, IsRetained: false))
            .Concat(
                (removedRetainedFolders ?? Enumerable.Empty<string>()).Select(folder =>
                    (Folder: folder, Source: (string)null, IsRetained: true)
                )
            )
            .ToArray();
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
                    string destination = ResolvePublicationFolder(change.Folder, change.IsRetained);
                    EnsureNoLinks(destination);
                    return new FolderChange
                    {
                        Folder = change.Folder,
                        Backup = HashText(
                            change.IsRetained ? "retained/" + change.Folder : change.Folder
                        ),
                        IsRetained = change.IsRetained,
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
                string destination = ResolvePublicationFolder(
                    changes[i].Folder,
                    changes[i].IsRetained
                );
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
                string destination = ResolvePublicationFolder(change.Folder, change.IsRetained);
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
                if (!string.IsNullOrEmpty(change.RetainedRelease))
                {
                    if (!Regex.IsMatch(change.RetainedRelease, "^[A-F0-9]{64}$"))
                        throw new InvalidDataException(
                            "A retained release has an invalid recovery path."
                        );
                    string retained = Path.Combine(_stateRoot, "retained", change.RetainedRelease);
                    EnsureNoLinks(retained);
                    if (!Directory.Exists(retained))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(retained));
                        Directory.Move(backup, retained);
                        continue;
                    }
                }
                if (!journal.RetainPrevious)
                    continue;
                string recovery = Path.Combine(
                    _stateRoot,
                    "removed",
                    Path.GetFileName(transaction)
                );
                Directory.CreateDirectory(recovery);
                Directory.Move(backup, Path.Combine(recovery, change.Folder));
            }
        }
        File.Delete(journalPath);
    }

    /// <summary>
    /// Removes disposable staging while retaining any unfinished recovery journal and its backups.
    /// </summary>
    /// <param name="transaction">The owned transaction directory.</param>
    private static void CleanTransaction(string transaction)
    {
        if (
            !File.Exists(Path.Combine(transaction, "pending.json")) && Directory.Exists(transaction)
        )
            Directory.Delete(transaction, true);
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
            ContentModDefinition mod = ContentFileResolver.ReadModDefinition(manifest);
            content = new InstalledModContent
            {
                ID = mod.ID,
                Version = mod.Version,
                DisplayName = mod.DisplayName,
                BasePackID = mod.BasePackID,
                BasePackVersion = mod.BasePackVersion,
            };
            if (
                string.IsNullOrWhiteSpace(content.BasePackID)
                || string.IsNullOrWhiteSpace(content.BasePackVersion)
            )
                throw new InvalidDataException(
                    "Add-on mods must declare their required base pack and version."
                );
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
    /// Resolves an owned publication folder in the installed or retained storage root.
    /// </summary>
    /// <param name="folder">The direct child folder in the recorded publication.</param>
    /// <param name="isRetained">Whether the folder is a retained native release.</param>
    /// <returns>The absolute managed folder.</returns>
    private string ResolvePublicationFolder(string folder, bool isRetained)
    {
        if (!isRetained)
            return ResolveFolder(folder);
        if (!Regex.IsMatch(folder ?? string.Empty, "^[A-F0-9]{64}$"))
            throw new InvalidDataException("A retained release has an invalid folder name.");
        string root = Path.Combine(_stateRoot, "retained");
        EnsureNoLinks(root);
        return Path.Combine(root, folder);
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
    private void EnsurePackageCanBeRemoved(
        InstalledModPackage current,
        IReadOnlyList<InstalledModPackage> installed,
        IEnumerable<InstalledModContent> packCopies,
        IReadOnlyCollection<string> protectedIDs
    )
    {
        EnsureNoPackageDependents(current, installed);
        var otherContent = installed
            .Where(item => item.ReleaseID != current.ReleaseID)
            .SelectMany(item => item.Content)
            .ToArray();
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
    /// Checks whether another installed package requires the selected distribution release.
    /// </summary>
    /// <param name="current">The release being removed.</param>
    /// <param name="installed">The packages that can still require the release.</param>
    private static void EnsureNoPackageDependents(
        InstalledModPackage current,
        IEnumerable<InstalledModPackage> installed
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
    }

    /// <summary>
    /// Reads the live manifest for an installed add-on, since a receipt can predate rule edits.
    /// </summary>
    /// <param name="folder">The installed add-on's folder name.</param>
    /// <returns>The manifest, or null if the installation does not have a valid manifest.</returns>
    private ContentModDefinition ReadInstalledMod(string folder) =>
        ReadModForRemoval(ResolveFolder(folder));

    /// <summary>
    /// Reads dependency declarations from an installed or retained native mod.
    /// </summary>
    /// <param name="root">The resolved native mod folder.</param>
    /// <returns>The readable mod definition, when present.</returns>
    private static ContentModDefinition ReadModForRemoval(string root)
    {
        try
        {
            return ContentFileResolver.ReadValidatedMod(root);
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
                mod.BasePackID == content.BasePackID
                && mod.BasePackVersion == content.BasePackVersion
            )
            .ToArray();
        ContentModDefinition dependent = compatible.FirstOrDefault(mod =>
            mod.ID != content.ID
            && mod.Requires.Any(requirement =>
                requirement.MatchesRelease(content.ID, content.Version)
                && !compatible.Any(other => requirement.MatchesRelease(other.ID, other.Version))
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
    /// <param name="definitions">The candidate pack definitions, including retained releases when supplied.</param>
    private void EnsureNoPackDependents(
        InstalledModContent content,
        IEnumerable<InstalledModContent> installed,
        IReadOnlyList<ContentPackDefinition> definitions = null
    )
    {
        if (!content.IsPack)
            return;
        InstalledModContent[] candidates = installed.ToArray();
        definitions ??= ContentPackLoader.DiscoverPackReleases(_contentRoot);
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
    /// <returns>The lease released when its stream is disposed.</returns>
    private FileStream AcquireLease()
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
            if (Directory.Exists(transactions))
                foreach (string transaction in Directory.EnumerateDirectories(transactions))
                {
                    EnsureNoLinks(transaction);
                    RecoverTransaction(transaction);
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
    /// Creates a transaction directory with a compact name to leave room for nested archive paths.
    /// </summary>
    /// <returns>The created staging and recovery directory.</returns>
    private string CreateTransaction()
    {
        string id = Convert
            .ToBase64String(Guid.NewGuid().ToByteArray())
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        string path = Path.Combine(_stateRoot, "transactions", id);
        Directory.CreateDirectory(path);
        return path;
    }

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
        public bool IsRetained;
        public string RetainedRelease;
    }

    /// <summary>
    /// Connects an inventory item to storage owned by the installer.
    /// </summary>
    private sealed class CleanupTarget
    {
        public ModCleanupItem Item;
        public InstalledModPackage Package;
        public string Retained;
        public string Download;
        public InstalledModContent[] Content;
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
        public string Reference { get; }

        /// <summary>
        /// Records the unavailable release so the caller can refresh download sources once.
        /// </summary>
        /// <param name="reference">The exact distribution dependency reference.</param>
        internal DependencyUnavailable(string reference)
            : base(
                "Required package '"
                    + reference
                    + "' could not be found. Refresh the catalog or import that release from file."
            )
        {
            Reference = reference;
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
