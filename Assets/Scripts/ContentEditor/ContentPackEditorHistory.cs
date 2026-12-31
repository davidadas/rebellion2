using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Rebellion.Util.Logging;

/// <summary>
/// Records reversible document edits and groups continuous gestures into one history entry.
/// </summary>
internal sealed class ContentPackEditorHistory : IDisposable
{
    private readonly List<ContentPackEditorDocument> documents = new();
    private readonly Dictionary<
        ContentPackEditorDocument,
        ContentPackEditorDocumentState
    > savedDocuments = new();
    private readonly Dictionary<string, AssetState> _assets;
    private readonly Stack<Edit> undo = new Stack<Edit>();
    private readonly Stack<Edit> redo = new Stack<Edit>();
    private readonly Dictionary<ContentPackEditorDocument, Change> pending =
        new Dictionary<ContentPackEditorDocument, Change>();
    private readonly Dictionary<string, ContentEditorAssetChange> _pendingFiles;
    private bool restoring;
    private int depth;
    private string description;
    private ContentPackEditorProject project;
    private string snapshotDirectory;
    private bool disposed;

    public bool CanUndo => !disposed && undo.Count > 0 && depth == 0;
    public bool CanRedo => !disposed && redo.Count > 0 && depth == 0;
    internal int Revision { get; private set; }
    internal bool HasUnsavedAssets => _assets.Values.Any(asset => asset.Current != asset.Saved);
    public string UndoDescription => undo.Count == 0 ? string.Empty : undo.Peek().Description;
    public string RedoDescription => redo.Count == 0 ? string.Empty : redo.Peek().Description;

    /// <summary>
    /// Observes changes to the project's owned documents.
    /// </summary>
    /// <param name="documents">The documents that remain owned by this project.</param>
    /// <param name="filePathComparer">The path comparison used by the working project.</param>
    internal ContentPackEditorHistory(
        IEnumerable<ContentPackEditorDocument> documents,
        StringComparer filePathComparer
    )
    {
        _assets = new(filePathComparer);
        _pendingFiles = new(filePathComparer);
        foreach (ContentPackEditorDocument document in documents)
            Track(document);
    }

    /// <summary>
    /// Includes a newly authored document in subsequent reversible edits.
    /// </summary>
    /// <param name="document">The project-owned document.</param>
    /// <param name="saved">The save point of an already reapplied draft, when present.</param>
    internal void Track(
        ContentPackEditorDocument document,
        ContentPackEditorDocumentState saved = null
    )
    {
        VerifyActive();
        documents.Add(document);
        savedDocuments.Add(document, saved ?? document.CaptureState());
        document.StateChanged += Record;
    }

    /// <summary>
    /// Checks edited assets before their referencing documents can be saved.
    /// </summary>
    internal void VerifyAssets()
    {
        VerifyActive();
        foreach (AssetState asset in _assets.Values.Where(asset => asset.Current != asset.Saved))
            asset.File.VerifyRevision(asset.Current);
    }

    /// <summary>
    /// Records the latest successful save without discarding earlier undo entries.
    /// </summary>
    internal void AcceptSave()
    {
        VerifyActive();
        foreach (ContentPackEditorDocument document in documents)
            savedDocuments[document] = document.CaptureState();
        foreach (AssetState asset in _assets.Values)
            asset.Saved = asset.Current;
    }

    /// <summary>
    /// Restores the last successful save while retaining the workspace if any file cannot be restored.
    /// </summary>
    /// <param name="keepArtworkOnDisk">Whether to leave applied artwork at its disk revision.</param>
    internal void DiscardChanges(bool keepArtworkOnDisk)
    {
        VerifyActive();
        if (depth != 0)
            throw new InvalidOperationException(
                "Finish the current edit before discarding changes."
            );
        if (keepArtworkOnDisk)
            _assets.Clear();
        else
            RestoreSavedAssets();
        restoring = true;
        try
        {
            foreach (ContentPackEditorDocument document in documents)
                document.RestoreState(savedDocuments[document]);
        }
        finally
        {
            restoring = false;
        }
        undo.Clear();
        redo.Clear();
        pending.Clear();
        _pendingFiles.Clear();
        Revision++;
    }

