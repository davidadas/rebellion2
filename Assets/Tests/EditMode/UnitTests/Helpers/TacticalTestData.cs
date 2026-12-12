using System.Linq;
using System.Numerics;
using Rebellion.Content;
using Rebellion.Game;
using Rebellion.Game.Combat;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;

/// <summary>
/// Defines the independent ships and rules used by campaign-to-tactical tests.
/// </summary>
internal static class TacticalTestData
{
    internal const string StationTypeID = "test-battle-station";
    internal const int BattleLossLoyaltyDivisor = 10;

    /// <summary>
    /// Adds valid campaign rules required to start and settle a tactical encounter.
    /// </summary>
    /// <param name="config">The test-owned campaign configuration.</param>
    /// <returns>The supplied configuration with explicit test rules.</returns>
    internal static GameConfig ConfigureCampaignRules(GameConfig config)
    {
        config.Combat.SpaceCombat.WithdrawalDistancePercent = 100;
        config.Smuggling.LossPercentByMinimumSupport.TryAdd(0, 0);
        config.SupportShift.BattleSupport = new()
        {
            Divisor = 10,
            LeadingFlat = 100,
            HumanLeadingGapScale = 0,
            AILeadingGapScaleByDifficulty =
            {
                [GameDifficulty.Easy] = 0,
                [GameDifficulty.Medium] = 0,
                [GameDifficulty.Hard] = 0,
            },
            TrailingFlat = 100,
            TrailingGapScale = 0,
            MagnitudeCap = 20,
            SupportThreshold = 101,
        };
        return config;
    }

    /// <summary>
    /// Creates a catalog with small operational fleets for two sides.
    /// </summary>
    /// <param name="config">The rules used by the fixture's campaign.</param>
    /// <returns>The test catalog.</returns>
    internal static GameDataCatalog CreateCatalog(GameConfig config)
    {
        config.Combat.SpaceCombat.WithdrawalDistancePercent = 100;
        return TestGameData.Create(
            config,
            capitalShips: new[]
            {
                CreateCapitalTemplate("ALCS008"),
                CreateCapitalTemplate("CSEM006"),
                CreateCapitalTemplate(StationTypeID),
            },
            starfighters: new[] { CreateFighter("SFAL02"), CreateFighter("SFEM01") },
            regiments: new[]
            {
                new Regiment { TypeID = "REAL001" },
                new Regiment { TypeID = "REEM001" },
            },
            factionThemes: CreateAudio()
        );
    }

    /// <summary>
    /// Creates a factory that binds test unit templates to their tactical rules.
    /// </summary>
    /// <param name="config">The rules used by the fixture's campaign.</param>
    /// <returns>The test unit factory.</returns>
    internal static UnitFactory CreateUnitFactory(GameConfig config)
    {
        GameDataCatalog data = CreateCatalog(config);
        return new UnitFactory(
            data.Buildings,
            data.CapitalShips,
            data.Starfighters,
            data.Regiments,
            data.SpecialForces
        );
    }

    /// <summary>
    /// Creates one carrier or station with explicit durability, movement and weapon budgets.
    /// </summary>
    /// <param name="typeID">The test template identifier.</param>
    /// <returns>The defined capital ship.</returns>
    internal static CapitalShip CreateCapital(string typeID)
    {
        CapitalShip ship = new()
        {
            TypeID = typeID,
            MaxHullStrength = 200,
            CurrentHullStrength = 200,
            Hyperdrive = 1,
            SublightSpeed = 8,
            WeaponRecharge = 8,
            StarfighterCapacity = 2,
            RegimentCapacity = 2,
            ManufacturingStatus = ManufacturingStatus.Complete,
            CanDestroyPlanets = typeID == StationTypeID,
        };
        ship.SetPrimaryWeapon(HardpointWeaponType.Turbolaser, new[] { 20, 20, 20, 20, 100 });
        return ship;
    }

    /// <summary>
    /// Creates a complete ship template for tests that instantiate units from content.
    /// </summary>
    /// <param name="typeID">The test template identifier.</param>
    /// <returns>The template with its authored equipment and model settings.</returns>
    private static CapitalShip CreateCapitalTemplate(string typeID)
    {
        CapitalShip ship = CreateCapital(typeID);
        ship.Bounds = new ComponentBounds { Size = Vector3.Zero };
        ship.MovementCollision = new();
        ship.Model = new ShipModel { Scale = 0 };
        if (typeID != StationTypeID)
            ship.Hyperdrives = new Hyperdrive[]
            {
                new() { Rating = 1 },
                new() { Rating = 2 },
            };
        ship.Components.AssignMissingComponentIDs();
        return ship;
    }

