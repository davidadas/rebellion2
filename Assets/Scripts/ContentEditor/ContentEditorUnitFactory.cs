using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Util.Serialization;

/// <summary>
/// Creates empty authored unit definitions without copying runtime state or existing units.
/// </summary>
internal static class ContentEditorUnitFactory
{
    private const string _components = "Components";
    private const string _hardpoints = "Hardpoints";

    private static readonly string[] _capitalShipComponents =
    {
        nameof(Hardpoint),
        nameof(ShieldGenerator),
        nameof(SublightEngine),
        nameof(Hyperdrive),
        nameof(StarfighterBay),
        nameof(TractorBeam),
        nameof(GravityWellGenerator),
    };

    private static readonly string[] _starfighterComponents =
    {
        nameof(Hardpoint),
        nameof(ShieldGenerator),
        nameof(SublightEngine),
        nameof(Hyperdrive),
    };

    /// <summary>
    /// Lists the components the inspector can add and edit for the selected unit.
    /// </summary>
    /// <param name="kind">The serialized unit type.</param>
    /// <returns>The available component types.</returns>
    internal static IReadOnlyList<string> GetShipComponentTypes(string kind) =>
        kind switch
        {
            nameof(CapitalShip) => _capitalShipComponents,
            nameof(Starfighter) => _starfighterComponents,
            _ => Array.Empty<string>(),
        };

    /// <summary>
    /// Installs one component and assigns a mod-scoped ID when it needs one.
    /// </summary>
    /// <param name="ship">The ship definition.</param>
    /// <param name="kind">The component to add.</param>
    /// <param name="modID">The mod that owns the new component.</param>
    /// <param name="position">The placement in ship coordinates, when available.</param>
    /// <param name="facing">The initial bearing for a hardpoint.</param>
    /// <returns>The installed component element.</returns>
    internal static XElement AddShipComponent(
        XElement ship,
        string kind,
        string modID,
        System.Numerics.Vector3? position,
        float facing
    )
    {
        if (!GetShipComponentTypes(ship.Name.LocalName).Contains(kind))
            throw new ArgumentException("Choose a component supported by this ship.", nameof(kind));

        XElement components = ship.Element(_components) ?? new XElement(_components);
        XElement container =
            kind == nameof(Hardpoint)
                ? components.Element(_hardpoints) ?? new XElement(_hardpoints)
                : components;
        ShipComponent component = kind switch
        {
            nameof(Hardpoint) => new Hardpoint
            {
                FacingDegrees = facing,
                Banks = new() { CreateWeaponBank("main") },
            },
            nameof(ShieldGenerator) => new ShieldGenerator { Capacity = 0, RechargeRate = 0 },
            nameof(SublightEngine) => new SublightEngine(),
            nameof(Hyperdrive) => new Hyperdrive(),
            nameof(StarfighterBay) => new StarfighterBay(),
            nameof(TractorBeam) => new TractorBeam(),
            nameof(GravityWellGenerator) => new GravityWellGenerator(),
            _ => throw new ArgumentException("Choose a ship component.", nameof(kind)),
        };

        component.Position = position;
        if (
            ShipComponent.RequiresComponentID(component.GetType())
            || container.Element(kind) != null
        )
        {
            HashSet<string> used = components
                .Descendants()
                .Attributes(nameof(ShipComponent.ComponentID))
                .Select(attribute => attribute.Value)
                .ToHashSet(StringComparer.Ordinal);
            string prefix = component is Hardpoint ? "hardpoint" : "component";
            component.ComponentID = ReserveID(used, modID, prefix);
        }
        XElement installed = Serialize(kind, component);
        if (components.Parent == null)
            ship.Add(components);
        if (container.Parent == null)
            components.Add(container);
        container.Add(installed);
        return installed;
    }

    /// <summary>
    /// Creates the next bank with an ID scoped to the owning mod.
    /// </summary>
    /// <param name="banks">The banks already installed on the mount.</param>
    /// <param name="modID">The mod ID when editing a mod.</param>
    /// <returns>The bank element using its collection's XML item name.</returns>
    internal static XElement CreateWeaponBank(ContentPackEditorCollection banks, string modID)
    {
        HashSet<string> used = banks
            .Entries.Select(bank => (string)bank.Attribute(nameof(WeaponBank.BankID)))
            .ToHashSet(StringComparer.Ordinal);
        return Serialize(banks.ItemName, CreateWeaponBank(ReserveID(used, modID, "bank")));
    }

