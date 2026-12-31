using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Rebellion.Game.ShipComponents;
using Rebellion.Util.Serialization;

/// <summary>
/// Validates and changes one authored member through a form control.
/// </summary>
public sealed class ContentPackEditorField
{
    private readonly ContentPackEditorRecord record;
    private readonly XElement element;
    private readonly bool list;
    private readonly XName itemName;
    private readonly bool numeric;
    private readonly XAttribute attribute;
    private readonly Type valueType;
    private readonly string groupOverride;
    private readonly Action attach;
    private readonly Action detach;
    private readonly XElement parentOverride;
    private readonly Type containerTypeOverride;

    internal Type ContainerType =>
        containerTypeOverride
        ?? ContentPackEditorFieldSchema.GetValueType(record.Element, Container ?? record.Element);

    public string Name { get; }
    public string Caption { get; }
    internal bool IsRecording => RecordingGroup != ContentEditorAudioGroup.Other;
    internal ContentEditorAudioGroup RecordingGroup { get; }

    internal bool IsRequiredShipRole =>
        (record.Kind, MemberName) is ("Starfighter", "Role") or ("CapitalShip", "Roles");
    public string HelpText => ContentPackEditorFieldMetadata.GetDescription(this);
    public IReadOnlyList<string> SectionPath { get; }
    public string Value =>
        attribute?.Value
        ?? (
            list
                ? string.Join(", ", element.Elements().Select(child => child.Value))
                : element.Value
        );
    public bool IsBoolean { get; }
    public bool IsNumber => numeric;
    public bool IsList => list;
    public bool CanInherit =>
        !IsRecording
        && !IsFixedCue
        && !IsIdentity
        && Document.CanInherit(element, Container, attribute?.Name);
    public bool IsInherited =>
        CanInherit && Document.IsSettingInherited(element, attribute?.Name, Container);

    internal bool IsFactionColor =>
        record.Kind == nameof(FactionTheme) && Group == nameof(FactionTheme.ColorScheme);
    internal bool IsProjectileColor =>
        MemberName == nameof(ProjectileData.ColorHex) && ContainerType == typeof(ProjectileData);
    internal bool IsExitArtwork =>
        MemberName
            is nameof(MainMenuControlLayout.ImagePath)
                or nameof(MainMenuControlLayout.AnimationImagePath)
        && Container?.Name == "Control"
        && (string)Container.Attribute(nameof(MainMenuControlLayout.ID)) == "ExitButton";
    internal bool IsExitAnimation =>
        MemberName == nameof(MainMenuControlLayout.AnimationImagePath) && IsExitArtwork;
    internal bool CanResetToDefault =>
        CanInherit
            ? !IsInherited && (!IsFactionColor || element.Parent != null)
            : IsFactionColor && !string.IsNullOrWhiteSpace(Value);
    public ContentPackEditorDocument Document => record.Catalog.Document;
    public string MemberName => attribute?.Name.LocalName ?? element.Name.LocalName;
    public bool IsFactionReference =>
        MemberName
            is "RecruitingFactionInstanceIDs"
                or "ManufacturingFactionInstanceIDs"
                or "VisibleToFactionIDs";
    public bool IsTraitReference => record.Kind == "Officer" && MemberName == "Traits";
    public bool IsMediaDirectory =>
        IsMedia
        && (
            MemberName.EndsWith("Root", StringComparison.Ordinal)
            || MemberName.EndsWith("Directories", StringComparison.Ordinal)
        );
    internal ContentPackEditorRecord Record => record;
    internal XElement XmlElement => element;
    internal XAttribute XmlAttribute => attribute;
    internal XName XmlAttributeName => attribute?.Name;
    internal XElement Container => parentOverride ?? element.Parent;
    internal bool IsIdentity =>
        ContentPackEditorCatalog.IsIdentityName(MemberName)
        && (attribute != null ? element == record.Element : element.Parent == record.Element);

    /// <summary>
    /// Explicit paths take precedence over named recordings. Only responses use variants.
    /// </summary>
    internal bool IsInactiveAdvisorAssignment
    {
        get
        {
            if (
                MemberName is not ("Audio" or "AudioOptions")
                || Group != nameof(FactionTheme.StrategyAdvisor)
            )
                return false;
            if (!string.IsNullOrWhiteSpace(Container.Element("AudioPath")?.Value))
                return true;
            if (Container.Parent?.Name == nameof(StrategyAdvisorNotificationTheme))
                return MemberName == "AudioOptions";
            return MemberName == "Audio" && Container.Element("AudioOptions")?.HasElements == true;
        }
    }

