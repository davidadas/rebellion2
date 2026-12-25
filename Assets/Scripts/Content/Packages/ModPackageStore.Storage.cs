using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

public sealed partial class ModPackageStore
{
    /// <summary>
    /// Lists the space the library can recover without removing installed or retained releases.
    /// The paths stay inside the store so confirmation can only cover the original selection.
    /// </summary>
    public sealed class StorageCleanup
    {
        internal readonly Dictionary<
            string,
            (long Size, DateTime Written, string Digest)
        > Archives = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, (string Keeper, long Size)> Backups = new(
            StringComparer.Ordinal
        );

        public int ArchiveCount => Archives.Count;
        public int BackupCount => Backups.Count;
        public long Bytes =>
            Archives.Values.Sum(item => item.Size) + Backups.Values.Sum(item => item.Size);

        /// <summary>
        /// Starts an empty selection for a single installation.
        /// </summary>
        internal StorageCleanup() { }
    }

    /// <summary>
    /// Finds cached package archives and redundant copies left by earlier uninstalls.
    /// </summary>
    /// <param name="cancellationToken">Cancels the scan between entries.</param>
    /// <returns>The proposed deletion set for the user to review.</returns>
    public StorageCleanup PreviewStorageCleanup(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream lease = AcquireLease(recover: false);
        return ScanStorage(null, cancellationToken);
    }

    /// <summary>
    /// Rechecks the confirmed selection under the installation lock. New files and changed
    /// archives are excluded, and each backup must still match the same surviving copy.
    /// </summary>
    /// <param name="approved">The selection shown in the confirmation dialog.</param>
    /// <param name="cancellationToken">Cancels work between entries.</param>
    /// <returns>The files actually removed, including partial results if canceled after a deletion.</returns>
    public StorageCleanup CleanStorage(
        StorageCleanup approved,
        CancellationToken cancellationToken = default
    )
    {
        if (approved == null)
            throw new ArgumentNullException(nameof(approved));
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream lease = AcquireLease(recover: false);
        return ScanStorage(approved, cancellationToken);
    }

    /// <summary>
    /// Discovers candidates under the manager's own roots on both passes. The confirmation
    /// is a filter on that inventory and cannot supply arbitrary paths to delete.
    /// </summary>
    /// <param name="approved">The reviewed selection, or null to preview.</param>
    /// <param name="token">Cancels work between entries and during comparisons.</param>
    /// <returns>The proposed or completed work.</returns>
    private StorageCleanup ScanStorage(StorageCleanup approved, CancellationToken token)
    {
        StorageCleanup result = new();
        string archives = Path.Combine(_stateRoot, "archives");
        string removed = Path.Combine(_stateRoot, "removed");
        string retained = Path.Combine(_stateRoot, "retained");
        EnsureNoLinks(archives);
        EnsureNoLinks(removed);
        EnsureNoLinks(retained);
        try
        {
            if (Directory.Exists(removed) || Directory.Exists(retained))
                ScanBackups(removed, retained, approved, result, token);

            if (Directory.Exists(archives))
            {
                byte[] buffer = new byte[65536];
                foreach (FileInfo archive in new DirectoryInfo(archives).EnumerateFiles("*.zip"))
                {
                    token.ThrowIfCancellationRequested();
                    if (Regex.IsMatch(archive.Name, @"\A[A-F0-9]{64}\.zip\z"))
                        CheckArchive(archive, approved, result, buffer, token);
                }
            }
        }
        catch (OperationCanceledException)
            when (approved != null && result.ArchiveCount + result.BackupCount > 0)
        {
            // These entries have already been removed. Report them even on cancellation.
        }
        return result;
    }

    /// <summary>
    /// Checks the entire ZIP, since importing a different archive can preserve its timestamp
    /// and length. Hold the file against writers while verifying its contents.
    /// </summary>
    /// <param name="archive">One manager-owned ZIP.</param>
    /// <param name="approved">The reviewed selection, or null to preview.</param>
    /// <param name="result">Accumulates eligible or removed files.</param>
    /// <param name="buffer">Reusable buffer for the current scan.</param>
    /// <param name="token">Cancels before removal or between reads.</param>
    private static void CheckArchive(
        FileInfo archive,
        StorageCleanup approved,
        StorageCleanup result,
        byte[] buffer,
        CancellationToken token
    )
    {
        try
        {
            if (
                (archive.Attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0
                || approved?.Archives.ContainsKey(archive.FullName) == false
            )
                return;

            (long Size, DateTime Written, string Digest) stamp;
            using (FileStream stream = archive.Open(FileMode.Open, FileAccess.Read, FileShare.None))
            using (SHA256 hash = SHA256.Create())
            {
                int count;
                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.TransformBlock(buffer, 0, count, buffer, 0);
                }
                hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                stamp = (stream.Length, archive.LastWriteTimeUtc, BitConverter.ToString(hash.Hash));
            }
            if (approved != null)
            {
                if (approved.Archives[archive.FullName] != stamp || !StillCurrent(archive))
                    return;
                token.ThrowIfCancellationRequested();
                archive.Delete();
            }
            result.Archives.Add(archive.FullName, stamp);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A locked or inaccessible cache entry must not block other candidates.
        }
    }