    /// <summary>
    /// Creates a basic laser bank ready to edit.
    /// </summary>
    /// <param name="id">The bank ID within the mount.</param>
    /// <returns>The initial bank settings.</returns>
    private static WeaponBank CreateWeaponBank(string id) =>
        new()
        {
            BankID = id,
            WeaponType = HardpointWeaponType.LaserCannon,
            Range = 1,
            Projectile = new ProjectileData { Damage = 1 },
        };

    /// <summary>
    /// Identifies the unit definitions supported by the authoring forms.
    /// </summary>
    /// <param name="kind">The serialized record name.</param>
    /// <returns>True for an editable unit category.</returns>
    internal static bool CanCreate(string kind)
    {
        return kind
            is "Officer"
                or "SpecialForce"
                or "Regiment"
                or "CapitalShip"
                or "Starfighter"
                or "Building";
    }

    /// <summary>
    /// Assigns component IDs to ship definitions in a staged catalog.
    /// </summary>
    /// <param name="catalog">The staged XML catalog.</param>
    /// <param name="modID">The owning mod's stable identity, when editing a mod.</param>
    /// <param name="effectiveText">The current effective catalog when the staged catalog is authored XML.</param>
    /// <returns>True when the editor assigned any component IDs.</returns>
    internal static bool AssignCatalogComponentIDs(
        XElement catalog,
        string modID,
        string effectiveText = null
    )
    {
        if (catalog.Name.LocalName is not ("CapitalShips" or "Starfighters"))
            return false;

        ILookup<string, XElement> effectiveShips =
            effectiveText == null
                ? null
                : XElement
                    .Parse(effectiveText)
                    .Elements()
                    .ToLookup(
                        ship => (string)ship.Element(nameof(CapitalShip.TypeID)),
                        StringComparer.Ordinal
                    );
        bool assigned = false;
        foreach (XElement ship in catalog.Elements())
        {
            IEnumerable<string> reservedIDs = effectiveShips
                ?[(string)ship.Element(nameof(CapitalShip.TypeID))].SelectMany(existing =>
                    existing.Element(_components)?.Descendants() ?? Enumerable.Empty<XElement>()
                )
                .Attributes(nameof(ShipComponent.ComponentID))
                .Select(id => id.Value);
            assigned |= AssignComponentIDs(ship, modID, reservedIDs);
        }
        return assigned;
    }

    /// <summary>
    /// Assigns identities to the edited ship's addressed parts and repeated parts.
    /// </summary>
    /// <param name="ship">The complete edited ship record.</param>
    /// <param name="modID">The owning mod's stable identity, when editing a mod.</param>
    /// <param name="reservedIDs">Identities already present in the effective ship.</param>
    /// <returns>True when the editor assigned any component IDs.</returns>
    private static bool AssignComponentIDs(
        XElement ship,
        string modID,
        IEnumerable<string> reservedIDs
    )
    {
        if (
            ship.Name.LocalName is not (nameof(CapitalShip) or nameof(Starfighter))
            || ship.Element(_components) is not { } components
        )
            return false;

        Dictionary<string, XElement> identified = new(StringComparer.Ordinal);
        HashSet<(XElement Owner, XName Kind)> unnamed = new();
        List<XElement> newParts = new();
        foreach (XElement part in components.Descendants())
        {
            Type type = ContentPackEditorFieldSchema.GetValueType(ship, part);
            if (!typeof(ShipComponent).IsAssignableFrom(type))
                continue;

            string id = (string)part.Attribute(nameof(ShipComponent.ComponentID));
            bool selectsExistingPart =
                (bool?)part.Attribute("Move") == true || (bool?)part.Attribute("Remove") == true;
            if (string.IsNullOrWhiteSpace(id))
            {
                if (selectsExistingPart)
                    continue;
                if (
                    !ShipComponent.RequiresComponentID(type)
                    && unnamed.Add((part.Parent, part.Name))
                )
                    continue;
            }
            else
            {
                if (identified.TryAdd(id, part))
                    continue;
                if (selectsExistingPart || !XNode.DeepEquals(identified[id], part))
                    throw new InvalidDataException(
                        $"ComponentID '{id}' identifies two different parts on this ship. Give each part its own ID."
                    );
            }
            newParts.Add(part);
        }

        HashSet<string> used = new(identified.Keys, StringComparer.Ordinal);
        if (reservedIDs != null)
            used.UnionWith(reservedIDs);
        foreach (XElement part in newParts)
            part.SetAttributeValue(nameof(ShipComponent.ComponentID), ReserveID(used, modID));
        return newParts.Count > 0;
    }

