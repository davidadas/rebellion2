using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Rebellion.Game;
using Rebellion.Game.Factions;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay.GameEvents;
using Rebellion.Util.Logging;
using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Owns the editable documents and validation state for one authored content pack.
/// </summary>
public sealed class ContentPackEditorProject : IDisposable
{
    private const string _packDefinitionAddress = "Pack/pack.xml";

    private List<ContentPackEditorDocument> documents;
    private ContentPackEditorHistory history;
    private ContentPackEditorSaveRecovery saveRecovery;
    private IReadOnlyList<ContentPackEditorCatalog> catalogs;

    internal IReadOnlyList<string> PackRoots { get; private set; }
    internal ContentModBindings Dependencies { get; private set; }
    public string ContentRootPath { get; }

    public string PackRootPath { get; }

    public string ProjectRootPath { get; }
    internal StringComparer FilePathComparer { get; }

    public ContentModDefinition Mod { get; private set; }

    public string DisplayName => Mod?.DisplayName ?? Definition.DisplayName;

    public string ID => Mod?.ID ?? Definition.ID;

    public string Version => Mod?.Version ?? Definition.Version;

    internal string BasePackID => Mod == null ? Definition.BasePackID : Mod.BasePackID;

    public bool IsInstalled => IsInstalledPath(ContentRootPath, PackRootPath);

    public ContentPackDefinition Definition { get; private set; }

    internal IReadOnlyList<ContentPackEditorDocument> AllDocuments => documents;
    internal ContentPackEditorDocument ModManifest { get; private set; }
    internal string ArtworkConversionReport { get; set; }

    public IReadOnlyList<ContentPackEditorDocument> Documents =>
        documents.Where(document => !document.IsRemoved && !document.IsModManifest).ToArray();

    internal IEnumerable<string> RemovedDocumentPaths =>
        documents.Where(document => document.IsRemoved).Select(document => document.TargetPath);

    public bool IsDirty =>
        saveRecovery?.HasPendingRestores == true
        || history.HasUnsavedAssets
        || documents.Any(document => document.IsDirty);
    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;
    internal int EditRevision => history.Revision;
    public string UndoDescription => history.UndoDescription;
    public string RedoDescription => history.RedoDescription;

    /// <summary>
    /// Restores unsaved asset edits before releasing this project's temporary undo revisions.
    /// </summary>
    public void Dispose()
    {
        try
        {
            RestoreDocumentSave();
        }
        catch (IOException exception)
        {
            GameLogger.Warning(exception.ToString());
        }
        finally
        {
            history.Dispose();
        }
    }

    /// <summary>
    /// Restores settings and artwork to their last successful save.
    /// </summary>
    public void DiscardChanges() => DiscardChanges(false);

    /// <summary>
    /// Discards editor settings after the user chooses how to handle applied artwork.
    /// </summary>
    /// <param name="keepArtworkOnDisk">Whether to keep current artwork files on disk.</param>
    internal void DiscardChanges(bool keepArtworkOnDisk)
    {
        RestoreDocumentSave();
        history.DiscardChanges(keepArtworkOnDisk);
        catalogs = null;
        RefreshDefinition();
    }

    /// <summary>
    /// Loads the file from disk and retains pending edits to other documents.
    /// </summary>
    /// <param name="document">The project-owned document to replace.</param>
    /// <param name="diskDocuments">The loaded document and its refreshed registrations.</param>
    /// <param name="pack">The definition and content layers used to refresh document registrations.</param>
    internal void ReloadDocument(
        ContentPackEditorDocument document,
        IReadOnlyList<ContentPackEditorDocument> diskDocuments,
        (ContentPackDefinition Definition, ContentFileResolver Resolver)? pack = null
    )
    {
        if (!documents.Contains(document))
            throw new ArgumentException(
                "The file is no longer open in this project.",
                nameof(document)
            );
        Dictionary<ContentPackEditorDocument, ContentPackEditorDocumentState> savePoints = null;
        List<ContentPackEditorDocument> updated;
        if (pack == null)
        {
            ContentPackEditorDocument disk = diskDocuments.Single(item =>
                item.Address == document.Address
            );
            updated = documents.ConvertAll(item => item == document ? disk : item);
        }
        else
        {
            var merged = diskDocuments.ToDictionary(item => item.Address, StringComparer.Ordinal);
            if (ModManifest != null && !document.IsModManifest)
                merged.Add(ModManifest.Address, ModManifest);
            foreach (ContentPackEditorDocument pending in documents)
            {
                if (pending == document || !pending.IsDirty)
                    continue;
                if (!merged.TryGetValue(pending.Address, out ContentPackEditorDocument fresh))
                    merged[pending.Address] = pending;
                else if (fresh != pending)
                    (savePoints ??= new())[fresh] = fresh.ReapplyDraft(pending);
            }
            updated = merged.Values.ToList();
        }
        history.ReloadDocuments(document, updated, savePoints);
        documents = updated;
        if (document.IsModManifest)
        {
            ModManifest = updated.Single(item => item.IsModManifest);
            Mod = ModManifest.ReadModDefinition();
        }
        if (pack is { } refreshed)
        {
            Definition = refreshed.Definition;
            PackRoots = refreshed.Resolver.PackRootPaths;
            Dependencies = new ContentModBindings(refreshed.Resolver.Mods, Mod?.ID);
        }
        catalogs = null;
    }

    /// <summary>
    /// Refuses to save referencing documents over externally changed artwork.
    /// </summary>
    internal void VerifyAssets() => history.VerifyAssets();

    /// <summary>
    /// Prepares durable recovery before the first document of a save is written.
    /// </summary>
    /// <param name="changedDocuments">The documents participating in this save.</param>
    /// <returns>The owned recovery transaction, or null when no documents changed.</returns>
    internal ContentPackEditorSaveRecovery BeginDocumentSave(
        IReadOnlyList<ContentPackEditorDocument> changedDocuments
    )
    {
        RestoreDocumentSave();
        return saveRecovery =
            changedDocuments.Count == 0
                ? null
                : new ContentPackEditorSaveRecovery(this, changedDocuments);
    }

    /// <summary>
    /// Resolves a failed save before Save, Discard, or close can release its preceding revisions.
    /// </summary>
    internal void RestoreDocumentSave()
    {
        saveRecovery?.Restore();
        saveRecovery = null;
    }

    /// <summary>
    /// Releases recovery after every saved document and the project save point are accepted.
    /// </summary>
    internal void CompleteDocumentSave()
    {
        saveRecovery?.Commit();
        saveRecovery = null;
    }

    /// <summary>
    /// Groups a continuous gesture or multi-field operation into one undoable edit.
    /// </summary>
    /// <param name="description">The operation shown in the edit menu.</param>
    /// <returns>The scope to dispose when the operation ends.</returns>
    public IDisposable BeginEdit(string description)
    {
        return history.BeginEdit(description);
    }

    /// <summary>
    /// Applies a complete group of edits, restoring the original values if a change fails.
    /// </summary>
    /// <param name="description">The operation shown in the edit menu.</param>
    /// <param name="apply">The changes to apply together.</param>
    internal void ApplyEdit(string description, Action apply)
    {
        history.ApplyEdit(
            description,
            apply,
            () =>
            {
                catalogs = null;
                RefreshDefinition();
            }
        );
    }

    /// <summary>
    /// Writes pack-owned artwork while retaining file revisions for undo and redo.
    /// </summary>
    /// <param name="path">The destination inside this project.</param>
    /// <param name="bytes">The complete replacement contents.</param>
    internal void WriteAsset(string path, byte[] bytes) => history.WriteFile(this, path, bytes);

    /// <summary>
    /// Copies imported media without buffering its full contents while preserving undo revisions.
    /// </summary>
    /// <param name="path">The destination inside this project.</param>
    /// <param name="source">The selected source file.</param>
    internal void CopyAsset(string path, string source) => history.CopyFile(this, path, source);

    /// <summary>
    /// Applies a recording override only to the local revision the author inspected.
    /// </summary>
    /// <param name="path">The file in the writable content layer.</param>
    /// <param name="revision">The displayed content key, or null if the file was absent.</param>
    /// <param name="source">The selected recording, or null to reveal the inherited file.</param>
    internal void UpdateRecording(string path, string revision, string source) =>
        history.UpdateRecording(this, path, revision, source);

    /// <summary>
    /// Restores the preceding edit and rebuilds catalog wrappers from the restored documents.
    /// </summary>
    /// <returns>True when an edit was undone.</returns>
    public bool Undo()
    {
        if (!history.Undo())
            return false;
        catalogs = null;
        RefreshDefinition();
        return true;
    }

    /// <summary>
    /// Reapplies an undone edit and rebuilds catalog wrappers from the restored documents.
    /// </summary>
    /// <returns>True when an edit was reapplied.</returns>
    public bool Redo()
    {
        if (!history.Redo())
            return false;
        catalogs = null;
        RefreshDefinition();
        return true;
    }

    /// <summary>
    /// Moves an owned map definition, preserving a sector's relative planet positions.
    /// </summary>
    /// <param name="record">The project-owned map record.</param>
    /// <param name="x">The horizontal source coordinate.</param>
    /// <param name="y">The vertical source coordinate.</param>
    public void Move(ContentPackEditorRecord record, int x, int y)
    {
        if (record == null)
            throw new ArgumentNullException(nameof(record));
        RequireOwnedRecord(record);
        record.Catalog.Move(record, x, y);
    }

    /// <summary>
    /// Validates independent map moves before applying the complete group as one reversible operation.
    /// </summary>
    /// <param name="placements">The independent owned records and their proposed authored coordinates.</param>
    public void Move(IReadOnlyList<(ContentPackEditorRecord Record, int X, int Y)> placements)
    {
        if (placements == null)
            throw new ArgumentNullException(nameof(placements));
        foreach (var placement in placements)
        {
            RequireOwnedRecord(placement.Record);
            placement.Record.Catalog.GetMoveCoordinates(placement.Record, placement.X, placement.Y);
        }
        var roots = placements.Select(placement => placement.Record.Element).ToHashSet();
        if (
            roots.Count != placements.Count
            || roots.Any(element => element.Ancestors().Any(roots.Contains))
        )
            throw new ArgumentException(
                "Choose each map item once, without its containing sector.",
                nameof(placements)
            );
        using (BeginEdit("Move map items"))
            foreach (var placement in placements)
                Move(placement.Record, placement.X, placement.Y);
    }

    /// <summary>
    /// Applies the release version to the project's own manifest as one undoable edit.
    /// </summary>
    /// <param name="version">The proposed release version.</param>
    internal void SetReleaseVersion(string version)
    {
        if (version == Version)
            return;
        ContentEditorPublishingSettings.ValidateVersion(version);
        var manifest =
            ModManifest ?? documents.Single(document => document.Address == _packDefinitionAddress);
        var field = GetCatalogs()
            .Single(catalog => catalog.Document == manifest)
            .DocumentRecord.GetFields()
            .Single(item => item.MemberName == "Version");
        SetField(field, version);
    }

