using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Rebellion.Game;
using Rebellion.Game.Encyclopedia;
using Rebellion.Game.Factions;
using Rebellion.Game.Galaxy;
using Rebellion.Game.GameEvents;
using Rebellion.Game.Messages;
using Rebellion.Game.Missions;
using Rebellion.Game.Research;
using Rebellion.Game.Results;
using Rebellion.Game.ShipComponents;
using Rebellion.Game.Units;
using Rebellion.Gameplay;
using Rebellion.Gameplay.GameEvents;
using Rebellion.Gameplay.Scripting;
using Rebellion.Generation;
using Rebellion.SceneGraph;
using Rebellion.Util.Random;
using Rebellion.Util.Serialization;
using UnityEngine;

/// <summary>
/// Provides scene construction helpers for tests that exercise consumers rather than placement rules.
/// </summary>
public static class SceneTestExtensions
{
    /// <summary>
    /// Adds a child directly to a detached test or projection node without invoking placement validation.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="child">The child.</param>
    public static void AddTestChild(this ISceneNode parent, ISceneNode child)
    {
        switch (parent)
        {
            case Planet planet:
                planet.SetChildren(
                    AppendWhen<Fleet>(planet.GetChildren<Fleet>(includeDisabled: true), child),
                    AppendWhen<Officer>(planet.GetChildren<Officer>(includeDisabled: true), child),
                    AppendWhen<Regiment>(
                        planet.GetChildren<Regiment>(includeDisabled: true),
                        child
                    ),
                    AppendWhen<SpecialForces>(
                        planet.GetChildren<SpecialForces>(includeDisabled: true),
                        child
                    ),
                    AppendWhen<Starfighter>(
                        planet.GetChildren<Starfighter>(includeDisabled: true),
                        child
                    ),
                    AppendWhen<Mission>(planet.GetChildren<Mission>(includeDisabled: true), child),
                    AppendWhen<Building>(planet.GetChildren<Building>(includeDisabled: true), child)
                );
                return;
            case CapitalShip ship:
                ship.SetChildren(
                    AppendWhen<Officer>(ship.GetChildren<Officer>(includeDisabled: true), child),
                    AppendWhen<Regiment>(ship.GetChildren<Regiment>(includeDisabled: true), child),
                    AppendWhen<SpecialForces>(
                        ship.GetChildren<SpecialForces>(includeDisabled: true),
                        child
                    ),
                    AppendWhen<Starfighter>(
                        ship.GetChildren<Starfighter>(includeDisabled: true),
                        child
                    )
                );
                return;
            case Fleet fleet when child is CapitalShip capitalShip:
                fleet.SetCapitalShips(
                    fleet.GetChildren<CapitalShip>(includeDisabled: true).Append(capitalShip)
                );
                return;
            default:
                parent.AddChild(child);
                return;
        }
    }

    /// <summary>
    /// Appends a child when it matches the requested collection type.
    /// </summary>
    /// <param name="existing">The existing.</param>
    /// <param name="child">The child.</param>
    /// <typeparam name="T">The t type.</typeparam>
    /// <returns>The result of append when.</returns>
    private static IEnumerable<T> AppendWhen<T>(IEnumerable<T> existing, ISceneNode child)
        where T : class, ISceneNode
    {
        return child is T typedChild ? existing.Append(typedChild) : existing;
    }
}

/// <summary>
/// Always returns the minimum value; use when tests need every action to succeed.
/// Replaces AlwaysSucceedRNG in MissionCommandsTests and DiplomacyMissionTests.
/// </summary>
public class StubRNG : IRandomNumberProvider
{
    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => 0.01;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) => min;
}

/// <summary>
/// Always returns the same double value.
/// Replaces MockRNG(double value) in JediSystemTests.
/// </summary>
public class FixedRNG : IRandomNumberProvider
{
    private readonly double _value;

    /// <summary>
    /// Initializes a new instance of the FixedRNG class.
    /// </summary>
    /// <param name="value">The value.</param>
    public FixedRNG(double value = 0.5)
    {
        _value = value;
    }

    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => _value;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) => min;
}

/// <summary>
/// Fails when code unexpectedly requests a random value.
/// </summary>
public sealed class ThrowingRNG : IRandomNumberProvider
{
    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => throw new InvalidOperationException("Unexpected random roll.");

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) =>
        throw new InvalidOperationException("Unexpected random roll.");
}

/// <summary>
/// Returns the highest value permitted by each random-number request.
/// </summary>
public sealed class MaximumRNG : IRandomNumberProvider
{
    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => 0.99;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) => max > min ? max - 1 : min;
}

/// <summary>
/// Returns a fixed sequence of doubles, then falls back to 0.5.
/// Replaces MockRNG in SpaceCombatCommandsTests and UprisingLifecycleTests.
/// </summary>
public class QueueRNG : IRandomNumberProvider
{
    private Queue<double> _values;