    /// <summary>
    /// Allocates and reserves a free ID for an installed part.
    /// </summary>
    /// <param name="used">IDs already reserved in the containing collection.</param>
    /// <param name="modID">The mod ID when editing a mod.</param>
    /// <param name="kind">The prefix for the part being added.</param>
    /// <returns>The reserved ID.</returns>
    private static string ReserveID(HashSet<string> used, string modID, string kind = "component")
    {
        string prefix = modID == null ? kind : $"{modID}-{kind}";
        int suffix = 1;
        string id;
        do id = FormattableString.Invariant($"{prefix}-{suffix++}");
        while (!used.Add(id));
        return id;
    }

    /// <summary>
    /// Creates a definition with empty artwork, zero ratings, and no runtime assignments.
    /// </summary>
    /// <param name="kind">The serialized record name.</param>
    /// <returns>The detached unit definition.</returns>
    internal static XElement Create(string kind)
    {
        if (!CanCreate(kind))
            throw new ArgumentException("Choose a unit category.", nameof(kind));
        XElement unit = new XElement(
            kind,
            new XElement(
                "DisplayName",
                "New " + ContentPackEditorField.FormatName(kind).ToLowerInvariant()
            ),
            new[]
            {
                "DisplayImagePath",
                "SmallDisplayImagePath",
                "MessageImagePath",
                "EncyclopediaImagePath",
                "InTransitImagePath",
                "InTransitSmallImagePath",
                "DamagedImagePath",
                "DamagedSmallImagePath",
                "InjuredImagePath",
                "CapturedOverlayImagePath",
                "Description",
                "EncyclopediaDescription",
            }
                .Where(name =>
                    kind != nameof(CapitalShip) || name != nameof(CapitalShip.Description)
                )
                .Select(name => new XElement(name))
        );
        if (kind == "Officer")
        {
            unit.Add(
                new XElement(nameof(Officer.BackgroundImagePath)),
                new XElement("IsMain", false),
                new XElement("IsRecruitable", true),
                new XElement("CanBetray", true),
                new XElement("Loyalty", 100),
                new XElement("RecruitingFactionInstanceIDs"),
                Ratings(),
                new XElement("VoiceSet", new XElement("Order", new XElement("Path")))
            );
            return unit;
        }
        unit.Add(
            new XElement("ManufacturingFactionInstanceIDs"),
            Zeroes(
                "ConstructionCost",
                "MaintenanceCost",
                "BaseBuildSpeed",
                "ResearchOrder",
                "ResearchDifficulty"
            )
        );
        switch (kind)
        {
            case "Starfighter":
                unit.Add(
                    new XElement(nameof(Starfighter.BackgroundImagePath)),
                    CreateMaximumVelocity(),
                    new XElement(nameof(Starfighter.Agility), 0),
                    new XElement("MaxSquadronSize", 1),
                    new XElement("CurrentSquadronSize", 1),
                    new XElement(
                        _components,
                        CreateSublightEngine(),
                        new XElement(
                            nameof(ShieldGenerator),
                            new XAttribute(nameof(ShipComponent.ComponentID), "shield-generator-1"),
                            Zeroes(nameof(ShieldGenerator.Capacity))
                        ),
                        new XElement(
                            nameof(Hyperdrive),
                            new XAttribute(nameof(ShipComponent.ComponentID), "hyperdrive-1"),
                            Zeroes(nameof(Hyperdrive.Rating))
                        ),
                        new XElement(_hardpoints)
                    ),
                    Zeroes(
                        nameof(Starfighter.DetectionRating),
                        nameof(Starfighter.Bombardment),
                        nameof(Starfighter.UprisingDefense)
                    )
                );
                break;
            case "CapitalShip":
                unit.Add(
                    new XElement(nameof(CapitalShip.BackgroundImagePath)),
                    CreateMaximumVelocity(),
                    new XElement(nameof(CapitalShip.Maneuverability), 0),
                    new XElement("MaxHullStrength", 1),
                    new XElement("CurrentHullStrength", 1),
                    Zeroes(
                        nameof(CapitalShip.DamageControl),
                        nameof(CapitalShip.RegimentCapacity),
                        nameof(CapitalShip.DetectionRating),
                        nameof(CapitalShip.WeaponRecharge),
                        nameof(CapitalShip.Bombardment),
                        nameof(CapitalShip.SectorSuppression),
                        nameof(CapitalShip.UprisingDefense)
                    ),
                    new XElement("CanDestroyPlanets", false),
                    new XElement("Roles"),
                    new XElement("ShipNamePoolID"),
                    new XElement(_components, CreateSublightEngine(), new XElement(_hardpoints))
                );
                break;
            case "Regiment":
                unit.Add(
                    Zeroes(
                        nameof(Regiment.AttackRating),
                        nameof(Regiment.DefenseRating),
                        nameof(Regiment.DetectionRating),
                        nameof(Regiment.BombardmentDefense),
                        nameof(Regiment.UprisingDefense)
                    )
                );
                break;
            case "SpecialForce":
                unit.Add(Ratings(), new XElement("AllowedMissionTypeIDs"));
                break;
            case "Building":
                unit.Add(
                    new XElement("BuildingType", BuildingType.None),
                    new XElement("ProductionType", ManufacturingType.None),
                    Zeroes(
                        nameof(Building.ProcessRate),
                        nameof(Building.Bombardment),
                        nameof(Building.ShieldStrength),
                        nameof(Building.WeaponPower),
                        nameof(Building.ProductionModifier)
                    ),
                    new XElement("DefenseWeaponEffect", DefenseWeaponEffect.HullDamage),
                    new XElement("IsDetectionBlocker", false),
                    new XElement("ProtectedUnitTypeIDs"),
                    new XElement("Upgrades")
                );
                break;
        }
        if (kind is "Starfighter" or "CapitalShip")
            unit.Add(
                new[]
                {
                    "BattleResultImagePath",
                    "BattleResultInTransitImagePath",
                    "BattleResultDamagedImagePath",
                }.Select(name => new XElement(name))
            );
        return unit;
    }

