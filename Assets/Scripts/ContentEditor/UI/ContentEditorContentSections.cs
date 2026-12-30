using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Missions;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Projects related authored content into task-oriented inspector and navigation sections.
/// </summary>
internal static class ContentEditorContentSections
{
    internal static readonly IReadOnlyList<string> FactionMissionIconKeys =
        ContentPackEditorFieldSchema
            .MissionIDs.Where(id => id != MissionTypeIDs.Research)
            .Select(id => MissionIconKeys.GetMissionIconKey(id))
            .Concat(
                new[]
                {
                    MissionIconKeys.ResearchShipDesign,
                    MissionIconKeys.ResearchFacilityDesign,
                    MissionIconKeys.ResearchTroopTraining,
                }
            )
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

    private static readonly string[] _factionArtworkDefaultMembers =
    {
        nameof(FactionArtworkDefaults.OfficerBackgroundImagePath),
        nameof(FactionArtworkDefaults.CapitalShipBackgroundImagePath),
        nameof(FactionArtworkDefaults.StarfighterBackgroundImagePath),
    };

    private static readonly string[] _factionColorMembers =
    {
        nameof(FactionColorScheme.PrimaryColorHex),
        nameof(FactionColorScheme.HighlightTextColorHex),
        nameof(FactionColorScheme.SelectionColorHex),
        nameof(FactionColorScheme.ActiveWindowTitleColorHex),
        nameof(FactionColorScheme.InactiveWindowTitleColorHex),
        nameof(FactionColorScheme.ActiveBuildingPaneColorHex),
        nameof(FactionColorScheme.InactiveBuildingPaneColorHex),
        nameof(FactionColorScheme.PlanetMarkerColorHex),
    };

    internal static readonly string[] GenerationSections =
    {
        "Galaxy",
        "Officers",
        "Buildings",
        "Units",
        "Resources",
        "Support",
        "Balance",
    };

    internal static readonly string[] FactionArtworkCategories =
    {
        "Advisor",
        "Combat",
        CombatResultsCategory,
        ConstructionCategory,
        MissionCreateCategory,
        "Defense window",
        "Encyclopedia",
        FacilitiesCategory,
        FinderCategory,
        "Fleet window",
        GalacticInformationDisplayCategory,
        "Messages",
        "Missions",
        "Planet sector",
        "Status window",
        "Strategy view",
        "Window title bars",
    };

    internal const string NeutralThemePageKey = "factions/neutral-theme";
    internal const string MapMarkersPageKey = "galaxy/map-icons";
    internal const string CombatResultsCategory = "Combat results";
    internal const string ConstructionCategory = "Construction window";
    internal const string FacilitiesCategory = "Facilities window";
    internal const string FinderCategory = "Finder";
    internal const string GalacticInformationDisplayCategory = "Galactic information display";
    internal const string MissionCreateCategory = "Create mission";
    internal const string PlanetSectorCategory = "Planet sector";
    internal const string PlanetSectorWindowPageKey = "interfaces/window-controls";
    internal const string PlanetWindowHeaderPageKey = "interfaces/planet-window-header";
    internal const string ConfirmationWindowPageKey = "interfaces/confirmation-window";
    internal const string CutscenesSection = "Cutscenes";
    internal const string ModelSection = "Model";
    internal const string ComponentsSection = "Components";

    private static readonly string[] _boundsAxes = { "X", "Y", "Z" };

    private static readonly string[] _factionCutsceneMembers =
    {
        nameof(FactionTheme.IntroCutscenePath),
        nameof(FactionTheme.VictoryCutscenePath),
        nameof(FactionTheme.DefeatCutscenePath),
        nameof(FactionTheme.HeadquartersDestroyedCutscenePath),
    };

    /// <summary>
    /// Projects the faction's campaign video slots, including optional slots with no authored path.
    /// </summary>
    /// <param name="theme">The faction's presentation record, when assigned.</param>
    /// <returns>The editable campaign video fields in playback-related order.</returns>
    internal static IEnumerable<ContentPackEditorField> FactionCutsceneFields(
        ContentPackEditorRecord theme
    ) =>
        theme == null
            ? Enumerable.Empty<ContentPackEditorField>()
            : _factionCutsceneMembers.Select(theme.GetField);

    /// <summary>
    /// Routes ship components and model settings to their owning tabs.
    /// </summary>
    /// <param name="field">The authoring field.</param>
    /// <returns>The inspector tab, or null for fields that use the standard layout.</returns>
    internal static string GetShipSection(ContentPackEditorField field) =>
        field.Record.Kind is not (nameof(CapitalShip) or nameof(Starfighter))
            ? null
            : field.Group switch
            {
                ComponentsSection or nameof(CapitalShip.Superlaser) => ComponentsSection,
                nameof(CapitalShip.Model)
                or nameof(CapitalShip.Bounds)
                or nameof(CapitalShip.MovementCollision) => ModelSection,
                _ => null,
            };

    /// <summary>
    /// Identifies ship artwork fields handled by the model viewer's picker.
    /// </summary>
    /// <param name="field">The ship field being displayed.</param>
    /// <returns>Whether the viewer provides its own picker for the field.</returns>
    internal static bool UsesShipModelPicker(ContentPackEditorField field) =>
        ContentPackEditorFieldMetadata.IsShipModelPath(field)
        || field.ContainerType == typeof(LevelOfDetail)
        || field.MemberName == nameof(ShipModel.LevelOfDetails)
            && field.ContainerType == typeof(ShipModel);

    /// <summary>
    /// Finds the installed component that owns a form field.
    /// </summary>
    /// <param name="field">The authoring field.</param>
    /// <returns>The owning component, or null for hull and other fields.</returns>
    internal static XElement GetShipComponent(ContentPackEditorField field)
    {
        if (field.Record.Kind is not (nameof(CapitalShip) or nameof(Starfighter)))
            return null;

        XElement parts = field.Record.ShipComponents;
        XElement layout = field.Record.ShipHardpoints;
        XElement element = field.XmlElement;
        return (element.Parent == null ? field.Container ?? element : element)
            .AncestorsAndSelf()
            .FirstOrDefault(node =>
                node == field.Record.SuperlaserSettings
                || parts != null && node.Parent == parts && node != layout
                || layout != null && node.Parent == layout && node.Name == nameof(Hardpoint)
            );
    }

    /// <summary>
    /// Reads the authored box for preview while leaving invalid values available to edit.
    /// </summary>
    /// <param name="element">The bounds XML when authored.</param>
    /// <returns>The decoded box, or null when unavailable for preview.</returns>
    internal static ComponentBounds ReadBounds(XElement element) =>
        (ComponentBounds)
            ContentPackEditorRecord.ReadPreviewValue(element, typeof(ComponentBounds), out _);

    /// <summary>
    /// Binds all six box coordinates even when the authored vectors omit a zero value.
    /// </summary>
    /// <param name="ship">The ship containing the box.</param>
    /// <param name="bounds">The box element being edited.</param>
    /// <returns>The center and size fields in XYZ order.</returns>
    internal static IEnumerable<ContentPackEditorField> BoundsFields(
        ContentPackEditorRecord ship,
        XElement bounds
    )
    {
        bool component = bounds.Parent != ship.Element;
        string heading = component ? "Component bounds" : "Hull bounds";
        foreach (
            string member in new[] { nameof(ComponentBounds.Center), nameof(ComponentBounds.Size) }
        )
        {
            XElement vector = bounds.Element(member) ?? new XElement(member);
            foreach (string axis in _boundsAxes)
            {
                XAttribute value = vector.Attribute(axis) ?? new XAttribute(axis, 0f);
                yield return new ContentPackEditorField(
                    ship,
                    vector,
                    $"{heading} / {member} / {axis}",
                    attribute: value,
                    attach: () =>
                    {
                        if (vector.Parent == null)
                            bounds.Add(vector);
                        if (value.Parent == null)
                            vector.Add(value);
                    },
                    valueTypeOverride: typeof(float),
                    groupOverride: component ? ComponentsSection : nameof(ShipComponent.Bounds),
                    caption: axis,
                    sectionPath: new[] { member }
                );
            }
        }
    }