    /// <summary>
    /// Adopts reloaded documents while retaining the save points of other open documents.
    /// </summary>
    /// <param name="selected">The document whose disk revision the author selected.</param>
    /// <param name="reloaded">The working documents after selecting the disk version.</param>
    /// <param name="savePoints">The saved states before reapplying drafts to new sources.</param>
    internal void ReloadDocuments(
        ContentPackEditorDocument selected,
        IReadOnlyList<ContentPackEditorDocument> reloaded,
        IReadOnlyDictionary<ContentPackEditorDocument, ContentPackEditorDocumentState> savePoints
    )
    {
        VerifyActive();
        if (depth != 0)
            throw new InvalidOperationException("Finish the current edit before reloading.");
        AssetState[] imports = _assets
            .Values.Where(asset => asset.Import?.Documents.Contains(selected.Address) == true)
            .ToArray();
        // Undo can remove a saved file along with its XML assignment. Put those
        // files back before switching documents, even if another edit cleared Redo.
        RestoreRevisions(
            imports.Where(asset => asset.Saved != null && asset.Current == null).ToArray()
        );
        foreach (AssetState asset in imports)
        {
            // A disk revision may already use a new import. Preserve its first
            // recording without accepting a later, independent replacement.
            if (asset.Saved == null && asset.Current != null)
                asset.Saved = asset.Import.Value.Revision;
            asset.Import = null;
        }
        foreach (
            ContentPackEditorDocument document in documents
                .Where(document => !reloaded.Contains(document))
                .ToArray()
        )
        {
            document.StateChanged -= Record;
            documents.Remove(document);
            savedDocuments.Remove(document);
        }
        foreach (ContentPackEditorDocument document in reloaded)
            if (!savedDocuments.ContainsKey(document))
                Track(document, savePoints?.GetValueOrDefault(document));

        RetainIndependentEdits(undo);
        RetainIndependentEdits(redo);
        Revision++;
    }

    /// <summary>
    /// Keeps reversible operations on live documents and files. A skipped group also
    /// invalidates history beyond it for every document and file in that group.
    /// </summary>
    /// <param name="stack">The undo or redo stack, starting at the current revision.</param>
    private void RetainIndependentEdits(Stack<Edit> stack)
    {
        HashSet<ContentPackEditorDocument> blockedDocuments = new();
        HashSet<string> blockedFiles = new(_assets.Comparer);
        List<Edit> retained = new();
        foreach (Edit edit in stack)
        {
            if (
                edit.Changes.All(change =>
                    savedDocuments.ContainsKey(change.Document)
                    && !blockedDocuments.Contains(change.Document)
                ) && edit.Files.All(file => !blockedFiles.Contains(file.Path))
            )
            {
                retained.Add(edit);
                continue;
            }
            foreach (Change change in edit.Changes)
                blockedDocuments.Add(change.Document);
            foreach (ContentEditorAssetChange file in edit.Files)
                blockedFiles.Add(file.Path);
        }
        stack.Clear();
        for (int index = retained.Count - 1; index >= 0; index--)
            stack.Push(retained[index]);
    }

    /// <summary>
    /// Preflights every unsaved asset and rolls back completed restores if a later write fails.
    /// </summary>
    private void RestoreSavedAssets()
    {
        AssetState[] changes = _assets
            .Values.Where(asset => asset.Current != asset.Saved)
            .ToArray();
        if (changes.Length > 0)
            foreach (ContentPackEditorDocument document in documents)
                document.VerifyUnchangedSources();
        RestoreRevisions(changes);
    }

    /// <summary>
    /// Verifies all selected file revisions before writing and rolls back a partial restore.
    /// </summary>
    /// <param name="changes">The assets to return to their saved revisions.</param>
    private static void RestoreRevisions(AssetState[] changes)
    {
        foreach (AssetState asset in changes)
        {
            asset.File.VerifyRevision(asset.Current);
            if (asset.Saved != null)
                using (FileStream saved = File.OpenRead(asset.Saved))
                    saved.CopyTo(Stream.Null);
        }
        string[] previous = changes.Select(asset => asset.Current).ToArray();
        int restored = 0;
        try
        {
            foreach (AssetState asset in changes)
            {
                asset.File.RestoreRevision(asset.Saved);
                asset.Current = asset.Saved;
                restored++;
            }
        }
        catch
        {
            for (int index = restored - 1; index >= 0; index--)
            {
                changes[index].File.VerifyRevision(changes[index].Current);
                changes[index].File.RestoreRevision(previous[index]);
                changes[index].Current = previous[index];
            }
            throw;
        }
    }