    /// <summary>
    /// Applies a field edit together with any manifest link needed for a local rules override.
    /// </summary>
    /// <param name="field">The project-owned field.</param>
    /// <param name="value">The proposed value.</param>
    public void SetField(ContentPackEditorField field, string value)
    {
        RequireOwnedRecord(field.Record);
        if (field.Document.IsModManifest)
            value = value?.Trim();
        ValidateFieldValues(field, new[] { value });
        if (field.Record.Kind == "Building" && field.MemberName == nameof(Building.BuildingType))
        {
            SetBuildingType(field, value);
            return;
        }
        using (BeginEdit(field.Name))
        {
            if (
                field.Record.Kind == "Faction"
                && field.MemberName == "InstanceID"
                && field.Value != value
            )
                RenameInitialFaction(field, value);
            if (field.IsFactionColor && field.Value != value)
                SetFactionColor(field, value);
            else
                field.SetValue(value);
            if (field.IsExitArtwork && !string.IsNullOrWhiteSpace(value))
                RemoveAlternateExitArtwork(field);
            RemoveInapplicableTraitModifierScope(field, value);
            if (field.Document.IsModManifest)
                Mod = ModManifest.ReadModDefinition();
            LinkRulesOverride(field.Document);
            if (
                (field.Document.Address == _packDefinitionAddress && field.MemberName == "Version")
                || field
                    .Container?.AncestorsAndSelf()
                    .Any(element =>
                        element.Name == nameof(WindowBackgroundArtwork)
                        || element.Name == nameof(ButtonArtworkOverride)
                        || element.Name == nameof(MainMenuLayout)
                        || field.Record.Kind == nameof(ContentPack)
                            && element.Name == nameof(InterfaceLayer)
                    ) == true
            )
                RefreshDefinition();
        }
    }

    /// <summary>
    /// Keeps the pressed image when switching between static and animated exit artwork.
    /// </summary>
    /// <param name="field">The newly assigned exit artwork.</param>
    private static void RemoveAlternateExitArtwork(ContentPackEditorField field)
    {
        string alternate = field.IsExitAnimation
            ? nameof(MainMenuControlLayout.ImagePath)
            : nameof(MainMenuControlLayout.AnimationImagePath);
        XElement previous = field.Container.Element(alternate);
        if (previous == null)
            return;

        previous.Remove();
        field.Record.Catalog.Commit();
    }

    /// <summary>
    /// Removes a travel-only scope when a modifier is changed to another officer stat.
    /// </summary>
    /// <param name="field">The edited modifier field.</param>
    /// <param name="value">The committed serialized value.</param>
    private static void RemoveInapplicableTraitModifierScope(
        ContentPackEditorField field,
        string value
    )
    {
        if (
            field.Record.Kind != "Trait"
            || field.XmlElement.Name.LocalName != "Modifier"
            || field.MemberName != nameof(OfficerTraitModifier.Stat)
            || value == nameof(OfficerTraitStat.PersonnelTravelTime)
        )
            return;

        XAttribute scope = field.XmlElement.Attribute(nameof(OfficerTraitModifier.Scope));
        if (scope == null)
            return;

        scope.Remove();
        field.Record.Catalog.Commit();
    }

