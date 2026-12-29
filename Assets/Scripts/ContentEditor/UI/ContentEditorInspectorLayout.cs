using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

/// <summary>
/// Describes an officer Force-rank artwork set shown in the inspector dropdown.
/// </summary>
internal readonly struct OfficerArtworkSetDescriptor
{
    internal string Label { get; }

    internal string ElementName { get; }

    internal string FilePrefix { get; }

    /// <summary>
    /// Creates an artwork-set descriptor for one Force rank tier.
    /// </summary>
    /// <param name="label">The dropdown label shown to authors.</param>
    /// <param name="elementName">The XML container element stored on the officer record.</param>
    /// <param name="filePrefix">The filename prefix assigned to generated assets.</param>
    internal OfficerArtworkSetDescriptor(string label, string elementName, string filePrefix)
    {
        Label = label;
        ElementName = elementName;
        FilePrefix = filePrefix;
    }
}

/// <summary>
/// Arranges authored fields around identity, skills, production, and media tasks.
/// </summary>
internal static class ContentEditorInspectorLayout
{
    internal const string DefaultArtworkSet = "Default";
    internal const string TraineeArtworkSet = "Trainee";
    internal const string StudentArtworkSet = "Jedi Student";
    internal const string KnightArtworkSet = "Jedi Knight";
    internal const string MasterArtworkSet = "Jedi Master";
    internal const string DefaultImageSetElementName = "ImageSet";
    internal const string TraineeImageSetElementName = "TraineeImageSet";
    internal const string StudentImageSetElementName = "StudentImageSet";
    internal const string KnightImageSetElementName = "KnightImageSet";
    internal const string MasterImageSetElementName = "MasterImageSet";
    internal static readonly IReadOnlyList<OfficerArtworkSetDescriptor> ForceRankArtworkSets = new[]
    {
        new OfficerArtworkSetDescriptor(TraineeArtworkSet, TraineeImageSetElementName, "trainee-"),
        new OfficerArtworkSetDescriptor(StudentArtworkSet, StudentImageSetElementName, "student-"),
        new OfficerArtworkSetDescriptor(KnightArtworkSet, KnightImageSetElementName, "knight-"),
        new OfficerArtworkSetDescriptor(MasterArtworkSet, MasterImageSetElementName, "master-"),
    };
    internal const int ColumnGap = 24;
    internal const int SectionGap = 12;
    internal const int MaxColumnWidth = 540;
    internal const int MaxFormWidth = 2 * MaxColumnWidth + ColumnGap;
    internal const int MinInlineWidth = 340;
    internal const int MinInlineMediaWidth = 600;
    internal const int MaxSettingsColumns = 3;
    private const int _minSettingsColumnWidth = 400;
    private const int _minSectionWidth =
        2 * ContentEditorCardView.ContentInset + 2 * 368 + ColumnGap;

    private static readonly string[] _groups =
    {
        "Identity",
        "Headquarters",
        "Garrison, support and loyalty",
        "Economy",
        "Victory conditions",
        "Mission availability",
        "Legacy settings",
        "Rules",
        "Skills",
        "Command and missions",
        "Roster",
        "Loyalty",
        "Force",
        "Combat",
        "Weapons",
        "Durability",
        "Movement",
        "Capacity",
        "Fleet assignment",
        "Production",
        "Coordinates",
        "Description",
        "Artwork",
        "Audio",
        "Properties",
    };

    /// <summary>
    /// Leaves room for two field columns in each card before splitting the page.
    /// </summary>
    /// <param name="width">The viewport width.</param>
    /// <returns>Whether two whole sections fit side by side.</returns>
    internal static bool CanSplitSections(float width) =>
        width >= 2 * _minSectionWidth + SectionGap;

    /// <summary>
    /// Keeps pairs of ordinary fields and skill tables on the same breakpoint.
    /// </summary>
    /// <param name="width">The padded content width.</param>
    /// <returns>Whether to lay out a pair in one row.</returns>
    internal static bool CanPairFields(float width) => width >= 2 * MinInlineWidth;

    /// <summary>
    /// Limits the reading width of fields while letting their card span the viewport.
    /// </summary>
    /// <param name="width">The complete card width.</param>
    /// <returns>The usable width within the card.</returns>
    internal static float ContentWidth(float width) =>
        Math.Max(1, Math.Min(width - 2 * ContentEditorCardView.ContentInset, MaxFormWidth));

