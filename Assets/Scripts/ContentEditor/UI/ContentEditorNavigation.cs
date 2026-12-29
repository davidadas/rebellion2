using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;

/// <summary>
/// Builds and filters the content hierarchy without creating an intermediate document list.
/// </summary>
public sealed class ContentEditorNavigation
{
    private static readonly string[] _unitCategories =
    {
        "Buildings",
        "Officers",
        "Special forces",
        "Troops",
        "Capital ships",
        "Starfighters",
    };
    private readonly HashSet<string> expanded = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<ContentEditorTreeNode> roots = new List<ContentEditorTreeNode>();
    private readonly Dictionary<string, string> factionNames = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> factionCatalogIDs = new(StringComparer.Ordinal);
    private (ContentPackEditorCatalog Catalog, int Revision)[] renderedCatalogs;
    private bool presentationOnly;
    private FactionTheme[] messageThumbnailThemes = Array.Empty<FactionTheme>();

    /// <summary>
    /// Clears expansion state when changing projects.
    /// </summary>
    public void Reset()
    {
        expanded.Clear();
        roots.Clear();
        factionNames.Clear();
        factionCatalogIDs.Clear();
        messageThumbnailThemes = Array.Empty<FactionTheme>();
        renderedCatalogs = null;
    }

    /// <summary>
    /// Refreshes the hierarchy when a catalog or its authored XML changes.
    /// </summary>
    /// <param name="catalogs">The project's editable catalogs.</param>
    /// <param name="visualsOnly">Show only editable presentation settings for local mods.</param>
    public void Render(IReadOnlyList<ContentPackEditorCatalog> catalogs, bool visualsOnly = false)
    {
        if (
            presentationOnly == visualsOnly
            && catalogs.Count == renderedCatalogs?.Length
            && !catalogs
                .Where((catalog, index) => renderedCatalogs[index] != (catalog, catalog.Revision))
                .Any()
        )
            return;

        presentationOnly = visualsOnly;
        renderedCatalogs = null;
        roots.Clear();
        factionNames.Clear();
        factionCatalogIDs.Clear();
        foreach (
            ContentPackEditorRecord faction in catalogs
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == "Faction")
        )
        {
            string id = faction.Element.Element("InstanceID")?.Value;
            if (!string.IsNullOrWhiteSpace(id))
            {
                factionNames[id] = faction.Name;
                if (faction.Catalog.Faction != "Shared")
                    factionCatalogIDs[faction.Catalog.Faction] = id;
            }
        }
        RefreshMessageThumbnailThemes(catalogs);
        if (visualsOnly)
        {
            var settings = catalogs.Where(catalog => catalog.Document.IsModManifest).ToArray();
            if (settings.Length > 0)
                roots.Add(CreateCatalogGroup("category/Mod settings", "Mod settings", 0, settings));
        }
        else
            AddGameplayPages(catalogs);

