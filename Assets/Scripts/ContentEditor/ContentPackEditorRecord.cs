using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Edits one named unit, map item, event, or configuration record.
/// </summary>
public sealed class ContentPackEditorRecord
{
    private readonly Dictionary<string, ContentPackEditorField> pendingRatings = new Dictionary<
        string,
        ContentPackEditorField
    >(StringComparer.Ordinal);
    private IReadOnlyList<ContentPackEditorField> fields;
    private int fieldRevision;
    internal XElement Element { get; }
    public ContentPackEditorCatalog Catalog { get; }
    internal string AuthoredDisplayName
    {
        get
        {
            string displayName = Element.Element("DisplayName")?.Value;
            return string.IsNullOrWhiteSpace(displayName) ? null : displayName;
        }
    }
    internal bool IsEventOfficer => Kind == "Officer" && Element.Parent?.Name == "AddOfficer";
    public string Name => AuthoredDisplayName ?? Element.Element("Name")?.Value ?? ID;
    public string ID =>
        Element.Element("TypeID")?.Value
        ?? Element.Element("InstanceID")?.Value
        ?? Element.Element("ID")?.Value
        ?? Element.Attribute("ID")?.Value
        ?? Element.Name.LocalName;
    public string Kind =>
        Catalog?.Document.IsModManifest == true ? nameof(ContentModDefinition)
        : Element.Name.LocalName == ContentPackageManifest.RootName ? "ContentPack"
        : Element.Name.LocalName;
    public string Key =>
        Catalog.Document.Address
        + "#"
        + (
            IsEventOfficer ? EventOfficerKey
            : Kind == nameof(FactionTheme) ? FactionThemeKey
            : ContentPackEditorCatalog.GetIdentityValues(Element).Any() ? ID
            : Kind + "[" + Element.ElementsBeforeSelf(Element.Name).Count() + "]"
        );

    // A theme file can contain several factions in any order.
    private string FactionThemeKey
    {
        get
        {
            string id = (string)Element.Element(nameof(FactionTheme.FactionInstanceID));
            return "FactionTheme/"
                + (FactionThemes.IsNeutral(id) ? "DEFAULT" : Uri.EscapeDataString(id));
        }
    }

    // Mutually exclusive actions can introduce the same officer at different destinations.
    private string EventOfficerKey =>
        "event-officer/"
        + string.Join(
            "/",
            Element
                .Ancestors()
                .Reverse()
                .Select(node =>
                    node.Name.LocalName == "GameEvent" && node.Element("InstanceID") is XElement id
                        ? Uri.EscapeDataString(id.Value)
                        : node.Name.LocalName
                            + "["
                            + node.ElementsBeforeSelf(node.Name)
                                .Count()
                                .ToString(CultureInfo.InvariantCulture)
                            + "]"
                )
        );
    public string ImageAddress =>
        new[]
        {
            Element.Element("EncyclopediaImagePath")?.Value,
            Element.Element("DisplayImagePath")?.Value,
            Element.Element("ImagePath")?.Value,
            Element.Element("PlanetIconPath")?.Value,
        }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
    public int X => ContentPackEditorCatalog.ReadCoordinate(Element, "PositionX");
    public int Y => ContentPackEditorCatalog.ReadCoordinate(Element, "PositionY");
    public IReadOnlyList<ContentPackEditorRecord> Planets =>
        (Element.Element("Planets")?.Elements("Planet") ?? Enumerable.Empty<XElement>())
            .Select(element => new ContentPackEditorRecord(Catalog, element))
            .ToArray();

    internal XElement ShipComponents => Element.Element("Components");
    internal XElement ShipHardpoints => ShipComponents?.Element("Hardpoints");
    internal XElement SuperlaserSettings => Element.Element(nameof(CapitalShip.Superlaser));

    /// <summary>
    /// Wraps an existing record in its owning working catalog.
    /// </summary>
    /// <param name="catalog">The owning catalog.</param>
    /// <param name="element">The authored record.</param>
    internal ContentPackEditorRecord(ContentPackEditorCatalog catalog, XElement element)
    {
        Catalog = catalog;
        Element = element;
    }