    /// <summary>
    /// Creates the zeroed ship velocity limits for a new design.
    /// </summary>
    /// <returns>The ship-local velocity settings.</returns>
    private static XElement CreateMaximumVelocity() =>
        new(
            nameof(CapitalShip.MaximumVelocity),
            new XAttribute("X", 0),
            new XAttribute("Y", 0),
            new XAttribute("Z", 0)
        );

    /// <summary>
    /// Creates the installed engine for a new ship.
    /// </summary>
    /// <returns>The identified sublight component.</returns>
    private static XElement CreateSublightEngine() =>
        new(
            nameof(SublightEngine),
            new XAttribute(nameof(ShipComponent.ComponentID), "sublight-engine-1")
        );

    /// <summary>
    /// Creates editable zero-valued scalar members.
    /// </summary>
    /// <param name="names">The serialized numeric member names.</param>
    /// <returns>The initialized numeric fields.</returns>
    private static IEnumerable<XElement> Zeroes(params string[] names)
    {
        return names.Select(name => new XElement(name, 0));
    }

    /// <summary>
    /// Creates the four mission skill controls without inheriting another unit's skills.
    /// </summary>
    /// <returns>The initialized rating dictionary.</returns>
    private static XElement Ratings()
    {
        return Serialize("Ratings", new SpecialForces().Ratings);
    }

    /// <summary>
    /// Uses the engine serializer for structured fields such as weapon arcs and ratings.
    /// </summary>
    /// <param name="name">The serialized member name.</param>
    /// <param name="value">The new, independent default value.</param>
    /// <returns>The authored member element.</returns>
    private static XElement Serialize(string name, object value)
    {
        using StringWriter writer = new StringWriter();
        new GameSerializer(
            value.GetType(),
            new GameSerializerSettings { RootName = name }
        ).Serialize(writer, value);
        return XElement.Parse(writer.ToString());
    }
}