    /// <summary>
    /// Pairs the editor's installed parts with the same data the game loads.
    /// </summary>
    /// <param name="ship">The ship record being edited.</param>
    /// <returns>The installed parts and the data read from their XML.</returns>
    internal static (XElement Element, ShipComponent Component)[] ReadShipComponents(
        ContentPackEditorRecord ship
    )
    {
        return ship.GetShipComponents().Select(ReadComponent).ToArray();

        (XElement, ShipComponent) ReadComponent(XElement element)
        {
            Type type = ContentPackEditorFieldSchema.GetValueType(ship.Element, element);
            if (
                ContentPackEditorRecord.ReadPreviewValue(element, type, out _) is ShipComponent part
            )
                return (element, part);

            // The form still binds the authored XML, even when the preview needs defaults.
            XElement preview = new(element);
            var elements = element
                .DescendantsAndSelf()
                .Zip(preview.DescendantsAndSelf(), (source, copy) => (source, copy))
                .ToArray();
            foreach (var (source, copy) in elements)
            {
                if (!source.HasElements && InvalidValue(source.Value, source))
                    copy.Remove();
                else
                    foreach (XAttribute attribute in source.Attributes())
                        if (InvalidValue(attribute.Value, source, attribute))
                            copy.Attribute(attribute.Name)?.Remove();
            }
            if (
                ContentPackEditorRecord.ReadPreviewValue(preview, type, out _)
                is ShipComponent repaired
            )
                return (element, repaired);

            var fallback = (ShipComponent)Activator.CreateInstance(type);
            fallback.ComponentID = (string)element.Attribute(nameof(ShipComponent.ComponentID));
            return (element, fallback);
        }

        bool InvalidValue(string value, XElement source, XAttribute attribute = null)
        {
            try
            {
                ContentPackEditorFieldSchema.ValidateScalar(
                    value,
                    ContentPackEditorFieldSchema.GetValueType(ship.Element, source, attribute)
                );
                return false;
            }
            catch (ArgumentException)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Reads hardpoints through the game serializer.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <returns>Each authored element paired with the combat model used in the preview.</returns>
    internal static (XElement Element, Hardpoint Component)[] ReadShipHardpoints(
        ContentPackEditorRecord ship
    )
    {
        return ReadShipComponents(ship)
            .Where(entry => entry.Component is Hardpoint)
            .Select(entry => (entry.Element, (Hardpoint)entry.Component))
            .ToArray();
    }

    /// <summary>
    /// Exposes the editable statistics of the selected component.
    /// </summary>
    /// <param name="ship">The ship record being edited.</param>
    /// <param name="part">The selected part's XML.</param>
    /// <param name="data">The component data read from that XML.</param>
    /// <returns>The fields shown in the component inspector.</returns>
    internal static IEnumerable<ContentPackEditorField> ShipComponentFields(
        ContentPackEditorRecord ship,
        XElement part,
        ShipComponent data
    )
    {
        switch (data)
        {
            case ShieldGenerator:
                yield return Field(nameof(ShieldGenerator.Capacity), typeof(int), "0");
                yield return Field(
                    nameof(ShieldGenerator.RechargeRate),
                    typeof(int),
                    "0",
                    "Recharge rate"
                );
                break;
            case Hyperdrive:
                yield return Field(nameof(Hyperdrive.Rating), typeof(int), "0");
                break;
            case StarfighterBay:
                yield return Field(nameof(StarfighterBay.Capacity), typeof(int), "0");
                yield return Field(
                    nameof(StarfighterBay.LaunchDelaySeconds),
                    typeof(double?),
                    "",
                    "Launch delay (s)"
                );
                break;
            case TractorBeam:
                yield return Field(nameof(TractorBeam.Power), typeof(int), "0");
                yield return Field(nameof(TractorBeam.Range), typeof(int), "0");
                break;
        }
        yield return Field(nameof(ShipComponent.Health), typeof(double), "100", "Health");
        yield return Field(nameof(ShipComponent.Targetable), typeof(bool), "false", "Targetable");

        ContentPackEditorField Field(
            string member,
            Type type,
            string fallback,
            string label = null
        ) => ShipComponentField(ship, part, member, type, fallback, label);
    }

    /// <summary>
    /// Binds an installed part's setting and creates missing XML when edited.
    /// </summary>
    /// <param name="ship">The record containing the part.</param>
    /// <param name="component">The installed part's XML.</param>
    /// <param name="member">The serialized member name.</param>
    /// <param name="type">The declared value type.</param>
    /// <param name="defaultValue">The displayed value when the member is absent.</param>
    /// <param name="caption">The optional field label.</param>
    /// <returns>The editable field.</returns>
    internal static ContentPackEditorField ShipComponentField(
        ContentPackEditorRecord ship,
        XElement component,
        string member,
        Type type,
        string defaultValue = "",
        string caption = null
    )
    {
        XElement value = component.Element(member) ?? new XElement(member, defaultValue);
        return new ContentPackEditorField(
            ship,
            value,
            member,
            attach: () =>
            {
                if (value.Parent == null)
                    component.Add(value);
            },
            valueTypeOverride: type,
            groupOverride: ComponentsSection,
            caption: caption ?? ContentPackEditorField.FormatName(member),
            detach: defaultValue.Length == 0 ? () => value.Remove() : null,
            parentOverride: component
        );
    }

    /// <summary>
    /// Shows the selected bank's active settings and writes optional fields only when edited.
    /// </summary>
    /// <param name="record">The record being edited.</param>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <param name="data">The current mount settings resolved from XML.</param>
    /// <param name="bankIndex">The selected bank in authored order.</param>
    /// <returns>The editable settings for the selected bank.</returns>
    internal static IReadOnlyList<ContentPackEditorField> WeaponBankFields(
        ContentPackEditorRecord record,
        XElement mount,
        Hardpoint data,
        int bankIndex = 0
    )
    {
        XElement bank = mount
            .Element(nameof(Hardpoint.Banks))
            ?.Elements("Bank")
            .ElementAtOrDefault(bankIndex);
        if (bank == null)
            return Array.Empty<ContentPackEditorField>();
        XElement projectile =
            bank.Element(nameof(WeaponBank.Projectile))
            ?? new XElement(nameof(WeaponBank.Projectile));
        XElement cooldown =
            bank.Element(nameof(WeaponBank.RandomCooldownSeconds))
            ?? new XElement(nameof(WeaponBank.RandomCooldownSeconds));
        var fields = new List<ContentPackEditorField>();
        string[] weaponSection = { ComponentsSection, "Bank settings" };
        string[] timingSection = weaponSection.Append("Firing").ToArray();

        Add(
            bank,
            typeof(WeaponBank),
            nameof(WeaponBank.WeaponType),
            weaponSection,
            nameof(HardpointWeaponType.None),
            "Weapon type"
        );
        Add(bank, typeof(WeaponBank), nameof(WeaponBank.Range), weaponSection, "0");
        Add(
            bank,
            typeof(WeaponBank),
            nameof(WeaponBank.FiringSoundPaths),
            timingSection,
            "",
            "Firing sounds"
        );
        if (bank.Element(nameof(WeaponBank.FiringSequence)) == null)
            Add(bank, typeof(WeaponBank), nameof(WeaponBank.ShotsPerVolley), timingSection, "1");
        Add(
            cooldown,
            typeof(CooldownRange),
            nameof(CooldownRange.Min),
            timingSection,
            "",
            "Min cooldown (s)"
        );
        Add(
            cooldown,
            typeof(CooldownRange),
            nameof(CooldownRange.Max),
            timingSection,
            "",
            "Max cooldown (s)"
        );
        bool hasCooldown =
            data.Banks?.ElementAtOrDefault(bankIndex)?.RandomCooldownSeconds
            is { Min: not null }
                or { Max: not null };
        if (hasCooldown || bank.Element(nameof(WeaponBank.FireIntervalSeconds)) != null)
            Add(
                bank,
                typeof(WeaponBank),
                nameof(WeaponBank.FireIntervalSeconds),
                timingSection,
                "0",
                "Time between shots (s)"
            );
        if (hasCooldown || bank.Element(nameof(WeaponBank.Accuracy)) != null)
            Add(bank, typeof(WeaponBank), nameof(WeaponBank.Accuracy), timingSection, "");
        string[] projectileSection = weaponSection.Append("Projectile").ToArray();
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.Damage),
            projectileSection,
            "0",
            "Damage per shot"
        );
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.DeliveryMode),
            projectileSection,
            ""
        );
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.Speed),
            projectileSection,
            "0"
        );
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.Length),
            projectileSection,
            "0"
        );
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.Width),
            projectileSection,
            "0"
        );
        Add(
            projectile,
            typeof(ProjectileData),
            nameof(ProjectileData.ColorHex),
            projectileSection,
            "",
            "Color"
        );
        AddImpact(
            "Shield impact",
            nameof(ProjectileData.ShieldImpactSoundPaths),
            nameof(ProjectileData.ShieldImpactEffect)
        );
        AddImpact(
            "Hull impact",
            nameof(ProjectileData.HullImpactSoundPaths),
            nameof(ProjectileData.HullImpactEffect)
        );
        fields.AddRange(
            record
                .GetFields(bank, weaponSection)
                .Where(ContentEditorInspectorLayout.IsUsedWeaponBankField)
                .Where(field =>
                    !fields.Any(displayed =>
                        displayed.XmlElement == field.XmlElement
                        && displayed.XmlAttributeName == field.XmlAttributeName
                    )
                )
        );
        return fields;

        void AddImpact(string label, string soundMember, string effectMember)
        {
            string[] section = weaponSection.Append(label).ToArray();
            XElement effect = projectile.Element(effectMember) ?? new XElement(effectMember);
            Add(projectile, typeof(ProjectileData), soundMember, section, "", "Sounds");
            Add(
                effect,
                typeof(CombatEffect),
                nameof(CombatEffect.FramePaths),
                section,
                "",
                "Animation frames"
            );
            Add(
                effect,
                typeof(CombatEffect),
                nameof(CombatEffect.ModelPath),
                section,
                "",
                "Effect model"
            );
            bool hasFrames = effect.Element(nameof(CombatEffect.FramePaths))?.HasElements == true;
            if (!hasFrames && effect.Element(nameof(CombatEffect.ModelPath)) == null)
                return;

            Add(effect, typeof(CombatEffect), nameof(CombatEffect.Size), section, "1");
            Add(
                effect,
                typeof(CombatEffect),
                nameof(CombatEffect.DurationSeconds),
                section,
                "",
                "Duration (s)"
            );
            if (hasFrames)
            {
                Add(
                    effect,
                    typeof(CombatEffect),
                    nameof(CombatEffect.OriginX),
                    section,
                    "0",
                    "Horizontal anchor"
                );
                Add(
                    effect,
                    typeof(CombatEffect),
                    nameof(CombatEffect.OriginY),
                    section,
                    "0",
                    "Vertical anchor"
                );
            }
            Add(
                effect,
                typeof(ProjectileImpactEffect),
                nameof(ProjectileImpactEffect.CapitalShipsOnly),
                section,
                "false",
                "Capital ships only"
            );
        }

        void Add(
            XElement owner,
            Type type,
            string member,
            string[] section,
            string defaultValue,
            string caption = null
        )
        {
            Type attributeType = SerializationMetadata.GetAttributeType(type, member);
            Type valueType = attributeType ?? SerializationMetadata.GetElementType(type, member);
            bool effectAsset =
                type == typeof(CombatEffect)
                && member is nameof(CombatEffect.FramePaths) or nameof(CombatEffect.ModelPath);

            XAttribute attribute =
                attributeType == null
                    ? null
                    : owner.Attribute(member) ?? new XAttribute(member, defaultValue);
            XElement element =
                attribute != null
                    ? owner
                    : owner.Element(member) ?? new XElement(member, defaultValue);
            fields.Add(
                new ContentPackEditorField(
                    record,
                    element,
                    string.Join(" / ", section.Append(member)),
                    attribute: attribute,
                    attach: () =>
                    {
                        if (owner == projectile || owner == cooldown)
                            Attach(bank, owner);
                        if (type == typeof(CombatEffect))
                        {
                            Attach(bank, projectile);
                            Attach(projectile, owner);
                            if (effectAsset)
                            {
                                string alternate =
                                    member == nameof(CombatEffect.ModelPath)
                                        ? nameof(CombatEffect.FramePaths)
                                        : nameof(CombatEffect.ModelPath);
                                owner.Element(alternate)?.Remove();
                            }
                        }
                        if (attribute == null)
                            Attach(owner, element);
                        else if (attribute.Parent == null)
                            owner.Add(attribute);
                    },
                    valueTypeOverride: valueType,
                    itemNameOverride: valueType == typeof(List<string>) ? "Path" : null,
                    groupOverride: ComponentsSection,
                    caption: caption ?? ContentPackEditorField.FormatName(member),
                    sectionPath: section,
                    detach: defaultValue.Length == 0 ? RemoveOptionalMember : null,
                    parentOverride: attribute == null ? owner : owner.Parent ?? bank,
                    containerTypeOverride: type
                )
            );

            void RemoveOptionalMember()
            {
                if (attribute == null)
                {
                    if (element.Parent != null)
                        element.Remove();
                    if (
                        effectAsset
                        && owner.Parent != null
                        && owner.Element(nameof(CombatEffect.FramePaths)) == null
                        && owner.Element(nameof(CombatEffect.ModelPath)) == null
                    )
                        owner.Remove();
                }
                else if (attribute.Parent != null)
                {
                    attribute.Remove();
                    if (!owner.HasAttributes && !owner.Nodes().Any())
                        owner.Remove();
                }
            }
        }

        static void Attach(XElement owner, XElement member)
        {
            if (member.Parent == null)
                owner.Add(member);
        }
    }

    /// <summary>
    /// Finds the authored positioning and aiming settings for the mount.
    /// </summary>
    /// <param name="ship">The record containing the hardpoint.</param>
    /// <param name="mount">The hardpoint being edited.</param>
    /// <returns>The pivot, aiming, and muzzle fields.</returns>
    internal static IEnumerable<ContentPackEditorField> TurretFields(
        ContentPackEditorRecord ship,
        XElement mount
    ) =>
        ship.GetFields(mount)
            .Where(field =>
                field
                    .XmlElement.AncestorsAndSelf()
                    .FirstOrDefault(node => node.Parent == mount)
                    ?.Name.LocalName
                    is nameof(Hardpoint.YawPivot)
                        or nameof(Hardpoint.PitchPivot)
                        or nameof(Hardpoint.Targeting)
                        or nameof(Hardpoint.Muzzles)
            );

    /// <summary>
    /// Separates faction authoring tasks while retaining their existing XML documents.
    /// </summary>
    /// <param name="field">The faction field or associated reference article field.</param>
    /// <param name="neutral">Whether the field belongs to the neutral theme.</param>
    /// <returns>The inspector tab containing the field.</returns>
    internal static string FactionSection(ContentPackEditorField field, bool neutral = false) =>
        field.Record.Kind == "EncyclopediaEntry" ? "Encyclopedia"
        : IsFactionBackgroundField(field) ? "Default backgrounds"
        : field.Group == nameof(FactionTheme.ColorScheme) ? "Colors"
        : !neutral
        && field.Record.Kind == nameof(FactionTheme)
        && _factionCutsceneMembers.Contains(field.MemberName)
            ? CutscenesSection
        : field.Record.Kind == nameof(FactionTheme)
        && (
            field.Group == nameof(FactionTheme.ConfirmDialogTheme)
            || field.MemberName == nameof(FactionTheme.SavedGameSlotIconImagePath)
        )
            ? "Advanced"
        : neutral
            ? IsFactionInterfaceField(field, neutral: true) ? "Interfaces"
                : "Advanced"
        : IsFactionArtworkField(field) ? "Interfaces"
        : field.IsMediaDirectory ? "Advanced"
        : field.Record.Element.Element(nameof(ContentFactionDefinition.FactionDataPath)) != null
            ? IsIdentityArtworkField(field) ? "General"
                : "Advanced"
        : field.Group switch
        {
            "ShipNamePools" => "Ship names",
            "Messages" => "Messages",
            _ => "General",
        };

    /// <summary>
    /// Identifies artwork edited alongside the record's name in Identity.
    /// </summary>
    /// <param name="field">The authored property.</param>
    /// <returns>Whether the property's picker belongs to Identity.</returns>
    internal static bool IsIdentityArtworkField(ContentPackEditorField field) =>
        field.MemberName == nameof(ContentFactionDefinition.EditorIconImagePath)
        || field.Record.Kind == "Trait"
            && field.MemberName == nameof(OfficerTraitDefinition.DisplayImagePath);

    /// <summary>
    /// Identifies discrete image artwork authored by a faction theme.
    /// </summary>
    /// <param name="field">A theme property.</param>
    /// <returns>Whether the property is editable standalone faction artwork.</returns>
    internal static bool IsFactionArtworkField(ContentPackEditorField field) =>
        field.Record.Kind == nameof(FactionTheme)
        && field.MediaType == ContentPackEditorMediaType.Image
        && !field.IsMediaDirectory;

    /// <summary>
    /// Identifies faction backgrounds retained for unit artwork workflows.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <returns>Whether the field belongs to the background editor instead of interface theming.</returns>
    internal static bool IsFactionBackgroundField(ContentPackEditorField field) =>
        IsFactionArtworkField(field) && field.Group == nameof(FactionTheme.ArtworkDefaults);

    /// <summary>
    /// Identifies a keyed large or small mission icon in the owning faction theme.
    /// </summary>
    /// <param name="field">The editable media field.</param>
    /// <returns>True for a mission icon field, including an optional unassigned image.</returns>
    internal static bool IsFactionMissionIcon(ContentPackEditorField field) =>
        field.Record.Kind == nameof(FactionTheme)
        && field.MediaType == ContentPackEditorMediaType.Image
        && field.Group == nameof(FactionTheme.MissionIcons);

    /// <summary>
    /// Maps mission art variants to the mission type used by gameplay rules.
    /// </summary>
    /// <param name="mission">The mission page's identifier or research icon key.</param>
    /// <returns>The mission type configured in faction rules.</returns>
    internal static string GetMissionTypeID(string mission) =>
        mission
            is MissionIconKeys.ResearchShipDesign
                or MissionIconKeys.ResearchFacilityDesign
                or MissionIconKeys.ResearchTroopTraining
            ? MissionTypeIDs.Research
            : mission;

    /// <summary>
    /// Projects both icon slots for a mission, creating missing XML only when a value is assigned.
    /// </summary>
    /// <param name="theme">The faction theme that owns the icon set.</param>
    /// <param name="key">The mission icon key read by the strategy windows.</param>
    /// <returns>The large and small image fields.</returns>
    internal static IReadOnlyList<ContentPackEditorField> FactionMissionIconFields(
        ContentPackEditorRecord theme,
        string key
    )
    {
        XElement icon = theme
            .Element.Element(nameof(FactionTheme.MissionIcons))
            ?.Element(nameof(MissionIconSetTheme.Icons))
            ?.Elements(nameof(MissionIconTheme))
            .FirstOrDefault(item => item.Element(nameof(MissionIconTheme.Key))?.Value == key);
        XElement owner =
            icon
            ?? new XElement(
                nameof(MissionIconTheme),
                new XElement(nameof(MissionIconTheme.Key), key)
            );
        return new[]
        {
            MissionIconField(
                theme,
                owner,
                nameof(MissionIconTheme.LargeImagePath),
                "Mission setup icon"
            ),
            MissionIconField(
                theme,
                owner,
                nameof(MissionIconTheme.SmallImagePath),
                "Mission list icon"
            ),
        };
    }

    /// <summary>
    /// Binds one icon to its theme and prepares any missing parent elements for the first edit.
    /// </summary>
    /// <param name="theme">The editable faction theme.</param>
    /// <param name="icon">The existing or pending keyed icon entry.</param>
    /// <param name="member">The serialized image member.</param>
    /// <param name="caption">The display label for this use of the icon.</param>
    /// <returns>The editable image field.</returns>
    private static ContentPackEditorField MissionIconField(
        ContentPackEditorRecord theme,
        XElement icon,
        string member,
        string caption
    )
    {
        XElement element = icon.Element(member) ?? new XElement(member);
        return new ContentPackEditorField(
            theme,
            element,
            caption,
            attach: () =>
            {
                if (icon.Parent == null)
                {
                    XElement set = theme.Element.Element(nameof(FactionTheme.MissionIcons));
                    if (set == null)
                        theme.Element.Add(set = new XElement(nameof(FactionTheme.MissionIcons)));
                    XElement icons = set.Element(nameof(MissionIconSetTheme.Icons));
                    if (icons == null)
                        set.Add(icons = new XElement(nameof(MissionIconSetTheme.Icons)));
                    icons.Add(icon);
                }
                if (element.Parent == null)
                    icon.Add(element);
            },
            valueTypeOverride: typeof(string),
            groupOverride: nameof(FactionTheme.MissionIcons),
            caption: caption,
            detach: () => element.Remove(),
            parentOverride: icon
        );
    }

    /// <summary>
    /// Identifies faction-theme images that are rendered by an interface surface.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <param name="neutral">Whether the fields belong to the neutral theme.</param>
    /// <returns>Whether the field belongs to the interface browser.</returns>
    internal static bool IsFactionInterfaceField(
        ContentPackEditorField field,
        bool neutral = false
    ) =>
        (
            IsFactionArtworkField(field)
            || IsWindowRegionField(field)
            || IsPlanetaryResultPositionField(field)
        )
        && field.Group != nameof(FactionTheme.ConfirmDialogTheme)
        && !IsFactionBackgroundField(field)
        && !IsUnusedUnitTileField(field)
        && !IsRemovedMixedPlanetMarker(field)
        && field.Group != nameof(FactionTheme.MissionIcons)
        && FactionArtworkCategory(field) is not (null or "Galaxy map icons")
        && (!neutral || IsNeutralInterfaceArtwork(field));

    /// <summary>
    /// Names the gameplay window represented by an interface page.
    /// </summary>
    /// <param name="category">The stable editor category.</param>
    /// <returns>The window's user-facing name.</returns>
    internal static string InterfaceName(string category) =>
        category switch
        {
            "Advisor" => "Advisor report window",
            "Combat" => "Combat preview",
            "Encyclopedia" => "Finder window (encyclopedia)",
            "Messages" => "Messages window",
            "Missions" => "Missions window",
            "Planet sector" => "Planet sector window",
            "Strategy view" => "Strategy screen",
            _ => category,
        };

    /// <summary>
    /// Gets the stable navigation key for a window's interface editor.
    /// </summary>
    /// <param name="category">The interface surface name.</param>
    /// <returns>The corresponding interface page key.</returns>
    internal static string GetInterfacePageKey(string category) =>
        category == PlanetSectorCategory
            ? PlanetSectorWindowPageKey
            : "interfaces/surfaces/" + category.ToLowerInvariant().Replace(' ', '-');

    /// <summary>
    /// Selects the artwork for interfaces that use the neutral theme instead of the player's theme.
    /// </summary>
    /// <param name="field">A neutral-theme image field.</param>
    /// <returns>Whether the field belongs to a neutral interface surface.</returns>
    private static bool IsNeutralInterfaceArtwork(ContentPackEditorField field) =>
        FactionArtworkCategory(field) switch
        {
            "Strategy view" or "Advisor" => false,
            "Missions" or MissionCreateCategory or "Messages" => false,
            "Planet sector" => field.Group == nameof(FactionTheme.StrategyBookmarkIcons)
                || field
                    .XmlElement.Ancestors()
                    .Any(element =>
                        element.Name.LocalName
                        == nameof(PlanetOverlayTheme.PlanetSectorShipyardOverlays)
                    )
                || (
                    field.XmlElement.Parent?.Parent?.Name.LocalName
                        == nameof(PlanetOverlayTheme.PlanetOverlayIcons)
                    && field.XmlElement.Parent.Name.LocalName
                        is nameof(PlanetOverlayIcons.Buildings)
                            or nameof(PlanetOverlayIcons.Defenses)
                ),
            _ => true,
        };

    /// <summary>
    /// Identifies coordinates belonging to the supported window-region layouts.
    /// </summary>
    /// <param name="field">The authored coordinate or dimension.</param>
    /// <returns>Whether the field belongs to a window's region layout.</returns>
    internal static bool IsWindowRegionField(ContentPackEditorField field) =>
        field.Record.Kind == nameof(FactionTheme)
        && field.XmlElement.Parent?.Parent?.Name.LocalName is "Layout" or "ConstructionLayout"
        && field.XmlElement.Parent.Parent.Parent?.Name.LocalName
            is "Status"
                or "Missions"
                or nameof(StrategyWindowsTheme.MissionCreate)
                or "Messages"
                or "Fleet"
                or "Facility"
                or "AdvisorReport"
                or "Encyclopedia"
                or "Finder"
                or "BattleAlert"
                or "Defense";

    /// <summary>
    /// Identifies a coordinate stored in one of the strategy advisor's placement rectangles.
    /// </summary>
    /// <param name="field">The theme field to inspect.</param>
    /// <returns>Whether this coordinate can be edited on the strategy surface.</returns>
    internal static bool IsAdvisorPlacementField(ContentPackEditorField field) =>
        field.Record.Kind == "FactionTheme"
        && field.MemberName
            is nameof(SourceRectLayout.X)
                or nameof(SourceRectLayout.Y)
                or nameof(SourceRectLayout.Width)
                or nameof(SourceRectLayout.Height)
        && field.XmlElement.Parent?.Name.LocalName
            is nameof(StrategyAdvisorTheme.ProtocolSourceLayout)
                or nameof(StrategyAdvisorTheme.DroidSourceLayout)
        && field.XmlElement.Parent.Parent?.Name.LocalName == nameof(FactionTheme.StrategyAdvisor);

    /// <summary>
    /// Identifies serialized unit-tile images that have no interface consumer.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <returns>Whether the image is retained only for content compatibility.</returns>
    private static bool IsUnusedUnitTileField(ContentPackEditorField field)
    {
        if (
            !field
                .XmlElement.Ancestors()
                .Any(element => element.Name.LocalName == nameof(PlanetOverlayTheme.UnitTileIcons))
        )
            return false;
        return field.MemberName
            is nameof(UnitTileIcons.FleetTileImagePath)
                or nameof(UnitTileIcons.MissionTileImagePath)
                or nameof(UnitTileIcons.DefaultTileImagePath)
                or nameof(UnitTileIcons.FleetConstructionLargeImagePath);
    }

    /// <summary>
    /// Identifies the legacy mixed-ownership marker that is not exposed by the faction interface
    /// editor.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <returns>Whether the field is the removed mixed planet marker.</returns>
    private static bool IsRemovedMixedPlanetMarker(ContentPackEditorField field) =>
        field.MemberName == nameof(PlanetIcons.Mixed)
        && field
            .XmlElement.Ancestors()
            .Any(element => element.Name.LocalName == nameof(GalaxyBackground.PlanetIcons));

    /// <summary>
    /// Projects all faction image properties while retaining their authored hierarchy.
    /// </summary>
    /// <param name="theme">The effective faction theme.</param>
    /// <param name="neutral">Whether this is the pack's neutral theme.</param>
    /// <returns>The icon fields backed by their existing XML elements.</returns>
    internal static IReadOnlyList<ContentPackEditorField> FactionArtworkFields(
        ContentPackEditorRecord theme,
        bool neutral = false
    )
    {
        if (theme == null)
            return Array.Empty<ContentPackEditorField>();
        List<ContentPackEditorField> fields = theme
            .GetFields()
            .Where(IsFactionArtworkField)
            .ToList();
        XElement defaults = theme.Element.Element(nameof(FactionTheme.ArtworkDefaults));
        XElement owner = defaults ?? new XElement(nameof(FactionTheme.ArtworkDefaults));
        foreach (string member in neutral ? Array.Empty<string>() : _factionArtworkDefaultMembers)
        {
            if (
                fields.Any(field =>
                    field.Group == nameof(FactionTheme.ArtworkDefaults)
                    && field.MemberName == member
                )
            )
                continue;
            XElement element = defaults?.Element(member) ?? new XElement(member);
            fields.Add(
                new ContentPackEditorField(
                    theme,
                    element,
                    nameof(FactionTheme.ArtworkDefaults) + " / " + member,
                    attach: () =>
                    {
                        if (owner.Parent == null)
                            theme.Element.Add(owner);
                        if (element.Parent == null)
                            owner.Add(element);
                    },
                    valueTypeOverride: typeof(string),
                    groupOverride: nameof(FactionTheme.ArtworkDefaults),
                    caption: ContentPackEditorField.FormatName(member),
                    sectionPath: new[] { "Default backgrounds" },
                    parentOverride: owner
                )
            );
        }
        fields.AddRange(FactionColorFields(theme));
        return fields;
    }

    /// <summary>
    /// Offers the galaxy markers for a theme, attaching missing artwork settings on the first edit.
    /// </summary>
    /// <param name="theme">The faction or neutral theme that owns the markers.</param>
    /// <returns>The regular stars, unexplored planet, and faction headquarters images.</returns>
    internal static IEnumerable<ContentPackEditorField> MapMarkerFields(
        ContentPackEditorRecord theme
    )
    {
        XElement background =
            theme.Element.Element(nameof(FactionTheme.GalaxyBackground))
            ?? new XElement(nameof(FactionTheme.GalaxyBackground));
        XElement icons =
            background.Element(nameof(GalaxyBackground.PlanetIcons))
            ?? new XElement(nameof(GalaxyBackground.PlanetIcons));
        foreach (
            string member in new[]
            {
                nameof(PlanetIcons.Small),
                nameof(PlanetIcons.Medium),
                nameof(PlanetIcons.Large),
                nameof(PlanetIcons.XL),
            }
        )
            yield return ContentPackEditorField.CreateOptional(
                theme,
                icons,
                member,
                typeof(string),
                member == nameof(PlanetIcons.XL) ? "Extra large" : member,
                attachOwner: () =>
                {
                    if (background.Parent == null)
                        theme.Element.Add(background);
                    if (icons.Parent == null)
                        background.Add(icons);
                },
                containerTypeOverride: typeof(PlanetIcons)
            );

        yield return ContentPackEditorField.CreateOptional(
            theme,
            background,
            nameof(GalaxyBackground.UnexploredPlanetIconPath),
            typeof(string),
            "Unexplored",
            containerTypeOverride: typeof(GalaxyBackground)
        );
        if (
            FactionThemes.IsNeutral(
                theme.Element.Element(nameof(FactionTheme.FactionInstanceID))?.Value
            )
        )
            yield break;

        XElement overlays =
            theme.Element.Element(nameof(FactionTheme.PlanetOverlayTheme))
            ?? new XElement(nameof(FactionTheme.PlanetOverlayTheme));
        yield return ContentPackEditorField.CreateOptional(
            theme,
            overlays,
            nameof(PlanetOverlayTheme.GalaxyHeadquartersImagePath),
            typeof(string),
            "Headquarters",
            containerTypeOverride: typeof(PlanetOverlayTheme)
        );
    }

    /// <summary>
    /// Projects colors and their optional primary-color links from a common editable scheme.
    /// </summary>
    /// <param name="theme">The theme owning the scheme.</param>
    /// <returns>The editable fields keyed by serialized member.</returns>
    internal static IEnumerable<ContentPackEditorField> FactionColorFields(
        ContentPackEditorRecord theme
    )
    {
        XElement owner =
            theme.Element.Element(nameof(FactionTheme.ColorScheme))
            ?? new XElement(nameof(FactionTheme.ColorScheme));
        foreach (
            string member in _factionColorMembers.Concat(
                _factionColorMembers.Select(FactionColorLinkMember).Where(name => name != null)
            )
        )
        {
            XElement element = owner.Element(member) ?? new XElement(member);
            bool link = !_factionColorMembers.Contains(member);
            yield return new ContentPackEditorField(
                theme,
                element,
                nameof(FactionTheme.ColorScheme) + " / " + member,
                attach: () =>
                {
                    if (owner.Parent == null)
                        theme.Element.Add(owner);
                    if (element.Parent == null)
                        owner.Add(element);
                },
                detach: link ? () => element.Remove() : null,
                valueTypeOverride: link ? typeof(bool) : typeof(string),
                groupOverride: nameof(FactionTheme.ColorScheme),
                caption: ContentPackEditorField.FormatName(member),
                sectionPath: new[] { "Color scheme" },
                parentOverride: owner
            );
        }
    }

    /// <summary>
    /// Maps a secondary color field to its optional link setting.
    /// </summary>
    /// <param name="member">The serialized color field name.</param>
    /// <returns>The corresponding link member, or null for a primary or unrelated field.</returns>
    internal static string FactionColorLinkMember(string member) =>
        member switch
        {
            nameof(FactionColorScheme.HighlightTextColorHex) => nameof(
                FactionColorScheme.HighlightTextFollowsPrimary
            ),
            nameof(FactionColorScheme.SelectionColorHex) => nameof(
                FactionColorScheme.SelectionFollowsPrimary
            ),
            nameof(FactionColorScheme.ActiveWindowTitleColorHex) => nameof(
                FactionColorScheme.ActiveWindowTitleFollowsPrimary
            ),
            nameof(FactionColorScheme.InactiveWindowTitleColorHex) => nameof(
                FactionColorScheme.InactiveWindowTitleFollowsPrimary
            ),
            nameof(FactionColorScheme.ActiveBuildingPaneColorHex) => nameof(
                FactionColorScheme.ActiveBuildingPaneFollowsPrimary
            ),
            nameof(FactionColorScheme.InactiveBuildingPaneColorHex) => nameof(
                FactionColorScheme.InactiveBuildingPaneFollowsPrimary
            ),
            nameof(FactionColorScheme.PlanetMarkerColorHex) => nameof(
                FactionColorScheme.PlanetMarkerFollowsPrimary
            ),
            _ => null,
        };

    /// <summary>
    /// Gets the effective color shown for a scheme member, including inherited defaults.
    /// </summary>
    /// <param name="theme">The effective theme.</param>
    /// <param name="member">The serialized color field name.</param>
    /// <returns>The rendered color, or null when the interface uses the authored image directly.</returns>
    internal static Color? FactionColorValue(FactionTheme theme, string member) =>
        member switch
        {
            nameof(FactionColorScheme.PrimaryColorHex) => theme.GetPrimaryColor(),
            nameof(FactionColorScheme.HighlightTextColorHex) => theme.GetHighlightTextColor(),
            _ => Enum.TryParse(member, out FactionMaskColor mask) ? theme.GetMaskTint(mask) : null,
        };

    /// <summary>
    /// Defaults an unconfigured link to checked only when the rendered colors already match.
    /// </summary>
    /// <param name="theme">The effective theme.</param>
    /// <param name="color">The secondary color field name.</param>
    /// <param name="linkValue">The optional authored link setting.</param>
    /// <returns>Whether the color is linked to primary.</returns>
    internal static bool FactionColorFollowsPrimary(
        FactionTheme theme,
        string color,
        string linkValue
    ) =>
        bool.TryParse(linkValue, out bool linked)
            ? linked
            : FactionColorValue(theme, color) is Color value
                && ((Color32)value).Equals((Color32)theme.GetPrimaryColor());

    /// <summary>
    /// Assigns faction artwork to the game surface where the image is displayed.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <returns>The artwork browser category.</returns>
    internal static string FactionArtworkCategory(ContentPackEditorField field)
    {
        if (field.Group == nameof(FactionTheme.ArtworkDefaults))
            return "Default backgrounds";
        if (ContentPackEditorFieldMetadata.IsMapMarker(field))
            return "Galaxy map icons";
        XElement top = field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(element => element.Parent == field.Record.Element);
        string root = top?.Name.LocalName ?? field.MemberName;
        string window =
            root == nameof(FactionTheme.StrategyWindows)
                ? top
                    ?.Elements()
                    .FirstOrDefault(element =>
                        field.XmlElement.AncestorsAndSelf().Contains(element)
                    )
                    ?.Name.LocalName
                : null;
        if (root == nameof(FactionTheme.GalaxyBackground))
            return field.MemberName == nameof(GalaxyBackground.DestroyedPlanetIconPath)
                ? "Planet sector"
                : "Strategy view";
        if (root == nameof(FactionTheme.PlanetOverlayTheme))
        {
            if (
                field
                    .XmlElement.Ancestors()
                    .Any(element =>
                        element.Name.LocalName
                            is nameof(PlanetOverlayTheme.PlanetOverlayIcons)
                                or nameof(PlanetOverlayTheme.PlanetSectorShipyardOverlays)
                    )
                || field.MemberName
                    is nameof(PlanetOverlayTheme.PlanetSectorHeadquartersImagePath)
                        or nameof(PlanetOverlayTheme.PlanetSectorUprisingImagePath)
            )
                return "Planet sector";
            return field.MemberName == nameof(UnitTileIcons.MissionTileImagePath)
                ? "Missions"
                : "Fleet window";
        }
        if (root == nameof(FactionTheme.PlanetWindowTheme))
            return field.ContainerType == typeof(ManufacturingLaneStateTheme)
                ? FacilitiesCategory
                : null;
        if (root == nameof(FactionTheme.MissionIcons))
            return "Missions";
        if (root == nameof(FactionTheme.SaveIndicatorAnimation))
            return "Strategy view";
        if (root == nameof(FactionTheme.GalacticInformationDisplay))
            return GalacticInformationDisplayCategory;
        if (root is nameof(FactionTheme.StrategyAdvisor) or nameof(FactionTheme.StrategyBriefing))
            return "Advisor";
        if (root == nameof(FactionTheme.TacticalHUDLayout))
            return "Strategy view";
        if (root == nameof(FactionTheme.BattleParticipant))
            return CombatResultsCategory;
        if (root == nameof(FactionTheme.StrategyWindows))
            return window switch
            {
                "Defense" => "Defense window",
                "Fleet" => "Fleet window",
                nameof(StrategyWindowsTheme.Missions) => "Missions",
                nameof(StrategyWindowsTheme.MissionCreate) => MissionCreateCategory,
                nameof(StrategyWindowsTheme.Facility) => field
                    .XmlElement.Ancestors()
                    .Any(element => element.Name == nameof(FacilityWindowTheme.ConstructionLayout))
                    ? ConstructionCategory
                    : FacilitiesCategory,
                "Status" => "Status window",
                "Messages" => "Messages",
                nameof(StrategyWindowsTheme.BattleAlert) => IsBattleResultArtwork(field)
                    ? CombatResultsCategory
                    : "Combat",
                "Encyclopedia" => "Encyclopedia",
                nameof(StrategyWindowsTheme.Finder) => FinderCategory,
                "AdvisorReport" => "Advisor",
                _ => null,
            };
        if (root is nameof(FactionTheme.StrategyBookmarkIcons))
            return "Planet sector";
        if (root == nameof(FactionTheme.StrategyContextMenuTheme))
            return "Strategy view";
        if (root == nameof(FactionTheme.StrategyCheckboxTheme))
            return MissionCreateCategory;
        if (root == nameof(FactionTheme.WindowTitleTheme))
            return "Window title bars";
        return null;
    }

    /// <summary>
    /// Identifies artwork presented after a battle has resolved.
    /// </summary>
    /// <param name="field">The battle-alert theme field.</param>
    /// <returns>Whether the field belongs to a result panel.</returns>
    private static bool IsBattleResultArtwork(ContentPackEditorField field) =>
        field
            .XmlElement.AncestorsAndSelf()
            .Any(element => element.Name.LocalName.Contains("Result", StringComparison.Ordinal))
        || field.MemberName
            is nameof(BattleAlertWindowTheme.PlanetaryAssaultImagePath)
                or nameof(BattleAlertWindowTheme.BombardmentNoLossesImagePath)
                or nameof(BattleAlertWindowTheme.BombardmentAttackerLossesImagePath)
                or nameof(BattleAlertWindowTheme.BombardmentTargetLossesImagePath);

    /// <summary>
    /// Finds the battle-result tab that owns a planetary layout or one of its values.
    /// </summary>
    /// <param name="field">The selected theme field.</param>
    /// <returns>The corresponding result category when the field belongs to a planetary tab.</returns>
    internal static BattleResultCategory? GetPlanetaryResultCategory(ContentPackEditorField field)
    {
        XElement owner = field?.Container;
        string member =
            owner?.Name.LocalName == nameof(StrategyWindowsTheme.BattleAlert)
                ? field.MemberName
                : owner
                    ?.AncestorsAndSelf()
                    .FirstOrDefault(element =>
                        element.Parent?.Name.LocalName == nameof(StrategyWindowsTheme.BattleAlert)
                    )
                    ?.Name.LocalName;
        return member switch
        {
            nameof(BattleAlertWindowTheme.PlanetaryResultCapitalShipsLayout) =>
                BattleResultCategory.CapitalShips,
            nameof(BattleAlertWindowTheme.PlanetaryResultStarfightersLayout) =>
                BattleResultCategory.Starfighters,
            nameof(BattleAlertWindowTheme.PlanetaryResultManufacturingLayout) =>
                BattleResultCategory.Manufacturing,
            nameof(BattleAlertWindowTheme.PlanetaryResultDefenseLayout) =>
                BattleResultCategory.Defense,
            nameof(BattleAlertWindowTheme.PlanetaryResultTroopsLayout) =>
                BattleResultCategory.Troops,
            nameof(BattleAlertWindowTheme.PlanetaryResultPersonnelLayout) =>
                BattleResultCategory.Personnel,
            _ => null,
        };
    }

    /// <summary>
    /// Identifies positions that can be edited on the planetary combat results preview.
    /// </summary>
    /// <param name="field">The theme field to inspect.</param>
    /// <returns>Whether the field moves a planetary result tab.</returns>
    internal static bool IsPlanetaryResultPositionField(ContentPackEditorField field) =>
        field.MemberName is nameof(SourceRectLayout.X) or nameof(SourceRectLayout.Y)
        && GetPlanetaryResultCategory(field).HasValue;

    /// <summary>
    /// Collapses serialized containers into one readable heading for the view that owns an image.
    /// </summary>
    /// <param name="field">A faction-theme image field.</param>
    /// <returns>At most one heading naming the related view and state group.</returns>
    internal static IReadOnlyList<string> FactionArtworkSections(ContentPackEditorField field)
    {
        XElement top = field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(element => element.Parent == field.Record.Element);
        string root = top?.Name.LocalName;
        if (field.Group == nameof(FactionTheme.ArtworkDefaults))
            return Array.Empty<string>();
        string heading = root switch
        {
            nameof(FactionTheme.GalaxyBackground) => GalaxyArtworkHeading(field),
            nameof(FactionTheme.PlanetOverlayTheme) => PlanetOverlayArtworkHeading(field),
            nameof(FactionTheme.PlanetWindowTheme) => PlanetWindowArtworkHeading(field),
            nameof(FactionTheme.MissionIcons) => MissionIconArtworkHeading(field),
            nameof(FactionTheme.StrategyWindows) => StrategyWindowArtworkHeading(field),
            nameof(FactionTheme.TacticalHUDLayout) => "Strategy view controls",
            nameof(FactionTheme.StrategyCheckboxTheme) => "Checkboxes",
            nameof(FactionTheme.WindowTitleTheme) => "Window title bars",
            _ => CollapseArtworkHeading(field.SectionPath, 0),
        };
        return string.IsNullOrWhiteSpace(heading) ? Array.Empty<string>() : new[] { heading };
    }

    /// <summary>
    /// Names one galaxy-background group without exposing serializer containers.
    /// </summary>
    /// <param name="field">A galaxy-background image.</param>
    /// <returns>The related visual group.</returns>
    private static string GalaxyArtworkHeading(ContentPackEditorField field) =>
        field.XmlElement.Ancestors().Any(element => element.Name.LocalName == "PlanetIcons")
            ? "Planet markers"
            : "Galaxy background";

    /// <summary>
    /// Names one map overlay group by the state set presented together in the game.
    /// </summary>
    /// <param name="field">A planet-overlay image.</param>
    /// <returns>The related map-overlay group.</returns>
    private static string PlanetOverlayArtworkHeading(ContentPackEditorField field)
    {
        XElement overlay = field
            .XmlElement.Ancestors()
            .FirstOrDefault(element => element.Parent?.Name.LocalName == "PlanetOverlayIcons");
        if (overlay != null)
            return ContentPackEditorField.FormatName(overlay.Name.LocalName) + " overlay";
        if (
            field
                .XmlElement.Ancestors()
                .Any(element =>
                    element.Name.LocalName
                    == nameof(PlanetOverlayTheme.PlanetSectorShipyardOverlays)
                )
        )
            return "Shipyard overlay";
        if (field.XmlElement.Ancestors().Any(element => element.Name.LocalName == "UnitTileIcons"))
            return field.MemberName switch
            {
                "FleetTileImagePath" or "MissionTileImagePath" => "Fleet and mission tiles",
                "FleetListIconImagePath"
                or "FleetListEnrouteIconImagePath"
                or "FleetListDamagedIconImagePath" => "Fleet list states",
                "FleetListSelectionImagePath" or "FleetDetailSelectionImagePath" =>
                    "Fleet selection frames",
                "FleetConstructionSmallImagePath" or "FleetConstructionLargeImagePath" =>
                    "Fleet construction",
                "FleetStarfightersBadgeImagePath"
                or "FleetTroopsBadgeImagePath"
                or "FleetPersonnelBadgeImagePath" => "Fleet badges",
                _ => "Unit tiles",
            };
        return "Map markers";
    }

    /// <summary>
    /// Names one planet-window group using the visible pane instead of its XML nesting.
    /// </summary>
    /// <param name="field">A planet-window image.</param>
    /// <returns>The pane and state group displayed together.</returns>
    private static string PlanetWindowArtworkHeading(ContentPackEditorField field)
    {
        HashSet<string> ancestors = field
            .XmlElement.Ancestors()
            .Select(element => element.Name.LocalName)
            .ToHashSet(StringComparer.Ordinal);
        if (ancestors.Contains("BuildingsPane"))
            return ancestors.Contains("Production") ? "Buildings pane: Production"
                : ancestors.Contains("ConstructionHeader") ? "Buildings pane: Construction"
                : ancestors.Contains("ManufacturingLaneState")
                    ? "Buildings pane: Manufacturing lanes"
                : "Buildings pane";
        if (ancestors.Contains("FleetsPane"))
            return "Fleets pane";
        if (ancestors.Contains("GarrisonPanel"))
            return "Garrison panel: " + NamedStateOwner(field, "GarrisonPanel");
        if (ancestors.Contains("MissionsPane"))
            return "Missions pane: " + NamedStateOwner(field, "MissionTabs");
        return "Planet window";
    }

    /// <summary>
    /// Names one mission icon by its authored mission key.
    /// </summary>
    /// <param name="field">A mission icon image.</param>
    /// <returns>The mission icon library group.</returns>
    private static string MissionIconArtworkHeading(ContentPackEditorField field)
    {
        string key = field
            .XmlElement.Ancestors("MissionIconTheme")
            .Select(element => element.Element("Key")?.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return string.IsNullOrWhiteSpace(key)
            ? "Mission icon library"
            : "Mission icon library: " + ContentPackEditorField.FormatName(key);
    }

    /// <summary>
    /// Names one strategy-window state group without repeating the selected window category.
    /// </summary>
    /// <param name="field">A strategy-window image.</param>
    /// <returns>The visible control or state group.</returns>
    private static string StrategyWindowArtworkHeading(ContentPackEditorField field)
    {
        IReadOnlyList<string> sections = field.SectionPath;
        string heading = CollapseArtworkHeading(sections, Math.Min(2, sections.Count));
        return string.IsNullOrWhiteSpace(heading) ? "Window presentation" : heading;
    }

    /// <summary>
    /// Finds the nearest named state owner beneath one serialized container.
    /// </summary>
    /// <param name="field">The represented image.</param>
    /// <param name="containerName">The container whose immediate child names the state group.</param>
    /// <returns>The readable state owner.</returns>
    private static string NamedStateOwner(ContentPackEditorField field, string containerName)
    {
        XElement owner = field
            .XmlElement.Ancestors()
            .FirstOrDefault(element => element.Parent?.Name.LocalName == containerName);
        return owner == null
            ? "Presentation"
            : ContentPackEditorField.FormatName(owner.Name.LocalName);
    }

    /// <summary>
    /// Converts remaining serializer sections into one compact view heading.
    /// </summary>
    /// <param name="sections">The authored section path.</param>
    /// <param name="skip">The category containers already represented by the selector.</param>
    /// <returns>The combined visible heading.</returns>
    private static string CollapseArtworkHeading(IReadOnlyList<string> sections, int skip)
    {
        string[] meaningful = sections
            .Skip(skip)
            .Where(section =>
                section
                    is not "Icons"
                        and not "Categories"
                        and not "Tabs"
                        and not "Buttons"
                        and not "Buildings tabs"
                        and not "Mission tabs"
            )
            .ToArray();
        return string.Join(": ", meaningful);
    }

    /// <summary>
    /// Explains the scope represented by one faction artwork browser category.
    /// </summary>
    /// <param name="category">The selected category.</param>
    /// <returns>A short description of the in-game surfaces represented by the category.</returns>
    internal static string FactionArtworkCategoryDescription(string category) =>
        category switch
        {
            "Planet sector" =>
                "Destroyed planets, the composed planet-sector window, map overlays, and bookmarks.",
            "Galaxy map icons" => "Planet and headquarters markers on the galaxy map.",
            "Strategy view" =>
                "The complete strategy interface, including its frame, controls, speed indicators, message notifications, and context menus.",
            "Defense window" =>
                "Personnel, regiment, fighter, shield, and battery tab states plus card backgrounds and selection artwork.",
            "Fleet window" =>
                "Fleet details, banners, unit tabs, construction states, badges, and selection artwork.",
            "Missions" => "Artwork and layout for the active missions list.",
            MissionCreateCategory => "Title, tabs, and personnel headers for setting up a mission.",
            FacilitiesCategory =>
                "Facilities tabs, manufacturing queues, inventory, and resource nodes.",
            ConstructionCategory => "Control placement in the build selection dialog.",
            "Status window" => "Status window layout and background.",
            "Messages" => "Message-window categories, controls, and state artwork.",
            "Combat" => "The alert, force lists, and choices shown before a battle.",
            CombatResultsCategory =>
                "Completed battle summaries, casualties, and navigation controls.",
            "Encyclopedia" => "Encyclopedia navigation, controls, frames, and category artwork.",
            FinderCategory =>
                "Finder layouts and artwork for systems, fleets, ships, troops, officers, and special forces.",
            GalacticInformationDisplayCategory => "Artwork for galaxy map filters.",
            "Advisor" => "Advisor animations, reports, objectives, and briefing artwork.",
            "Window title bars" =>
                "Choose active and inactive artwork. Position and size are set in each window.",
            "Default backgrounds" =>
                "The default officer, capital-ship, and starfighter backgrounds used when a unit does not provide an override.",
            _ => "Interface artwork outside the previews.",
        };

    /// <summary>
    /// Assigns generation settings to their authoring task without changing their XML layout.
    /// </summary>
    /// <param name="field">The generated-world setting.</param>
    /// <returns>The inspector tab that owns it.</returns>
    internal static string GenerationSection(ContentPackEditorField field) =>
        field.Group switch
        {
            "GalaxyClassification" => "Galaxy",
            "Officers" => "Officers",
            "FacilityGeneration" => "Buildings",
            "UnitDeployment" => "Units",
            "PlanetResources" => "Resources",
            "PlanetSupport" => "Support",
            _ => "Balance",
        };

    /// <summary>
    /// Identifies entities whose encyclopedia article is generated from their definition.
    /// </summary>
    /// <param name="record">The selected authored definition.</param>
    /// <returns>Whether the entity supports an encyclopedia inspector.</returns>
    internal static bool HasEncyclopedia(ContentPackEditorRecord record)
    {
        return record?.Kind
            is "Officer"
                or "SpecialForce"
                or "Regiment"
                or "CapitalShip"
                or "Starfighter"
                or "Building"
                or "Planet";
    }

    /// <summary>
    /// Finds the effective article, honoring embedded entity data before standalone fallback data.
    /// </summary>
    /// <param name="record">The entity being edited.</param>
    /// <param name="catalogs">The working project's catalogs.</param>
    /// <returns>The editable fields used by the runtime encyclopedia.</returns>
    internal static IReadOnlyList<ContentPackEditorField> EncyclopediaFields(
        ContentPackEditorRecord record,
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    )
    {
        if (record.Kind == "EncyclopediaEntry")
            return EncyclopediaArticleFields(record);
        ContentPackEditorRecord article = HasEmbeddedEncyclopediaEntry(record)
            ? null
            : catalogs
                .SelectMany(catalog => catalog.Records)
                .FirstOrDefault(candidate =>
                    candidate.Kind == "EncyclopediaEntry" && candidate.ID == record.ID
                );
        return EncyclopediaArticleFields(article ?? record)
            .Where(field => field.Group != "TypeID")
            .ToArray();
    }

    /// <summary>
    /// Orders article controls consistently and offers absent image and description fields without writing them.
    /// </summary>
    /// <param name="record">The definition owning the article's editable values.</param>
    /// <returns>Images, article settings, stats, and description in presentation order.</returns>
    internal static IReadOnlyList<ContentPackEditorField> EncyclopediaArticleFields(
        ContentPackEditorRecord record
    )
    {
        bool standalone = record.Kind == "EncyclopediaEntry";
        string descriptionMember = EncyclopediaDescriptionMember(record);
        List<ContentPackEditorField> fields = record
            .GetFields()
            .Where(field => standalone || IsEncyclopediaField(field))
            .ToList();
        if (HasEncyclopedia(record))
            fields.RemoveAll(field =>
                (field.Group is "Description" or "EncyclopediaDescription")
                && field.Group != descriptionMember
            );
        string[] optional =
            standalone && (string)record.Element.Element("Category") == "Mission"
                ? new[] { "DisplayName", "ImagePath", descriptionMember }
                : new[] { standalone ? "ImagePath" : "EncyclopediaImagePath", descriptionMember };
        foreach (string member in optional)
            if (!fields.Any(field => field.Group == member))
                fields.Add(record.GetField(member));
        return OrderEncyclopediaFields(fields);
    }

    /// <summary>
    /// Selects the text member used by the encyclopedia article.
    /// </summary>
    /// <param name="record">The record that supplies the article.</param>
    /// <returns>The description field to edit or preview.</returns>
    internal static string EncyclopediaDescriptionMember(ContentPackEditorRecord record)
    {
        if (record.Kind == "EncyclopediaEntry")
            return "Description";
        if (
            HasEmbeddedEncyclopediaEntry(record)
            && string.IsNullOrEmpty(record.Element.Element("EncyclopediaDescription")?.Value)
            && !string.IsNullOrEmpty(record.Element.Element("Description")?.Value)
        )
            return "Description";
        return "EncyclopediaDescription";
    }

    /// <summary>
    /// Checks the authored fields that cause the game to generate an embedded article.
    /// </summary>
    /// <param name="record">The entity that may supply the article.</param>
    /// <returns>Whether the entity overrides the separately authored article.</returns>
    private static bool HasEmbeddedEncyclopediaEntry(ContentPackEditorRecord record) =>
        !string.IsNullOrEmpty(record.Element.Element("EncyclopediaImagePath")?.Value)
        || !string.IsNullOrEmpty(record.Element.Element("EncyclopediaDescription")?.Value)
        || record.Element.Element("EncyclopediaStats")?.HasElements == true;

    /// <summary>
    /// Arranges article fields without changing which settings their owning page exposes.
    /// </summary>
    /// <param name="fields">The editable article fields selected by the page.</param>
    /// <returns>Image controls, settings, stats, and description in presentation order.</returns>
    internal static IReadOnlyList<ContentPackEditorField> OrderEncyclopediaFields(
        IEnumerable<ContentPackEditorField> fields
    ) =>
        fields
            .OrderBy(field =>
                field.Group is "EncyclopediaImagePath" or "ImagePath" ? 0
                : field.MediaType == ContentPackEditorMediaType.Image ? 1
                : field.Group is "EncyclopediaStats" or "Stats" ? 3
                : field.Group is "EncyclopediaDescription" or "Description" ? 4
                : 2
            )
            .ToArray();

    /// <summary>
    /// Gives embedded and standalone article members the same presentation sections.
    /// </summary>
    /// <param name="field">The article field being presented.</param>
    /// <returns>The common section heading for the field's role.</returns>
    internal static string EncyclopediaSection(ContentPackEditorField field) =>
        field.MediaType == ContentPackEditorMediaType.Image ? "Article image"
        : field.Group is "EncyclopediaStats" or "Stats" ? "Stats"
        : field.Group is "EncyclopediaDescription" or "Description" ? "Description"
        : "Entry settings";

    /// <summary>
    /// Keeps encyclopedia-only properties out of the entity's general and media forms.
    /// </summary>
    /// <param name="field">The authored property.</param>
    /// <returns>Whether the property belongs to the encyclopedia tab.</returns>
    internal static bool IsEncyclopediaField(ContentPackEditorField field)
    {
        return field.Group.StartsWith("Encyclopedia", StringComparison.Ordinal)
            || HasEncyclopedia(field.Record) && field.Group == "Description";
    }
}