    /// <summary>
    /// Reads the ship's mounts in the same order as the combat loader.
    /// </summary>
    /// <returns>The ship's hardpoints in authored order.</returns>
    internal IEnumerable<XElement> GetShipHardpoints() =>
        ShipHardpoints?.Elements(nameof(Hardpoint)) ?? Enumerable.Empty<XElement>();

    /// <summary>
    /// Lists the installed hardpoints and systems in their respective authored orders.
    /// </summary>
    /// <returns>The installed parts as editable XML elements.</returns>
    internal IEnumerable<XElement> GetShipComponents() =>
        GetShipHardpoints()
            .Concat(
                ShipComponents
                    ?.Elements()
                    .Where(part =>
                        typeof(ShipComponent).IsAssignableFrom(
                            ContentPackEditorFieldSchema.GetValueType(Element, part)
                        )
                    )
                    ?? Enumerable.Empty<XElement>()
            );

    /// <summary>
    /// Lists the physical parts and the station's separately commanded weapon.
    /// </summary>
    /// <returns>The rows shown in the Components tab.</returns>
    internal IEnumerable<XElement> GetShipInspectorParts() =>
        SuperlaserSettings is { } weapon
            ? GetShipComponents().Prepend(weapon)
            : GetShipComponents();

    /// <summary>
    /// Gets the ship's GLB address and creates its XML parent when edited.
    /// </summary>
    /// <returns>The editable model path.</returns>
    internal ContentPackEditorField GetShipModelPath() =>
        GetShipModelTextField(nameof(ShipModel.ModelPath), "Ship model");

    /// <summary>
    /// Provides an editable model setting that attaches to the record on its first edit.
    /// </summary>
    /// <param name="member">The serialized model member.</param>
    /// <param name="label">The field label.</param>
    /// <returns>The editable model setting.</returns>
    internal ContentPackEditorField GetShipModelTextField(string member, string label)
    {
        XElement model =
            Element.Element(nameof(CapitalShip.Model)) ?? new XElement(nameof(CapitalShip.Model));
        XElement field = model.Element(member) ?? new XElement(member);
        return new ContentPackEditorField(
            this,
            field,
            label,
            attach: () =>
            {
                if (model.Parent == null)
                {
                    if (Element.Element(nameof(CapitalShip.Model)) is { } current)
                        model = current;
                    else
                        Element.Add(model);
                }
                if (field.Parent == null)
                    model.AddFirst(field);
            },
            valueTypeOverride: typeof(string),
            groupOverride: nameof(CapitalShip.Model),
            parentOverride: model,
            containerTypeOverride: typeof(ShipModel)
        );
    }

    /// <summary>
    /// Gets the ordered fighter images for an explicit detail level.
    /// </summary>
    /// <param name="level">The selected LOD element.</param>
    /// <returns>The editable list of sprite paths.</returns>
    internal ContentPackEditorField GetShipSpritePaths(XElement level)
    {
        XElement paths =
            level.Element(nameof(LevelOfDetail.SpritePaths))
            ?? new XElement(nameof(LevelOfDetail.SpritePaths));
        return new ContentPackEditorField(
            this,
            paths,
            "Squadron sprites",
            attach: () =>
            {
                if (paths.Parent == null)
                    level.Add(paths);
            },
            valueTypeOverride: typeof(List<string>),
            itemNameOverride: "Path",
            groupOverride: nameof(CapitalShip.Model),
            parentOverride: level,
            containerTypeOverride: typeof(LevelOfDetail)
        );
    }

    /// <summary>
    /// Reads the ship model settings used to preview the current record.
    /// </summary>
    /// <returns>The authored model, or null when unavailable for preview.</returns>
    internal ShipModel ReadShipModel() =>
        (ShipModel)ReadPreviewValue(
            Element.Element(nameof(CapitalShip.Model)),
            typeof(ShipModel),
            out _
        );