        AddInterfacePages(catalogs);
        SortRows(roots);
        renderedCatalogs = catalogs.Select(catalog => (catalog, catalog.Revision)).ToArray();
    }

    /// <summary>
    /// Builds the campaign and unit pages shared by game packs and gameplay mods.
    /// </summary>
    /// <param name="catalogs">The catalogs available in the current project.</param>
    private void AddGameplayPages(IReadOnlyList<ContentPackEditorCatalog> catalogs)
    {
        HashSet<string> entities = new HashSet<string>(
            catalogs
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                )
                .Where(ContentEditorContentSections.HasEncyclopedia)
                .Select(record => record.ID),
            StringComparer.Ordinal
        );
        ContentPackEditorRecord[] articles = catalogs
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == "EncyclopediaEntry")
            .ToArray();
        ContentPackEditorRecord[] missionArticles = articles
            .Where(record => record.Element.Element("Category")?.Value == "Mission")
            .ToArray();
        ContentPackEditorRecord[] referenceArticles = articles
            .Where(record =>
                record.Element.Element("Category")?.Value != "Mission"
                && !entities.Contains(record.ID)
            )
            .ToArray();
        ContentEditorTreeNode units = new ContentEditorTreeNode("units", "Units", 0);
        foreach (string category in _unitCategories)
        {
            ContentPackEditorCatalog[] matches = catalogs
                .Where(catalog => catalog.Name == category)
                .ToArray();
            if (matches.Length == 0)
                continue;
            if (category == "Officers")
            {
                var arrivals = catalogs
                    .Where(catalog => catalog.CanAddEvent)
                    .SelectMany(catalog => catalog.Records)
                    .SelectMany(record =>
                        record
                            .Element.Descendants("AddOfficer")
                            .Elements("Officer")
                            .Select(officer => new ContentPackEditorRecord(record.Catalog, officer))
                    );
                units.Children.Add(
                    CreateUnitGroup("units/" + category, category, 1, matches, arrivals)
                );
            }
            else
                units.Children.Add(CreateCatalogGroup("units/" + category, category, 1, matches));
        }
        if (units.Children.Count > 0)
            roots.Add(units);
        foreach (
            IGrouping<string, ContentPackEditorCatalog> category in catalogs
                .Where(catalog =>
                    !_unitCategories.Contains(catalog.Name)
                    && catalog.Name is not "Scenarios" and not "Interface" and not "Asset preloads"
                )
                .GroupBy(catalog => catalog.Name)
        )
        {
            if (category.Key == "Galaxy map")
            {
                ContentEditorTreeNode galaxy = new ContentEditorTreeNode(
                    "galaxy",
                    "Galaxy",
                    0,
                    catalog: category.First()
                );
                foreach (ContentPackEditorCatalog catalog in category)
                {
                    foreach (ContentPackEditorRecord record in catalog.Records)
                    {
                        ContentEditorTreeNode sector = RecordNode(record, 1);
                        foreach (ContentPackEditorRecord planet in record.Planets)
                            sector.Children.Add(RecordNode(planet, 2));
                        sector.Children.Add(
                            new ContentEditorTreeNode(
                                record.Key + "/add-planet",
                                "+ Add planet",
                                2,
                                creationCatalog: catalog,
                                creationParent: record
                            )
                        );
                        galaxy.Children.Add(sector);
                    }
                }
                galaxy.Children.Add(
                    new ContentEditorTreeNode(
                        "galaxy/add-sector",
                        "+ Add sector",
                        1,
                        creationCatalog: category.First()
                    )
                );
                roots.Add(galaxy);
            }
            else if (category.Key == "Factions")
                roots.Add(CreateFactions(category.ToArray(), referenceArticles, catalogs));
            else if (category.Key == "Encyclopedia entries")
            {
                ContentEditorTreeNode reference = new ContentEditorTreeNode(
                    "reference",
                    "Reference",
                    0
                );
                foreach (
                    ContentPackEditorCatalog catalog in category.Where(catalog =>
                        catalog.Faction == "Shared"
                    )
                )
                {
                    ContentEditorTreeNode faction = new ContentEditorTreeNode(
                        "reference/" + catalog.Document.Address,
                        catalog.Faction,
                        1
                    );
                    foreach (
                        ContentPackEditorRecord article in referenceArticles.Where(record =>
                            record.Catalog == catalog
                        )
                    )
                        faction.Children.Add(RecordNode(article, 2));
                    if (faction.Children.Count > 0)
                        reference.Children.Add(faction);
                }
                if (reference.Children.Count > 0)
                    roots.Add(reference);
            }
            else if (category.Key == "Rules")
            {
                foreach (ContentPackEditorCatalog catalog in category)
                foreach (ContentPackEditorRecord record in catalog.Records)
                    roots.Add(CreateRules(record));
            }
            else
                roots.Add(
                    CreateCatalogGroup(
                        "category/" + category.Key,
                        category.Key,
                        0,
                        category.ToArray()
                    )
                );
        }
        ContentEditorTreeNode missions = CreateMissions(
            catalogs,
            missionArticles,
            roots.FirstOrDefault(node => node.Key == "factions")?.Children
                ?? new List<ContentEditorTreeNode>()
        );
        if (missions.Children.Count > 0)
            roots.Add(missions);
    }

    /// <summary>
    /// Builds the shared interface workspaces and links each faction to its theme.
    /// </summary>
    /// <param name="catalogs">The pack and theme records used by the interface editor.</param>
    private void AddInterfacePages(IReadOnlyList<ContentPackEditorCatalog> catalogs)
    {
        ContentPackEditorCatalog pack = catalogs.FirstOrDefault(catalog => catalog.CanAddFaction);
        if (pack != null)
        {
            ContentEditorTreeNode interfaces = new("interfaces", "Interfaces", 0);
            interfaces.Children.Add(
                new ContentEditorTreeNode(
                    ContentEditorMainMenuSettings.PageKey,
                    "Main menu",
                    1,
                    pack.DocumentRecord,
                    pack,
                    Array.Empty<ContentPackEditorField>()
                )
            );
            foreach (
                (string key, string title, string category) in new[]
                {
                    (
                        ContentEditorContentSections.PlanetWindowHeaderPageKey,
                        "Planet window header",
                        ContentEditorArtworkWindowPreview.PlanetHeaderCategory
                    ),
                    (
                        ContentEditorContentSections.ConfirmationWindowPageKey,
                        "Confirmation window",
                        ContentEditorArtworkWindowPreview.ConfirmationCategory
                    ),
                }
            )
                interfaces.Children.Add(
                    new ContentEditorTreeNode(
                        key,
                        title,
                        1,
                        pack.DocumentRecord,
                        pack,
                        Array.Empty<ContentPackEditorField>(),
                        interfaceCategory: category
                    )
                );
            roots.Add(interfaces);
            ContentPackEditorRecord[] interfaceThemes = catalogs
                .SelectMany(catalog => catalog.Records)
                .Where(record => record.Kind == nameof(FactionTheme))
                .ToArray();
            var interfaceFields = interfaceThemes
                .SelectMany(theme =>
                {
                    bool neutral = FactionThemes.IsNeutral(
                        theme.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                    );
                    return theme
                        .GetFields()
                        .Where(field =>
                            ContentEditorContentSections.IsFactionInterfaceField(field, neutral)
                        )
                        .Select(field =>
                            (
                                Category: ContentEditorContentSections.FactionArtworkCategory(
                                    field
                                ),
                                Field: field
                            )
                        );
                })
                .ToLookup(item => item.Category, item => item.Field, StringComparer.Ordinal);
            foreach (string category in ContentEditorContentSections.FactionArtworkCategories)
            {
                ContentPackEditorField[] categoryFields = interfaceFields[category].ToArray();
                if (
                    category == ContentEditorContentSections.FinderCategory
                    && interfaceThemes.Length > 0
                )
                {
                    string pageKey = ContentEditorContentSections.GetInterfacePageKey(category);
                    foreach (var panel in ContentEditorArtworkWindowPreview.FinderPanels)
                    {
                        string key =
                            panel.Mode == FinderMode.Systems
                                ? pageKey
                                : pageKey + "/" + panel.Name.ToLowerInvariant().Replace(' ', '-');
                        interfaces.Children.Add(
                            new ContentEditorTreeNode(
                                key,
                                $"Finder window ({panel.Subject})",
                                1,
                                pack.DocumentRecord,
                                pack,
                                categoryFields,
                                interfaceThemes,
                                interfaceCategory: category,
                                interfacePanel: panel.Name
                            )
                        );
                    }
                    continue;
                }
                bool planetSector = category == ContentEditorContentSections.PlanetSectorCategory;
                bool construction = category == ContentEditorContentSections.ConstructionCategory;
                bool hasSharedBackground =
                    interfaceThemes.Length > 0
                    && category
                        is (
                            ContentEditorContentSections.ConstructionCategory
                            or ContentEditorContentSections.FacilitiesCategory
                            or ContentEditorContentSections.MissionCreateCategory
                            or "Defense window"
                            or "Encyclopedia"
                            or "Fleet window"
                            or "Messages"
                            or "Missions"
                        );
                if (categoryFields.Length == 0 && !planetSector && !hasSharedBackground)
                    continue;
                interfaces.Children.Add(
                    new ContentEditorTreeNode(
                        ContentEditorContentSections.GetInterfacePageKey(category),
                        ContentEditorContentSections.InterfaceName(category),
                        1,
                        pack.DocumentRecord,
                        pack,
                        categoryFields,
                        interfaceThemes,
                        interfaceCategory: categoryFields.Length > 0
                        || planetSector
                        || hasSharedBackground
                            ? category
                            : null,
                        interfacePanel: construction
                            ? ContentEditorArtworkWindowPreview.ConstructionWindowName
                            : null
                    )
                );
            }
            ContentEditorTreeNode factions = roots.FirstOrDefault(node => node.Key == "factions");
            if (factions == null)
            {
                factions = new ContentEditorTreeNode("factions", "Factions", 0);
                roots.Add(factions);
            }
            ContentPackEditorRecord neutral = ContentEditorPresentation.GetNeutralThemeRecord(
                catalogs
            );
            ContentPackEditorRecord[] markerThemes = interfaceThemes
                .OrderByDescending(theme => theme.Key == neutral?.Key)
                .ToArray();
            ContentPackEditorField[] mapIcons = markerThemes
                .SelectMany(ContentEditorContentSections.MapMarkerFields)
                .ToArray();
            if (mapIcons.Length > 0)
            {
                ContentEditorTreeNode galaxy = roots.FirstOrDefault(node => node.Key == "galaxy");
                if (galaxy == null)
                {
                    galaxy = new ContentEditorTreeNode("galaxy", "Galaxy", 0);
                    roots.Add(galaxy);
                }
                galaxy.Children.Add(
                    new ContentEditorTreeNode(
                        ContentEditorContentSections.MapMarkersPageKey,
                        "Map markers",
                        1,
                        pack.DocumentRecord,
                        pack,
                        mapIcons,
                        markerThemes
                    )
                );
            }
            if (neutral != null)
                factions.Children.Add(
                    new ContentEditorTreeNode(
                        ContentEditorContentSections.NeutralThemePageKey,
                        "Neutral",
                        1,
                        neutral,
                        neutral.Catalog,
                        neutral
                            .GetFields()
                            .Where(field =>
                                field.MemberName != nameof(FactionTheme.FactionInstanceID)
                                && field.MemberName != nameof(FactionTheme.FactionPrimaryColorHex)
                                && !ContentEditorContentSections.IsFactionArtworkField(field)
                                && !ContentEditorContentSections.IsAdvisorPlacementField(field)
                                && !field.IsFactionColor
                            )
                            .Concat(
                                ContentEditorContentSections.FactionArtworkFields(
                                    neutral,
                                    neutral: true
                                )
                            )
                            .Where(field => field.Group != nameof(FactionTheme.TacticalHUDLayout))
                            .ToArray(),
                        new[] { neutral }
                    )
                );

            if (presentationOnly)
                AddPresentationPages(pack, interfaceThemes, factions);
            else
                factions.Children.Add(
                    new ContentEditorTreeNode(
                        "factions/add",
                        "+ Add faction",
                        1,
                        creationCatalog: pack
                    )
                );
        }
    }

    /// <summary>
    /// Uses theme records directly so editing a local mod never writes faction or unit definitions.
    /// </summary>
    /// <param name="pack">The game pack supplying the main menu.</param>
    /// <param name="themes">The faction themes supplying visual and audio settings.</param>
    /// <param name="factions">The branch containing the faction appearance pages.</param>
    private void AddPresentationPages(
        ContentPackEditorCatalog pack,
        IEnumerable<ContentPackEditorRecord> themes,
        ContentEditorTreeNode factions
    )
    {
        ContentEditorTreeNode audio = new("audio", "Audio", 0);
        foreach (var record in themes.Prepend(pack.DocumentRecord))
        {
            string id = (string)record.Element.Element(nameof(FactionTheme.FactionInstanceID));
            string caption =
                record.Catalog == pack ? "Main menu"
                : FactionThemes.IsNeutral(id) ? "Neutral"
                : factionNames.GetValueOrDefault(id, record.Catalog.Faction);
            if (record.Catalog != pack && !FactionThemes.IsNeutral(id))
            {
                var appearance = record
                    .GetFields()
                    .Where(field => field.Group == nameof(FactionTheme.ColorScheme))
                    .Concat(ContentEditorContentSections.FactionArtworkFields(record))
                    .Concat(ContentEditorContentSections.FactionCutsceneFields(record))
                    .ToArray();
                factions.Children.Add(
                    new ContentEditorTreeNode(
                        "factions/" + id,
                        caption,
                        1,
                        record,
                        record.Catalog,
                        appearance,
                        new[] { record }
                    )
                );
            }
            var clips = record
                .GetFields()
                .Where(field =>
                    field.MediaType == ContentPackEditorMediaType.Audio
                    && (
                        record.Catalog != pack
                        || field.MemberName == nameof(ContentPackDefinition.MainMenuMusicPath)
                    )
                )
                .ToArray();
            if (clips.Length > 0)
                audio.Children.Add(
                    new ContentEditorTreeNode(
                        "audio/" + record.Key,
                        caption,
                        1,
                        record,
                        record.Catalog,
                        clips
                    )
                );
        }
        if (audio.Children.Count > 0)
            roots.Add(audio);
    }

    /// <summary>
    /// Refreshes the shared artwork used to resolve event and message thumbnails.
    /// </summary>
    /// <param name="catalogs">The project's editable catalogs.</param>
    internal void RefreshMessageThumbnailThemes(IReadOnlyList<ContentPackEditorCatalog> catalogs)
    {
        messageThumbnailThemes = ContentEditorPresentation
            .GetPlayableThemeRecords(catalogs)
            .Select(ContentEditorPresentation.GetFactionTheme)
            .ToArray();
    }

    /// <summary>
    /// Checks for edits to relationships that determine a record's place in the sidebar.
    /// </summary>
    /// <param name="field">The changed member.</param>
    /// <returns>Whether the hierarchy may have changed.</returns>
    internal static bool ChangesHierarchy(ContentPackEditorField field) =>
        field.Record.Kind switch
        {
            "Faction" => field.MemberName is "FactionDataPath" or "EncyclopediaEntriesPath",
            "ContentPack" => field.MemberName
                == nameof(ContentPackDefinition.MessageDefinitionsPath),
            nameof(FactionTheme) => field.MemberName == nameof(FactionTheme.FactionInstanceID)
                || field.Container?.Name == nameof(MissionIconTheme)
                    && field.MemberName == nameof(MissionIconTheme.Key),
            "EncyclopediaEntry" => field.MemberName is "Category" or "VisibleFactionInstanceID",
            "Building" or "CapitalShip" or "Starfighter" or "Regiment" or "SpecialForce" =>
                field.MemberName
                    is "ManufacturingFactionInstanceIDs"
                        or "OwnerInstanceID"
                        or "BuildingType",
            "Officer" => field.MemberName is "RecruitingFactionInstanceIDs" or "OwnerInstanceID",
            _ => false,
        };

    /// <summary>
    /// Creates focused pages for shared rules without duplicating mission-specific controls.
    /// </summary>
    /// <param name="record">The rules document.</param>
    /// <returns>The expandable rules branch.</returns>
    private static ContentEditorTreeNode CreateRules(ContentPackEditorRecord record)
    {
        string key = record.Catalog.Document.Address + "#rules";
        ContentEditorTreeNode root = new(key, "Game rules", 0);
        foreach (
            var group in record
                .GetFields()
                .Where(field =>
                    (
                        field.Group != "AI"
                        || ContentPackEditorFieldMetadata.IsAIDecisionInterval(field)
                    )
                    && (
                        !ContentPackEditorFieldMetadata.IsMissionField(field)
                        || ContentPackEditorFieldMetadata.MissionFor(field) == null
                    )
                )
                .GroupBy(ContentPackEditorFieldMetadata.RuleCategory)
        )
            root.Children.Add(
                new ContentEditorTreeNode(
                    key + "/" + group.Key,
                    group.Key,
                    1,
                    record,
                    record.Catalog,
                    group.ToArray()
                )
            );
        return root;
    }

    /// <summary>
    /// Groups a faction's gameplay properties and manifest paths under one faction heading.
    /// </summary>
    /// <param name="catalogs">The faction settings and manifests.</param>
    /// <param name="articles">The remaining faction-owned encyclopedia entries.</param>
    /// <param name="projectCatalogs">The catalogs linked by the faction manifests.</param>
    /// <returns>The combined faction navigation branch.</returns>
    private static ContentEditorTreeNode CreateFactions(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyList<ContentPackEditorRecord> articles,
        IReadOnlyList<ContentPackEditorCatalog> projectCatalogs
    )
    {
        ContentEditorTreeNode root = new ContentEditorTreeNode("factions", "Factions", 0);
        foreach (
            IGrouping<string, ContentPackEditorCatalog> group in catalogs.GroupBy(catalog =>
                catalog.Faction
            )
        )
        {
            ContentPackEditorRecord[] records = group
                .SelectMany(catalog => catalog.Records)
                .OrderBy(record => record.Element.Element("FactionDataPath") != null)
                .Concat(
                    articles
                        .Where(record => record.Catalog.Faction == group.Key)
                        .OrderBy(record => record.Name, StringComparer.Ordinal)
                )
                .ToArray();
            if (records.Length == 0)
                continue;
            ContentPackEditorRecord theme = ContentEditorPresentation.GetFactionThemeRecord(
                projectCatalogs,
                records.FirstOrDefault(record =>
                    record.Kind == "Faction" && record.Element.Element("ID") != null
                )
            );
            ContentPackEditorField[] fields = records
                .SelectMany(ContentEditorInspectorLayout.GetFields)
                .Concat(ContentEditorContentSections.FactionArtworkFields(theme))
                .Concat(ContentEditorContentSections.FactionCutsceneFields(theme))
                .ToArray();
            root.Children.Add(
                new ContentEditorTreeNode(
                    "factions/" + group.Key,
                    records[0].Name,
                    1,
                    records[0],
                    records[0].Catalog,
                    fields,
                    theme == null ? records : records.Append(theme).ToArray()
                )
            );
        }
        return root;
    }

    /// <summary>
    /// Presents each mission's rules, faction artwork, and encyclopedia entries in one place.
    /// </summary>
    /// <param name="catalogs">The project's authored catalogs.</param>
    /// <param name="missionArticles">All authored mission articles.</param>
    /// <param name="factions">The faction pages that link manifests, gameplay records, and themes.</param>
    /// <returns>The mission navigation branch.</returns>
    private static ContentEditorTreeNode CreateMissions(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyList<ContentPackEditorRecord> missionArticles,
        IReadOnlyList<ContentEditorTreeNode> factions
    )
    {
        ContentEditorTreeNode root = new ContentEditorTreeNode("missions", "Missions", 0);
        ContentPackEditorRecord[] themes = ContentEditorPresentation
            .GetPlayableThemeRecords(catalogs)
            .OrderBy(record => record.Catalog.Faction, StringComparer.Ordinal)
            .ToArray();
        ILookup<string, ContentPackEditorField> icons = themes
            .SelectMany(theme => theme.GetFields())
            .Where(ContentEditorContentSections.IsFactionMissionIcon)
            .ToLookup(
                field => (string)field.XmlElement.Parent.Element(nameof(MissionIconTheme.Key)),
                StringComparer.Ordinal
            );
        var manifest = catalogs
            .FirstOrDefault(catalog => catalog.CanAddFaction)
            ?.DocumentRecord.Element;
        string sharedEncyclopediaPath = (string)
            manifest?.Element(nameof(ContentPackDefinition.EncyclopediaEntriesPath));
        ContentPackEditorCatalog sharedEncyclopedia = catalogs.FirstOrDefault(catalog =>
            catalog.Document.Address == "Pack/" + sharedEncyclopediaPath?.Replace('\\', '/')
        );
        string messageDefinitionsPath = manifest
            ?.Element(nameof(ContentPackDefinition.MessageDefinitionsPath))
            ?.Value.Replace('\\', '/');
        IReadOnlyList<ContentPackEditorRecord> messageDefinitions =
            catalogs
                .FirstOrDefault(catalog =>
                    catalog.Document.Address == "Pack/" + messageDefinitionsPath
                )
                ?.Records
            ?? Array.Empty<ContentPackEditorRecord>();
        var factionThemes = themes
            .Select(theme =>
            {
                ContentEditorTreeNode owner = factions.FirstOrDefault(page =>
                    page.RelatedRecords.Contains(theme)
                );
                ContentPackEditorRecord faction = owner?.RelatedRecords.FirstOrDefault(record =>
                    record.Kind == "Faction" && record.Element.Element("InstanceID") != null
                );
                string path = owner
                    ?.RelatedRecords.Select(record =>
                        (string)record.Element.Element("EncyclopediaEntriesPath")
                    )
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                    ?.Replace('\\', '/');
                ContentPackEditorCatalog encyclopedia = catalogs.FirstOrDefault(catalog =>
                    catalog.Document.Address == "Pack/" + path
                );
                return (
                    Theme: theme,
                    Caption: owner?.Caption ?? theme.Catalog.Faction,
                    Faction: faction,
                    FactionID: (string)theme.Element.Element("FactionInstanceID"),
                    Encyclopedia: encyclopedia,
                    Reports: faction == null
                        ? Array.Empty<ContentEditorMissionReport>()
                        : ContentEditorMissionReport.Create(messageDefinitions, faction.ID)
                );
            })
            .ToArray();
        ContentPackEditorRecord[] rules = catalogs
            .Where(catalog => catalog.Name == "Rules")
            .SelectMany(catalog => catalog.Records)
            .ToArray();
        Dictionary<ContentPackEditorRecord, ILookup<string, ContentPackEditorField>> fields =
            rules.ToDictionary(
                record => record,
                record =>
                    record
                        .GetFields()
                        .Where(ContentPackEditorFieldMetadata.IsMissionField)
                        .ToLookup(ContentPackEditorFieldMetadata.MissionFor, StringComparer.Ordinal)
            );
        string[] presentationIDs = missionArticles
            .Select(article => article.ID)
            .Concat(icons.Select(group => group.Key).Where(key => !string.IsNullOrEmpty(key)))
            .Concat(
                themes.Length > 0
                    ? ContentEditorContentSections.FactionMissionIconKeys
                    : Array.Empty<string>()
            )
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        bool researchDisciplines = presentationIDs.Any(key =>
            key
                is MissionIconKeys.ResearchShipDesign
                    or MissionIconKeys.ResearchFacilityDesign
                    or MissionIconKeys.ResearchTroopTraining
        );
        IEnumerable<string> missionIDs = ContentPackEditorFieldSchema
            .MissionIDs.Where(id => id != MissionTypeIDs.Research || !researchDisciplines)
            .Union(presentationIDs, StringComparer.Ordinal);
        foreach (string id in missionIDs)
        {
            ContentPackEditorRecord[] articles = missionArticles
                .Where(article => article.ID == id)
                .ToArray();
            string ruleID = ContentEditorContentSections.GetMissionTypeID(id);
            ContentPackEditorField[] specific = rules
                .SelectMany(record => fields[record][ruleID])
                .ToArray();
            List<ContentEditorMissionPresentation> presentations = new();
            bool supportsIcon = ContentEditorContentSections.FactionMissionIconKeys.Contains(id);
            foreach (var scope in factionThemes)
            {
                ContentPackEditorRecord[] scopedArticles = articles
                    .Where(article =>
                        (string)article.Element.Element("VisibleFactionInstanceID")
                            is { Length: > 0 } factionID
                            ? factionID == scope.FactionID
                            : article.Catalog.Faction != "Shared"
                                && article.Catalog.Faction
                                    == (
                                        scope.Faction?.Catalog.Faction
                                        ?? scope.Theme.Catalog.Faction
                                    )
                    )
                    .ToArray();
                IEnumerable<ContentPackEditorField> articleFields =
                    scopedArticles.Length == 0
                    && scope.Encyclopedia != null
                    && scope.Encyclopedia != sharedEncyclopedia
                        ? scope.Encyclopedia.CreateMissionArticleFields(id, scope.FactionID)
                        : scopedArticles.SelectMany(
                            ContentEditorContentSections.EncyclopediaArticleFields
                        );
                ContentPackEditorField[] scopedFields = (
                    supportsIcon
                        ? ContentEditorContentSections.FactionMissionIconFields(scope.Theme, id)
                        : icons[id].Where(field => field.Record == scope.Theme)
                )
                    .Concat(articleFields)
                    .ToArray();
                IReadOnlyList<ContentEditorMissionReport> reports =
                    id == MissionIconKeys.Espionage
                        ? scope.Reports
                        : Array.Empty<ContentEditorMissionReport>();
                if (scopedFields.Length > 0 || reports.Count > 0)
                    presentations.Add(
                        new(scope.Caption, scope.Theme, scope.Faction, scopedFields, reports)
                    );
            }
            ContentPackEditorField[] presentationFields = presentations
                .SelectMany(scope => scope.Fields)
                .ToArray();
            ContentPackEditorRecord primary =
                presentationFields
                    .FirstOrDefault(field => field.Record.Kind == "EncyclopediaEntry")
                    ?.Record
                ?? rules.FirstOrDefault()
                ?? presentationFields.FirstOrDefault()?.Record
                ?? presentations.FirstOrDefault()?.Theme;
            if (primary != null)
                root.Children.Add(
                    new ContentEditorTreeNode(
                        "missions/" + id,
                        ContentPackEditorField.FormatName(id),
                        1,
                        primary,
                        primary.Catalog,
                        presentationFields.Concat(specific).ToArray(),
                        presentationFields.Select(field => field.Record).Distinct().ToArray(),
                        id
                    )
                    {
                        MissionPresentations = presentations,
                    }
                );
        }
        return root;
    }

    /// <summary>
    /// Restores a selection from catalog records or nested navigation entries after a refresh.
    /// </summary>
    /// <param name="catalogs">The refreshed catalogs.</param>
    /// <param name="key">The previously selected record key.</param>
    /// <returns>The matching record, or null if the selection is gone.</returns>
    internal ContentPackEditorRecord RestoreRecord(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        string key
    ) =>
        key == null
            ? null
            : catalogs
                .SelectMany(catalog =>
                    catalog.Records.Concat(catalog.Records.SelectMany(record => record.Planets))
                )
                .FirstOrDefault(record => record.Key == key)
                ?? Find(key)?.Record;

    /// <summary>
    /// Finds a logical page after history replaces its underlying XML records.
    /// </summary>
    /// <param name="key">The stable navigation key.</param>
    /// <returns>The current page, or null if it was removed.</returns>
    public ContentEditorTreeNode Find(string key)
    {
        return GetRowsForAll().FirstOrDefault(node => node.Key == key);
    }

    /// <summary>
    /// Finds the document's own page when multiple views use its settings.
    /// </summary>
    /// <param name="record">The document record to open.</param>
    /// <returns>The document's top-level page, if available.</returns>
    internal ContentEditorTreeNode FindDocumentPage(ContentPackEditorRecord record) =>
        record == null
            ? null
            : roots.FirstOrDefault(node =>
                node.Fields == null && node.Record?.Element == record.Element
            );

    /// <summary>
    /// Finds a logical page that explicitly presents the requested field.
    /// </summary>
    /// <param name="field">The field to reveal.</param>
    /// <returns>The combined page containing the field, or null for an ordinary record page.</returns>
    public ContentEditorTreeNode FindFieldPage(ContentPackEditorField field)
    {
        if (field == null)
            throw new ArgumentNullException(nameof(field));
        string artworkPage =
            ContentEditorContentSections.IsFactionMissionIcon(field) ? "missions/"
            : ContentPackEditorFieldMetadata.IsMapMarker(field)
                ? ContentEditorContentSections.MapMarkersPageKey
            : null;
        return GetRowsForAll()
            .FirstOrDefault(node =>
                (artworkPage == null || node.Key.StartsWith(artworkPage, StringComparison.Ordinal))
                && node.Fields?.Any(candidate =>
                    candidate.Record.Key == field.Record.Key
                    && candidate.XmlElement == field.XmlElement
                    && candidate.XmlAttributeName == field.XmlAttributeName
                ) == true
            );
    }

    /// <summary>
    /// Gets each creatable catalog once in the same order as its sidebar actions.
    /// </summary>
    /// <param name="advanced">Whether to include advanced creation actions.</param>
    /// <returns>The ordered creation destinations, independent of expanded branches.</returns>
    public IReadOnlyList<ContentPackEditorCatalog> GetCreationCatalogs(bool advanced = true)
    {
        HashSet<string> categories = new(StringComparer.Ordinal);
        List<ContentPackEditorCatalog> result = new();
        foreach (ContentEditorTreeNode node in GetRowsForAll(advanced))
            if (
                node.CreationCatalog != null
                && node.CreationParent == null
                && node.CreationFactionInstanceID == null
                && categories.Add(node.CreationCatalog.Name)
            )
                result.Add(node.CreationCatalog);
        return result;
    }

    /// <summary>
    /// Enumerates all pages independently of expansion and search state.
    /// </summary>
    /// <param name="advanced">Whether to include advanced branches.</param>
    /// <returns>All navigation nodes.</returns>
    private IEnumerable<ContentEditorTreeNode> GetRowsForAll(bool advanced = true)
    {
        Stack<ContentEditorTreeNode> pending = new Stack<ContentEditorTreeNode>(
            roots.AsEnumerable().Reverse()
        );
        while (pending.Count > 0)
        {
            ContentEditorTreeNode node = pending.Pop();
            if (!advanced && !IsNormalNode(node))
                continue;
            yield return node;
            foreach (ContentEditorTreeNode child in node.Children.AsEnumerable().Reverse())
                pending.Push(child);
        }
    }

    /// <summary>
    /// Gets visible rows, revealing matching descendants automatically during a search.
    /// </summary>
    /// <param name="filter">The case-insensitive record name or identifier filter.</param>
    /// <param name="advanced">Whether to show advanced branches and search matches.</param>
    /// <returns>The visible hierarchy rows.</returns>
    public IReadOnlyList<ContentEditorTreeNode> GetRows(string filter, bool advanced = true)
    {
        advanced |= presentationOnly;
        List<ContentEditorTreeNode> rows = new List<ContentEditorTreeNode>();
        string text = filter?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            foreach (ContentEditorTreeNode root in roots)
                AddExpandedRows(root, advanced, rows);
        }
        else
        {
            foreach (ContentEditorTreeNode root in roots)
                AddSearchRows(root, text, false, advanced, rows);
        }
        return rows;
    }

    /// <summary>
    /// Checks whether a record or logical page belongs to the ordinary authoring views.
    /// </summary>
    /// <param name="record">The definition being selected.</param>
    /// <param name="page">The optional combined page for that definition.</param>
    /// <returns>Whether the selection can be presented in Simplified mode.</returns>
    internal static bool IsNormalSelection(
        ContentPackEditorRecord record,
        ContentEditorTreeNode page
    )
    {
        if (page != null && !IsNormalNode(page))
            return false;
        return record == null
            || page?.Key.StartsWith("factions/", StringComparison.Ordinal) == true
            || record.Catalog.Name is "Factions" or "Galaxy map" or "Mod settings"
            || record.IsEventOfficer
            || _unitCategories.Contains(record.Catalog.Name);
    }

    /// <summary>
    /// Finds an editable destination when the previous page is hidden in Simplified mode.
    /// </summary>
    /// <returns>The first available page, or null for a pack without basic records.</returns>
    internal ContentEditorTreeNode FirstNormalPage() =>
        GetRowsForAll(advanced: false).FirstOrDefault(node => node.Record != null);

    /// <summary>
    /// Checks the shared navigation visibility for Simplified mode.
    /// </summary>
    /// <param name="node">The navigation entry.</param>
    /// <returns>Whether the entry can appear under Factions, Galaxy, or Units.</returns>
    private static bool IsNormalNode(ContentEditorTreeNode node) =>
        node.Depth == 0
            ? node.Key is "factions" or "galaxy" or "units" or "category/Mod settings"
            : node.Key
                is not (
                    ContentEditorContentSections.NeutralThemePageKey
                    or ContentEditorContentSections.MapMarkersPageKey
                )
                && node.MissionID == null;

    /// <summary>
    /// Toggles one branch without changing its selected record.
    /// </summary>
    /// <param name="node">The branch to toggle.</param>
    public void Toggle(ContentEditorTreeNode node)
    {
        if (node.Children.Count == 0)
            return;
        if (!expanded.Remove(node.Key))
            expanded.Add(node.Key);
    }

    /// <summary>
    /// Gets whether a branch is expanded outside an active search.
    /// </summary>
    /// <param name="node">The branch to inspect.</param>
    /// <returns>True when its descendants are visible.</returns>
    public bool IsExpanded(ContentEditorTreeNode node)
    {
        return expanded.Contains(node.Key);
    }

    /// <summary>
    /// Changes every branch's disclosure state without changing the selected record.
    /// </summary>
    /// <param name="expand">Whether all branches should be expanded.</param>
    public void SetExpanded(bool expand)
    {
        expanded.Clear();
        if (!expand)
            return;
        Stack<ContentEditorTreeNode> pending = new Stack<ContentEditorTreeNode>(roots);
        while (pending.Count > 0)
        {
            ContentEditorTreeNode node = pending.Pop();
            if (node.Children.Count == 0)
                continue;
            expanded.Add(node.Key);
            foreach (ContentEditorTreeNode child in node.Children)
                pending.Push(child);
        }
    }

    /// <summary>
    /// Expands ancestors of the selected record while preserving unrelated branch state.
    /// </summary>
    /// <param name="record">The record to reveal.</param>
    /// <param name="key">The optional logical page to reveal when several pages share a record.</param>
    public void Reveal(ContentPackEditorRecord record, string key = null)
    {
        foreach (ContentEditorTreeNode root in roots)
            RevealInBranch(root, record, key);
    }

    /// <summary>
    /// Builds category and faction branches with named records as their leaves.
    /// </summary>
    /// <param name="key">The stable branch key.</param>
    /// <param name="caption">The category caption.</param>
    /// <param name="depth">The category depth.</param>
    /// <param name="catalogs">The catalogs in the category.</param>
    /// <returns>The completed branch.</returns>
    private ContentEditorTreeNode CreateCatalogGroup(
        string key,
        string caption,
        int depth,
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    )
    {
        if (catalogs.Any(catalog => catalog.CanAddUnit))
            return CreateUnitGroup(key, caption, depth, catalogs);
        if (
            catalogs.Count == 1
            && catalogs[0].Faction == "Shared"
            && !catalogs[0].CanDuplicate
            && catalogs[0].Records.Count == 1
        )
            return new ContentEditorTreeNode(
                key,
                caption,
                depth,
                catalogs[0].Records[0],
                catalogs[0]
            );
        ContentEditorTreeNode group = new ContentEditorTreeNode(key, caption, depth);
        bool factions = catalogs.Any(catalog => catalog.Faction != "Shared");
        foreach (ContentPackEditorCatalog catalog in catalogs)
        {
            ContentEditorTreeNode target = group;
            if (factions)
            {
                target = new ContentEditorTreeNode(
                    key + "/" + catalog.Document.Address,
                    catalog.Faction,
                    depth + 1
                );
                group.Children.Add(target);
            }
            foreach (ContentPackEditorRecord record in catalog.Records)
                target.Children.Add(RecordNode(record, target.Depth + 1));
            if (catalog.Records.Count == 0)
                target.Children.Add(
                    new ContentEditorTreeNode(
                        catalog.Document.Address + "#empty",
                        "No entries",
                        target.Depth + 1,
                        catalog.DocumentRecord,
                        catalog
                    )
                );
            if (catalog.CanAddUnit || catalog.CanAddEvent || catalog.CanAddTrait)
                target.Children.Add(
                    new ContentEditorTreeNode(
                        catalog.Document.Address + "#add",
                        "+ Add " + catalog.ItemName.ToLowerInvariant(),
                        target.Depth + 1,
                        creationCatalog: catalog
                    )
                );
        }
        return group;
    }

    /// <summary>
    /// Groups shared unit definitions without copying them or changing their owning document.
    /// </summary>
    /// <param name="key">The category identity.</param>
    /// <param name="caption">The category caption.</param>
    /// <param name="depth">The category depth.</param>
    /// <param name="catalogs">The effective unit catalogs.</param>
    /// <param name="arrivals">Officer records owned by event actions in the same project.</param>
    /// <returns>The unit category with exclusive and shared branches.</returns>
    private ContentEditorTreeNode CreateUnitGroup(
        string key,
        string caption,
        int depth,
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IEnumerable<ContentPackEditorRecord> arrivals = null
    )
    {
        ContentEditorTreeNode root = new(key, caption, depth);
        ContentPackEditorRecord[] records = catalogs
            .SelectMany(catalog => catalog.Records)
            .Concat(arrivals ?? Enumerable.Empty<ContentPackEditorRecord>())
            .Where(record => !ContentEditorUnitArtworkLayout.IsHeadquartersIcon(record))
            .ToArray();
        ContentPackEditorCatalog destinationCatalog = catalogs.First(catalog => catalog.CanAddUnit);
        var factions = catalogs
            .Where(catalog => catalog.Records.Count == 0)
            .Select(GetCatalogScope)
            .Concat(records.Select(GetUnitScope))
            .Concat(
                factionNames.Select(faction =>
                    (FactionInstanceID: faction.Key, Caption: faction.Value)
                )
            )
            .Distinct()
            .ToArray();
        foreach (var faction in factions)
        {
            ContentPackEditorCatalog[] destinations = catalogs
                .Where(catalog => GetCatalogScope(catalog) == faction)
                .ToArray();
            ContentEditorTreeNode branch = new(
                key
                    + "/"
                    + (
                        faction.FactionInstanceID == null
                            ? "group/" + faction.Caption
                            : "faction/" + faction.FactionInstanceID
                    ),
                faction.Caption,
                depth + 1
            );
            foreach (
                ContentPackEditorRecord record in records.Where(record =>
                    GetUnitScope(record) == faction
                )
            )
                branch.Children.Add(RecordNode(record, depth + 2));
            foreach (ContentPackEditorCatalog destination in destinations)
            {
                if (destination.Records.Count == 0)
                    branch.Children.Add(
                        new ContentEditorTreeNode(
                            destination.Document.Address + "#empty",
                            "No entries",
                            depth + 2,
                            destination.DocumentRecord,
                            destination
                        )
                    );
            }
            branch.Children.Add(
                new ContentEditorTreeNode(
                    branch.Key + "/add",
                    "+ Add " + destinationCatalog.ItemName.ToLowerInvariant(),
                    depth + 2,
                    creationCatalog: destinations.FirstOrDefault(catalog => catalog.CanAddUnit)
                        ?? destinationCatalog,
                    creationFactionInstanceID: faction.FactionInstanceID
                )
            );
            root.Children.Add(branch);
        }
        root.Children.Add(
            new ContentEditorTreeNode(
                key + "#add",
                "+ Add " + destinationCatalog.ItemName.ToLowerInvariant(),
                depth + 1,
                creationCatalog: destinationCatalog
            )
        );
        return root;
    }

    /// <summary>
    /// Groups units by their authored faction choices independently of file placement.
    /// </summary>
    /// <param name="record">The selected definition.</param>
    /// <returns>The faction label, Shared, or Unassigned for an empty faction selection.</returns>
    internal string GetUnitGroup(ContentPackEditorRecord record) => GetUnitScope(record).Caption;

    /// <summary>
    /// Resolves a catalog's faction without treating a display name as an identity.
    /// </summary>
    /// <param name="catalog">The definition's document.</param>
    /// <returns>The optional faction identity and its display caption.</returns>
    private (string FactionInstanceID, string Caption) GetCatalogScope(
        ContentPackEditorCatalog catalog
    ) =>
        factionCatalogIDs.TryGetValue(catalog.Faction, out string id)
            ? (id, factionNames[id])
            : (null, catalog.Faction);

    /// <summary>
    /// Keeps faction identity separate from captions for exclusive, shared, and unassigned units.
    /// </summary>
    /// <param name="record">The unit definition.</param>
    /// <returns>The optional faction identity and its display caption.</returns>
    private (string FactionInstanceID, string Caption) GetUnitScope(ContentPackEditorRecord record)
    {
        if (
            record.Kind
            is not (
                "Officer"
                or "CapitalShip"
                or "Starfighter"
                or "Regiment"
                or "SpecialForce"
                or "Building"
            )
        )
            return GetCatalogScope(record.Catalog);
        string member =
            record.Kind == "Officer"
                ? "RecruitingFactionInstanceIDs"
                : "ManufacturingFactionInstanceIDs";
        string[] factions =
            record
                .Element.Element(member)
                ?.Elements()
                .Select(element => element.Value)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.Ordinal)
                .ToArray()
            ?? Array.Empty<string>();
        if (factions.Length > 1)
            return (null, "Shared");
        string faction =
            factions.FirstOrDefault() ?? record.Element.Element("OwnerInstanceID")?.Value;
        if (!string.IsNullOrWhiteSpace(faction))
            return (faction, factionNames.TryGetValue(faction, out string label) ? label : faction);
        return record.Element.Element(member) == null
            ? GetCatalogScope(record.Catalog)
            : (null, "Unassigned");
    }

    /// <summary>
    /// Creates a named record row with an identity distinct from every other catalog's records.
    /// </summary>
    /// <param name="record">The represented record.</param>
    /// <param name="depth">Its hierarchy depth.</param>
    /// <returns>The record node.</returns>
    private ContentEditorTreeNode RecordNode(ContentPackEditorRecord record, int depth)
    {
        return new ContentEditorTreeNode(
            record.Key,
            record.IsEventOfficer ? record.Name + " [Event]" : record.Name,
            depth,
            record,
            record.Catalog,
            thumbnailAddress: record.Kind switch
            {
                nameof(MessageDefinition) => () =>
                    ContentEditorPresentation.GetMessageDefinitionThumbnail(
                        record,
                        messageThumbnailThemes
                    ),
                nameof(GameEvent) => () =>
                    ContentEditorPresentation.GetEventThumbnail(record, messageThumbnailThemes),
                _ => null,
            }
        );
    }

    /// <summary>
    /// Sorts sidebar rows by priority and then by displayed name.
    /// </summary>
    /// <param name="rows">The sibling rows in the content tree.</param>
    private static void SortRows(List<ContentEditorTreeNode> rows)
    {
        rows.Sort(
            (left, right) =>
            {
                int priority = GetRowPriority(left).CompareTo(GetRowPriority(right));
                if (priority != 0)
                    return priority;

                int captionOrder = StringComparer.OrdinalIgnoreCase.Compare(
                    left.Caption,
                    right.Caption
                );
                return captionOrder != 0
                    ? captionOrder
                    : StringComparer.Ordinal.Compare(left.Key, right.Key);
            }
        );
        foreach (ContentEditorTreeNode row in rows)
            SortRows(row.Children);
    }

    /// <summary>
    /// Keeps the main sections in workflow order and pins the Galaxy settings above its sectors.
    /// </summary>
    /// <param name="row">The sidebar row to order.</param>
    /// <returns>The row's priority among its siblings.</returns>
    private static int GetRowPriority(ContentEditorTreeNode row)
    {
        if (row.Depth > 0)
        {
            if (row.Key == ContentEditorContentSections.MapMarkersPageKey)
                return 0;
            return row.CreationCatalog == null ? 1 : 2;
        }

        return row.Caption switch
        {
            "Factions" => 0,
            "Galaxy" => 1,
            "Units" => 2,
            "Officer traits" => 3,
            "Missions" => 5,
            "Game events" => 6,
            "Game rules" => 7,
            "Reference" => 8,
            "Starting setup" => 10,
            "Pack settings" => 11,
            "Mod settings" => 12,
            _ => 9,
        };
    }

    /// <summary>
    /// Appends the branches visible under the author's disclosure state.
    /// </summary>
    /// <param name="node">The current branch.</param>
    /// <param name="advanced">Whether to include advanced branches.</param>
    /// <param name="rows">The accumulated rows.</param>
    private void AddExpandedRows(
        ContentEditorTreeNode node,
        bool advanced,
        List<ContentEditorTreeNode> rows
    )
    {
        if (!advanced && !IsNormalNode(node))
            return;
        rows.Add(node);
        if (expanded.Contains(node.Key))
            foreach (ContentEditorTreeNode child in node.Children)
                AddExpandedRows(child, advanced, rows);
    }

    /// <summary>
    /// Appends matching branches in hierarchy order with one visit per node.
    /// </summary>
    /// <remarks>
    /// A branch can be ruled out only after checking its descendants. This pass retains
    /// the ancestor row when a descendant matches, avoiding a separate subtree scan.
    /// </remarks>
    /// <param name="node">The current branch.</param>
    /// <param name="filter">The active search.</param>
    /// <param name="ancestorMatches">Whether a matching ancestor exposes this whole branch.</param>
    /// <param name="advanced">Whether to include advanced branches.</param>
    /// <param name="rows">The accumulated rows.</param>
    private static void AddSearchRows(
        ContentEditorTreeNode node,
        string filter,
        bool ancestorMatches,
        bool advanced,
        List<ContentEditorTreeNode> rows
    )
    {
        if (!advanced && !IsNormalNode(node))
            return;
        bool matches = ancestorMatches || Matches(node, filter);
        int index = rows.Count;
        rows.Add(node);
        foreach (ContentEditorTreeNode child in node.Children)
            AddSearchRows(child, filter, matches, advanced, rows);
        if (!matches && rows.Count == index + 1)
            rows.RemoveAt(index);
    }

    /// <summary>
    /// Checks one row's caption and authored identifier.
    /// </summary>
    /// <param name="node">The row to inspect.</param>
    /// <param name="filter">The search text.</param>
    /// <returns>True when the row matches.</returns>
    private static bool Matches(ContentEditorTreeNode node, string filter)
    {
        return node.Caption.Contains(filter, StringComparison.OrdinalIgnoreCase)
            || node.Record?.Kind == "GameConfig"
                && node.Fields?.Any(field =>
                    field.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                ) == true
            || node.Record?.ID.Contains(filter, StringComparison.OrdinalIgnoreCase) == true
            || node.RelatedRecords.Any(record =>
                record.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || record.ID.Contains(filter, StringComparison.OrdinalIgnoreCase)
            );
    }

    /// <summary>
    /// Reveals a record and records the expansion state along its ancestor path.
    /// </summary>
    /// <param name="node">The current branch.</param>
    /// <param name="record">The selected record.</param>
    /// <param name="key">The optional logical page identity.</param>
    /// <returns>True when the branch contains that record.</returns>
    private bool RevealInBranch(
        ContentEditorTreeNode node,
        ContentPackEditorRecord record,
        string key
    )
    {
        if (record == null)
            return false;
        if (
            (
                node.Record?.Element == record.Element
                || node.RelatedRecords.Any(related => related.Element == record.Element)
            ) && (key == null || key == node.Key)
        )
            return true;
        bool contains = false;
        foreach (ContentEditorTreeNode child in node.Children)
            contains |= RevealInBranch(child, record, key);
        if (contains)
            expanded.Add(node.Key);
        return contains;
    }
}

