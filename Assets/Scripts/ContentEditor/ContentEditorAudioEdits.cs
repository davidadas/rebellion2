using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Edits an audio assignment and its files together. Shared recordings keep their
/// existing address so a file-only project can replace and restore them without authoring XML.
/// </summary>
internal static class ContentEditorAudioEdits
{
    /// <summary>
    /// Limits a file replacement to the format used by the current recording.
    /// </summary>
    /// <param name="clip">The row being edited.</param>
    /// <param name="append">Whether to add an independent list entry.</param>
    /// <returns>The file extensions accepted by the picker and the import.</returns>
    internal static string[] Extensions(ContentEditorAudioClip clip, bool append)
    {
        string extension = Path.GetExtension(clip.FilePath ?? clip.Address);
        return !append && clip.IsNamedFile && ContentFileResolver.IsAudioExtension(extension)
            ? new[] { extension }
            : clip.Field.MediaExtensions;
    }

    /// <summary>
    /// Replaces one recording or adds a new variant as a single undoable operation.
    /// </summary>
    /// <param name="project">The writable project.</param>
    /// <param name="clip">The assigned recording or empty slot.</param>
    /// <param name="source">The selected local audio file.</param>
    /// <param name="append">Whether to append a new variant.</param>
    internal static void Import(
        ContentPackEditorProject project,
        ContentEditorAudioClip clip,
        string source,
        bool append
    )
    {
        ContentPackEditorField field = clip.Field;
        project.RequireOwnedRecord(field.Record);
        string extension = Path.GetExtension(source);
        if (
            field.MediaType != ContentPackEditorMediaType.Audio
            || !field.MediaExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            || !Extensions(clip, append).Contains(extension, StringComparer.OrdinalIgnoreCase)
        )
            throw new ArgumentException("Choose a supported recording in the required format.");
        if (append && field.IsFixedCue)
            throw new ArgumentException(
                "Client-only mods can only replace existing combat recordings."
            );
        if (append && (!field.IsList || field.IsMediaDirectory))
            throw new ArgumentException("Choose a list to add a clip.");
        project.ApplyEdit(
            append ? "Add audio clip" : "Replace audio clip",
            () =>
            {
                if (!append && clip.IsNamedFile)
                {
                    string target =
                        ContentEditorAudioFiles.RecordingPath(
                            project,
                            clip.Address,
                            Path.GetExtension(clip.FilePath) ?? extension.ToLowerInvariant()
                        ) ?? throw new ArgumentException("Choose a recording inside the project.");
                    ContentEditorPaths.VerifyWritePath(project, target);
                    if (
                        project
                            .CreateResolver()
                            .ResolveFileAfterChange(
                                clip.Address,
                                target,
                                true,
                                field.MediaExtensions
                            ) != target
                    )
                        throw new IOException(
                            "Another recording now takes priority. Reopen the project to refresh the list."
                        );
                    if (!string.Equals(Path.GetFullPath(source), target, StringComparison.Ordinal))
                        project.UpdateRecording(target, clip.LocalRevision, source);
                    return;
                }
                string value = ContentPackEditorStorage.ImportAsset(project, source, field);
                if (field.IsList)
                    project.SetAudioClip(field, append ? field.Values.Count : clip.Index, value);
                else
                    project.SetField(field, value);
            }
        );
    }

    /// <summary>
    /// Restores just this reference, or removes the project's copy of a layered recording.
    /// </summary>
    /// <param name="project">The project that owns the override.</param>
    /// <param name="clip">The selected recording.</param>
    internal static void Restore(ContentPackEditorProject project, ContentEditorAudioClip clip)
    {
        ContentPackEditorField field = clip.Field;
        project.RequireOwnedRecord(field.Record);
        if (clip.InheritedValue != null)
        {
            if (field.IsList)
                project.SetAudioClip(field, clip.Index, clip.InheritedValue);
            else
                project.ResetFieldToInherited(field);
            return;
        }

        if (
            !clip.OverridesFile
            || !field.MediaExtensions.Contains(
                Path.GetExtension(clip.FilePath),
                StringComparer.OrdinalIgnoreCase
            )
        )
            throw new ArgumentException("There is no inherited recording to restore.");
        ContentEditorPaths.VerifyWritePath(project, clip.FilePath);
        ContentFileResolver resolver = project.CreateResolver();
        IReadOnlyList<string> layers = resolver.ResolveFileLayers(
            clip.Address,
            field.MediaExtensions
        );
        if (layers.Count < 2 || layers[^1] != clip.FilePath)
            throw new IOException(
                "The recording changed on disk. Reopen the project to refresh the list."
            );
        var (owners, dependent) = ContentEditorAudioFiles
            .Current(project)
            .RestoreImpact(resolver, field, clip.Address, clip.FilePath);
        if (dependent != null)
            throw new IOException($"Cannot restore this recording. {dependent} needs this file.");
        if (!owners.SequenceEqual(clip.Owners))
            throw new IOException(
                "The recording's assignments changed. Refresh the list before restoring it."
            );
        project.ApplyEdit(
            "Restore audio clip",
            () => project.UpdateRecording(clip.FilePath, clip.LocalRevision, null)
        );
    }
}