    /// <summary>
    /// Groups recovery copies by managed folder. Each distinct tree gets a survivor,
    /// preferring the release used by saves even when there are other variants.
    /// </summary>
    /// <param name="removed">Recovery root for displaced copies.</param>
    /// <param name="retained">Release root used by the save resolver.</param>
    /// <param name="approved">The reviewed selection, or null to preview.</param>
    /// <param name="result">Accumulates eligible or removed backups.</param>
    /// <param name="token">Cancels the scan or removal between files.</param>
    private void ScanBackups(
        string removed,
        string retained,
        StorageCleanup approved,
        StorageCleanup result,
        CancellationToken token
    )
    {
        IGrouping<string, string>[] copies = ContentInstallationRegistry
            .GetRetainedReleaseCopies(retained)
            .Where(group => Regex.IsMatch(group.Key, @"\A[A-F0-9]{64}\z"))
            .ToArray();
        ILookup<string, string> releases = copies.ToLookup(
            group => group.Key[.._managedFolderHashLength],
            group => group.First(),
            StringComparer.Ordinal
        );
        IEnumerable<string> candidates = copies
            .SelectMany(group => group.Skip(1))
            .Concat(RecoveryCopies(removed, token));
        foreach (
            IGrouping<string, string> group in candidates.GroupBy(
                path => Path.GetFileName(path)[.._managedFolderHashLength],
                StringComparer.Ordinal
            )
        )
        {
            List<string> keepers = releases[group.Key].ToList();
            foreach (string backup in group.OrderBy(path => path, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (approved != null)
                {
                    if (!approved.Backups.TryGetValue(backup, out (string Keeper, long Size) match))
                        keepers.Add(backup);
                    else if (
                        keepers.Contains(match.Keeper)
                        && RemoveDuplicate(backup, match.Keeper, match.Size, token)
                    )
                        result.Backups.Add(backup, match);
                    continue;
                }

                foreach (string keeper in keepers)
                {
                    long? bytes = MatchingBackupSize(backup, keeper, token);
                    if (bytes.HasValue)
                    {
                        result.Backups.Add(backup, (keeper, bytes.Value));
                        break;
                    }
                }
                if (!result.Backups.ContainsKey(backup))
                    keepers.Add(backup);
            }
        }
    }

    /// <summary>
    /// Enumerates only managed release folders under completed removal transactions.
    /// </summary>
    /// <param name="removed">The recovery root.</param>
    /// <param name="token">Cancels enumeration between transactions.</param>
    /// <returns>Candidate directories, excluding loose files and manual recovery folders.</returns>
    private static IEnumerable<string> RecoveryCopies(string removed, CancellationToken token) =>
        RecoveryFolders(removed, token).Where(path => IsManagedFolderName(Path.GetFileName(path)));

    /// <summary>
    /// Distinguishes the store's hashed release directories from loose project folders.
    /// </summary>
    /// <param name="name">The original directory name.</param>
    /// <returns>Whether the name has the managed release format.</returns>
    private static bool IsManagedFolderName(string name) =>
        name.Length == _managedFolderHashLength && Regex.IsMatch(name, @"\A[A-F0-9]+\z");

    /// <summary>
    /// Enumerates the original folders kept by completed removal transactions.
    /// </summary>
    /// <param name="removed">The recovery root.</param>
    /// <param name="token">Cancels enumeration between transactions.</param>
    /// <returns>Recovery folders from the store's transactions.</returns>
    private static IEnumerable<string> RecoveryFolders(string removed, CancellationToken token)
    {
        if (!Directory.Exists(removed))
            yield break;
        foreach (DirectoryInfo transaction in new DirectoryInfo(removed).EnumerateDirectories())
        {
            token.ThrowIfCancellationRequested();
            if (
                !Regex.IsMatch(transaction.Name, @"\A[A-Za-z0-9_-]{22}\z")
                || (transaction.Attributes & FileAttributes.ReparsePoint) != 0
            )
                continue;
            foreach (string backup in Directory.EnumerateDirectories(transaction.FullName))
                yield return backup;
        }
    }

    /// <summary>
    /// Locates one displaced loose mod without changing any files.
    /// </summary>
    /// <param name="folder">The editor's original working path.</param>
    /// <param name="destination">The vacant destination when a backup is found.</param>
    /// <returns>The matching backup path, or null for manual location.</returns>
    public string FindProjectBackup(string folder, out string destination)
    {
        destination = null;
        string original = Path.GetFullPath(folder)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(original);
        var comparison =
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
        string removed = Path.Combine(_stateRoot, "removed");
        if (
            !string.Equals(Path.GetDirectoryName(original), _modsRoot, comparison)
            || IsManagedFolderName(name)
            || !Directory.Exists(removed)
        )
            return null;

        ValidateFolderName(name);
        EnsureNoLinks(removed);
        string projects = ContentFileResolver.ResolveProjectsRootPath(_contentRoot);
        EnsureNoLinks(projects);
        destination = Path.Combine(projects, name);
        if (
            Directory.Exists(original)
            || File.Exists(original)
            || Directory.Exists(destination)
            || File.Exists(destination)
        )
            return null;

        string[] matches = RecoveryFolders(removed, CancellationToken.None)
            .Where(path => string.Equals(Path.GetFileName(path), name, comparison))
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
            return null;

        string source = matches[0];
        EnsureNoLinks(source);
        EnsureNoLinks(ContentPackageManifest.Find(source));
        if (ReadContent(source).IsPack)
            return null;
        return source;
    }

    /// <summary>
    /// Recovers a missing remembered loose mod only when one removal transaction matches.
    /// Staging preserves the recovery copy and prevents partial projects from appearing.
    /// </summary>
    /// <param name="folder">The original working folder remembered by the editor.</param>
    /// <param name="backup">The backup selected on the project row.</param>
    /// <returns>The recovered working path, or null when manual location is needed.</returns>
    public string RestoreMissingProject(string folder, string backup)
    {
        using FileStream lease = AcquireLease();
        string source = FindProjectBackup(folder, out string destination);
        if (source == null || source != backup)
            return null;
        string projects = Path.GetDirectoryName(destination);
        string transaction = CreateTransaction();
        try
        {
            string staged = Path.Combine(transaction, "project");
            CopyProject(source, staged);
            Directory.CreateDirectory(projects);
            Directory.Move(staged, destination);
            return destination;
        }
        finally
        {
            CleanTransaction(transaction);
        }
    }

    /// <summary>
    /// Copies the complete working folder, including publishing drafts, without following links.
    /// </summary>
    /// <param name="source">The recovery folder to preserve.</param>
    /// <param name="destination">A fresh staging directory.</param>
    private static void CopyProject(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string path in Directory.EnumerateFileSystemEntries(source))
        {
            EnsureNoLinks(path);
            string target = Path.Combine(destination, Path.GetFileName(path));
            if (Directory.Exists(path))
                CopyProject(path, target);
            else
                File.Copy(path, target);
        }
    }

