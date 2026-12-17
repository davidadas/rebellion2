using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        internal readonly Dictionary<string, (long Size, DateTime Written)> Archives = new(
            StringComparer.Ordinal
        );
        internal readonly Dictionary<string, (string Retained, long Size)> Backups = new(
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
        using FileStream lease = AcquireLease();
        return ScanStorage(null, cancellationToken);
    }

    /// <summary>
    /// Rechecks the confirmed selection under the installation lock. New files and changed
    /// archives are excluded, and each backup must still match a retained release.
    /// </summary>
    /// <param name="approved">The selection shown in the confirmation dialog.</param>
    /// <param name="cancellationToken">Cancels work between entries.</param>
    /// <returns>The files actually removed.</returns>
    public StorageCleanup CleanStorage(
        StorageCleanup approved,
        CancellationToken cancellationToken = default
    )
    {
        if (approved == null)
            throw new ArgumentNullException(nameof(approved));
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream lease = AcquireLease();
        return ScanStorage(approved, cancellationToken);
    }

    /// <summary>
    /// Visits only manager-owned paths, removing matching entries only on a confirmed pass.
    /// </summary>
    /// <param name="approved">The confirmed selection, or null to preview.</param>
    /// <param name="token">Cancels inspection or removal between entries.</param>
    /// <returns>Eligible entries found during this pass.</returns>
    private StorageCleanup ScanStorage(StorageCleanup approved, CancellationToken token)
    {
        StorageCleanup result = new();
        string archives = Path.Combine(_stateRoot, "archives");
        string removed = Path.Combine(_stateRoot, "removed");
        string retained = Path.Combine(_stateRoot, "retained");
        EnsureNoLinks(archives);
        EnsureNoLinks(removed);
        EnsureNoLinks(retained);
        if (Directory.Exists(archives))
        {
            foreach (FileInfo archive in new DirectoryInfo(archives).EnumerateFiles("*.zip"))
            {
                token.ThrowIfCancellationRequested();
                if (
                    !Regex.IsMatch(archive.Name, @"\A[A-F0-9]{64}\.zip\z")
                    || (archive.Attributes & FileAttributes.ReparsePoint) != 0
                )
                    continue;

                (long Size, DateTime Written) stamp = (archive.Length, archive.LastWriteTimeUtc);
                if (approved != null)
                {
                    if (
                        !approved.Archives.TryGetValue(
                            archive.FullName,
                            out (long Size, DateTime Written) previous
                        )
                        || previous != stamp
                    )
                        continue;
                    archive.Delete();
                }
                result.Archives.Add(archive.FullName, stamp);
            }
        }

        if (!Directory.Exists(removed) || !Directory.Exists(retained))
            return result;

        // Managed installation folders use the first 24 characters of the retained release key.
        ILookup<string, string> releases = Directory
            .EnumerateDirectories(retained)
            .Where(path => Regex.IsMatch(Path.GetFileName(path), @"\A[A-F0-9]{64}\z"))
            .ToLookup(
                path => Path.GetFileName(path)[.._managedFolderHashLength],
                StringComparer.Ordinal
            );
        foreach (DirectoryInfo transaction in new DirectoryInfo(removed).EnumerateDirectories())
        {
            token.ThrowIfCancellationRequested();
            if (
                !Regex.IsMatch(transaction.Name, @"\A[A-Za-z0-9_-]{22}\z")
                || (transaction.Attributes & FileAttributes.ReparsePoint) != 0
            )
                continue;

            bool cleaned = false;
            foreach (string backup in Directory.EnumerateDirectories(transaction.FullName))
            {
                token.ThrowIfCancellationRequested();
                if (approved?.Backups.ContainsKey(backup) == false)
                    continue;

                foreach (string release in releases[Path.GetFileName(backup)])
                {
                    long? bytes = MatchingBackupSize(backup, release, token);
                    if (!bytes.HasValue)
                        continue;
                    (string Retained, long Size) match = (release, bytes.Value);
                    if (approved != null)
                    {
                        if (approved.Backups[backup] != match)
                            continue;
                        token.ThrowIfCancellationRequested();
                        Directory.Delete(backup, true);
                        cleaned = true;
                    }
                    result.Backups.Add(backup, match);
                    break;
                }
            }
            if (cleaned && !transaction.EnumerateFileSystemInfos().Any())
                transaction.Delete();
        }
        return result;
    }

    /// <summary>
    /// Compares every name and file, including metadata excluded from installation receipts.
    /// A release key identifies a candidate but does not prove that the files are identical.
    /// </summary>
    /// <param name="backup">The proposed redundant copy.</param>
    /// <param name="retained">The copy that will remain available.</param>
    /// <param name="token">Cancels comparisons while reading large files.</param>
    /// <returns>The backup's size in bytes, or null if equality cannot be established.</returns>
    private static long? MatchingBackupSize(string backup, string retained, CancellationToken token)
    {
        try
        {
            return CompareFolders(
                new DirectoryInfo(backup),
                new DirectoryInfo(retained),
                new byte[65536],
                token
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
    /// <returns>The number of matching bytes, or null if the folders differ.</returns>
    private static long? CompareFolders(
        DirectoryInfo left,
        DirectoryInfo right,
        byte[] buffer,
        CancellationToken token
    )
    {
        token.ThrowIfCancellationRequested();
        if (((left.Attributes | right.Attributes) & FileAttributes.ReparsePoint) != 0)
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
                !byName.TryGetValue(item.Name, out FileSystemInfo original)
                || ((item.Attributes | original.Attributes) & FileAttributes.ReparsePoint) != 0
            )
                return null;

            if (item is DirectoryInfo directory && original is DirectoryInfo source)
            {
                long? childSize = CompareFolders(directory, source, buffer, token);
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
                size += file.Length;
            else
                return null;
        }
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
        using FileStream backup = left.OpenRead();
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