/// <summary>
/// Describes a category, named record, or map overview in the content tree.
/// </summary>
public sealed class ContentEditorTreeNode
{
    private readonly Func<string> thumbnailAddress;

    public string Key { get; }
    public string Caption { get; }
    public int Depth { get; }
    public ContentPackEditorRecord Record { get; }
    public ContentPackEditorCatalog Catalog { get; }
    public IReadOnlyList<ContentPackEditorField> Fields { get; }
    public IReadOnlyList<ContentPackEditorRecord> RelatedRecords { get; }
    internal string ImageAddress
    {
        get
        {
            string address = thumbnailAddress?.Invoke();
            if (address != null)
                return address;
            if (Record?.Kind != "Faction")
                return Record?.ImageAddress;

            string icon = Fields
                ?.FirstOrDefault(candidate =>
                    candidate.MemberName == nameof(ContentFactionDefinition.EditorIconImagePath)
                )
                ?.Value;
            return string.IsNullOrWhiteSpace(icon)
                ? RelatedRecords
                    .FirstOrDefault(record => record.Kind == nameof(FactionTheme))
                    ?.Element.Element(nameof(FactionTheme.SavedGameSlotIconImagePath))
                    ?.Value
                    ?? Record.ImageAddress
                : icon;
        }
    }
    public ContentPackEditorCatalog CreationCatalog { get; }
    public ContentPackEditorRecord CreationParent { get; }
    public string CreationFactionInstanceID { get; }
    public string MissionID { get; }
    internal bool HasMissionRules =>
        MissionID != null
        && Fields?.Any(candidate => candidate.Record.Kind == "GameConfig") == true;
    internal string InterfaceCategory { get; }
    internal string InterfacePanel { get; }
    internal IReadOnlyList<ContentEditorMissionPresentation> MissionPresentations { get; set; } =
        Array.Empty<ContentEditorMissionPresentation>();
    public List<ContentEditorTreeNode> Children { get; } = new List<ContentEditorTreeNode>();