    /// <summary>
    /// Initializes a new instance of the QueueRNG class.
    /// </summary>
    /// <param name="values">The values.</param>
    public QueueRNG(params double[] values)
    {
        _values = new Queue<double>(values);
    }

    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => _values.Count > 0 ? _values.Dequeue() : 0.5;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) => (int)(NextDouble() * (max - min)) + min;
}

/// <summary>
/// Minimal no-op Mission for use in tests.
/// Default constructor is for tests that only need to parent an officer to a mission.
/// Parameterized constructor is for tests that attach the mission to the scene graph.
/// Replaces TestMission (OfficerTests, FogOfWarQueriesTests) and InstantMission (MissionCommandsTests).
/// </summary>
public class StubMission : Mission
{
    /// <summary>
    /// Creates an empty stub mission copy.
    /// </summary>
    /// <returns>An empty stub mission.</returns>
    protected override BaseSceneNode CreateNodeCopy() => new StubMission();

    /// <summary>
    /// Creates empty participant lists.
    /// Use when the mission only needs to exist as a parent node, not in the scene graph.
    /// </summary>
    public StubMission() { }

    /// <summary>
    /// Initializes a mission attached to a planet in the scene graph.
    /// Runs for exactly 1 tick and always succeeds.
    /// </summary>
    /// <param name="ownerInstanceId">The owner instance id.</param>
    /// <param name="locationInstanceId">The location instance id.</param>
    public StubMission(string ownerInstanceId, string locationInstanceId)
        : base(
            "Stub",
            ownerInstanceId,
            locationInstanceId,
            new List<IMissionParticipant>(),
            new List<IMissionParticipant>(),
            SkillRating.Diplomacy
        ) { }

    /// <summary>
    /// Executes on success.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="provider">The provider.</param>
    /// <param name="successfulParticipant">The successful participant.</param>
    /// <returns>The result of on success.</returns>
    protected override List<GameResult> OnSuccess(
        GameRoot game,
        IRandomNumberProvider provider,
        IMissionParticipant successfulParticipant
    ) => new List<GameResult>();

    /// <summary>
    /// Checks whether the repeat after completion condition is met.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>True when the repeat after completion condition is met; otherwise false.</returns>
    public override bool ShouldRepeatAfterCompletion(GameRoot game) => false;
}

/// <summary>
/// Cycles through int values 0, 1, 2, ... wrapping at the range.
/// Useful for tests that need variety (e.g., different ship types per shipyard).
/// </summary>
public class CyclingRNG : IRandomNumberProvider
{
    private int _counter;

    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => 0.5;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max)
    {
        int range = max - min;
        if (range <= 0)
            return min;
        int value = min + (_counter % range);
        _counter++;
        return value;
    }
}

/// <summary>
/// Returns queued int values for NextInt, queued double values for NextDouble.
/// Falls back to 0 when queues are exhausted.
/// </summary>
public class SequenceRNG : IRandomNumberProvider
{
    private readonly Queue<int> _ints;
    private readonly Queue<double> _doubles;

    /// <summary>
    /// Initializes a new instance of the SequenceRNG class.
    /// </summary>
    /// <param name="intValues">The int values.</param>
    /// <param name="doubleValues">The double values.</param>
    public SequenceRNG(int[] intValues = null, double[] doubleValues = null)
    {
        _ints = new Queue<int>(intValues ?? new int[0]);
        _doubles = new Queue<double>(doubleValues ?? new double[0]);
    }

    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => _doubles.Count > 0 ? _doubles.Dequeue() : 0.0;

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) =>
        _ints.Count > 0 ? Math.Max(min, Math.Min(max - 1, _ints.Dequeue())) : min;
}

/// <summary>
/// Returns a repeating sequence of normalized values and derives integer rolls from that sequence.
/// </summary>
public class FixedRandomProvider : IRandomNumberProvider
{
    private readonly double[] _values;
    private int _index;

    /// <summary>
    /// Initializes a new instance of the FixedRandomProvider class.
    /// </summary>
    /// <param name="values">The values.</param>
    public FixedRandomProvider(double[] values)
    {
        _values = values;
    }

    /// <summary>
    /// Executes next double.
    /// </summary>
    /// <returns>The result of next double.</returns>
    public double NextDouble() => _values[_index++ % _values.Length];

    /// <summary>
    /// Executes next int.
    /// </summary>
    /// <param name="min">The min.</param>
    /// <param name="max">The max.</param>
    /// <returns>The result of next int.</returns>
    public int NextInt(int min, int max) => (int)(NextDouble() * (max - min)) + min;
}

