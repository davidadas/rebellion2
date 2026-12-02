using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Content;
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
    internal const string FactionMissionPresentationPrefix = "mission-presentation/";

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
        "Common controls",
        "Defense window",
        "Encyclopedia",
        "Facilities and construction",
        "Fleet window",
        "Galactic information",
        "Messages",
        "Missions",
        "Planet sector",
        "Status window",
        "Strategy view",
    };

    internal const string NeutralThemePageKey = "factions/neutral-theme";
    internal const string PlanetSectorCategory = "Planet sector";
    internal const string PlanetSectorWindowPageKey = "interfaces/window-controls";
    internal const string PlanetWindowHeaderPageKey = "interfaces/planet-window-header";
    internal const string ConfirmationWindowPageKey = "interfaces/confirmation-window";
    internal const string CutscenesSection = "Cutscenes";
    internal const string ModelSection = "Model";
    internal const string HardpointsSection = "Hardpoints";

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
    /// Finds the installed mount containing a capital ship field.
    /// </summary>
    /// <param name="field">The field to route to its inspector tab.</param>
    /// <returns>The owning hardpoint, if any.</returns>
    internal static XElement GetHardpoint(ContentPackEditorField field)
    {
        if (field.Record.Kind != nameof(CapitalShip) || field.Group != "Hardpoints")
            return null;
        return field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(element =>
                element.Name.LocalName == nameof(Hardpoint)
                && element.Parent?.Name.LocalName == "Hardpoints"
                && element.Parent.Parent == field.Record.Element
            );
    }

    /// <summary>
    /// Reads the mount properties that determine how it participates in combat.
    /// </summary>
    internal static Hardpoint ReadHardpoint(XElement mount)
    {
        XElement weapon = mount.Element(nameof(Hardpoint.Weapon));
        float.TryParse(
            (string)mount.Element(nameof(Hardpoint.FacingDegrees)),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out float facing
        );
        Enum.TryParse(
            (string)weapon?.Element(nameof(WeaponData.WeaponType)),
            out HardpointWeaponType type
        );
        bool independent =
            bool.TryParse(
                (string)weapon?.Element(nameof(WeaponData.FireIndependently)),
                out bool value
            ) && value;
        double.TryParse(
            (string)weapon?.Element(nameof(WeaponData.Range)),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out double range
        );
        XElement position = mount.Element(nameof(Hardpoint.Position));
        return new Hardpoint
        {
            FacingDegrees = facing,
            FiringArcDegrees = ReadAngle(mount.Element(nameof(Hardpoint.FiringArcDegrees)), 0),
            FiringArc = mount
                .Element(nameof(Hardpoint.FiringArc))
                ?.Elements("Sector")
                .Select(sector => new FiringArcSector
                {
                    StartDegrees = ReadAngle(
                        sector.Element(nameof(FiringArcSector.StartDegrees)),
                        0
                    ),
                    SweepDegrees = Mathf.Clamp(
                        ReadAngle(sector.Element(nameof(FiringArcSector.SweepDegrees)), 360),
                        0,
                        360
                    ),
                    MinElevationDegrees = ReadAngle(
                        sector.Element(nameof(FiringArcSector.MinElevationDegrees)),
                        -90
                    ),
                    MaxElevationDegrees = ReadAngle(
                        sector.Element(nameof(FiringArcSector.MaxElevationDegrees)),
                        90
                    ),
                    Mode = Enum.TryParse(
                        (string)sector.Element(nameof(FiringArcSector.Mode)),
                        out FiringArcMode mode
                    )
                        ? mode
                        : FiringArcMode.Fire,
                })
                .ToList(),
            ModelNodePath = (string)mount.Element(nameof(ShipComponent.ModelNodePath)),
            Position =
                position == null
                    ? null
                    : new System.Numerics.Vector3(
                        ReadCoordinate(position.Attribute("X")),
                        ReadCoordinate(position.Attribute("Y")),
                        ReadCoordinate(position.Attribute("Z"))
                    ),
            Weapon = new WeaponData
            {
                WeaponType = type,
                FireIndependently = independent,
                Range = double.IsFinite(range) ? range : 0,
            },
        };

        static float ReadAngle(XElement element, float fallback) =>
            float.TryParse(
                (string)element,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out float value
            ) && float.IsFinite(value)
                ? value
                : fallback;

        static float ReadCoordinate(XAttribute coordinate) =>
            float.TryParse(
                (string)coordinate,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out float value
            ) && float.IsFinite(value)
                ? value
                : 0f;
    }

    /// <summary>
    /// Projects the selected mount's typed controls without writing optional settings on open.
    /// </summary>
    internal static IReadOnlyList<ContentPackEditorField> HardpointFields(
        ContentPackEditorRecord record,
        XElement mount,
        WeaponData data
    )
    {
        XElement position =
            mount.Element(nameof(Hardpoint.Position)) ?? new XElement(nameof(Hardpoint.Position));
        XElement weapon =
            mount.Element(nameof(Hardpoint.Weapon)) ?? new XElement(nameof(Hardpoint.Weapon));
        XElement projectile =
            weapon.Element(nameof(WeaponData.Projectile))
            ?? new XElement(nameof(WeaponData.Projectile));
        List<ContentPackEditorField> fields = record
            .GetFields(mount)
            .Where(field =>
                field.XmlElement != mount
                && field.XmlElement != position
                && field.XmlElement != weapon
                && field.XmlElement != projectile
                && !field
                    .XmlElement.AncestorsAndSelf()
                    .Any(element =>
                        element.Parent == mount
                        && element.Name.LocalName
                            is nameof(Hardpoint.FiringArc)
                                or nameof(Hardpoint.FiringArcDegrees)
                    )
            )
            .ToList();
        string[] mountSection = { HardpointsSection, nameof(Hardpoint) };
        string[] weaponSection = mountSection.Append("Weapon").ToArray();
        string[] projectileSection = weaponSection.Append("Projectile").ToArray();
        string[] orientationSection = mountSection.Append("Orientation").ToArray();
        Add(
            mount,
            typeof(Hardpoint),
            nameof(Hardpoint.FacingDegrees),
            orientationSection,
            "0",
            "Facing (degrees)"
        );
        Add(
            weapon,
            typeof(WeaponData),
            nameof(WeaponData.WeaponType),
            weaponSection,
            nameof(HardpointWeaponType.None)
        );
        Add(weapon, typeof(WeaponData), nameof(WeaponData.Range), weaponSection, "0");
        Add(weapon, typeof(WeaponData), nameof(WeaponData.FiringSound), weaponSection, "");
        if (
            data.WeaponType
            is HardpointWeaponType.LaserCannon
                or HardpointWeaponType.IonCannon
                or HardpointWeaponType.Turbolaser
        )
            Add(
                weapon,
                typeof(WeaponData),
                nameof(WeaponData.FireIndependently),
                weaponSection,
                "",
                "Firing mode"
            );
        else
            fields.RemoveAll(field =>
                field.Container == weapon
                && field.MemberName == nameof(WeaponData.FireIndependently)
            );
        if (data.FiresIndependently)
        {
            Add(
                weapon,
                typeof(WeaponData),
                nameof(WeaponData.FireIntervalSeconds),
                weaponSection,
                "0"
            );
            Add(weapon, typeof(WeaponData), nameof(WeaponData.ShotsPerVolley), weaponSection, "1");
            Add(
                weapon,
                typeof(WeaponData),
                nameof(WeaponData.MinCooldownSeconds),
                weaponSection,
                ""
            );
            Add(
                weapon,
                typeof(WeaponData),
                nameof(WeaponData.MaxCooldownSeconds),
                weaponSection,
                ""
            );
            Add(weapon, typeof(WeaponData), nameof(WeaponData.Accuracy), weaponSection, "");
        }
        Add(projectile, typeof(ProjectileData), nameof(ProjectileData.Damage), weaponSection, "0");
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
            nameof(ProjectileData.ImpactSound),
            projectileSection,
            ""
        );

        return fields
            .OrderBy(field =>
                field.SectionPath.ElementAtOrDefault(2) switch
                {
                    "Weapon" => 0,
                    "Orientation" => 1,
                    _ => 2,
                }
            )
            .ThenBy(field => string.Join("/", field.SectionPath.Skip(2)), StringComparer.Ordinal)
            .ThenBy(field =>
                field.MemberName switch
                {
                    nameof(WeaponData.WeaponType) => 0,
                    nameof(WeaponData.Range) => 1,
                    nameof(ProjectileData.Damage) => 2,
                    nameof(WeaponData.FireIndependently) => 3,
                    _ => 4,
                }
            )
            .ToArray();

        void Add(
            XElement owner,
            Type type,
            string member,
            string[] section,
            string defaultValue,
            string caption = null
        )
        {
            XElement element = owner.Element(member) ?? new XElement(member, defaultValue);
            int index = fields.FindIndex(field => field.XmlElement == element);
            var row = new ContentPackEditorField(
                record,
                element,
                string.Join(" / ", section.Append(member)),
                attach: () =>
                {
                    if (owner == weapon || owner == projectile)
                        Attach(mount, weapon);
                    if (owner == projectile)
                        Attach(weapon, projectile);
                    Attach(owner, element);
                },
                valueTypeOverride: SerializationMetadata.GetElementType(type, member),
                groupOverride: HardpointsSection,
                caption: caption ?? ContentPackEditorField.FormatName(member),
                sectionPath: section,
                detach: defaultValue.Length != 0
                    ? null
                    : () =>
                    {
                        if (element.Parent != null)
                            element.Remove();
                    },
                parentOverride: owner
            );
            if (index < 0)
                fields.Add(row);
            else
                fields[index] = row;
        }

        static void Attach(XElement owner, XElement member)
        {
            if (member.Parent == null)
                owner.Add(member);
        }
    }

    /// <summary>
    /// Finds the authored tactical entry for the selected capital ship.
    /// </summary>
    /// <param name="unit">The selected unit record.</param>
    /// <param name="catalogs">The pack's editable documents.</param>
    /// <returns>The unit's tactical entry, if the pack defines one.</returns>
    internal static ContentPackEditorRecord FindCapitalShipModel(
        ContentPackEditorRecord unit,
        IReadOnlyList<ContentPackEditorCatalog> catalogs
    )
    {
        if (unit?.Kind != nameof(CapitalShip))
            return null;

        foreach (ContentPackEditorCatalog catalog in catalogs)
        {
            ContentPackEditorRecord root = catalog.DocumentRecord;
            if (root.Kind != nameof(TacticalCombatDefinition))
                continue;

            XElement element = root
                .Element.Element(nameof(TacticalCombatDefinition.Units))
                ?.Elements(nameof(TacticalCombatUnitDefinition))
                .FirstOrDefault(entry =>
                    (string)entry.Element(nameof(TacticalCombatUnitDefinition.UnitTypeID))
                    == unit.ID
                );
            if (element != null)
                return new ContentPackEditorRecord(catalog, element);
        }

        return null;
    }

    /// <summary>
    /// Gets the model path and legacy detail paths used for validation and reset.
    /// </summary>
    /// <param name="model">The unit's authored tactical entry.</param>
    /// <returns>The model media fields.</returns>
    internal static IReadOnlyList<ContentPackEditorField> ModelFields(
        ContentPackEditorRecord model
    ) =>
        model == null
            ? Array.Empty<ContentPackEditorField>()
            : new[]
            {
                model.GetField(nameof(TacticalCombatUnitDefinition.ModelPath)),
                model.GetField(nameof(TacticalCombatUnitDefinition.ModelDetailPaths)),
            };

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
        && field.Group == nameof(FactionTheme.ConfirmDialogTheme)
            ? "Advanced"
        : neutral
            ? IsFactionInterfaceField(field, neutral: true) ? "Interfaces"
                : "Advanced"
        : IsFactionArtworkField(field) ? "Interfaces"
        : field.IsMediaDirectory ? "Advanced"
        : field.Record.Element.Element("FactionDataPath") != null ? "Advanced"
        : field.MemberName == "DisallowedMissionTypeIDs" ? "Rules"
        : field.Group switch
        {
            "Settings" => "Rules",
            "ShipNamePools" => "Ship names",
            "Messages" => "Messages",
            _ => "General",
        };

    /// <summary>
    /// Identifies discrete image artwork authored by a faction theme.
    /// </summary>
    /// <param name="field">A theme property.</param>
    /// <param name="neutral">Whether the field belongs to the pack's neutral theme.</param>
    /// <returns>Whether the property is editable standalone faction artwork.</returns>
    internal static bool IsFactionArtworkField(
        ContentPackEditorField field,
        bool neutral = false
    ) =>
        field.Record.Kind == "FactionTheme"
        && field.MediaType == ContentPackEditorMediaType.Image
        && !field.IsMediaDirectory
        && (
            field.Group != nameof(FactionTheme.MissionIcons)
            || !neutral
            || MissionIconKeys.UsesSharedArtwork(
                field
                    .XmlElement.Ancestors(nameof(MissionIconTheme))
                    .FirstOrDefault()
                    ?.Element(nameof(MissionIconTheme.Key))
                    ?.Value
            )
        );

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
        (IsFactionArtworkField(field, neutral) || IsWindowRegionField(field))
        && field.Group != nameof(FactionTheme.ConfirmDialogTheme)
        && !IsFactionBackgroundField(field)
        && !IsUnusedUnitTileField(field)
        && !IsRemovedMixedPlanetMarker(field)
        && field.Group != nameof(FactionTheme.MissionIcons)
        && FactionArtworkCategory(field, neutral) is not (null or "Galaxy map icons")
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
            "Encyclopedia" => "Galactic encyclopedia",
            "Facilities and construction" => "Facilities and construction windows",
            "Galactic information" => "Galactic information window",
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
        FactionArtworkCategory(field, neutral: true) switch
        {
            "Strategy view" or "Advisor" => false,
            "Missions" or "Messages" => false,
            "Planet sector" => field.Group == nameof(FactionTheme.StrategyBookmarkIcons)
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
                or "Messages"
                or "Fleet"
                or "Facility"
                or "AdvisorReport"
                or "Encyclopedia"
                or "BattleAlert"
                or "Defense";

    /// <summary>
    /// Identifies a coordinate stored in one of the strategy advisor's placement rectangles.
    /// </summary>
    /// <param name="field">The theme field to inspect.</param>
    /// <returns>Whether this coordinate can be edited on the strategy surface.</returns>
    internal static bool IsAdvisorPlacementField(ContentPackEditorField field) =>
        field.Record.Kind == "FactionTheme"
        && field.MemberName is nameof(SourceRectLayout.X) or nameof(SourceRectLayout.Y)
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
            .Where(field => IsFactionArtworkField(field, neutral))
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
    /// <param name="neutral">Whether to group shared artwork independently of the player's strategy view.</param>
    /// <returns>The artwork browser category.</returns>
    internal static string FactionArtworkCategory(
        ContentPackEditorField field,
        bool neutral = false
    )
    {
        if (field.Group == nameof(FactionTheme.ArtworkDefaults))
            return "Default backgrounds";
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
            return neutral
                && field.XmlElement.Parent?.Name.LocalName == nameof(GalaxyBackground.PlanetIcons)
                    ? "Galaxy map icons"
                : field.MemberName == nameof(GalaxyBackground.DestroyedPlanetIconPath)
                    ? "Planet sector"
                : "Strategy view";
        if (root == nameof(FactionTheme.PlanetOverlayTheme))
        {
            if (field.MemberName == nameof(PlanetOverlayTheme.GalaxyHeadquartersImagePath))
                return "Strategy view";
            if (
                field
                    .XmlElement.Ancestors()
                    .Any(element =>
                        element.Name.LocalName == nameof(PlanetOverlayTheme.PlanetOverlayIcons)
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
            return PlanetWindowArtworkCategory(field);
        if (root == nameof(FactionTheme.MissionIcons))
            return "Missions";
        if (root == nameof(FactionTheme.SaveIndicatorAnimation))
            return "Strategy view";
        if (root == nameof(FactionTheme.GalacticInformationDisplay))
            return "Galactic information";
        if (root is nameof(FactionTheme.StrategyAdvisor) or nameof(FactionTheme.StrategyBriefing))
            return "Advisor";
        if (root == nameof(FactionTheme.TacticalHUDLayout))
            return "Strategy view";
        if (root == nameof(FactionTheme.BattleParticipant))
            return "Combat";
        if (root == nameof(FactionTheme.StrategyWindows))
            return window switch
            {
                "Defense" => "Defense window",
                "Fleet" => "Fleet window",
                "Missions" or "MissionCreate" => "Missions",
                "Facility" => "Facilities and construction",
                "Status" => "Status window",
                "Messages" => "Messages",
                "BattleAlert" => "Combat",
                "Encyclopedia" => "Encyclopedia",
                "Finder" => "Galactic information",
                "AdvisorReport" => "Advisor",
                _ => null,
            };
        if (root is nameof(FactionTheme.StrategyBookmarkIcons))
            return "Planet sector";
        if (root == nameof(FactionTheme.StrategyContextMenuTheme))
            return "Strategy view";
        if (
            root
            is nameof(FactionTheme.SavedGameSlotIconImagePath)
                or nameof(FactionTheme.StrategyCheckboxTheme)
                or nameof(FactionTheme.WindowTitleTheme)
        )
            return "Common controls";
        return null;
    }

    /// <summary>
    /// Routes the historically shared planet-window containers to the concrete strategy window
    /// that presents each image.
    /// </summary>
    /// <param name="field">An image nested beneath the shared planet-window theme.</param>
    /// <returns>The concrete artwork browser category that owns the image.</returns>
    private static string PlanetWindowArtworkCategory(ContentPackEditorField field)
    {
        HashSet<string> ancestors = field
            .XmlElement.Ancestors()
            .Select(element => element.Name.LocalName)
            .ToHashSet(StringComparer.Ordinal);
        if (ancestors.Contains(nameof(PlanetWindowTheme.BuildingsPane)))
            return "Facilities and construction";
        if (ancestors.Contains(nameof(PlanetWindowTheme.FleetsPane)))
            return "Fleet window";
        if (ancestors.Contains(nameof(PlanetWindowTheme.GarrisonPanel)))
            return "Defense window";
        if (ancestors.Contains(nameof(PlanetWindowTheme.MissionsPane)))
            return "Missions";
        return null;
    }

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
            nameof(FactionTheme.SavedGameSlotIconImagePath) => "Save slots",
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
            "Galaxy map icons" => "Star markers for neutral planets on the galaxy map.",
            "Strategy view" =>
                "The complete strategy interface, including its frame, controls, speed indicators, message notifications, and context menus.",
            "Defense window" =>
                "Personnel, regiment, fighter, shield, and battery tab states plus card backgrounds and selection artwork.",
            "Fleet window" =>
                "Fleet details, banners, unit tabs, construction states, badges, and selection artwork.",
            "Missions" =>
                "Mission map states, mission-window controls, participant tabs, and the large and small mission icon library.",
            "Facilities and construction" =>
                "Facility-window controls, selection artwork, resource nodes, and construction presentation.",
            "Status window" => "Status backgrounds, fleet states, and shipyard presentation.",
            "Messages" => "Message-window categories, controls, and state artwork.",
            "Combat" =>
                "Battle alerts, combatant states, result controls, and victory or defeat presentation.",
            "Encyclopedia" => "Encyclopedia navigation, controls, frames, and category artwork.",
            "Galactic information" =>
                "Galactic-information categories, frames, close controls, and finder artwork.",
            "Advisor" => "Advisor animations, reports, objectives, and briefing artwork.",
            "Common controls" =>
                "Window title bars, checkboxes, and saved-game slot icons, shown with their current artwork.",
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
        if (record.Kind == nameof(CapitalShip))
            fields.RemoveAll(field =>
                (field.Group is "Description" or "EncyclopediaDescription")
                && field.Group != descriptionMember
            );
        string[] optional =
        {
            standalone ? "ImagePath" : "EncyclopediaImagePath",
            descriptionMember,
        };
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
            record.Kind == nameof(CapitalShip)
            && HasEmbeddedEncyclopediaEntry(record)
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
        field.MediaType == ContentPackEditorMediaType.Image ? "Image"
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
            || field.Record.Kind == nameof(CapitalShip) && field.Group == "Description";
    }
}