    /// <summary>
    /// Shares one selected status image across every officer as one reversible document edit.
    /// </summary>
    /// <param name="source">The officer status image selected by the author.</param>
    /// <returns>The number of officer definitions receiving this image.</returns>
    public int ApplyOfficerStatusArtwork(ContentPackEditorField source)
    {
        RequireOwnedRecord(source.Record);
        string artwork = ContentEditorUnitArtworkLayout.GetOfficerStatusArtworkName(source);
        if (artwork == null)
            throw new ArgumentException("Choose an officer status image.", nameof(source));
        if (string.IsNullOrWhiteSpace(source.Value))
            throw new ArgumentException("Choose an image first.", nameof(source));

        string address = source.GetMediaAddress(source.Value);
        ContentPackEditorField[] targets = GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "Officer")
            .Select(record => record.GetField(source.MemberName))
            .ToArray();
        ContentFileResolver resolver = ContentPackLoader.CreateFolderResolver(
            ContentRootPath,
            PackRootPath,
            Definition
        );
        foreach (ContentPackEditorField target in targets)
            ValidateFieldValues(target, new[] { address }, resolver, null, null);
        using (BeginEdit($"Apply {artwork} artwork to all officers"))
            foreach (ContentPackEditorField target in targets)
            {
                target.SetValue(address);
                LinkRulesOverride(target.Document);
            }
        return targets.Length;
    }

    /// <summary>
    /// Applies a scheme field edit while preserving existing link choices.
    /// </summary>
    /// <param name="field">The validated color or link field.</param>
    /// <param name="value">The proposed value.</param>
    private static void SetFactionColor(ContentPackEditorField field, string value)
    {
        ContentPackEditorRecord record = field.Record;
        FactionTheme before = ContentEditorPresentation.GetFactionTheme(record);
        string previousValue = field.Value;
        field.SetValue(value);
        FactionTheme after = ContentEditorPresentation.GetFactionTheme(record);
        var colors = ContentEditorContentSections
            .FactionColorFields(record)
            .ToDictionary(member => member.MemberName, StringComparer.Ordinal);
        foreach (ContentPackEditorField color in colors.Values)
        {
            string linkName = ContentEditorContentSections.FactionColorLinkMember(color.MemberName);
            if (linkName == null)
                continue;
            ContentPackEditorField link = colors[linkName];
            if (
                field.MemberName == nameof(FactionColorScheme.PrimaryColorHex)
                && link.Value.Length == 0
            )
            {
                bool wasLinked = ContentEditorContentSections.FactionColorFollowsPrimary(
                    before,
                    color.MemberName,
                    null
                );
                if (
                    wasLinked
                    != ContentEditorContentSections.FactionColorFollowsPrimary(
                        after,
                        color.MemberName,
                        null
                    )
                )
                    link.SetValue(XmlConvert.ToString(wasLinked));
            }
            else if (
                field.MemberName == linkName
                && bool.TryParse(value, out bool followsPrimary)
                && !followsPrimary
                && ContentEditorContentSections.FactionColorFollowsPrimary(
                    before,
                    color.MemberName,
                    previousValue
                )
            )
            {
                Color primary = before.GetPrimaryColor();
                color.SetValue(
                    primary.a == 1f
                        ? ColorUtility.ToHtmlStringRGB(primary)
                        : ColorUtility.ToHtmlStringRGBA(primary)
                );
            }
            else if (
                field.MemberName == color.MemberName
                && ContentEditorContentSections.FactionColorFollowsPrimary(
                    after,
                    color.MemberName,
                    link.Value
                )
            )
                link.SetValue("false");
        }
    }

    /// <summary>
    /// Removes one local setting override as a reversible edit.
    /// </summary>
    /// <param name="field">The owned setting being returned to inheritance.</param>
    /// <exception cref="InvalidOperationException">The setting cannot be reset on its own.</exception>
    public void ResetFieldToInherited(ContentPackEditorField field)
    {
        ResetFieldsToInherited(new[] { field }, "Reset to inherited");
    }

    /// <summary>
    /// Restores inherited settings and standalone color defaults in one reversible edit.
    /// </summary>
    /// <param name="fields">The project-owned settings displayed by the section.</param>
    /// <exception cref="InvalidOperationException">A setting cannot inherit or a placement with
    /// no inherited layout is only partially selected.</exception>
    public void ResetFieldsToInherited(IReadOnlyList<ContentPackEditorField> fields)
    {
        ResetFieldsToInherited(fields, "Reset section to defaults");
    }

    /// <summary>
    /// Validates and removes a group of local setting overrides before rebuilding project wrappers.
    /// </summary>
    /// <param name="fields">The project-owned settings to restore to their defaults.</param>
    /// <param name="description">The operation shown in edit history.</param>
    private void ResetFieldsToInherited(
        IReadOnlyList<ContentPackEditorField> fields,
        string description
    )
    {
        if (fields == null)
            throw new ArgumentNullException(nameof(fields));
        ContentPackEditorField[] distinct = fields.Distinct().ToArray();
        foreach (ContentPackEditorField field in distinct)
        {
            if (field == null)
                throw new ArgumentException("Choose current settings.", nameof(fields));
            RequireOwnedRecord(field.Record);
            if (!field.CanInherit && !field.IsFactionColor)
                throw new InvalidOperationException("This setting cannot inherit independently.");
        }
        ContentPackEditorField[] overridden = distinct
            .Where(field => field.CanResetToDefault)
            .ToArray();
        if (overridden.Length == 0)
            return;
        // A prefab supplies a whole point or rectangle. Dropping an individual
        // coordinate from a new layout would deserialize it as zero.
        foreach (
            var layout in overridden
                .Where(field =>
                    field.ContainerType == typeof(SourceRectLayout)
                    || field.ContainerType == typeof(SourcePointLayout)
                )
                .GroupBy(field => field.Container)
        )
            if (
                !layout.First().Document.HasInheritedElement(layout.Key)
                && layout.Key.Elements().Except(layout.Select(field => field.XmlElement)).Any()
            )
                throw new InvalidOperationException(
                    "Reset the entire layout to restore the built-in placement."
                );
        using (BeginEdit(description))
        {
            foreach (ContentPackEditorField field in overridden)
                ResetFieldOverride(field);
            foreach (
                ContentPackEditorDocument document in overridden
                    .Select(field => field.Document)
                    .Distinct()
            )
                LinkRulesOverride(document);
        }
        catalogs = null;
        RefreshDefinition();
    }

    /// <summary>
    /// Removes one validated override together with a building category's derived production value.
    /// </summary>
    /// <param name="field">The current project-owned setting.</param>
    private static void ResetFieldOverride(ContentPackEditorField field)
    {
        if (!field.CanInherit)
        {
            field.SetValue(string.Empty);
            return;
        }
        if (field.Record.Kind == "Building" && field.MemberName == nameof(Building.BuildingType))
        {
            ContentPackEditorField production = field.Record.GetField(
                nameof(Building.ProductionType)
            );
            field.Document.ResetSetting(
                production.XmlElement,
                production.XmlAttributeName,
                production.Container
            );
        }
        field.ResetToInherited();
    }

    /// <summary>
    /// Updates a building category and its derived manufacturing output as one edit.
    /// </summary>
    /// <param name="field">The building-category field.</param>
    /// <param name="value">The validated building-category value.</param>
    private void SetBuildingType(ContentPackEditorField field, string value)
    {
        BuildingType buildingType = (BuildingType)Enum.Parse(typeof(BuildingType), value);
        ContentPackEditorField productionType = field.Record.GetField(
            nameof(Building.ProductionType)
        );
        using (BeginEdit(field.Name))
        {
            field.SetValue(value);
            productionType.SetValue(Building.GetRequiredProductionType(buildingType).ToString());
            LinkRulesOverride(field.Document);
        }
    }

    /// <summary>
    /// Applies a scalar-list edit as one reversible project operation.
    /// </summary>
    /// <param name="field">The project-owned collection.</param>
    /// <param name="values">The complete ordered values.</param>
    public void SetFieldValues(ContentPackEditorField field, IEnumerable<string> values)
    {
        RequireOwnedRecord(field.Record);
        string[] replacement = values.ToArray();
        ValidateFieldValues(field, replacement);
        using (BeginEdit(field.Name))
        {
            field.SetListValues(replacement);
            LinkRulesOverride(field.Document);
        }
    }

    /// <summary>
    /// Replaces one slot or appends a variant without validating unrelated, possibly missing clips.
    /// </summary>
    /// <param name="field">The owning audio list.</param>
    /// <param name="index">The stored position to replace, or the current count to append.</param>
    /// <param name="value">The new authored reference, relative to the clip root when present.</param>
    internal void SetAudioClip(ContentPackEditorField field, int index, string value)
    {
        RequireOwnedRecord(field.Record);
        if (
            !field.IsList
            || field.IsMediaDirectory
            || field.MediaType != ContentPackEditorMediaType.Audio
        )
            throw new ArgumentException("Choose an audio clip list.", nameof(field));
        List<string> values = field.Values.ToList();
        if (index < 0 || index > values.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        ValidateFieldValues(field, new[] { value });
        if (index == values.Count)
            values.Add(value);
        else
            values[index] = value;
        using (BeginEdit(field.Name))
        {
            field.SetListValues(values);
            LinkRulesOverride(field.Document);
        }
    }

    /// <summary>
    /// Removes one existing audio-list entry without requiring other stored clips to resolve.
    /// </summary>
    /// <param name="field">The project-owned audio list.</param>
    /// <param name="index">The stored entry index, including any empty entries.</param>
    internal void RemoveAudioClip(ContentPackEditorField field, int index)
    {
        RequireOwnedRecord(field.Record);
        if (
            !field.IsList
            || field.IsMediaDirectory
            || field.MediaType != ContentPackEditorMediaType.Audio
        )
            throw new ArgumentException("Choose an audio clip list.", nameof(field));
        if (index < 0 || index >= field.Values.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (field.IsOnlyRequiredAudioClip)
            throw new ArgumentException("Keep at least one clip in this list.");
        using (BeginEdit("Remove audio clip"))
        {
            field.SetListValues(field.Values.Where((_, position) => position != index).ToArray());
            LinkRulesOverride(field.Document);
        }
    }

    /// <summary>
    /// Checks media address scope and containment through the production resolver before editing.
    /// </summary>
    /// <param name="field">The edited member.</param>
    /// <param name="values">The proposed scalar or collection values.</param>
    internal void ValidateFieldValues(ContentPackEditorField field, IEnumerable<string> values)
    {
        ValidateFieldValues(
            field,
            values,
            field.IsMedia ? CreateResolver() : null,
            field.IsFactionReference ? GetFactionOptions() : null,
            field.IsTraitReference ? GetTraitOptions() : null
        );
    }

    /// <summary>
    /// Checks an existing field without changing its document or edit history.
    /// </summary>
    /// <param name="field">The project-owned field.</param>
    public void ValidateField(ContentPackEditorField field)
    {
        RequireOwnedRecord(field.Record);
        ValidateFieldValues(field, field.Values);
    }

    /// <summary>
    /// Validates a working document and links invalid campaign overrides to their authored XML.
    /// </summary>
    /// <param name="document">The working document being saved or exported.</param>
    internal void ValidateDocument(ContentPackEditorDocument document)
    {
        if (!document.IsModPackOverlay || document.IsRemoved)
        {
            document.Validate();
            return;
        }
        try
        {
            document.Validate();
            if (document.InheritsAll)
                return;
            if (!Mod.ExtendsPack && !Mod.ClientOnly)
                throw new InvalidDataException(
                    "Set ExtendsPack in the mod's top-level pack.xml to edit campaign settings."
                );
            ContentPackLoader.ValidateModPackOverlay(document.AuthoredText, Mod.ClientOnly);
        }
        catch (Exception exception) when (exception is InvalidDataException or XmlException)
        {
            throw new ContentEditorValidationIssue(
                exception,
                document.Address,
                blocksSave: true
            ).AttachToException();
        }
    }

    /// <summary>
    /// Validates authored values against one shared set of content layers and faction choices.
    /// </summary>
    /// <param name="field">The edited field.</param>
    /// <param name="values">The proposed values.</param>
    /// <param name="resolver">The media resolver, when needed.</param>
    /// <param name="factions">The faction choices, when needed.</param>
    /// <param name="traits">The trait choices, when needed.</param>
    internal void ValidateFieldValues(
        ContentPackEditorField field,
        IEnumerable<string> values,
        ContentFileResolver resolver,
        IReadOnlyDictionary<string, string> factions,
        IReadOnlyDictionary<string, string> traits
    )
    {
        string[] authored = values.ToArray();
        field.ValidateValues(authored);
        string[] nonempty = authored.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        if (field.Document.IsModManifest && nonempty.Length != 1)
            throw new ArgumentException(field.Caption + " is required.");
        if (field.IsFactionReference)
        {
            if (nonempty.Any(value => !factions.ContainsKey(value)))
                throw new ArgumentException("Choose a listed faction.");
        }
        if (field.IsTraitReference && nonempty.Any(value => !traits.ContainsKey(value)))
            throw new ArgumentException("Choose a listed trait.");
        if (field.MemberName is nameof(Faction.DisallowedMissionTypeIDs) or "AllowedMissionTypeIDs")
        {
            IEnumerable<string> missionIDs = GetReferenceOptions(field)?.Keys ?? field.Choices;
            if (nonempty.Any(value => !missionIDs.Contains(value)))
                throw new ArgumentException("Choose a listed mission.");
        }
        if (
            field.IsIdentity
            && nonempty.Any(value => value != field.Value)
            && GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                )
                .Where(record => record.Element != field.Record.Element)
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element))
                .Any(nonempty.Contains)
        )
            throw new ArgumentException("ID already in use.");
        if (!field.IsMedia)
            return;
        foreach (string value in nonempty)
        {
            string address = field.GetMediaAddress(value);
            try
            {
                string file = field.IsMediaDirectory
                    ? null
                    : resolver.ResolveFile(address, field.MediaExtensions);
                bool exists = field.IsMediaDirectory
                    ? resolver.DirectoryExists(address)
                    : file != null;
                if (
                    file != null
                    && !field.MediaExtensions.Contains(
                        Path.GetExtension(file),
                        StringComparer.OrdinalIgnoreCase
                    )
                )
                    throw new ArgumentException("Unsupported file type.");
                if (!exists)
                    throw new ArgumentException(
                        field.IsMediaDirectory ? "Folder not found." : "File not found. Use Import."
                    );
                if (field.IsExitAnimation)
                    ContentEditorMediaValidator.ValidateExitAnimation(file);
            }
            catch (ArgumentException exception) when (exception.ParamName != null)
            {
                throw new ArgumentException("Use a Pack/ or Application/ path, or Import.");
            }
        }
    }

    /// <summary>
    /// Gets faction identities and labels from the current authored data.
    /// </summary>
    /// <returns>The faction choices keyed by instance ID.</returns>
    public IReadOnlyDictionary<string, string> GetFactionOptions()
    {
        IReadOnlyList<ContentPackEditorCatalog> current = GetCatalogs();
        HashSet<string> factionData = new HashSet<string>(
            Definition
                .FactionPaths.Select(path =>
                    current.FirstOrDefault(catalog =>
                        catalog.Document.Address == "Pack/" + path.Replace('\\', '/')
                    )
                )
                .Where(catalog => catalog != null)
                .Select(catalog => catalog.DocumentRecord.Element.Element("FactionDataPath")?.Value)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(path => "Pack/" + path.Replace('\\', '/')),
            StringComparer.Ordinal
        );
        return GetCatalogs()
            .Where(catalog => factionData.Contains(catalog.Document.Address))
            .SelectMany(catalog => catalog.Records)
            .Where(record =>
                record.Kind == "Faction"
                && !string.IsNullOrWhiteSpace(record.Element.Element("InstanceID")?.Value)
            )
            .ToDictionary(
                record => record.Element.Element("InstanceID").Value,
                record => record.Name,
                StringComparer.Ordinal
            );
    }

    /// <summary>
    /// Gets traits from the effective inherited and locally edited definitions.
    /// </summary>
    /// <returns>The selection labels keyed by the exact trait IDs stored on officers.</returns>
    public IReadOnlyDictionary<string, string> GetTraitOptions() =>
        GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "Trait" && !string.IsNullOrWhiteSpace(record.ID))
            .ToDictionary(
                record => record.ID,
                record =>
                    record.AuthoredDisplayName
                    ?? ContentPackEditorField.FormatName(record.Name.Replace('-', ' ')),
                StringComparer.Ordinal
            );

    /// <summary>
    /// Lists gameplay missions and authored mission articles that factions can disable.
    /// </summary>
    /// <returns>The mission restrictions keyed by their authored identifiers.</returns>
    private IReadOnlyDictionary<string, string> GetFactionMissionOptions()
    {
        var options = ContentPackEditorFieldSchema.MissionIDs.ToDictionary(
            id => id,
            ContentPackEditorField.FormatName,
            StringComparer.Ordinal
        );
        foreach (
            ContentPackEditorRecord article in GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record =>
                    record.Kind == "EncyclopediaEntry"
                    && record.Element.Element("Category")?.Value == "Mission"
                )
        )
        {
            string id = ContentEditorContentSections.GetMissionTypeID(article.ID);
            if (!string.IsNullOrWhiteSpace(id))
                options.TryAdd(id, article.Name);
        }
        return options
            .OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(option => option.Key, option => option.Value, StringComparer.Ordinal);
    }

    /// <summary>
    /// Resolves named choices for supported references while retaining editable definition IDs and ordered lists.
    /// </summary>
    /// <param name="field">The authored member to present.</param>
    /// <returns>Named reference choices, or null when the member is not a supported reference.</returns>
    public IReadOnlyDictionary<string, string> GetReferenceOptions(ContentPackEditorField field)
    {
        if (field.IsFactionReference)
            return GetFactionOptions();
        if (field.IsTraitReference)
            return GetTraitOptions();
        if (field.MemberName == nameof(Faction.DisallowedMissionTypeIDs))
            return GetFactionMissionOptions();
        if (field.IsIdentity)
            return null;
        if (
            field.MemberName == nameof(ProjectileData.DeliveryMode)
            && field.ContainerType == typeof(ProjectileData)
        )
            return field
                .Choices.Prepend(string.Empty)
                .ToDictionary(
                    name => name,
                    name =>
                        name.Length == 0
                            ? "Automatic (projectile)"
                            : ContentPackEditorField.FormatName(name),
                    StringComparer.Ordinal
                );
        if (field.MemberName == "GalaxySize" && field.Record.Kind == "GameGenerationConfig")
            return Enum.GetValues(typeof(GameSize))
                .Cast<GameSize>()
                .ToDictionary(
                    size => ((int)size).ToString(CultureInfo.InvariantCulture),
                    size => size.ToString()
                );
        if (field.MemberName is "ShipNamePoolID" or "FallbackNamePoolID")
        {
            Dictionary<string, string> pools = new(StringComparer.Ordinal)
            {
                [string.Empty] = "None",
            };
            string[] owners =
                field
                    .Record.Element.Element("ManufacturingFactionInstanceIDs")
                    ?.Elements()
                    .Select(id => id.Value)
                    .ToArray()
                ?? Array.Empty<string>();
            foreach (
                ContentPackEditorRecord faction in GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record =>
                        record.Kind == "Faction"
                        && record.Element.Element("InstanceID") != null
                        && (
                            field.MemberName == "FallbackNamePoolID"
                                ? record.Element == field.Record.Element
                                : owners.Length == 0
                                    || owners.Contains(record.Element.Element("InstanceID").Value)
                        )
                    )
            )
            foreach (
                XElement pool in faction.Element.Element("ShipNamePools")?.Elements()
                    ?? Enumerable.Empty<XElement>()
            )
            {
                string id = pool.Element("NamePoolID")?.Value;
                if (!string.IsNullOrWhiteSpace(id))
                    pools[id] = "Pool " + id + " (" + faction.Name + ")";
            }
            return pools;
        }
        string kind = field.MemberName switch
        {
            "HQInstanceID" => "Planet",
            "GarrisonTroopTypeID" => "Regiment",
            "MineTypeID" => "Building",
            "FacilityTypeIDs" or "Upgrades" => "Building",
            "TargetPlanets" => "Planet",
            "ProtectedUnitTypeIDs" => "Unit",
            "OfficerInstanceID" => "Officer",
            "DestinationInstanceID" => "Planet",
            "PlanetTypeID" or "DestinationTypeID" => "Planet",
            "OwnerInstanceID" or "FactionInstanceID" or "FactionID" => "Faction",
            "TypeID" when field.Record.Kind == "GameGenerationConfig" => field
                .Container
                ?.Name
                .LocalName switch
            {
                "WeightedFacilityEntry" => "Building",
                "FixedFleetShip" => "CapitalShip",
                "UnitEntry" => "Unit",
                _ => null,
            },
            _ => null,
        };
        if (kind == null)
            return null;
        Dictionary<string, string> result = new(StringComparer.Ordinal);
        if (!field.IsList)
            result[string.Empty] = "None";
        if (kind == "Faction")
        {
            foreach (var option in GetFactionOptions())
                result[option.Key] = option.Value;
            return result;
        }
        bool instance =
            field.MemberName is "HQInstanceID" or "OfficerInstanceID" or "DestinationInstanceID";
        foreach (
            ContentPackEditorRecord record in GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(item => item.Planets))
                )
                .Where(record =>
                    kind == "Unit"
                        ? record.Kind
                            is "Regiment"
                                or "SpecialForce"
                                or "Starfighter"
                                or "CapitalShip"
                        : record.Kind == kind
                )
                .OrderBy(record => record.Name, StringComparer.Ordinal)
        )
        {
            string id = instance ? record.Element.Element("InstanceID")?.Value : record.ID;
            if (!string.IsNullOrWhiteSpace(id))
                result[id] = record.Name + " (" + id + ")";
        }
        if (
            field.MemberName is "DestinationTypeID" or "TargetPlanets"
            || field.MemberName == "PlanetTypeID"
                && field.Container?.Name.LocalName is "HQFacilityLoadout" or "FixedFleet"
        )
            result[GameGenerationConfig.FactionHqSentinel] = "Faction headquarters";
        return result;
    }

    /// <summary>
    /// Resolves a typed collection without creating an override until it is edited.
    /// </summary>
    /// <param name="record">The owning setup definition.</param>
    /// <param name="owner">The attached containing object.</param>
    /// <param name="path">The collection's member path.</param>
    /// <returns>The editable collection reference.</returns>
    internal ContentPackEditorCollection GetCollection(
        ContentPackEditorRecord record,
        XElement owner,
        params string[] path
    )
    {
        RequireOwnedRecord(record);
        if (owner != record.Element && !owner.Ancestors().Contains(record.Element))
            throw new ArgumentException("Choose a current setup entry.", nameof(owner));
        return new ContentPackEditorCollection(record, owner, path);
    }

    /// <summary>
    /// Changes one trait modifier between flat and percentage adjustments while retaining its value.
    /// </summary>
    /// <param name="record">The trait being edited.</param>
    /// <param name="modifier">The attached modifier entry.</param>
    /// <param name="percentage">Whether the entry should apply a percentage.</param>
    internal void SetTraitModifierType(
        ContentPackEditorRecord record,
        XElement modifier,
        bool percentage
    )
    {
        RequireOwnedRecord(record);
        if (
            record.Kind != "Trait"
            || modifier == null
            || modifier.Name != "Modifier"
            || modifier.Parent != record.Element.Element("Modifiers")
        )
            throw new ArgumentException("Choose a current trait modifier.", nameof(modifier));
        string member = percentage ? "Percent" : "Amount";
        string previous = percentage ? "Amount" : "Percent";
        if (modifier.Attribute(member) != null && modifier.Attribute(previous) == null)
            return;
        string value =
            (string)modifier.Attribute(previous) ?? (string)modifier.Attribute(member) ?? "0";
        using (BeginEdit("Change modifier type"))
        {
            modifier.Attribute(previous)?.Remove();
            modifier.SetAttributeValue(member, value);
            record.Catalog.Commit();
            LinkRulesOverride(record.Catalog.Document);
        }
    }

    /// <summary>
    /// Adds a collection entry as one reversible authoring operation.
    /// </summary>
    /// <param name="collection">The destination collection.</param>
    /// <param name="entry">An optional initialized entry for the selected collection.</param>
    internal void AddCollectionEntry(ContentPackEditorCollection collection, XElement entry = null)
    {
        RequireOwnedRecord(collection.Record);
        if (
            collection.Owner != collection.Record.Element
            && !collection.Owner.Ancestors().Contains(collection.Record.Element)
        )
            throw new ArgumentException(
                "Choose a collection on the current record.",
                nameof(collection)
            );
        if (entry != null && (entry.Parent != null || entry.Name != collection.ItemName))
            throw new ArgumentException("Choose an entry for this collection.", nameof(entry));
        bool weaponBank = collection.ItemType == typeof(WeaponBank);
        entry ??= weaponBank
            ? ContentEditorUnitFactory.CreateWeaponBank(collection, Mod?.ID)
            : ContentEditorGenerationFactory.Create(collection.ItemType, collection.Entries);
        entry.Name = collection.ItemName;
        using (
            BeginEdit(
                weaponBank ? "Add weapon bank"
                : collection.ItemType == typeof(LevelOfDetail) ? "Add ship detail level"
                : "Add starting setup entry"
            )
        )
        {
            collection.Attach();
            collection.Element.Add(entry);
            collection.Record.Catalog.Commit();
        }
    }

    /// <summary>
    /// Stores a completed component move or change of attachment in the pack and its undo history.
    /// </summary>
    /// <param name="record">The record being edited.</param>
    /// <param name="component">The component being edited.</param>
    /// <param name="position">The component's position in authored ship coordinates.</param>
    /// <param name="attachment">The new model node, an empty string for the hull, or null to keep the current attachment.</param>
    internal void MoveShipComponent(
        ContentPackEditorRecord record,
        XElement component,
        System.Numerics.Vector3? position,
        string attachment = null
    )
    {
        RequireShipComponent(record, component);
        XElement authored = component.Element(nameof(ShipComponent.Position));
        XElement placement = authored;
        if (position is { } point)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
                throw new ArgumentException(
                    "The component needs a finite position.",
                    nameof(position)
                );
            placement =
                authored == null
                    ? new XElement(nameof(ShipComponent.Position))
                    : new XElement(authored);
            placement.SetAttributeValue("X", XmlConvert.ToString(point.X));
            placement.SetAttributeValue("Y", XmlConvert.ToString(point.Y));
            placement.SetAttributeValue("Z", XmlConvert.ToString(point.Z));
        }
        bool changeAttachment =
            attachment != null
            && (component.Element(nameof(ShipComponent.ModelNodePath))?.Value ?? "") != attachment;
        if (XNode.DeepEquals(authored, placement) && !changeAttachment)
            return;

        using (BeginEdit(changeAttachment ? "Change component attachment" : "Move component"))
        {
            if (placement != authored)
            {
                if (authored == null)
                    component.AddFirst(placement);
                else
                    authored.ReplaceWith(placement);
            }
            if (changeAttachment)
                component.SetElementValue(
                    nameof(ShipComponent.ModelNodePath),
                    attachment.Length == 0 ? null : attachment
                );
            record.Catalog.Commit();
        }
    }

    /// <summary>
    /// Stores one hull or component box in the pack and its undo history.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="component">The installed part, or null for the capital ship hull.</param>
    /// <param name="bounds">The authored box, or null to clear it.</param>
    internal void SetShipBounds(
        ContentPackEditorRecord ship,
        XElement component,
        ComponentBounds bounds
    )
    {
        RequireOwnedRecord(ship);
        if (component != null)
            RequireShipComponent(ship, component);
        else if (ship.Kind != nameof(CapitalShip))
            throw new ArgumentException("Choose a capital ship hull.", nameof(ship));

        XElement owner = component ?? ship.Element;
        XElement previous = owner.Element(nameof(ShipComponent.Bounds));
        XElement replacement = null;
        if (bounds != null)
        {
            using StringWriter text = new(CultureInfo.InvariantCulture);
            new GameSerializer(
                typeof(ComponentBounds),
                new GameSerializerSettings { RootName = nameof(ShipComponent.Bounds) }
            ).Serialize(text, bounds);
            replacement = XElement.Parse(text.ToString());
        }
        if (XNode.DeepEquals(previous, replacement))
            return;
        using (BeginEdit(bounds == null ? "Clear bounds" : "Edit bounds"))
        {
            if (previous == null)
                owner.Add(replacement);
            else
                previous.ReplaceWith(replacement);
            ship.Catalog.Commit();
        }
    }

    /// <summary>
    /// Commits the coverage painted by one complete gesture to the pack and undo history.
    /// </summary>
    /// <param name="record">The ship that owns the mount.</param>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="sectors">The new coverage, or null to use standard coverage.</param>
    internal void SetHardpointFiringArc(
        ContentPackEditorRecord record,
        XElement mount,
        IReadOnlyList<FiringArcSector> sectors
    )
    {
        RequireShipComponent(record, mount);
        if (mount.Name != nameof(Hardpoint))
            throw new ArgumentException("Choose a hardpoint on this ship.", nameof(mount));
        XElement previous = mount.Element(nameof(Hardpoint.FiringArcs));
        XElement coverage = null;
        if (sectors?.Count > 0)
        {
            using StringWriter text = new(CultureInfo.InvariantCulture);
            new GameSerializer(typeof(Hardpoint)).Serialize(
                text,
                new Hardpoint { FiringArcs = sectors.ToList() }
            );
            coverage = XElement.Parse(text.ToString()).Element(nameof(Hardpoint.FiringArcs));
        }
        if (XNode.DeepEquals(previous, coverage))
            return;
        using (BeginEdit(coverage == null ? "Reset firing arc" : "Edit firing arc"))
        {
            if (coverage == null)
                previous.Remove();
            else if (previous != null)
                previous.ReplaceWith(coverage);
            else
                mount.Add(coverage);
            record.Catalog.Commit();
        }
    }

    /// <summary>
    /// Installs a component as one undoable edit.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="kind">The type of component to install.</param>
    /// <param name="position">The component's position in authored ship coordinates.</param>
    /// <param name="facing">The initial bearing for a hardpoint.</param>
    /// <returns>The newly installed component.</returns>
    internal XElement AddShipComponent(
        ContentPackEditorRecord ship,
        string kind,
        System.Numerics.Vector3? position = null,
        float facing = 0
    )
    {
        RequireOwnedRecord(ship);
        using (BeginEdit("Add component"))
        {
            XElement component = ContentEditorUnitFactory.AddShipComponent(
                ship.Element,
                kind,
                Mod?.ID,
                position,
                facing
            );
            ship.Catalog.Commit();
            return component;
        }
    }

    /// <summary>
    /// Removes exactly the selected component as one undoable edit.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="component">The installed component to remove.</param>
    internal void RemoveShipComponent(ContentPackEditorRecord ship, XElement component)
    {
        RequireShipComponent(ship, component);
        using (BeginEdit("Remove component"))
        {
            component.Remove();
            ship.Catalog.Commit();
        }
    }

    /// <summary>
    /// Validates that the component still belongs to the selected ship.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="component">The component being edited.</param>
    private void RequireShipComponent(ContentPackEditorRecord ship, XElement component)
    {
        RequireOwnedRecord(ship);
        if (
            ship.Kind is not (nameof(CapitalShip) or nameof(Starfighter))
            || !ship.GetShipComponents().Contains(component)
        )
            throw new ArgumentException(
                "Choose a component installed on this ship.",
                nameof(component)
            );
    }

    /// <summary>
    /// Removes the selected collection entry.
    /// </summary>
    /// <param name="collection">The owning collection.</param>
    /// <param name="index">The selected entry index.</param>
    internal void RemoveCollectionEntry(ContentPackEditorCollection collection, int index)
    {
        RequireOwnedRecord(collection.Record);
        if (
            collection.Owner != collection.Record.Element
            && !collection.Owner.Ancestors().Contains(collection.Record.Element)
        )
            throw new ArgumentException(
                "Choose a collection on the current record.",
                nameof(collection)
            );
        XElement entry = collection.Entries.ElementAt(index);
        using (
            BeginEdit(
                collection.ItemType == typeof(WeaponBank) ? "Remove weapon bank"
                : collection.ItemType == typeof(LevelOfDetail) ? "Remove ship detail level"
                : "Delete starting setup entry"
            )
        )
        {
            entry.Remove();
            if (collection.Name is "Overrides" or "Bonuses" && collection.Entries.Count == 0)
                collection.Element.Remove();
            collection.Record.Catalog.Commit();
        }
    }

    /// <summary>
    /// Gets named unit choices for a starting-unit or cargo collection.
    /// </summary>
    /// <param name="collection">The unit-entry collection.</param>
    /// <returns>The available unit definitions.</returns>
    internal IReadOnlyDictionary<string, string> GetCollectionUnitOptions(
        ContentPackEditorCollection collection
    ) =>
        GetCatalogs()
            .SelectMany(catalog => catalog.Records)
            .Where(record =>
                record.Kind is "Regiment" or "Starfighter" or "SpecialForce"
                || record.Kind == "CapitalShip"
                    && collection.Element.Parent?.Name == "WeightedUnitEntry"
            )
            .OrderBy(record => record.Name, StringComparer.Ordinal)
            .ToDictionary(
                record => record.ID,
                record => record.Name + " (" + record.ID + ")",
                StringComparer.Ordinal
            );

    /// <summary>
    /// Applies selected starting-unit quantities, retaining unchanged entries and their order.
    /// </summary>
    /// <param name="collection">The unit-entry collection.</param>
    /// <param name="amounts">The selected types and quantities.</param>
    internal void SetCollectionQuantities(
        ContentPackEditorCollection collection,
        IReadOnlyDictionary<string, int> amounts
    )
    {
        RequireOwnedRecord(collection.Record);
        if (
            collection.Owner != collection.Record.Element
            && !collection.Owner.Ancestors().Contains(collection.Record.Element)
        )
            throw new ArgumentException("Choose a current setup entry.", nameof(collection));
        if (collection.ItemType != typeof(UnitEntry))
            throw new ArgumentException("Choose a unit collection.", nameof(collection));
        var options = GetCollectionUnitOptions(collection);
        if (amounts.Any(item => item.Value < 0 || !options.ContainsKey(item.Key)))
            throw new ArgumentException(
                "Choose listed units and nonnegative quantities.",
                nameof(amounts)
            );
        var original = collection.Entries;
        var totals = original
            .GroupBy(entry => entry.Element("TypeID")?.Value ?? string.Empty)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(entry => (long)((int?)entry.Element("Count") ?? 0)),
                StringComparer.Ordinal
            );
        if (
            totals.Count == amounts.Count
            && totals.All(item =>
                amounts.TryGetValue(item.Key, out int value) && value == item.Value
            )
        )
            return;
        using (BeginEdit("Change starting units"))
        {
            collection.Attach();
            foreach (
                var group in original.GroupBy(entry =>
                    entry.Element("TypeID")?.Value ?? string.Empty
                )
            )
            {
                int desired = amounts.TryGetValue(group.Key, out int count) ? count : 0;
                if (totals[group.Key] == desired)
                    continue;
                XElement[] entries = group.ToArray();
                for (int index = 0; index < entries.Length; index++)
                {
                    int assigned =
                        index == entries.Length - 1
                            ? desired
                            : Math.Min(
                                desired,
                                Math.Max(0, (int?)entries[index].Element("Count") ?? 0)
                            );
                    if (assigned == 0)
                        entries[index].Remove();
                    else
                        entries[index].SetElementValue("Count", assigned);
                    desired -= assigned;
                }
            }
            foreach (
                var item in amounts.Where(item => item.Value > 0 && !totals.ContainsKey(item.Key))
            )
                collection.Element.Add(
                    new XElement(
                        "UnitEntry",
                        new XElement("TypeID", item.Key),
                        new XElement("Count", item.Value)
                    )
                );
            if (
                collection.Name == "Cargo"
                && collection.Entries.Count == 0
                && collection.Element.Parent != null
            )
                collection.Element.Remove();
            collection.Record.Catalog.Commit();
        }
    }

    /// <summary>
    /// Enumerates effective file references in validation order, including the individual
    /// recordings or images in directory fields. A file may be used by multiple fields.
    /// </summary>
    /// <param name="resolver">The project's active media layers.</param>
    /// <param name="type">Restricts enumeration to one media type when supplied.</param>
    /// <returns>Each referencing field and the address it requests.</returns>
    internal IEnumerable<(ContentPackEditorField Field, string Address)> GetMediaReferences(
        ContentFileResolver resolver,
        ContentPackEditorMediaType? type = null
    )
    {
        IReadOnlyList<ContentPackEditorCatalog> content = GetCatalogs();
        if (type == null || type == ContentPackEditorMediaType.Audio)
        {
            ContentPackEditorCatalog pack = content.FirstOrDefault(catalog =>
                catalog.Document.Address == _packDefinitionAddress
            );
            if (pack != null)
                foreach (
                    ContentPackEditorField field in ContentEditorAudioFiles.ApplicationOverrides(
                        pack.DocumentRecord,
                        content,
                        resolver
                    )
                )
                    yield return (field, field.Value);
        }

        foreach (
            ContentPackEditorField field in content
                .SelectMany(catalog => catalog.Records)
                .SelectMany(record => new[] { record }.Concat(record.Planets))
                .OrderBy(record => record.Catalog.Document.IsInherited)
                .SelectMany(record => record.GetFields())
                .Where(field =>
                    field.IsMedia
                    && !field.IsInactiveAdvisorAssignment
                    && (type == null || field.MediaType == type)
                )
        )
        foreach (string value in field.Values.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            string address = field.GetMediaAddress(value);
            IEnumerable<string> addresses = field.IsMediaDirectory
                ? resolver
                    .EnumerateFileAddresses(address)
                    .Where(candidate =>
                        field.MediaExtensions.Contains(
                            Path.GetExtension(candidate),
                            StringComparer.OrdinalIgnoreCase
                        )
                    )
                : new[] { address };
            foreach (string candidate in addresses)
                yield return (field, candidate);
        }
    }

    /// <summary>
    /// Enumerates the inherited and local files available to a directory media field.
    /// </summary>
    /// <param name="field">The directory field.</param>
    /// <returns>The matching content addresses in stable order.</returns>
    public IReadOnlyList<string> GetMediaFiles(ContentPackEditorField field)
    {
        ContentFileResolver resolver = CreateResolver();
        return field
            .Values.Where(value => !string.IsNullOrWhiteSpace(value))
            .SelectMany(value => resolver.EnumerateFileAddresses(field.GetMediaAddress(value)))
            .Where(address =>
                field.MediaExtensions.Contains(
                    Path.GetExtension(address),
                    StringComparer.OrdinalIgnoreCase
                )
            )
            .OrderBy(address => address, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Adds a blank unit with optional faction eligibility as one undoable edit.
    /// </summary>
    /// <param name="catalog">The destination unit catalog.</param>
    /// <param name="factionInstanceID">The optional recruiting or manufacturing faction.</param>
    /// <returns>The newly created definition.</returns>
    public ContentPackEditorRecord AddUnit(
        ContentPackEditorCatalog catalog,
        string factionInstanceID = null
    )
    {
        RequireOwnedCatalog(catalog);
        if (factionInstanceID != null && !GetFactionOptions().ContainsKey(factionInstanceID))
            throw new ArgumentException("Choose an existing faction.", nameof(factionInstanceID));
        HashSet<string> identities = new HashSet<string>(
            GetCatalogs()
                .SelectMany(item =>
                    item.Records.Concat(item.Records.SelectMany(record => record.Planets))
                )
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Add unit"))
        {
            ContentPackEditorRecord unit = catalog.AddUnit(identities);
            if (factionInstanceID != null)
                SetFieldValues(
                    unit.GetFields().Single(field => field.IsFactionReference),
                    new[] { factionInstanceID }
                );
            return unit;
        }
    }

    /// <summary>
    /// Adds a faction and its empty catalogs, filling the two starting slots of a new universe.
    /// </summary>
    /// <returns>The new faction's editable gameplay record.</returns>
    public ContentPackEditorRecord AddFaction()
    {
        VerifyWorkingFolder(ContentRootPath, PackRootPath);
        HashSet<string> identities = GetCatalogs()
            .SelectMany(catalog =>
                catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
            )
            .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element))
            .ToHashSet(StringComparer.Ordinal);
        int suffix = 1;
        string id;
        string folder;
        do
        {
            id = "NEW_FACTION" + (suffix == 1 ? "" : "_" + suffix);
            folder = "Factions/NewFaction" + (suffix == 1 ? "" : suffix.ToString());
            suffix++;
        } while (
            identities.Contains(id)
            || Documents.Any(document =>
                document.Address.StartsWith("Pack/" + folder + "/", StringComparison.Ordinal)
            )
            || Directory.Exists(Path.Combine(PackRootPath, folder))
        );

        ContentPackEditorDocument manifest = Documents.Single(document =>
            document.Address == _packDefinitionAddress
        );
        XDocument xml = XDocument.Parse(manifest.Text);
        XElement neutral = ContentEditorPresentation.GetNeutralThemeRecord(GetCatalogs())?.Element;
        IReadOnlyDictionary<string, XElement> additions = ContentEditorFactionFactory.Create(
            id,
            folder,
            neutral
        );
        using (BeginEdit("Add faction"))
        {
            if (
                Definition.FactionPaths.Count < 2
                && GetInitialScenario(out var roster) is { } initial
            )
                SetInitialRoster(initial, roster.Append(id));
            foreach (var addition in additions)
            {
                string address = "Pack/" + addition.Key;
                ContentPackEditorDocument document = documents.FirstOrDefault(candidate =>
                    candidate.Address == address
                );
                if (document == null)
                {
                    document = new ContentPackEditorDocument(
                        address,
                        Path.Combine(PackRootPath, addition.Key)
                    );
                    documents.Add(document);
                    history.Track(document);
                }
                document.SetText(addition.Value.ToString());
            }
            XElement paths = xml.Root.Element("FactionPaths");
            if (paths == null)
                xml.Root.Add(paths = new XElement("FactionPaths"));
            paths.Add(new XElement("Path", folder + "/faction.xml"));
            XElement themes = xml.Root.Element("ThemePaths");
            if (themes == null)
                xml.Root.Add(themes = new XElement("ThemePaths"));
            themes.Add(new XElement("Path", folder + ContentEditorFactionFactory.ThemeFile));
            manifest.SetText(xml.ToString());
        }
        catalogs = null;
        RefreshDefinition();
        return GetCatalogs()
            .Single(catalog => catalog.Document.Address == "Pack/" + folder + "/Data/faction.xml")
            .Records.Single();
    }

    /// <summary>
    /// Identifies the editor-created scenario independently of the author's player choices.
    /// </summary>
    /// <returns>The original draft scenario, or null for an imported or inherited campaign.</returns>
    private ContentPackEditorCatalog GetDraftScenario()
    {
        if (
            Mod != null
            || !string.IsNullOrEmpty(Definition.BasePackID)
            || Definition.ScenarioPaths.Count != 1
        )
            return null;
        string marker = Path.Combine(
            PackRootPath,
            ContentEditorAssetChange.EditorDirectory,
            ContentPackEditorStorage.InitialScenarioFile
        );
        if (!File.Exists(marker) || XElement.Load(marker).Value != Definition.DefaultScenarioID)
            return null;
        var current = GetCatalogs();
        var catalog = current.SingleOrDefault(item =>
            item.Document.Address == "Pack/" + Definition.ScenarioPaths[0]
        );
        return (string)catalog?.DocumentRecord.Element.Element("ID") == Definition.DefaultScenarioID
            ? catalog
            : null;
    }

    /// <summary>
    /// Allows automatic slot assignment only while the draft uses its generated roster.
    /// </summary>
    /// <param name="roster">Registered faction IDs in manifest order.</param>
    /// <returns>The generated scenario, or null for custom membership or a custom default.</returns>
    private ContentPackEditorCatalog GetInitialScenario(out string[] roster)
    {
        roster = Array.Empty<string>();
        var catalog = GetDraftScenario();
        if (catalog == null)
            return null;
        var current = GetCatalogs();
        XElement scenario = catalog.DocumentRecord.Element;
        var playable = scenario.Element("PlayableFactionIDs");
        roster = Definition
            .FactionPaths.Select(path =>
                current
                    .SingleOrDefault(item =>
                        item.Document.Address == "Pack/" + path.Replace('\\', '/')
                    )
                    ?.DocumentRecord.ID
            )
            .ToArray();
        return
            GetFactionOptions().Keys.ToHashSet(StringComparer.Ordinal).SetEquals(roster)
            && playable
                ?.Elements("FactionID")
                .Select(item => item.Value)
                .SequenceEqual(roster.Take(2)) == true
            && (string)scenario.Element("DefaultPlayerFactionID") == roster.FirstOrDefault()
            ? catalog
            : null;
    }

    /// <summary>
    /// Keeps the generated scenario's two starting slots and default player in manifest order.
    /// </summary>
    /// <param name="catalog">The editor-owned scenario.</param>
    /// <param name="factions">Faction IDs after the edit.</param>
    private static void SetInitialRoster(
        ContentPackEditorCatalog catalog,
        IEnumerable<string> factions
    )
    {
        var slots = factions.Take(2).ToArray();
        var scenario = catalog.DocumentRecord.Element;
        scenario.SetElementValue("DefaultPlayerFactionID", slots.FirstOrDefault());
        scenario
            .Element("PlayableFactionIDs")
            .ReplaceNodes(slots.Select(id => new XElement("FactionID", id)));
        catalog.Commit();
    }

    /// <summary>
    /// Renames the generated declaration and matching theme along with the starting roster.
    /// </summary>
    /// <param name="field">The gameplay faction identity before the edit.</param>
    /// <param name="value">The new identity.</param>
    private void RenameInitialFaction(ContentPackEditorField field, string value)
    {
        var initial = GetDraftScenario();
        if (initial == null)
            return;
        var declaration = GetCatalogs()
            .SingleOrDefault(item =>
                item.DocumentRecord.Kind == "Faction"
                && item.DocumentRecord.ID == field.Value
                && "Pack/" + (string)item.DocumentRecord.Element.Element("FactionDataPath")
                    == field.Document.Address
            );
        if (declaration == null)
            return;
        declaration.DocumentRecord.Element.SetElementValue("ID", value);
        declaration.Commit();
        var themeAddress =
            declaration.Document.Address.Substring(0, declaration.Document.Address.LastIndexOf('/'))
            + ContentEditorFactionFactory.ThemeFile;
        var theme = GetCatalogs().SingleOrDefault(item => item.Document.Address == themeAddress);
        var link = theme?.Records.SingleOrDefault(item =>
            item.Kind == nameof(FactionTheme)
            && (string)item.Element.Element("FactionInstanceID") == field.Value
        );
        if (link != null)
        {
            link.Element.SetElementValue("FactionInstanceID", value);
            theme.Commit();
        }
        var scenario = initial.DocumentRecord.Element;
        foreach (
            var reference in scenario
                .Elements("PlayableFactionIDs")
                .Elements("FactionID")
                .Concat(scenario.Elements("DefaultPlayerFactionID"))
        )
            if (reference.Value == field.Value)
                reference.Value = value;
        initial.Commit();
    }

    /// <summary>
    /// Refreshes manifest references after a structural edit or its undo.
    /// </summary>
    private void RefreshDefinition()
    {
        Definition = ContentDefinitionSerializer.DeserializeText<ContentPackDefinition>(
            documents.Single(document => document.Address == _packDefinitionAddress).Text
        );
        if (ModManifest != null)
            Mod = ModManifest.ReadModDefinition();
    }

    /// <summary>
    /// Applies advanced XML edits without bypassing project ownership or edit history.
    /// </summary>
    /// <param name="document">The project-owned document.</param>
    /// <param name="text">The proposed complete XML.</param>
    public void SetDocumentText(ContentPackEditorDocument document, string text)
    {
        RequireOwnedDocument(document);
        if (document.IsModManifest)
            throw new InvalidOperationException("Edit the mod's name and version in Mod settings.");
        XDocument candidate = XDocument.Parse(text);
        if (ContentEditorUnitFactory.AssignCatalogComponentIDs(candidate.Root, Mod?.ID))
            text = candidate.ToString();
        using (BeginEdit(document.DisplayName))
        {
            document.SetText(text);
            LinkRulesOverride(document);
            catalogs = null;
        }
    }

    /// <summary>
    /// Validates and replaces one object-local XML block while preserving all sibling definitions.
    /// </summary>
    /// <param name="scope">The block selected in the inspector.</param>
    /// <param name="text">The proposed replacement element.</param>
    /// <returns>The current owning record after replacement.</returns>
    public ContentPackEditorRecord SetXml(ContentEditorXmlScope scope, string text)
    {
        if (scope == null)
            throw new ArgumentNullException(nameof(scope));
        ContentPackEditorRecord source = scope.Record;
        RequireOwnedRecord(source);
        if (source.Catalog.Document.IsModManifest)
            throw new InvalidOperationException("Edit the mod's name and version in Mod settings.");
        if (source.Kind == "GameEvent")
            return SetEventXml(source, text);
        XElement replacement = XElement.Parse(text);
        if (replacement.Name != scope.Element.Name)
            throw new InvalidDataException(
                "Enter one " + scope.Element.Name.LocalName + " element."
            );
        if (XNode.DeepEquals(scope.Element, replacement))
            return source;
        if (scope.IsAuthoredDocument)
        {
            ContentPackEditorDocument document = source.Catalog.Document;
            if (
                ContentEditorUnitFactory.AssignCatalogComponentIDs(
                    replacement,
                    Mod?.ID,
                    document.LastValidText
                )
            )
                text = replacement.ToString();
            using (BeginEdit(document.DisplayName))
            {
                document.RestoreText(text);
                catalogs = null;
            }
            return GetCatalogs().Single(catalog => catalog.Document == document).DocumentRecord;
        }
        XDocument candidate = XDocument.Parse(source.Catalog.Document.Text);
        XElement owner = ContentEditorXmlScope.FindInCopy(source.Element, candidate);
        XElement target = ContentEditorXmlScope.FindInCopy(scope.Element, candidate);
        if (owner == target)
            owner = replacement;
        target.ReplaceWith(replacement);
        Type type = ContentPackEditorFieldSchema.GetRecordType(owner);
        if (type != null)
        {
            using StringReader reader = new StringReader(owner.ToString());
            if (type.IsDefined(typeof(PersistableObjectAttribute), true))
                new GameSerializer(
                    type,
                    new GameSerializerSettings { RootName = owner.Name.LocalName }
                ).Deserialize(reader);
            else
            {
                System.Xml.Serialization.XmlSerializer serializer =
                    new System.Xml.Serialization.XmlSerializer(type);
                serializer.UnknownElement += (_, args) =>
                    throw new InvalidDataException("Unknown field: " + args.Element.Name);
                serializer.UnknownAttribute += (_, args) =>
                    throw new InvalidDataException("Unknown field: " + args.Attr.Name);
                serializer.Deserialize(reader);
            }
        }
        foreach (string identity in ContentPackEditorCatalog.GetIdentityValues(owner))
            if (
                !ContentPackEditorCatalog.GetIdentityValues(source.Element).Contains(identity)
                && GetCatalogs()
                    .SelectMany(catalog => catalog.Records)
                    .Where(record => record.Element != source.Element)
                    .SelectMany(record =>
                        ContentPackEditorCatalog.GetIdentityValues(record.Element)
                    )
                    .Contains(identity)
            )
                throw new InvalidDataException("ID already in use.");
        SetDocumentText(source.Catalog.Document, candidate.ToString());
        ContentPackEditorCatalog current = GetCatalogs()
            .Single(catalog => catalog.Document == source.Catalog.Document);
        return new ContentPackEditorRecord(
            current,
            ContentEditorXmlScope.FindInCopy(owner, current.DocumentRecord.Element.Document)
        );
    }

    /// <summary>
    /// Creates a blank officer trait using the project's normal edit history.
    /// </summary>
    /// <param name="catalog">The project-owned traits catalog.</param>
    /// <returns>The attached new trait.</returns>
    public ContentPackEditorRecord AddTrait(ContentPackEditorCatalog catalog)
    {
        RequireOwnedCatalog(catalog);
        HashSet<string> identities = new HashSet<string>(
            GetCatalogs()
                .SelectMany(item => item.Records)
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Add trait"))
            return catalog.AddTrait(identities);
    }

    /// <summary>
    /// Creates a starting faction message through the project's normal reversible history.
    /// </summary>
    /// <param name="faction">The project-owned faction definition.</param>
    /// <param name="type">The category in the initial message list.</param>
    /// <returns>The title field to focus in the inspector.</returns>
    public ContentPackEditorField AddFactionMessage(
        ContentPackEditorRecord faction,
        MessageType type
    )
    {
        RequireOwnedRecord(faction);
        if (!Enum.IsDefined(typeof(MessageType), type))
            throw new ArgumentOutOfRangeException(nameof(type));
        using (BeginEdit("Add starting message"))
            return faction.Catalog.AddFactionMessage(faction, type);
    }

    /// <summary>
    /// Adds an empty ship-name pool without copying any existing names.
    /// </summary>
    /// <param name="faction">The project-owned faction.</param>
    /// <returns>The identifier field to focus in the new pool.</returns>
    public ContentPackEditorField AddFactionNamePool(ContentPackEditorRecord faction)
    {
        RequireOwnedRecord(faction);
        using (BeginEdit("Add ship name pool"))
            return faction.Catalog.AddFactionNamePool(faction);
    }

    /// <summary>
    /// Creates or removes the recipient-specific copy of a shared Espionage report.
    /// </summary>
    /// <param name="faction">The current faction gameplay record.</param>
    /// <param name="report">The exact report variant requested by the faction page.</param>
    /// <param name="customize">Whether to create a faction copy or return to the shared report.</param>
    internal void SetMissionReportOverride(
        ContentPackEditorRecord faction,
        ContentEditorMissionReport report,
        bool customize
    )
    {
        RequireOwnedRecord(faction);
        if (faction.Kind != "Faction" || faction.Element.Element("InstanceID") == null)
            throw new ArgumentException("Choose a faction.");
        RequireOwnedRecord(report.Shared);
        if (
            report.Shared.Catalog.Document.Address
            != "Pack/" + Definition.MessageDefinitionsPath?.Replace('\\', '/')
        )
            throw new ArgumentException("Choose a report from this pack.");
        ContentPackEditorCatalog catalog = report.Shared.Catalog;
        ContentEditorMissionReport current = ContentEditorMissionReport
            .Create(catalog.Records, faction.ID)
            .SingleOrDefault(candidate => candidate.Key == report.Key);
        if (current?.Shared?.Element != report.Shared.Element)
            throw new ArgumentException("Choose a current shared report.");
        if (customize && current.Custom == null)
        {
            using (BeginEdit("Customize Espionage report"))
                catalog.AddMissionReportOverride(current.Shared, faction);
        }
        else if (!customize && current.Custom != null)
        {
            using (BeginEdit("Use shared Espionage report"))
                catalog.Remove(current.Custom);
        }
    }

    /// <summary>
    /// Clears a set of owned fields after validating every proposed change, preserving one undo step.
    /// </summary>
    /// <param name="fields">The fields to clear.</param>
    public void ClearFields(IReadOnlyList<ContentPackEditorField> fields)
    {
        foreach (ContentPackEditorField field in fields)
        {
            RequireOwnedRecord(field.Record);
            ValidateFieldValues(field, new[] { string.Empty });
        }
        if (fields.All(field => string.IsNullOrEmpty(field.Value)))
            return;
        using (BeginEdit("Clear fields"))
            foreach (
                ContentPackEditorField field in fields.Where(field =>
                    !string.IsNullOrEmpty(field.Value)
                )
            )
                SetField(field, string.Empty);
    }

    /// <summary>
    /// Removes one starting message as a single reversible edit.
    /// </summary>
    /// <param name="title">The title field identifying the message.</param>
    public void RemoveFactionMessage(ContentPackEditorField title)
    {
        RequireOwnedRecord(title.Record);
        using (BeginEdit("Delete starting message"))
            title.Record.Catalog.RemoveFactionMessage(title);
    }

    /// <summary>
    /// Adds a blank sector through the project's reversible edit history.
    /// </summary>
    /// <param name="catalog">The project-owned galaxy catalog.</param>
    /// <param name="x">The horizontal map coordinate.</param>
    /// <param name="y">The vertical map coordinate.</param>
    /// <returns>The attached sector definition.</returns>
    public ContentPackEditorRecord AddSector(ContentPackEditorCatalog catalog, int x, int y)
    {
        RequireOwnedCatalog(catalog);
        HashSet<string> identities = new(
            GetCatalogs()
                .SelectMany(item =>
                    item.Records.Concat(item.Records.SelectMany(record => record.Planets))
                )
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Add sector"))
            return catalog.AddSector(identities, x, y);
    }

    /// <summary>
    /// Creates a blank planet in an owned sector through the project's reversible edit history.
    /// </summary>
    /// <param name="sector">The project-owned destination sector.</param>
    /// <param name="x">The absolute horizontal coordinate.</param>
    /// <param name="y">The absolute vertical coordinate.</param>
    /// <returns>The attached new planet.</returns>
    public ContentPackEditorRecord AddPlanet(ContentPackEditorRecord sector, int x, int y)
    {
        if (sector == null)
            throw new ArgumentNullException(nameof(sector));
        RequireOwnedRecord(sector);
        HashSet<string> identities = new(
            GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                )
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Add planet"))
            return sector.Catalog.AddPlanet(sector, identities, x, y);
    }

    /// <summary>
    /// Creates a blank event through the same ownership and undo history as other authored records.
    /// </summary>
    /// <param name="catalog">The project-owned events catalog.</param>
    /// <returns>The newly attached event.</returns>
    public ContentPackEditorRecord AddEvent(ContentPackEditorCatalog catalog)
    {
        RequireOwnedCatalog(catalog);
        HashSet<string> identities = new HashSet<string>(
            GetCatalogs()
                .SelectMany(item => item.Records)
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Add event"))
            return catalog.AddEvent(identities);
    }

    /// <summary>
    /// Validates one complete event with the runtime serializer and schema before replacing its XML.
    /// </summary>
    /// <param name="source">The event being edited.</param>
    /// <param name="text">The replacement GameEvent element.</param>
    /// <returns>The validated, attached replacement event.</returns>
    public ContentPackEditorRecord SetEventXml(ContentPackEditorRecord source, string text) =>
        SetEventXml(source, text, null);

    /// <summary>
    /// Accepts an event and prepares any local canvas state for the same accepted revision.
    /// </summary>
    /// <param name="source">The event owned by this project.</param>
    /// <param name="text">The replacement event XML.</param>
    /// <param name="prepareLayout">An optional action invoked after validating the replacement.</param>
    /// <returns>The record that now owns the accepted definition.</returns>
    internal ContentPackEditorRecord SetEventXml(
        ContentPackEditorRecord source,
        string text,
        Action<XElement> prepareLayout
    )
    {
        RequireOwnedRecord(source);
        if (!source.Catalog.CanAddEvent)
            throw new ArgumentException("Choose a current game event.", nameof(source));
        XElement replacement = XElement.Parse(text);
        if (replacement.Name != "GameEvent")
            throw new InvalidDataException("Enter one GameEvent element.");
        XmlSchemaSet schemas = EventScriptCatalog.LoadSchemas(ContentRootPath);
        using StringReader document = new StringReader("<GameEvents>\n" + text + "\n</GameEvents>");
        GameEvent[] definitions = (GameEvent[])
            new GameSerializer(
                typeof(GameEvent[]),
                new GameSerializerSettings { RootName = "GameEvents", Schemas = schemas }
            ).Deserialize(document);
        GameEventCommands.ValidateDefinition(definitions.Single());
        string identity = replacement.Element("InstanceID")?.Value;
        if (
            GetCatalogs()
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Element != source.Element)
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element))
                .Contains(identity, StringComparer.Ordinal)
        )
            throw new InvalidDataException("ID already in use.");
        prepareLayout?.Invoke(replacement);
        using (BeginEdit("Edit event"))
            return source.Catalog.Replace(source, replacement);
    }

    /// <summary>
    /// Rejects a catalog from another project or a discarded document revision.
    /// </summary>
    /// <param name="catalog">The catalog to edit.</param>
    private void RequireOwnedCatalog(ContentPackEditorCatalog catalog)
    {
        if (catalog == null)
            throw new ArgumentNullException(nameof(catalog));
        RequireOwnedDocument(catalog.Document);
        if (!GetCatalogs().Contains(catalog))
            throw new ArgumentException("Choose a current object.", nameof(catalog));
    }

    /// <summary>
    /// Rejects detached or stale record handles before they can overwrite restored documents.
    /// </summary>
    /// <param name="record">The record to edit.</param>
    internal void RequireOwnedRecord(ContentPackEditorRecord record)
    {
        if (record == null)
            throw new ArgumentNullException(nameof(record));
        RequireOwnedCatalog(record.Catalog);
        if (record.Element.Document != record.Catalog.DocumentRecord.Element.Document)
            throw new ArgumentException("Choose a current object.", nameof(record));
    }

    /// <summary>
    /// Removes one owned definition as a single reversible edit.
    /// </summary>
    /// <param name="record">The attached definition to remove.</param>
    public void RemoveRecord(ContentPackEditorRecord record)
    {
        RequireOwnedRecord(record);
        if (
            record.Kind == nameof(FactionTheme)
            && FactionThemes.IsNeutral(record.Element.Element("FactionInstanceID")?.Value)
        )
            throw new InvalidOperationException("A game pack must have a Neutral theme.");
        if (record.Kind == "Faction")
        {
            RemoveFaction(record);
            return;
        }
        using (BeginEdit("Delete " + record.Name))
            record.Catalog.Remove(record);
    }

    /// <summary>
    /// Unregisters a faction and removes only XML documents not referenced by other definitions.
    /// </summary>
    /// <param name="record">The faction's gameplay entry or declaration.</param>
    private void RemoveFaction(ContentPackEditorRecord record)
    {
        if (
            record.Element != record.Catalog.DocumentRecord.Element
            && record.Catalog.Records.Count > 1
        )
        {
            using (BeginEdit("Delete " + record.Name))
                record.Catalog.Remove(record);
            return;
        }
        ContentPackEditorCatalog manifest = GetCatalogs()
            .Single(catalog => catalog.Document.Address == _packDefinitionAddress);
        ContentPackEditorCatalog[] declarations = GetCatalogs()
            .Where(catalog =>
                catalog.DocumentRecord.Kind == "Faction"
                && catalog.DocumentRecord.Element.Element("FactionDataPath") != null
            )
            .ToArray();
        ContentPackEditorCatalog[] removed = declarations
            .Where(catalog =>
                catalog.Document.Address == record.Catalog.Document.Address
                || "Pack/"
                    + catalog
                        .DocumentRecord.Element.Element("FactionDataPath")
                        .Value.Replace('\\', '/')
                    == record.Catalog.Document.Address
            )
            .ToArray();
        if (removed.Length == 0)
        {
            if (record.Element == record.Catalog.DocumentRecord.Element)
                throw new InvalidOperationException("This faction is not registered in the pack.");
            using (BeginEdit("Delete " + record.Name))
                record.Catalog.Remove(record);
            return;
        }
        XDocument xml = XDocument.Parse(manifest.Document.Text);
        HashSet<string> removedFactionIDs = removed
            .SelectMany(declaration =>
                GetCatalogs()
                    .Where(catalog =>
                        catalog.Document.Address
                        == "Pack/"
                            + declaration
                                .DocumentRecord.Element.Element("FactionDataPath")
                                ?.Value.Replace('\\', '/')
                    )
            )
            .SelectMany(catalog => catalog.Records)
            .Where(faction => faction.Kind == "Faction")
            .Select(faction => faction.ID)
            .Concat(removed.Select(declaration => declaration.DocumentRecord.ID))
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> removedThemeAddresses = GetCatalogs()
            .Where(catalog =>
                catalog.Records.Count > 0
                && catalog.Records.All(theme =>
                    theme.Kind == nameof(FactionTheme)
                    && removedFactionIDs.Contains(theme.Element.Element("FactionInstanceID")?.Value)
                )
            )
            .Select(catalog => catalog.Document.Address)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> retained = declarations
            .Except(removed)
            .SelectMany(GetReferencedDocumentAddresses)
            .Concat(GetReferencedDocumentAddresses(manifest).Except(removedThemeAddresses))
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> removedAddresses = removed
            .SelectMany(GetReferencedDocumentAddresses)
            .Concat(removedThemeAddresses)
            .Where(address => !retained.Contains(address))
            .ToHashSet(StringComparer.Ordinal);
        ContentPackEditorRecord[] removedReports = GetCatalogs()
            .Where(catalog =>
                catalog.Document.Address
                == "Pack/" + Definition.MessageDefinitionsPath?.Replace('\\', '/')
            )
            .SelectMany(catalog => catalog.Records)
            .Where(report =>
                ContentEditorMissionReport.IsEspionageReport(report)
                && removedFactionIDs.Contains(ContentEditorMissionReport.GetFactionID(report))
            )
            .ToArray();
        using (BeginEdit("Delete " + record.Name))
        {
            if (GetInitialScenario(out var roster) is { } initial)
                SetInitialRoster(initial, roster.Where(id => !removedFactionIDs.Contains(id)));
            else if (GetDraftScenario() is { } draft)
            {
                var scenario = draft.DocumentRecord.Element;
                var playable = scenario.Elements("PlayableFactionIDs").Elements("FactionID");
                playable.Where(item => removedFactionIDs.Contains(item.Value)).Remove();
                if (removedFactionIDs.Contains((string)scenario.Element("DefaultPlayerFactionID")))
                    scenario.SetElementValue(
                        "DefaultPlayerFactionID",
                        playable.FirstOrDefault()?.Value
                    );
                draft.Commit();
            }
            foreach (ContentPackEditorRecord report in removedReports)
                report.Catalog.Remove(report);
            xml.Root.Element("FactionPaths")
                ?.Elements()
                .Where(path =>
                    removed.Any(catalog =>
                        catalog.Document.Address == "Pack/" + path.Value.Replace('\\', '/')
                    )
                )
                .Remove();
            xml.Root.Element("ThemePaths")
                ?.Elements("Path")
                .Where(path => removedAddresses.Contains("Pack/" + path.Value.Replace('\\', '/')))
                .Remove();
            if (
                !removedAddresses.Contains(record.Catalog.Document.Address)
                && record.Element != record.Catalog.DocumentRecord.Element
            )
                record.Catalog.Remove(record);
            foreach (
                ContentPackEditorDocument document in Documents.Where(document =>
                    removedAddresses.Contains(document.Address)
                )
            )
                document.RestoreText(null);
            manifest.Document.SetText(xml.ToString());
        }
        catalogs = null;
        RefreshDefinition();
    }

    /// <summary>
    /// Enumerates a declaration and its referenced files while leaving faction registration explicit.
    /// </summary>
    /// <param name="catalog">The pack or faction declaration.</param>
    /// <returns>The normalized content addresses referenced by the declaration.</returns>
    private static IEnumerable<string> GetReferencedDocumentAddresses(
        ContentPackEditorCatalog catalog
    )
    {
        yield return catalog.Document.Address;
        foreach (
            XElement path in catalog
                .DocumentRecord.Element.Elements()
                .Where(element => element.Name.LocalName != "FactionPaths")
                .SelectMany(element => element.DescendantsAndSelf())
                .Where(element =>
                    !element.HasElements
                    && element.Name.LocalName.EndsWith("Path", StringComparison.Ordinal)
                )
        )
        {
            string value = path.Value.Replace('\\', '/');
            if (!string.IsNullOrWhiteSpace(value))
                yield return value.StartsWith("Pack/", StringComparison.Ordinal)
                || value.StartsWith("Application/", StringComparison.Ordinal)
                    ? value
                    : "Pack/" + value;
        }
    }

    /// <summary>
    /// Rejects an edit directed at another open project's document.
    /// </summary>
    /// <param name="document">The document to verify.</param>
    private void RequireOwnedDocument(ContentPackEditorDocument document)
    {
        VerifyWorkingFolder(ContentRootPath, PackRootPath);
        if (!documents.Contains(document) || document.IsRemoved)
            throw new ArgumentException(
                "The edited field is not part of this project.",
                nameof(document)
            );
    }

    /// <summary>
    /// Links the application-default rules document only when the author edits its local override.
    /// </summary>
    /// <param name="document">The edited document.</param>
    private void LinkRulesOverride(ContentPackEditorDocument document)
    {
        if (
            !document.IsDirty
            || document.Address != "Pack/Shared/Data/game-config.xml"
            || !document.IsApplicationRulesOverride
        )
            return;
        ContentPackEditorDocument manifest = documents.Single(candidate =>
            candidate.Address == _packDefinitionAddress
        );
        XDocument xml = XDocument.Parse(manifest.Text);
        if (document.InheritsAll)
        {
            if (xml.Root.Element("GameConfigPath")?.Value == "Shared/Data/game-config.xml")
            {
                xml.Root.Element("GameConfigPath").Remove();
                manifest.SetText(xml.ToString());
            }
            return;
        }
        if (!string.IsNullOrWhiteSpace(xml.Root.Element("GameConfigPath")?.Value))
            return;
        xml.Root.SetElementValue("GameConfigPath", "Shared/Data/game-config.xml");
        manifest.SetText(xml.ToString());
    }

    /// <summary>
    /// Opens the pack's catalogs as named-record editors, including inherited data.
    /// </summary>
    /// <returns>The catalogs ordered by editor category and faction.</returns>
    public IReadOnlyList<ContentPackEditorCatalog> GetCatalogs()
    {
        return catalogs ??= CreateCatalogs();
    }

    /// <summary>
    /// Keeps unregistered inherited faction files out of the effective authoring catalogs.
    /// </summary>
    /// <returns>The active catalogs ordered by category and faction.</returns>
    private IReadOnlyList<ContentPackEditorCatalog> CreateCatalogs()
    {
        ContentPackEditorCatalog[] all = documents
            .Where(document => !document.IsRemoved)
            .Select(document => new ContentPackEditorCatalog(document))
            .ToArray();
        ContentPackEditorCatalog[] declarations = all.Where(catalog =>
                catalog.DocumentRecord.Kind == "Faction"
                && catalog.DocumentRecord.Element.Element("FactionDataPath") != null
            )
            .ToArray();
        HashSet<string> registered = Definition
            .FactionPaths.Select(path => "Pack/" + path.Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> active = declarations
            .Where(catalog => registered.Contains(catalog.Document.Address))
            .Concat(all.Where(catalog => catalog.Document.Address == _packDefinitionAddress))
            .SelectMany(GetReferencedDocumentAddresses)
            .ToHashSet(StringComparer.Ordinal);
        HashSet<string> inactive = declarations
            .SelectMany(GetReferencedDocumentAddresses)
            .Where(address => !active.Contains(address))
            .ToHashSet(StringComparer.Ordinal);
        return all.Where(catalog =>
                !inactive.Contains(catalog.Document.Address)
                && (
                    !declarations.Contains(catalog) || registered.Contains(catalog.Document.Address)
                )
            )
            .OrderBy(catalog => catalog.Name, StringComparer.Ordinal)
            .ThenBy(catalog => catalog.Faction, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Creates a named entry without colliding with identities elsewhere in the working pack.
    /// </summary>
    /// <param name="source">The project-owned entry to use as a template.</param>
    /// <returns>The new editable entry.</returns>
    public ContentPackEditorRecord DuplicateRecord(ContentPackEditorRecord source)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        RequireOwnedRecord(source);
        if (source.Kind == "Faction")
            throw new InvalidOperationException("Use Add faction to create a faction.");
        HashSet<string> identities = new HashSet<string>(
            GetCatalogs()
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                )
                .SelectMany(record => ContentPackEditorCatalog.GetIdentityValues(record.Element)),
            StringComparer.Ordinal
        );
        using (BeginEdit("Duplicate " + source.Name))
            return source.Catalog.Duplicate(source, identities);
    }

    /// <summary>
    /// Creates a project from a selected pack and its resolver.
    /// </summary>
    /// <param name="resolver">The selected pack's layered resolver.</param>
    /// <param name="definition">The selected pack definition.</param>
    /// <param name="documents">The already resolved editable documents.</param>
    /// <param name="modRoot">The authored project's root for a mod.</param>
    /// <param name="mod">The mod's independent identity, when present.</param>
    /// <param name="modManifest">The observed package manifest for an editable mod.</param>
    internal ContentPackEditorProject(
        ContentFileResolver resolver,
        ContentPackDefinition definition,
        IEnumerable<ContentPackEditorDocument> documents,
        string modRoot = null,
        ContentModDefinition mod = null,
        ContentPackEditorDocument modManifest = null
    )
    {
        PackRoots = resolver.PackRootPaths;
        Dependencies = new ContentModBindings(resolver.Mods, mod?.ID);
        ContentRootPath = resolver.ContentRootPath;
        ProjectRootPath = modRoot == null ? resolver.PackRootPath : Path.GetFullPath(modRoot);
        FilePathComparer = ContentEditorPaths.GetFilePathComparer(ProjectRootPath);
        PackRootPath =
            mod == null ? ProjectRootPath : Path.Combine(ProjectRootPath, "Content", "Pack");
        Mod = mod;
        ModManifest = modManifest;
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        this.documents = documents.ToList();
        if (modManifest != null)
            this.documents.Add(modManifest);
        history = new ContentPackEditorHistory(this.documents, FilePathComparer);
    }

    /// <summary>
    /// Retains the session's dependency choices only for the same preview pack and release.
    /// </summary>
    /// <param name="preview">The proposed preview pack.</param>
    /// <returns>The existing bindings or null for a new preview.</returns>
    internal ContentModBindings GetDependencies(ContentPackDefinition preview) =>
        preview.ID == Definition.ID && preview.Version == Definition.Version ? Dependencies : null;

    /// <summary>
    /// Checks the actual working folders resolved for this session, including indirect dependencies.
    /// </summary>
    /// <param name="folder">The folder selected for deletion.</param>
    /// <returns>Whether deleting the folder would remove a dependency in use.</returns>
    internal bool UsesDependencyFolder(string folder)
    {
        string root = ContentFileResolver.ResolveProjectsRootPath(ContentRootPath);
        return Dependencies.Projects.Values.Any(name =>
            ContentEditorPaths.Contains(folder, Path.Combine(root, name))
        );
    }

    /// <summary>
    /// Lists the exact game packs required by this release, excluding preview-only content.
    /// </summary>
    /// <returns>Resolved pack identities from the direct base through its ancestors.</returns>
    internal ContentPackDependency[] GetRequiredPacks() =>
        Mod?.SupportsAllPacks == true
            ? Array.Empty<ContentPackDependency>()
            : ContentPackLoader.DescribePackRoots(PackRoots.Skip(Mod == null ? 1 : 0));

    /// <summary>
    /// Protects the open project's complete inheritance chain from package replacement.
    /// </summary>
    /// <returns>The native content identities whose files are in use.</returns>
    internal string[] GetProtectedContentIDs()
    {
        // The package manager controls installed files only. Projects are protected separately by path.
        var installed = Dependencies.Versions.Keys.Except(
            Dependencies.Projects.Keys,
            StringComparer.Ordinal
        );
        if (
            Mod != null
            && !ContentEditorPaths.Contains(
                ContentFileResolver.ResolveProjectsRootPath(ContentRootPath),
                ProjectRootPath
            )
        )
            installed = installed.Append(Mod.ID);
        var parents = ContentPackLoader.DescribePackRoots(PackRoots.Skip(Mod == null ? 1 : 0));
        var packs = parents.Select(parent => parent.ID);
        if (Mod == null)
            packs = packs.Prepend(Definition.ID);
        return packs.Concat(installed).ToArray();
    }

    /// <summary>
    /// Opens the project's own content scope and its installed baseline.
    /// </summary>
    /// <param name="definition">An edited pack definition to resolve while saving.</param>
    /// <returns>The asset and document resolver.</returns>
    internal ContentFileResolver CreateResolver(ContentPackDefinition definition = null) =>
        Mod == null
            ? ContentPackLoader.CreateFolderResolver(
                ContentRootPath,
                PackRootPath,
                definition ?? Definition
            )
            : ContentPackLoader.CreateModFolderResolver(
                ContentRootPath,
                ProjectRootPath,
                Mod,
                Definition.ID,
                Definition.Version,
                dependencies: Dependencies
            );

    /// <summary>
    /// Identifies managed pack and application data directories that authoring must preserve.
    /// </summary>
    /// <param name="contentRootPath">The installed content root.</param>
    /// <param name="folder">The proposed project folder.</param>
    /// <returns>Whether the folder overlaps installed content.</returns>
    internal static bool IsInstalledPath(string contentRootPath, string folder)
    {
        string root = Path.GetFullPath(contentRootPath);
        string target = Path.GetFullPath(folder)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string name in new[] { "Packs", "Application" })
        {
            string protectedRoot = Path.Combine(root, name);
            if (
                string.Equals(target, protectedRoot, StringComparison.OrdinalIgnoreCase)
                || target.StartsWith(
                    protectedRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return true;
        }
        return string.Equals(
            target,
            root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase
        );
    }

    /// <summary>
    /// Prevents a working project from modifying installed pack or application content.
    /// </summary>
    /// <param name="contentRootPath">The installed content root.</param>
    /// <param name="folder">The proposed project folder.</param>
    internal static void VerifyWorkingFolder(string contentRootPath, string folder)
    {
        if (IsInstalledPath(contentRootPath, folder))
            throw new IOException(
                "Installed content is read-only. Create a project in your own folder."
            );
    }

    /// <summary>
    /// Accepts a persisted manifest and an optional replacement document collection.
    /// </summary>
    /// <param name="definition">The manifest written successfully.</param>
    /// <param name="packRoots">The resolved pack chain used for the saved documents.</param>
    /// <param name="refreshedDocuments">Resolved documents when inheritance changed, otherwise null.</param>
    internal void AcceptSave(
        ContentPackDefinition definition,
        IReadOnlyList<string> packRoots,
        IReadOnlyList<ContentPackEditorDocument> refreshedDocuments
    )
    {
        history.AcceptSave();
        Definition = definition;
        PackRoots = packRoots;
        if (refreshedDocuments == null)
            return;
        history.Dispose();
        documents = refreshedDocuments.ToList();
        catalogs = null;
        history = new ContentPackEditorHistory(documents, FilePathComparer);
    }

    /// <summary>
    /// Updates the migrated manifest while retaining the editor's other live catalogs.
    /// </summary>
    /// <param name="manifest">The working pack manifest.</param>
    /// <param name="text">The migrated effective XML.</param>
    internal void SetMigratedManifestText(ContentPackEditorDocument manifest, string text)
    {
        manifest.SetText(text);
        if (catalogs != null)
            catalogs = catalogs
                .Select(catalog =>
                    catalog.Document == manifest ? new ContentPackEditorCatalog(manifest) : catalog
                )
                .ToArray();
    }
}