public static class TestConfig
{
    private static readonly Lazy<GameConfig> _fixture = new(() =>
    {
        string file = Path.Combine(
            Application.dataPath,
            "Tests/EditMode/UnitTests/ContentEditor/Fixtures/EditorPack/Shared/Data/game-config.xml"
        );
        GameConfig config = SerializationHelper.Deserialize<GameConfig>(File.ReadAllText(file));
        config.DifficultyModifiers.Clear();
        config.AI.Garrison = new GameConfig.GarrisonConfig
        {
            SupportThreshold = 60,
            GarrisonDivisor = 10,
            UprisingMultiplier = 2,
        };
        return config;
    });

    /// <summary>
    /// Creates an isolated copy of the checked-in test rules.
    /// </summary>
    /// <returns>A configuration the caller can customize.</returns>
    public static GameConfig Create()
    {
        return _fixture.Value.CreateCopy();
    }
}

/// <summary>
/// Creates game roots through the same configuration injection used by runtime composition.
/// </summary>
public static class TestGame
{
    /// <summary>
    /// Creates a configured game root.
    /// </summary>
    /// <param name="config">The runtime configuration.</param>
    /// <returns>The configured game root.</returns>
    public static GameRoot Create(GameConfig config)
    {
        GameRoot game = new GameRoot();
        game.SetConfig(config);
        return game;
    }

    /// <summary>
    /// Creates a configured game root with the supplied summary.
    /// </summary>
    /// <param name="summary">The game summary.</param>
    /// <param name="config">The runtime configuration.</param>
    /// <returns>The configured game root.</returns>
    public static GameRoot Create(GameSummary summary, GameConfig config)
    {
        GameRoot game = Create(config);
        game.Summary = summary;
        return game;
    }
}

/// <summary>
/// Builds single-layer drag previews for tests that do not exercise preview composition.
/// </summary>
public static class DragPreviewTestFactory
{
    /// <summary>
    /// Creates a single-layer preview from dimensions and a pointer offset.
    /// </summary>
    /// <param name="texture">The preview texture.</param>
    /// <param name="width">The preview width.</param>
    /// <param name="height">The preview height.</param>
    /// <param name="offsetX">The horizontal pointer offset.</param>
    /// <param name="offsetY">The vertical pointer offset.</param>
    /// <returns>The drag preview.</returns>
    public static DragPreview Create(
        Texture texture,
        int width,
        int height,
        int offsetX,
        int offsetY
    ) => Create(texture, new RectInt(-offsetX, -offsetY, width, height));

    /// <summary>
    /// Creates a single-layer preview at fixed source-space bounds.
    /// </summary>
    /// <param name="texture">The preview texture.</param>
    /// <param name="bounds">The preview bounds.</param>
    /// <returns>The drag preview.</returns>
    public static DragPreview Create(Texture texture, RectInt bounds) =>
        new DragPreview(new[] { new DragPreviewImage(texture, bounds) }, 0, 0);
}

/// <summary>
/// Creates synthetic game-data catalogs for engine tests.
/// </summary>
public static class TestGameData
{
    /// <summary>
    /// Sets a ship fixture's arc strengths and weapon range.
    /// </summary>
    /// <param name="ship">The ship to outfit.</param>
    /// <param name="weapon">The weapon category.</param>
    /// <param name="ratings">Forward, aft, port, and starboard strengths followed by range.</param>
    internal static void SetPrimaryWeapon(
        this CapitalShip ship,
        HardpointWeaponType weapon,
        params int[] ratings
    )
    {
        int rangeIndex = CapitalShip.WeaponArcs.Count;
        for (int index = 0; index < rangeIndex; index++)
        {
            WeaponBank mount = GetOrAddWeapon(ship, weapon, CapitalShip.WeaponArcs[index]);
            mount.Projectile.Damage = index < ratings.Length ? ratings[index] : 0;
            mount.Range = rangeIndex < ratings.Length ? ratings[rangeIndex] : 0;
        }
    }

    /// <summary>
    /// Sets one weapon strength in a ship fixture.
    /// </summary>
    /// <param name="ship">The ship to outfit.</param>
    /// <param name="weapon">The weapon category.</param>
    /// <param name="arc">The affected direction.</param>
    /// <param name="strength">The strength to install.</param>
    internal static void SetPrimaryWeaponStrength(
        this CapitalShip ship,
        HardpointWeaponType weapon,
        TacticalWeaponArc arc,
        int strength
    ) => GetOrAddWeapon(ship, weapon, arc).Projectile.Damage = strength;

    /// <summary>
    /// Sets one weapon range across all arcs in a ship fixture.
    /// </summary>
    /// <param name="ship">The ship to outfit.</param>
    /// <param name="weapon">The weapon category.</param>
    /// <param name="range">The range to install.</param>
    internal static void SetPrimaryWeaponRange(
        this CapitalShip ship,
        HardpointWeaponType weapon,
        int range
    )
    {
        foreach (TacticalWeaponArc arc in CapitalShip.WeaponArcs)
            GetOrAddWeapon(ship, weapon, arc).Range = range;
    }