    /// <summary>
    /// Creates one hierarchy row with optional record or map content.
    /// </summary>
    /// <param name="key">The stable row key.</param>
    /// <param name="caption">The user-facing label.</param>
    /// <param name="depth">The indentation depth.</param>
    /// <param name="record">The optional named record.</param>
    /// <param name="catalog">The optional catalog owning a record or map.</param>
    /// <param name="fields">The optional subset of fields represented by this logical page.</param>
    /// <param name="relatedRecords">The related definitions presented together on this page.</param>
    /// <param name="missionID">The optional mission represented by this page.</param>
    /// <param name="creationCatalog">The optional destination of a create action.</param>
    /// <param name="creationParent">The optional parent receiving a nested record.</param>
    /// <param name="creationFactionInstanceID">The optional faction selected by a unit creation action.</param>
    /// <param name="interfaceCategory">The interface surface edited across faction themes.</param>
    /// <param name="interfacePanel">The optional gameplay mode represented by this page.</param>
    /// <param name="thumbnailAddress">Artwork resolved for this row from its owning theme.</param>
    public ContentEditorTreeNode(
        string key,
        string caption,
        int depth,
        ContentPackEditorRecord record = null,
        ContentPackEditorCatalog catalog = null,
        IReadOnlyList<ContentPackEditorField> fields = null,
        IReadOnlyList<ContentPackEditorRecord> relatedRecords = null,
        string missionID = null,
        ContentPackEditorCatalog creationCatalog = null,
        ContentPackEditorRecord creationParent = null,
        string creationFactionInstanceID = null,
        string interfaceCategory = null,
        string interfacePanel = null,
        Func<string> thumbnailAddress = null
    )
    {
        this.thumbnailAddress = thumbnailAddress;
        Key = key;
        Caption = caption;
        Depth = depth;
        Record = record;
        Catalog = catalog;
        Fields = fields;
        RelatedRecords = relatedRecords ?? Array.Empty<ContentPackEditorRecord>();
        MissionID = missionID;
        InterfaceCategory = interfaceCategory;
        InterfacePanel = interfacePanel;
        CreationCatalog = creationCatalog;
        CreationParent = creationParent;
        CreationFactionInstanceID = creationFactionInstanceID;
    }

