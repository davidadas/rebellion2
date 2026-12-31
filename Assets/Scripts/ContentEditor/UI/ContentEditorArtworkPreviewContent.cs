using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Factions;
using Rebellion.Game.Units;
using UnityEngine;

/// <summary>
/// Resolves representative authored records and their real pack artwork for window previews.
/// </summary>
internal sealed class ContentEditorArtworkPreviewContent
{
    private static readonly string[] _factionAssignmentMembers =
    {
        "OwnerInstanceID",
        "RecruitingFactionInstanceIDs",
        "ManufacturingFactionInstanceIDs",
    };

    private readonly ContentAssets assets;
    private readonly Dictionary<Texture, ContentPackEditorField> fieldsByTexture = new();
    private readonly string factionDirectory;
    private readonly string factionInstanceID;
    private readonly FactionTheme theme;
    private readonly ContentPackEditorProject project;
    private readonly IReadOnlyList<ContentPackEditorRecord> records;

    /// <summary>
    /// Captures the working project's current records for one faction-themed preview pass.
    /// </summary>
    /// <param name="project">The working pack whose unsaved records are being previewed.</param>
    /// <param name="theme">The selected faction theme.</param>
    /// <param name="contentAssets">The working pack's resolved textures.</param>
    internal ContentEditorArtworkPreviewContent(
        ContentPackEditorProject project,
        FactionTheme theme,
        ContentAssets contentAssets
    )
    {
        if (project == null)
            throw new ArgumentNullException(nameof(project));
        if (theme == null)
            throw new ArgumentNullException(nameof(theme));
        this.project = project;
        this.theme = theme;
        assets = contentAssets ?? throw new ArgumentNullException(nameof(contentAssets));
        factionInstanceID = theme.FactionInstanceID;
        records = project.GetCatalogs().SelectMany(catalog => catalog.Records).ToArray();
        factionDirectory = records
            .Where(record => record.Kind == "Faction")
            .Where(record => record.Element.Element("ID")?.Value == factionInstanceID)
            .Select(record => record.Catalog.Faction)
            .FirstOrDefault(value => !string.Equals(value, "Shared", StringComparison.Ordinal));
    }

    /// <summary>
    /// Gets faction-appropriate records of one kind in stable authored order.
    /// </summary>
    /// <param name="kind">The serialized record kind.</param>
    /// <param name="maximumCount">The maximum number of records to return.</param>
    /// <returns>Representative records backed by their configured textures.</returns>
    internal IReadOnlyList<ContentEditorArtworkPreviewEntity> GetEntities(
        string kind,
        int maximumCount
    )
    {
        if (string.IsNullOrWhiteSpace(kind))
            throw new ArgumentException("A record kind is required.", nameof(kind));
        if (maximumCount < 1)
            throw new ArgumentOutOfRangeException(nameof(maximumCount));

        return records
            .Where(record => string.Equals(record.Kind, kind, StringComparison.Ordinal))
            .Where(HasDisplayArtwork)
            .Select(record => new { Record = record, Affinity = GetFactionAffinity(record) })
            .Where(item => item.Affinity >= 0)
            .OrderBy(item => item.Affinity)
            .ThenBy(item => item.Record.Catalog.Document.Address, StringComparer.Ordinal)
            .ThenBy(item => item.Record.Name, StringComparer.Ordinal)
            .Take(maximumCount)
            .Select(item => CreateEntity(item.Record))
            .ToArray();
    }

    /// <summary>
    /// Gets the first faction-appropriate record from the requested kinds.
    /// </summary>
    /// <param name="kinds">Record kinds in preference order.</param>
    /// <returns>The first available record, or an empty placeholder.</returns>
    internal ContentEditorArtworkPreviewEntity GetFirst(params string[] kinds)
    {
        foreach (string kind in kinds ?? Array.Empty<string>())
        {
            ContentEditorArtworkPreviewEntity entity = GetEntities(kind, 1).FirstOrDefault();
            if (entity != null)
                return entity;
        }

        return ContentEditorArtworkPreviewEntity.Empty;
    }

    /// <summary>
    /// Gets the pack's shared backdrop for comparing galaxy markers across factions.
    /// </summary>
    /// <returns>The neutral galaxy background, when configured.</returns>
    internal GalaxyBackground GetNeutralGalaxyBackground() =>
        ContentEditorPresentation.GetNeutralTheme(project)?.GalaxyBackground;