    /// <summary>
    /// Reads the working record's superlaser settings for playback.
    /// </summary>
    /// <param name="error">The validation message when the settings cannot be read.</param>
    /// <returns>The authored settings, or null when unavailable for playback.</returns>
    internal Superlaser ReadShipSuperlaser(out string error) =>
        (Superlaser)ReadPreviewValue(SuperlaserSettings, typeof(Superlaser), out error);

    /// <summary>
    /// Reads an authored fragment for preview while leaving the working XML available to edit.
    /// </summary>
    /// <param name="element">The authored fragment, when present.</param>
    /// <param name="type">The serialized type represented by the fragment.</param>
    /// <param name="error">The serializer's validation message if reading fails.</param>
    /// <returns>The decoded value, or null when unavailable for preview.</returns>
    internal static object ReadPreviewValue(XElement element, Type type, out string error)
    {
        error = null;
        if (element == null)
            return null;
        try
        {
            using var reader = element.CreateReader();
            return new GameSerializer(
                type,
                new GameSerializerSettings { RootName = element.Name.LocalName }
            ).Deserialize(reader);
        }
        catch (Exception exception)
            when (exception
                    is FormatException
                        or OverflowException
                        or ArgumentException
                        or InvalidOperationException
                        or InvalidDataException
                        or XmlException
            )
        {
            error = exception.Message;
            return null;
        }
    }

    /// <summary>
    /// Projects editable members into grouped fields while retaining their XML nodes.
    /// </summary>
    /// <returns>The editable field collection.</returns>
    public IReadOnlyList<ContentPackEditorField> GetFields()
    {
        int revision = Catalog?.Revision ?? 0;
        if (
            fields != null
            && Catalog != null
            && fieldRevision == revision
            && Element.Document != null
        )
            return fields;

        ContentPackEditorDocument document = Catalog?.Document;
        fields = Element
            .Attributes()
            .Where(_ => document?.IsModManifest != true)
            .Select(attribute => new ContentPackEditorField(
                this,
                Element,
                ContentPackEditorField.FormatName(attribute.Name.LocalName),
                attribute: attribute
            ))
            .Concat(
                Element
                    .Elements()
                    .Where(element => element.Name.LocalName != "Planets")
                    .Where(element =>
                        document?.IsModPackOverlay != true
                        || !ContentPackLoader.IsModPackIdentityField(element.Name.LocalName)
                    )
                    .Where(element =>
                        document?.IsModManifest != true
                        || element.Name.LocalName is "DisplayName" or "Version"
                    )
                    .SelectMany(element =>
                        CreateFields(element, string.Empty, Array.Empty<string>())
                    )
            )
            .ToArray();
        if (
            Kind == nameof(FactionTheme)
            && Element.Element(nameof(FactionTheme.StrategyMusic)) is { } music
        )
            fields = fields.Concat(MissingStrategyPlaylists(music)).ToArray();
        if (Kind == nameof(FactionTheme) && document?.GameplayThemes != null)
            fields = fields
                .Where(field => !field.IsTacticalCue)
                .Concat(CombatRecordings(document.GameplayThemes))
                .ToArray();
        fieldRevision = revision;
        return fields;
    }