    /// <summary>
    /// Reserves a label and input for each compact rules setting.
    /// </summary>
    /// <param name="width">The width available to the settings.</param>
    /// <returns>The number of settings that fit on one line.</returns>
    internal static int SettingsColumns(float width) =>
        Math.Max(1, Math.Min((int)(width / _minSettingsColumnWidth), MaxSettingsColumns));

    /// <summary>
    /// Omits headings already supplied by the section or the individual field caption.
    /// </summary>
    /// <param name="field">The field to display.</param>
    /// <param name="sectionDepth">The number of enclosing headings already displayed.</param>
    /// <returns>The remaining headings in display order.</returns>
    internal static IReadOnlyList<string> GetHeadings(
        ContentPackEditorField field,
        int sectionDepth
    ) =>
        field.Group switch
        {
            "Settings"
            or "Ratings"
            or nameof(CapitalShip.MaximumVelocity)
            or nameof(CapitalShip.TurnTimeSeconds) => Array.Empty<string>(),
            _ when sectionDepth == 0 => field.SectionPath,
            _ => field.SectionPath.Skip(sectionDepth).ToArray(),
        };

    /// <summary>
    /// Includes optional unit authoring controls without adding XML until they are edited.
    /// </summary>
    /// <param name="record">The selected entry.</param>
    /// <returns>The complete form field collection.</returns>
    internal static IReadOnlyList<ContentPackEditorField> GetFields(ContentPackEditorRecord record)
    {
        List<ContentPackEditorField> fields = record.GetFields().ToList();
        if (record.Kind is nameof(CapitalShip) or nameof(Starfighter))
            fields.RemoveAll(field =>
                !IsUsedShipField(field)
                || ContentEditorContentSections.GetShipSection(field)
                    is ContentEditorContentSections.ModelSection
                        or ContentEditorContentSections.ComponentsSection
            );
        if (record.Kind == nameof(Officer))
        {
            fields.RemoveAll(field =>
                field.Group
                    is nameof(Officer.VoiceSet)
                        or nameof(Officer.CurrentRank)
                        or DefaultImageSetElementName
                || IsForceRankImageSetElement(field.Group)
            );
            fields.AddRange(ContentEditorUnitAudio.GetFields(record));
        }
        if (record.Kind == nameof(Planet))
            foreach (string member in ContentEditorPlanetArtwork.Members)
                if (!fields.Any(field => field.MemberName == member))
                    fields.Add(record.GetField(member));
        if (record.Kind == "ContentPack")
            foreach (
                string member in new[]
                {
                    nameof(ContentPackDefinition.StartupIntroVideoPath),
                    nameof(ContentPackDefinition.OpeningCrawlVideoPath),
                }
            )
                if (!fields.Any(field => field.MemberName == member))
                    fields.Add(record.GetField(member));
        if (record.Kind == "Building")
            fields.RemoveAll(field =>
                field.MemberName
                    is nameof(Building.ProductionType)
                        or nameof(Building.WeaponStrength)
            );
        if (record.Kind == "Trait")
        {
            fields.RemoveAll(field =>
                field.MemberName == nameof(OfficerTraitModifier.Scope)
                && (string)field.XmlElement.Attribute(nameof(OfficerTraitModifier.Stat))
                    != nameof(OfficerTraitStat.PersonnelTravelTime)
            );
        }
        foreach (string member in ContentEditorUnitArtworkLayout.GetMembers(record.Kind))
            if (!fields.Any(field => field.MemberName == member))
                fields.Add(record.GetField(member));
        if (record.Kind == "Faction")
        {
            string[] members =
                record.Element.Element(nameof(ContentFactionDefinition.FactionDataPath)) == null
                    ? new[] { "HQInstanceID", "DisallowedMissionTypeIDs" }
                    : new[] { nameof(ContentFactionDefinition.EditorIconImagePath) };
            foreach (string member in members)
                if (!fields.Any(field => field.MemberName == member))
                    fields.Add(record.GetField(member));
        }
        if (record.Kind == "Starfighter")
        {
            foreach (string member in new[] { "Role", nameof(Starfighter.FormationOrder) })
            {
                fields.RemoveAll(field => field.MemberName == member);
                fields.Add(record.GetField(member));
            }
        }
        if (
            record.Kind == nameof(CapitalShip)
            && !fields.Any(field => field.MemberName == nameof(CapitalShip.Roles))
        )
            fields.Add(record.GetField(nameof(CapitalShip.Roles)));
        if (record.Kind == "Officer")
        {
            foreach (string skill in new[] { "Diplomacy", "Espionage", "Combat", "Leadership" })
                if (!fields.Any(field => field.Group == "Ratings" && field.Name == skill))
                    fields.Add(record.GetRatingField(skill));
            string[] optional =
            {
                "AllowedRanks",
                "Traits",
                "RecruitingFactionInstanceIDs",
                "IsMain",
                "IsRecruitable",
                "CanBetray",
                "Loyalty",
                "LoyaltyVariance",
                "DiplomacyVariance",
                "EspionageVariance",
                "CombatVariance",
                "LeadershipVariance",
                "ShipResearch",
                "ShipResearchVariance",
                "TroopResearch",
                "TroopResearchVariance",
                "FacilityResearch",
                "FacilityResearchVariance",
                "JediProbability",
                "JediLevel",
                "JediLevelVariance",
                "IsKnownJedi",
                "IsJediTrainer",
                "GrowsForceOnMission",
            };
            foreach (string member in optional)
            {
                if (
                    record.IsEventOfficer
                    && member is "IsRecruitable" or "RecruitingFactionInstanceIDs"
                )
                    continue;
                if (!fields.Any(field => field.Group == member))
                    fields.Add(record.GetField(member));
            }
        }
        return fields;
    }