    /// <summary>
    /// Gets the artwork the gameplay mission window would show for this faction.
    /// </summary>
    /// <param name="key">The mission icon key.</param>
    /// <param name="small">Whether to load the list icon.</param>
    /// <returns>The resolved icon texture, when configured.</returns>
    internal Texture2D GetMissionIconTexture(string key, bool small) =>
        assets.GetTexture(theme.MissionIcons?.GetImagePath(key, small));

    /// <summary>
    /// Gets the Finder tabs in the order used by the gameplay view.
    /// </summary>
    /// <param name="mode">The active Finder category.</param>
    /// <returns>The semantic tabs for this preview.</returns>
    internal IReadOnlyList<FinderWindowTab> GetFinderTabs(FinderMode mode)
    {
        IEnumerable<XElement> paths =
            records
                .FirstOrDefault(record => record.Catalog.Document.Address == "Pack/pack.xml")
                ?.Element.Element("FactionPaths")
                ?.Elements("Path")
            ?? Enumerable.Empty<XElement>();
        Faction[] factions = paths
            .Select(path =>
                records
                    .FirstOrDefault(record =>
                        record.Catalog.Document.Address == "Pack/" + path.Value.Replace('\\', '/')
                    )
                    ?.Element.Element("FactionDataPath")
                    ?.Value
            )
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .SelectMany(path =>
                records.Where(record =>
                    record.Kind == nameof(Faction)
                    && record.Catalog.Document.Address == "Pack/" + path.Replace('\\', '/')
                )
            )
            .Select(record => new Faction
            {
                InstanceID = record.Element.Element("InstanceID")?.Value,
                DisplayName = record.Name,
            })
            .ToArray();
        return FinderWindowTabCatalog.Create(mode, factions, factionInstanceID);
    }

    /// <summary>
    /// Resolves a button by its owner, preferring the displayed state when both images exist.
    /// </summary>
    /// <param name="fields">The artwork available on the current surface.</param>
    /// <param name="window">The strategy window member.</param>
    /// <param name="button">The button member within that window.</param>
    /// <param name="state">The image member in use.</param>
    /// <param name="faction">The owning faction for tabs drawn from another theme.</param>
    /// <returns>The matching field, or null for a button with only prefab artwork.</returns>
    internal static ContentPackEditorField GetButtonField(
        IReadOnlyList<ContentPackEditorField> fields,
        string window,
        string button,
        string state,
        string faction = null
    )
    {
        return fields
            .Where(field =>
                field.IsMedia
                && field.Container?.Name == button
                && field.Container.Parent?.Name == window
                && (
                    faction == null
                    || field.Record.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
                        == faction
                )
            )
            .OrderByDescending(field => !string.IsNullOrWhiteSpace(field.Value))
            .ThenByDescending(field => field.MemberName == state)
            .ThenByDescending(field =>
                field.MemberName != nameof(WindowButtonImageTheme.DisabledImagePath)
            )
            .FirstOrDefault();
    }

    /// <summary>
    /// Identifies the button that supplies a tab's layout, including tabs drawn with prefab artwork.
    /// </summary>
    /// <param name="tab">The tab represented by the rendered slot.</param>
    /// <returns>The button member and the faction whose theme supplies it.</returns>
    internal (string Button, string Faction) GetFinderTabSource(FinderWindowTab tab)
    {
        string button = tab.Kind switch
        {
            FinderWindowTabKind.Faction => nameof(FinderWindowTheme.SystemsButton),
            FinderWindowTabKind.Neutral => nameof(FinderWindowTheme.NeutralSystemsButton),
            FinderWindowTabKind.Unexplored => nameof(FinderWindowTheme.UnexploredSystemsButton),
            _ => nameof(FinderWindowTheme.AllSystemsButton),
        };
        string faction = tab.FactionInstanceId ?? factionInstanceID;
        if (
            faction != factionInstanceID
            && !records.Any(record =>
                record.Kind == nameof(FactionTheme)
                && record.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value == faction
                && record
                    .Element.Element(nameof(FactionTheme.StrategyWindows))
                    ?.Element(nameof(StrategyWindowsTheme.Finder))
                    ?.Element(nameof(FinderWindowTheme.SystemsButton)) != null
            )
        )
            faction = factionInstanceID;
        return (button, faction);
    }