    /// <summary>
    /// Presents each absent situation in a configured soundtrack as an empty, editable
    /// playlist. A legacy single-track member already supplies its corresponding situation.
    /// </summary>
    /// <param name="music">The effective strategy music settings after inheritance.</param>
    /// <returns>Missing assignments that attach to the theme on the first edit.</returns>
    private IEnumerable<ContentPackEditorField> MissingStrategyPlaylists(XElement music)
    {
        Type type = typeof(StrategyMusicTheme);
        string[] playlists =
        {
            nameof(StrategyMusicTheme.NeutralTrackPaths),
            nameof(StrategyMusicTheme.StrongAdvantageTrackPaths),
            nameof(StrategyMusicTheme.AdvantageTrackPaths),
            nameof(StrategyMusicTheme.DisadvantageTrackPaths),
        };
        IEnumerable<string> present = music
            .Elements()
            .Select(child => SerializationMetadata.GetMemberIdentity(type, child.Name.LocalName));
        foreach (string member in playlists.Except(present, StringComparer.Ordinal))
        {
            XElement list = new(member);
            yield return new ContentPackEditorField(
                this,
                list,
                ContentPackEditorField.FormatName(member),
                attach: () =>
                {
                    if (list.Parent == null)
                        music.Add(list);
                },
                valueTypeOverride: typeof(List<string>),
                groupOverride: nameof(FactionTheme.StrategyMusic),
                itemNameOverride: SerializationMetadata.GetCollectionItemName(type, member)
                    ?? SerializationMetadata.GetElementName(typeof(string)),
                parentOverride: music
            );
        }
    }

    /// <summary>
    /// Exposes the scheduled combat recordings under the corresponding presentation theme.
    /// </summary>
    /// <param name="themes">The effective themes without client-only overlays.</param>
    /// <returns>Fixed variant lists owned by this faction or the shared theme.</returns>
    private IEnumerable<ContentPackEditorField> CombatRecordings(XElement themes)
    {
        XElement combat = ContentXmlOverrides
            .FindEquivalent(Element, themes)
            ?.Element(nameof(FactionTheme.SpaceCombat));
        if (combat == null)
            yield break;
        foreach (
            XElement paths in combat
                .Elements()
                .Where(bank => bank.Name.LocalName is "SoundEffects" or "VoiceSet")
                .Elements("Cue")
                .Elements("Paths")
        )
            yield return ContentPackEditorField.CombatCue(this, paths);
    }

