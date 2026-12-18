using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Creates independent starting-setup entries using their declared data models.
/// </summary>
internal static class ContentEditorGenerationFactory
{
    /// <summary>
    /// Returns whether another entry can be created for a collection.
    /// </summary>
    /// <param name="type">The declared collection item type.</param>
    /// <param name="existingEntries">The entries already present in the collection.</param>
    /// <returns>True when the factory can create another valid entry.</returns>
    internal static bool CanCreate(Type type, IReadOnlyList<XElement> existingEntries) =>
        type != typeof(StartingIntelligenceProfile)
        || GetNextStartingIntelligenceDifficulty(existingEntries).HasValue;

    /// <summary>
    /// Creates an empty entry, retaining model defaults and usable creation quantities.
    /// </summary>
    /// <param name="type">The declared collection item type.</param>
    /// <param name="existingEntries">The entries already present in the collection.</param>
    /// <returns>The detached serialized entry.</returns>
    internal static XElement Create(Type type, IReadOnlyList<XElement> existingEntries = null)
    {
        object value = type.Name switch
        {
            nameof(OfficerTraitModifier) => new OfficerTraitModifier
            {
                Stat = OfficerTraitStat.Leadership,
                Amount = 0,
            },
            nameof(StartingOfficerRule) => new StartingOfficerRule
            {
                OfficerInstanceID = string.Empty,
                GalaxySizes = null,
            },
            nameof(FactionSetup) => new FactionSetup
            {
                FactionID = string.Empty,
                NumStartingOfficers = new(),
                StartingPlanets = new(),
            },
            nameof(StartingPlanet) => new StartingPlanet
            {
                PlanetTypeID = null,
                VisibleToFactionIDs = null,
            },
            nameof(StartingIntelligenceProfile) => CreateStartingIntelligenceProfile(
                existingEntries
            ),
            nameof(FactionBucketConfig) => new FactionBucketConfig
            {
                FactionID = string.Empty,
                Overrides = null,
            },
            nameof(FactionBucketOverride) => new FactionBucketOverride(),
            nameof(WeightedFacilityEntry) => new WeightedFacilityEntry(),
            nameof(HQFacilityLoadout) => new HQFacilityLoadout
            {
                FactionID = null,
                PlanetTypeID = GameGenerationConfig.FactionHqSentinel,
                FacilityTypeIDs = new(),
            },
            nameof(FixedGarrison) => new FixedGarrison
            {
                FactionID = string.Empty,
                PlanetTypeID = string.Empty,
                Units = new(),
            },
            nameof(FixedFleet) => new FixedFleet
            {
                FactionID = string.Empty,
                PlanetTypeID = string.Empty,
                SpawnChancePct = 100,
                TargetPlanets = null,
                ShipEntries = new(),
            },
            nameof(FixedFleetShip) => new FixedFleetShip
            {
                TypeID = string.Empty,
                Count = 1,
                Cargo = null,
            },
            nameof(FactionBudget) => new FactionBudget
            {
                FactionID = string.Empty,
                BudgetLevels = new(),
                UnitTable = new(),
                Bonuses = null,
            },
            nameof(WeightedUnitEntry) => new WeightedUnitEntry { Weight = 1, Units = new() },
            nameof(StartingUnitBudgetBonus) => new StartingUnitBudgetBonus { BudgetLevels = new() },
            nameof(BudgetLevel) => new BudgetLevel(),
            nameof(PlanetResourceProfile) => new PlanetResourceProfile
            {
                CoreEnergy = new(),
                RimEnergy = new(),
                CoreRawMaterials = new(),
                RimRawMaterials = new(),
            },
            nameof(UnitEntry) => new UnitEntry { TypeID = string.Empty, Count = 1 },
            _ => throw new ArgumentException(
                "This collection cannot be extended here.",
                nameof(type)
            ),
        };
        using StringWriter writer = new();
        new GameSerializer(
            type,
            new GameSerializerSettings { RootName = SerializationMetadata.GetElementName(type) }
        ).Serialize(writer, value);
        XElement entry = XElement.Parse(writer.ToString());
        foreach (XElement member in entry.Elements())
        {
            if (SerializationMetadata.GetElementType(type, member.Name.LocalName) == typeof(bool))
                member.SetValue(bool.Parse(member.Value));
        }
        return entry;
    }

    /// <summary>
    /// Creates the next unused difficulty profile so consecutive additions remain valid.
    /// </summary>
    /// <param name="existingEntries">The profiles already present in the collection.</param>
    /// <returns>A profile for the first difficulty not already represented.</returns>
    private static StartingIntelligenceProfile CreateStartingIntelligenceProfile(
        IReadOnlyList<XElement> existingEntries
    )
    {
        GameDifficulty difficulty =
            GetNextStartingIntelligenceDifficulty(existingEntries)
            ?? throw new InvalidOperationException(
                "Every starting-intelligence difficulty is already configured."
            );
        return new StartingIntelligenceProfile { Difficulty = difficulty };
    }

    /// <summary>
    /// Finds the first difficulty not represented by an existing profile.
    /// </summary>
    /// <param name="existingEntries">The profiles already present in the collection.</param>
    /// <returns>The next available difficulty, or null when every difficulty is configured.</returns>
    private static GameDifficulty? GetNextStartingIntelligenceDifficulty(
        IReadOnlyList<XElement> existingEntries
    )
    {
        HashSet<GameDifficulty> configured = (existingEntries ?? Array.Empty<XElement>())
            .Select(entry => entry.Element(nameof(StartingIntelligenceProfile.Difficulty))?.Value)
            .Select(value =>
                Enum.TryParse(value, out GameDifficulty difficulty)
                    ? (GameDifficulty?)difficulty
                    : null
            )
            .Where(difficulty => difficulty.HasValue)
            .Select(difficulty => difficulty.Value)
            .ToHashSet();
        foreach (GameDifficulty difficulty in Enum.GetValues(typeof(GameDifficulty)))
            if (!configured.Contains(difficulty))
                return difficulty;
        return null;
    }

    /// <summary>
    /// Attaches an optional setup member in declaration order and replaces mutually exclusive destinations.
    /// </summary>
    /// <param name="owner">The containing setup object.</param>
    /// <param name="element">The authored member being attached.</param>
    /// <param name="type">The containing serialized type.</param>
    internal static void AttachMember(XElement owner, XElement element, Type type)
    {
        string name = element.Name.LocalName;
        if (
            owner.Name.LocalName == "StartingOfficerRule"
            && name is "DestinationTypeID" or "DestinationInstanceID"
        )
            owner
                .Element(
                    name == "DestinationTypeID" ? "DestinationInstanceID" : "DestinationTypeID"
                )
                ?.Remove();
        if (owner.Name.LocalName == "FixedFleet" && name is "PlanetTypeID" or "TargetPlanets")
            owner.Element(name == "PlanetTypeID" ? "TargetPlanets" : "PlanetTypeID")?.Remove();
        if (element.Parent == owner)
            return;
        if (element.Parent != null)
            element.Remove();
        string[] members = type.GetProperties()
            .Where(property =>
                SerializationMetadata.GetElementType(type, property.Name) == property.PropertyType
            )
            .Select(property => property.Name)
            .ToArray();
        int index = Array.IndexOf(members, name);
        XElement following = owner
            .Elements()
            .FirstOrDefault(child => Array.IndexOf(members, child.Name.LocalName) > index);
        if (following == null)
            owner.Add(element);
        else
            following.AddBeforeSelf(element);
    }
}