    /// <summary>
    /// Releases only the revisions owned by this history after its project is no longer editable.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;
        bool restored = false;
        try
        {
            RestoreSavedAssets();
            restored = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning(
                "Could not restore unsaved artwork. Undo files were retained at "
                    + snapshotDirectory
                    + ": "
                    + exception.Message
            );
        }
        disposed = true;
        foreach (ContentPackEditorDocument document in documents)
            document.StateChanged -= Record;
        documents.Clear();
        savedDocuments.Clear();
        _assets.Clear();
        undo.Clear();
        redo.Clear();
        pending.Clear();
        _pendingFiles.Clear();
        if (!restored || snapshotDirectory == null)
            return;
        try
        {
            ContentEditorPaths.VerifyWritePath(project, snapshotDirectory);
            if (Directory.Exists(snapshotDirectory))
                Directory.Delete(snapshotDirectory, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            GameLogger.Warning(
                "Could not remove temporary artwork undo files: " + exception.Message
            );
        }
    }

    /// <summary>
    /// Begins an edit group that completes when its returned scope is disposed.
    /// </summary>
    /// <param name="name">The user-facing edit description.</param>
    /// <returns>The owned edit scope.</returns>
    internal IDisposable BeginEdit(string name)
    {
        VerifyActive();
        if (depth++ == 0)
            description = name;
        return new EditScope(this);
    }

    /// <summary>
    /// Applies a complete edit or restores its prior file and document revisions.
    /// </summary>
    /// <param name="name">The user-facing edit description.</param>
    /// <param name="apply">The changes to apply together.</param>
    /// <param name="documentsRestored">Rebinds catalog records when document revisions were restored.</param>
    internal void ApplyEdit(string name, Action apply, Action documentsRestored)
    {
        if (depth != 0)
            throw new InvalidOperationException(
                "Finish the current edit before replacing artwork."
            );
        using (BeginEdit(name))
        {
            try
            {
                apply();
            }
            catch (Exception failure)
            {
                Edit edit = CapturePendingEdit();
                try
                {
                    RestoreEdit(edit, false);
                }
                catch (Exception restoreFailure)
                {
                    throw new IOException(
                        failure.Message
                            + " The partial edit could not be restored. "
                            + restoreFailure.Message,
                        new AggregateException(failure, restoreFailure)
                    );
                }

                pending.Clear();
                _pendingFiles.Clear();
                if (edit.Changes.Count > 0)
                    documentsRestored();
                throw;
            }
        }
    }

    /// <summary>
    /// Restores the preceding document states without recording a new edit.
    /// </summary>
    /// <returns>True when a completed edit was undone.</returns>
    internal bool Undo()
    {
        return Restore(undo, redo, false);
    }

    /// <summary>
    /// Reapplies the last undone document states without recording a new edit.
    /// </summary>
    /// <returns>True when an undone edit was reapplied.</returns>
    internal bool Redo()
    {
        return Restore(redo, undo, true);
    }

    /// <summary>
    /// Replaces one pack-owned file as part of the current reversible edit.
    /// </summary>
    /// <param name="project">The writable project owning the file.</param>
    /// <param name="path">The file being replaced or created.</param>
    /// <param name="bytes">The complete new file contents.</param>
    internal void WriteFile(ContentPackEditorProject project, string path, byte[] bytes) =>
        WriteFile(project, path, change => change.Write(bytes));

    /// <summary>
    /// Copies an imported media file into the same reversible history as generated artwork.
    /// </summary>
    /// <param name="project">The writable project owning the target.</param>
    /// <param name="path">The pack-owned destination.</param>
    /// <param name="source">The selected source file.</param>
    internal void CopyFile(ContentPackEditorProject project, string path, string source) =>
        WriteFile(project, path, change => change.CopyFrom(source));

    /// <summary>
    /// Compares the undo snapshot to the revision shown before replacing or removing a file.
    /// </summary>
    /// <param name="project">The project that owns the override.</param>
    /// <param name="path">The local recording path.</param>
    /// <param name="revision">The displayed content key, or null for an absent local file.</param>
    /// <param name="source">The selected file, or null to restore the underlying layer.</param>
    internal void UpdateRecording(
        ContentPackEditorProject project,
        string path,
        string revision,
        string source
    )
    {
        // Use the actual directory entry for case aliases so both edits share
        // one save point. Keep the original write location for linked paths.
        string resolved = ContentEditorPaths.Resolve(path);
        if (string.Equals(path, resolved, StringComparison.OrdinalIgnoreCase))
            path = resolved;
        WriteFile(
            project,
            path,
            change =>
            {
                if (Path.GetFileName(change.Before) != revision)
                    throw new ContentPackEditorFileConflict(null, path, null).CreateError();
                if (source == null)
                    change.Delete();
                else
                    change.CopyFrom(source);
            }
        );
    }

