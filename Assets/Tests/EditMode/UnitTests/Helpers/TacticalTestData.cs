using System;
using System.Numerics;
using Rebellion.Content;
using Rebellion.Game;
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
        config.Combat.SpaceCombat.ClassicFactionIDs = new() { "FNALL1", "FNEMP1" };
        config.Combat.SpaceCombat.WithdrawalDistancePercent = 100;
        config.Smuggling.LossPercentByMinimumSupport.TryAdd(0, 0);
        GameConfig.SpaceCombatSupportConfig support = new();
        GameConfig.SpaceCombatSupportSideConfig side = new()
        {
            LeadingFlat = 100,
            LeadingGapScale = 0,
            TrailingFlat = 100,
            TrailingGapScale = 0,
            MagnitudeCap = 20,
            SupportThreshold = 101,
        };
        foreach (
            GameConfig.SpaceCombatSupportContext context in Enum.GetValues(
                typeof(GameConfig.SpaceCombatSupportContext)
            )
        )
            support.Profiles.Add(
                context,
                new GameConfig.SpaceCombatSupportProfile
                {
                    Divisor = 10,
                    FirstSide = side.CreateCopy(),
                    SecondSide = side.CreateCopy(),
                }
            );
        config.SupportShift.BattleSupport = support;
        return config;
    }

    /// <summary>
    /// Creates a catalog with small operational fleets for two sides.
    /// </summary>
    /// <param name="config">The rules used by the fixture's campaign.</param>
    /// <returns>The test catalog.</returns>
    internal static GameDataCatalog CreateCatalog(GameConfig config)
    {
        config.Combat.SpaceCombat.ClassicFactionIDs = new() { "FNALL1", "FNEMP1" };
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
        return ship;
    }

    /// <summary>
    /// Creates an operational squadron that can attach to or deploy from a carrier.
    /// </summary>
    /// <param name="typeID">The test template identifier.</param>
    /// <returns>The defined fighter squadron.</returns>
    internal static Starfighter CreateFighter(string typeID = "SFAL02") =>
        new()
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

    /// <summary>
    /// Defines the audio cues exercised by tactical campaign tests.
    /// </summary>
    /// <returns>The cue bank for the fixture's Empire player.</returns>
    internal static FactionThemes CreateAudio() =>
        CreateAudioTheme(
            new SpaceCombatTheme
            {
                Cues = new()
                {
                    new()
                    {
                        MessageID = 260,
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
}