    /// <summary>
    /// Gets the current artwork for one faction without opening a game session.
    /// </summary>
    /// <param name="instanceID">The faction whose artwork is requested.</param>
    /// <returns>The authored faction theme, or null when no theme is configured.</returns>
    internal FactionTheme GetFactionTheme(string instanceID) =>
        instanceID == factionInstanceID
            ? theme
            : ContentEditorPresentation
                .GetFactionThemes(project)
                .Select(item => item.Theme)
                .FirstOrDefault(candidate => candidate.FactionInstanceID == instanceID);

    /// <summary>
    /// Selects a representative target for the mission previews.
    /// </summary>
    /// <returns>The first authored planet, or null when the pack has no planets.</returns>
    internal ContentPackEditorRecord GetFirstPlanet() =>
        GetPlanetSectors().SelectMany(sector => sector.Planets).FirstOrDefault();

    /// <summary>
    /// Gets every authored planet sector in the working pack's stable catalog order.
    /// </summary>
    /// <returns>The complete effective galaxy definition.</returns>
    internal IReadOnlyList<ContentPackEditorRecord> GetPlanetSectors()
    {
        return records
            .Where(record => string.Equals(record.Kind, "PlanetSector", StringComparison.Ordinal))
            .ToArray();
    }

    /// <summary>
    /// Finds the exact authored field that supplied one representative rendered texture.
    /// </summary>
    /// <param name="texture">The rendered texture.</param>
    /// <returns>The supplying field, or null for non-record artwork.</returns>
    internal ContentPackEditorField FindField(Texture texture) =>
        texture != null && fieldsByTexture.TryGetValue(texture, out ContentPackEditorField field)
            ? field
            : null;

    /// <summary>
    /// Determines how closely one record belongs to the selected faction.
    /// </summary>
    /// <param name="record">The authored record.</param>
    /// <returns>A lower preferred score, or -1 when the record belongs to another faction.</returns>
    private int GetFactionAffinity(ContentPackEditorRecord record)
    {
        string catalogFaction = record.Catalog.Faction;
        if (!string.Equals(catalogFaction, "Shared", StringComparison.Ordinal))
        {
            return
                string.IsNullOrEmpty(factionDirectory)
                || string.Equals(catalogFaction, factionDirectory, StringComparison.Ordinal)
                ? 0
                : -1;
        }

        string[] assignments = _factionAssignmentMembers
            .Select(member => record.Element.Element(member))
            .Where(element => element != null)
            .SelectMany(GetAssignmentValues)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (assignments.Length == 0)
            return 2;
        return assignments.Contains(factionInstanceID, StringComparer.Ordinal) ? 1 : -1;
    }

    /// <summary>
    /// Reads scalar and collection-shaped faction assignments from one member.
    /// </summary>
    /// <param name="element">The assignment member.</param>
    /// <returns>Its authored faction identifiers.</returns>
    private static IEnumerable<string> GetAssignmentValues(XElement element)
    {
        return element.HasElements
            ? element.Elements().Select(child => child.Value)
            : new[] { element.Value };
    }

    /// <summary>
    /// Reports whether one record supplies artwork that can be shown in a gameplay window.
    /// </summary>
    /// <param name="record">The authored record.</param>
    /// <returns>True when at least one supported display member has a value.</returns>
    private static bool HasDisplayArtwork(ContentPackEditorRecord record)
    {
        return new[]
        {
            "SmallDisplayImagePath",
            "DisplayImagePath",
            "MessageImagePath",
            "EncyclopediaImagePath",
        }.Any(member => !string.IsNullOrWhiteSpace(record.Element.Element(member)?.Value));
    }

    /// <summary>
    /// Resolves one editable record into the textures required by the preview renderers.
    /// </summary>
    /// <param name="record">The authored record.</param>
    /// <returns>The record's current presentation.</returns>
    private ContentEditorArtworkPreviewEntity CreateEntity(ContentPackEditorRecord record)
    {
        Texture2D display = Resolve(record, "DisplayImagePath");
        Texture2D small = Resolve(record, "SmallDisplayImagePath") ?? display;
        int.TryParse(record.Element.Element("MaintenanceCost")?.Value, out int maintenanceCost);
        string descriptionMember =
            record.Kind == nameof(CapitalShip)
                ? ContentEditorContentSections.EncyclopediaDescriptionMember(record)
                : "EncyclopediaDescription";
        return new ContentEditorArtworkPreviewEntity(
            record.Name,
            small,
            display ?? small,
            Resolve(record, "MessageImagePath") ?? display ?? small,
            Resolve(record, "EncyclopediaImagePath") ?? display ?? small,
            ResolveEncyclopediaBackground(record),
            record.Element.Element(descriptionMember)?.Value,
            maintenanceCost
        );
    }

