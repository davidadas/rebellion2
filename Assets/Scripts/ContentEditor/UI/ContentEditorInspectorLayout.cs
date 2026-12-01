using System;
using System.Collections.Generic;
using System.Linq;
using Rebellion.Game.Units;

/// <summary>
/// Arranges authored fields around identity, skills, production, and media tasks.
/// </summary>
internal static class ContentEditorInspectorLayout
{
    private static readonly string[] _groups =
    {
        "Identity",
        "Skills",
        "Command and missions",
        "Loyalty",
        "Force",
        "Production",
        "Movement",
        "Durability",
        "Weapons",
        "Capacity",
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
        if (record.Kind == nameof(Building))
        {
            fields.RemoveAll(field =>
                field.Group == nameof(Building.ProductionRates)
                || field.MemberName
                    is nameof(Building.WeaponStrength)
                        or nameof(Building.ProcessRate)
            );
            foreach (ManufacturingType type in Building.SupportedProductionTypes)
                fields.Add(record.GetProductionRateField(type));
            if (
                record.GetField(nameof(Building.BuildingType)).Value
                is nameof(BuildingType.Mine)
                    or nameof(BuildingType.Refinery)
            )
                fields.Add(record.GetField(nameof(Building.ProcessRate)));
        }
        foreach (string member in ContentEditorUnitArtworkLayout.GetMembers(record.Kind))
            if (!fields.Any(field => field.MemberName == member))
                fields.Add(record.GetField(member));
        if (
            record.Kind is "CapitalShip" or "Starfighter"
            && !fields.Any(field => field.MemberName == nameof(CapitalShip.HyperdriveCount))
        )
            fields.Add(record.GetField(nameof(CapitalShip.HyperdriveCount)));
        if (record.Kind == "Faction" && record.Element.Element("FactionDataPath") == null)
            foreach (string member in new[] { "HQInstanceID", "DisallowedMissionTypeIDs" })
                if (!fields.Any(field => field.MemberName == member))
                    fields.Add(record.GetField(member));
        if (record.Kind == "Starfighter")
        {
            fields.RemoveAll(field => field.MemberName == "Roles");
            foreach (string member in new[] { "Role", "FormationPriority" })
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
    /// Gets a stable section order without reordering fields inside their authored group.
    /// </summary>
    /// <param name="field">The field to place.</param>
    /// <returns>The section order.</returns>
    internal static int GetOrder(ContentPackEditorField field)
    {
        return Array.IndexOf(_groups, ContentPackEditorFieldMetadata.GetInspectorGroup(field));
    }
}