    /// <summary>
    /// Applies one complete file write while tracking its saved and currently applied revisions.
    /// </summary>
    /// <param name="project">The writable project owning the file.</param>
    /// <param name="path">The verified target path.</param>
    /// <param name="write">The complete byte or streamed file operation.</param>
    private void WriteFile(
        ContentPackEditorProject project,
        string path,
        Action<ContentEditorAssetChange> write
    )
    {
        VerifyActive();
        ContentEditorPaths.VerifyWritePath(project, path);
        if (_assets.TryGetValue(path, out AssetState observed))
        {
            observed.File.VerifyRevision(observed.Current);
            path = observed.File.Path;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (BeginEdit("Replace artwork"))
        {
            if (!_pendingFiles.TryGetValue(path, out ContentEditorAssetChange change))
            {
                this.project = project;
                snapshotDirectory ??= Path.Combine(
                    project.PackRootPath,
                    ContentEditorAssetChange.EditorDirectory,
                    "History",
                    Guid.NewGuid().ToString("N")
                );
                change = new ContentEditorAssetChange(project, path, snapshotDirectory);
                if (!_assets.ContainsKey(path))
                    _assets.Add(path, new AssetState(change));
                _pendingFiles.Add(path, change);
            }
            write(change);
            _assets[path].Current = change.After;
        }
    }

    /// <summary>
    /// Records a single field edit or folds it into the current continuous edit.
    /// </summary>
    /// <param name="document">The changed document.</param>
    /// <param name="previous">Its text before the change.</param>
    private void Record(ContentPackEditorDocument document, ContentPackEditorDocumentState previous)
    {
        if (restoring)
            return;
        if (depth > 0)
        {
            if (pending.TryGetValue(document, out Change change))
                change.After = document.CaptureState();
            else
                pending.Add(document, new Change(document, previous, document.CaptureState()));
            return;
        }
        RecordEdit(
            new Edit(
                document.DisplayName,
                new[] { new Change(document, previous, document.CaptureState()) }
            )
        );
    }

    /// <summary>
    /// Completes a grouped edit after its last enclosing scope is disposed.
    /// </summary>
    private void EndEdit()
    {
        if (disposed)
            return;
        if (--depth != 0)
            return;
        Edit edit = CapturePendingEdit();
        pending.Clear();
        _pendingFiles.Clear();
        if (edit.Changes.Count == 0 && edit.Files.Count == 0)
            return;
        RecordEdit(edit);
    }

    /// <summary>
    /// Records a completed edit and advances the revision of the working content.
    /// </summary>
    /// <param name="edit">The committed document and artwork changes.</param>
    private void RecordEdit(Edit edit)
    {
        TrackImports(edit);
        undo.Push(edit);
        redo.Clear();
        Revision++;
    }

    /// <summary>
    /// Keeps the document addresses and initial revision of a grouped import across
    /// saves and history changes. Independent file replacements keep that association.
    /// </summary>
    /// <param name="edit">The edit just applied, undone or redone.</param>
    private void TrackImports(Edit edit)
    {
        foreach (ContentEditorAssetChange file in edit.Files)
        {
            if (file.Before != null && file.After != null)
                continue;
            _assets[file.Path].Import =
                file.Before == null && edit.Changes.Count > 0
                    ? (file.After, edit.Changes.Select(change => change.Document.Address).ToArray())
                    : null;
        }
    }

    /// <summary>
    /// Captures the effective changes pending in the current edit.
    /// </summary>
    /// <returns>The document and file revisions changed by the edit.</returns>
    private Edit CapturePendingEdit() =>
        new(
            description,
            pending.Values.Where(change => !change.Before.Matches(change.After)).ToArray(),
            _pendingFiles.Values.Where(change => change.HasChanges).ToArray()
        );

    /// <summary>
    /// Moves one complete edit between the history stacks and restores its document text.
    /// </summary>
    /// <param name="source">The stack to consume.</param>
    /// <param name="destination">The stack receiving the consumed edit.</param>
    /// <param name="forward">Whether to apply the edit's resulting state.</param>
    /// <returns>True when the requested history operation had an edit to restore.</returns>
    private bool Restore(Stack<Edit> source, Stack<Edit> destination, bool forward)
    {
        VerifyActive();
        if (depth != 0)
            throw new InvalidOperationException(
                "Finish the current edit before using undo or redo."
            );
        if (source.Count == 0)
            return false;
        Edit edit = source.Peek();
        RestoreEdit(edit, forward);
        TrackImports(edit);
        source.Pop();
        destination.Push(edit);
        Revision++;
        return true;
    }

    /// <summary>
    /// Restores a complete edit without moving the history stacks.
    /// </summary>
    /// <param name="edit">The affected file and document revisions.</param>
    /// <param name="forward">Whether to restore the resulting state.</param>
    private void RestoreEdit(Edit edit, bool forward)
    {
        foreach (ContentEditorAssetChange file in edit.Files)
            file.Verify(forward);
        restoring = true;
        try
        {
            int restored = 0;
            try
            {
                foreach (ContentEditorAssetChange file in edit.Files)
                {
                    file.Restore(forward);
                    _assets[file.Path].Current = forward ? file.After : file.Before;
                    restored++;
                }
            }
            catch
            {
                for (int index = restored - 1; index >= 0; index--)
                {
                    edit.Files[index].Restore(!forward);
                    _assets[edit.Files[index].Path].Current = forward
                        ? edit.Files[index].Before
                        : edit.Files[index].After;
                }
                throw;
            }
            foreach (Change change in edit.Changes)
                change.Document.RestoreState(forward ? change.After : change.Before);
        }
        finally
        {
            restoring = false;
        }
    }

    /// <summary>
    /// Tracks a file's saved and currently applied revisions independently of undo stack position.
    /// </summary>
    private sealed class AssetState
    {
        internal ContentEditorAssetChange File { get; }
        internal string Saved { get; set; }
        internal string Current { get; set; }
        internal (string Revision, string[] Documents)? Import { get; set; }

        /// <summary>
        /// Captures the on-disk state before this project first changes a file.
        /// </summary>
        /// <param name="file">The first reversible write for the owned path.</param>
        internal AssetState(ContentEditorAssetChange file)
        {
            File = file;
            Saved = Current = file.Before;
        }
    }

    /// <summary>
    /// Rejects new edits through a project whose undo resources have been released.
    /// </summary>
    private void VerifyActive()
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(ContentPackEditorHistory));
    }

    /// <summary>
    /// Holds the before and after states of one affected document.
    /// </summary>
    private sealed class Change
    {
        internal ContentPackEditorDocument Document { get; }
        internal ContentPackEditorDocumentState Before { get; }
        internal ContentPackEditorDocumentState After { get; set; }

        /// <summary>
        /// Captures a reversible document change.
        /// </summary>
        /// <param name="document">The affected document.</param>
        /// <param name="before">The preceding text.</param>
        /// <param name="after">The resulting text.</param>
        internal Change(
            ContentPackEditorDocument document,
            ContentPackEditorDocumentState before,
            ContentPackEditorDocumentState after
        )
        {
            Document = document;
            Before = before;
            After = after;
        }
    }

    /// <summary>
    /// Holds the documents changed by one user operation.
    /// </summary>
    private sealed class Edit
    {
        internal string Description { get; }
        internal IReadOnlyList<Change> Changes { get; }
        internal IReadOnlyList<ContentEditorAssetChange> Files { get; }

        /// <summary>
        /// Captures one completed operation.
        /// </summary>
        /// <param name="description">The operation caption.</param>
        /// <param name="changes">The affected document states.</param>
        /// <param name="files">The file revisions changed with the documents.</param>
        internal Edit(
            string description,
            IReadOnlyList<Change> changes,
            IReadOnlyList<ContentEditorAssetChange> files = null
        )
        {
            Description = description;
            Changes = changes;
            Files = files ?? Array.Empty<ContentEditorAssetChange>();
        }
    }

    /// <summary>
    /// Completes one edit scope at most once.
    /// </summary>
    private sealed class EditScope : IDisposable
    {
        private ContentPackEditorHistory history;

        /// <summary>
        /// Associates a scope with the history that owns its edit.
        /// </summary>
        /// <param name="history">The owning edit history.</param>
        internal EditScope(ContentPackEditorHistory history)
        {
            this.history = history;
        }

        /// <summary>
        /// Completes the owned scope and detaches it from the history.
        /// </summary>
        public void Dispose()
        {
            ContentPackEditorHistory owner = history;
            history = null;
            owner?.EndEdit();
        }
    }
}