    internal string MediaRoot =>
        MediaType == ContentPackEditorMediaType.Audio && MemberName is "Audio" or "AudioOptions"
            ? element
                .Ancestors()
                .Select(parent => parent.Element("AudioRoot")?.Value)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                ?.Trim()
                .Replace('\\', '/')
            : null;
    public string Group =>
        groupOverride
        ?? element
            .AncestorsAndSelf()
            .TakeWhile(parent => parent != record.Element)
            .LastOrDefault()
            ?.Name.LocalName
        ?? MemberName;
    public IReadOnlyList<string> Choices =>
        MemberName is "DisallowedMissionTypeIDs" or "AllowedMissionTypeIDs"
            ? ContentPackEditorFieldSchema.MissionIDs
        : (list ? ContentPackEditorFieldSchema.GetItemType(valueType) : valueType)?.IsEnum == true
            ? Enum.GetNames(list ? ContentPackEditorFieldSchema.GetItemType(valueType) : valueType)
        : Array.Empty<string>();
    public IReadOnlyList<string> Values => list ? ReadListValues(element) : new[] { Value };

    internal bool IsStrategyPlaylist => IsList && ContainerType == typeof(StrategyMusicTheme);

    internal bool IsTacticalCue =>
        MemberName == "Paths" && ContainerType == typeof(Rebellion.Content.TacticalCombatCue);
    internal bool IsFixedCue => IsTacticalCue && Document.GameplayThemes != null;
    internal bool IsNamedRecording =>
        IsRecording || IsFixedCue || IsMediaDirectory || MediaRoot != null;
    internal bool IsOnlyRequiredAudioClip =>
        (IsTacticalCue || IsStrategyPlaylist) && !element.Elements().Skip(1).Any();

    public bool IsMedia => MediaType != ContentPackEditorMediaType.None;
    public ContentPackEditorMediaType MediaType { get; }
    public string[] MediaExtensions =>
        MediaType == ContentPackEditorMediaType.Audio ? new[] { ".wav", ".ogg", ".mp3" }
        : MediaType == ContentPackEditorMediaType.Model ? new[] { ".glb" }
        : MediaType == ContentPackEditorMediaType.Video ? new[] { ".mp4", ".webm" }
        : new[] { ".png", ".jpg", ".jpeg" };
    public bool IsMultiline =>
        MemberName is "Body" or "UnattributedBody"
        || element.Name.LocalName.Contains("Description", StringComparison.Ordinal)
        || Value.Contains('\n');
    public string Section { get; }

    /// <summary>
    /// Reads the displayed or inherited collection, including a single value authored under an alias.
    /// </summary>
    /// <param name="collection">The XML member in the selected content layer.</param>
    /// <returns>All authored slots in source order.</returns>
    internal string[] ReadListValues(XElement collection)
    {
        if (collection == null)
            return Array.Empty<string>();
        if (
            !collection.HasElements
            && SerializationMetadata.GetSingleItemCollectionName(
                ContainerType,
                collection.Name.LocalName
            ) != null
        )
            return collection.IsEmpty ? Array.Empty<string>() : new[] { collection.Value };
        return collection.Elements().Select(child => child.Value).ToArray();
    }

    /// <summary>
    /// Resolves a media value using its declared root when the format stores a clip name.
    /// </summary>
    /// <param name="value">The authored media value.</param>
    /// <returns>The content address used by the game.</returns>
    public string GetMediaAddress(string value)
    {
        return MediaRoot is string root
            ? StrategyAdvisorTheme.ResolveAudioPath(root, value)
            : value;
    }

    /// <summary>
    /// Identifies a field across inspector renders. Fixed recordings have no XML node in
    /// the document, so their owner, control and playback address identify the assignment.
    /// </summary>
    /// <param name="other">The candidate field in the current inspector.</param>
    /// <returns>Whether both fields identify the same assignment.</returns>
    internal bool SameAssignment(ContentPackEditorField other) =>
        IsRecording && other.IsRecording
            ? Record.Key == other.Record.Key
                && RecordingGroup == other.RecordingGroup
                && Group == other.Group
                && Caption == other.Caption
                && Value == other.Value
            : XmlElement == other.XmlElement && XmlAttributeName == other.XmlAttributeName;

