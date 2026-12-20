using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.Galaxy;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;

/// <summary>
/// Arranges authored fields around identity, skills, production, and media tasks.
/// </summary>
internal static class ContentEditorInspectorLayout
{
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
                field.Group is nameof(Officer.VoiceSet) or nameof(Officer.CurrentRank)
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
                if (!fields.Any(field => field.Group == member))
                    fields.Add(record.GetField(member));
        }
        return fields;
    }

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