    /// <summary>
    /// Removes a redundant recovery copy created when a verified release takes the retained slot.
    /// A failed comparison leaves the committed installation and both copies intact.
    /// </summary>
    /// <param name="transaction">The completed publication's staging directory.</param>
    /// <param name="changes">The folders associated with the committed release.</param>
    private void DiscardDuplicateBackups(string transaction, FolderChange[] changes)
    {
        string removed = Path.Combine(_stateRoot, "removed");
        string recovery = Path.Combine(removed, Path.GetFileName(transaction));
        if (!Directory.Exists(recovery))
            return;

        foreach (FolderChange change in changes)
        {
            if (string.IsNullOrEmpty(change.RetainedRelease))
                continue;
            string backup = Path.Combine(recovery, change.Folder);
            if (!Directory.Exists(backup))
                continue;
            try
            {
                EnsureNoLinks(removed);
                EnsureNoLinks(recovery);
                string retained = RetainedReleasePath(
                    Path.Combine(_stateRoot, "retained"),
                    change.RetainedRelease
                );
                if (RemoveDuplicate(backup, retained, null, CancellationToken.None))
                    continue;

                // The new retained tree can match an earlier variant even when it differs
                // from the one it just displaced. Only remove a proven duplicate of this release.
                foreach (string other in RecoveryCopies(removed, CancellationToken.None).ToArray())
                {
                    if (other == backup || Path.GetFileName(other) != change.Folder)
                        continue;
                    if (
                        MatchingBackupSize(other, retained, CancellationToken.None).HasValue
                        && RemoveDuplicate(other, retained, null, CancellationToken.None)
                    )
                        break;
                    if (
                        MatchingBackupSize(backup, other, CancellationToken.None).HasValue
                        && RemoveDuplicate(backup, other, null, CancellationToken.None)
                    )
                        break;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The backup remains outside staging for a later Library cleanup.
            }
        }
    }

    /// <summary>
    /// Moves one candidate into a fresh recovery directory before comparison. New files
    /// at its old name cannot be swept up, and an interrupted scan leaves a recoverable copy.
    /// </summary>
    /// <param name="backup">The recovery copy being considered.</param>
    /// <param name="keeper">The copy that must match and remain in place.</param>
    /// <param name="approvedSize">The size confirmed in the UI, or null on publication.</param>
    /// <param name="token">Cancels inspection before the first deletion.</param>
    /// <returns>True if all verified entries were removed.</returns>
    private bool RemoveDuplicate(
        string backup,
        string keeper,
        long? approvedSize,
        CancellationToken token
    )
    {
        string parent = Path.GetDirectoryName(backup);
        string work = Path.Combine(_stateRoot, "removed", NewTransactionID());
        string name = Path.GetFileName(backup);
        if (parent == Path.Combine(_stateRoot, "retained"))
            name = name[.._managedFolderHashLength];
        string isolated = Path.Combine(work, name);
        try
        {
            EnsureNoLinks(parent);
            EnsureNoLinks(backup);
            EnsureNoLinks(Path.GetDirectoryName(keeper));
            Directory.CreateDirectory(work);
            Directory.Move(backup, isolated);
            try
            {
                List<(FileSystemInfo Copy, FileSystemInfo Keeper)> checkedEntries = new();
                long? bytes = MatchingBackupSize(isolated, keeper, token, checkedEntries);
                if (!bytes.HasValue || approvedSize.HasValue && approvedSize != bytes)
                    return false;

                if (!DeleteMatchingEntries(checkedEntries, token))
                    return false;
            }
            finally
            {
                if (Directory.Exists(isolated) && !Directory.Exists(backup))
                    Directory.Move(isolated, backup);
            }
            TryRemoveEmptyDirectory(parent);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            TryRemoveEmptyDirectory(work);
        }
    }

    /// <summary>
    /// Checks both trees for late changes, then deletes only verified pairs in child-first order.
    /// A failed or canceled pass rebuilds any missing siblings from their matching copies.
    /// </summary>
    /// <param name="entries">The matching files and directories, ending with the roots.</param>
    /// <param name="token">Cancels comparisons before or between file reads.</param>
    /// <returns>Whether the entire redundant tree was removed.</returns>
    private static bool DeleteMatchingEntries(
        List<(FileSystemInfo Copy, FileSystemInfo Keeper)> entries,
        CancellationToken token
    )
    {
        foreach ((FileSystemInfo copy, FileSystemInfo keeper) in entries)
        {
            token.ThrowIfCancellationRequested();
            if (!StillCurrent(copy) || !StillCurrent(keeper))
                return false;
        }

        byte[] buffer = new byte[65536];
        int removed = 0;
        try
        {
            foreach ((FileSystemInfo copy, FileSystemInfo keeper) in entries)
            {
                token.ThrowIfCancellationRequested();
                if (copy is FileInfo file && keeper is FileInfo other)
                {
                    if (!FilesMatch(file, other, buffer, token))
                        return false;
                }
                copy.Delete();
                removed++;
            }
            return true;
        }
        finally
        {
            if (removed < entries.Count)
            {
                while (removed > 0)
                {
                    (FileSystemInfo copy, FileSystemInfo keeper) = entries[--removed];
                    if (copy is DirectoryInfo)
                        Directory.CreateDirectory(copy.FullName);
                    else
                        File.Copy(keeper.FullName, copy.FullName);
                }
            }
        }
    }

    /// <summary>
    /// Compares the enumerated entry with fresh metadata before acting on a long-running scan.
    /// </summary>
    /// <param name="entry">A previously inspected file or directory.</param>
    /// <returns>Whether the entry is still present with the same type, size and write time.</returns>
    private static bool StillCurrent(FileSystemInfo entry)
    {
        DateTime written = entry.LastWriteTimeUtc;
        FileAttributes attributes = entry.Attributes;
        long size = entry is FileInfo file ? file.Length : 0;
        entry.Refresh();
        return entry.Exists
            && entry.Attributes == attributes
            && entry.LastWriteTimeUtc == written
            && (entry is not FileInfo current || current.Length == size);
    }

    /// <summary>
    /// Drops a spent transaction container without affecting any other recovery copies.
    /// </summary>
    /// <param name="path">The container that may now be empty.</param>
    private static void TryRemoveEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Another file or an open handle can keep the container in use.
        }
    }

    /// <summary>
    /// Compares every name and file, including metadata excluded from installation receipts.
    /// A release key identifies a candidate but does not prove that the files are identical.
    /// </summary>
    /// <param name="backup">The proposed redundant copy.</param>
    /// <param name="retained">The copy that will remain available.</param>
    /// <param name="token">Cancels comparisons while reading large files.</param>
    /// <param name="checkedEntries">Optional exact deletion list in child-first order.</param>
    /// <returns>The backup's size in bytes, or null if equality cannot be established.</returns>
    private static long? MatchingBackupSize(
        string backup,
        string retained,
        CancellationToken token,
        List<(FileSystemInfo Copy, FileSystemInfo Keeper)> checkedEntries = null
    )
    {
        try
        {
            return CompareFolders(
                new DirectoryInfo(backup),
                new DirectoryInfo(retained),
                new byte[65536],
                token,
                checkedEntries
            );
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A locked or unreadable file must keep both copies without blocking transaction recovery.
            return null;
        }
    }

    /// <summary>
    /// Walks matching directories without following links.
    /// </summary>
    /// <param name="left">The backup folder.</param>
    /// <param name="right">The corresponding retained folder.</param>
    /// <param name="buffer">Shared comparison buffer for all files in the tree.</param>
    /// <param name="token">Cancels comparisons while reading files.</param>
    /// <param name="checkedEntries">Collects only files and emptyable directories that match.</param>
    /// <returns>The number of matching bytes, or null if the folders differ.</returns>
    private static long? CompareFolders(
        DirectoryInfo left,
        DirectoryInfo right,
        byte[] buffer,
        CancellationToken token,
        List<(FileSystemInfo Copy, FileSystemInfo Keeper)> checkedEntries
    )
    {
        token.ThrowIfCancellationRequested();
        if (
            (left.Attributes & FileAttributes.ReadOnly) != 0
            || ((left.Attributes | right.Attributes) & FileAttributes.ReparsePoint) != 0
        )
            return null;

        FileSystemInfo[] entries = left.GetFileSystemInfos();
        FileSystemInfo[] originals = right.GetFileSystemInfos();
        if (entries.Length != originals.Length)
            return null;
        Dictionary<string, FileSystemInfo> byName = originals.ToDictionary(
            item => item.Name,
            StringComparer.Ordinal
        );
        long size = 0;
        foreach (FileSystemInfo item in entries)
        {
            token.ThrowIfCancellationRequested();
            if (
                (item.Attributes & FileAttributes.ReadOnly) != 0
                || !byName.TryGetValue(item.Name, out FileSystemInfo original)
                || ((item.Attributes | original.Attributes) & FileAttributes.ReparsePoint) != 0
            )
                return null;

            if (item is DirectoryInfo directory && original is DirectoryInfo source)
            {
                long? childSize = CompareFolders(directory, source, buffer, token, checkedEntries);
                if (!childSize.HasValue)
                    return null;
                size += childSize.Value;
            }
            else if (
                item is FileInfo file
                && original is FileInfo other
                && file.Length == other.Length
                && FilesMatch(file, other, buffer, token)
            )
            {
                size += file.Length;
                checkedEntries?.Add((file, other));
            }
            else
                return null;
        }
        checkedEntries?.Add((left, right));
        return size;
    }

    /// <summary>
    /// Compares the files directly in bounded reads so large assets can be canceled promptly.
    /// </summary>
    /// <param name="left">The backup file.</param>
    /// <param name="right">The corresponding retained file.</param>
    /// <param name="buffer">Scratch space with one half for each stream.</param>
    /// <param name="token">Cancels the comparison between reads.</param>
    /// <returns>True only if both files contain the same bytes through the end of each stream.</returns>
    private static bool FilesMatch(
        FileInfo left,
        FileInfo right,
        byte[] buffer,
        CancellationToken token
    )
    {
        using FileStream backup = left.Open(FileMode.Open, FileAccess.Read, FileShare.None);
        using FileStream retained = right.OpenRead();
        int blockSize = buffer.Length / 2;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int read = backup.Read(buffer, 0, blockSize);
            if (
                read != retained.Read(buffer, blockSize, blockSize)
                || !buffer.AsSpan(0, read).SequenceEqual(buffer.AsSpan(blockSize, read))
            )
                return false;
            if (read == 0)
                return true;
        }
    }
}