    /// <summary>
    /// Creates a typed field whose XML is materialized only when a value is committed.
    /// </summary>
    /// <param name="record">The document record owning the field.</param>
    /// <param name="owner">The element that contains the field.</param>
    /// <param name="member">The serialized member name.</param>
    /// <param name="type">The declared scalar value type.</param>
    /// <param name="caption">The optional label shown in the inspector.</param>
    /// <param name="attachOwner">The optional action that attaches the detached owner.</param>
    /// <param name="containerTypeOverride">The declared type of a detached optional owner.</param>
    /// <param name="defaultValue">The effective value while the optional member is absent.</param>
    /// <returns>The existing or optional field for this member.</returns>
    internal static ContentPackEditorField CreateOptional(
        ContentPackEditorRecord record,
        XElement owner,
        string member,
        Type type,
        string caption = null,
        Action attachOwner = null,
        Type containerTypeOverride = null,
        string defaultValue = null
    )
    {
        XElement element =
            owner.Element(member)
            ?? new XElement(member, defaultValue ?? (type == typeof(int) ? "0" : string.Empty));
        return new ContentPackEditorField(
            record,
            element,
            member,
            attach: () =>
            {
                if (attachOwner != null)
                    attachOwner();
                else if (owner != record.Element && owner.Parent == null)
                    record.Element.Add(owner);
                if (element.Parent == null)
                    owner.Add(element);
            },
            valueTypeOverride: type,
            caption: caption,
            parentOverride: owner,
            containerTypeOverride: containerTypeOverride
        );
    }

    /// <summary>
    /// Wraps a tactical variant list, optionally attaching a new assignment on its first edit.
    /// </summary>
    /// <param name="theme">The owning theme.</param>
    /// <param name="paths">The cue's ordered paths, including silent slots.</param>
    /// <param name="attach">The action for a new, editable cue.</param>
    /// <returns>The audio list field for the cue.</returns>
    internal static ContentPackEditorField CombatCue(
        ContentPackEditorRecord theme,
        XElement paths,
        Action attach = null
    ) =>
        new(
            theme,
            paths,
            (string)paths.Parent.Attribute("Name"),
            attach: attach,
            valueTypeOverride: typeof(List<string>),
            groupOverride: nameof(FactionTheme.SpaceCombat),
            itemNameOverride: SerializationMetadata.GetCollectionItemName(
                typeof(Rebellion.Content.TacticalCombatCue),
                paths.Name.LocalName
            ),
            containerTypeOverride: typeof(Rebellion.Content.TacticalCombatCue)
        );

    /// <summary>
    /// Represents an existing file in the audio table without attaching a setting to the manifest.
    /// </summary>
    /// <param name="owner">The project record used to verify edit ownership.</param>
    /// <param name="address">The fixed content address of the recording.</param>
    /// <param name="group">The audio table heading.</param>
    /// <param name="caption">The cue label.</param>
    /// <param name="category">The playback category of the recording.</param>
    internal ContentPackEditorField(
        ContentPackEditorRecord owner,
        string address,
        string group,
        string caption,
        ContentEditorAudioGroup category
    )
        : this(
            owner,
            new XElement("AudioPath", address),
            caption,
            valueTypeOverride: typeof(string),
            groupOverride: group,
            caption: caption
        )
    {
        RecordingGroup = category;
    }