    /// <summary>
    /// Sets the damage of all mounted weapons to zero.
    /// </summary>
    /// <param name="ship">The ship to disarm.</param>
    internal static void ClearPrimaryWeaponDamage(this CapitalShip ship)
    {
        foreach (var (_, bank) in ship.Components.EnumerateWeaponBanks(operationalOnly: false))
            if (bank.Projectile is { } projectile)
                projectile.Damage = 0;
    }

    /// <summary>
    /// Finds or creates a fixture's weapon mount in one arc.
    /// </summary>
    /// <param name="ship">The ship to outfit.</param>
    /// <param name="weapon">The weapon category.</param>
    /// <param name="arc">The affected direction.</param>
    /// <returns>The fixture mount's weapon data.</returns>
    private static WeaponBank GetOrAddWeapon(
        CapitalShip ship,
        HardpointWeaponType weapon,
        TacticalWeaponArc arc
    )
    {
        WeaponBank weaponData = ship
            .Components.EnumerateWeaponBanks(arc, operationalOnly: false)
            .FirstOrDefault(item => item.Bank.WeaponType == weapon)
            .Bank;
        if (weaponData == null)
        {
            weaponData = new WeaponBank { BankID = "bank", WeaponType = weapon };
            var mount = new Hardpoint
            {
                FacingDegrees = (int)arc * 90,
                Banks = new() { weaponData },
            };
            ship.Components.Hardpoints.Add(mount);
        }

        return weaponData;
    }

    /// <summary>
    /// Creates a synthetic catalog around the supplied configuration and message definitions.
    /// </summary>
    /// <param name="config">The config.</param>
    /// <param name="messageDefinitions">The message definitions.</param>
    /// <param name="officerTraits">The officer trait definitions.</param>
    /// <param name="officers">The content-authored officer templates.</param>
    /// <param name="gameEvents">The fixture's authored event definitions.</param>
    /// <param name="capitalShips">The fixture's ship templates.</param>
    /// <param name="starfighters">The fixture's fighter templates.</param>
    /// <param name="regiments">The fixture's troop templates.</param>
    /// <param name="factionThemes">The fixture's presentation, including combat sounds and artwork.</param>
    /// <returns>The created value.</returns>
    public static GameDataCatalog Create(
        GameConfig config = null,
        MessageDefinition[] messageDefinitions = null,
        OfficerTraitDefinition[] officerTraits = null,
        Officer[] officers = null,
        GameEvent[] gameEvents = null,
        CapitalShip[] capitalShips = null,
        Starfighter[] starfighters = null,
        Regiment[] regiments = null,
        FactionThemes factionThemes = null
    )
    {
        return new GameDataCatalog(
            config ?? new GameConfig(),
            new GameGenerationConfig(),
            Array.Empty<Faction>(),
            Array.Empty<PlanetSector>(),
            Array.Empty<Building>(),
            capitalShips ?? Array.Empty<CapitalShip>(),
            starfighters ?? Array.Empty<Starfighter>(),
            regiments ?? Array.Empty<Regiment>(),
            Array.Empty<SpecialForces>(),
            officers ?? Array.Empty<Officer>(),
            gameEvents ?? Array.Empty<GameEvent>(),
            messageDefinitions ?? Array.Empty<MessageDefinition>(),
            new EncyclopediaEntries(),
            factionThemes ?? new FactionThemes(),
            officerTraits
        );
    }

    /// <summary>
    /// Creates a session with the game's event definitions and fixture messages.
    /// </summary>
    /// <param name="game">The game state used by the session.</param>
    /// <param name="messageDefinitions">The message definitions required by the test.</param>
    /// <returns>The initialized game session.</returns>
    public static GameSession CreateSession(
        GameRoot game,
        params MessageDefinition[] messageDefinitions
    )
    {
        return new GameSession(
            game,
            Create(
                game.Config ?? TestConfig.Create(),
                messageDefinitions,
                gameEvents: game.GetEventPool().ToArray()
            )
        );
    }

    /// <summary>
    /// Uses a pack's unit and presentation templates with explicitly authored fixture events.
    /// </summary>
    /// <param name="source">The pack catalog supplying the other definitions.</param>
    /// <param name="gameEvents">The event definitions belonging to the test scenario.</param>
    /// <returns>A catalog for the test scenario.</returns>
    public static GameDataCatalog WithGameEvents(
        GameDataCatalog source,
        IReadOnlyCollection<GameEvent> gameEvents
    )
    {
        return new GameDataCatalog(
            source.GameConfig,
            source.GenerationConfig,
            source.Factions,
            source.PlanetSectors,
            source.Buildings,
            source.CapitalShips,
            source.Starfighters,
            source.Regiments,
            source.SpecialForces,
            source.Officers,
            gameEvents.ToArray(),
            source.MessageDefinitions,
            source.EncyclopediaEntries,
            source.FactionThemes,
            source.OfficerTraits,
            source.CombatAudioThemes
        );
    }
}