    /// <summary>
    /// Gets the faction presentations selectable under the current mission restrictions.
    /// </summary>
    /// <returns>The mission's enabled faction presentations.</returns>
    internal IEnumerable<ContentEditorMissionPresentation> GetAvailableMissionPresentations()
    {
        string missionType = ContentEditorContentSections.GetMissionTypeID(MissionID);
        return MissionPresentations.Where(scope =>
            scope
                .Faction?.GetField(nameof(Faction.DisallowedMissionTypeIDs))
                .Values.Contains(missionType) != true
        );
    }
}

/// <summary>
/// Holds the artwork, encyclopedia fields, and report links for one mission and faction.
/// </summary>
internal sealed class ContentEditorMissionPresentation
{
    internal string Caption { get; }
    internal ContentPackEditorRecord Theme { get; }
    internal ContentPackEditorRecord Faction { get; }
    internal IReadOnlyList<ContentPackEditorField> Fields { get; }
    internal IReadOnlyList<ContentEditorMissionReport> Reports { get; }

    /// <summary>
    /// Collects the editable fields and linked documents for the selected scope.
    /// </summary>
    /// <param name="caption">The faction name shown in the selector.</param>
    /// <param name="theme">The faction theme.</param>
    /// <param name="faction">The receiving faction for mission reports, when available.</param>
    /// <param name="fields">The source fields displayed by the mission inspector.</param>
    /// <param name="reports">The linked message definitions grouped by outcome.</param>
    internal ContentEditorMissionPresentation(
        string caption,
        ContentPackEditorRecord theme,
        ContentPackEditorRecord faction,
        IReadOnlyList<ContentPackEditorField> fields,
        IReadOnlyList<ContentEditorMissionReport> reports
    )
    {
        Caption = caption;
        Theme = theme;
        Faction = faction;
        Fields = fields;
        Reports = reports;
    }
}