    /// <summary>
    /// Creates a form field over an existing XML member.
    /// </summary>
    /// <param name="record">The owning record.</param>
    /// <param name="element">The editable XML member.</param>
    /// <param name="name">The readable field label.</param>
    /// <param name="list">Whether the field edits a comma-separated scalar list.</param>
    /// <param name="attribute">The XML attribute edited by this field, when applicable.</param>
    /// <param name="attach">The optional delayed attachment of a new nested member.</param>
    /// <param name="valueTypeOverride">The declared scalar type for a new detached dictionary value.</param>
    /// <param name="groupOverride">The declared section for a new detached dictionary value.</param>
    /// <param name="caption">The short label displayed beside the value.</param>
    /// <param name="sectionPath">The containing form headings, separate from the field label.</param>
    /// <param name="detach">The optional removal of a collection entry when its value is cleared.</param>
    /// <param name="itemNameOverride">The serialized item name for a detached optional collection.</param>
    /// <param name="parentOverride">The containing object for an absent optional member.</param>
    /// <param name="containerTypeOverride">The declared type of a detached containing object.</param>
    internal ContentPackEditorField(
        ContentPackEditorRecord record,
        XElement element,
        string name,
        bool list = false,
        XAttribute attribute = null,
        Action attach = null,
        Type valueTypeOverride = null,
        string groupOverride = null,
        string caption = null,
        IReadOnlyList<string> sectionPath = null,
        Action detach = null,
        XName itemNameOverride = null,
        XElement parentOverride = null,
        Type containerTypeOverride = null
    )
    {
        this.record = record;
        this.element = element;
        this.attribute = attribute;
        this.attach = attach;
        this.detach = detach;
        this.parentOverride = parentOverride;
        this.containerTypeOverride = containerTypeOverride;
        this.groupOverride = groupOverride;
        valueType =
            valueTypeOverride
            ?? ContentPackEditorFieldSchema.GetValueType(record.Element, element, attribute);
        valueType = Nullable.GetUnderlyingType(valueType ?? typeof(string)) ?? valueType;
        Type itemType = ContentPackEditorFieldSchema.GetItemType(valueType);
        this.list = list || itemType != null && TypeHelper.IsScalar(itemType);
        itemName =
            itemNameOverride
            ?? element.Elements().FirstOrDefault()?.Name
            ?? ContentPackEditorFieldSchema.GetItemName(record.Element, element);
        Name = name;
        SectionPath = sectionPath ?? Array.Empty<string>();
        IsBoolean =
            !this.list
            && (valueType == typeof(bool) || valueType == null && bool.TryParse(Value, out _));
        numeric =
            !this.list
            && !IsBoolean
            && (
                valueType == null
                    ? decimal.TryParse(
                        Value,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out _
                    )
                    : valueType.IsPrimitive && valueType != typeof(char)
                        || valueType == typeof(decimal)
            );
        MediaType = ContentPackEditorFieldMetadata.GetMediaType(this);
        Caption = ContentPackEditorFieldMetadata.GetCaption(this, caption ?? name);
        Section = ContentPackEditorFieldMetadata.GetSection(this);
    }

