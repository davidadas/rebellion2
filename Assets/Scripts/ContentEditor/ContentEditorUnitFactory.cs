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
                        "Components",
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
                        new XElement("Hardpoints")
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
                    new XElement("Components", CreateSublightEngine(), new XElement("Hardpoints"))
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

    /// <summary>
    /// Creates an editable weapon mount with one active bank.
    /// </summary>
    /// <param name="componentID">The new ship-local component identity.</param>
    /// <param name="facing">The mount's ship-relative bearing in degrees.</param>
    /// <param name="position">The mount's position in authored ship coordinates.</param>
    /// <returns>The serialized hardpoint with its initial laser bank.</returns>
    internal static XElement CreateHardpoint(
        string componentID,
        float facing,
        System.Numerics.Vector3? position = null
    ) =>
        Serialize(
            nameof(Hardpoint),
            new Hardpoint
            {
                ComponentID = componentID,
                Position = position ?? System.Numerics.Vector3.Zero,
                FacingDegrees = facing,
                Banks = new()
                {
                    new WeaponData
                    {
                        BankID = "main",
                        WeaponType = HardpointWeaponType.LaserCannon,
                        Range = 1,
                        Projectile = new ProjectileData { Damage = 1 },
                    },
                },
            }
        );
}