public static class MapPositionTestHelper
{
    /// <summary>
    /// Executes with map position.
    /// </summary>
    /// <param name="planet">The planet.</param>
    /// <param name="x">The x.</param>
    /// <param name="y">The y.</param>
    /// <returns>The result of with map position.</returns>
    public static Planet WithMapPosition(this Planet planet, int x, int y)
    {
        planet.PositionX = x;
        planet.PositionY = y;
        return planet;
    }

    /// <summary>
    /// Executes with map position.
    /// </summary>
    /// <param name="planetSector">The planet sector.</param>
    /// <param name="x">The x.</param>
    /// <param name="y">The y.</param>
    /// <returns>The result of with map position.</returns>
    public static PlanetSector WithMapPosition(this PlanetSector planetSector, int x, int y)
    {
        planetSector.PositionX = x;
        planetSector.PositionY = y;
        return planetSector;
    }
}

public static class MissionSceneBuilder
{
    /// <summary>
    /// Builds the requested operation.
    /// </summary>
    /// <param name="config">The config.</param>
    /// <returns>The constructed value.</returns>
    public static (
        GameRoot game,
        Planet empirePlanet,
        Planet enemyPlanet,
        Officer officer,
        FogOfWarCommands fog
    ) Build(GameConfig config = null)
    {
        GameRoot game = TestGame.Create(config ?? TestConfig.Create());

        Faction empire = new Faction { InstanceID = "empire" };
        Faction rebels = new Faction { InstanceID = "rebels" };
        game.GetFactions().Add(empire);
        game.GetFactions().Add(rebels);

        PlanetSector planetSector = new PlanetSector
        {
            InstanceID = "sector1",
            PositionX = 0,
            PositionY = 0,
        };
        game.AttachNode(planetSector, game.Galaxy);

        Planet empirePlanet = new Planet
        {
            InstanceID = "emp_planet",
            OwnerInstanceID = "empire",
            IsColonized = true,
            PositionX = 0,
            PositionY = 0,
            PopularSupport = new Dictionary<string, int> { { "empire", 80 } },
        };
        game.AttachNode(empirePlanet, planetSector);

        Planet enemyPlanet = new Planet
        {
            InstanceID = "enemy_planet",
            OwnerInstanceID = "rebels",
            IsColonized = true,
            PositionX = 100,
            PositionY = 0,
            EnergyCapacity = 5,
            PopularSupport = new Dictionary<string, int> { { "rebels", 60 } },
        };
        game.AttachNode(enemyPlanet, planetSector);

        Officer officer = EntityFactory.CreateOfficer("o1", "empire");
        game.AttachNode(officer, empirePlanet);
        officer.MissionReturnParentInstanceID = empirePlanet.InstanceID;
        officer.MissionReturnLocationInstanceID = empirePlanet.InstanceID;

        FogOfWarCommands fog = new FogOfWarCommands(game);
        return (game, empirePlanet, enemyPlanet, officer, fog);
    }

    /// <summary>
    /// Executes run to success.
    /// </summary>
    /// <param name="mission">The mission.</param>
    /// <param name="game">The game.</param>
    public static void RunToSuccess(Mission mission, GameRoot game)
    {
        while (!mission.IsComplete())
            mission.IncrementProgress();
        mission.ResolveObjective(game, new FixedRNG(0.0));
    }
}

/// <summary>
/// Builds complete system dependency graphs used by focused system tests.
/// </summary>
public static class TestSystems
{
    private static readonly ConditionalWeakTable<
        MissionCommands,
        MissionTickProcessor
    > _missionTicks = new();
    private static readonly ConditionalWeakTable<
        MissionCommands,
        MissionParticipants
    > _missionParticipants = new ConditionalWeakTable<MissionCommands, MissionParticipants>();
    private static readonly ConditionalWeakTable<
        MissionCommands,
        PersonnelCommands
    > _personnelCommands = new ConditionalWeakTable<MissionCommands, PersonnelCommands>();