    /// <summary>
    /// Projects a nested object's authored and optional fields without attaching absent members.
    /// </summary>
    /// <param name="owner">The attached object within this record.</param>
    /// <param name="sections">Optional section headings for fields displayed inside this object.</param>
    /// <returns>The typed fields in their declared member order.</returns>
    internal IReadOnlyList<ContentPackEditorField> GetFields(
        XElement owner,
        IReadOnlyList<string> sections = null
    )
    {
        if (owner == null)
            throw new ArgumentNullException(nameof(owner));
        if (owner != Element && !owner.Ancestors().Contains(Element))
            throw new ArgumentException("Choose an object in this record.", nameof(owner));
        var fields =
            sections == null
                ? GetFields()
                    .Where(field => field.XmlElement.AncestorsAndSelf().Contains(owner))
                    .ToList()
                : owner
                    .Elements()
                    .SelectMany(element => CreateFields(element, string.Empty, sections))
                    .ToList();
        Type ownerType =
            owner == Element
                ? ContentPackEditorFieldSchema.GetRecordType(owner)
                : ContentPackEditorFieldSchema.GetValueType(Element, owner);
        if (ownerType == null)
            return fields;
        if (ownerType == typeof(OfficerTraitModifier))
            foreach (string member in new[] { "Stat", "Amount", "Percent", "Scope" })
            {
                fields.RemoveAll(field => field.XmlElement == owner && field.MemberName == member);
                XAttribute attribute =
                    owner.Attribute(member)
                    ?? new(
                        member,
                        member switch
                        {
                            "Stat" => "None",
                            "Scope" => "Self",
                            _ => "0",
                        }
                    );
                fields.Add(
                    new ContentPackEditorField(
                        this,
                        owner,
                        ContentPackEditorField.FormatName(member),
                        attribute: attribute,
                        attach: () =>
                        {
                            if (attribute.Parent == null)
                                owner.Add(attribute);
                        },
                        parentOverride: owner,
                        valueTypeOverride: member switch
                        {
                            "Stat" => typeof(OfficerTraitStat),
                            "Scope" => typeof(OfficerTraitModifierScope),
                            _ => typeof(int),
                        }
                    )
                );
            }
        string[] optional = owner.Name.LocalName switch
        {
            "StartingOfficerRule" => new[]
            {
                "GalaxySizes",
                "DestinationTypeID",
                "DestinationInstanceID",
            },
            "StartingPlanet" => new[] { "PlanetTypeID", "VisibleToFactionIDs" },
            "WeightedFacilityEntry" => new[] { "TypeID" },
            "FixedFleet" => new[] { "PlanetTypeID", "TargetPlanets" },
            "HQFacilityLoadout" => new[] { "FactionID", "FacilityTypeIDs" },
            "Trait" => new[]
            {
                nameof(OfficerTraitDefinition.DisplayName),
                nameof(OfficerTraitDefinition.Description),
                nameof(OfficerTraitDefinition.DisplayImagePath),
            },
            _ => Array.Empty<string>(),
        };
        foreach (string member in optional)
        {
            XElement existing = owner.Element(member);
            bool list =
                ContentPackEditorFieldSchema.GetItemType(
                    SerializationMetadata.GetElementType(ownerType, member)
                ) != null;
            fields.RemoveAll(field =>
                field.XmlElement.Parent == owner && field.MemberName == member
            );
            XElement element = existing ?? new XElement(member);
            fields.Add(
                new ContentPackEditorField(
                    this,
                    element,
                    string.Join(
                        " / ",
                        owner.AncestorsAndSelf().Reverse().Select(item => item.Name.LocalName)
                    )
                        + " / "
                        + member,
                    attach: () =>
                        ContentEditorGenerationFactory.AttachMember(owner, element, ownerType),
                    valueTypeOverride: SerializationMetadata.GetElementType(ownerType, member),
                    parentOverride: owner,
                    caption: ContentPackEditorField.FormatName(member),
                    groupOverride: owner
                        .AncestorsAndSelf()
                        .TakeWhile(element => element != Element)
                        .LastOrDefault()
                        ?.Name.LocalName
                        ?? member,
                    detach: () =>
                    {
                        if (element.Parent != null)
                            element.Remove();
                    },
                    itemNameOverride: !list ? null
                        : member == "VisibleToFactionIDs" ? "FactionID"
                        : member == "TargetPlanets" ? "PlanetTypeID"
                        : SerializationMetadata.GetCollectionItemName(ownerType, member)
                            ?? SerializationMetadata.GetElementName(
                                ContentPackEditorFieldSchema.GetItemType(
                                    SerializationMetadata.GetElementType(ownerType, member)
                                )
                            )
                )
            );
        }
        string[] memberOrder = ownerType
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();
        return fields
            .OrderBy(field =>
                Array.IndexOf(
                    memberOrder,
                    field
                        .XmlElement.AncestorsAndSelf()
                        .FirstOrDefault(element => element.Parent == owner)
                        ?.Name.LocalName
                        ?? field.MemberName
                )
            )
            .ToArray();
    }

    /// <summary>
    /// Binds an optional dictionary entry to the ordinary validated project field contract.
    /// </summary>
    /// <param name="table">The existing probability table.</param>
    /// <param name="score">The row's threshold.</param>
    /// <param name="caption">The column's readable name.</param>
    /// <returns>A field supporting insertion, editing and clearing through project history.</returns>
    internal ContentPackEditorField GetTableField(XElement table, int score, string caption)
    {
        if (table?.Ancestors().Contains(Element) != true)
            throw new ArgumentException("Choose a table in this record.", nameof(table));
        if (
            ContentPackEditorFieldSchema.GetValueType(Element, table)
            != typeof(Dictionary<int, int>)
        )
            throw new ArgumentException("Choose a numeric lookup table.", nameof(table));
        string key = score.ToString(CultureInfo.InvariantCulture);
        XElement entry =
            table.Elements("Entry").FirstOrDefault(item => item.Element("Key")?.Value == key)
            ?? new XElement("Entry", new XElement("Key", key), new XElement("Value"));
        return new ContentPackEditorField(
            this,
            entry.Element("Value"),
            caption + " / " + key,
            valueTypeOverride: typeof(int),
            groupOverride: table
                .AncestorsAndSelf()
                .TakeWhile(element => element != Element)
                .Last()
                .Name.LocalName,
            attach: () =>
            {
                if (entry.Parent != null)
                    return;
                XElement next = table
                    .Elements("Entry")
                    .FirstOrDefault(item =>
                        int.Parse(item.Element("Key").Value, CultureInfo.InvariantCulture) > score
                    );
                if (next == null)
                    table.Add(entry);
                else
                    next.AddBeforeSelf(entry);
            },
            detach: () =>
            {
                if (entry.Parent != null)
                    entry.Remove();
            }
        );
    }

