using System;
using System.Collections.Generic;
using System.Linq;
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
    public void Render(IReadOnlyList<ContentPackEditorCatalog> catalogs)
    {
        if (
            catalogs.Count == renderedCatalogs?.Length
            && !catalogs
                .Where((catalog, index) => renderedCatalogs[index] != (catalog, catalog.Revision))
                .Any()
        )
            return;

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
        messageThumbnailThemes = catalogs.Any(catalog =>
            catalog.Records.Any(record => record.Kind == nameof(MessageDefinition))
        )
            ? catalogs
                .SelectMany(catalog => catalog.Records)
                .Where(record =>
                    record.Kind == nameof(FactionTheme)
                    && !FactionThemes.IsNeutral(
                        (string)record.Element.Element(nameof(FactionTheme.FactionInstanceID))
                    )
                )
                .Select(ContentEditorPresentation.GetFactionTheme)
                .ToArray()
            : Array.Empty<FactionTheme>();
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
        HashSet<ContentPackEditorRecord> assignedMissionArticles = new();
        foreach (string category in _unitCategories)
        {
            ContentPackEditorCatalog[] matches = catalogs
                .Where(catalog => catalog.Name == category)
                .ToArray();
            if (matches.Length > 0)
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
                roots.Add(
                    CreateFactions(
                        category.ToArray(),
                        referenceArticles,
                        missionArticles,
                        catalogs,
                        assignedMissionArticles
                    )
                );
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
                                && !ContentEditorContentSections.IsFactionArtworkField(
                                    field,
                                    neutral: true
                                )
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

            factions.Children.Add(
                new ContentEditorTreeNode("factions/add", "+ Add faction", 1, creationCatalog: pack)
            );
        }
        ContentEditorTreeNode missions = CreateMissions(
            catalogs,
            missionArticles.Where(article => !assignedMissionArticles.Contains(article)).ToArray()
        );
        if (missions.Children.Count > 0)
            roots.Add(missions);
        SortRows(roots);
        renderedCatalogs = catalogs.Select(catalog => (catalog, catalog.Revision)).ToArray();
    }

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
    /// <param name="missionArticles">The existing articles representing mission presentations.</param>
    /// <param name="projectCatalogs">The catalogs linked by the faction manifests.</param>
    /// <param name="assignedMissionArticles">The mission articles represented under their owning factions.</param>
    /// <returns>The combined faction navigation branch.</returns>
    private static ContentEditorTreeNode CreateFactions(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyList<ContentPackEditorRecord> articles,
        IReadOnlyList<ContentPackEditorRecord> missionArticles,
        IReadOnlyList<ContentPackEditorCatalog> projectCatalogs,
        ISet<ContentPackEditorRecord> assignedMissionArticles
    )
    {
        ContentEditorTreeNode root = new ContentEditorTreeNode("factions", "Factions", 0);
        string messageDefinitionsPath = projectCatalogs
            .FirstOrDefault(catalog => catalog.CanAddFaction)
            ?.DocumentRecord.Element.Element("MessageDefinitionsPath")
            ?.Value.Replace('\\', '/');
        IReadOnlyList<ContentPackEditorRecord> messageDefinitions =
            projectCatalogs
                .FirstOrDefault(catalog =>
                    catalog.Document.Address == "Pack/" + messageDefinitionsPath
                )
                ?.Records
            ?? Array.Empty<ContentPackEditorRecord>();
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
            ContentEditorTreeNode faction = new ContentEditorTreeNode(
                "factions/" + group.Key,
                records[0].Name,
                1,
                records[0],
                records[0].Catalog,
                fields,
                theme == null ? records : records.Append(theme).ToArray()
            );
            if (theme != null)
            {
                ContentPackEditorRecord gameplayFaction = records.FirstOrDefault(record =>
                    record.Kind == "Faction" && record.Element.Element("InstanceID") != null
                );
                string articlePath = records
                    .Select(record => record.Element.Element("EncyclopediaEntriesPath")?.Value)
                    .FirstOrDefault(path => !string.IsNullOrEmpty(path));
                ContentPackEditorCatalog articleCatalog = projectCatalogs.FirstOrDefault(catalog =>
                    catalog.Document.Address == "Pack/" + articlePath
                );
                ContentPackEditorRecord[] factionArticles = missionArticles
                    .Where(article =>
                        article.Catalog == articleCatalog
                        && (
                            article.Element.Element("VisibleFactionInstanceID")?.Value
                                is { Length: > 0 } id
                                ? id
                                    == theme
                                        .Element.Element(nameof(FactionTheme.FactionInstanceID))
                                        ?.Value
                                : article.Catalog.Faction == group.Key
                        )
                    )
                    .ToArray();
                assignedMissionArticles.UnionWith(factionArticles);
                faction.MissionPages = CreateFactionMissionPresentation(
                    group.Key,
                    theme,
                    articleCatalog,
                    factionArticles,
                    gameplayFaction,
                    messageDefinitions
                ).Children;
            }
            root.Children.Add(faction);
        }
        return root;
    }

    /// <summary>
    /// Creates one faction branch for editing mission icons and existing encyclopedia articles.
    /// </summary>
    /// <param name="faction">The owning faction's catalog name.</param>
    /// <param name="theme">The editable faction theme.</param>
    /// <param name="articleCatalog">The linked faction encyclopedia when configured.</param>
    /// <param name="articles">The faction's authored mission articles.</param>
    /// <param name="gameplayFaction">The faction that receives the reports.</param>
    /// <param name="messageDefinitions">The linked message definitions.</param>
    /// <returns>A branch containing each supported mission presentation.</returns>
    private static ContentEditorTreeNode CreateFactionMissionPresentation(
        string faction,
        ContentPackEditorRecord theme,
        ContentPackEditorCatalog articleCatalog,
        IReadOnlyList<ContentPackEditorRecord> articles,
        ContentPackEditorRecord gameplayFaction,
        IReadOnlyList<ContentPackEditorRecord> messageDefinitions
    )
    {
        string prefix = ContentEditorContentSections.FactionMissionPresentationPrefix + faction;
        ContentEditorTreeNode branch = new(prefix, "Mission presentation", 2);
        foreach (
            string key in ContentEditorContentSections
                .FactionMissionIconKeys.Union(
                    articles.Select(article => article.ID),
                    StringComparer.Ordinal
                )
                .OrderBy(key => key, StringComparer.Ordinal)
        )
        {
            ContentPackEditorRecord article = articles.FirstOrDefault(record => record.ID == key);
            bool hasGameIcon = ContentEditorContentSections.FactionMissionIconKeys.Contains(key);
            IReadOnlyList<ContentEditorMissionReport> reports =
                key == MissionIconKeys.Espionage && gameplayFaction != null
                    ? ContentEditorMissionReport.Create(messageDefinitions, gameplayFaction.ID)
                    : Array.Empty<ContentEditorMissionReport>();
            ContentPackEditorField[] fields = (
                hasGameIcon
                    ? ContentEditorContentSections.FactionMissionIconFields(theme, key)
                    : Array.Empty<ContentPackEditorField>()
            )
                .Concat(
                    article == null
                        ? Array.Empty<ContentPackEditorField>()
                        : new[] { "DisplayName", "ImagePath", "Description" }.Select(
                            article.GetField
                        )
                )
                .Concat(reports.SelectMany(report => report.Fields))
                .ToArray();
            branch.Children.Add(
                new ContentEditorTreeNode(
                    prefix + "/" + key,
                    article?.Name ?? ContentPackEditorField.FormatName(key),
                    3,
                    theme,
                    theme.Catalog,
                    fields,
                    relatedRecords: reports.Count == 0 ? null : new[] { gameplayFaction },
                    missionArticleCatalog: article == null
                    && articleCatalog?.Faction == faction
                    && !articleCatalog.Records.Any(record => record.ID == key)
                        ? articleCatalog
                        : null
                )
                {
                    MissionReports = reports,
                }
            );
        }
        return branch;
    }

    /// <summary>
    /// Presents mission rules, articles, and artwork from their owning themes.
    /// </summary>
    /// <param name="catalogs">The project's authored catalogs.</param>
    /// <param name="missionArticles">The articles that have no faction presentation page.</param>
    /// <returns>The mission navigation branch.</returns>
    private static ContentEditorTreeNode CreateMissions(
        IReadOnlyList<ContentPackEditorCatalog> catalogs,
        IReadOnlyList<ContentPackEditorRecord> missionArticles
    )
    {
        ContentEditorTreeNode root = new ContentEditorTreeNode("missions", "Missions", 0);
        ContentPackEditorRecord[] themes = catalogs
            .SelectMany(catalog => catalog.Records)
            .Where(record => record.Kind == nameof(FactionTheme))
            .OrderBy(record =>
                !FactionThemes.IsNeutral(record.Element.Element("FactionInstanceID")?.Value)
            )
            .ThenBy(record => record.Catalog.Faction, StringComparer.Ordinal)
            .ToArray();
        ContentPackEditorField[] icons = themes
            .SelectMany(theme => theme.GetFields())
            .Where(field =>
                ContentEditorContentSections.IsFactionMissionIcon(field)
                && ContentEditorContentSections.IsFactionArtworkField(
                    field,
                    FactionThemes.IsNeutral(
                        field.Record.Element.Element("FactionInstanceID")?.Value
                    )
                )
            )
            .ToArray();
        string[] iconKeys = icons
            .Select(field => field.XmlElement.Parent.Element(nameof(MissionIconTheme.Key))?.Value)
            .Where(key => !string.IsNullOrEmpty(key))
            .Distinct(StringComparer.Ordinal)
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
        string[] missionIDs = ContentPackEditorFieldSchema
            .MissionIDs.Where(id =>
                id != MissionTypeIDs.Research
                || !missionArticles
                    .Select(article => article.ID)
                    .Concat(iconKeys)
                    .Any(key =>
                        key
                            is MissionIconKeys.ResearchShipDesign
                                or MissionIconKeys.ResearchFacilityDesign
                                or MissionIconKeys.ResearchTroopTraining
                    )
            )
            .Concat(missionArticles.Select(article => article.ID))
            .Concat(iconKeys)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        foreach (string id in missionIDs)
        {
            ContentPackEditorRecord[] articles = missionArticles
                .Where(article => article.ID == id)
                .ToArray();
            string ruleID = id
                is MissionIconKeys.ResearchShipDesign
                    or MissionIconKeys.ResearchFacilityDesign
                    or MissionIconKeys.ResearchTroopTraining
                ? MissionTypeIDs.Research
                : id;
            ContentPackEditorField[] specific = rules
                .SelectMany(record => fields[record][ruleID])
                .ToArray();
            ContentPackEditorField[] artwork = icons
                .Where(field =>
                    field.XmlElement.Parent.Element(nameof(MissionIconTheme.Key))?.Value == id
                    && FactionThemes.IsNeutral(
                        field.Record.Element.Element("FactionInstanceID")?.Value
                    )
                )
                .Concat(
                    ContentEditorContentSections.FactionMissionIconKeys.Contains(id)
                        ? themes
                            .Where(theme =>
                                !FactionThemes.IsNeutral(
                                    theme.Element.Element("FactionInstanceID")?.Value
                                )
                            )
                            .SelectMany(theme =>
                                ContentEditorContentSections.FactionMissionIconFields(theme, id)
                            )
                        : icons.Where(field =>
                            field.XmlElement.Parent.Element(nameof(MissionIconTheme.Key))?.Value
                                == id
                            && !FactionThemes.IsNeutral(
                                field.Record.Element.Element("FactionInstanceID")?.Value
                            )
                        )
                )
                .ToArray();
            ContentPackEditorRecord primary =
                articles.FirstOrDefault()
                ?? rules.FirstOrDefault()
                ?? artwork.FirstOrDefault()?.Record;
            if (primary != null)
                root.Children.Add(
                    new ContentEditorTreeNode(
                        "missions/" + id,
                        articles.FirstOrDefault()?.Name ?? ContentPackEditorField.FormatName(id),
                        1,
                        primary,
                        primary.Catalog,
                        articles
                            .SelectMany(article => article.GetFields())
                            .Concat(artwork)
                            .Concat(specific)
                            .ToArray(),
                        articles.Concat(artwork.Select(field => field.Record)).Distinct().ToArray(),
                        id
                    )
                );
        }
        return root;
    }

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
    /// Finds the first event in the sorted sidebar regardless of expansion state.
    /// </summary>
    /// <returns>The first event page, or null if the project has no events.</returns>
    internal ContentEditorTreeNode FirstEventPage() =>
        GetRowsForAll().FirstOrDefault(node => node.Record?.Kind == "GameEvent");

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
            foreach (
                ContentEditorTreeNode child in node.Children.Concat(node.MissionPages).Reverse()
            )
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
                && !node.IsMissionPresentation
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
    /// <returns>The unit category with exclusive and shared branches.</returns>
    private ContentEditorTreeNode CreateUnitGroup(
        string key,
        string caption,
        int depth,
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    )
    {
        ContentEditorTreeNode root = new(key, caption, depth);
        ContentPackEditorRecord[] records = catalogs
            .SelectMany(catalog => catalog.Records)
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
            record.Name,
            depth,
            record,
            record.Catalog,
            thumbnailAddress: record.Kind == nameof(MessageDefinition)
                ? ContentEditorPresentation.GetMessageDefinitionThumbnail(
                    record,
                    messageThumbnailThemes
                )
                : null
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
    private readonly string thumbnailAddress;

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
            if (thumbnailAddress != null)
                return thumbnailAddress;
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
    internal string InterfaceCategory { get; }
    internal string InterfacePanel { get; }
    internal ContentPackEditorCatalog MissionArticleCatalog { get; }
    internal IReadOnlyList<ContentEditorTreeNode> MissionPages { get; set; } =
        Array.Empty<ContentEditorTreeNode>();
    internal IReadOnlyList<ContentEditorMissionReport> MissionReports { get; set; } =
        Array.Empty<ContentEditorMissionReport>();
    internal bool IsMissionPresentation =>
        Fields != null
        && Key.StartsWith(
            ContentEditorContentSections.FactionMissionPresentationPrefix,
            StringComparison.Ordinal
        );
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
    /// <param name="missionArticleCatalog">The destination for an absent faction mission article.</param>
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
        ContentPackEditorCatalog missionArticleCatalog = null,
        string interfaceCategory = null,
        string interfacePanel = null,
        string thumbnailAddress = null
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
        MissionArticleCatalog = missionArticleCatalog;
        CreationCatalog = creationCatalog;
        CreationParent = creationParent;
        CreationFactionInstanceID = creationFactionInstanceID;
    }
}