    /// <summary>
    /// Creates the uprising lifecycle with the same movement service used by its captive commands.
    /// </summary>
    /// <param name="game">The game state shared by the services.</param>
    /// <param name="provider">The test random number provider.</param>
    /// <param name="control">The planetary control commands.</param>
    /// <param name="movement">The existing movement service, when the test uses one.</param>
    /// <returns>The connected uprising resolver.</returns>
    internal static UprisingLifecycle CreateUprisingLifecycle(
        GameRoot game,
        IRandomNumberProvider provider,
        PlanetaryControlCommands control,
        MovementCommands movement = null
    )
    {
        movement ??= new MovementCommands(
            game,
            new FogOfWarCommands(game),
            new FogOfWarQueries(game),
            new MovementQueries(game)
        );
        GarrisonRules rules = new(game);
        UprisingResolver resolver = new(game, provider);
        return new UprisingLifecycle(
            game,
            provider,
            control,
            rules,
            new GarrisonWarnings(game, rules),
            new UprisingTimers(game, provider, rules),
            resolver,
            new UprisingIncidents(
                game,
                provider,
                resolver,
                new JediCommands(game, provider),
                new CaptiveCommands(game, provider, movement),
                control
            )
        );
    }

    /// <summary>
    /// Creates a mission system with the uprising resolution path available.
    /// </summary>
    /// <param name="game">The game state used by every system in the graph.</param>
    /// <param name="provider">The random number provider used by missions and uprisings.</param>
    /// <param name="movement">The movement system used by mission and control behavior.</param>
    /// <param name="data">The test catalog for scripted units and messages.</param>
    /// <returns>A mission system with all required dependencies.</returns>
    internal static MissionCommands CreateMissionCommands(
        GameRoot game,
        IRandomNumberProvider provider,
        MovementCommands movement,
        GameDataCatalog data = null
    )
    {
        PlanetaryControlCommands control = new PlanetaryControlCommands(
            game,
            new PlanetaryControlQueries(game),
            new FogOfWarQueries(game)
        );
        UprisingLifecycle uprising = CreateUprisingLifecycle(game, provider, control, movement);
        return CreateMissionCommands(game, provider, movement, uprising, data);
    }

    /// <summary>
    /// Creates mission commands around a supplied uprising resolver.
    /// </summary>
    /// <param name="game">The game state used by every system in the graph.</param>
    /// <param name="provider">The random number provider used by mission resolution.</param>
    /// <param name="movement">The movement system used by mission behavior.</param>
    /// <param name="uprising">The uprising resolver shared with mission resolution.</param>
    /// <param name="data">The test catalog for scripted units and messages.</param>
    /// <returns>A mission system paired with its participant service.</returns>
    internal static MissionCommands CreateMissionCommands(
        GameRoot game,
        IRandomNumberProvider provider,
        MovementCommands movement,
        UprisingLifecycle uprising,
        GameDataCatalog data = null
    )
    {
        data ??= TestGameData.Create(game.Config);
        MissionQueries queries = new MissionQueries(game);
        PersonnelCommands personnelCommands = new PersonnelCommands(
            game,
            new PersonnelQueries(game)
        );
        GameEventProcessor events = null;
        DuelCommands duels = new(
            game,
            provider,
            encounter => events.ProcessTriggeredEvents(new[] { encounter })
        );
        MissionCasualties casualties = new(game, provider, personnelCommands);
        MissionTravel travel = new(game, movement, casualties);
        MissionEncounterResolver encounters = new(
            game,
            provider,
            queries,
            new MissionBetrayalResolver(game, provider),
            duels,
            new JediCommands(game, provider),
            travel,
            casualties
        );
        MissionCommands commands = new(
            game,
            provider,
            queries,
            personnelCommands,
            uprising,
            encounters,
            travel,
            casualties
        );
        MissionParticipants participants = new(game, movement, commands, travel);
        events = new GameEventProcessor(
            game,
            provider,
            new GameActionCommands(
                game,
                provider,
                new UnitFactory(
                    data.Buildings,
                    data.CapitalShips,
                    data.Starfighters,
                    data.Regiments,
                    data.SpecialForces
                ),
                movement,
                new PlanetaryControlCommands(
                    game,
                    new PlanetaryControlQueries(game),
                    new FogOfWarQueries(game)
                ),
                duels,
                new MessageCommands(game, new MessageFactory(data.MessageDefinitions)),
                participants,
                new BlockadeTransitionResolver(game)
            )
        );
        _missionParticipants.Add(commands, participants);
        _missionTicks.Add(commands, new MissionTickProcessor(commands, participants, encounters));
        _personnelCommands.Add(commands, personnelCommands);
        return commands;
    }

    /// <summary>
    /// Gets the tick processor sharing these mission commands and their campaign services.
    /// </summary>
    /// <param name="commands">The mission commands created by this helper.</param>
    /// <returns>The paired tick processor.</returns>
    internal static MissionTickProcessor GetMissionTicks(MissionCommands commands)
    {
        return _missionTicks.TryGetValue(commands, out MissionTickProcessor ticks)
            ? ticks
            : throw new InvalidOperationException(
                "Mission commands were not created by TestSystems."
            );
    }