    /// <summary>
    /// Gets an authored member or an uncommitted optional member with its declared default value.
    /// </summary>
    /// <param name="memberName">The serialized member name.</param>
    /// <returns>The editable member, which is attached only when its value changes.</returns>
    public ContentPackEditorField GetField(string memberName)
    {
        XElement element = Element.Element(memberName);
        Type type = ContentPackEditorFieldSchema.GetValueType(
            Element,
            element ?? new XElement(memberName)
        );
        bool optional = Nullable.GetUnderlyingType(type ?? typeof(string)) != null;
        if (element == null)
        {
            element = new XElement(memberName);
            if (type == null)
                throw new InvalidOperationException(
                    "This record has no editable member named " + memberName + "."
                );
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (!optional && TypeHelper.IsScalar(type) && type != typeof(string))
                element.Value =
                    type == typeof(bool)
                        ? "false"
                        : Convert.ToString(
                            Activator.CreateInstance(type),
                            CultureInfo.InvariantCulture
                        );
        }
        return new ContentPackEditorField(
            this,
            element,
            ContentPackEditorField.FormatName(memberName),
            detach: optional ? () => element.Remove() : null,
            parentOverride: Element
        );
    }

    /// <summary>
    /// Gets a skill rating, treating an absent dictionary entry as zero until it is edited.
    /// </summary>
    /// <param name="skill">The serialized skill name.</param>
    /// <returns>The reversible rating field.</returns>
    public ContentPackEditorField GetRatingField(string skill)
    {
        if (pendingRatings.TryGetValue(skill, out ContentPackEditorField pending))
            return pending;
        XElement ratings = Element.Element("Ratings") ?? new XElement("Ratings");
        XElement entry =
            ratings.Elements("Entry").FirstOrDefault(item => item.Element("Key")?.Value == skill)
            ?? new XElement("Entry", new XElement("Key", skill), new XElement("Value", 0));
        ContentPackEditorField field = new ContentPackEditorField(
            this,
            entry.Element("Value"),
            ContentPackEditorField.FormatName(skill),
            valueTypeOverride: typeof(int),
            groupOverride: "Ratings",
            attach: () =>
            {
                XElement target = Element.Element("Ratings");
                if (target == null)
                {
                    target = ratings;
                    Element.Add(target);
                }
                if (entry.Parent == null)
                    target.Add(entry);
            }
        );
        pendingRatings.Add(skill, field);
        return field;
    }

