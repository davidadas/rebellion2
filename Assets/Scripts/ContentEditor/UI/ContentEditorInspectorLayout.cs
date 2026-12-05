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
            fields.RemoveAll(field => !IsUsedShipField(field) || !IsGeneralShipField(field));
        if (record.Kind == nameof(Officer))
        {
            fields.RemoveAll(field => field.Group == nameof(Officer.VoiceSet));
            fields.AddRange(ContentEditorUnitAudio.GetFields(record));
        }
        if (record.Kind == nameof(Planet))
            foreach (
                string member in ContentEditorPlanetArtwork.Members.Append(
                    nameof(Planet.BattleAppearance)
                )
            )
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
        if (record.Kind == "Trait")
            foreach (
                string member in new[]
                {
                    "LeadershipBonusPercent",
                    "PersonnelTravelTimePercent",
                    "SharesPersonnelTravelTimeModifier",
                }
            )
                if (!fields.Any(field => field.MemberName == member))
                    fields.Add(record.GetField(member));
        return fields;
    }

    /// <summary>
    /// Keeps settings with a dedicated ship tab out of the General form.
    /// </summary>
    /// <param name="field">The authored ship field.</param>
    /// <returns>Whether the General tab displays this field.</returns>
    private static bool IsGeneralShipField(ContentPackEditorField field)
    {
        if (field.Group is nameof(CapitalShip.Model) or nameof(CapitalShip.Bounds))
            return false;

        bool isMountField =
            field.Group == "Components"
            && field
                .XmlElement.AncestorsAndSelf()
                .Any(node => node.Name == "Hardpoints" && node.Parent?.Name == "Components");
        return !isMountField
            || field.Record.Kind == nameof(Starfighter)
                && field.MemberName
                    is nameof(WeaponData.WeaponType)
                        or nameof(WeaponData.Range)
                        or nameof(ProjectileData.Damage)
                        or nameof(WeaponData.ShotsPerVolley);
    }

    /// <summary>
    /// Limits ship controls to settings consumed by the game and its presentation.
    /// </summary>
    /// <param name="field">The authored ship field.</param>
    /// <returns>Whether to show the field in the inspector.</returns>
    private static bool IsUsedShipField(ContentPackEditorField field) =>
        field.Group switch
        {
            nameof(CapitalShip.FlightPaths)
            or nameof(CapitalShip.ReverseSpeed)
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
            nameof(CapitalShip.Model) => field.MemberName
                is not (nameof(ShipModel.BurningEffect) or nameof(ShipModel.BreakupModelPath)),
            "Components" => IsUsedShipComponentField(field),
            _ => true,
        };

    /// <summary>
    /// Identifies controls backed by the installed equipment used in combat.
    /// </summary>
    /// <param name="field">A field beneath the ship's components.</param>
    /// <returns>Whether combat uses the setting.</returns>
    private static bool IsUsedShipComponentField(ContentPackEditorField field)
    {
        XElement component = field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(node => node.Parent?.Name == "Components");
        return component?.Name.LocalName switch
        {
            nameof(ShieldGenerator) => field.MemberName
                is nameof(ShieldGenerator.Capacity)
                    or nameof(ShieldGenerator.RechargeRate)
                    or nameof(ShieldArc.Facing),
            nameof(SublightEngine) => field.MemberName == nameof(SublightEngine.Thrust),
            nameof(Hyperdrive) => field.MemberName == nameof(Hyperdrive.Rating),
            nameof(StarfighterBay) => field.MemberName == nameof(StarfighterBay.Capacity),
            nameof(TractorBeam) => field.MemberName
                is nameof(TractorBeam.Power)
                    or nameof(TractorBeam.Range),
            "Hardpoints" => IsUsedHardpointField(field),
            _ => false,
        };
    }

    /// <summary>
    /// Identifies the supported mounting, aiming, and first-bank settings.
    /// </summary>
    /// <param name="field">An authored field in the hardpoint layout.</param>
    /// <returns>Whether the setting contributes to an active mount.</returns>
    private static bool IsUsedHardpointField(ContentPackEditorField field)
    {
        var ancestry = field.XmlElement.AncestorsAndSelf().ToArray();
        XElement bank = ancestry.FirstOrDefault(node => node.Name == "Bank");
        if (bank != null)
        {
            if (bank.ElementsBeforeSelf(bank.Name).Any())
                return false;

            XElement setting = ancestry.FirstOrDefault(node => node.Parent == bank);
            if (setting?.Name == nameof(WeaponData.Projectile))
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
                        or nameof(ProjectileData.ImpactSound)
                        or nameof(ProjectileData.ShieldImpactEffect)
                        or nameof(ProjectileData.HullImpactEffect);

            return setting?.Name.LocalName
                is nameof(WeaponData.WeaponType)
                    or nameof(WeaponData.Range)
                    or nameof(WeaponData.FiringSound)
                    or nameof(WeaponData.ShotsPerVolley)
                    or nameof(WeaponData.FireIntervalSeconds)
                    or nameof(WeaponData.RandomCooldownSeconds)
                    or nameof(WeaponData.Accuracy)
                    or nameof(WeaponData.AccuracyByTarget);
        }

        return ancestry
            .FirstOrDefault(node => node.Parent?.Name == nameof(Hardpoint))
            ?.Name.LocalName
            is nameof(Hardpoint.Position)
                or nameof(Hardpoint.FacingDegrees)
                or nameof(Hardpoint.FiringArcs)
                or nameof(Hardpoint.ModelPath)
                or nameof(Hardpoint.ModelNodePath)
                or nameof(Hardpoint.YawPivot)
                or nameof(Hardpoint.PitchPivot)
                or nameof(Hardpoint.Targeting)
                or nameof(Hardpoint.Muzzles);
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
            "GarrisonTroopTypeID" => 0,
            "UprisingResistance" => 1,
            "CivilianBombardmentCoreSupportPenalty" => 2,
            "CivilianBombardmentOuterRimSupportPenalty" => 3,
            "SupportResistance" => 4,
            "BattleLossLoyaltyDivisor" => 5,
            _ => 8,
        };
}