    /// <summary>
    /// Gets the participant service paired with test mission commands.
    /// </summary>
    /// <param name="commands">The mission commands created by this helper.</param>
    /// <returns>The paired participant service.</returns>
    internal static MissionParticipants GetMissionParticipants(MissionCommands commands)
    {
        return _missionParticipants.TryGetValue(commands, out MissionParticipants participants)
            ? participants
            : throw new InvalidOperationException(
                "Mission commands were not created by TestSystems."
            );
    }

    /// <summary>
    /// Gets the personnel service paired with test mission commands.
    /// </summary>
    /// <param name="commands">The mission commands created by this helper.</param>
    /// <returns>The paired personnel service.</returns>
    internal static PersonnelCommands GetPersonnelCommands(MissionCommands commands)
    {
        return _personnelCommands.TryGetValue(commands, out PersonnelCommands personnelCommands)
            ? personnelCommands
            : throw new InvalidOperationException(
                "Mission commands were not created by TestSystems."
            );
    }
}

/// <summary>
/// Drives mission lifecycle tests through the tick-processing contract.
/// </summary>
public static class MissionTickTestExtensions
{
    /// <summary>
    /// Processes one tick for all active missions.
    /// </summary>
    /// <param name="commands">The mission runtime used by the tick processor.</param>
    /// <param name="game">The game state containing the mission.</param>
    /// <returns>The mission results produced during the tick.</returns>
    public static List<GameResult> ProcessMissionTick(this MissionCommands commands, GameRoot game)
    {
        return TestSystems.GetMissionTicks(commands).ProcessTick(game).ToList();
    }
}

public static class MissionTestFactory
{
    /// <summary>
    /// Attempts create.
    /// </summary>
    /// <param name="missionTypeId">The mission type id.</param>
    /// <param name="game">The game.</param>
    /// <param name="ownerInstanceId">The owner instance id.</param>
    /// <param name="target">The target.</param>
    /// <param name="mainParticipants">The main participants.</param>
    /// <param name="decoyParticipants">The decoy participants.</param>
    /// <param name="selectedTarget">The selected target.</param>
    /// <param name="targetOfficer">The target officer.</param>
    /// <param name="discipline">The discipline.</param>
    /// <returns>The result of try create.</returns>
    public static Mission TryCreate(
        string missionTypeId,
        GameRoot game,
        string ownerInstanceId,
        ISceneNode target,
        List<IMissionParticipant> mainParticipants,
        List<IMissionParticipant> decoyParticipants = null,
        ISceneNode selectedTarget = null,
        Officer targetOfficer = null,
        ResearchDiscipline? discipline = null
    )
    {
        MissionContext context = new MissionContext
        {
            Game = game,
            MissionTypeID = missionTypeId,
            OwnerInstanceId = ownerInstanceId,
            Location = target,
            MainParticipants = mainParticipants ?? new List<IMissionParticipant>(),
            DecoyParticipants = decoyParticipants ?? new List<IMissionParticipant>(),
            SelectedTarget = targetOfficer ?? selectedTarget,
            Discipline = discipline,
        };

        return missionTypeId switch
        {
            AbductionMission.MissionTypeID => AbductionMission.TryCreate(context),
            AssassinationMission.MissionTypeID => AssassinationMission.TryCreate(context),
            DiplomacyMission.MissionTypeID => DiplomacyMission.TryCreate(context),
            EspionageMission.MissionTypeID => EspionageMission.TryCreate(context),
            InciteUprisingMission.MissionTypeID => InciteUprisingMission.TryCreate(context),
            JediTrainingMission.MissionTypeID => JediTrainingMission.TryCreate(context),
            ReconnaissanceMission.MissionTypeID => ReconnaissanceMission.TryCreate(context),
            RecruitmentMission.MissionTypeID => RecruitmentMission.TryCreate(context),
            RescueMission.MissionTypeID => RescueMission.TryCreate(context),
            ResearchMission.MissionTypeID when discipline.HasValue => ResearchMission.TryCreate(
                context,
                discipline.Value
            ),
            SabotageMission.MissionTypeID => SabotageMission.TryCreate(context),
            SubdueUprisingMission.MissionTypeID => SubdueUprisingMission.TryCreate(context),
            _ => null,
        };
    }
}

/// <summary>
/// Static factories for common game entities used in tests.
/// Each method returns an unattached entity; call game.AttachNode() as needed.
/// </summary>
public static class EntityFactory
{
    private static readonly FieldInfo _officerCanBetrayField = GetPersistedOfficerField(
        nameof(Officer.CanBetray)
    );

    private static readonly FieldInfo _officerLoyaltyField = GetPersistedOfficerField(
        nameof(Officer.Loyalty)
    );

