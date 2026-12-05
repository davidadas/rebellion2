using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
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
            fields.RemoveAll(field => !IsActiveShipField(record, field));
        if (record.Kind == nameof(Officer))
        {
            fields.RemoveAll(field => field.Group == nameof(Officer.VoiceSet));
            fields.AddRange(ContentEditorUnitAudio.GetFields(record));
        }
        if (record.Kind == "Planet")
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

    // The dedicated views display the hull model and capital weapon controls.
    // Unused equipment details remain available in the source XML.
    /// <summary>
    /// Filters ship settings to values used by the current game and preview.
    /// </summary>
    /// <param name="ship">The ship being edited.</param>
    /// <param name="field">The authoring field.</param>
    /// <returns>Whether the field belongs in the ship inspector.</returns>
    private static bool IsActiveShipField(
        ContentPackEditorRecord ship,
        ContentPackEditorField field
    )
    {
        XElement owner = field
            .XmlElement.AncestorsAndSelf()
            .FirstOrDefault(node =>
                node.Parent?.Name == "Components" || node.Parent == ship.Element
            );
        if (owner == null || owner.Parent == ship.Element)
            return owner?.Name.LocalName is not ("Model" or "FlightPaths" or "Bounds");

        return owner.Name.LocalName switch
        {
            "Hardpoints" => ship.Kind == nameof(Starfighter)
                && field.MemberName is "WeaponType" or "Range" or "Damage" or "ShotsPerVolley",
            "ShieldGenerator" => field.MemberName is "Capacity" or "RechargeRate" or "Facing",
            "SublightEngine" => field.MemberName == "Thrust",
            "Hyperdrive" => field.MemberName == "Rating",
            "StarfighterBay" => field.MemberName is "Capacity" or "LaunchDelaySeconds",
            "TractorBeam" => field.MemberName is "Power" or "Range",
            _ => false,
        };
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