    /// <summary>
    /// Creates an operational squadron that can attach to or deploy from a carrier.
    /// </summary>
    /// <param name="typeID">The test template identifier.</param>
    /// <returns>The defined fighter squadron.</returns>
    internal static Starfighter CreateFighter(string typeID = "SFAL02")
    {
        Starfighter fighter = new()
        {
            TypeID = typeID,
            FormationOrder = typeID == "SFEM02" ? 2 : 0,
            BackupHyperdrive = 0,
            MaxSquadronSize = 6,
            CurrentSquadronSize = 6,
            Hyperdrive = typeID == "SFAL02" ? 1 : 0,
            SublightSpeed = 12,
            Agility = 8,
            LaserCannon = 10,
            LaserRange = 100,
            ManufacturingStatus = ManufacturingStatus.Complete,
        };
        fighter.Components.AssignMissingComponentIDs();
        return fighter;
    }

    /// <summary>
    /// Defines the audio cues exercised by tactical campaign tests.
    /// </summary>
    /// <returns>The cue bank for the fixture's Empire player.</returns>
    internal static FactionThemes CreateAudio() =>
        CreateAudioTheme(
            new SpaceCombatTheme
            {
                VoiceSet = new()
                {
                    new()
                    {
                        Name = "CrewAbandoningShip",
                        Variants = new() { "test-personnel-loss" },
                    },
                },
            },
            "FNEMP1"
        );

    /// <summary>
    /// Supplies the cue data through the same faction theme used by an encounter.
    /// </summary>
    /// <param name="theme">The combat artwork and cues for the fixture.</param>
    /// <param name="factionID">The faction that owns the fixture's cue data.</param>
    /// <returns>The authored faction theme collection.</returns>
    internal static FactionThemes CreateAudioTheme(
        SpaceCombatTheme theme,
        string factionID = "DEFAULT"
    ) =>
        new()
        {
            new() { FactionInstanceID = factionID, SpaceCombat = theme },
        };

    /// <summary>
    /// Sets the condition of matching parts in a tactical test ship.
    /// </summary>
    /// <param name="ship">The fixture ship.</param>
    /// <param name="system">The system to assess.</param>
    /// <param name="steps">The number of damage steps to apply.</param>
    internal static void DamageComponents(CapitalShip ship, TacticalShipSystem system, int steps)
    {
        var parts = ship.Components;
        switch (system)
        {
            case TacticalShipSystem.Engines when !parts.Items.OfType<SublightEngine>().Any():
                parts.Items.Add(new SublightEngine());
                break;
            case TacticalShipSystem.Weapons when parts.Hardpoints.Count == 0:
                parts.Hardpoints.Add(new Hardpoint());
                break;
            case TacticalShipSystem.Shields when !parts.Items.OfType<ShieldGenerator>().Any():
                parts.Items.Add(new ShieldGenerator());
                break;
            case TacticalShipSystem.TractorBeam when !parts.Items.OfType<TractorBeam>().Any():
                parts.Items.Add(new TractorBeam());
                break;
        }
        foreach (ShipComponent part in parts.EnumerateComponents())
        {
            bool matches = system switch
            {
                TacticalShipSystem.Engines => part is SublightEngine,
                TacticalShipSystem.Weapons => part is Hardpoint,
                TacticalShipSystem.Shields => part is ShieldGenerator,
                TacticalShipSystem.TractorBeam => part is TractorBeam,
                _ => false,
            };
            if (matches)
                part.CurrentHealth = steps == 0 ? null : part.Health * (1 - steps / 4d);
        }
    }

    /// <summary>
    /// Reads the aggregate damage level for a fixture system.
    /// </summary>
    /// <param name="ship">The fixture ship.</param>
    /// <param name="system">The system to assess.</param>
    /// <returns>The system damage in combat steps.</returns>
    internal static int ComponentDamage(CapitalShip ship, TacticalShipSystem system) =>
        new SpaceCombatComponentDamage(ship.Components, detached: false).GetLevel(system);

    /// <summary>
    /// Totals component damage and disabled drives for the fixture.
    /// </summary>
    /// <param name="ship">The fixture ship.</param>
    /// <returns>The sum of the fixture's combat damage steps.</returns>
    internal static int TotalComponentDamage(CapitalShip ship) =>
        ComponentDamage(ship, TacticalShipSystem.Engines)
        + ComponentDamage(ship, TacticalShipSystem.Weapons)
        + ComponentDamage(ship, TacticalShipSystem.Shields)
        + ComponentDamage(ship, TacticalShipSystem.TractorBeam)
        + ship.Components.GetDriveSlots().Count(drive => !drive.IsOperational);

    /// <summary>
    /// Records the status of each installed drive.
    /// </summary>
    /// <param name="unit">The tactical participant.</param>
    /// <returns>Zero for an operational drive and one for a disabled drive.</returns>
    internal static int[] DisabledDrives(CombatUnit unit)
    {
        ShipComponentCollection components = unit.Unit switch
        {
            CapitalShip ship => ship.Components,
            Starfighter fighter => fighter.Components,
            _ => null,
        };
        return components.GetDriveSlots().Select(drive => drive.IsOperational ? 0 : 1).ToArray();
    }
}
