using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Rebellion.Game;
using Rebellion.Game.Messages;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using UnityEngine;

/// <summary>
/// Applies semantic authoring requests while keeping project mutations out of Unity views.
/// </summary>
public sealed class ContentPackEditorWorkspaceController : IDisposable
{
    private readonly ContentPackEditorView view;
    private readonly ContentPackEditorSession session = new ContentPackEditorSession();
    private ContentAssets assets;

    public ContentPackEditorProject Project => session.Project;
    internal bool IsEditingCapitalShip => session.Selection.Record?.Kind == nameof(CapitalShip);

    /// <summary>
    /// Connects the workspace's semantic editing requests to their application owner.
    /// </summary>
    /// <param name="view">The authored workspace presentation.</param>
    public ContentPackEditorWorkspaceController(ContentPackEditorView view)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        view.DuplicateRequested += DuplicateRecord;
        view.AddUnitRequested += AddUnit;
        view.AddTraitRequested += AddTrait;
        view.AddEventRequested += AddEvent;
        view.AddFactionRequested += AddFaction;
        view.AddSectorRequested += AddSector;
        view.AddPlanetRequested += AddPlanet;
        view.AddMessageRequested += AddMessage;
        view.MissionReportOverrideRequested += SetMissionReportOverride;
        view.AddNamePoolRequested += AddNamePool;
        view.RemoveMessageRequested += RemoveMessage;
        view.ClearFieldsRequested += ClearFields;
        view.DeleteRequested += DeleteRecord;
        view.XmlSubmitted += ApplyXml;
        view.FieldSubmitted += ApplyField;
        view.AudioClipRemovalRequested += RemoveAudioClip;
        view.ArtworkPlacementSubmitted += ApplyArtworkPlacement;
        view.FieldValidationRequested += ValidateField;
        view.SectionInheritanceResetRequested += ResetSectionInheritance;
        view.CollectionAddRequested += AddCollectionEntry;
        view.ShipComponentAddRequested += AddShipComponent;
        view.ShipComponentRemoveRequested += RemoveShipComponent;
        view.ShipComponentMoved += MoveShipComponent;
        view.ShipBoundsSubmitted += SetShipBounds;
        view.HardpointArcSubmitted += SetHardpointFiringArc;
        view.CollectionRemoveRequested += RemoveCollectionEntry;
        view.TraitModifierTypeRequested += SetTraitModifierType;
        view.CollectionQuantitiesSubmitted += ApplyCollectionQuantities;
        view.MapEditStarted += session.BeginMapEdit;
        view.MapMoved += MoveRecord;
        view.MapEditEnded += session.EndMapEdit;
        view.SelectionRequested += SelectRecord;
        view.SectionRequested += SelectSection;
        view.ValidationIssueRequested += ShowValidationIssue;
    }

    /// <summary>
    /// Presents a newly resolved workspace before replacing the controller's active project.
    /// </summary>
    /// <param name="project">The working content.</param>
    /// <param name="contentAssets">The assets whose lifetime is owned by the application.</param>
    public void RenderProject(ContentPackEditorProject project, ContentAssets contentAssets)
    {
        ContentPackEditorProject previousProject = session.Project;
        ContentPackEditorSelection previousSelection = session.Selection;
        session.Open(project);
        try
        {
            view.RenderProject(project, contentAssets);
        }
        catch
        {
            session.Restore(previousProject, previousSelection);
            if (project != previousProject)
                project.Dispose();
            throw;
        }
        assets = contentAssets;
        if (previousProject != project)
            previousProject?.Dispose();
    }

    /// <summary>
    /// Releases bindings to a closed project without disposing application-owned media.
    /// </summary>
    public void ClearProject()
    {
        view.ClearProject();
        session.Dispose();
        assets = null;
    }

    /// <summary>
    /// Ends continuous gestures before restoring the project's last saved settings and artwork.
    /// </summary>
    /// <param name="keepArtworkOnDisk">Whether to keep the artwork files already on disk.</param>
    public void DiscardChanges(bool keepArtworkOnDisk = false)
    {
        session.EndMapEdit();
        Project?.DiscardChanges(keepArtworkOnDisk);
    }

    /// <summary>
    /// Opens a selected image for framing and updates the publishing draft only on confirmation.
    /// </summary>
    /// <param name="selection">The pending image path, or null on dismissal.</param>
    /// <param name="rememberSource">Records the import location after the icon is saved.</param>
    /// <returns>Completion of the picker and presentation of any selected image.</returns>
    internal async Task CropPublishingIconAsync(
        Task<string> selection,
        Action<string> rememberSource
    )
    {
        string path = await selection;
        if (string.IsNullOrEmpty(path))
            return;
        view.Publishing.ShowIconCrop(
            path,
            bytes =>
            {
                string iconPath = ContentEditorPublishingStorage.SaveIcon(Project, bytes);
                view.Publishing.SetIcon(iconPath, bytes);
                view.Publishing.ShowStatus(string.Empty);
                rememberSource(path);
            }
        );
    }

    /// <summary>
    /// Computes an integer layout off-thread and commits only a complete result as one undoable edit.
    /// </summary>
    /// <param name="layout">The captured record positions and rendered footprints.</param>
    /// <param name="cancellationToken">Cancellation before any authored coordinates are changed.</param>
    /// <returns>The number of moved map records.</returns>
    public async Task<int> ArrangeMapAsync(
        ContentEditorMapLayout layout,
        CancellationToken cancellationToken = default
    )
    {
        if (layout == null)
            throw new ArgumentNullException(nameof(layout));
        ContentPackEditorProject current =
            Project ?? throw new InvalidOperationException("Open a project first.");
        Vector2Int[] positions = await Task.Run(
            () =>
                RectangleLayout.Arrange(
                    layout.Items,
                    layout.Bounds,
                    layout.Gap,
                    layout.CoordinateScale,
                    cancellationToken
                ),
            cancellationToken
        );
        cancellationToken.ThrowIfCancellationRequested();
        if (Project != current)
            throw new OperationCanceledException("The map workspace was replaced.");
        Vector2Int[] authoredPositions = positions
            .Select(position => new Vector2Int(
                checked(position.x + layout.Origin.x),
                checked(position.y + layout.Origin.y)
            ))
            .ToArray();
        for (int i = 0; i < layout.Records.Count; i++)
        {
            ContentPackEditorRecord record = layout.Records[i];
            current.RequireOwnedRecord(record);
            if (
                (long)record.X - layout.Origin.x != layout.Items[i].Position.x
                || (long)record.Y - layout.Origin.y != layout.Items[i].Position.y
            )
                throw new ArgumentException("The map changed. Try arranging it again.");
        }
        var placements = layout
            .Records.Select(
                (record, i) => (Record: record, Position: authoredPositions[i], Index: i)
            )
            .Where(item => positions[item.Index] != layout.Items[item.Index].Position)
            .Select(item => (item.Record, item.Position.x, item.Position.y))
            .ToArray();
        int moved = placements.Length;
        using (current.BeginEdit("Auto arrange map"))
            current.Move(placements);
        if (moved > 0)
            view.ShowArrangedMap();
        return moved;
    }

    /// <summary>
    /// Removes the active section's setting overrides and rebinds its inherited values.
    /// </summary>
    /// <param name="fields">The project-owned settings displayed by the active section.</param>
    private void ResetSectionInheritance(IReadOnlyList<ContentPackEditorField> fields)
    {
        Project.ResetFieldsToInherited(fields);
        view.RenderProject(Project, assets);
    }

    /// <summary>
    /// Applies one scalar or collection edit through the validated project boundary.
    /// </summary>
    /// <param name="field">The authored member.</param>
    /// <param name="values">The complete proposed values.</param>
    private void ApplyField(ContentPackEditorField field, IReadOnlyList<string> values)
    {
        if (field.IsList)
            Project.SetFieldValues(field, values);
        else
            Project.SetField(field, values.Single());
    }

    /// <summary>
    /// Removes only the selected audio entry through the project's undoable mutation boundary.
    /// </summary>
    /// <param name="field">The list owning the selected audio file.</param>
    /// <param name="index">The selected stored entry index.</param>
    private void RemoveAudioClip(ContentPackEditorField field, int index)
    {
        Project.RemoveAudioClip(field, index);
        view.StopAudioPreview();
    }

    /// <summary>
    /// Applies every coordinate changed by one artwork drag as a single reversible edit.
    /// </summary>
    /// <param name="changes">The distinct authored source-coordinate replacements.</param>
    internal void ApplyArtworkPlacement(IReadOnlyList<ContentEditorArtworkPlacementChange> changes)
    {
        if (changes == null)
            throw new ArgumentNullException(nameof(changes));
        if (changes.Count == 0)
            return;

        ContentPackEditorProject current =
            Project ?? throw new InvalidOperationException("Open a project first.");
        using (current.BeginEdit("Move interface artwork"))
        {
            foreach (ContentEditorArtworkPlacementChange change in changes)
                current.SetField(change.Field, change.Value.ToString(CultureInfo.InvariantCulture));
        }
        view.RefreshInspector();
    }

    /// <summary>
    /// Adds an independent setup entry through project history.
    /// </summary>
    /// <param name="collection">The destination collection.</param>
    /// <param name="entry">The new collection entry.</param>
    private void AddCollectionEntry(ContentPackEditorCollection collection, XElement entry)
    {
        Project.AddCollectionEntry(collection, entry);
        view.RefreshInspector();
    }

    /// <summary>
    /// Adds a component through project history before the form selects it.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="kind">The selected component type.</param>
    /// <param name="position">The selected position on the hull, when available.</param>
    /// <param name="facing">The initial bearing for a hardpoint.</param>
    /// <returns>The installed component.</returns>
    private XElement AddShipComponent(
        ContentPackEditorRecord record,
        string kind,
        System.Numerics.Vector3? position,
        float facing
    ) => Project.AddShipComponent(record, kind, position, facing);

    /// <summary>
    /// Removes a component through project history.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="component">The component to remove.</param>
    private void RemoveShipComponent(ContentPackEditorRecord record, XElement component) =>
        Project.RemoveShipComponent(record, component);

    /// <summary>
    /// Commits the authored component placement through project history.
    /// </summary>
    /// <param name="record">The record being edited.</param>
    /// <param name="component">The component being edited.</param>
    /// <param name="position">The placement in authored ship coordinates.</param>
    /// <param name="attachment">The new model node when changing attachment.</param>
    private void MoveShipComponent(
        ContentPackEditorRecord record,
        XElement component,
        System.Numerics.Vector3? position,
        string attachment
    )
    {
        Project.MoveShipComponent(record, component, position, attachment);
        view.RefreshInspector();
    }

    /// <summary>
    /// Saves the box and refreshes the inspector after the completed edit.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="component">The installed part, or null for hull bounds.</param>
    /// <param name="bounds">The authored box, or null to clear it.</param>
    private void SetShipBounds(
        ContentPackEditorRecord record,
        XElement component,
        ComponentBounds bounds
    )
    {
        Project.SetShipBounds(record, component, bounds);
        view.RefreshInspector();
    }

    /// <summary>
    /// Writes an arc edit through project history and refreshes the tools.
    /// </summary>
    /// <param name="record">The ship being edited.</param>
    /// <param name="mount">The edited hardpoint.</param>
    /// <param name="coverage">The new coverage, or null to restore the default.</param>
    private void SetHardpointFiringArc(
        ContentPackEditorRecord record,
        XElement mount,
        IReadOnlyList<FiringArcSector> coverage
    )
    {
        Project.SetHardpointFiringArc(record, mount, coverage);
        view.RefreshInspector();
    }

    /// <summary>
    /// Changes a trait modifier's operation through project history and refreshes its value control.
    /// </summary>
    /// <param name="record">The owning trait.</param>
    /// <param name="modifier">The selected modifier row.</param>
    /// <param name="percentage">Whether the row applies a percentage.</param>
    private void SetTraitModifierType(
        ContentPackEditorRecord record,
        XElement modifier,
        bool percentage
    )
    {
        Project.SetTraitModifierType(record, modifier, percentage);
        view.RefreshInspector();
    }

    /// <summary>
    /// Deletes one setup entry through project history.
    /// </summary>
    /// <param name="collection">The owning collection.</param>
    /// <param name="index">The selected entry.</param>
    private void RemoveCollectionEntry(ContentPackEditorCollection collection, int index)
    {
        Project.RemoveCollectionEntry(collection, index);
        view.RefreshInspector();
    }

    /// <summary>
    /// Applies selected unit quantities without rewriting unaffected entries.
    /// </summary>
    /// <param name="collection">The unit collection.</param>
    /// <param name="values">The selected types and quantities.</param>
    private void ApplyCollectionQuantities(
        ContentPackEditorCollection collection,
        IReadOnlyDictionary<string, int> values
    )
    {
        Project.SetCollectionQuantities(collection, values);
        view.RefreshInspector();
    }

    /// <summary>
    /// Validates unchanged fields without committing another history entry.
    /// </summary>
    /// <param name="field">The field whose form is being left.</param>
    private void ValidateField(ContentPackEditorField field) => Project.ValidateField(field);

    /// <summary>
    /// Resolves a validation target against the current project, including for staged copies.
    /// </summary>
    /// <param name="issue">The failure and its authoring location.</param>
    private void ShowValidationIssue(ContentEditorValidationIssue issue)
    {
        if (issue.DocumentAddress == null)
            return;
        ContentPackEditorCatalog catalog = Project
            ?.GetCatalogs()
            .FirstOrDefault(item => item.Document.Address == issue.DocumentAddress);
        ContentPackEditorField source = issue.Field;
        if (issue.EventRecordKey != null)
        {
            ContentPackEditorRecord eventRecord = catalog?.Records.FirstOrDefault(record =>
                record.Key == issue.EventRecordKey
            );
            if (eventRecord != null)
                view.ShowUnconnectedEvent(eventRecord);
            return;
        }
        if (catalog != null && source == null)
        {
            view.ShowValidationDocument(catalog, issue.Section, issue.XmlLocation);
            return;
        }
        ContentPackEditorRecord record = catalog
            ?.Records.SelectMany(record => new[] { record }.Concat(record.Planets))
            .FirstOrDefault(record => source != null && record.Key == source.Record.Key);
        ContentPackEditorField field =
            record == null ? null : ResolveValidationField(record, source);
        if (field == null)
        {
            view.RenderStatus(
                "That content changed after validation. Validate the pack again.",
                true,
                view.RequestPackValidation,
                "Validate again"
            );
            return;
        }
        view.ShowField(field, issue.FieldError, issue.MediaAddress);
    }

    /// <summary>
    /// Resolves a validation field from the live project or the unchanged XML of a snapshot.
    /// </summary>
    /// <param name="record">The current record that owns the setting.</param>
    /// <param name="source">The field reported by validation.</param>
    /// <returns>The current editable field if its location can be resolved.</returns>
    private static ContentPackEditorField ResolveValidationField(
        ContentPackEditorRecord record,
        ContentPackEditorField source
    )
    {
        if (record.Element == source.Record.Element)
            return source;
        if (source.IsRecording)
            return new ContentPackEditorField(
                record,
                source.Value,
                source.Group,
                source.Caption,
                source.RecordingGroup
            );

        if (record.Kind == nameof(GameGenerationConfig))
        {
            if (
                source.Container == null
                || !XNode.DeepEquals(record.Element, source.Record.Element)
            )
                return null;
            XElement owner = ContentEditorXmlScope.FindInCopy(
                source.Container,
                record.Element.Document
            );
            return record
                .GetFields(owner)
                .FirstOrDefault(candidate =>
                    candidate.Container == owner
                    && candidate.MemberName == source.MemberName
                    && candidate.XmlAttributeName == source.XmlAttributeName
                );
        }
        return record
            .GetFields()
            .FirstOrDefault(candidate =>
                candidate.Name == source.Name
                && candidate.MemberName == source.MemberName
                && candidate.XmlAttributeName == source.XmlAttributeName
                && candidate.SectionPath.SequenceEqual(source.SectionPath)
            );
    }

    /// <summary>
    /// Records a requested selection before rendering its derived inspector state.
    /// </summary>
    /// <param name="record">The requested definition.</param>
    /// <param name="page">Its logical navigation page.</param>
    /// <param name="sector">The requested map context.</param>
    /// <param name="tab">The requested tab, or null to use the ordinary selection rules.</param>
    private void SelectRecord(
        ContentPackEditorRecord record,
        ContentEditorTreeNode page,
        ContentPackEditorRecord sector,
        string tab
    )
    {
        string typeID =
            (string)record?.Element.Element("TypeID")
            ?? (string)record?.Element.Attribute("TypeID");
        if (typeID != null)
        {
            try
            {
                record.Catalog.ValidateAuthoredTypeIDs(typeID);
            }
            catch (InvalidDataException exception)
            {
                view.RenderValidationIssue(ContentEditorValidationIssue.FromException(exception));
                return;
            }
        }
        session.Select(record, page, sector);
        if (tab != null)
            session.SelectSection(tab);
        view.RenderSelection(session.Selection);
    }

    /// <summary>
    /// Records a requested inspector tab before updating the controls.
    /// </summary>
    /// <param name="section">The requested inspector tab.</param>
    private void SelectSection(string section)
    {
        session.SelectSection(section);
        view.RenderSection(section);
    }

    /// <summary>
    /// Applies a scoped XML draft and presents the resulting record at the same scope.
    /// </summary>
    /// <param name="scope">The block being edited.</param>
    /// <param name="text">The replacement XML.</param>
    /// <param name="scopeIndex">The visible scope to retain.</param>
    private void ApplyXml(ContentEditorXmlScope scope, string text, int scopeIndex)
    {
        ContentPackEditorRecord updated =
            scope?.Record.Kind == "GameEvent"
                ? Project.SetEventXml(
                    scope.Record,
                    text,
                    replacement => view.StoreAppliedEventLayout(scope.Record, replacement)
                )
                : Project.SetXml(scope, text);
        view.ShowAppliedXml(updated, scopeIndex, scope.IsAuthoredDocument);
        view.RenderDeprecatedFieldWarnings(
            ContentEditorPackValidator.GetDeprecatedFieldWarnings(Project, updated.Catalog.Document)
        );
    }

    /// <summary>
    /// Creates an independent copy through the project identity and history rules.
    /// </summary>
    /// <param name="record">The selected source definition.</param>
    private void DuplicateRecord(ContentPackEditorRecord record) =>
        view.ShowCreatedRecord(Project.DuplicateRecord(record));

    /// <summary>
    /// Creates a blank unit with the recruiting or manufacturing faction explicitly requested.
    /// </summary>
    /// <param name="catalog">The destination unit catalog.</param>
    /// <param name="factionInstanceID">The requested faction, or null for an unassigned unit.</param>
    private void AddUnit(ContentPackEditorCatalog catalog, string factionInstanceID) =>
        RevealCreatedRecord(Project.AddUnit(catalog, factionInstanceID));

    /// <summary>
    /// Creates a new trait without using another definition as a template.
    /// </summary>
    /// <param name="catalog">The destination trait catalog.</param>
    private void AddTrait(ContentPackEditorCatalog catalog) =>
        RevealCreatedRecord(Project.AddTrait(catalog));

    /// <summary>
    /// Creates an event draft through the normal project identity and history rules.
    /// </summary>
    /// <param name="catalog">The destination event catalog.</param>
    private void AddEvent(ContentPackEditorCatalog catalog) =>
        RevealCreatedRecord(Project.AddEvent(catalog));

    /// <summary>
    /// Requests explicit acknowledgement before adding an untested extra faction.
    /// </summary>
    private void AddFaction()
    {
        if (Project.GetFactionOptions().Count >= 2)
            view.ConfirmAdditionalFaction(CreateFaction);
        else
            CreateFaction();
    }

    /// <summary>
    /// Creates the faction after any required acknowledgement has completed.
    /// </summary>
    private void CreateFaction() => RevealCreatedRecord(Project.AddFaction());

    /// <summary>
    /// Creates a sector at the position selected by the map presentation.
    /// </summary>
    /// <param name="catalog">The galaxy catalog.</param>
    /// <param name="position">The requested galaxy coordinates.</param>
    private void AddSector(ContentPackEditorCatalog catalog, Vector2Int position) =>
        RevealCreatedRecord(Project.AddSector(catalog, position.x, position.y));

    /// <summary>
    /// Creates a planet in the explicitly requested sector.
    /// </summary>
    /// <param name="sector">The destination sector.</param>
    /// <param name="position">The requested absolute coordinates.</param>
    private void AddPlanet(ContentPackEditorRecord sector, Vector2Int position) =>
        RevealCreatedRecord(Project.AddPlanet(sector, position.x, position.y));

    /// <summary>
    /// Creates a faction message and focuses its title after the project is refreshed.
    /// </summary>
    /// <param name="faction">The recipient faction.</param>
    /// <param name="type">The requested message category.</param>
    private void AddMessage(ContentPackEditorRecord faction, MessageType type)
    {
        ContentPackEditorField title = Project.AddFactionMessage(faction, type);
        view.RenderProject(Project, assets);
        view.FocusField(title);
    }

    /// <summary>
    /// Changes the report used for a faction and refreshes the visible text editor.
    /// </summary>
    /// <param name="faction">The recipient faction.</param>
    /// <param name="report">The selected authored report.</param>
    /// <param name="customize">Whether to create a local copy or restore the shared report.</param>
    private void SetMissionReportOverride(
        ContentPackEditorRecord faction,
        ContentEditorMissionReport report,
        bool customize
    )
    {
        Project.SetMissionReportOverride(faction, report, customize);
        view.RenderProject(Project, assets);
    }

    /// <summary>
    /// Applies a grouped field clear before rebuilding the current inspector from its edited definitions.
    /// </summary>
    /// <param name="fields">The fields requested by the inspector.</param>
    private void ClearFields(IReadOnlyList<ContentPackEditorField> fields)
    {
        Project.ClearFields(fields);
        view.RenderProject(Project, assets);
    }

    /// <summary>
    /// Adds a ship-name pool and reveals its identifier in the current faction inspector.
    /// </summary>
    /// <param name="faction">The faction receiving the pool.</param>
    private void AddNamePool(ContentPackEditorRecord faction)
    {
        ContentPackEditorField id = Project.AddFactionNamePool(faction);
        view.RenderProject(Project, assets);
        view.FocusField(id);
    }

    /// <summary>
    /// Removes a confirmed message through the project's history boundary.
    /// </summary>
    /// <param name="title">The title identifying the message.</param>
    private void RemoveMessage(ContentPackEditorField title)
    {
        Project.RemoveFactionMessage(title);
        view.RenderProject(Project, assets);
        view.RenderStatus("Starting message deleted. Undo to restore it.", false);
    }

    /// <summary>
    /// Removes a definition through project-wide cleanup before selecting a remaining sibling.
    /// </summary>
    /// <param name="record">The confirmed definition to remove.</param>
    private void DeleteRecord(ContentPackEditorRecord record)
    {
        ContentPackEditorRecord parent = ContentPackEditorProjector.GetParentSector(record);
        Project.RemoveRecord(record);
        view.ShowRemovedRecord(record, parent);
    }

    /// <summary>
    /// Applies a map drag while the session owns its undo group.
    /// </summary>
    /// <param name="record">The moved definition.</param>
    /// <param name="position">Its requested absolute coordinates.</param>
    private void MoveRecord(ContentPackEditorRecord record, Vector2Int position)
    {
        Project.Move(record, position.x, position.y);
        view.RefreshProjectState();
    }

    /// <summary>
    /// Opens a newly authored definition with the session's general inspector tab selected.
    /// </summary>
    /// <param name="record">The definition just created.</param>
    private void RevealCreatedRecord(ContentPackEditorRecord record)
    {
        session.SelectSection("General");
        view.ShowCreatedRecord(record);
    }

    /// <summary>
    /// Removes subscriptions and closes gestures without owning the Unity view or its assets.
    /// </summary>
    public void Dispose()
    {
        view.DuplicateRequested -= DuplicateRecord;
        view.AddUnitRequested -= AddUnit;
        view.AddTraitRequested -= AddTrait;
        view.AddEventRequested -= AddEvent;
        view.AddFactionRequested -= AddFaction;
        view.AddSectorRequested -= AddSector;
        view.AddPlanetRequested -= AddPlanet;
        view.AddMessageRequested -= AddMessage;
        view.MissionReportOverrideRequested -= SetMissionReportOverride;
        view.AddNamePoolRequested -= AddNamePool;
        view.RemoveMessageRequested -= RemoveMessage;
        view.ClearFieldsRequested -= ClearFields;
        view.DeleteRequested -= DeleteRecord;
        view.XmlSubmitted -= ApplyXml;
        view.FieldSubmitted -= ApplyField;
        view.AudioClipRemovalRequested -= RemoveAudioClip;
        view.ArtworkPlacementSubmitted -= ApplyArtworkPlacement;
        view.FieldValidationRequested -= ValidateField;
        view.SectionInheritanceResetRequested -= ResetSectionInheritance;
        view.CollectionAddRequested -= AddCollectionEntry;
        view.ShipComponentAddRequested -= AddShipComponent;
        view.ShipComponentRemoveRequested -= RemoveShipComponent;
        view.ShipComponentMoved -= MoveShipComponent;
        view.ShipBoundsSubmitted -= SetShipBounds;
        view.HardpointArcSubmitted -= SetHardpointFiringArc;
        view.CollectionRemoveRequested -= RemoveCollectionEntry;
        view.TraitModifierTypeRequested -= SetTraitModifierType;
        view.CollectionQuantitiesSubmitted -= ApplyCollectionQuantities;
        view.MapEditStarted -= session.BeginMapEdit;
        view.MapMoved -= MoveRecord;
        view.MapEditEnded -= session.EndMapEdit;
        view.SelectionRequested -= SelectRecord;
        view.SectionRequested -= SelectSection;
        view.ValidationIssueRequested -= ShowValidationIssue;
        session.Dispose();
        assets = null;
    }
}