    /// <summary>
    /// Determines whether an officer is eligible for Force-rank artwork authoring.
    /// </summary>
    /// <param name="record">The selected content record.</param>
    /// <returns>Whether its Jedi probability is positive.</returns>
    internal static bool HasForceRankArtwork(ContentPackEditorRecord record) =>
        record?.Kind == nameof(Officer)
        && int.TryParse(record.GetField(nameof(Officer.JediProbability)).Value, out int probability)
        && probability > 0;

    /// <summary>
    /// Returns the selectable artwork sets for an officer record.
    /// </summary>
    /// <param name="record">The officer being edited.</param>
    /// <returns>Default, plus Force-rank tiers when the officer has positive Jedi probability.</returns>
    internal static IReadOnlyList<string> GetOfficerArtworkSetOptions(
        ContentPackEditorRecord record
    ) =>
        HasForceRankArtwork(record)
            ? new[]
            {
                DefaultArtworkSet,
                TraineeArtworkSet,
                StudentArtworkSet,
                KnightArtworkSet,
                MasterArtworkSet,
            }
            : new[] { DefaultArtworkSet };

    /// <summary>
    /// Looks up a Force-rank artwork descriptor by dropdown label.
    /// </summary>
    /// <param name="label">The dropdown label selected in the editor.</param>
    /// <param name="descriptor">The matching descriptor when found.</param>
    /// <returns>True when the label identifies a Force-rank tier.</returns>
    internal static bool TryGetForceRankArtworkSet(
        string label,
        out OfficerArtworkSetDescriptor descriptor
    )
    {
        foreach (OfficerArtworkSetDescriptor candidate in ForceRankArtworkSets)
            if (string.Equals(candidate.Label, label, StringComparison.Ordinal))
            {
                descriptor = candidate;
                return true;
            }
        descriptor = default;
        return false;
    }

    /// <summary>
    /// Looks up a Force-rank artwork descriptor by XML container element name.
    /// </summary>
    /// <param name="elementName">The XML element name.</param>
    /// <param name="descriptor">The matching descriptor when found.</param>
    /// <returns>True when the element identifies a Force-rank tier.</returns>
    internal static bool TryGetForceRankArtworkSetByElement(
        string elementName,
        out OfficerArtworkSetDescriptor descriptor
    )
    {
        foreach (OfficerArtworkSetDescriptor candidate in ForceRankArtworkSets)
            if (string.Equals(candidate.ElementName, elementName, StringComparison.Ordinal))
            {
                descriptor = candidate;
                return true;
            }
        descriptor = default;
        return false;
    }

    /// <summary>
    /// Reports whether an XML element name belongs to a Force-rank officer image set.
    /// </summary>
    /// <param name="elementName">The XML element name to test.</param>
    /// <returns>True when the element stores one of the four Force-rank tiers.</returns>
    internal static bool IsForceRankImageSetElement(string elementName) =>
        TryGetForceRankArtworkSetByElement(elementName, out _);

    /// <summary>
    /// Returns lower Force-rank container element names in descending fallback order.
    /// </summary>
    /// <param name="elementName">The XML element name of the active tier.</param>
    /// <returns>Preceding tier element names from closest lower tier down to Trainee.</returns>
    internal static IReadOnlyList<string> GetPrecedingForceRankElementNames(string elementName)
    {
        int index = -1;
        for (int candidate = 0; candidate < ForceRankArtworkSets.Count; candidate++)
            if (
                string.Equals(
                    ForceRankArtworkSets[candidate].ElementName,
                    elementName,
                    StringComparison.Ordinal
                )
            )
            {
                index = candidate;
                break;
            }
        if (index <= 0)
            return Array.Empty<string>();
        List<string> result = new(index);
        for (int lower = index - 1; lower >= 0; lower--)
            result.Add(ForceRankArtworkSets[lower].ElementName);
        return result;
    }