    /// <summary>
    /// Creates officer.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="factionId">The faction id.</param>
    /// <param name="canBetray">Whether the officer's loyalty can change and permit betrayal.</param>
    /// <param name="loyalty">The officer's starting loyalty.</param>
    /// <returns>The created officer.</returns>
    public static Officer CreateOfficer(
        string id,
        string factionId,
        bool canBetray = false,
        int loyalty = 100
    )
    {
        Officer officer = new Officer
        {
            InstanceID = id,
            DisplayName = id,
            OwnerInstanceID = factionId,
            Ratings = new Dictionary<SkillRating, int>
            {
                { SkillRating.Diplomacy, 50 },
                { SkillRating.Espionage, 50 },
                { SkillRating.Combat, 50 },
                { SkillRating.Leadership, 50 },
            },
        };
        _officerCanBetrayField.SetValue(officer, canBetray);
        _officerLoyaltyField.SetValue(officer, Math.Clamp(loyalty, 0, 100));
        return officer;
    }

    /// <summary>
    /// Finds a persisted officer field by its serialized member name.
    /// </summary>
    /// <param name="serializedName">The serialized member name.</param>
    /// <returns>The matching field.</returns>
    private static FieldInfo GetPersistedOfficerField(string serializedName) =>
        typeof(Officer)
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(field =>
                field.GetCustomAttribute<PersistableMemberAttribute>()?.Name == serializedName
            );

    /// <summary>
    /// Creates fleet.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="factionId">The faction id.</param>
    /// <returns>The created fleet.</returns>
    public static Fleet CreateFleet(string id, string factionId)
    {
        return new Fleet
        {
            InstanceID = id,
            DisplayName = id,
            OwnerInstanceID = factionId,
        };
    }

    /// <summary>
    /// Creates regiment.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="factionId">The faction id.</param>
    /// <returns>The created regiment.</returns>
    public static Regiment CreateRegiment(string id, string factionId)
    {
        return new Regiment
        {
            InstanceID = id,
            DisplayName = id,
            OwnerInstanceID = factionId,
        };
    }

    /// <summary>
    /// Creates building.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="factionId">The faction id.</param>
    /// <returns>The created building.</returns>
    public static Building CreateBuilding(string id, string factionId)
    {
        return new Building
        {
            InstanceID = id,
            DisplayName = id,
            OwnerInstanceID = factionId,
        };
    }

    /// <summary>
    /// Creates starfighter.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="factionId">The faction id.</param>
    /// <returns>The created starfighter.</returns>
    public static Starfighter CreateStarfighter(string id, string factionId)
    {
        return new Starfighter
        {
            InstanceID = id,
            DisplayName = id,
            OwnerInstanceID = factionId,
        };
    }

    /// <summary>
    /// Creates mission.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="ownerInstanceId">The owner instance id.</param>
    /// <param name="locationInstanceId">The location instance id.</param>
    /// <returns>The created mission.</returns>
    public static StubMission CreateMission(
        string id,
        string ownerInstanceId,
        string locationInstanceId
    )
    {
        return new StubMission(ownerInstanceId, locationInstanceId) { InstanceID = id };
    }
}

/// <summary>
/// Produces a fully-populated <see cref="GenerationContext"/> with empty arrays and
/// minimal config sections, so tests can override only the fields they care about
/// without tripping null-deref inside seeders.
/// </summary>
public static class GenerationContextFactory
{
    /// <summary>
    /// Creates default.
    /// </summary>
    /// <returns>The created default.</returns>
    public static GenerationContext CreateDefault()
    {
        return new GenerationContext
        {
            Sectors = Array.Empty<PlanetSector>(),
            Factions = Array.Empty<Faction>(),
            Buildings = Array.Empty<Building>(),
            CapitalShips = Array.Empty<CapitalShip>(),
            Starfighters = Array.Empty<Starfighter>(),
            Regiments = Array.Empty<Regiment>(),
            SpecialForces = Array.Empty<SpecialForces>(),
            Officers = Array.Empty<Officer>(),
            Events = Array.Empty<GameEvent>(),
            Classification = new GalaxyClassificationResult(),
            Summary = new GameSummary(),
            Config = new GameGenerationConfig
            {
                GalaxyClassification = new GalaxyClassificationSection
                {
                    FactionSetups = new List<FactionSetup>(),
                    FactionBuckets = new List<FactionBucketConfig>(),
                },
                UnitDeployment = new UnitDeploymentSection
                {
                    FixedGarrisons = new List<FixedGarrison>(),
                    FixedFleets = new List<FixedFleet>(),
                    FactionBudgets = new List<FactionBudget>(),
                },
            },
            GameConfig = new GameConfig
            {
                Production = new GameConfig.ProductionConfig(),
                Planet = new GameConfig.PlanetConfig(),
            },
            Rng = new StubRNG(),
        };
    }
}