    /// <summary>
    /// Resolves the authored override or the encyclopedia entry owner's faction background.
    /// </summary>
    /// <param name="record">The editable record shown by the preview.</param>
    /// <returns>The optional background texture.</returns>
    private Texture2D ResolveEncyclopediaBackground(ContentPackEditorRecord record)
    {
        string assignmentMember = record.Kind switch
        {
            "Officer" => "RecruitingFactionInstanceIDs",
            "CapitalShip" or "Starfighter" => "ManufacturingFactionInstanceIDs",
            _ => null,
        };
        if (assignmentMember == null)
            return null;

        const string overrideMember = ContentEditorUnitArtworkLayout.BackgroundMember;
        if (!string.IsNullOrWhiteSpace(record.Element.Element(overrideMember)?.Value))
            return Resolve(record, overrideMember);

        string owner = record.Element.Element("OwnerInstanceID")?.Value;
        if (
            string.IsNullOrEmpty(owner)
            && record.Element.Element(assignmentMember) is XElement assignment
        )
        {
            string[] assignedFactions = GetAssignmentValues(assignment).Take(2).ToArray();
            if (assignedFactions.Length == 1)
                owner = assignedFactions[0];
        }

        if (string.IsNullOrWhiteSpace(owner))
            return null;
        FactionTheme ownerTheme = GetFactionTheme(owner);
        return assets.GetTexture(ownerTheme?.ArtworkDefaults?.GetBackgroundImagePath(record.Kind));
    }

    /// <summary>
    /// Resolves one optional image member from an authored record.
    /// </summary>
    /// <param name="record">The editable record.</param>
    /// <param name="member">The image-path member.</param>
    /// <returns>The configured texture, or null when the member is empty.</returns>
    private Texture2D Resolve(ContentPackEditorRecord record, string member)
    {
        ContentPackEditorField field = record
            .GetFields()
            .FirstOrDefault(candidate => candidate.MemberName == member);
        string address = field?.Value;
        if (string.IsNullOrWhiteSpace(address))
            return null;
        Texture2D texture = assets.GetTexture(field.GetMediaAddress(address));
        if (texture != null && !fieldsByTexture.ContainsKey(texture))
            fieldsByTexture.Add(texture, field);
        return texture;
    }
}

/// <summary>
/// Contains the real authored presentation of one representative preview entity.
/// </summary>
internal sealed class ContentEditorArtworkPreviewEntity
{
    internal static readonly ContentEditorArtworkPreviewEntity Empty = new(
        string.Empty,
        null,
        null,
        null,
        null,
        null,
        string.Empty,
        0
    );

    internal string Name { get; }

    internal Texture2D SmallTexture { get; }

    internal Texture2D DisplayTexture { get; }

    internal Texture2D MessageTexture { get; }

    internal Texture2D EncyclopediaTexture { get; }

    internal Texture2D EncyclopediaBackground { get; }

    internal string EncyclopediaDescription { get; }

    internal int MaintenanceCost { get; }

    /// <summary>
    /// Creates one immutable authored-entity presentation.
    /// </summary>
    /// <param name="name">The configured display name.</param>
    /// <param name="smallTexture">The compact gameplay texture.</param>
    /// <param name="displayTexture">The regular gameplay texture.</param>
    /// <param name="messageTexture">The message texture.</param>
    /// <param name="encyclopediaTexture">The encyclopedia texture.</param>
    /// <param name="encyclopediaBackground">The background rendered underneath the encyclopedia texture.</param>
    /// <param name="encyclopediaDescription">The encyclopedia description.</param>
    /// <param name="maintenanceCost">The authored maintenance cost for one instance.</param>
    internal ContentEditorArtworkPreviewEntity(
        string name,
        Texture2D smallTexture,
        Texture2D displayTexture,
        Texture2D messageTexture,
        Texture2D encyclopediaTexture,
        Texture2D encyclopediaBackground,
        string encyclopediaDescription,
        int maintenanceCost
    )
    {
        Name = name ?? string.Empty;
        SmallTexture = smallTexture;
        DisplayTexture = displayTexture;
        MessageTexture = messageTexture;
        EncyclopediaTexture = encyclopediaTexture;
        EncyclopediaBackground = encyclopediaBackground;
        EncyclopediaDescription = encyclopediaDescription ?? string.Empty;
        MaintenanceCost = maintenanceCost;
    }
}