    /// <summary>
    /// Creates optional artwork fields for one Force-rank tier on an officer record.
    /// </summary>
    /// <param name="record">The officer being edited.</param>
    /// <param name="elementName">The XML container element name for the tier.</param>
    /// <param name="artwork">An existing or detached artwork container to reuse.</param>
    /// <returns>The tier's artwork fields in workflow order.</returns>
    internal static IReadOnlyList<ContentPackEditorField> GetForceRankArtworkFields(
        ContentPackEditorRecord record,
        string elementName,
        XElement artwork = null
    )
    {
        artwork ??= record.Element.Element(elementName) ?? new XElement(elementName);
        return ContentEditorUnitArtworkLayout
            .GetMembers(nameof(Officer))
            .Select(member =>
                ContentPackEditorField.CreateOptional(
                    record,
                    artwork,
                    member,
                    typeof(string),
                    containerTypeOverride: typeof(OfficerImageSet)
                )
            )
            .ToArray();
    }

    /// <summary>
    /// Finds the artwork fields belonging to the same artwork set as a selected field.
    /// </summary>
    /// <param name="field">A field in the ordinary or Force-rank artwork set.</param>
    /// <returns>The corresponding artwork fields.</returns>
    internal static IReadOnlyList<ContentPackEditorField> GetRelatedArtworkFields(
        ContentPackEditorField field
    ) =>
        IsForceRankImageSetElement(field.Container?.Name.LocalName)
            ? GetForceRankArtworkFields(
                field.Record,
                field.Container.Name.LocalName,
                field.Container
            )
            : ContentEditorUnitArtworkLayout
                .GetMembers(field.Record)
                .Select(field.Record.GetField)
                .ToArray();

    /// <summary>
    /// Finds the fields displayed beside the ship model picker.
    /// </summary>
    /// <param name="ship">The ship record being edited.</param>
    /// <returns>The model and geometry settings for the Model tab.</returns>
    internal static IEnumerable<ContentPackEditorField> GetShipModelSettings(
        ContentPackEditorRecord ship
    )
    {
        List<ContentPackEditorField> settings = ship.GetFields()
            .Where(field =>
                ContentEditorContentSections.GetShipSection(field)
                    == ContentEditorContentSections.ModelSection
                && field.Group != nameof(CapitalShip.Bounds)
                && IsUsedShipField(field)
                && !ContentEditorContentSections.UsesShipModelPicker(field)
            )
            .ToList();
        if (!string.IsNullOrWhiteSpace(ship.GetShipModelPath().Value))
        {
            if (
                !settings.Any(field =>
                    field.ContainerType == typeof(ShipModel)
                    && field.MemberName == nameof(ShipModel.MaterialVariant)
                )
            )
                settings.Add(
                    ship.GetShipModelTextField(
                        nameof(ShipModel.MaterialVariant),
                        "Material variant"
                    )
                );
            if (
                !settings.Any(field =>
                    field.ContainerType == typeof(ShipModel)
                    && field.MemberName == nameof(ShipModel.AnimationClip)
                )
            )
                settings.Add(
                    ship.GetShipModelTextField(nameof(ShipModel.AnimationClip), "Animation clip")
                );
        }
        return settings;
    }

    /// <summary>
    /// Limits ship controls to settings consumed by the game and its presentation.
    /// </summary>
    /// <param name="field">The authored ship field.</param>
    /// <returns>Whether to show the field in the inspector.</returns>
    private static bool IsUsedShipField(ContentPackEditorField field) =>
        field.Group switch
        {
            nameof(CapitalShip.ReverseSpeed)
            or nameof(CapitalShip.ForwardAccelerationTimeSeconds)
            or nameof(CapitalShip.ForwardDecelerationTimeSeconds)
            or nameof(CapitalShip.SlideAccelerationTimeSeconds)
            or nameof(CapitalShip.SlideDecelerationTimeSeconds)
            or nameof(CapitalShip.SideSlipDampingSeconds)
            or nameof(CapitalShip.RotationDampingSeconds)
            or nameof(CapitalShip.BankingConstant) => false,
            nameof(CapitalShip.MaximumVelocity) => field.MemberName
                == nameof(System.Numerics.Vector3.Z),
            nameof(CapitalShip.TurnTimeSeconds) => field.MemberName == nameof(ShipTurnTime.Yaw),
            nameof(CapitalShip.MovementCollision) => field.ContainerType
                == typeof(MovementCollisionCylinder),
            nameof(CapitalShip.Model) => field
                .XmlElement.AncestorsAndSelf()
                .FirstOrDefault(node => node.Parent?.Name == nameof(CapitalShip.Model))
                ?.Name.LocalName
                is not (nameof(ShipModel.BurningEffect) or nameof(ShipModel.BreakupModelPaths)),
            _ => true,
        };