    /// <summary>
    /// Recursively projects scalar and collection fields with readable dictionary keys.
    /// </summary>
    /// <param name="element">The member being projected.</param>
    /// <param name="prefix">The readable parent path.</param>
    /// <param name="sections">The containing form sections.</param>
    /// <param name="sectionCaption">The optional collection item's identifying heading.</param>
    /// <returns>The descendant editable fields.</returns>
    private IEnumerable<ContentPackEditorField> CreateFields(
        XElement element,
        string prefix,
        IReadOnlyList<string> sections,
        string sectionCaption = null
    )
    {
        string name = element.Name.LocalName;
        string label = ContentPackEditorField.FormatName(name);
        string caption = prefix + label;
        IReadOnlyList<string> childrenSections =
            name == "Value" && element.Parent?.Element("Key") != null
            || name.StartsWith("ArrayOf", StringComparison.Ordinal)
                ? sections
                : sections.Append(sectionCaption ?? label).ToArray();
        Type declaredType = ContentPackEditorFieldSchema.GetValueType(Element, element);
        Type declaredItemType = ContentPackEditorFieldSchema.GetItemType(declaredType);
        foreach (XAttribute attribute in element.Attributes())
            yield return new ContentPackEditorField(
                this,
                element,
                caption + " / " + ContentPackEditorField.FormatName(attribute.Name.LocalName),
                attribute: attribute,
                caption: ContentPackEditorField.FormatName(attribute.Name.LocalName),
                sectionPath: childrenSections
            );
        if (!element.HasElements)
        {
            if (declaredItemType != null && TypeHelper.IsScalar(declaredItemType))
            {
                yield return new ContentPackEditorField(
                    this,
                    element,
                    caption,
                    true,
                    caption: label,
                    sectionPath: sections
                );
                yield break;
            }
            if (declaredItemType != null)
                yield break;
            if (!element.HasAttributes || !string.IsNullOrEmpty(element.Value))
                yield return new ContentPackEditorField(
                    this,
                    element,
                    caption,
                    caption: label,
                    sectionPath: sections
                );
            yield break;
        }
        if (
            (
                declaredType == null
                || declaredItemType != null && TypeHelper.IsScalar(declaredItemType)
            )
            && element
                .Elements()
                .All(child =>
                    !child.HasElements
                    && !child.HasAttributes
                    && child.Name == element.Elements().First().Name
                )
        )
        {
            yield return new ContentPackEditorField(
                this,
                element,
                caption,
                true,
                caption: label,
                sectionPath: sections
            );
            yield break;
        }
        Dictionary<XName, int> counts = element
            .Elements()
            .GroupBy(child => child.Name)
            .ToDictionary(group => group.Key, group => group.Count());
        Dictionary<XName, int> indices = new Dictionary<XName, int>();
        foreach (XElement child in element.Elements())
        {
            indices.TryGetValue(child.Name, out int index);
            indices[child.Name] = ++index;
            if (child.Name.LocalName == "Entry" && child.Element("Key") != null)
            {
                XElement value = child.Element("Value");
                string key = child.Element("Key").Value;
                if (value == null)
                    continue;
                if (!value.HasElements)
                    yield return new ContentPackEditorField(
                        this,
                        value,
                        key,
                        sectionPath: childrenSections
                    );
                else
                    foreach (
                        ContentPackEditorField field in CreateFields(
                            value,
                            key + " / ",
                            childrenSections.Append(key).ToArray()
                        )
                    )
                        yield return field;
            }
            else
                foreach (
                    ContentPackEditorField field in CreateFields(
                        child,
                        caption + " / ",
                        childrenSections,
                        counts[child.Name] > 1
                        || declaredItemType != null
                        || child.Name.LocalName is "Message" or "NamePool"
                            ? CollectionCaption(child, index)
                            : null
                    )
                )
                    yield return field;
        }
    }

    /// <summary>
    /// Names collection entries by their authored identity instead of their serializer index.
    /// </summary>
    /// <param name="element">The collection entry.</param>
    /// <param name="index">The fallback one-based position.</param>
    /// <returns>The readable section heading.</returns>
    private static string CollectionCaption(XElement element, int index)
    {
        if (!string.IsNullOrWhiteSpace(element.Element("Availability")?.Value))
            return ContentPackEditorField.FormatName(element.Element("Availability").Value)
                + " resources";
        if (
            element.Name.LocalName == "NamePool"
            && !string.IsNullOrWhiteSpace(element.Element("NamePoolID")?.Value)
        )
            return "Pool " + element.Element("NamePoolID").Value;
        if (
            element.Name.LocalName == "Message"
            && !string.IsNullOrWhiteSpace(element.Element("Title")?.Value)
        )
            return element.Element("Title").Value;
        return ContentPackEditorField.FormatName(element.Name.LocalName) + " " + index;
    }
}