    /// <summary>
    /// Checks scalar values using the declared serializer type before changing a document.
    /// </summary>
    /// <param name="values">The proposed scalar or list values.</param>
    internal void ValidateValues(IEnumerable<string> values)
    {
        if (IsStrategyPlaylist && (!values.Any() || values.Any(string.IsNullOrWhiteSpace)))
            throw new ArgumentException("Choose at least one track and fill every playlist slot.");
        if (IsRequiredShipRole && !values.Any(value => !string.IsNullOrWhiteSpace(value)))
            throw new ArgumentException(IsList ? "Choose at least one role." : "Choose a role.");
        Type type = list ? ContentPackEditorFieldSchema.GetItemType(valueType) : valueType;
        foreach (string value in values)
        {
            if (value.Length == 0 && detach != null)
                continue;
            ContentPackEditorFieldSchema.ValidateScalar(value, type);
            ContentEditorValueValidator.Validate(this, value);
            if (
                ContentPackEditorFieldMetadata.IsAIDecisionInterval(this)
                && (
                    !int.TryParse(
                        value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int interval
                    )
                    || interval < 1
                )
            )
                throw new ArgumentException(
                    "AI decision interval must be a positive whole number."
                );
            if (IsIdentity && string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("ID required.");
        }
    }

    /// <summary>
    /// Adds an imported media address to this member or its authored media list.
    /// </summary>
    /// <param name="address">The imported pack address.</param>
    internal void SetImportedAsset(string address)
    {
        if (list)
            SetListValues(Values.Append(address));
        else
            SetValue(address);
    }

    /// <summary>
    /// Replaces a scalar collection without treating punctuation inside an item as a separator.
    /// </summary>
    /// <param name="values">The complete ordered item collection.</param>
    internal void SetListValues(IEnumerable<string> values)
    {
        if (IsFixedCue)
            throw new InvalidOperationException(
                "Client-only mods can only replace existing combat recordings."
            );
        if (!list || itemName == null)
            throw new InvalidOperationException(
                "This member is not a supported scalar collection."
            );
        string[] replacement = values.ToArray();
        Type itemType = ContentPackEditorFieldSchema.GetItemType(valueType);
        foreach (string value in replacement)
            ContentPackEditorFieldSchema.ValidateScalar(value, itemType);
        if (Values.SequenceEqual(replacement))
            return;
        if (replacement.Length == 0 && detach != null)
        {
            detach();
            element.RemoveNodes();
            record.Catalog.Commit();
            return;
        }
        AttachOptionalMember();
        string name = SerializationMetadata.GetSingleItemCollectionName(ContainerType, MemberName);
        if (name != null)
            element.Name = name;
        element.ReplaceNodes(replacement.Select(value => new XElement(itemName, value)));
        record.Catalog.Commit();
    }

    /// <summary>
    /// Applies a validated form value and marks only its source catalog as changed.
    /// </summary>
    /// <param name="value">The user-authored value.</param>
    internal void SetValue(string value)
    {
        value ??= string.Empty;
        if (value == Value)
            return;
        if (value.Length == 0 && detach != null)
        {
            detach();
            if (attribute != null)
                attribute.Value = string.Empty;
            else
                element.Value = string.Empty;
            record.Catalog.Commit();
            return;
        }
        if (list)
        {
            SetListValues(
                value.Split(',').Select(item => item.Trim()).Where(item => item.Length > 0)
            );
            return;
        }
        ContentPackEditorFieldSchema.ValidateScalar(value, valueType);
        if (IsBoolean && !bool.TryParse(value, out _))
            throw new ArgumentException("Enter true or false.", nameof(value));
        if (
            numeric
            && !decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
        )
            throw new ArgumentException("Enter a number.", nameof(value));
        if (attribute != null)
        {
            if (
                element == record.Element
                && ContentPackEditorCatalog.IsIdentityName(attribute.Name.LocalName)
            )
            {
                if (string.IsNullOrWhiteSpace(value))
                    throw new ArgumentException("ID required.", nameof(value));
                if (
                    record.Catalog.Records.Any(candidate =>
                        candidate.Element != record.Element
                        && candidate.Element.Attribute(attribute.Name)?.Value == value
                    )
                )
                    throw new ArgumentException("ID already in use.", nameof(value));
            }
            AttachOptionalMember();
            attribute.Value = value;
            record.Catalog.Commit();
            return;
        }
        if (
            element.Parent == record.Element
            && element.Name.LocalName is "TypeID" or "InstanceID" or "ID"
        )
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new ArgumentException("ID required.", nameof(value));
            if (
                element
                    .Document.Descendants(element.Name)
                    .Any(candidate => candidate != element && candidate.Value == value)
            )
                throw new ArgumentException("ID already in use.", nameof(value));
        }
        AttachOptionalMember();
        if ((element.Name.LocalName is "PositionX" or "PositionY") && record.Catalog.IsMap)
        {
            if (
                !int.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int coordinate
                )
            )
                throw new ArgumentException("Enter a whole-number coordinate.", nameof(value));
            record.Catalog.Move(
                record,
                element.Name.LocalName == "PositionX" ? coordinate : record.X,
                element.Name.LocalName == "PositionY" ? coordinate : record.Y
            );
            return;
        }
        else
            element.Value = value;
        record.Catalog.Commit();
    }

    /// <summary>
    /// Restores a field's inherited value.
    /// </summary>
    internal void ResetToInherited()
    {
        Document.ResetSetting(element, attribute?.Name, Container);
    }

    /// <summary>
    /// Adds an absent optional member only after an actual edit has been validated.
    /// </summary>
    private void AttachOptionalMember()
    {
        attach?.Invoke();
        if (element != record.Element && element.Parent == null)
            record.Element.Add(element);
    }

    /// <summary>
    /// Converts member names into short sentence-case labels.
    /// </summary>
    /// <param name="name">The serialized member name.</param>
    /// <returns>The readable caption.</returns>
    internal static string FormatName(string name)
    {
        if (name == "HQInstanceID")
            return "HQ Instance ID";
        name = name.Replace("IDs", "Ids", StringComparison.Ordinal);
        string words = Regex.Replace(name, "([A-Z]+)([A-Z][a-z])", "$1 $2");
        words = Regex.Replace(words, "([a-z0-9])([A-Z])", "$1 $2");
        string caption =
            words.Length == 0
                ? words
                : char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();
        return Regex.Replace(
            caption,
            @"\b(hq|ids?|ai|ui|xml|x|y|z)\b",
            match =>
                match.Value.Equals("ids", StringComparison.OrdinalIgnoreCase)
                    ? "IDs"
                    : match.Value.ToUpperInvariant(),
            RegexOptions.IgnoreCase
        );
    }
}