    /// <summary>
    /// Identifies the supported bank and projectile settings.
    /// </summary>
    /// <param name="field">An authored field in the bank.</param>
    /// <returns>Whether the setting contributes to the bank.</returns>
    internal static bool IsUsedWeaponBankField(ContentPackEditorField field)
    {
        var ancestry = field.XmlElement.AncestorsAndSelf().ToArray();
        XElement bank = ancestry.FirstOrDefault(node => node.Name == "Bank");
        if (bank == null)
            return false;
        XElement setting = ancestry.FirstOrDefault(node => node.Parent == bank);
        if (
            setting?.Name == nameof(WeaponBank.ShotsPerVolley)
            && bank.Element(nameof(WeaponBank.FiringSequence)) != null
        )
            return false;
        if (setting?.Name == nameof(WeaponBank.Projectile))
            return ancestry.FirstOrDefault(node => node.Parent == setting)?.Name.LocalName
                is nameof(ProjectileData.Damage)
                    or nameof(ProjectileData.DeliveryMode)
                    or nameof(ProjectileData.Speed)
                    or nameof(ProjectileData.LifetimeSeconds)
                    or nameof(ProjectileData.Length)
                    or nameof(ProjectileData.Width)
                    or nameof(ProjectileData.EffectDurationSeconds)
                    or nameof(ProjectileData.ColorHex)
                    or nameof(ProjectileData.DamageMultiplierByTarget)
                    or nameof(ProjectileData.ShieldImpactSoundPaths)
                    or nameof(ProjectileData.HullImpactSoundPaths)
                    or nameof(ProjectileData.ShieldImpactEffect)
                    or nameof(ProjectileData.HullImpactEffect);

        return setting?.Name.LocalName
            is nameof(WeaponBank.WeaponType)
                or nameof(WeaponBank.Range)
                or nameof(WeaponBank.FiringSoundPaths)
                or nameof(WeaponBank.ShotsPerVolley)
                or nameof(WeaponBank.FireIntervalSeconds)
                or nameof(WeaponBank.RandomCooldownSeconds)
                or nameof(WeaponBank.Accuracy)
                or nameof(WeaponBank.AccuracyByTarget);
    }

    /// <summary>
    /// Gets a stable section order without reordering fields inside their authored group.
    /// </summary>
    /// <param name="field">The field to place.</param>
    /// <returns>The section order.</returns>
    internal static int GetOrder(ContentPackEditorField field)
    {
        string group = ContentPackEditorFieldMetadata.GetInspectorGroup(field);
        if (group == "Identity")
            return 0;
        if (field.Record.Kind == "Building" && group == "Production")
            return 1;
        return Array.IndexOf(_groups, group) + 2;
    }

    /// <summary>
    /// Keeps related controls together within each inspector section.
    /// </summary>
    /// <param name="field">The field within a section.</param>
    /// <returns>The field's position relative to fields in the same section.</returns>
    internal static int GetFieldOrder(ContentPackEditorField field) =>
        field.MemberName switch
        {
            "DisplayName" => 0,
            "TypeID" or "InstanceID" => 1,
            nameof(ContentFactionDefinition.EditorIconImagePath) => 2,
            nameof(OfficerTraitDefinition.DisplayImagePath) when field.Record.Kind == "Trait" => 2,
            nameof(CapitalShip.Roles) when field.Record.Kind == nameof(CapitalShip) => 9,
            nameof(Officer.AllowedRanks) when field.Record.Kind == nameof(Officer) => 0,
            nameof(Officer.Traits) when field.Record.Kind == nameof(Officer) => 1,
            "GarrisonTroopTypeID" => 0,
            "UprisingResistance" => 1,
            "CivilianBombardmentCoreSupportPenalty" => 2,
            "CivilianBombardmentOuterRimSupportPenalty" => 3,
            "SupportResistance" => 4,
            "BattleLossLoyaltyDivisor" => 5,
            _ => 8,
        };
}
